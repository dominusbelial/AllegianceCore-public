// RS-H58 independent oracle. UNMODIFIED production Core, Server and embedded
// skirmish preset assembler. Reflection only reaches private production rules
// and supplies deterministic public fixtures; no rule/encoder is reimplemented.
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.SinglePlayer;
using Srv = Allegiance.Server.Server;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var stdout = Console.Out;
Console.SetOut(TextWriter.Null);
try
{
    var input = JsonNode.Parse(File.ReadAllText(args[^1]))!;
    if (args[0] == "aux") stdout.Write(Aux.Run(input).ToJsonString()+"\n");
    else if (args[0] == "codec")
    {
        // Retained embedded-host codec at the existing opaque H16/H53 boundary.
        // Its inputs are the Rust policy's independently computed JSON views.
        var messages = new JsonArray();
        foreach (var node in input.AsArray())
        {
            var briefing = JsonSerializer.Deserialize(node!.ToJsonString(), ResearchBriefingJsonContext.Default.ResearchBriefing)!;
            messages.Add(Convert.ToHexString(FedPacket.Pack([briefing.Encode()])).ToLowerInvariant());
        }
        stdout.Write(messages.ToJsonString() + "\n");
    }
    else
    {
        var rows = new JsonArray();
        foreach (var test in input["cases"]!.AsArray())
        {
            using var fixture = new Fixture(test!);
            if (args[0] == "facts") rows.Add(fixture.Facts());
            else foreach (var row in fixture.Run()) rows.Add(row!.DeepClone());
        }
        stdout.Write(rows.ToJsonString() + "\n");
    }
}
finally { Console.SetOut(stdout); }

sealed class CountRandom(int seed) : Random(seed)
{
    public int Draws;
    public override int Next() { Draws++; return base.Next(); }
    public override int Next(int n) { Draws++; return base.Next(n); }
    public override int Next(int a, int b) { Draws++; return base.Next(a,b); }
    public override double NextDouble() { Draws++; return base.NextDouble(); }
    public override float NextSingle() { Draws++; return base.NextSingle(); }
    public override long NextInt64() { Draws++; return base.NextInt64(); }
    public override long NextInt64(long n) { Draws++; return base.NextInt64(n); }
    public override long NextInt64(long a,long b) { Draws++; return base.NextInt64(a,b); }
    public override void NextBytes(byte[] b) { Draws+=b.Length; base.NextBytes(b); }
    public override void NextBytes(Span<byte> b) { Draws+=b.Length; base.NextBytes(b); }
}
sealed class Fixture : IDisposable
{
    const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    readonly Srv server;
    readonly JsonNode test;
    readonly ServerConfig config;
    readonly Mission mission;
    readonly MissionStage bootStage;
    readonly double? bootStart;
    readonly List<Station> stations;
    readonly CountRandom random = new(58), serverRandom = new(5800);
    readonly JsonArray packets = [];
    readonly List<Ship> ships = [];
    readonly string epoch = "0123456789abcdef0123456789abcdef";
    double now;
    double probeTime;
    readonly Mission incomeProbe;
    readonly long[] observedIncome;
    int winner = -2;
    string reason = "";
    bool registered = true;
    public static object? Get(object o, string name) => o.GetType().GetField(name,F)?.GetValue(o) ?? o.GetType().GetProperty(name,F)?.GetValue(o);
    static void Set(object o, string name, object? value) {
        if (o.GetType().GetField(name,F) is { } field) field.SetValue(o,value);
        else o.GetType().GetProperty(name,F)!.SetValue(o,value);
    }
    object? Call(string name, params object?[] values) => typeof(Srv).GetMethod(name,F)!.Invoke(server,values);
    static bool Bool(JsonNode? n, bool d=false) => n?.GetValue<bool>() ?? d;
    static double Num(JsonNode? n, double d=0) => n?.GetValue<double>() ?? d;
    static string Bits(float x) => BitConverter.SingleToUInt32Bits(x).ToString("x8");
    public Fixture(JsonNode input)
    {
        test = input;
        int sides = input["sides"]?.GetValue<int>() ?? 3;
        config = new ServerConfig {
            Port = 0, ArtPath = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH") ?? "/srv/corpus/Artwork", StaticCore = "PCore001.igc",
            Showcase = input["showcase"]?.Deserialize<ShowcaseConfig>(new JsonSerializerOptions { PropertyNameCaseInsensitive=true }) ?? new(),
            LiveSettings = input["liveSettings"]?.Deserialize<LiveSettingsConfig>(new JsonSerializerOptions { PropertyNameCaseInsensitive=true }) ?? new(),
            Games = [new() { Name="Public policy fixture", Map="XXV_simple.igc", MapGen=new() { Type="SingleRing", Seed=58, PlayerSectorTreasures=0, NeutralSectorTreasures=0 }, Teams=sides,
                CivIds=Enumerable.Range(0,sides).Select(i => i==1 ? 3 : 1).ToArray(),
                SideNames=input["sideNames"]?.Deserialize<string[]>() ?? Enumerable.Range(0,sides).Select(i => $"Side {i}").ToArray(),
                CivSeed=580, InitialMinersPerTeam=0,
                SkirmishPreset=Bool(input["skirmish"]), AllowEmptyTeams=true,
                Goals=new() { TeamKills=32767, GameLengthSeconds=(float)Num(input["duration"]) } }]
        };
        // Research-mode conflict cases are evaluated by the real resolver without
        // booting. The normal corpus uses valid configs; validation has its own arm.
        server = new Srv { SpawnInitialMinersAtBoot=false, AllowSinglePlayerPause=true, RequireLanListeners=Bool(input["lan"]) };
        // LAN listener capability belongs to the owner. Boot the existing host on
        // ephemeral ports normally, then install the requested flag for rule probes.
        // init-only flags are runtime properties and can be fixture-set via reflection.
        Set(server,"<RequireLanListeners>k__BackingField",false);
        server.Boot(config);
        Set(server,"<RequireLanListeners>k__BackingField",Bool(input["lan"]));
        Set(server,"_broadcastPublisher",null);
        mission=server.Missions[0];
        bootStage=mission.Stage;
        var starts=(IDictionary)Get(server,"_startCountdownDeadline")!;
        bootStart=starts.Contains(mission)?(double)starts[mission]!:null;
        mission.Stage=MissionStage.Started;
        mission.IsShowcasePreset=!Bool(input["playerCreated"]) && !Bool(input["lan"]) &&
            (Bool(input["skirmish"]) || config.Showcase.TechMode=="research" || config.Showcase.GoalRotation is not null);
        Set(mission,"ResearchEpoch",epoch);
        mission.CountdownStart=0;
        mission.Random=random;
        Set(server,"_rand",serverRandom);
        // Public synthetic station layout, installed only after production boot.
        foreach (var sector in mission.Sectors) foreach (var station in sector.StationRuntimes.ToArray()) sector.RemoveStation(station);
        short id=100;
        foreach (var side in mission.Sides) {
            int count=side.Id==0 ? 2 : 1;
            for(int i=0;i<count;i++) {
                var type=DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size]) with { StationTypeId=100, SabmCapabilities=DataStationTypeIGC.SabmRestart | DataStationTypeIGC.SabmFlag, MaxArmorHitPoints=100, Income=7 };
                var data=DataStationIGC.Decode(new byte[DataStationIGC.Size]) with { StationId=id++, SideId=side.Id, ClusterId=mission.Sectors[0].Id, Position=[side.Id*100, i*10, 3], Name=$"Public base {side.Id}-{i}" };
                mission.PlaceStation(new Station(data,type),mission.Sectors[0]);
            }
            // Public, synthetic plan. Only serialization/policy is exercised here;
            // production research execution and generated-plan validation are H49/H20.
            mission.ResearchPlans[side.Id]=new ResearchPlan { Core="public", CoreVersion=1, CivId=side.Civilization.CivilizationId, Name=$"Plan {side.Id}", Steps=[new ResearchStep { Action="wait", Name="Public wait", WaitSeconds=1 }] };
        }
        stations=mission.Sectors.SelectMany(s=>s.StationRuntimes).ToList();
        var peers = new List<(ConnectionId, Ship, Sector)>();
        for(short i=0;i<sides;i++) {
            var ship=new Ship((short)(300+i),mission.Core.HullTypes.Values.First(),Vector3.Zero,Vector3.Zero,Orientation.Identity) { SideId=i };
            mission.PlaceShip(ship,mission.Sectors[0]); ships.Add(ship); peers.Add((new((uint)(700+i)),ship,mission.Sectors[0]));
        }
        Call("TestSeedPeers",peers.ToArray());
        for(short i=0;i<sides;i++) ((IDictionary)Get(server,"_peerNames")!)[new ConnectionId((uint)(700+i))]=$"Pilot {i}";
        Set(server,"_simNow",0.0);
        Set(server,"_timeScale",Num(input["timeScale"],1));
        // Stop at the publication boundary. H52B's existing independent driver
        // consumes this real result in live.py, and proves actual next-world
        // assembly/receipt. It is not reimplemented by this policy fixture.
        Set(server,"_testSendCapture",new Action<ConnectionId,byte[]>((peer,packet)=> {
            var messages=FedPacket.Unpack(packet);
            if(messages.Any(m=>FedMessageHeader.Read(m).Fmid==62)) {
                var result=GameOver.Decode(messages.First(m=>FedMessageHeader.Read(m).Fmid==62));
                winner=result.SideWinner; reason=result.GameoverMessage;
                if(registered) { ((List<Mission>)Get(server,"_missions")!).Remove(mission); registered=false; }
            }
            if (messages.Length>0) packets.Add(new JsonObject { ["peer"]=peer.Value, ["hex"]=Convert.ToHexString(packet).ToLowerInvariant() });
        }));
        incomeProbe=Mission.Assemble(mission.Core,MissionMap.FromLists(
            [DataClusterIGC.Decode(new byte[DataClusterIGC.Size]) with { ClusterId=0,Name="Public income probe" }],[],
            stations.Select(s=>s.Data with { ClusterId=0,StationTypeId=mission.Core.StationTypes.Keys.First() }).ToArray(),[]),
            mission.Sides.Select(s=>new SideSpec(s.Id,s.Name,s.Civilization.CivilizationId)).ToArray(),
            (IIgcSite)Get(server,"_host")!,0);
        incomeProbe.Stage=MissionStage.Started;
        incomeProbe.Random=random;
        incomeProbe.ShowcaseIncomeMultiplier=config.Showcase.IncomeMultiplier;
        incomeProbe.TreasureParameters.PlayerSectorTreasureRate=0;
        incomeProbe.TreasureParameters.NeutralSectorTreasureRate=0;
        // Preserve the synthetic runtime station income rather than resolving
        // station type 100 from the private core.
        foreach(var sec in incomeProbe.Sectors) foreach(var st in sec.StationRuntimes.ToArray()) sec.RemoveStation(st);
        foreach(var st in stations) incomeProbe.PlaceStation(new Station(st.Data with { ClusterId=0 },st.Type),incomeProbe.Sectors[0]);
        observedIncome=new long[sides];
        Get(server,"_host")!.GetType().GetField("StrategyPayday",F)!.SetValue(Get(server,"_host"),new Action<Side,long>((side,money)=>observedIncome[side.Id]=money));
        packets.Clear();
    }
    void ProbeIncome() {
        probeTime+=0.01;
        Set(incomeProbe,"NextPaydayTime",probeTime);
        incomeProbe.Update(probeTime);
    }
    public JsonNode Facts() => JsonSerializer.SerializeToNode(new {
        name=test["name"]!.GetValue<string>(),bootStage=(int)bootStage,bootStart,
        sides=mission.Sides.Select(s=>new { id=s.Id,name=s.Name,civ=s.Civilization.CivilizationId,color=new[]{Bits(s.ColorR),Bits(s.ColorG),Bits(s.ColorB),Bits(s.ColorA)},conquest=s.ConquestPercent,territory=s.TerritoryCount,bonus=Bits(s.Civilization.IncomeMoney),money=s.Money }).ToArray(),
        stations=stations.Select((s,i)=>new { instance=i+1,id=s.StationId,side=s.SideId,sector=0,cluster=s.ClusterId,name=s.Data.Name,position=s.Data.Position.Select(Bits).ToArray() }).ToArray(),
        constants=mission.Core.Constants.FloatConstants.Select(Bits).ToArray(),
        baseIncome=Bits(mission.IncomePerPayday),
        duration=Bits(mission.Goals.GameLengthSeconds),researchScale=mission.ShowcaseResearchTimeScale,
        unlock=mission.Sides.Select(s=>Convert.ToHexString(s.DevelopmentTechs.ToBytes()).ToLowerInvariant()).ToArray(),
        initialCompleted=mission.Sides.Select(s=>s.Buckets.Where(b=>b.Completed && b.Development is not null).Select(b=>b.Development!.Value.DevelopmentId).ToArray()).ToArray(),
        firstDevelopment=mission.Sides.Select(s=>s.Buckets.First(b=>b.Development is not null && !b.Completed).Development!.Value.DevelopmentId).ToArray(),
        plans=mission.ResearchPlans.OrderBy(k=>k.Key).Select(k=>JsonSerializer.SerializeToNode(k.Value,ResearchPlanJsonContext.Default.ResearchPlan)).ToArray()
    })!;
    JsonNode? Briefing(short side) {
        var b=typeof(Srv).GetMethod("ResearchBriefingFor",F)!.Invoke(server,[mission,mission.Sides.First(s=>s.Id==side)]) as ResearchBriefing;
        return b is null ? null : JsonSerializer.SerializeToNode(b,ResearchBriefingJsonContext.Default.ResearchBriefing);
    }
    JsonArray Objectives() {
        var result=new JsonArray();
        foreach(DictionaryEntry entry in (IDictionary)Get(server,"_lastBaseNotices")!) {
            var peer=(ConnectionId)entry.Key;
            var notice=(byte[])entry.Value!.GetType().GetField("Item2")!.GetValue(entry.Value)!;
            result.Add(new JsonObject{["peer"]=peer.Value,["hex"]=Convert.ToHexString(notice).ToLowerInvariant()});
        }
        return result;
    }
    public JsonArray Run() {
        if(test["facts"] is { } expected && !JsonNode.DeepEquals(expected,Facts())) throw new InvalidDataException("frozen world facts drifted");
        var rows=new JsonArray(); int step=0;
        foreach(var action in test["steps"]!.AsArray()) {
            packets.Clear(); string op=action!["op"]!.GetValue<string>();
            switch(op) {
                case "pause": server.SetSinglePlayerPaused(Bool(action["value"])); break;
                case "arm":
                    if(!server.SinglePlayerPaused) Call("ArmResearchFinale",new ConnectionId((uint)(700+(action["peer"]?.GetValue<int>()??0))),new ShowcaseFinaleRequest { Epoch=Guid.ParseExact(action["epoch"]?.GetValue<string>()??epoch,"N"),Winner=(short)(action["winner"]?.GetValue<int>()??0) });
                    break;
                case "tick":
                    if(!server.SinglePlayerPaused) {
                        now += Num(action["dt"],1)*(double)Get(server,"_timeScale")!; Set(server,"_simNow",now);
                        if(registered) { Call("AdvancePeriodicRules",now); Call("AdvanceResearchFinales",now); Call("AdvanceLastBaseObjectives",now); }
                    }
                    break;
                case "kill": mission.Sides[action["side"]!.GetValue<int>()].Kills=(short)action["kills"]!.GetValue<int>(); break;
                case "active": mission.Sides[action["side"]!.GetValue<int>()].Active=Bool(action["value"]); break;
                case "remove": { var st=stations[action["station"]!.GetValue<int>()]; mission.Sectors.First(s=>s.Id==st.ClusterId).RemoveStation(st); var probe=incomeProbe.Sectors[0].StationRuntimes.First(s=>s.StationId==st.StationId); incomeProbe.Sectors[0].RemoveStation(probe); break; }
                case "complete": { var side=mission.Sides[action["side"]!.GetValue<int>()]; var bucket=side.Buckets.First(b=>b.Development is not null && !b.Completed); Set(bucket,"Completed",Bool(action["value"],true)); break; }
                case "briefing": Call("SendResearchBriefing",new ConnectionId((uint)(700+action["side"]!.GetValue<int>())),mission,mission.Sides[action["side"]!.GetValue<int>()]); break;
                case "lanEnd": server.EndLanHost(); break;
                case "snapshot": break;
                default: throw new InvalidDataException(op);
            }
            var finales=(IDictionary)Get(server,"_researchFinales")!;
            object? finale=finales.Contains(mission)?finales[mission]:null;
            var deadline=finale is null?(double?)null:(double)finale.GetType().GetField("Item1")!.GetValue(finale)!;
            ProbeIncome();
            rows.Add(JsonSerializer.SerializeToNode(new {
                scenario=test["name"]!.GetValue<string>(),step=step++,op,now,paused=server.SinglePlayerPaused,scale=(double)Get(server,"_timeScale")!,
                preset=mission.IsShowcasePreset,stage=(int)mission.Stage,deadline,winner,reason,draws=new[]{random.Draws,serverRandom.Draws},
                cap=(double)typeof(Srv).GetMethod("ShowcaseMatchCap",F)!.Invoke(server,[mission])!,
                endurance=Get(server,"_lifepodEnduranceOverrideSeconds"),income=observedIncome,
                sides=mission.Sides.Select(s=>new {id=s.Id,kills=s.Kills,deaths=s.Deaths,active=s.Active}).ToArray(),briefing=mission.Sides.Select(s=>Briefing(s.Id)).ToArray(),
                objective=Objectives(),packets=packets.DeepClone(),nextMatch=(object?)null,
            }));
        }
        return rows;
    }
    public void Dispose()=>server.Dispose();
}
