using System;
using System.Collections.Generic;
using Allegiance.Core;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One engine nozzle in the model's own units and axes: the centre of its opening, the radius of
/// the largest disc that stays inside it, and the distance to the nearest other nozzle.</summary>
public readonly record struct EngineNozzle(SimVec Centre, float Radius, float Spacing);

/// <summary>NG4C — measures the nozzle opening at each <c>"thrust"</c> frame, for
/// <c>visuals.engine.nozzleGlow</c>. A frame gives only a point (native draws one decal there,
/// <c>effect/thinggeo.cpp:1426-1443</c>) and openings range from about 0.1 to 0.7 model units, so the size
/// comes from the mesh: the cross-section around the frame at the nozzle's rear lip.</summary>
public static class EngineNozzles
{
    /// <summary>Used when the hull does not close around the frame, and for stand-in hulls.</summary>
    public const float DefaultRadius = 0.22f;

    /// <summary>Smallest disc: a few hulls model the engine as a closed spike with no opening.</summary>
    public const float MinRadius = 0.08f;

    /// <summary>Largest disc, in model units, so a frame on a wide flat tail does not light all of it.</summary>
    public const float MaxRadius = 0.7f;

    /// <summary>Largest disc as a fraction of the distance to the next nozzle: neighbours never touch.</summary>
    public const float MaxSpacingFraction = 0.44f;

    private const int Rays = 16;
    private const float DepthStep = 0.05f, SearchAft = 1f, SearchForward = 0.5f, Reach = 3f, Inside = 0.95f, LipDepth = 0.15f;

    /// <summary>One nozzle per <c>"thrust"</c> frame, in frame order.</summary>
    public static IReadOnlyList<EngineNozzle> Measure(MdlFile model) => Measure(model.Meshes, model.Frames);

    /// <inheritdoc cref="Measure(MdlFile)"/>
    public static IReadOnlyList<EngineNozzle> Measure(IReadOnlyList<MdlMesh> meshes, IReadOnlyList<MdlFrame> frames)
    {
        var points = new List<SimVec>();
        foreach (var frame in frames)
            if (NativeFrameAnchors.IsThrust(frame))
                points.Add(new SimVec(frame.Position[0], frame.Position[1], frame.Position[2]));
        var nozzles = new EngineNozzle[points.Count];
        var near = new List<(SimVec A, SimVec B, SimVec C)>();
        var section = new List<(float X0, float Y0, float X1, float Y1)>();
        Span<float> hits = stackalloc float[Rays];
        for (int i = 0; i < nozzles.Length; i++)
        {
            float spacing = float.MaxValue;
            for (int j = 0; j < points.Count; j++)
                if ((points[j] - points[i]).Length() is var distance and > 1e-3f) spacing = MathF.Min(spacing, distance);
            nozzles[i] = MeasureOne(meshes, points[i], spacing, near, section, hits);
        }
        return nozzles;
    }

    private static EngineNozzle MeasureOne(IReadOnlyList<MdlMesh> meshes, SimVec at, float spacing,
        List<(SimVec, SimVec, SimVec)> near, List<(float, float, float, float)> section, Span<float> hits)
    {
        float cap = Cap(spacing);
        CollectNear(meshes, at, near);

        // The model's nose is +Z. Find the rearmost closed section next to the frame: the lip.
        float lip = 0;
        if (Closed(at.X, at.Y, at.Z, near, section, hits))
        {
            while (lip > -SearchAft && Closed(at.X, at.Y, at.Z + lip - DepthStep, near, section, hits)) lip -= DepthStep;
        }
        else
        {
            do lip += DepthStep;
            while (lip <= SearchForward && !Closed(at.X, at.Y, at.Z + lip, near, section, hits));
        }
        if (lip <= -SearchAft || lip > SearchForward)
            return new(at, MathF.Min(DefaultRadius, cap), spacing);

        // Many lips are chamfered or slightly tilted: the opening is the widest section just inside.
        float widest = 0, recentred = 0;
        SimVec middle = at;
        for (float depth = lip; depth <= lip + LipDepth + 1e-3f; depth += DepthStep)
        {
            if (!Closed(at.X, at.Y, at.Z + depth, near, section, hits)) break;
            widest = MathF.Max(widest, Least(hits) * Inside);
            float x = 0, y = 0;
            for (int k = 0; k < Rays; k++)
            {
                var (dx, dy) = Direction(k);
                x += dx * hits[k] / Rays; y += dy * hits[k] / Rays;
            }
            if (!Closed(at.X + x, at.Y + y, at.Z + depth, near, section, hits)) continue;
            float radius = Least(hits) * Inside;
            if (radius <= recentred || radius > cap || x * x + y * y > radius * radius) continue;
            recentred = radius;
            middle = new SimVec(at.X + x, at.Y + y, at.Z);
        }
        // The frame is where the artist put the engine, so it is the centre unless it sits almost on a wall.
        bool offCentre = widest < .5f * recentred;
        var centre = offCentre ? middle : at;
        // Just behind the lip, so a capped nozzle does not hide the disc.
        return new(new SimVec(centre.X, centre.Y, at.Z + lip - DepthStep),
            MathF.Min(cap, MathF.Max(MinRadius, offCentre ? recentred : widest)), spacing);
    }

    private static float Least(ReadOnlySpan<float> values)
    {
        float least = Reach;
        foreach (float value in values) least = MathF.Min(least, value);
        return least;
    }

    private static float Cap(float spacing) => MathF.Min(MaxRadius, spacing * MaxSpacingFraction);

    private static (float X, float Y) Direction(int ray)
        => (MathF.Cos(ray * MathF.Tau / Rays), MathF.Sin(ray * MathF.Tau / Rays));

    private static void CollectNear(IReadOnlyList<MdlMesh> meshes, SimVec at, List<(SimVec, SimVec, SimVec)> near)
    {
        near.Clear();
        float back = at.Z - SearchAft - DepthStep, front = at.Z + SearchForward + DepthStep;
        foreach (var mesh in meshes)
            for (int t = 0; t + 2 < mesh.Indices.Length; t += 3)
            {
                SimVec a = Vertex(mesh, t), b = Vertex(mesh, t + 1), c = Vertex(mesh, t + 2);
                if (MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) >= back && MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) <= front)
                    near.Add((a, b, c));
            }
    }

    private static SimVec Vertex(MdlMesh mesh, int index)
    {
        int v = 3 * mesh.Indices[index];
        return new SimVec(mesh.Positions[v], mesh.Positions[v + 1], mesh.Positions[v + 2]);
    }

    /// <summary>Distance to the hull along every ray in the plane at <paramref name="z"/>; false if one escapes.</summary>
    private static bool Closed(float x, float y, float z, List<(SimVec A, SimVec B, SimVec C)> near,
        List<(float X0, float Y0, float X1, float Y1)> section, Span<float> hits)
    {
        section.Clear();
        Span<float> cut = stackalloc float[4];
        foreach (var (a, b, c) in near)
        {
            int n = 0;
            Cut(a, b, z, cut, ref n); Cut(b, c, z, cut, ref n); Cut(c, a, z, cut, ref n);
            if (n == 4) section.Add((cut[0] - x, cut[1] - y, cut[2] - x, cut[3] - y));
        }
        bool closed = true;
        for (int k = 0; k < Rays; k++)
        {
            var (dx, dy) = Direction(k);
            float best = Reach;
            foreach (var (x0, y0, x1, y1) in section)
            {
                float side0 = dx * y0 - dy * x0, side1 = dx * y1 - dy * x1;
                if (side0 * side1 > 0 || side0 == side1) continue;
                float s = side0 / (side0 - side1);
                float along = dx * (x0 + s * (x1 - x0)) + dy * (y0 + s * (y1 - y0));
                if (along > 1e-4f) best = MathF.Min(best, along);
            }
            hits[k] = best;
            closed &= best < Reach;
        }
        return closed;
    }

    private static void Cut(SimVec a, SimVec b, float z, Span<float> cut, ref int n)
    {
        if (n == 4 || a.Z >= z == b.Z >= z) return;
        float s = (z - a.Z) / (b.Z - a.Z);
        cut[n++] = a.X + s * (b.X - a.X);
        cut[n++] = a.Y + s * (b.Y - a.Y);
    }
}
