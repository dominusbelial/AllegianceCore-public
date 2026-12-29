using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>HX1 — a hybrid explosion lasts as long as the original's.</summary>
public sealed class HybridLengthTests
{
    private const float Frame = 1f / 60f;

    public static TheoryData<int> Types()
    {
        var data = new TheoryData<int>();
        for (int type = ExplosionType.Mine; type <= ExplosionType.LargeStation; type++) data.Add(type);
        return data;
    }

    private static List<(VolumetricSubUnit Unit, float Thin)> Fire(int type, float elapsed)
    {
        var preset = ExplosionPresets.For(type);
        return [.. VolumetricExplosionSampler.SampleUnits(preset, elapsed, default, default)
            .Select(u => HybridLength.Fit(u, HybridLength.End(preset), HybridLength.Fade(preset)))
            .Select(u => (u, VolumetricNearQuality.Thin(u.Elapsed - u.Born, u.FilmLife)))];
    }

    private static ExplosionEjecta Ejecta(int type, float elapsed)
    {
        var blast = new ExplosionEntity { Type = type, ClusterId = 1, Position = new(0, 0, -500), ReceivedLocalMs = 0 };
        var ejecta = new ExplosionEjecta();
        ejecta.Observe([blast], 0);
        long now = (long)MathF.Round(elapsed * 1000);
        ejecta.Observe(elapsed < ExplosionPresets.For(type).TotalDurationSeconds ? [blast] : [], now);
        ejecta.Gather(1, Vector3.Zero, Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up), EffectsDetail.High);
        return ejecta;
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void Nothing_is_left_when_the_original_is_over(int type)
    {
        float end = ExplosionPresets.For(type).TotalDurationSeconds;
        Assert.Equal(end, HybridLength.End(ExplosionPresets.For(type)));
        Assert.All(Fire(type, end + 0.001f), f => Assert.True(f.Thin < 0.01f));
        var after = Ejecta(type, end + 0.001f);
        Assert.Empty(after.SmokeBehind);
        Assert.Empty(after.SmokeInFront);
        Assert.Empty(after.Debris);
        Assert.Empty(after.Sparks);
        // And it does not stop early: just before the fade there still is fire.
        Assert.Contains(Fire(type, end - HybridLength.Fade(ExplosionPresets.For(type)) - 0.01f), f => f.Thin == 1f);
    }

    [Fact]
    public void The_times_the_owner_was_told()
    {
        Assert.Equal(4.25f, HybridLength.End(ExplosionPresets.For(ExplosionType.SmallShip)), 3);
        Assert.Equal(5.25f, HybridLength.End(ExplosionPresets.For(ExplosionType.BigShip)), 3);
        Assert.Equal(7.65f, HybridLength.End(ExplosionPresets.For(ExplosionType.LargeStation)), 3);
    }

    /// <summary>In the fade every ball only gets thinner, step by step, and none begins.</summary>
    [Theory]
    [MemberData(nameof(Types))]
    public void It_ends_in_one_even_fade(int type)
    {
        var preset = ExplosionPresets.For(type);
        float end = HybridLength.End(preset), fade = HybridLength.Fade(preset);
        for (float t = 0f; t < end; t += Frame)
        {
            Assert.InRange(HybridLength.Smoke(t, 0f, end, fade) - HybridLength.Smoke(t + Frame, 0f, end, fade), 0f, 0.1f);
            var now = Fire(type, t);
            var next = Fire(type, t + Frame);
            foreach (var (unit, thin) in now)
            {
                float later = next.Where(n => n.Unit.Born == unit.Born).Select(n => n.Thin).FirstOrDefault();
                Assert.InRange(thin - later, -1e-4f, 0.12f);
            }
            if (t <= end - fade) continue;
            Assert.All(now, f => Assert.True(f.Thin < 1f && f.Unit.Elapsed - f.Unit.Born >= f.Unit.FilmLife));
            Assert.True(next.Count <= now.Count);
        }
    }

    /// <summary>The films start when the original's do, and those of the first half run at their own speed.</summary>
    [Fact]
    public void A_small_ship_looks_as_before_until_its_end_draws_near()
    {
        var preset = ExplosionPresets.For(ExplosionType.SmallShip);
        for (float t = 0f; t < 2.4f; t += 0.05f)
        {
            var before = VolumetricExplosionSampler.SampleUnits(preset, t, default, default);
            var now = Fire(ExplosionType.SmallShip, t);
            Assert.Equal(before.Select(u => u.Born), now.Select(f => f.Unit.Born));
            for (int i = 0; i < before.Count; i++)
                if (t - before[i].Born <= before[i].FilmLife && before[i].Born <= 1.75f) Assert.Equal(before[i], now[i].Unit);
            Assert.Equal(1f, HybridLength.Smoke(t, 0f, HybridLength.End(preset), HybridLength.Fade(preset)));
        }
    }

    [Fact]
    public void A_small_ring_has_fewer_cells_and_one_outside_the_picture_none()
    {
        var view = Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up);
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60), 16f / 9f, 1f, 10000f);
        int Cells(Vector3 at) => ShockRingRenderer.CellsFor(new(at, Vector3.Right * 70, Vector3.Up * 70, Color.White), view, projection);
        Assert.Equal(ShockRingRenderer.Cells, Cells(new(0, 0, -400)));
        Assert.Equal(ShockRingRenderer.Cells, Cells(new(0, 0, -30)));    // around the eye
        Assert.Equal(4, Cells(new(0, 0, -3000)));
        Assert.Equal(2, Cells(new(0, 0, -9000)));
        Assert.Equal(0, Cells(new(0, 0, 400)));
        Assert.Equal(0, Cells(new(2000, 0, -400)));
        Assert.Equal(0, Cells(new(0, -2000, -400)));
        // One that reaches into the picture from outside is kept.
        Assert.NotEqual(0, Cells(new(400f * MathF.Tan(MathHelper.ToRadians(30)) * 16f / 9f + 60f, 0, -400)));
    }
}
