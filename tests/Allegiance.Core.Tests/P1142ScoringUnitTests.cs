using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1142 — pure-logic proofs for the match-rules/scoring parity batch that do
/// not need a live server: the score object's Connect/Disconnect accounting
/// (E-05), the side-departure session reset (E-06) and the game-over
/// win/loss eligibility gates (E-04). Each test pins a native body branch the
/// parity pass (astra 6.3) found divergent; the live counterparts live in
/// <see cref="P1142MatchRulesLiveTests"/>.
/// </summary>
public class P1142ScoringUnitTests
{
    // ══ E-05 — score connect time is the game-start window, not the seat ══

    /// <summary>⭐ Native connects a player's score object at GAME START
    /// (fsmission.cpp:2241-2249) or at join time for a mid-game joiner
    /// (fsmission.cpp:800-801) — never at lobby seat time. A leader elected in
    /// the pre-game lobby is <c>m_bCommanding</c> but has no stamped
    /// <c>m_timeStartCommand</c> (StartCommand only stamps while connected,
    /// igc.h:5615-5620); Connect(t) then stamps it for the commanding player
    /// (igc.h:5602-5607). So command time accrues from game start, and a
    /// Disconnect before any Connect folds nothing. The old port recorded the
    /// command stint from the election moment regardless of connection.</summary>
    [Fact]
    public void Pre_game_election_does_not_accumulate_command_time_until_connect()
    {
        var score = new PlayerScore();

        // Leader elected in the lobby (SetLeaderID → StartCommand, the port's
        // TransferCommandTime path): commanding, but no stint is open — the
        // score object is not connected. A pre-start deposed/re-elected churn
        // folds nothing.
        score.StartCommand(100.0);
        score.StopCommand(500.0);
        Assert.Equal(0f, score.TimeCommanded);       // old code: folded 400 s

        // Re-elected before the start, then game start connects the score
        // object (CompleteStartCountdown's Connect loop): Connect opens the
        // stint for the commanding leader at the connect time.
        score.StartCommand(550.0);
        Assert.Equal(0f, score.TimeCommanded);
        score.ConnectScore(600.0);
        Assert.True(score.ScoreConnected);
        Assert.Equal(600.0, score.ScoreConnectedAt);

        // The stint now runs; a later StopCommand folds from the CONNECT time.
        score.StopCommand(700.0);
        Assert.Equal(100f, score.TimeCommanded);     // 700 - 600, not 700 - 550/100

        // Close the first connect window (zero played length), then open a
        // second: Disconnect folds exactly its own window (native asserts
        // !Connected on Connect, igc.h:5604 — one window at a time).
        score.DisconnectScore(600.0);
        Assert.Equal(0f, score.TimePlayed);
        score.ConnectScore(800.0);
        score.DisconnectScore(900.0);
        Assert.Equal(100f, score.TimePlayed);        // 900 - 800
        Assert.False(score.ScoreConnected);
        Assert.Equal(0f, score.OpenStintPlayed(9999.0));   // closed: no open stint
    }

    /// <summary>Disconnect folds exactly the Connect window (native's
    /// m_dtPlayed += t - m_timeConnect, igc.h:5609-5613) and is idempotent —
    /// the game-over finalize runs the same Disconnect (fsmission.cpp:3233),
    /// so a departure after the finalize must not fold the same interval a
    /// second time (the native Connected() guard, fsmission.cpp:3228).</summary>
    [Fact]
    public void Disconnect_folds_the_connect_window_once()
    {
        var score = new PlayerScore();
        score.SetTimePlayed(50f);                    // a restored rejoin baseline
        score.ConnectScore(1000.0);
        score.DisconnectScore(1150.0);
        Assert.Equal(200f, score.TimePlayed);        // 50 + (1150 - 1000)
        score.DisconnectScore(9999.0);               // already disconnected
        Assert.Equal(200f, score.TimePlayed);        // unchanged — idempotent
    }

    // ══ E-06 — side departure resets the session score ══

    /// <summary>Native RemovePlayerFromSide resets the leaver's score object
    /// (CFSShip::Reset(false), fsship.h:444-445 → igc.h:5531-5573): every
    /// session counter clears, bFull == false KEEPS deaths and ejections (the
    /// ghost counters), and rank is not in the reset list. The port previously
    /// kept the whole session score across a side switch.</summary>
    [Fact]
    public void Side_departure_reset_keeps_only_deaths_ejections_rank_and_career()
    {
        var score = new PlayerScore
        {
            Rank = 7,
            Deaths = 3,
            Ejections = 2,
            Kills = 11,
            Assists = 4,
            Rescues = 1,
            Score = 950f,
            TimePlayed = 420f,
            TimeCommanded = 60f,
            Flags = 2,
            Artifacts = 1,
            TechsRecovered = 3,
            WarpsSpotted = 5,
            AsteroidsSpotted = 6,
            BaseKills = 1.5f,
            BaseCaptures = 0.5f,
            Repair = 30f,
            Win = true,
            Lose = true,
            CommandCredit = true,
            CombatRating = 1234.5f,
            CareerScore = 77f,
        };

        score.ResetSideDeparture();

        // Kept (igc.h:5552-5557 bFull == false + the not-in-reset rank):
        Assert.Equal(7, score.Rank);
        Assert.Equal(3, score.Deaths);
        Assert.Equal(2, score.Ejections);
        // Not in native's reset list: combat rating + the out-of-object career score.
        Assert.Equal(1234.5f, score.CombatRating);
        Assert.Equal(77f, score.CareerScore);
        // Everything else cleared:
        Assert.Equal(0, score.Kills);
        Assert.Equal(0, score.Assists);
        Assert.Equal(0, score.Rescues);
        Assert.Equal(0f, score.Score);
        Assert.Equal(0f, score.TimePlayed);
        Assert.Equal(0f, score.TimeCommanded);
        Assert.Equal(0, score.Flags);
        Assert.Equal(0, score.Artifacts);
        Assert.Equal(0, score.TechsRecovered);
        Assert.Equal(0, score.WarpsSpotted);
        Assert.Equal(0, score.AsteroidsSpotted);
        Assert.Equal(0f, score.BaseKills);
        Assert.Equal(0f, score.BaseCaptures);
        Assert.Equal(0f, score.Repair);
        Assert.False(score.Win);
        Assert.False(score.Lose);
        Assert.False(score.CommandCredit);
        Assert.Equal(1.0f, score.RankRatio);
    }

    // ══ E-04 — win/loss eligibility gates ══

    /// <summary>Native ProcessGameOver (fsmission.cpp:3235-3239):
    /// bCount = TimePlayed &gt; 180 s AND !m_bDraw; WIN = (winning side OR
    /// allied) AND bCount AND TimePlayed &gt; GameDuration/2; LOSE = non-allied
    /// losing side AND bCount. The old port set Win from side equality alone.</summary>
    [Fact]
    public void Win_needs_180s_no_draw_and_more_than_half_the_game()
    {
        // A winner with under 180 s played earns NO win credit (the old port
        // credited every player on the winning side).
        var (win, lose) = Srv.GameOverEligibility(sideId: 1, winnerId: 1, allied: false,
            timePlayed: 179.9f, gameDurationSeconds: 10f, draw: false);
        Assert.False(win);
        Assert.False(lose);

        // Over 180 s but under half the (long) game duration: still no win.
        (win, lose) = Srv.GameOverEligibility(sideId: 1, winnerId: 1, allied: false,
            timePlayed: 200f, gameDurationSeconds: 500f, draw: false);
        Assert.False(win);

        // Over 180 s AND over half the duration: the win counts.
        (win, lose) = Srv.GameOverEligibility(sideId: 1, winnerId: 1, allied: false,
            timePlayed: 200f, gameDurationSeconds: 300f, draw: false);
        Assert.True(win);
        Assert.False(lose);
    }

    /// <summary>A draw (native m_bDraw = m_psideWon == NULL,
    /// fsmission.cpp:2695) zeroes BOTH flags for every player, however long
    /// they played.</summary>
    [Fact]
    public void Draw_zeroes_win_and_loss_for_everyone()
    {
        var (win, lose) = Srv.GameOverEligibility(sideId: 0, winnerId: GameOver.NA, allied: false,
            timePlayed: 5000f, gameDurationSeconds: 0f, draw: true);
        Assert.False(win);
        Assert.False(lose);
    }

    /// <summary>Loss needs a NON-allied losing-side player with bCount; an
    /// allied player on the losing side (the winner's alliance) earns neither
    /// flag, and a short-played loser earns no loss.</summary>
    [Fact]
    public void Loss_needs_non_allied_losing_side_and_180s()
    {
        var (win, lose) = Srv.GameOverEligibility(sideId: 0, winnerId: 1, allied: false,
            timePlayed: 300f, gameDurationSeconds: 100f, draw: false);
        Assert.False(win);
        Assert.True(lose);

        // Allied with the winner but on a different side: native's win branch
        // `(pside == m_psideWon || AlliedSides)` credits the allied side a win,
        // and the loss branch excludes allies — win, never lose.
        (win, lose) = Srv.GameOverEligibility(sideId: 0, winnerId: 1, allied: true,
            timePlayed: 300f, gameDurationSeconds: 100f, draw: false);
        Assert.True(win);
        Assert.False(lose);

        // Allied with the winner but short-played: no win either (bCount).
        (win, lose) = Srv.GameOverEligibility(sideId: 0, winnerId: 1, allied: true,
            timePlayed: 100f, gameDurationSeconds: 100f, draw: false);
        Assert.False(win);
        Assert.False(lose);

        // Under 180 s on the losing side: no loss.
        (win, lose) = Srv.GameOverEligibility(sideId: 0, winnerId: 1, allied: false,
            timePlayed: 100f, gameDurationSeconds: 100f, draw: false);
        Assert.False(win);
        Assert.False(lose);
    }
}