// Independent RS-H52A oracle: UNMODIFIED production Core/Server. Reflection
// only supplies fixtures and reaches the real private handlers; no predicate,
// scoring formula or encoder is reimplemented. This is also the pristine-Core
// arm: neither assembly has instrumentation or source substitutions.
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var stdout = Console.Out;
Console.SetOut(TextWriter.Null);
try
{
    if (args[0] == "facts")
    {
        using var server = Fixture.Boot();
        stdout.Write(Fixture.Facts(server.Missions[0]) + "\n");
    }
    else
    {
        using var document = JsonDocument.Parse(File.ReadAllText(args[0] == "bench" ? args[1] : args[0]));
        var output = new StringBuilder();
        foreach (var tape in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            try
            {
                using var fixture = new Fixture(tape);
                if(args[0] == "bench") output.AppendLine(fixture.Benchmark()); else fixture.Run(output);
            }
            catch(Exception ex) { throw new InvalidDataException("case " + tape.GetProperty("name").GetString(),ex); }
        }
        stdout.Write(output);
    }
    return 0;
}
finally { Console.SetOut(stdout); }

sealed class CountingRandom(int seed) : Random(seed)
{
    public int Draws;
    public override double NextDouble() { Draws++; return base.NextDouble(); }
    public override int Next() { Draws++; return base.Next(); }
    public override int Next(int maxValue) { Draws++; return base.Next(maxValue); }
    public override int Next(int minValue, int maxValue) { Draws++; return base.Next(minValue, maxValue); }
    public override void NextBytes(byte[] buffer) { Draws += buffer.Length; base.NextBytes(buffer); }
    public override void NextBytes(Span<byte> buffer) { Draws += buffer.Length; base.NextBytes(buffer); }
    public override float NextSingle() { Draws++; return base.NextSingle(); }
    public override long NextInt64() { Draws++; return base.NextInt64(); }
    public override long NextInt64(long maxValue) { Draws++; return base.NextInt64(maxValue); }
    public override long NextInt64(long minValue, long maxValue) { Draws++; return base.NextInt64(minValue,maxValue); }
}
sealed class Fixture : IDisposable
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly Srv server;
    readonly Mission mission;
    readonly JsonElement tape;
    readonly List<Ship> ships = [];
    readonly List<Allegiance.Server.PlayerScore> scores = [];
    readonly List<(uint Peer, byte[] Packet)> captured = [];
    readonly CountingRandom missionRandom = new(52), serverRandom = new(520);
    readonly List<Station> stations;
    string reason = "";
    short winner = -1;
    int step;
    double now;
    int[] upstreamDraws=[0,0,0];
    readonly string label;
    public Fixture(JsonElement input)
    {
        tape = input; label = input.GetProperty("name").GetString()!;
        server = Boot(); mission = server.Missions[0];
        if (input.TryGetProperty("facts", out var facts) && facts.GetRawText() != Facts(mission))
        {
            // Parse/re-serialize before comparing: input whitespace is immaterial.
            if (JsonSerializer.Serialize(facts) != Facts(mission)) throw new InvalidDataException("frozen world facts drifted");
        }
        stations = mission.Sectors.SelectMany(s=>s.StationRuntimes).ToList();
        mission.Random=missionRandom; Field("_rand").SetValue(server,serverRandom);
        var peers = new List<(ConnectionId, Ship, Sector)>();
        int i=0;
        foreach (var p in input.GetProperty("players").EnumerateArray())
        {
            var ship = new Ship((short)(300+i),mission.Core.HullTypes.Values.First(),Vector3.Zero,Vector3.Zero,Orientation.Identity)
                { SideId=p.GetProperty("side").ValueKind==JsonValueKind.Null ? null : p.GetProperty("side").GetInt16() };
            // Other-world sentinel has no mission; audience filtering must exclude it.
            if (!p.TryGetProperty("inScope",out var scope) || scope.GetBoolean()) mission.PlaceShip(ship,mission.Sectors[0]);
            ships.Add(ship);
            if (!p.TryGetProperty("connected",out var conn) || conn.GetBoolean())
                peers.Add((new(p.GetProperty("connection").GetUInt32()),ship,mission.Sectors[0]));
            i++;
        }
        Invoke("TestSeedPeers",peers.ToArray());
        var names=(IDictionary)Field("_peerNames").GetValue(server)!;
        var live=(IDictionary)Field("_peerShips").GetValue(server)!;
        var old=(IDictionary)Field("_oldPlayerScores").GetValue(server)!;
        var oldSides=(IDictionary)Field("_oldPlayerSideIds").GetValue(server)!;
        var careers=(IDictionary)Field("_careerScores").GetValue(server)!;
        i=0;
        foreach (var p in input.GetProperty("players").EnumerateArray())
        {
            var key=new ConnectionId(p.GetProperty("connection").GetUInt32());
            string name=p.GetProperty("name").GetString()!;
            Allegiance.Server.PlayerScore ps;
            if (live.Contains(key))
            {
                object l=live[key]!;
                ps=(Allegiance.Server.PlayerScore)l.GetType().GetProperty("PlayerScore")!.GetValue(l)!;
                if (p.TryGetProperty("connectTime",out var ct))
                    l.GetType().GetProperty("ConnectSimTime")!.SetValue(l,D(ct));
                names[key]=name;
            }
            else
            {
                ps=new();
                // Key is the real (Mission,Name) tuple used by production.
                old[(mission,name)]=ps;
                if (p.GetProperty("side").ValueKind!=JsonValueKind.Null) oldSides[(mission,name)]=p.GetProperty("side").GetInt16();
            }
            scores.Add(ps);
            if (p.TryGetProperty("rank",out var rank)) ps.Rank=rank.GetInt16();
            if (p.TryGetProperty("career",out var career)) careers[name]=F(career);
            if (p.TryGetProperty("repair",out var repair)) ships[i].AddRepair(F(repair));
            if (p.TryGetProperty("score",out var score)) SetScore(ps,score);
            if (p.TryGetProperty("commandStart",out var cs)) ps.StartCommand(D(cs));
            i++;
        }
        var capture = new Action<ConnectionId,byte[]>((peer,packet)=>
        {
            if (!FedPacket.Unpack(packet).Any(m => FedMessageHeader.Read(m).Fmid is 14 or 35 or 37 or 62 or 63 or 128 or 155)) return;
            captured.Add((peer.Value,packet));
            foreach (var message in FedPacket.Unpack(packet))
                if (FedMessageHeader.Read(message).Fmid==GameOver.Fmid)
                { var result=GameOver.Decode(message); winner=result.SideWinner; reason=result.GameoverMessage; }
        });
        Field("_testSendCapture").SetValue(server,capture);
        if (input.TryGetProperty("setup",out var setup)) Apply(setup);
        captured.Clear();
    }
    public static Srv Boot()
    {
        var server=new Srv { SpawnInitialMinersAtBoot=false };
        server.Boot(new ServerConfig { Port=0, ArtPath=Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH") ?? "/srv/corpus/Artwork", StaticCore="PCore001.igc",
            Games=[new() { Name="RS-H52A match proof",Map="XXV_simple.igc",Teams=3,CivIds=[1,3,1],SideNames=["Alpha","Bravo","Charlie"],AllowEmptyTeams=true }] });
        return server;
    }
    public static string Facts(Mission m) => JsonSerializer.Serialize(new {
        sectors=m.Sectors.Select(s=>new {id=s.Id,name=s.Name}).ToArray(),
        sides=m.Sides.Select(s=>new {id=s.Id,name=s.Name,civ=s.Civilization.CivilizationId,
            color=new[]{B(s.ColorR),B(s.ColorG),B(s.ColorB),B(s.ColorA)},conquest=s.ConquestPercent,territory=s.TerritoryCount}).ToArray(),
        stations=m.Sectors.SelectMany((sec,index)=>sec.StationRuntimes.Select(st=>new {id=st.StationId,side=st.SideId,sector=index,name=st.Data.Name,
            flag=st.Type.HasCapability(DataStationTypeIGC.SabmFlag),restart=st.Type.HasCapability(DataStationTypeIGC.SabmRestart)})).ToArray(),
        constants=m.Core.Constants.FloatConstants.Select(B).ToArray()
    });
    static string B(float f)=>BitConverter.SingleToUInt32Bits(f).ToString("x8");
    static float F(JsonElement v)=>BitConverter.UInt32BitsToSingle(uint.Parse(v.GetString()!,NumberStyles.HexNumber));
    static double D(JsonElement v)=>BitConverter.UInt64BitsToDouble(ulong.Parse(v.GetString()!,NumberStyles.HexNumber));
    FieldInfo Field(string name)=>typeof(Srv).GetField(name,Private)!;
    object? Invoke(string name,params object?[] values)=>typeof(Srv).GetMethod(name,Private)!.Invoke(server,values);
    static void SetScore(Allegiance.Server.PlayerScore score,JsonElement fields)
    {
        foreach(var p in fields.EnumerateObject())
        {
            var property=typeof(Allegiance.Server.PlayerScore).GetProperty(p.Name)!;
            object value=property.PropertyType==typeof(float)? F(p.Value) :
                property.PropertyType==typeof(short)?p.Value.GetInt16():
                property.PropertyType==typeof(bool)?p.Value.GetBoolean():p.Value.GetInt32();
            property.SetValue(score,value);
        }
    }
    void Apply(JsonElement s)
    {
        if (s.TryGetProperty("upstreamDraws",out var draws)) upstreamDraws=draws.EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        if (s.TryGetProperty("stage",out var st)) mission.Stage=(MissionStage)st.GetInt32();
        if (s.TryGetProperty("now",out var time)) { now=D(time); Field("_simNow").SetValue(server,now); }
        if (s.TryGetProperty("countdownStart",out var start)) mission.CountdownStart=D(start);
        if (s.TryGetProperty("goals",out var goals))
            foreach(var p in goals.EnumerateObject())
            {
                var prop=typeof(MissionGoals).GetProperty(p.Name)!;
                prop.SetValue(mission.Goals,prop.PropertyType==typeof(float)?(object)F(p.Value):p.Value.GetInt16());
            }
        if (s.TryGetProperty("policy",out var policy))
            foreach(var p in policy.EnumerateObject())
                switch(p.Name)
                {
                    case "training":mission.IsTraining=p.Value.GetBoolean();break;
                    case "allowEmpty":mission.AllowEmptyTeams=p.Value.GetBoolean();break;
                    case "startAllowEmpty":((ServerConfig)Field("_config").GetValue(server)!).Games[0].AllowEmptyTeams=p.Value.GetBoolean();break;
                    case "showcase":mission.IsShowcasePreset=p.Value.GetBoolean();break;
                    case "debug":
                        var config=(ServerConfig)Field("_config").GetValue(server)!;
                        config.LiveSettings ??= new(); config.LiveSettings.DebugMode=p.Value.GetBoolean();break;
                }
        if (s.TryGetProperty("sides",out var sideUpdates))
            foreach(var item in sideUpdates.EnumerateArray())
            {
                var side=mission.Sides.First(x=>x.Id==item.GetProperty("id").GetInt16());
                foreach(var p in item.EnumerateObject())
                {
                    if (p.Name=="id")continue;
                    if (p.Name=="moneyMs")
                    {
                        side.Buckets.First(b=>b.Development?.DevelopmentId==1).SetTimeAndMoney(p.Value.GetInt64(),0); continue;
                    }
                    if (p.Name=="moneyCompleted")
                    {
                        var bucket=side.Buckets.First(b=>b.Development?.DevelopmentId==1);
                        typeof(Bucket).GetProperty("Completed")!.SetValue(bucket,p.Value.GetBoolean()); continue;
                    }
                    if (p.Name=="stationKills") { ((IDictionary)typeof(Mission).GetField("_stationKills",Private)!.GetValue(mission)!)[side.Id]=p.Value.GetInt32();continue; }
                    var prop=typeof(Side).GetProperty(p.Name)!;
                    object? value=p.Value.ValueKind==JsonValueKind.Null?null:
                        prop.PropertyType==typeof(bool)?p.Value.GetBoolean():
                        prop.PropertyType==typeof(byte)?p.Value.GetByte():
                        prop.PropertyType==typeof(sbyte?)?(sbyte?)p.Value.GetSByte():p.Value.GetInt16();
                    prop.SetValue(side,value);
                }
            }
        if(s.TryGetProperty("stations",out var stationUpdates))
            foreach(var u in stationUpdates.EnumerateArray())
            {
                var station=stations.First(x=>x.StationId==u.GetProperty("id").GetInt16());
                if(u.TryGetProperty("side",out var side) && station.SideId != side.GetInt16())station.Capture(side.GetInt16());
                if(u.TryGetProperty("remove",out var remove)&&remove.GetBoolean())mission.Sectors.First(x=>x.Id==station.ClusterId).RemoveStation(station);
                if(u.TryGetProperty("dead",out var dead))typeof(Station).GetProperty("ArmorFraction")!.SetValue(station,dead.GetBoolean()?0f:1f);
            }
        if(s.TryGetProperty("replaceStation",out var replacement))
        {
            var old=stations.First(x=>x.StationId==replacement.GetProperty("id").GetInt16());
            var sector=mission.Sectors.First(x=>x.Id==old.ClusterId);
            sector.RemoveStation(old);
            var data=old.Data with { SideId=replacement.GetProperty("side").GetInt16() };
            mission.PlaceStation(new Station(data,old.Type),sector);
        }
        if(s.TryGetProperty("players",out var playerUpdates))
            foreach(var u in playerUpdates.EnumerateArray())
            {
                int i=u.GetProperty("index").GetInt32();
                if(u.TryGetProperty("side",out var sid))ships[i].SideId=sid.ValueKind==JsonValueKind.Null?null:sid.GetInt16();
                if(u.TryGetProperty("score",out var score))SetScore(scores[i],score);
            }
    }
    void AssertSideOutFacts(JsonElement s)
    {
        if(!s.TryGetProperty("sideoutFacts",out var facts))return;
        foreach(var fact in facts.EnumerateArray())
        {
            var side=mission.Sides.First(x=>x.Id==fact.GetProperty("id").GetInt16());
            bool restart=mission.Sectors.Any(x=>x.StationRuntimes.Any(st=>st.SideId==side.Id&&st.Type.HasCapability(DataStationTypeIGC.SabmRestart)));
            if(side.Active!=fact.GetProperty("active").GetBoolean() || restart!=fact.GetProperty("hasRestartBase").GetBoolean())
                throw new InvalidDataException("H51 side-out seam drift");
        }
    }
    public void Run(StringBuilder output)
    {
        step=0;
        foreach(var s in tape.GetProperty("steps").EnumerateArray())
        {
            captured.Clear(); Apply(s); captured.Clear(); AssertSideOutFacts(s);
            Probes(output,s);
            string mode=s.GetProperty("mode").GetString()!;
            switch(mode)
            {
                case "stations":
                    Station? excluded=s.TryGetProperty("excluded",out var ex)?stations.First(x=>x.StationId==ex.GetInt16()):null;
                    var d=mission.RecomputeConquestAndTerritory(excluded);
                    StationVictory? context=null;
                    if(s.TryGetProperty("event",out var evt))
                    {
                        var station=stations.First(x=>x.StationId==evt.GetProperty("station").GetInt16());
                        Ship? launcher=evt.TryGetProperty("player",out var actor)?ships[actor.GetInt32()]:null;
                        context=new StationVictory(station,launcher,evt.TryGetProperty("captured",out var cp)&&cp.GetBoolean(),evt.TryGetProperty("built",out var b)&&b.GetBoolean());
                    }
                    Invoke("OnVictoryByStationsComputed",mission,d.Changed,d.Winner,context);break;
                case "prosperity":var p=mission.RecomputeProsperityAndArtifacts(); Invoke("OnProsperityArtifactComputed",mission,p.Changed,p.Winner);break;
                case "flags":var f=mission.RecomputeFlagsAndKills();Invoke("OnFlagsKillsComputed",mission,f.Changed,f.Winner);break;
                case "countdown":
                    var deadline=s.TryGetProperty("deadline",out var dl)&&dl.GetBoolean();
                    var timed=mission.EvaluateCountdown(now,deadline,s.TryGetProperty("stationCriterion",out var sk)&&sk.GetBoolean());
                    if(timed.Expired) Invoke("DeclareGameOver",mission,timed.Winner?.Id ?? (short)-1,timed.Winner is {} w ? $"The clock has stopped. The winner: {w.Name} by {timed.Criterion}" : "The clock has stopped. The game is a draw.");break;
                case "inactive":Invoke("CheckForVictoryByInactiveSides",mission);break;
                case "deactivated":Invoke("CheckForVictoryByInactiveSidesAfterDeactivation",mission);break;
                case "declare":Invoke("DeclareGameOver",mission,s.GetProperty("winner").GetInt16(),s.GetProperty("reason").GetString());break;
                case "sideonly":Invoke("SendSideOnlyGameOver",mission,s.GetProperty("winner").GetInt16(),s.GetProperty("reason").GetString(),s.GetProperty("targets").EnumerateArray().Select(x=>new ConnectionId(x.GetUInt32())).ToArray());break;
                case "start":Invoke("StartCountdown",mission,F(s.GetProperty("seconds")));break;
                case "advance":Invoke("AdvanceStartCountdowns",now);break;
                case "unlist":((IList)Field("_missions").GetValue(server)!).Clear();break;
                case "populate": mission.PopulateGoalObjects(now,populateArtifacts:false);break;
                case "tick": break;
                default:throw new InvalidDataException(mode);
            }
            Dump(output,mode);
            step++;
        }
    }
    void Probes(StringBuilder output,JsonElement input)
    {
        var before=mission.Sides.Select(s=>(s.ConquestPercent,s.TerritoryCount)).ToArray();
        var station=mission.RecomputeConquestAndTerritory(null);
        for(int i=0;i<before.Length;i++){ mission.Sides[i].ConquestPercent=before[i].ConquestPercent;mission.Sides[i].TerritoryCount=before[i].TerritoryCount; }
        var prosperity=mission.RecomputeProsperityAndArtifacts(); var flags=mission.RecomputeFlagsAndKills();
        var countdown=mission.EvaluateCountdown(now,input.TryGetProperty("deadline",out var dl)&&dl.GetBoolean(),input.TryGetProperty("stationCriterion",out var sk)&&sk.GetBoolean());
        output.AppendLine($"{label}|{step}|predicates|{station.Winner?.Id ?? -1}|{(station.Changed?1:0)}|{prosperity.Winner?.Id ?? -1}|{flags.Winner?.Id ?? -1}|{(countdown.Expired?1:0)}|{countdown.Winner?.Id ?? -1}|{countdown.Criterion}|{Mission.AllianceOverrideWinner(mission)?.Id ?? -1}");
    }
    void Dump(StringBuilder output,string mode)
    {
        var deadlines=(IDictionary)Field("_startCountdownDeadline").GetValue(server)!;
        var finalized=(HashSet<Mission>)Field("_scoresFinalized").GetValue(server)!;
        output.AppendLine($"{label}|{step}|result|{(int)mission.Stage}|{winner}|{Convert.ToHexString(Encoding.UTF8.GetBytes(reason)).ToLowerInvariant()}|{(finalized.Contains(mission)?1:0)}|{BitConverter.DoubleToUInt64Bits(mission.CountdownStart):x16}|{(deadlines.Contains(mission)?BitConverter.DoubleToUInt64Bits((double)deadlines[mission]!).ToString("x16"):"-")}");
        foreach(var side in mission.Sides)
        {
            bool restart=mission.Sectors.Any(s=>s.StationRuntimes.Any(st=>st.SideId==side.Id && st.Type.HasCapability(DataStationTypeIGC.SabmRestart)));
            bool deactivate=!mission.IsTraining&&side.Active&&!restart;
            output.AppendLine($"{label}|{step}|side|{side.Id}|{(side.Active?1:0)}|{side.ConquestPercent}|{side.TerritoryCount}|{side.Kills}|{side.Deaths}|{(deactivate?1:0)}");
        }
        output.AppendLine($"{label}|{step}|lastbases|{string.Join(',',mission.LastRestartBases().Select(s=>s.StationId))}");
        for(int i=0;i<scores.Count;i++)
        {
            var s=scores[i];
            output.AppendLine($"{label}|{step}|score|{i}|{B(s.Score)}|{B(s.TimePlayed)}|{B(s.RankRatio)}|{(s.Win?1:0)}|{(s.CommandCredit?1:0)}|{(s.CommandWin?1:0)}|{(s.CommandLose?1:0)}|{B(s.TimeCommanded)}");
        }
        foreach(var (peer,packet) in captured) output.AppendLine($"{label}|{step}|packet|{peer}|{Convert.ToHexString(packet).ToLowerInvariant()}");
        output.AppendLine($"{label}|{step}|draws|{missionRandom.Draws+upstreamDraws[0]}|{serverRandom.Draws+upstreamDraws[1]}|{upstreamDraws[2]}");
    }
    public string Benchmark()
    {
        int checksum=0;
        void Batch()
        {
            var a=mission.RecomputeConquestAndTerritory(null);
            var b=mission.RecomputeProsperityAndArtifacts();
            var c=mission.RecomputeFlagsAndKills();
            var t=mission.EvaluateCountdown(61);
            checksum ^= (a.Winner?.Id ?? -1) ^ (b.Winner?.Id ?? -1) ^ (c.Winner?.Id ?? -1) ^ (t.Winner?.Id ?? -1);
        }
        for(int i=0;i<10000;i++)Batch();
        long bytes=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();
        for(int i=0;i<200000;i++)Batch();
        long elapsed=Stopwatch.GetTimestamp()-start;bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
        return JsonSerializer.Serialize(new { batches=200000,elapsedNs=(double)elapsed*1e9/Stopwatch.Frequency,allocatedBytes=bytes,checksum });
    }
    public void Dispose()=>server.Dispose();
}
