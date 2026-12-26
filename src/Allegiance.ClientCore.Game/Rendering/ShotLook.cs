using System;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX4 — how weapon shots are drawn (<c>visuals.shots.look</c>). The order is the order of the choices in
/// <see cref="VisualFlags"/>.</summary>
public enum ShotLook
{
    /// <summary>Native's own pictures (<see cref="ProjectileSpriteRenderer"/>), unchanged.</summary>
    Classic,
    /// <summary>A — electric: a white core with small lightning around it. The default.</summary>
    Arc,
    /// <summary>B — plasma: the same shapes as smooth, flowing matter.</summary>
    Plasma,
}

/// <summary>FX5 — how the bolts of the laser cannons are drawn (<c>visuals.laserCannon.look</c>), in the order of the choices.</summary>
public enum LaserCannonLook
{
    /// <summary>As every other shot: what <c>shots.look</c> says. The default.</summary>
    Standard,
    /// <summary>A — electric: a white-hot spear with heavy lightning around it.</summary>
    Arc,
    /// <summary>B — plasma: a dense beam of boiling matter.</summary>
    Plasma,
}

/// <summary>FX4 — the shapes a shot can have. FX5 — Cannon: a laser cannon's bolt in the looks of <see cref="LaserCannonLook"/>.</summary>
public enum ShotForm { Streak, Ring, Ball, Cannon }

/// <summary>FX4 — what a shot keeps of its native picture: two colours, and the share of the picture's half width that holds
/// most of its light.</summary>
public readonly record struct ShotArt(Vector3 Main, Vector3 Accent, float Extent)
{
    /// <summary>For a shot without artwork: the amber of the fallback box.</summary>
    public static ShotArt Default { get; } = new(new Vector3(1f, 0.62f, 0.16f), new Vector3(1f, 0.62f, 0.16f), 0.4f);

    /// <summary>Works the values out of a decoded picture, once at load. Dark pixels add almost nothing under native's additive
    /// blend, so pixels count by their light; pale ones say little about the colour, so they count less.</summary>
    public static ShotArt FromPixels(ReadOnlySpan<Color> pixels, int width, int height)
    {
        if (pixels.Length == 0 || pixels.Length != width * height) return Default;
        Span<double> hues = stackalloc double[Bins], rings = stackalloc double[Rings];
        hues.Clear(); rings.Clear();
        double total = 0, red = 0, green = 0, blue = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var c = pixels[y * width + x];
                float light = (c.R + c.G + c.B) / 765f;
                float dx = (x + 0.5f) / width * 2f - 1f, dy = (y + 0.5f) / height * 2f - 1f;
                rings[Math.Min(Rings - 1, (int)(MathF.Sqrt(dx * dx + dy * dy) * Rings))] += light;
                total += light;
                red += c.R * light; green += c.G * light; blue += c.B * light;
                var (hue, chroma) = HueOf(c);
                if (chroma > 0.06f) hues[(int)(hue * Bins) % Bins] += chroma * light;
            }
        if (total <= 0.001) return Default;
        float extent = 1f;
        double sum = 0;
        for (int i = 0; i < Rings; i++)
        {
            sum += rings[i];
            if (sum < total * 0.82) continue;
            extent = (i + 1) / (float)Rings;
            break;
        }

        int main = Peak(hues, -1);
        if (hues[main] <= 0) return new ShotArt(new Vector3(0.80f, 0.86f, 1f), new Vector3(1f, 0.85f, 0.6f), extent);   // a white picture
        int second = Peak(hues, main);
        bool two = hues[second] > hues[main] * 0.16;
        var colour = Vivid(Average(pixels, main));
        var accent = two ? Vivid(Average(pixels, second)) : colour;
        // A white star in a brown haze is a white shot: the paler the light as a whole, the paler the colour. The haze's hue
        // stays as the second colour.
        double most = Math.Max(red, Math.Max(green, blue)), least = Math.Min(red, Math.Min(green, blue));
        float pale = ShotLookShape.Smooth(0.45f, 0.08f, (float)((most - least) / most));
        if (pale > 0.5f) accent = colour;
        colour = Vector3.Lerp(colour, new Vector3((float)(red / most), (float)(green / most), (float)(blue / most)), pale);
        return new ShotArt(colour, accent, extent);
    }

    private const int Bins = 24, Rings = 32;

    /// <summary>The colour of a ring in the picture (at this share of the half width) and of the light in its middle. A ring's
    /// own light is weak beside the middle's, so the picture's average says nothing about it.</summary>
    public static ShotArt RingFromPixels(ReadOnlySpan<Color> pixels, int width, int height, float ring)
    {
        var all = FromPixels(pixels, width, height);
        if (pixels.Length == 0 || pixels.Length != width * height) return all;
        var picked = new Color[pixels.Length];
        Vector3 Zone(ReadOnlySpan<Color> from, float low, float high, Vector3 otherwise, out Vector3 second)
        {
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float dx = (x + 0.5f) / width * 2f - 1f, dy = (y + 0.5f) / height * 2f - 1f, r = MathF.Sqrt(dx * dx + dy * dy);
                    picked[y * width + x] = r >= low && r <= high ? from[y * width + x] : Color.Black;
                }
            var art = FromPixels(picked, width, height);
            second = art.Accent;
            return art == Default ? otherwise : art.Main;
        }
        var main = Zone(pixels, ring - 0.07f, ring + 0.07f, all.Main, out var accent);
        var heart = Zone(pixels, 0f, 0.25f, accent, out _);
        return new ShotArt(main, heart, all.Extent);
    }

    /// <summary>The strongest place on the colour wheel, looking at three neighbours together; with
    /// <paramref name="awayFrom"/> only the places at least 60 degrees from it.</summary>
    private static int Peak(ReadOnlySpan<double> hues, int awayFrom)
    {
        int best = 0;
        double most = -1;
        for (int i = 0; i < Bins; i++)
        {
            if (awayFrom >= 0 && Distance(i, awayFrom) < Bins / 6) continue;
            double v = hues[(i + Bins - 1) % Bins] * 0.5 + hues[i] + hues[(i + 1) % Bins] * 0.5;
            if (v > most) { most = v; best = i; }
        }
        return best;
    }

    private static int Distance(int a, int b) { int d = Math.Abs(a - b); return Math.Min(d, Bins - d); }

    private static Vector3 Average(ReadOnlySpan<Color> pixels, int bin)
    {
        double r = 0, g = 0, b = 0, sum = 0;
        foreach (var c in pixels)
        {
            var (hue, chroma) = HueOf(c);
            if (chroma <= 0.06f || Distance((int)(hue * Bins) % Bins, bin) > 1) continue;
            double weight = chroma * chroma;
            r += c.R * weight; g += c.G * weight; b += c.B * weight; sum += weight * 255;
        }
        return sum <= 0 ? Default.Main : new Vector3((float)(r / sum), (float)(g / sum), (float)(b / sum));
    }

    /// <summary>The same hue at full strength. An average is darker and paler than the colour the eye remembers.</summary>
    private static Vector3 Vivid(Vector3 c)
    {
        float peak = MathF.Max(c.X, MathF.Max(c.Y, c.Z)), low = MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        if (peak < 0.01f) return Default.Main;
        c = (c - new Vector3(low * 0.75f)) / (peak - low * 0.75f);
        return Vector3.Max(c, new Vector3(0.04f));
    }

    private static (float Hue, float Chroma) HueOf(Color c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)), d = max - min;
        if (d == 0) return (0f, 0f);
        float h = max == c.R ? (c.G - c.B) / (float)d : max == c.G ? 2f + (c.B - c.R) / (float)d : 4f + (c.R - c.G) / (float)d;
        h /= 6f;
        return (h < 0f ? h + 1f : h, d / 255f);
    }
}

/// <summary>FX4 — one projectile type's shape, size and colours in the new looks.</summary>
/// <param name="Radius">World radius of the shape: a ring's circle, a ball's surface, a streak's glow.</param>
/// <param name="HalfLength">Half the length of a streak in world units.</param>
/// <param name="SecondRing">A second, wider ring as a multiple of the first; 0 for none.</param>
/// <param name="Heart">How bright the light in the middle of a ring, or the white core of a streak, is.</param>
/// <param name="Repair">A repair gun: an open ring of three turning pieces, no heart and no lightning.</param>
/// <param name="Pace">How fast the shot's own movement runs: large shots are slower.</param>
/// <param name="Over">A glow without a core over a 3D model that stays.</param>
/// <param name="Offset">How far ahead of the shot's position a streak's middle is.</param>
/// <param name="Strength">FX5 — a laser cannon's level, 0 to 1. Its <paramref name="Heart"/> is the share of its length that burns.</param>
public readonly record struct ShotStyle(ShotForm Form, float Radius, float HalfLength, Vector3 Main, Vector3 Accent,
    float SecondRing = 0f, float Heart = 0f, bool Repair = false, float Pace = 1f, bool Over = false, float Offset = 0f, float Strength = 0f)
{
    /// <summary>The glow of a stretched shot. Its core is an eighth of this.</summary>
    public const float StreakRadius = 1.25f;

    /// <summary>From this native radius on a shot counts as heavy: slower to the eye.</summary>
    public const float HeavyRadius = 4f;

    /// <summary>FX5 — the drawn radius (body and glow) of a full cannon's bolt whose native model is half a unit thick in its
    /// file and drawn at half that size.</summary>
    public const float CannonRadius = 3f;

    /// <summary>FX5 — the heavy bolt of a laser cannon, or null for every other type. It ends where the native model ends. How
    /// strong it is comes from native's own numbers: the thickness of the model tells level 1 (0.50) from level 2 (1.07), the
    /// type's radius the cannon (125) from the Mini-LC (75).</summary>
    /// <param name="modelSpan">From where to where the model reaches along its flight, and how thick it is, in its file's units.</param>
    /// <param name="scale">The scale native draws it with (<see cref="ProjectileModelRenderer.ScaleOf"/>).</param>
    public static ShotStyle? CannonOf(in ProjectileVisual visual, in ShotArt art, (float From, float To, float Thick) modelSpan, float scale = 1f)
    {
        if (visual.Kind != ProjectileVisualKind.Model || modelSpan.To <= modelSpan.From
            || !visual.ModelName.StartsWith("dn_ptlascan", StringComparison.OrdinalIgnoreCase)) return null;
        float size = Math.Clamp(visual.Radius / 125f, 0.4f, 1f), level = Math.Clamp((modelSpan.Thick - 0.5f) / 0.5f, 0f, 1f);
        return new(ShotForm.Cannon, CannonRadius * size * MathHelper.Lerp(1f, 1.4f, level), (modelSpan.To - modelSpan.From) * 0.5f * scale, art.Main, art.Accent,
            Heart: size, Offset: (modelSpan.To + modelSpan.From) * 0.5f * scale, Strength: level);
    }

    /// <summary>Pictures that are rings: the ring's share of the picture's half width, a second ring's, and the heart. Measured
    /// on the pictures (SHOT_LOOKS_FX4.md).</summary>
    public static (float Ring, float Second, float Heart)? RingOf(string stem) => stem.ToLowerInvariant() switch
    {
        "f18" => (0.87f, 0f, 1f),                 // Utility Cannon 3
        "f26" => (0.56f, 0f, 0.75f),              // Utility Cannon 1
        "f27" => (0.56f, 0.87f / 0.56f, 0.9f),    // Utility Cannon 2
        "f28" => (0.87f, 0f, 0.8f),               // Disruptor 1
        "f44" or "f49" => (0.72f, 0f, 0f),        // Nanite 1, 2 and heavy; Nanite 3
        _ => null,
    };

    /// <summary>Native's size (<see cref="NativeDecalSize"/>). Until 2026-12-26 the looks kept the port's old picture, 2 radii to each
    /// side; in play the owner found every shot, and a turret's most of all, too large.</summary>
    public const float HalfPerRadius = NativeDecalSize.RoundHalfPerRadius;

    /// <summary>The style of a type, or null for one that keeps its classic form alone.</summary>
    /// <param name="modelSpan">From where to where a 3D round's model reaches along its flight; equal when it has none.</param>
    public static ShotStyle? Of(in ProjectileVisual visual, in ShotArt art, (float From, float To) modelSpan = default, float scale = 1f)
    {
        float pace = Math.Clamp(MathF.Sqrt(HeavyRadius / MathF.Max(visual.Radius, HeavyRadius)), 0.35f, 1f);
        switch (visual.Kind)
        {
            case ProjectileVisualKind.Directional:
                // Native's length: the port's classic decal is 2 x radius long.
                return new(ShotForm.Streak, StreakRadius, MathF.Max(visual.Radius, 2f), art.Main, art.Accent, Heart: 1f, Pace: pace);
            case ProjectileVisualKind.Billboard:
                float half = visual.Radius * HalfPerRadius;
                if (RingOf(visual.TextureName) is { } ring)
                    return new(ShotForm.Ring, half * ring.Ring, 0f, art.Main, art.Accent, ring.Second, ring.Heart, ring.Heart == 0f, pace);
                return new(ShotForm.Ball, MathF.Max(half * Math.Clamp(art.Extent, 0.2f, 0.75f), 0.4f), 0f, art.Main, art.Accent, Pace: pace);
            case ProjectileVisualKind.Model when modelSpan.To > modelSpan.From && visual.Radius < 1000f && visual.ModelName.StartsWith("dn_ptlas", StringComparison.OrdinalIgnoreCase):
                return new(ShotForm.Streak, StreakRadius * 1.6f * scale, (modelSpan.To - modelSpan.From) * 0.5f * scale, art.Main, art.Accent, Pace: pace, Over: true,
                    Offset: (modelSpan.To + modelSpan.From) * 0.5f * scale);
            default:
                return null;
        }
    }
}

/// <summary>FX4 — the pure numbers of the looks.</summary>
public static class ShotLookShape
{
    /// <summary>Half the width of the thinnest line in pixels. A line's light falls to half at 0.83 of this on each side, so
    /// what the eye takes for the line is 1.6 pixels wide.</summary>
    public const float MinHalfPixels = 0.95f;

    /// <summary>A shot grows out of the gun and fades before its life ends, in seconds.</summary>
    public const float FadeIn = 0.03f, FadeOut = 0.06f;

    /// <summary>How long the flash at the gun lasts, in seconds, and how far away it is still drawn, in units.</summary>
    public const float FlashSeconds = 0.09f, FlashDistance = 700f;

    /// <summary>The look to draw. Android and a failed shader stay classic, see <c>Game1.ShotLooks.cs</c>.</summary>
    public static ShotLook Of(VisualOptions? options) =>
        (ShotLook)(options?.Choice(VisualFlags.ShotLookKey) ?? VisualFlags.Find(VisualFlags.ShotLookKey)?.DefaultChoiceIndex ?? 0);

    /// <summary>FX5 — the laser cannons' look.</summary>
    public static LaserCannonLook CannonOf(VisualOptions? options) => (LaserCannonLook)(options?.Choice(VisualFlags.LaserCannonLookKey) ?? 0);

    /// <summary>FX5 — how long a laser cannon's flash lasts, in seconds.</summary>
    public const float CannonFlashSeconds = 0.12f;

    /// <summary>FX5 — the light of a laser cannon's flash. <paramref name="own"/> is the ship the player flies or mans a turret on:
    /// dimmer, and gone close to the eye.</summary>
    public static float CannonFlash(float age, float distance, bool own)
    {
        if (age < 0f || age >= CannonFlashSeconds || distance >= FlashDistance) return 0f;
        float left = 1f - age / CannonFlashSeconds;
        return left * left * (own ? 0.35f : 1f) * Smooth(10f, 45f, distance) * (1f - Smooth(FlashDistance * 0.6f, FlashDistance, distance));
    }

    /// <summary>FX5 — its radius in the world: about twice an ordinary flash, never more than 1/16 of its distance (1/28 for your own).</summary>
    public static float CannonFlashRadius(float shotRadius, float distance, bool own) => MathF.Min(3f + shotRadius * 1.4f, distance / (own ? 28f : 16f));

    /// <summary>FX5 — what is left of a laser cannon's light at this distance. The bolt is much thicker than native's model, so far
    /// away it would be easier to see. From <see cref="CannonFarFrom"/> units on it adds no more light to the picture than the model
    /// with its glow does today (measured, LASER_CANNON_FX5.md): the model's thickness over the bolt's.</summary>
    public static float CannonFar(in ShotStyle style, float distance)
        => MathHelper.Lerp(MathF.Min(1f, 1.55f * MathHelper.Lerp(0.5f, 1f, style.Strength) / style.Radius), 1f, Smooth(CannonFarFrom, 400f, distance));

    public const float CannonFarFrom = 1800f;

    /// <summary>0..1 over a shot's life: up at the gun, down before the end, never longer than the shot itself.</summary>
    public static float Life(float age, float lifespan)
        => age < 0f || (lifespan > 0f && age >= lifespan) ? 0f
            : Math.Clamp(age / FadeIn, 0.15f, 1f) * (lifespan > 0f ? Math.Clamp((lifespan - age) / FadeOut, 0f, 1f) : 1f);

    /// <summary>How much lightning and surface to draw for a shot with this radius in pixels.</summary>
    public static float Detail(float pixels) => Smooth(4f, 13f, pixels);

    /// <summary>What is left of the light far away. A line never gets thinner than <see cref="MinHalfPixels"/>, so its light has
    /// to go instead, or it would be seen from farther than the classic shot. Measured against classic
    /// (SHOT_LOOKS_FX4.md): the classic laser and the rings of the cannons are faint pictures, the repair ring is a bright one.</summary>
    public static float Far(in ShotStyle style, float pixels)
        => MathHelper.Lerp(0.55f, 1f, Smooth(0.8f, 9f, pixels)) * (style.Form switch
        {
            ShotForm.Streak => Math.Clamp((pixels - 0.35f) / 3f, 0f, 1f),
            ShotForm.Cannon => 1f,   // see CannonFar
            ShotForm.Ring when !style.Repair => Math.Clamp((pixels - 0.3f) / 5.5f, 0f, 1f),
            _ => Smooth(0.2f, 1.3f, pixels),
        });

    /// <summary>The light of the flash at the gun. Your own is dim, because it comes ten times a second.</summary>
    public static float Flash(float age, float distance, bool own)
    {
        if (age < 0f || age >= FlashSeconds || distance >= FlashDistance) return 0f;
        float left = 1f - age / FlashSeconds;
        return left * left * (own ? 0.40f : 0.85f) * Smooth(8f, 34f, distance) * (1f - Smooth(FlashDistance * 0.6f, FlashDistance, distance));
    }

    /// <summary>The flash's radius in the world: with the shot's size, and never more than 1/28 of its distance.</summary>
    public static float FlashRadius(float shotRadius, float distance) => MathF.Min(1.6f + shotRadius * 0.5f, distance / 28f);

    /// <summary>A number 0..1 in steps of 1/256 that stays the same for one shot from frame to frame and in both eyes.</summary>
    public static float Seed(short type, long startMs, in Vector3 spawn)
    {
        uint h = (uint)type * 374761393u + (uint)startMs * 668265263u + (uint)BitConverter.SingleToInt32Bits(spawn.X) * 2246822519u
            + (uint)BitConverter.SingleToInt32Bits(spawn.Z) * 3266489917u;
        h = (h ^ (h >> 15)) * 1274126177u;
        return ((h ^ (h >> 13)) & 0xFF) / 256f;
    }

    internal static float Smooth(float from, float to, float v)
    {
        float t = Math.Clamp((v - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
