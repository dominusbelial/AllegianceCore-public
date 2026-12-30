using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// A group of rocks that circles the sector's planet, like the <see cref="SkyBodyForm.Swarm"/> before the sun but larger: it crosses the planet's
/// face, throws its shadows on it, goes round behind it and is dark in the planet's own shadow. Asked for by the owner on 2026-12-30, "suggesting
/// we are in one of those groups". From the sector's seed and the match clock, so every pilot sees the same. Lengths are in planet radii from
/// the planet's middle.
/// </summary>
/// <param name="Out">Where it stands at angle 0: between the planet and the viewer.</param>
/// <param name="Along">Where it goes from there.</param>
/// <param name="Lift">How far its path passes beside the planet's middle.</param>
internal readonly record struct PlanetGroup(int Seed, Vec Out, Vec Along, float Radius, float Lift, double Period, float Phase, PlanetGroup.Rock[] Rocks)
{
    public const int Large = 5;

    /// <summary>The rocks that look like small moons; the others have the colours of the sectors' asteroids.</summary>
    public static bool Pale(int rock) => rock % 4 == 1;

    /// <param name="At">From the group's middle: along the way, outwards, and across.</param>
    internal readonly record struct Rock(Vec At, float Size, Vec Spin, float Turn);

    /// <summary>The groups of a sector: two that take turns, or none without a planet.</summary>
    public static PlanetGroup[] Of(SectorLook look)
    {
        if (look.Planet is not { } planet) return [];
        var random = new SkyRandom(SkyNoise.Avalanche(look.Seed ^ 0x6A0Fu));
        float distance = 1f / MathF.Sin(planet.HalfAngle);
        var towards = -planet.Direction;
        // Past the side the sun stands on: then the shadows fall on the face the viewer sees.
        var side = look.HasSun ? look.SunDirection - towards * Vec.Dot(look.SunDirection, towards) : random.OnSphere();
        side = Vec.Normalize(side - towards * Vec.Dot(side, towards));
        float period = random.Range(1000f, 1280f), first = random.Range(40f, 130f);
        var groups = new PlanetGroup[2];
        for (int g = 0; g < groups.Length; g++)
        {
            float lean = random.Range(-0.5f, 0.5f);
            var along = Vec.Normalize(side * MathF.Cos(lean) + Vec.Cross(towards, side) * MathF.Sin(lean));
            var rocks = new Rock[26];
            for (int i = 0; i < rocks.Length; i++)
            {
                // The large ones each have their own stretch of the way, the small ones make a long train around them.
                bool large = i < Large;
                rocks[i] = large
                    ? new(new((i - 2) * 0.23f + random.Range(-0.07f, 0.07f), random.Range(-0.12f, 0.12f), random.Range(-0.17f, 0.17f)), random.Range(0.050f, 0.100f), random.OnSphere(), random.Unit())
                    : new(new(Bell(ref random) * 1.05f, random.Range(-0.14f, 0.14f), Bell(ref random) * 0.30f), random.Range(0.009f, 0.036f), random.OnSphere(), random.Unit());
            }
            // Never nearer to the viewer than a third of the way: they must look far away.
            groups[g] = new((int)(random.Next() & 0xFFFF), towards, along, Math.Min(random.Range(1.55f, 1.95f), distance * 0.62f), random.Range(-0.5f, 0.5f), period,
                1f - (first + period * g * random.Range(0.44f, 0.56f)) / period, rocks);
        }
        return groups;
    }

    // -1..1, mostly near 0.
    private static float Bell(ref SkyRandom random) => (random.Unit() + random.Unit() + random.Unit()) / 1.5f - 1f;

    /// <summary>A rock's place at this second of the match.</summary>
    public Vec Place(in Rock rock, double seconds)
    {
        float a = MathF.Tau * (float)((seconds / Period + Phase) % 1.0) + rock.At.X / Radius, r = Radius + rock.At.Y;
        return (Out * MathF.Cos(a) + Along * MathF.Sin(a)) * r + Vec.Cross(Out, Along) * (Lift * MathF.Cos(a) + rock.At.Z);
    }

    /// <summary>How much sun a place gets: 0 in the planet's shadow, which has a soft edge.</summary>
    public static float Lit(Vec place, Vec sun)
    {
        float along = Vec.Dot(place, sun);
        if (along >= 0f) return 1f;
        float t = Math.Clamp(((place - sun * along).Length() - 0.94f) / 0.12f, 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}

/// <summary>The shadows that <see cref="PlanetGroup"/>s throw on the planet: a soft dark patch for each rock, laid on the globe along the sun's rays.</summary>
internal sealed class PlanetShadows
{
    private const int Around = 18;
    private const float Dark = 0.62f;
    private readonly VertexPositionColor[] _corners = new VertexPositionColor[64 * Around * 9];
    public int Count { get; private set; }

    public void Clear() => Count = 0;

    /// <param name="planet">Unit vector from the viewer to the planet, which stands <paramref name="distance"/> away.</param>
    /// <returns>Whether any of the shadow can be seen.</returns>
    public bool Add(Vec rock, float size, Vec sun, Vec planet, float distance, float scale)
    {
        float along = Vec.Dot(rock, sun);
        var beside = rock - sun * along;
        if (along <= 0f || beside.LengthSquared() >= 1f || Count + Around * 9 > _corners.Length) return false;
        var right = Vec.Normalize(Vec.Cross(sun, Math.Abs(sun.Z) < 0.9f ? Vec.UnitZ : Vec.UnitX));
        var up = Vec.Cross(sun, right);
        int before = Count;
        // The sun is a disc: the farther the rock, the softer its shadow's edge.
        float soft = size * 0.25f + along * 0.010f, core = Math.Max(size * 0.15f, size * 0.9f - soft), edge = size * 0.9f + soft;
        for (int i = 0; i < Around; i++)
        {
            float a = MathF.Tau * i / Around, b = MathF.Tau * (i + 1) / Around;
            var (a0, a1, b0, b1) = (On(a, core), On(a, edge), On(b, core), On(b, edge));
            var middle = On(0f, 0f);
            Face(middle, a0, b0, Dark, Dark, Dark);
            Face(a0, a1, b0, Dark, 0f, Dark);
            Face(b0, a1, b1, Dark, 0f, 0f);
        }
        return Count > before;

        Vec On(float angle, float radius)
        {
            var w = beside + (right * MathF.Cos(angle) + up * MathF.Sin(angle)) * radius;
            float square = w.LengthSquared();
            if (square > 0.9999f) (w, square) = (w * (0.99995f / MathF.Sqrt(square)), 0.9999f);
            return w + sun * MathF.Sqrt(1f - square);
        }
        void Face(Vec a, Vec b, Vec c, float da, float db, float dc)
        {
            // Not on the far side of the globe.
            float horizon = 1f / distance;
            if (-Vec.Dot(a, planet) < horizon || -Vec.Dot(b, planet) < horizon || -Vec.Dot(c, planet) < horizon) return;
            Corner(a, da); Corner(b, db); Corner(c, dc);
        }
        void Corner(Vec p, float dark)
        {
            var at = (planet * distance + p) * scale;
            _corners[Count++] = new(new Vector3(at.X, at.Y, at.Z), new Color(0f, 0f, 0f, dark));
        }
    }

    public void Draw(GraphicsDevice gd)
    {
        if (Count > 0) gd.DrawUserPrimitives(PrimitiveType.TriangleList, _corners, 0, Count / 3);
    }
}
