using Allegiance.Core;
using Allegiance.Core.Collision;

namespace Allegiance.Tools.HullParts;

/// <summary>MA044B — the four names a collision part can have (plan task MA-044).</summary>
public enum PartName { Engine, Weapon, Body, Unknown }

/// <summary>A weapon mount that has a frame in the collision file. <paramref name="At"/> is in model units, ship frame.</summary>
public readonly record struct WeaponMount(int Index, bool Fixed, string Frame, Vector3 At);

/// <summary>What is measured of one collision part, in model units and in the ship's frame (x right, y up, z back; the
/// nose is -Z). Distances are signed: negative is inside the part. One entry per engine point and per weapon mount.</summary>
public sealed record PartMeasure(int Index, Vector3 Min, Vector3 Max, double VolumeShare,
    IReadOnlyList<double> EngineDistances, IReadOnlyList<double> WeaponDistances);

/// <summary>
/// MA044B, mapping A — reads the engine points and weapon mounts of a hull and names its collision parts by a fixed
/// rule. It is a developer tool: nothing in the game uses these names.
/// </summary>
public static class HullPartFacts
{
    /// <summary>Every point native draws an engine glow at: each model frame with "thrust" in its name
    /// (<c>Allegiance/src/effect/thinggeo.cpp:1432</c>), turned half round as native's <c>TransformOffset</c> does
    /// (<c>:1064-1070</c>). Collision files have no engine frame. The points are in the units the model was built in,
    /// where its parts lie on its drawing. The game then draws some models at another scale than their collision shape:
    /// see <see cref="DrawnScale"/>.</summary>
    public static Vector3[] EnginePoints(MdlFile model) => [.. model.Frames
        .Where(f => f.Name.Contains("thrust", StringComparison.Ordinal))
        .Select(f => new Vector3(-f.Position[0], f.Position[1], -f.Position[2])).Distinct()];

    /// <summary>How large the game draws the model next to its collision shape. Native scales the drawing by its furthest
    /// corner (<c>effect/thinggeo.cpp:1053</c>, <c>:1187</c>) and the shape by the radius in its file
    /// (<c>Igc/hullTypeIGC.cpp:62</c>); a coarse detail level that is too large makes the drawing smaller.</summary>
    public static float DrawnScale(MdlFile model, CvhFile cvh) => cvh.Radius / DrawnRadius(model);

    /// <summary>The furthest corner over every level of detail (native <c>engine/geometry.cpp:408-418</c>, <c>:1748-1758</c>).</summary>
    private static float DrawnRadius(MdlFile model) => model.Meshes.Concat(model.LodLevels.SelectMany(l => l.Meshes))
        .SelectMany(m => Enumerable.Range(0, m.VertexCount).Select(i => new Vector3(m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2]).Length())).Max();

    /// <summary>The hull's weapon mounts, from the core's frame names and the collision file
    /// (<c>Allegiance/src/Igc/hullTypeIGC.cpp:89-136</c>; x negated as <c>_Utility/HitTest.cpp:797</c>). A mount
    /// without a frame sits at the ship's centre in native, which says nothing about a part, so it is left out.</summary>
    public static WeaponMount[] WeaponMounts(DataHullTypeIGC hull, CvhFile cvh) => [.. hull.Hardpoints
        .Select((mount, i) => (mount, i, frame: cvh.Frames.Where(f => f.Name == mount.FrameName).Take(1).ToArray()))
        .Where(m => m.frame.Length == 1)
        .Select(m => new WeaponMount(m.i, m.mount.Fixed, m.mount.FrameName,
            new Vector3(-m.frame[0].Position.X, m.frame[0].Position.Y, m.frame[0].Position.Z)))];

    /// <summary>Measures every part of a hull. Corners have x negated, as native loads them
    /// (<c>_Utility/HitTest.cpp:735-737</c>) and as <see cref="Collider"/> tests them since P1171.</summary>
    public static PartMeasure[] Measure(CvhFile cvh, IReadOnlyList<Vector3> engines, IReadOnlyList<WeaponMount> weapons)
    {
        var solids = cvh.Hulls.Select(h => new ConvexPart([.. h.Vertices.Select(v => new Vector3(-v.Position.X, v.Position.Y, v.Position.Z))])).ToArray();
        double total = solids.Sum(s => s.Volume);
        return [.. solids.Select((s, i) => new PartMeasure(i, s.Min, s.Max, total > 0 ? s.Volume / total : 0,
            [.. engines.Select(s.Distance)], [.. weapons.Select(w => s.Distance(w.At))]))];
    }
}

/// <summary>The limits of <see cref="HullPartRule"/>: three distances as shares of the ship's radius, and a share of its volume.</summary>
public sealed record PartLimits(double Near, double Far, double Margin, double MainHull);

/// <summary>
/// MA044B, mapping A — the naming rule. All distances are shares of the ship's radius.
/// <list type="number">
/// <item>An engine point or weapon mount belongs to the part it is closest to, when it lies inside that part or within
/// <see cref="PartLimits.Near"/> of it.</item>
/// <item>It is a doubtful sign, not a clear one, when the closest part is between <see cref="PartLimits.Near"/> and
/// <see cref="PartLimits.Far"/> away, or when a second part is within <see cref="PartLimits.Margin"/> of being as close. Past
/// <see cref="PartLimits.Far"/> it says nothing.</item>
/// <item>A part is "engine" with a clear engine point and no weapon mount, "weapon" the other way round, "body" with
/// no sign at all. With both kinds, or only doubtful signs, it is "unknown".</item>
/// <item>A part with more than <see cref="PartLimits.MainHull"/> of the ship's volume is the hull itself. It is never "engine" or
/// "weapon"; with a sign it is "unknown". So a ship of one part is always "unknown".</item>
/// <item>Without any engine point nobody knows where the engine is: no part is "body" then.</item>
/// </list>
/// The limits come from the 135 other flyable models of the stock core: 95 % of their engine points and 90 % of their
/// weapon mounts lie inside a part or within 5 % of one.
/// </summary>
public static class HullPartRule
{
    public static readonly PartLimits Limits = new(Near: 0.05, Far: 0.10, Margin: 0.02, MainHull: 0.5);

    private enum Sign { None, Doubtful, Clear }

    public static PartName[] Name(IReadOnlyList<PartMeasure> parts, double radius, PartLimits? limits = null)
    {
        var limit = limits ?? Limits;
        bool engineKnown = parts.Count > 0 && parts[0].EngineDistances.Count > 0;
        return [.. parts.Select(p =>
        {
            var engine = Strongest(p, parts, x => x.EngineDistances, radius, limit);
            var weapon = Strongest(p, parts, x => x.WeaponDistances, radius, limit);
            if (engine == Sign.None && weapon == Sign.None) return engineKnown && parts.Count > 1 ? PartName.Body : PartName.Unknown;
            if (p.VolumeShare > limit.MainHull) return PartName.Unknown;
            if (engine == Sign.Clear && weapon == Sign.None) return PartName.Engine;
            if (weapon == Sign.Clear && engine == Sign.None) return PartName.Weapon;
            return PartName.Unknown;
        })];
    }

    private static Sign Strongest(PartMeasure part, IReadOnlyList<PartMeasure> all, Func<PartMeasure, IReadOnlyList<double>> distances, double radius, PartLimits limit)
    {
        var best = Sign.None;
        for (int point = 0; point < distances(part).Count; point++)
        {
            double mine = distances(part)[point] / radius;
            double other = all.Where(p => p.Index != part.Index).Select(p => distances(p)[point] / radius).DefaultIfEmpty(double.PositiveInfinity).Min();
            if (mine > limit.Far || mine >= other + limit.Margin) continue;             // too far, or clearly another part's
            var sign = mine <= limit.Near && other >= mine + limit.Margin ? Sign.Clear : Sign.Doubtful;
            if (sign > best) best = sign;
        }
        return best;
    }
}

/// <summary>A convex solid given by its corners: signed distance and volume. Brute force; hulls have few corners.</summary>
public sealed class ConvexPart
{
    private readonly List<(Vector3 A, Vector3 B, Vector3 C)> _faces = [];
    private readonly List<(Vector3 At, Vector3 Out)> _planes = [];

    public ConvexPart(Vector3[] corners)
    {
        Min = new(corners.Min(v => v.X), corners.Min(v => v.Y), corners.Min(v => v.Z));
        Max = new(corners.Max(v => v.X), corners.Max(v => v.Y), corners.Max(v => v.Z));
        float slack = 1e-4f * (Max - Min).Length();
        for (int a = 0; a < corners.Length; a++)
            for (int b = a + 1; b < corners.Length; b++)
                for (int c = b + 1; c < corners.Length; c++)
                {
                    var normal = Vector3.CrossProduct(corners[b] - corners[a], corners[c] - corners[a]);
                    float length = normal.Length();
                    if (length < 1e-9f) continue;
                    normal *= 1f / length;
                    float lo = 0, hi = 0;
                    foreach (var p in corners)
                    {
                        float off = (p - corners[a]) * normal;
                        if (off < lo) lo = off; else if (off > hi) hi = off;
                        if (lo < -slack && hi > slack) break;           // corners on both sides: not a face
                    }
                    if (hi <= slack) Add(corners[a], corners[b], corners[c], normal);
                    if (lo >= -slack) Add(corners[a], corners[b], corners[c], normal * -1f);              // a flat part keeps both sides
                }
        if (_faces.Count == 0) throw new ArgumentException("corners do not span a surface");
        Volume = GridVolume();

        void Add(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
        {
            _faces.Add((a, b, c));
            if (!_planes.Any(p => p.Out * outward > 1 - 1e-6f)) _planes.Add((a, outward));      // one per side of the solid
        }
    }

    public Vector3 Min { get; }
    public Vector3 Max { get; }
    public double Volume { get; }

    /// <summary>Distance to the surface: negative inside, positive outside.</summary>
    public double Distance(Vector3 p)
    {
        double depth = Depth(p);
        return depth <= 0 ? depth : _faces.Min(f => ToTriangle(p, f.A, f.B, f.C));
    }

    private double Depth(Vector3 p)
    {
        double worst = double.NegativeInfinity;
        foreach (var side in _planes) worst = Math.Max(worst, (p - side.At) * side.Out);
        return worst;
    }

    // Counts the centres of a 24 x 24 x 24 grid over the box; no random numbers, so every run gives the same share.
    private double GridVolume()
    {
        const int n = 24;
        var step = (Max - Min) * (1f / n);
        int inside = 0;
        for (int x = 0; x < n; x++)
            for (int y = 0; y < n; y++)
                for (int z = 0; z < n; z++)
                    if (Depth(Min + new Vector3((x + .5f) * step.X, (y + .5f) * step.Y, (z + .5f) * step.Z)) <= 0) inside++;
        return (double)inside * step.X * step.Y * step.Z;
    }

    private static double ToTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.CrossProduct(b - a, c - a);
        bool over = Vector3.CrossProduct(b - a, p - a) * normal >= 0 && Vector3.CrossProduct(c - b, p - b) * normal >= 0
            && Vector3.CrossProduct(a - c, p - c) * normal >= 0;
        if (over) return Math.Abs((p - a) * normal) / normal.Length();
        return Math.Min(ToEdge(p, a, b), Math.Min(ToEdge(p, b, c), ToEdge(p, c, a)));
    }

    private static double ToEdge(Vector3 p, Vector3 a, Vector3 b)
    {
        var along = b - a;
        float t = Math.Clamp((p - a) * along / along.LengthSquared(), 0f, 1f);
        return (p - a - along * t).Length();
    }
}
