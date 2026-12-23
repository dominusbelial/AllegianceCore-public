using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA027 — where the cockpit interior may not be drawn this frame: one footprint in pixels
/// for each thing in the scene and on the HUD. A footprint has a CORE, where the interior is
/// exactly zero, and a soft ring around it, where the interior fades in again.
/// <para>Spheres, flat squares and camera-facing sprites are projected with the frame's own view and
/// projection. A footprint is never smaller than the thing it stands for. If a footprint cannot
/// be computed, or there are too many, <see cref="Valid"/> is false and the frame gets no
/// interior.</para>
/// <para>All storage is made once. Filling it makes no garbage.</para>
/// </summary>
public sealed class CockpitFootprints
{
    /// <summary>Most footprints in one frame. More than this gives no interior.</summary>
    public const int Capacity = 3072;

    /// <summary>Solid margin around a scene object: a fixed part (at 1080 rows) and a share of its radius.</summary>
    public const float PaddingPixels = 8f, PaddingShare = 0.12f, MaxPadding = 48f;

    /// <summary>The narrowest core, at 1080 rows. Its ring is as wide.</summary>
    public const float SmallestCore = 11f;

    /// <summary>A core this small in pixels is not drawn by anything, so it gets no footprint: a hole
    /// there would show the player something the scene does not.</summary>
    public const float InvisiblePixels = 0.05f;

    /// <summary>Beyond this angle from the view axis the flat image plane is no longer usable.</summary>
    private const float EdgeAngle = 1.36f;   // 78 degrees

    /// <summary>Half axes <see cref="HalfU"/> along <see cref="AxisU"/> and <see cref="HalfV"/> across it.
    /// The core is everything within <see cref="Core"/> pixels of that box; the ring ends at
    /// <see cref="Outer"/>. A circle has both half axes 0.</summary>
    public readonly record struct Footprint(Vector2 Centre, Vector2 AxisU, float HalfU, float HalfV, float Core, float Outer);

    private readonly record struct Solid(Vector2 Centre, float Radius, float Distance);

    private readonly Footprint[] _items = new Footprint[Capacity];
    private readonly Solid[] _solids = new Solid[256];
    private int _solidCount;
    private Matrix _view;
    private float _width, _height, _focal, _scale, _far, _diagonal, _near;

    public int Count { get; private set; }
    /// <summary>False when the frame's protection could not be computed.</summary>
    public bool Valid { get; private set; }
    /// <summary>The eye is inside something that is drawn: the whole view belongs to it.</summary>
    public bool CoversAll { get; private set; }
    public ReadOnlySpan<Footprint> Items => _items.AsSpan(0, Count);

    /// <summary>Start a frame. <paramref name="view"/> is camera-relative (the eye is the origin), as
    /// everywhere in the scene pass.</summary>
    public void Begin(int width, int height, in Matrix view, in Matrix projection)
    {
        Count = 0;
        _solidCount = 0;
        CoversAll = false;
        _view = view;
        _width = width;
        _height = height;
        _focal = height * 0.5f * projection.M22;
        _scale = MathF.Max(0.75f, height / 1080f);
        _diagonal = MathF.Sqrt((float)width * width + (float)height * height);
        // Row-vector right-handed projection: M33 = f/(n-f), M43 = n f/(n-f).
        _near = projection.M43 / projection.M33;
        float beyond = 1f + projection.M33;
        _far = MathF.Abs(beyond) < 1e-7f ? float.PositiveInfinity : projection.M43 / beyond;
        // The two axes must have the same pixel scale, or a circle is not a circle.
        float across = width * 0.5f * projection.M11;
        Valid = width > 0 && height > 0 && float.IsFinite(_focal) && _focal > 1f && _near > 0f
            && projection.M44 == 0f && MathF.Abs(across - _focal) < 0.02f * _focal
            && float.IsFinite(view.Determinant());
    }

    public void Invalidate() => Valid = false;

    private static bool Finite(in Vector3 v) => float.IsFinite(v.X + v.Y + v.Z);

    /// <summary>A drawn object inside a sphere. <paramref name="solid"/> objects (rocks) hide
    /// what is behind them, so something wholly behind one gets no footprint of its own.</summary>
    public void AddSphere(in Vector3 eyeRelative, float radius, bool solid = false)
    {
        if (!Valid || CoversAll || radius <= 0f) return;
        if (!Finite(eyeRelative) || !float.IsFinite(radius)) { Valid = false; return; }
        var v = Vector3.TransformNormal(eyeRelative, _view);
        float distance = v.Length();
        if (-v.Z - radius > _far) return;             // wholly past the far plane: not drawn
        if (distance <= radius * 1.001f) { CoversAll = true; return; }
        float alpha = MathF.Asin(radius / distance);
        float lateral = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        float theta = MathF.Atan2(lateral, -v.Z);
        float inner = theta - alpha, outer = theta + alpha;
        if (inner >= EdgeAngle) return;               // beside or behind the view
        var direction = lateral > 1e-6f ? new Vector2(v.X / lateral, -v.Y / lateral) : Vector2.UnitX;
        var middle = new Vector2(_width * 0.5f, _height * 0.5f);
        if (outer >= EdgeAngle)
        {
            // It runs off the image plane: everything past its inner edge, along that direction.
            if (inner <= -EdgeAngle) { CoversAll = true; return; }
            float start = MathF.Max(_focal * MathF.Tan(inner), -_diagonal);
            float reach = 2f * _diagonal;
            if (start > _diagonal) return;
            Add(new Footprint(middle + direction * ((start + reach) * 0.5f), direction,
                (reach - start) * 0.5f, reach, 0f, 0f), MathF.Max(PaddingPixels * _scale, 1f), 0f);
            return;
        }
        // The image of a sphere is an ellipse, longest along the direction from the middle.
        // The circle on its long axis contains it.
        float t0 = MathF.Tan(inner), t1 = MathF.Tan(outer);
        float r = _focal * (t1 - t0) * 0.5f;
        if (r < InvisiblePixels) return;
        var centre = middle + direction * (_focal * (t1 + t0) * 0.5f);
        for (int i = 0; i < _solidCount; i++)
        {
            ref readonly var s = ref _solids[i];
            if (s.Distance < distance && Vector2.Distance(s.Centre, centre) + r <= s.Radius) return;
        }
        if (solid && _solidCount < _solids.Length) _solids[_solidCount++] = new Solid(centre, r, distance);
        AddCircle(centre, r + Padding(r));
    }

    private float Padding(float r) => MathF.Min(PaddingPixels * _scale + r * PaddingShare, MaxPadding * _scale);

    /// <summary>A camera-facing sprite: a square of half size <paramref name="half"/> in the plane of the
    /// image, at any roll.</summary>
    public void AddSprite(in Vector3 eyeRelative, float half)
    {
        if (!Valid || CoversAll || half <= 0f) return;
        if (!Finite(eyeRelative) || !float.IsFinite(half)) { Valid = false; return; }
        var v = Vector3.TransformNormal(eyeRelative, _view);
        float depth = -v.Z;
        if (depth <= _near || depth > _far) return;   // clipped as a whole
        float scale = _focal / depth;
        float r = half * 1.4143f * scale;
        if (r < InvisiblePixels) return;
        var centre = new Vector2(_width * 0.5f + v.X * scale, _height * 0.5f - v.Y * scale);
        if (!float.IsFinite(centre.X + centre.Y + r)) { Valid = false; return; }
        AddCircle(centre, r + Padding(r), mergeWithLast: true);
    }

    /// <summary>BB2 — a flat square lying anywhere in space: <paramref name="axisA"/> and <paramref name="axisB"/> are
    /// its half sides. What is in front of the eye is projected and covered by one box along its longest side, so an
    /// edge-on square costs the interior only a line.</summary>
    public void AddQuad(in Vector3 eyeRelative, in Vector3 axisA, in Vector3 axisB)
    {
        if (!Valid || CoversAll) return;
        if (!Finite(eyeRelative) || !Finite(axisA) || !Finite(axisB)) { Valid = false; return; }
        var c = Vector3.TransformNormal(eyeRelative, _view);
        var a = Vector3.TransformNormal(axisA, _view);
        var b = Vector3.TransformNormal(axisB, _view);
        // Clip to the near plane and to a view three times as wide, so that no corner lands at infinity.
        Span<Vector3> shape = stackalloc Vector3[12], clipped = stackalloc Vector3[12];
        shape[0] = c - a - b; shape[1] = c + a - b; shape[2] = c + a + b; shape[3] = c - a + b;
        int count = 4;
        float wide = 1.5f * _width / _focal, high = 1.5f * _height / _focal;
        ReadOnlySpan<Vector4> planes = [new(0, 0, -1, -_near), new(1, 0, -wide, 0), new(-1, 0, -wide, 0),
            new(0, 1, -high, 0), new(0, -1, -high, 0)];
        foreach (var plane in planes)
        {
            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                var from = shape[i]; var to = shape[(i + 1) % count];
                float df = Vector4.Dot(new Vector4(from, 1f), plane), dt = Vector4.Dot(new Vector4(to, 1f), plane);
                if (df >= 0f) clipped[kept++] = from;
                if (df >= 0f != dt >= 0f) clipped[kept++] = Vector3.Lerp(from, to, df / (df - dt));
            }
            clipped[..kept].CopyTo(shape);
            count = kept;
            if (count == 0) return;                   // wholly behind or beside the view
        }
        Span<Vector2> points = stackalloc Vector2[12];
        for (int i = 0; i < count; i++)
        {
            float scale = _focal / MathF.Max(-shape[i].Z, _near);
            points[i] = new Vector2(_width * 0.5f + shape[i].X * scale, _height * 0.5f - shape[i].Y * scale);
        }
        var along = Vector2.Zero;
        for (int i = 0; i < count; i++)
            for (int j = i + 1; j < count; j++)
                if ((points[j] - points[i]).LengthSquared() > along.LengthSquared()) along = points[j] - points[i];
        float length = along.Length();
        if (!float.IsFinite(length)) { Valid = false; return; }
        if (length * 0.5f < InvisiblePixels) return;
        var u = along / length;
        var v = new Vector2(-u.Y, u.X);
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            float pu = Vector2.Dot(points[i], u), pv = Vector2.Dot(points[i], v);
            u0 = MathF.Min(u0, pu); u1 = MathF.Max(u1, pu); v0 = MathF.Min(v0, pv); v1 = MathF.Max(v1, pv);
        }
        Add(new Footprint(u * ((u0 + u1) * 0.5f) + v * ((v0 + v1) * 0.5f), u, (u1 - u0) * 0.5f, (v1 - v0) * 0.5f, 0f, 0f),
            Padding(length * 0.5f), 0f);
    }

    /// <summary>A beam, streak or ribbon piece between two points, <paramref name="half"/> wide each side.</summary>
    public void AddBeam(in Vector3 from, in Vector3 to, float half)
    {
        if (!Valid || CoversAll) return;
        if (!Finite(from) || !Finite(to) || !float.IsFinite(half)) { Valid = false; return; }
        var a = Vector3.TransformNormal(from, _view);
        var b = Vector3.TransformNormal(to, _view);
        float da = -a.Z, db = -b.Z;
        if (da <= _near && db <= _near) return;
        if (da < _near) { a = Vector3.Lerp(a, b, (_near - da) / (db - da)); da = _near; }
        if (db < _near) { b = Vector3.Lerp(b, a, (_near - db) / (da - db)); db = _near; }
        var middle = new Vector2(_width * 0.5f, _height * 0.5f);
        var pa = middle + new Vector2(a.X, -a.Y) * (_focal / da);
        var pb = middle + new Vector2(b.X, -b.Y) * (_focal / db);
        // Twice the half width, for a round whose width points at the eye at a wide angle.
        float r = MathF.Max(half, 0f) * 1.4143f * _focal / MathF.Min(da, db);
        AddSegment(pa, pb, r + Padding(r));
    }

    /// <summary>A line on the screen, in pixels.</summary>
    public void AddSegment(Vector2 a, Vector2 b, float halfWidth)
    {
        if (!Valid || CoversAll) return;
        if (!float.IsFinite(a.X + a.Y + b.X + b.Y + halfWidth)) { Valid = false; return; }
        var d = b - a;
        float length = d.Length();
        if (length < 1e-3f) { AddCircle((a + b) * 0.5f, halfWidth); return; }
        Add(new Footprint((a + b) * 0.5f, d / length, length * 0.5f, 0f, 0f, 0f), halfWidth, halfWidth * 0.2f);
    }

    /// <summary>A disc on the screen, in pixels: a bracket, a marker or a projected object.</summary>
    public void AddCircle(Vector2 centre, float radius, bool mergeWithLast = false)
    {
        if (!Valid || CoversAll) return;
        if (!float.IsFinite(centre.X + centre.Y + radius)) { Valid = false; return; }
        // Trails put many sprites on one spot. One inside the last circle adds nothing.
        if (mergeWithLast && Count > 0 && _items[Count - 1] is { HalfU: 0f, HalfV: 0f } last
            && Vector2.Distance(last.Centre, centre) + radius <= last.Core) return;
        Add(new Footprint(centre, Vector2.UnitX, 0f, 0f, 0f, 0f), radius, radius * 0.2f);
    }

    /// <summary>A block of the HUD, in pixels.</summary>
    public void AddBox(Rectangle box, float margin = 8f)
    {
        if (box.Width <= 0 || box.Height <= 0) return;
        AddBox(new Vector2(box.X, box.Y), new Vector2(box.Right, box.Bottom), margin);
    }

    public void AddBox(Vector2 topLeft, Vector2 bottomRight, float margin = 8f)
    {
        if (!Valid || CoversAll) return;
        if (!float.IsFinite(topLeft.X + topLeft.Y + bottomRight.X + bottomRight.Y)) { Valid = false; return; }
        if (bottomRight.X <= topLeft.X || bottomRight.Y <= topLeft.Y) return;
        Add(new Footprint((topLeft + bottomRight) * 0.5f, Vector2.UnitX,
            (bottomRight.X - topLeft.X) * 0.5f, (bottomRight.Y - topLeft.Y) * 0.5f, 0f, 0f), margin, 0f);
    }

    /// <summary>The ring is twice the core for small shapes; wider ones get a ring of a quarter of the core.
    /// These are the two profiles in the renderer's texture (<see cref="CoreShare"/>).</summary>
    private void Add(Footprint shape, float core, float extraRing)
    {
        core = MathF.Max(core, SmallestCore * _scale);   // and so never a hard edge
        float outer = core / CoreShare(core);
        float reach = outer + shape.HalfU + shape.HalfV;
        if (shape.Centre.X + reach < 0f || shape.Centre.Y + reach < 0f
            || shape.Centre.X - reach > _width || shape.Centre.Y - reach > _height) return;   // off the screen
        if (Count >= Capacity) { Valid = false; return; }
        _items[Count++] = shape with { Core = core, Outer = outer };
    }

    public const float SmallCore = 0.5f, WideCore = 0.8f, WideFrom = 40f;
    /// <summary>How much of a footprint's outer radius is core.</summary>
    public static float CoreShare(float core) => core < WideFrom ? SmallCore : WideCore;

    /// <summary>How much of the interior is taken away at a pixel, 0 to 1. The same shape the renderer
    /// draws; used by the tests.</summary>
    public float CoverageAt(float x, float y) => CoversAll ? 1f : CoverageAt(x, y, 0, Count);

    /// <summary>The same for the footprints from <paramref name="from"/> up to <paramref name="to"/> alone.</summary>
    public float CoverageAt(float x, float y, int from, int to)
    {
        float best = 0f;
        for (int i = from; i < to; i++)
        {
            ref readonly var f = ref _items[i];
            var d = new Vector2(x, y) - f.Centre;
            float u = MathF.Max(MathF.Abs(Vector2.Dot(d, f.AxisU)) - f.HalfU, 0f);
            float v = MathF.Max(MathF.Abs(d.Y * f.AxisU.X - d.X * f.AxisU.Y) - f.HalfV, 0f);
            float r = MathF.Sqrt(u * u + v * v);
            best = MathF.Max(best, Falloff(r / f.Outer, f.Core / f.Outer));
            if (best >= 1f) return 1f;
        }
        return best;
    }

    /// <summary>1 up to <paramref name="core"/>, then a smooth step to 0 at 1.</summary>
    public static float Falloff(float r, float core)
    {
        float t = Math.Clamp((1f - r) / (1f - core), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
