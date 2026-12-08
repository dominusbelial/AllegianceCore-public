using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsSocialOracle;

/// <summary>
/// Replays an authored lobby/social action script through the unchanged server,
/// capturing every outbound packet (recipient + exact message bytes) per step
/// and the post-step readiness / budget / ballot state.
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
                case "snapshot":
                    break;
                case "stage":
                    server.Missions[0].Stage = (MissionStage)action["stage"]!.GetValue<int>();
                    break;
                case "credential":
                    Credential(server, peer, action["cdKey"]!.GetValue<string>());
                    break;
                case "chat":
                    Program.Dispatch(server, peer, Chat(server, peer, action).Encode());
                    break;
                case "vote":
                    Program.Dispatch(server, peer, new Vote
                    {
                        BallotId = (short)action["ballotId"]!.GetValue<int>(),
                        Agree = action["agree"]?.GetValue<bool>() ?? true,
                    }.Encode());
                    break;
                case "ready":
                    Program.Dispatch(server, peer, new PlayerReady
                    {
                        FReady = action["ready"]?.GetValue<bool>() ?? true,
                        ShipId = ShipIdOf(server, peer),
                    }.Encode());
                    break;
                case "forceready":
                    Program.Dispatch(server, peer, new ForceTeamReady
                    {
                        SideId = (short)action["sideId"]!.GetValue<int>(),
                        FForceReady = action["force"]?.GetValue<bool>() ?? true,
                    }.Encode());
                    break;
                case "start":
                    Program.Dispatch(server, peer, new StartGame().Encode());
                    break;
                case "quit":
                    Program.Dispatch(server, peer, new QuitMission
                    {
                        ShipId = action["shipPeer"] is { } shipPeer
                            ? ShipIdOf(server, shipPeer.GetValue<uint>())
                            : (short)action["shipId"]!.GetValue<int>(),
                        Reason = (QuitSideReason)(action["reason"]?.GetValue<int>() ?? 0),
                        Message = action["message"]?.GetValue<string>() ?? "",
                    }.Encode());
                    break;
                case "autoaccept":
                    Program.Dispatch(server, peer, new AutoAccept
                    {
                        SideId = (short)action["sideId"]!.GetValue<int>(),
                        FAutoAccept = action["accept"]?.GetValue<bool>() ?? true,
                    }.Encode());
                    break;
                case "switch":
                    Program.Dispatch(server, peer,
                        new PositionReq { SideId = (short)action["sideId"]!.GetValue<int>() }.Encode());
                    break;
                case "command":
                    Command(server, action);
                    break;
                case "sweep":
                    Program.Call(server, "SweepAcceptedCommands");
                    break;
                case "tick":
                    Tick(server, nowMs);
                    break;
                default:
                    throw new InvalidDataException($"unknown op {op}");
            }
            rows.Add(new JsonObject
            {
                ["op"] = op,
                ["packets"] = new JsonArray(capture.Packets.Select(p => p!.DeepClone()).ToArray()),
                ["peer"] = peer,
                ["state"] = State(server),
                ["step"] = step,
            });
            step++;
        }
        stdout.Write(Program.Print(rows));
        stdout.Flush();
        return 0;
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

    /// <summary>The bearer-secret identity seam: the LOGONREQ CD key the
    /// moderator gate reads (`Server.Moderation.cs:93-105`).</summary>
    private static void Credential(Srv server, uint peer, string cdKey)
    {
        var requests = (Dictionary<ConnectionId, LogonRequest>)Program.Get(server, "_peerRequests")!;
        requests[new ConnectionId(peer)].CDKey = cdKey;
    }

    private static ChatMessage Chat(Srv server, uint peer, JsonNode action)
    {
        return new ChatMessage
        {
            Message = action["message"]?.GetValue<string>() ?? "",
            MessageIsAbsent = false,
            Cd = new ChatData
            {
                SidSender = ShipIdOf(server, peer),
                ChatTarget = action["target"]?.GetValue<int>() ?? 0,
                OidRecipient = (short)(action["recipient"]?.GetValue<int>() ?? -1),
                VoiceOver = (short)(action["voiceOver"]?.GetValue<int>() ?? -1),
                CommandID = (short)(action["commandId"]?.GetValue<int>() ?? -1),
                BObjectModel = action["objectModel"]?.GetValue<bool>() ?? false,
            },
            OidTarget = (short)(action["oidTarget"]?.GetValue<int>() ?? -1),
            OtTarget = (short)(action["otTarget"]?.GetValue<int>() ?? -1),
        };
    }

    /// <summary>The accepted-command slot the script writes on a seated ship
    /// (`Ship.AcceptedShipCommandId` + the wire target triple).</summary>
    private static void Command(Srv server, JsonNode action)
    {
        var ships = (IDictionary)Program.Get(server, "_peerShips")!;
        object live = ships[new ConnectionId(action["shipPeer"]!.GetValue<uint>())]!;
        object ship = live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
        ship.GetType().GetProperty("AcceptedShipTarget", Program.F)!.SetValue(ship, null);
        ship.GetType().GetProperty("AcceptedShipWireType", Program.F)!.SetValue(ship,
            (IgcObjectType)(action["objectType"]?.GetValue<int>() ?? -1));
        ship.GetType().GetProperty("AcceptedShipWireId", Program.F)!.SetValue(ship,
            (short)(action["objectId"]?.GetValue<int>() ?? -1));
        ship.GetType().GetProperty("AcceptedShipCommandId", Program.F)!.SetValue(ship,
            (short)(action["cid"]?.GetValue<int>() ?? -1));
    }

    /// <summary>The per-tick driver in `SimPass` order: the start countdown,
    /// the periodic chat-budget refill, then ballot resolution.</summary>
    private static void Tick(Srv server, long nowMs)
    {
        double now = nowMs / 1000.0;
        Program.Call(server, "AdvanceStartCountdowns", now);
        Program.Call(server, "AdvancePeriodicRules", now);
        Program.Call(server, "ResolveBallots", server.Missions[0], now);
    }

    private static short ShipIdOf(Srv server, uint peer)
    {
        var ships = (IDictionary)Program.Get(server, "_peerShips")!;
        if (!ships.Contains(new ConnectionId(peer))) return -1;
        object live = ships[new ConnectionId(peer)]!;
        object ship = live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
        return (short)ship.GetType().GetProperty("Id", Program.F)!.GetValue(ship)!;
    }

    /// <summary>The mission + every peer's seat, readiness, budget and every
    /// pending ballot after the step.</summary>
    private static JsonObject State(Srv server)
    {
        var mission = server.Missions.Count > 0 ? server.Missions[0] : null;
        var sides = new JsonArray();
        var seats = new JsonArray();
        var budgets = new JsonArray();
        var ballots = new JsonArray();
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
                });
            var ready = (Dictionary<ConnectionId, bool>)Program.Get(server, "_playerReady")!;
            var peers = new List<(uint Peer, object Live)>();
            foreach (DictionaryEntry entry in (IDictionary)Program.Get(server, "_peerShips")!)
                peers.Add((((ConnectionId)entry.Key).Value, entry.Value!));
            peers.Sort((a, b) => a.Peer.CompareTo(b.Peer));  // the plane's dump order is peer-sorted
            foreach (var (peer, live) in peers)
            {
                object shipObject = live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
                Ship ship = (Ship)shipObject;
                object? sector = shipObject.GetType().GetProperty("Sector", Program.F)!
                    .GetValue(shipObject);
                seats.Add(new JsonObject
                {
                    ["name"] = ship.Name,
                    ["peer"] = peer,
                    ["ready"] = ready.TryGetValue(new ConnectionId(peer), out bool flag) && flag,
                    ["sectorId"] = sector is null ? null
                        : (short?)sector.GetType().GetProperty("Id", Program.F)!.GetValue(sector),
                    ["shipId"] = ship.Id,
                    ["sideId"] = ship.SideId ?? (short)-2,
                    ["stationId"] = ship.StationId ?? (short)-1,
                    ["wingId"] = ship.WingId,
                });
            }
            var chatBudgets = (IDictionary)Program.Get(server, "_chatBudgets")!;
            var budgetRows = new List<(uint Peer, int Budget)>();
            foreach (DictionaryEntry entry in chatBudgets)
            {
                object value = entry.Value!;
                int budget = (int)value.GetType().GetField("Item1", Program.F)!.GetValue(value)!;
                budgetRows.Add((((ConnectionId)entry.Key).Value, budget));
            }
            budgetRows.Sort((a, b) => a.Peer.CompareTo(b.Peer));
            foreach (var (peer, budget) in budgetRows)
                budgets.Add(new JsonObject { ["budget"] = budget, ["peer"] = peer });
            var ballotMap = (IDictionary)Program.Get(server, "_ballots")!;
            if (ballotMap.Contains(mission))
            {
                var list = (IEnumerable)ballotMap[mission]!;
                foreach (object ballotObject in list)
                {
                    var type = ballotObject.GetType();
                    JsonArray Ints(string name)
                    {
                        var array = (int[])type.GetField(name, Program.F)!.GetValue(ballotObject)!;
                        return new JsonArray(array.Select(v => (JsonNode)v).ToArray());
                    }
                    var eligible = (System.Collections.IEnumerable)type
                        .GetField("EligibleShips", Program.F)!.GetValue(ballotObject)!;
                    ballots.Add(new JsonObject
                    {
                        ["abstaining"] = Ints("Abstaining"),
                        ["ballotText"] = (string)type.GetField("BallotText", Program.F)!
                            .GetValue(ballotObject)!,
                        ["canceled"] = (bool)type.GetField("Canceled", Program.F)!
                            .GetValue(ballotObject)!,
                        ["eligible"] = new JsonArray(eligible.Cast<short>()
                            .Select(v => (JsonNode)v).ToArray()),
                        ["excludedSideId"] = (short)type.GetField("ExcludedSideId", Program.F)!
                            .GetValue(ballotObject)!,
                        ["expirationBits"] = BitConverter.DoubleToInt64Bits(
                            (double)type.GetField("Expiration", Program.F)!.GetValue(ballotObject)!),
                        ["id"] = Convert.ToUInt32(type.GetField("Id", Program.F)!
                            .GetValue(ballotObject)),
                        ["inFavor"] = Ints("InFavor"),
                        ["initiatorShipId"] = (short)type.GetField("InitiatorShipId", Program.F)!
                            .GetValue(ballotObject)!,
                        ["opposed"] = Ints("Opposed"),
                        ["proposal"] = (string)type.GetField("Proposal", Program.F)!
                            .GetValue(ballotObject)!,
                        ["type"] = Convert.ToInt32(type.GetField("Type", Program.F)!
                            .GetValue(ballotObject)),
                        ["votingSideId"] = (short)type.GetField("VotingSideId", Program.F)!
                            .GetValue(ballotObject)!,
                    });
                }
            }
        }
        return new JsonObject
        {
            ["ballots"] = ballots,
            ["budgets"] = budgets,
            ["lobbyMarks"] = LobbyMarks(server),
            ["missionOwnerSideId"] = mission?.MissionOwnerSideId,
            ["seats"] = seats,
            ["sides"] = sides,
            ["stage"] = mission is null ? -1 : (int)mission.Stage,
        };
    }

    /// The lobby dirty marks since the first snapshot (the plane's observable
    /// counterpart of `Server.LobbyDirtyVersion`; the baseline is the version
    /// after the scripted seats, exactly where the Rust plane adopts).
    private static readonly Dictionary<Srv, long> Baselines = new();
    private static long LobbyMarks(Srv server)
    {
        long version = server.LobbyDirtyVersion;
        if (!Baselines.TryGetValue(server, out long baseline))
        {
            baseline = version;
            Baselines[server] = baseline;
        }
        return version - baseline;
    }
}
