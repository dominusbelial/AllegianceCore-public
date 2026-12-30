using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.SinglePlayer;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class Look1EffectsTests
{
    private static ExplosionEntity Blast(int type = 3, short sector = 1, long received = 1000) =>
        new() { Type = type, ClusterId = sector, ReceivedLocalMs = received, Position = new(100, 50, 0), Velocity = new(10, 0, 0) };

    [Fact]
    public void Low_bypasses_flashes_and_invalid_or_other_sector_events_are_ignored()
    {
        var lights = new EffectLights { Detail = EffectsDetail.Low };
        lights.Explosion(Blast(), 1, 1050, Vector3.Zero);
        lights.Impact(new() { ClusterId = 1, ReceivedLocalMs = 1000 }, 1, 1050, Vector3.Zero);
        Assert.Equal(0, lights.Count);
        lights.Detail = EffectsDetail.High;
        lights.Explosion(Blast(sector: 2), 1, 1050, Vector3.Zero);
        lights.Explosion(Blast(type: 0), 1, 1050, Vector3.Zero);
        lights.Explosion(Blast(type: 8), 1, 1050, Vector3.Zero);
        lights.Explosion(Blast(received: 1100), 1, 1050, Vector3.Zero);
        lights.Explosion(Blast(), 1, 1650, Vector3.Zero);
        Assert.Equal(0, lights.Count);
    }

    [Fact]
    public void Station_flash_drifts_in_camera_relative_space_and_expires()
    {
        var lights = new EffectLights { Detail = EffectsDetail.High };
        lights.Explosion(Blast(type: 7), 1, 1100, new(100, 40, 0));
        Assert.Equal(1, lights.Count);
        Assert.Equal(1, lights.Select(Vector3.Zero, 10));
        Assert.Equal(new Vector3(1, 10, 0), new Vector3(lights.Positions[0].X, lights.Positions[0].Y, lights.Positions[0].Z));
        Assert.Equal(1750, lights.Positions[0].W);
        float early = lights.Colors[0].X;
        lights.Clear();
        lights.Explosion(Blast(type: 7), 1, 1500, Vector3.Zero);
        lights.Select(Vector3.Zero, 10);
        Assert.InRange(lights.Colors[0].X, 0, early);
        lights.Clear();
        Assert.All(lights.Positions, p => Assert.Equal(Vector4.Zero, p));
        lights.Explosion(Blast(type: 7), 1, 1650, Vector3.Zero);
        Assert.Equal(0, lights.Count);
    }

    [Theory]
    [InlineData(EffectsDetail.Medium)]
    [InlineData(EffectsDetail.High)]
    public void Light_budget_keeps_nearby_bright_events(EffectsDetail detail)
    {
        var lights = new EffectLights { Detail = detail };
        for (int i = 0; i < 200; i++)
        {
            var blast = Blast(); blast.Position = new(100000 + i * 100, 0, 0);
            lights.Explosion(blast, 1, 1000, Vector3.Zero);
        }
        lights.Explosion(Blast(type: 7), 1, 1000, Vector3.Zero);
        Assert.Equal(EffectLights.MaxLights, lights.Count);
        Assert.Equal(1, lights.Select(Vector3.Zero, 10));
        Assert.Equal(1750, lights.Positions[0].W);
    }

    /// <summary>UL1 — in a battle every hull has its own light, however far from the camera it is.</summary>
    [Fact]
    public void Each_hull_takes_the_four_blasts_that_light_it_most()
    {
        var lights = new EffectLights();
        for (int i = 0; i < 40; i++)
        {
            var blast = Blast(); (blast.Position, blast.Velocity) = (new(i * 1000, 0, 0), default);
            lights.Explosion(blast, 1, 1000, Vector3.Zero);
        }
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(1, lights.Select(new(i * 1000 + 60, 0, 0), 10));
            Assert.Equal(i * 1000, lights.Positions[0].X);
        }
        Assert.Equal(0, lights.Select(new(500, 0, 0), 10));                     // between two blasts
        Assert.All(lights.Colors, c => Assert.Equal(Vector4.Zero, c));
        Assert.Equal(4, lights.Select(new(5000, 0, 0), 2500));                  // a large hull is touched by more than four
        lights.Clear();
        for (int i = 0; i < 9; i++)
        {
            var blast = Blast(); (blast.Position, blast.Velocity) = (new(20 * (9 - i), 0, 0), default);
            lights.Explosion(blast, 1, 1000, Vector3.Zero);
        }
        Assert.Equal(4, lights.Select(Vector3.Zero, 0));
        Assert.Equal([20f, 40f, 60f, 80f], lights.Positions.Select(p => p.X));  // strongest first
        lights.SelectNone();
        Assert.All(lights.Positions, p => Assert.Equal(Vector4.Zero, p));
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void Film_light_burns_as_long_as_the_fire_and_reaches_by_size(int type)
    {
        var preset = ExplosionPresets.For(type);
        long end = 1000 + (long)(preset.TotalDurationSeconds * 1000);
        float At(long now)
        {
            var lights = new EffectLights { Film = true };
            var blast = Blast(type); (blast.Position, blast.Velocity) = (default, default);
            lights.Explosion(blast, 1, now, Vector3.Zero);
            lights.Select(Vector3.Zero, 1);
            Assert.All(lights.Colors, c => Assert.True(float.IsFinite(c.X) && c.X >= 0 && c.Y >= 0 && c.Z >= 0));
            return lights.Colors[0].X + lights.Colors[0].Y + lights.Colors[0].Z;
        }
        Assert.True(At(1000) > At(1200) && At(1200) > At((1000 + end) / 2) && At((1000 + end) / 2) > 0);
        Assert.InRange(At(end - 40), 0, 0.02f);                                  // it goes out, it is not cut off
        Assert.Equal(0, At(end + 1));
        Assert.InRange(EffectLights.FilmRange(preset), 150, 6000);
        if (type == 7) Assert.Equal(6000, EffectLights.FilmRange(preset));
    }

    [Fact]
    public void Shield_and_hull_flashes_keep_distinct_colours_and_short_lifetimes()
    {
        var lights = new EffectLights();
        var hit = new HullHitEntity { ClusterId = 1, ReceivedLocalMs = 1000, Radius = 20, Normal = new(0, 0, 1) };
        lights.Impact(hit, 1, 1050, Vector3.Zero);
        lights.Select(Vector3.Zero, 20);
        Assert.True(lights.Colors[0].X > lights.Colors[0].Z);
        hit.AbsorbedByShield = true;
        lights.Clear();
        lights.Impact(hit, 1, 1050, Vector3.Zero);
        lights.Select(Vector3.Zero, 20);
        Assert.True(lights.Colors[0].Z > lights.Colors[0].X);
        lights.Clear();
        lights.Impact(hit, 1, 1160, Vector3.Zero);
        Assert.Equal(0, lights.Count);
    }

    [Fact]
    public void P729_requires_measured_headroom_for_high_and_steps_down_to_low()
    {
        var run = new BenchmarkRun { Rendered = true, CpuMs = 4, GpuMs = 5, FpsOnePercentLow = 90 };
        var high = BenchmarkPolicy.Recommend(run, SkirmishSize.Medium);
        Assert.Equal(EffectsDetail.High, high.EffectsQuality);
        Assert.True(high.Bloom);
        Assert.Equal(EffectsDetail.Medium, BenchmarkPolicy.Recommend(run with { GpuMs = null }, SkirmishSize.Medium).EffectsQuality);
        Assert.Equal(EffectsDetail.Low, BenchmarkPolicy.Recommend(run with { GpuMs = 25 }, SkirmishSize.Medium).EffectsQuality);
        var low = BenchmarkPolicy.StepDown(high);
        Assert.Equal(EffectsDetail.Low, low.EffectsQuality);
        Assert.False(low.Bloom);
        Assert.Contains(low.Reasons, r => r.Setting == "Effects quality" && r.Value == "Low");
        Assert.Contains("effectsQuality", ShareSettings.From(low).ChangedFrom(ShareSettings.From(high)));
    }

    [Fact]
    public void Quality_preferences_round_trip_and_invalid_values_normalize()
    {
        string path = Path.Combine(Path.GetTempPath(), "look1-" + Guid.NewGuid() + ".json");
        try
        {
            new UpscalingSettings { Effects = EffectsDetail.High }.Save(path);
            Assert.Equal(EffectsDetail.High, UpscalingSettings.Load(path).Effects);
            File.WriteAllText(path, "{\"Effects\":900}");
            Assert.Equal(EffectsDetail.Medium, UpscalingSettings.Load(path).Effects);
            File.WriteAllText(path, "{}");
            Assert.Equal(EffectsDetail.Medium, UpscalingSettings.Load(path).Effects);
        }
        finally { File.Delete(path); }
    }
}
