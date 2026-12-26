using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HH1 — the hull's surface round a hit, as a small height map in the hull's own axes. It is measured once, by
/// <see cref="Side"/> x <see cref="Side"/> lines through the drawn model (<see cref="RayMesh"/>), so what lies on it follows the ship
/// when it flies and turns, at no further cost.</summary>
internal struct HullPatch
{
    public const int Side = 7, Points = Side * Side;
    /// <summary>Marks a line that met no hull.</summary>
    private const float Missing = float.NaN;

    public Vector3 At, X, Y, Normal;
    public float Reach;

    /// <summary>Measures the surface. False: there is hardly any hull at this place.</summary>
    /// <param name="turn">Takes the model's axes to the hull's; <paramref name="scale"/> its units to the world's.</param>
    /// <param name="roll">Turns the map about the normal, so that its lines are not seen.</param>
    public static bool Measure(RayMesh hull, in Matrix turn, float scale, Vector3 at, Vector3 normal, float reach, float roll,
        Span<float> heights, out HullPatch patch)
    {
        var side = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, normal));
        var up = Vector3.Cross(normal, side);
        float c = MathF.Cos(roll), s = MathF.Sin(roll);
        patch = new HullPatch { At = at, Normal = normal, X = side * c + up * s, Y = up * c - side * s, Reach = reach };
        // Lines start one reach above the hull and end one below: what stands higher or lies deeper is another part of the ship.
        int found = 0;
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                var from = at + normal * reach + patch.X * (reach * Place(i)) + patch.Y * (reach * Place(j));
                bool met = hull.Enter(turn, scale, Vector3.Zero, from, -normal, reach * 2f, out float gone, out _);
                heights[j * Side + i] = met ? reach - gone : Missing;
                if (met) found++;
            }
        return found >= Points / 6;
    }

    private static float Place(int i) => i * (2f / (Side - 1)) - 1f;

    /// <summary>One measured point, in the hull's axes, lifted off it by <paramref name="lift"/>.</summary>
    public readonly bool Corner(ReadOnlySpan<float> heights, int i, int j, float lift, out Vector3 at)
    {
        float h = heights[j * Side + i];
        at = At + X * (Reach * Place(i)) + Y * (Reach * Place(j)) + Normal * ((float.IsNaN(h) ? 0f : h) + lift);
        return !float.IsNaN(h);
    }

    /// <summary>A place on the hull; <paramref name="x"/> and <paramref name="y"/> run from -1 to 1. False past the hull's edge.</summary>
    public readonly bool Surface(ReadOnlySpan<float> heights, float x, float y, float lift, out Vector3 at)
    {
        float u = (Math.Clamp(x, -1f, 1f) + 1f) * 0.5f * (Side - 1), v = (Math.Clamp(y, -1f, 1f) + 1f) * 0.5f * (Side - 1);
        int i = Math.Min((int)u, Side - 2), j = Math.Min((int)v, Side - 2);
        u -= i; v -= j;
        int k = j * Side + i;
        // The corners that lie on the hull share the weight of those that do not.
        float h = 0f, known = 0f;
        Take(heights[k], (1f - u) * (1f - v), ref h, ref known);
        Take(heights[k + 1], u * (1f - v), ref h, ref known);
        Take(heights[k + Side], (1f - u) * v, ref h, ref known);
        Take(heights[k + Side + 1], u * v, ref h, ref known);
        at = At + X * (Reach * x) + Y * (Reach * y) + Normal * ((known > 0f ? h / known : 0f) + lift);
        return known > 0.45f;
    }

    private static void Take(float height, float weight, ref float sum, ref float known)
    {
        if (float.IsNaN(height)) return;
        sum += height * weight; known += weight;
    }
}
