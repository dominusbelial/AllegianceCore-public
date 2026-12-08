using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Model=Allegiance.Core.Sim.Model;
sealed class World:IIgcSite {
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    public readonly Mission Mission;public readonly Sector Sector;public readonly Ship[] Ships;
    public readonly List<Model> Bodies=new();public readonly Trace Trace;
    readonly bool live;readonly CountingRandom random;readonly Allegiance.Server.Server notices;
    readonly Dictionary<short,DataMissileTypeIGC> missiles=new();readonly Dictionary<short,DataMineTypeIGC> mines=new();readonly Dictionary<short,DataChaffTypeIGC> chaffs=new();readonly Dictionary<short,DataProbeTypeIGC> probes=new();
    public static float F(JsonElement v)=>BitConverter.UInt32BitsToSingle(v.GetUInt32());
    public static double D(JsonElement v)=>BitConverter.UInt64BitsToDouble(ulong.Parse(v.GetString()!,NumberStyles.HexNumber));
    public static Vector3 V(JsonElement v)=>new(F(v[0]),F(v[1]),F(v[2]));
    public static object? Field(object o,string name)=>o.GetType().GetField(name,Private)!.GetValue(o);
    public static void SetField(object o,string name,object value)=>o.GetType().GetField(name,Private)!.SetValue(o,value);
    public static object? Call(object o,string name,params object[] v)=>o.GetType().GetMethod(name,Private)!.Invoke(o,v);
    public static int Id(object? o)=>o is Model m?m.Id:-1;
    Model? Find(int id)=>Ships.Cast<Model>().Concat(Bodies).FirstOrDefault(x=>x.Id==id);
    public World(JsonElement root,Trace trace){
        Trace=trace;live=root.TryGetProperty("live",out var liveFlag)&&liveFlag.GetBoolean();random=new(root.GetProperty("seed").GetInt32(),trace);
        var records=new List<IgcRecord>();var bytes=new List<byte>();
        void Add(IgcObjectType kind,byte[] b){records.Add(new(kind,b.Length,bytes.Count));bytes.AddRange(b);}
        Add(IgcObjectType.Constants,Convert.FromHexString(root.GetProperty("constants").GetString()!));
        var civ=new byte[268];for(int k=0;k<25;k++)BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160+4*k),F(root.GetProperty("ga")[k]));Add(IgcObjectType.Civilization,civ);
        foreach(var t in root.GetProperty("types").EnumerateArray()){
            var b=Convert.FromHexString(t.GetProperty("row").GetString()!);var kind=(IgcObjectType)t.GetProperty("kind").GetInt32();Add(kind,b);
            switch(kind){case IgcObjectType.MissileType:var m=DataMissileTypeIGC.Decode(b);missiles[m.ExpendableTypeId]=m;break;case IgcObjectType.MineType:var n=DataMineTypeIGC.Decode(b);mines[n.ExpendableTypeId]=n;break;case IgcObjectType.ChaffType:var c=DataChaffTypeIGC.Decode(b);chaffs[c.ExpendableTypeId]=c;break;case IgcObjectType.ProbeType:var p=DataProbeTypeIGC.Decode(b);probes[p.ExpendableTypeId]=p;break;}
        }
        var raw=bytes.ToArray();var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=raw,BodyLength=raw.Length,BytesConsumed=raw.Length,Records=records});
        var cluster=DataClusterIGC.Decode(new byte[92]) with{Name="Synthetic sector",Active=true};
        var rocks=new List<DataAsteroidIGC>();if(root.TryGetProperty("rocks",out var rockRows))foreach(var rock in rockRows.EnumerateArray()){var rp=V(rock.GetProperty("position"));rocks.Add(DataAsteroidIGC.Decode(new byte[144]) with{AsteroidId=(short)(700+rocks.Count),Position=[rp.X,rp.Y,rp.Z],Radius=(short)F(rock.GetProperty("radius")),Signature=1,HitPoints=100});}
        Mission=Mission.Assemble(core,MissionMap.FromLists([cluster],[],[],rocks),[new(0,"Amber",0),new(1,"Blue",0),new(2,"Cyan",0)],this,initialTime:1000,random:random);
        Mission.Stage=MissionStage.Started;Sector=Mission.Sectors[0];SetField(Mission,"_nextObjectId",1000);
        Mission.AllowFriendlyFire=root.TryGetProperty("friendlyFire",out var ff)&&ff.GetBoolean();
        if(root.TryGetProperty("allies",out var allies))foreach(var a in allies.EnumerateArray())Mission.AlliedSidePairs.Add((a[0].GetInt16(),a[1].GetInt16()));
        Ships=root.GetProperty("ships").EnumerateArray().Select(s=>{
            var hull=DataHullTypeIGC.Decode(Convert.FromHexString(s.GetProperty("hull").GetString()!));
            var o=new Orientation();var p=s.GetProperty("pose");o.SetBasis(F(p[6]),F(p[7]),F(p[8]),F(p[9]),F(p[10]),F(p[11]),F(p[12]),F(p[13]),F(p[14]));
            var ship=new Ship(s.GetProperty("id").GetInt16(),hull,new(F(p[0]),F(p[1]),F(p[2])),new(F(p[3]),F(p[4]),F(p[5])),o);
            Mission.PlaceShip(ship,Sector);ship.SideId=s.GetProperty("side").ValueKind==JsonValueKind.Null?null:s.GetProperty("side").GetInt16();ship.InitClock(1000);
            for(short side=0;side<3;side++)ship.SideVisibility.SetSideVisibility(side,true);
            if(live){
                foreach(var part in s.GetProperty("parts").EnumerateArray())ship.MountPart(DataPartTypeIGC.Decode(Convert.FromHexString(part.GetProperty("part").GetString()!)),part.GetProperty("amount").GetInt16(),part.GetProperty("mount").GetByte(),part.GetProperty("fraction").GetByte());
                ship.SetFraction(F(s.GetProperty("fraction")));ship.SetShieldFraction(F(s.GetProperty("shield")));
                if(s.TryGetProperty("energy",out var en))ship.Energy=F(en);if(s.TryGetProperty("ammo",out var am))ship.Ammo=am.GetInt16();
                for(int k=0;k<3;k++)ship.SetTurnRate(k,F(p[15+k]));
            }
            return ship;
        }).ToArray();
        if(live){Mission.WeaponMuzzles=new WeaponMuzzleCache(_=>null);var offsets=(Dictionary<string,Vector3[]>)Field(Mission.WeaponMuzzles,"_offsets")!;int k=0;foreach(var s in root.GetProperty("ships").EnumerateArray())offsets[Ships[k++].HullType.ModelName]=s.GetProperty("muzzles").EnumerateArray().Select(V).ToArray();}
        Mission.CollisionResolved=c=>trace.Add("bodyresolved",c.Ship.Id,Id(c.Other),Trace.V(c.SeparatedPosition),Trace.V(c.NewVelocity));
        notices=new(Ships,(peer,packet)=>trace.Add("notify",peer,Convert.ToHexString(packet).ToLowerInvariant()));
#if !PRISTINE
        ExpendableProbe.Blast=e=>trace.Add("blast",e.DamageType,Trace.F(e.Amount),Trace.F(e.Radius),Trace.D(e.Time),Trace.V(e.Position),Id(e.Launcher));
#endif
    }
    public void MissileCreatedEvent(Missile m){Bodies.Add(m);Trace.Add("launch",m.Id);}
    public void MineCreatedEvent(Mine m){Bodies.Add(m);Trace.Add("launch",m.Id);}
    public void ProbeCreatedEvent(Probe p){Bodies.Add(p);Trace.Add("launch",p.Id);}
    public void MissileDestroyedEvent(Missile m)=>Trace.Add("missile-destroy",m.Id,m.EndReason);
    public void MineDestroyedEvent(Mine m)=>Trace.Add("mine-destroy",m.Id);
    public void ProbeDestroyedEvent(Probe p)=>Trace.Add("probe-destroy",p.Id);
    public void TerminateModelEvent(IModelIgc m){if(m is Missile {WarpBombTime:{} time})Trace.Add("warp-armed",Id(m),Trace.D(time));Trace.Add("terminate",Id(m));}
    public void WarpBombEvent(IWarpIgc warp,IMissileIgc missile)=>Trace.Add("warp-bomb",((ResolvedWarp)warp).Warp.WarpId,Id(missile),Trace.D(((Missile)missile).WarpBombTime!.Value));
    public void ActivateTeleportProbe(IProbeIgc p){Trace.Add("teleport",Id(p),1);notices?.Notice((Probe)p,true);}
    public void DestroyTeleportProbe(IProbeIgc p){Trace.Add("teleport",Id(p),0);notices.Notice((Probe)p,false);}
    public void ProjectileCreatedEvent(Projectile p){Bodies.Add(p);Trace.Add("shot",p.Id,Id(p.Launcher),p.OriginProbe?.Id??-1,Trace.D(p.LastUpdate),Trace.V(p.Position),Trace.V(p.Velocity),Trace.V(p.Forward),Trace.F(p.InitialLifespan),Trace.D(p.TimeExpire));}
    public void MineHitEvent(Mine m,Vector3 p1,Vector3 p2)=>Trace.Add("mine-hit",m.Id,Trace.V(p1),Trace.V(p2));
    public void DamageShipEvent(double now,IShipIgc ship,IModelIgc? launcher,byte type,float amount,float leakage,Vector3 p1,Vector3 p2)=>Trace.Add("damaged",Id(ship),Id(launcher),type,Trace.F(amount),Trace.F(leakage),Trace.D(now),Trace.V(p1),Trace.V(p2));
    public void KillShipEvent(double now,IShipIgc ship,IModelIgc? launcher,float amount,Vector3 p1,Vector3 p2)=>Trace.Add("killed",Id(ship),Id(launcher),Trace.F(amount),Trace.D(now),Trace.V(p1),Trace.V(p2));
    public void CollisionEvent(Ship a,Ship? b,short sectorId,Vector3 point,float first,float second)=>Trace.Add("bodycontact",a.Id,Id(b),Trace.V(point),Trace.F(first),Trace.F(second));
    public void VictimDamagedEvent(short attackerShipId,short victimShipId,float amount)=>Trace.Add("victim",attackerShipId,victimShipId,Trace.F(amount));
    public void Apply(JsonElement c){
        double now=c.TryGetProperty("now",out var n)?D(n):1000;string mode=c.GetProperty("mode").GetString()!;
        int id=c.TryGetProperty("id",out var i)?i.GetInt32():-1;var model=Find(id);var ship=model as Ship;
        short type=c.TryGetProperty("type",out var ty)?ty.GetInt16():(short)1;
        var target=c.TryGetProperty("target",out var tg)&&tg.ValueKind!=JsonValueKind.Null?Find(tg.GetInt32()):null;
        switch(mode){
        case "missile":ship!.FireMissile(missiles[type],now,target,c.TryGetProperty("lock",out var l)?F(l):1,c.TryGetProperty("dud",out var du)&&du.GetBoolean());break;
        case "mine":ship!.DeployMine(mines[type],now);break;
        case "probe-born":var born=new Probe(Mission.NextObjectId(),Sector,probes[type],ship!.Position,now,ship.SideId,ship,D(c.GetProperty("created")));Sector.Add(born);ProbeCreatedEvent(born);break;
        case "probe":ship!.DeployProbe(probes[type],now);break;
        case "chaff":var result=ship!.DeployChaff(chaffs[type],now,random,c.TryGetProperty("emission",out var em)&&em.GetBoolean());Bodies.Add(result.Chaff);Trace.Add("launch",result.Chaff.Id);foreach(var m in result.Spoofed)Trace.Add("spoof",m.Id,result.Chaff.Id);break;
        case "lock":ship!.CommandTarget=target;ship.UpdateMissileLock(missiles[type],D(c.GetProperty("dt")));Trace.Add("lock",id,Trace.F(ship.MissileLock));break;
        case "live":
            Mission.DamageClock.Update(now);
            foreach(var control in c.GetProperty("controls").EnumerateArray()){var sh=Ships[control.GetProperty("ship").GetInt32()];sh.StateM=control.GetProperty("state").GetInt32();var values=control.GetProperty("values");sh.Controls=new(F(values[0]),F(values[1]),F(values[2]),F(values[3]));}
            foreach(var action in c.GetProperty("actions").EnumerateArray())Apply(action);
            foreach(var x in Sector.Models.ToArray())x.Update(now);
            float liveDt=(float)(now-D(c.GetProperty("previous")));Call(Sector,"ResolveMineDetonations",now,liveDt);Call(Sector,"ResolveCombatCollisions",now,liveDt);Call(Sector,"ResolveShipShipCollisions",now,liveDt);break;
        case "scan-all":foreach(var probe in Sector.Models.OfType<Probe>())foreach(var sh in Ships)Trace.Add("scan",probe.Id,sh.Id,(bool)Call(probe,"InScannerRange",sh,sh.Position,.5f*sh.HullType.Length)!?1:0);break;
        case "tick":foreach(var x in Sector.Models.ToArray())if(x is not Ship && x is not Projectile)x.Update(now);break;
        case "flight":model!.Update(now);break;
        case "mines":Call(Sector,"ResolveMineDetonations",now,F(c.GetProperty("dt")));break;
        case "warp-contact":Call(Sector,"ResolveAlephMissileContact",(Missile)model!,new ResolvedWarp(DataWarpIGC.Decode(new byte[DataWarpIGC.Size]) with{WarpId=700},null),V(c.GetProperty("position")),now);break;
        case "collide":Call(Sector,"ResolveCombatCollisions",now,F(c.GetProperty("dt")));break;
        case "damage":
            byte damage=(byte)c.GetProperty("damage").GetInt32();float amount=F(c.GetProperty("amount"));Vector3 p1=c.TryGetProperty("position",out var pos)?V(pos):model!.Position;
            var resultDamage=model switch{Missile m=>m.ReceiveDamage(damage,amount,now,p1,Vector3.Zero,target),Probe p=>p.ReceiveDamage(damage,amount,now,p1,Vector3.Zero,target),Ship s=>s.ReceiveDamage(damage,amount,now,p1,Vector3.Zero,target),_=>throw new ArgumentException(mode)};
            Trace.Add("receive",id,(byte)resultDamage);break;
        case "strength":((Mine)model!).ReduceStrength(F(c.GetProperty("amount")));break;
        case "attrition":Trace.Add("attrition",id,Trace.F(((Mine)model!).TakeAttritionDamage(F(c.GetProperty("amount")))));break;
        case "target":((Probe)model!).Target=target;break;
        case "scan":Trace.Add("scan",id,Id(target),(bool)Call(model!,"InScannerRange",target!,target!.Position,target is Ship ts ? .5f*ts.HullType.Length : 1f)!?1:0);break;
        case "set":if(c.TryGetProperty("position",out var setPosition))model!.Position=V(setPosition);if(c.TryGetProperty("velocity",out var v))ship!.Velocity=V(v);if(c.TryGetProperty("clock",out var clock))model!.InitClock(D(clock));break;
        case "mission-leave":ship!.Mission=null;break;
        case "remove":Sector.Remove(model!);break;
        case "seen":model!.SideVisibility.SetSideVisibility(c.GetProperty("side").GetInt16(),c.GetProperty("seen").GetBoolean());break;
        case "notice":notices.Notice((Probe)model!,c.GetProperty("active").GetBoolean());break;
        default:throw new ArgumentException(mode);
        }
    }
    public void Dump(){
        Trace.Add("rng",random.Draws);
        foreach(var ship in Ships){Trace.Add("ship",ship.Id,Trace.V(ship.Position),Trace.V(ship.Velocity),Trace.F(ship.MissileLock),Trace.F(ship.Fraction),Sector.Models.Contains(ship)?1:0);}
        if(live)foreach(var sh in Ships){Trace.Add("ship-live",sh.Id,Trace.O(sh.Orientation),Trace.D(sh.LastUpdate),Trace.F(sh.ShieldFraction),Trace.F(sh.Energy),(ushort)sh.Ammo,Trace.F(sh.Fuel),Trace.F(sh.Cloaking),Trace.F(sh.KillBonus));foreach(var part in sh.Parts){Trace.Add("part",sh.Id,part.Type.PartId,part.MountId,Trace.F(part.MountedFraction),part.Amount,Trace.D(part.TimeLoaded));if(part.FunctionalWeapon is {} w)Trace.Add("weapon",sh.Id,part.MountId,w.Active?1:0,w.FiringShot?1:0,w.FiringBurst?1:0,Trace.D((double)Field(w,"_nextFire")!));}if(sh.DamageTrack is {} track){var buckets=track.Buckets;Trace.Add("track",sh.Id,Field(track,"_idSlot"),Field(track,"_generation"));var raw=(System.Collections.IList)Field(track,"_buckets")!;for(int k=0;k<buckets.Count;k++){var bucket=buckets[k];Trace.Add("bucket",sh.Id,Id(bucket.Model),Trace.F(bucket.TotalDamage),string.Join('|',((float[])Field(raw[k]!,"_slotDamage")!).Select(Trace.F)));}}}
        foreach(var b in Bodies){if(this.live&&!Sector.Models.Contains(b))continue;int live=Sector.Models.Contains(b)?1:0;
            switch(b){
            case Missile m:Trace.Add("missile",m.Id,live,Trace.V(m.Position),Trace.V(m.Velocity),Trace.O((Orientation)Field(m,"_orientation")!),Trace.D(m.LastUpdate),Trace.D(m.TimeExpire),Trace.F((float)Field(m,"_impactTime")!),Trace.F(m.Fraction),Id(m.Target),m.EndReason);break;
            case Mine m:Trace.Add("mine",m.Id,live,Trace.V(m.Position),Trace.D(m.LastUpdate),Trace.D(m.TimeExpire),Trace.F(m.Fraction));break;
            case Chaff ch:Trace.Add("chaff",ch.Id,live,Trace.V(ch.Position),Trace.V(ch.Velocity),Trace.D(ch.LastUpdate),Trace.D(ch.TimeExpire),Trace.F(ch.Radius));break;
            case Probe p:Trace.Add("probe",p.Id,live,Trace.V(p.Position),Trace.O(p.Orientation),Trace.D(p.LastUpdate),Trace.D(p.TimeExpire),Trace.D((double)Field(p,"_nextFire")!),p.Ammo,Trace.F(p.Fraction),Id(p.Target));break;
            case Projectile p:Trace.Add("projectile",p.Id,live,Trace.V(p.Position),Trace.V(p.Velocity),Trace.V(p.Forward),Trace.D(p.LastUpdate),Trace.D(p.TimeExpire));break;
            }
            if(b is Probe probe)Trace.Add("probe-vision",probe.Id,(bool)Field(probe,"_seenByAll")!?1:0,probe.SeenBySide(0)?1:0,probe.SeenBySide(1)?1:0,probe.SeenBySide(2)?1:0);
        }
    }
}
