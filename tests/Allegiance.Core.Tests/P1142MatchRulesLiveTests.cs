using System.Diagnostics;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using FltBot = global::Allegiance.Bot.Bot;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1142 — live in-process proofs for the match-rules/scoring parity batch
/// (astra 6.3 pass). Each test pins a native body branch the pass found
/// divergent in default gameplay; every one is RED on the pre-P1142 code and
/// GREEN on the fixed code (the per-item evidence in P1142_REPORT.md).
/// Native bodies: FedSrv/fsmission.cpp, FedSrv/fsship.h, Igc/igc.h,
/// FedSrv/FedSrv.CPP as cited per test.
/// [Collection("LiveNetwork")] keeps this suite sequential with the other
/// live suites.
/// </summary>
[Collection("LiveNetwork")]
public class P1142MatchRulesLiveTests
{
    private static readonly string ArtRoot = TestArtRoot.Value;

    private const short SideTeamLobby = -2;   // igc.h:514

    private static Cfg Config(short lives = 0x7fff, int teams = 2, double? autoSeat = null) => new()
    {
        ArtPath = ArtRoot,
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        SideSelectAutoSeatSeconds = autoSeat,
        Games =
        [
            new Gm { Name = "P1142 Gate", Map = "XXV_simple.igc", Teams = teams, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], Lives = lives,
                Goals = MissionGoals.NativeDefaults() },   // conquest win condition (the production default)
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 951u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16],
        SteamAuthTicketLength = 0, SteamID = 9520000000000000000ul, DrmHash = "p1142",
    };

    private static int PumpUntil(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    private static void Flush(Srv server) => PumpUntil(server, () => false, 40);

    private static short Seat(Srv server, FltBot bot, string name)
    {
        bot.Connect(server.BoundPort, name);
        bot.SendLogonRequest(Request(name));
        int seat = PumpUntil(server, () => bot.ShipAssignment is not null, 4000);
        Assert.True(seat < 4000, $"{name} did not seat");
        return bot.ShipAssignment!.Ship.ShipId;
    }

    private static Ship ShipOf(Srv server, short shipId) =>
        server.Ships.First(s => s.Ship.Id == shipId).Ship;

    private static void DropAndRelease(Srv server, FltBot bot, short shipId)
    {
        bot.Dispose();
        int released = PumpUntil(server, () => !server.Ships.Any(s => s.Ship.Id == shipId), 800);
        Assert.True(released < 800, $"peer {shipId} was not released");
    }

    /// <summary>The mission owner's connection (the first leader's peer) —
    /// MISSIONPARAMS is owner-only (FedSrv.CPP:7518-7597).</summary>
    private static ConnectionId OwnerConn(Srv server, short ownerShipId) =>
        server.TestSnapshotPeers().First(p => p.Ship.Id == ownerShipId).Conn;

    // ══ E-01 — a side emptied by a side switch is deactivated ══

    /// <summary>⭐ Native RemovePlayerFromSide's tail (fsmission.cpp:1147-1149):
    /// `fDeactivate = (STAGE_NOTSTARTED != stage) &amp;&amp; !HasPlayers(psideOld,
    /// false); if (fDeactivate) DeactivateSide(psideOld);` — the SAME tail the
    /// disconnect path runs. A side switched away from and left empty is
    /// deactivated, and the win-by-elimination check follows. The port ran this
    /// only on the disconnect path (Server.Lifecycle.cs), so a side emptied by a
    /// switch or a quit-to-lobby never deactivated and the win never fired.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Side_emptied_by_a_switch_is_deactivated_and_the_last_side_wins()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        using var c = new FltBot();
        short aId = Seat(server, a, "K1");
        short bId = Seat(server, b, "K2");
        short cId = Seat(server, c, "K3");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));   // A alone on side 0
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side1));
        Assert.True(server.TryJoinSide(ShipOf(server, cId), side1));
        Flush(server);

        mission.Stage = MissionStage.Started;   // bypass the ready-up lobby (P180)
        Flush(server);

        // Capture the side objects before the end: the retired world's side
        // registry is cleared by the P439 rotation (the LiveP548 pattern).
        var side0Obj = mission.Sides.First(s => s.Id == side0);

        // A switches to side 1, emptying side 0. Old code: no deactivation, no
        // game over — the mission runs on with an empty ACTIVE side forever.
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side1));
        int ended = PumpUntil(server, () => mission.Stage == MissionStage.Over, 900);
        Assert.True(ended < 900, "side emptied by a switch did not end the mission");

        Assert.False(side0Obj.Active);   // deactivated
        Assert.True(SpinWait.SpinUntil(() => b.GameOvers.Count >= 1, TimeSpan.FromSeconds(30)),
            "survivor must decode the generated GAME_OVER");
        var go = Assert.Single(b.GameOvers);
        Assert.Equal(side1, go.SideWinner);
        Console.WriteLine($"[P1142-E01] side {side0} emptied by a switch => deactivated, side {side1} wins: \"{go.GameoverMessage}\"");
    }

    // ══ E-02 — ghosts do not keep a side alive ══

    /// <summary>⭐ Native HasPlayers(pside, false) excludes ghosts
    /// (fsmission.cpp:1427,3776; IsGhost = deaths &gt; iLives,
    /// shipIGC.h:2465-2469) at BOTH deactivation sites (RemovePlayerFromSide
    /// :1147 and RemovePlayerFromMission via the same tail) and in the
    /// win-by-inactive-sides tally (:3776). With Lives=1, side 0's last
    /// non-ghost player drops while a ghost remains: the side must deactivate
    /// and side 1 must win. Old code: the ghost kept the side "alive" and the
    /// game never ended.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Ghost_player_does_not_keep_a_side_alive()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config(lives: 1));
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;
        Assert.Equal(1, mission.Lives);

        using var a = new FltBot();
        using var b = new FltBot();
        using var c = new FltBot();
        short aId = Seat(server, a, "G1");
        short bId = Seat(server, b, "G2");
        short cId = Seat(server, c, "G3");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, cId), side1));
        Flush(server);

        mission.Stage = MissionStage.Started;
        Flush(server);

        // B is out of lives (5 deaths > 1): a ghost.
        var bScore = server.TestPlayerScore(bId)!;
        bScore.Deaths = 5;

        // Capture the side objects before the end: the retired world's side
        // registry is cleared by the P439 rotation (the LiveP548 pattern).
        var side0Obj = mission.Sides.First(s => s.Id == side0);

        // A (the last NON-ghost of side 0) drops. Old code: the ghost B kept
        // side 0 populated — no deactivation, no game over.
        DropAndRelease(server, a, aId);
        int ended = PumpUntil(server, () => mission.Stage == MissionStage.Over, 900);
        Assert.True(ended < 900, "a side left with only ghosts did not deactivate");

        Assert.False(side0Obj.Active);
        Assert.True(SpinWait.SpinUntil(() => c.GameOvers.Count >= 1, TimeSpan.FromSeconds(30)),
            "the ghost's side-mate must decode the GAME_OVER");
        var go = Assert.Single(c.GameOvers);
        Assert.Equal(side1, go.SideWinner);
        Console.WriteLine($"[P1142-E02] side {side0} left with only a ghost => deactivated, side {side1} wins");
    }

    // ══ E-04 + E-05 — win eligibility and game-start-based played time ══

    /// <summary>⭐ Native ProcessGameOver's eligibility
    /// (fsmission.cpp:3235-3239): the WIN flag needs TimePlayed &gt; 180 s in a
    /// non-draw game AND more than half the game duration — not mere side
    /// equality (the old port's rule). A winner who played 5 s earns no win
    /// credit, so the finalized score is NOT doubled. Score identity: a single
    /// 3-kill player with rank ratio 1.0 scores exactly 3·c_fcidPointsPlayer
    /// (the linear player-kill term; the diminishing-returns terms need
    /// miner/builder/layer/carrier/base kills, all zero).</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Short_played_winner_gets_no_win_credit_and_seat_time_is_not_played_time()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        short aId = Seat(server, a, "W1");
        short bId = Seat(server, b, "W2");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side1));
        Flush(server);

        mission.Stage = MissionStage.Started;
        Flush(server);

        // 3 kills, 5 s played (under the 180 s gate).
        var aScore = server.TestPlayerScore(aId)!;
        aScore.Kills = 3;
        aScore.PlayerKills = 3;   // the linear player-kill term (common.cpp:2672-2694)
        aScore.SetTimePlayed(5f);
        server.TestPlayerScore(bId)!.SetTimePlayed(5f);

        // B drops: side 1 empties, side 0 wins.
        DropAndRelease(server, b, bId);
        PumpUntil(server, () => mission.Stage == MissionStage.Over, 900);

        var fc = mission.Core.Constants.FloatConstants;
        Assert.NotNull(fc);
        float expected = 3f * fc[PlayerScore.PointsPlayerIndex];   // no ×2 win doubling

        // The roster is broadcast before the P439 rotation migrates the peer.
        Assert.True(SpinWait.SpinUntil(() => a.GameOverPlayerBroadcasts.Count >= 1, TimeSpan.FromSeconds(30)),
            "winner must decode GAME_OVER_PLAYERS");
        var entries = a.GameOverPlayerBroadcasts.SelectMany(m => m.Entries).ToList();
        var winner = Assert.Single(entries, e => e.CharacterName == "W1");
        Assert.Equal(side0, winner.SideId);
        // Old code: Win=true from side equality alone → Score = 2·expected, and
        // TimePlayed carried the lobby seat time on top of the 5 s baseline.
        Assert.True(Math.Abs(winner.Score - expected) < 0.01,
            $"winner score {winner.Score} != {expected} (win doubling leaked: played-time eligibility not gated)");
        Assert.True(winner.TimePlayed < 30f,
            $"played time {winner.TimePlayed} leaked lobby/seat time (score connect must start at game start)");
        Console.WriteLine($"[P1142-E04/E05] 5 s winner: score {winner.Score:R} == 3·PointsPlayer (no win credit), played {winner.TimePlayed:F1}s");
    }

    /// <summary>Complementary pin: a winner over 180 s AND over half the
    /// (zero-duration, directly-started) game DOES earn the win credit — the
    /// score doubles. (Green on both old and new code; it pins the gate's
    /// positive side so the negative test above cannot pass by removing the
    /// doubling entirely.)</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Long_played_winner_earns_the_win_credit_doubling()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        short aId = Seat(server, a, "W3");
        short bId = Seat(server, b, "W4");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side1));
        Flush(server);

        mission.Stage = MissionStage.Started;
        Flush(server);

        var aScore = server.TestPlayerScore(aId)!;
        aScore.Kills = 3;
        aScore.PlayerKills = 3;              // the linear player-kill term (common.cpp:2672-2694)
        aScore.SetTimePlayed(200f);          // > 180 s and > half of 0 s
        server.TestPlayerScore(bId)!.SetTimePlayed(200f);

        DropAndRelease(server, b, bId);
        PumpUntil(server, () => mission.Stage == MissionStage.Over, 900);

        var fc = mission.Core.Constants.FloatConstants;
        Assert.NotNull(fc);
        float doubled = 2f * (3f * fc[PlayerScore.PointsPlayerIndex]);
        Assert.True(SpinWait.SpinUntil(() => a.GameOverPlayerBroadcasts.Count >= 1, TimeSpan.FromSeconds(30)),
            "winner must decode GAME_OVER_PLAYERS");
        var winner = Assert.Single(a.GameOverPlayerBroadcasts.SelectMany(m => m.Entries), e => e.CharacterName == "W3");
        Assert.True(Math.Abs(winner.Score - doubled) < 0.01,
            $"winner score {winner.Score} != {doubled} (win credit missing for a 200 s player)");
        Console.WriteLine($"[P1142-E04] 200 s winner: score {winner.Score:R} == 2·3·PointsPlayer (win credit)");
    }

    // ══ E-06 — side departure resets the session score ══

    /// <summary>⭐ Native RemovePlayerFromSide resets the leaver's score
    /// object (CFSShip::Reset(false), fsship.h:444-445 → igc.h:5531-5573):
    /// kills/score/time/flags cleared; deaths, ejections and rank KEPT
    /// (bFull == false). The port kept the whole session score across a switch,
    /// so a switcher carried their kills into the new side.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Side_switch_resets_the_session_score_keeping_deaths_ejections_rank()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        using var c = new FltBot();
        short aId = Seat(server, a, "R1");
        short bId = Seat(server, b, "R2");
        short cId = Seat(server, c, "R3");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, cId), side1));
        Flush(server);

        mission.Stage = MissionStage.Started;
        Flush(server);

        var bScore = server.TestPlayerScore(bId)!;
        bScore.Kills = 7;
        bScore.Deaths = 2;
        bScore.Ejections = 1;
        bScore.Rank = 5;
        bScore.SetTimePlayed(50f);
        bScore.Score = 900f;

        // B switches to side 1 (side 0 keeps A, so no deactivation interferes).
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side1));
        Flush(server);

        var after = server.TestPlayerScore(bId)!;
        Assert.Equal(0, after.Kills);          // old code: 7
        Assert.Equal(0f, after.Score);         // old code: 900
        Assert.Equal(0f, after.TimePlayed);    // old code: 50 (+ seat time)
        // Kept by native's bFull == false reset:
        Assert.Equal(2, after.Deaths);
        Assert.Equal(1, after.Ejections);
        Assert.Equal(5, after.Rank);
        // The mission is untouched (side 0 still populated).
        Assert.Equal(MissionStage.Started, mission.Stage);
        Assert.True(mission.Sides.First(s => s.Id == side0).Active);
        Console.WriteLine($"[P1142-E06] switcher's session score reset (kills 7→0, score 900→0), deaths/ejections/rank kept");
    }

    // ══ E-13 — team-lobby players are not results ══

    /// <summary>⭐ Native's GAME_OVER_PLAYERS roster skips the team-lobby side
    /// outright (fsmission.cpp:3104: GetTimePlayed() &gt; 0 AND GetSide() !=
    /// SIDE_TEAMLOBBY), as do the result/report walks (:3228's Connected()
    /// guard — a lobby player's score object was disconnected on entry,
    /// :861). A player parked in the lobby at game over must not appear on the
    /// endgame screen. Old code: the -2-parked peer appeared with SideId -2.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Team_lobby_player_is_excluded_from_the_game_over_roster()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        short aId = Seat(server, a, "L1");
        short bId = Seat(server, b, "L2");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side1));
        Flush(server);

        mission.Stage = MissionStage.Started;
        Flush(server);

        server.TestPlayerScore(aId)!.SetTimePlayed(30f);
        server.TestPlayerScore(bId)!.SetTimePlayed(50f);
        // Park B on the team lobby (the port's SIDE_TEAMLOBBY analogue).
        ShipOf(server, bId).SideId = SideTeamLobby;
        Flush(server);

        // A drops: side 0 empties and deactivates; side 1 is active but empty,
        // so the tally finds zero populated sides — a draw ("All sides were
        // destroyed"), the roster still built.
        DropAndRelease(server, a, aId);
        PumpUntil(server, () => mission.Stage == MissionStage.Over, 900);

        Assert.True(SpinWait.SpinUntil(() => b.GameOverPlayerBroadcasts.Count >= 1, TimeSpan.FromSeconds(30)),
            "the lobby-parked peer must decode GAME_OVER_PLAYERS");
        var entries = b.GameOverPlayerBroadcasts.SelectMany(m => m.Entries).ToList();
        Assert.DoesNotContain(entries, e => e.SideId == SideTeamLobby);   // old code: B here
        var departed = Assert.Single(entries, e => e.CharacterName == "L1");
        Assert.Equal(side0, departed.SideId);
        Console.WriteLine($"[P1142-E13] lobby-parked peer excluded from the roster; only the departed player {entries.Count} entry(ies)");
    }

    // ══ E-15 — leader succession puts the successor on the command wing ══

    /// <summary>⭐ Native RemovePlayerFromSide's promotion block
    /// (fsmission.cpp:1071-1080): the promoted ship is put on the command wing
    /// — SetWingID(0) plus a whole-mission SET_WINGID(wingID=0,
    /// bCommanded=true). The port's succession announced SET_TEAM_LEADER
    /// without ever moving the successor to wing 0.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Leader_succession_puts_the_successor_on_wing_zero()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        using var c = new FltBot();
        short aId = Seat(server, a, "M1");
        short bId = Seat(server, b, "M2");
        short cId = Seat(server, c, "M3");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));   // A leads side 0
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, cId), side1));
        Flush(server);

        mission.Stage = MissionStage.Started;
        Flush(server);
        b.ResetSetWingIdsReceived();

        // A (the leader) drops: B succeeds, and must be told wing 0.
        DropAndRelease(server, a, aId);
        PumpUntil(server, () => mission.Sides.First(s => s.Id == side0).LeaderShipId == bId, 400);

        var wing = Assert.Single(b.SetWingIds, w => w.ShipID == bId && w.WingId == 0 && w.BCommanded);
        Assert.NotNull(wing);
        Console.WriteLine($"[P1142-E15] successor ship {bId} promoted with SET_WINGID(0, commanded) whole-mission");
    }

    // ══ E-12 — readiness re-check on quit-to-lobby ══

    /// <summary>⭐ Native RemovePlayerFromSide's else branch
    /// (fsmission.cpp:1151: CheckForSideAllReady(psideOld) — "its ready state
    /// may have changed") runs for EVERY departure, including the quit-to-lobby
    /// park. The port re-checked only the side-switch path (TryJoinSideCore's
    /// tail), so a player leaving a ready side for the lobby left the side's
    /// aggregate Ready stale.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Quit_to_lobby_rechecks_the_left_side_readiness()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        short aId = Seat(server, a, "Q1");
        short bId = Seat(server, b, "Q2");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side1));
        Flush(server);

        // B readies up → side 1 aggregate-ready. (Side 0 stays not-ready — A
        // never readies — so the mission does not auto-start.)
        b.SendPlayerReady(true, bId);
        PumpUntil(server, () => mission.Sides.First(s => s.Id == side1).Ready, 400);
        Assert.True(mission.Sides.First(s => s.Id == side1).Ready);
        // Side 0 needs an explicit auto-accept OFF so B's request PENDS (the
        // park path) instead of auto-seating.
        mission.Sides.First(s => s.Id == side0).AutoAccept = false;
        a.ResetTeamReadys();

        // B requests side 0: parked on the team lobby (side 1 left empty).
        b.SendPositionReq(side0);
        PumpUntil(server, () => ShipOf(server, bId).SideId == SideTeamLobby, 400);

        // Old code: side 1 kept Ready=true with nobody on it and no TEAM_READY.
        int flipped = PumpUntil(server, () => a.TeamReadys.Any(t => t.SideId == side1 && !t.FReady), 400);
        Assert.True(flipped < 400, "the emptied side's aggregate readiness was not re-checked");
        Assert.False(mission.Sides.First(s => s.Id == side1).Ready);
        Console.WriteLine($"[P1142-E12] side {side1} left by a quit-to-lobby => re-checked not-ready, TEAM_READY(false) broadcast");
    }

    // ══ E-11 — DPR_OutOfLives on rejoin ══

    /// <summary>⭐ Native's out-of-lives rejoin gate (FedSrv.CPP:686-696): a
    /// player whose cached old-player score died more than iLives times is
    /// refused with DELPOSITIONREQ(DPR_OutOfLives, iSide = NA) before any side
    /// logic. The port restored such a score silently and never sent the
    /// reason (the wire enum value existed unused).</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Out_of_lives_rejoin_is_refused_with_DPR_OutOfLives()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config(lives: 1, autoSeat: 1));
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var a2 = new FltBot();
        using var b = new FltBot();
        // Deterministic seating: each peer's POSITIONREQ records its pick and
        // the drain seats it (SideSelectAutoSeatSeconds=1 bounds the wait).
        a.AutoSelectSideAfterLogon = false;   // deterministic sides: no auto POSITIONREQ(NA)
        a2.AutoSelectSideAfterLogon = false;
        b.AutoSelectSideAfterLogon = false;
        a.Connect(server.BoundPort, "OL1");
        a.SendLogonRequest(Request("OL1"));
        a.SendPositionReq(side0);
        a2.Connect(server.BoundPort, "OL2");
        a2.SendLogonRequest(Request("OL2"));
        a2.SendPositionReq(side0);
        b.Connect(server.BoundPort, "OL3");
        b.SendLogonRequest(Request("OL3"));
        b.SendPositionReq(side1);
        PumpUntil(server, () => a.ShipAssignment is not null && a2.ShipAssignment is not null && b.ShipAssignment is not null, 4000);
        Assert.True(a.ShipAssignment is not null && a2.ShipAssignment is not null && b.ShipAssignment is not null,
            "the three peers did not seat");
        short aId = a.ShipAssignment!.Ship.ShipId;
        Flush(server);

        // OL1 is out of lives (5 deaths > 1) and leaves: the old-player cache
        // keeps the death count for the rejoin gate.
        server.TestPlayerScore(aId)!.Deaths = 5;
        DropAndRelease(server, a, aId);
        Flush(server);

        // OL1 reconnects and asks for a side. Old code: seated normally.
        using var rejoin = new FltBot();
        rejoin.AutoSelectSideAfterLogon = false;
        rejoin.Connect(server.BoundPort, "OL1");
        rejoin.SendLogonRequest(Request("OL1"));
        rejoin.SendPositionReq(side0);
        int refused = PumpUntil(server, () => rejoin.DelPositionReqs.Count > 0, 800);
        Assert.True(refused < 800, "the out-of-lives rejoin was not refused");
        var deny = Assert.Single(rejoin.DelPositionReqs);
        Assert.Equal(DelPositionReqReason.OutOfLives, deny.Reason);
        // And the peer stays out: never seated, however long we wait.
        PumpUntil(server, () => false, 300);
        Assert.Null(rejoin.ShipAssignment);
        Console.WriteLine($"[P1142-E11] out-of-lives rejoin refused with DPR_OutOfLives (side {deny.SideId}, ship {deny.ShipId})");
    }

    // ══ E-07 — MaxPlayersPerTeam is copied by SetMissionParams ══

    /// <summary>⭐ Native SetMissionParams assigns the whole MissionParams
    /// struct (fsmission.cpp:1843), carrying nMaxPlayersPerTeam — the capacity
    /// gate CheckPositionRequest reads (fsmission.cpp:4633). The port copied
    /// the params field-by-field and dropped this one, so a pregame edit of
    /// the per-team cap never reached the TeamFull gate.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Pregame_max_players_per_team_edit_is_enforced()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        short aId = Seat(server, a, "C1");
        short bId = Seat(server, b, "C2");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));   // A leads + owns
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side0));
        Flush(server);

        // Owner edits the per-team cap to 1 (side 0 already holds 2).
        var p = server.TestParamsOf(mission).Clone();
        p.NMaxPlayersPerTeam = 1;
        server.TestProcessDatagram(OwnerConn(server, aId), FedPacket.Pack([p.Encode()]));
        Flush(server);

        using var c = new FltBot();
        c.AutoSelectSideAfterLogon = false;   // deterministic: observe the refusal, not an auto-pick
        c.Connect(server.BoundPort, "C3");
        c.SendLogonRequest(Request("C3"));
        c.SendPositionReq(side0);
        int refused = PumpUntil(server, () => c.DelPositionReqs.Count > 0, 800);
        Assert.True(refused < 800, "the edited per-team cap was not enforced");
        Assert.Contains(c.DelPositionReqs, d => d.Reason == DelPositionReqReason.TeamFull);
        Console.WriteLine($"[P1142-E07] per-team cap edit to 1 enforced: third player refused TeamFull");
    }

    // ══ E-09 — pregame prosperity goal edit re-prices the victory bucket ══

    /// <summary>⭐ Native prices the c_didTeamMoney victory bucket at EnterGame
    /// from the CURRENT fGoalTeamMoney (missionigc.h:770-794 via
    /// fsmission.cpp:2258), so a pregame goal edit lands in the bucket price.
    /// The port seeds the bucket at assembly, so the pregame edit left the old
    /// (fixed) price behind.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Pregame_prosperity_goal_edit_reprices_the_victory_bucket()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id;

        using var a = new FltBot();
        short aId = Seat(server, a, "P1");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));
        Flush(server);

        var fc = mission.Core.Constants.FloatConstants;
        Assert.NotNull(fc);
        int before = TeamMoneyBucketPrice(mission);
        Assert.True(before > 0);

        // Owner sets a prosperity goal of 2× the native win-money constant.
        var p = server.TestParamsOf(mission).Clone();
        p.FGoalTeamMoney = 2f;
        server.TestProcessDatagram(OwnerConn(server, aId), FedPacket.Pack([p.Encode()]));
        Flush(server);

        Assert.True(mission.ProsperityEnabled);
        int after = TeamMoneyBucketPrice(mission);
        Assert.Equal((int)(2f * fc[12]), after);          // Igc/missionigc.h:790
        Assert.NotEqual(before, after);                    // old code: unchanged
        Console.WriteLine($"[P1142-E09] victory bucket re-priced {before} -> {after} (2 × WinTheGameMoney)");
    }

    private static int TeamMoneyBucketPrice(Mission mission)
    {
        foreach (var side in mission.Sides)
            foreach (var bucket in side.Buckets)
                if (bucket.ItemType == BucketItemType.BitDevelopment
                    && bucket.Development is { } d && d.DevelopmentId == Mission.TeamMoneyDevelopmentId)
                    return bucket.Price;
        return -1;
    }

    // ══ E-03 — pregame goal edits regenerate flags/artifacts ══

    /// <summary>⭐ Native StartCountdown regenerates the mission from the
    /// CURRENT misparms while STAGE_NOTSTARTED (fsmission.cpp:1948-1953), so a
    /// pregame goal edit lands in the world: switching the goal to flags places
    /// the pedestal/flag pairs. The port assembled the map once and reused it,
    /// so the edited flags goal had no flags — unwinnable.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Pregame_flags_goal_edit_regenerates_the_flag_objects_at_start()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        short aId = Seat(server, a, "F1");
        short bId = Seat(server, b, "F2");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));   // A leads + owns
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side0));
        Flush(server);

        // No flags at assembly (the default conquest game).
        Assert.Equal(0, CountFlagTreasures(mission));

        // Owner switches the goal to flags pregame.
        var p = server.TestParamsOf(mission).Clone();
        p.NGoalFlagsCount = 5;
        server.TestProcessDatagram(OwnerConn(server, aId), FedPacket.Pack([p.Encode()]));
        Flush(server);
        Assert.Equal(0, CountFlagTreasures(mission));   // still nothing before the start

        // Ready-up auto-start (P180) → StartCountdownAt → the regeneration.
        a.SendPlayerReady(true, aId);
        b.SendPlayerReady(true, bId);
        int started = PumpUntil(server, () => mission.Stage == MissionStage.Started, 40000);
        Assert.True(started < 40000, "the ready-up auto-start did not start the mission");

        // Old code: zero flags — the edited goal could never be won.
        Assert.True(CountFlagTreasures(mission) > 0,
            "the pregame flags goal edit did not regenerate the flag objects");
        Console.WriteLine($"[P1142-E03] flags goal edit regenerated {CountFlagTreasures(mission)} flag treasure(s) at countdown start");
    }

    private static int CountFlagTreasures(Mission mission) =>
        mission.Sectors.Sum(s => s.Models.OfType<Treasure>()
            .Count(t => t.Code == TreasureCode.Flag && t.Data.TreasureId != Side.ArtifactSentinelFlag));

    // ══ E-10 — ghosts do not occupy capacity ══

    /// <summary>⭐ Native's capacity gate counts with GetCountOfPlayers(pside,
    /// false) (fsmission.cpp:4633): ghosts (deaths &gt; iLives) do not occupy a
    /// slot. With Lives=1 and a 1-player cap, a side holding only a ghost
    /// accepts a new player; the old port counted the ghost and refused
    /// TeamFull.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Ghost_does_not_occupy_a_capacity_slot()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config(lives: 1));
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        short aId = Seat(server, a, "N1");
        short bId = Seat(server, b, "N2");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side1));   // A leads + owns side 1
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side0));   // B alone on side 0
        Flush(server);

        // Owner caps each side at 1 player; B (side 0) is then ghosted.
        var p = server.TestParamsOf(mission).Clone();
        p.NMaxPlayersPerTeam = 1;
        server.TestProcessDatagram(OwnerConn(server, aId), FedPacket.Pack([p.Encode()]));
        Flush(server);
        server.TestPlayerScore(bId)!.Deaths = 5;        // ghost: 5 > 1 lives
        Flush(server);

        using var c = new FltBot();
        c.AutoSelectSideAfterLogon = false;   // deterministic: observe the capacity gate, not an auto-pick
        c.Connect(server.BoundPort, "N3");
        c.SendLogonRequest(Request("N3"));
        c.SendPositionReq(side0);
        PumpUntil(server, () => false, 400);
        // Old code: the ghost counted → TeamFull. New: the ghost is not a
        // player for the capacity gate → the request pends (no refusal).
        Assert.DoesNotContain(c.DelPositionReqs, d => d.Reason == DelPositionReqReason.TeamFull);
        Console.WriteLine($"[P1142-E10] ghost does not occupy the last slot of a capped side: join request not refused TeamFull");
    }

    // ══ E-14 — the rebalance honours the squad gates ══

    /// <summary>⭐ Native PickNewSide runs CheckPositionRequest per candidate
    /// side (fsmission.cpp:4480), whose squad-game gates (fsmission.cpp:4711-\n    /// 4721) admit only members of an occupied side's squad and only a
    /// squad-capable player to an empty side. The port's rebalance re-seat
    /// re-implemented the pre-game gates inline and dropped the squad pair, so
    /// a rebalance could seat a non-member on a squad side.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Rebalance_pick_refuses_sides_the_squad_gates_bar()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id, side1 = mission.Sides[1].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        short aId = Seat(server, a, "S1");
        short bId = Seat(server, b, "S2");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));   // A anchors side 0
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side0));   // side 0 occupied
        Flush(server);

        // Squad game: side 0 belongs to squad "alpha"; the lobby pool member
        // (B, parked) belongs to no squad and can lead none.
        mission.SquadGame = true;
        mission.Sides.First(s => s.Id == side0).SquadId = "alpha";
        ShipOf(server, bId).SideId = SideTeamLobby;
        var bConn = server.TestSnapshotPeers().First(p => p.Ship.Id == bId).Conn;
        server._peerIdentities[bConn] = new Allegiance.Core.Identity.JoinIdentity(
            "iss", "aud", "sub", "S2", 0, 0, "jti",
            [new Allegiance.Core.Identity.SquadClaim("beta", "Beta", false)]);

        // Old code: side 1 (empty, no gate) is picked — or side 0 by rank.
        // New: side 0 refuses (non-member, WrongSquad) and side 1 refuses
        // (empty, CantLeadSquad) → no side accepts.
        Assert.Null(server.PickRebalanceSide(mission, ShipOf(server, bId)));

        // A squad member IS admitted to the occupied squad side.
        server._peerIdentities[bConn] = new Allegiance.Core.Identity.JoinIdentity(
            "iss", "aud", "sub", "S2", 0, 0, "jti",
            [new Allegiance.Core.Identity.SquadClaim("alpha", "Alpha", false)]);
        Assert.Equal(side0, server.PickRebalanceSide(mission, ShipOf(server, bId)));
        Console.WriteLine("[P1142-E14] rebalance pick honours the squad gates: non-member refused, member admitted");
    }

    // ══ E-16 — ballots resolve in creation order ══

    /// <summary>⭐ Native's Update ballot loop resolves in LIST ORDER
    /// (fsmission.cpp:2585-2592, BallotList::Iterator first→last). The port
    /// walked last→first, so two ballots expiring on the same tick resolved in
    /// reverse creation order. Two side-scoped ballots staged with a shared
    /// expiry must announce their results in creation order.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Ballots_expiring_on_the_same_tick_resolve_in_creation_order()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.TestMission!;
        short side0 = mission.Sides[0].Id;

        using var a = new FltBot();
        using var b = new FltBot();
        using var c = new FltBot();
        short aId = Seat(server, a, "B1");
        short bId = Seat(server, b, "B2");
        short cId = Seat(server, c, "B3");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, bId), side0));
        Assert.True(server.TryJoinSide(ShipOf(server, cId), side0));
        Flush(server);

        mission.Stage = MissionStage.Started;   // ApplyMutiny is Started-gated
        Flush(server);

        double now = server.SimNow;
        var mutiny = new PendingBallot
        {
            Id = 901, Type = BallotType.Mutiny, InitiatorShipId = bId,
            VotingSideId = side0, Proposal = "P1142-MUTINY", BallotText = "mutiny?",
            Expiration = now - 1.0,
        };
        mutiny.AddEligibleVoter(aId, side0);
        mutiny.AddEligibleVoter(bId, side0);
        mutiny.AddEligibleVoter(cId, side0);
        mutiny.TryCastVote(bId, side0, true);
        var resign = new PendingBallot
        {
            Id = 902, Type = BallotType.Resign, InitiatorShipId = aId,
            VotingSideId = side0, Proposal = "P1142-RESIGN", BallotText = "resign?",
            Expiration = now - 1.0,
        };
        resign.AddEligibleVoter(aId, side0);
        resign.AddEligibleVoter(bId, side0);
        resign.AddEligibleVoter(cId, side0);
        resign.TryCastVote(aId, side0, true);

        server._ballots[mission] = [mutiny, resign];   // mutiny FIRST (created first)
        c.ResetChatReceived();
        PumpUntil(server, () => c.Chats.Any(m => m.Message.Contains("P1142-MUTINY"))
                              && c.Chats.Any(m => m.Message.Contains("P1142-RESIGN")), 800);

        var chats = c.Chats.ToArray();
        int mi = Array.FindIndex(chats, m => m.Message.Contains("P1142-MUTINY"));
        int ri = Array.FindIndex(chats, m => m.Message.Contains("P1142-RESIGN"));
        Assert.True(mi >= 0 && ri >= 0, "ballot results were not announced");
        // Old code (last→first): the resign (created second) announced first.
        Assert.True(mi < ri, $"ballots resolved out of order: mutiny@{mi}, resign@{ri}");
        Console.WriteLine($"[P1142-E16] same-tick ballots resolved in creation order (mutiny@{mi} < resign@{ri})");
    }
}