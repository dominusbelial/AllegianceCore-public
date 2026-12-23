using System;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MB1 — the pure geometry of native's mining lightning bolt
/// (<c>effect/efgeo.cpp:858-980</c> <c>BoltGeo</c>, created by
/// <c>WinTrek/trekigc.cpp:2269-2306</c> <c>ThingSiteImpl::ActivateBolt</c>). No
/// graphics device, no randomness of its own: every number native computes is
/// reproduced here so the renderer and the tests share one implementation.
/// </summary>
/// <remarks>
/// <para><b>Endpoints</b> (<c>trekigc.cpp:2274-2277</c>): with
/// <c>r = 0.5 &#183; GetRadius()</c> (a ship's radius is half its hull length,
/// <c>Igc/shipIGC.cpp:1419</c>), <c>f = orientation.GetBackward()</c>,
/// <c>p1 = position &#8722; f&#183;r</c> (the nose — native's own comment: "Hack
/// till we get an emit point") and <c>p2 = p1 &#8722; (100 + r)&#183;f</c>, i.e.
/// 100 units straight ahead of the nose.</para>
/// <para><b>Strip</b> (<c>efgeo.cpp:889-970</c> <c>BoltGeo::RenderCallback</c>):
/// two orthogonal vectors are derived from the bolt axis exactly as native does
/// (<c>GetOrthogonalVector</c>, <c>zlib/vector.cpp:6-35</c>, then
/// <c>vecRight = CrossProduct(vecForward, vecUp)</c>), the world-space
/// displacement amplitude starts at <c>size = 0.125 &#183; length</c>
/// (<c>trekigc.cpp:2291</c> passes <c>0.125f</c> to <c>CreateBoltGeo</c>) and the
/// strip is built by recursive midpoint displacement: for every subdivision
/// level, each interior vertex is placed at the midpoint of its two neighbours
/// plus <c>size &#183; (cos(angle)&#183;up + sin(angle)&#183;right)</c> with a
/// <b>new</b> <c>random(0, 2&#960;)</c> angle every frame, then <c>size</c> halves
/// (<c>:945-965</c>).</para>
/// <para><b>Level of detail</b> (<c>:906-924</c>): the on-screen image radius of
/// the amplitude at either endpoint (<c>Context::GetImageRadius</c>,
/// <c>engine/context.cpp:1858-1871</c>) picks the subdivision count —
/// <c>&gt;128 &#8594; 6</c>, <c>&gt;64 &#8594; 5</c>, <c>&gt;32 &#8594; 4</c>, else
/// <c>3</c> — so <c>vcount = (1 &lt;&lt; lcount) + 1</c> (9/17/33/65 vertices).
/// The same radius sets the flat vertex colour
/// <c>bright = min(1, lengthImage / 128)</c> (<c>:926-933</c>).</para>
/// <para><b>Ribbon</b> (<c>:972-978</c>): <c>SetTexture(lightningbmp)</c>,
/// <c>SetLineWidth(4)</c>, <c>SetBlendMode(BlendModeAdd)</c>,
/// <c>DrawLineStrip</c>. Native's line pass expands a strip into screen-space
/// quads of half-width <c>0.5 &#183; width</c> (<c>engine/device3d.cpp:1177-1180</c>
/// and <c>:2494-2506</c>: <c>vecLeft = CrossProduct((0,0,1), vecForward2D)</c>
/// normalized times the half width), sampling the texture with <c>u</c> running
/// along the strip (<c>i / (vcount &#8722; 1)</c>, <c>efgeo.cpp:895-903</c>) and
/// <c>v</c> across the two-pixel sides (<c>v = 0</c> on the <c>+vecLeft</c>
/// corner, <c>1</c> on the opposite one, <c>device3d.cpp:2506-2545</c>).</para>
/// </remarks>
public static class MiningBoltGeometry
{
    /// <summary>The bolt asset's <c>m_size</c> (<c>trekigc.cpp:2291</c>).</summary>
    public const float NativeSize = 0.125f;

    /// <summary>How far past the nose the bolt tip sits (<c>trekigc.cpp:2295</c>, <c>100 + r</c>).</summary>
    public const float AheadUnits = 100f;

    /// <summary>The native line width in pixels (<c>efgeo.cpp:974</c> <c>SetLineWidth(4)</c>).</summary>
    public const float LineWidthPixels = 4f;

    /// <summary>Half the line width — <c>Device3D::SetLineWidth</c> stores <c>0.5f * width</c> (<c>engine/device3d.cpp:1177-1180</c>).</summary>
    public const float HalfWidthPixels = 0.5f * LineWidthPixels;

    /// <summary>The image radius at which the vertex colour saturates (<c>efgeo.cpp:931</c>).</summary>
    public const float BrightRadiusPixels = 128f;

    /// <summary>
    /// <c>trekigc.cpp:2274-2277</c> — the bolt's nose and tip in world space.
    /// <paramref name="shipRadius"/> is native <c>m_pmodel-&gt;GetRadius()</c>: the
    /// port's ship render radius (<c>0.5 &#183; hull length</c>, the same value native
    /// stores at <c>Igc/shipIGC.cpp:1419</c>). Native then takes half of it —
    /// <c>r = 0.5f * GetRadius()</c> — so the nose sits a quarter of the hull length
    /// behind the model centre.
    /// </summary>
    public static void Endpoints(in SimVec position, in Orientation orientation, float shipRadius,
        out SimVec nose, out SimVec tip)
    {
        float r = 0.5f * shipRadius;                 // r = 0.5f * m_pmodel->GetRadius()
        SimVec f = orientation.GetBackward();        // Vector f = orientation.GetBackward()
        nose = position - f * r;                     // p1 = position - f * r      (the nose)
        tip = nose - (AheadUnits + r) * f;           // p2 = p1 - (100 + r) * f
    }

    /// <summary>
    /// Native <c>Vector::GetOrthogonalVector</c> (<c>zlib/vector.cpp:6-35</c>) — the
    /// deterministic perpendicular seed <c>BoltGeo</c> normalizes for its up axis.
    /// </summary>
    public static SimVec Orthogonal(in SimVec v)
    {
        float ax = MathF.Abs(v.X), ay = MathF.Abs(v.Y), az = MathF.Abs(v.Z);
        if (ax > ay)
        {
            if (ax > az) return new SimVec(-v.Z - v.Y * v.Z / v.X, v.Z, v.X);   // x is biggest
        }
        else if (ay > az)
        {
            return new SimVec(v.Y, -v.X - v.Z * v.X / v.Y, v.X);                // y is biggest
        }
        return new SimVec(v.Y, v.Z, -v.Y - v.X * v.Y / v.Z);                    // z is biggest
    }

    /// <summary>The bolt's two perpendicular jitter axes (<c>efgeo.cpp:889-897</c>).</summary>
    public static void Axes(in SimVec forward, out SimVec up, out SimVec right)
    {
        up = Orthogonal(forward).Normalize();
        right = SimVec.CrossProduct(forward, up).Normalize();
    }

    /// <summary>
    /// <c>efgeo.cpp:906-924</c> — the subdivision count from the projected image
    /// radius of the displacement amplitude at either endpoint.
    /// </summary>
    public static int DisplacementLevels(float imageRadius)
        => imageRadius > 128f ? 6
         : imageRadius > 64f ? 5
         : imageRadius > 32f ? 4
         : 3;

    /// <summary><c>efgeo.cpp:939</c> — <c>vcount = (1 &lt;&lt; lcount) + 1</c>.</summary>
    public static int VertexCount(int levels) => (1 << levels) + 1;

    /// <summary><c>efgeo.cpp:931</c> — <c>bright = min(1, lengthImage / 128)</c>.</summary>
    public static float Brightness(float imageRadius) => MathF.Min(1f, imageRadius / BrightRadiusPixels);

    /// <summary>
    /// <c>efgeo.cpp:939-965</c> — fill <paramref name="vertices"/> with the strip:
    /// the exact endpoints at first/last, then recursive midpoint displacement with
    /// a fresh random angle per interior vertex and a displacement amplitude that
    /// halves every level. <paramref name="angle"/> yields <c>random(0, 2&#960;)</c>;
    /// it is called once per displaced vertex, in native order, so a caller that
    /// feeds a live RNG gets native's per-frame wobble and a test that feeds a
    /// constant gets a deterministic shape.
    /// </summary>
    /// <param name="size">The starting amplitude: <c>m_size &#183; |tip &#8722; nose|</c>
    /// (<c>efgeo.cpp:893</c>).</param>
    public static void Displace(in SimVec nose, in SimVec tip, float size, int levels,
        Func<float> angle, Span<SimVec> vertices)
    {
        int vcount = VertexCount(levels);
        if (vertices.Length < vcount) throw new ArgumentException("vertex buffer too small", nameof(vertices));

        Axes(tip - nose, out var up, out var right);
        vertices[0] = nose;
        vertices[vcount - 1] = tip;

        float s = size;
        for (int level = levels; level > 0; level--)
        {
            int dbig = 1 << level;
            int dsmall = dbig / 2;
            for (int index = dsmall; index < vcount; index += dbig)
            {
                float a = angle();                                              // random(0, 2 * pi)
                SimVec middle = 0.5f * (vertices[index - dsmall] + vertices[index + dsmall]);
                SimVec offset = s * (MathF.Cos(a) * up + MathF.Sin(a) * right);
                vertices[index] = middle + offset;
            }
            s = s / 2;                                                          // size = size / 2
        }
    }

    /// <summary>
    /// <c>efgeo.cpp:895-903</c> — the texture coordinate of strip vertex
    /// <paramref name="index"/>: <c>u = index / (vcount &#8722; 1)</c>, <c>v = 0</c>
    /// (the ribbon pass supplies <c>v</c> across the width).
    /// </summary>
    public static float TextureU(int index, int vcount) => (float)index / (float)(vcount - 1);

    /// <summary>A projected strip vertex in backbuffer pixels (y down, native's D3D screen space).</summary>
    public readonly record struct ScreenPoint(float X, float Y);

    /// <summary>
    /// Project a camera-relative world position to backbuffer pixels through the
    /// frame's view/projection. Returns false when the point is at or behind the
    /// near plane (native clips such geometry away; the port drops the bolt rather
    /// than drawing a smeared projection).
    /// </summary>
    public static bool Project(in SimVec cameraRelative, in Matrix view, in Matrix projection,
        float viewportWidth, float viewportHeight, out ScreenPoint point)
    {
        var eye = Vector3.Transform(new Vector3(cameraRelative.X, cameraRelative.Y, cameraRelative.Z), view);
        float x = eye.X * projection.M11 + eye.Y * projection.M21 + eye.Z * projection.M31 + projection.M41;
        float y = eye.X * projection.M12 + eye.Y * projection.M22 + eye.Z * projection.M32 + projection.M42;
        float w = eye.X * projection.M14 + eye.Y * projection.M24 + eye.Z * projection.M34 + projection.M44;
        if (w <= 1e-4f) { point = default; return false; }
        float inv = 1f / w;
        point = new ScreenPoint(
            (x * inv * 0.5f + 0.5f) * viewportWidth,
            (0.5f - y * inv * 0.5f) * viewportHeight);
        return true;
    }

    /// <summary>
    /// <c>Context::GetImageRadius</c> (<c>engine/context.cpp:1858-1871</c>): the
    /// horizontal pixel span of <paramref name="radius"/> at
    /// <paramref name="cameraRelative"/>, measured by projecting the point and the
    /// point offset by the radius along the eye-space X axis (the camera's right
    /// vector). Falls back to the world radius when either projection is invalid,
    /// exactly like native's <c>return radius</c>.
    /// </summary>
    public static float ImageRadius(in SimVec cameraRelative, float radius, in SimVec cameraRight,
        in Matrix view, in Matrix projection, float viewportWidth, float viewportHeight)
    {
        if (!Project(cameraRelative, view, projection, viewportWidth, viewportHeight, out var a))
            return radius;
        if (!Project(cameraRelative + cameraRight * radius, view, projection, viewportWidth, viewportHeight, out var b))
            return radius;
        return b.X - a.X;
    }

    /// <summary>One corner of a ribbon quad: backbuffer pixels plus its texture coordinate.</summary>
    public readonly record struct QuadVertex(float X, float Y, float U, float V);

    /// <summary>
    /// Native's line-strip expansion (<c>engine/device3d.cpp:2494-2545</c>): every
    /// segment of the projected strip becomes a quad whose sides are
    /// <paramref name="halfWidth"/> pixels either side of the segment, skipping
    /// degenerate segments (<c>:2500-2504</c>). Writes 4 vertices and 6 indices per
    /// segment and returns the vertex count; <paramref name="indices"/> receives
    /// <c>(0,1,2),(1,3,2)</c> per quad — native's exact winding.
    /// </summary>
    public static int BuildQuads(ReadOnlySpan<ScreenPoint> points, float halfWidth,
        Span<QuadVertex> vertices, Span<ushort> indices)
    {
        int v = 0, i = 0;
        for (int k = 0; k + 1 < points.Length; k++)
        {
            var first = points[k];
            var last = points[k + 1];
            float dx = last.X - first.X;
            float dy = last.Y - first.Y;
            if (dx == 0f && dy == 0f) continue;                       // native skips it

            float inv = 1f / MathF.Sqrt(dx * dx + dy * dy);
            float nx = -dy * inv * halfWidth;                          // CrossProduct((0,0,1), forward)
            float ny = dx * inv * halfWidth;
            float u0 = TextureU(k, points.Length);
            float u1 = TextureU(k + 1, points.Length);

            vertices[v] = new QuadVertex(first.X + nx, first.Y + ny, u0, 0f);
            vertices[v + 1] = new QuadVertex(first.X - nx, first.Y - ny, u0, 1f);
            vertices[v + 2] = new QuadVertex(last.X + nx, last.Y + ny, u1, 0f);
            vertices[v + 3] = new QuadVertex(last.X - nx, last.Y - ny, u1, 1f);

            indices[i] = (ushort)v;
            indices[i + 1] = (ushort)(v + 1);
            indices[i + 2] = (ushort)(v + 2);
            indices[i + 3] = (ushort)(v + 1);
            indices[i + 4] = (ushort)(v + 3);
            indices[i + 5] = (ushort)(v + 2);

            v += 4;
            i += 6;
        }
        return v;
    }
}
