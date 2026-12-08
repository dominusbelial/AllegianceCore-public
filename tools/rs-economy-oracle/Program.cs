// RS-H48: independent driver invoking UNMODIFIED production C# entrypoints —
// the booted Allegiance.Server's real economy handlers (OnPayday through the
// ServerHost seam, HandleBucketDonate, HandlePlayerDonate, HandleAutoDonate,
// HandleRequestMoney, GiveSideMoney, BroadcastSideAttributeChange) plus the
// real Model tick (Mission.Update: side/bucket pass + payday accrual) and
// ApplyStartingMoneyAndInitialPayday. Private/internal members are reached by
// reflection only — no C# economy logic is re-implemented here. The `facts`
// mode measures the production world (constants, civ attributes, station
// income, bucket catalog) so the corpus can freeze them as script inputs; the
// `run` mode asserts the frozen facts against the live production state
// (fail-closed drift detection).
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
using Srv = Allegiance.Server.Server;
using SrvConfig = Allegiance.Server.ServerConfig;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: rs-economy-oracle facts <artPath> | rs-economy-oracle <script.json>");
    return 1;
}

var art = args.Length > 1 && Directory.Exists(args[1])
    ? args[1]
    : Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH")
        ?? throw new InvalidOperationException("artwork path argument or ALLEGIANCE_ARTWORK_PATH required");

// Boot logs a lot; keep the canonical payload the only stdout.
var realOut = Console.Out;
Console.SetOut(TextWriter.Null);
try
{
    if (args[0] == "facts")
    {
        realOut.Write(Facts(art));
        return 0;
    }

    if (args.Length == 3 && args[2] == "bench")
    {
        realOut.Write(Bench(art, args[0], int.Parse(args[1])));
        return 0;
    }

    realOut.Write(Run(art, args[0]));
    return 0;
}
finally
{
    Console.SetOut(realOut);
}

// ── facts mode: measure the production world ───────────────────────────────

static string Facts(string art)
{
    using var server = Boot(art);
    var mission = server.Missions[0];
    var fc = mission.Core.Constants.FloatConstants;
    var o = new
    {
        paydayInterval = BitsF(fc[6]),
        incomePerPayday = BitsF(fc[30]),
        startingMoneyPerSide = BitsF(fc[11]),
        teamMoneyPriceConstant = BitsF(fc[12]),
        allowDevelopments = mission.AllowDevelopments && mission.TreasureParameters.AllowDevelopments,
        prosperityEnabled = mission.ProsperityEnabled,
        sides = mission.Sides.Select(s => new
        {
            id = s.Id,
            civIncome = BitsF(s.Civilization.IncomeMoney),
            civBonus = BitsF(s.Civilization.BonusMoney),
            stationIncome = StationIncome(mission, s.Id),
            ga = s.GlobalAttributes.ToArray().Select(BitsF).ToArray(),
            devTechs = Convert.ToHexString(s.DevelopmentTechs.ToBytes()).ToLowerInvariant(),
        }),
        buckets = mission.Sides.SelectMany(s => s.Buckets.Select(b => new
        {
            side = s.Id,
            id = b.Id,
            itemType = (int)b.ItemType,
            devId = b.Development?.DevelopmentId ?? (short)-1,
            price = b.Price,
            timeToBuild = b.TimeToBuild,
            canBuy = s.CanBuy(b),
            gas = b.Development?.Gas.Select(BitsF).ToArray() ?? [],
            effects = b.Development is { } d
                ? Convert.ToHexString(d.TtbmEffects).ToLowerInvariant()
                : "",
        })),
    };
    return JsonSerializer.Serialize(o) + "\n";
}

static long StationIncome(Mission mission, short sideId)
{
    long total = 0;
    foreach (var sector in mission.Sectors)
        foreach (var station in sector.StationRuntimes)
            if (station.SideId == sideId)
                total += station.Type.Income;
    return total;
}

static string BitsF(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");

// ── run mode: drive the frozen script through production C# ────────────────

static string Run(string art, string scriptPath)
{
    using var document = JsonDocument.Parse(File.ReadAllBytes(scriptPath));
    var root = document.RootElement;
    var facts = root.GetProperty("facts");

    using var server = Boot(art);
    var mission = server.Missions[0];

    // ── fail-closed fact assertions (frozen script vs production) ──
    var fc = mission.Core.Constants.FloatConstants;
    AssertEq("paydayInterval", facts.GetProperty("paydayInterval").GetString(), BitsF(fc[6]));
    AssertEq("incomePerPayday", facts.GetProperty("incomePerPayday").GetString(), BitsF(fc[30]));
    AssertEq("startingMoneyPerSide", facts.GetProperty("startingMoneyPerSide").GetString(), BitsF(fc[11]));
    AssertEq("teamMoneyPriceConstant", facts.GetProperty("teamMoneyPriceConstant").GetString(), BitsF(fc[12]));
    AssertEq("allowDevelopments", facts.GetProperty("allowDevelopments").GetBoolean(),
        mission.AllowDevelopments && mission.TreasureParameters.AllowDevelopments);
    AssertEq("prosperityEnabled (out of scope: must stay false)",
        facts.GetProperty("prosperityEnabled").GetBoolean(), mission.ProsperityEnabled);

    var scriptSides = facts.GetProperty("sides").EnumerateArray().ToArray();
    AssertEq("side count", scriptSides.Length, mission.Sides.Count);
    foreach (var ss in scriptSides)
    {
        var side = mission.Sides.First(s => s.Id == ss.GetProperty("id").GetInt32());
        AssertEq($"side {side.Id} civIncome", ss.GetProperty("civIncome").GetString(), BitsF(side.Civilization.IncomeMoney));
        AssertEq($"side {side.Id} civBonus", ss.GetProperty("civBonus").GetString(), BitsF(side.Civilization.BonusMoney));
        AssertEq($"side {side.Id} stationIncome", ss.GetProperty("stationIncome").GetInt64(), StationIncome(mission, side.Id));
        var ga = side.GlobalAttributes.ToArray();
        foreach (var (gEl, k) in ss.GetProperty("ga").EnumerateArray().Select((v, k) => (v, k)))
            AssertEq($"side {side.Id} ga[{k}]", gEl.GetString(), BitsF(ga[k]));
        AssertEq($"side {side.Id} devTechs", ss.GetProperty("devTechs").GetString(),
            Convert.ToHexString(side.DevelopmentTechs.ToBytes()).ToLowerInvariant());
    }

    foreach (var sb in facts.GetProperty("buckets").EnumerateArray())
    {
        var side = mission.Sides.First(s => s.Id == sb.GetProperty("side").GetInt32());
        var bucket = side.Buckets.First(b => b.Id == sb.GetProperty("id").GetInt16());
        AssertEq($"bucket {side.Id}/{bucket.Id} itemType", sb.GetProperty("itemType").GetInt32(), (int)bucket.ItemType);
        AssertEq($"bucket {side.Id}/{bucket.Id} devId", sb.GetProperty("devId").GetInt16(),
            bucket.Development?.DevelopmentId ?? (short)-1);
        AssertEq($"bucket {side.Id}/{bucket.Id} price", sb.GetProperty("price").GetInt32(), bucket.Price);
        AssertEq($"bucket {side.Id}/{bucket.Id} timeToBuild", sb.GetProperty("timeToBuild").GetInt32(), (int)bucket.TimeToBuild);
        AssertEq($"bucket {side.Id}/{bucket.Id} canBuy", sb.GetProperty("canBuy").GetBoolean(), side.CanBuy(bucket));
        if (bucket.Development is { } dev)
        {
            foreach (var (gEl, k) in sb.GetProperty("gas").EnumerateArray().Select((v, k) => (v, k)))
                AssertEq($"bucket {side.Id}/{bucket.Id} gas[{k}]", gEl.GetString(), BitsF(dev.Gas[k]));
            AssertEq($"bucket {side.Id}/{bucket.Id} effects", sb.GetProperty("effects").GetString(),
                Convert.ToHexString(dev.TtbmEffects).ToLowerInvariant());
        }
    }

    // ── world assembly ────────────────────────────────────────────────────
    // The stage stays NotStarted until the script's "start" step, so the
    // tape's pre-start steps exercise the handlers' real STAGE_STARTED gates.
    var hull = mission.Core.HullTypes.Values.First();
    var sector = mission.Sectors[0];
    var peers = new List<(ConnectionId Conn, Ship Ship, Sector Sector)>();
    var ships = new List<Ship>();
    var conns = new List<uint>();
    foreach (var p in root.GetProperty("players").EnumerateArray())
    {
        var ship = new Ship((short)p.GetProperty("shipId").GetInt32(), hull,
            Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = (short)p.GetProperty("side").GetInt32() };
        mission.PlaceShip(ship, sector);
        ships.Add(ship);
        conns.Add((uint)p.GetProperty("conn").GetInt32());
        peers.Add((new ConnectionId((uint)p.GetProperty("conn").GetInt32()), ship, sector));
    }
    typeof(Srv).GetMethod("TestSeedPeers", BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(server, new object[] { peers });

    // Seed each player's starting wallet / donate relationship (test setup on
    // the public PlayerWallet surface).
    var wallets = ships.Select(ship => WalletOf(server, ship)).ToList();
    foreach (var (p, i) in root.GetProperty("players").EnumerateArray().Select((v, i) => (v, i)))
    {
        wallets[i].Money = p.GetProperty("wallet").GetInt32();
        var to = p.GetProperty("donateTo").GetInt16();
        if (to >= 0)
            wallets[i].AutoDonateTarget = ships.First(s => s.Id == to);
    }

    // Seed the scripted side setup (leaders, ally groups, dev techs).
    foreach (var s in root.GetProperty("setup").EnumerateArray())
    {
        var side = mission.Sides.First(x => x.Id == s.GetProperty("side").GetInt16());
        if (s.TryGetProperty("leader", out var leader))
            side.LeaderShipId = (short)leader.GetInt16();
        if (s.TryGetProperty("allyGroup", out var ally))
            side.AllyGroup = ally.GetInt32() < 0 ? null : (sbyte)ally.GetInt32();
        if (s.TryGetProperty("devTechs", out var dev))
            side.DevelopmentTechs = TechTreeBitMask.FromBytes(Convert.FromHexString(dev.GetString()!));
    }

    // Observation: wrap the ServerHost payday hook so the production OnPayday
    // still runs (unmodified, captured at boot) while the driver records each
    // accrual event with the treasury value at payout time.
    var host = typeof(Srv).GetField("_host", BindingFlags.NonPublic | BindingFlags.Instance)!
        .GetValue(server)!;
    var paydayField = host.GetType().GetField("Payday")!;
    var original = paydayField.GetValue(host);
    var recorded = new List<(short Side, long Income, long Treasury, int Count)>();
    paydayField.SetValue(host, (Action<ISideIgc, float>)((side, income) =>
    {
        var s = (Side)side;
        recorded.Add((s.Id, (long)income, s.Money, ships.Count(x => x.SideId == s.Id)));
        ((Delegate)original!).DynamicInvoke(side, income);
    }));

    // Outbound capture: every published packet, in send order.
    var captured = new List<(uint Conn, byte[] Packet)>();
    typeof(Srv).GetField("TestPublicationCapture", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(server, (Action<ConnectionId, byte[], int, bool>)((conn, packet, _, _) =>
            captured.Add((conn.Value, packet))));

    var trackedIds = facts.GetProperty("buckets").EnumerateArray()
        .Select(b => b.GetProperty("id").GetInt16()).ToArray();
    var engine = new Engine(server, mission, ships, conns, wallets, recorded, captured, new HashSet<short>(trackedIds));
    foreach (var (step, k) in root.GetProperty("steps").EnumerateArray().Select((v, k) => (v, k)))
        engine.Apply(k, step);
    return engine.Buffer.ToString();

    static void AssertEq<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
}

/// <summary>Report-only microbenchmark: one production `Mission.Update`
/// (the side/bucket pass + the payday gate) per iteration over a funded
/// world. The C# figure is a SUPERSET of the Rust economy tick (it also
/// walks the map's sectors), so the comparison is honest about scope.</summary>
static string Bench(string art, string scriptPath, int iterations)
{
    using var document = JsonDocument.Parse(File.ReadAllBytes(scriptPath));
    var root = document.RootElement;
    using var server = Boot(art);
    var mission = server.Missions[0];
    mission.Stage = MissionStage.Started;
    var hull = mission.Core.HullTypes.Values.First();
    var sector = mission.Sectors[0];
    var peers = new List<(ConnectionId Conn, Ship Ship, Sector Sector)>();
    var ships = new List<Ship>();
    foreach (var p in root.GetProperty("players").EnumerateArray())
    {
        var ship = new Ship((short)p.GetProperty("shipId").GetInt32(), hull,
            Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = (short)p.GetProperty("side").GetInt32() };
        mission.PlaceShip(ship, sector);
        ships.Add(ship);
        peers.Add((new ConnectionId((uint)p.GetProperty("conn").GetInt32()), ship, sector));
    }
    typeof(Srv).GetMethod("TestSeedPeers", BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(server, new object[] { peers });
    var wallets = ships.Select(ship => WalletOf(server, ship)).ToList();
    mission.ApplyStartingMoneyAndInitialPayday(0.0);
    // Fund the team-money bucket so the bucket legs are live every tick.
    wallets[0].Money = 100000;
    var bucketReq = new BucketDonate { MoneyGiven = 72000, IBucket = 2 };
    typeof(Srv).GetMethod("HandleBucketDonate", BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(server, [peers[0].Conn, WalletLive(server, ships[0]), bucketReq]);
    double now = 1.0;
    void Run(int n)
    {
        for (int k = 0; k < n; k++)
        {
            now += 0.05;
            mission.Update(now);
        }
    }
    Run(10000);
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    var sw = System.Diagnostics.Stopwatch.StartNew();
    Run(iterations);
    sw.Stop();
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    return JsonSerializer.Serialize(new
    {
        engine = "csharp",
        iterations,
        nsPerStep = sw.Elapsed.TotalNanoseconds / iterations,
        allocatedBytes = allocated,
    }) + "\n";
}

static object WalletLive(Srv server, Ship ship)
{
    var all = (System.Collections.IEnumerable)typeof(Srv)
        .GetProperty("Ships", BindingFlags.NonPublic | BindingFlags.Instance)!
        .GetValue(server)!;
    foreach (var live in all)
        if (ReferenceEquals(live.GetType().GetProperty("Ship")!.GetValue(live), ship))
            return live;
    throw new InvalidOperationException("not a live peer");
}

static Srv Boot(string art)
{
    var config = new SrvConfig
    {
        ArtPath = art,
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        Broadcast = new() { MinUpdateHz = 2, ShipUpdateModel = "native" },
        Games =
        [
            new()
            {
                Name = "RS-H48 economy", Map = "XXV_simple.igc", Teams = 2,
                CivIds = [1, 3], SideNames = ["Alpha", "Bravo"],
            },
        ],
    };
    var server = new Srv { SpawnInitialMinersAtBoot = false };
    server.Boot(config);
    return server;
}

static Allegiance.Server.PlayerWallet WalletOf(Srv server, Ship ship)
{
    var all = (System.Collections.IEnumerable)typeof(Srv)
        .GetProperty("Ships", BindingFlags.NonPublic | BindingFlags.Instance)!
        .GetValue(server)!;
    foreach (var live in all)
    {
        if (ReferenceEquals(live.GetType().GetProperty("Ship")!.GetValue(live), ship))
            return (Allegiance.Server.PlayerWallet)live.GetType().GetProperty("Wallet")!.GetValue(live)!;
    }
    throw new InvalidOperationException("ship is not a live peer");
}

/// <summary>The step applier: one canonical row per observation, in the fixed
/// trace format shared with the Rust driver. Outcome tokens label the C#
/// handler's own decision, computed from the public gates BEFORE the call and
/// cross-checked by the state after it (any mismatch would show up as a state
/// or message divergence in the comparator).</summary>
sealed class Engine(Srv server, Mission mission, List<Ship> ships, List<uint> conns,
    List<Allegiance.Server.PlayerWallet> wallets, List<(short, long, long, int)> recorded,
    List<(uint, byte[])> captured, HashSet<short> _trackedBuckets)
{
    private readonly MethodInfo _bucketDonate = Handler("HandleBucketDonate");
    private readonly MethodInfo _playerDonate = Handler("HandlePlayerDonate");
    private readonly MethodInfo _autoDonate = Handler("HandleAutoDonate");
    private readonly MethodInfo _requestMoney = Handler("HandleRequestMoney");
    private readonly MethodInfo _giveSideMoney = Handler("GiveSideMoney");
    private readonly MethodInfo _broadcastAttr = Handler("BroadcastSideAttributeChange");
    private readonly MethodInfo _flush = typeof(Srv).GetMethod("FlushBroadcastSnapshots",
        BindingFlags.NonPublic | BindingFlags.Instance)!;
    private readonly PropertyInfo _nextPayday = typeof(Mission)
        .GetProperty("NextPaydayTime", BindingFlags.NonPublic | BindingFlags.Instance)!;
    public StringBuilder Buffer { get; } = new();

    private static MethodInfo Handler(string name) =>
        typeof(Srv).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

    public void Apply(int k, JsonElement step)
    {
        var mode = step.GetProperty("mode").GetString()!;
        string outcome;
        switch (mode)
        {
            case "start":
                mission.Stage = MissionStage.Started;
                mission.ApplyStartingMoneyAndInitialPayday(Time(step, "now"));
                outcome = "initial";
                break;
            case "tick":
                mission.Update(Time(step, "now"));
                outcome = "tick";
                break;
            case "giveside":
            {
                var side = Side(step.GetProperty("side").GetInt16());
                var money = step.GetProperty("money").GetInt64();
                var before = side.Money;
                _giveSideMoney.Invoke(server, [side, money]);
                // GiveSideMoney calls OnPayday directly (not through the
                // ServerHost hook), so the observation is derived from the
                // treasury around the call — fsmission.cpp:1780's zero
                // early-return raises no event.
                if (money != 0)
                {
                    var applied = money < 0 ? 0 : money;
                    var count = ships.Count(x => x.SideId == side.Id);
                    recorded.Add((side.Id, applied, before + applied, count));
                }
                outcome = "ok";
                break;
            }
            case "bucketdonate":
                outcome = BucketDonate(step);
                break;
            case "playerdonate":
                outcome = PlayerDonate(step);
                break;
            case "autodonate":
                outcome = AutoDonate(step);
                break;
            case "requestmoney":
                outcome = RequestMoney(step);
                break;
            case "walletset":
                wallets[step.GetProperty("player").GetInt32()].Money = step.GetProperty("money").GetInt32();
                outcome = "ok";
                break;
            case "sidemoneyset":
                Side(step.GetProperty("side").GetInt16()).Money = step.GetProperty("money").GetInt64();
                outcome = "ok";
                break;
            case "gaset":
            {
                var side = Side(step.GetProperty("side").GetInt16());
                var gas = step.GetProperty("gas").EnumerateArray()
                    .Select(x => BitConverter.UInt32BitsToSingle(uint.Parse(x.GetString()!, NumberStyles.HexNumber)))
                    .ToArray();
                side.GlobalAttributes = GlobalAttributeSet.FromArray(gas);
                _broadcastAttr.Invoke(server, [mission, side]);
                outcome = "ok";
                break;
            }
            case "leaderset":
                Side(step.GetProperty("side").GetInt16()).LeaderShipId = step.GetProperty("ship").GetInt16();
                outcome = "ok";
                break;
            case "allyset":
            {
                var group = step.GetProperty("allyGroup").GetInt32();
                Side(step.GetProperty("side").GetInt16()).AllyGroup = group < 0 ? null : (sbyte)group;
                outcome = "ok";
                break;
            }
            default:
                throw new InvalidOperationException($"unknown mode {mode}");
        }
        Dump(k, mode, outcome);
    }

    private string BucketDonate(JsonElement step)
    {
        var i = step.GetProperty("player").GetInt32();
        var side = Side(ships[i].SideId!.Value);
        var given = step.GetProperty("amount").GetInt32();
        var bucketId = step.GetProperty("bucket").GetInt16();
        string outcome;
        if (mission.Stage != MissionStage.Started) outcome = "stage";
        else if (side.Buckets.All(b => b.Id != bucketId)) outcome = "nobucket";
        else if (given < 0) outcome = "negative";
        else if (wallets[i].Money < given) outcome = "funds";
        else outcome = "ok";
        if (outcome is "ok" or "funds" or "negative")
        {
            var req = new BucketDonate { MoneyGiven = given, IBucket = bucketId };
            _bucketDonate.Invoke(server, [Peer(i), LiveOf(ships[i]), req]);
        }
        return outcome;
    }

    private string PlayerDonate(JsonElement step)
    {
        var i = step.GetProperty("player").GetInt32();
        var given = step.GetProperty("amount").GetInt32();
        var to = step.GetProperty("to").GetInt16();
        var ship = ships[i];
        var donorSide = ship.SideId!.Value;
        string outcome;
        if (mission.Stage != MissionStage.Started) outcome = "stage";
        else if (given <= 0) outcome = "nonpositive";
        else if (wallets[i].Money < given) outcome = "funds";
        else
        {
            var target = ships.FirstOrDefault(s => s.Id == to);
            var sameOrAllied = target is not null && AlliedSides(donorSide, target.SideId!.Value);
            if (target is null || !sameOrAllied) outcome = "echo";
            else if (target.Id != ship.Id
                     && (wallets[ships.IndexOf(target)].Money < 0
                         || (long)wallets[ships.IndexOf(target)].Money + given > int.MaxValue))
                outcome = "guard";
            else outcome = "transfer";
        }
        if (outcome is not ("stage" or "nonpositive" or "funds"))
        {
            var req = new PlayerDonate { MoneyGiven = given, ShipID = to };
            _playerDonate.Invoke(server, [Peer(i), LiveOf(ship), req]);
        }
        return outcome;
    }

    private string AutoDonate(JsonElement step)
    {
        var i = step.GetProperty("player").GetInt32();
        var to = step.GetProperty("to").GetInt16();
        var amount = step.GetProperty("amount").GetInt32();
        var ship = ships[i];
        var side = Side(ship.SideId!.Value);
        string outcome;
        if (mission.Stage != MissionStage.Started) outcome = "stage";
        else if (amount < -1 || amount >= 0 && wallets[i].Money < 0) outcome = "amount";
        else
        {
            var clamped = amount >= 0 ? Math.Min(amount, wallets[i].Money) : amount;
            if (clamped == -1)
            {
                if (side.LeaderShipId != ship.Id) outcome = "notleader";
                else if (to < 0 || to == ship.Id
                         || ships.Find(s => s.Id == to && s.SideId == ship.SideId) is null)
                    outcome = "notarget";
                else
                {
                    var target = ships.First(s => s.Id == to && s.SideId == ship.SideId);
                    outcome = WalletOf(target).AutoDonateTarget is null ? "toggleon" : "toggleoff";
                }
            }
            else
            {
                // Mirror SetAutoDonate's chain resolution and gift guards
                // (fsship.cpp:1300-1340) for the label; the handler does the
                // real work.
                string? resolved = null;
                if (to >= 0 && to != ship.Id)
                {
                    var target = ships.Find(s => s.Id == to && s.SideId == ship.SideId);
                    if (target is not null)
                    {
                        var targetDonatesTo = WalletOf(target).AutoDonateTarget;
                        if (targetDonatesTo is null) resolved = target.Id.ToString();
                        else if (targetDonatesTo.Id == ship.Id) resolved = target.Id.ToString();
                        else resolved = targetDonatesTo.Id.ToString();
                    }
                }
                if (clamped != 0 && resolved is not null
                    && ships.Find(s => s.Id == short.Parse(resolved)) is { } receiver
                    && receiver.Id != ship.Id
                    && (WalletOf(receiver).Money < 0
                        || (long)WalletOf(receiver).Money + clamped > int.MaxValue))
                    outcome = "gift";
                else outcome = "set";
            }
        }
        var leaderBefore = side.LeaderShipId;
        if (outcome is not ("stage" or "amount" or "notleader" or "notarget" or "gift"))
        {
            var req = new AutoDonate { SidDonateTo = to, Amount = step.GetProperty("amount").GetInt32() };
            _autoDonate.Invoke(server, [Peer(i), LiveOf(ship), req]);
        }
        if (side.LeaderShipId is { } nowLeader && nowLeader != leaderBefore)
            outcome = $"leader:{nowLeader}";
        return outcome;
    }

    private string RequestMoney(JsonElement step)
    {
        var i = step.GetProperty("player").GetInt32();
        var amount = step.GetProperty("amount").GetInt32();
        var hidFor = (short)step.GetProperty("hidFor").GetInt32();
        var ship = ships[i];
        var sideId = ship.SideId!.Value;
        string outcome;
        if (mission.Stage != MissionStage.Started) outcome = "stage";
        else if (amount <= 0) outcome = "nonpositive";
        else
        {
            // Mirror the recipient resolution (FedSrv.CPP:5377-5395) for the
            // label only; the handler does the real work.
            int? recipient = null;
            var ad = wallets[i].AutoDonateTarget;
            if (ad is not null)
            {
                var adIdx = ships.IndexOf(ad);
                if (adIdx >= 0 && wallets[adIdx].Money >= amount) recipient = adIdx;
            }
            if (recipient is null)
            {
                var moneyMax = amount - 1;
                for (var j = 0; j < ships.Count; j++)
                {
                    if (j == i || ships[j].SideId != sideId) continue;
                    if (wallets[j].Money > moneyMax)
                    {
                        moneyMax = wallets[j].Money;
                        recipient = j;
                    }
                }
            }
            outcome = recipient is null ? "dropped" : $"forwarded:{ships[recipient.Value].Id}";
        }
        if (outcome is not ("stage" or "nonpositive" or "dropped"))
        {
            var req = new RequestMoney { Amount = amount, ShipIdRequest = ship.Id, HidFor = hidFor };
            _requestMoney.Invoke(server, [Peer(i), LiveOf(ship), req]);
        }
        return outcome;
    }

    private bool AlliedSides(short a, short b)
    {
        if (a == b) return true;
        var sa = mission.Sides.FirstOrDefault(s => s.Id == a);
        var sb = mission.Sides.FirstOrDefault(s => s.Id == b);
        if (sa is null || sb is null) return false;
        if (sa.AllyGroup is not { } ga) return false;
        return ga == sb.AllyGroup;
    }

    private Allegiance.Server.PlayerWallet WalletOf(Ship ship) =>
        wallets[ships.IndexOf(ship)];

    private ConnectionId Peer(int i) => new(conns[i]);

    private object LiveOf(Ship ship)
    {
        var all = (System.Collections.IEnumerable)typeof(Srv)
            .GetProperty("Ships", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(server)!;
        foreach (var live in all)
            if (ReferenceEquals(live.GetType().GetProperty("Ship")!.GetValue(live), ship))
                return live;
        throw new InvalidOperationException("not a live peer");
    }

    private Side Side(short id) => mission.Sides.First(s => s.Id == id);

    private double Time(JsonElement step, string key) =>
        BitConverter.UInt64BitsToDouble(ulong.Parse(step.GetProperty(key).GetString()!, NumberStyles.HexNumber));

    // ── canonical dump ─────────────────────────────────────────────────────

    private void Dump(int k, string mode, string outcome)
    {
        var sb = Buffer;
        sb.Append($"step|{k}|cmd|{mode}|{outcome}\n");
        _flush.Invoke(server, []);
        foreach (var (conn, packet) in captured)
        {
            // Filter to the economy message set: the recorded 450 s tick also
            // runs the treasure subsystem, whose DESTROY_TREASURE(30) traffic
            // is outside RS-H48's scope (documented in the report). Every
            // economy packet is single-message, so the filter is exact.
            bool economy = true;
            foreach (var message in FedPacket.Unpack(packet))
            {
                ushort fmid = (ushort)(message[2] | message[3] << 8);
                if (!EconomyFmids.Contains(fmid)) { economy = false; break; }
            }
            if (economy)
                sb.Append($"step|{k}|msg|{conn}|{Convert.ToHexString(packet).ToLowerInvariant()}\n");
        }
        captured.Clear();
        foreach (var (sideId, income, treasury, count) in recorded)
        {
            string detail;
            if (count == 0) detail = "noplayers";
            else
            {
                var delta = treasury / count;
                detail = delta <= 0 ? "nodelta" : $"paid:{delta}";
            }
            sb.Append($"step|{k}|payday|{sideId}|{income}|{detail}\n");
        }
        recorded.Clear();
        for (var i = 0; i < ships.Count; i++)
            sb.Append($"step|{k}|wallet|{i}|{wallets[i].Money}\n");
        foreach (var s in mission.Sides)
            sb.Append($"step|{k}|side|{s.Id}|{s.Money}\n");
        foreach (var s in mission.Sides)
            foreach (var b in s.Buckets)
                if (Tracked(b.Id))
                    sb.Append($"step|{k}|bucket|{s.Id}|{b.Id}|{b.InvestedMoney}|{b.InvestedMilliseconds}|{(b.Completed ? 1 : 0)}|{b.PercentComplete}\n");
        foreach (var s in mission.Sides)
            sb.Append($"step|{k}|ga|{s.Id}|{string.Join("|", s.GlobalAttributes.ToArray().Select(Bits))}\n");
        foreach (var s in mission.Sides)
            sb.Append($"step|{k}|devtechs|{s.Id}|{Convert.ToHexString(s.DevelopmentTechs.ToBytes()).ToLowerInvariant()}\n");
        foreach (var s in mission.Sides)
            sb.Append($"step|{k}|leader|{s.Id}|{(s.LeaderShipId is { } l ? l.ToString() : "null")}\n");
        sb.Append($"step|{k}|nextpayday|{Bits((double)_nextPayday.GetValue(mission)!)}\n");
    }

    private bool Tracked(short id) => _trackedBuckets.Contains(id);

    private static readonly HashSet<ushort> EconomyFmids =
    [
        DevCompleted.Fmid, MoneyChange.Fmid, BucketStatus.Fmid, SideTechChange.Fmid,
        SideAttributeChange.Fmid, SetWingId.Fmid, Payday.Fmid, AutoDonateUpdate.Fmid,
        SetTeamLeader.Fmid, Allegiance.Core.Wire.RequestMoney.Fmid,
    ];

    private static string Bits(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");
    private static string Bits(double d) => BitConverter.DoubleToUInt64Bits(d).ToString("x16");
}