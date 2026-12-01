using Silk.NET.OpenXR;

namespace Allegiance.ClientCore.Vr;

public enum VrSessionAction
{
    None,
    Begin,
    End,
    TearDown,
}

/// <summary>What the head does to a local match when the headset takes the
/// session away or gives it back, so the sim never runs unseen.</summary>
public enum VrMatchAction
{
    None,
    Pause,
    Resume,
}

/// <summary>What the presenter does when the runtime reports a new session
/// state (OpenXR 1.0 section 9.3, the session lifecycle).</summary>
public static class VrSessionLifecycle
{
    public static VrSessionAction OnStateChanged(SessionState state) => state switch
    {
        SessionState.Ready => VrSessionAction.Begin,
        SessionState.Stopping => VrSessionAction.End,
        SessionState.Exiting or SessionState.LossPending => VrSessionAction.TearDown,
        _ => VrSessionAction.None,
    };

    /// <summary>The same states read as a focus change for the local match: the
    /// session is lost (<c>STOPPING</c>, <c>EXITING</c>, <c>LOSS_PENDING</c>) or
    /// given back (<c>READY</c>). These feed the P1116 pause latch
    /// (<c>Game1.NotifyPaused</c>/<c>NotifyResumed</c>) the Activity lifecycle
    /// uses, so a headset that stops showing the game pauses the skirmish exactly
    /// as the Home button does. <c>SYNCHRONIZED</c>/<c>VISIBLE</c>/<c>FOCUSED</c>
    /// follow <c>READY</c> and would otherwise resume twice; <c>IDLE</c> is before
    /// the runtime has anything to show.</summary>
    public static VrMatchAction OnFocus(SessionState state) => state switch
    {
        SessionState.Ready => VrMatchAction.Resume,
        SessionState.Stopping or SessionState.Exiting or SessionState.LossPending => VrMatchAction.Pause,
        _ => VrMatchAction.None,
    };
}
