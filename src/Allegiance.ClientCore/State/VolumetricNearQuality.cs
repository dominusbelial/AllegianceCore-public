namespace Allegiance.ClientCore.State;

/// <summary>
/// FX2 — how the raymarched explosion is sampled when <c>visuals.explosions.ejecta</c> is on. The
/// P579/P834 policy (<see cref="VolumeLod"/>, <see cref="VolumeScreenPolicy"/>) gives a volume
/// fewer steps and less resolution the bigger it is on screen, so the blast next to the player is
/// the softest one. Here every volume starts at full resolution with MORE steps the bigger it is,
/// and only the total cost is capped.
/// <para>When the total is over budget the whole frame moves down one <see cref="Ladder"/> rung.
/// A rung limits how many pixels across a volume may be marched and how many steps it takes. Only
/// volumes larger than the limit lose resolution, and they keep at least half of it, so a big
/// volume never ends up coarser than that, nor with fewer steps than a small one.</para>
/// Pure and unit-testable.
/// </summary>
public static class VolumetricNearQuality
{
    /// <summary>The compiled near shader (<c>Shaders/VolumetricNear.fx</c>).</summary>
    public const string ShaderPath = "Content/Shaders/VolumetricNear.ogl.mgfxo";

    /// <summary>UL2 — the fire of the Ultra look (<c>Shaders/VolumetricUltra.fx</c>), sampled by the same rules.</summary>
    public const string UltraShaderPath = "Content/Shaders/VolumetricUltra.ogl.mgfxo";

    /// <summary>EDGE in the shader: the share of a volume's radius that can hold anything visible.</summary>
    public const float Edge = 0.85f;

    /// <summary>A volume is dropped for the last part of its smoke tail, once its density is below
    /// this square root of the full one (the shader squares it).</summary>
    public const float MinThin = 0.15f;

    /// <summary>Coverage (diameter / viewport height) from which a volume may take the most steps.
    /// Below it the finest noise octave is smaller than a pixel and 48 already over-sample it.</summary>
    public const float MedMinFraction = 0.10f;

    /// <summary><see cref="VolumeBudget.MaxPixelStepsFor"/> counts a square of twice the real
    /// diameter for each volume: 16/pi times the pixels of the disc that is marched. This plan counts
    /// the disc, so this share of that budget is the same work.</summary>
    public const float TrueShare = MathF.PI / 16f;

    /// <summary>A frame with one blast may spend this many times the budget of a crowded one.</summary>
    public const float LoneBlastFactor = 2f;

    /// <summary>The extra budget shrinks with each further blast and is gone at this many.</summary>
    public const int CrowdBlasts = 5;

    /// <summary>One volume: true projected diameter in pixels, and the pixels of the frame it can cover.</summary>
    public readonly record struct Volume(float DiameterPx, float AreaPx);

    public readonly record struct Choice(VolumeRenderScale Scale, VolumeLod.Level Level);

    /// <summary>Best first: the most pixels across a volume may be marched, and the most steps.</summary>
    public static readonly (float MaxMarchedPx, VolumeLod.Level MaxLevel)[] Ladder =
    [
        (float.PositiveInfinity, VolumeLod.Level.Med), (float.PositiveInfinity, VolumeLod.Level.Low),
        (512f, VolumeLod.Level.Med), (512f, VolumeLod.Level.Low),
        (256f, VolumeLod.Level.Low), (256f, VolumeLod.Level.Minimal),
        (128f, VolumeLod.Level.Low), (128f, VolumeLod.Level.Minimal), (64f, VolumeLod.Level.Minimal),
    ];

    /// <summary>Pixel-steps a frame with <paramref name="blasts"/> live blasts may march.</summary>
    public static float BudgetFor(int width, int height, int blasts)
    {
        float crowd = Math.Clamp((blasts - 1) / (float)(CrowdBlasts - 1), 0f, 1f);
        return VolumeBudget.MaxPixelStepsFor(width, height) * TrueShare * (LoneBlastFactor + (1f - LoneBlastFactor) * crowd);
    }

    /// <summary>What is left of a volume's density after <paramref name="age"/> seconds: 1 through
    /// its film, then down to 0 over the smoke tail. The shader applies the square.</summary>
    public static float Thin(float age, float filmLife) =>
        Math.Clamp(1f - (age - filmLife) / VolumetricExplosionSampler.SmokeTailSeconds, 0f, 1f);

    /// <summary>A volume <paramref name="radius"/> units across at <paramref name="distance"/>.
    /// <paramref name="pixelsPerUnit"/> is viewport height × projection M22, i.e. the DIAMETER in
    /// pixels of a radius-1 volume at distance 1.</summary>
    public static Volume Measure(float radius, float distance, float pixelsPerUnit, float viewportPixels)
    {
        float diameter = Math.Max(1f, radius * pixelsPerUnit / Math.Max(1e-4f, distance));
        return new Volume(diameter, Math.Min(diameter * diameter * (MathF.PI / 4f), viewportPixels));
    }

    /// <summary>Resolution and steps for every volume, with the total within
    /// <paramref name="budget"/> wherever the ladder allows it. <paramref name="into"/>: an array of that size to use again.</summary>
    public static Choice[] Plan(IReadOnlyList<Volume> volumes, float viewportHeight, float budget, Choice[]? into = null)
    {
        var plan = into is not null && into.Length == volumes.Count ? into : new Choice[volumes.Count];
        foreach (var rung in Ladder)
        {
            for (int i = 0; i < plan.Length; i++) plan[i] = At(volumes[i], viewportHeight, rung);
            if (Cost(volumes, plan) <= budget) break;
        }
        return plan;
    }

    private static Choice At(Volume v, float viewportHeight, (float MaxMarchedPx, VolumeLod.Level MaxLevel) rung)
    {
        var level = v.DiameterPx >= MedMinFraction * viewportHeight ? VolumeLod.Level.Med : VolumeLod.Level.Minimal;
        var scale = v.DiameterPx <= rung.MaxMarchedPx ? VolumeRenderScale.Full
            : v.DiameterPx <= rung.MaxMarchedPx * 2f ? VolumeRenderScale.Half
            : VolumeRenderScale.Quarter;
        return new Choice(scale, level > rung.MaxLevel ? rung.MaxLevel : level);
    }

    /// <summary>Total pixel-steps of a plan.</summary>
    public static float Cost(IReadOnlyList<Volume> volumes, IReadOnlyList<Choice> plan)
    {
        float total = 0f;
        for (int i = 0; i < plan.Count; i++)
            total += volumes[i].AreaPx * VolumeScreenPolicy.AreaFactor(plan[i].Scale) * VolumeLod.TotalSteps(plan[i].Level);
        return total;
    }
}
