namespace Allegiance.ClientCore.Vr;

/// <summary>The steps the head takes, in order, when the immersive activity is
/// torn down for good on a normal exit (P1122b).</summary>
public enum VrFallbackStep
{
    /// <summary>Cancel MonoGame's frame loop (<c>MonoGameAndroidGameView.Stop</c>).</summary>
    StopGameLoop,

    /// <summary>Dispose the game (indirectly: <c>AndroidGameActivity.OnDestroy</c> does it too).</summary>
    DisposeGame,
}

/// <summary>
/// P1122b — the fall-back decision, its log wording and its idempotence, kept out
/// of the activity so the fast tier can prove it without an Android SDK or a
/// headset.
///
/// <para><b>Decision (option A, Domingo 2026-12-02).</b> Every presenter failure
/// runs the game flat in the activity that reported it. A start failure never
/// starts <c>MainActivity</c>, never finishes the immersive activity and never
/// stops the frame loop; a session lost after frames were shown keeps its P1117
/// behaviour, which is the same. One activity, one <c>Game</c>, one process:
/// P1122's switch briefly gave the process two <c>Game</c>s, and MonoGame keeps
/// process-wide static state that assumes one (<c>Game.Instance</c>,
/// <c>Threading</c>) — the frame still queued for the first view then crashed
/// the second <c>Game</c>.</para>
///
/// <para><b>Flat pacing.</b> Nothing here restores the flat pacing: the game's
/// <c>VrFrameSinkHost</c> drops a failed sink on the next frame and puts back the
/// fixed time step and inactive sleep it saved at attach
/// (<c>Game/Vr/VrFrameSinkHost.cs</c>, <c>Drop</c>). The reporter must not
/// duplicate that.</para>
/// </summary>
public static class VrFallback
{
    /// <summary>The line the head logs when the presenter reports a failure. Both
    /// cases keep the game running flat in this activity; the flag only chooses
    /// the wording (a lost session versus a failed start).</summary>
    public static string LogLine(bool sessionStarted, string reason) => sessionStarted
        ? $"[android] OpenXR session lost after it started: {reason}; running flat in this activity"
        : $"[android] OpenXR start failed before the first frame: {reason}; running flat in this activity";

    /// <summary>Normal-exit teardown: the loop stops before anything disposes the
    /// game (P1122's crash ordering, kept for <c>OnDestroy</c> only).</summary>
    public static IReadOnlyList<VrFallbackStep> Shutdown { get; } =
        new[] { VrFallbackStep.StopGameLoop, VrFallbackStep.DisposeGame };
}

/// <summary>
/// P1122b — reports a presenter failure exactly once. OpenXR can raise
/// <c>Unavailable</c> more than once (a second event, a teardown that fails
/// again), and every report after the first must be a no-op so the log and the
/// state stay single. Called from the UI thread only (<c>RunOnUiThread</c>).
/// </summary>
public sealed class VrFallbackReporter
{
    private bool _reported;

    /// <summary>True the first time, with the log line for the failure; false
    /// afterwards, with an empty line.</summary>
    public bool TryReport(bool sessionStarted, string reason, out string line)
    {
        if (_reported)
        {
            line = string.Empty;
            return false;
        }
        _reported = true;
        line = VrFallback.LogLine(sessionStarted, reason);
        return true;
    }
}
