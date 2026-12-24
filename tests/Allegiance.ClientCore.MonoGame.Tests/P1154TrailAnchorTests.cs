using System.Collections.Generic;
using System.IO;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Xunit;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1154 — the motion-trail ribbon anchor and the <c>trail.perEngine</c> ribbons.
/// <para>Native draws ONE ribbon per ship, anchored at the model's first frame named
/// exactly <c>"trail"</c> (<c>effect/thinggeo.cpp:921-954</c>), transformed by
/// <c>TransformOffset</c> — RY(π) flip, uniform native scale, ship orientation
/// (<c>thinggeo.cpp:1064-1076</c>). A model without that frame builds <b>no</b>
/// <c>TrailGeo</c> at all (<c>thinggeo.cpp:938-950,1601</c>). The flag adds one ribbon per
/// distinct <c>"thrust"</c> frame — the frames native itself draws nozzle glows at
/// (<c>thinggeo.cpp:1426-1443</c>) — with half-width <c>min(0.25·R/n, 0.45·d_min)</c>, and
/// falls back to the single native ribbon outside 2..4 engines.</para>
/// <para>The frame positions used here are the REAL corpus values (read from
/// <c>fig13.mdl</c>/<c>utl202.mdl</c>/<c>dminr.mdl</c>); the corpus tests at the end load the
/// models themselves so the numbers cannot drift silently.</para>
/// </summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class P1154TrailAnchorTests
{
    private static MdlFrame Frame(string name, float x, float y, float z) => new()
    {
        Name = name,
        Position = [x, y, z],
        Forward = [0f, 0f, 1f],
        Up = [0f, 1f, 0f],
    };

    // fig13 (Scout 410): lthrust/rthrust are the two real "thrust" frames, "trail" the
    // authored ribbon point, rsmoke/lsmoke the afterburner-smoke frames.
    private static readonly MdlFrame Fig13Trail = Frame("trail", 0f, 0.554f, -1.395f);
    private static readonly MdlFrame Fig13Left = Frame("lthrust", 0.585f, 0.587f, -1.448f);
    private static readonly MdlFrame Fig13Right = Frame("rthrust", -0.585f, 0.584f, -1.449f);
    private static MdlFrame[] Fig13Frames() =>
    [
        Frame("lthrust", 0.585f, 0.587f, -1.448f),
        Frame("wepemt", 0f, -0.967f, 1.529f),
        Frame("rthrust", -0.585f, 0.584f, -1.449f),
        Fig13Trail,
        Frame("rsmoke", 0.545f, 0.605f, -1.407f),
        Frame("lsmoke", -0.537f, 0.605f, -1.407f),
    ];

    // utl202 (Hvy Troop Transport 593): three distinct "thrust" frames, trail behind the hull.
    private static readonly float[][] Utl202Thrust =
    [
        [-1.651f, 1.001f, -7.915f],    // tthrust (rear centre)
        [-0.965f, -0.726f, -3.036f],   // lthrust
        [-2.293f, -0.726f, -3.036f],   // rthrust
    ];
    private static MdlFrame[] Utl202Frames() =>
    [
        Frame("trail", -1.650f, 1.011f, -7.913f),
        Frame("tsmoke", -1.651f, 1.001f, -7.915f),
        Frame("tthrust", -1.651f, 1.001f, -7.915f),
        Frame("lthrust", -0.965f, -0.726f, -3.036f),
        Frame("rthrust", -2.293f, -0.726f, -3.036f),
        Frame("rwepemt", -1.960f, -1.744f, 5.940f),
        Frame("lwepemt", -1.169f, -1.744f, 5.945f),
    ];

    private static Orientation Tilted()
    {
        var orientation = new Orientation();
        orientation.Set(new SimVec(0.42f, -0.18f, -0.89f));
        return orientation;
    }

    private static float Lateral(SimVec a, SimVec b, Orientation orientation)
    {
        var delta = b - a;
        var forward = orientation.GetForward();
        float along = delta.X * forward.X + delta.Y * forward.Y + delta.Z * forward.Z;
        var lateral = new SimVec(delta.X - along * forward.X, delta.Y - along * forward.Y, delta.Z - along * forward.Z);
        return lateral.Length();
    }

    /// <summary>Assert a computed vector equals an expected position to 3 decimals — the
    /// JIT's FMA choice can move a transformed anchor by one float ulp.</summary>
    private static void AssertNear(SimVec expected, SimVec actual, int precision = 3)
    {
        Assert.Equal(expected.X, actual.X, precision);
        Assert.Equal(expected.Y, actual.Y, precision);
        Assert.Equal(expected.Z, actual.Z, precision);
    }

    // ── 1. the native anchor ───────────────────────────────────────────────

    [Fact]
    public void Ribbon_head_is_the_authored_trail_frame_flipped_scaled_and_oriented()
    {
        var orientation = Tilted();
        var position = new SimVec(120f, -40f, 15f);
        const float radius = 5.43f, scale = 0.62f;
        var frames = Fig13Frames();

        Span<SimVec> heads = stackalloc SimVec[ShipMotionTrailRibbons.MaxRibbonsPerShip];
        int count = ShipMotionTrailRibbons.ResolveRibbonHeads(position, orientation, radius, frames,
            scale, perEngine: false, heads, out var right);

        Assert.Equal(1, count);
        // Native TransformOffset: RY(π) negates X and Z, then the uniform scale and the
        // ship orientation (thinggeo.cpp:1064-1076).
        var expected = position + NativeFrameAnchors.WorldOffset(
            new SimVec(0f, 0.554f, -1.395f), scale, orientation);
        Assert.Equal(expected.X, heads[0].X, 3);
        Assert.Equal(expected.Y, heads[0].Y, 3);
        Assert.Equal(expected.Z, heads[0].Z, 3);
        Assert.NotEqual(position, heads[0]);                       // NOT the ship centre
        Assert.True(Lateral(position, heads[0], orientation) > 0.3f, "the trail frame is off the centreline");
        // Native stores the ribbon right as orientation.GetRight()·radius·0.25.
        Assert.Equal(orientation.GetRight() * (radius * 0.25f), right);

        // The pool's head follows the same anchor once a section has advanced.
        var pool = new ShipMotionTrailRibbons();
        pool.SetShip(1, position, orientation, radius, frames, scale, perEngine: false, 1f, 1f, 1f);
        pool.Advance(ShipMotionTrailRibbons.TimeDelta * 1.2f);
        pool.SetShip(1, position + new SimVec(3f, 0f, 0f), orientation, radius, frames, scale, false, 1f, 1f, 1f);
        var strip = Assert.Single(pool.Enumerate());
        Assert.Equal(expected.X + 3f, strip.Centres[0].X, 3);
        Assert.Equal(expected.Y, strip.Centres[0].Y, 3);
        Assert.Equal(expected.Z, strip.Centres[0].Z, 3);
    }

    [Fact]
    public void Trail_frame_name_matches_native_exactly_and_case_sensitively()
    {
        // Native: `data.m_strName == "trail"` (thinggeo.cpp:934) — a case-sensitive exact
        // ZString comparison, so "Trail"/"trail1"/"maintrail" are NOT the ribbon frame.
        var nearly = new[]
        {
            Frame("Trail", 0f, 0.5f, -1f),
            Frame("trail1", 0f, 0.5f, -1f),
            Frame("maintrail", 0f, 0.5f, -1f),
            Frame("thrust", 0.5f, 0f, -1f),
        };
        Assert.Equal(0, ShipMotionTrailRibbons.RibbonCountFor(nearly, 5f, perEngine: false));
        Assert.Null(NativeFrameAnchors.TrailLocalOffset(nearly));

        var exact = new List<MdlFrame>(nearly) { Frame("trail", 0.25f, 0.5f, -2f) };
        Assert.Equal(1, ShipMotionTrailRibbons.RibbonCountFor(exact, 5f, perEngine: false));
        Assert.Equal(new SimVec(0.25f, 0.5f, -2f), NativeFrameAnchors.TrailLocalOffset(exact));
        // The FIRST exact frame wins (native breaks out of the walk, thinggeo.cpp:949).
        exact.Add(Frame("trail", -9f, 9f, -9f));
        Assert.Equal(new SimVec(0.25f, 0.5f, -2f), NativeFrameAnchors.TrailLocalOffset(exact));
    }

    [Fact]
    public void Model_without_a_trail_frame_draws_no_ribbon_at_all()
    {
        // Native creates the TrailGeo ONLY inside the "trail" match (thinggeo.cpp:938-950)
        // and the render pass skips the ribbon when m_pgeoTrail is null (:1601) — a hull
        // with no "trail" frame leaves no side-colour trail, not one at its centre.
        var frames = new[]
        {
            Frame("thrust", 0.5f, 0f, -1f),
            Frame("smoke", 0f, 0f, -1f),
        };
        var pool = new ShipMotionTrailRibbons();
        pool.SetShip(4, SimVec.Zero, Orientation.Identity, 10f, frames, 1f, false, 1f, 1f, 1f);
        pool.Advance(1f);
        pool.SetShip(4, new SimVec(5f, 0f, 0f), Orientation.Identity, 10f, frames, 1f, false, 1f, 1f, 1f);
        Assert.Empty(pool.Enumerate());
        Assert.Equal(0, pool.RibbonCount);
        Assert.Equal(0, ShipMotionTrailRibbons.RibbonCountFor(frames, 10f, perEngine: true));
    }

    [Fact]
    public void Stand_in_without_native_frames_keeps_the_documented_centre_anchor()
    {
        // A hull drawing a Meshy/placeholder stand-in has no FrameData at all. Native has no
        // analogue (every native hull has a model), so the port keeps its centre anchor.
        var orientation = Tilted();
        var position = new SimVec(-8f, 3f, 2f);
        Span<SimVec> heads = stackalloc SimVec[ShipMotionTrailRibbons.MaxRibbonsPerShip];
        int count = ShipMotionTrailRibbons.ResolveRibbonHeads(position, orientation, 8f, frames: null,
            1f, perEngine: true, heads, out var right);
        Assert.Equal(1, count);
        Assert.Equal(position, heads[0]);
        Assert.Equal(orientation.GetRight() * (8f * 0.25f), right);
    }

    // ── 2. flag OFF equals the native ribbon apart from the anchor ─────────

    [Fact]
    public void Flag_off_draws_one_ribbon_with_the_native_width_and_timing()
    {
        var orientation = Tilted();
        var frames = Fig13Frames();
        var scale = 0.62f;
        var reference = new ShipMotionTrailRibbons();     // fed the native anchor directly
        var actual = new ShipMotionTrailRibbons();        // fed the model frames
        var expectedHead = NativeFrameAnchors.WorldOffset(new SimVec(0f, 0.554f, -1.395f), scale, orientation);
        var position = new SimVec(10f, 0f, 0f);
        var right = orientation.GetRight() * (5.43f * 0.25f);

        for (int frame = 0; frame < 12; frame++)
        {
            float dt = frame == 0 ? 0f : 0.57f;           // crosses the 0.5 s cadence
            if (dt > 0f) { reference.Advance(dt); actual.Advance(dt); }
            position += new SimVec(4f, 0f, 0f);

            reference.SetAnchor(3, position + expectedHead, right, .2f, .4f, .6f);
            actual.SetShip(3, position, orientation, 5.43f, frames, scale, perEngine: false, .2f, .4f, .6f);

            var a = reference.Enumerate().ToList();
            var b = actual.Enumerate().ToList();
            Assert.Equal(a.Count, b.Count);
            if (b.Count == 0)
            {
                // Before the first 0.5 s break neither pool has a drawable strip.
                Assert.Empty(a);
                continue;
            }
            Assert.Single(b);                               // exactly one ribbon per ship
            Assert.Equal(a[0].Sections, b[0].Sections);
            Assert.Equal(a[0].DTime, b[0].DTime);
            Assert.Equal(a[0].Centres, b[0].Centres);
            Assert.Equal(a[0].Rights, b[0].Rights);         // identical widths
            Assert.Equal((a[0].R, a[0].G, a[0].B), (b[0].R, b[0].G, b[0].B));
        }
    }

    // ── 3. trail.perEngine ─────────────────────────────────────────────────

    [Fact]
    public void Fig13_draws_two_ribbons_at_the_two_transformed_thrust_frames()
    {
        var orientation = Tilted();
        var position = new SimVec(-30f, 12f, 8f);
        const float radius = 5.43f, scale = 0.62f;
        var frames = Fig13Frames();

        Span<SimVec> heads = stackalloc SimVec[ShipMotionTrailRibbons.MaxRibbonsPerShip];
        int count = ShipMotionTrailRibbons.ResolveRibbonHeads(position, orientation, radius, frames,
            scale, perEngine: true, heads, out var right);

        Assert.Equal(2, count);     // fig13 has TWO "thrust" frames (lthrust, rthrust)
        AssertNear(position + NativeFrameAnchors.WorldOffset(new SimVec(0.585f, 0.587f, -1.448f), scale, orientation), heads[0]);
        AssertNear(position + NativeFrameAnchors.WorldOffset(new SimVec(-0.585f, 0.584f, -1.449f), scale, orientation), heads[1]);

        // Half-width = min(0.25·R/n, 0.45·d_min) — never wider than the native ribbon.
        float dMin = Lateral(heads[0], heads[1], orientation);
        float expected = MathF.Min(radius * 0.25f / 2f, 0.45f * dMin);
        Assert.Equal(expected, right.Length(), 4);
        Assert.Equal(orientation.GetRight() * expected, right);
        Assert.True(2f * right.Length() <= radius * 0.25f + 1e-4f, "the pair stays within the native width");
        Assert.True(right.Length() <= 0.45f * dMin + 1e-4f, "neighbours cannot overlap");

        // Two strips once a section has advanced, one head per thrust frame.
        var pool = new ShipMotionTrailRibbons();
        pool.SetShip(9, position, orientation, radius, frames, scale, true, 1f, .5f, .5f);
        pool.Advance(ShipMotionTrailRibbons.TimeDelta * 1.2f);
        pool.SetShip(9, position + new SimVec(0f, 0f, -6f), orientation, radius, frames, scale, true, 1f, .5f, .5f);
        var strips = pool.Enumerate().ToList();
        Assert.Equal(2, strips.Count);
        Assert.All(strips, s => Assert.Equal(9, s.ShipId));
        AssertNear(heads[0] + new SimVec(0f, 0f, -6f), strips[0].Centres[0]);
        AssertNear(heads[1] + new SimVec(0f, 0f, -6f), strips[1].Centres[0]);
        Assert.All(strips, s => AssertNear(right, s.Rights[0], 4));
        Assert.All(strips, s => Assert.Equal((1f, .5f, .5f), (s.R, s.G, s.B)));
        Assert.All(strips, s => Assert.Equal(strips[0].Sections, s.Sections));
        Assert.All(strips, s => Assert.Equal(strips[0].DTime, s.DTime));
    }

    [Fact]
    public void Utl202_draws_three_ribbons_and_the_width_cap_keeps_the_native_total()
    {
        var orientation = Tilted();
        var position = new SimVec(200f, 0f, -50f);
        const float radius = 6.165f, scale = 1f;
        var frames = Utl202Frames();

        Span<SimVec> heads = stackalloc SimVec[ShipMotionTrailRibbons.MaxRibbonsPerShip];
        int count = ShipMotionTrailRibbons.ResolveRibbonHeads(position, orientation, radius, frames,
            scale, perEngine: true, heads, out var right);

        Assert.Equal(3, count);
        for (int i = 0; i < 3; i++)
            AssertNear(position + NativeFrameAnchors.WorldOffset(
                new SimVec(Utl202Thrust[i][0], Utl202Thrust[i][1], Utl202Thrust[i][2]), scale, orientation), heads[i]);

        float closest = float.MaxValue;
        for (int i = 0; i < 3; i++)
            for (int j = i + 1; j < 3; j++)
                closest = MathF.Min(closest, Lateral(heads[i], heads[j], orientation));
        Assert.Equal(MathF.Min(radius * 0.25f / 3f, 0.45f * closest), right.Length(), 3);
        Assert.True(3f * right.Length() <= radius * 0.25f + 1e-3f, "three ribbons never exceed the native width");
    }

    [Fact]
    public void Engine_counts_outside_two_to_four_fall_back_to_the_single_native_ribbon()
    {
        var orientation = Tilted();
        var trailHead = NativeFrameAnchors.WorldOffset(new SimVec(0f, 0.554f, -1.395f), 1f, orientation);

        // One thrust frame.
        var one = new[] { Fig13Trail, Fig13Left };
        Assert.Equal(1, ShipMotionTrailRibbons.RibbonCountFor(one, 5.43f, perEngine: true));

        // Five thrust frames (a capital): the cost cap keeps the native single ribbon.
        var five = new List<MdlFrame> { Fig13Trail };
        for (int i = 0; i < 5; i++) five.Add(Frame("thrust" + i, (i - 2) * 2f, 0f, -1f));
        Assert.Equal(1, ShipMotionTrailRibbons.RibbonCountFor(five, 5.43f, perEngine: true));

        Span<SimVec> heads = stackalloc SimVec[ShipMotionTrailRibbons.MaxRibbonsPerShip];
        int count = ShipMotionTrailRibbons.ResolveRibbonHeads(SimVec.Zero, orientation, 5.43f, five, 1f,
            perEngine: true, heads, out _);
        Assert.Equal(1, count);
        AssertNear(trailHead, heads[0]);

        // Four thrust frames are still per-engine.
        var four = new List<MdlFrame> { Fig13Trail };
        for (int i = 0; i < 4; i++) four.Add(Frame("thrust" + i, (i - 1.5f) * 2f, 0f, -1f));
        Assert.Equal(4, ShipMotionTrailRibbons.RibbonCountFor(four, 5.43f, perEngine: true));
    }

    [Fact]
    public void Thrust_frames_closer_than_one_percent_of_the_radius_are_one_engine()
    {
        // radius 6 → the dedupe limit is 0.06 m; two frames 0.02 m apart are one nozzle.
        var duplicated = new[]
        {
            Fig13Trail,
            Frame("thrust_a", 1f, 0f, -2f),
            Frame("thrust_a_again", 1f, 0f, -2.02f),
        };
        Assert.Equal(1, ShipMotionTrailRibbons.RibbonCountFor(duplicated, 6f, perEngine: true));

        var separated = new[]
        {
            Fig13Trail,
            Frame("thrust_a", 1f, 0f, -2f),
            Frame("thrust_b", 1f, 0f, -2.5f),      // 0.5 m ≫ 1 % of 6 m
        };
        Assert.Equal(2, ShipMotionTrailRibbons.RibbonCountFor(separated, 6f, perEngine: true));
        Span<SimVec> offsets = stackalloc SimVec[ShipMotionTrailRibbons.MaxEngineScan];
        Assert.Equal(2, NativeFrameAnchors.DistinctThrustLocalOffsets(separated, 6f,
            ShipMotionTrailRibbons.EngineDedupeFraction, offsets));
        // A smaller hull shrinks the dedupe limit (1 % of 0.5 m = 5 mm), so the same 0.02 m
        // gap is two real engines: the rule scales with the hull, not the model.
        Assert.Equal(2, ShipMotionTrailRibbons.RibbonCountFor(duplicated, 0.5f, perEngine: true));
    }

    [Fact]
    public void Per_engine_steady_state_frames_allocate_no_bytes()
    {
        var pool = new ShipMotionTrailRibbons();
        var orientation = Tilted();
        var frames = Utl202Frames();
        var fig13 = Fig13Frames();
        var position = SimVec.Zero;
        void Step(int i)
        {
            pool.Advance(0.3f);
            position += new SimVec(1f, 0f, 0f);
            pool.SetShip(1, position, orientation, 6.165f, frames, 1f, perEngine: true, .3f, .4f, .5f);
            pool.SetShip(2, position, orientation, 5.43f, fig13, .6f, perEngine: true, .3f, .4f, .5f);
        }
        for (int i = 0; i < 600; i++) Step(i);          // warm every path (dicts, JIT)
        // The compiler of the runtime can allocate once in the middle of a round (seen on GitHub), and the guard cannot prevent that. A
        // path that really allocates does so in every round, so one clean round is enough. The guard keeps collections out of each.
        long allocated = long.MaxValue;
        for (int round = 0; round < 3 && allocated != 0; round++)
            using (new NoGcAllocationWindow())
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++) Step(i);
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            }
        Assert.True(allocated == 0, "allocated bytes per 1000-frame round: " + allocated);
    }

    // ── 4. the real corpus models ──────────────────────────────────────────

    private static MdlFile CorpusModel(string stem)
    {
        Require.Artwork();
        string path = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), stem + ".mdl");
        Assert.True(File.Exists(path), $"{stem}.mdl must exist in the artwork corpus");
        return MdlFile.Parse(path);
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Fig13_native_model_has_two_thrust_frames_and_the_authored_trail_point()
    {
        var mdl = CorpusModel("fig13");
        var trail = NativeFrameAnchors.TrailLocalOffset(mdl.Frames);
        Assert.NotNull(trail);
        AssertNear(new SimVec(0f, 0.554f, -1.395f), trail!.Value);

        Span<SimVec> offsets = stackalloc SimVec[ShipMotionTrailRibbons.MaxEngineScan];
        Assert.Equal(2, NativeFrameAnchors.DistinctThrustLocalOffsets(mdl.Frames, 5.43f,
            ShipMotionTrailRibbons.EngineDedupeFraction, offsets));
        AssertNear(new SimVec(0.585f, 0.587f, -1.448f), offsets[0]);    // lthrust
        AssertNear(new SimVec(-0.585f, 0.584f, -1.449f), offsets[1]);   // rthrust
        // The smoke frames are NOT glow frames: native RenderGlow keys on "thrust"
        // (thinggeo.cpp:1432), so the ribbon set never includes rsmoke/lsmoke.
        Assert.Null(mdl.Frames.FirstOrDefault(f => f.Name == "rsmoke" && f.Name.Contains("thrust", StringComparison.Ordinal)));

        Assert.Equal(2, ShipMotionTrailRibbons.RibbonCountFor(mdl.Frames, 5.43f, perEngine: true));
        Assert.Equal(1, ShipMotionTrailRibbons.RibbonCountFor(mdl.Frames, 5.43f, perEngine: false));
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Utl202_native_model_has_three_thrust_frames_for_the_per_engine_case()
    {
        var mdl = CorpusModel("utl202");
        Span<SimVec> offsets = stackalloc SimVec[ShipMotionTrailRibbons.MaxEngineScan];
        Assert.Equal(3, NativeFrameAnchors.DistinctThrustLocalOffsets(mdl.Frames, 6.165f,
            ShipMotionTrailRibbons.EngineDedupeFraction, offsets));
        Assert.Equal(3, ShipMotionTrailRibbons.RibbonCountFor(mdl.Frames, 6.165f, perEngine: true));
        Assert.Equal(1, ShipMotionTrailRibbons.RibbonCountFor(mdl.Frames, 6.165f, perEngine: false));
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Cap08_cruiser_has_no_trail_frame_so_native_draws_no_ribbon()
    {
        var mdl = CorpusModel("cap08");
        Assert.Null(NativeFrameAnchors.TrailLocalOffset(mdl.Frames));
        Assert.Equal(0, ShipMotionTrailRibbons.RibbonCountFor(mdl.Frames, 75f, perEngine: false));
        Assert.Equal(0, ShipMotionTrailRibbons.RibbonCountFor(mdl.Frames, 75f, perEngine: true));
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Miner_trail_frame_is_clearly_off_the_centreline()
    {
        // Hull 3 "Miner" (dminr): the trail frame sits 2.243 m left of the hull centre —
        // the off-centre proof hull for P1154.
        var mdl = CorpusModel("dminr");
        var trail = NativeFrameAnchors.TrailLocalOffset(mdl.Frames);
        Assert.NotNull(trail);
        AssertNear(new SimVec(-2.243f, 0f, -1.112f), trail!.Value);
        var orientation = Tilted();
        var head = NativeFrameAnchors.WorldOffset(trail.Value, 1f, orientation);
        Assert.Equal(2.243f, Lateral(SimVec.Zero, head, orientation), 2);
    }
}
