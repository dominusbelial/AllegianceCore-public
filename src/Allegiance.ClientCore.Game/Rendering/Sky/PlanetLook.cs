using System.Numerics;
using Allegiance.Core;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>SK3B — the painted worlds. The values are the order of the techniques in <c>Planet.fx</c>.</summary>
public enum PlanetWorld
{
    /// <summary>Dark rock with glowing cracks.</summary>
    Ember,
    /// <summary>Gas in bands, with lightning at night.</summary>
    Tempest,
    /// <summary>Seas, plains and cities.</summary>
    Haven,
}

/// <summary>
/// SK3B — the planet of a sector, from the map's own planet picture, direction and size and nothing else. Read it from
/// <see cref="SectorLook.Planet"/>.
/// </summary>
/// <param name="Direction">Unit vector toward the planet (native <c>Igc/clusterIGC.cpp:45-58</c>).</param>
/// <param name="HalfAngle">Half the width of the globe in the sky, in radians.</param>
/// <param name="Longitude">Which side faces the viewer at mission time 0, in degrees. From the sector's seed, so that two sectors
/// with the same world do not show the same picture.</param>
public readonly record struct PlanetLook(PlanetWorld World, Vector3 Direction, float HalfAngle, float Longitude)
{
    /// <summary>Native scales a square of half-width 1 by the radius and puts it 400 away (<c>effect/efimage.cpp:515-525</c>,
    /// <c>engine/geometry.cpp:563-583</c>).</summary>
    public const float NativeDistance = 400f;
    /// <summary>Above this a planet is a wall, not a planet.</summary>
    public const float MaxHalfAngle = 0.96f;

    /// <summary>Half the width of the square native draws for a planet radius from the map, in radians.</summary>
    public static float NativeHalfAngle(float radius) => MathF.Atan(radius / NativeDistance);

    /// <summary>Which world stands in for which of native's pictures (<c>nebplntNNbmp</c>), by colour and kind, and how much of the
    /// picture's half-width its globe fills. Other worlds change only this table.</summary>
    public static (PlanetWorld? World, float Share) ForPicture(string? planetName)
    {
        int number = Number(planetName);
        return number switch
        {
            < 0 => (null, 0f),
            // Blue and living, or brown with dark seas.
            1 or 6 => (PlanetWorld.Haven, 0.87f),
            9 or 35 or 36 => (PlanetWorld.Haven, 0.97f),
            // Gas, or veiled in cloud. The ones with a ring have a small globe.
            2 => (PlanetWorld.Tempest, 0.91f),
            16 or 30 => (PlanetWorld.Tempest, 0.45f),
            19 => (PlanetWorld.Tempest, 0.39f),
            25 => (PlanetWorld.Tempest, 0.84f),
            29 => (PlanetWorld.Tempest, 0.93f),
            31 => (PlanetWorld.Tempest, 0.70f),
            33 => (PlanetWorld.Tempest, 0.95f),
            37 => (PlanetWorld.Tempest, 0.46f),
            55 or 56 => (PlanetWorld.Tempest, 0.97f),
            // A nebula and two galaxies: no planet there.
            41 or 42 or 43 => (null, 0f),
            // Rock, desert, volcanoes, moons and the pictures of suns.
            4 => (PlanetWorld.Ember, 0.91f),
            8 => (PlanetWorld.Ember, 0.88f),
            10 or 11 or 12 or 23 or 44 => (PlanetWorld.Ember, 0.77f),
            3 or 5 or 7 or 24 or 40 or 45 or (>= 51 and <= 63) => (PlanetWorld.Ember, 0.97f),
            // A picture from somebody's own map.
            _ => ((PlanetWorld)(number % 3), 0.97f),
        };
    }

    /// <summary>How much larger than native a sector shows its planet. Empty: every planet has its original size. The owner decides
    /// (PLANETS_SK3B.md shows larger ones). A key is the sector's number and name, since maps share the numbers.</summary>
    private static readonly Dictionary<(short Id, string Name), float> Sizes = [];

    public static float SizeFactor(short sector, string? name) => Sizes.GetValueOrDefault((sector, (name ?? "").Trim()), 1f);

    internal static PlanetLook? From(DataClusterIGC cluster, uint seed)
    {
        var (world, share) = ForPicture(cluster.PlanetName);
        if (world is not { } known || cluster.PlanetRadius == 0) return null;
        var d = NativeSkyMath.PlanetDirection(cluster.PlanetSinLatitude, cluster.PlanetLongitude);
        float half = MathF.Atan(cluster.PlanetRadius / NativeDistance * share * SizeFactor(cluster.ClusterId, cluster.Name));
        var random = new SkyRandom(SkyNoise.Avalanche(seed ^ 0x91A7u));
        return new(known, new(d.X, d.Y, d.Z), Math.Min(half, MaxHalfAngle), random.Range(-35f, 35f));
    }

    // -1 for no planet; a name without a number gets one from its letters.
    private static int Number(string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return -1;
        int number = 0, digits = 0, letters = 0;
        foreach (char c in name)
        {
            if (char.IsAsciiDigit(c) && digits < 6) { number = number * 10 + c - '0'; digits++; }
            letters = (letters * 31 + char.ToLowerInvariant(c)) & 0xFFFF;
        }
        bool native = name.StartsWith("nebplnt", StringComparison.OrdinalIgnoreCase) && digits > 0;
        return native ? number : 1000 + letters;
    }

    /// <summary>How much of a sun of this half-width (radians) the planet leaves uncovered, 0..1. Soft, so the glow goes softly.</summary>
    public float SunSeen(Vector3 sunDirection, float sunHalfAngle)
    {
        float apart = MathF.Acos(Math.Clamp(Vector3.Dot(Direction, sunDirection), -1f, 1f));
        float t = Math.Clamp((apart - (HalfAngle - sunHalfAngle)) / (2f * Math.Max(sunHalfAngle, 1e-4f)), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}

/// <summary>SK3B — air, clouds and glow of each world, for <c>Planet.fx</c>. The numbers of the approved stills; lengths in planet radii.</summary>
/// <param name="Air">Scatters evenly; W = height in which the air thins to 1/e.</param>
/// <param name="Haze">Scatters forward; W = how much forward.</param>
/// <param name="Soak">What dust swallows; W = share of the light that scatters more than once.</param>
/// <param name="Shape">Height of the ground's relief, of the clouds, of their relief; strength of their shadow.</param>
/// <param name="CloudLight">W = cover.</param>
/// <param name="CloudDark">W = light from the glow below.</param>
/// <param name="Dusk">W = light where the sun never comes.</param>
/// <param name="GlowA">W = strength of the night glow.</param>
/// <param name="Sun">Strength of the sun; Y = strength of the dusk colour.</param>
/// <param name="Latitude">Which latitude faces the viewer, in degrees.</param>
/// <param name="Facing">Which longitude does, before the sector's own share.</param>
/// <param name="Roll">How far the north pole leans, in degrees.</param>
/// <param name="Drift">How much faster than the ground the clouds turn (share of the turn).</param>
/// <param name="Dim">Brightness of the whole planet on the screen under a white sun, 1 = as painted. As painted, the day sides are far
/// above <see cref="SkyLimits"/>; these are the largest values within them (<c>tools/sk1-sky-proof planet limits</c>). PLANETS_SK3B.md
/// shows both.</param>
public sealed record PlanetNumbers(string Folder, Vector4 Air, Vector4 Haze, Vector4 Soak, Vector4 Shape, Vector4 CloudLight, Vector4 CloudDark,
    Vector4 Dusk, Vector4 GlowA, Vector3 GlowB, Vector3 GlowC, Vector2 Sun, float Latitude, float Facing, float Roll, float Drift, float Dim)
{
    private static readonly PlanetNumbers[] All =
    [
        new("ember", new(1.2f, 1.1f, 1.0f, 0.0050f), new(7.5f, 5.4f, 3.7f, 0.55f), new(1.5f, 3f, 5f, 0.35f), new(0.070f, 0.006f, 0.0030f, 0.75f),
            new(0.150f, 0.118f, 0.095f, 1f), new(0.040f, 0.031f, 0.027f, 2.6f), new(1f, 0.34f, 0.16f, 0.002f),
            new(0.80f, 0.10f, 0.010f, 5f), new(1f, 0.17f, 0.015f), new(1f, 0.52f, 0.14f), new(2.2f, 0.55f), 4f, -4f, 10f, 0.2f, 0.42f),
        new("tempest", new(1.2f, 2.2f, 4.2f, 0.0145f), new(1.3f, 1.4f, 1.5f, 0.45f), new(0.5f, 0.7f, 1.2f, 0.55f), new(0.034f, 0.007f, 0.016f, 0.65f),
            new(0.90f, 0.92f, 0.94f, 0.92f), new(0.50f, 0.57f, 0.68f, 0f), new(0.80f, 0.52f, 0.62f, 0.0025f),
            new(0.24f, 0.42f, 1f, 1.5f), new(0.5f, 0.6f, 1f), new(0.85f, 0.9f, 1f), new(2.5f, 0.35f), -6f, 20f, 17f, 0f, 0.38f),
        new("haven", new(6.2f, 14.5f, 32f, 0.0036f), new(2.4f, 2.4f, 2.4f, 0.60f), new(0.8f, 1.6f, 0.4f, 0.6f), new(0.019f, 0.0045f, 0.008f, 0.72f),
            new(0.92f, 0.93f, 0.95f, 1f), new(0.50f, 0.54f, 0.60f, 0.8f), new(1f, 0.42f, 0.16f, 0.0012f),
            new(1f, 0.46f, 0.13f, 6f), new(1f, 0.6f, 0.25f), new(1f, 0.80f, 0.50f), new(3f, 0.75f), 14f, -8f, 16f, 0.2f, 0.37f),
    ];

    public static PlanetNumbers Of(PlanetWorld world) => All[(int)world];

    /// <summary>Under a weak or coloured sun the hulls are darker, so the planet behind them must be too.</summary>
    public float DimIn(SectorLook look)
        => Dim * MathF.Pow(Math.Clamp(SkyLimits.MostBehind(look) / ((SkyLimits.LitHull + 0.05f) / SkyLimits.MinHullContrast - 0.05f), 0.1f, 1f), 1f / 2.2f);

    /// <summary>Radius of the outermost air or cloud the shader draws (the same rule as in <c>Planet.fx</c>).</summary>
    public float Top => 1f + Math.Max(Air.W * 9f, Shape.Y * 1.5f);
}
