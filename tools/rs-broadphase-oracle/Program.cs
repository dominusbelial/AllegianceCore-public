// The oracle executes original Core Collider, BroadPhase and Sector formation.
// Only legacy resolver calls to later-session Detect/dispatch are stubbed in
// scratch. The pristine project compiles this driver against unchanged Core.
using System.Buffers.Binary;
using System.Collections;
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
var script=JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
if(script.GetProperty("mode").GetString()=="live"){Console.Write(Live.Run(script));return;}
var hulls=script.GetProperty("hulls").EnumerateArray().Select(v=>CvhReader.Parse(v.GetString()!)).ToArray();
bool control=args.Length>1&&args[1]=="control";
if(args.Length>1&&args[1] is "bench" or "digest")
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
    int iterations=int.Parse(args[2]);long total=0;
    for(int k=0;k<100;k++)total+=BroadPhase.OverlappingPairs(c,f).Count();
    var sw=new Stopwatch();long before=GC.GetAllocatedBytesForCurrentThread();sw.Start();total=0;
    for(int k=0;k<iterations;k++)total+=BroadPhase.OverlappingPairs(c,f).Count();sw.Stop();long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
    Console.WriteLine(JsonSerializer.Serialize(new{iterations,colliders=c.Length,totalPairs=total,nsPerStep=sw.Elapsed.TotalNanoseconds/Math.Max(1,iterations),allocatedBytes=allocated}));return;
}
var output=new StringBuilder();int step=0;
foreach(var s in script.GetProperty("steps").EnumerateArray())
{
    if(script.GetProperty("mode").GetString()=="colliders")
    {
        var c=s.GetProperty("colliders").EnumerateArray().Select((v,i)=>Oracle.Collider(v,hulls,i)).ToArray();
        foreach(var item in c)item.SetStep(s.TryGetProperty("start",out var start)?Oracle.Float(start):0,Oracle.Float(s.GetProperty("dt")));
        string f=s.GetProperty("filter").GetString()!;output.Append(Oracle.Dump(step,f,c,f,true,control));
    }
    else foreach(var p in s.GetProperty("passes").EnumerateArray())
    {
        string pass=p.GetString()!;var world=new World(s,hulls);float dt=Oracle.Float(s.GetProperty("dt"));
        if(pass=="native")
        {
            var d=world.Native();if(d.Colliders.Count>=2 || dt<=0)foreach(var c in d.Colliders)c.SetStep(0,dt);
            output.Append(Oracle.Dump(step,pass,d.Colliders,pass,true,control,true));
        }
        else
        {
            string result=Oracle.Dump(step,pass,[],pass,false,control,true);
#if !PRISTINE
            BroadphaseProbe.Handler=(d,enabled)=>result=Oracle.Dump(step,pass,d.Colliders,pass,enabled,control,true);
#endif
            string method=pass switch {"combat"=>"ResolveCombatCollisions","asteroid"=>"ResolveShipAsteroidCollisions","ship"=>"ResolveShipShipCollisions",_=>"ResolveShipStationCollisions"};
            typeof(Sector).GetMethod(method,Oracle.Private)!.Invoke(world.Sector,[0.0,dt]);
#if PRISTINE
            if(!control)throw new InvalidOperationException("Pristine legacy mode is a scalar-table control only; use actual native formation for full pairs.");
            var detector=(CollisionDetector?)typeof(Sector).GetField("_collisionDetector",Oracle.Private)!.GetValue(world.Sector);
            if(detector is not null)
            {
                var pool=(List<Collider>)typeof(CollisionDetector).GetField("_pool",Oracle.Private)!.GetValue(detector)!;
                int count=(int)typeof(CollisionDetector).GetField("_poolCursor",Oracle.Private)!.GetValue(detector)!;
                result=Oracle.Dump(step,pass,pool.Take(count).ToArray(),pass,true,true);
            }
#endif
            output.Append(result);
        }
    }
    step++;
}
Console.Write(output.ToString());

sealed class Marker(short id,Vector3 position):Model(id,position)
{protected override void OnUpdate(double now,double dt){}}
sealed class Site:IIgcSite { }
sealed class World
{
    public Mission Mission {get;}
    public Sector Sector=>Mission.Sectors[0];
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
    static void Set(object o,string name,object? value)=>o.GetType().GetProperty(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(o,value);
    static void Field(object o,string name,object? value)=>o.GetType().GetField(name,Oracle.Private)!.SetValue(o,value);
    public World(JsonElement s,CvhFile[] hulls)
    {
        Mission=MissionWithSectors(2);var sector=Sector;
        sector.CollisionHulls=new CollisionHullCache(name=>name.StartsWith("h",StringComparison.Ordinal)?hulls[int.Parse(name[1..])]:null);
        double nativeTime=s.TryGetProperty("nativeTime",out var nt)?Oracle.Time(nt):0;
        Field(sector,"_nativeMotionTime",nativeTime);
        var starts=new Dictionary<Model,double>();Field(sector,"_nativeMovementStarts",starts);
        var byId=new Dictionary<ulong,Model>();
        foreach(var v in s.GetProperty("models").EnumerateArray())
        {
            ulong id=v.GetProperty("id").GetUInt64();int kind=Oracle.Kind(v.GetProperty("kind"));var position=Oracle.Vector(v.GetProperty("position"));var velocity=Oracle.Vector(v.GetProperty("velocity"));float size=Oracle.Float(v.GetProperty("size"));
            string name=v.TryGetProperty("hull",out var h)?"h"+h.GetInt32():"missing";
            Model model;
            if(v.TryGetProperty("duplicate",out var duplicate)){sector.Add(byId[duplicate.GetUInt64()]);continue;}
            switch(kind)
            {
                case 1:
                    var hull=DataHullTypeIGC.Decode(new byte[DataHullTypeIGC.Size]) with {Length=size,ModelName=name,Mass=535};
                    var ship=new Ship((short)id,hull,position,velocity,Oracle.Orientation(v));Mission.PlaceShip(ship,sector);model=ship;
                    if(Oracle.Flag(v,"docked"))ship.StationId=99;
                    if(Oracle.Flag(v,"parent"))Set(ship,"ParentShip",ship);
                    if(Oracle.No(v,"mission"))Set(ship,"Mission",null);
                    if(Oracle.No(v,"inSector"))Set(ship,"Sector",Mission.Sectors[1]);
                    if(v.TryGetProperty("cachedHull",out var cached))ship.Hull=hulls[cached.GetInt32()];
                    if(Oracle.Flag(v,"rescue"))((IList)typeof(Sector).GetField("_pendingRescues",Oracle.Private)!.GetValue(sector)!).Add((ship,ship));
                    break;
                case 2:model=new Projectile((short)id,sector,DataProjectileTypeIGC.Decode(new byte[DataProjectileTypeIGC.Size]) with{Radius=size,Lifespan=1000},position,velocity,new(0,0,-1),0);sector.Add(model);break;
                case 3:model=new Missile((short)id,sector,DataMissileTypeIGC.Decode(new byte[DataMissileTypeIGC.Size]) with{Radius=size,Lifespan=1000},position,velocity,new(0,0,-1),0);sector.Add(model);break;
                case 4:model=new Probe((short)id,sector,DataProbeTypeIGC.Decode(new byte[DataProbeTypeIGC.Size]) with{Radius=size,Lifespan=1000,DtRipcord=-1},position,0,null);sector.Add(model);break;
                case 5:model=new Mine((short)id,sector,DataMineTypeIGC.Decode(new byte[DataMineTypeIGC.Size]) with{MineRadius=size,Lifespan=1000},position,0);sector.Add(model);break;
                case 6:model=new Treasure((short)id,sector,new([position.X,position.Y,position.Z],[velocity.X,velocity.Y,velocity.Z],1000,0,(short)id,0,0,0,TreasureCode.Cash,true),0);sector.Add(model);break;
                default:model=new Marker((short)id,position);sector.Add(model);break;
            }
            Oracle.Ids[model]=id;byId[id]=model;
            starts[model]=v.TryGetProperty("movementStart",out var st)?Oracle.Time(st):0;
            if(Oracle.No(v,"member"))((IDictionary)typeof(Sector).GetField("_modelMembership",Oracle.Private)!.GetValue(sector)!).Remove(model);
            if(Oracle.Flag(v,"dead"))
            {
                if(model is Ship or Probe)Field(model,"_fraction",0f);
                else if(model is Missile)Set(model,"Fraction",0f);
            }
        }
        if(s.TryGetProperty("ops",out var ops))foreach(var op in ops.EnumerateArray())
        {
            var model=byId[op.GetProperty("id").GetUInt64()];
            if(op.GetProperty("op").GetString()=="remove")sector.Remove(model);else sector.Add(model);
        }
        foreach(var v in s.GetProperty("rocks").EnumerateArray())
        {
            ulong id=v.GetProperty("id").GetUInt64();var p=Oracle.Vector(v.GetProperty("position"));
            var data=DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with{Position=Oracle.No(v,"validPosition")?[]:[p.X,p.Y,p.Z],Radius=(short)Oracle.Float(v.GetProperty("size")),AsteroidId=(short)id,ModelName=v.TryGetProperty("hull",out var h)?"h"+h.GetInt32():"missing",HitPoints=100};
            var rock=new Asteroid(data);if(Oracle.Flag(v,"dead"))Field(rock,"_fraction",0f);
            ((IList)typeof(Sector).GetField("_mineable",Oracle.Private)!.GetValue(sector)!).Add(rock);Oracle.Ids[rock]=id;
        }
        foreach(var v in s.GetProperty("stations").EnumerateArray())
        {
            ulong id=v.GetProperty("id").GetUInt64();var p=Oracle.Vector(v.GetProperty("position"));
            var station=new Station(DataStationIGC.Decode(new byte[DataStationIGC.Size]) with{Position=Oracle.No(v,"validPosition")?[]:[p.X,p.Y,p.Z],StationId=(short)id},
                DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size]) with{Radius=Oracle.Float(v.GetProperty("size")),ModelName=v.TryGetProperty("hull",out var h)?"h"+h.GetInt32():"missing"});
            if(Oracle.Flag(v,"dead"))Set(station,"ArmorFraction",0f);
            ((IList)typeof(Sector).GetField("_stationRuntimes",Oracle.Private)!.GetValue(sector)!).Add(station);Oracle.Ids[station]=id;
        }
    }
    public CollisionDetector Native()=>(CollisionDetector)typeof(Sector).GetMethod("BuildNativeColliders",Oracle.Private)!.Invoke(Sector,null)!;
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
        float dt=(float)(sector.LastUpdate-motion);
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
