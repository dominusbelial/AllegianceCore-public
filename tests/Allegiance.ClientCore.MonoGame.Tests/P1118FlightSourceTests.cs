using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1118 — a pad and tracked VR controllers in the same frames must not share one
/// <see cref="JoystickFlightController"/>: its throttle latch would see the pad's
/// axis set and the VR axis set alternately, so each source's baseline and
/// take-over test were taken against the other source's value.
///
/// <para>These tests drive the REAL composition
/// (<c>Game1.ApplyAnalogFlightSources</c>: pad fold, then the VR fold, in
/// production order) on a headless <see cref="Game1"/> with a synthetic connected
/// pad and a real <see cref="VrFrameSinkHost"/> whose sink carries the controller
/// state. Numbers recorded against the pre-fix code (one shared controller):</para>
/// <list type="bullet">
/// <item>throttle ramp 0.05..0.95 with the pad stick resting at 0.50 —
/// pad+VR <c>[0.05, 0.15, …]</c> vs VR alone <c>[-1.00, 0.15, …]</c> (the pad's
/// resting 0.50 became the VR latch's baseline, so the VR seized the throttle a
/// frame early);</item>
/// <item>pad stick 0 → 1.0 held with the controllers tracked but at rest —
/// <c>[-1.00, 0.00, 0.00, 0.00]</c> instead of the pad's <c>[-1.00, 1.00, 1.00, 1.00]</c>
/// (the VR's resting latch carried 0 and killed the pad throttle);</item>
/// <item>hand-off pad → controllers → pad — <c>[-1.00, 0.00, 0.00, 0.40, 0.40, 1.00, 1.00, 0.40, 0.80]</c>
/// (frame 2 lost to the resting VR latch; frame 8 jumped to the VR's stale 0.40
/// although the pad was held at 1.0).</item>
/// </list>
/// <para>After the fix (one controller per source + <see cref="FlightThrottleArbiter"/>)
/// the same sequences are the ones pinned below.</para>
/// </summary>
public sealed class P1118FlightSourceTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    // ── harness: a headless Game1, a synthetic pad, a real VR sink host ───────

    private sealed class Pacing : IVrPacingTarget
    {
        public bool FixedTimeStep { get; set; } = true;
        public TimeSpan InactiveSleep { get; set; } = TimeSpan.FromMilliseconds(20);
        public void DisableVsync() { }
    }

    private sealed class Sink : IVrFrameSink
    {
        public VrControllerState Controllers { get; set; } = VrControllerState.None;
        public bool Failed => false;
        public VrStereoFrame? BeginFrame() => null;
        public void SubmitFrame(int backBufferWidth, int backBufferHeight, VrEyeImages eyes) { }
        public void Dispose() { }
    }

    private sealed class Rig
    {
        public Game1 Game = null!;
        public Sink Sink = null!;
    }

    private static void Set(Game1 game, string name, object value) =>
        typeof(Game1).GetField(name, Private)!.SetValue(game, value);

    /// <summary>A game with every field the composition touches initialised. A
    /// headless host has no pad and no touch panel, so both are stubbed here: the
    /// pad comes from the synthetic <see cref="GamePadState"/> handed to the
    /// composition, the touch probe is answered "absent".</summary>
    private static Rig NewRig(bool vr)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        Set(game, "_gamePadFlight", new JoystickFlightController());
        Set(game, "_vrFlight", new JoystickFlightController());
        Set(game, "_throttleArbiter", new FlightThrottleArbiter());
        Set(game, "_groupFire", true);
        Set(game, "_selectedMount", 0);
        Set(game, "_throttle", -1f);
        Set(game, "_touchChecked", true);
        Set(game, "_touchEnabled", false);
        var sink = new Sink();
        if (vr)
        {
            var host = new VrFrameSinkHost(new Pacing(), _ => { });
            host.Attach(sink);
            Set(game, "_vrHost", host);
        }
        return new Rig { Game = game, Sink = sink };
    }

    private static FlightCommand Step(
        Rig rig, GamePadState? pad, bool composing = false, FlightCommand? basis = null) =>
        (FlightCommand)typeof(Game1).GetMethod("ApplyAnalogFlightSources", Private)!
            .Invoke(rig.Game, [basis ?? new FlightCommand(ControlData.Neutral, 0), composing, false, pad])!;

    /// <summary>A connected pad: only the left stick (throttle) is set.</summary>
    private static GamePadState Pad(float throttle) =>
        new(new Vector2(0f, throttle), Vector2.Zero, 0f, 0f, []);

    /// <summary>A connected pad with both sticks set (left Y = throttle, right = yaw/pitch).</summary>
    private static GamePadState Pad(float throttle, float yaw, float pitch) =>
        new(new Vector2(0f, throttle), new Vector2(yaw, pitch), 0f, 0f, []);

    private static VrControllerState Vr(
        float throttle, bool tracked = true, float yaw = 0f, float pitch = 0f,
        float strafe = 0f, bool select = false) =>
        new(Tracked: tracked, Throttle: throttle, Strafe: strafe, Pitch: pitch, Yaw: yaw,
            RollLeft: 0f, RollRight: 0f, Select: select, Missile: false, Afterburner: false,
            NextTarget: false, PreviousTarget: false, NearestTarget: false, Menu: false,
            Recenter: false, AimValid: false, AimOrigin: Vector3.Zero, AimDirection: -Vector3.UnitZ);

    private static float[] Throttles(IEnumerable<FlightCommand> frames) =>
        frames.Select(f => f.Controls.Throttle).ToArray();

    private static readonly float[] Ramp = [0.05f, 0.15f, 0.25f, 0.35f, 0.45f, 0.55f, 0.65f, 0.75f, 0.85f, 0.95f];

    // ── item 1: the same frames, pad + controllers, vs the controllers alone ──

    [Theory]
    [InlineData(0f)]     // pad stick idle
    [InlineData(0.5f)]   // pad stick held (moving) at half throttle
    [InlineData(-0.8f)]  // pad stick held in reverse
    public void PadAndControllersInTheSameFrames_MatchTheControllersAlone(float padThrottle)
    {
        var withPad = NewRig(vr: true);
        var vrOnly = NewRig(vr: true);
        var both = new List<FlightCommand>();
        var alone = new List<FlightCommand>();
        foreach (float throttle in Ramp)
        {
            withPad.Sink.Controllers = Vr(throttle);
            both.Add(Step(withPad, Pad(padThrottle)));
            vrOnly.Sink.Controllers = Vr(throttle);
            alone.Add(Step(vrOnly, null));
        }

        // The throttle follows the VR stick exactly as it does with no pad present:
        // the pad's latch no longer becomes the VR latch's baseline.
        Assert.Equal(Throttles(alone), Throttles(both));
        // The pad stick is still held, so once the VR owns the throttle the pad
        // cannot re-arm from it; the turn axes are untouched by either latch.
        Assert.Equal(alone.Select(f => f.Controls.Yaw), both.Select(f => f.Controls.Yaw));
        Assert.Equal(alone.Select(f => f.Controls.Pitch), both.Select(f => f.Controls.Pitch));
        Assert.Equal(alone.Select(f => f.Controls.Roll), both.Select(f => f.Controls.Roll));
    }

    [Fact]
    public void RestingTrackedControllers_DoNotTakeThePadThrottle()
    {
        var withVr = NewRig(vr: true);
        var padOnly = NewRig(vr: false);
        var both = new List<FlightCommand>();
        var alone = new List<FlightCommand>();
        // The pad stick comes up and stays up; the controllers are tracked but at rest.
        foreach (float throttle in new[] { 0f, 1f, 1f, 1f })
        {
            withVr.Sink.Controllers = Vr(0f);
            both.Add(Step(withVr, Pad(throttle)));
            alone.Add(Step(padOnly, Pad(throttle)));
        }

        Assert.Equal(new[] { -1f, 1f, 1f, 1f }, Throttles(both));
        Assert.Equal(Throttles(alone), Throttles(both));
        Assert.Equal(alone.Select(f => f.Controls), both.Select(f => f.Controls));
    }

    // ── item 2: the throttle hand-off between the two sources ────────────────

    [Fact]
    public void ThrottleHandsOffBetweenPadAndControllers_WithoutAStaleJump()
    {
        var rig = NewRig(vr: true);
        var throttle = new List<float>();

        float Frame(string label, GamePadState? pad, float vrThrottle, bool tracked = true)
        {
            rig.Sink.Controllers = Vr(vrThrottle, tracked);
            var value = Step(rig, pad).Controls.Throttle;
            throttle.Add(value);
            _ = label;
            return value;
        }

        Assert.Equal(-1f, Frame("pad at rest", Pad(0f), 0f));          // latch baseline, keys own it
        Assert.Equal(1f, Frame("pad up", Pad(1f), 0f));                // pad's latch takes the throttle
        Assert.Equal(1f, Frame("pad held", Pad(1f), 0f));              // resting controllers do not steal it
        Assert.Equal(0.4f, Frame("VR up", Pad(1f), 0.4f), 3);          // the VR stick moved: it owns it now
        Assert.Equal(0.4f, Frame("VR held", Pad(1f), 0.4f), 3);        // native latch passes the held value
        Assert.Equal(1f, Frame("controllers set down", Pad(1f), 0f, tracked: false)); // pad's LIVE value, same frame
        Assert.Equal(1f, Frame("pad still held", Pad(1f), 0f, tracked: false));
        Assert.Equal(1f, Frame("controllers back", Pad(1f), 0.4f));    // fresh baseline: no stale 0.40 jump
        Assert.Equal(0.8f, Frame("VR moved", Pad(1f), 0.8f), 3);       // moved again: the VR owns it

        // The whole sequence, pinned: the pre-fix run produced
        // [-1.00, 0.00, 0.00, 0.40, 0.40, 1.00, 1.00, 0.40, 0.80].
        Assert.Equal(new[] { -1f, 1f, 1f, 0.4f, 0.4f, 1f, 1f, 1f, 0.8f }, throttle.Select(v => MathF.Round(v, 3)));
    }

    [Fact]
    public void TheSourceThatMovedLastOwnsTheThrottle()
    {
        var rig = NewRig(vr: true);
        // Baseline frame, then the pad moves and takes it; the VR moves and takes it;
        // then the pad moves again and takes it back.
        rig.Sink.Controllers = Vr(0f);
        Assert.Equal(-1f, Step(rig, Pad(0f)).Controls.Throttle);       // pad's latch baseline
        Assert.Equal(1f, Step(rig, Pad(1f)).Controls.Throttle);        // pad moved: pad owns it
        rig.Sink.Controllers = Vr(0.6f);
        Assert.Equal(0.6f, Step(rig, Pad(1f)).Controls.Throttle, 3);   // VR moved: VR owns it
        Assert.Equal(0.6f, Step(rig, Pad(1f)).Controls.Throttle, 3);   // pad held, VR resting: VR keeps it
        Assert.Equal(0.8f, Step(rig, Pad(0.8f)).Controls.Throttle, 3); // pad moved 0.2: back to the pad
    }

    [Fact]
    public void AGentlePushStillReclaimsTheThrottle()
    {
        // Frame-rate independence: reclaiming is measured from where the abandoned
        // stick was left, not as a per-frame delta (a slow push would never exceed
        // the dead zone in one frame at a high headset refresh rate).
        var rig = NewRig(vr: true);
        rig.Sink.Controllers = Vr(0f);
        Assert.Equal(-1f, Step(rig, Pad(0f)).Controls.Throttle);       // baseline (keys own it)
        Assert.Equal(1f, Step(rig, Pad(1f)).Controls.Throttle);        // pad owns it at 1.0
        rig.Sink.Controllers = Vr(0.6f);
        Assert.Equal(0.6f, Step(rig, Pad(1f)).Controls.Throttle, 3);   // the VR took it (anchored at 1.0)
        // The player eases the pad stick down in small steps (0.05, 0.03, 0.07).
        Assert.Equal(0.6f, Step(rig, Pad(0.95f)).Controls.Throttle, 3); // 0.05 from the anchor: still the VR's
        Assert.Equal(0.6f, Step(rig, Pad(0.92f)).Controls.Throttle, 3); // 0.08: not past the dead zone yet
        Assert.Equal(0.85f, Step(rig, Pad(0.85f)).Controls.Throttle, 3); // 0.15: the pad takes it back
    }

    // ── P1120: a brief tracking loss must not take the throttle away ─────────

    /// <summary>
    /// P1120 — the Quest aim pose drops for a frame or a few during ordinary play
    /// (controller occluded, out of the tracking volume). A blip must not hand the
    /// throttle to the keyboard nor reset the VR latch's engagement: the throttle
    /// comes back at the stick's own value the frame tracking does. Only the lost
    /// frames show the keyboard value, exactly as before P1118 — and the same holds
    /// with a pad connected that is idle and has never moved its throttle.
    /// </summary>
    [Theory]
    [InlineData(1, false)]   // VR only, one lost frame
    [InlineData(3, false)]   // VR only, a few lost frames
    [InlineData(1, true)]    // the same with an idle connected pad
    [InlineData(3, true)]
    public void BriefTrackingLoss_KeepsTheThrottle(int lostFrames, bool idlePad)
    {
        var rig = NewRig(vr: true);
        GamePadState? pad = idlePad ? Pad(0f) : null;
        var throttle = new List<float>();

        void Frame(float vrThrottle, bool tracked = true)
        {
            rig.Sink.Controllers = Vr(vrThrottle, tracked);
            throttle.Add(Step(rig, pad).Controls.Throttle);
        }

        Frame(0f);                       // latch baseline: the keys own the throttle
        Frame(0.8f);                     // the VR stick moved: the VR owns it
        Frame(0.8f);                     // held
        for (int i = 0; i < lostFrames; i++)
            Frame(0.8f, tracked: false); // tracking lost: only these frames fall back
        Frame(0.8f);                     // tracking back at the same stick position
        Frame(0.8f);
        Frame(0.8f);

        var expected = new List<float> { -1f, 0.8f, 0.8f };
        for (int i = 0; i < lostFrames; i++) expected.Add(-1f);
        expected.AddRange([0.8f, 0.8f, 0.8f]);
        Assert.Equal(expected, throttle.Select(v => MathF.Round(v, 3)));
    }

    // ── item 3: pad-only, VR-only, keyboard-only unchanged ───────────────────

    [Fact]
    public void PadOnly_PinnedSequence()
    {
        var rig = NewRig(vr: false);
        var frames = new List<FlightCommand>();
        // Stick up (latch takes over on the second sample), held, back to rest, reverse.
        foreach (float throttle in new[] { 0f, 1f, 1f, 0f, -1f, -1f })
            frames.Add(Step(rig, Pad(throttle)));
        Assert.Equal(new[] { -1f, 1f, 1f, 0f, -1f, -1f }, Throttles(frames));
        // Dead zone / rescale still native's (MapJoystick: (1-0.1)/(0.1-1) = -1 for a
        // full deflection in, +0.555... for 0.6 out) and the right stick still
        // overrides the turn axes only past the dead zone.
        var yaw = Step(rig, Pad(0f, 0.6f, 0f));
        Assert.Equal(-0.5555556f, yaw.Controls.Yaw, 4);
        Assert.Equal(0f, Step(rig, Pad(0f, 0.05f, 0f)).Controls.Yaw);
    }

    [Fact]
    public void VrOnly_PinnedSequence()
    {
        var rig = NewRig(vr: true);
        var frames = new List<FlightCommand>();
        foreach (float throttle in new[] { 0f, 1f, 1f, 0f })
        {
            rig.Sink.Controllers = Vr(throttle);
            frames.Add(Step(rig, null));
        }
        Assert.Equal(new[] { -1f, 1f, 1f, 0f }, Throttles(frames));
        // Turn axes and the held fire bit are unchanged by the split.
        rig.Sink.Controllers = Vr(0f, yaw: -0.6f, pitch: 0.6f, strafe: 0.7f, select: true);
        var frame = Step(rig, null);
        Assert.Equal(0.5555556f, frame.Controls.Yaw, 4);
        Assert.Equal(FlightInput.FireContribution(true, true, 0), frame.StateM & FlightInput.FireContribution(true, true, 0));
        Assert.Equal(ShipControlState.RightButton, frame.StateM & ShipControlState.RightButton);
    }

    [Fact]
    public void KeyboardOnly_IsUntouchedWithNoSources()
    {
        // No sink at all (flat desktop): the command comes back byte-identical.
        var flat = NewRig(vr: false);
        var command = new FlightCommand(new ControlData(-0.3f, 0.2f, 0f, 0.66f), ShipControlState.LeftButton);
        Assert.Equal(command, Step(flat, null, basis: command));
        // A VR session whose controllers are not tracked contributes nothing.
        var vr = NewRig(vr: true);
        vr.Sink.Controllers = Vr(1f, tracked: false);
        Assert.Equal(command, Step(vr, null, basis: command));
    }

    [Fact]
    public void Composing_StillSkipsEveryAnalogSource()
    {
        var rig = NewRig(vr: true);
        rig.Sink.Controllers = Vr(1f);
        var command = new FlightCommand(new ControlData(-0.3f, 0.2f, 0f, 0.66f), ShipControlState.LeftButton);
        Assert.Equal(command, Step(rig, Pad(1f), composing: true, basis: command));
        // ... and the frame after typing still flies on the pad (the skipped composer
        // frame leaves the pad's latch without a baseline, exactly as before P1118).
        Assert.Equal(-1f, Step(rig, Pad(0f)).Controls.Throttle);
        Assert.Equal(1f, Step(rig, Pad(1f)).Controls.Throttle);
    }

    [Fact]
    public void TurnAxes_PrecedenceIsUnchanged()
    {
        // VR stick inside its dead zone: the pad's stick still flies the turn axes.
        // (Pad right stick X 0.6 → MapJoystick → -0.5556; VR yaw -0.6 would be +0.5556.)
        var rig = NewRig(vr: true);
        rig.Sink.Controllers = Vr(0f, yaw: 0.05f);
        Assert.Equal(-0.5555556f, Step(rig, Pad(0f, 0.6f, 0f)).Controls.Yaw, 4);
        // VR stick past the dead zone: the controllers win the turn axes over the pad.
        rig.Sink.Controllers = Vr(0f, yaw: -0.6f);
        Assert.Equal(0.5555556f, Step(rig, Pad(0f, 0.6f, 0f)).Controls.Yaw, 4);
    }

    // ── the latch signal the arbiter reads ───────────────────────────────────

    [Fact]
    public void ThrottleMoved_IsTheNativeTakeOverEdge()
    {
        var flight = new JoystickFlightController();
        // First sample is only the baseline (native bInitTrekThrottle, WinTrek.cpp:10860-10864).
        Assert.False(flight.Update(new JoystickAxes(0f, 0f, 0f, 0.5f)).ThrottleMoved);
        Assert.Null(flight.Update(new JoystickAxes(0f, 0f, 0f, 0.5f)).ThrottleOverride);
        Assert.False(flight.Update(new JoystickAxes(0f, 0f, 0f, 0.55f)).ThrottleMoved); // inside the dead zone
        Assert.True(flight.Update(new JoystickAxes(0f, 0f, 0f, 0.65f)).ThrottleMoved);  // past it: takes over
        Assert.False(flight.Update(new JoystickAxes(0f, 0f, 0f, 0.65f)).ThrottleMoved); // held: no new take-over
        // The latch is still native's: engaged sources pass their live value.
        Assert.Equal(0.65f, flight.Update(new JoystickAxes(0f, 0f, 0f, 0.65f)).ThrottleOverride!.Value, 3);
    }
}
