// Offline proof driver: all geometry and detection execute original Core.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
#if !PRISTINE
AppDomain.CurrentDomain.ProcessExit+=(_,_)=>Console.Error.WriteLine("coverage:"+string.Join(",",NarrowPhase.TraceCounters));
#endif
var script=JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
if(script.GetProperty("mode").GetString()=="live"){Console.Write(Live.Run(script));return;}
if(script.GetProperty("mode").GetString()=="simplex"){Console.Write(SimplexProbe.Run(script));return;}
var hulls=script.GetProperty("hulls").EnumerateArray().Select(v=>CvhReader.Parse(v.GetString()!)).ToArray();
if(args.Length>1&&args[1] is "bench" or "kernel" or "digest")
{
    var s=script.GetProperty("steps")[0];var c=s.GetProperty("colliders").EnumerateArray().Select((v,i)=>Oracle.Collider(v,hulls,i)).ToArray();
    foreach(var item in c)item.SetStep(0,Oracle.Float(s.GetProperty("dt")));
    var f=Oracle.Filter(s.GetProperty("filter").GetString()!);
    if(args[1]=="digest")
    {
        using var hash=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        Span<byte> raw=stackalloc byte[8];int count=0;
        foreach(var (i,j) in BroadPhase.OverlappingPairs(c,f)){BinaryPrimitives.WriteInt32LittleEndian(raw,i);BinaryPrimitives.WriteInt32LittleEndian(raw[4..],j);hash.AppendData(raw);count++;}
        Console.WriteLine(JsonSerializer.Serialize(new{pairs=count,sha256=Convert.ToHexStringLower(hash.GetHashAndReset())}));return;
    }
    int iterations=int.Parse(args[2]);
    if(args[1]=="kernel")
    {
        float duration=Oracle.Float(s.GetProperty("dt"));var candidate=BroadPhase.OverlappingPairs(c,f).ToArray();long kernelHits=0;
        void Solve(){foreach(var (i,j) in candidate)if(NarrowPhase.TestPair(c[i],c[j],duration).Found)kernelHits++;}
        for(int k=0;k<20;k++)Solve();kernelHits=0;var timer=new Stopwatch();long beforeBytes=GC.GetAllocatedBytesForCurrentThread();timer.Start();
        for(int k=0;k<iterations;k++)Solve();timer.Stop();long allocationBytes=GC.GetAllocatedBytesForCurrentThread()-beforeBytes;
        Console.WriteLine(JsonSerializer.Serialize(new{iterations,pairs=candidate.Length,hits=kernelHits,nsPerStep=timer.Elapsed.TotalNanoseconds/iterations,allocatedBytes=allocationBytes}));return;
    }
    var detector=new CollisionDetector();foreach(var item in c)detector.Add(item);
    float dt=Oracle.Float(s.GetProperty("dt"));
    for(int k=0;k<50;k++)detector.Detect(dt,pairFilter:f);
    long pairs=BroadPhase.OverlappingPairs(c,f).LongCount();
    var sw=new Stopwatch();long before=GC.GetAllocatedBytesForCurrentThread();sw.Start();long hits=0;
    for(int k=0;k<iterations;k++)hits+=detector.Detect(dt,pairFilter:f).Count;
    sw.Stop();long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
    using var rawHits=new MemoryStream();using(var writer=new BinaryWriter(rawHits,Encoding.UTF8,true))
        foreach(var hit in detector.Detect(dt,pairFilter:f)){writer.Write(hit.A.Ordinal);writer.Write(hit.B.Ordinal);writer.Write(BitConverter.SingleToUInt32Bits(hit.TCollision));writer.Write(hit.HtsA);writer.Write(hit.HtsB);}
    string orderedHitSha256=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(rawHits.ToArray()));
    Console.WriteLine(JsonSerializer.Serialize(new{iterations,pairs,hits,geometricPairTests=detector.GeometricPairTests,orderedHitSha256,nsPerStep=sw.Elapsed.TotalNanoseconds/iterations,allocatedBytes=allocated}));return;
}
var output=new StringBuilder();int step=0;
foreach(var s in script.GetProperty("steps").EnumerateArray())
{
    var c=s.GetProperty("colliders").EnumerateArray().Select((v,i)=>Oracle.Collider(v,hulls,i)).ToArray();
    Oracle.Duration=Oracle.Float(s.GetProperty("dt"));
    foreach(var item in c)item.SetStep(0,Oracle.Duration);
    string f=s.GetProperty("filter").GetString()!;output.Append(Oracle.Dump(step++,f,c,f,true));
}
Console.Write(output.ToString());
sealed class Site:IIgcSite { }
static class World
{
    public static Mission MissionWithSectors(int count)
    {
        var raw=new byte[1760+268];BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(6*4),60);
        for(int k=0;k<25;k++)BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(1760+160+4*k),1);
        var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=raw,BodyLength=raw.Length,BytesConsumed=raw.Length,
            Records=[new(IgcObjectType.Constants,1760,0),new(IgcObjectType.Civilization,268,1760)]});
        var sectors=Enumerable.Range(0,count).Select(k=>new DataClusterIGC(1,[0,0,1],0,0,0,(short)k,0,0,"Synthetic","","",0,0,0,true,false)).ToArray();
        var mission=Mission.Assemble(core,MissionMap.FromLists(sectors,[],[],[]),[new(0,"Synthetic",0),new(1,"Synthetic",0)],new Site());
        mission.Stage=MissionStage.Started;foreach(var sector in mission.Sectors)sector.Active=true;return mission;
    }
}
sealed class Live:ITickPhaseObserver
{
    public int Tick;
    public float? ExpandedRadius;
    readonly StringBuilder output=new();
    public void Phase(byte stage,Mission mission,Sector? sector)
    {
        if(stage!=HashStages.Model||sector is null)return;
        double motion=(double)typeof(Sector).GetField("_nativeMotionTime",Oracle.Private)!.GetValue(sector)!;
        float dt=(float)(sector.LastUpdate-motion);Oracle.Duration=dt;
        var d=(CollisionDetector)typeof(Sector).GetMethod("BuildNativeColliders",Oracle.Private)!.Invoke(sector,null)!;
        if(d.Colliders.Count>=2 || dt<=0)foreach(var c in d.Colliders)c.SetStep(0,dt);
        output.Append(Oracle.Dump(Tick,$"native.{sector.Id}",d.Colliders,"native",true,false,true));
        if(ExpandedRadius is { } radius)
        {
            // Additional positive-radius probe of the SAME live-sourced swept
            // poses. It never changes a live ship or enters contact resolution.
            var expanded=d.Colliders.Select(c=>new Collider(c.Data,c.Position,c.Velocity,c.Orientation,null,radius,c.IsStatic){Ordinal=c.Ordinal}).ToArray();
            foreach(var c in expanded)c.SetStep(0,dt);
            output.Append(Oracle.Dump(Tick,$"radius32.{sector.Id}",expanded,"native",true,false,true));
        }
    }
    public static string Run(JsonElement s)
    {
        var mission=World.MissionWithSectors(s.GetProperty("sectors").GetInt32());mission.NativeShipPhasesEnabled=true;mission.NativeCollisionQueueEnabled=true;
        var observer=new Live{ExpandedRadius=s.TryGetProperty("expandedRadius",out var radius)?Oracle.Float(radius):null};mission.PhaseObserver=observer;var byId=new Dictionary<ulong,Ship>();
        foreach(var v in s.GetProperty("models").EnumerateArray())
        {
            ulong id=v.GetProperty("id").GetUInt64();var a=v.GetProperty("initial").EnumerateArray().Select(Oracle.Float).ToArray();
            var o=new Orientation();o.SetBasis(a[6],a[7],a[8],a[9],a[10],a[11],a[12],a[13],a[14]);
            var ship=new Ship((short)id,DataHullTypeIGC.Decode(Convert.FromHexString(v.GetProperty("hull").GetString()!)),new(a[0],a[1],a[2]),new(a[3],a[4],a[5]),o);
            for(int k=0;k<3;k++)ship.SetTurnRate(k,a[15+k]);mission.PlaceShip(ship,mission.Sectors[v.GetProperty("sector").GetInt32()]);byId[id]=ship;Oracle.Ids[ship]=id;
        }
        double now=0;var tidi=new TimeDilationController(new(.05));
        foreach(var t in s.GetProperty("ticks").EnumerateArray())
        {
            foreach(var c in t.GetProperty("controls").EnumerateArray())
            {
                var ship=byId[c.GetProperty("id").GetUInt64()];var a=c.GetProperty("values").EnumerateArray().Select(Oracle.Float).ToArray();ship.Controls=new(a[0],a[1],a[2],a[3]);ship.StateM=c.GetProperty("state").GetInt32();
            }
            now+=Oracle.Time(t.GetProperty("dt"))*tidi.Scale;mission.Update(now);tidi.Observe(Oracle.Time(t.GetProperty("cost")),Oracle.Time(t.GetProperty("wall")));observer.Tick++;
        }
        return observer.output.ToString();
    }
}

static class SimplexProbe
{
    delegate int Johnson(int n,Span<Vector3> p,out Vector3 cp,Span<int> indices);
    static readonly Johnson Solve=(Johnson)typeof(NarrowPhase).GetMethod("Johnson",BindingFlags.Static|BindingFlags.NonPublic)!.CreateDelegate(typeof(Johnson));
    public static string Run(JsonElement script)
    {
        var s=new StringBuilder();int step=0;
        foreach(var v in script.GetProperty("steps").EnumerateArray())
        {
            var p=new Vector3[4];int n=v.GetProperty("points").GetArrayLength();int k=0;foreach(var x in v.GetProperty("points").EnumerateArray())p[k++]=Oracle.Vector(x);
            var ids=new int[3];int count=Solve(n,p,out var cp,ids);
            s.Append($"{step++}|johnson|simplex|{count}|{BitConverter.SingleToUInt32Bits(cp.X):x8}|{BitConverter.SingleToUInt32Bits(cp.Y):x8}|{BitConverter.SingleToUInt32Bits(cp.Z):x8}");
            if(count<4)for(int i=0;i<count;i++)s.Append($"|{ids[i]}");s.Append('\n');
        }
        return s.ToString();
    }
}
