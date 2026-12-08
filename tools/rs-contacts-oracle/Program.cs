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
if(script.GetProperty("mode").GetString()=="separate")
{
    var hulls=script.GetProperty("hulls").EnumerateArray().Select(v=>CvhReader.Parse(v.GetString()!)).ToArray();int index=0;
    foreach(var step in script.GetProperty("steps").EnumerateArray())
    {
        var a=Oracle.Collider(step.GetProperty("a"),hulls,0);var b=Oracle.Collider(step.GetProperty("b"),hulls,1);var random=new FixedRandom();
        var sep=Separate.SeparateColliders(a,b,Oracle.Float(step.GetProperty("dt")),step.GetProperty("equal").GetBoolean(),step.GetProperty("ha").GetInt32(),step.GetProperty("hb").GetInt32(),random:random);
        Console.Write($"{index++}|direct|separate"+Oracle.Bits(sep.Position1)+Oracle.Bits(sep.Position2)+Oracle.Bits(sep.Normal)+$"|{random.Index}\n");
    }
    return;
}
if(args.Length>1 && args[1]=="bench")
{
    var step=script.GetProperty("steps")[0];var traceBench=new Trace{Enabled=false};var world=new World(step,traceBench,script);world.Mission.CollisionResolved=null;
    var sector=world.Mission.Sectors[0];var ships=world.Objects.Where(v=>v.Body is Ship).Select(v=>(Ship)v.Body).ToArray();var positions=ships.Select(v=>v.Position).ToArray();var velocities=ships.Select(v=>v.Velocity).ToArray();
    bool native=step.GetProperty("native").GetBoolean();world.Mission.NativeCollisionQueueEnabled=native;float dt=Oracle.Float(step.GetProperty("dt"));
    var queue=(Action<double,float>)typeof(Sector).GetMethod("ResolveNativeCollisionQueue",Oracle.Private)!.CreateDelegate(typeof(Action<double,float>),sector);
    var asteroid=(Action<double,float>)typeof(Sector).GetMethod("ResolveShipAsteroidCollisions",Oracle.Private)!.CreateDelegate(typeof(Action<double,float>),sector);
    var ship=(Action<double,float>)typeof(Sector).GetMethod("ResolveShipShipCollisions",Oracle.Private)!.CreateDelegate(typeof(Action<double,float>),sector);
    var station=(Action<double,float>)typeof(Sector).GetMethod("ResolveShipStationCollisions",Oracle.Private)!.CreateDelegate(typeof(Action<double,float>),sector);
    var complete=(Action<double>)typeof(Sector).GetMethod("CompleteNativeMovement",Oracle.Private)!.CreateDelegate(typeof(Action<double>),sector);
    void Solve(){for(int j=0;j<ships.Length;j++){ships[j].Position=positions[j];ships[j].Velocity=velocities[j];}if(native){World.Field(sector,"_nativeMotionTime",0d);queue(dt,dt);complete(dt);}else{asteroid(dt,dt);ship(dt,dt);station(dt,dt);}}
    for(int i=0;i<20;i++)Solve();int iterations=int.Parse(args[2]);long before=GC.GetAllocatedBytesForCurrentThread();long startTicks=Stopwatch.GetTimestamp();
    for(int i=0;i<iterations;i++)Solve();double ns=(Stopwatch.GetTimestamp()-startTicks)*(1e9/Stopwatch.Frequency);long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
    using var stream=new MemoryStream();using(var writer=new BinaryWriter(stream,Encoding.UTF8,true))foreach(var item in world.Objects){var value=item.Body is Ship x?(x.Position,x.Velocity):item.Body is Asteroid a?(new Vector3(a.Data.Position[0],a.Data.Position[1],a.Data.Position[2]),Vector3.Zero):(((Station)item.Body).Center,Vector3.Zero);foreach(float f in new[]{value.Item1.X,value.Item1.Y,value.Item1.Z,value.Item2.X,value.Item2.Y,value.Item2.Z})writer.Write(BitConverter.SingleToUInt32Bits(f));}
    Console.WriteLine(JsonSerializer.Serialize(new{iterations,nsPerStep=ns/iterations,allocatedBytes=allocated,positionsSha256=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream.ToArray()))}));return;
}
var trace=new Trace();int stepIndex=0;
foreach(var s in script.GetProperty("steps").EnumerateArray())
{
    trace.Step=stepIndex++;trace.Label=s.GetProperty("name").GetString()!;
    var world=new World(s,trace,script);var sec=world.Mission.Sectors[0];
    double start=s.TryGetProperty("start",out var st)?Oracle.Time(st):0;
    float dt=Oracle.Float(s.GetProperty("dt"));double now=start+dt;
    bool native=s.GetProperty("native").GetBoolean();world.Mission.NativeCollisionQueueEnabled=native;
    if(native) {World.Field(sec,"_nativeMotionTime",start);World.Call(sec,"ResolveNativeCollisionQueue",now,dt);World.Call(sec,"CompleteNativeMovement",now);}
    else {World.Call(sec,"ResolveShipAsteroidCollisions",now,dt);World.Call(sec,"ResolveShipShipCollisions",now,dt);World.Call(sec,"ResolveShipStationCollisions",now,dt);}
    foreach(var (id,obj) in world.Objects)trace.State(id,obj);
}
Console.Write(trace.Output.ToString());
sealed class FixedRandom:Random
{
    public int Index;
    public override double NextDouble()=> (Index++%2)==0?0.25:0.625;
}
sealed class Site(Trace trace):IIgcSite
{
    public void CollisionEvent(Ship party1,Ship? party2,short sectorId,Vector3 point,float intensity1,float intensity2) =>trace.Collision(party1,party2,point,intensity1,intensity2);
}
sealed class Trace
{
    public bool Enabled=true;public int Step;public string Label="";public StringBuilder Output=new();
    object? a=null,b=null;double time=0;float relative=0;Vector3 normal=default,pa=default,pb=default,va=default,vb=default;
#if !PRISTINE
    int resolved=0;
#endif
    string Prefix(string kind)=>$"{Step}|{Label}|{kind}";
    static string F(float v)=>$"{BitConverter.SingleToUInt32Bits(v):x8}";
    public void Install(Mission mission)
    {
#if !PRISTINE
        ContactProbe.Begin=(now,ev)=>{time=now;relative=ev.TCollision;a=ev.A.Data;b=ev.B.Data;normal=pa=pb=va=vb=Vector3.Zero;resolved=0;Emit("contact");};
        ContactProbe.Separation=(ac,bc,s)=>{a=ac.Data;b=bc.Data;normal=s.Normal;pa=s.Position1;pb=s.Position2;va=((Ship)a!).Velocity;vb=b is Ship ship?ship.Velocity:Vector3.Zero;Emit("separation");};
        ContactProbe.Debounced=()=>Emit("debounced");
        ContactProbe.Damage=(first,amount)=>Emit("damage",first?amount:0,first?0:amount);
#endif
        mission.CollisionResolved=c=>{
            Output.Append(Prefix("control")+$"|resolved|{Oracle.Id(c.Ship)}|{Oracle.Id(c.Other)}"+Oracle.Bits(c.SeparatedPosition)+Oracle.Bits(c.NewVelocity)+"\n");
#if !PRISTINE
            if(b is Ship){if(resolved++==0){va=c.NewVelocity;}else{vb=c.NewVelocity;Emit("resolved");}}
            else{va=c.NewVelocity;Emit("resolved");}
#endif
        };
    }
    public void Emit(string kind,float amount1=0,float amount2=0)
    {
        if(!Enabled)return;
        Output.Append(Prefix(kind)+$"|{Oracle.Id(a)}|{Oracle.Id(b)}|{BitConverter.DoubleToUInt64Bits(time):x16}|{F(relative)}"+Oracle.Bits(normal)+Oracle.Bits(pa)+Oracle.Bits(pb)+Oracle.Bits(va)+Oracle.Bits(vb)+$"|{F(amount1)}|{F(amount2)}\n");
    }
    public void Collision(Ship p1,Ship? p2,Vector3 point,float x,float y)
    {
        if(!Enabled)return;
        Output.Append(Prefix("control")+$"|collision|{Oracle.Id(p1)}|{Oracle.Id(p2)}"+Oracle.Bits(point)+$"|{F(x)}|{F(y)}\n");
#if !PRISTINE
        Emit("collision",x,y);
#endif
    }
    public void State(ulong id,object obj)
    {
        Vector3 p,v;
        if(obj is Ship s){p=s.Position;v=s.Velocity;}
        else if(obj is Asteroid a){p=new(a.Data.Position[0],a.Data.Position[1],a.Data.Position[2]);v=Vector3.Zero;}
        else {p=((Station)obj).Center;v=Vector3.Zero;}
        Output.Append(Prefix("state")+$"|{id}"+Oracle.Bits(p)+Oracle.Bits(v)+"\n");
    }
}
sealed class World
{
    public Mission Mission;public List<(ulong Id,object Body)> Objects=[];
    public static void Field(object o,string name,object? v)=>o.GetType().GetField(name,Oracle.Private)!.SetValue(o,v);
    public static object? Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,Oracle.Private)!.Invoke(o,args);
    public static Mission MissionWithSectors(int count,Trace trace)
    {
        var raw=new byte[1760+268];BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(6*4),60);
        for(int k=0;k<25;k++)BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(1760+160+4*k),1);
        var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=raw,BodyLength=raw.Length,BytesConsumed=raw.Length,Records=[new(IgcObjectType.Constants,1760,0),new(IgcObjectType.Civilization,268,1760)]});
        var sectors=Enumerable.Range(0,count).Select(k=>new DataClusterIGC(1,[0,0,1],0,0,0,(short)k,0,0,"Synthetic","","",0,0,0,true,false)).ToArray();
        var mission=Mission.Assemble(core,MissionMap.FromLists(sectors,[],[],[]),[new(0,"Synthetic",0),new(1,"Synthetic",0)],new Site(trace),random:new FixedRandom());
        mission.Stage=MissionStage.Started;foreach(var sector in mission.Sectors)sector.Active=true;trace.Install(mission);return mission;
    }
    public World(JsonElement s,Trace trace,JsonElement script)
    {
        Mission=MissionWithSectors(1,trace);var sector=Mission.Sectors[0];
        var hulls=script.GetProperty("hulls").EnumerateArray().Select(v=>CvhReader.Parse(v.GetString()!)).ToArray();
        sector.CollisionHulls=new CollisionHullCache(name=>name.StartsWith("h",StringComparison.Ordinal)?hulls[int.Parse(name[1..])]:null);
        var starts=new Dictionary<Allegiance.Core.Sim.Model,double>();Field(sector,"_nativeMovementStarts",starts);
        foreach(var v in s.GetProperty("bodies").EnumerateArray())
        {
            ulong id=v.GetProperty("id").GetUInt64();var p=Oracle.Vector(v.GetProperty("position"));var velocity=Oracle.Vector(v.GetProperty("velocity"));float r=Oracle.Float(v.GetProperty("radius"));
            float hp=v.TryGetProperty("hp",out var hitpoints)?Oracle.Float(hitpoints):0;
            string name=v.TryGetProperty("hull",out var hv)?"h"+hv.GetInt32():"missing";
            object obj;
            switch(v.GetProperty("kind").GetString())
            {
                case "ship":
                    var hull=DataHullTypeIGC.Decode(new byte[DataHullTypeIGC.Size]) with{Length=2*r,Mass=Oracle.Float(v.GetProperty("mass")),HitPoints=hp,ModelName=name,HabmCapabilities=Oracle.Flag(v,"lifepod")?DataHullTypeIGC.HabmLifepod:(short)0};
                    var ship=new Ship((short)id,hull,p,velocity,Oracle.Orientation(v));Mission.PlaceShip(ship,sector);ship.SideId=v.TryGetProperty("side",out var side)?side.GetInt16():null;
                    starts[ship]=v.TryGetProperty("movementStart",out var born)?Oracle.Time(born):0;obj=ship;break;
                case "asteroid":
                    var rock=new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with{AsteroidId=(short)id,Position=[p.X,p.Y,p.Z],Radius=(short)r,HitPoints=hp,ModelName=name});rock.Mission=Mission;rock.Sector=sector;((IList)typeof(Sector).GetField("_mineable",Oracle.Private)!.GetValue(sector)!).Add(rock);obj=rock;break;
                default:
                    var station=new Station(DataStationIGC.Decode(new byte[DataStationIGC.Size]) with{StationId=(short)id,Position=[p.X,p.Y,p.Z],SideId=1},DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size]) with{Radius=r,MaxArmorHitPoints=hp,ModelName=name});station.Mission=Mission;((IList)typeof(Sector).GetField("_stationRuntimes",Oracle.Private)!.GetValue(sector)!).Add(station);obj=station;break;
            }
            Objects.Add((id,obj));Oracle.Ids[obj]=id;
        }
    }
}
