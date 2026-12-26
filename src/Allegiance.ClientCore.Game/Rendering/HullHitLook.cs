using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HH1 — how a hit that reaches the hull is drawn (<c>visuals.hullHits.look</c>), in the order of its choices.</summary>
public enum HullHitLook
{
    /// <summary>Native's flash and two bits (<c>effect/thinggeo.cpp:1324-1345</c>, <see cref="HullHitSparkRenderer"/>).</summary>
    Classic,
    /// <summary>A — a spray of cooling sparks, light on the hull, and electric arcs that crawl over it.</summary>
    Arcs,
}

/// <summary>HH1 — what kind of thing was hit. A ship, a base and a probe can have the same id.</summary>
public enum HullKind : byte { None, Ship, Station, Probe }

/// <summary>HH1 — where a hull is drawn this frame. <paramref name="Turn"/> takes the thing's own axes to the world's.</summary>
/// <param name="Bare">Nothing may lie on the hull: it is cloaked, or the camera is inside it.</param>
public readonly record struct HullFrame(Vector3 Centre, Matrix Turn, Vector3 Velocity, bool Bare = false);

/// <summary>HH1 — the pure numbers of look A. Lengths are world units, times are seconds.</summary>
public static class HullHitShape
{
    public static HullHitLook Of(VisualOptions? options)
        => (HullHitLook)(options?.Choice(VisualFlags.HullHitsLookKey) ?? VisualFlags.Find(VisualFlags.HullHitsLookKey)?.DefaultChoiceIndex ?? 0);

    /// <summary>How strong a round is, 0 to 1, from native's damage per round (<c>DataProjectileTypeIGC.Power</c>). In the shipped core a
    /// mini-gun has 4, a big autocannon 15, a heavy shot 40 and an anti-base shot 125 and more.</summary>
    public static float Strength(float power) => power > 0f ? Math.Clamp(MathF.Log2(power / 3f) / MathF.Log2(125f / 3f), 0f, 1f) : UnknownStrength;

    /// <summary>For a hit whose round the client does not know.</summary>
    public const float UnknownStrength = 0.25f;

    /// <summary>The unit all sizes are given in: it grows with the square root of the hull's radius, so that a hit on a base is larger
    /// than one on a fighter but never a tenth of the base.</summary>
    public static float Unit(float radius) => Math.Clamp(0.52f * MathF.Sqrt(MathF.Max(radius, 0f)), 0.6f, 7f);

    /// <summary>How far arcs and light reach over the hull from the hit.</summary>
    public static float Reach(float unit, float strength) => unit * (1.8f + 1.3f * strength);

    public static int Sparks(float strength) => (int)MathF.Round(MathHelper.Lerp(12f, 34f, strength));

    public static int Arcs(float strength) => strength < 0.3f ? 1 : strength < 0.65f ? 2 : 3;

    /// <summary>How long the arcs live.</summary>
    public static float ArcSeconds(float strength, float chance) => 0.3f + 0.3f * strength + 0.2f * chance;

    /// <summary>What distance leaves of the light: native's flash, 4 units wide, is a pixel at about 2,000 units.</summary>
    public static float Far(float distance) => 1f - EffectLooks.Smooth(900f, 2600f, distance);

    /// <summary>In the cockpit: nothing within 24 degrees of where the pilot looks, all of it from 36 degrees on.</summary>
    /// <param name="cosine">Of the angle between the view's axis and the place.</param>
    public static float ClearView(float cosine) => 1f - EffectLooks.Smooth(0.809f, 0.9135f, cosine);

    /// <summary>The colour of glowing metal as it cools, <paramref name="heat"/> from 1 to 0. Above 1 it is brighter than white paper: such
    /// values stay in a float picture and bloom there.</summary>
    public static Vector3 Glowing(float heat)
    {
        heat = Math.Clamp(heat, 0f, 1f);
        var warm = Vector3.Lerp(new Vector3(0.55f, 0.07f, 0.01f), new Vector3(1.9f, 0.72f, 0.16f), EffectLooks.Smooth(0f, 0.55f, heat));
        return Vector3.Lerp(warm, new Vector3(3f, 2.55f, 1.95f), EffectLooks.Smooth(0.55f, 0.95f, heat)) * EffectLooks.Smooth(0f, 0.22f, heat);
    }

    /// <summary>The arcs: a white line in a blue glow.</summary>
    public static readonly Vector3 ArcCore = new(1.9f, 2.4f, 3.0f), ArcGlow = new(0.16f, 0.42f, 1.15f);

    /// <summary>The brightest a colour can be: corner colours hold a share of it in eight bits.</summary>
    public const float Brightest = 3f;

    /// <summary>A number from 0 to 1 that stays the same for the same three numbers.</summary>
    internal static float Chance(int a, int b, int c = 0)
    {
        uint h = (uint)a * 374761393u + (uint)b * 668265263u + (uint)c * 2246822519u;
        h = (h ^ (h >> 15)) * 1274126177u;
        h = (h ^ (h >> 13)) * 3266489917u;
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
    }
}
