using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>The storms in the sky: never enough flashes to harm anyone, never silent for long, never outside the clouds' reach.</summary>
public sealed class SkyLightningTests
{
    private static readonly Vec[] Places = [Vec.UnitX, Vec.Normalize(new Vec(0.2f, 1f, 0.3f))];

    private static List<SkyStrike> Watch(int seed, double seconds)
    {
        var storm = new SkyStorm(seed);
        var strikes = new List<SkyStrike>();
        for (double t = 0; t < seconds; t += 1 / 60.0)
            if (storm.Step(t, Places)) strikes.Add(storm.Strike!);
        return strikes;
    }

    [Fact]
    public void There_are_never_more_than_three_flashes_in_a_second()
    {
        for (int seed = 0; seed < 40; seed++)
        {
            var flashes = Watch(seed, 600).SelectMany(s => s.Flickers.Select(f => s.Start + f.At)
                .Concat(s.Sprite is null ? [] : [s.Start + s.Flickers[^1].At + SkySprite.Delay])).Order().ToArray();
            for (int i = 3; i < flashes.Length; i++) Assert.True(flashes[i] - flashes[i - 3] >= 1.0, $"four flashes within {flashes[i] - flashes[i - 3]:0.00} s");
        }
    }

    [Fact]
    public void It_flashes_now_and_then_near_its_places_and_ends_dark()
    {
        var strikes = Watch(7, 3600);
        Assert.InRange(strikes.Count, 400, 1100);
        Assert.InRange(strikes.Count(s => s.Bolt.Length > 0) / (float)strikes.Count, 0.07f, 0.18f);
        Assert.All(strikes, s =>
        {
            Assert.Contains(Places, p => Vec.Dot(p, s.Direction) > 0.9f);
            Assert.Equal(0f, s.Light(s.Start));
            Assert.InRange(s.Light(s.End), 0f, 0.004f);
            Assert.All(s.Bolt, b => Assert.InRange(b.From.Length(), 0.999f, 1.001f));
        });
        Assert.InRange(strikes.Zip(strikes.Skip(1), (a, b) => b.Start - a.End).Min(), 0.2, 10.0);
    }

    [Fact]
    public void Small_medium_and_large_parts_of_the_sky_light_up()
    {
        var reach = Watch(5, 6000).Select(s => s.Reach).ToArray();
        Assert.InRange(reach.Count(r => r < 0.3f) / (float)reach.Length, 0.36f, 0.48f);
        Assert.InRange(reach.Count(r => r > 0.6f) / (float)reach.Length, 0.17f, 0.27f);
    }

    [Fact]
    public void Sprites_are_rare_come_in_every_mix_and_stand_above_the_storm()
    {
        var strikes = Watch(3, 20000);
        var sprites = strikes.Where(s => s.Sprite is not null).ToArray();
        Assert.InRange(sprites.Length / (float)strikes.Count, 0.12f, 0.20f);
        Assert.Equal(7, sprites.Select(s => s.Sprite!.Forms).Distinct().Count());
        Assert.All(sprites, s =>
        {
            Assert.InRange(s.Sprite!.Upper.Length, 300, 60000);
            Assert.True(s.Sprite.Upper.Average(v => v.Position.Z) > s.Direction.Z);
            Assert.InRange(SkySprite.Light((float)(s.End - s.Start) - s.Flickers[^1].At, strands: true), 0f, 0.006f);
        });
    }

    [Fact]
    public void A_storm_in_front_of_the_camera_flashes_more_often()
    {
        var storm = new SkyStorm(11);
        Vec[] places = [Vec.UnitX, -Vec.UnitX, Vec.UnitY, -Vec.UnitY];
        int all = 0, seen = 0;
        for (double t = 0; t < 8000; t += 1 / 30.0)
            if (storm.Step(t, places, Vec.UnitX)) { all++; if (Vec.Dot(storm.Strike!.Direction, Vec.UnitX) > 0.9f) seen++; }
        Assert.InRange(seen / (float)all, 0.66f, 0.82f);
    }

    [Fact]
    public void A_quiet_sector_stays_dark_and_a_clock_that_jumps_starts_over()
    {
        var storm = new SkyStorm(3);
        for (double t = 0; t < 100; t += 0.1) Assert.False(storm.Step(t, []));
        for (double t = 0; t < 100; t += 0.1) storm.Step(t, Places);
        Assert.False(storm.Step(5, Places));
        Assert.Null(storm.Strike);
    }
}

/// <summary>The rocks that pass the sun: slow, the same for everyone, mostly covering only a part.</summary>
public sealed class SkyBodyTests
{
    private const float Sun = 0.035f;
    private static SkyBody Body(int seed, SkyBodyForm form = SkyBodyForm.Boulder) => new(form, seed, Vec.UnitX, Vec.UnitY, Sun * 1.8f, Sun * 2.15f, 1900, 7100, seed * 0.13f % 1f, seed * 0.37f % 1f, Vec.UnitZ);

    [Fact]
    public void Most_crossings_cover_a_part_and_a_few_the_whole_sun()
    {
        int part = 0, full = 0, none = 0;
        for (int seed = 0; seed < 30; seed++)
        {
            var body = Body(seed);
            for (int turn = 0; turn < 20; turn++)
            {
                float most = 0f;
                for (int s = 0; s < 1900; s += 4) most = Math.Max(most, body.Covered(turn * 1900.0 + s, Sun));
                if (most > 0.99f) full++; else if (most > 0.02f) part++; else none++;
            }
        }
        Assert.True(part > full && full > 30, $"part {part}, full {full}, none {none}");
        Assert.Equal(0, none);
    }

    [Fact]
    public void It_moves_smoothly_and_only_covers_the_sun_near_it()
    {
        var body = Body(4);
        for (double t = 0; t < 9000; t += 1)
        {
            Assert.InRange(Vec.Distance(body.Direction(t), body.Direction(t + 1)), 0f, 0.006f);
            Assert.InRange(MathF.Abs(body.Covered(t + 1, Sun) - body.Covered(t, Sun)), 0f, 0.08f);
        }
    }

    [Fact]
    public void Every_sector_has_an_eclipse_early_in_the_match_and_then_about_every_five_minutes()
    {
        var any = SectorLook.From(Game1.MenuSector);
        int all = 0, full = 0;
        for (uint seed = 1; seed <= 40; seed++)
        {
            var look = any with { Seed = seed * 7919u, HasSun = true };
            var bodies = SkyBody.Of(look);
            float sun = look.Sun.CoreDegrees * MathF.PI / 180f;
            int began = -1, last = 0, ended = 0;
            float most = 0f;
            for (int s = 0; s <= 3600; s++)
            {
                float covered = bodies.Max(b => b.Covered(s, sun));
                if (covered > 0f)
                {
                    if (began < 0) { began = s; Assert.True(s - ended <= (ended == 0 ? 180 : 420), $"seed {seed}: none from {ended} to {s}"); }
                    (most, last) = (Math.Max(most, covered), s);
                }
                else if (began >= 0 && s - last > 45)   // the rocks of a swarm pass one after the other: one eclipse
                {
                    Assert.True(last - began is >= 10 and <= 200, $"seed {seed}: {bodies[0].Form}+{bodies[1].Form} from {began} to {last}, {most:P0}");
                    all++; if (most > 0.99f) full++;
                    (began, ended, most) = (-1, last, 0f);
                }
            }
        }
        Assert.InRange(all, 40 * 10, 40 * 14);
        Assert.InRange(full / (float)all, 0.05f, 0.5f);
    }

    [Theory]
    [InlineData(0f, 2f, 1f, 1f), InlineData(3.1f, 2f, 1f, 0f), InlineData(0f, 0.5f, 1f, 0.25f), InlineData(1f, 1f, 1f, 0.391f)]
    public void Two_discs_overlap_as_they_should(float apart, float body, float sun, float share)
        => Assert.Equal(share, SkyBody.Overlap(apart, body, sun), 0.002f);

    [Fact]
    public void Every_form_is_a_different_ragged_shape_of_the_given_size()
    {
        var random = new Random(1);
        foreach (var form in Enum.GetValues<SkyBodyForm>())
        {
            float least = 9f, most = 0f;
            for (int i = 0; i < 4000; i++)
            {
                var d = Vec.Normalize(new Vec(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
                float r = SkyBody.Radius(form, 9, d);
                (least, most) = (Math.Min(least, r), Math.Max(most, r));
            }
            Assert.InRange(least, 0.08f, 0.85f);
            Assert.InRange(most, 0.75f, 1.2f);
        }
    }
}

/// <summary>The groups of rocks that circle a planet: they cross its face early and in turns, and stay far from the viewer and off the ground.</summary>
public sealed class PlanetGroupTests
{
    private static IEnumerable<SectorLook> Looks()
    {
        var any = SectorLook.From(Game1.MenuSector) with { HasSun = true };
        for (uint seed = 1; seed <= 40; seed++)
            yield return any with { Seed = seed * 7919u, Planet = new PlanetLook(PlanetWorld.Haven, Vec.Normalize(new Vec(0.3f, 0.9f, -0.33f)), seed % 2 == 0 ? 0.26f : 0.12f, 0f, PlanetWorld.Haven) };
    }

    [Fact]
    public void A_group_crosses_the_planet_within_three_minutes_and_the_two_take_turns()
    {
        foreach (var look in Looks())
        {
            var planet = look.Planet!.Value;
            var groups = PlanetGroup.Of(look);
            Assert.Equal(2, groups.Length);
            var middle = new PlanetGroup.Rock(Vec.Zero, 0.05f, Vec.UnitZ, 0f);
            bool Before(PlanetGroup g, double s)
            {
                var at = g.Place(middle, s);
                return Vec.Dot(at, planet.Direction) < 0f && (at - planet.Direction * Vec.Dot(at, planet.Direction)).Length() < 0.6f;
            }
            Assert.Contains(Enumerable.Range(0, 180), s => Before(groups[0], s));
            Assert.DoesNotContain(Enumerable.Range(0, 3600), s => Before(groups[0], s) && Before(groups[1], s));
        }
    }

    [Fact]
    public void No_rock_touches_the_ground_or_comes_near_the_viewer()
    {
        foreach (var look in Looks())
        {
            float away = 1f / MathF.Sin(look.Planet!.Value.HalfAngle);
            foreach (var group in PlanetGroup.Of(look))
                foreach (var rock in group.Rocks)
                    for (int s = 0; s < 1300; s += 13)
                    {
                        var at = group.Place(rock, s);
                        Assert.True(at.Length() - rock.Size > 1.1f, $"{at.Length()}");
                        Assert.True((at + look.Planet!.Value.Direction * away).Length() > 0.3f * away);
                    }
        }
    }

    [Fact]
    public void The_shadow_lies_on_the_side_of_the_sun_and_the_planet_darkens_what_is_behind_it()
    {
        var shadows = new PlanetShadows();
        var planet = Vec.UnitY;
        var sun = -Vec.UnitY;   // behind the viewer
        Assert.True(shadows.Add(new Vec(0.2f, -1.8f, 0f), 0.08f, sun, planet, 4f, 1f));
        shadows.Clear();
        Assert.False(shadows.Add(new Vec(0.2f, 1.8f, 0f), 0.08f, sun, planet, 4f, 1f));
        Assert.False(shadows.Add(new Vec(1.8f, -0.2f, 0f), 0.08f, sun, planet, 4f, 1f));
        Assert.Equal(1f, PlanetGroup.Lit(new Vec(0.2f, -1.8f, 0f), sun));
        Assert.Equal(0f, PlanetGroup.Lit(new Vec(0.2f, 1.8f, 0f), sun));
        Assert.Equal(1f, PlanetGroup.Lit(new Vec(1.5f, 1.8f, 0f), sun));
    }

    [Fact]
    public void The_ground_of_a_rock_points_outwards_and_has_every_size()
    {
        var ground = new SkyRockGround(1);
        Assert.All(ground.Points, p => Assert.InRange(p.Length(), 0.25f, 1.1f));
        Assert.Single(ground.Maps[^1][0]);
        var middle = ground.Maps[^1][4][0];   // the face toward +Z
        Assert.True(middle.B > 160, $"{middle}");

        // BR1 — a page reads it from a file.
        using var file = new MemoryStream();
        ground.Write(file);
        file.Position = 0;
        var read = new SkyRockGround(file);
        Assert.Equal(file.Length, file.Position);
        Assert.Equal((ground.Points, ground.Triangles, ground.FewPoints, ground.FewTriangles), (read.Points, read.Triangles, read.FewPoints, read.FewTriangles),
            (a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2) && a.Item3.SequenceEqual(b.Item3) && a.Item4.SequenceEqual(b.Item4));
        Assert.Equal(ground.Colours, read.Colours);
        Assert.Equal(ground.Maps, read.Maps);
    }

    [SkippableFact]
    public void The_rocks_follow_the_games_own_asteroids()
    {
        Require.Artwork();
        var made = new SkyRockGround(0);
        foreach (string stem in FamiliarRock.Stems)
        {
            var known = FamiliarRock.Read(Assets.AssetSources.Artwork, stem);
            Assert.True(known is not null, stem);
            var ground = new SkyRockGround(0, known);
            Assert.InRange(ground.Points.Max(p => p.Length()), 0.75f, 1.1f);
            // Not the made-up rock, and not a plain ball.
            Assert.True(ground.Points.Zip(made.Points).Average(p => Vector3.Distance(p.First, p.Second)) > 0.02f, stem);
            Assert.True(ground.Points.Max(p => p.Length()) - ground.Points.Min(p => p.Length()) > 0.05f, stem);
        }
    }

    [Fact]
    public void A_missing_asteroid_gives_a_made_up_rock()
        => Assert.Null(FamiliarRock.Read(new Assets.DirectoryAssetSource(Path.GetTempPath()), "no-such-rock"));
}
