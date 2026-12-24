using System.Numerics;
using Allegiance.Core;
using Allegiance.Core.Rendering;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>The three kinds of cloud a procedural sky can have (SK1).</summary>
public enum SkyFamily
{
    /// <summary>A bright core with filaments around it.</summary>
    Emission,
    /// <summary>Thin wisps, all swept the same way.</summary>
    Wisps,
    /// <summary>Dark dust banks over a dense star field.</summary>
    Dust,
}

/// <summary>
/// SK1: the one description of how a sector looks, made only from the map's own data for that sector.
/// The sky, the sun (SU1), the sky's light on hulls (SK2) and the dust tint all read this; nothing works these
/// values out a second time. All colours are linear light, 0..1.
/// </summary>
/// <param name="Seed">Picks everything that has no value in the map: shape, place and star positions.</param>
/// <param name="SunDirection">Unit vector toward the sun: the direction that lights the hulls
/// (native <c>GetLightDirection</c>, Igc/clusterIGC.h:306; WinTrek/WinTrek.cpp:3639).</param>
/// <param name="HasSun">False when the map's direction is degenerate. The hulls then use a fixed fallback light and no
/// sun is drawn, as in the other tiers.</param>
/// <param name="SunColour">The sector's native light colour (Igc/clusterIGC.h:311; WinTrek/WinTrek.cpp:3634).</param>
/// <param name="CloudColour">Main colour, brightest channel 1.</param>
/// <param name="SecondColour">Colour near the core only, brightest channel 1.</param>
/// <param name="Brightness">Scale of the clouds, 1 = normal.</param>
/// <param name="CloudDirection">Unit vector toward the middle of the cloud.</param>
public readonly record struct SectorLook(
    short SectorId, uint Seed, Vector3 SunDirection, bool HasSun, Vector3 SunColour,
    Vector3 CloudColour, Vector3 SecondColour, float Brightness, SkyFamily Family, Vector3 CloudDirection)
{
    /// <summary>SU1 — the sector's sun, from the values above and nothing else.</summary>
    public SunLook Sun => SunLook.From(this);

    /// <summary>SK3B — the sector's planet, or null where the map has none.</summary>
    public PlanetLook? Planet { get; init; }

    /// <summary>The cloud keeps at least this angle (cosine) from the sun, so SU1's glow never lands on the core.</summary>
    public const float MaxSunCosine = 0.55f;

    // Hue (turns) and saturation of the main colour, read by eye from the native environment pictures (environmentNbmp
    // behind globeN). Constants, so the pictures need not be loaded. The second hue is a neighbour of the first: an
    // opposite one, such as the gold rim of globe1 over its blue, only mixes to grey.
    private static readonly (float Hue, float Saturation, float SecondHue, float SecondSaturation)[] Environments =
    [
        (0.600f, 0.45f, 0.780f, 0.40f),   // any other name: slate
        (0.605f, 0.54f, 0.750f, 0.40f),   // globe1: blue opening in dark brown
        (0.745f, 0.54f, 0.590f, 0.55f),   // globe2: violet
        (0.060f, 0.60f, 0.110f, 0.45f),   // globe3: copper
        (0.920f, 0.50f, 0.700f, 0.45f),   // globe4: rose
        (0.008f, 0.62f, 0.860f, 0.40f),   // globe5: ember red
        (0.575f, 0.60f, 0.490f, 0.45f),   // globe6: deep blue, pale rim
        (0.480f, 0.50f, 0.590f, 0.50f),   // globe7: teal
        (0.425f, 0.32f, 0.560f, 0.50f),   // globe8: green slate with blue
        (0.520f, 0.42f, 0.640f, 0.35f),   // globe9: steel cyan
        (0.120f, 0.42f, 0.040f, 0.40f),   // globe10: pale gold
    ];

    public static SectorLook From(DataClusterIGC cluster)
    {
        var d = cluster.LightDirection;
        bool hasSun = d is { Length: 3 } && (double)d[0] * d[0] + (double)d[1] * d[1] + (double)d[2] * d[2] >= 1e-9;
        // The same rule that lights the hulls, fallback included.
        var light = SectorLighting.FromCluster(d, cluster.LightColor);
        var sun = new Vector3(light.AltDirection.X, light.AltDirection.Y, light.AltDirection.Z);
        var lightColour = new Vector3(light.KeyColor.X, light.KeyColor.Y, light.KeyColor.Z);
        // Native colour 0 means "no light" in a few maps; a sun of that colour would be black.
        if (Math.Max(lightColour.X, Math.Max(lightColour.Y, lightColour.Z)) < 0.05f) lightColour = Vector3.One;

        uint seed = 2166136261;
        Mix(ref seed, (uint)(ushort)cluster.ClusterId);
        Mix(ref seed, cluster.StarSeed);
        Mix(ref seed, cluster.PosterName);
        Mix(ref seed, cluster.PlanetName);
        Mix(ref seed, cluster.PlanetLongitude);
        seed = SkyNoise.Avalanche(seed);

        int globe = GlobeNumber(cluster.PosterName);
        var mood = Environments[globe];
        var random = new SkyRandom(seed);
        float hue = mood.Hue + random.Range(-0.035f, 0.035f);
        var cloud = FromHue(hue, mood.Saturation * random.Range(0.88f, 1f));
        // A strongly coloured native light pulls the cloud toward it: such maps were made to look that way.
        float lightMax = Math.Max(lightColour.X, Math.Max(lightColour.Y, lightColour.Z));
        float lightMin = Math.Min(lightColour.X, Math.Min(lightColour.Y, lightColour.Z));
        float strength = Math.Clamp(((lightMax - lightMin) / lightMax - 0.4f) / 0.6f, 0f, 1f) * 0.6f;
        cloud = Peak(SkyMath.Lerp(cloud, Vector3.Max(lightColour / lightMax, new Vector3(0.22f)), strength));

        // The family depends on id and environment, so sectors that share a picture still differ.
        var family = (SkyFamily)(((ushort)cluster.ClusterId + globe) % 3);

        return new SectorLook(cluster.ClusterId, seed, sun, hasSun, Linear(lightColour), Linear(cloud),
            Linear(FromHue(mood.SecondHue, mood.SecondSaturation)), random.Range(0.9f, 1.1f), family,
            PlaceCloud(ref random, sun, hasSun)) { Planet = PlanetLook.From(cluster, seed) };
    }

    /// <summary>Most flying is near the sector plane, so the cloud sits within about 25 degrees of it, away from the sun.</summary>
    private static Vector3 PlaceCloud(ref SkyRandom random, Vector3 sun, bool hasSun)
    {
        var best = Vector3.UnitX;
        float bestCosine = 2f;
        for (int i = 0; i < 16; i++)
        {
            var v = random.OnSphere();
            v = SkyMath.Normalize(new Vector3(v.X, v.Y, v.Z * 0.42f));
            float cosine = hasSun ? SkyMath.Dot(v, sun) : 0f;
            if (cosine <= MaxSunCosine) return v;
            if (cosine < bestCosine) (best, bestCosine) = (v, cosine);
        }
        return best;
    }

    private static int GlobeNumber(string? poster)
        => poster is not null && poster.StartsWith("globe", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(poster.AsSpan(5), System.Globalization.NumberStyles.None, null, out int n)
            && n < Environments.Length ? n : 0;

    private static void Mix(ref uint seed, uint value)
    {
        for (int i = 0; i < 4; i++, value >>= 8) seed = (seed ^ (value & 0xFF)) * 16777619;
    }

    private static void Mix(ref uint seed, string? text)
    {
        foreach (char c in text ?? "") seed = (seed ^ (byte)c) * 16777619;
        seed = (seed ^ 0xFF) * 16777619;
    }

    private static Vector3 Peak(Vector3 c) => c / Math.Max(c.X, Math.Max(c.Y, Math.Max(c.Z, 1e-4f)));

    /// <summary>Display colour with its brightest channel at 1.</summary>
    internal static Vector3 FromHue(float hue, float saturation)
    {
        hue -= MathF.Floor(hue);
        float r = Math.Clamp(Math.Abs(hue * 6f - 3f) - 1f, 0f, 1f);
        float g = Math.Clamp(2f - Math.Abs(hue * 6f - 2f), 0f, 1f);
        float b = Math.Clamp(2f - Math.Abs(hue * 6f - 4f), 0f, 1f);
        return Vector3.One - (Vector3.One - new Vector3(r, g, b)) * saturation;
    }

    // Square law instead of the exact sRGB curve: the sky needs the same bits on every machine, and Pow gives no such promise.
    private static Vector3 Linear(Vector3 display) => display * display;
}

/// <summary>A tiny fixed random source. System.Random may change between .NET versions; this may not.</summary>
public struct SkyRandom(uint seed)
{
    private uint _state = seed | 1u;

    public uint Next()
    {
        _state ^= _state << 13; _state ^= _state >> 17; _state ^= _state << 5;
        return _state * 2654435769u;
    }

    /// <summary>0 up to, not including, 1.</summary>
    public float Unit() => (Next() >> 8) * (1f / 16777216f);
    public float Range(float low, float high) => low + (high - low) * Unit();

    public Vector3 OnSphere()
    {
        while (true)
        {
            var v = new Vector3(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f));
            float square = SkyMath.Dot(v, v);
            if (square is > 0.01f and <= 1f) return v / MathF.Sqrt(square);
        }
    }
}
