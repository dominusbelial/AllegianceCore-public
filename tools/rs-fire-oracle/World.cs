using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Model=Allegiance.Core.Sim.Model;
sealed class World:IIgcSite
{
    const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    public readonly Mission Mission;public readonly Sector Sector;public readonly Ship[] Ships;
    readonly Trace trace;readonly CountingRandom random;readonly Dictionary<Projectile,int> rounds=new();int nextRound=10000;
    readonly JsonElement script;readonly CreditProbe credit;
    readonly Station station;readonly Asteroid asteroid;
    public static byte[] Bytes(JsonElement v)=>Convert.FromHexString(v.GetString()!);
    public static float F(JsonElement v)=>BitConverter.UInt32BitsToSingle(v.GetUInt32());
    public static double D(JsonElement v)=>BitConverter.UInt64BitsToDouble(ulong.Parse(v.GetString()!,NumberStyles.HexNumber));
    public static Vector3 V(JsonElement v){var x=v.EnumerateArray().Select(F).ToArray();return new(x[0],x[1],x[2]);}
    public static object? Field(object o,string key)=>o.GetType().GetField(key,Private)!.GetValue(o);
    public static void SetField(object o,string key,object value)=>o.GetType().GetField(key,Private)!.SetValue(o,value);
    public static object? Call(object o,string key,params object[] values)=>o.GetType().GetMethod(key,Private)!.Invoke(o,values);
    public int Id(object? o)=>o switch{Projectile p=>rounds[p],Model m=>m.Id,_=>-1};
    public World(JsonElement root,Trace output)
    {
        script=root;trace=output;random=new(root.GetProperty("seed").GetInt32(),trace);
        var records=new List<IgcRecord>();var body=new List<byte>();
        void Add(IgcObjectType kind,byte[] row){records.Add(new(kind,row.Length,body.Count));body.AddRange(row);}
        Add(IgcObjectType.Constants,Bytes(root.GetProperty("constants")));
        var civ=new byte[268];for(int k=0;k<25;k++)BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160+4*k),F(root.GetProperty("ga")[k]));
        Add(IgcObjectType.Civilization,civ);
        foreach(var p in root.GetProperty("projectiles").EnumerateArray())Add(IgcObjectType.ProjectileType,Bytes(p));
        var raw=body.ToArray();var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=raw,BodyLength=raw.Length,BytesConsumed=raw.Length,Records=records});
        Mission=Mission.Assemble(core,MissionMap.FromLists([DataClusterIGC.Decode(new byte[DataClusterIGC.Size])],[],[],[]),
            [new(0,"Synthetic",0),new(1,"Synthetic",0),new(2,"Synthetic",0)],this,initialTime:1000,random:random);
        Mission.AllowFriendlyFire=root.TryGetProperty("friendlyFire",out var ff)&&ff.GetBoolean();
        Sector=Mission.Sectors[0];
        if(root.TryGetProperty("crowding",out var crowding))SetField(Sector,"<Cost>k__BackingField",F(crowding));
        if(root.TryGetProperty("allies",out var allies))foreach(var pair in allies.EnumerateArray())Mission.AlliedSidePairs.Add((pair[0].GetInt16(),pair[1].GetInt16()));
        // Inject resolved offsets into the production cache, preserving the
        // cache's original Position implementation and orientation transform.
        Mission.WeaponMuzzles=new WeaponMuzzleCache(_=>null);
        Ships=root.GetProperty("ships").EnumerateArray().Select(e=>{
            var hull=DataHullTypeIGC.Decode(Bytes(e.GetProperty("hull")));var pose=e.GetProperty("pose").EnumerateArray().Select(F).ToArray();
            var o=new Orientation();o.SetBasis(pose[6],pose[7],pose[8],pose[9],pose[10],pose[11],pose[12],pose[13],pose[14]);
            var ship=new Ship((short)e.GetProperty("id").GetInt32(),hull,new(pose[0],pose[1],pose[2]),new(pose[3],pose[4],pose[5]),o);
            Mission.PlaceShip(ship,Sector);ship.SideId=e.GetProperty("side").ValueKind==JsonValueKind.Null?null:e.GetProperty("side").GetInt16();ship.InitClock(1000);
            for(int k=0;k<3;k++)ship.SetTurnRate(k,pose[15+k]);
            foreach(var p in e.GetProperty("parts").EnumerateArray())ship.MountPart(DataPartTypeIGC.Decode(Bytes(p.GetProperty("part"))),(short)p.GetProperty("amount").GetInt32(),unchecked((byte)p.GetProperty("mount").GetInt32()),(byte)p.GetProperty("fraction").GetInt32());
            if(e.TryGetProperty("experience",out var xp))SetField(ship,"_experience",F(xp));
            ship.SetFraction(F(e.GetProperty("fraction")));ship.SetShieldFraction(F(e.GetProperty("shield")));
            if(e.TryGetProperty("energy",out var energy))ship.Energy=F(energy);
            if(e.TryGetProperty("ammo",out var ammo))ship.Ammo=ammo.GetInt16();
            return ship;
        }).ToArray();
        // Synthetic hulls have distinct model names for mount-cache entries.
        var cache=(Dictionary<string,Vector3[]>)Field(Mission.WeaponMuzzles,"_offsets")!;
        int index=0;foreach(var e in root.GetProperty("ships").EnumerateArray()){
            cache[Ships[index++].HullType.ModelName]=e.GetProperty("muzzles").EnumerateArray().Select(V).ToArray();
        }
        credit=new(Ships.Where(s=>!root.GetProperty("ships")[Array.IndexOf(Ships,s)].TryGetProperty("player",out var player)||player.GetBoolean()),trace);
        station=new Station(DataStationIGC.Decode(new byte[DataStationIGC.Size]) with{StationId=500,SideId=0},
            DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size]) with{MaxArmorHitPoints=100,MaxShieldHitPoints=80,DefenseTypeArmor=1,DefenseTypeShield=3});station.Mission=Mission;
        asteroid=new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with{AsteroidId=501,HitPoints=100});asteroid.Mission=Mission;

        Mission.CollisionResolved=c=>trace.Add("bodyresolved",c.Ship.Id,Id(c.Other),Trace.V(c.SeparatedPosition),Trace.V(c.NewVelocity));
        Mission.ObserveIncomingDamage=(s,kind,amount)=>trace.Add("incoming",s.Id,Trace.F(amount));
#if !PRISTINE
        FireProbe.Received=(s,type,amount,time,launcher,result)=>trace.Add("receive",s.Id,type,Trace.F(amount),Trace.D(time),Id(launcher),(byte)result,Trace.F(s.Fraction),Trace.F(s.ShieldFraction));
        FireProbe.Explosion=e=>trace.Add("blast",e.DamageType,Trace.F(e.Amount),Trace.F(e.Radius),Trace.D(e.Time),Trace.V(e.Position),Id(e.Launcher));
        FireProbe.Impact=(ord,s,ev,now,p1,p2,result)=>trace.Add("impact",Id(ord),s.Id,Trace.F(ev.TCollision),Trace.D(now),Trace.V(p1),Trace.V(p2),(byte)result);
#endif
    }
    public void ProjectileCreatedEvent(Projectile p)
    {
        rounds[p]=nextRound++;
        var ship=(Ship)p.Launcher!;var w=ship.Weapons.First(w=>w.SourcePartId==p.SourcePartId);
        trace.Add("shot",Id(p),ship.Id,p.SourcePartId,w.MountId,Trace.D((double)Field(w,"_nextFire")!),Trace.D(p.LastUpdate),Trace.V(p.Position),Trace.V(p.Velocity),Trace.V(p.Forward),Trace.F(p.InitialLifespan),Trace.D(p.TimeExpire));
    }
    public void DamageShipEvent(double now,IShipIgc ship,IModelIgc? launcher,byte type,float amount,float leakage,Vector3 p1,Vector3 p2)
        =>trace.Add("damaged",Id(ship),Id(launcher),type,Trace.F(amount),Trace.F(leakage),Trace.D(now),Trace.V(p1),Trace.V(p2));
    public void KillShipEvent(double now,IShipIgc ship,IModelIgc? launcher,float amount,Vector3 p1,Vector3 p2)
    {
        var s=(Ship)ship;trace.Add("killed",s.Id,Id(launcher),Trace.F(amount),Trace.D(now),Trace.V(p1),Trace.V(p2));
        var saved=Console.Out;try{Console.SetOut(TextWriter.Null);credit.Award(s,launcher as Ship,amount);}finally{Console.SetOut(saved);}
        var own=script.GetProperty("ships").EnumerateArray().First(x=>x.GetProperty("id").GetInt32()==s.Id);
        if(own.TryGetProperty("revive",out var revive)&&revive.GetBoolean()){s.SetFraction(1);trace.Add("revive",s.Id);}
        if(own.TryGetProperty("removeOnKill",out var rm)){Sector.Remove(Ships[rm.GetInt32()]);trace.Add("remove",Ships[rm.GetInt32()].Id);}
    }
    public void CollisionEvent(Ship a,Ship? b,short sectorId,Vector3 point,float first,float second)=>trace.Add("bodycontact",a.Id,Id(b),Trace.V(point),Trace.F(first),Trace.F(second));
    public void DamageStationEvent(IStationIgc target,IModelIgc launcher,byte type,float amount)=>trace.Add("station-damage",type,Trace.F(amount));
    public void VictimDamagedEvent(short attackerShipId,short victimShipId,float amount)=>trace.Add("victim",attackerShipId,victimShipId,Trace.F(amount));
    public void TerminateModelEvent(IModelIgc model)=>trace.Add("terminate",Id(model));
    public void ProjectileHitEvent(Projectile projectile,Vector3 position,Vector3 normal,float targetRadius,short targetId,short clusterId,bool absorbedByShield)
        =>trace.Add("spark",Id(projectile),targetId,Trace.V(position),Trace.V(normal),Trace.F(targetRadius),absorbedByShield?1:0);
    public void Apply(JsonElement c)
    {
        string mode=c.GetProperty("mode").GetString()!;
        Ship? s=c.TryGetProperty("ship",out var si)?Ships[si.GetInt32()]:null;
        double now=c.TryGetProperty("now",out var t)?D(t):1000;
        switch(mode){
            case "gunner":
                var gunner=Ships[c.GetProperty("gunner").GetInt32()];gunner.StateM=c.GetProperty("state").GetInt32();
                if(c.TryGetProperty("target",out var gunnerTarget))gunner.CommandTarget=Ships[gunnerTarget.GetInt32()];
                foreach(var gun in s!.Weapons)gun.SetGunner(gunner);break;
            case "fire":
                s!.StateM=c.GetProperty("state").GetInt32();
                if(c.TryGetProperty("target",out var target))s.CommandTarget=Ships[target.GetInt32()];
                foreach(var w in s.Weapons)w.Update(now);
                break;
            case "tick":
                Mission.DamageClock.Update(now);
                foreach(var control in c.GetProperty("controls").EnumerateArray()){
                    var x=Ships[control.GetProperty("ship").GetInt32()];x.StateM=control.GetProperty("state").GetInt32();
                    var controlValues=control.GetProperty("values").EnumerateArray().Select(F).ToArray();x.Controls=new(controlValues[0],controlValues[1],controlValues[2],controlValues[3]);
                }
                // Original model entrypoints, ordered snapshot; projectiles born
                // during this update start at now and skip a zero-duration tick.
                foreach(var x in Sector.Models.ToArray())x.Update(now);
                Call(Sector,"ResolveCombatCollisions",now,(float)(now-D(c.GetProperty("previous"))));
                if(script.TryGetProperty("contacts",out var contacts)&&contacts.GetBoolean())Call(Sector,"ResolveShipShipCollisions",now,(float)(now-D(c.GetProperty("previous"))));
                break;
            case "flight":foreach(var round in rounds.Keys.ToArray())if(Sector.Models.Contains(round))round.Update(now);break;
            case "collide":Call(Sector,"ResolveCombatCollisions",now,F(c.GetProperty("dt")));break;
            case "hit":s!.ReceiveDamage((byte)c.GetProperty("type").GetInt32(),F(c.GetProperty("amount")),now,s.Position,Vector3.Zero,c.GetProperty("launcher").ValueKind==JsonValueKind.Null?null:Ships[c.GetProperty("launcher").GetInt32()]);break;
            case "blast":Sector.ResolveExplosion(new((byte)c.GetProperty("type").GetInt32(),F(c.GetProperty("amount")),F(c.GetProperty("radius")),now,V(c.GetProperty("position")),c.GetProperty("launcher").ValueKind==JsonValueKind.Null?null:Ships[c.GetProperty("launcher").GetInt32()]),now);break;
            case "station":
                var stationResult=station.ReceiveDamage((byte)c.GetProperty("type").GetInt32(),F(c.GetProperty("amount")),now,Vector3.Zero,Vector3.Zero,Ships[1]);
                trace.Add("static","station",(byte)stationResult,Trace.F(station.ArmorFraction),Trace.F(station.ShieldFraction),(bool)Field(station,"_destructionRecorded")!?1:0);break;
            case "asteroid":
                var asteroidResult=asteroid.ReceiveDamage((byte)c.GetProperty("type").GetInt32(),F(c.GetProperty("amount")),now,Vector3.Zero,Vector3.Zero,Ships[1]);
                trace.Add("static","asteroid",(byte)asteroidResult,Trace.F(asteroid.Fraction));break;
            case "bounds":Call(s!,"ApplyOutOfBoundsDamage",now,F(c.GetProperty("dt")));break;
            case "clock":Mission.DamageClock.Update(now);foreach(var x in Ships)x.DamageTrack?.Update(now);break;
            case "set":
                if(c.TryGetProperty("position",out var p))s!.Position=V(p);
                if(c.TryGetProperty("velocity",out var v))s!.Velocity=V(v);
                if(c.TryGetProperty("shield",out var shield))s!.SetShieldFraction(F(shield));
                if(c.TryGetProperty("fraction",out var hull))s!.SetFraction(F(hull));
                if(c.TryGetProperty("energy",out var energy))s!.Energy=F(energy);
                if(c.TryGetProperty("ammo",out var ammo))s!.Ammo=ammo.GetInt16();
                if(c.TryGetProperty("lastUpdate",out var last))s!.InitClock(D(last));
                break;
            case "missionLeave":s!.Mission=null;break;
            case "remove":Sector.Remove(s!);break;
            default:throw new ArgumentException(mode);
        }
    }
    public void Dump()
    {
        trace.Add("rng",random.Draws);trace.Add("clock",Mission.DamageClock.Generation,Trace.D((double)Field(Mission.DamageClock,"_next")!));
        foreach(var s in Ships){
            trace.Add("ship",s.Id,Trace.F(s.Fraction),Trace.F(s.ShieldFraction),Trace.F(s.Energy),(ushort)s.Ammo,Trace.F(s.Fuel),Trace.F(s.Cloaking),Trace.F(s.KillBonus),Trace.F(s.Repair),Trace.V(s.Position),Trace.V(s.Velocity),Trace.O(s.Orientation),Trace.D(s.LastUpdate),Trace.D((double)Field(s,"_timeReloadAmmo")!),Trace.D((double)Field(s,"_timeReloadFuel")!),s.Dead?1:0,Sector.Models.Contains(s)?1:0);
            foreach(var p in s.Parts){trace.Add("part",s.Id,p.Type.PartId,p.MountId,Trace.F(p.MountedFraction),p.Amount,Trace.D(p.TimeLoaded));if(p.FunctionalWeapon is {} w)trace.Add("weapon",s.Id,p.MountId,w.Active?1:0,w.FiringShot?1:0,w.FiringBurst?1:0,Trace.D((double)Field(w,"_nextFire")!));}
            for(int slot=0;slot<s.CargoHold.Count;slot++){var cargo=s.CargoHold[slot];trace.Add("cargo",s.Id,slot,cargo is null?"----":((ushort)cargo.Amount).ToString("x4",CultureInfo.InvariantCulture));}
            if(s.DamageTrack is {} track){
                var snapshot=track.Buckets;var buckets=(System.Collections.IList)Field(track,"_buckets")!;
                trace.Add("track",s.Id,Field(track,"_idSlot"),Field(track,"_generation"));
                for(int i=0;i<snapshot.Count;i++){var (model,total)=snapshot[i];var slots=(float[])Field(buckets[i]!,"_slotDamage")!;trace.Add("bucket",s.Id,Id(model),Trace.F(total),string.Join('|',slots.Select(Trace.F)));}
            }
        }
        foreach(var (p,id) in rounds)if(Sector.Models.Contains(p))trace.Add("projectile",id,Id(p.Launcher),Trace.V(p.Position),Trace.V(p.Velocity),Trace.V(p.Forward),Trace.D(p.LastUpdate),Trace.D(p.TimeExpire),Trace.F(p.InitialLifespan));
    }
}
