namespace Allegiance.SinglePlayer;

/// <summary>What a background/foreground/destroy lifecycle event does to a match.</summary>
public enum SkirmishLifecycleAction { None, Pause, Resume, Stop }

/// <summary>
/// P1116 (item 4) — the pure lifecycle rule for a local skirmish.
/// <para>
/// A <b>local</b> match owns its server in this process: its loopback session
/// must NOT be closed when the app is backgrounded (a headset comes off, the
/// home button is pressed), because the whole match — server, bots, seat — lives
/// behind that socket. Instead the sim and the bot driver are paused, and the
/// foreground resumes them. Destroying the activity stops the match cleanly
/// (host disposed, bot loops joined, listening port released).
/// </para>
/// <para>
/// A LAN/internet match cannot be paused (<c>SkirmishHost.SetPausedAsync</c>
/// refuses it: remote humans are on the wire), so the lifecycle leaves it to the
/// existing P499 background rule (close the wire session cleanly before the
/// process may be frozen).
/// </para>
/// This is MonoGame-free so both rules are unit-tested.
/// </summary>
public static class SkirmishLifecycleModel
{
    /// <summary>The app went to the background (headset off / home button).</summary>
    public static SkirmishLifecycleAction OnBackgrounded(bool localMatch, bool paused) =>
        !localMatch ? SkirmishLifecycleAction.None
        : paused ? SkirmishLifecycleAction.None
        : SkirmishLifecycleAction.Pause;

    /// <summary>The app returned to the foreground.</summary>
    public static SkirmishLifecycleAction OnForegrounded(bool localMatch, bool paused) =>
        localMatch && paused ? SkirmishLifecycleAction.Resume : SkirmishLifecycleAction.None;

    /// <summary>The activity is being destroyed.</summary>
    public static SkirmishLifecycleAction OnDestroyed(bool localMatch) =>
        localMatch ? SkirmishLifecycleAction.Stop : SkirmishLifecycleAction.None;
}
