using System;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA027 — draws the cabin over the finished scene and under the HUD.
/// <list type="number">
/// <item>The footprints go into a mask that keeps the largest value at each pixel. The mask of the frame
/// before is let down a little first, so a hole opens at once and closes softly.</item>
/// <item>The cabin goes into its own image with its own depth, seen by the scene's camera.</item>
/// <item>The cabin's image is multiplied by what the mask leaves. Where the mask is full the result is
/// exactly zero, colour and alpha.</item>
/// <item>That image is laid over the scene (premultiplied). Zero over a pixel leaves the pixel's own
/// value, so a protected pixel is the same byte with and without a cabin.</item>
/// </list>
/// Stock effects only. Nothing is allocated per frame after the first.
/// </summary>
public sealed class CockpitInteriorRenderer : IDisposable
{
    /// <summary>Seconds a hole takes to close after what made it has gone.</summary>
    public const float CloseSeconds = 0.25f;
    /// <summary>Seconds the cabin takes to come in after a frame without one.</summary>
    public const float AppearSeconds = 0.35f;

    private const int Cell = 128;
    private readonly GraphicsDevice _gd;
    private readonly BasicEffect _cabin;
    private readonly BasicEffect _flat;
    private readonly VertexBuffer _mesh;
    private readonly int _triangles;
    // MA028 — the display's frame and face, made when a display is first asked for.
    private VertexBuffer? _housing;
    private int _housingTriangles;
    private readonly VertexPositionTexture[] _face = new VertexPositionTexture[4];
    private static readonly Vector3 DarkFace = new(0.035f, 0.055f, 0.066f);
    private readonly Texture2D _profiles;
    private readonly VertexPositionTexture[] _vertices = new VertexPositionTexture[4 * MaxQuads];
    private readonly short[] _indices = new short[6 * MaxQuads];
    private readonly VertexPositionTexture[] _screen = new VertexPositionTexture[4];
    private readonly short[] _screenIndices = [0, 1, 2, 0, 2, 3];
    // DrawUserIndexedPrimitives takes 16-bit indices: 8,000 quads to a call.
    private const int MaxQuads = 8000;

    private static readonly BlendState KeepLargest = new()
    {
        ColorBlendFunction = BlendFunction.Max, AlphaBlendFunction = BlendFunction.Max,
        ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.One,
    };
    private static readonly BlendState LetDown = new()
    {
        ColorBlendFunction = BlendFunction.ReverseSubtract, AlphaBlendFunction = BlendFunction.ReverseSubtract,
        ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.One,
    };
    private static readonly BlendState TakeAway = new()
    {
        ColorSourceBlend = Blend.Zero, ColorDestinationBlend = Blend.InverseSourceAlpha,
        AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.InverseSourceAlpha,
    };

    private RenderTarget2D? _mask, _image;
    private readonly RenderTargetBinding[] _previous = new RenderTargetBinding[1];
    private bool _maskFresh;
    private float _presence;

    public CockpitInteriorRenderer(GraphicsDevice device)
    {
        _gd = device;
        var vertices = CockpitInteriorMesh.Build();
        _triangles = vertices.Length / 3;
        _mesh = new VertexBuffer(device, CockpitVertex.Declaration, vertices.Length, BufferUsage.WriteOnly);
        _mesh.SetData(vertices);
        _cabin = new BasicEffect(device) { VertexColorEnabled = true, TextureEnabled = false };
        _flat = new BasicEffect(device) { TextureEnabled = true, VertexColorEnabled = false, LightingEnabled = false };
        _profiles = new Texture2D(device, 2 * Cell, Cell, false, SurfaceFormat.Color);
        _profiles.SetData(ProfilePixels());
    }

    public int Triangles => _triangles;
    public float Presence => _presence;

    /// <summary>Forget the last mask and start faint: after a frame without a cabin.</summary>
    public void Reset()
    {
        _maskFresh = false;
        _presence = 0f;
    }

    /// <summary>Two discs, for <see cref="CockpitFootprints.SmallCore"/> and
    /// <see cref="CockpitFootprints.WideCore"/>. The full part is two texels wider than its share, so
    /// that filtering never reaches into the core.</summary>
    internal static Color[] ProfilePixels()
    {
        var pixels = new Color[2 * Cell * Cell];
        for (int k = 0; k < 2; k++)
        {
            float share = k == 0 ? CockpitFootprints.SmallCore : CockpitFootprints.WideCore;
            float outer = Cell * 0.5f - 1f;
            for (int y = 0; y < Cell; y++)
            for (int x = 0; x < Cell; x++)
            {
                float dx = x + 0.5f - Cell * 0.5f, dy = y + 0.5f - Cell * 0.5f;
                float r = MathF.Sqrt(dx * dx + dy * dy);
                float value = CockpitFootprints.Falloff(r / outer, (share * Cell * 0.5f + 2f) / outer);
                pixels[y * 2 * Cell + k * Cell + x] = new Color(value, value, value, value);
            }
        }
        return pixels;
    }

    /// <summary>Draw one frame's cabin into the bound target. <paramref name="ship"/> is the ship's rotation,
    /// without the head's; <paramref name="view"/> and <paramref name="projection"/> are the scene's.
    /// <paramref name="display"/> adds the MA028 display, with <paramref name="screen"/> on it or, without one, a plain
    /// dark panel. It is part of the cabin's image, so it gets the same holes.</summary>
    public void Draw(CockpitFootprints footprints, in Matrix ship, in Matrix view, in Matrix projection,
        SectorLighting? lighting, float seconds, bool display = false, Texture2D? screen = null)
    {
        var viewport = _gd.Viewport;
        EnsureTargets(viewport.Width, viewport.Height);
        seconds = Math.Clamp(seconds, 0f, 0.1f);
        _presence = MathF.Min(1f, _presence + seconds / AppearSeconds);

        bool toTarget = _gd.RenderTargetCount == 1;
        if (toTarget) _gd.GetRenderTargets(_previous);
        var blend = _gd.BlendState;
        var depth = _gd.DepthStencilState;
        var raster = _gd.RasterizerState;
        var sampler = _gd.SamplerStates[0];

        _gd.DepthStencilState = DepthStencilState.None;
        _gd.RasterizerState = RasterizerState.CullNone;
        _gd.SamplerStates[0] = SamplerState.LinearClamp;

        _gd.SetRenderTarget(_mask);
        if (!_maskFresh) { _gd.Clear(Color.Transparent); _maskFresh = true; }
        else
        {
            _gd.BlendState = LetDown;
            Fill(MathF.Max(seconds / CloseSeconds, 1f / 255f));
        }
        _gd.BlendState = KeepLargest;
        DrawFootprints(footprints, viewport.Width, viewport.Height);

        _gd.SetRenderTarget(_image);
        _gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.Default;
        Light(lighting);
        _cabin.World = ship;
        _cabin.View = view;
        _cabin.Projection = WithRange(projection, CockpitInteriorMesh.Near, CockpitInteriorMesh.Far);
        _cabin.CurrentTechnique.Passes[0].Apply();
        _gd.SetVertexBuffer(_mesh);
        _gd.DrawPrimitives(PrimitiveType.TriangleList, 0, _triangles);
        if (display) DrawDisplay(ship, view, screen);

        _gd.DepthStencilState = DepthStencilState.None;
        _gd.SamplerStates[0] = SamplerState.PointClamp;
        _gd.BlendState = TakeAway;
        DrawImage(_mask!, 1f);

        _gd.SetRenderTarget(toTarget ? (RenderTarget2D)_previous[0].RenderTarget : null);
        _gd.Viewport = viewport;
        _gd.BlendState = BlendState.AlphaBlend;
        DrawImage(_image!, _presence);

        _gd.SetVertexBuffer(null);
        _gd.BlendState = blend;
        _gd.DepthStencilState = depth;
        _gd.RasterizerState = raster;
        _gd.SamplerStates[0] = sampler;
    }

    /// <summary>MA028 — with the cabin's effect, depth and light still set. The face makes its own light.</summary>
    private void DrawDisplay(in Matrix ship, in Matrix view, Texture2D? screen)
    {
        if (_housing is null)
        {
            var vertices = CockpitDisplayPanel.BuildHousing();
            _housingTriangles = vertices.Length / 3;
            _housing = new VertexBuffer(_gd, CockpitVertex.Declaration, vertices.Length, BufferUsage.WriteOnly);
            _housing.SetData(vertices);
            const float across = (float)CockpitDisplayPanel.UsedWidth / CockpitDisplayPanel.TargetWidth;
            _face[0] = new(CockpitDisplayPanel.TopLeft, new Vector2(0f, 0f));
            _face[1] = new(CockpitDisplayPanel.TopRight, new Vector2(across, 0f));
            _face[2] = new(CockpitDisplayPanel.BottomRight, new Vector2(across, 1f));
            _face[3] = new(CockpitDisplayPanel.BottomLeft, new Vector2(0f, 1f));
        }
        _gd.SetVertexBuffer(_housing);
        _gd.DrawPrimitives(PrimitiveType.TriangleList, 0, _housingTriangles);

        _flat.World = ship;
        _flat.View = view;
        _flat.Projection = _cabin.Projection;
        _flat.Alpha = 1f;
        // Without an image: the middle of a disc is plain white, and the colour makes it the dark panel.
        _flat.Texture = screen ?? _profiles;
        if (screen is null)
        {
            _flat.DiffuseColor = DarkFace;
            for (int i = 0; i < 4; i++) _plain[i] = new(_face[i].Position, new Vector2(0.25f, 0.5f));
        }
        _flat.CurrentTechnique.Passes[0].Apply();
        _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, screen is null ? _plain : _face, 0, 4, _screenIndices, 0, 2);
        _flat.DiffuseColor = Vector3.One;
    }

    private readonly VertexPositionTexture[] _plain = new VertexPositionTexture[4];

    /// <summary>The same view and the same field, with another near and far plane.</summary>
    public static Matrix WithRange(Matrix projection, float near, float far)
    {
        projection.M33 = far / (near - far);
        projection.M43 = near * far / (near - far);
        return projection;
    }

    private void Light(SectorLighting? lighting)
    {
        _cabin.Alpha = 1f;
        _cabin.DiffuseColor = Vector3.One;
        if (lighting is { } sector) SectorLightingEffect.Apply(_cabin, sector);
        else _cabin.EnableDefaultLighting();
        // A cabin is never pitch black: some light comes off the instruments.
        _cabin.AmbientLightColor = Vector3.Max(_cabin.AmbientLightColor, new Vector3(0.30f, 0.32f, 0.36f));
        _cabin.SpecularColor = Vector3.Zero;
    }

    private void EnsureTargets(int width, int height)
    {
        if (_mask is { IsDisposed: false } && _mask.Width == width && _mask.Height == height
            && _image is { IsDisposed: false }) return;
        _mask?.Dispose();
        _image?.Dispose();
        // The mask lives from frame to frame.
        _mask = new RenderTarget2D(_gd, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        _image = new RenderTarget2D(_gd, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24, 4, RenderTargetUsage.DiscardContents);
        _maskFresh = false;
    }

    /// <summary>Cover the target with one value (the full middle of a disc).</summary>
    private void Fill(float value)
    {
        float u = 0.25f, v = 0.5f;
        SetScreen(new Vector2(u, v), new Vector2(u, v));
        _flat.Texture = _profiles;
        DrawScreen(value);
    }

    private void DrawImage(Texture2D image, float share)
    {
        // Render targets are read the way they were written on this backend.
        SetScreen(Vector2.Zero, Vector2.One);
        _flat.Texture = image;
        DrawScreen(share);
    }

    private void SetScreen(Vector2 uv0, Vector2 uv1)
    {
        _screen[0] = new(new Vector3(-1f, 1f, 0f), uv0);
        _screen[1] = new(new Vector3(1f, 1f, 0f), new Vector2(uv1.X, uv0.Y));
        _screen[2] = new(new Vector3(1f, -1f, 0f), uv1);
        _screen[3] = new(new Vector3(-1f, -1f, 0f), new Vector2(uv0.X, uv1.Y));
    }

    private void DrawScreen(float share)
    {
        _flat.World = _flat.View = _flat.Projection = Matrix.Identity;
        // BasicEffect multiplies the colour by its alpha itself, so this scales all four channels.
        _flat.Alpha = share;
        _flat.CurrentTechnique.Passes[0].Apply();
        _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _screen, 0, 4, _screenIndices, 0, 2);
    }

    private void DrawFootprints(CockpitFootprints footprints, int width, int height)
    {
        _flat.World = _flat.View = Matrix.Identity;
        _flat.Projection = Matrix.CreateOrthographicOffCenter(0f, width, height, 0f, 0f, 1f);
        _flat.Alpha = 1f;
        _flat.Texture = _profiles;
        _flat.CurrentTechnique.Passes[0].Apply();
        int quads = 0;
        foreach (ref readonly var f in footprints.Items)
        {
            if (quads + 9 > MaxQuads) Flush(ref quads);
            var u = f.AxisU;
            var v = new Vector2(-u.Y, u.X);
            float cell = CockpitFootprints.CoreShare(f.Core) == CockpitFootprints.SmallCore ? 0f : 0.5f;
            if (f.HalfU == 0f && f.HalfV == 0f)
            {
                Quad(ref quads, f.Centre, u, v, -f.Outer, f.Outer, -f.Outer, f.Outer, cell, 0f, 1f, 0f, 1f);
                continue;
            }
            // Nine pieces: the disc cut in four, pulled apart by the shape's half axes.
            for (int row = 0; row < 3; row++)
            {
                var (y0, y1, t0, t1) = Span(row, f.HalfV, f.Outer);
                if (y1 <= y0) continue;
                for (int column = 0; column < 3; column++)
                {
                    var (x0, x1, s0, s1) = Span(column, f.HalfU, f.Outer);
                    if (x1 > x0) Quad(ref quads, f.Centre, u, v, x0, x1, y0, y1, cell, s0, s1, t0, t1);
                }
            }
        }
        Flush(ref quads);
    }

    private static (float From, float To, float TexFrom, float TexTo) Span(int part, float half, float outer) => part switch
    {
        0 => (-half - outer, -half, 0f, 0.5f),
        1 => (-half, half, 0.5f, 0.5f),
        _ => (half, half + outer, 0.5f, 1f),
    };

    private void Quad(ref int quads, Vector2 centre, Vector2 u, Vector2 v, float x0, float x1, float y0, float y1,
        float cell, float s0, float s1, float t0, float t1)
    {
        int at = quads * 4;
        void Put(int i, float x, float y, float s, float t)
        {
            var p = centre + u * x + v * y;
            _vertices[at + i] = new(new Vector3(p.X, p.Y, 0f), new Vector2(cell + s * 0.5f, t));
        }
        Put(0, x0, y0, s0, t0);
        Put(1, x1, y0, s1, t0);
        Put(2, x1, y1, s1, t1);
        Put(3, x0, y1, s0, t1);
        int index = quads * 6;
        _indices[index] = (short)at;
        _indices[index + 1] = (short)(at + 1);
        _indices[index + 2] = (short)(at + 2);
        _indices[index + 3] = (short)at;
        _indices[index + 4] = (short)(at + 2);
        _indices[index + 5] = (short)(at + 3);
        quads++;
    }

    private void Flush(ref int quads)
    {
        if (quads > 0)
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _vertices, 0, quads * 4, _indices, 0, quads * 2);
        quads = 0;
    }

    public void Dispose()
    {
        _mask?.Dispose();
        _image?.Dispose();
        _mesh.Dispose();
        _housing?.Dispose();
        _profiles.Dispose();
        _cabin.Dispose();
        _flat.Dispose();
    }
}
