using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsLogonOracle;

/// <summary>Replays an authored action script through the unchanged server.</summary>
internal static class Diff
{
    public static int Run(string scriptPath, TextWriter stdout)
    {
        JsonNode root = Program.Parse(scriptPath);
        JsonNode configNode = root["config"]!;
        using var server = Program.Boot(configNode);
        var capture = new Program.Capture();
        capture.Attach(server);
        var rows = new JsonArray();
        int step = 0;
        foreach (JsonNode? action in root["steps"]!.AsArray())
        {
            capture.Frames.Clear();
            string op = action!["op"]!.GetValue<string>();
            uint peer = action["peer"]?.GetValue<uint>() ?? 0;
            long nowMs = action["nowMs"]?.GetValue<long>() ?? 0;
            Program.Set(server, "_simNow", nowMs / 1000.0);
            JsonNode? ping = null;
            switch (op)
            {
                case "join":
                    Join(server, peer);
                    break;
                case "logon":
                    Logon(server, action);
                    break;
                case "ping":
                    ping = PingStep(server, action, peer, capture);
                    break;
                case "seat":
                    Seat(server, action, peer, nowMs, capture);
                    break;
                case "leave":
                    Dispatch(server, peer, new Logoff().Encode());
                    break;
                case "disconnect":
                    Program.Call(server, "ReleasePeer", new ConnectionId(peer));
                    break;
                case "snapshot":
                    break;
                default:
                    throw new InvalidDataException($"unknown op {op}");
            }
            var frames = new JsonArray(capture.Frames.Select(f => f!.DeepClone()).ToArray());
            rows.Add(new JsonObject
            {
                ["ack"] = Program.AckOf(frames),
                ["frames"] = frames,
                ["op"] = op,
                ["ping"] = ping,
                ["state"] = State(server, peer, nowMs),
                ["step"] = step,
            });
            step++;
        }
        stdout.Write(Program.Print(rows));
        stdout.Flush();
        return 0;
    }

    /// <summary>The transport's accept-time join: the pre-logon clock starts at
    /// `Environment.TickCount64` in production (not injectable), so the oracle
    /// seeds the map with the script's clock only for the dictionary's
    /// existence — the dump does not compare the deadline.</summary>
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
            ZoneTicket = action["ticket"] is { } ticket ? Convert.FromHexString(ticket.GetValue<string>()) : null,
            MissionPassword = action["password"]?.GetValue<string>(),
            FedsrvVer = (ushort)(action["version"]?.GetValue<int>() ?? LogonRequest.MsgVer),
            Time = action["time"]?.GetValue<uint>() ?? 0,
            DwCookie = action["cookie"]?.GetValue<uint>() ?? uint.MaxValue,
            CrcFileList = action["crcFileList"]?.GetValue<int>() ?? 0,
            ClientVersion = action["clientVersion"]?.GetValue<string>(),
        };
        Dispatch(server, action["peer"]!.GetValue<uint>(), request.Encode());
    }

    private static JsonObject PingStep(Srv server, JsonNode action, uint peer, Program.Capture capture)
    {
        if (action["sleepMs"]?.GetValue<int>() is { } sleep && sleep > 0)
            Thread.Sleep(sleep);
        var ping = new Ping
        {
            TimeClient = action["timeClient"]?.GetValue<uint>() ?? 0,
            TimeServer = 0,
            Fmg = action["fmg"]?.GetValue<int>() ?? 0,
        };
        Dispatch(server, peer, ping.Encode());
        var host = Program.Get(server, "_host")!;
        return new JsonObject
        {
            ["answered"] = capture.Frames.Any(frame => frame!["fmid"]!.GetValue<int>() == Ping.Fmid),
            ["answeredCount"] = (long)host.GetType()
                .GetProperty("PingsAnswered", Program.F)!.GetValue(host)!,
            ["throttledCount"] = (long)host.GetType()
                .GetProperty("PingsThrottled", Program.F)!.GetValue(host)!,
        };
    }

    /// <summary>The side-select drain's result (out of scope for the admission
    /// proof): dispatch POSITIONREQ, run the production drain once, and discard
    /// the launch burst. Only the post-state is compared.</summary>
    private static void Seat(Srv server, JsonNode action, uint peer, long nowMs, Program.Capture capture)
    {
        var request = new PositionReq { SideId = (short)(action["sideId"]?.GetValue<int>() ?? 0) };
        Dispatch(server, peer, request.Encode());
        Program.Call(server, "AdvanceSideSelection", nowMs / 1000.0);
        capture.Frames.Clear();
    }

    private static void Dispatch(Srv server, uint peer, byte[] message) =>
        Program.Call(server, "TestProcessDatagram", new ConnectionId(peer),
            FedPacket.Pack(new[] { message }));

    private static JsonObject State(Srv server, uint peer, long nowMs)
    {
        var connection = new ConnectionId(peer);
        JsonNode? pending = null;
        var pendingMap = (IDictionary)Program.Get(server, "_pendingSideSelect")!;
        foreach (DictionaryEntry entry in pendingMap)
        {
            if (((ConnectionId)entry.Key).Value != peer) continue;
            object value = entry.Value!;
            object mission = value.GetType().GetProperty("Mission", Program.F)!.GetValue(value)!;
            pending = new JsonObject
            {
                ["connectMs"] = (long)Math.Round((double)value.GetType().GetProperty("ConnectSimTime", Program.F)!.GetValue(value)! * 1000),
                ["joinSeq"] = (long)value.GetType().GetProperty("JoinSeq", Program.F)!.GetValue(value)!,
                ["lastReackMs"] = (long)Math.Round((double)value.GetType().GetProperty("LastReackSimTime", Program.F)!.GetValue(value)! * 1000),
                ["missionCookie"] = (uint)mission.GetType().GetProperty("Cookie", Program.F)!.GetValue(mission)!,
                ["reackDeadlineMs"] = (long)Math.Round((double)value.GetType().GetProperty("LastReackSimTime", Program.F)!.GetValue(value)! * 1000) + 1000,
                ["shipId"] = (short)value.GetType().GetProperty("ShipId", Program.F)!.GetValue(value)!,
            };
        }
        JsonNode? seated = null;
        var ships = (IDictionary)Program.Get(server, "_peerShips")!;
        foreach (DictionaryEntry entry in ships)
        {
            if (((ConnectionId)entry.Key).Value != peer) continue;
            object live = entry.Value!;
            object ship = live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
            object? mission = ship.GetType().GetProperty("Mission", Program.F)!.GetValue(ship);
            var names = (IDictionary)Program.Get(server, "_peerNames")!;
            seated = new JsonObject
            {
                ["account"] = Account(server, peer),
                ["missionCookie"] = mission is null ? 0
                    : (uint)mission.GetType().GetProperty("Cookie", Program.F)!.GetValue(mission)!,
                ["name"] = names.Contains(connection) ? (string)names[connection]! : "",
                ["shipId"] = (short)ship.GetType().GetProperty("Id", Program.F)!.GetValue(ship)!,
                ["sideId"] = (short)(ship.GetType().GetProperty("SideId", Program.F)!.GetValue(ship) ?? (short)-2),
            };
        }
        object guard = Program.Get(server, "_credentialGuesses")!;
        var failures = (IDictionary)Program.Get(guard, "_connectionFailures")!;
        int connectionFailures = 0;
        foreach (DictionaryEntry entry in failures)
            if (((ConnectionId)entry.Key).Value == peer) connectionFailures = (int)entry.Value!;
        var addresses = (IDictionary)Program.Get(guard, "_addresses")!;
        int addressFailures = 0, lockouts = 0;
        double lockedUntil = 0;
        if (addresses.Contains("127.0.0.1"))
        {
            object state = addresses["127.0.0.1"]!;
            addressFailures = (int)state.GetType().GetField("Failures", Program.F)!.GetValue(state)!;
            lockouts = (int)state.GetType().GetField("Lockouts", Program.F)!.GetValue(state)!;
            lockedUntil = (double)state.GetType().GetField("LockedUntil", Program.F)!.GetValue(state)!;
        }
        double nowSeconds = nowMs / 1000.0;
        var standalone = (IDictionary)Program.Get(server, "_peerStandaloneIds")!;
        return new JsonObject
        {
            ["guard"] = new JsonObject
            {
                ["addressFailures"] = addressFailures,
                ["connectionFailures"] = connectionFailures,
                ["lockedUntilMs"] = lockedUntil > nowSeconds ? (long)Math.Round(lockedUntil * 1000) : 0,
                ["lockouts"] = lockouts,
            },
            ["identityAccount"] = Account(server, peer),
            ["pending"] = pending,
            ["seated"] = seated,
            ["standaloneId"] = standalone.Contains(connection) ? (int)standalone[connection]! : null,
        };
    }

    private static string? Account(Srv server, uint peer)
    {
        var identities = (IDictionary)Program.Get(server, "_peerIdentities")!;
        foreach (DictionaryEntry entry in identities)
            if (((ConnectionId)entry.Key).Value == peer)
                return (string?)entry.Value!.GetType().GetProperty("Sub", Program.F)!.GetValue(entry.Value);
        return null;
    }
}
