using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
sealed class Bench:IIgcSite
{
    readonly Ship[] shooters,targets;readonly Weapon[] weapons;readonly Action<double,float> collide;readonly Sector sector;double now=1000;
    public Bench(JsonElement script,int count){
        var constants=World.Bytes(script.GetProperty("constants"));var civ=new byte[268];for(int i=0;i<25;i++)BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160+i*4),1);
        var projectile=World.Bytes(script.GetProperty("projectiles")[0]);var body=constants.Concat(civ).Concat(projectile).ToArray();
        var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=body,BodyLength=body.Length,BytesConsumed=body.Length,Records=[new(IgcObjectType.Constants,constants.Length,0),new(IgcObjectType.Civilization,civ.Length,constants.Length),new(IgcObjectType.ProjectileType,projectile.Length,constants.Length+civ.Length)]});
        var mission=Mission.Assemble(core,MissionMap.FromLists([DataClusterIGC.Decode(new byte[DataClusterIGC.Size])],[],[],[]),[new(0,"Synthetic",0),new(1,"Synthetic",0)],this,1000,random:new Random(410041));sector=mission.Sectors[0];
        shooters=new Ship[count];targets=new Ship[count];weapons=new Weapon[count];
        var h=DataHullTypeIGC.Decode(World.Bytes(script.GetProperty("ships")[0].GetProperty("hull")));
        var weapon=DataPartTypeIGC.Decode(World.Bytes(script.GetProperty("ships")[0].GetProperty("parts")[0].GetProperty("part")));
        var shield=DataPartTypeIGC.Decode(World.Bytes(script.GetProperty("ships")[1].GetProperty("parts")[0].GetProperty("part")));
        for(int i=0;i<count;i++){
            var shooter=new Ship((short)i,h,new(0,i*20,0),Vector3.Zero,new Orientation());mission.PlaceShip(shooter,sector);shooter.SideId=0;shooter.StateM=32768;shooter.MountPart(weapon,1,0,240);
            var target=new Ship((short)(count+i),h,new(0,i*20,-20),Vector3.Zero,new Orientation());mission.PlaceShip(target,sector);target.SideId=1;target.MountPart(shield,1,0,240);
            shooters[i]=shooter;targets[i]=target;weapons[i]=shooter.Weapons[0];
        }
        collide=(Action<double,float>)typeof(Sector).GetMethod("ResolveCombatCollisions",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.CreateDelegate(typeof(Action<double,float>),sector);
    }
    public void Step(){now+=.25;for(int i=0;i<shooters.Length;i++){shooters[i].Energy=120;shooters[i].Ammo=180;targets[i].SetFraction(1);targets[i].SetShieldFraction(.2f);weapons[i].Update(now);}collide(now,.05f);}
    string StateHash(){using var ms=new MemoryStream();using(var w=new BinaryWriter(ms,System.Text.Encoding.UTF8,true)){for(int i=0;i<shooters.Length;i++){w.Write(shooters[i].Energy);w.Write(shooters[i].Ammo);w.Write(targets[i].Fraction);w.Write(targets[i].ShieldFraction);w.Write(weapons[i].NextFire);w.Write(weapons[i].Active);w.Write(weapons[i].FiringShot);w.Write(weapons[i].FiringBurst);
            if(targets[i].DamageTrack is {} track){var buckets=(System.Collections.IList)World.Field(track,"_buckets")!;var snapshot=track.Buckets;for(int j=0;j<snapshot.Count;j++){w.Write((ulong)((Ship)snapshot[j].Model).Id);w.Write(snapshot[j].TotalDamage);foreach(var value in (float[])World.Field(buckets[j]!,"_slotDamage")!)w.Write(value);}}
}}return Convert.ToHexStringLower(SHA256.HashData(ms.ToArray()));}
    public static void Run(JsonElement root,int count,int iterations){var b=new Bench(root,count);for(int i=0;i<100;i++)b.Step();long allocated=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();for(int i=0;i<iterations;i++)b.Step();double ns=Stopwatch.GetElapsedTime(start).TotalNanoseconds;allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;Console.WriteLine(JsonSerializer.Serialize(new{ships=count*2,roundsPerStep=count*2,iterations,nsPerStep=ns/iterations,allocatedBytes=allocated,stateSha256=b.StateHash(),remainingModels=b.sector.Models.Count}));}
}
