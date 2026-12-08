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

namespace RsJoinOracle;

/// <summary>
/// Independent C# oracle for RS-H53 (mission create/join/export/seat). Every
/// mode drives the UNCHANGED production server: `diff` boots a real
/// <see cref="Srv"/> on the artwork corpus and replays an authored action
/// script through the production datagram handler
/// (`Server.TestProcessDatagram`) plus the production side-select drain
/// (`AdvanceSideSelection`), capturing the exact outbound packets (recipient
/// included) through the server's own `_testSendCapture` seam. `probe` prints
/// the booted mission's world fixture (sectors, warps, stations, asteroids,
/// hulls, mission params, catalogs) so the Rust engine is pinned to the real
/// artwork corpus. No production source is modified.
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
        // The booted server writes megabytes of [boot]/[join] console lines;
        // the canonical dump is the only thing this tool may print on stdout.
        var stdout = Console.Out;
        if (Environment.GetEnvironmentVariable("RS_JOIN_TRACE") == "1") Console.SetOut(Console.Error);
        else Console.SetOut(TextWriter.Null);
        try
        {
            int status = args.FirstOrDefault() switch
            {
                "diff" => Diff.Run(args[1], stdout),
                "probe" => Probe.Run(stdout),
                "bench" => Bench.Run(args.Length > 1 ? int.Parse(args[1]) : 1000, stdout),
                "client" => Live.ClientMode(args[1], stdout),
                "server" => Live.Server(stdout),
                _ => Fail("usage: diff <script> | probe | bench <n> | client <port> | server"),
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

    /// <summary>Boot the production server on the script's map with its shared
    /// fixture. The static-map catalog and the side display data are fixture
    /// data owned by RS-H17/H18, pinned from the script.</summary>
    internal static Srv Boot(JsonNode configNode)
    {
        var server = new Srv { SimulationRandom = new Random(20261207) };
        JsonNode? mission0 = configNode["missions"]?.AsArray() is { Count: > 0 } scripted
            ? scripted[0] : null;
        var game = new GameConfig
        {
            Name = "RS-H53 join",
            Map = configNode["map"]?.GetValue<string>() ?? "XXV_simple.igc",
            Teams = mission0?["sides"]?.AsArray().Count ?? 2,
            CivIds = [1, 3],
            SideNames = ["Alpha", "Bravo"],
            Password = mission0?["password"]?.GetValue<string>() ?? "",
        };
        if (configNode["maxPlayersPerTeam"] is { } maxPlayers)
            game.MaxPlayersPerTeam = maxPlayers.GetValue<int>();
        if (configNode["maxTeamImbalance"] is { } imbalance)
            game.MaxTeamImbalance = imbalance.GetValue<int>();
        if (configNode["squadGame"]?.GetValue<bool>() == true)
            game.SquadGame = true;
        var config = new Cfg
        {
            ArtPath = ArtRoot(),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            Games = [game],
        };
        server.Boot(config);
        // The join burst is captured through the production send hook; the
        // snapshot publisher is bypassed so `SendPeer` takes the direct
        // `PublishBytes` path (the serial build's path).
        Set(server, "_broadcastPublisher", null);
        Set(server, "_shutdown", false);
        // A synthetic peer has no transport address: every peer gets the same
        // canonical loopback key.
        typeof(Srv).GetProperty("TestPeerAddressOverride", F)!
            .SetValue(server, new Func<ConnectionId, IPAddress?>(_ => IPAddress.Loopback));
        // Pin the fixture's catalogue and side display data from the script.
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
            for (int i = 0; i < sides.Count; i++)
            {
                var side = mission.Sides[i];
                var node = sides[i]!;
                if (node["civId"]!.GetValue<int>() != side.Civilization.CivilizationId)
                    throw new InvalidDataException(
                        $"script side {i} civ {node["civId"]} != map civ " +
                        $"{side.Civilization.CivilizationId}");
                if (node["name"]!.GetValue<string>() != side.Name)
                    throw new InvalidDataException(
                        $"script side {i} name != map side name '{side.Name}'");
                var expectedBits = new[]
                {
                    BitConverter.SingleToUInt32Bits(side.ColorR),
                    BitConverter.SingleToUInt32Bits(side.ColorG),
                    BitConverter.SingleToUInt32Bits(side.ColorB),
                    BitConverter.SingleToUInt32Bits(side.ColorA),
                };
                var bits = node["rgba"]!.AsArray().Select(v => v!.AsValue().TryGetValue<uint>(out var u)
                    ? u : unchecked((uint)v.AsValue().GetValue<int>())).ToArray();
                if (!bits.SequenceEqual(expectedBits))
                    throw new InvalidDataException(
                        $"script side {i} rgba != map side colour ({string.Join(",", expectedBits)})");
            }
        }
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
