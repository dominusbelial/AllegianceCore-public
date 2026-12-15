using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1146 A-01c — native's <c>bThrottleChange</c> for the keyboard sources is NOT a
/// value comparison: every writer branch sets it unconditionally when it runs, so
/// pressing Full while the throttle already sits at +1, Zero while it is already
/// -1, an Up step while it is already at +1, or holding TK_MatchSpeed at the value
/// the axis already holds still disengages the autopilot.
///
/// <para>Native (WinTrek/WinTrek.cpp): the presets TK_ThrottleZero/33/66/Full set
/// <c>bThrottleChange = true</c> on every sampled frame the key is down
/// (<c>IsTrekKeyDown</c>, <c>:10939-10961</c>); the held TK_MatchSpeed key does the
/// same whenever it has a current target (<c>:10881</c> <c>newButton6</c>,
/// <c>:10966-10975</c>); TK_ThrottleUp/Down set it on every step they apply
/// (<c>:10917-10936</c>, gated by <c>bHandleThrottle</c> <c>:8180</c> and the wheel
/// delay <c>:8246-8253</c>). <c>SenseJoystick</c> returns the flag (<c>:11015</c>)
/// and the caller seeds <c>bControlsInUse</c> with it (<c>:8253</c>), disengaging at
/// <c>:8302-8317</c>. Only the analogue stick keeps an EDGE (the axis moved past
/// <c>g_fJoystickDeadZone</c>, <c>:10862-10869</c>) — P1145 behaviour, unchanged.</para>
///
/// <para>The port's pure seam is <see cref="FlightInput.ThrottleChange"/> over the
/// per-frame <see cref="FlightInput.ThrottleWriter"/> set; each host ORs its bit in
/// at the writer site (<c>Game1.FlightInput.cs</c> desktop, browser
/// <c>Game1.Flight.cs</c> / <c>Game1.KeyboardActions.cs</c>, pad
/// <c>Game1.GamePadFlight.cs</c>, touch <c>Game1.Touch.cs</c>). The old value-compare
/// rule (<c>previous != current</c>) reported NO change in exactly the rows below —
/// each of those rows asserts the writer bit AND the fact that the axis value is
/// unchanged, so the test would fail against the pre-P1146 rule.</para>
/// </summary>
public sealed class P1146AutopilotThrottleWriterTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    // ── the pure frame rule ─────────────────────────────────────────────────

    /// <summary>Any writer bit is native's unconditionally-set
    /// <c>bThrottleChange</c>; a frame with no writer and no take-over edge is not
    /// a change.</summary>
    [Theory]
    [InlineData(FlightInput.ThrottleWriter.None, false, false)]
    [InlineData(FlightInput.ThrottleWriter.Step, false, true)]
    [InlineData(FlightInput.ThrottleWriter.Preset, false, true)]
    [InlineData(FlightInput.ThrottleWriter.MatchSpeed, false, true)]
    [InlineData(FlightInput.ThrottleWriter.Step | FlightInput.ThrottleWriter.Preset, false, true)]
    [InlineData(FlightInput.ThrottleWriter.None, true, true)]   // analogue take-over edge (P1145)
    [InlineData(FlightInput.ThrottleWriter.Preset, true, true)]
    public void ThrottleChange_is_the_writer_set_or_the_analogue_takeover(
        FlightInput.ThrottleWriter writers, bool analogTookOver, bool expected)
        => Assert.Equal(expected, FlightInput.ThrottleChange(writers, analogTookOver));

    // ── item 6: the rows the value comparison missed ────────────────────────

    /// <summary>Full pressed at full / Zero at -1 / 33 at -0.3 / 66 at +0.3: the
    /// axis value does not move (the old <c>previous != current</c> rule saw no
    /// change), yet the preset is a native LEVEL — it counts on every held frame
    /// (<c>WinTrek.cpp:10939-10961</c>).</summary>
    [Theory]
    [InlineData(FlightInput.ThrottlePreset.Full, 1f)]
    [InlineData(FlightInput.ThrottlePreset.Zero, -1f)]
    [InlineData(FlightInput.ThrottlePreset.ThirtyThree, -0.3f)]
    [InlineData(FlightInput.ThrottlePreset.SixtySix, 0.3f)]
    public void Preset_pressed_at_the_value_already_held_still_disengages(
        FlightInput.ThrottlePreset preset, float throttleAlreadyThere)
    {
        // The write is a no-op on the axis — exactly the case the value compare
        // could not see (P1145's rule: analogTookOver || current != previous).
        Assert.Equal(throttleAlreadyThere, FlightInput.PresetValue(preset));

        var writers = FlightInput.ThrottleWriter.Preset;
        bool throttleChanged = FlightInput.ThrottleChange(writers);
        Assert.True(throttleChanged, "a preset press is native's unconditional bThrottleChange");
        var input = FlightInputState.None with { Throttle = throttleAlreadyThere, ThrottleChanged = throttleChanged };
        Assert.True(input.DisengagesAutopilot(), "the preset press must dump a running autopilot");
    }

    /// <summary>Up at +1 / Down at -1: the step saturates (<c>StepThrottleUp(1) == 1</c>,
    /// <c>WinTrek.cpp:10917-10925</c>) so the value cannot move, but native still sets
    /// <c>bThrottleChange</c> in the branch it takes — the port counts the frames it
    /// actually steps.</summary>
    [Theory]
    [InlineData(1f, true)]
    [InlineData(-1f, false)]
    public void Saturated_step_still_disengages(float throttleAlreadyThere, bool up)
    {
        float after = up ? FlightInput.StepThrottleUp(throttleAlreadyThere)
                         : FlightInput.StepThrottleDown(throttleAlreadyThere);
        Assert.Equal(throttleAlreadyThere, after);   // the step cannot move the axis

        var writers = FlightInput.ThrottleWriter.Step;  // the frame the port stepped
        Assert.True(FlightInput.ThrottleChange(writers));
        Assert.True((FlightInputState.None with { Throttle = after, ThrottleChanged = true }).DisengagesAutopilot());
    }

    /// <summary>MatchSpeed held with the throttle already at the matched value: native
    /// re-derives the axis and sets <c>bThrottleChange</c> every frame the key is held
    /// with a target (<c>:10966-10975</c>), so it disengages EVERY frame — not only on
    /// the frame the value happened to move.</summary>
    [Fact]
    public void MatchSpeed_held_with_an_equal_value_disengages_every_frame()
    {
        const float myMaxSpeed = 100f;
        float targetSpeed = 50f;
        float matched = FlightInput.MatchSpeedThrottle(targetSpeed, myMaxSpeed);
        float throttleAlreadyThere = matched;
        Assert.Equal(throttleAlreadyThere, matched);  // nothing for the value compare to see

        for (int frame = 0; frame < 5; frame++)
        {
            bool throttleChanged = FlightInput.ThrottleChange(FlightInput.ThrottleWriter.MatchSpeed);
            Assert.True(throttleChanged, $"frame {frame}: the held key is native's LEVEL");
            var input = FlightInputState.None with { Throttle = throttleAlreadyThere, ThrottleChanged = throttleChanged };
            Assert.True(input.DisengagesAutopilot(), $"frame {frame}: match speed must keep dumping the autopilot");
        }
    }

    /// <summary>A preset key held across frames keeps disengaging: the flag is the
    /// LEVEL <c>IsTrekKeyDown(TK_Throttle*)</c> (<c>:10939-10961</c>), not the press
    /// edge the port's WRITE uses (the write itself is unchanged, P445).</summary>
    [Fact]
    public void Held_preset_keeps_disengaging_on_every_frame_held()
    {
        float throttle = FlightInput.PresetValue(FlightInput.ThrottlePreset.Full);
        float writtenOnFirstFrame = throttle;
        for (int frame = 0; frame < 5; frame++)
        {
            // The write is edge-triggered in the host, so it only runs on frame 0; the
            // disengage flag counts the held key on all five frames.
            Assert.Equal(writtenOnFirstFrame, throttle);
            Assert.True(FlightInput.ThrottleChange(FlightInput.ThrottleWriter.Preset), $"frame {frame}");
        }
    }

    /// <summary>A resting axis with no key is NOT pilot input: no writer fired, so
    /// native's <c>bThrottleChange</c> is false and the autopilot stays engaged (the
    /// value alone means nothing — P1145 kept this and P1146 must not regress it).
    /// This covers the autopilot plan's own throttle and a value left from an earlier
    /// frame.</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    [InlineData(0.5f)]
    [InlineData(0f)]
    public void Resting_axis_with_no_writer_does_not_disengage(float restingThrottle)
    {
        Assert.False(FlightInput.ThrottleChange(FlightInput.ThrottleWriter.None));
        var input = FlightInputState.None with { Throttle = restingThrottle };
        Assert.False(input.DisengagesAutopilot(), "a resting axis is not manual input");
    }

    // ── item 5: the reset paths are not writers ─────────────────────────────

    private static string RepoRoot()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "src", "Allegiance.ClientCore.Game")))
            root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("Repository not found");
        return root;
    }

    private static IEnumerable<string> SourceFiles(string relativeDir) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), relativeDir), "*.cs", SearchOption.AllDirectories);

    /// <summary>The per-frame writer set is touched by exactly the five host files
    /// that own a throttle writer (or declare the field). Everything else — the
    /// hangar / launch / training / pane / loadout / proof resets to the default
    /// throttle, the autopilot plan's own throttle and the composing-chat frames
    /// (flight focus removed, <c>WinTrek.cpp:9441-9446</c>) — must NOT set a
    /// writer: native sets <c>bThrottleChange</c> only in SenseJoystick's pilot
    /// branches (<c>:10917-10975</c>), never for a programmatic default.</summary>
    [Fact]
    public void Only_the_pilot_writer_sites_touch_the_throttle_writer_set()
    {
        var expected = new HashSet<string>(StringComparer.Ordinal)
        {
            Path.Combine("src", "Allegiance.ClientCore.Game", "Game1.GamePadFlight.cs"),   // field + shoulder steps
            Path.Combine("src", "Allegiance.ClientCore.Game", "Game1.FlightInput.cs"),    // keys, wheel, match speed, frame reset/consume
            Path.Combine("src", "Allegiance.ClientCore.Game", "Game1.Touch.cs"),          // touch steps
            Path.Combine("src", "Allegiance.ClientCore.Game.Browser", "Game1.Flight.cs"),          // browser keys, reset/consume
            Path.Combine("src", "Allegiance.ClientCore.Game.Browser", "Game1.KeyboardActions.cs"), // browser match speed, 33/66
        };

        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (string dir in new[] { Path.Combine("src", "Allegiance.ClientCore.Game"), Path.Combine("src", "Allegiance.ClientCore.Game.Browser") })
            foreach (string path in SourceFiles(dir))
                if (File.ReadAllText(path).Contains("_throttleWriters", StringComparison.Ordinal))
                    actual.Add(Path.GetRelativePath(RepoRoot(), path));

        Assert.Equal(expected.OrderBy(x => x, StringComparer.Ordinal),
                     actual.OrderBy(x => x, StringComparer.Ordinal));
    }

    /// <summary>The reset paths named by the brief really do write the axis (so the
    /// guard above is meaningful) and none of them is a throttle writer.</summary>
    [Theory]
    [InlineData("src/Allegiance.ClientCore.Game/Game1.Hangar.cs")]
    [InlineData("src/Allegiance.ClientCore.Game/Game1.Panes.cs")]
    [InlineData("src/Allegiance.ClientCore.Game/Game1.Training.cs")]
    [InlineData("src/Allegiance.ClientCore.Game/Game1.LoadoutV2Input.cs")]
    [InlineData("src/Allegiance.ClientCore.Game/Game1.AutoProof.cs")]
    [InlineData("src/Allegiance.ClientCore.Game/Game1.FlightProof.cs")]
    [InlineData("src/Allegiance.ClientCore.Game/Game1.ChatSubjectProof.cs")]
    public void Reset_and_proof_paths_write_the_axis_without_a_writer_flag(string relative)
    {
        string text = File.ReadAllText(Path.Combine(RepoRoot(), relative));
        Assert.Contains("_throttle =", text, StringComparison.Ordinal);
        Assert.DoesNotContain("_throttleWriters", text, StringComparison.Ordinal);
    }

    // ── host level: the pad shoulder step through the real composition ──────

    /// <summary>
    /// Drives the production composition (<c>Game1.ApplyAnalogFlightSources</c> →
    /// pad fold) on a headless <see cref="Game1"/> (the P1118 harness), the same
    /// way <c>P1118FlightSourceTests</c> does: a synthetic connected pad whose RB
    /// shoulder steps the throttle. At +1 the step saturates (the value does not
    /// move) yet the writer flag fires — the host-side proof of "Full pressed at
    /// full", and of the port counting only the frames it actually steps.
    /// </summary>
    private sealed class Rig
    {
        public Game1 Game = null!;
    }

    private static Rig NewRig(float throttle)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        Set(game, "_gamePadFlight", new JoystickFlightController());
        Set(game, "_vrFlight", new JoystickFlightController());
        Set(game, "_throttleArbiter", new FlightThrottleArbiter());
        Set(game, "_groupFire", true);
        Set(game, "_selectedMount", 0);
        Set(game, "_throttle", throttle);
        Set(game, "_touchChecked", true);
        Set(game, "_touchEnabled", false);
        return new Rig { Game = game };
    }

    private static void Set(Game1 game, string name, object value) =>
        typeof(Game1).GetField(name, Private)!.SetValue(game, value);

    private static FlightInput.ThrottleWriter Writers(Game1 game) =>
        (FlightInput.ThrottleWriter)typeof(Game1).GetField("_throttleWriters", Private)!.GetValue(game)!;

    /// <summary>The pilot throttle axis the frame's shoulder step wrote.</summary>
    private static float Axis(Game1 game) =>
        (float)typeof(Game1).GetField("_throttle", Private)!.GetValue(game)!;

    /// <summary>One frame of the real analog composition; the caller owns the
    /// per-frame reset the production <c>UpdateFlying</c> does before the writers
    /// run (<c>_throttleWriters = None</c>).</summary>
    private static FlightCommand Step(Rig rig, GamePadState pad)
    {
        Set(rig.Game, "_throttleWriters", FlightInput.ThrottleWriter.None);
        return (FlightCommand)typeof(Game1).GetMethod("ApplyAnalogFlightSources", Private)!
            .Invoke(rig.Game, [new FlightCommand(ControlData.Neutral, 0), false, false, pad])!;
    }

    private static GamePadState Pad(float throttle, params Buttons[] pressed) =>
        new(new Vector2(0f, throttle), Vector2.Zero, 0f, 0f, pressed);

    [Fact]
    public void Pad_shoulder_step_at_full_saturates_but_still_disengages()
    {
        var rig = NewRig(throttle: 1f);
        Step(rig, Pad(0f, Buttons.RightShoulder));              // RB = throttle UP

        Assert.Equal(1f, Axis(rig.Game));                                          // the axis did not move
        Assert.Equal(FlightInput.ThrottleWriter.Step, Writers(rig.Game));           // ... but a writer fired
        Assert.True(FlightInput.ThrottleChange(Writers(rig.Game)));
        Assert.True((FlightInputState.None with { Throttle = 1f, ThrottleChanged = true }).DisengagesAutopilot());
    }

    [Fact]
    public void Pad_shoulder_step_at_full_reverse_saturates_but_still_disengages()
    {
        var rig = NewRig(throttle: -1f);
        Step(rig, Pad(0f, Buttons.LeftShoulder));               // LB = throttle DOWN

        Assert.Equal(-1f, Axis(rig.Game));
        Assert.Equal(FlightInput.ThrottleWriter.Step, Writers(rig.Game));
        Assert.True(FlightInput.ThrottleChange(Writers(rig.Game)));
    }

    /// <summary>The shoulder edge latch: the second frame with the button still held
    /// does not step, so no writer fires — the port counts the frames it actually
    /// steps (native's <c>bHandleThrottle</c> is the analogue of that gate,
    /// <c>WinTrek.cpp:8180</c>, <c>:8246-8253</c>).</summary>
    [Fact]
    public void Held_shoulder_without_a_step_fires_no_writer()
    {
        var rig = NewRig(throttle: 0.5f);
        Step(rig, Pad(0f, Buttons.RightShoulder));
        Assert.Equal(0.7f, Axis(rig.Game), 3);
        Assert.Equal(FlightInput.ThrottleWriter.Step, Writers(rig.Game));

        Step(rig, Pad(0f, Buttons.RightShoulder));              // same press, no new edge
        Assert.Equal(0.7f, Axis(rig.Game), 3);
        Assert.Equal(FlightInput.ThrottleWriter.None, Writers(rig.Game));
        Assert.False(FlightInput.ThrottleChange(Writers(rig.Game)));
    }

    /// <summary>A pad at rest with a live throttle latch is native's analogue
    /// "resting axis": the take-over edge does not fire, so no disengage.</summary>
    [Fact]
    public void Resting_pad_axis_fires_no_writer_after_the_latch_baseline()
    {
        var rig = NewRig(throttle: 0.5f);
        Step(rig, Pad(0.5f));                                    // latch baseline — same value
        Assert.Equal(FlightInput.ThrottleWriter.None, Writers(rig.Game));
        Assert.False(FlightInput.ThrottleChange(Writers(rig.Game), analogTookOver: false));
    }
}
