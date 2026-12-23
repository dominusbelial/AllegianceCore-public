using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Xunit;
using static Allegiance.ClientCore.State.VolumetricNearQuality;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>FX2 — the raymarched blast nearest the player must not be the softest one.</summary>
public sealed class VolumetricNearQualityTests
{
    private static Volume Ball(float diameterPx, float viewportPixels = 960f * 540f) => Measure(diameterPx, 1f, 1f, viewportPixels);
    private static float Marched(Volume v, Choice c) => v.DiameterPx / (int)c.Scale;

    [Fact]
    public void A_blast_over_half_the_screen_keeps_full_resolution_where_the_old_policy_halved_it()
    {
        // One fighter blast 2 s in: nine volumes, together about half of the 540-line frame.
        var volumes = Enumerable.Repeat(Ball(165f), 9).ToArray();
        var plan = Plan(volumes, 540f, BudgetFor(960, 540, 1));
        Assert.All(plan, c => Assert.Equal(VolumeRenderScale.Full, c.Scale));
        Assert.All(plan, c => Assert.True(VolumeLod.TotalSteps(c.Level) >= 64));
        Assert.Equal(VolumeRenderScale.Half, VolumeScreenPolicy.ScaleForDiameterFraction(165f * 2f / 540f));   // P834 doubles it
    }

    [Theory]
    [InlineData(960, 540)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public void Bigger_on_screen_never_means_fewer_steps_or_a_much_coarser_image(int w, int h)
    {
        foreach (float budgetShare in new[] { 1f, 0.5f, 0.25f })
        {
            var volumes = Enumerable.Range(1, 30).Select(i => Ball(h * i / 20f, (float)w * h)).ToArray();
            var plan = Plan(volumes, h, BudgetFor(w, h, 1) * budgetShare);
            for (int i = 1; i < plan.Length; i++)
            {
                Assert.True(plan[i].Level >= plan[i - 1].Level);
                Assert.True(Marched(volumes[i], plan[i]) >= 0.5f * Marched(volumes[i - 1], plan[i - 1]));
            }
        }
    }

    [Theory]
    [InlineData(1, 1f)]      // one volume filling the frame
    [InlineData(4, 1f)]
    [InlineData(16, 0.5f)]
    [InlineData(40, 0.12f)]  // a crowd
    public void The_total_stays_within_the_budget(int count, float coverage)
    {
        foreach (var (w, h) in new[] { (960, 540), (1920, 1080), (2560, 1440), (3840, 2160) })
        {
            var volumes = Enumerable.Repeat(Ball(coverage * h, (float)w * h), count).ToArray();
            float budget = BudgetFor(w, h, count > 16 ? CrowdBlasts : 1);
            Assert.InRange(Cost(volumes, Plan(volumes, h, budget)), 1f, budget);
        }
    }

    [Fact]
    public void A_crowd_gets_the_old_budget_in_true_pixels_and_a_lone_blast_twice_that()
    {
        float old = VolumeBudget.MaxPixelStepsFor(1920, 1080) * MathF.PI / 16f;
        Assert.Equal(old, BudgetFor(1920, 1080, CrowdBlasts), 0);
        Assert.Equal(2f * old, BudgetFor(1920, 1080, 1), 0);
        Assert.Equal(2f * old, BudgetFor(1920, 1080, 0), 0);
        Assert.Equal(old, BudgetFor(1920, 1080, 100), 0);
        Assert.InRange(BudgetFor(1920, 1080, 3), old * 1.4f, old * 1.6f);
    }

    [Fact]
    public void The_ladder_only_goes_down()
    {
        for (int i = 1; i < Ladder.Length; i++)
        {
            Assert.True(Ladder[i].MaxMarchedPx <= Ladder[i - 1].MaxMarchedPx);
            Assert.True(Ladder[i].MaxMarchedPx < Ladder[i - 1].MaxMarchedPx || Ladder[i].MaxLevel < Ladder[i - 1].MaxLevel);
        }
        var tiny = Enumerable.Repeat(Ball(400f), 40).ToArray();
        Assert.All(Plan(tiny, 540f, 0f), c => Assert.Equal(new Choice(VolumeRenderScale.Quarter, VolumeLod.Level.Minimal), c));
    }

    [Fact]
    public void The_smoke_tail_thins_from_the_end_of_the_film_to_nothing()
    {
        Assert.Equal(1f, Thin(0.5f, 1.5f));
        Assert.Equal(1f, Thin(1.5f, 1.5f));
        Assert.Equal(0.5f, Thin(1.5f + VolumetricExplosionSampler.SmokeTailSeconds / 2f, 1.5f), 3);
        Assert.Equal(0f, Thin(1.5f + VolumetricExplosionSampler.SmokeTailSeconds, 1.5f), 3);
    }

    // The shader.

    private static string Root()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "AllegianceCore.slnx"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("repository root not found");
    }

    private static string Source(string name) => File.ReadAllText(Path.Combine(Root(), "src/Allegiance.ClientCore.Game/Shaders", name));
    private static byte[] Compiled(string name) =>
        File.ReadAllBytes(Path.Combine(Root(), "src/Allegiance.ClientCore.MonoGame/Content/Shaders", name));

    private static float Define(string name) =>
        float.Parse(Regex.Match(Source("VolumetricNear.fx"), $@"#define {name} ([\d.]+)").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Shader_constants_match_the_code_that_sizes_the_quads()
    {
        Assert.Equal(Edge, Define("EDGE"));
        Assert.Equal(VolumetricExplosionSampler.SmokeTailSeconds, Define("TAIL_SECONDS"));
        // Outside EDGE even the densest noise (about 0.8) leaves nothing, so cutting there shows no rim.
        float t = (Edge - 0.35f) / 0.65f, body = 1f - t * t * (3f - 2f * t);
        Assert.True(body < (1f - 0.8f) * Define("EROSION"));
    }

    [Fact]
    public void Opacity_follows_the_path_length_and_not_the_step_count()
    {
        // The per-step extinction is EXTINCTION x path share / steps: summed over the steps they cancel.
        float Opacity(float pathShare, int steps, float density)
        {
            float trans = 1f;
            for (int i = 0; i < steps; i++) trans *= MathF.Exp(-density * Define("EXTINCTION") * pathShare / steps);
            return 1f - trans;
        }
        Assert.Equal(Opacity(0.3f, 48, 0.2f), Opacity(0.3f, 128, 0.2f), 3);
        Assert.True(Opacity(0.05f, 64, 0.3f) < 0.5f * Opacity(0.5f, 64, 0.3f));   // a hull close behind: thin, not a flat disc
        Assert.Contains("stepShare = thin * thin * span * EDGE / (2.0 * i.Radius) / steps", Source("VolumetricNear.fx"));
    }

    [Fact]
    public void Compiled_shader_is_its_own_effect_and_matches_the_source()
    {
        byte[] near = Compiled("VolumetricNear.ogl.mgfxo"), stock = Compiled("Volumetric.ogl.mgfxo");
        // MonoGame caches effects by this key: with the stock key the near shader would never load.
        Assert.NotEqual(stock[6..10], near[6..10]);
        string recorded = System.Text.Encoding.ASCII.GetString(Compiled("VolumetricNear.fx.sha256")).Trim();
        byte[] fx = File.ReadAllBytes(Path.Combine(Root(), "src/Allegiance.ClientCore.Game/Shaders/VolumetricNear.fx"));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(fx)), recorded);
        for (int i = 0; i < VolumeLod.LevelCount; i++)
            Assert.Contains(VolumeLod.TechniqueName((VolumeLod.Level)i), System.Text.Encoding.Latin1.GetString(near));
        Assert.False(VisualFlags.Find(VisualFlags.ExplosionEjectaKey)!.DefaultOn);
    }
}
