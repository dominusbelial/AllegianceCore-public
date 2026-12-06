using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace RsOracle.Schema;

/// <summary>
/// RS-H12 — the independent per-ID oracle sheet for wire ids 36–69. Every
/// literal byte, decode value and refusal comes from the shipped C# codecs
/// (<c>Encode</c>/<c>Decode</c>), never from the Rust side. Rows:
/// <c>typical</c> (a real value), <c>absent</c>/<c>empty</c> (all optional
/// parts omitted), <c>max</c> (maximum string/array), <c>truncated</c>,
/// <c>bad-var</c> (a shifted or over-long var offset/length), <c>bad-stride</c>
/// (a var length that is not a whole record count), <c>wrong-fmid</c> and
/// <c>wrong-cbmsg</c>. URLROOT (36) has no C# codec — dead in native — and is
/// a shape-only row, exactly like RS-H10's POSTER (27).
/// </summary>
internal static class Ids36To69
{
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static byte[] Latin1(string s) => Encoding.Latin1.GetBytes(s);

    /// <summary>One building block of the sheet: a typed C#-encoded message.</summary>
    private sealed record Sample(ushort Id, string Name, byte[] Bytes, bool HasVar, bool HasOptional,
        string? Absent = null, string? Max = null);

    private static Dictionary<string, object?> Values(ushort id, byte[] bytes) => id switch
    {
        37 => new() { ["stage"] = MissionStageMessage.Decode(bytes).Stage },
        38 => MissionDefValues(MissionDef.Decode(bytes)),
        39 => new() { ["side_id"] = PositionReq.Decode(bytes).SideId },
        40 => new()
        {
            ["ship_id"] = PositionReqBroadcast.Decode(bytes).ShipId,
            ["side_id"] = PositionReqBroadcast.Decode(bytes).SideId,
        },
        41 => new()
        {
            ["ship_id"] = PositionAck.Decode(bytes).ShipId,
            ["side_id"] = PositionAck.Decode(bytes).SideId,
            ["f_accepted"] = PositionAck.Decode(bytes).FAccepted,
        },
        42 => new()
        {
            ["ship_id"] = DelPositionReq.Decode(bytes).ShipId,
            ["side_id"] = DelPositionReq.Decode(bytes).SideId,
            ["reason"] = (int)DelPositionReq.Decode(bytes).Reason,
        },
        43 => new() { ["f_lock"] = LockLobby.Decode(bytes).FLock },
        44 => new() { ["f_lock"] = LockSides.Decode(bytes).FLock },
        45 => new()
        {
            ["f_ready"] = PlayerReady.Decode(bytes).FReady,
            ["ship_id"] = PlayerReady.Decode(bytes).ShipId,
        },
        46 => new()
        {
            ["side_id"] = TeamReady.Decode(bytes).SideId,
            ["f_ready"] = TeamReady.Decode(bytes).FReady,
        },
        47 => new()
        {
            ["side_id"] = ForceTeamReady.Decode(bytes).SideId,
            ["f_force_ready"] = ForceTeamReady.Decode(bytes).FForceReady,
        },
        48 => new() { ["station_id"] = Docked.Decode(bytes).StationId },
        51 => new()
        {
            ["side_id"] = ChangeTeamCiv.Decode(bytes).SideId,
            ["civ_id"] = ChangeTeamCiv.Decode(bytes).CivId,
            ["random"] = ChangeTeamCiv.Decode(bytes).Random,
        },
        52 => new()
        {
            ["side_id"] = AutoAccept.Decode(bytes).SideId,
            ["f_auto_accept"] = AutoAccept.Decode(bytes).FAutoAccept,
        },
        57 => StationsUpdateValues(StationsUpdate.Decode(bytes)),
        58 => new()
        {
            ["station_id"] = StationCapture.Decode(bytes).StationId,
            ["sid_old"] = StationCapture.Decode(bytes).SidOld,
            ["sid_new"] = StationCapture.Decode(bytes).SidNew,
            ["ship_id_credit"] = StationCapture.Decode(bytes).ShipIdCredit,
        },
        59 => new()
        {
            ["station_id"] = StationDestroyed.Decode(bytes).StationId,
            ["launcher"] = StationDestroyed.Decode(bytes).Launcher,
        },
        60 => new()
        {
            ["d_money"] = MoneyChange.Decode(bytes).DMoney,
            ["sid_to"] = MoneyChange.Decode(bytes).SidTo,
            ["sid_from"] = MoneyChange.Decode(bytes).SidFrom,
        },
        61 => new() { ["station_id"] = DockedNotify.Decode(bytes).StationId },
        62 => GameOverValues(GameOver.Decode(bytes), bytes),
        63 => GameOverPlayersValues(GameOverPlayers.Decode(bytes)),
        64 => new()
        {
            ["money_given"] = BucketDonate.Decode(bytes).MoneyGiven,
            ["i_bucket"] = BucketDonate.Decode(bytes).IBucket,
        },
        65 => new()
        {
            ["time_total"] = BucketStatus.Decode(bytes).TimeTotal,
            ["side_id"] = BucketStatus.Decode(bytes).SideId,
            ["money_total"] = BucketStatus.Decode(bytes).MoneyTotal,
            ["i_bucket"] = BucketStatus.Decode(bytes).IBucket,
        },
        67 => new()
        {
            ["money_given"] = PlayerDonate.Decode(bytes).MoneyGiven,
            ["ship_id"] = PlayerDonate.Decode(bytes).ShipID,
        },
        68 => new()
        {
            ["side_id"] = SideInactive.Decode(bytes).SideId,
            ["b_active"] = SideInactive.Decode(bytes).BActive,
            ["b_change_aet"] = SideInactive.Decode(bytes).BChangeAet,
            ["b_aet"] = SideInactive.Decode(bytes).BAet,
        },
        _ => throw new ArgumentException($"no ids36_69 decoder for {id}"),
    };

    private static byte[] Reencode(ushort id, byte[] bytes) => id switch
    {
        37 => MissionStageMessage.Decode(bytes).Encode(),
        38 => MissionDef.Decode(bytes).Encode(),
        39 => PositionReq.Decode(bytes).Encode(),
        40 => PositionReqBroadcast.Decode(bytes).Encode(),
        41 => PositionAck.Decode(bytes).Encode(),
        42 => DelPositionReq.Decode(bytes).Encode(),
        43 => LockLobby.Decode(bytes).Encode(),
        44 => LockSides.Decode(bytes).Encode(),
        45 => PlayerReady.Decode(bytes).Encode(),
        46 => TeamReady.Decode(bytes).Encode(),
        47 => ForceTeamReady.Decode(bytes).Encode(),
        48 => Docked.Decode(bytes).Encode(),
        51 => ChangeTeamCiv.Decode(bytes).Encode(),
        52 => AutoAccept.Decode(bytes).Encode(),
        57 => StationsUpdate.Decode(bytes).Encode(),
        58 => StationCapture.Decode(bytes).Encode(),
        59 => StationDestroyed.Decode(bytes).Encode(),
        60 => MoneyChange.Decode(bytes).Encode(),
        61 => DockedNotify.Decode(bytes).Encode(),
        62 => GameOver.Decode(bytes).Encode(),
        63 => GameOverPlayers.Decode(bytes).Encode(),
        64 => BucketDonate.Decode(bytes).Encode(),
        65 => BucketStatus.Decode(bytes).Encode(),
        67 => PlayerDonate.Decode(bytes).Encode(),
        68 => SideInactive.Decode(bytes).Encode(),
        _ => throw new ArgumentException($"no ids36_69 re-encoder for {id}"),
    };

    // ── decode-value builders (what the shipped C# decoder hands back) ─────

    private static string? Text(string? s) => s is null ? null : Hex(Latin1(s));

    private static Dictionary<string, object?> MissionDefValues(MissionDef m) => new()
    {
        ["sz_igc_static_file_hex"] = Text(m.SzIGCStaticFile),
        ["ver_igc_core"] = m.VerIgcCore,
        ["dw_cookie"] = m.DwCookie,
        ["i_side_mission_owner"] = m.ISideMissionOwner,
        ["stage"] = m.Stage,
        ["allow_friendly_fire"] = m.AllowFriendlyFire,
        ["allow_allied_viz"] = m.AllowAlliedViz,
        ["b_lock_game_open"] = m.BLockGameOpen,
        ["team_money_bits"] = (ulong)BitConverter.SingleToUInt32Bits(m.Goals.TeamMoney),
        ["game_length_bits"] = (ulong)BitConverter.SingleToUInt32Bits(m.GameLengthSeconds),
        ["conquest_percentage"] = m.Goals.ConquestPercentage,
        ["territory_percentage"] = m.Goals.TerritoryPercentage,
        ["goal_flags"] = m.Goals.Flags,
        ["goal_artifacts"] = m.Goals.Artifacts,
        ["team_kills"] = m.Goals.TeamKills,
        ["time_start"] = m.TimeStart,
        ["i_lives"] = m.ILives,
        ["n_teams"] = m.NTems,
        ["rg_civ_id"] = m.RgCivId.ToArray(),
        ["rg_ship_id_leaders"] = m.RgShipIdLeaders.ToArray(),
        ["rgc_players"] = m.RgcPlayers.Select(b => (int)b).ToArray(),
        ["rgf_auto_accept"] = m.RgfAutoAccept.ToArray(),
        ["rgf_ready"] = m.RgfReady.ToArray(),
        ["rgf_force_ready"] = m.RgfForceReady.ToArray(),
        ["rgf_active"] = m.RgfActive.ToArray(),
        ["rgf_allies"] = m.RgfAllies.ToArray(),
        ["i_min_rank"] = m.IMinRank,
        ["i_max_rank"] = m.IMaxRank,
        ["n_min_players_per_team"] = m.NMinPlayersPerTeam,
        ["n_max_players_per_team"] = m.NMaxPlayersPerTeam,
        ["n_total_max_players_per_game"] = m.NTotalMaxPlayersPerGame,
    };

    private static Dictionary<string, object?> StationsUpdateValues(StationsUpdate m) => new()
    {
        ["entries"] = m.Entries.Select(e => (object?)new object?[]
        {
            e.StationId,
            (byte)e.BpHullFraction,
            (byte)e.BpShieldFraction,
        }).ToArray(),
    };

    private static Dictionary<string, object?> GameOverValues(GameOver m, byte[] bytes) => new()
    {
        ["sides"] = m.Sides.Select(s => (object?)new object?[]
        {
            Hex(Latin1(s.SideName)),
            s.CivId,
            (ulong)BitConverter.SingleToUInt32Bits(s.R),
            (ulong)BitConverter.SingleToUInt32Bits(s.G),
            (ulong)BitConverter.SingleToUInt32Bits(s.B),
            (ulong)BitConverter.SingleToUInt32Bits(s.A),
            s.CKills,
            s.CDeaths,
            s.CEjections,
            s.CBaseKills,
            s.CBaseCaptures,
            s.CFlags,
            s.CArtifacts,
        }).ToArray(),
        ["side_winner"] = m.SideWinner,
        ["num_sides"] = m.NumSides,
        ["eject_pods"] = m.EjectPods,
        ["gameover_message_hex"] = Hex(Latin1(m.GameoverMessage)),
        ["message_absent"] = VarItem.Read(bytes.AsSpan(4)).Cb == 0,
    };

    private static Dictionary<string, object?> GameOverPlayersValues(GameOverPlayers m) => new()
    {
        ["entries"] = m.Entries.Select(e => (object?)new object?[]
        {
            Hex(Latin1(e.CharacterName)),
            e.SideId,
            e.Rank,
            (ulong)BitConverter.SingleToUInt32Bits(e.Score),
            e.Kills,
            e.Deaths,
            e.Ejections,
            e.Rescues,
            e.BaseKills,
            e.BaseCaptures,
            e.Artifacts,
            e.Flags,
            e.Assists,
            (ulong)BitConverter.SingleToUInt32Bits(e.TimePlayed),
        }).ToArray(),
    };

    // ── samples ───────────────────────────────────────────────────────────

    private static MissionDef TypicalMissionDef() => new()
    {
        SzIGCStaticFile = "PCore001",
        VerIgcCore = 990051329,
        DwCookie = 0xABCD,
        ISideMissionOwner = 1,
        Stage = 2,
        Goals = new MissionGoals
        {
            TeamMoney = 500f,
            GameLengthSeconds = 1800f,
            ConquestPercentage = 0,
            TerritoryPercentage = 100,
            Flags = 3,
            Artifacts = 2,
            TeamKills = 100,
        },
        TimeStart = 0x0010_0000,
        ILives = MissionDef.UnlimitedLives,
        NTems = 2,
        RgCivId = new short[] { 1, 3, 0, 0, 0, 0 },
        RgShipIdLeaders = new short[] { -1, 42, 0, 0, 0, 0 },
        RgcPlayers = new byte[] { 2, 1, 0, 0, 0, 0 },
        RgfAutoAccept = new[] { true, false, false, false, false, false },
        RgfReady = new[] { true, true, false, false, false, false },
        RgfForceReady = new[] { false, false, false, false, false, false },
        RgfActive = new[] { true, true, false, false, false, false },
        RgfAllies = new sbyte[] { 0, -1, 0, 0, 0, 0 },
        AllowFriendlyFire = true,
        AllowAlliedViz = true,
        IMinRank = -1,
        IMaxRank = 1000,
        NMinPlayersPerTeam = 1,
        NMaxPlayersPerTeam = 8,
        NTotalMaxPlayersPerGame = unchecked((short)0x7FFF),
    };

    /// <summary>The six-side boundary vector: every per-side MISSIONDEF array
    /// filled, no mission owner, defaults for the P853 tail.</summary>
    private static MissionDef SixSideMissionDef() => new()
    {
        SzIGCStaticFile = "PCore002",
        VerIgcCore = 7,
        DwCookie = 0,
        ISideMissionOwner = -1,
        Stage = 0,
        Goals = new MissionGoals(),
        TimeStart = 0,
        ILives = 5,
        NTems = 6,
        RgCivId = new short[] { 1, 3, 2, 4, 5, 18 },
        RgShipIdLeaders = new short[] { 42, 43, 44, 45, 46, 47 },
        RgcPlayers = new byte[] { 1, 1, 1, 1, 1, 1 },
        RgfAutoAccept = new[] { true, true, true, true, true, true },
        RgfReady = new[] { false, false, false, false, false, false },
        RgfForceReady = new[] { true, true, false, false, false, false },
        RgfActive = new[] { true, true, true, true, true, true },
        RgfAllies = new sbyte[] { 1, 1, -1, -1, 2, 2 },
        AllowFriendlyFire = false,
        AllowAlliedViz = false,
        IMinRank = 3,
        IMaxRank = 50,
        NMinPlayersPerTeam = 2,
        NMaxPlayersPerTeam = 4,
        NTotalMaxPlayersPerGame = 12,
    };

    private static SideEndgameInfo BugSide() =>
        new("<bug>", GameOver.NA, 0.5f, 0.5f, 0.5f, 1f, 0, 0, 0, 0, 0, 0, 0);

    private static GameOver TwoSideGameOver()
    {
        var sides = new SideEndgameInfo[GameOver.MaxSides];
        sides[0] = new SideEndgameInfo("Alpha", 1, 0.9f, 0.1f, 0.1f, 1f, 5, 2, 1, 0, 1, 0, 0);
        sides[1] = new SideEndgameInfo("Bravo", 3, 0.1f, 0.4f, 0.9f, 1f, 3, 4, 0, 1, 0, 1, 2);
        for (int i = 2; i < sides.Length; i++) sides[i] = BugSide();
        return new GameOver
        {
            Sides = sides,
            GameoverMessage = "Alpha wins by elimination",
            SideWinner = 0,
            NumSides = 2,
            EjectPods = false,
        };
    }

    private static GameOver SixSideGameOver()
    {
        var sides = new SideEndgameInfo[GameOver.MaxSides];
        string[] names = { "Alpha", "Bravo", "Gamma", "Delta", "Epsilon", "Zeta" };
        short[] civs = { 1, 3, 2, 4, 5, 18 };
        for (int i = 0; i < sides.Length; i++)
            sides[i] = new SideEndgameInfo(names[i], civs[i], 0.25f * i, 1f - 0.25f * i, 0.5f, 1f,
                (short)i, (short)(5 - i), (short)(i % 3), (short)(i * 2), (short)(6 - i),
                (short)(i % 2), (short)(i + 1));
        return new GameOver
        {
            Sides = sides,
            GameoverMessage = "Draw",
            SideWinner = GameOver.NA,
            NumSides = 6,
            EjectPods = true,
        };
    }

    private static readonly GameOverPlayerEntry[] TypicalPlayers =
    {
        new("Scout", 0, 5, 12.5f, 3, 1, 0, 0, 0, 0, 0, 0, 1, 20.5f),
        new("Red", 1, 7, -3.25f, 0, 2, 1, 0, 1, 0, 0, 0, 0, 90f),
    };

    private static List<Sample> Samples()
    {
        var samples = new List<Sample>();

        samples.Add(new(37, "MISSION_STAGE",
            new MissionStageMessage { Stage = MissionStageMessage.StageStarted }.Encode(),
            false, false));
        samples.Add(new(38, "MISSIONDEF", TypicalMissionDef().Encode(), false, false));
        samples.Add(new(38, "MISSIONDEF", SixSideMissionDef().Encode(), false, false));
        samples.Add(new(39, "POSITIONREQ", new PositionReq { SideId = 1 }.Encode(), false, false));
        samples.Add(new(40, "POSITIONREQ",
            new PositionReqBroadcast { ShipId = 42, SideId = 1 }.Encode(), false, false));
        samples.Add(new(41, "POSITIONACK",
            new PositionAck { ShipId = 42, SideId = 1, FAccepted = true }.Encode(), false, false));
        samples.Add(new(42, "DELPOSITIONREQ",
            new DelPositionReq
            {
                ShipId = 42,
                SideId = 1,
                Reason = DelPositionReqReason.Canceled,
            }.Encode(), false, false));
        samples.Add(new(43, "LOCK_LOBBY", new LockLobby { FLock = true }.Encode(), false, false));
        samples.Add(new(44, "LOCK_SIDES", new LockSides { FLock = false }.Encode(), false, false));
        samples.Add(new(45, "PLAYER_READY",
            new PlayerReady { FReady = true, ShipId = 42 }.Encode(), false, false));
        samples.Add(new(46, "TEAM_READY", new TeamReady { SideId = 1, FReady = true }.Encode(),
            false, false));
        samples.Add(new(47, "FORCE_TEAM_READY",
            new ForceTeamReady { SideId = 1, FForceReady = true }.Encode(), false, false));
        samples.Add(new(48, "DOCKED", new Docked { StationId = -1 }.Encode(), false, false));
        samples.Add(new(51, "CHANGE_TEAM_CIV",
            new ChangeTeamCiv { SideId = 1, CivId = 3, Random = true }.Encode(), false, false));
        samples.Add(new(52, "AUTO_ACCEPT",
            new AutoAccept { SideId = 1, FAutoAccept = true }.Encode(), false, false));
        samples.Add(new(57, "STATIONS_UPDATE",
            new StationsUpdate
            {
                Entries = new[]
                {
                    new StationsUpdateEntry(12, 200, 120),
                    new StationsUpdateEntry(13, 240, 0),
                },
            }.Encode(), true, true,
            Absent: "empty list (cb = 0)", Max: "16381 station records (cbmsg 65532)"));
        samples.Add(new(58, "STATION_CAPTURE",
            new StationCapture { StationId = 12, SidOld = 1, SidNew = 2, ShipIdCredit = 42 }.Encode(),
            false, false));
        samples.Add(new(59, "STATION_DESTROYED",
            new StationDestroyed { StationId = 12, Launcher = 42 }.Encode(), false, false));
        samples.Add(new(60, "MONEY_CHANGE",
            new MoneyChange { DMoney = 250, SidTo = 42, SidFrom = -1 }.Encode(), false, false));
        samples.Add(new(61, "DOCKED", new DockedNotify { StationId = 12 }.Encode(), false, false));
        samples.Add(new(62, "GAME_OVER", TwoSideGameOver().Encode(), true, true,
            Absent: "hand-crafted cb = 0 (absent item)", Max: "65161-char reason"));
        samples.Add(new(62, "GAME_OVER", SixSideGameOver().Encode(), true, false));
        samples.Add(new(63, "GAME_OVER_PLAYERS",
            new GameOverPlayers { Entries = TypicalPlayers }.Encode(), true, true,
            Absent: "hand-crafted cb = 0 (absent item)", Max: "1092 player records"));
        samples.Add(new(64, "BUCKET_DONATE",
            new BucketDonate { MoneyGiven = 250, IBucket = 2 }.Encode(), false, false));
        samples.Add(new(65, "BUCKET_STATUS",
            new BucketStatus { TimeTotal = 60_000, SideId = 1, MoneyTotal = 500, IBucket = 2 }.Encode(),
            false, false));
        samples.Add(new(67, "PLAYER_DONATE",
            new PlayerDonate { MoneyGiven = 100, ShipID = 43 }.Encode(), false, false));
        samples.Add(new(68, "SIDE_INACTIVE",
            new SideInactive { SideId = 1, BActive = false, BChangeAet = true, BAet = true }.Encode(),
            false, false));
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

    /// <summary>The five most frequent ids 36–69 in the RS-H12 rotation
    /// recording (BUCKET_STATUS 1892, STATIONS_UPDATE 606, MISSION_STAGE 18,
    /// MISSIONDEF 12, TEAM_READY 6 — tied with DOCKED 6, TEAM_READY taken),
    /// measured the same way as the RS-H10 rows.</summary>
    public static void Bench(int iterations, List<object?> rows)
    {
        byte[] statusBytes = new BucketStatus
            { TimeTotal = 60_000, SideId = 1, MoneyTotal = 500, IBucket = 2 }.Encode();
        byte[] stationsBytes = new StationsUpdate
        {
            Entries = new[] { new StationsUpdateEntry(12, 200, 120), new StationsUpdateEntry(13, 240, 0) },
        }.Encode();
        byte[] stageBytes = new MissionStageMessage { Stage = MissionStageMessage.StageStarted }.Encode();
        byte[] missionDefBytes = TypicalMissionDef().Encode();
        byte[] teamReadyBytes = new TeamReady { SideId = 1, FReady = true }.Encode();

        Program.Measure("BUCKET_STATUS", iterations, () => new BucketStatus
        {
            TimeTotal = 60_000,
            SideId = 1,
            MoneyTotal = 500,
            IBucket = 2,
        }.Encode(), () => BucketStatus.Decode(statusBytes), rows);
        Program.Measure("STATIONS_UPDATE", iterations, () => new StationsUpdate
        {
            Entries = new[] { new StationsUpdateEntry(12, 200, 120), new StationsUpdateEntry(13, 240, 0) },
        }.Encode(), () => StationsUpdate.Decode(stationsBytes), rows);
        Program.Measure("MISSION_STAGE", iterations,
            () => new MissionStageMessage { Stage = MissionStageMessage.StageStarted }.Encode(),
            () => MissionStageMessage.Decode(stageBytes), rows);
        Program.Measure("MISSIONDEF", iterations, () => TypicalMissionDef().Encode(),
            () => MissionDef.Decode(missionDefBytes), rows);
        Program.Measure("TEAM_READY", iterations, () => new TeamReady { SideId = 1, FReady = true }.Encode(),
            () => TeamReady.Decode(teamReadyBytes), rows);
    }

    private static int FixedSizeOf(ushort id) => id switch
    {
        37 => MissionStageMessage.FixedSize,
        38 => MissionDef.FixedSize,
        39 => PositionReq.FixedSize,
        40 => PositionReqBroadcast.FixedSize,
        41 => PositionAck.FixedSize,
        42 => DelPositionReq.FixedSize,
        43 => LockLobby.FixedSize,
        44 => LockSides.FixedSize,
        45 => PlayerReady.FixedSize,
        46 => TeamReady.FixedSize,
        47 => ForceTeamReady.FixedSize,
        48 => Docked.FixedSize,
        51 => ChangeTeamCiv.FixedSize,
        52 => AutoAccept.FixedSize,
        57 => StationsUpdate.FixedSize,
        58 => StationCapture.FixedSize,
        59 => StationDestroyed.FixedSize,
        60 => MoneyChange.FixedSize,
        61 => DockedNotify.FixedSize,
        62 => GameOver.FixedSize,
        63 => GameOverPlayers.FixedSize,
        64 => BucketDonate.FixedSize,
        65 => BucketStatus.FixedSize,
        67 => PlayerDonate.FixedSize,
        68 => SideInactive.FixedSize,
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
            rows.Add(Row($"{tag}-wrong-fmid", sample.Id, sample.Name, Patch(sample.Bytes, 2, 35)));
            rows.Add(Row($"{tag}-wrong-cbmsg", sample.Id, sample.Name, Patch(sample.Bytes, 0, 0)));
            if (sample.HasVar)
                rows.Add(Row($"{tag}-bad-var", sample.Id, sample.Name, Patch(sample.Bytes, 4, 0xFF00)));
        }

        // Per-family optional-absent / empty and maximum-payload rows.
        rows.Add(Row("57-stations-update-empty", 57, "STATIONS_UPDATE",
            new StationsUpdate().Encode()));
        rows.Add(Row("57-stations-update-max", 57, "STATIONS_UPDATE",
            new StationsUpdate
            {
                // The largest record count whose whole message still fits the
                // ushort cbmsg: 8 + 16381×4 = 65532 (16382 would be 65536).
                Entries = Enumerable.Range(0, 16_381)
                    .Select(i => new StationsUpdateEntry((short)(i % 300), (byte)(i % 241), (byte)((i * 7) % 241)))
                    .ToArray(),
            }.Encode(), slim: true));
        var twoSide = TwoSideGameOver();
        rows.Add(Row("62-game-over-empty", 62, "GAME_OVER",
            new GameOver
            {
                Sides = twoSide.Sides,
                GameoverMessage = "",
                SideWinner = GameOver.NA,
                NumSides = 2,
            }.Encode()));
        rows.Add(Row("62-game-over-max", 62, "GAME_OVER",
            new GameOver
            {
                Sides = twoSide.Sides,
                GameoverMessage = new string('x', 65_161),
                SideWinner = 0,
                NumSides = 2,
            }.Encode(), slim: true));
        // Hand-crafted absent-item rows (cb = 0): the decoder's FM_VAR_REF path.
        rows.Add(Row("62-game-over-absent", 62, "GAME_OVER",
            Patch(twoSide.Encode(), 6, 0)));
        rows.Add(Row("63-game-over-players-empty", 63, "GAME_OVER_PLAYERS",
            new GameOverPlayers().Encode()));
        rows.Add(Row("63-game-over-players-max", 63, "GAME_OVER_PLAYERS",
            new GameOverPlayers
            {
                Entries = Enumerable.Range(0, 1_092)
                    .Select(i => new GameOverPlayerEntry($"P{i}", (short)(i % 2), (short)(i % 100),
                        i * 1.5f, (short)i, (short)(i % 5), 0, 0, 0, 0, 0, 0, (short)(i % 3), i * 2f))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("63-game-over-players-absent", 63, "GAME_OVER_PLAYERS",
            Patch(new GameOverPlayers { Entries = TypicalPlayers }.Encode(), 6, 0)));
        // A var length that is not a whole record count.
        rows.Add(Row("63-game-over-players-bad-stride", 63, "GAME_OVER_PLAYERS",
            Patch(new GameOverPlayers { Entries = TypicalPlayers }.Encode(), 6, 61)));

        // Family-wide negative controls: a flipped field bit and a flipped
        // fraction byte; the Rust side names the field from its declaration.
        var missionDef = TypicalMissionDef().Encode();
        var flippedBitfield = (byte[])missionDef.Clone();
        flippedBitfield[112] |= 0x40;   // params bit 6 = bAllowAlliedViz
        rows.Add(Row("38-missiondef-flipped-bitfield", 38, "MISSIONDEF", flippedBitfield));
        var stations = Samples().Single(s => s.Id == 57).Bytes;
        rows.Add(Row("57-stations-update-flipped-fraction", 57, "STATIONS_UPDATE",
            Patch(stations, 10, (ushort)(stations[10] ^ 0x01 | (stations[11] << 8)))));

        var shapeOnly = new object?[]
        {
            new Dictionary<string, object?>
            {
                ["id"] = 36,
                ["message"] = "URLROOT",
                ["direction"] = "neither",
                ["inactive"] = true,
                ["codec"] = null,
                ["fixedSize"] = 8,
                ["native"] = "src/Inc/Messages.h:286-288",
                ["note"] = "historical declaration only: dead in native (zero senders), no C# codec; the framing shape is held by the Rust declaration",
            },
        };

        var catalog = new object?[]
        {
            Entry(36, "URLROOT", "neither"), Entry(37, "MISSION_STAGE", "S"), Entry(38, "MISSIONDEF", "S"),
            Entry(39, "POSITIONREQ", "C"), Entry(40, "POSITIONREQ", "S"), Entry(41, "POSITIONACK", "C"),
            Entry(42, "DELPOSITIONREQ", "CS"), Entry(43, "LOCK_LOBBY", "CS"), Entry(44, "LOCK_SIDES", "CS"),
            Entry(45, "PLAYER_READY", "CS"), Entry(46, "TEAM_READY", "S"), Entry(47, "FORCE_TEAM_READY", "CS"),
            Entry(48, "DOCKED", "C"), Entry(51, "CHANGE_TEAM_CIV", "CS"), Entry(52, "AUTO_ACCEPT", "CS"),
            Entry(57, "STATIONS_UPDATE", "S"), Entry(58, "STATION_CAPTURE", "S"),
            Entry(59, "STATION_DESTROYED", "S"), Entry(60, "MONEY_CHANGE", "S"), Entry(61, "DOCKED", "S"),
            Entry(62, "GAME_OVER", "S"), Entry(63, "GAME_OVER_PLAYERS", "S"), Entry(64, "BUCKET_DONATE", "C"),
            Entry(65, "BUCKET_STATUS", "S"), Entry(67, "PLAYER_DONATE", "C"), Entry(68, "SIDE_INACTIVE", "CS"),
        };

        return new Dictionary<string, object?>
        {
            ["schema"] = "rs-ids36-69-sheet/1",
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
        ["inactive"] = id is 36,
    };
}