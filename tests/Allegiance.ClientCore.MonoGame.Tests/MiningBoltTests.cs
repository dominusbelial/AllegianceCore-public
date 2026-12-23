using System;
using System.IO;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// MB1 — pure-logic tests for native's mining lightning bolt (no graphics device):
/// the endpoints native computes in <c>ThingSiteImpl::ActivateBolt</c>
/// (<c>WinTrek/trekigc.cpp:2269-2306</c>), the three-gate trigger
/// (<c>WinTrek/WinTrek.cpp:8008-8013</c>), and the strip <c>BoltGeo</c> builds
/// (<c>effect/efgeo.cpp:858-980</c>): its level-of-detail vertex counts, the
/// per-level midpoint displacement amplitude, the 4-pixel wide screen-space
/// quads and the <c>u</c>-along / <c>v</c>-across texture mapping.
/// </summary>
public class MiningBoltTests
{
    private static readonly SimVec Position = new(10f, 20f, 30f);

    /// <summary>Identity orientation: backward = (0, 0, 1), so forward = (0, 0, −1).</summary>
    private static Orientation FacingNegativeZ() => Orientation.Identity;

    private static Orientation FacingPositiveX()
    {
        var o = new Orientation();
        o.Set(new SimVec(1f, 0f, 0f));
        return o;
    }

    // ── endpoints (trekigc.cpp:2274-2277) ────────────────────────────────────

    [Fact]
    public void Endpoints_put_the_nose_a_quarter_hull_length_back_and_the_tip_100_units_ahead()
    {
        const float radius = 40f;          // native GetRadius(); hull length would be 80
        MiningBoltGeometry.Endpoints(Position, FacingNegativeZ(), radius, out var nose, out var tip);

        // r = 0.5 * GetRadius() = 20; f = backward = (0,0,1);
        // p1 = position - f*r  →  (10, 20, 10);  p2 = p1 - (100 + r)*f  →  (10, 20, -110).
        Assert.Equal(10f, nose.X, 4);
        Assert.Equal(20f, nose.Y, 4);
        Assert.Equal(10f, nose.Z, 4);
        Assert.Equal(10f, tip.X, 4);
        Assert.Equal(20f, tip.Y, 4);
        Assert.Equal(-110f, tip.Z, 4);
    }

    [Fact]
    public void Endpoints_follow_the_orientation_backward_axis_not_the_world_axis()
    {
        const float radius = 20f;
        MiningBoltGeometry.Endpoints(Position, FacingPositiveX(), radius, out var nose, out var tip);

        // forward = +X, backward = -X, r = 10: the nose is 10 units ahead of the
        // centre in +X and the tip another 110 past it.
        Assert.Equal(20f, nose.X, 4);
        Assert.Equal(130f, tip.X, 4);
        Assert.Equal(Position.Y, nose.Y, 4);
        Assert.Equal(Position.Z, nose.Z, 4);
    }

    [Fact]
    public void Endpoints_zero_radius_starts_at_the_centre_and_ends_100_units_ahead()
    {
        MiningBoltGeometry.Endpoints(Position, FacingNegativeZ(), 0f, out var nose, out var tip);
        Assert.Equal(Position.Z, nose.Z, 4);
        Assert.Equal(Position.Z - 100f, tip.Z, 4);
    }

    // ── trigger table (WinTrek.cpp:8008-8013 + trekigc.cpp:2269-2272) ────────

    [Theory]
    [InlineData(ShipControlState.MiningMask, true, true, true)]    // mining & seen & visible → on
    [InlineData(0, true, true, false)]                             // not mining → off
    [InlineData(ShipControlState.MiningMask, false, true, false)]  // not seen → off
    [InlineData(ShipControlState.MiningMask, true, false, false)]  // model not visible → off
    [InlineData(0, false, false, false)]                           // all gates closed
    [InlineData(ShipControlState.SelectedWeaponOne, true, true, false)] // another state bit is not mining
    public void Trigger_table_matches_native(int stateM, bool seen, bool modelVisible, bool expected)
    {
        Assert.Equal(expected, MiningBoltTrigger.Shows(stateM, seen, modelVisible));
        Assert.Equal((stateM & ShipControlState.MiningMask) != 0, MiningBoltTrigger.Mining(stateM));
    }

    [Fact]
    public void Mining_mask_is_the_native_bit_value()
    {
        // igc.h:822 — miningMaskIGC = 2048 * coastButtonIGC = 8192 (0x2000).
        Assert.Equal(0x2000, ShipControlState.MiningMask);
    }

    // ── level of detail and vertex count (efgeo.cpp:906-939) ─────────────────

    [Theory]
    [InlineData(129f, 6, 65)]   // > 128 → 6 levels, vcount = 64 + 1
    [InlineData(128f, 5, 33)]   // native's comparisons are strict >
    [InlineData(65f, 5, 33)]
    [InlineData(64f, 4, 17)]
    [InlineData(33f, 4, 17)]
    [InlineData(32f, 3, 9)]
    [InlineData(0f, 3, 9)]
    public void Detail_levels_and_vertex_count_match_BoltGeo(float imageRadius, int levels, int vertexCount)
    {
        Assert.Equal(levels, MiningBoltGeometry.DisplacementLevels(imageRadius));
        Assert.Equal(vertexCount, MiningBoltGeometry.VertexCount(levels));
        Assert.Equal((1 << levels) + 1, MiningBoltGeometry.VertexCount(levels));
    }

    [Theory]
    [InlineData(128f, 1f)]
    [InlineData(64f, 0.5f)]
    [InlineData(256f, 1f)]      // clamped
    public void Brightness_is_min_one_over_128(float imageRadius, float expected)
    {
        Assert.Equal(expected, MiningBoltGeometry.Brightness(imageRadius), 4);
    }

    [Fact]
    public void Strip_amplitude_is_a_quarter_of_the_hundred_unit_reach()
    {
        // length = |p2 - p1| = 100 + r with radius 40 → 120; native size = 0.125 * 120 = 15.
        const float radius = 40f;
        MiningBoltGeometry.Endpoints(Position, FacingNegativeZ(), radius, out var nose, out var tip);
        float length = (tip - nose).Length();
        Assert.Equal(120f, length, 3);
        Assert.Equal(15f, MiningBoltGeometry.NativeSize * length, 4);
    }

    // ── the displaced strip (efgeo.cpp:939-965) ──────────────────────────────

    [Fact]
    public void Strip_keeps_the_exact_endpoints_and_displaces_every_interior_vertex()
    {
        var nose = new SimVec(0f, 0f, 0f);
        var tip = new SimVec(0f, 0f, -120f);
        const int levels = 3;
        int vcount = MiningBoltGeometry.VertexCount(levels);
        var vertices = new SimVec[vcount];
        MiningBoltGeometry.Displace(nose, tip, 15f, levels, () => MathF.PI * 0.5f, vertices);

        Assert.Equal(nose, vertices[0]);
        Assert.Equal(tip, vertices[vcount - 1]);

        // Native places the level's interior vertex at its neighbours' midpoint plus
        // the level's amplitude away from it — the strip's shape is that recursion
        // and nothing else (efgeo.cpp:945-965).
        Assert.Equal(15f, (vertices[4] - 0.5f * (vertices[0] + vertices[8])).Length(), 3);   // level 3
        Assert.Equal(7.5f, (vertices[2] - 0.5f * (vertices[0] + vertices[4])).Length(), 3);   // level 2
        Assert.Equal(3.75f, (vertices[1] - 0.5f * (vertices[0] + vertices[2])).Length(), 3);  // level 1
    }

    [Fact]
    public void Strip_displacement_amplitude_halves_each_level()
    {
        var nose = new SimVec(0f, 0f, 0f);
        var tip = new SimVec(0f, 0f, -100f);
        const int levels = 3;
        int vcount = MiningBoltGeometry.VertexCount(levels);
        var vertices = new SimVec[vcount];
        var angles = new System.Collections.Generic.Queue<float>();
        for (int i = 0; i < 64; i++) angles.Enqueue(0f);      // cos = 1 → displacement along up only
        MiningBoltGeometry.Displace(nose, tip, 8f, levels, () => angles.Dequeue(), vertices);

        // Level 3 displaces the mid vertex by 8 from its neighbours' midpoint, level 2
        // the quarter vertices by 4 and level 1 the eighth vertices by 2 — the
        // `size = size / 2` after each level (efgeo.cpp:963).
        Assert.Equal(8f, (vertices[4] - 0.5f * (vertices[0] + vertices[8])).Length(), 3);
        Assert.Equal(4f, (vertices[2] - 0.5f * (vertices[0] + vertices[4])).Length(), 3);
        Assert.Equal(2f, (vertices[1] - 0.5f * (vertices[0] + vertices[2])).Length(), 3);
        // Every displacement lies perpendicular to the -Z bolt axis.
        Assert.Equal(0f, vertices[4].Z + 50f, 1);
    }

    [Fact]
    public void Strip_is_rerandomised_per_frame_like_native()
    {
        var nose = new SimVec(0f, 0f, 0f);
        var tip = new SimVec(0f, 0f, -100f);
        var first = new SimVec[17];
        var second = new SimVec[17];
        MiningBoltGeometry.Displace(nose, tip, 10f, 4, () => 0.1f, first);
        MiningBoltGeometry.Displace(nose, tip, 10f, 4, () => 2.7f, second);
        Assert.NotEqual(first[8], second[8]);
        Assert.Equal(first[0], second[0]);              // the endpoints never move
        Assert.Equal(first[16], second[16]);
    }

    [Fact]
    public void Perpendicular_axes_extend_native_GetOrthogonalVector()
    {
        // zlib/vector.cpp:6-35 — the axis with the largest magnitude picks the branch.
        var forward = new SimVec(0f, 0f, -1f);
        MiningBoltGeometry.Axes(forward, out var up, out var right);
        Assert.Equal(1f, up.Length(), 4);
        Assert.Equal(1f, right.Length(), 4);
        Assert.Equal(0f, up * forward, 4);              // orthogonal to the bolt axis
        Assert.Equal(0f, right * forward, 4);
        Assert.Equal(1f, SimVec.CrossProduct(forward, up).Normalize() * right, 4);
    }

    // ── the ribbon: 4 px wide, u along, v across (efgeo.cpp:972-978; device3d.cpp:2494-2545)

    [Fact]
    public void Quads_are_four_pixels_wide_with_native_uvs()
    {
        Assert.Equal(4f, MiningBoltGeometry.LineWidthPixels, 4);
        Assert.Equal(2f, MiningBoltGeometry.HalfWidthPixels, 4);   // SetLineWidth stores 0.5 * width

        var points = new[]
        {
            new MiningBoltGeometry.ScreenPoint(100f, 100f),
            new MiningBoltGeometry.ScreenPoint(100f, 200f),
        };
        var vertices = new MiningBoltGeometry.QuadVertex[4];
        var indices = new ushort[6];
        int count = MiningBoltGeometry.BuildQuads(points, MiningBoltGeometry.HalfWidthPixels, vertices, indices);

        Assert.Equal(4, count);
        Assert.Equal(new ushort[] { 0, 1, 2, 1, 3, 2 }, indices);

        // Segment runs down the screen (dy = 100): vecLeft = CrossProduct((0,0,1), dir)
        // normalised times 2 → (−2, 0) in pixels.
        Assert.Equal(98f, vertices[0].X, 3);
        Assert.Equal(100f, vertices[0].Y, 3);
        Assert.Equal(102f, vertices[1].X, 3);
        Assert.Equal(100f, vertices[1].Y, 3);
        Assert.Equal(98f, vertices[2].X, 3);
        Assert.Equal(200f, vertices[3].Y, 3);

        // u runs 0 → 1 along the strip, v 0/1 across it.
        Assert.Equal(0f, vertices[0].U, 4);
        Assert.Equal(1f, vertices[2].U, 4);
        Assert.Equal(0f, vertices[0].V, 4);
        Assert.Equal(1f, vertices[1].V, 4);
    }

    [Fact]
    public void Quad_uv_ramps_along_every_strip_vertex()
    {
        var points = new MiningBoltGeometry.ScreenPoint[9];
        for (int i = 0; i < points.Length; i++) points[i] = new MiningBoltGeometry.ScreenPoint(i * 10f, 50f + i);
        var vertices = new MiningBoltGeometry.QuadVertex[points.Length * 4];
        var indices = new ushort[points.Length * 6];
        int count = MiningBoltGeometry.BuildQuads(points, MiningBoltGeometry.HalfWidthPixels, vertices, indices);
        Assert.Equal((points.Length - 1) * 4, count);   // one quad per segment
        for (int k = 0; k + 1 < points.Length; k++)
        {
            Assert.Equal((float)k / (points.Length - 1), vertices[k * 4].U, 4);
            Assert.Equal((float)(k + 1) / (points.Length - 1), vertices[k * 4 + 2].U, 4);
        }
    }

    [Fact]
    public void Degenerate_segments_produce_no_quad()
    {
        var points = new[]
        {
            new MiningBoltGeometry.ScreenPoint(10f, 10f),
            new MiningBoltGeometry.ScreenPoint(10f, 10f),
            new MiningBoltGeometry.ScreenPoint(10f, 40f),
        };
        var vertices = new MiningBoltGeometry.QuadVertex[8];
        var indices = new ushort[12];
        Assert.Equal(4, MiningBoltGeometry.BuildQuads(points, MiningBoltGeometry.HalfWidthPixels, vertices, indices));
    }

    // ── projection (Context::GetImageRadius, engine/context.cpp:1858-1871) ───

    [Fact]
    public void Image_radius_shrinks_with_distance_like_GetImageRadius()
    {
        var view = Matrix.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY);
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50f), 16f / 9f, 1f, 10000f);
        var right = new SimVec(view.M11, view.M21, view.M31);
        float near = MiningBoltGeometry.ImageRadius(new SimVec(0f, 0f, -100f), 10f, right, view, projection, 1920f, 1080f);
        float far = MiningBoltGeometry.ImageRadius(new SimVec(0f, 0f, -1000f), 10f, right, view, projection, 1920f, 1080f);
        Assert.True(near > 0f, "a radius in front of the camera must project to pixels");
        Assert.True(near > far, $"near {near} should be larger than far {far}");
        // Ten times closer → about ten times the pixel span.
        Assert.Equal(10f, near / far, 1);
    }

    [Fact]
    public void Projection_rejects_points_behind_the_camera()
    {
        var view = Matrix.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY);
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50f), 16f / 9f, 1f, 10000f);
        Assert.False(MiningBoltGeometry.Project(new SimVec(0f, 0f, 50f), view, projection, 1920f, 1080f, out _));
        Assert.True(MiningBoltGeometry.Project(new SimVec(0f, 0f, -50f), view, projection, 1920f, 1080f, out var onAxis));
        Assert.Equal(960f, onAxis.X, 1);             // the view centre maps to the screen centre
        Assert.Equal(540f, onAxis.Y, 1);
    }

    // ── the real asset (lightningbmp.mdl) ────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Lightning_asset_is_the_native_surface_the_bolt_samples()
    {
        Require.Artwork();
        string path = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork),
            NativeEffectTextures.AssetFile(NativeEffectTextures.LightningStem));
        Assert.True(File.Exists(path), $"artwork missing: {path}");
        var resolution = NativeEffectTextures.Resolve(File.ReadAllBytes(path));
        Assert.Equal(NativeEffectTextures.NativeTextureKind.Binary, resolution.Kind);
        Assert.Equal(16, resolution.Texture!.Width);
        Assert.Equal(16, resolution.Texture.Height);
        Assert.Equal(1, resolution.Frames);          // native samples the surface directly: no film
    }
}
