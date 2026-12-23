using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>A lit, coloured vertex. MonoGame has no stock one without a texture.</summary>
public struct CockpitVertex : IVertexType
{
    public Vector3 Position;
    public Vector3 Normal;
    public Color Color;

    public static readonly VertexDeclaration Declaration = new(
        new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
        new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
        new VertexElement(24, VertexElementFormat.Color, VertexElementUsage.Color, 0));
    readonly VertexDeclaration IVertexType.VertexDeclaration => Declaration;
}

/// <summary>
/// MA027 — one plain cabin for every hull, built from boxes: canopy rails, a low console, side frames and
/// what is behind the pilot. Original geometry; native has no cockpit interior.
/// <para>Metres, with the pilot's eye at the origin and the ship's own axes: +X right, +Y up, -Z forward.
/// It does not follow the hull's <c>cockpt</c> point (<c>Igc/hullTypeIGC.cpp:80</c>); that is MA-029.</para>
/// </summary>
public static class CockpitInteriorMesh
{
    /// <summary>The cabin's own clip planes. The scene's near plane is 1 m, further than most of the cabin.</summary>
    public const float Near = 0.05f, Far = 6f;

    /// <summary>The plan's ceiling (P4: 2,000 to 8,000 triangles).</summary>
    public const int MaxTriangles = 8000;

    private static readonly Color Frame = new(58, 63, 70);
    private static readonly Color FrameDark = new(38, 42, 48);
    private static readonly Color Panel = new(30, 33, 38);
    private static readonly Color PanelTop = new(46, 50, 56);
    private static readonly Color Trim = new(84, 90, 98);

    public static CockpitVertex[] Build()
    {
        var mesh = new List<CockpitVertex>();

        // The windscreen bow: up from each sill, over the top. It is high enough for its middle to be out of
        // sight; the corners of the view have the shoulders of it.
        Vector3[] bow =
        [
            new(-0.92f, -0.46f, -0.98f), new(-0.88f, -0.10f, -1.02f), new(-0.79f, 0.24f, -1.04f),
            new(-0.58f, 0.50f, -1.03f), new(-0.28f, 0.62f, -1.02f), new(0.28f, 0.62f, -1.02f),
            new(0.58f, 0.50f, -1.03f), new(0.79f, 0.24f, -1.04f), new(0.88f, -0.10f, -1.02f), new(0.92f, -0.46f, -0.98f),
        ];
        Loop(mesh, bow, 0.050f, 0.070f, Frame, Trim);

        // The hoop over the pilot and the one behind, seen when the head turns.
        Loop(mesh, Hoop(-0.15f, 1.00f, 0.74f), 0.055f, 0.080f, Frame, Trim);
        Loop(mesh, Hoop(0.85f, 0.94f, 0.68f), 0.070f, 0.100f, FrameDark, Frame);

        foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
        {
            // Canopy rails, front to back.
            Beam(mesh, new(side * 0.58f, 0.50f, -1.03f), new(side * 0.64f, 0.62f, -0.15f), 0.045f, 0.055f, Frame, Trim);
            Beam(mesh, new(side * 0.64f, 0.62f, -0.15f), new(side * 0.60f, 0.57f, 0.85f), 0.045f, 0.055f, Frame, Trim);

            // Side frames: the sill the canopy sits on, a wall under it and three ribs.
            Beam(mesh, new(side * 0.92f, -0.44f, -1.00f), new(side * 1.00f, -0.40f, -0.15f), 0.100f, 0.060f, Frame, Trim);
            Beam(mesh, new(side * 1.00f, -0.40f, -0.15f), new(side * 0.94f, -0.40f, 0.85f), 0.100f, 0.060f, Frame, Trim);
            Quad(mesh, new(side * 0.95f, -0.47f, -1.00f), new(side * 1.02f, -0.43f, -0.15f),
                new(side * 0.90f, -1.10f, -0.15f), new(side * 0.84f, -1.10f, -1.00f), Panel, new Vector3(-side, 0f, 0f));
            Quad(mesh, new(side * 1.02f, -0.43f, -0.15f), new(side * 0.96f, -0.43f, 0.90f),
                new(side * 0.86f, -1.10f, 0.90f), new(side * 0.90f, -1.10f, -0.15f), Panel, new Vector3(-side, 0f, 0f));
            foreach (float z in (ReadOnlySpan<float>)[-0.70f, -0.42f, 0.35f])
                Beam(mesh, new(side * 0.965f, -0.46f, z), new(side * 0.86f, -1.05f, z), 0.030f, 0.050f, FrameDark, Frame);

            // The side shelves run from the console back beside the seat.
            Block(mesh, new(side * 0.79f, -0.63f, -0.42f), new(0.13f, 0.035f, 0.44f), PanelTop, Panel);
        }

        // The console: low, so that its top edge stays under the target pane's own place in the view.
        Prism(mesh, frontZ: -1.06f, backZ: -0.80f, halfFront: 0.86f, halfBack: 0.80f,
            frontTop: -0.462f, backTop: -0.520f, bottom: -1.10f, PanelTop, Panel);
        Beam(mesh, new(-0.86f, -0.455f, -1.06f), new(0.86f, -0.455f, -1.06f), 0.026f, 0.030f, Frame, Trim);
        foreach (float x in (ReadOnlySpan<float>)[-0.50f, 0.50f])
            Block(mesh, new(x, -0.492f, -0.94f), new(0.010f, 0.016f, 0.115f), Trim, Frame);

        // Floor and bulkhead, for a look behind. The pilot's own seat is not there: it would be in the way.
        Quad(mesh, new(-0.95f, -1.10f, -1.05f), new(0.95f, -1.10f, -1.05f), new(0.95f, -1.10f, 0.95f), new(-0.95f, -1.10f, 0.95f),
            Panel, Vector3.Up);
        Quad(mesh, new(-0.95f, -0.34f, 0.92f), new(0.95f, -0.34f, 0.92f), new(0.95f, -1.10f, 0.92f), new(-0.95f, -1.10f, 0.92f),
            Panel, Vector3.Forward);
        Beam(mesh, new(-0.95f, -0.33f, 0.90f), new(0.95f, -0.33f, 0.90f), 0.060f, 0.045f, Frame, Trim);
        return mesh.ToArray();
    }

    /// <summary>MA028 — the display's frame: four bars round the face, a back plate and a foot that stands on the
    /// console. The face itself (<paramref name="low"/> to <paramref name="high"/>) lies just before the plate.</summary>
    internal static void AddDisplayHousing(List<CockpitVertex> mesh, Vector3 low, Vector3 high, float rim, float depth)
    {
        var middle = (low + high) * 0.5f;
        var half = (high - low) * 0.5f;
        float back = low.Z - depth * 0.5f;
        Block(mesh, new(middle.X, middle.Y, back - 0.002f), new(half.X, half.Y, depth * 0.5f), Panel, Panel);
        foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
        {
            Block(mesh, new(middle.X + side * (half.X + rim * 0.5f), middle.Y, back), new(rim * 0.5f, half.Y + rim, depth * 0.5f), Trim, Frame);
            Block(mesh, new(middle.X, middle.Y + side * (half.Y + rim * 0.5f), back), new(half.X, rim * 0.5f, depth * 0.5f), Trim, Frame);
        }
        // Down to just inside the console's sloping top.
        const float foot = -0.500f;
        float top = low.Y - rim;
        Block(mesh, new(middle.X, (top + foot) * 0.5f, back), new(half.X * 0.35f, (top - foot) * 0.5f, depth * 0.4f), Frame, FrameDark);
    }

    private static Vector3[] Hoop(float z, float half, float top) =>
    [
        new(-half, -0.40f, z), new(-half * 0.98f, 0.05f, z), new(-half * 0.86f, 0.38f, z), new(-half * 0.64f, top * 0.84f, z),
        new(-half * 0.30f, top, z), new(half * 0.30f, top, z), new(half * 0.64f, top * 0.84f, z), new(half * 0.86f, 0.38f, z),
        new(half * 0.98f, 0.05f, z), new(half, -0.40f, z),
    ];

    private static void Loop(List<CockpitVertex> mesh, Vector3[] points, float width, float depth, Color face, Color edge)
    {
        for (int i = 1; i < points.Length; i++) Beam(mesh, points[i - 1], points[i], width, depth, face, edge);
    }

    /// <summary>A bar between two points, <paramref name="width"/> across and <paramref name="depth"/> thick, with
    /// its two inner edges cut so that they catch the light.</summary>
    private static void Beam(List<CockpitVertex> mesh, Vector3 from, Vector3 to, float width, float depth, Color face, Color edge)
    {
        var along = Vector3.Normalize(to - from);
        // The face that is seen looks at the pilot.
        var middle = (from + to) * 0.5f;
        var toEye = -middle - along * Vector3.Dot(-middle, along);
        toEye = toEye.LengthSquared() < 1e-6f ? Vector3.Up : Vector3.Normalize(toEye);
        var across = Vector3.Cross(along, toEye);
        // Bars of one loop share their joints: run a little past the end so that no gap shows.
        from -= along * width * 0.10f;
        to += along * width * 0.10f;
        float w = width * 0.5f, d = depth * 0.5f, c = MathF.Min(width, depth) * 0.22f;
        Span<Vector2> ring = [new(-w, -d), new(-w, d - c), new(-w + c, d), new(w - c, d), new(w, d - c), new(w, -d)];
        for (int i = 0; i < ring.Length; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Length];
            var offsetA = across * a.X + toEye * a.Y;
            var offsetB = across * b.X + toEye * b.Y;
            var normal = (offsetA + offsetB) * 0.5f;
            normal -= along * Vector3.Dot(normal, along);
            Quad(mesh, from + offsetA, to + offsetA, to + offsetB, from + offsetB, i is 1 or 3 ? edge : face, normal);
        }
        for (int i = 1; i < ring.Length - 1; i++)
        {
            Vector3 At(Vector3 end, Vector2 p) => end + across * p.X + toEye * p.Y;
            Triangle(mesh, At(from, ring[0]), At(from, ring[i]), At(from, ring[i + 1]), face, -along);
            Triangle(mesh, At(to, ring[0]), At(to, ring[i]), At(to, ring[i + 1]), face, along);
        }
    }

    private static void Block(List<CockpitVertex> mesh, Vector3 centre, Vector3 half, Color top, Color sides)
    {
        var x = Vector3.UnitX * half.X;
        var y = Vector3.UnitY * half.Y;
        var z = Vector3.UnitZ * half.Z;
        Quad(mesh, centre + y - x - z, centre + y + x - z, centre + y + x + z, centre + y - x + z, top, Vector3.Up);
        Quad(mesh, centre - y - x - z, centre - y + x - z, centre - y + x + z, centre - y - x + z, sides, Vector3.Down);
        Quad(mesh, centre - x - y - z, centre - x + y - z, centre - x + y + z, centre - x - y + z, sides, Vector3.Left);
        Quad(mesh, centre + x - y - z, centre + x + y - z, centre + x + y + z, centre + x - y + z, sides, Vector3.Right);
        Quad(mesh, centre - z - x - y, centre - z + x - y, centre - z + x + y, centre - z - x + y, sides, Vector3.Forward);
        Quad(mesh, centre + z - x - y, centre + z + x - y, centre + z + x + y, centre + z - x + y, sides, Vector3.Backward);
    }

    /// <summary>The console body: a box with a top that slopes down to the pilot.</summary>
    private static void Prism(List<CockpitVertex> mesh, float frontZ, float backZ, float halfFront, float halfBack,
        float frontTop, float backTop, float bottom, Color top, Color sides)
    {
        Vector3 fl = new(-halfFront, frontTop, frontZ), fr = new(halfFront, frontTop, frontZ);
        Vector3 bl = new(-halfBack, backTop, backZ), br = new(halfBack, backTop, backZ);
        Vector3 Down(Vector3 p) => new(p.X, bottom, p.Z);
        Quad(mesh, fl, fr, br, bl, top, new Vector3(0f, backZ - frontZ, frontTop - backTop));
        Quad(mesh, bl, br, Down(br), Down(bl), sides, Vector3.Backward);
        Quad(mesh, fl, fr, Down(fr), Down(fl), sides, Vector3.Forward);
        Quad(mesh, fl, bl, Down(bl), Down(fl), sides, Vector3.Left);
        Quad(mesh, fr, br, Down(br), Down(fr), sides, Vector3.Right);
    }

    private static void Quad(List<CockpitVertex> mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Vector3 outward)
    {
        Triangle(mesh, a, b, c, color, outward);
        Triangle(mesh, a, c, d, color, outward);
    }

    private static void Triangle(List<CockpitVertex> mesh, Vector3 a, Vector3 b, Vector3 c, Color color, Vector3 outward)
    {
        var normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() < 1e-14f) return;
        normal.Normalize();
        if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
        mesh.Add(new CockpitVertex { Position = a, Normal = normal, Color = color });
        mesh.Add(new CockpitVertex { Position = b, Normal = normal, Color = color });
        mesh.Add(new CockpitVertex { Position = c, Normal = normal, Color = color });
    }
}
