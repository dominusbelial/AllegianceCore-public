using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace RsOracle.Schema;

/// <summary>
/// RS-H10 — the independent per-ID oracle sheet for wire ids 1–35 (except 26).
/// Every literal byte, decode value and refusal comes from the shipped C#
/// codecs (<c>Encode</c>/<c>Decode</c>), never from the Rust side. Rows:
/// <c>typical</c> (a real value), <c>absent</c> (all optional parts omitted),
/// <c>max</c> (maximum string/array), <c>truncated</c>, <c>bad-var</c> (a shifted
/// or over-long var offset/length), <c>wrong-fmid</c> and <c>wrong-cbmsg</c>.
/// </summary>
internal static class Ids1To35
{
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static byte[] Latin1(string s) => Encoding.Latin1.GetBytes(s);

    /// <summary>One building block of the sheet: a typed C#-encoded message.</summary>
    private sealed record Sample(ushort Id, string Name, byte[] Bytes, bool HasVar, bool HasOptional,
        string? Absent = null, string? Max = null);

    private static Dictionary<string, object?> Values(ushort id, byte[] bytes) => id switch
    {
        1 => LogonValues(LogonRequest.Decode(bytes)),
        2 => LogonAckValues(LogonAck.Decode(bytes)),
        3 => new(),
        4 => LoadoutRequestValues(BuyLoadoutRequest.Decode(bytes)),
        5 => LoadoutAckValues(BuyLoadoutAck.Decode(bytes)),
        6 => ObjectSpottedValues(ObjectSpotted.Decode(bytes)),
        7 => SetClusterValues(SetCluster.Decode(bytes), bytes),
        8 => new() { ["dev_id"] = DevCompleted.Decode(bytes).DevId },
        9 => new()
        {
            ["f_generate_civ_briefing"] = SetBriefingText.Decode(bytes).FGenerateCivBriefing,
            ["text_hex"] = Hex(Latin1(SetBriefingText.Decode(bytes).Text)),
        },
        10 => PlayerInfoValues(PlayerInfo.Decode(bytes)),
        11 => StaticMapValues(StaticMapInfo.Decode(bytes)),
        12 => ProjectileValues(ProjectileInstance.Decode(bytes)),
        13 => RankInfoValues(RankInfo.Decode(bytes)),
        14 => new() { ["time_start"] = SetStartTime.Decode(bytes).TimeStart },
        15 => SetTeamInfoValues(SetTeamInfo.Decode(bytes)),
        16 => new()
        {
            ["ship_id_rescuer"] = PlayerRescued.Decode(bytes).ShipIdRescuer,
            ["ship_id_rescuee"] = PlayerRescued.Decode(bytes).ShipIdRescuee,
        },
        17 => BallotValues(Ballot.Decode(bytes)),
        18 => new() { ["ballot_id"] = CancelBallot.Decode(bytes).BallotId },
        19 => VoteValues(Vote.Decode(bytes)),
        20 => new()
        {
            ["ship_id"] = ShipDelete.Decode(bytes).ShipId,
            ["sdr"] = ShipDelete.Decode(bytes).Sdr,
        },
        21 => new(),
        23 => ChatValues(ChatMessage.Decode(bytes)),
        24 => ShipUpdateValues(ShipUpdate.Decode(bytes), bytes),
        28 => TreasureValues(TreasureSpawn.Decode(bytes)),
        30 => new()
        {
            ["treasure_id"] = DestroyTreasure.Decode(bytes).TreasureId,
            ["sector_id"] = DestroyTreasure.Decode(bytes).SectorId,
        },
        31 => NewShipValues(NewShipInstance.Decode(bytes)),
        33 => new()
        {
            ["ship_id"] = DropPart.Decode(bytes).ShipID,
            ["et"] = (short)DropPart.Decode(bytes).Et,
            ["mount"] = DropPart.Decode(bytes).Mount,
        },
        34 => new()
        {
            ["ship_id"] = SwapPart.Decode(bytes).ShipID,
            ["et_old"] = (short)SwapPart.Decode(bytes).EtOld,
            ["mount_old"] = SwapPart.Decode(bytes).MountOld,
            ["mount_new"] = SwapPart.Decode(bytes).MountNew,
        },
        35 => new()
        {
            ["time_client"] = Ping.Decode(bytes).TimeClient,
            ["time_server"] = Ping.Decode(bytes).TimeServer,
            ["fmg"] = Ping.Decode(bytes).Fmg,
        },
        _ => throw new ArgumentException($"no ids1_35 decoder for {id}"),
    };

    private static byte[] Reencode(ushort id, byte[] bytes) => id switch
    {
        1 => LogonRequest.Decode(bytes).Encode(),
        2 => LogonAck.Decode(bytes).Encode(),
        3 => Logoff.Decode(bytes).Encode(),
        4 => BuyLoadoutRequest.Decode(bytes).Encode(),
        5 => BuyLoadoutAck.Decode(bytes).Encode(),
        6 => ObjectSpotted.Decode(bytes).Encode(),
        7 => SetCluster.Decode(bytes).Encode(),
        8 => DevCompleted.Decode(bytes).Encode(),
        9 => SetBriefingText.Decode(bytes).Encode(),
        10 => PlayerInfo.Decode(bytes).Encode(),
        11 => StaticMapInfo.Decode(bytes).Encode(),
        12 => ProjectileInstance.Decode(bytes).Encode(),
        13 => RankInfo.Decode(bytes).Encode(),
        14 => SetStartTime.Decode(bytes).Encode(),
        15 => SetTeamInfo.Decode(bytes).Encode(),
        16 => PlayerRescued.Decode(bytes).Encode(),
        17 => Ballot.Decode(bytes).Encode(),
        18 => CancelBallot.Decode(bytes).Encode(),
        19 => Vote.Decode(bytes).Encode(),
        20 => ShipDelete.Decode(bytes).Encode(),
        21 => RandomizeTeams.Decode(bytes).Encode(),
        23 => ChatMessage.Decode(bytes).Encode(),
        24 => ShipUpdate.Decode(bytes).Encode(),
        28 => TreasureSpawn.Decode(bytes).Encode(),
        30 => DestroyTreasure.Decode(bytes).Encode(),
        31 => NewShipInstance.Decode(bytes).Encode(),
        33 => DropPart.Decode(bytes).Encode(),
        34 => SwapPart.Decode(bytes).Encode(),
        35 => Ping.Decode(bytes).Encode(),
        _ => throw new ArgumentException($"no ids1_35 re-encoder for {id}"),
    };

    // ── decode-value builders (what the shipped C# decoder hands back) ─────

    private static string? Text(string? s) => s is null ? null : Hex(Latin1(s));

    private static Dictionary<string, object?> LogonValues(LogonRequest m) => new()
    {
        ["character_name_hex"] = Text(m.CharacterName),
        ["zone_ticket_hex"] = m.ZoneTicket is null ? null : Hex(m.ZoneTicket),
        ["cd_key_hex"] = Text(m.CDKey),
        ["mission_password_hex"] = Text(m.MissionPassword),
        ["fedsrv_ver"] = m.FedsrvVer,
        ["time"] = m.Time,
        ["dw_cookie"] = m.DwCookie,
        ["crc_file_list"] = m.CrcFileList,
        ["steam_ticket_hex"] = Hex(m.SteamAuthTicket ?? Array.Empty<byte>()),
        ["steam_ticket_length"] = m.SteamAuthTicketLength,
        ["steam_id"] = m.SteamID,
        ["drm_hash_hex"] = Hex(Latin1(m.DrmHash ?? "")),
        ["resume_token"] = m.ResumeToken,
        ["client_version_hex"] = Text(m.ClientVersion),
    };

    private static Dictionary<string, object?> LogonAckValues(LogonAck m) => new()
    {
        ["char_name_hex"] = Text(m.CharNameOrFailureReason),
        ["time_server"] = m.TimeServer,
        ["ship_id"] = m.ShipID,
        ["f_validated"] = m.FValidated,
        ["f_retry"] = m.FRetry,
        ["cookie"] = m.Cookie,
    };

    private static object?[] PartsValues(IEnumerable<ExpandedPartData> parts) => parts
        .Select(p => (object?)new object?[] { p.PartId, p.Amount, p.MountId, p.FractionMounted })
        .ToArray();

    private static Dictionary<string, object?> LoadoutRequestValues(BuyLoadoutRequest m) => new()
    {
        ["hull_id"] = m.HullId,
        ["flags"] = (byte)(m.FLaunch ? 1 : 0),
        ["launch"] = m.FLaunch,
        ["parts"] = PartsValues(m.Parts),
    };

    private static Dictionary<string, object?> LoadoutAckValues(BuyLoadoutAck m) => new()
    {
        ["hull_id"] = m.HullId,
        ["flags"] = (byte)((m.FBoughtEverything ? 1 : 0) | (m.FLaunch ? 2 : 0)),
        ["bought"] = m.FBoughtEverything,
        ["launch"] = m.FLaunch,
        ["parts"] = PartsValues(m.Parts),
    };

    private static Dictionary<string, object?> ObjectSpottedValues(ObjectSpotted m) => new()
    {
        ["ot_object"] = m.OtObject,
        ["oid_object"] = m.OidObject,
        ["ot_spotter"] = m.OtSpotter,
        ["oid_spotter"] = m.OidSpotter,
    };

    /// <summary>The canonical compact slots (raw wire bytes: the RS-H09 stored
    /// form) plus the exact integer fields of the embedded ship record.</summary>
    private static string SlotHex(byte[] bytes)
    {
        var sb = new StringBuilder();
        foreach (var (offset, width) in new[] { (10, 4), (30, 8), (38, 5), (43, 3), (46, 6), (52, 1) })
            sb.Append(Hex(bytes.AsSpan(offset, width)));
        return sb.ToString();
    }

    private static Dictionary<string, object?> SetClusterValues(SetCluster m, byte[] bytes) => new()
    {
        ["sector_id"] = m.SectorId,
        ["ship_id"] = m.Ship.ShipId,
        ["state_m"] = m.Ship.StateM,
        ["time"] = m.Ship.Time,
        ["cookie"] = m.Cookie,
        ["slots_hex"] = SlotHex(bytes),
    };

    private static object?[] PersistValues(IEnumerable<PlayerInfo.PersistPlayerScore> entries) => entries
        .Select(e => (object?)new object?[]
        {
            (ulong)BitConverter.SingleToUInt32Bits(e.Score),
            (ulong)BitConverter.SingleToUInt32Bits(e.CombatRating),
            e.Rank,
            e.CivId,
        })
        .ToArray();

    private static Dictionary<string, object?> PlayerInfoValues(PlayerInfo m) => new()
    {
        ["character_name_hex"] = Text(m.CharacterName),
        ["money"] = m.Money,
        ["n_kills"] = m.NKills,
        ["n_ejections"] = m.NEjections,
        ["n_deaths"] = m.NDeaths,
        ["f_experience_bits"] = (ulong)BitConverter.SingleToUInt32Bits(m.FExperience),
        ["i_side"] = m.ISide,
        ["ship_id"] = m.ShipId,
        ["rank_id"] = m.RankId,
        ["dtid_drone"] = m.DtidDrone,
        ["pilot_type"] = m.PilotType,
        ["abm_orders"] = m.AbmOrders,
        ["base_object_id"] = m.BaseObjectId,
        ["persist"] = PersistValues(m.PersistScores),
    };

    private static Dictionary<string, object?> StaticMapValues(StaticMapInfo m) => new()
    {
        ["maps"] = m.Maps.Select(r => (object?)new object?[]
        {
            Hex(Latin1(r.FileName)),
            Hex(Latin1(r.FriendlyName)),
            r.Teams,
        }).ToArray(),
    };

    private static Dictionary<string, object?> ProjectileValues(ProjectileInstance m) => new()
    {
        ["time_create"] = m.TimeCreate,
        ["projectile_type_id"] = m.ProjectileTypeId,
        ["forward_bits"] = new[] { m.Forward.X, m.Forward.Y, m.Forward.Z }
            .Select(f => (ulong)BitConverter.SingleToUInt32Bits(f)).ToArray(),
        ["velocity_bits"] = new[] { m.Velocity.X, m.Velocity.Y, m.Velocity.Z }
            .Select(f => (ulong)BitConverter.SingleToUInt32Bits(f)).ToArray(),
        ["lifespan_bits"] = (ulong)BitConverter.SingleToUInt32Bits(m.Lifespan),
        ["position_bits"] = new[] { m.Position.X, m.Position.Y, m.Position.Z }
            .Select(f => (ulong)BitConverter.SingleToUInt32Bits(f)).ToArray(),
        ["launcher_id"] = m.LauncherId,
        ["launcher_type"] = (short)m.LauncherType,
    };

    private static Dictionary<string, object?> RankInfoValues(RankInfo m) => new()
    {
        ["c_ranks"] = (short)m.Ranks.Length,
        ["ranks"] = m.Ranks.Select(r => (object?)new object?[]
        {
            r.RequiredRanking,
            r.Civ,
            r.Rank,
            Hex(Latin1(r.RankName)),
        }).ToArray(),
    };

    private static Dictionary<string, object?> SetTeamInfoValues(SetTeamInfo m) => new()
    {
        ["squad_id"] = m.SquadId,
        ["side_id"] = m.SideId,
        ["side_name_hex"] = Hex(Latin1(m.SideName)),
    };

    private static Dictionary<string, object?> BallotValues(Ballot m) => new()
    {
        ["ballot_text_hex"] = Hex(Latin1(m.BallotText)),
        ["ot_initiator"] = m.OtInitiator,
        ["oid_initiator"] = m.OidInitiator,
        ["ballot_id"] = m.BallotId,
        ["time_expiration"] = m.TimeExpiration,
        ["hide_to_leader"] = m.HideToLeader,
    };

    private static Dictionary<string, object?> VoteValues(Vote m) => new()
    {
        ["ballot_id"] = m.BallotId,
        ["agree"] = m.Agree,
    };

    private static Dictionary<string, object?> ChatValues(ChatMessage m) => new()
    {
        ["message_hex"] = Hex(Latin1(m.Message)),
        ["message_absent"] = m.MessageIsAbsent,
        ["sid_sender"] = m.SidSender,
        ["chat_target"] = m.ChatTarget,
        ["oid_recipient"] = m.OidRecipient,
        ["voice_over"] = m.VoiceOver,
        ["command_id"] = m.CommandID,
        ["b_object_model"] = m.BObjectModel,
        ["oid_target"] = m.OidTarget,
        ["ot_target"] = m.OtTarget,
    };

    private static Dictionary<string, object?> ShipUpdateValues(ShipUpdate m, byte[] bytes) => new()
    {
        ["time"] = m.Time,
        ["cookie"] = m.Cookie,
        ["payload_time"] = m.Payload.Time,
        ["state_m"] = m.Payload.StateM,
        ["slots_hex"] = Hex(bytes.AsSpan(25, 8)) + Hex(bytes.AsSpan(39, 5))
            + Hex(bytes.AsSpan(44, 3)) + Hex(bytes.AsSpan(47, 1)),
    };

    private static Dictionary<string, object?> TreasureValues(TreasureSpawn m) => new()
    {
        ["p0_bits"] = m.Data.P0.Select(f => (ulong)BitConverter.SingleToUInt32Bits(f)).ToArray(),
        ["v0_bits"] = m.Data.V0.Select(f => (ulong)BitConverter.SingleToUInt32Bits(f)).ToArray(),
        ["lifespan_bits"] = (ulong)BitConverter.SingleToUInt32Bits(m.Data.Lifespan),
        ["time0"] = m.Data.Time0,
        ["object_id"] = m.Data.ObjectId,
        ["treasure_id"] = m.Data.TreasureId,
        ["cluster_id"] = m.Data.ClusterId,
        ["amount"] = m.Data.Amount,
        ["treasure_code"] = (byte)m.Data.TreasureCode,
        ["create_now"] = m.Data.CreateNow,
    };

    private static Dictionary<string, object?> NewShipValues(NewShipInstance m) => new()
    {
        ["character_name_hex"] = Text(m.CharacterName),
        ["hull_id"] = m.HullId,
        ["ship_id"] = m.ShipId,
        ["side_id"] = m.SideId,
        ["pilot_type"] = m.PilotType,
    };

    // ── samples ───────────────────────────────────────────────────────────

    private static byte[] Body47()
    {
        var body = new byte[47];
        BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan(0), 7);        // shipID
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), 0x0400);  // stateM
        body[4] = 64; body[5] = 192; body[6] = 32; body[7] = 127;          // controls
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), 0x0010_0000);
        for (int i = 0; i < 3; i++)                                        // position
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(12 + 4 * i),
                BitConverter.SingleToUInt32Bits(1234.5f + i));
        var orient = new byte[8];
        CompactOrientationCodec.Encode(new Orientation(), orient);
        orient.CopyTo(body.AsSpan(24));
        body[32] = 0x08; body[33] = 0x00; body[34] = 0xF0; body[35] = 0x00; body[36] = 0x00;
        body[37] = 0x20; body[38] = 0x00; body[39] = 0xE0;                 // turn rates
        body[40] = 240; body[41] = 120; body[42] = 240; body[43] = 240;
        body[44] = 240; body[45] = 60;                                     // fractions
        body[46] = 200;                                                    // power
        return body;
    }

    private static byte[] Body39()
    {
        var body = new byte[39];
        BinaryPrimitives.WriteUInt32LittleEndian(body, 0x0020_0000);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), BitConverter.SingleToUInt32Bits(10.5f));
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), BitConverter.SingleToUInt32Bits(-2.25f));
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(12), BitConverter.SingleToUInt32Bits(0f));
        var orient = new byte[8];
        CompactOrientationCodec.Encode(new Orientation(), orient);
        orient.CopyTo(body.AsSpan(16));
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(24), 0x1020);
        body[26] = 0; body[27] = 127; body[28] = 0; body[29] = 64;
        body[30] = 0x08; body[31] = 0x00; body[32] = 0xF0; body[33] = 0x00; body[34] = 0x00;
        body[35] = 0x20; body[36] = 0x00; body[37] = 0xE0;
        body[38] = 240;
        return body;
    }

    private static readonly ExpandedPartData[] TypicalParts =
    {
        new(101, 2, 0, ExpandedPartData.FullyMounted),
        new(202, 1, 3, 120),
    };

    private static readonly StaticMapRecord[] TypicalMaps =
    {
        new("p1.igc", "Plane One", 2),
        new("c1.igc", "Cavern", 3),
    };

    private static readonly RankInfoEntry[] TypicalRanks =
    {
        new(0, -1, 1, "Recruit"),
        new(0, -1, 2, "Ensign"),
    };

    private static List<Sample> Samples()
    {
        var samples = new List<Sample>();

        var logon = new LogonRequest
        {
            CharacterName = "Scout",
            ZoneTicket = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            CDKey = "fixture-key",
            MissionPassword = "pass ",
            FedsrvVer = LogonRequest.MsgVer,
            Time = 0x0010_0000,
            DwCookie = uint.MaxValue,
            CrcFileList = 0x1234_5678,
            SteamAuthTicket = new byte[] { 9, 8, 7, 6 },
            SteamAuthTicketLength = 4,
            SteamID = 0x0102_0304_0506_0708,
            DrmHash = "drm-hash",
        };
        samples.Add(new(1, "LOGONREQ", logon.Encode(), true, true,
            Absent: "four null var items, no port tails",
            Max: "character name = 64000 'a'"));

        var tails = new LogonRequest
        {
            CharacterName = "Scout",
            CDKey = "fixture-key",
            FedsrvVer = LogonRequest.MsgVer,
            ResumeToken = 0xDEAD_BEEF,
            ClientVersion = "2.0.1",
        };
        samples.Add(new(1, "LOGONREQ", tails.Encode(), true, false));

        var logonAck = new LogonAck
        {
            CharNameOrFailureReason = "Scout",
            TimeServer = 0x1122_3344,
            ShipID = 42,
            FValidated = true,
            FRetry = false,
            Cookie = 7,
        };
        samples.Add(new(2, "LOGONACK", logonAck.Encode(), true, true,
            Absent: "null failure reason", Max: "failure reason = 65514 chars"));

        samples.Add(new(3, "LOGOFF", new Logoff().Encode(), false, false));
        samples.Add(new(4, "BUY_LOADOUT",
            new BuyLoadoutRequest { HullId = 3, FLaunch = true, Parts = TypicalParts }.Encode(),
            true, false, Max: "20 parts"));
        samples.Add(new(5, "BUY_LOADOUT_ACK",
            new BuyLoadoutAck { HullId = 3, FBoughtEverything = true, FLaunch = false, Parts = TypicalParts }.Encode(),
            true, false, Max: "20 parts"));
        samples.Add(new(6, "OBJECT_SPOTTED",
            new ObjectSpotted { OtObject = 5, OidObject = 12, OtSpotter = 0, OidSpotter = 7 }.Encode(),
            false, false));
        var clusterBody = Body47();
        var clusterReader = new WireReader(clusterBody);
        samples.Add(new(7, "SET_CLUSTER",
            new SetCluster
            {
                SectorId = 2,
                Ship = ServerShipUpdate.DecodeBody(ref clusterReader),
                Cookie = 7,
            }.Encode(),
            false, false));
        samples.Add(new(8, "DEV_COMPLETED", new DevCompleted { DevId = 31 }.Encode(), false, false));
        samples.Add(new(9, "SET_BRIEFING_TEXT",
            new SetBriefingText { Text = "café   ", FGenerateCivBriefing = true }.Encode(), true, false));
        samples.Add(new(10, "PLAYERINFO",
            new PlayerInfo
            {
                CharacterName = "Scout",
                Money = 250,
                NKills = 3,
                NEjections = 1,
                NDeaths = 2,
                FExperience = 12.5f,
                ISide = 1,
                ShipId = 42,
                PersistScores = new[]
                {
                    new PlayerInfo.PersistPlayerScore(12.5f, 3.25f, 5, -1),
                },
            }.Encode(),
            true, false, Max: "20 persist entries"));
        samples.Add(new(11, "STATIC_MAP_INFO",
            new StaticMapInfo { Maps = (StaticMapRecord[])TypicalMaps }.Encode(), true, false,
            Max: "1489 map records"));
        var projectile = new ProjectileInstance
        {
            TimeCreate = 0x0001_2345,
            ProjectileTypeId = 77,
            Forward = new Vector3(1.0f, 0.0f, 0.0f),
            Velocity = new Vector3(0.0f, 250.0f, -12.5f),
            Lifespan = 6.5f,
            Position = new Vector3(-100.25f, 4.5f, 33.0f),
            LauncherId = 42,
        };
        samples.Add(new(12, "PROJECTILE_INSTANCE", projectile.Encode(), false, false));
        var probeRound = new ProjectileInstance
        {
            TimeCreate = 0x0001_2346,
            ProjectileTypeId = 78,
            Forward = new Vector3(0.0f, 0.0f, -1.0f),
            Velocity = new Vector3(0.0f, 0.0f, -300.0f),
            Lifespan = 2.0f,
            Position = new Vector3(1.0f, 2.0f, 3.0f),
            LauncherId = 9,
            LauncherType = IgcObjectType.Probe,
        };
        samples.Add(new(12, "PROJECTILE_INSTANCE", probeRound.Encode(), false, false));
        samples.Add(new(13, "RANK_INFO", new RankInfo { Ranks = TypicalRanks }.Encode(), true, false,
            Max: "1819 rank records"));
        samples.Add(new(14, "SET_START_TIME", new SetStartTime { TimeStart = 0x0020_0000 }.Encode(),
            false, false));
        samples.Add(new(15, "SET_TEAM_INFO",
            new SetTeamInfo { SquadId = 1234, SideId = 2, SideName = "Blue Squad" }.Encode(),
            false, false));
        samples.Add(new(16, "PLAYER_RESCUED",
            new PlayerRescued { ShipIdRescuer = 42, ShipIdRescuee = 43 }.Encode(), false, false));
        samples.Add(new(17, "BALLOT",
            new Ballot
            {
                BallotText = "Start the game?",
                OtInitiator = 12,
                OidInitiator = 2,
                BallotId = 5,
                TimeExpiration = 0x0030_0000,
                HideToLeader = true,
            }.Encode(), true, false, Max: "65510-char ballot text"));
        samples.Add(new(18, "CANCEL_BALLOT", new CancelBallot { BallotId = 5 }.Encode(), false, false));
        samples.Add(new(19, "VOTE", new Vote { BallotId = 5, Agree = true }.Encode(), false, false));
        samples.Add(new(20, "SHIP_DELETE", new ShipDelete { ShipId = 42, Sdr = ShipDelete.SdrKilled }.Encode(),
            false, false));
        samples.Add(new(21, "RANDOMIZE_TEAMS", new RandomizeTeams().Encode(), false, false));
        samples.Add(new(23, "CHATMESSAGE",
            new ChatMessage
            {
                Message = "hello there  ",
                Cd = new ChatData
                {
                    SidSender = 42,
                    ChatTarget = -1,
                    OidRecipient = -1,
                    VoiceOver = -1,
                    CommandID = -1,
                    BObjectModel = false,
                },
                OidTarget = -1,
                OtTarget = 0,
            }.Encode(), true, true, Absent: "native null text (cbMessage = 0)", Max: "65506-char text"));
        var chatNull = new ChatMessage
        {
            MessageIsAbsent = true,
            Message = "",
            Cd = new ChatData { SidSender = 42, ChatTarget = 3, OidRecipient = 42, VoiceOver = 5, CommandID = 1, BObjectModel = true },
            OidTarget = 12,
            OtTarget = 0,
        };
        samples.Add(new(23, "CHATMESSAGE", chatNull.Encode(), true, false));
        var updateBody = Body39();
        var updateReader = new WireReader(updateBody);
        samples.Add(new(24, "SHIP_UPDATE",
            new ShipUpdate
            {
                Time = 0x0020_0000,
                Cookie = 7,
                Payload = ClientShipUpdate.DecodeBody(ref updateReader),
            }.Encode(), false, false));
        samples.Add(new(28, "TREASURE",
            new TreasureSpawn
            {
                Data = new DataTreasureIGC(
                    P0: new[] { 100.5f, -200.25f, 300f },
                    V0: new[] { 1f, 2f, 3f },
                    Lifespan: 30f,
                    Time0: 0x0010_0000,
                    ObjectId: 12,
                    TreasureId: 4,
                    ClusterId: 2,
                    Amount: 5,
                    TreasureCode: TreasureCode.Cash,
                    CreateNow: true),
            }.Encode(), false, false));
        samples.Add(new(30, "DESTROY_TREASURE", new DestroyTreasure { TreasureId = 12, SectorId = 2 }.Encode(),
            false, false));
        samples.Add(new(31, "NEW_SHIP_INSTANCE",
            new NewShipInstance { CharacterName = "Scout", HullId = 3, ShipId = 42, SideId = 1 }.Encode(),
            true, false));
        samples.Add(new(33, "DROP_PART",
            new DropPart { ShipID = 42, Et = EquipmentType.Weapon, Mount = 1 }.Encode(), false, false));
        samples.Add(new(34, "SWAP_PART",
            new SwapPart { ShipID = 42, EtOld = EquipmentType.Weapon, MountOld = 1, MountNew = -2 }.Encode(),
            false, false));
        samples.Add(new(35, "PING",
            new Ping { TimeClient = 0x1234_5678, TimeServer = 0xFFEE_DDCC, Fmg = 1 }.Encode(),
            false, false));
        return samples;
    }

    private static WireReader MakeReader(byte[] body) => new(body);

    // ── row assembly ──────────────────────────────────────────────────────

    private static object? Row(string name, ushort id, string message, byte[] bytes, bool slim = false)
    {
        var row = new Dictionary<string, object?>
        {
            ["case"] = name,
            ["id"] = id,
            ["message"] = message,
            ["length"] = bytes.Length,
            ["hex"] = Hex(bytes),
        };
        try
        {
            Dictionary<string, object?> values = Values(id, bytes);
            byte[] reencoded = Reencode(id, bytes);
            row["outcome"] = "accept";
            row["values"] = slim ? new Dictionary<string, object?>() : values;
            if (slim)
            {
                row["values_omitted"] = "max row: large payload compared by SHA-256, not echoed";
                row["payload_sha256"] = Hash(bytes);
            }
            row["reencoded_length"] = reencoded.Length;
            row["reencoded_sha256"] = Hash(reencoded);
            row["round_trip_equal"] = reencoded.AsSpan().SequenceEqual(bytes);
        }
        catch (Exception e)
        {
            row["outcome"] = e.GetType().FullName;
            row["exception_message"] = e.Message;
        }
        return row;
    }

    private static byte[] Patch(byte[] bytes, int offset, ushort value)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var all = new byte[parts.Sum(p => p.Length)];
        int at = 0;
        foreach (var part in parts)
        {
            part.CopyTo(all, at);
            at += part.Length;
        }
        return all;
    }

    /// <summary>The five most frequent ids 1–35 messages, measured the same way
    /// as the RS-H08 rows: encode/decode ns and per-operation allocations.</summary>
    public static void Bench(int iterations, List<object?> rows)
    {
        var ping = new Ping { TimeClient = 0x1234_5678, TimeServer = 0xFFEE_DDCC, Fmg = 1 };
        byte[] pingBytes = ping.Encode();
        var clusterBody = Body47();
        var clusterReader = new WireReader(clusterBody);
        var cluster = new SetCluster
        {
            SectorId = 2,
            Ship = ServerShipUpdate.DecodeBody(ref clusterReader),
            Cookie = 7,
        };
        byte[] clusterBytes = cluster.Encode();
        var updateBody = Body39();
        var updateReader = new WireReader(updateBody);
        var update = new ShipUpdate
        {
            Time = 0x0020_0000,
            Cookie = 7,
            Payload = ClientShipUpdate.DecodeBody(ref updateReader),
        };
        byte[] updateBytes = update.Encode();
        var chat = new ChatMessage
        {
            Message = "hello there  ",
            Cd = new ChatData { SidSender = 42, ChatTarget = -1, OidRecipient = -1, VoiceOver = -1, CommandID = -1 },
            OidTarget = -1,
            OtTarget = 0,
        };
        byte[] chatBytes = chat.Encode();
        var info = new PlayerInfo
        {
            CharacterName = "Scout",
            Money = 250,
            ISide = 1,
            ShipId = 42,
            PersistScores = new[] { new PlayerInfo.PersistPlayerScore(12.5f, 3.25f, 5, -1) },
        };
        byte[] infoBytes = info.Encode();

        Program.Measure("PING", iterations, () => ping.Encode(), () => Ping.Decode(pingBytes), rows);
        Program.Measure("SHIP_UPDATE", iterations, () => update.Encode(), () => ShipUpdate.Decode(updateBytes), rows);
        Program.Measure("SET_CLUSTER", iterations, () => cluster.Encode(), () => SetCluster.Decode(clusterBytes), rows);
        Program.Measure("CHATMESSAGE", iterations, () => chat.Encode(), () => ChatMessage.Decode(chatBytes), rows);
        Program.Measure("PLAYERINFO", iterations, () => info.Encode(), () => PlayerInfo.Decode(infoBytes), rows);
    }

    private static int FixedSizeOf(ushort id) => id switch
    {
        1 => LogonRequest.FixedSize,
        2 => LogonAck.FixedSize,
        3 => Logoff.FixedSize,
        4 => 9,    // C# `FixedSize` (11) names the nParts=0 total; the fixed region ends at 9
        5 => 9,
        6 => ObjectSpotted.FixedSize,
        7 => SetCluster.FixedSize,
        8 => DevCompleted.FixedSize,
        9 => SetBriefingText.FixedSize,
        10 => PlayerInfo.MessageSize,
        11 => StaticMapInfo.FixedSize,
        12 => ProjectileInstance.FixedSize,
        13 => RankInfo.FixedSize,
        14 => SetStartTime.FixedSize,
        15 => SetTeamInfo.FixedSize,
        16 => PlayerRescued.FixedSize,
        17 => Ballot.FixedSize,
        18 => CancelBallot.FixedSize,
        19 => Vote.FixedSize,
        20 => ShipDelete.FixedSize,
        21 => RandomizeTeams.FixedSize,
        23 => ChatMessage.FixedSize,
        24 => ShipUpdate.FixedSize,
        28 => TreasureSpawn.FixedSize,
        30 => DestroyTreasure.FixedSize,
        31 => NewShipInstance.FixedSize,
        33 => DropPart.FixedSize,
        34 => SwapPart.FixedSize,
        35 => Ping.FixedSize,
        _ => throw new ArgumentException($"no fixed size for {id}"),
    };

    public static Dictionary<string, object?> Build()
    {
        var rows = new List<object?>();
        var messages = new List<object?>();
        var seen = new HashSet<ushort>();
        var ordinals = new Dictionary<ushort, int>();

        foreach (var sample in Samples())
        {
            string tag = $"{sample.Id:D2}-{sample.Name.ToLowerInvariant().Replace('_', '-')}";
            if (seen.Add(sample.Id))
            {
                messages.Add(new Dictionary<string, object?>
                {
                    ["id"] = sample.Id,
                    ["message"] = sample.Name,
                    ["fixedSize"] = FixedSizeOf(sample.Id),
                    ["hex"] = Hex(sample.Bytes),
                    ["sha256"] = Hash(sample.Bytes),
                });
            }
            int ordinal = ordinals.TryGetValue(sample.Id, out int existing) ? existing : 0;
            ordinals[sample.Id] = ordinal + 1;
            string variant = ordinal == 0 ? string.Empty : $"-alt{ordinal}";
            tag += variant;
            rows.Add(Row($"{tag}-typical", sample.Id, sample.Name, sample.Bytes));
            rows.Add(Row($"{tag}-truncated", sample.Id, sample.Name, sample.Bytes[..^1]));
            rows.Add(Row($"{tag}-wrong-fmid", sample.Id, sample.Name,
                Patch(sample.Bytes, 2, (ushort)(sample.Id == 35 ? 34 : 35))));
            rows.Add(Row($"{tag}-wrong-cbmsg", sample.Id, sample.Name, Patch(sample.Bytes, 0, 0)));
            if (sample.HasVar)
                rows.Add(Row($"{tag}-bad-var", sample.Id, sample.Name,
                    Patch(sample.Bytes, 4, 0xFF00)));
        }

        // Per-family optional-absent and maximum-payload rows.
        var absentLogon = new LogonRequest { FedsrvVer = LogonRequest.MsgVer };
        rows.Add(Row("01-logonreq-absent", 1, "LOGONREQ", absentLogon.Encode()));
        var maxLogon = new LogonRequest
        {
            CharacterName = new string('a', 64_000),
            FedsrvVer = LogonRequest.MsgVer,
        };
        rows.Add(Row("01-logonreq-max", 1, "LOGONREQ", maxLogon.Encode(), slim: true));
        rows.Add(Row("02-logonack-absent", 2, "LOGONACK",
            new LogonAck { CharNameOrFailureReason = null, TimeServer = 1, Cookie = 2 }.Encode()));
        rows.Add(Row("02-logonack-max", 2, "LOGONACK",
            new LogonAck
            {
                CharNameOrFailureReason = new string('b', 65_514),
                TimeServer = 1,
                Cookie = 2,
            }.Encode(), slim: true));
        rows.Add(Row("04-buy-loadout-max", 4, "BUY_LOADOUT",
            new BuyLoadoutRequest { HullId = 3, FLaunch = true, Parts = ManyParts() }.Encode(), slim: true));
        rows.Add(Row("05-buy-loadout-ack-max", 5, "BUY_LOADOUT_ACK",
            new BuyLoadoutAck { HullId = 3, FBoughtEverything = true, Parts = ManyParts() }.Encode(), slim: true));
        rows.Add(Row("10-playerinfo-max", 10, "PLAYERINFO",
            new PlayerInfo
            {
                CharacterName = "Scout",
                ISide = 1,
                ShipId = 42,
                PersistScores = Enumerable.Range(0, 20)
                    .Select(i => new PlayerInfo.PersistPlayerScore(i, i + 0.5f, (short)i, (short)i))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("11-static-map-info-max", 11, "STATIC_MAP_INFO",
            new StaticMapInfo { Maps = ManyMaps() }.Encode(), slim: true));
        rows.Add(Row("13-rank-info-max", 13, "RANK_INFO",
            new RankInfo { Ranks = ManyRanks() }.Encode(), slim: true));
        rows.Add(Row("17-ballot-max", 17, "BALLOT",
            new Ballot { BallotText = new string('c', 65_510), BallotId = 1 }.Encode(), slim: true));
        rows.Add(Row("23-chatmessage-max", 23, "CHATMESSAGE",
            new ChatMessage { Message = new string('d', 65_506), Cd = new ChatData { SidSender = 42 } }
                .Encode(), slim: true));
        rows.Add(Row("23-chatmessage-absent", 23, "CHATMESSAGE",
            new ChatMessage { MessageIsAbsent = true, Cd = new ChatData { SidSender = 42 } }.Encode()));

        // A changed padding byte and a changed var offset are the family-wide
        // negative controls; the Rust side names the field from its declaration.
        var cluster = Samples().Single(s => s.Id == 7).Bytes;
        rows.Add(Row("07-set-cluster-flipped-pad", 7, "SET_CLUSTER", Patch(cluster, 17, 0x7FFF)));
        var briefing = new SetBriefingText { Text = "briefing" }.Encode();
        rows.Add(Row("09-briefing-bad-offset", 9, "SET_BRIEFING_TEXT", Patch(briefing, 4, 0x8000)));

        var shapeOnly = new object?[]
        {
            new Dictionary<string, object?>
            {
                ["id"] = 27,
                ["message"] = "POSTER",
                ["direction"] = "S",
                ["inactive"] = true,
                ["codec"] = null,
                ["fixedSize"] = 36,
                ["native"] = "src/Inc/Messages.h:244-250",
                ["note"] = "historical declaration only: no C# codec, framing shape held by the Rust declaration",
            },
        };

        var catalog = new object?[]
        {
            Entry(1, "LOGONREQ", "C"), Entry(2, "LOGONACK", "S"), Entry(3, "LOGOFF", "CS"),
            Entry(4, "BUY_LOADOUT", "C"), Entry(5, "BUY_LOADOUT_ACK", "S"), Entry(6, "OBJECT_SPOTTED", "S"),
            Entry(7, "SET_CLUSTER", "S"), Entry(8, "DEV_COMPLETED", "S"), Entry(9, "SET_BRIEFING_TEXT", "S"),
            Entry(10, "PLAYERINFO", "S"), Entry(11, "STATIC_MAP_INFO", "S"), Entry(12, "PROJECTILE_INSTANCE", "CS"),
            Entry(13, "RANK_INFO", "S"), Entry(14, "SET_START_TIME", "S"), Entry(15, "SET_TEAM_INFO", "CS"),
            Entry(16, "PLAYER_RESCUED", "S"), Entry(17, "BALLOT", "S"), Entry(18, "CANCEL_BALLOT", "S"),
            Entry(19, "VOTE", "C"), Entry(20, "SHIP_DELETE", "S"), Entry(21, "RANDOMIZE_TEAMS", "C"),
            Entry(23, "CHATMESSAGE", "CS"), Entry(24, "SHIP_UPDATE", "C"), Entry(27, "POSTER", "S"),
            Entry(28, "TREASURE", "S"), Entry(30, "DESTROY_TREASURE", "S"), Entry(31, "NEW_SHIP_INSTANCE", "CS"),
            Entry(33, "DROP_PART", "CS"), Entry(34, "SWAP_PART", "CS"), Entry(35, "PING", "CS"),
        };

        return new Dictionary<string, object?>
        {
            ["schema"] = "rs-ids1-35-sheet/1",
            ["messages"] = messages,
            ["shape"] = shapeOnly,
            ["catalog"] = catalog,
            ["decode"] = rows,
        };
    }

    private static Dictionary<string, object?> Entry(ushort id, string name, string direction) => new()
    {
        ["id"] = id,
        ["message"] = name,
        ["direction"] = direction,
        ["inactive"] = id is 18 or 27 or 31,
    };

    private static ExpandedPartData[] ManyParts() =>
        Enumerable.Range(0, 20)
            .Select(i => new ExpandedPartData((short)(100 + i), 1, (byte)i, ExpandedPartData.FullyMounted))
            .ToArray();

    private static StaticMapRecord[] ManyMaps() =>
        Enumerable.Range(0, 1489)
            .Select(i => new StaticMapRecord($"m{i}.igc", $"Map {i}", i % 4))
            .ToArray();

    private static RankInfoEntry[] ManyRanks() =>
        Enumerable.Range(0, 1819)
            .Select(i => new RankInfoEntry(0, -1, (short)(i % 100), $"Rank {i}"))
            .ToArray();
}
