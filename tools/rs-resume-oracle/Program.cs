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

namespace RsResumeOracle;

/// <summary>
/// Independent C# oracle for RS-H57 (reconnect grace and side departure). Every
/// mode drives the UNCHANGED production server: `diff` boots a real
/// <see cref="Srv"/> on the artwork corpus, seats peers through the production
/// logon/position paths, arms the production grace (`reconnect.enabled` /
/// `graceSeconds`), and runs the production `ReleasePeerWithReason` /
/// `TryResumeParkedPeer` / `AdvanceReconnectGrace` /
/// `DropParkedShipsForMission` / `MoveToTeamLobby` paths under an injected
/// simulation clock, capturing the exact outbound packets (recipient included)
/// through the server's own `_testSendCapture` seam. No production source is
/// modified.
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
        // The booted server writes megabytes of [boot]/[reconnect] console lines;
        // the canonical dump is the only thing this tool may print on stdout.
        var stdout = Console.Out;
        if (Environment.GetEnvironmentVariable("RS_RESUME_TRACE") == "1") Console.SetOut(Console.Error);
        else Console.SetOut(TextWriter.Null);
        try
        {
            int status = args.FirstOrDefault() switch
            {
                "diff" => Diff.Run(args[1], stdout),
                "probe" => Probe.Run(stdout),
                _ => Fail("usage: diff <script> | probe"),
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

    /// <summary>Boot the production server on the script's mission. The static-map
    /// catalog and the side display data are fixture data pinned from the script
    /// (measured by `probe`).</summary>
    internal static Srv Boot(JsonNode script)
    {
        var server = new Srv { SimulationRandom = new Random(script["serverSeed"]?.GetValue<int>() ?? 20261209) };
        JsonNode? missionNode = script["mission"];
        var game = new GameConfig
        {
            Name = "RS-H57 resume",
            Map = script["map"]?.GetValue<string>() ?? "XXV_simple.igc",
            Teams = missionNode?["sides"]?.AsArray().Count ?? 2,
            CivIds = missionNode!["sides"]!.AsArray()
                .Select(s => s!["civId"]!.GetValue<int>()).ToArray(),
            SideNames = missionNode["sides"]!.AsArray()
                .Select(s => s!["name"]!.GetValue<string>()).ToArray(),
            Password = missionNode["password"]?.GetValue<string>() ?? "",
        };
        if (script["maxPlayersPerTeam"] is { } maxPlayers)
            game.MaxPlayersPerTeam = maxPlayers.GetValue<int>();
        if (script["maxTeamImbalance"] is { } imbalance)
            game.MaxTeamImbalance = imbalance.GetValue<int>();
        var config = new Cfg
        {
            ArtPath = ArtRoot(),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            Games = [game],
        };
        server.Boot(config);
        // The packets are captured through the production send hook; the snapshot
        // publisher is bypassed so `SendPeer` takes the direct path.
        Set(server, "_broadcastPublisher", null);
        Set(server, "_shutdown", false);
        typeof(Srv).GetProperty("TestPeerAddressOverride", F)!
            .SetValue(server, new Func<ConnectionId, IPAddress?>(_ => IPAddress.Loopback));
        // Pin the fixture's catalogue and side display data from the script.
        var maps = new List<StaticMapRecord>();
        foreach (JsonNode? node in script["maps"]?.AsArray() ?? new JsonArray())
        {
            maps.Add(new StaticMapRecord(
                node!["file"]!.GetValue<string>(),
                node["friendly"]!.GetValue<string>(),
                node["teams"]!.GetValue<int>()));
        }
        Set(server, "_staticMaps", maps.ToArray());
        var mission = server.Missions[0];
        var sides = missionNode!["sides"]!.AsArray();
        if (sides.Count != mission.Sides.Count)
            throw new InvalidDataException($"script has {sides.Count} sides, map has {mission.Sides.Count}");
        for (int i = 0; i < sides.Count; i++)
        {
            var side = mission.Sides[i];
            var node = sides[i]!;
            if (node["civId"]!.GetValue<int>() != side.Civilization.CivilizationId)
                throw new InvalidDataException(
                    $"script side {i} civ {node["civId"]} != map civ {side.Civilization.CivilizationId}");
            if (node["name"]!.GetValue<string>() != side.Name)
                throw new InvalidDataException(
                    $"script side {i} name != map side name '{side.Name}'");
        }
        mission.Stage = (MissionStage)(missionNode["stage"]?.GetValue<int>() ?? 0);
        // P813c — arm the production grace exactly as `ResolveReconnectGrace` does.
        Set(server, "_reconnectGraceEnabled", script["grace"]?["enabled"]?.GetValue<bool>() ?? false);
        Set(server, "_reconnectGraceSeconds", script["grace"]?["graceSeconds"]?.GetValue<double>() ?? 30.0);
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
        internal HashSet<int>? Filter;
        internal Capture(HashSet<int>? filter) => Filter = filter;
        internal void Use(IEnumerable<int>? ids) =>
            Filter = ids is null ? null : [.. ids];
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

    /// <summary>The transport's accept-time join: seed the pre-logon clock
    /// (`Server.Lifecycle.cs:2293`, P1023).</summary>
    internal static void Join(Srv server, uint peer) =>
        ((IDictionary<ConnectionId, long>)Get(server, "_preLogonSinceMs")!)[new ConnectionId(peer)] =
            Environment.TickCount64;

    internal static void Logon(Srv server, uint peer, JsonNode node) =>
        Dispatch(server, peer, new LogonRequest
        {
            CharacterName = node["name"]!.GetValue<string>(),
            FedsrvVer = LogonRequest.MsgVer,
            DwCookie = node["cookie"]?.GetValue<uint>() ?? uint.MaxValue,
            CrcFileList = -1,
            Time = node["time"]?.GetValue<uint>() ?? 100,
            ResumeToken = node["token"]?.GetValue<uint>() ?? 0,
        }.Encode());

    /// <summary>Plant the verified account the transport would have bound at the
    /// logon (P808a `_peerIdentities`).</summary>
    internal static void PlantAccount(Srv server, uint peer, string? account)
    {
        if (account is not { Length: > 0 }) return;
        var identities = (IDictionary<ConnectionId, Allegiance.Core.Identity.JoinIdentity>)
            Get(server, "_peerIdentities")!;
        identities[new ConnectionId(peer)] =
            new Allegiance.Core.Identity.JoinIdentity("iss", "aud", account, account, 0, 0, "jti");
    }
}
