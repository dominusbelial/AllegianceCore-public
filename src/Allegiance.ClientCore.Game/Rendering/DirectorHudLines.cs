using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>DH1 — the lines of <see cref="DirectorHud"/>: thin shapes with soft edges over a soft shadow, all in one draw call. Sizes are
/// pixels of the screen.</summary>
public sealed class DirectorHudLines : IDisposable
{
    private const int MostVertices = 16384;

    private readonly GraphicsDevice _gd;
    private readonly BasicEffect _effect;
    private readonly VertexPositionColor[] _corners = new VertexPositionColor[MostVertices];
    private readonly short[] _order = new short[MostVertices * 6];
    private readonly List<Vector2> _path = [];
    private int _vertices, _indices;

    public DirectorHudLines(GraphicsDevice gd)
    {
        _gd = gd;
        _effect = new BasicEffect(gd) { VertexColorEnabled = true, TextureEnabled = false, LightingEnabled = false };
    }

    public int Vertices => _vertices;

    /// <summary>A line through the points with its shadow. <paramref name="unit"/> is one pixel of a 1080-line screen.</summary>
    public void Stroke(ReadOnlySpan<Vector2> points, float width, Color ink, float alpha, float unit, bool closed = false)
    {
        Strip(points, width + 1.5f * unit, 3f * unit, Color.Black, 0.40f * alpha, closed);
        Strip(points, width, 1f, ink, alpha, closed);
    }

    /// <summary>A part of a circle, from one angle to another (radians, clockwise on the screen from the right).</summary>
    public void Arc(Vector2 centre, float radius, float from, float to, float width, Color ink, float alpha, float unit, bool shadow = true)
    {
        int steps = Math.Clamp((int)(MathF.Abs(to - from) * MathF.Sqrt(radius) * 1.6f), 2, 96);
        _path.Clear();
        for (int i = 0; i <= steps; i++)
        {
            var (sin, cos) = MathF.SinCos(from + (to - from) * i / steps);
            _path.Add(centre + new Vector2(cos, sin) * radius);
        }
        var points = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_path);
        if (shadow) Stroke(points, width, ink, alpha, unit);
        else Strip(points, width, 1f, ink, alpha, false);
    }

    public void Ring(Vector2 centre, float radius, float width, Color ink, float alpha, float unit)
    {
        Circle(centre, radius);
        Stroke(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_path), width, ink, alpha, unit, closed: true);
    }

    /// <summary>A filled round light with a soft edge.</summary>
    public void Disc(Vector2 centre, float radius, float soft, Color ink, float alpha)
    {
        Circle(centre, 1f);
        int count = _path.Count;
        if (alpha <= 0f || !Room(1 + 2 * count, 9 * count)) return;
        int middle = Put(centre, ink * alpha), first = _vertices;
        foreach (var point in _path)
        {
            var out_ = point - centre;
            Put(centre + out_ * radius, ink * alpha);
            Put(centre + out_ * (radius + soft), Color.Transparent);
        }
        for (int i = 0; i < count; i++)
        {
            int a = first + 2 * i, b = first + 2 * ((i + 1) % count);
            Triangle(middle, a, b);
            Quad(a, a + 1, b, b + 1);
        }
    }

    /// <summary>One petal of the flower: a slim leaf that points away from the target.</summary>
    public void Petal(Vector2 centre, Vector2 out_, float near, float length, float halfWidth, float width, Color ink, float alpha, float unit)
    {
        const int half = 10;
        var side = new Vector2(-out_.Y, out_.X);
        _path.Clear();
        for (int i = 0; i < 2 * half; i++)
        {
            float t = i <= half ? (float)i / half : (float)(2 * half - i) / half, across = (i <= half ? 2f : -2f) * t * (1f - t) * halfWidth;
            _path.Add(centre + out_ * (near + length * t) + side * across);
        }
        var points = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_path);
        if (alpha > 0f && Room(points.Length, 3 * points.Length))
        {
            int first = _vertices;
            foreach (var point in points) Put(point, ink * (0.28f * alpha));
            for (int i = 1; i < points.Length - 1; i++) Triangle(first, first + i, first + i + 1);
        }
        Stroke(points, width, ink, alpha, unit, closed: true);
    }

    private void Circle(Vector2 centre, float radius)
    {
        _path.Clear();
        for (int i = 0; i < 40; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathHelper.TwoPi / 40);
            _path.Add(centre + new Vector2(cos, sin) * radius);
        }
    }

    private void Strip(ReadOnlySpan<Vector2> points, float width, float soft, Color ink, float alpha, bool closed)
    {
        int count = points.Length;
        if (count < 2 || alpha <= 0f || !Room(4 * count, 18 * count)) return;
        // A line thinner than a pixel becomes fainter, not thinner.
        float half = MathF.Max(width, 1f) * 0.5f, inner = MathF.Max(half - 0.5f * soft, 0f), outer = half + 0.5f * soft;
        var full = ink * (alpha * MathF.Min(1f, width));
        int first = _vertices;
        for (int i = 0; i < count; i++)
        {
            var here = points[i];
            var before = Way(closed || i > 0 ? points[(i + count - 1) % count] : here, here);
            var after = Way(here, closed || i < count - 1 ? points[(i + 1) % count] : here);
            if (before == default) before = after;
            if (after == default) after = before;
            var normal = new Vector2(-before.Y - after.Y, before.X + after.X);
            float length = normal.Length();
            normal = length < 1e-4f ? new(-before.Y, before.X) : normal / length;
            // The corner stays as wide as the line, but does not grow into a spike.
            float corner = MathF.Min(1f / MathF.Max(MathF.Abs(normal.X * -before.Y + normal.Y * before.X), 0.4f), 2f);
            Put(here - normal * (outer * corner), Color.Transparent);
            Put(here - normal * (inner * corner), full);
            Put(here + normal * (inner * corner), full);
            Put(here + normal * (outer * corner), Color.Transparent);
        }
        for (int i = 0; i < (closed ? count : count - 1); i++)
        {
            int a = first + 4 * i, b = first + 4 * ((i + 1) % count);
            for (int k = 0; k < 3; k++) Quad(a + k, a + k + 1, b + k, b + k + 1);
        }
    }

    private static Vector2 Way(Vector2 from, Vector2 to)
    {
        var way = to - from;
        float length = way.Length();
        return length < 1e-4f ? default : way / length;
    }

    private bool Room(int vertices, int indices) => _vertices + vertices <= MostVertices && _indices + indices <= _order.Length;

    private int Put(Vector2 at, Color ink)
    {
        _corners[_vertices] = new(new Vector3(at, 0f), ink);
        return _vertices++;
    }

    private void Triangle(int a, int b, int c)
    {
        _order[_indices++] = (short)a; _order[_indices++] = (short)b; _order[_indices++] = (short)c;
    }

    private void Quad(int a, int b, int c, int d) { Triangle(a, b, c); Triangle(c, b, d); }

    /// <summary>Draws everything since the last time.</summary>
    public void Flush()
    {
        if (_indices > 0)
        {
            var (blend, depth, raster) = (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState);
            _gd.BlendState = BlendState.AlphaBlend;
            _gd.DepthStencilState = DepthStencilState.None;
            _gd.RasterizerState = RasterizerState.CullNone;
            _effect.Projection = Matrix.CreateOrthographicOffCenter(0, _gd.Viewport.Width, _gd.Viewport.Height, 0, 0, 1);
            _effect.CurrentTechnique.Passes[0].Apply();
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _corners, 0, _vertices, _order, 0, _indices / 3);
            (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState) = (blend, depth, raster);
        }
        _vertices = _indices = 0;
    }

    public void Dispose() => _effect.Dispose();
}
