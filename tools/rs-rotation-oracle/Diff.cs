using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsRotationOracle;

/// <summary>
/// Drives the production game-over rotation (twice, no sleeping) and the P598
/// timer under an injected simulation clock, capturing every outbound packet per
/// step plus the post-step selection / successor world / roster / retirement
/// state. The script's `initial` block is re-asserted against the live production
/// state before the first step (fail-closed).
/// </summary>
internal static class Diff
{
    private static readonly List<(uint Recipient, short Ship)> Planted = [];

    public static int Run(string scriptPath, TextWriter stdout)
    {
        JsonNode root = Program.Parse(scriptPath);
        try
        {
            return RunCore(root, stdout);
        }
        catch (InvalidDataException e) when (root["expectError"]?.GetValue<bool>() == true)
        {
            stdout.Write(Program.Print(new JsonObject { ["error"] = e.Message }));
            stdout.Flush();
            return 0;
        }
    }

    private static int RunCore(JsonNode root, TextWriter stdout)
    {
        using var server = Program.Boot(root);
        var filter = root["packetIds"] is { } ids
            ? new HashSet<int>(ids.AsArray().Select(v => v!.GetValue<int>()))
            : null;
        var capture = new Program.Capture(filter);
        capture.Attach(server);

        // Seat the script's peers through the production logon/position paths.
        foreach (JsonNode? node in root["peers"]!.AsArray())
        {
            uint peer = node!["peer"]!.GetValue<uint>();
            int game = node["game"]?.GetValue<int>() ?? 0;
            uint cookie = game < server.Missions.Count ? (uint)server.Missions[game].Cookie : 0;
            Program.Join(server, peer);
            Program.Logon(server, peer, node["name"]!.GetValue<string>(), cookie);
            Program.Dispatch(server, peer,
                new PositionReq { SideId = (short)node["side"]!.GetValue<int>() }.Encode());
            Program.Call(server, "AdvanceSideSelection", Program.Get(server, "_simNow"));
        }
        Plant(server, root["latches"]);
        // Fail closed when the script carries the frozen initial state: it must be
        // the live production state (`--write` seeds it from this very row).
        JsonNode live = State(server);
        if (root["initial"] is { } initial
            && Program.Sort(live).ToJsonString() != Program.Sort(initial).ToJsonString())
            throw new InvalidDataException(
                "frozen initial state drifted from the live server: " + live.ToJsonString());

        var rows = new JsonArray();
        int step = 0;
        foreach (JsonNode? action in root["steps"]!.AsArray())
        {
            capture.Packets.Clear();
            string op = action!["op"]!.GetValue<string>();
            if (action["nowMs"] is { } nowMs) Program.Set(server, "_simNow", nowMs.GetValue<long>() / 1000.0);
            switch (op)
            {
                case "gameover":
                    {
                        var mission = server.Missions[action["game"]?.GetValue<int>() ?? 0];
                        mission.Stage = MissionStage.Started;
                        Program.Call(server, "DeclareGameOver", mission,
                            (short)action["winner"]!.GetValue<int>(),
                            action["reason"]?.GetValue<string>() ?? "RS-H52B rotation");
                        break;
                    }
                case "drain":
                    {
                        int limit = action["batches"]?.GetValue<int>() ?? 64;
                        for (int i = 0; i < limit && Pending(server) > 0; i++)
                            Program.Call(server, "DrainPendingRotation");
                        break;
                    }
                case "advance":
                    Program.Call(server, "AdvanceAutoRestarts", Program.Get(server, "_simNow"));
                    break;
                case "snapshot":
                    break;
                default:
                    throw new InvalidDataException($"unknown op {op}");
            }
            rows.Add(new JsonObject
            {
                ["op"] = op,
                ["packets"] = new JsonArray(capture.Packets.Select(p => p!.DeepClone()).ToArray()),
                ["state"] = State(server),
                ["step"] = step,
            });
            step++;
        }
        stdout.Write(Program.Print(rows));
        stdout.Flush();
        return 0;
    }

    private static int Pending(Srv server) =>
        ((IList)Program.Get(server, "_pendingRotations")!).Count;

    /// The mission's slot in `_missions`; `-1` for a retired world object.
    private static int IndexOf(Srv server, Mission mission)
    {
        for (int i = 0; i < server.Missions.Count; i++)
            if (ReferenceEquals(server.Missions[i], mission)) return i;
        return -1;
    }

    /// <summary>Plant synthetic (recipient, subject) latch keys, so the rotation's
    /// production sweep is observable in the surviving key sets.</summary>
    private static void Plant(Srv server, JsonNode? node)
    {
        if (node is not { } latches) return;
        foreach (JsonNode? entry in latches.AsArray())
        {
            uint recipient = entry!["recipient"]!.GetValue<uint>();
            short ship = (short)entry["ship"]!.GetValue<int>();
            var conn = new ConnectionId(recipient);
            Planted.Add((recipient, ship));
            ((ICollection<ValueTuple<ConnectionId, short>>)Program.Get(server, "_teammateExportSent")!)
                .Add((conn, ship));
            ((ICollection<ValueTuple<ConnectionId, short>>)Program.Get(server, "_playerInfoSent")!)
                .Add((conn, ship));
            ((IDictionary<short, bool>)Program.Get(server, "_shipDetected")!)[ship] = true;
            ((IDictionary<ValueTuple<short, short>, bool>)Program.Get(server, "_crossSideShipStatusSeen")!)
                [(0, ship)] = true;
            ((IDictionary<short, (long, IReadOnlyList<PartData>)>)Program.Get(server, "_teammateLoadoutCache")!)
                [ship] = (0L, null!);
        }
    }

    /// <summary>The rotated mission's seat/side/home state, the successor world's
    /// digest, the allocator/retirement counters and the surviving planted latches.</summary>
    private static JsonObject State(Srv server)
    {
        var mission = server.Missions[0];
        var sides = new JsonArray();
        foreach (var side in mission.Sides)
            sides.Add(new JsonObject
            {
                ["civId"] = (int)side.Civilization.CivilizationId,
                ["id"] = (int)side.Id,
                ["leaderShipId"] = side.LeaderShipId,
                ["name"] = side.Name,
                ["ready"] = side.Ready,
            });
        var homes = new JsonArray();
        for (short id = 0; id < mission.Sides.Count; id++)
            homes.Add(new JsonArray(mission.Sectors
                .SelectMany(s => s.StationRuntimes)
                .Where(s => s.SideId == id)
                .Select(s => (short)s.Data.ClusterId).Distinct().OrderBy(c => c)
                .Select(c => (JsonNode)(int)c).ToArray()));
        var ships = new JsonArray();
        var ready = (IDictionary<ConnectionId, bool>)Program.Get(server, "_playerReady")!;
        foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_peerShips")!)
        {
            var conn = (ConnectionId)entry.Key;
            object live = entry.Value!;
            var ship = (Ship)live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
            ships.Add(new JsonObject
            {
                ["mission"] = ship.Mission is null ? -1 : IndexOf(server, ship.Mission),
                ["peer"] = conn.Value,
                ["ready"] = ready.TryGetValue(conn, out bool r) ? r : null,
                ["shipId"] = ship.Id,
                ["sideId"] = ship.SideId ?? (short)-2,
                ["stationId"] = ship.StationId ?? (short)-1,
            });
        }
        var deadlines = new JsonArray();
        foreach (var entry in (IDictionary)Program.Get(server, "_autoRestartDeadline")!)
        {
            deadlines.Add(new JsonObject
            {
                ["deadline"] = Bits((double)entry.GetType().GetProperty("Value", Program.F)!.GetValue(entry)!),
                ["mission"] = ReferenceEquals(entry.GetType().GetProperty("Key", Program.F)!
                    .GetValue(entry), mission) ? 0 : 1,
            });
        }
        var startDeadlines = new JsonArray();
        foreach (var entry in (IDictionary)Program.Get(server, "_startCountdownDeadline")!)
        {
            startDeadlines.Add(new JsonObject
            {
                ["deadline"] = Bits((double)entry.GetType().GetProperty("Value", Program.F)!.GetValue(entry)!),
                ["mission"] = ReferenceEquals(entry.GetType().GetProperty("Key", Program.F)!
                    .GetValue(entry), mission) ? 0 : 1,
            });
        }
        return new JsonObject
        {
            ["alloc"] = (int)Program.Get(server, "_nextShipId")!,
            ["autoRestart"] = deadlines,
            ["goals"] = Program.GoalsJson(mission.Goals),
            ["homes"] = homes,
            ["latches"] = Latches(server),
            ["matchup"] = Matchup(server, mission),
            ["owner"] = mission.MissionOwnerSideId,
            ["pending"] = Pending(server),
            ["retired"] = ((ICollection)Program.Get(server, "_retiredMissions")!).Count,
            ["ships"] = ships,
            ["sideReady"] = new JsonArray(mission.Sides.Select(s => (JsonNode)s.Ready).ToArray()),
            ["sides"] = sides,
            ["simNow"] = Bits((double)Program.Get(server, "_simNow")!),
            ["stage"] = (int)mission.Stage,
            ["startCountdown"] = startDeadlines,
            ["worldSha"] = World(mission),
            ["worldLines"] = new JsonArray(WorldLines(mission).Select(l => (JsonNode)l).ToArray()),
        };
    }

    /// <summary>The rotated mission's matchup receipt (map seed, rotation index,
    /// goal/home descriptions) — the port's own record of how it was selected.</summary>
    private static JsonObject? Matchup(Srv server, Mission mission)
    {
        var map = (IDictionary)Program.Get(server, "_matchups")!;
        if (!map.Contains(mission)) return null;
        object value = map[mission]!;
        return new JsonObject
        {
            ["civSeed"] = (int)value.GetType().GetField("Item2", Program.F)!.GetValue(value)!,
            ["goals"] = (string)value.GetType().GetField("Item3", Program.F)!.GetValue(value)!,
            ["homes"] = (string)value.GetType().GetField("Item4", Program.F)!.GetValue(value)!,
            ["map"] = (string)value.GetType().GetField("Item5", Program.F)!.GetValue(value)!,
            ["mapName"] = (string)value.GetType().GetField("Item6", Program.F)!.GetValue(value)!,
            ["match"] = Convert.ToInt64(value.GetType().GetField("Item1", Program.F)!.GetValue(value)),
        };
    }

    /// <summary>The canonical successor-world digest: per sector the cluster id,
    /// warp count, runtime station records (id/side/type) and asteroid records
    /// (id, ore bits, capability bits) — the exact text the Rust digest hashes.</summary>
    internal static List<string> WorldLines(Mission mission) => WorldDetail(mission).Lines;

    private static (string Sha, List<string> Lines) WorldDetail(Mission mission)
    {
        var lines = new List<string>();
        foreach (var sector in mission.Sectors)
        {
            var stations = sector.StationRuntimes
                .Select(s => (id: (int)s.StationId, side: (int)s.SideId, type: (int)s.Type.StationTypeId))
                .OrderBy(s => s.id)
                .ToArray();
            var asteroids = sector.Asteroids
                .Select(a => (id: (int)a.AsteroidId,
                    ore: BitConverter.SingleToUInt32Bits(a.Ore),
                    aabm: (int)a.AabmCapabilities))
                .OrderBy(a => a.id)
                .ToArray();
            lines.Add($"sector:{sector.Cluster.ClusterId}|warps:{sector.Warps.Count}" +
                $"|stations:{string.Join(";", stations.Select(s => $"{s.id},{s.side},{s.type}"))}" +
                $"|asteroids:{string.Join(";", asteroids.Select(a => $"{a.id},{a.ore:x8},{a.aabm}"))}");
        }
        string text = string.Join("\n", lines);
        return (Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant(), lines);
    }

    private static string World(Mission mission) => WorldDetail(mission).Sha;

    private static JsonArray Latches(Srv server)
    {
        var keys = new JsonArray();
        var export = (IEnumerable<ValueTuple<ConnectionId, short>>)Program.Get(server, "_teammateExportSent")!;
        var info = (IEnumerable<ValueTuple<ConnectionId, short>>)Program.Get(server, "_playerInfoSent")!;
        var detected = (IDictionary<short, bool>)Program.Get(server, "_shipDetected")!;
        var cross = (IDictionary<ValueTuple<short, short>, bool>)Program.Get(server, "_crossSideShipStatusSeen")!;
        var loadout = (IDictionary<short, (long, IReadOnlyList<PartData>)>)Program.Get(
            server, "_teammateLoadoutCache")!;
        foreach (var (recipient, ship) in Planted)
        {
            if (export.Contains((new ConnectionId(recipient), ship)))
                keys.Add($"teammateExport:{recipient}:{ship}");
            if (info.Contains((new ConnectionId(recipient), ship)))
                keys.Add($"playerInfo:{recipient}:{ship}");
            if (detected.ContainsKey(ship))
                keys.Add($"detected:{ship}");
            if (cross.ContainsKey((0, ship)))
                keys.Add($"crossStatus:{ship}");
            if (loadout.ContainsKey(ship))
                keys.Add($"loadout:{ship}");
        }
        return keys;
    }

    private static uint Bits(double value) => BitConverter.SingleToUInt32Bits((float)value);
}
