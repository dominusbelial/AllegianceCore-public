// RS-H59 independent strategy/telemetry oracle. The driver links the UNMODIFIED
// production Core and Server: profiles/choices/plans come from the real public
// `CivProfile.Get` / `CivPortfolio.Choose` / `CivExecutionPlan.Build`, and the
// receipts/telemetry come from the real private `Server.CivStrategy`,
// `Server.CivCoverage` and `Server.ResearchTelemetry` handlers reached by
// reflection on a booted server (no rule is re-implemented here).
//
// `facts` boots the game once and measures the world facts the policy consumed
// (the receipts' seed/map/mapSeed/swapped/next flush, the chosen assumptions,
// homes, match/cookie, research settings, core identity and plan core name).
// `run` boots again, asserts the frozen facts against the live state
// (fail-closed), then emits the canonical rows: every civ's profile/choice/plan,
// the disabled and invalid cases, and the exact receipt/telemetry console lines
// for the scripted world.
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Strategy;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;


var art = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH") ?? "/srv/corpus/Artwork";
var stdout = Console.Out;
Console.SetOut(TextWriter.Null);
try
{
    var tape = JsonNode.Parse(File.ReadAllText(args[^1]))!;
    var server = Boot(tape["world"]!, art);
    var facts = Facts(server);
    if (args[0] == "facts")
    {
        server.Dispose();
        Console.SetOut(stdout);
        stdout.Write(facts.ToJsonString() + "\n");
        return 0;
    }
    if (!JsonNode.DeepEquals(facts, tape["facts"]))
    {
        server.Dispose();
        Console.SetOut(stdout);
        Console.Error.WriteLine("facts drift:\n" + facts.ToJsonString() + "\nfrozen:\n" + tape["facts"]?.ToJsonString());
        return 2;
    }
    var result = new JsonObject
    {
        ["world"] = facts,
        ["scenarios"] = JsonSerializer.SerializeToNode(Scenarios(tape, art))!,
        ["receipt"] = Receipts(server, tape),
    };
    server.Dispose();
    Console.SetOut(stdout);
    stdout.Write(result.ToJsonString() + "\n");
    return 0;
}
finally { Console.SetOut(stdout); }

static Srv Boot(JsonNode world, string art)
{
    var civs = world["civs"]!.AsArray().Select(c => c!.GetValue<int>()).ToArray();
    var games = new List<GameConfig>
    {
        new()
        {
            Name = "RS-H59",
            Map = world["map"]!.GetValue<string>(),
            Teams = civs.Length,
            CivIds = civs,
            SideNames = Enumerable.Range(0, civs.Length).Select(i => $"S{i}").ToArray(),
            CivSeed = world["civSeed"]!.GetValue<int>(),
            HomeSwap = "off",
        },
    };
    var server = new Srv { SpawnInitialMinersAtBoot = false };
    server.Boot(new ServerConfig
    {
        Port = 0,
        Games = games,
        Bots = new BotsConfig
        {
            CivStrategy = world["botsCivStrategy"]?.GetValue<bool>() ?? true,
            CivStrategyCoverageShare = world["coverageShare"]?.GetValue<double>() ?? 0.15,
        },
    });
    return server;
}

static object? Get(object o, string name) =>
    o.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(o)
    ?? o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(o);

static JsonNode Facts(Srv server)
{
    var mission = server.Missions[0];
    var table = Get(server, "_strategyReceipts")!;
    var args = new object?[] { mission, null };
    table.GetType().GetMethod("TryGetValue")!.Invoke(table, args);
    var receipts = args[1] ?? throw new InvalidDataException("no strategy receipts (bots.civStrategy off?)");
    var choices = (IDictionary)Get(receipts, "Choices")!;
    var assumptions = ((PortfolioChoice)choices[(short)0]!).Assumptions;
    var research = mission.Research;
    var identities = mission.Sides
        .Select(s => CivProfile.Get(mission.Core, s.Civilization.CivilizationId, research).CoreIdentity)
        .Distinct().ToArray();
    if (identities.Length != 1) throw new InvalidDataException("sides do not share one core identity");
    var sides = mission.Sides.Select(s => new
    {
        id = s.Id,
        civ = s.Civilization.CivilizationId,
        homeSectors = mission.Sectors.SelectMany(x => x.StationRuntimes)
            .Where(x => x.SideId == s.Id).Select(x => x.ClusterId).Distinct().Order().ToArray(),
    }).ToArray();
    return JsonSerializer.SerializeToNode(new
    {
        coreName = mission.ResearchPlans[mission.Sides[0].Id].Core,
        identity = identities[0],
        cookie = mission.Cookie,
        match = mission.Skills!.Match,
        seed = (int)Get(receipts, "Seed")!,
        map = (string)Get(receipts, "Map")!,
        mapSeed = (int?)Get(receipts, "MapSeed"),
        swapped = (bool)Get(receipts, "Swapped")!,
        nextFlush = (double)Get(receipts, "NextFlush")!,
        coverageShare = ServerCoverageShare(server),
        goals = assumptions.Goals,
        researchTimeScale = assumptions.ResearchTimeScale,
        research = new
        {
            allowDevelopments = research.AllowDevelopments,
            allowShipyardPath = research.AllowShipyardPath,
            allowExpansionPath = research.AllowExpansionPath,
            allowTacticalPath = research.AllowTacticalPath,
            allowSupremacyPath = research.AllowSupremacyPath,
            initialMinersPerTeam = research.InitialMinersPerTeam,
        },
        sides,
    })!;
}

static double ServerCoverageShare(Srv server) =>
    ((ServerConfig)Get(server, "_config")!).Bots.CivStrategyCoverageShare;

static List<object> Scenarios(JsonNode tape, string art)
{
    var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
    var rows = new List<object>();
    foreach (var scenario in tape["scenarios"]!.AsArray())
    {
        var civ = scenario!["civ"]!.GetValue<short>();
        var seed = scenario["seed"]!.GetValue<int>();
        var settings = new ResearchSettings
        {
            AllowDevelopments = scenario["settings"]?["developments"]?.GetValue<bool>() ?? true,
            AllowShipyardPath = scenario["settings"]?["shipyard"]?.GetValue<bool>() ?? true,
            AllowExpansionPath = scenario["settings"]?["expansion"]?.GetValue<bool>() ?? true,
            AllowTacticalPath = scenario["settings"]?["tactical"]?.GetValue<bool>() ?? true,
            AllowSupremacyPath = scenario["settings"]?["supremacy"]?.GetValue<bool>() ?? true,
            InitialMinersPerTeam = scenario["settings"]?["miners"]?.GetValue<int>() ?? 1,
        };
        var row = new Dictionary<string, object?> { ["name"] = scenario["name"]!.GetValue<string>() };
        try
        {
            var profile = CivProfile.Get(core, civ, settings);
            var opponentIds = scenario["opponents"]?.AsArray().Select(o => o!.GetValue<short>()).ToArray()
                ?? core.Civilizations.Keys.Where(id => id != civ).Order().ToArray();
            var opponents = opponentIds.Select(id => CivProfile.Get(core, id, settings)).ToArray();
            var options = new PortfolioSettings
            {
                ResearchTimeScale = scenario["researchTimeScale"]?.GetValue<double>() ?? 1.0,
                Goals = scenario["goals"]?.GetValue<string>() ?? "default",
            };
            var choice = CivPortfolio.Choose(core, profile, opponents, seed, options);
            var plan = CivExecutionPlan.Build(new ResearchTree(core, civ, settings), choice, "PCore001",
                scenario["coverageShare"]?.GetValue<double>() ?? 0.15);
            var ok = CivExecutionPlan.TryRead(plan, out var share, out var opening);
            row["profile"] = ProfileRow(profile);
            row["choice"] = ChoiceRow(choice);
            row["plan"] = PlanRow(plan);
            row["read"] = new { ok, share = DoubleBits(share), opening };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or KeyNotFoundException
            or InvalidOperationException or NullReferenceException)
        {
            row["error"] = $"{ex.GetType().FullName}: {ex.Message}";
            row["read"] = new { ok = false };
        }
        rows.Add(row);
    }
    return rows;
}

static string DoubleBits(double v) => BitConverter.DoubleToInt64Bits(v).ToString("x16");
static string SingleBits(float v) => BitConverter.SingleToInt32Bits(v).ToString("x8");
static string HexImm(ImmutableArray<byte> b) => Convert.ToHexString(b.AsSpan());

static object ProfileRow(CivProfile p) => new
{
    identity = p.CoreIdentity, version = p.CoreVersion, civ = p.Civ, name = p.Name,
    settings = new
    {
        developments = p.Settings.Developments, shipyard = p.Settings.Shipyard,
        expansion = p.Settings.Expansion, tactical = p.Settings.Tactical,
        supremacy = p.Settings.Supremacy, miners = p.Settings.Miners,
    },
    startingStation = p.StartingStation,
    baseTechs = HexImm(p.BaseTechs), noDevTechs = HexImm(p.NoDevelopmentTechs),
    startingTechs = HexImm(p.StartingTechs),
    attributes = p.Attributes.Select(SingleBits).ToArray(),
    startingPurchases = p.StartingPurchases.Select(u => new object[] { u.Kind, u.Id }).ToArray(),
    routes = p.Routes.Select(r => new
    {
        target = new object[] { r.Target.Kind, r.Target.Id },
        funding = r.Funding, critical = DoubleBits(r.CriticalSeconds), serial = DoubleBits(r.SerialSeconds),
        attributes = r.Attributes.Select(SingleBits).ToArray(),
        steps = r.Steps.Select(s => new object[] { s.Kind, s.Id }).ToArray(),
    }).ToArray(),
    economy = new
    {
        paydayFactor = DoubleBits(p.Economy.PaydayFactor),
        startingMoneyAddition = DoubleBits(p.Economy.StartingMoneyAddition),
        paydayInterval = DoubleBits(p.Economy.PaydayInterval), basePayday = DoubleBits(p.Economy.BasePayday),
        oreCapacity = DoubleBits(p.Economy.OreCapacity), oreValue = DoubleBits(p.Economy.OreValue),
        miningRate = DoubleBits(p.Economy.MiningRate), miningYield = DoubleBits(p.Economy.MiningYield),
        miningCapacity = DoubleBits(p.Economy.MiningCapacity),
        developmentCost = DoubleBits(p.Economy.DevelopmentCost),
        developmentTime = DoubleBits(p.Economy.DevelopmentTime),
        miners = p.Economy.Miners.ToArray(), constructors = p.Economy.Constructors.ToArray(),
    },
};

static object? ChoiceRow(PortfolioChoice choice)
{
    var hash = Convert.FromHexString(choice.InputHash);
    return new
    {
    inputHash = choice.InputHash,
    draws = new
    {
        primary = BinaryPrimitives.ReadUInt32LittleEndian(hash),
        counter = BinaryPrimitives.ReadUInt32LittleEndian(hash.AsSpan(4)),
        primaryClose = choice.Alternatives.Length,
        counterClose = choice.CounterAlternatives.Length,
    },
    opponents = choice.Opponents.ToArray(),
    assumptions = new
    {
        funding = DoubleBits(choice.Assumptions.Funding), distance = DoubleBits(choice.Assumptions.Distance),
        pilots = choice.Assumptions.Pilots, crewPerShip = choice.Assumptions.CrewPerShip,
        window = DoubleBits(choice.Assumptions.Window),
        researchTimeScale = DoubleBits(choice.Assumptions.ResearchTimeScale),
        goals = choice.Assumptions.Goals, map = choice.Assumptions.Map, mapSeed = choice.Assumptions.MapSeed,
    },
    primary = CandidateRow(choice.Primary),
    counter = CandidateRow(choice.Counter),
    alternatives = choice.Alternatives.Select(CandidateRow).ToArray(),
    counterAlternatives = choice.CounterAlternatives.Select(CandidateRow).ToArray(),
    rejections = choice.Rejections.ToArray(),
    };
}

static object? CandidateRow(PortfolioCandidate? c) => c is null ? null : new
{
    id = c.Id, target = new object[] { c.Route.Target.Kind, c.Route.Target.Id },
    score = DoubleBits(c.Score), funding = c.Route.Funding,
    critical = DoubleBits(c.Route.CriticalSeconds), serial = DoubleBits(c.Route.SerialSeconds),
    steps = c.Route.Steps.Select(s => new object[] { s.Kind, s.Id }).ToArray(),
    gains = new[] { DoubleBits(c.ShipGain), DoubleBits(c.BaseGain), DoubleBits(c.EconomyGain), DoubleBits(c.SupportGain) },
    spikes = c.Spikes.Select(s => new
    {
        duty = s.Duty, hull = s.Hull, station = s.Station,
        parts = s.Parts.Select(p => new[] { (int)p.Id, p.Mount, p.Amount }).ToArray(),
        ships = s.Ships, crew = s.Crew, price = DoubleBits(s.Price),
        travel = DoubleBits(s.TravelSeconds), power = DoubleBits(s.Power),
        cycle = DoubleBits(s.OreCycleSeconds),
    }).ToArray(),
};

static object PlanRow(ResearchPlan plan) => new
{
    core = plan.Core, coreVersion = plan.CoreVersion, civ = plan.CivId, name = plan.Name,
    steps = plan.Steps.Select(s => new
    {
        action = s.Action, id = s.Id, name = s.Name, asteroid = s.AsteroidClass,
    }).ToArray(),
};

static JsonNode Receipts(Srv server, JsonNode tape)
{
    var mission = server.Missions[0];
    mission.Stage = MissionStage.Started;
    object Call(string name, params object?[] args) => server.GetType()
        .GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(server, args)!;
    string[] Capture(Action action)
    {
        var sink = new StringWriter();
        var saved = Console.Out;
        Console.SetOut(sink);
        try { action(); } finally { Console.SetOut(saved); }
        return sink.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    var ships = new Dictionary<int, Ship>();
    var rows = new JsonArray();
    var research = new JsonArray();
    Ship Make(int id, short side, short hull)
    {
        var ship = new Ship((short)id, mission.Core.HullTypes[hull], new Vector3(0, 0, 0), Vector3.Zero,
            Orientation.Identity) { SideId = side };
        mission.PlaceShip(ship, mission.Sectors[0]);
        ships[id] = ship;
        return ship;
    }
    var index = 0;
    foreach (var step in tape["receipt"]!["steps"]!.AsArray())
    {
        var op = step!["op"]!.GetValue<string>();
        var name = step["name"]?.GetValue<string>() ?? op;
        var lines = new List<string>();
        switch (op)
        {
            case "ship":
                Make(step["id"]!.GetValue<int>(), step["side"]!.GetValue<short>(),
                    step["hull"]!.GetValue<short>());
                break;
            case "skills":
            {
                var side = step["side"]!.GetValue<short>();
                var skill = Enum.Parse<ShowcaseSkill>(step["skill"]!.GetValue<string>());
                for (var i = 0; i < step["count"]!.GetValue<int>(); i++) mission.Skills!.Record(side, skill);
                break;
            }
            case "inventory":
                lines.AddRange(Capture(() => Call("RecordStrategyInventory", ships[step["id"]!.GetValue<int>()])));
                break;
            case "event":
                lines.AddRange(Capture(() => Call("StrategyEvent", ships[step["id"]!.GetValue<int>()],
                    step["kind"]!.GetValue<string>(), step["key"]!.GetValue<short>(),
                    step["amount"]?.GetValue<double>() ?? 1.0)));
                break;
            case "damage":
            {
                var ship = ships[step["id"]!.GetValue<int>()];
                lines.AddRange(Capture(() => Call("RecordStrategyDamage", ship, ship,
                    new HitSource(HitKind.Gun, "PE Gat Gun 1", 2, 1.0, 33), (byte)2, 100.5f, 40.25)));
                break;
            }
            case "ore":
                lines.AddRange(Capture(() => Call("RecordStrategyOre", ships[step["id"]!.GetValue<int>()],
                    step["ore"]!.GetValue<double>(), step["proceeds"]!.GetValue<double>())));
                break;
            case "payday":
                lines.AddRange(Capture(() => Call("RecordStrategyPayday",
                    mission.Sides[step["side"]!.GetValue<int>()], step["income"]!.GetValue<long>())));
                break;
            case "station":
            {
                var side = step["side"]!.GetValue<short>();
                var station = mission.Sectors.SelectMany(x => x.StationRuntimes)
                    .First(x => x.SideId == side);
                lines.AddRange(Capture(() => Call("RecordStrategyStation", station,
                    ships.TryGetValue(step["ship"]?.GetValue<int>() ?? -1, out var s) ? s : null)));
                break;
            }
            case "flush":
                lines.AddRange(Capture(() => Call("FlushCivStrategy", mission,
                    step["now"]!.GetValue<double>(), step["final"]?.GetValue<bool>() ?? false)));
                break;
            case "research":
            {
                var side = mission.Sides[step["side"]!.GetValue<int>()];
                var dev = mission.Core.Developments[step["tech"]!.GetValue<short>()];
                lines.AddRange(Capture(() => Call("RecordResearchCompletion", mission, side, dev,
                    step["now"]!.GetValue<double>())));
                break;
            }
            case "summary":
                lines.AddRange(Capture(() => Call("WriteResearchSummary", mission,
                    step["match"]?.GetValue<long>() ?? mission.Skills!.Match)));
                break;
            default:
                throw new InvalidDataException($"unknown receipt op {op}");
        }
        foreach (var line in lines)
        {
            var row = new JsonObject { ["op"] = index, ["name"] = name, ["line"] = line };
            if (line.StartsWith("[research-done]") || line.StartsWith("[research] ") ||
                line.StartsWith("[civ-strategy] {\"kind\":\"research\""))
                research.Add(row);
            else rows.Add(row);
        }
        index++;
    }
    return new JsonObject { ["rows"] = rows, ["research"] = research };
}
