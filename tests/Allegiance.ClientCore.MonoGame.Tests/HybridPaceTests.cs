using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Xunit;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>HX1 — the shorter hybrid explosions end sooner and are otherwise the same.</summary>
public sealed class HybridPaceTests
{
    public static TheoryData<string, int> Shorter()
    {
        var data = new TheoryData<string, int>();
        foreach (string pace in new[] { "B", "C" })
            for (int type = ExplosionType.Mine; type <= ExplosionType.LargeStation; type++) data.Add(pace, type);
        return data;
    }

    private static List<(VolumetricSubUnit Unit, float Thin)> Seen(HybridPace pace, int type, float elapsed)
    {
        var preset = ExplosionPresets.For(type);
        var seen = new List<(VolumetricSubUnit, float)>();
        foreach (var u in VolumetricExplosionSampler.SampleUnits(preset, elapsed, new SimVec(0, 0, 0), new SimVec(0, 0, 0)))
            if (pace.Fit(u, pace.End(preset.TotalDurationSeconds)) is { } fit)
                seen.Add((fit, VolumetricNearQuality.Thin(fit.Elapsed - fit.Born, fit.FilmLife)));
        return seen;
    }

    [Fact]
    public void The_present_length_changes_nothing()
    {
        Assert.Same(HybridPace.Long, HybridPace.Of(null));
        Assert.Same(HybridPace.Long, HybridPace.Of("nonsense"));
        Assert.Same(HybridPace.Short, HybridPace.Of(" c"));
        var preset = ExplosionPresets.For(ExplosionType.SmallShip);
        for (float t = 0f; t < 7f; t += 0.1f)
        {
            Assert.Equal(VolumetricExplosionSampler.SampleUnits(preset, t, default, default), Seen(HybridPace.Long, ExplosionType.SmallShip, t).Select(s => s.Unit));
            Assert.Equal(1f, HybridPace.Long.Smoke(t, 0f, HybridPace.Long.End(4.25f)));
        }
    }

    [Theory]
    [MemberData(nameof(Shorter))]
    public void Fire_and_smoke_are_gone_at_the_end_without_a_jump(string name, int type)
    {
        var pace = HybridPace.Of(name);
        float end = pace.End(ExplosionPresets.For(type).TotalDurationSeconds);
        Assert.Equal(0f, pace.Smoke(end, 1f, end));
        Assert.All(Seen(pace, type, end + 0.001f), s => Assert.True(s.Thin < 0.01f));
        const float frame = 1f / 60f;
        for (float t = 0f; t < end; t += frame)
        {
            Assert.InRange(pace.Smoke(t, 0f, end) - pace.Smoke(t + frame, 0f, end), 0f, 0.1f);
            var next = Seen(pace, type, t + frame);
            foreach (var (unit, thin) in Seen(pace, type, t))
            {
                float later = next.Where(n => n.Unit.Seed == unit.Seed && n.Unit.Born == unit.Born).Select(n => n.Thin).FirstOrDefault();
                Assert.InRange(thin - later, -1e-4f, 0.1f);
            }
        }
    }

    [Theory]
    [InlineData("B", 2.4f)]
    [InlineData("C", 1.2f)]
    public void A_small_ship_looks_as_before_until_its_end_draws_near(string name, float until)
    {
        var pace = HybridPace.Of(name);
        float end = pace.End(ExplosionPresets.For(ExplosionType.SmallShip).TotalDurationSeconds);
        for (float t = 0f; t < until; t += 0.05f)
        {
            Assert.Equal(1f, pace.Smoke(t, 0f, end));
            foreach (var before in Seen(HybridPace.Long, ExplosionType.SmallShip, t))
                if (before.Unit.Born < 0.4f && t - before.Unit.Born <= before.Unit.FilmLife)
                    Assert.Contains(before, Seen(pace, ExplosionType.SmallShip, t));
        }
    }

    [Fact]
    public void A_small_ship_takes_about_four_and_about_three_seconds()
    {
        float native = ExplosionPresets.For(ExplosionType.SmallShip).TotalDurationSeconds;
        Assert.Equal(4.25f, HybridPace.Native.End(native), 2);
        Assert.InRange(HybridPace.Short.End(native), 2.8f, 3.1f);
    }
}
