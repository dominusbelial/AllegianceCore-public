using System;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One evenly lit nozzle opening: a disc in the nozzle's plane, spanned by two half-axes.</summary>
public readonly record struct EngineDiscView(SimVec Position, SimVec AxisA, SimVec AxisB, Vector3 Rgb, float Opacity);

/// <summary>NG4C — the calmer engine look (<c>visuals.engine.nozzleGlow</c>, default off, no native
/// equivalent). Each nozzle gets an even, near-white disc that fills its opening, and a soft halo that faces
/// the camera. The glow level mostly changes the halo; the disc brightens only a little. Both are alpha
/// blended, not added, so overlapping halos can never be brighter than one halo's own colour. While the
/// afterburner fires, the native decal is drawn instead.</summary>
public static class EngineCalmGlow
{
    /// <summary>Halo colour without a side tint.</summary>
    public static readonly Vector3 Blue = new(0.30f, 0.55f, 1f);

    /// <summary>Halo opacity in the centre at level 1, and the power of the level it follows.</summary>
    public const float HaloOpacity = 1f, HaloLevelPower = 1.5f;

    /// <summary>Halo half-extent at level 1, in model units: at least <see cref="HaloReach"/>, and
    /// <see cref="HaloPerRadius"/> disc radii on large nozzles.</summary>
    public const float HaloReach = 1.0f, HaloPerRadius = 3.2f;

    /// <summary>Largest halo half-extent as a fraction of the distance to the next nozzle, so the light sinks
    /// between them. Above 1 the halos overlap, which their blending caps.</summary>
    public const float HaloSpacingFraction = 1.45f;

    /// <summary>Halo size just above level 0, relative to its size at level 1.</summary>
    public const float HaloSmallest = 0.6f;

    /// <summary>Disc opacity just after it lights, and at level 1.</summary>
    public const float DiscLow = 0.62f, DiscHigh = 0.84f;

    /// <summary>Below this level the disc fades out.</summary>
    public const float DiscLitLevel = 0.2f;

    /// <summary>The halo of one nozzle; <paramref name="modelScale"/> is the scale the hull is drawn at.</summary>
    public static EngineHaloView Halo(SimVec position, in EngineNozzle nozzle, float modelScale, float value, Vector3? sideColor)
    {
        value = Math.Clamp(value, 0f, 1f);
        float full = MathF.Min(MathF.Max(HaloReach, nozzle.Radius * HaloPerRadius), nozzle.Spacing * HaloSpacingFraction);
        return new EngineHaloView(position, full * modelScale * (HaloSmallest + (1f - HaloSmallest) * value),
            sideColor is { } side ? EngineFactionGlow.HaloTint(side) : Blue, HaloOpacity * MathF.Pow(value, HaloLevelPower),
            TowardEye: nozzle.Radius * modelScale);
    }

    /// <summary>The disc of one nozzle, facing along the ship's axis.</summary>
    public static EngineDiscView Disc(SimVec position, in EngineNozzle nozzle, float modelScale, float value,
        SimVec right, SimVec up, Vector3 haloTint)
    {
        value = Math.Clamp(value, 0f, 1f);
        float lit = MathF.Min(1f, value / DiscLitLevel);
        float half = nozzle.Radius * modelScale;
        return new EngineDiscView(position, right * half, up * half, Vector3.Lerp(Vector3.One, haloTint, 0.12f),
            lit * lit * (3f - 2f * lit) * (DiscLow + (DiscHigh - DiscLow) * value));
    }

    /// <summary>The disc texture's opacity at a distance from its centre (1 = the quad's edge): even, with a
    /// narrow soft rim.</summary>
    public static float DiscCoverage(float distance)
    {
        float t = Math.Clamp((1f - distance) / 0.2f, 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
