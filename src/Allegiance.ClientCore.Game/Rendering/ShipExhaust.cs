using System;
using System.Collections.Generic;
using Allegiance.Core;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One place a booster's exhaust leaves a model, in the model's own units and axes (nose +Z).</summary>
/// <param name="Radius">Radius of the opening, or of the group of openings a smoke-only port stands for.</param>
/// <param name="Flame">Looks A and B burn a flame here.</param>
/// <param name="Smoke">Looks A and B let their smoke start here.</param>
public readonly record struct ExhaustPort(SimVec Centre, float Radius, bool Flame, bool Smoke);

/// <summary>BP1 — where a hull's booster exhaust leaves. Native reads only the frame names: "rocket" first, then "smoke"
/// (<c>effect/thinggeo.cpp:786-796</c>); <see cref="KindOf"/> is that rule and look <c>classic</c> uses nothing else. Looks A and B
/// also need the openings: a flame burns in every engine nozzle ("thrust" frame, <see cref="EngineNozzles"/>) and the smoke leaves
/// from the "smoke" frames, or from the nozzles where a hull has none.</summary>
public static class ShipExhaust
{
    /// <summary>Smoke streams of one ship at most: neighbours are joined until this many are left.</summary>
    public const int MaxSmokePorts = 3;

    /// <summary>What native does at a frame (<c>thinggeo.cpp:786-796</c>, <c>ZString::Find</c> is case-sensitive).</summary>
    public static ExhaustFrameKind KindOf(string frameName)
        => frameName.Contains("rocket", StringComparison.Ordinal) ? ExhaustFrameKind.Rocket
            : frameName.Contains("smoke", StringComparison.Ordinal) ? ExhaustFrameKind.Smoke : ExhaustFrameKind.None;

    /// <summary>The ports of a model for looks A and B; empty when it has neither frame, and the caller uses today's point.</summary>
    public static IReadOnlyList<ExhaustPort> Measure(IReadOnlyList<MdlMesh> meshes, IReadOnlyList<MdlFrame> frames)
    {
        var nozzles = EngineNozzles.Measure(meshes, frames);
        var ports = new List<ExhaustPort>();
        // Two frames on one engine would burn twice as bright.
        foreach (var n in nozzles)
            if (!ports.Exists(p => (p.Centre - n.Centre).Length() < MathF.Max(0.5f * MathF.Max(p.Radius, n.Radius), 0.05f)))
                ports.Add(new(n.Centre, n.Radius, Flame: true, Smoke: false));
        int engines = ports.Count;
        SimVec middle = default;
        for (int i = 0; i < engines; i++) middle += ports[i].Centre * (1f / engines);

        bool smoke = false;
        foreach (var frame in frames)
        {
            if (KindOf(frame.Name) == ExhaustFrameKind.None) continue;
            smoke = true;
            var at = new SimVec(frame.Position[0], frame.Position[1], frame.Position[2]);
            int own = -1;
            for (int i = 0; i < ports.Count && own < 0; i++)
                if (Beside(ports[i].Centre, at) < MathF.Max(ports[i].Radius, 0.12f) && MathF.Abs(ports[i].Centre.Z - at.Z) < 1f) own = i;
            if (own >= 0) { ports[own] = ports[own] with { Smoke = true }; continue; }
            at = PastTheHull(meshes, at);
            // In the middle of a group of engines there is no opening: that frame stands for all of them.
            float spread = 0f;
            for (int i = 0; i < engines; i++) spread = MathF.Max(spread, Beside(ports[i].Centre, middle));
            bool group = engines > 1 && Beside(middle, at) < 0.35f * spread && MathF.Abs(middle.Z - at.Z) < 1f;
            ports.Add(new(at, group ? spread * 0.7f : EngineNozzles.DefaultRadius, Flame: !group, Smoke: true));
        }
        if (!smoke)
            for (int i = 0; i < ports.Count; i++) ports[i] = ports[i] with { Smoke = true };
        Join(ports);
        return ports;
    }

    /// <summary>Joins the two closest smoke ports until <see cref="MaxSmokePorts"/> are left. Flames stay where they are.</summary>
    private static void Join(List<ExhaustPort> ports)
    {
        while (ports.FindAll(p => p.Smoke).Count > MaxSmokePorts)
        {
            int a = 0, b = 0; float least = float.MaxValue;
            for (int i = 0; i < ports.Count; i++)
                for (int j = i + 1; j < ports.Count; j++)
                    if (ports[i].Smoke && ports[j].Smoke && (ports[i].Centre - ports[j].Centre).Length() is var d && d < least) (a, b, least) = (i, j, d);
            var joined = new ExhaustPort((ports[a].Centre + ports[b].Centre) * 0.5f, MathF.Max(ports[a].Radius, ports[b].Radius) + least * 0.35f, false, true);
            ports[a] = ports[a] with { Smoke = false }; ports[b] = ports[b] with { Smoke = false };
            ports.Add(joined);
            ports.RemoveAll(p => !p.Flame && !p.Smoke);
        }
    }

    private static float Beside(SimVec a, SimVec b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>A few frames lie inside the hull (<c>cap08</c>: ahead of its middle). Moves such a point straight back to where
    /// the hull ends behind it, so that its flame is not hidden.</summary>
    private static SimVec PastTheHull(IReadOnlyList<MdlMesh> meshes, SimVec at)
    {
        float back = at.Z;
        foreach (var mesh in meshes)
            for (int t = 0; t + 2 < mesh.Indices.Length; t += 3)
            {
                var a = Vertex(mesh, t); var b = Vertex(mesh, t + 1); var c = Vertex(mesh, t + 2);
                float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (MathF.Abs(area) < 1e-9f) continue;
                float u = ((at.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (at.Y - a.Y)) / area;
                float v = ((b.X - a.X) * (at.Y - a.Y) - (at.X - a.X) * (b.Y - a.Y)) / area;
                if (u >= 0f && v >= 0f && u + v <= 1f) back = MathF.Min(back, a.Z + u * (b.Z - a.Z) + v * (c.Z - a.Z));
            }
        return new SimVec(at.X, at.Y, back);
    }

    private static SimVec Vertex(MdlMesh mesh, int index)
    {
        int v = 3 * mesh.Indices[index];
        return new SimVec(mesh.Positions[v], mesh.Positions[v + 1], mesh.Positions[v + 2]);
    }
}

/// <summary>What native's booster emits at a model frame.</summary>
public enum ExhaustFrameKind
{
    None,
    /// <summary>One <c>e_booster</c> particle (<c>thinggeo.cpp:866-912</c>).</summary>
    Smoke,
    /// <summary>A pair of fire and smoke (<c>thinggeo.cpp:798-864</c>).</summary>
    Rocket,
}
