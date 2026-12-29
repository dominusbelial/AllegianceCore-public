using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>EG1 — the triangles of <see cref="EngineBulbView"/>. The colour of a corner follows how much the surface faces the eye, so
/// the half sphere reads as round without a light, and the far side of it is clear. That keeps the edge soft and needs no sorting. A
/// half sphere of a few pixels is left out: the caller draws <see cref="FarShare"/> of it as one soft spot.</summary>
internal sealed class EngineBulbMesh
{
    /// <summary>Pixels of radius below which a half sphere is only a spot, and from which it is only a half sphere.</summary>
    public const float FarBelow = 2.5f, NearFrom = 6f;

    /// <summary>Corners in one draw call (16-bit indices).</summary>
    private const int MaxVertices = 32000;

    private readonly record struct Shape(Vector3[] Points, short[] Indices);

    private static readonly Shape[] Shapes = [Build(10, 3), Build(18, 5), Build(32, 9)];

    private VertexPositionColorTexture[] _vertices = new VertexPositionColorTexture[2048];
    private short[] _indices = new short[8192];
    private int _vertexCount, _indexCount;

    /// <summary>How much of a half sphere this size is drawn as a spot.</summary>
    public static float FarShare(float pixels) => 1f - EffectLooks.Smooth(FarBelow, NearFrom, pixels);

    /// <summary>Unit half sphere, z from the base (0) to the tip (1), and one ring at z = -1, the wall that goes on into the engine.</summary>
    private static Shape Build(int around, int rings)
    {
        var points = new List<Vector3>(); var indices = new List<short>();
        for (int r = -1; r < rings; r++)
        {
            float h = MathF.Max(r, 0) * MathF.PI / 2f / rings;
            for (int a = 0; a < around; a++)
            {
                float t = a * MathF.Tau / around;
                points.Add(new(MathF.Cos(t) * MathF.Cos(h), MathF.Sin(t) * MathF.Cos(h), r < 0 ? -1f : MathF.Sin(h)));
            }
        }
        points.Add(new(0f, 0f, 1f));
        for (int r = 0; r < rings; r++)
            for (int a = 0; a < around; a++)
            {
                int b = (a + 1) % around, low = r * around, high = low + around;
                indices.AddRange([(short)(low + a), (short)(low + b), (short)(high + a), (short)(low + b), (short)(high + b), (short)(high + a)]);
            }
        for (int a = 0; a < around; a++) indices.AddRange([(short)(rings * around + a), (short)(rings * around + (a + 1) % around), (short)(points.Count - 1)]);
        return new([.. points], [.. indices]);
    }

    public void Draw(List<EngineBulbView> bulbs, Vector3 eye, float pixelsPerUnit, Action<VertexPositionColorTexture[], int, short[], int> submit)
    {
        _vertexCount = _indexCount = 0;
        foreach (var bulb in bulbs)
        {
            var at = new Vector3(bulb.Base.X, bulb.Base.Y, bulb.Base.Z) - eye;
            float pixels = Pixels(bulb, at, pixelsPerUnit), share = 1f - FarShare(pixels);
            if (share <= 0f) continue;
            var shape = Shapes[pixels < 14f ? 0 : pixels < 60f ? 1 : 2];
            if (_vertexCount + shape.Points.Length > MaxVertices) { submit(_vertices, _vertexCount, _indices, _indexCount / 3); _vertexCount = _indexCount = 0; }
            Add(bulb, at, shape, share * bulb.Opacity);
        }
        if (_indexCount > 0) submit(_vertices, _vertexCount, _indices, _indexCount / 3);
    }

    /// <summary>The light on the rims, for a blend that multiplies: white changes nothing.</summary>
    public void DrawRims(List<EngineBulbView> bulbs, Vector3 eye, float pixelsPerUnit, Action<VertexPositionColorTexture[], int, short[], int> submit)
    {
        _vertexCount = _indexCount = 0;
        foreach (var bulb in bulbs)
        {
            float share = 1f - FarShare(Pixels(bulb, new Vector3(bulb.Base.X, bulb.Base.Y, bulb.Base.Z) - eye, pixelsPerUnit));
            if (share <= 0f || bulb.Rim.Opacity <= 0f) continue;
            if (_vertexCount + RimPoints > MaxVertices) { submit(_vertices, _vertexCount, _indices, _indexCount / 3); _vertexCount = _indexCount = 0; }
            AddRim(bulb.Rim, eye, share);
        }
        if (_indexCount > 0) submit(_vertices, _vertexCount, _indices, _indexCount / 3);
    }

    /// <summary>The radius of the base in pixels, seen from straight behind.</summary>
    public static float Pixels(in EngineBulbView bulb, Vector3 at, float pixelsPerUnit)
        => MathF.Sqrt(bulb.AxisA.Length() * bulb.AxisB.Length()) * pixelsPerUnit / MathF.Max(at.Length(), 0.01f);

    private const int RimAround = 20, RimPoints = 3 * RimAround;

    /// <summary>The light on the hull around the opening: a flat ring that fades outwards, and away when it is seen from its edge.</summary>
    private void AddRim(in EngineRimLight rim, Vector3 eye, float share)
    {
        Reserve(RimPoints, 12 * RimAround);
        Vector3 at = new Vector3(rim.Middle.X, rim.Middle.Y, rim.Middle.Z) - eye, a = new(rim.AxisA.X, rim.AxisA.Y, rim.AxisA.Z), b = new(rim.AxisB.X, rim.AxisB.Y, rim.AxisB.Z);
        var normal = Vector3.Cross(a, b);
        float facing = MathF.Abs(Vector3.Dot(normal, at)) / MathF.Sqrt(MathF.Max(normal.LengthSquared() * at.LengthSquared(), 1e-12f));
        var full = new Color(Vector3.Lerp(Vector3.One, rim.Rgb, share * rim.Opacity * EffectLooks.Smooth(0.03f, 0.25f, facing)));
        var none = Color.White;
        for (int i = 0; i < RimAround; i++)
        {
            float t = i * MathF.Tau / RimAround;
            var way = a * MathF.Cos(t) + b * MathF.Sin(t);
            _vertices[_vertexCount + i] = new(at + way * 0.3f, full, new Vector2(0.5f));
            _vertices[_vertexCount + RimAround + i] = new(at + way * EngineRimLight.Full, full, new Vector2(0.5f));
            _vertices[_vertexCount + 2 * RimAround + i] = new(at + way * EngineRimLight.Reach, none, new Vector2(0.5f));
            for (int ring = 0; ring < 2; ring++)
            {
                int low = _vertexCount + ring * RimAround, next = (i + 1) % RimAround, high = low + RimAround;
                _indices[_indexCount++] = (short)(low + i); _indices[_indexCount++] = (short)(low + next); _indices[_indexCount++] = (short)(high + i);
                _indices[_indexCount++] = (short)(low + next); _indices[_indexCount++] = (short)(high + next); _indices[_indexCount++] = (short)(high + i);
            }
        }
        _vertexCount += RimPoints;
    }

    private void Reserve(int vertices, int indices)
    {
        if (_vertexCount + vertices > _vertices.Length) Array.Resize(ref _vertices, Math.Max(_vertices.Length * 2, _vertexCount + vertices));
        if (_indexCount + indices > _indices.Length) Array.Resize(ref _indices, Math.Max(_indices.Length * 2, _indexCount + indices));
    }

    private void Add(in EngineBulbView bulb, Vector3 at, in Shape shape, float opacity)
    {
        Reserve(shape.Points.Length, shape.Indices.Length);
        Vector3 a = new(bulb.AxisA.X, bulb.AxisA.Y, bulb.AxisA.Z), b = new(bulb.AxisB.X, bulb.AxisB.Y, bulb.AxisB.Z), o = new(bulb.Out.X, bulb.Out.Y, bulb.Out.Z);
        // The normals of a stretched and slanted half sphere.
        Vector3 na = Vector3.Cross(b, o), nb = Vector3.Cross(o, a), no = Vector3.Cross(a, b);
        if (Vector3.Dot(na, a) < 0f) (na, nb, no) = (-na, -nb, -no);
        var wall = o * (bulb.Skirt / MathF.Max(o.Length(), 1e-4f));
        float from = 0.70f - 0.45f * bulb.Core;
        for (int i = 0; i < shape.Points.Length; i++)
        {
            var p = shape.Points[i];
            bool inside = p.Z < 0f;
            var place = at + a * p.X + b * p.Y + (inside ? -wall : o * p.Z);
            var normal = na * p.X + nb * p.Y + (inside ? Vector3.Zero : no * p.Z);
            float facing = -Vector3.Dot(normal, place) / MathF.Sqrt(MathF.Max(normal.LengthSquared() * place.LengthSquared(), 1e-12f));
            // Hot where it faces the eye and at its tip, the side's colour towards the edge and the base.
            float heat = EffectLooks.Smooth(from, 1.0f, 0.92f * MathF.Max(facing, 0f) + 0.12f * MathF.Max(p.Z, 0f));
            var colour = Vector3.Lerp(bulb.Edge, bulb.Centre, heat) * (inside ? 0.55f : 1f);
            _vertices[_vertexCount + i] = new(place, new Color(colour.X, colour.Y, colour.Z, opacity * EffectLooks.Smooth(0f, 0.55f, facing)), new Vector2(0.5f));
        }
        for (int i = 0; i < shape.Indices.Length; i++) _indices[_indexCount + i] = (short)(_vertexCount + shape.Indices[i]);
        _vertexCount += shape.Points.Length; _indexCount += shape.Indices.Length;
    }
}
