using System.Numerics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>SU1 — how strong the glow around the sun is. A graphics setting, for players who are sensitive to bright light.</summary>
public enum SunGlare
{
    /// <summary>Only the sun's disc: no glow, no light over the scene, no bright rims.</summary>
    Off,
    Low,
    Normal,
}

/// <summary>SU1 — the kinds of sun a sector can have.</summary>
public enum SunKind
{
    /// <summary>The colour of the sector's light as it is, where that light fits none of the others.</summary>
    Plain,
    /// <summary>Large and gold.</summary>
    Gold,
    /// <summary>Middle-sized, almost white with a warm glow.</summary>
    WarmWhite,
    /// <summary>Small, hard and blue-white.</summary>
    BlueWhite,
    /// <summary>Dim and red.</summary>
    Ember,
}

/// <summary>
/// SU1 — the sun of a sector, worked out from its <see cref="SectorLook"/> and nothing else, so everybody sees the same one.
/// It is only a picture: the light on the hulls stays native's (<see cref="SectorLook.SunColour"/>). Colours are as displayed.
/// </summary>
/// <param name="Glow">Colour of the glow, brightest channel 1.</param>
/// <param name="CoreDegrees">Angle from the middle within which the sun is brighter than white.</param>
/// <param name="Halo">Strength of the glow next to the core.</param>
/// <param name="Wide">Strength of the glow that reaches across the sky.</param>
public readonly record struct SunLook(SunKind Kind, Vector3 Glow, float CoreDegrees, float Halo, float Wide)
{
    /// <summary>The light colour wins: a sun's hue stays within this distance (in turns) of the sector's light.</summary>
    public const float MaxHueDistance = 0.10f;
    /// <summary>Below this saturation a light counts as white and leaves the choice of a pale hue to the sun.</summary>
    public const float WhiteLight = 0.12f;
    /// <summary>The strongest tint a sun may have over a white light.</summary>
    public const float MaxTintOverWhite = 0.40f;

    private static readonly (SunKind Kind, float Hue, float Saturation, float Small, float Large, float Halo, float Wide)[] Kinds =
    [
        (SunKind.Gold, 0.092f, 0.56f, 2.2f, 2.6f, 0.78f, 0.21f),
        (SunKind.WarmWhite, 0.070f, 0.24f, 1.5f, 1.9f, 0.60f, 0.17f),
        (SunKind.BlueWhite, 0.590f, 0.38f, 0.8f, 1.1f, 0.66f, 0.16f),
        (SunKind.Ember, 0.025f, 0.66f, 1.7f, 2.1f, 0.50f, 0.15f),
    ];

    public static SunLook From(SectorLook look)
    {
        // Back to how the map gives it: SectorLook squares the native colour.
        var light = new Vector3(MathF.Sqrt(look.SunColour.X), MathF.Sqrt(look.SunColour.Y), MathF.Sqrt(look.SunColour.Z));
        float most = Math.Max(light.X, Math.Max(light.Y, light.Z)), least = Math.Min(light.X, Math.Min(light.Y, light.Z));
        if (most < 1e-3f) (light, most, least) = (Vector3.One, 1f, 1f);
        float saturation = (most - least) / most, hue = Hue(light, most, least);
        bool white = saturation < WhiteLight;

        // A number of its own from the sector's seed: SK1's draws, and so its skies, stay what they are.
        var random = new SkyRandom(SkyNoise.Avalanche(look.Seed ^ 0x5A17u));
        bool warmCloud = look.CloudColour.X > look.CloudColour.Z;
        int chosen = -1; float best = 0f;
        for (int i = 0; i < Kinds.Length; i++)
        {
            float draw = random.Unit();
            var kind = Kinds[i];
            // White light cannot come from a red sun; coloured light only from one of about its own hue.
            if (white ? kind.Kind == SunKind.Ember : Apart(kind.Hue, hue) > MaxHueDistance) continue;
            // Opposites look best together: a gold sun over blue clouds, a blue-white one over copper.
            bool warmSun = kind.Kind != SunKind.BlueWhite;
            float weight = (0.25f + draw) * (warmSun == warmCloud ? 0.75f : 1f);
            if (weight > best) (chosen, best) = (i, weight);
        }

        // A dim light makes a dim sun, but never one that is hard to find.
        float strength = 0.6f + 0.4f * Math.Min(most, 1f);
        float size = random.Unit();
        if (chosen < 0) return Readable(new(SunKind.Plain, Tint(hue, white ? 0f : Math.Min(saturation, 0.7f)), 1.4f + 0.6f * size, 0.58f * strength, 0.17f * strength), light);
        var k = Kinds[chosen];
        float tint = white ? Math.Min(k.Saturation, MaxTintOverWhite) : k.Saturation;
        return Readable(new(k.Kind, Tint(k.Hue, tint), k.Small + (k.Large - k.Small) * size, k.Halo * strength, k.Wide * strength), light);
    }

    /// <summary>Weakens the glow where the sector's light leaves its hulls so dark that they would not stand out against it.</summary>
    private static SunLook Readable(SunLook sun, Vector3 light)
    {
        // As SkyLimits.ShoulderFor: how bright a sunlit hull is here, and what may be behind it. The rest is for the clouds.
        var lit = Vector3.Min(light * 0.75f + new Vector3(0.25f), Vector3.One);
        float most = 0.62f * ((SkyLimits.LitHull * SkyMath.Luminance(lit * lit) + 0.05f) / SkyLimits.MinHullContrast - 0.05f);
        var glow = sun.Shown(SunLimits.ClearDegrees, SunGlare.Normal) + sun.Glow * (SunLimits.Veil(sun) * SunProfile.Veil(SunLimits.ClearDegrees));
        float shown = SkyMath.Luminance(glow * glow);
        if (shown <= most) return sun;
        float share = MathF.Sqrt(Math.Max(most, 0f) / shown);
        return sun with { Halo = sun.Halo * share, Wide = sun.Wide * share };
    }

    /// <summary>How bright the sun's own layers are at an angle from its middle, as displayed on a black sky and before the
    /// screen's limit of 1. The renderer's textures are made from the same three functions.</summary>
    public Vector3 Shown(float degrees, SunGlare glare)
    {
        float strength = SunLimits.GlowShare(glare);
        return SunProfile.CoreColour(Glow) * SunProfile.Core(degrees / CoreDegrees)
            + Glow * (strength * (Halo * SunProfile.Halo(degrees / CoreDegrees) + Wide * SunProfile.Wide(degrees)));
    }

    /// <summary>Distance between two hues, in turns (0 to 0.5).</summary>
    public static float Apart(float a, float b) { float d = Math.Abs(a - b); return Math.Min(d, 1f - d); }

    public static float Hue(Vector3 c, float most, float least)
    {
        float range = most - least;
        if (range < 1e-5f) return 0f;
        float h = most == c.X ? (c.Y - c.Z) / range : most == c.Y ? 2f + (c.Z - c.X) / range : 4f + (c.X - c.Y) / range;
        h /= 6f;
        return h - MathF.Floor(h);
    }

    private static Vector3 Tint(float hue, float saturation) => SectorLook.FromHue(hue, saturation);
}

/// <summary>
/// SU1 — the shape of the light around a sun, as displayed brightness. Three smooth layers that each end at zero with zero slope:
/// no edge, no ring. Fitted by eye to the target picture's falloff.
/// </summary>
public static class SunProfile
{
    /// <summary>Peak of the core. Far above white: the output pass keeps the hue of what is too bright, so a core of 2.4 whose glow
    /// is gold came out as a flat yellow plate. This much nearly white light in the middle outweighs the colour of the glow.</summary>
    public const float CorePeak = 8f;
    /// <summary>Where the core has ended, in core radii.</summary>
    public const float CoreEnd = 4f;
    /// <summary>Where the halo has ended, in core radii.</summary>
    public const float HaloEnd = 13f;
    /// <summary>Where the wide glow has ended, in degrees.</summary>
    public const float WideEnd = 70f;
    /// <summary>Where the light over the scene has ended, in degrees.</summary>
    public const float VeilEnd = 45f;

    /// <summary>1 / white at one core radius.</summary>
    public static float Core(float radii) => CorePeak * MathF.Exp(-MathF.Log(CorePeak) * MathF.Pow(Math.Max(radii, 0f), 1.25f)) * End(radii / CoreEnd);
    public static float Halo(float radii) => MathF.Pow(1f + radii * radii * 0.25f, -1.5f) * End(radii / HaloEnd);
    public static float Wide(float degrees) => End(degrees / WideEnd);
    /// <summary>The light over what stands in front of the sun: strongest next to it.</summary>
    public static float Veil(float degrees) => MathF.Pow(1f + degrees * degrees / 81f, -1f) * End(degrees / VeilEnd);

    /// <summary>Paler than the glow, as every very bright source looks.</summary>
    public static Vector3 CoreColour(Vector3 glow) => Vector3.One - (Vector3.One - glow) * 0.35f;

    // 1 at 0, 0 from 1 on, level at both ends.
    private static float End(float t) => t >= 1f ? 0f : (1f - t * t) * MathF.Sqrt(1f - t * t);
}

/// <summary>
/// SU1 — how much the sun may take from readability. Attacking out of the sun stays an advantage, but a small one.
/// <c>tools/sk1-sky-proof</c> measures these for every sector and in the client.
/// </summary>
public static class SunLimits
{
    /// <summary>The most the light over the scene may add to any pixel, as displayed (1 = white).</summary>
    public const float MaxVeil = 0.07f;
    /// <summary>A strong sun lays a stronger light over the scene, within <see cref="MaxVeil"/>.</summary>
    public static float Veil(SunLook sun) => MaxVeil * Math.Clamp(sun.Wide / 0.22f, 0f, 1f);
    /// <summary>The brightest rim on a hull, as displayed.</summary>
    public const float MaxRim = 0.65f;
    /// <summary>Largest burnt-out part of any sun: radius in degrees.</summary>
    public const float MaxCoreDegrees = 3f;
    /// <summary>From this angle on, sky and sun together keep SK1's limits (<see cref="SkyLimits"/>).</summary>
    public const float ClearDegrees = 12f;
    /// <summary>How much darker the burnt-out middle is under a HUD mark.</summary>
    public const float MarkShade = 0.45f;
    /// <summary>The most a frame's mean displayed brightness may rise when the sun comes into view.</summary>
    public const float MaxMeanRise = 0.20f;

    /// <summary>What is left of the wide glow when the sun is fully covered: that light is scattered all over the sky.</summary>
    public const float WideFloor = 0.35f;

    /// <summary>Share of the glow that each setting keeps.</summary>
    public static float GlowShare(SunGlare glare) => glare switch { SunGlare.Off => 0f, SunGlare.Low => 0.5f, _ => 1f };
}
