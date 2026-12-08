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

namespace RsSocialOracle;

/// <summary>
/// Independent C# oracle for RS-H55 (lobby commands and moderation).
/// `diff` boots the UNCHANGED production server on the artwork corpus and
/// replays an authored social action script through the production datagram
/// handler (`Server.TestProcessDatagram`), capturing each outbound packet
/// (recipient + exact message bytes) through the server's own
/// `_testSendCapture` seam. `probe` prints the booted mission's world fixture
/// so the Rust engine sees the same map, catalogs and params block.
/// No production source is modified.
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
        var stdout = Console.Out;
        if (Environment.GetEnvironmentVariable("RS_SOCIAL_TRACE") == "1") Console.SetOut(Console.Error);
        else Console.SetOut(TextWriter.Null);
        try
        {
            int status = args.FirstOrDefault() switch
            {
                "diff" => Diff.Run(args[1], stdout),
                "probe" => Probe.Run(args[1], stdout),
                "bench" => Bench.Run(args[1], stdout),
                "client" => Live.ClientMode(args[1], stdout),
                "server" => Live.Server(args[1], stdout),
                _ => Fail("usage: diff <script> | probe <config> | bench <script> | client <port> | server"),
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

    /// <summary>The production server's <see cref="GameConfig"/> for a script's
    /// config block plus the social knobs (budget, readiness, countdown,
    /// moderators).</summary>
    internal static GameConfig Game(JsonNode configNode)
    {
        JsonNode? mission0 = configNode["missions"]?.AsArray() is { Count: > 0 } scripted
            ? scripted[0] : null;
        int teams = configNode["teams"]?.GetValue<int>()
            ?? mission0?["sides"]?.AsArray().Count ?? 2;
        JsonArray? civIds = configNode["civIds"]?.AsArray();
        JsonArray? sideNames = configNode["sideNames"]?.AsArray();
        var game = new GameConfig
        {
            Name = "RS-H55 social",
            Map = configNode["map"]?.GetValue<string>() ?? "XXV_simple.igc",
            Teams = teams,
            CivIds = civIds is { Count: > 0 }
                ? civIds.Select(v => v!.GetValue<int>()).ToArray()
                : new[] { 1, 3 },
            SideNames = sideNames is { Count: > 0 }
                ? sideNames.Select(v => v!.GetValue<string>()).ToArray()
                : new[] { "Alpha", "Bravo", "Charlie" }.Take(Math.Min(teams, 3)).ToArray(),
            Password = mission0?["password"]?.GetValue<string>() ?? "",
        };
        if (configNode["maxPlayersPerTeam"] is { } maxPlayers)
            game.MaxPlayersPerTeam = maxPlayers.GetValue<int>();
        if (configNode["maxTeamImbalance"] is { } imbalance)
            game.MaxTeamImbalance = imbalance.GetValue<int>();
        if (configNode["allowDefections"] is { } defections)
            game.AllowDefections = defections.GetValue<bool>();
        if (configNode["squadGame"]?.GetValue<bool>() == true)
            game.SquadGame = true;
        if (configNode["autoStart"] is { } autoStart) game.AutoStart = autoStart.GetValue<bool>();
        if (configNode["minPlayersPerTeam"] is { } minPlayers) game.MinPlayersPerTeam = minPlayers.GetValue<int>();
        if (configNode["minimumPlayersPerTeam"] is { } minimum) game.MinimumPlayersPerTeam = minimum.GetValue<int>();
        if (configNode["allowEmptyTeams"] is { } empty) game.AllowEmptyTeams = empty.GetValue<bool>();
        if (configNode["startCountdownSeconds"] is { } countdown)
            game.StartCountdownSeconds = countdown.GetValue<double>();
        if (configNode["lockTeamSettings"]?.GetValue<bool>() == true)
            game.LockTeamSettings = true;
        return game;
    }

    /// <summary>Boot the production server on the script's map with its shared
    /// fixture and the social knobs.</summary>
    internal static Srv Boot(JsonNode configNode)
    {
        var server = new Srv { SimulationRandom = new Random(20261208) };
        var transport = new TransportConfig();
        if (configNode["chatBudgetMax"] is { } budgetMax)
            transport.ChatBudgetMax = budgetMax.GetValue<int>();
        if (configNode["chatBudgetCost"] is { } budgetCost)
            transport.ChatBudgetCost = budgetCost.GetValue<int>();
        if (configNode["chatBudgetRefillPerTick"] is { } budgetRefill)
            transport.ChatBudgetRefillPerTick = budgetRefill.GetValue<int>();
        var config = new Cfg
        {
            ArtPath = ArtRoot(),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            Games = [Game(configNode)],
            Transport = transport,
        };
        if (configNode["moderatorAccounts"] is JsonArray accounts)
            config.ModeratorAccounts = accounts.Select(a => a!.GetValue<string>()).ToArray();
        server.Boot(config);
        // The social plane's packets are captured through the production send
        // hook; the snapshot publisher is bypassed so `SendPeer` takes the
        // direct `PublishBytes` path.
        Set(server, "_broadcastPublisher", null);
        Set(server, "_shutdown", false);
        typeof(Srv).GetProperty("TestPeerAddressOverride", F)!
            .SetValue(server, new Func<ConnectionId, IPAddress?>(_ => IPAddress.Loopback));
        var maps = new List<StaticMapRecord>();
        foreach (JsonNode? node in configNode["maps"]?.AsArray() ?? new JsonArray())
        {
            maps.Add(new StaticMapRecord(
                node!["file"]!.GetValue<string>(),
                node["friendly"]!.GetValue<string>(),
                node["teams"]!.GetValue<int>()));
        }
        Set(server, "_staticMaps", maps.ToArray());
        var missionList = configNode["missions"]!.AsArray();
        if (missionList.Count == 0)
        {
            var missions = (IList)Get(server, "_missions")!;
            missions.Clear();
        }
        else
        {
            var mission = server.Missions[0];
            var spec = missionList[0]!;
            if (spec["over"]?.GetValue<bool>() == true)
                mission.Stage = MissionStage.Over;
            else if (spec["stage"] is { } stage)
                mission.Stage = (MissionStage)stage.GetValue<int>();
            if (spec["lockSides"]?.GetValue<bool>() == true)
                mission.LockSides = true;
            var sides = spec["sides"]!.AsArray();
            if (sides.Count != mission.Sides.Count)
                throw new InvalidDataException(
                    $"script has {sides.Count} sides, map has {mission.Sides.Count}");
        }
        return server;
    }

    internal static string ArtRoot()
    {
        var env = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH");
        return env is { Length: > 0 } value ? value
            : Allegiance.Core.ExternalPaths.Resolve(Allegiance.Core.ExternalResourceKind.Artwork);
    }

    /// <summary>The packets the server emitted since the last clear.</summary>
    internal sealed class Capture
    {
        internal readonly List<JsonObject> Packets = [];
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
                rows.Add(new JsonObject { ["fmid"] = (int)fmid, ["hex"] = Hex(message) });
            }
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
}
