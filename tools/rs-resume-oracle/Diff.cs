using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;

namespace RsResumeOracle;

/// <summary>
/// Drives the production reconnect-grace and side-departure paths under an
/// injected simulation clock, capturing every outbound packet per step (filtered
/// to the resume plane's message ids) plus the post-step seat table, lease
/// table, surviving planted latches, side state and counters. No sleeping.
/// </summary>
internal static class Diff
{
    private static readonly List<(uint Recipient, short Ship)> Planted = [];

    public static int Run(string scriptPath, TextWriter stdout)
    {
        JsonNode root = Program.Parse(scriptPath);
        using var server = Program.Boot(root);
        var filter = root["packetIds"] is { } ids
            ? new HashSet<int>(ids.AsArray().Select(v => v!.GetValue<int>()))
            : null;
        var capture = new Program.Capture(filter);
        capture.Attach(server);

        // Seat the script's peers through the production logon/position paths.
        foreach (JsonNode? node in root["peers"]!.AsArray())
            Seat(server, node!);

        var rows = new JsonArray();
        int step = 0;
        foreach (JsonNode? action in root["steps"]!.AsArray())
        {
            capture.Packets.Clear();
            string op = action!["op"]!.GetValue<string>();
            // A rejoin step's resume-plane message is the LOGONACK; the rest of
            // the frame stream is the RS-H53 join burst it replays.
            capture.Use(op == "rejoin" ? [LogonAck.Fmid] : op == "seat" ? [] : filter);
            if (action["nowMs"] is { } nowMs)
                Program.Set(server, "_simNow", nowMs.GetValue<long>() / 1000.0);
            var before = Seats(server);
            long parked0 = Counter(server, "ReconnectParkedTotal");
            long resumed0 = Counter(server, "ReconnectResumedTotal");
            long expired0 = Counter(server, "ReconnectExpiredTotal");
            long refused0 = Counter(server, "ReconnectRefusedTotal");
            string outcome;
            switch (op)
            {
                case "drop":
                    Program.Call(server, "ReleasePeerWithReason", new ConnectionId(action["peer"]!.GetValue<uint>()),
                        QuitSideReason.LinkDead, false, "");
                    outcome = Counter(server, "ReconnectParkedTotal") != parked0 ? "parked" : "retired";
                    break;
                case "logoff":
                    Program.Call(server, "ReleasePeerOnRequest", new ConnectionId(action["peer"]!.GetValue<uint>()));
                    outcome = "retired";
                    break;
                case "rejoin":
                    outcome = Rejoin(server, action);
                    break;
                case "tryResume":
                    outcome = TryResume(server, action);
                    break;
                case "advance":
                    Program.Call(server, "AdvanceReconnectGrace");
                    outcome = Counter(server, "ReconnectExpiredTotal") != expired0 ? "expired" : "idle";
                    break;
                case "rotate":
                    outcome = Rotate(server, action);
                    break;
                case "plantStale":
                    outcome = PlantStale(server);
                    break;
                case "seat":
                    Seat(server, action);
                    outcome = "seated";
                    break;
                case "depart":
                    {
                        var conn = new ConnectionId(action["peer"]!.GetValue<uint>());
                        var live = Live(server, conn);
                        Program.Call(server, "MoveToTeamLobby", Mission(server),
                            live!.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!,
                            QuitSideReason.Quit);
                        outcome = "departed";
                        break;
                    }
                case "snapshot":
                    outcome = "snapshot";
                    break;
                default:
                    throw new InvalidDataException($"unknown op {op}");
            }
            var after = Seats(server);
            var minted = new JsonArray();
            foreach (var entry in after)
                if (before.All(b => b.Peer != entry.Peer))
                    minted.Add(new JsonObject { ["peer"] = entry.Peer, ["shipId"] = entry.ShipId });
            rows.Add(new JsonObject
            {
                ["op"] = op,
                ["outcome"] = outcome,
                ["packets"] = new JsonArray(capture.Packets.Select(p => p!.DeepClone()).ToArray()),
                ["state"] = State(server),
                ["step"] = step,
                ["minted"] = minted,
            });
            step++;
        }
        stdout.Write(Program.Print(rows));
        stdout.Flush();
        return 0;
    }

    private static void Seat(Srv server, JsonNode node)
    {
        uint peer = node["peer"]!.GetValue<uint>();
        Program.Join(server, peer);
        Program.PlantAccount(server, peer, node["account"]?.GetValue<string>());
        Program.Logon(server, peer, node);
        Program.Dispatch(server, peer,
            new PositionReq { SideId = (short)node["side"]!.GetValue<int>() }.Encode());
        Program.Call(server, "AdvanceSideSelection", Program.Get(server, "_simNow"));
        var live = Live(server, new ConnectionId(peer));
        if (live is null) throw new InvalidDataException($"peer {peer} did not seat");
        var ship = (Ship)live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
        if (Environment.GetEnvironmentVariable("RS_RESUME_TRACE") == "1")
            Console.Error.WriteLine($"[seat] peer {peer} ship {ship.Id} wallet {((PlayerWallet)live.GetType().GetProperty("Wallet", Program.F)!.GetValue(live)!).Money}");
        if (node["wallet"] is { } wallet)
            ((PlayerWallet)live.GetType().GetProperty("Wallet", Program.F)!.GetValue(live)!)
                .Money = wallet.GetValue<int>();
        if (node["flag"] is { } flag) ship.Flag = (short)flag.GetValue<int>();
        if (node["turretChild"] is { } child)
        {
            var childShip = FindShip(server, (short)child.GetValue<int>())
                ?? throw new InvalidDataException($"turret child {child} not found");
            childShip.ParentShip = ship;
            childShip.TurretId = 0;
            ship.AddChildShip(childShip);
        }
        // Plant one console latch per cache kind (recipient = own peer).
        Planted.Add((peer, ship.Id));
        ((ICollection<ValueTuple<ConnectionId, short>>)Program.Get(server, "_teammateExportSent")!)
            .Add((new ConnectionId(peer), ship.Id));
        ((ICollection<ValueTuple<ConnectionId, short>>)Program.Get(server, "_playerInfoSent")!)
            .Add((new ConnectionId(peer), ship.Id));
        ((IDictionary<short, bool>)Program.Get(server, "_shipDetected")!)[ship.Id] = true;
        ((IDictionary<short, (long, IReadOnlyList<PartData>)>)Program.Get(server,
            "_teammateLoadoutCache")!)[ship.Id] = (0L, null!);
        ((IDictionary<ValueTuple<short, short>, bool>)Program.Get(server,
            "_crossSideShipStatusSeen")!)[(0, ship.Id)] = true;
    }

    /// <summary>A rejoin LOGONREQ with the P883 resume token, then — when the
    /// seat did not resume and the script asks for it — the fresh-logon seat a
    /// client would drive.</summary>
    private static string Rejoin(Srv server, JsonNode action)
    {
        uint peer = action["peer"]!.GetValue<uint>();
        long resumed0 = Counter(server, "ReconnectResumedTotal");
        long refused0 = Counter(server, "ReconnectRefusedTotal");
        Program.Join(server, peer);
        Program.PlantAccount(server, peer, action["account"]?.GetValue<string>());
        Program.Logon(server, peer, action);
        if (Counter(server, "ReconnectResumedTotal") != resumed0) return "resumed";
        if (Counter(server, "ReconnectRefusedTotal") != refused0) return "refused";
        uint cookie = action["cookie"]!.GetValue<uint>();
        string name = action["name"]!.GetValue<string>();
        bool retained = false;
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_parkedShips")!)
        {
            object key = entry.Key;
            if (key.GetType().GetField("Item1", Program.F)!.GetValue(key)!.Equals(cookie)
                && string.Equals((string)key.GetType().GetField("Item2", Program.F)!.GetValue(key)!,
                    name, StringComparison.OrdinalIgnoreCase))
                retained = true;
        }
        if (retained) return "stale-epoch";
        if (action["freshSeat"]?.GetValue<bool>() == true)
        {
            Program.Dispatch(server, peer,
                new PositionReq { SideId = (short)action["side"]!.GetValue<int>() }.Encode());
            Program.Call(server, "AdvanceSideSelection", Program.Get(server, "_simNow"));
            var live = Live(server, new ConnectionId(peer));
            if (live is null) throw new InvalidDataException($"peer {peer} did not reseat");
            var ship = (Ship)live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
            Planted.Add((peer, ship.Id));
            ((ICollection<ValueTuple<ConnectionId, short>>)Program.Get(server, "_teammateExportSent")!)
                .Add((new ConnectionId(peer), ship.Id));
            ((ICollection<ValueTuple<ConnectionId, short>>)Program.Get(server, "_playerInfoSent")!)
                .Add((new ConnectionId(peer), ship.Id));
            ((IDictionary<short, bool>)Program.Get(server, "_shipDetected")!)[ship.Id] = true;
            ((IDictionary<short, (long, IReadOnlyList<PartData>)>)Program.Get(server,
                "_teammateLoadoutCache")!)[ship.Id] = (0L, null!);
            ((IDictionary<ValueTuple<short, short>, bool>)Program.Get(server,
                "_crossSideShipStatusSeen")!)[(0, ship.Id)] = true;
        }
        return "fresh";
    }

    /// <summary>The handler's FIRST step only: the production
    /// `TryResumeParkedPeer`, with no fresh-logon fall-through. Used after a
    /// rotation, where the fall-through would mint ids through the RS-H52B
    /// world rebuild this session does not own.</summary>
    private static string TryResume(Srv server, JsonNode action)
    {
        uint peer = action["peer"]!.GetValue<uint>();
        var request = new LogonRequest
        {
            CharacterName = action["name"]!.GetValue<string>(),
            FedsrvVer = LogonRequest.MsgVer,
            DwCookie = action["cookie"]!.GetValue<uint>(),
            CrcFileList = -1,
            Time = action["time"]?.GetValue<uint>() ?? 100,
            ResumeToken = action["token"]?.GetValue<uint>() ?? 0,
        };
        long resumed0 = Counter(server, "ReconnectResumedTotal");
        long refused0 = Counter(server, "ReconnectRefusedTotal");
        object? resumed = Program.Call(server, "TryResumeParkedPeer", new ConnectionId(peer), request);
        if (resumed is true && Counter(server, "ReconnectResumedTotal") != resumed0) return "resumed";
        if (Counter(server, "ReconnectRefusedTotal") != refused0) return "refused";
        uint cookie = action["cookie"]!.GetValue<uint>();
        string name = action["name"]!.GetValue<string>();
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_parkedShips")!)
        {
            object key = entry.Key;
            if (key.GetType().GetField("Item1", Program.F)!.GetValue(key)!.Equals(cookie)
                && string.Equals((string)key.GetType().GetField("Item2", Program.F)!.GetValue(key)!,
                    name, StringComparison.OrdinalIgnoreCase))
                return "stale-epoch";
        }
        return "fresh";
    }

    /// <summary>The production rotation (RS-H52B) with the grace hook it calls;
    /// every parked lease is captured first so the stale-epoch step can import
    /// one back, exactly the record the production `ParkedPeer` holds.</summary>
    private static (object Key, object Value)[]? savedLeases;

    private static string Rotate(Srv server, JsonNode action)
    {
        var parked = (IDictionary)Program.Get(server, "_parkedShips")!;
        var saved = new List<(object, object)>();
        foreach (DictionaryEntry entry in parked) saved.Add((entry.Key, entry.Value!));
        savedLeases = saved.ToArray();
        var mission = Mission(server);
        mission.Stage = MissionStage.Started;
        Program.Call(server, "DeclareGameOver", mission,
            (short)(action["winner"]?.GetValue<int>() ?? 0), "RS-H57 rotation");
        for (int i = 0; i < 64 && ((IList)Program.Get(server, "_pendingRotations")!).Count > 0; i++)
            Program.Call(server, "DrainPendingRotation");
        return "dropped";
    }

    private static string PlantStale(Srv server)
    {
        if (savedLeases is not { Length: > 0 }) return "ignored";
        var parked = (IDictionary)Program.Get(server, "_parkedShips")!;
        foreach (var (key, value) in savedLeases)
            parked[key] = value;
        return "parked";
    }

    private static Mission Mission(Srv server) => server.Missions[0];

    private static object? Live(Srv server, ConnectionId conn) =>
        ((IDictionary)Program.Get(server, "_peerShips")!).Contains(conn)
            ? ((IDictionary)Program.Get(server, "_peerShips")!)[conn]
            : null;

    private static Ship? FindShip(Srv server, short id)
    {
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_peerShips")!)
        {
            var ship = (Ship)entry.Value!.GetType().GetProperty("Ship", Program.F)!.GetValue(entry.Value)!;
            if (ship.Id == id) return ship;
        }
        return null;
    }

    private static long Counter(Srv server, string name) =>
        Convert.ToInt64(server.GetType().GetProperty(name, Program.F)!.GetValue(server));

    private static List<(uint Peer, short ShipId)> Seats(Srv server)
    {
        var rows = new List<(uint, short)>();
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_peerShips")!)
        {
            var conn = (ConnectionId)entry.Key;
            var ship = (Ship)entry.Value!.GetType().GetProperty("Ship", Program.F)!.GetValue(entry.Value)!;
            rows.Add((conn.Value, ship.Id));
        }
        return rows;
    }

    private static JsonArray SeatsJson(Srv server)
    {
        var ready = (IDictionary<ConnectionId, bool>)Program.Get(server, "_playerReady")!;
        var names = (IDictionary<ConnectionId, string>)Program.Get(server, "_peerNames")!;
        var identities = (IDictionary<ConnectionId, Allegiance.Core.Identity.JoinIdentity>)
            Program.Get(server, "_peerIdentities")!;
        var pending = (IDictionary<ConnectionId, long>)Program.Get(server, "_preLogonSinceMs")!;
        var rows = new JsonArray();
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_peerShips")!)
        {
            var conn = (ConnectionId)entry.Key;
            object live = entry.Value!;
            var ship = (Ship)live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
            rows.Add(new JsonObject
            {
                ["peer"] = conn.Value,
                ["shipId"] = ship.Id,
                ["name"] = names.TryGetValue(conn, out var name) ? name : "",
                ["sideId"] = ship.SideId ?? (short)-2,
                ["stationId"] = ship.StationId ?? (short)-1,
                ["mission"] = ship.Mission?.Cookie ?? 0,
                ["ready"] = ready.TryGetValue(conn, out bool r) && r,
                ["controlsNeutral"] = ship.Controls == ControlData.Neutral,
                ["account"] = identities.TryGetValue(conn, out var identity) ? identity.Sub : null,
                ["preLogon"] = pending.ContainsKey(conn),
            });
        }
        return rows;
    }

    private static JsonArray LeasesJson(Srv server)
    {
        var rows = new JsonArray();
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_parkedShips")!)
        {
            object key = entry.Key;
            object value = entry.Value!;
            object Property(string name) => value.GetType().GetProperty(name, Program.F)!.GetValue(value)!;
            object live = Property("Live");
            var ship = (Ship)live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
            var identity = (Allegiance.Core.Identity.JoinIdentity?)Property("Identity");
            double expires = (double)Property("ExpiresAt");
            rows.Add(new JsonObject
            {
                ["cookie"] = (uint)key.GetType().GetField("Item1", Program.F)!.GetValue(key)!,
                ["name"] = (string)Property("Name"),
                ["shipId"] = ship.Id,
                ["token"] = (uint)Property("Token"),
                ["expiresMs"] = (long)Math.Round(expires * 1000.0),
                ["reason"] = (int)Property("Reason"),
                ["ready"] = (bool)Property("Ready"),
                ["account"] = identity?.Sub,
            });
        }
        return rows;
    }

    private static JsonObject State(Srv server)
    {
        var mission = Mission(server);
        var sides = new JsonArray();
        foreach (var side in mission.Sides)
            sides.Add(new JsonObject
            {
                ["id"] = side.Id,
                ["leader"] = side.LeaderShipId,
                ["autoAccept"] = side.AutoAccept,
                ["active"] = side.Active,
                ["ready"] = side.Ready,
            });
        var ids = new List<int>(Seats(server).Select(s => (int)s.ShipId));
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_parkedShips")!)
        {
            object live = entry.Value!.GetType().GetProperty("Live", Program.F)!.GetValue(entry.Value)!;
            var ship = (Ship)live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
            ids.Add(ship.Id);
        }
        var shipIds = ids.OrderBy(id => id);
        var pending = new JsonArray();
        var seated = new HashSet<uint>(Seats(server).Select(s => s.Peer));
        foreach (var entry in ((IDictionary<ConnectionId, long>)Program.Get(server, "_preLogonSinceMs")!)
                     .OrderBy(kv => kv.Key.Value))
            if (!seated.Contains(entry.Key.Value))
                pending.Add(new JsonObject { ["peer"] = entry.Key.Value });
        return new JsonObject
        {
            ["owner"] = mission.MissionOwnerSideId,
            ["stage"] = (int)mission.Stage,
            ["sides"] = sides,
            ["seats"] = SeatsJson(server),
            ["leases"] = LeasesJson(server),
            ["latches"] = Latches(server),
            ["counters"] = new JsonObject
            {
                ["parked"] = Counter(server, "ReconnectParkedTotal"),
                ["resumed"] = Counter(server, "ReconnectResumedTotal"),
                ["expired"] = Counter(server, "ReconnectExpiredTotal"),
                ["refused"] = Counter(server, "ReconnectRefusedTotal"),
            },
            ["pending"] = pending,
            ["shipIds"] = new JsonArray(shipIds.Select(id => (JsonNode)id).ToArray()),
        };
    }

    private static JsonArray Latches(Srv server)
    {
        var keys = new JsonArray();
        var export = (IEnumerable<ValueTuple<ConnectionId, short>>)Program.Get(server, "_teammateExportSent")!;
        var info = (IEnumerable<ValueTuple<ConnectionId, short>>)Program.Get(server, "_playerInfoSent")!;
        var detected = (IDictionary<short, bool>)Program.Get(server, "_shipDetected")!;
        var cross = (IDictionary<ValueTuple<short, short>, bool>)Program.Get(server,
            "_crossSideShipStatusSeen")!;
        var loadout = (IDictionary<short, (long, IReadOnlyList<PartData>)>)Program.Get(server,
            "_teammateLoadoutCache")!;
        foreach (var (recipient, ship) in Planted)
        {
            if (export.Contains((new ConnectionId(recipient), ship)))
                keys.Add($"teammateExport:{recipient}:{ship}");
            if (info.Contains((new ConnectionId(recipient), ship)))
                keys.Add($"playerInfo:{recipient}:{ship}");
            if (detected.ContainsKey(ship)) keys.Add($"detected:{ship}");
            if (cross.ContainsKey((0, ship))) keys.Add($"crossStatus:{ship}");
            if (loadout.ContainsKey(ship)) keys.Add($"loadout:{ship}");
        }
        return keys;
    }
}
