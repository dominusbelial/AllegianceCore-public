using System;
using System.Collections.Generic;
using System.Linq;
using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX3 — the triangles of a drawn model, sorted into a tree, to find where a line meets its surface. For looks only:
/// the simulation has its own hit shapes. Asking allocates nothing.</summary>
public sealed class RayMesh
{
    private const int Leaf = 4;
    private readonly struct Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
    {
        public readonly Vector3 A = a, B = b - a, C = c - a, Normal = normal;
        public Vector3 Middle => A + (B + C) / 3f;
    }
    private struct Node { public Vector3 Min, Max; public int First, Count, Right; }   // Count 0: children at index + 1 and Right

    private readonly Triangle[] _triangles;
    private readonly List<Node> _nodes = [];

    /// <param name="normals">One per point; they say which side of a triangle is outside.</param>
    public RayMesh(IReadOnlyList<Vector3> points, IReadOnlyList<Vector3> normals, IReadOnlyList<uint> order)
    {
        var all = new List<Triangle>(order.Count / 3);
        for (int i = 0; i + 2 < order.Count; i += 3)
        {
            int a = (int)order[i], b = (int)order[i + 1], c = (int)order[i + 2];
            var n = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            if (!(n.LengthSquared() > 1e-16f)) continue;
            n.Normalize();
            if (Vector3.Dot(n, normals[a] + normals[b] + normals[c]) < 0f) n = -n;
            all.Add(new(points[a], points[b], points[c], n));
        }
        _triangles = [.. all];
        if (_triangles.Length == 0) return;
        // Numbers are sorted, not triangles: many times faster, above all on a page (BR1).
        var middles = Array.ConvertAll(_triangles, t => t.Middle);
        var places = new int[_triangles.Length];
        for (int i = 0; i < places.Length; i++) places[i] = i;
        Build(0, places.Length, places, middles, new float[places.Length]);
        var given = (Triangle[])_triangles.Clone();
        for (int i = 0; i < places.Length; i++) _triangles[i] = given[places[i]];
    }

    public int Triangles => _triangles.Length;

    /// <summary>BR1 — sorted already, for a page: reading is only copying. In the byte order of the machines we build for.</summary>
    public void Write(BinaryWriter to)
    {
        to.Write(_triangles.Length); to.Write(_nodes.Count);
        to.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(_triangles.AsSpan()));
        to.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_nodes)));
    }

    public static RayMesh Read(Stream from) => new(from);

    private RayMesh(Stream from)
    {
        Span<int> counts = stackalloc int[2];
        from.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(counts));
        _triangles = new Triangle[counts[0]];
        from.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(_triangles.AsSpan()));
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(_nodes, counts[1]);
        from.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_nodes)));
    }

    public static RayMesh From(IReadOnlyList<MdlMesh> meshes)
    {
        static Vector3 At(float[] v, int i) => new(v[3 * i], v[3 * i + 1], v[3 * i + 2]);
        var points = new List<Vector3>(); var normals = new List<Vector3>(); var order = new List<uint>();
        foreach (var mesh in meshes)
        {
            uint first = (uint)points.Count;
            for (int i = 0; i < mesh.VertexCount; i++) { points.Add(At(mesh.Positions, i)); normals.Add(At(mesh.Normals, i)); }
            order.AddRange(mesh.Indices.Select(i => first + i));
        }
        return new(points, normals, order);
    }

    private int Build(int first, int count, int[] places, Vector3[] middles, float[] keys)
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        for (int i = first; i < first + count; i++)
        {
            ref readonly var t = ref _triangles[places[i]];
            min = Vector3.Min(min, Vector3.Min(t.A, Vector3.Min(t.A + t.B, t.A + t.C)));
            max = Vector3.Max(max, Vector3.Max(t.A, Vector3.Max(t.A + t.B, t.A + t.C)));
        }
        int at = _nodes.Count;
        var node = new Node { Min = min, Max = max, First = first, Count = count };
        _nodes.Add(node);
        if (count <= Leaf) return at;
        var size = max - min;
        int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        for (int i = first; i < first + count; i++) keys[i] = Axis(middles[places[i]], axis);
        Array.Sort(keys, places, first, count);
        int half = count / 2;
        Build(first, half, places, middles, keys);
        node.Right = Build(first + half, count - half, places, middles, keys);
        node.Count = 0;
        _nodes[at] = node;
        return at;
    }

    private static float Axis(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    /// <summary>The first place where the line from <paramref name="from"/> along <paramref name="along"/> enters the surface
    /// from outside, up to <paramref name="longest"/> lengths of <paramref name="along"/>.</summary>
    public bool Enter(Vector3 from, Vector3 along, float longest, out float distance, out Vector3 normal)
    {
        distance = longest; normal = default;
        bool found = false;
        if (_nodes.Count == 0) return false;
        Span<int> open = stackalloc int[64];
        int waiting = 0;
        open[waiting++] = 0;
        var inverse = new Vector3(1f / along.X, 1f / along.Y, 1f / along.Z);
        while (waiting > 0)
        {
            int at = open[--waiting];
            var node = _nodes[at];
            if (!Crosses(node, from, inverse, distance)) continue;
            if (node.Count == 0) { open[waiting++] = node.Right; open[waiting++] = at + 1; continue; }
            for (int i = node.First; i < node.First + node.Count; i++)
            {
                ref readonly var t = ref _triangles[i];
                if (Vector3.Dot(t.Normal, along) >= 0f) continue;   // seen from inside
                var p = Vector3.Cross(along, t.C);
                float det = Vector3.Dot(t.B, p);
                if (det == 0f) continue;
                var s = from - t.A;
                float u = Vector3.Dot(s, p) / det;
                if (u is < 0f or > 1f) continue;
                var q = Vector3.Cross(s, t.B);
                float v = Vector3.Dot(along, q) / det;
                if (v < 0f || u + v > 1f) continue;
                float d = Vector3.Dot(t.C, q) / det;
                if (d < 0f || d >= distance) continue;
                (distance, normal, found) = (d, t.Normal, true);
            }
        }
        return found;
    }

    /// <summary>The same for a mesh that is drawn turned, scaled and with its origin at <paramref name="place"/>. Distances are in
    /// world units.</summary>
    /// <param name="turn">A pure rotation, or one with a mirror.</param>
    public bool Enter(in Matrix turn, float scale, Vector3 place, Vector3 from, Vector3 along, float longest, out float distance, out Vector3 normal)
    {
        (distance, normal) = (longest, default);
        if (!(scale > 0f)) return false;
        var back = Matrix.Transpose(turn);
        if (!Enter(Vector3.TransformNormal(from - place, back) / scale, Vector3.TransformNormal(along, back) / scale, longest, out distance, out var facing)) return false;
        normal = Vector3.Normalize(Vector3.TransformNormal(facing, turn));
        return true;
    }

    private static bool Crosses(in Node node, Vector3 from, Vector3 inverse, float longest)
    {
        float enter = 0f, leave = longest;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = Axis(from, axis), k = Axis(inverse, axis);
            float a = (Axis(node.Min, axis) - o) * k, b = (Axis(node.Max, axis) - o) * k;
            // A line inside a face's plane gives 0 * infinity; that axis then says nothing.
            if (float.IsNaN(a) || float.IsNaN(b)) continue;
            enter = MathF.Max(enter, MathF.Min(a, b));
            leave = MathF.Min(leave, MathF.Max(a, b));
        }
        return enter <= leave;
    }
}
