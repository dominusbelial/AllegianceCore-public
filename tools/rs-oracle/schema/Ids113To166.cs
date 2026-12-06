using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Wire;

namespace RsOracle.Schema;

/// <summary>
/// RS-H14 — the independent per-ID oracle sheet for wire ids 113–166. Every
/// literal byte, decode value and refusal comes from the shipped C# codecs
/// (<c>Encode</c>/<c>Decode</c>), never from the Rust side. Rows:
/// <c>typical</c> (a real value), <c>absent</c>/<c>empty</c> (all optional
/// parts omitted), <c>max</c> (maximum string/array), <c>truncated</c>,
/// <c>bad-var</c> (a shifted or over-long var offset/length), <c>bad-stride</c>
/// (a var length that is not a whole record count), <c>wrong-fmid</c> and
/// <c>wrong-cbmsg</c>. MUTE (117), SET_TEAM_INVESTOR (122) and THREAT (131)
/// have no C# codec — dead in native — and are shape-only rows, exactly like
/// RS-H12's URLROOT (36). The MISSIONPARAMS (113) rows also prove the
/// embedded-block codec: the 252-byte block MISSIONDEF carries at its offset 4
/// decodes through <c>MissionParamsMsg.DecodeParams</c> and re-encodes
/// byte-identically (the Rust side replays the RS-H12 MISSIONDEF sample
/// against the same declaration).
/// </summary>
internal static class Ids113To166
{
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string? Text(string? s) => s is null ? null : Hex(Encoding.Latin1.GetBytes(s));

    /// <summary>One building block of the sheet: a typed C#-encoded message.</summary>
    private sealed record Sample(ushort Id, string Name, byte[] Bytes, bool HasVar, bool HasOptional,
        string? Absent = null, string? Max = null);

    private static Dictionary<string, object?> Values(ushort id, byte[] bytes) => id switch
    {
        113 => MissionParamsValues(MissionParamsMsg.Decode(bytes)),
        114 => new() { ["d_money"] = Payday.Decode(bytes).DMoney },
        115 => new()
        {
            ["money"] = SetMoney.Decode(bytes).Money,
            ["ship_id"] = SetMoney.Decode(bytes).ShipId,
        },
        116 => new()
        {
            ["sid_donate_by"] = AutoDonateUpdate.Decode(bytes).SidDonateBy,
            ["sid_donate_to"] = AutoDonateUpdate.Decode(bytes).SidDonateTo,
            ["amount"] = AutoDonateUpdate.Decode(bytes).Amount,
        },
        121 => new()
        {
            ["side_id"] = SetTeamLeader.Decode(bytes).SideId,
            ["ship_id"] = SetTeamLeader.Decode(bytes).ShipId,
        },
        123 => new()
        {
            ["side_id"] = SetMissionOwner.Decode(bytes).SideId,
            ["ship_id"] = SetMissionOwner.Decode(bytes).ShipId,
        },
        124 => QuitValues(QuitMission.Decode(bytes), bytes),
        125 => new()
        {
            ["side_id"] = JoinSide.Decode(bytes).SideId,
            ["ship_id"] = JoinSide.Decode(bytes).ShipId,
        },
        126 => QuitValues(QuitSide.Decode(bytes), bytes),
        128 => new(),
        129 => ReloadValues(Reload.Decode(bytes)),
        155 => GameStateValues(GameState.Decode(bytes)),
        156 => new()
        {
            ["sideid_flag"] = GainFlag.Decode(bytes).SideidFlag,
            ["shipid_recipient"] = GainFlag.Decode(bytes).ShipidRecipient,
            ["b_is_treasure_docked"] = GainFlag.Decode(bytes).BIsTreasureDocked,
            ["parttypeid_docked"] = GainFlag.Decode(bytes).ParttypeidDocked,
        },
        157 => new(),
        162 => new()
        {
            ["treasure_code"] = AcquireTreasure.Decode(bytes).TreasureCode,
            ["treasure_id"] = AcquireTreasure.Decode(bytes).TreasureId,
            ["amount"] = AcquireTreasure.Decode(bytes).Amount,
        },
        163 => new() { ["mount_id"] = TreasureAck.Decode(bytes).MountId },
        164 => new()
        {
            ["ship_id"] = AddPart.Decode(bytes).ShipID,
            ["part_id"] = AddPart.Decode(bytes).NewPartData.PartId,
            ["amount"] = AddPart.Decode(bytes).NewPartData.Amount,
            ["mount_id"] = AddPart.Decode(bytes).NewPartData.MountId,
        },
        166 => new() { ["ship_id"] = EnterLifepod.Decode(bytes).ShipId },
        _ => throw new ArgumentException($"no ids113_166 decoder for {id}"),
    };

    private static byte[] Reencode(ushort id, byte[] bytes) => id switch
    {
        113 => MissionParamsMsg.Decode(bytes).Encode(),
        114 => Payday.Decode(bytes).Encode(),
        115 => SetMoney.Decode(bytes).Encode(),
        116 => AutoDonateUpdate.Decode(bytes).Encode(),
        121 => SetTeamLeader.Decode(bytes).Encode(),
        123 => SetMissionOwner.Decode(bytes).Encode(),
        124 => QuitMission.Decode(bytes).Encode(),
        125 => JoinSide.Decode(bytes).Encode(),
        126 => QuitSide.Decode(bytes).Encode(),
        128 => EnterGame.Decode(bytes).Encode(),
        129 => Reload.Decode(bytes).Encode(),
        155 => GameState.Decode(bytes).Encode(),
        156 => GainFlag.Decode(bytes).Encode(),
        157 => StartGame.Decode(bytes).Encode(),
        162 => AcquireTreasure.Decode(bytes).Encode(),
        163 => TreasureAck.Decode(bytes).Encode(),
        164 => AddPart.Decode(bytes).Encode(),
        166 => EnterLifepod.Decode(bytes).Encode(),
        _ => throw new ArgumentException($"no ids113_166 re-encoder for {id}"),
    };

    // ── decode-value builders (what the shipped C# decoder hands back) ─────

    private static Dictionary<string, object?> MissionParamsValues(MissionParamsMsg p) => new()
    {
        ["str_game_name_hex"] = Text(p.StrGameName),
        ["sz_igc_static_file_hex"] = Text(p.SzIgcStaticFile),
        ["sz_custom_map_file_hex"] = Text(p.SzCustomMapFile),
        ["str_game_password_hex"] = Text(p.StrGamePassword),
        ["bits"] = p.Bits.Select(b => (object?)b).ToArray(),
        ["kb_level"] = p.KbLevel,
        ["f_goal_team_money_bits"] = (ulong)BitConverter.SingleToUInt32Bits(p.FGoalTeamMoney),
        ["ver_igc_core"] = p.VerIgcCore,
        ["n_player_sector_treasure_rate_bits"] = (ulong)BitConverter.SingleToUInt32Bits(p.NPlayerSectorTreasureRate),
        ["n_neutral_sector_treasure_rate_bits"] = (ulong)BitConverter.SingleToUInt32Bits(p.NNeutralSectorTreasureRate),
        ["dt_game_length_bits"] = (ulong)BitConverter.SingleToUInt32Bits(p.DtGameLength),
        ["f_he3_density_bits"] = (ulong)BitConverter.SingleToUInt32Bits(p.FHe3Density),
        ["m_kill_penalty"] = p.MKillPenalty,
        ["m_kill_reward"] = p.MKillReward,
        ["m_eject_penalty"] = p.MEjectPenalty,
        ["m_eject_reward"] = p.MEjectReward,
        ["time_start"] = p.TimeStart,
        ["f_start_countdown_bits"] = (ulong)BitConverter.SingleToUInt32Bits(p.FStartCountdown),
        ["f_restart_countdown_bits"] = (ulong)BitConverter.SingleToUInt32Bits(p.FRestartCountdown),
        ["rg_civ_id"] = p.RgCivId.ToArray(),
        ["conquest_percentage"] = p.IGoalConquestPercentage,
        ["territory_percentage"] = p.IGoalTerritoryPercentage,
        ["artifacts_percentage"] = p.IGoalArtifactsPercentage,
        ["goal_flags_count"] = p.NGoalFlagsCount,
        ["goal_artifacts_count"] = p.NGoalArtifactsCount,
        ["goal_team_kills"] = p.NGoalTeamKills,
        ["tsi_player_start"] = p.TsiPlayerStart,
        ["tsi_neutral_start"] = p.TsiNeutralStart,
        ["tsi_player_regenerate"] = p.TsiPlayerRegenerate,
        ["tsi_neutral_regenerate"] = p.TsiNeutralRegenerate,
        ["f_starting_money_bits"] = (ulong)BitConverter.SingleToUInt32Bits(p.FStartingMoney),
        ["i_lives"] = p.ILives,
        ["mm_map_type"] = p.MmMapType,
        ["i_map_size"] = p.IMapSize,
        ["i_random_encounters"] = p.IRandomEncounters,
        ["b_neutral_sectors"] = p.BNeutralSectors,
        ["i_aleph_positioning"] = p.IAlephPositioning,
        ["i_alephs_per_sector"] = p.IAlephsPerSector,
        ["n_teams"] = p.NTems,
        ["i_min_rank"] = p.IMinRank,
        ["i_max_rank"] = p.IMaxRank,
        ["n_invitation_list_id"] = p.NInvitationListId,
        ["i_max_imbalance"] = p.IMaxImbalance,
        ["n_player_sector_asteroids"] = p.NPlayerSectorAsteroids,
        ["n_neutral_sector_asteroids"] = p.NNeutralSectorAsteroids,
        ["n_player_sector_treasures"] = p.NPlayerSectorTreasures,
        ["n_neutral_sector_treasures"] = p.NNeutralSectorTreasures,
        ["n_player_sector_mineable_asteroids"] = p.NPlayerSectorMineableAsteroids,
        ["n_neutral_sector_mineable_asteroids"] = p.NNeutralSectorMineableAsteroids,
        ["n_player_sector_special_asteroids"] = p.NPlayerSectorSpecialAsteroids,
        ["n_neutral_sector_special_asteroids"] = p.NNeutralSectorSpecialAsteroids,
        ["n_min_players_per_team"] = p.NMinPlayersPerTeam,
        ["n_max_players_per_team"] = p.NMaxPlayersPerTeam,
        ["n_initial_miners_per_team"] = p.NInitialMinersPerTeam,
        ["n_max_drones_per_team"] = p.NMaxDronesPerTeam,
        ["n_total_max_players_per_game"] = p.NTotalMaxPlayersPerGame,
    };

    private static Dictionary<string, object?> QuitValues(string message, short shipId, int reason, bool absent) => new()
    {
        ["message_hex"] = Text(message),
        ["ship_id"] = shipId,
        ["reason"] = reason,
        ["message_absent"] = absent,
    };

    private static Dictionary<string, object?> QuitValues(QuitMission m, byte[] bytes) =>
        QuitValues(m.Message, m.ShipId, (int)m.Reason, VarItem.Read(bytes.AsSpan(4)).Cb == 0);

    private static Dictionary<string, object?> QuitValues(QuitSide m, byte[] bytes) =>
        QuitValues(m.Message, m.ShipId, (int)m.Reason, VarItem.Read(bytes.AsSpan(4)).Cb == 0);

    private static Dictionary<string, object?> ReloadValues(Reload m) => new()
    {
        ["ship_id"] = m.ShipID,
        ["entries"] = m.Entries.Select(e => (object?)new object?[]
        {
            e.AmountTransfered,
            (sbyte)e.Mount,
        }).ToArray(),
    };

    private static Dictionary<string, object?> GameStateValues(GameState m) => new()
    {
        ["conquest"] = m.Conquest.Select(b => (int)b).ToArray(),
        ["territory"] = m.Territory.Select(b => (int)b).ToArray(),
        ["n_flags"] = m.NFlags.Select(b => (int)b).ToArray(),
        ["n_artifacts"] = m.NArtifacts.Select(b => (int)b).ToArray(),
    };

    // ── samples ───────────────────────────────────────────────────────────

    private static MissionParamsMsg TypicalMissionParams()
    {
        var p = new MissionParamsMsg
        {
            StrGameName = "RS-H14 wire test mission",
            SzIgcStaticFile = "PCore001",
            StrGamePassword = "hunter2",
            KbLevel = 300,
            FGoalTeamMoney = 2.5f,
            VerIgcCore = 990051329,
            NPlayerSectorTreasureRate = 1f / 240f,
            NNeutralSectorTreasureRate = 1f / 240f,
            DtGameLength = 1800f,
            FHe3Density = 1.5f,
            MKillPenalty = 50,
            MKillReward = 100,
            MEjectPenalty = 25,
            MEjectReward = 50,
            TimeStart = 0x0010_0000,
            FStartCountdown = 10f,
            FRestartCountdown = 30f,
            RgCivId = new short[] { 1, 3, 2, 4, 5, 18 },
            IGoalConquestPercentage = 0,
            IGoalTerritoryPercentage = 100,
            IGoalArtifactsPercentage = 100,
            NGoalFlagsCount = 0,
            NGoalArtifactsCount = 0,
            NGoalTeamKills = 0,
            FStartingMoney = 2f,
            ILives = 5,
            MmMapType = 1,
            IMapSize = 2,
            IRandomEncounters = 0,
            BNeutralSectors = 1,
            IAlephPositioning = 0,
            IAlephsPerSector = 2,
            NTems = 6,
            IMinRank = -1,
            IMaxRank = 1000,
            NInvitationListId = 0,
            IMaxImbalance = 2,
            NPlayerSectorAsteroids = 20,
            NNeutralSectorAsteroids = 20,
            NPlayerSectorTreasures = 5,
            NNeutralSectorTreasures = 5,
            NPlayerSectorMineableAsteroids = 2,
            NNeutralSectorMineableAsteroids = 4,
            NPlayerSectorSpecialAsteroids = 1,
            NNeutralSectorSpecialAsteroids = 1,
            NMinPlayersPerTeam = 1,
            NMaxPlayersPerTeam = 8,
            NInitialMinersPerTeam = 1,
            NMaxDronesPerTeam = 4,
            NTotalMaxPlayersPerGame = 48,
        };
        p[MissionParamsMsg.BitAllowAlliedViz] = true;
        p[MissionParamsMsg.BitAllowFriendlyFire] = true;
        p[MissionParamsMsg.BitAutoStart] = true;
        return p;
    }

    private static MissionParamsMsg MaxStringsMissionParams() => new()
    {
        // The maximum strings the WriteFixedString rewrite accepts: each at
        // capacity - 1 (the NUL is always room for one terminator).
        StrGameName = new string('G', 64),
        SzIgcStaticFile = new string('S', 12),
        SzCustomMapFile = new string('M', 12),
        StrGamePassword = new string('P', 16),
        NTems = 2,
        NTotalMaxPlayersPerGame = 12,
    };

    private static List<Sample> Samples()
    {
        var samples = new List<Sample>();

        samples.Add(new(113, "MISSIONPARAMS", TypicalMissionParams().Encode(), false, false,
            Max: "64/12/12/16-char strings (capacity - 1 each)"));
        samples.Add(new(114, "PAYDAY", new Payday { DMoney = 100 }.Encode(), false, false));
        samples.Add(new(115, "SET_MONEY", new SetMoney { Money = 250, ShipId = 42 }.Encode(), false, false));
        samples.Add(new(116, "AUTODONATE",
            new AutoDonateUpdate { SidDonateBy = 42, SidDonateTo = -1, Amount = 0 }.Encode(), false, false));
        samples.Add(new(121, "SET_TEAM_LEADER",
            new SetTeamLeader { SideId = 1, ShipId = 42 }.Encode(), false, false));
        samples.Add(new(123, "SET_MISSION_OWNER",
            new SetMissionOwner { SideId = 1, ShipId = 42 }.Encode(), false, false));
        samples.Add(new(124, "QUIT_MISSION",
            new QuitMission
            {
                Message = "quit by owner",
                ShipId = 42,
                Reason = QuitSideReason.OwnerBooted,
            }.Encode(), true, true,
            Absent: "hand-crafted cb = 0 (absent item)", Max: "65518-char message (cbmsg 65535)"));
        samples.Add(new(125, "JOIN_SIDE", new JoinSide { SideId = 1, ShipId = 42 }.Encode(), false, false));
        samples.Add(new(126, "QUIT_SIDE",
            new QuitSide
            {
                Message = "",
                ShipId = 43,
                Reason = QuitSideReason.SwitchingSides,
            }.Encode(), true, true,
            Absent: "hand-crafted cb = 0 (absent item)"));
        samples.Add(new(128, "ENTER_GAME", new EnterGame().Encode(), false, false));
        samples.Add(new(129, "RELOAD",
            new Reload
            {
                ShipID = 42,
                Entries = new[]
                {
                    new ReloadData(100, -1),
                    new ReloadData(-1, -2),
                    new ReloadData(50, -3),
                    new ReloadData(0, -4),
                    new ReloadData(25, -5),
                },
            }.Encode(), true, true,
            Absent: "empty list (cb = 0)", Max: "16381 reload records (cbmsg 65534)"));
        samples.Add(new(155, "GAME_STATE",
            new GameState
            {
                Conquest = new byte[] { 100, 50, 0, 0, 0, 0 },
                Territory = new byte[] { 3, 1, 0, 0, 0, 0 },
                NFlags = new byte[] { 1, 0, 0, 0, 0, 0 },
                NArtifacts = new byte[] { 2, 0, 0, 0, 0, 0 },
            }.Encode(), false, false));
        samples.Add(new(156, "GAIN_FLAG",
            new GainFlag
            {
                SideidFlag = 1,
                ShipidRecipient = 42,
                BIsTreasureDocked = true,
                ParttypeidDocked = 7,
            }.Encode(), false, false));
        samples.Add(new(157, "START_GAME", new StartGame().Encode(), false, false));
        samples.Add(new(162, "ACQUIRE_TREASURE",
            new AcquireTreasure { TreasureCode = 3, TreasureId = 99, Amount = 250 }.Encode(), false, false));
        samples.Add(new(163, "TREASURE_ACK",
            new TreasureAck { MountId = 3 }.Encode(), false, false));
        samples.Add(new(164, "ADD_PART",
            new AddPart { ShipID = 42, NewPartData = new PartData(5, 10, 0xFF) }.Encode(), false, false));
        samples.Add(new(166, "ENTER_LIFEPOD",
            new EnterLifepod { ShipId = 42 }.Encode(), false, false));
        return samples;
    }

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

    /// <summary>The five most frequent ids 113–166 in the RS-H14 rotation
    /// recording (SET_MONEY 6, SET_TEAM_LEADER 4, PAYDAY 2, SET_MISSION_OWNER
    /// 2, JOIN_SIDE 2 — the join-sync/economy family; ENTER_GAME 1 and
    /// GAME_STATE 1 are below the cut; see the RS-H14 report §3 for the
    /// counts), measured the same way as the RS-H10/RS-H12 rows.</summary>
    public static void Bench(int iterations, List<object?> rows)
    {
        byte[] paydayBytes = new Payday { DMoney = 100 }.Encode();
        byte[] setMoneyBytes = new SetMoney { Money = 250, ShipId = 42 }.Encode();
        byte[] joinSideBytes = new JoinSide { SideId = 1, ShipId = 42 }.Encode();
        byte[] teamLeaderBytes = new SetTeamLeader { SideId = 1, ShipId = 42 }.Encode();
        byte[] missionOwnerBytes = new SetMissionOwner { SideId = 1, ShipId = 42 }.Encode();

        Program.Measure("PAYDAY", iterations, () => new Payday { DMoney = 100 }.Encode(),
            () => Payday.Decode(paydayBytes), rows);
        Program.Measure("SET_MONEY", iterations, () => new SetMoney { Money = 250, ShipId = 42 }.Encode(),
            () => SetMoney.Decode(setMoneyBytes), rows);
        Program.Measure("JOIN_SIDE", iterations, () => new JoinSide { SideId = 1, ShipId = 42 }.Encode(),
            () => JoinSide.Decode(joinSideBytes), rows);
        Program.Measure("SET_TEAM_LEADER", iterations, () => new SetTeamLeader { SideId = 1, ShipId = 42 }.Encode(),
            () => SetTeamLeader.Decode(teamLeaderBytes), rows);
        Program.Measure("SET_MISSION_OWNER", iterations, () => new SetMissionOwner { SideId = 1, ShipId = 42 }.Encode(),
            () => SetMissionOwner.Decode(missionOwnerBytes), rows);
    }

    private static int FixedSizeOf(ushort id) => id switch
    {
        113 => MissionParamsMsg.FixedSize,
        114 => Payday.FixedSize,
        115 => SetMoney.FixedSize,
        116 => AutoDonateUpdate.FixedSize,
        121 => SetTeamLeader.FixedSize,
        123 => SetMissionOwner.FixedSize,
        124 => QuitMission.FixedSize,
        125 => JoinSide.FixedSize,
        126 => QuitSide.FixedSize,
        128 => EnterGame.FixedSize,
        129 => Reload.FixedSize,
        155 => GameState.FixedSize,
        156 => GainFlag.FixedSize,
        157 => StartGame.FixedSize,
        162 => AcquireTreasure.FixedSize,
        163 => TreasureAck.FixedSize,
        164 => AddPart.FixedSize,
        166 => EnterLifepod.FixedSize,
        _ => throw new ArgumentException($"no fixed size for {id}"),
    };

    public static Dictionary<string, object?> Build()
    {
        var rows = new List<object?>();
        var messages = new List<object?>();
        var seen = new HashSet<ushort>();

        foreach (var sample in Samples())
        {
            string tag = $"{sample.Id:D3}-{sample.Name.ToLowerInvariant().Replace('_', '-')}";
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
            rows.Add(Row($"{tag}-typical", sample.Id, sample.Name, sample.Bytes));
            rows.Add(Row($"{tag}-truncated", sample.Id, sample.Name, sample.Bytes[..^1]));
            rows.Add(Row($"{tag}-wrong-fmid", sample.Id, sample.Name, Patch(sample.Bytes, 2, 35)));
            rows.Add(Row($"{tag}-wrong-cbmsg", sample.Id, sample.Name, Patch(sample.Bytes, 0, 0)));
            if (sample.HasVar)
                rows.Add(Row($"{tag}-bad-var", sample.Id, sample.Name, Patch(sample.Bytes, 4, 0xFF00)));
        }

        // Per-family optional-absent / empty and maximum-payload rows.
        // MISSIONPARAMS: the maximum strings the WriteFixedString rewrite
        // accepts, and the flipped-bitfield control (params bit 6 =
        // bAllowAlliedViz, a modelled bit that survives the round trip).
        rows.Add(Row("113-missionparams-max-strings", 113, "MISSIONPARAMS",
            MaxStringsMissionParams().Encode()));
        var missionParams = Samples().Single(s => s.Id == 113).Bytes;
        var flippedBitfield = (byte[])missionParams.Clone();
        flippedBitfield[112] ^= 0x40;   // params bit 6 = bAllowAlliedViz (set in the typical row; the toggle clears it)
        rows.Add(Row("113-missionparams-flipped-bitfield", 113, "MISSIONPARAMS", flippedBitfield));
        // QUIT_MISSION / QUIT_SIDE: the absent-item re-encode behaviour
        // (cb = 0 re-encodes as cb = 1, the ZtsBlob.BlobSize rule) and the
        // maximum message the ushort cbmsg carries.
        var quitMission = Samples().Single(s => s.Id == 124).Bytes;
        rows.Add(Row("124-quit-mission-absent", 124, "QUIT_MISSION", Patch(quitMission, 6, 0)));
        rows.Add(Row("124-quit-mission-max", 124, "QUIT_MISSION",
            new QuitMission
            {
                Message = new string('x', 65_518),   // 16 + 65518 + 1 = 65535
                ShipId = 42,
                Reason = QuitSideReason.Quit,
            }.Encode(), slim: true));
        var quitSide = Samples().Single(s => s.Id == 126).Bytes;
        rows.Add(Row("126-quit-side-absent", 126, "QUIT_SIDE", Patch(quitSide, 6, 0)));
        // RELOAD: the empty list (cb = 0), the codec maximum (16381 records,
        // the largest whole-entry count under the ushort cbmsg), a bad stride
        // and the handler-gate boundary (five entries is the typical row; the
        // codec accepts any whole count).
        rows.Add(Row("129-reload-empty", 129, "RELOAD", new Reload().Encode()));
        rows.Add(Row("129-reload-max", 129, "RELOAD",
            new Reload
            {
                ShipID = 42,
                Entries = Enumerable.Range(0, 16_381)
                    .Select(i => new ReloadData((short)(i % 200), unchecked((sbyte)-(1 + i % 5))))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("129-reload-bad-stride", 129, "RELOAD",
            Patch(Samples().Single(s => s.Id == 129).Bytes, 6, 7)));

        var shapeOnly = new object?[]
        {
            new Dictionary<string, object?>
            {
                ["id"] = 117,
                ["message"] = "MUTE",
                ["direction"] = "neither",
                ["inactive"] = true,
                ["codec"] = null,
                ["fixedSize"] = 8,
                ["native"] = "src/Inc/Messages.h:762-765",
                ["note"] = "historical declaration only: dead in native (zero senders/receivers outside the declaration), no C# codec; the shape is the P129-verified Messages.h:762-765 declaration (shipID, bMute), held by the Rust declaration",
            },
            new Dictionary<string, object?>
            {
                ["id"] = 122,
                ["message"] = "SET_TEAM_INVESTOR",
                ["direction"] = "neither",
                ["inactive"] = true,
                ["codec"] = null,
                ["fixedSize"] = 4,
                ["native"] = "src/Inc/Messages.h:774",
                ["note"] = "historical declaration only: declaration-only in native, no C# codec; the native tree is not vendored in this repository, so the field layout is not recoverable from the in-repo sources — the Rust declaration carries the minimal header framing shape only",
            },
            new Dictionary<string, object?>
            {
                ["id"] = 131,
                ["message"] = "THREAT",
                ["direction"] = "neither",
                ["inactive"] = true,
                ["codec"] = null,
                ["fixedSize"] = 4,
                ["native"] = "src/Inc/Messages.h:848",
                ["note"] = "historical declaration only: declaration-only in native, no C# codec; as SET_TEAM_INVESTOR (122) — the minimal header framing shape only",
            },
        };

        var catalog = new object?[]
        {
            Entry(113, "MISSIONPARAMS", "C"), Entry(114, "PAYDAY", "S"), Entry(115, "SET_MONEY", "S"),
            Entry(116, "AUTODONATE", "S"), Entry(117, "MUTE", "neither"),
            Entry(121, "SET_TEAM_LEADER", "CS"), Entry(122, "SET_TEAM_INVESTOR", "neither"),
            Entry(123, "SET_MISSION_OWNER", "CS"), Entry(124, "QUIT_MISSION", "CS"),
            Entry(125, "JOIN_SIDE", "S"), Entry(126, "QUIT_SIDE", "CS"), Entry(128, "ENTER_GAME", "S"),
            Entry(129, "RELOAD", "CS"), Entry(131, "THREAT", "neither"), Entry(155, "GAME_STATE", "S"),
            Entry(156, "GAIN_FLAG", "S"), Entry(157, "START_GAME", "C"),
            Entry(162, "ACQUIRE_TREASURE", "S"), Entry(163, "TREASURE_ACK", "C"),
            Entry(164, "ADD_PART", "S"), Entry(166, "ENTER_LIFEPOD", "S"),
        };

        return new Dictionary<string, object?>
        {
            ["schema"] = "rs-ids113-166-sheet/1",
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
        ["inactive"] = id is 117 or 122 or 131,
    };
}