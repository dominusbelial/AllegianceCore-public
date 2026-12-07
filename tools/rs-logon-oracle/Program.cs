using System.Collections;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Cfg = Allegiance.Server.ServerConfig;
using Srv = Allegiance.Server.Server;

namespace RsLogonOracle;

/// <summary>
/// Independent C# oracle for RS-H34. Every mode drives the UNCHANGED production
/// server: `diff` boots a real <see cref="Srv"/> on the artwork corpus and
/// replays an authored action script through the production
/// `Server.TestProcessDatagram` (the LOGONREQ / PING / LOGOFF handlers of
/// `Server.Dispatch.cs`), capturing the exact outbound packets via the server's
/// own `_testSendCapture` seam. `probe` prints the booted mission's side table
/// and the static-map catalog. `bench` measures logon and ping cost. No
/// production source is modified.
/// </summary>
internal static class Program
{
    internal const BindingFlags F = BindingFlags.Instance | BindingFlags.Static
        | BindingFlags.NonPublic | BindingFlags.Public;

    private static readonly HashSet<ushort> Observed = [2, 3, 11, 35, 42, 124, 211];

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
        // The booted server writes megabytes of [boot]/[logon] console lines;
        // the canonical dump is the only thing this tool may print on stdout.
        var stdout = Console.Out;
        Console.SetOut(TextWriter.Null);
        try
        {
            int status = args.FirstOrDefault() switch
            {
                "diff" => Diff.Run(args[1], stdout),
                "probe" => Probe.Run(stdout),
                "bench" => Bench.Run(args.Length > 1 ? int.Parse(args[1]) : 2000, stdout),
                "client" => Live.ClientMode(args[1], stdout),
                "server" => Live.Server(stdout),
                _ => Fail("usage: diff <script> | probe | bench <n>"),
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

    /// <summary>Boot the production server on a real map with the scripts'
    /// shared fixture. The static-map catalog and the side names/colours are
    /// fixture data owned by RS-H17/H18, so the oracle pins them from the script
    /// (the side civ ids come from the booted mission and are asserted equal).</summary>
    internal static Srv Boot(JsonNode configNode)
    {
        var server = new Srv();
        JsonNode? mission0 = configNode["missions"]?.AsArray() is { Count: > 0 } scripted
            ? scripted[0] : null;
        var config = new Cfg
        {
            ArtPath = ArtRoot(),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            Games =
            [
                new GameConfig
                {
                    Name = "RS-H34 logon", Map = "XXV_simple.igc", Teams = 2,
                    CivIds = [1, 3], SideNames = ["Alpha", "Bravo"],
                    Password = mission0?["password"]?.GetValue<string>() ?? "",
                },
            ],
        };
        if (configNode["requireFileList"] is { } require)
            config.RequireFileList = require.GetValue<bool>();
        if (configNode["expectedFileListCrc"] is { } expected)
            config.ExpectedFileListCrc = expected.GetValue<int>();
        if (configNode["minimumClientVersion"] is { } minimum)
            config.MinimumClientVersion = minimum.GetValue<string>();
        if (configNode["alwaysRefuseDuplicateLogons"] is { } refuse)
            config.AlwaysRefuseDuplicateLogons = refuse.GetValue<bool>();
        if (configNode["limits"] is { } limits)
        {
            config.CredentialGuessLimits = new CredentialGuessLimitsConfig
            {
                Enabled = limits["enabled"]?.GetValue<bool>() ?? true,
                MaxFailuresPerConnection = limits["maxFailuresPerConnection"]?.GetValue<int>() ?? 3,
                FailuresPerWindow = limits["failuresPerWindow"]?.GetValue<int>() ?? 5,
                WindowSeconds = limits["windowSeconds"]?.GetValue<double>() ?? 60,
                BaseLockoutSeconds = limits["baseLockoutSeconds"]?.GetValue<double>() ?? 15,
                MaxLockoutSeconds = limits["maxLockoutSeconds"]?.GetValue<double>() ?? 300,
                MaxTrackedAddresses = limits["maxTrackedAddresses"]?.GetValue<int>() ?? 4096,
            };
        }
        // P808c — the reserved-callsign cache is a lobby snapshot; for a
        // scripted run the oracle seeds it directly (RS-H33 owns the fetch/TTL).
        if (configNode["reservedCallsigns"] is { } reserved && reserved.AsArray().Count > 0)
        {
            var cache = (RegisteredCallsignCache)Activator.CreateInstance(
                typeof(RegisteredCallsignCache),
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                [new System.Net.Http.HttpClient(), false, null], null)!;
            var normalized = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonNode? name in reserved.AsArray())
                normalized.Add(Allegiance.Core.Identity.JoinTokens.CallsignSkeleton(name!.GetValue<string>()));
            typeof(RegisteredCallsignCache).GetField("_normalized", F)!.SetValue(cache, normalized);
            Set(server, "_reservedCallsigns", cache);
        }
        if (configNode["identity"] is { } identity)
        {
            config.Identity = new ServerIdentityConfig
            {
                Issuer = identity["issuer"]?.GetValue<string>() ?? "",
                PublicKeyFile = identity["publicKeyFile"]?.GetValue<string>() ?? "",
                Audience = identity["audience"]?.GetValue<string>() ?? "",
                AllowAnonymous = identity["allowAnonymous"]?.GetValue<bool>() ?? true,
            };
        }
        server.Boot(config);
        // A deterministic spawner: the ship id and side are the logon's, the
        // geometry is the fixture's (the launch burst is out of scope).
        Set(server, "ShipSpawner", new Func<Allegiance.Core.Model.StaticCore, Mission, short, (Ship, Sector)>(
            (core, mission, shipId) =>
            {
                var hull = core.HullTypes.Values.OrderBy(h => h.HullId).First();
                var sector = mission.Sectors.OrderBy(s => s.Id).First();
                var ship = new Ship(shipId, hull, new Vector3(0, 0, 0),
                    Vector3.Zero, Allegiance.Core.Sim.Orientation.Identity);
                if (mission.Sides.Count > 0) ship.SideId = mission.Sides[0].Id;
                mission.PlaceShip(ship, sector);
                return (ship, sector);
            }));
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
        // The script's mission list is the fixture: every script except
        // `no-mission` describes the single booted mission; the side display
        // data is asserted equal to the map's (a mismatch is a fixture error).
        var missionList = configNode["missions"]!.AsArray();
        if (missionList.Count == 0)
        {
            var missions = (System.Collections.IList)Get(server, "_missions")!;
            missions.Clear();
        }
        else
        {
            var mission = server.Missions[0];
            if (missionList[0]!["over"]?.GetValue<bool>() == true)
                mission.Stage = MissionStage.Over;
            var sides = missionList[0]!["sides"]!.AsArray();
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
                    throw new InvalidDataException($"script side {i} name != map side name '{side.Name}'");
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
                    throw new InvalidDataException($"script side {i} rgba != map side colour ({string.Join(",", expectedBits)})");
            }
        }
        // The admission path is captured through the production send hook; the
        // snapshot publisher is bypassed so `SendPeer` takes the direct
        // `PublishBytes` path (the serial build's path).
        Set(server, "_broadcastPublisher", null);
        Set(server, "_shutdown", false);
        // A synthetic peer has no transport address: give every one the same
        // canonical loopback key the Rust engine counts under.
        var addressProperty = typeof(Srv).GetProperty("TestPeerAddressOverride", F)!;
        addressProperty.SetValue(server, new Func<ConnectionId, IPAddress?>(_ => IPAddress.Loopback));
        // The C# ping throttle clock is DateTime.UtcNow; set the interval from
        // the script so the edge schedule is identical.
        var interval = configNode["pingIntervalMs"]?.GetValue<long>() ?? 1000;
        typeof(Srv).Assembly.GetType("Allegiance.Server.ServerHost")!
            .GetProperty("MinPingReplyIntervalMs", F)!.SetValue(null, interval);
        return server;
    }

    internal static string ArtRoot()
    {
        var env = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH");
        return env is { Length: > 0 } value ? value
            : Allegiance.Core.ExternalPaths.Resolve(Allegiance.Core.ExternalResourceKind.Artwork);
    }

    /// <summary>The observed frames the server emitted since the last clear.</summary>
    internal sealed class Capture
    {
        internal readonly List<JsonNode> Frames = [];
        internal void Attach(Srv server) =>
            Set(server, "_testSendCapture", new Action<ConnectionId, byte[]>(Add));
        private void Add(ConnectionId peer, byte[] packet)
        {
            _ = peer;
            byte[][] messages;
            try { messages = FedPacket.Unpack(packet); }
            catch (FedCrcException) { return; }
            if (messages.Length == 0) return;
            ushort fmid = FedMessageHeader.Read(messages[0]).Fmid;
            if (!Observed.Contains(fmid)) return;
            Frames.Add(new JsonObject { ["fmid"] = (int)fmid, ["hex"] = Hex(packet) });
        }
    }

    internal static JsonObject? AckOf(JsonNode frames)
    {
        foreach (JsonNode? frame in frames.AsArray())
        {
            if (frame!["fmid"]!.GetValue<int>() != LogonAck.Fmid) continue;
            byte[] packet = Convert.FromHexString(frame["hex"]!.GetValue<string>());
            var message = FedPacket.Unpack(packet)[0];
            var ack = LogonAck.Decode(message);
            return new JsonObject
            {
                ["cookie"] = ack.Cookie,
                ["fRetry"] = ack.FRetry,
                ["reason"] = ack.CharNameOrFailureReason ?? "",
                ["shipId"] = ack.ShipID,
                ["timeServer"] = ack.TimeServer,
                ["validated"] = ack.FValidated,
            };
        }
        return null;
    }
}
