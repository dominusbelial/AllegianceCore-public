using Allegiance.Core;
using System;
using System.Collections.Generic;
using System.IO;
using Allegiance.ClientCore.MonoGame.Assets;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using XnaVec = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P544 — draws a projectile round the native way: a real textured, spinning,
/// camera-facing sprite (billboard), or a directional decal stretched along the
/// travel direction — from the type's real <c>DataProjectileTypeIGC</c> visual
/// (<see cref="Allegiance.Core.Visual.ProjectileVisual.Resolve"/>). The artwork
/// is decoded from the original RGB565 <c>.mdl</c> texture strips at runtime from
/// <c>ALLEGIANCE_ARTWORK_PATH</c>, cached per stem — exactly the
/// <see cref="ExplosionAssets"/>/<see cref="GaugeTextureSource"/> runtime-asset
/// convention (real files read straight from the artwork tree, never compiled
/// into Content).
/// </summary>
/// <remarks>
/// <para><b>The native decal.</b> <c>CprojectileIGC::Initialize</c>
/// (<c>projectileIGC.cpp:59-66</c>) builds the visible bolt from
/// <c>&lt;textureName&gt;bmp</c> (an animated image, our 128×128 sprites decode to
/// a single frame) as an additive decal with the thing-site radius =
/// <c>radius</c> and a spin <c>rotation</c> rad/s (<c>:76-80</c>). Non-directional
/// decals are camera-facing billboards; directional ones (<c>bDirectional</c>)
/// stretch along the travel direction with <c>width</c>. Additive blending
/// (SrcAlpha, One) makes each sprite's black surround vanish and the glowing
/// pixels add — the reason native renders these as additive decals.</para>
/// <para><b>Sprite scale.</b> Native's own (CS1, <see cref="NativeDecalSize"/>): half
/// the side of a billboard is <c>radius / sqrt2</c>, so a Gat Gun round (r 1) is a
/// picture 1.4 units wide and an A-B Omega round (r 50) one of 71 units. Until CS1 the
/// port drew the picture 4 × radius wide, 2.83 times too large.</para>
/// <para><b>State hygiene.</b> Additive blend + Cull-None rasterizer are set for
/// each draw and restored to the opaque/default states afterwards (the
/// <see cref="ExplosionRenderer"/> P339/P525/P529 restore precedent).</para>
/// </remarks>
public sealed class ProjectileSpriteRenderer : IDisposable
{
    /// <summary>World-space half-width of a billboard as a multiple of its type's
    /// <c>radius</c>: native's (<see cref="NativeDecalSize"/>).</summary>
    public const float HalfExtentScale = NativeDecalSize.RoundHalfPerRadius;

    private readonly GraphicsDevice _gd;
    private readonly Assets.IAssetSource _assets;
    private readonly BasicEffect _effect;
    private readonly BlendState _additive;
    private readonly RasterizerState _cullNone;
    private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _missingLogged = new(StringComparer.OrdinalIgnoreCase);

    public ProjectileSpriteRenderer(GraphicsDevice gd, Assets.IAssetSource assets)
    {
        _gd = gd;
        _assets = assets;
        _effect = new BasicEffect(gd)
        {
            TextureEnabled = true,
            VertexColorEnabled = true,
        };
        // Additive (SrcAlpha, One): the sprite's black surround contributes 0 and
        // only the glowing pixels add — native's additive-decal look.
        _additive = new BlendState
        {
            ColorSourceBlend = Blend.SourceAlpha,
            AlphaSourceBlend = Blend.SourceAlpha,
            ColorDestinationBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            ColorBlendFunction = BlendFunction.Add,
            AlphaBlendFunction = BlendFunction.Add,
        };
        _cullNone = new RasterizerState { CullMode = CullMode.None };
    }

    /// <summary>
    /// The decoded real sprite for a texture stem (e.g. <c>"f99"</c> →
    /// <c>f99bmp.mdl</c>), cached per stem. <c>null</c> when the file is missing or
    /// undecodable — logged once, so a caller can degrade to the box fallback
    /// (never an invisible round).
    /// </summary>
    public Texture2D? TextureFor(string stem)
    {
        if (string.IsNullOrEmpty(stem)) return null;
        if (_textures.TryGetValue(stem, out var t)) return t;
        string rel = stem + "bmp.mdl";
        try
        {
            if (!_assets.Exists(rel))
            {
                LogMissing(stem, "not present");
                return null;
            }
            var tex = MdlTextureDecoder.Decode(AssetSources.ReadAllBytes(_assets, rel), flipVertical: true);
            var tx = Upload(tex);
            _textures[stem] = tx;
            return tx;
        }
        catch (Exception ex)
        {
            LogMissing(stem, ex.Message);
            return null;
        }
    }

    private void LogMissing(string stem, string why)
    {
        if (_missingLogged.Add(stem))
            Console.WriteLine($"[monogame] projectile texture '{stem}bmp.mdl' unavailable ({why}) — box fallback");
    }

    private Texture2D Upload(MdlTexture tex)
    {
        // Opaque RGBA upload (RGB565 has no alpha); additive rendering makes the
        // black surround vanish (same as ExplosionAssets).
        var surface = new Texture2D(_gd, tex.Width, tex.Height);
        var colors = new Color[tex.Width * tex.Height];
        int n = 0;
        for (int y = 0; y < tex.Height; y++)
            for (int x = 0; x < tex.Width; x++)
            {
                int si = (y * tex.Width + x) * 4;
                colors[n++] = new Color((int)tex.Rgba[si], (int)tex.Rgba[si + 1], (int)tex.Rgba[si + 2], 255);
            }
        surface.SetData(colors);
        return surface;
    }

    /// <summary>
    /// Draw a camera-facing billboard sprite. <paramref name="centre"/> is the
    /// round's position already translated by the camera eye (world minus eye),
    /// <paramref name="half"/> its world half-width, <paramref name="spin"/> the
    /// accumulated screen-plane spin (radians), tinted <paramref name="tint"/>
    /// (white → texture carries the colour).
    /// </summary>
    public void DrawBillboard(XnaVec centre, Texture2D tex, float half, float spin, XnaVec tint, Matrix view, Matrix projection)
    {
        BillboardBasis(view, out var camRight, out var camUp);

        // Spin in the screen plane (native rotation about the view/forward axis).
        float c = MathF.Cos(spin), s = MathF.Sin(spin);
        void Corner(float dx, float dy, out XnaVec corner)
        {
            float rx = dx * c - dy * s;
            float ry = dx * s + dy * c;
            corner = centre + camRight * rx + camUp * ry;
        }
        Corner(-half, -half, out var tl);
        Corner(half, -half, out var tr);
        Corner(half, half, out var br);
        Corner(-half, half, out var bl);

        BeginAdditive(view, projection);
        DrawQuads(tex, [new Quad(tl, tr, br, bl, tint)]);
        EndAdditive();
    }

    /// <summary>
    /// The camera's right and up in the world, for a camera-facing quad. Every
    /// flight view is <c>Matrix.CreateLookAt</c>, whose basis is stored in the
    /// COLUMNS (see <see cref="TargetModelPreview.CameraBasis"/>); the rows are a
    /// mixed basis that leaves the quad tilted toward the camera's axis. In the
    /// headset, where each eye's view turns with the head, the tilt changed as
    /// the head turned and showed in stereo as rotated rounds.
    /// </summary>
    public static void BillboardBasis(in Matrix view, out XnaVec right, out XnaVec up)
    {
        right = new XnaVec(view.M11, view.M21, view.M31);
        up = new XnaVec(view.M12, view.M22, view.M32);
    }

    /// <summary>
    /// Draw a directional decal stretched along <paramref name="dir"/>:
    /// <paramref name="halfLength"/> to each end along travel (native: the radius) and
    /// <paramref name="halfWidth"/> to each side (<see cref="NativeDecalSize.BeamHalfWidth"/>).
    /// <paramref name="centre"/> is eye-relative. A beam does not spin: native's
    /// <c>GetVertices</c> reads the angle for round decals only (<c>engine/context.cpp:211-229</c>).
    /// </summary>
    public void DrawDirectional(XnaVec centre, XnaVec dir, Texture2D tex, float halfLength, float halfWidth, XnaVec tint, Matrix view, Matrix projection)
    {
        var along = XnaVec.Normalize(dir) * halfLength;
        var side = BeamSide(dir) * halfWidth;
        var tl = centre + along - side;
        var tr = centre + along + side;
        var br = centre - along + side;
        var bl = centre - along - side;

        BeginAdditive(view, projection);
        DrawQuads(tex, [new Quad(tl, tr, br, bl, tint)]);
        EndAdditive();
    }

    /// <summary>The side of a beam, a unit vector in the world: the beam is a flat strip that stands upright.</summary>
    /// <remarks>For a beam that flies away from the camera, as the pilot's own do, native stands upright as well. It takes the side
    /// from <c>GetOrthogonalVector</c> in the camera's space (<c>engine/context.cpp:2328</c>, <c>zlib/vector.cpp:6-31</c>), which
    /// turns the strip edge-on, out of sight, when a beam crosses the view. The port keeps it visible there.</remarks>
    public static XnaVec BeamSide(XnaVec direction)
    {
        var travel = XnaVec.Normalize(direction);
        var level = XnaVec.Normalize(XnaVec.Cross(travel, Math.Abs(travel.Y) < 0.99f ? XnaVec.UnitY : XnaVec.UnitX));
        return XnaVec.Normalize(XnaVec.Cross(level, travel));
    }

    private void BeginAdditive(Matrix view, Matrix projection)
    {
        _effect.View = view;
        _effect.Projection = projection;
        _effect.World = Matrix.Identity;
        _gd.BlendState = _additive;
        _gd.RasterizerState = _cullNone;
        _gd.DepthStencilState = DepthStencilState.DepthRead;
        _effect.CurrentTechnique.Passes[0].Apply();
    }

    private void DrawQuads(Texture2D tex, List<Quad> quads)
    {
        _effect.Texture = tex;
        _effect.CurrentTechnique.Passes[0].Apply();
        var verts = new VertexPositionColorTexture[quads.Count * 4];
        var indices = new short[quads.Count * 6];
        int v = 0, idx = 0;
        foreach (var q in quads)
        {
            var col = new Color(q.Tint.X, q.Tint.Y, q.Tint.Z, 1f);
            verts[v] = new VertexPositionColorTexture(q.TL, col, new Vector2(0f, 0f));
            verts[v + 1] = new VertexPositionColorTexture(q.TR, col, new Vector2(1f, 0f));
            verts[v + 2] = new VertexPositionColorTexture(q.BR, col, new Vector2(1f, 1f));
            verts[v + 3] = new VertexPositionColorTexture(q.BL, col, new Vector2(0f, 1f));
            indices[idx] = (short)v; indices[idx + 1] = (short)(v + 1); indices[idx + 2] = (short)(v + 2);
            indices[idx + 3] = (short)v; indices[idx + 4] = (short)(v + 2); indices[idx + 5] = (short)(v + 3);
            v += 4; idx += 6;
        }
        _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, verts, 0, verts.Length, indices, 0, quads.Count * 2);
    }

    private void EndAdditive()
    {
        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    private readonly record struct Quad(XnaVec TL, XnaVec TR, XnaVec BR, XnaVec BL, XnaVec Tint);

    public void Dispose()
    {
        foreach (var t in _textures.Values) t.Dispose();
        _effect.Dispose();
        _additive.Dispose();
        _cullNone.Dispose();
    }
}
