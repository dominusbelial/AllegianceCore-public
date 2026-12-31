using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using XnaVec = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One nozzle's glow decal for a frame: its world position (already offset to the nozzle), the quad's half-extent in world units, and the
/// linear RGB tint from <see cref="EngineNozzleGlow.Compute"/>. <paramref name="TowardEye"/> as for <see cref="EngineHaloView"/>.</summary>
public readonly record struct EngineGlowView(SimVec Position, float HalfExtent, Vector3 Rgb, float TowardEye = 0f);

/// <summary>
/// P545 — draws the engine-nozzle glow (P365) the native way: the real
/// <b>f101bmp</b> afterburner-glow decal artwork
/// (<c>AWF_EFFECT_AFTERBURNER_GLOW = "f101bmp"</c>, efart.h:12) tinted by the
/// native HSB thrust math (<see cref="EngineNozzleGlow"/>), replacing the
/// procedural white soft sprite.
/// </summary>
/// <remarks>
/// <para><b>Native (ThingGeoImpl::RenderGlow, effect/thinggeo.cpp:1419-1443).</b>
/// For every <c>"thrust"</c>-named hardpoint frame while <c>m_scaleGlow &gt; 0</c>,
/// native draws <c>m_pimageGlow</c> (f101bmp) as a <c>DrawDecal</c> tinted by
/// <c>m_colorGlow</c> — additive (DrawDecal default <c>BlendModeAdd</c>). This
/// renderer reproduces it with the real f101 texture, per-vertex HSB tint and
/// additive blend; <see cref="NativeScene.AppendShipGlows"/> sets position and size.</para>
/// </remarks>
public sealed class EngineNozzleGlowRenderer : IDisposable
{
    /// <summary>How far behind the ship's centre the nozzle glow sits, as a
    /// fraction of its radius — consumed by the game's glow-anchor builder
    /// (Game1.Rendering.cs).</summary>
    public const float AftCenterFraction = 0.95f;

    /// <summary>NG4B — the model scale of a hull drawn as a stand-in, as a fraction of its radius. Native's
    /// <c>m_scale = radius / m_radiusMesh</c> (thinggeo.cpp:1187) needs the mesh a stand-in lacks, so this is
    /// the median of <c>1 / m_radiusMesh</c> over the 196 hulls with engine frames
    /// (<c>ng4-glow-proof sizes</c>). Hulls with a native mesh never use it.</summary>
    public const float StandInScale = 0.225f;

    private readonly NativeEffectTextures _native;
    private readonly ParticleBillboardBatcher _batcher;
    private readonly List<ParticleBillboard> _items = new(256);
    private Texture2D? _white;
    private readonly EngineBulbMesh _bulbMesh = new();
    private readonly Action<VertexPositionColorTexture[], int, short[], int> _submitBulbs, _submitRims;
    private readonly BlendState _multiply = new() { ColorSourceBlend = Blend.Zero, ColorDestinationBlend = Blend.SourceColor, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
    private Matrix _view, _projection;

    public EngineNozzleGlowRenderer(GraphicsDevice gd, NativeEffectTextures native)
    {
        _native = native;
        _batcher = new ParticleBillboardBatcher(gd);
        _submitBulbs = (vertices, count, indices, triangles) =>
            _batcher.DrawTriangles(vertices, count, indices, triangles, _white!, _view, _projection, BlendState.NonPremultiplied);
        _submitRims = (vertices, count, indices, triangles) =>
            _batcher.DrawTriangles(vertices, count, indices, triangles, _white!, _view, _projection, _multiply);
    }

    /// <summary>
    /// Draw every glow as a camera-facing textured quad tinted by its HSB colour, in one additive batch
    /// (solid alpha; the f101 artwork supplies the glow's shape). See <see cref="MissileTrailRenderer.Draw"/>
    /// for the camera-relative / view conventions. <paramref name="halos"/> are the side-coloured halos of
    /// <see cref="EngineFactionGlow"/> and <see cref="EngineBulb"/>, one alpha-blended batch behind the rest;
    /// <paramref name="bulbs"/> are the lit half spheres of <see cref="EngineBulb"/>, between the halos and the glows. Both are empty
    /// while those options are off.
    /// </summary>
    public void Draw(List<EngineGlowView> glows, List<EngineHaloView> halos, XnaVec cameraEye, Matrix view, Matrix projection,
        List<EngineBulbView>? bulbs = null)
    {
        float pixelsPerUnit = 0.5f * _batcher.GraphicsDevice.Viewport.Height * MathF.Abs(projection.M22);
        if (bulbs is { Count: > 0 })
        {
            if (_white is null) { _white = new Texture2D(_batcher.GraphicsDevice, 1, 1); _white.SetData([Color.White]); }
            (_view, _projection) = (view, projection);
            _bulbMesh.DrawRims(bulbs, cameraEye, pixelsPerUnit, _submitRims);   // before any light is added
        }
        if (halos.Count > 0)
        {
            _items.Clear();
            foreach (var h in halos)
            {
                var centre = new XnaVec(h.Position.X, h.Position.Y, h.Position.Z) - cameraEye;
                if (h.TowardEye > 0f && centre.Length() is var distance && distance > 2f * h.TowardEye)
                    centre *= 1f - h.TowardEye / distance;
                _items.Add(new ParticleBillboard(centre, h.HalfExtent, new Color(h.Rgb.X, h.Rgb.Y, h.Rgb.Z, h.Opacity), 0f));
            }
            if (bulbs is not null) AddFarBulbs(bulbs, cameraEye, pixelsPerUnit);
            _batcher.Draw(_items, _native.SoftFallback, view, projection, BlendState.NonPremultiplied);
        }
        if (bulbs is { Count: > 0 }) _bulbMesh.Draw(bulbs, cameraEye, pixelsPerUnit, _submitBulbs);
        if (glows.Count == 0) return;
        _items.Clear();
        foreach (var g in glows)
        {
            var centre = new XnaVec(g.Position.X, g.Position.Y, g.Position.Z) - cameraEye;
            if (g.TowardEye > 0f && centre.Length() is var distance && distance > 2f * g.TowardEye)
                centre *= 1f - g.TowardEye / distance;
            _items.Add(new ParticleBillboard(centre, g.HalfExtent, new Color(g.Rgb.X, g.Rgb.Y, g.Rgb.Z, 1f), 0f));
        }
        _batcher.Draw(_items, _native.TextureFor(NativeEffectTextures.GlowStrobeStem) ?? _native.SoftFallback, view, projection);
    }

    /// <summary>EG1 — half spheres of a few pixels, as soft spots on their halos and in the same draw call.</summary>
    private void AddFarBulbs(List<EngineBulbView> bulbs, XnaVec cameraEye, float pixelsPerUnit)
    {
        foreach (var b in bulbs)
        {
            var at = new XnaVec(b.Base.X, b.Base.Y, b.Base.Z) - cameraEye;
            float share = EngineBulbMesh.FarShare(EngineBulbMesh.Pixels(b, at, pixelsPerUnit)) * b.Opacity;
            if (share <= 0f) continue;
            float half = MathF.Sqrt(b.AxisA.Length() * b.AxisB.Length()), distance = at.Length();
            if (distance > 4f * half) at *= 1f - half / distance;
            _items.Add(new ParticleBillboard(at, 1.7f * half, new Color(b.Centre.X, b.Centre.Y, b.Centre.Z, share), 0f));
        }
    }

    public void Dispose()
    {
        _white?.Dispose();
        _multiply.Dispose();
        _batcher.Dispose();
    }
}
