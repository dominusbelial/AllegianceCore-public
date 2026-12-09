using System.Collections;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Cfg = Allegiance.Server.ServerConfig;
using Srv = Allegiance.Server.Server;

namespace RsRotationOracle;

/// <summary>
/// Independent C# oracle for RS-H52B (restart and rotation). Every mode drives
/// the UNCHANGED production server: `diff` boots a real <see cref="Srv"/> on the
/// artwork corpus, seats peers through the production logon/position paths, then
/// runs the production game-over rotation (`DeclareGameOver`) and the P765
/// migration drain (`DrainPendingRotation`) and the P598 timer
/// (`AdvanceAutoRestarts`) under an injected simulation clock, capturing the
/// exact outbound packets (recipient included) through the server's own
/// `_testSendCapture` seam. No production source is modified.
/// </summary>
internal static class Program
{
    internal const BindingFlags F = BindingFlags.Instance | BindingFlags.Static
        | BindingFlags.NonPublic | BindingFlags.Public;

    internal static object? Get(object target, string name) =>
        target.GetType().GetField(name, F)!.GetValue(target);

    internal static void Set(object target, string name, object? value) =>
        target.GetType().GetField(name, F)!.SetValue(target, value);

    internal static object? Call(object target, string name, params object?[] args) =>
        target.GetType().GetMethod(name, F)!.Invoke(target, args);

    internal static JsonNode Parse(string path) => JsonNode.Parse(File.ReadAllText(path))!;

    internal static string Print<T>(T value) =>
        JsonSerializer.Serialize(Sort(JsonSerializer.SerializeToNode(value)!), new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });

    internal static JsonNode Sort(JsonNode node) => node switch
    {
        JsonObject obj => new JsonObject(obj.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, p.Value is null ? null : Sort(p.Value)))),
        JsonArray array => new JsonArray(array.Select(v => v is null ? null : Sort(v)).ToArray()),
        _ => node.DeepClone(),
    };

    public static int Main(string[] args)
    {
        // The booted server writes megabytes of [boot]/[gameover] console lines;
        // the canonical dump is the only thing this tool may print on stdout.
        var stdout = Console.Out;
        if (Environment.GetEnvironmentVariable("RS_ROTATION_TRACE") == "1") Console.SetOut(Console.Error);
        else Console.SetOut(TextWriter.Null);
        try
        {
            int status = args.FirstOrDefault() switch
            {
                "diff" => Diff.Run(args[1], stdout),
                _ => Fail("usage: diff <script>"),
            };
            return status;
        }
        catch (Exception e)
        {
            Console.SetOut(stdout);
            Console.Error.WriteLine($"oracle error: {e}");
            return 1;
        }
        finally
        {
            Console.SetOut(stdout);
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    internal static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    internal static JsonObject GoalsJson(MissionGoals goals) => new()
    {
        ["artifacts"] = (int)goals.Artifacts,
        ["conquest"] = (int)goals.ConquestPercentage,
        ["flags"] = (int)goals.Flags,
        ["gameLengthSeconds"] = BitConverter.SingleToUInt32Bits(goals.GameLengthSeconds),
        ["kills"] = (int)goals.TeamKills,
        ["territory"] = (int)goals.TerritoryPercentage,
        ["teamMoney"] = BitConverter.SingleToUInt32Bits(goals.TeamMoney),
    };

    internal static MissionGoals GoalsOf(JsonNode node)
    {
        var goals = new MissionGoals();
        if (node["conquest"] is { } conquest) goals.ConquestPercentage = (short)conquest.GetValue<int>();
        if (node["territory"] is { } territory) goals.TerritoryPercentage = (short)territory.GetValue<int>();
        if (node["kills"] is { } kills) goals.TeamKills = (short)kills.GetValue<int>();
        if (node["flags"] is { } flags) goals.Flags = (short)flags.GetValue<int>();
        if (node["artifacts"] is { } artifacts) goals.Artifacts = (short)artifacts.GetValue<int>();
        if (node["teamMoney"] is { } money) goals.TeamMoney = money.GetValue<float>();
        if (node["gameLengthSeconds"] is { } seconds) goals.GameLengthSeconds = seconds.GetValue<float>();
        return goals;
    }

    /// <summary>Boot the production server from the script's game list. The
    /// static-map catalog and side display data are production data loaded from
    /// the artwork corpus (ALLEGIANCE_ARTWORK_PATH, as the server itself does).</summary>
    internal static Srv Boot(JsonNode script)
    {
        var server = new Srv { SimulationRandom = new Random(script["serverSeed"]!.GetValue<int>()) };
        var games = new List<GameConfig>();
        foreach (JsonNode? node in script["games"]!.AsArray())
        {
            var game = new GameConfig
            {
                Name = node!["name"]!.GetValue<string>(),
                Map = node["map"]?.GetValue<string>() ?? "XXV_simple.igc",
                Teams = node["teams"]!.GetValue<int>(),
                CivIds = node["civIds"]!.AsArray().Select(v => v!.GetValue<int>()).ToArray(),
                SideNames = node["sideNames"]!.AsArray().Select(v => v!.GetValue<string>()).ToArray(),
                CivSeed = node["civSeed"]?.GetValue<int>(),
                CivRotation = node["civRotation"]?.GetValue<string>() ?? "off",
                HomeSwap = node["homeSwap"]?.GetValue<string>() ?? "off",
                AutoRestart = node["autoRestart"]?.GetValue<bool>() ?? false,
                RestartCountdownSeconds = node["restartCountdownSeconds"]?.GetValue<double>(),
                Goals = node["goals"] is { } goals ? GoalsOf(goals) : new MissionGoals(),
            };
            if (node["mapGen"] is { } mapGen)
            {
                game.MapGen = new MapGenConfig { Type = mapGen["type"]!.GetValue<string>(), Seed = mapGen["seed"]?.GetValue<int>() };
            }
            games.Add(game);
        }
        var showcase = new ShowcaseConfig();
        if (script["mapRotation"] is { } rotation)
        {
            var entries = rotation["entries"]!.AsArray().Select(e =>
            {
                var entry = new MapRotationEntry();
                if (e!["map"] is { } map) entry.Map = map.GetValue<string>();
                if (e["mapGen"] is { } mapGen)
                {
                    entry.MapGen = new MapGenConfig
                    {
                        Type = mapGen["type"]!.GetValue<string>(),
                        Seed = mapGen["seed"]?.GetValue<int>(),
                        PlayerSectorTreasures = mapGen["playerSectorTreasures"]?.GetValue<int>(),
                        NeutralSectorTreasures = mapGen["neutralSectorTreasures"]?.GetValue<int>(),
                    };
                }
                return entry;
            }).ToArray();
            showcase.MapRotation = new MapRotationConfig
            {
                Mode = rotation["mode"]!.GetValue<string>(),
                Seed = rotation["seed"]?.GetValue<int>(),
                Entries = entries,
            };
        }
        if (script["goalRotation"] is { } goalRotation)
        {
            showcase.GoalRotation = new GoalRotationConfig
            {
                Mode = goalRotation["mode"]!.GetValue<string>(),
                Entries = goalRotation["entries"]!.AsArray().Select(e => new GoalRotationEntry
                {
                    Name = e!["name"]!.GetValue<string>(),
                    Goals = GoalsOf(e["goals"]!),
                }).ToArray(),
            };
        }
        var config = new Cfg
        {
            ArtPath = ArtRoot(),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            Showcase = showcase,
            Games = games,
            LiveSettings = new LiveSettingsConfig
            {
                AutoNextMatch = new AutoNextMatchConfig
                {
                    Enabled = script["autoNextMatch"]!["enabled"]!.GetValue<bool>(),
                    IntermissionSeconds = script["autoNextMatch"]!["intermissionSeconds"]!.GetValue<double>(),
                },
            },
        };
        server.Boot(config);
        // The packets are captured through the production send hook; the snapshot
        // publisher is bypassed so `SendPeer` takes the direct path.
        Set(server, "_broadcastPublisher", null);
        Set(server, "_shutdown", false);
        typeof(Srv).GetProperty("TestPeerAddressOverride", F)!
            .SetValue(server, new Func<ConnectionId, IPAddress?>(_ => IPAddress.Loopback));
        return server;
    }

    internal static string ArtRoot()
    {
        var env = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH");
        return env is { Length: > 0 } value ? value
            : Allegiance.Core.ExternalPaths.Resolve(Allegiance.Core.ExternalResourceKind.Artwork);
    }

    /// <summary>The packets the server emitted since the last clear, one row per
    /// packet, with the recipient and every packed message's exact bytes.</summary>
    internal sealed class Capture
    {
        internal readonly List<JsonObject> Packets = [];
        internal readonly HashSet<int>? Filter;
        internal Capture(HashSet<int>? filter) => Filter = filter;
        internal void Attach(Srv server) =>
            Set(server, "_testSendCapture", new Action<ConnectionId, byte[]>(Add));

        internal void Add(ConnectionId peer, byte[] packet)
        {
            byte[][] messages;
            try { messages = FedPacket.Unpack(packet); }
            catch (FedCrcException) { return; }
            if (messages.Length == 0) return;
            var rows = new JsonArray();
            foreach (var message in messages)
            {
                ushort fmid = FedMessageHeader.Read(message).Fmid;
                if (Filter is not null && !Filter.Contains(fmid)) continue;
                rows.Add(new JsonObject { ["fmid"] = (int)fmid, ["hex"] = Hex(message) });
            }
            if (rows.Count == 0) return;
            Packets.Add(new JsonObject
            {
                ["messages"] = rows,
                ["recipient"] = peer.Value,
            });
        }
    }

    internal static void Dispatch(Srv server, uint peer, byte[] message) =>
        Call(server, "TestProcessDatagram", new ConnectionId(peer),
            FedPacket.Pack(new[] { message }));

    /// <summary>The transport's accept-time join: seed the pre-logon clock the way
    /// production does (solely so the handler behaves as production).</summary>
    internal static void Join(Srv server, uint peer)
    {
        var since = (Dictionary<ConnectionId, long>)Get(server, "_preLogonSinceMs")!;
        since[new ConnectionId(peer)] = Environment.TickCount64;
    }

    internal static void Logon(Srv server, uint peer, string name, uint cookie) =>
        Dispatch(server, peer, new LogonRequest
        {
            CharacterName = name,
            FedsrvVer = LogonRequest.MsgVer,
            DwCookie = cookie == 0 ? uint.MaxValue : cookie,
            CrcFileList = -1,
        }.Encode());
}
