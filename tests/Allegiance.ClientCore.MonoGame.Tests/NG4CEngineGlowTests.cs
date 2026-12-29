using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Xunit;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>NG4C — the engine glow options: levels from the thrust keys, one ramp, the booster exception and
/// the measured openings (<c>visuals.engine.glowFromThrust</c>, <c>glowFade</c>).</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class NG4CEngineGlowTests
{
    private const int W = ShipControlState.ForwardButton, S = ShipControlState.BackwardButton, Boost = ShipControlState.AfterburnerButton;
    private const float Full = 1f, Zero = -1f;       // the throttle axis

    /// <summary>One ship flown frame by frame through the ramp both clients use.</summary>
    private sealed class Pilot(bool fromThrust, bool fade = false, int fps = 60)
    {
        public readonly EngineGlowRamp Ramp = new();
        public readonly VisualOptions Visuals = Options(fromThrust, fade);
        private double _now;

        public EngineGlowLevel Frame(int stateM, float throttle, short id = 1, short hull = 1)
        {
            Idle();
            return Ramp.Step(id, hull, true, stateM, throttle, Visuals);
        }

        /// <summary>A frame in which the ship is not shown.</summary>
        public void Idle() { _now += 1.0 / fps; Ramp.BeginFrame(1f / fps, _now); }

        public void Pause(double seconds) => _now += seconds;

        public List<float> Fly(float seconds, int stateM, float throttle)
        {
            var values = new List<float>();
            for (int i = 0; i < (int)MathF.Round(seconds * fps); i++) values.Add(Frame(stateM, throttle).Value);
            return values;
        }
    }

    private static VisualOptions Options(bool fromThrust, bool fade)
    {
        var options = new VisualOptions();
        options.SetToggle(VisualFlags.EngineGlowFromThrustKey, fromThrust);
        options.SetToggle(VisualFlags.EngineGlowFadeKey, fade);
        return options;
    }

    private static void AssertSmooth(IEnumerable<float> values, float from, float largestStep)
    {
        foreach (float value in values)
        {
            Assert.True(MathF.Abs(value - from) <= largestStep + 1e-4f, $"jump from {from} to {value}");
            from = value;
        }
    }

    [Fact]
    public void All_options_are_off_by_default_and_then_the_glow_is_natives_in_the_same_frame()
    {
        var defaults = new VisualOptions();
        foreach (string key in new[] { VisualFlags.EngineGlowFromThrustKey, VisualFlags.EngineGlowFadeKey, VisualFlags.EngineHalfSphereKey })
            Assert.False(defaults.IsOn(key));
        var flight = new Pilot(fromThrust: false);
        foreach (int buttons in new[] { 0, W, S, W | S, ShipControlState.LeftButton, ShipControlState.UpButton, W | Boost, S | Boost })
            foreach (float throttle in new[] { 1f, -1f, .2f, -.6f, 0f })
            {
                float native = (buttons & Boost) != 0 ? 1f : .5f * (throttle + 1f);     // WinTrek.cpp:8008, thinggeo.cpp:449-451
                Assert.Equal(native, flight.Frame(buttons, throttle).Value, 6);
                Assert.Equal(0, flight.Ramp.Count);
            }
    }

    [Theory]
    [InlineData(0, Full, .5f)]
    [InlineData(0, 0f, .25f)]
    [InlineData(0, Zero, 0f)]
    [InlineData(W, Full, .75f)]
    [InlineData(W, Zero, .75f)]
    [InlineData(S, Full, 0f)]
    [InlineData(W | S, Full, .5f)]
    [InlineData(ShipControlState.LeftButton | ShipControlState.DownButton, Full, .5f)]
    [InlineData(W | Boost, Full, 1f)]
    [InlineData(S | Boost, Full, 1f)]
    [InlineData(Boost, Zero, 1f)]
    public void Thrust_key_levels_after_the_ramp(int buttons, float throttle, float expected)
    {
        var flight = new Pilot(fromThrust: true);
        flight.Frame(0, 0f);
        Assert.Equal(expected, flight.Fly(.6f, buttons, throttle)[^1], 5);
    }

    [Fact]
    public void Forward_climbs_over_half_a_second_and_falls_back_over_half_a_second()
    {
        var flight = new Pilot(fromThrust: true);
        flight.Fly(.1f, 0, Full);
        var rise = flight.Fly(.5f, W, Full);
        Assert.InRange(rise[14], .61f, .64f);            // half way after a quarter of a second
        Assert.True(rise[26] < .75f);
        Assert.Equal(.75f, rise[^1], 4);
        AssertSmooth(rise, .5f, .5f / 60);
        var fall = flight.Fly(.5f, 0, Full);
        Assert.InRange(fall[14], .61f, .64f);
        Assert.Equal(.5f, fall[^1], 4);
        AssertSmooth(fall, .75f, .5f / 60);
    }

    [Fact]
    public void A_tap_rises_less_than_a_hold_and_returns_as_quickly()
    {
        var flight = new Pilot(fromThrust: true);
        flight.Fly(.1f, 0, Full);
        float tap = flight.Fly(.1f, W, Full)[^1];
        Assert.InRange(tap, .53f, .57f);
        Assert.Equal(.5f, flight.Fly(.12f, 0, Full)[^1], 4);
        Assert.Equal(.75f, flight.Fly(.6f, W, Full)[^1], 4);
    }

    [Fact]
    public void Backward_dims_to_dark_and_a_reversal_continues_from_the_current_level()
    {
        var flight = new Pilot(fromThrust: true);
        flight.Fly(.1f, 0, Full);
        flight.Fly(.6f, W, Full);
        var dim = flight.Fly(.5f, S, Full);              // W straight to S
        AssertSmooth(dim, .75f, .75f / .5f / 60);
        Assert.InRange(dim[14], .3f, .45f);
        Assert.Equal(0f, dim[^1]);
        var back = flight.Fly(.5f, 0, Full);
        AssertSmooth(back, 0f, 1f / 60);
        Assert.InRange(back[14], .2f, .3f);
        Assert.Equal(.5f, back[^1], 4);
        // Reversed half way: no jump either.
        float before = flight.Fly(.2f, W, Full)[^1];
        AssertSmooth(flight.Fly(.5f, S, Full), before, before / .5f / 60 + 1e-3f);
    }

    [Fact]
    public void A_throttle_step_is_progressive_without_the_fade_option()
    {
        var flight = new Pilot(fromThrust: true);
        flight.Fly(.1f, 0, Full);
        var values = flight.Fly(.5f, 0, .8f);
        AssertSmooth(values, .5f, .05f / .5f / 60);
        Assert.Equal(.45f, values[^1], 4);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(240)]
    public void Fade_is_monotonic_takes_a_third_of_a_second_and_ignores_the_frame_rate(int fps)
    {
        var flight = new Pilot(fromThrust: false, fade: true, fps);
        Assert.Equal(1f, flight.Frame(0, Full).Value);   // no fade on first appearance
        foreach (var (throttle, from, to) in new[] { (Zero, 1f, 0f), (Full, 0f, 1f), (0f, 1f, .5f) })
        {
            var values = flight.Fly(.4f, 0, throttle);
            float last = from;
            foreach (float value in values)
            {
                Assert.True(to > from ? value >= last : value <= last);
                last = value;
            }
            Assert.Equal(MathHelper.Lerp(from, to, 1f / 3f), values[fps / 10 - 1], 3);      // 0.1 s
            Assert.Equal(MathHelper.Lerp(from, to, 2f / 3f), values[fps / 5 - 1], 3);       // 0.2 s
            Assert.Equal(to, values[(int)(fps * .3f)], 4);
        }
    }

    [Fact]
    public void Both_options_together_are_one_ramp()
    {
        var both = new Pilot(fromThrust: true, fade: true);
        var one = new Pilot(fromThrust: true);
        foreach (var (seconds, buttons) in new[] { (.1f, 0), (.6f, S), (.6f, 0), (.2f, W), (.3f, S), (.4f, W | S) })
            Assert.Equal(one.Fly(seconds, buttons, Full), both.Fly(seconds, buttons, Full));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Booster_is_full_at_once_and_ends_on_the_level_kept_underneath(bool fromThrust, bool fade)
    {
        var boosted = new Pilot(fromThrust, fade);
        var plain = new Pilot(fromThrust, fade);
        foreach (var flight in new[] { boosted, plain }) flight.Fly(.1f, 0, 0f);
        for (int i = 0; i < 12; i++)                     // shorter than the ramp, so it ends in the middle of one
        {
            var level = boosted.Frame(W | Boost, Full);
            Assert.Equal(new EngineGlowLevel(1f, true), level);
            plain.Frame(W, Full);
        }
        var after = boosted.Frame(W, Full);
        Assert.Equal(plain.Frame(W, Full), after);
        Assert.False(after.Booster);
        if (fromThrust) Assert.InRange(after.Value, .26f, .74f);
    }

    [Fact]
    public void A_ship_that_appears_returns_or_reuses_an_id_starts_at_its_target()
    {
        var flight = new Pilot(fromThrust: true, fade: true);
        Assert.Equal(.5f, flight.Frame(0, Full).Value);
        Assert.Equal(1, flight.Ramp.Count);
        flight.Idle();                                   // gone: docked, destroyed or out of sight
        flight.Idle();
        Assert.Equal(0, flight.Ramp.Count);
        Assert.Equal(0f, flight.Frame(S, Full).Value);

        Assert.Equal(.75f, flight.Frame(W, Full, hull: 2).Value);     // the id is another hull now
        flight.Pause(5);                                              // the hangar: no frames ran
        Assert.Equal(.25f, flight.Frame(0, 0f, hull: 2).Value);
        flight.Ramp.Remove(1);                                        // own cockpit
        Assert.Equal(0, flight.Ramp.Count);
        flight.Frame(0, Full);
        flight.Ramp.Clear();                                          // sector change
        Assert.Equal(0f, flight.Frame(S, Full).Value);
    }

    [Fact]
    public void Switching_the_options_off_returns_to_native_at_once_and_bad_input_does_not_stick()
    {
        var flight = new Pilot(fromThrust: true);
        Assert.Equal(0f, flight.Frame(0, float.NaN).Value);
        Assert.Equal(.5f, flight.Fly(.6f, 0, Full)[^1], 4);
        flight.Visuals.SetToggle(VisualFlags.EngineGlowFromThrustKey, false);
        Assert.Equal(1f, flight.Frame(S, Full).Value);
        Assert.Equal(0, flight.Ramp.Count);
    }

    [Fact]
    public void The_ramp_does_not_allocate()
    {
        var flight = new Pilot(fromThrust: true, fade: true);
        void Frames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                flight.Idle();
                for (short id = 0; id < 40; id++)
                    if ((i + id) % 7 > 1) flight.Ramp.Step(id, 1, true, i % 20 < 10 ? W : S, 0f, flight.Visuals);
            }
        }
        Frames(200);
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Frames(200);
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
    }

    // ── the measured openings (EngineNozzles) ──────────────────────────────

    [Fact]
    public void Disc_opening_measured_from_the_mesh()
    {
        // A square tube of half-width 0.4 whose rear lip is at z = -5, with the frame off centre and just behind.
        const float half = .4f, rear = -5f, front = -3f;
        float[] corners = [half, half, -half, half, -half, -half, half, -half];
        var positions = new List<float>();
        foreach (float z in new[] { rear, front })
            for (int i = 0; i < 4; i++) positions.AddRange([corners[2 * i] + 1f, corners[2 * i + 1], z]);
        var indices = new List<ushort>();
        for (int i = 0; i < 4; i++)
        {
            ushort a = (ushort)i, b = (ushort)((i + 1) % 4);
            indices.AddRange([a, b, (ushort)(a + 4), b, (ushort)(b + 4), (ushort)(a + 4)]);
        }
        var nozzles = EngineNozzles.Measure(
            [new MdlMesh { Positions = [.. positions], TexCoords = new float[16], Normals = new float[24], Indices = [.. indices] }],
            [new MdlFrame { Name = "lthrust", Position = [1.05f, 0, rear - .08f], Forward = [0, 0, 1], Up = [0, 1, 0] },
                new MdlFrame { Name = "smoke", Position = [1, 0, rear], Forward = [0, 0, 1], Up = [0, 1, 0] },
                new MdlFrame { Name = "thrust2", Position = [30, 0, 0], Forward = [0, 0, 1], Up = [0, 1, 0] }]);
        Assert.Equal(2, nozzles.Count);
        Assert.InRange(nozzles[0].Radius, .8f * half, half - .05f);                           // fills it, stays inside
        Assert.Equal(1.05f, nozzles[0].Centre.X);                                             // the artist's point
        Assert.InRange(nozzles[0].Centre.Z, rear - DepthSlack, rear + 1e-3f);                 // at the lip, not hidden inside
        Assert.Equal(EngineNozzles.DefaultRadius, nozzles[1].Radius);                         // nothing around this frame
    }

    private const float DepthSlack = .1f;

    [SkippableFact]
    public void Every_hull_gets_one_usable_nozzle_per_thrust_frame()
    {
        Require.Artwork();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        int measured = 0, total = 0;
        foreach (string model in core.HullTypes.Values.Select(h => h.ModelName.Trim()).Distinct())
        {
            string path = Path.Combine(art, model + ".mdl");
            if (!File.Exists(path)) continue;
            var mdl = MdlFile.Parse(File.ReadAllBytes(path));
            var nozzles = EngineNozzles.Measure(mdl);
            Assert.Equal(mdl.Frames.Count(NativeFrameAnchors.IsThrust), nozzles.Count);
            foreach (var nozzle in nozzles)
            {
                total++;
                if (nozzle.Radius != EngineNozzles.DefaultRadius) measured++;
                Assert.InRange(nozzle.Radius, .02f, EngineNozzles.MaxRadius);
                Assert.True(nozzle.Radius <= nozzle.Spacing * EngineNozzles.MaxSpacingFraction + 1e-5f, model);
            }
        }
        Assert.True(measured > total * .8f, $"{measured} of {total}");
    }

    [Fact]
    public void Throttle_step_text_says_ten_percent()
    {
        // 0.2 on a -1..+1 axis, WinTrek.cpp:10515-10527.
        Assert.Equal(.1f, .5f * (FlightInput.StepThrottleUp(0f) - 0f), 5);
        foreach (string id in new[] { "ThrottleUp", "ThrottleDown" })
            Assert.Contains("10% steps", InputActionCatalog.Definitions.Single(a => a.Name == id).Description);
    }
}
