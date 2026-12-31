using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>IB1 — one hit on a rock. All its stones, dust and sparks follow from <paramref name="Seed"/> and its age.</summary>
/// <param name="Force">1 is a fighter's bullet, <see cref="RockHits.MissileForce"/> a missile. Size, number and reach grow with it, never with the rock.</param>
/// <param name="Share">How much of its stones it throws: less when many hits are alive.</param>
/// <param name="Skin">The rock it came off, for <see cref="RockSkins"/>.</param>
public readonly record struct RockHit(Vector3 At, Vector3 Normal, float Force, float Share, double Born, uint Seed, string Skin);

/// <summary>IB1 — what is alive of <c>visuals.rockHits.look</c>. Fixed size; the oldest hit makes room.</summary>
public sealed class RockHits
{
    public const int Most = 64;
    /// <summary>The last stone of a hit is gone after this.</summary>
    public const float Seconds = 2f;
    public const float MissileForce = 4f;

    private readonly RockHit[] _hits = new RockHit[Most];
    private int _first, _count;
    private uint _seed = 1117;

    public double Clock { get; private set; }
    public int Count => _count;
    public ref readonly RockHit this[int i] => ref _hits[(_first + i) % Most];

    /// <summary>From <see cref="HullHitShape.Strength"/>, 0 to 1: 0.9 for a mini-gun, 1.6 for a big autocannon, 4 for an anti-base shot.</summary>
    public static float Force(float strength) => 0.8f * MathF.Pow(5f, Math.Clamp(strength, 0f, 1f));

    public void Update(float seconds)
    {
        if (!(seconds > 0f)) return;
        Clock += seconds;
        while (_count > 0 && Clock - _hits[_first].Born >= Seconds) { _first = (_first + 1) % Most; _count--; }
    }

    public void Add(Vector3 at, Vector3 normal, float force, string skin)
    {
        if (!(normal.LengthSquared() > 1e-8f)) normal = Vector3.UnitY;
        float share = MathHelper.Clamp(1.15f - _count / 40f, 0.3f, 1f);
        if (_count == Most) { _first = (_first + 1) % Most; _count--; }
        _seed = EnhancedVfx.Hash(_seed + 1u);
        _hits[(_first + _count++) % Most] = new(at, Vector3.Normalize(normal), force, share, Clock, _seed, skin);
    }

    public void Reset() => _first = _count = 0;
}

/// <summary>IB1 — the shapes and numbers of the stones, apart from the drawing.</summary>
public static class RockHitShape
{
    public const int Shapes = 6, StoneCorners = 60, GritCorners = 12;
    /// <summary>Half a stone, its speed and its life, for a bullet.</summary>
    public const float StoneHalf = 1.9f, StoneSpeed = 34f, StoneLife = 2f;
    public const int Stones = 12, Dust = 6, Sparks = 16;
    /// <summary>Half a piece by its distance: below this it is less than a pixel, and left out.</summary>
    public const float TooSmall = 0.0005f;

    /// <summary>Corners, face normals and places in the skin.</summary>
    public sealed record Body(Vector3[] At, Vector3[] Normal, Vector2[] Place);

    public static readonly Body[] Stone = [.. Enumerable.Range(0, Shapes).Select(MakeStone)];
    public static readonly Body[] Grit = [.. Enumerable.Range(0, Shapes).Select(MakeGrit)];

    /// <summary>A broken stone: a ball of 20 flat faces, pulled out of shape and cut flat on two sides.</summary>
    private static Body MakeStone(int shape)
    {
        uint s = EnhancedVfx.Hash((uint)shape * 911u + 5u) | 1u;
        float g = (1f + MathF.Sqrt(5f)) / 2f;
        Vector3[] p = [new(-1, g, 0), new(1, g, 0), new(-1, -g, 0), new(1, -g, 0), new(0, -1, g), new(0, 1, g), new(0, -1, -g), new(0, 1, -g), new(g, 0, -1), new(g, 0, 1), new(-g, 0, -1), new(-g, 0, 1)];
        int[] f = [0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1];
        var stretch = new Vector3(1f, 0.45f + 0.35f * EnhancedVfx.Rand01(ref s), 0.6f + 0.3f * EnhancedVfx.Rand01(ref s));
        for (int i = 0; i < p.Length; i++)
        {
            var v = Vector3.Normalize(p[i]) * (0.68f + 0.42f * EnhancedVfx.Rand01(ref s));
            v.Y = Math.Clamp(v.Y, -0.55f, 0.7f); v.X = Math.Min(v.X, 0.75f);
            p[i] = v * stretch;
        }
        return Flat(p, f);
    }

    /// <summary>A splinter of four faces: at its size nobody can tell.</summary>
    private static Body MakeGrit(int shape)
    {
        uint s = EnhancedVfx.Hash((uint)shape * 577u + 3u) | 1u;
        Vector3[] p = [new(1, 1, 1), new(-1, -1, 1), new(-1, 1, -1), new(1, -1, -1)];
        for (int i = 0; i < 4; i++) p[i] *= 0.4f + 0.35f * EnhancedVfx.Rand01(ref s);
        return Flat(p, [0, 1, 2, 0, 3, 1, 0, 2, 3, 1, 3, 2]);
    }

    private static Body Flat(Vector3[] p, int[] faces)
    {
        var at = new Vector3[faces.Length]; var normal = new Vector3[faces.Length]; var place = new Vector2[faces.Length];
        for (int i = 0; i < faces.Length; i += 3)
        {
            Vector3 a = p[faces[i]], b = p[faces[i + 1]], c = p[faces[i + 2]], n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (Vector3.Dot(n, a + b + c) < 0f) n = -n;
            for (int k = 0; k < 3; k++)
            {
                var q = p[faces[i + k]];
                (at[i + k], normal[i + k]) = (q, n);
                // Each face takes its own small cut of the skin, laid on along its flattest side.
                place[i + k] = 0.07f * (Math.Abs(n.X) > Math.Max(Math.Abs(n.Y), Math.Abs(n.Z)) ? new Vector2(q.Y, q.Z) : Math.Abs(n.Y) > Math.Abs(n.Z) ? new Vector2(q.X, q.Z) : new Vector2(q.X, q.Y));
            }
        }
        return new(at, normal, place);
    }

    /// <summary>Freshly broken stone: the rock's own hue, but paler than its weathered skin.</summary>
    public static Vector3 Fresh(Vector3 skin)
    {
        float bright = Math.Max(0.02f, Math.Max(skin.X, Math.Max(skin.Y, skin.Z))), wanted = Math.Max(bright, 0.5f);
        return Vector3.Lerp(skin * (wanted / bright), new(wanted), 0.18f);
    }

    /// <summary>A stone shows a small cut of the skin, and a crack or a bright spot would fill all of it: brightness stays between 0.55 and
    /// 1.6 of the mean. Returns the mean colour, 0 to 1.</summary>
    public static Vector3 Soften(Rgba32[] skin)
    {
        double sum = 0;
        foreach (var p in skin) sum += p.R + p.G + p.B;
        double mean = Math.Max(1, sum / Math.Max(1, skin.Length));
        double r = 0, g = 0, b = 0;
        for (int i = 0; i < skin.Length; i++)
        {
            var p = skin[i];
            double own = Math.Max(1, p.R + p.G + p.B), k = Math.Clamp(Math.Pow(own / mean, 0.6), 0.55, 1.6) * mean / own;
            byte Of(byte c) => (byte)Math.Clamp(c * k, 0, 255);
            skin[i] = new(Of(p.R), Of(p.G), Of(p.B), 255);
            r += skin[i].R; g += skin[i].G; b += skin[i].B;
        }
        return Vector3.Max(new Vector3((float)r, (float)g, (float)b) / (255f * Math.Max(1, skin.Length)), new(0.02f));
    }
}
