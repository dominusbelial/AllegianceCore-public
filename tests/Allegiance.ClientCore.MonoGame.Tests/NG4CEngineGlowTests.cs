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
/// the calmer nozzle look (<c>visuals.engine.glowFromThrust</c>, <c>glowFade</c>, <c>nozzleGlow</c>).</summary>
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
        foreach (string key in new[] { VisualFlags.EngineGlowFromThrustKey, VisualFlags.EngineGlowFadeKey, VisualFlags.EngineNozzleGlowKey })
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

    // ── visuals.engine.nozzleGlow ──────────────────────────────────────────

    private static (IReadOnlyList<EngineNozzle> Nozzles, MdlFile Model, float Scale, float Radius) Load(string model)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var hull = core.HullTypes.Values.First(h => h.ModelName.Trim() == model);
        var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, model + ".mdl")));
        return (EngineNozzles.Measure(mdl), mdl,
            NativeShipResolver.NativeScaleForLength(hull.Length, NativeShipResolver.MaxVertexRadius(mdl.Meshes, mdl.LodLevels)), hull.Length * .5f);
    }

    private static (List<EngineDiscView> Discs, List<EngineHaloView> Halos) Calm(IReadOnlyList<EngineNozzle>? nozzles, float value,
        float scale = 1f, float radius = 8f, Vector3? side = null)
    {
        var discs = new List<EngineDiscView>(); var halos = new List<EngineHaloView>();
        NativeScene.AppendCalmGlows(discs, halos, SimVec.Zero, Orientation.Identity, radius, value, nozzles, scale, side);
        return (discs, halos);
    }

    /// <summary>Luminance seen from behind at a point, on black: the renderer's alpha blending of the halos
    /// (soft sprite, <c>(1 - r)²</c>) and then the discs.</summary>
    private static float Light(List<EngineDiscView> discs, List<EngineHaloView> halos, SimVec at)
    {
        var colour = Vector3.Zero;
        float Distance(SimVec p) => new Vector2(p.X - at.X, p.Y - at.Y).Length();
        foreach (var h in halos)
        {
            float fall = MathF.Max(0f, 1f - Distance(h.Position) / h.HalfExtent);
            colour = Vector3.Lerp(colour, h.Rgb, h.Opacity * fall * fall);
        }
        foreach (var d in discs)
            colour = Vector3.Lerp(colour, d.Rgb, d.Opacity * EngineCalmGlow.DiscCoverage(Distance(d.Position) / d.AxisA.Length()));
        return .2126f * colour.X + .7152f * colour.Y + .0722f * colour.Z;
    }

    [SkippableTheory]
    [InlineData("fig30", 2)]
    [InlineData("bom05b", 4)]
    [InlineData("cap503", 8)]
    public void Nozzles_stay_separate_at_every_level(string model, int engines)
    {
        Require.Artwork();
        var (nozzles, _, scale, radius) = Load(model);
        Assert.Equal(engines, nozzles.Count);
        int pairs = 0;
        foreach (Vector3? side in Enumerable.Range(0, 6).Select(i => SidePalette.ColorFor((short)i)).Select(c => (Vector3?)new Vector3(c.R, c.G, c.B)).Append(null))
            foreach (float value in new[] { .1f, .25f, .5f, .75f, 1f })
            {
                var (discs, halos) = Calm(nozzles, value, scale, radius, side);
                Assert.Equal(engines, discs.Count);
                Assert.Equal(engines, halos.Count);
                for (int i = 0; i < engines; i++)
                    for (int j = 0; j < i; j++)
                    {
                        SimVec a = discs[i].Position, b = discs[j].Position;
                        float middle = Light(discs, halos, (a + b) * .5f);
                        float centre = MathF.Min(Light(discs, halos, a), Light(discs, halos, b));
                        // Only neighbours: other pairs have a third nozzle, or its halo, between them.
                        float gap = (a - b).Length();
                        bool neighbours = !discs.Any(d => d.Position != a && d.Position != b && (d.Position - (a + b) * .5f).Length() < gap * .75f);
                        if (neighbours) pairs++;
                        if (neighbours) Assert.True(middle < .6f * centre, $"{model} {value}: {middle:0.00} between, {centre:0.00} at the nozzles");
                    }
            }
        Assert.True(pairs >= engines / 2 * 35);          // 7 colours × 5 levels
    }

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
    public void Level_moves_the_halo_first_and_the_disc_only_a_little()
    {
        var nozzle = new EngineNozzle(SimVec.Zero, .3f, 3f);
        var (cruiseDisc, cruiseHalo) = Calm([nozzle], ShipEffectRules.CruiseGlow);
        var (forwardDisc, forwardHalo) = Calm([nozzle], ShipEffectRules.ForwardGlow);
        Assert.True(forwardHalo[0].Opacity > cruiseHalo[0].Opacity * 1.4f);
        Assert.True(forwardHalo[0].HalfExtent > cruiseHalo[0].HalfExtent * 1.1f);
        Assert.InRange(forwardDisc[0].Opacity / cruiseDisc[0].Opacity, 1.01f, 1.15f);
        Assert.Equal(cruiseDisc[0].AxisA, forwardDisc[0].AxisA);                              // the opening's size, always
        Assert.True(MathF.Min(cruiseDisc[0].Rgb.X, MathF.Min(cruiseDisc[0].Rgb.Y, cruiseDisc[0].Rgb.Z)) > .85f);
    }

    [Fact]
    public void Calm_look_fades_smoothly_to_nothing_and_draws_nothing_at_zero()
    {
        var nozzle = new EngineNozzle(SimVec.Zero, .3f, 3f);
        var (discs, halos) = Calm([nozzle], .01f);
        Assert.True(discs[0].Opacity < .02f && halos[0].Opacity < .02f);
        foreach (var nozzles in new IReadOnlyList<EngineNozzle>?[] { [nozzle], null })
        {
            var (none, dark) = Calm(nozzles, 0f);
            Assert.Empty(none);
            Assert.Empty(dark);
        }
        Assert.Single(Calm(null, .5f).Discs);            // a stand-in hull has one engine
        Assert.Empty(Calm([], .5f).Discs);               // a model without a "thrust" frame has none, as in native
    }

    [Fact]
    public void Halo_is_blue_or_the_side_colour_and_the_disc_lies_across_the_ship_axis()
    {
        var nozzle = new EngineNozzle(new SimVec(1, 2, -3), .3f, 3f);
        var turned = new Orientation(); turned.Set(new SimVec(1, 0, .3f), new SimVec(0, 1, 0));
        var discs = new List<EngineDiscView>(); var halos = new List<EngineHaloView>();
        NativeScene.AppendCalmGlows(discs, halos, new SimVec(10, 0, 0), turned, 8f, .5f, [nozzle], 2f);
        Assert.Equal(EngineCalmGlow.Blue, halos[0].Rgb);
        var axis = turned.GetForward();
        Assert.Equal(0f, discs[0].AxisA * axis, 4);
        Assert.Equal(0f, discs[0].AxisB * axis, 4);
        Assert.Equal(.6f, discs[0].AxisA.Length(), 4);
        var side = new Vector3(.61f, .06f, .4f);
        Assert.Equal(EngineFactionGlow.HaloTint(side), Calm([nozzle], .5f, side: side).Halos[0].Rgb);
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
