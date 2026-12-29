using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Xunit;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>EG1 — the seat of an engine (<see cref="EngineSockets"/>) and the lit half sphere in it (<see cref="EngineBulb"/>).</summary>
public sealed class EG1EngineBulbTests
{
    private const float RimZ = -2f;

    private static MdlFrame Thrust(float x, float y, float z) => new() { Name = "thrust", Position = [x, y, z], Forward = [0f, 0f, 1f], Up = [0f, 1f, 0f] };

    private static MdlMesh Mesh(List<float> points)
        => new() { Positions = [.. points], Normals = new float[points.Count], TexCoords = new float[points.Count / 3 * 2], Indices = [.. Enumerable.Range(0, points.Count / 3).Select(i => (ushort)i)] };

    /// <summary>A tube along the ship with a wall, open at the back and closed <paramref name="deep"/> further in; the rim may slant.</summary>
    private static void Tube(List<float> to, float x, float y, float radius, float deep, float slant = 0f, float rim = RimZ, float wide = 1f)
    {
        const int n = 48;
        (float, float, float) P(int k, float r, float z) { float a = k * MathF.Tau / n, dx = r * wide * MathF.Cos(a); return (x + dx, y + r * MathF.Sin(a), z + slant * dx); }
        void Tri((float X, float Y, float Z) a, (float X, float Y, float Z) b, (float X, float Y, float Z) c) => to.AddRange([a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z]);
        for (int k = 0; k < n; k++)
        {
            float outer = radius * 1.25f;
            Tri(P(k, radius, rim), P(k + 1, radius, rim), P(k, outer, rim)); Tri(P(k + 1, radius, rim), P(k + 1, outer, rim), P(k, outer, rim));
            Tri((x, y, rim + deep), P(k, outer, rim + deep), P(k + 1, outer, rim + deep));
        }
    }

    private static void Disc(List<float> to, float x, float y, float radius, float z, float inner = 0f)
    {
        const int n = 48;
        for (int k = 0; k < n; k++)
        {
            float a = k * MathF.Tau / n, b = (k + 1) * MathF.Tau / n;
            to.AddRange([x + inner * MathF.Cos(a), y + inner * MathF.Sin(a), z, x + radius * MathF.Cos(a), y + radius * MathF.Sin(a), z, x + radius * MathF.Cos(b), y + radius * MathF.Sin(b), z]);
            to.AddRange([x + inner * MathF.Cos(a), y + inner * MathF.Sin(a), z, x + radius * MathF.Cos(b), y + radius * MathF.Sin(b), z, x + inner * MathF.Cos(b), y + inner * MathF.Sin(b), z]);
        }
    }

    private static EngineSocket One(Action<List<float>> build, MdlFrame frame)
    {
        var points = new List<float>(); build(points);
        return Assert.Single(EngineSockets.Measure([Mesh(points)], [frame]));
    }

    [Fact]
    public void A_frame_behind_and_beside_the_opening_gets_the_openings_own_middle()
    {
        var seat = One(p => Tube(p, 0.5f, 0.2f, 0.3f, 0.8f), Thrust(0.58f, 0.12f, RimZ - 0.5f));
        Assert.Equal(EngineSocketKind.Opening, seat.Kind);
        Assert.Equal(0.5f, seat.Centre.X, 0.03f); Assert.Equal(0.2f, seat.Centre.Y, 0.03f); Assert.Equal(RimZ, seat.Centre.Z, 0.08f);
        Assert.InRange(seat.Radius, 0.26f, 0.31f);
    }

    [Fact]
    public void A_plug_or_an_inner_ring_does_not_make_the_opening_smaller()
    {
        var plug = One(p => { Tube(p, 0, 0, 0.3f, 0.8f); Disc(p, 0, 0, 0.1f, RimZ + 0.2f); }, Thrust(0, 0, RimZ));
        var ring = One(p => { Tube(p, 0, 0, 0.3f, 0.8f); Disc(p, 0, 0, 0.18f, RimZ + 0.2f, 0.12f); }, Thrust(0, 0, RimZ));
        Assert.InRange(plug.Radius, 0.26f, 0.31f);
        Assert.InRange(ring.Radius, 0.26f, 0.31f);
    }

    [Fact]
    public void A_grille_that_stands_out_of_the_opening_does_not_hide_the_seat()
    {
        var seat = One(p => { Tube(p, 0, 0, 0.3f, 0.8f); Disc(p, 0, 0, 0.24f, RimZ - 0.12f); }, Thrust(0, 0, RimZ - 0.15f));
        Assert.Equal(RimZ - 0.12f, seat.Centre.Z, 0.05f);
    }

    [Fact]
    public void The_seat_follows_a_slanted_rim_and_a_long_opening()
    {
        var slanted = One(p => Tube(p, 0, 0, 0.3f, 1f, slant: 0.5f), Thrust(0, 0, RimZ));
        var along = MathF.Abs(slanted.AxisA.X) > MathF.Abs(slanted.AxisB.X) ? slanted.AxisA : slanted.AxisB;
        Assert.Equal(0.5f, along.Z / along.X, 0.1f);
        var oval = One(p => Tube(p, 0, 0, 0.2f, 0.8f, wide: 2f), Thrust(0, 0, RimZ));
        Assert.InRange(EngineSocket.Across(oval.AxisA) / EngineSocket.Across(oval.AxisB), 1.7f, 2.3f);
        Assert.InRange(MathF.Abs(oval.AxisA.X), 0.34f, 0.41f);
    }

    [Fact]
    public void A_flat_end_gets_a_seat_on_its_surface_and_nothing_gets_the_default()
    {
        var cap = One(p => Disc(p, 0, 0, 0.25f, RimZ), Thrust(0, 0, RimZ - 0.1f));
        Assert.Equal(EngineSocketKind.Cap, cap.Kind);
        Assert.Equal(RimZ, cap.Centre.Z, 0.02f); Assert.InRange(cap.Radius, 0.21f, 0.26f);
        var none = Assert.Single(EngineSockets.Measure([], [Thrust(0, 0, RimZ)]));
        Assert.Equal((EngineSocketKind.None, EngineNozzles.DefaultRadius), (none.Kind, none.Radius));
        Assert.Empty(EngineSockets.Measure([], []));
    }

    [Fact]
    public void An_engine_at_the_corner_of_a_flat_tail_does_not_take_the_whole_tail()
    {
        var seat = One(p => Disc(p, 0, 0, 0.6f, RimZ), Thrust(0.45f, 0, RimZ - 0.1f));
        Assert.Equal(0.45f, seat.Centre.X, 0.01f);
        Assert.InRange(seat.Radius, 0.08f, 0.16f);
    }

    [Fact]
    public void Two_engines_on_one_plate_stay_apart_and_two_frames_on_one_engine_are_one()
    {
        var points = new List<float>(); Disc(points, 0, 0, 1f, RimZ);
        var two = EngineSockets.Measure([Mesh(points)], [Thrust(-0.2f, 0, RimZ), Thrust(0.2f, 0, RimZ)]);
        Assert.Equal(2, two.Count);
        Assert.All(two, s => Assert.True(EngineSocket.Across(s.AxisA) <= 0.2f));
        points.Clear(); Tube(points, 0, 0, 0.3f, 0.8f);
        Assert.Single(EngineSockets.Measure([Mesh(points)], [Thrust(-0.02f, 0, RimZ), Thrust(0.02f, 0, RimZ)]));
    }

    [Fact]
    public void A_flame_moves_to_its_engines_seat_and_keeps_its_size_and_smoke_stays()
    {
        ExhaustPort flame = new(new SimVec(0.45f, 0.1f, -2.6f), 0.22f, true, false), smoke = new(new SimVec(0, 1f, -1f), 0.3f, false, true);
        Assert.Equal([flame with { Centre = Seat.Centre }, smoke], EngineSockets.Seated([flame, smoke], [Seat with { Frame = new SimVec(-0.4f, 0, -2.5f) }, Seat]));
    }

    [Fact]
    public void It_is_an_option_of_its_own_that_the_look_Original_turns_off()
    {
        Assert.True(WholeLooks.Covers(VisualFlags.EngineHalfSphereKey));
        Assert.False(WholeLooks.Of(WholeLook.Original).Visuals!.IsOn(VisualFlags.EngineHalfSphereKey));
        Assert.Null(VisualFlags.Find("engine.nozzleGlow"));
    }

    [Fact]
    public void The_new_looks_have_it_and_only_the_best_one_follows_the_thrust_keys()
    {
        foreach (var (look, half, keys) in new[] { (WholeLook.New, true, false), (WholeLook.Best, true, true), (WholeLook.Original, false, false) })
        {
            var player = new VisualOptions();
            WholeLooks.Copy(WholeLooks.Of(look).Visuals, player);
            Assert.Equal((half, keys, keys), (player.IsOn(VisualFlags.EngineHalfSphereKey), player.IsOn(VisualFlags.EngineGlowFromThrustKey), player.IsOn(VisualFlags.EngineGlowFadeKey)));
        }
    }

    private static readonly EngineSocket Seat = new(new SimVec(0.4f, 0, -2f), new SimVec(0.3f, 0, 0), new SimVec(0, 0.3f, 0), new SimVec(0.4f, 0, -2.5f), 0.2f, 0.8f, EngineSocketKind.Opening);

    private static (EngineBulbView Bulb, EngineGlowView Star, EngineHaloView Halo)? At(float level, bool booster = false)
    {
        var bulbs = new List<EngineBulbView>(); var stars = new List<EngineGlowView>(); var halos = new List<EngineHaloView>();
        EngineBulb.Append(bulbs, stars, halos, SimVec.Zero, Orientation.Identity, level, booster, [Seat], 2f, new Vector3(0.1f, 0.4f, 0.9f));
        if (bulbs.Count == 0) { Assert.Empty(stars); Assert.Empty(halos); return null; }
        return (Assert.Single(bulbs), Assert.Single(stars), Assert.Single(halos));
    }

    private static float Light(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;

    [Fact]
    public void More_power_is_a_larger_and_brighter_half_sphere_star_and_halo_and_none_at_zero()
    {
        Assert.Null(At(0f));
        var last = At(0.01f)!.Value;
        Assert.True(last.Bulb.Opacity < 0.05f);   // no step out of the dark
        for (int step = 1; step <= 21; step++)
        {
            var now = At(MathF.Min(step / 20f, 1f), booster: step == 21)!.Value;
            Assert.True(Light(now.Bulb.Centre) > Light(last.Bulb.Centre), $"middle at {step}");
            Assert.True(Light(now.Bulb.Edge) > Light(last.Bulb.Edge), $"edge at {step}");
            Assert.True(now.Bulb.Out.Length() > last.Bulb.Out.Length(), $"length at {step}");
            Assert.True(now.Star.HalfExtent >= last.Star.HalfExtent && Light(now.Star.Rgb) > Light(last.Star.Rgb), $"star at {step}");
            Assert.True(now.Halo.HalfExtent >= last.Halo.HalfExtent && now.Halo.Opacity > last.Halo.Opacity, $"halo at {step}");
            Assert.True(MathF.Max(now.Bulb.Centre.X, now.Bulb.Centre.Y) <= 1f);
            last = now;
        }
    }

    [Fact]
    public void The_half_sphere_stays_inside_the_rim_and_comes_out_behind_it()
    {
        var rim = NativeFrameAnchors.WorldOffset(Seat.Centre, 2f, Orientation.Identity);
        var aft = Orientation.Identity.GetBackward();
        for (int step = 1; step <= 11; step++)
        {
            var bulb = At(MathF.Min(step / 10f, 1f), step == 11)!.Value.Bulb;
            Assert.True(bulb.AxisA.Length() <= 0.3f * 2f && bulb.AxisB.Length() <= 0.3f * 2f);
            float seat = Along(bulb.Base - rim);
            Assert.InRange(seat, 0f, 0.1f * 0.3f * 2f);
            Assert.True(bulb.Skirt > seat);   // its wall goes on into the engine: no gap
            Assert.True(Along(bulb.Out) > 0.5f * bulb.AxisA.Length());
        }
        float Along(SimVec v) => v.X * aft.X + v.Y * aft.Y + v.Z * aft.Z;
    }

    [Fact]
    public void Little_power_is_a_small_hot_spot_in_a_deep_colour_and_not_a_dull_ball()
    {
        float Pale(Vector3 c) => MathF.Min(c.X, MathF.Min(c.Y, c.Z)) / MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        var low = At(0.25f)!.Value.Bulb; var high = At(1f)!.Value.Bulb;
        Assert.True(MathF.Max(low.Centre.X, MathF.Max(low.Centre.Y, low.Centre.Z)) > 0.7f);   // light, at any power
        Assert.True(Pale(low.Edge) < Pale(low.Centre) && Pale(low.Edge) < Pale(high.Edge) && Pale(low.Centre) < Pale(high.Centre));
        Assert.True(low.Core < 0.5f * high.Core);
    }

    [Fact]
    public void The_light_on_the_rim_is_the_sides_colour_and_goes_out_with_the_engine()
    {
        Assert.True(At(0.01f)!.Value.Bulb.Rim.Opacity < 0.05f);
        var rim = At(0.5f)!.Value.Bulb.Rim;
        Assert.InRange(rim.Opacity, 0.6f, 1f);
        Assert.True(rim.Rgb.Z > rim.Rgb.Y && rim.Rgb.Y > rim.Rgb.X);   // the side is blue
        Assert.Equal(0.3f * 2f, rim.AxisA.Length(), 3);
    }

    [Fact]
    public void The_light_on_the_rim_only_filters_and_ends_without_an_edge()
    {
        var rims = new List<Color>();
        new EngineBulbMesh().DrawRims([At(0.5f)!.Value.Bulb], new Vector3(-0.8f, 0, 20f), 1000f, (v, n, _, _) => rims.AddRange(v.Take(n).Select(c => c.Color)));
        Assert.True(rims.Count > 0 && rims.Count % 3 == 0);
        Assert.All(rims.TakeLast(rims.Count / 3), c => Assert.Equal(Color.White, c));   // white changes nothing
        Assert.True(rims[0].B > rims[0].R);
    }

    [Fact]
    public void The_triangles_need_no_new_memory_once_the_arrays_have_grown()
    {
        var mesh = new EngineBulbMesh(); int corners = 0, triangles = 0, calls = 0;
        var bulb = At(1f)!.Value.Bulb;
        var bulbs = Enumerable.Repeat(bulb, 1200).ToList();
        void Submit(Microsoft.Xna.Framework.Graphics.VertexPositionColorTexture[] v, int n, short[] i, int t) { corners += n; triangles += t; calls++; }
        var submit = Submit;
        mesh.Draw(bulbs, new Vector3(0, 0, 60f), 1000f, submit);
        Assert.True(corners > 0 && triangles > 0); Assert.InRange(calls, 1, 4);
        mesh.DrawRims(bulbs, new Vector3(0, 0, 60f), 1000f, submit);
        // The test host now and then books one small block of its own on this thread; what the mesh took would come back every time.
        long least = long.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            mesh.DrawRims(bulbs, new Vector3(0, 0, 60f), 1000f, submit); mesh.Draw(bulbs, new Vector3(0, 0, 60f), 1000f, submit);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, least);
        calls = 0; mesh.Draw(bulbs, new Vector3(0, 0, 60000f), 1000f, submit);
        Assert.Equal(0, calls);   // too small: the soft spot stands for it
    }

    [Fact]
    public void Far_away_the_spot_takes_over_without_a_step()
    {
        Assert.Equal(1f, EngineBulbMesh.FarShare(EngineBulbMesh.FarBelow)); Assert.Equal(0f, EngineBulbMesh.FarShare(EngineBulbMesh.NearFrom));
        for (float p = 2f; p < 7f; p += 0.1f) Assert.InRange(EngineBulbMesh.FarShare(p) - EngineBulbMesh.FarShare(p + 0.1f), 0f, 0.06f);
    }
}
