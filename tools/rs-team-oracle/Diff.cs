using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Identity;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsTeamOracle;

/// <summary>
/// Replays an authored team/owner/mission-parameter action script through the
/// unchanged server, capturing every outbound packet (recipient + exact message
/// bytes) per step and the post-step seat/side/owner state.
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
                case "missionparams":
                    Program.Dispatch(server, peer, MissionParams(server, action).Encode());
                    break;
                case "teaminfo":
                    Program.Dispatch(server, peer, new SetTeamInfo
                    {
                        SquadId = action["squadId"]?.GetValue<int>() ?? -1,
                        SideId = (short)(action["sideId"]?.GetValue<int>() ?? 0),
                        SideName = action["name"]!.GetValue<string>(),
                    }.Encode());
                    break;
                case "owner":
                    if (action["bot"]?.GetValue<bool>() == true)
                    {
                        var bots = (HashSet<ConnectionId>)Program.Get(server, "_botAuthenticated")!;
                        bots.Add(new ConnectionId(peer));
                        Program.Dispatch(server, peer, new SetMissionOwner
                        {
                            SideId = (short)action["sideId"]!.GetValue<int>(),
                            ShipId = 0,
                        }.Encode());
                    }
                    break;
                case "autoaccept":
                    Program.Dispatch(server, peer,
                        new AutoAccept { SideId = (short)action["sideId"]!.GetValue<int>(),
                            FAutoAccept = action["accept"]?.GetValue<bool>() ?? true }.Encode());
                    break;
                case "locksides":
                    Program.Dispatch(server, peer,
                        new LockSides { FLock = action["lock"]?.GetValue<bool>() ?? true }.Encode());
                    break;
                case "locklobby":
                    Program.Dispatch(server, peer,
                        new LockLobby { FLock = action["lock"]?.GetValue<bool>() ?? true }.Encode());
                    break;
                case "alliance":
                    Program.Dispatch(server, peer, new ChangeAlliance
                    {
                        SideId = (short)(action["sideId"]?.GetValue<int>() ?? -1),
                        SideAlly = (short)(action["sideAlly"]?.GetValue<int>() ?? -1),
                    }.Encode());
                    break;
                case "switch":
                    Program.Dispatch(server, peer,
                        new PositionReq { SideId = (short)action["sideId"]!.GetValue<int>() }.Encode());
                    break;
                case "posack":
                    Program.Dispatch(server, peer, new PositionAck
                    {
                        ShipId = action["shipPeer"] is { } shipPeer
                            ? ShipIdOf(server, shipPeer.GetValue<uint>())
                            : (short)action["shipId"]!.GetValue<int>(),
                        SideId = (short)action["sideId"]!.GetValue<int>(),
                        FAccepted = action["accepted"]?.GetValue<bool>() ?? true,
                    }.Encode());
                    break;
                case "leave":
                    Program.Dispatch(server, peer, new Logoff().Encode());
                    break;
                case "rank":
                    SetRank(server, peer, (short)action["rank"]!.GetValue<int>());
                    break;
                case "squads":
                    InjectIdentity(server, peer, action["squads"]!);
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

    /// <summary>The transport's accept-time join (same seam as RS-H53).</summary>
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

    /// <summary>The mission-parameter edit: clone the current <c>misparms</c>
    /// stand-in (the value the C# echo guards compare against), apply the
    /// script's fields, then let the production handler validate/apply it.</summary>
    private static MissionParamsMsg MissionParams(Srv server, JsonNode action)
    {
        var mission = server.Missions[0];
        var current = (MissionParamsMsg)Program.Call(server, "ParamsOf", mission)!;
        var bytes = current.Encode();
        var msg = MissionParamsMsg.DecodeParams(bytes.AsSpan(4, 252).ToArray());
        int? Int(string key) => action[key]?.GetValue<int>();
        if (Int("nTeams") is { } nTeams) msg.NTems = (short)nTeams;
        if (Int("nMaxPlayersPerTeam") is { } maxPer) msg.NMaxPlayersPerTeam = (byte)maxPer;
        if (Int("iMaxImbalance") is { } imbalance) msg.IMaxImbalance = (short)imbalance;
        if (Int("iMinRank") is { } minRank) msg.IMinRank = (short)minRank;
        if (Int("iMaxRank") is { } maxRank) msg.IMaxRank = (short)maxRank;
        if (Int("iLives") is { } lives) msg.ILives = (short)lives;
        if (Int("conquestPercentage") is { } conquest) msg.IGoalConquestPercentage = (short)conquest;
        if (Int("territoryPercentage") is { } territory) msg.IGoalTerritoryPercentage = (short)territory;
        if (Int("flagsCount") is { } flags) msg.NGoalFlagsCount = (short)flags;
        if (Int("artifactsCount") is { } artifacts) msg.NGoalArtifactsCount = (short)artifacts;
        if (Int("teamKills") is { } kills) msg.NGoalTeamKills = (short)kills;
        if (action["rgCivId"]?.AsArray() is { } civs)
            for (int i = 0; i < civs.Count && i < MissionParamsMsg.CSidesMax; i++)
                msg.RgCivId[i] = (short)civs[i]!.GetValue<int>();
        if (action["bits"]?.AsObject() is { } bits)
            foreach (var pair in bits)
                msg[BitIndex(pair.Key)] = pair.Value!.GetValue<bool>();
        return msg;
    }

    private static int BitIndex(string name) => name switch
    {
        "allowEmptyTeams" => MissionParamsMsg.BitAllowEmptyTeams,
        "allowDefections" => MissionParamsMsg.BitAllowDefections,
        "lockLobby" => MissionParamsMsg.BitLockLobby,
        "lockSides" => MissionParamsMsg.BitLockSides,
        "lockTeamSettings" => MissionParamsMsg.BitLockTeamSettings,
        "lockGameOpen" => MissionParamsMsg.BitLockGameOpen,
        "squadGame" => MissionParamsMsg.BitSquadGame,
        "objectModelCreated" => MissionParamsMsg.BitObjectModelCreated,
        "clubGame" => MissionParamsMsg.BitClubGame,
        _ => throw new InvalidDataException($"unknown params bit {name}"),
    };

    private static void SetRank(Srv server, uint peer, short rank)
    {
        var ships = (IDictionary)Program.Get(server, "_peerShips")!;
        object live = ships[new ConnectionId(peer)]!;
        object score = live.GetType().GetProperty("PlayerScore", Program.F)!.GetValue(live)!;
        score.GetType().GetProperty("Rank", Program.F)!.SetValue(score, rank);
    }

    private static short ShipIdOf(Srv server, uint peer)
    {
        var ships = (IDictionary)Program.Get(server, "_peerShips")!;
        object live = ships[new ConnectionId(peer)]!;
        object ship = live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
        return (short)ship.GetType().GetProperty("Id", Program.F)!.GetValue(ship)!;
    }

    /// <summary>
    /// Inject the verified lobby identity (squad claims) a join token would
    /// stamp — a test-only harness seam; the production identity path verifies a
    /// signed token, which is RS-H33's oracle scope.
    /// </summary>
    private static void InjectIdentity(Srv server, uint peer, JsonNode squads)
    {
        var claims = new List<SquadClaim>();
        foreach (JsonNode? claim in squads.AsArray())
            claims.Add(new SquadClaim(claim!["id"]!.GetValue<string>(),
                claim["name"]!.GetValue<string>(), claim["canLead"]?.GetValue<bool>() ?? false));
        var identities = (Dictionary<ConnectionId, JoinIdentity>)Program.Get(server, "_peerIdentities")!;
        identities[new ConnectionId(peer)] = new JoinIdentity(
            "harness", "harness", $"peer-{peer}", $"Pilot{peer}", 0, long.MaxValue,
            $"harness-{peer}", claims);
    }

    /// <summary>The mission + every peer's seat/side/home state after the step.</summary>
    private static JsonObject State(Srv server, long nowMs)
    {
        _ = nowMs;
        var mission = server.Missions.Count > 0 ? server.Missions[0] : null;
        var sides = new JsonArray();
        var ships = new JsonArray();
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
        }
        return new JsonObject
        {
            ["cookie"] = mission?.Cookie ?? 0,
            ["lobbyMarks"] = LobbyMarks(server),
            ["missionOwnerSideId"] = mission?.MissionOwnerSideId,
            ["pending"] = new JsonArray(),
            ["ships"] = ships,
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

    private static JsonArray Floats(Allegiance.Core.Collision.Vector3 v) => new(
        BitConverter.SingleToUInt32Bits(v.X),
        BitConverter.SingleToUInt32Bits(v.Y),
        BitConverter.SingleToUInt32Bits(v.Z));
}
