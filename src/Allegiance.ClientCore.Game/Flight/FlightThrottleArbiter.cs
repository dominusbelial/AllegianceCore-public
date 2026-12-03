namespace Allegiance.ClientCore.MonoGame.Flight;

/// <summary>The analog source whose throttle latch may drive the throttle this
/// frame (P1118).</summary>
public enum FlightThrottleSource
{
    /// <summary>Nobody: the keyboard/P445 throttle axis (<c>_throttle</c>) owns it.</summary>
    None,
    /// <summary>The pad/touch latch (they share one <see cref="JoystickFlightController"/>).</summary>
    Pad,
    /// <summary>The VR controller's own latch.</summary>
    Vr,
}

/// <summary>
/// P1118 — who owns the throttle when a pad/touch latch and a VR latch are both
/// live in the same frame.
///
/// <para>Native has one analog device, so its ownership is one flag:
/// <c>trekClient.joyThrottle</c> is set when the stick's throttle axis moves past
/// the dead zone (<c>WinTrek/WinTrek.cpp:10855-10882</c> — the
/// <c>fabs(jsValues[c_axisThrottle] - fOldJoyThrottle) &gt; g_fJoystickDeadZone</c>
/// test at <c>:10866-10869</c>) and cleared only when a keyboard throttle command
/// takes over (<c>:10923-10960</c>, and the autopilot/`GetThrottle` path at
/// <c>:10970-10975</c>). Nothing in native clears it because a device sample went
/// missing (<c>:10978-10985</c> merely keeps the latched value current while
/// <c>joyThrottle</c> is set). With two analog devices the same rule generalises
/// to "the source whose throttle the player moved last owns it": each source keeps
/// native's latch in its own <see cref="JoystickFlightController"/> and only the
/// owner's latched value is folded into the command, so the other source can never
/// impose a stale latched value.</para>
///
/// <para><b>How a source takes the throttle.</b> The native take-over edge
/// (<paramref name="throttleMoved"/> from <see cref="JoystickFlightResult"/>)
/// always takes it, and a source that has flown before can take it back by
/// moving its throttle axis more than the dead zone <em>away from where the axis
/// was when the other source took over</em> (<see cref="Hand"/> anchors the losing
/// source's value). That second test is deliberately not a frame-to-frame delta:
/// a gentle stick push must reclaim the throttle the same way at 60 and 144 Hz,
/// and the anchor is exactly the position the player left the abandoned stick at.
/// The latch math itself never changes — this only decides whose latched value is
/// folded in.</para>
///
/// <para><b>When a source goes away.</b> <see cref="Sync"/> hands the throttle to
/// the other present source (or to the keyboard) when the owner is truly gone —
/// its device disappeared, or (pad/touch) it is no longer there — so it never
/// stays with an absent device. P1120: a source that is merely <em>not reporting
/// this frame</em> while another source still has to actually take the throttle
/// keeps ownership: the VR aim pose can drop for a frame or a few on a Quest
/// (controller occluded, leaving the tracking volume) and that alone must not hand
/// the throttle to the keyboard or reset the VR latch's engagement, or the throttle
/// would never come back without a stick move past the dead zone from where it was
/// left. Only a source that has a throttled latch of its own to fly with (the pad
/// holding its stick) takes the throttle over on such a frame.</para>
/// </summary>
public sealed class FlightThrottleArbiter
{
    private const float AnchorNone = float.NaN;

    private float _padValue, _vrValue;
    private float _padAnchor = AnchorNone, _vrAnchor = AnchorNone;

    /// <summary>The pad/touch latch had a live latched throttle the last time it
    /// was folded, i.e. the player is flying on that device and can take the
    /// throttle over with its own value (P1120).</summary>
    private bool _padOffersThrottle;

    /// <summary>The current owner, <see cref="FlightThrottleSource.None"/> until a
    /// source's throttle axis first moves past the dead zone.</summary>
    public FlightThrottleSource Owner { get; private set; } = FlightThrottleSource.None;

    /// <summary>The pad/touch latch may drive the throttle this frame.</summary>
    public bool PadOwns => Owner == FlightThrottleSource.Pad;

    /// <summary>The VR latch may drive the throttle this frame.</summary>
    public bool VrOwns => Owner == FlightThrottleSource.Vr;

    /// <summary>
    /// The pad/touch source reports this frame's throttle axis, its latched
    /// override (null until its latch engages) and whether its latch took over (the
    /// native edge). Takes the throttle from the VR when either says the player just
    /// moved it.
    /// </summary>
    public void NotePad(float throttle, float? latchedOverride, bool throttleMoved)
    {
        _padValue = throttle;
        _padOffersThrottle = latchedOverride is not null;
        if (Owner == FlightThrottleSource.Pad) { _padAnchor = AnchorNone; return; }
        if (throttleMoved || Drifted(_padAnchor, throttle)) Hand(FlightThrottleSource.Pad);
    }

    /// <summary>The VR source reports the same two things for its own latch.</summary>
    public void NoteVr(float throttle, bool throttleMoved)
    {
        _vrValue = throttle;
        if (Owner == FlightThrottleSource.Vr) { _vrAnchor = AnchorNone; return; }
        if (throttleMoved || Drifted(_vrAnchor, throttle)) Hand(FlightThrottleSource.Vr);
    }

    /// <summary>
    /// Hand the throttle on when the owner is gone this frame, so it never stays
    /// with an absent source or a stale latch. Called once per frame, before the
    /// sources fold.
    /// </summary>
    /// <param name="padPresent">A pad or touch panel is there this frame.</param>
    /// <param name="vrPresent">The VR device is there (its frame sink is attached),
    /// whether or not its controllers are tracked this frame.</param>
    /// <param name="vrTracked">The VR controllers are contributing axes this frame
    /// (their aim pose is valid, <c>OpenXrActionSet.cs</c> <c>Tracked</c>).</param>
    /// <remarks>
    /// P1120: <paramref name="vrTracked"/> false alone does not release the VR
    /// latch — a tracking blip leaves the player's throttle untouched. The VR hands
    /// the throttle on when the device itself goes away, or when the pad/touch latch
    /// is being flown (<see cref="_padOffersThrottle"/>, noted the frame before, and
    /// the pad fold's own edge takes over within the same frame when the stick is
    /// moving) — the controllers were set down while the pad is in use (P1118's
    /// guarantee). Nothing else moves ownership.
    /// </remarks>
    public void Sync(bool padPresent, bool vrPresent, bool vrTracked)
    {
        if (Owner == FlightThrottleSource.Pad && !padPresent)
        {
            Hand(vrTracked ? FlightThrottleSource.Vr : FlightThrottleSource.None);
        }
        else if (Owner == FlightThrottleSource.Vr &&
                 (!vrPresent || (!vrTracked && padPresent && _padOffersThrottle)))
        {
            Hand(padPresent && _padOffersThrottle ? FlightThrottleSource.Pad : FlightThrottleSource.None);
        }
    }

    /// <summary>Back to the keyboard owning the throttle.</summary>
    public void Reset()
    {
        Owner = FlightThrottleSource.None;
        _padAnchor = _vrAnchor = AnchorNone;
        _padOffersThrottle = false;
    }

    /// <summary>Give the throttle to <paramref name="to"/>, anchoring the source
    /// that lost it at its current stick position so it can take it back by moving.</summary>
    private void Hand(FlightThrottleSource to)
    {
        if (Owner == FlightThrottleSource.Pad) _padAnchor = _padValue;
        else if (Owner == FlightThrottleSource.Vr) _vrAnchor = _vrValue;
        Owner = to;
    }

    private static bool Drifted(float anchor, float throttle) =>
        !float.IsNaN(anchor) && MathF.Abs(throttle - anchor) > JoystickFlightController.DeadZone;
}
