using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsJoinOracle;

/// <summary>
/// Replays an authored action script through the unchanged server, capturing
/// every outbound packet (recipient + exact message bytes) per step and the
/// post-step seat/side/home state.
/// </summary>
internal static class Diff
{
    public static int Run(string scriptPath, TextWriter stdout)
    {
        JsonNode root = Program.Parse(scriptPath);
        using var server = Program.Boot(root["config"]!);
        var capture = new Program.Capture();
        capture.Attach(server);
        var rows = new JsonArray();
        int step = 0;
        foreach (JsonNode? action in root["steps"]!.AsArray())
        {
            capture.Packets.Clear();
            string op = action!["op"]!.GetValue<string>();
            uint peer = action["peer"]?.GetValue<uint>() ?? 0;
            long nowMs = action["nowMs"]?.GetValue<long>() ?? 0;
            Program.Set(server, "_simNow", nowMs / 1000.0);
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
                case "leave":
                    Program.Dispatch(server, peer, new Logoff().Encode());
                    break;
                case "disconnect":
                    Program.Call(server, "ReleasePeer", new ConnectionId(peer));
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
                ["peer"] = peer,
                ["state"] = State(server, nowMs),
                ["step"] = step,
            });
            step++;
        }
        stdout.Write(Program.Print(rows));
        stdout.Flush();
        return 0;
    }

    /// <summary>The transport's accept-time join: the pre-logon clock starts at
    /// `Environment.TickCount64` in production (not injectable); the oracle only
    /// seeds the dictionary entry so the handler behaves as production.</summary>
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
            MissionPassword = action["password"]?.GetValue<string>(),
            FedsrvVer = (ushort)(action["version"]?.GetValue<int>() ?? LogonRequest.MsgVer),
            Time = action["time"]?.GetValue<uint>() ?? 0,
            DwCookie = action["cookie"]?.GetValue<uint>() ?? uint.MaxValue,
            CrcFileList = action["crcFileList"]?.GetValue<int>() ?? -1,
            ClientVersion = action["clientVersion"]?.GetValue<string>(),
        };
        Program.Dispatch(server, action["peer"]!.GetValue<uint>(), request.Encode());
    }

    /// <summary>The mission + every peer's seat/side/home state after the step.</summary>
    private static JsonObject State(Srv server, long nowMs)
    {
        _ = nowMs;
        var mission = server.Missions.Count > 0 ? server.Missions[0] : null;
        var sides = new JsonArray();
        var ships = new JsonArray();
        var pending = new JsonArray();
        if (mission is not null)
        {
            foreach (var side in mission.Sides)
                sides.Add(new JsonObject
                {
                    ["active"] = side.Active,
                    ["forceReady"] = side.ForceReady,
                    ["id"] = side.Id,
                    ["leaderShipId"] = side.LeaderShipId,
                    ["ready"] = side.Ready,
                    ["squadId"] = side.SquadId,
                });
            foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_peerShips")!)
            {
                object live = entry.Value!;
                object shipObject = live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
                Ship ship = (Ship)shipObject;
                object wallet = live.GetType().GetProperty("Wallet", Program.F)!.GetValue(live)!;
                object score = live.GetType().GetProperty("PlayerScore", Program.F)!.GetValue(live)!;
                object? sector = shipObject.GetType().GetProperty("Sector", Program.F)!.GetValue(shipObject);
                ships.Add(new JsonObject
                {
                    ["money"] = (long)(int)wallet.GetType().GetProperty("Money", Program.F)!.GetValue(wallet)!,
                    ["name"] = ship.Name,
                    ["peer"] = ((ConnectionId)entry.Key).Value,
                    ["position"] = Floats(ship.Position),
                    ["score"] = new JsonObject
                    {
                        ["deaths"] = Convert.ToInt64(score.GetType().GetProperty("Deaths", Program.F)!.GetValue(score)),
                        ["ejections"] = Convert.ToInt64(score.GetType().GetProperty("Ejections", Program.F)!.GetValue(score)),
                        ["kills"] = Convert.ToInt64(score.GetType().GetProperty("Kills", Program.F)!.GetValue(score)),
                        ["rank"] = Convert.ToInt64(score.GetType().GetProperty("Rank", Program.F)!.GetValue(score)),
                    },
                    ["sectorId"] = sector is null ? null
                        : (short?)sector.GetType().GetProperty("Id", Program.F)!.GetValue(sector),
                    ["shipId"] = ship.Id,
                    ["sideId"] = ship.SideId ?? (short)-2,
                    ["stationId"] = ship.StationId ?? (short)-1,
                    ["hullId"] = ship.HullType.HullId,
                    ["wingId"] = ship.WingId,
                });
            }
            foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_pendingSideSelect")!)
            {
                object value = entry.Value!;
                pending.Add(new JsonObject
                {
                    ["connectMs"] = (long)Math.Round((double)value.GetType()
                        .GetProperty("ConnectSimTime", Program.F)!.GetValue(value)! * 1000),
                    ["joinSeq"] = (long)value.GetType().GetProperty("JoinSeq", Program.F)!.GetValue(value)!,
                    ["peer"] = ((ConnectionId)entry.Key).Value,
                    ["requestedSide"] = (short?)value.GetType()
                        .GetProperty("RequestedSide", Program.F)!.GetValue(value),
                    ["shipId"] = (short)value.GetType().GetProperty("ShipId", Program.F)!.GetValue(value)!,
                });
            }
        }
        return new JsonObject
        {
            ["cookie"] = mission?.Cookie ?? 0,
            ["missionOwnerSideId"] = mission?.MissionOwnerSideId,
            ["pending"] = pending,
            ["ships"] = ships,
            ["sides"] = sides,
            ["stage"] = mission is null ? -1 : (int)mission.Stage,
        };
    }

    private static JsonArray Floats(Allegiance.Core.Collision.Vector3 v) => new(
        BitConverter.SingleToUInt32Bits(v.X),
        BitConverter.SingleToUInt32Bits(v.Y),
        BitConverter.SingleToUInt32Bits(v.Z));
}
