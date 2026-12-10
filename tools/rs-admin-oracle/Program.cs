// RS-H65 admin/process oracle — the C# arm.
//
// `diff <script>` boots the UNCHANGED production server (same reflection
// pattern and send-capture seam as the RS-H55 social oracle) and replays one
// scripted admin action script: stdin console lines, cheat chat commands,
// spectator free-camera requests, the skills pass and the shutdown drain
// (the deregistration DELETE through the LobbyHeartbeat internal seam, then
// `Server.Shutdown`). Every step records the console text, the ordered
// outbound packets (raw hex per message) and the plane state.
//
// `serve <config.json>` runs the PRODUCTION process lifecycle
// (`Server.RunAsync`): the real stdin reader, the real PosixSignal
// registrations and the real `Shutdown` — the live.py real-process arm.
//
// No production source is modified; internal seams are reached by reflection
// because this tools assembly is not on the InternalsVisibleTo list.
using System.Collections;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Cfg = Allegiance.Server.ServerConfig;
using Srv = Allegiance.Server.Server;

namespace RsAdminOracle;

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
        try
        {
            int status = args.FirstOrDefault() switch
            {
                "diff" => Diff.Run(args[1], args.Length > 2 ? args[2] : null, stdout),
                "serve" => Serve.Run(args[1], stdout),
                _ => Fail("usage: diff <script> [lobby-url] | serve <config>"),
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
    /// config block plus the admin knobs (moderator accounts and the
    /// liveSettings.adminCheats section).</summary>
    internal static (Cfg Config, Srv Server) Boot(JsonNode configNode)
    {
        JsonNode? mission0 = configNode["missions"]?.AsArray() is { Count: > 0 } scripted
            ? scripted[0] : null;
        int teams = configNode["teams"]?.GetValue<int>()
            ?? mission0?["sides"]?.AsArray().Count ?? 2;
        JsonArray? civIds = configNode["civIds"]?.AsArray();
        JsonArray? sideNames = configNode["sideNames"]?.AsArray();
        var game = new GameConfig
        {
            Name = configNode["gameName"]?.GetValue<string>() ?? "RS-H65 admin",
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
        var artEnv = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH");
        var config = new Cfg
        {
            ArtPath = artEnv is { Length: > 0 } value ? value
                : Allegiance.Core.ExternalPaths.Resolve(Allegiance.Core.ExternalResourceKind.Artwork),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            Games = [game],
        };
        if (configNode["moderatorAccounts"] is JsonArray accounts)
            config.ModeratorAccounts = accounts.Select(a => a!.GetValue<string>()).ToArray();
        if (configNode["adminCheats"] is { } adminNode)
        {
            config.LiveSettings ??= new LiveSettingsConfig();
            config.LiveSettings.AdminCheats = new AdminCheatsConfig
            {
                Enabled = adminNode["enabled"]?.GetValue<bool>() ?? false,
                Secret = adminNode["secret"]?.GetValue<string>(),
            };
            if (adminNode["allowNames"] is JsonArray names)
                config.LiveSettings.AdminCheats.AllowNames =
                    new List<string>(names.Select(a => a!.GetValue<string>()));
        }
        var server = new Srv { SimulationRandom = new Random(20261209) };
        server.Boot(config);
        // The admin plane's packets are captured through the production send
        // hook; the snapshot publisher is bypassed so `SendPeer` takes the
        // direct `PublishBytes` path.
        Set(server, "_broadcastPublisher", null);
        Set(server, "_shutdown", false);
        typeof(Srv).GetProperty("TestPeerAddressOverride", F)!
            .SetValue(server, new Func<ConnectionId, IPAddress?>(
                _ => configNode["peerLoopback"]?.GetValue<bool>() ?? true
                    ? IPAddress.Loopback : IPAddress.Any.MapToIPv4()));
        return (config, server);
    }

    /// <summary>The packets the server emitted since the last clear
    /// (same seam as the RS-H55 oracle).</summary>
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

    internal static short ShipIdOf(Srv server, uint peer)
    {
        var ships = (IDictionary)Get(server, "_peerShips")!;
        if (!ships.Contains(new ConnectionId(peer))) return -1;
        object live = ships[new ConnectionId(peer)]!;
        object ship = live.GetType().GetProperty("Ship", F)!.GetValue(live)!;
        return (short)ship.GetType().GetProperty("Id", F)!.GetValue(ship)!;
    }
}

internal static class Diff
{
    public static int Run(string scriptPath, string? lobbyUrl, TextWriter stdout)
    {
        JsonNode root = Program.Parse(scriptPath);
        // Boot prints its banner straight to the process console; keep it off
        // the stdout that carries the recorded rows.
        var processConsole = Console.Out;
        Console.SetOut(TextWriter.Null);
        var (config, server) = Program.Boot(root["config"]!);
        Console.SetOut(processConsole);
        var capture = new Program.Capture();
        capture.Attach(server);
        // The drain's deregistration DELETE: a LobbyHeartbeat on the internal
        // seam (injected client, no timer) — pumped once on the `shutdown`
        // step so the id/token pair exists, then disposed exactly where
        // `Server.Shutdown` disposes the production one (first, before the
        // transport). Synthetic identities only.
        LobbyHeartbeat? heartbeat = null;
        if (lobbyUrl is { Length: > 0 } url && root["lobby"]?.GetValue<bool>() == true)
        {
            var seam = typeof(LobbyHeartbeat).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
                .First(c =>
                {
                    var ps = c.GetParameters();
                    return ps.Length > 1 && ps[0].ParameterType == typeof(HttpClient);
                });
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5), BaseAddress = new Uri(url) };
            var lobby = new LobbyConfig { Url = url, DisplayName = "RS-H65 Test Server" };
            heartbeat = (LobbyHeartbeat)seam.Invoke(new object?[]
            {
                http, lobby, () => 0, "duel.alr", "PCore001.igc", "0.65.0", 6073,
                null, null, null, null, null, null, false,
            });
        }
        var rows = new JsonArray();
        int step = 0;
        foreach (JsonNode? action in root["steps"]!.AsArray())
        {
            capture.Packets.Clear();
            var console = new List<string>();
            JsonObject? chatOutcome = null;
            JsonObject? stateOverride = null;
            string op = action!["op"]!.GetValue<string>();
            uint peer = action["peer"]?.GetValue<uint>() ?? 0;
            long nowMs = action["nowMs"]?.GetValue<long>() ?? 0;
            Program.Set(server, "_simNow", nowMs / 1000.0);
            // Console capture: swap the process console for the duration of
            // one step so the recorded text is exactly this step's output.
            // The seating steps (join/logon/position/advance) belong to the
            // RS-H53/54 session planes — their banner noise is muted here and
            // check.py compares only their resulting seats.
            bool quiet = op is "join" or "logon" or "position" or "advance";
            var original = Console.Out;
            var sink = new StringWriter { NewLine = "\n" };
            try
            {
                if (quiet) Console.SetOut(TextWriter.Null);
                else Console.SetOut(sink);
                switch (op)
                {
                    case "join":
                        Join(server, peer);
                        break;
                    case "logon":
                        Logon(server, action);
                        break;
                    case "position":
                        Program.Dispatch(server, peer,
                            new PositionReq { SideId = (short)action["sideId"]!.GetValue<int>() }.Encode());
                        break;
                    case "advance":
                        Program.Call(server, "AdvanceSideSelection", nowMs / 1000.0);
                        break;
                    case "console":
                        ((Srv)server).RequestConsoleCommand(Subst(server, action["line"]!.GetValue<string>()));
                        Program.Call(server, "ProcessConsoleCommands");
                        break;
                    case "chat":
                    {
                        var shipId = Program.ShipIdOf(server, peer);
                        Program.Dispatch(server, peer, new ChatMessage
                        {
                            Message = Subst(server, action["message"]!.GetValue<string>()),
                            MessageIsAbsent = false,
                            Cd = new ChatData
                            {
                                SidSender = shipId,
                                ChatTarget = action["target"]?.GetValue<int>() ?? 0,
                                OidRecipient = (short)(action["recipient"]?.GetValue<int>() ?? -1),
                                VoiceOver = -1,
                                CommandID = -1,
                            },
                        }.Encode());
                        chatOutcome = ChatOutcome(capture, peer, sink.ToString());
                        break;
                    }
                    case "view":
                        Program.Dispatch(server, peer, new ViewClusterRequest
                        {
                            ClusterId = (short)action["sector"]!.GetValue<int>(),
                            OtTarget = -1,
                            OidTarget = -1,
                        }.Encode());
                        break;
                    case "skills":
                        Program.Call(server, "PrintRequestedSkills");
                        break;
                    case "shutdown":
                        // Production order: the heartbeat's deregistration
                        // DELETE fires first, then `Server.Shutdown` tears the
                        // rest down and prints the receipt. One synchronous
                        // pump first so the id/token pair exists (the
                        // production timer would have published it earlier).
                        if (heartbeat is not null)
                        {
                            var pump = typeof(LobbyHeartbeat)
                                .GetMethod("PumpAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
                            ((Task?)pump.Invoke(heartbeat, new object[] { false }))!
                                .GetAwaiter().GetResult();
                        }
                        heartbeat?.Dispose();
                        // The seats are read BEFORE the teardown: Shutdown
                        // disposes the missions, which nulls every ship's
                        // sector reference.
                        stateOverride = State(server);
                        server.Shutdown();
                        break;
                    default:
                        throw new InvalidDataException($"unknown op {op}");
                }
            }
            finally
            {
                Console.SetOut(original);
            }
            foreach (var line in sink.ToString().Split('\n'))
                if (line.Length > 0) console.Add(line.TrimEnd('\r'));
            rows.Add(new JsonObject
            {
                ["op"] = op,
                ["step"] = step,
                ["console"] = new JsonArray(console.Select(l => JsonNode.Parse(JsonSerializer.Serialize(l, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))!).ToArray()),
                ["packets"] = new JsonArray(capture.Packets.Select(p => p!.DeepClone()).ToArray()),
                ["state"] = WithChatOutcome(stateOverride ?? State(server), chatOutcome),
            });
            step++;
        }
        heartbeat?.Dispose();
        stdout.Write(Program.Print(rows));
        stdout.Flush();
        return 0;
    }

    /// <summary>The cheat-gate outcome of one chat step: did the line fall
    /// through to the ordinary relay (the RS-H55 plane's job — its console
    /// line and fan-out packets are excluded from the comparison), and the
    /// exact bytes of the admin replies (`CHAT_INDIVIDUAL_NOFILTER`, fmid 23
    /// with the target at message offset 12).</summary>
    private static JsonObject ChatOutcome(Program.Capture capture, uint peer, string consoleText)
    {
        bool relayed = consoleText.Split('\n').Any(l => l.StartsWith("[chat] ", StringComparison.Ordinal));
        var replies = new JsonArray();
        foreach (var packet in capture.Packets)
        {
            if (packet["recipient"]!.GetValue<uint>() != peer) continue;
            foreach (var message in packet["messages"]!.AsArray())
            {
                if (message!["fmid"]!.GetValue<int>() != 23) continue;
                var bytes = Convert.FromHexString(message["hex"]!.GetValue<string>());
                if (bytes.Length < 16) continue;
                if (BitConverter.ToInt32(bytes, 12) == 7) replies.Add(message["hex"]!.DeepClone());
            }
        }
        return new JsonObject { ["relayed"] = relayed, ["replyHex"] = replies };
    }

    private static JsonObject WithChatOutcome(JsonObject state, JsonObject? chatOutcome) =>
        chatOutcome is null ? state : new JsonObject
        {
            ["seats"] = state["seats"]!.DeepClone(),
            ["spectate"] = state["spectate"]!.DeepClone(),
            ["authenticated"] = state["authenticated"]!.DeepClone(),
            ["timescale"] = state["timescale"]!.DeepClone(),
            ["chatOutcome"] = chatOutcome,
        };

    /// <summary>The <c>$ship:&lt;peer&gt;</c> placeholder both scripts use for
    /// the seated ship id the scenario cannot know in advance (the map and
    /// the registry assign it; the C# arm reads the live value, the Rust arm
    /// reads the mirrored fact).</summary>
    private static string Subst(Srv server, string text)
    {
        const string token = "$ship:";
        int index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            int end = index + token.Length;
            int digits = end;
            while (digits < text.Length && char.IsAsciiDigit(text[digits])) digits++;
            uint peer = uint.Parse(text[(index + token.Length)..digits]);
            text = string.Concat(text[..index], Program.ShipIdOf(server, peer).ToString(), text[digits..]);
            index += 1;
        }
        return text;
    }

    /// <summary>The transport's accept-time join (same seam as RS-H53/H54).</summary>
    private static void Join(Srv server, uint peer)
    {
        var since = (Dictionary<ConnectionId, long>)Program.Get(server, "_preLogonSinceMs")!;
        since[new ConnectionId(peer)] = Environment.TickCount64;
    }

    private static void Logon(Srv server, JsonNode action)
    {
        var request = new LogonRequest
        {
            CharacterName = action["name"]?.GetValue<string>(),
            CDKey = action["cdKey"]?.GetValue<string>(),
            MissionPassword = action["password"]?.GetValue<string>(),
            FedsrvVer = (ushort)(action["version"]?.GetValue<int>() ?? LogonRequest.MsgVer),
            Time = action["time"]?.GetValue<uint>() ?? 0,
            DwCookie = action["cookie"]?.GetValue<uint>() ?? uint.MaxValue,
            CrcFileList = action["crcFileList"]?.GetValue<int>() ?? -1,
            ClientVersion = action["clientVersion"]?.GetValue<string>(),
        };
        Program.Dispatch(server, action["peer"]!.GetValue<uint>(), request.Encode());
    }

    /// <summary>The plane state the arms compare after every step: seats,
    /// the spectator override map, the authenticated set and the time scale.
    /// Timestamp-bearing console lines are normalized by check.py.</summary>
    private static JsonObject State(Srv server)
    {
        var seats = new JsonArray();
        var peers = new List<(uint Peer, object Live)>();
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_peerShips")!)
            peers.Add((((ConnectionId)entry.Key).Value, entry.Value!));
        peers.Sort((a, b) => a.Peer.CompareTo(b.Peer));
        foreach (var (peer, live) in peers)
        {
            object shipObject = live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
            Ship ship = (Ship)shipObject;
            object? sector = shipObject.GetType().GetProperty("Sector", Program.F)!
                .GetValue(shipObject);
            seats.Add(new JsonObject
            {
                ["peer"] = peer,
                ["shipId"] = ship.Id,
                ["sideId"] = ship.SideId,
                ["sectorId"] = sector is null ? -1 : (short)sector.GetType()
                    .GetProperty("Id", Program.F)!.GetValue(sector)!,
                ["stationId"] = ship.StationId,
                ["dead"] = ship.Dead,
                ["aboard"] = ship.ParentShip is not null,
            });
        }
        var spectate = new JsonObject();
        foreach (DictionaryEntry entry in
            (IDictionary)(Program.Get(server, "_spectateSector") ?? new Dictionary<ConnectionId, short>()))
            spectate[((ConnectionId)entry.Key).Value.ToString()] =
                Convert.ToInt16(entry.Value);
        var authenticated = new JsonArray();
        foreach (var id in (HashSet<ConnectionId>)(Program.Get(server, "_adminAuthenticated") ?? new HashSet<ConnectionId>()))
            authenticated.Add(((ConnectionId)id).Value);
        var sorted = authenticated.AsArray().Select(a => a!.GetValue<uint>())
            .OrderBy(v => v).ToArray();
        authenticated = new JsonArray(sorted.Select(v => (JsonNode)JsonValue.Create(v)!)
            .ToArray());
        return new JsonObject
        {
            ["seats"] = seats,
            ["spectate"] = spectate,
            ["authenticated"] = authenticated,
            ["timescale"] = Convert.ToDouble(Program.Get(server, "_timeScale")),
        };
    }
}

internal static class Serve
{
    /// <summary>The production process lifecycle: `Server.RunAsync` boots the
    /// config file, spawns the real stdin reader, registers the real
    /// PosixSignal handlers and returns 0 after the orderly drain.</summary>
    public static int Run(string configPath, TextWriter stdout)
    {
        var server = new Srv();
        int code = server.RunAsync(configPath, Array.Empty<(string Key, string Value)>());
        stdout.Flush();
        return code;
    }
}