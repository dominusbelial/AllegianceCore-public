using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Xunit;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>NG4 — engine glows at every "thrust" frame of ships and missiles, and the optional side tint.
/// Native: <c>effect/thinggeo.cpp:440-460,1419-1443</c>; <c>Igc/missileigc.cpp:104,363,416</c>.</summary>
public sealed class NG4EngineGlowTests
{
    private const float Radius = 8f, Scale = 1.5f;
    private static readonly SimVec Position = new(120f, -40f, 15f);

    private static MdlFrame Frame(string name, float x, float y, float z) => new()
    { Name = name, Position = [x, y, z], Forward = [0f, 0f, 1f], Up = [0f, 1f, 0f] };

    private static Orientation Tilted()
    {
        var orientation = new Orientation();
        orientation.Set(new SimVec(.42f, -.18f, -.89f));
        return orientation;
    }

    private static (List<EngineGlowView> Glows, List<EngineHaloView> Halos) Ship(float value,
        IReadOnlyList<MdlFrame>? frames, Vector3? side = null)
    {
        var glows = new List<EngineGlowView>();
        var halos = new List<EngineHaloView>();
        NativeScene.AppendShipGlows(glows, halos, Position, Tilted(), Radius, value, frames, Scale, side);
        return (glows, halos);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Every_thrust_frame_gets_one_glow_with_the_ships_one_colour_and_size(int engines)
    {
        var frames = new List<MdlFrame> { Frame("trail", 0, 0, -4), Frame("lsmoke", 1, 0, -3), Frame("wepemt", 0, 0, 4) };
        for (int i = 0; i < engines; i++) frames.Add(Frame($"HP_{i}thrust{i}", i - 1.5f, i * .5f, -3f - i));

        foreach (float value in new[] { .25f, .6f, 1f })
        {
            var (glows, halos) = Ship(value, frames);
            Assert.Equal(engines, glows.Count);
            Assert.Empty(halos);
            var (r, g, b, scale) = EngineNozzleGlow.Compute(value);
            for (int i = 0; i < engines; i++)
            {
                // TransformOffset: X and Z negated, then the ship's orientation and scale (thinggeo.cpp:1064-1076).
                var local = new SimVec(-(i - 1.5f), i * .5f, 3f + i);
                Assert.True((Position + local * Scale * Tilted() - glows[i].Position).Length() < 1e-3f);
                Assert.Equal(new Vector3(r, g, b), glows[i].Rgb);
                Assert.Equal(scale * Scale, glows[i].HalfExtent);
            }
        }
    }

    [Fact]
    public void Smoke_and_rocket_frames_and_other_capitalisation_draw_no_glow()
        // ZString::Find is case-sensitive; the old anchor took the first rocket/thrust/smoke frame.
        => Assert.Empty(Ship(1f, [Frame("smoke", 0, 0, 2), Frame("rocket", 0, 0, -2), Frame("Thrust", 0, 0, -3)]).Glows);

    [Fact]
    public void Stand_in_keeps_the_single_aft_centre_glow()
    {
        var glow = Assert.Single(Ship(.7f, frames: null).Glows);
        Assert.Equal(NativeScene.GlowView(Position + Tilted().GetBackward() * (Radius * EngineNozzleGlowRenderer.AftCenterFraction),
            .7f, Radius * EngineNozzleGlowRenderer.StandInScale), glow);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    public void No_thrust_draws_nothing(float value)
    {
        Assert.Empty(Ship(value, [Frame("thrust", 0, 0, -3)]).Glows);
        Assert.Empty(Ship(value, null).Glows);
        Assert.Empty(Ship(value, null, Vector3.UnitX).Halos);
    }

    [SkippableTheory]
    [InlineData("fig30", 2)]     // Adv Fighter
    [InlineData("bom05b", 4)]    // Hvy Bomber
    [InlineData("cap503", 8)]    // Attack Carrier
    [InlineData("cap08", 0)]     // Cruiser with only a smoke frame
    [InlineData("dminr", 0)]     // miner without engine frames
    public void Real_hulls_glow_at_each_authored_nozzle(string model, int engines)
    {
        Require.Artwork();
        Assert.Equal(engines, Ship(1f, Model(model).Frames).Glows.Count);
    }

    private static MdlFile Model(string stem)
        => MdlFile.Parse(File.ReadAllBytes(Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), stem + ".mdl")));

    // ── missiles ───────────────────────────────────────────────────────────

    [Fact]
    public void Missile_glows_at_full_power_only_after_its_ready_time()
    {
        var heading = Vector3.Normalize(new Vector3(.3f, .2f, -.9f));
        var drawn = new Orientation(); drawn.Set(-new SimVec(heading.X, heading.Y, heading.Z));   // as the mesh is drawn
        List<EngineGlowView> At(double age)
        {
            var glows = new List<EngineGlowView>();
            NativeScene.AppendMissileGlows(glows, Position, drawn, [new SimVec(0f, 0f, -5.8f)], age, .25f);
            return glows;
        }
        Assert.Empty(At(0));
        Assert.Empty(At(.25));                    // native tests now > m_timeActivate
        foreach (double age in new[] { .26, 12, double.PositiveInfinity })
        {
            var glow = Assert.Single(At(age));
            var (r, g, b, scale) = EngineNozzleGlow.Compute(1f);
            Assert.Equal(new Vector3(r, g, b), glow.Rgb);
            Assert.Equal(scale, glow.HalfExtent);
            // At the tail: behind the missile along its heading, where the drawn mesh has its nozzle.
            var tail = PoseConverter.ToXna(Position) - heading * 5.8f;
            Assert.True(Vector3.Distance(tail, PoseConverter.ToXna(glow.Position)) < 1e-3f);
            Assert.True(Vector3.Distance(PoseConverter.ToXna(Position) + Vector3.Transform(new Vector3(0, 0, -5.8f),
                PoseConverter.ToXnaRotation(drawn)), PoseConverter.ToXna(glow.Position)) < 1e-3f);
        }
    }

    [SkippableFact]
    public void Real_missile_models_have_one_nozzle_at_the_tail_except_the_two_without_a_frame()
    {
        Require.Artwork();
        var core = StaticCore.Load(IgcReader.ParseFile(
            Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), "PCore001.igc")));
        var models = core.MissileTypes.Keys.Select(id => MissileModelSource.ResolveEngine(id, core.MissileTypes))
            .OfType<(string Model, float ReadyTime)>().Select(e => e.Model).Distinct().ToList();
        Assert.True(models.Count >= 13);
        foreach (string model in models)
        {
            var nozzles = NativeMissileRenderer.Nozzles(Model(model));
            if (model is "mis404" or "artifact") Assert.Empty(nozzles);
            else Assert.True(Assert.Single(nozzles).Z < -1f, model);
        }
    }

    [Fact]
    public void Unknown_and_decal_missile_types_have_no_engine()
    {
        var types = new Dictionary<short, DataMissileTypeIGC>
        {
            [1] = default(DataMissileTypeIGC) with { ModelName = "mis05", ReadyTime = .25f },
            [2] = default(DataMissileTypeIGC) with { ModelName = "0", ReadyTime = .25f },
        };
        Assert.Equal(("mis05", .25f), MissileModelSource.ResolveEngine(1, types));
        Assert.Null(MissileModelSource.ResolveEngine(2, types));
        Assert.Null(MissileModelSource.ResolveEngine(3, types));
        Assert.Null(MissileModelSource.ResolveEngine(1, null));
    }

    // ── visuals.engine.factionTint ─────────────────────────────────────────

    [Fact]
    public void Tint_is_on_by_default() => Assert.True(new VisualOptions().IsOn(VisualFlags.EngineFactionTintKey));

    [Fact]
    public void Tinted_nozzle_has_a_halo_and_a_core_at_the_parity_position()
    {
        MdlFrame[] frames = [Frame("lthrust", 1, 0, -3), Frame("rthrust", -1, 0, -3)];
        var parity = Ship(.6f, frames).Glows;
        var (cores, halos) = Ship(.6f, frames, new Vector3(0f, .54f, .85f));
        Assert.Equal(2, cores.Count);
        Assert.Equal(2, halos.Count);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(parity[i].Position, cores[i].Position);
            Assert.Equal(parity[i].Position, halos[i].Position);
            Assert.True(cores[i].HalfExtent < parity[i].HalfExtent && parity[i].HalfExtent < halos[i].HalfExtent);
        }
    }

    [Fact]
    public void Both_layers_grow_with_thrust_and_the_core_heats_towards_white()
    {
        var side = new Vector3(.61f, .06f, .4f);
        float size = 0, opacity = 0, core = 0, blue = -1;
        foreach (float value in new[] { .1f, .25f, .6f, .8f, 1f })
        {
            var (cores, halos) = Ship(value, null, side);
            Assert.True(halos[0].HalfExtent > size && halos[0].Opacity > opacity && cores[0].HalfExtent > core
                && cores[0].Rgb.Z >= blue);
            (size, opacity, core, blue) = (halos[0].HalfExtent, halos[0].Opacity, cores[0].HalfExtent, cores[0].Rgb.Z);
        }
        Assert.True(blue > .8f);                                     // near white; native's full burn has blue 0.5
        Assert.Equal(EngineFactionGlow.HaloOpacity, opacity, 4);
        // At low thrust the core is the native dark red.
        var (r, g, b, _) = EngineNozzleGlow.Compute(.25f);
        Assert.True(Vector3.Distance(new Vector3(r, g, b), Ship(.25f, null, side).Glows[0].Rgb) < .001f);
    }

    [Fact]
    public void Every_side_colour_glows_brightly_and_stays_distinct()
    {
        var tints = Enumerable.Range(0, 6).Select(id => SidePalette.ColorFor((short)id))
            .Select(c => EngineFactionGlow.HaloTint(new Vector3(c.R, c.G, c.B))).ToList();
        tints.Add(EngineFactionGlow.HaloTint(new Vector3(0, 0, .2f)));       // custom dark blue
        foreach (var tint in tints)
        {
            Assert.True(.2126f * tint.X + .7152f * tint.Y + .0722f * tint.Z >= .349f);
            Assert.InRange(MathF.Max(tint.X, MathF.Max(tint.Y, tint.Z)), .999f, 1.001f);
        }
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < i; j++)
                Assert.True(Vector3.Distance(tints[i], tints[j]) > .25f, $"sides {i} and {j}");
        foreach (var missing in new[] { Vector3.Zero, new Vector3(float.NaN) })
            Assert.Equal(new Vector3(.6f), EngineFactionGlow.HaloTint(missing));
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(45f, 10f)]
    [InlineData(225f, -16f)]
    [InlineData(300f, 60f)]
    public void Glow_quads_face_the_camera_at_every_heading(float yaw, float pitch)
    {
        var view = Matrix.Invert(Matrix.CreateFromYawPitchRoll(MathHelper.ToRadians(yaw), MathHelper.ToRadians(pitch), 0f));
        ParticleBillboardBatcher.BuildBillboardArrays([new ParticleBillboard(Vector3.Zero, 1f, Color.White, 0f)],
            view, out var corners, out _);
        Assert.True(Vector3.Distance(new Vector3(-1, 1, 0), Vector3.Transform(corners[0].Position, view)) < 1e-5f);
        Assert.True(Vector3.Distance(new Vector3(1, -1, 0), Vector3.Transform(corners[2].Position, view)) < 1e-5f);
    }
}
