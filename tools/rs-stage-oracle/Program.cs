// Independent oracle: actual Core Mission/Sector/Ship/TimeDilationController
// execute from scratch instrumentation. No C# reimplementation of stage order.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

if (args[0] == "controls")
{
    var frames=JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[1]))!;
    Console.WriteLine(JsonSerializer.Serialize(frames.Select(hex => {
        var u=ShipUpdate.Decode(Convert.FromHexString(hex)).Payload;
        return new { controls = new[] { Bits(u.Controls.Yaw),Bits(u.Controls.Pitch),Bits(u.Controls.Roll),Bits(u.Controls.Throttle) }, state = u.StateM };
    })));
    return;
}
var script=JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
var h=new Harness(script);
if(args.Length>1 && args[1]=="bench")
{
    int iterations=int.Parse(args[2]); h.Benchmark(iterations); return;
}
h.Run();
static uint Bits(float x)=>BitConverter.SingleToUInt32Bits(x);

sealed class Marker(short id) : Model(id,Vector3.Zero)
{
    protected override void OnUpdate(double now,double dt) { }
}
sealed class Site : IIgcSite
{
    public Action<string,Sector?,int,double,double>? Handler;
    public void SideUpdated(ISideIgc side,double now)=>Handler?.Invoke("side",null,((Side)side).Id,now,0);
    public void KillShipEvent(double now,IShipIgc ship,IModelIgc? launcher,float amount,Vector3 p1,Vector3 p2)
        =>Handler?.Invoke("oxygen",((Ship)ship).Sector,((Ship)ship).Id,now,0);
    public void ClusterUpdateEvent(IClusterIgc sector)=>Handler?.Invoke("clusterCallback",(Sector)sector,-1,((Sector)sector).LastUpdate,0);
}
sealed class Harness
{
    readonly JsonElement script;
    readonly Mission mission;
    readonly TimeDilationController tidi=new(new(.05));
    readonly List<Model> models=[];
    readonly Dictionary<int,Model> byId=[];
    readonly List<(JsonElement Spec,bool Fired)> hooks=[];
    readonly StringBuilder output=new();
    readonly Site site=new();
    int tick;
    double now;
    bool enabled=true, tracing=true;
    static double Time(JsonElement e,string key,double fallback=0)=>e.TryGetProperty(key,out var v) ? BitConverter.UInt64BitsToDouble(ulong.Parse(v.GetString()!,NumberStyles.HexNumber)) : fallback;
    static float Float(JsonElement e)=>BitConverter.UInt32BitsToSingle(e.GetUInt32());
    static ulong B(double v)=>BitConverter.DoubleToUInt64Bits(v);
    static MissionStage Stage(string? name)=>name switch {"starting"=>MissionStage.Starting,"over"=>MissionStage.Over,"notStarted"=>MissionStage.NotStarted,_=>MissionStage.Started};
    public Harness(JsonElement script)
    {
        this.script=script;
        var raw=new byte[1760+268];
        BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(6*4),60);
        for(int k=0;k<25;k++)BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(1760+160+4*k),1);
        var core=StaticCore.Load(new IgcFile { Wrapper=IgcWrapper.VersionAndDataSize, Version=1,Body=raw,BodyLength=raw.Length,BytesConsumed=raw.Length,
            Records=[new(IgcObjectType.Constants,1760,0),new(IgcObjectType.Civilization,268,1760)] });
        var sectors=Enumerable.Range(0,script.GetProperty("sectors").GetInt32()).Select(k=>new DataClusterIGC(1,[0,0,1],0,0,0,(short)k,0,0,"Synthetic","","",0,0,0,true,false)).ToArray();
        mission=Mission.Assemble(core,MissionMap.FromLists(sectors,[],[],[]),script.GetProperty("sides").EnumerateArray().Select(id=>new SideSpec((short)id.GetInt32(),"Synthetic",0)).ToArray(),site);
        mission.Stage=MissionStage.Started;
        mission.NativeShipPhasesEnabled=script.GetProperty("native").GetBoolean();
        mission.NativeCollisionQueueEnabled=script.GetProperty("queue").GetBoolean();
        foreach(var s in mission.Sectors)s.Active=true;
        if(script.TryGetProperty("nextPayday",out _))typeof(Mission).GetProperty("NextPaydayTime",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(mission,Time(script,"nextPayday"));
        if(script.TryGetProperty("countdown",out _))mission.CountdownDuration=Time(script,"countdown");
        mission.CountdownStart=Time(script,"countdownStart");
        foreach(var m in script.GetProperty("models").EnumerateArray())Spawn(m);
        foreach(var t in script.GetProperty("timers").EnumerateArray())StageProbe.Schedule(mission.Sectors[t.GetProperty("sector").GetInt32()],Time(t,"time"),(short)t.GetProperty("token").GetInt32());
        hooks.AddRange(script.GetProperty("hooks").EnumerateArray().Select(e=>(e,false)));
        StageProbe.Handler=Emit; site.Handler=Emit;
    }
    void Spawn(JsonElement m)
    {
        short id=(short)m.GetProperty("id").GetInt32(); int si=m.GetProperty("sector").GetInt32(); Model model;
        if(m.TryGetProperty("hull",out var hull))
        {
            var a=m.GetProperty("initial").EnumerateArray().Select(Float).ToArray();
            var o=new Orientation();o.SetBasis(a[6],a[7],a[8],a[9],a[10],a[11],a[12],a[13],a[14]);
            var s=new Ship(id,DataHullTypeIGC.Decode(Convert.FromHexString(hull.GetString()!)),new(a[0],a[1],a[2]),new(a[3],a[4],a[5]),o);
            for(int k=0;k<3;k++)s.SetTurnRate(k,a[15+k]);
            mission.PlaceShip(s,mission.Sectors[si]);
            model=s;
        }
        else {model=new Marker(id);mission.Sectors[si].Add(model);}
        if(m.TryGetProperty("clock",out _))model.InitClock(Time(m,"clock"));
        else if(model is not Ship)model.InitClock(mission.LastUpdate);
        if(model is Ship flags)
        {
            if(m.TryGetProperty("oxygen",out _))typeof(Ship).GetProperty("LifepodTimeToDie")!.SetValue(flags,Time(m,"oxygen"));
            if(m.TryGetProperty("docked",out var docked)&&docked.GetBoolean())flags.StationId=99;
            if(m.TryGetProperty("parent",out var parent))flags.ParentShip=(Ship)byId[parent.GetInt32()];
            if(m.TryGetProperty("dead",out var dead)&&dead.GetBoolean())typeof(Ship).GetField("_fraction",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(flags,0f);
        }
        models.Add(model);byId[id]=model;
    }
    void Emit(string stage,Sector? sector,int id,double time,double delta)
    {
        if(tracing)output.Append($"{tick}|{stage}|{sector?.Id ?? -1}|{id}|{B(time):x16}|{B(delta):x16}\n");
        for(int k=0;k<hooks.Count;k++)
        {
            var (s,fired)=hooks[k];
            if(fired || s.GetProperty("tick").GetInt32()!=tick || s.GetProperty("stage").GetString()!=stage || s.GetProperty("sector").GetInt32()!=(sector?.Id??-1) || s.GetProperty("object").GetInt32()!=id)continue;
            hooks[k]=(s,true); // synchronous callbacks may nest
            string op=s.GetProperty("op").GetString()!;
            Model? target=s.TryGetProperty("target",out var t)?byId.GetValueOrDefault(t.GetInt32()):null;
            int callbackId=target?.Id ?? (s.TryGetProperty("token",out var token)?token.GetInt32():s.TryGetProperty("model",out var spec)?spec.GetProperty("id").GetInt32():id);
            if(tracing)output.Append($"{tick}|callback.{op}|{sector?.Id ?? -1}|{callbackId}|{B(time):x16}|{B(delta):x16}\n");
            switch(op)
            {
                case "remove": sector!.Remove(target!);break;
                case "add": sector!.Add(target!);break;
                case "move":
                    sector!.Remove(target!);var dest=mission.Sectors[s.GetProperty("to").GetInt32()];
                    if(target is Ship ship)ship.Sector=dest;dest.Add(target!);break;
                case "spawn":Spawn(s.GetProperty("model"));break;
                case "stop":StageProbe.StoppedShips.Add((Ship)target!);break;
                case "unstop":StageProbe.StoppedShips.Remove((Ship)target!);break;
                case "clock":target!.InitClock(Time(s,"time"));break;
                case "schedule":StageProbe.Schedule(sector!,Time(s,"time"),(short)s.GetProperty("token").GetInt32());break;
                case "stage":mission.Stage=Stage(s.GetProperty("value").GetString());break;
                case "active":sector!.Active=s.GetProperty("value").GetBoolean();break;
                case "nest":sector!.Update(Time(s,"time"));break;
                default:throw new InvalidOperationException(op);
            }
        }
    }
    void Tick(JsonElement t)
    {
        StageProbe.StoppedShips.Clear();
        if(t.TryGetProperty("countdown",out _))mission.CountdownDuration=Time(t,"countdown");
        if(t.TryGetProperty("countdownStart",out _))mission.CountdownStart=Time(t,"countdownStart");
        if(t.TryGetProperty("native",out var native))mission.NativeShipPhasesEnabled=native.GetBoolean();
        if(t.TryGetProperty("queue",out var queue))mission.NativeCollisionQueueEnabled=queue.GetBoolean();
        if(t.TryGetProperty("stage",out var stage))mission.Stage=Stage(stage.GetString());
        if(t.TryGetProperty("tidi",out var en))enabled=en.GetBoolean();
        if(t.TryGetProperty("manual",out _))tidi.SetManual(Time(t,"manual"));
        if(t.TryGetProperty("clear",out _))tidi.ClearManual();
        if(t.TryGetProperty("controls",out var cs))foreach(var c in cs.EnumerateArray())
        {
            var s=(Ship)byId[c.GetProperty("id").GetInt32()];
            var a=c.GetProperty("values").EnumerateArray().Select(Float).ToArray();
            s.Controls=new(a[0],a[1],a[2],a[3]);s.StateM=c.GetProperty("state").GetInt32();
        }
        bool pause=t.TryGetProperty("pause",out var p)&&p.GetBoolean();
        string outcome="ok";
        if(!pause)
        {
            now+=Time(t,"dt",.05)*(enabled?tidi.Scale:1);
            try{mission.Update(now);}
            catch(InvalidOperationException ex) when(ex.Message.StartsWith("mission clock moved backwards",StringComparison.Ordinal)){outcome="backwards";}
            catch(InvalidOperationException ex) when(ex.Message.StartsWith("cannot advance",StringComparison.Ordinal)){outcome="tenMinutes";}
            if(enabled)tidi.Observe(Time(t,"cost",.02),Time(t,"wall",.05));
        }
        else Emit("paused",null,-1,now,0);
        if(!tracing)return;
        output.Append($"{tick}|clock|-1|-1|{B(now):x16}|{B(mission.LastUpdate):x16}|{B(tidi.Scale):x16}|{B(tidi.SmoothedCost):x16}|{(tidi.Engaged?1:0)}|{(tidi.ManualOverride?1:0)}|{B((double)typeof(Mission).GetProperty("NextPaydayTime",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(mission)!):x16}|{outcome}\n");
        foreach(var s in mission.Sectors)
        {
            output.Append($"{tick}|sectorState|{s.Id}|-1|{B(s.LastUpdate):x16}|{s.UpdateCount}|{(s.ClusterUpdateDue?1:0)}|");
            output.AppendJoin(',',s.Models.Select(m=>m.Id));output.Append('\n');
        }
        foreach(var m in models)
        {
            int si=mission.Sectors.FirstOrDefault(s=>s.Models.Contains(m))?.Id??-1;
            output.Append($"{tick}|state|{si}|{m.Id}|{B(m.LastUpdate):x16}");
            void F(float x)=>output.Append($"|{BitConverter.SingleToUInt32Bits(x):x8}");
            void V(Vector3 v){F(v.X);F(v.Y);F(v.Z);}
            V(m.Position);
            if(m is Ship s){V(s.Velocity);V(s.Orientation.GetRight());V(s.Orientation.GetUp());V(s.Orientation.GetBackward());foreach(float rate in s.TurnRates)F(rate);}
            output.Append('\n');
        }
    }
    public void Run()
    {
        foreach(var t in script.GetProperty("ticks").EnumerateArray()){Tick(t);tick++;}
        if(hooks.Any(h=>!h.Fired))throw new InvalidOperationException("script callback never executed");
        Console.Write(output);
    }
    public void Benchmark(int iterations)
    {
        tracing=false;hooks.Clear();var t=script.GetProperty("ticks")[0];
        // Resolve script fields before timing: only the real stage/clock loop
        // belongs inside the measurement, not JSON or hexadecimal parsing.
        double period=Time(t,"dt",.05),cost=Time(t,"cost",.02),wall=Time(t,"wall",.05);
        void Step(){now+=period*tidi.Scale;mission.Update(now);tidi.Observe(cost,wall);tick++;}
        for(int k=0;k<1000;k++)Step();
        long before=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();
        for(int k=0;k<iterations;k++)Step();
        double ns=Stopwatch.GetElapsedTime(start).TotalNanoseconds/iterations;
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine(JsonSerializer.Serialize(new{sectors=mission.Sectors.Count,ships=models.Count,iterations,nsPerTick=ns,allocatedBytes=allocated}));
    }
}
