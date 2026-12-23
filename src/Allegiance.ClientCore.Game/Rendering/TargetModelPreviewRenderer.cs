using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// HUD-21 — the GPU half of the classic target pane's 3-D model preview. Owns
/// ONE render target (created lazily on first use, disposed with the game) and
/// renders an eligible target's native mesh into it with the scope-1 matrices,
/// lit by the <see cref="TargetModelPreview.Lighting"/> headlight. The render
/// happens BEFORE the frame's colour target is bound (called from
/// <c>Game1.Rendering.cs</c> right after <c>PrepareSceneGeometry</c>), so the
/// save/switch/restore is lossless (nothing has been drawn to the colour
/// target yet). See <c>AlephGlimpseRenderer.EnsureTarget</c> for the
/// RT precedent and <see cref="RenderTargetGuard"/> (P582b).
/// </summary>
/// <remarks>
/// The render target is 256×256 ≥ the largest pane scale 96·2.1 = 201.6 px
/// (the 2.1 clamp of <see cref="TargetPaneLayout.Scale"/>), with
/// <see cref="DepthFormat.Depth24"/> and a <see cref="SurfaceFormat.Color"/>
/// alpha channel (the pane composites it with alpha blend over the HUD). Each
/// frame with an eligible target: set the RT, clear transparent with depth 1,
/// draw the model with the native renderer's own blend/depth state, then restore
/// the CALLER's colour target (passed in — HUD-21b removed the
/// <c>GetRenderTargets()</c> snapshot, which allocates a new array every call
/// and whose cached copy went stale). The caller keeps exactly one rebind.
/// </remarks>
public sealed class TargetModelPreviewRenderer : IDisposable
{
    /// <summary>Render-target size in texels (≥ 96·2.1 = 201.6 px).</summary>
    public const int Size = 256;

    private readonly GraphicsDevice _gd;
    private readonly NativeShipRenderer _ship;
    private readonly NativeStationRenderer _station;
    private readonly NativeAsteroidRenderer _asteroid;
    private readonly NativeTreasureRenderer _treasure;
    private readonly WarpRenderer _warp;
    private readonly bool _ownsTreasure;   // created here (no caller-supplied instance)
    private readonly bool _ownsWarp;       // P805b — same ownership rule for the funnel renderer
    private RenderTarget2D? _rt;

    public TargetModelPreviewRenderer(
        GraphicsDevice gd,
        NativeShipRenderer ship,
        NativeStationRenderer station,
        NativeAsteroidRenderer asteroid,
        NativeTreasureRenderer? treasure = null,
        WarpRenderer? warp = null)
    {
        _gd = gd;
        _ship = ship;
        _station = station;
        _asteroid = asteroid;
        _ownsTreasure = treasure is null;
        _treasure = treasure ?? new NativeTreasureRenderer(gd, Assets.AssetSources.Game, null);
        // P805b — the aleph preview draws the port's native-fidelity vortex art
        // (see RenderWarp); it shares the scene's WarpRenderer so the pane and the
        // world show the SAME funnel mesh/texture.
        _ownsWarp = warp is null;
        _warp = warp ?? new WarpRenderer(gd, Assets.AssetSources.Game, null);
    }

    /// <summary>The last rendered preview, or null before the first render.</summary>
    public Texture2D? Target => _rt;

    private RenderTarget2D EnsureTarget()
    {
        if (_rt is null)
            _rt = new RenderTarget2D(_gd, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24);
        return _rt;
    }

    private void Begin()
    {
        var gd = _gd;
        gd.SetRenderTarget(EnsureTarget());
        gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
    }

    /// <summary>Restore the frame's colour target — exactly the one the caller
    /// will draw the scene into (<c>null</c> = the backbuffer). No
    /// <c>GetRenderTargets()</c> here: the steady path allocates nothing.</summary>
    private void End(RenderTarget2D? restoreTo)
    {
        var gd = _gd;
        gd.SetRenderTarget(restoreTo);
        // P582b trip-wire: verify the excursion restored the colour target
        // (DEBUG-only, compiled out in Release). Nothing is lost — the caller
        // re-clears the colour target before its first draw.
        RenderTargetGuard.AssertColourTargetRestored(gd, restoreTo, "HUD-21 target model preview");
        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
    }

    public void RenderShip(NativeShipRenderer.NativeShipGeometry geo, Texture2D? texture,
        in Matrix world, in Matrix view, in Matrix proj, float nativeScale, SectorLighting lighting,
        RenderTarget2D? restoreTo, string? modelStem = null, string? textureStem = null, Assets.ShipLook look = Assets.ShipLook.Classic)
    {
        Begin();
        _ship.Draw(geo, texture, world, view, proj, 1f, nativeScale, lighting, modelStem, textureStem, wanted: look);
        End(restoreTo);
    }

    public void RenderStation(NativeStationRenderer.NativeStationGeometry geo, Texture2D? texture,
        in Matrix world, in Matrix view, in Matrix proj, float nativeScale, SectorLighting lighting,
        RenderTarget2D? restoreTo, string? modelStem = null, string? textureStem = null)
    {
        Begin();
        _station.Draw(geo, texture, world, view, proj, nativeScale, lighting, modelStem, textureStem);
        End(restoreTo);
    }

    public void RenderAsteroid(NativeShipRenderer.NativeShipGeometry geo, Texture2D? texture,
        in Matrix world, in Matrix view, in Matrix proj, float nativeScale, SectorLighting lighting,
        RenderTarget2D? restoreTo, string? modelStem = null, string? textureStem = null)
    {
        Begin();
        // AS2 — the pane is an orthographic view of two units, so the rock fills it.
        var detail = modelStem is null ? RockDetail.Classic
            : _asteroid.DetailFor(modelStem, RockDetailRule.Next(RockDetail.Classic, Size));
        _asteroid.Draw(geo, texture, world, view, proj, nativeScale, lighting, modelStem, textureStem, detail);
        End(restoreTo);
    }

    /// <summary>P805 (row 409) — a treasure MODEL (part/development/cash/
    /// powerup/artifact) via the shared native treasure renderer. The world
    /// matrix already carries the radius-1 scale folded in by the caller.</summary>
    public void RenderTreasureModel(Rendering.TreasureVisual visual, short treasureId,
        in Matrix world, in Matrix view, in Matrix proj, double elapsed, SectorLighting lighting,
        RenderTarget2D? restoreTo, bool spin = true)
    {
        Begin();
        _treasure.DrawModel(visual, treasureId, world, view, proj, elapsed, lighting, spin);
        End(restoreTo);
    }

    /// <summary>P805 (row 409) — a treasure DECAL (the flag's camera-facing
    /// biosflag billboard, treasureIGC.cpp:157-171), drawn radius-1 like the
    /// native preview's <c>RenderTargetGeo</c> 1/m_radiusMesh normalization
    /// (thinggeo.cpp:1185-1193).</summary>
    public void RenderTreasureDecal(Rendering.TreasureVisual visual, short treasureId,
        in Matrix view, in Matrix proj, SectorLighting lighting,
        RenderTarget2D? restoreTo)
    {
        Begin();
        // The target sits at the preview camera's origin; the decal half-size is
        // 1.0 so one model unit = half the 2-unit ortho viewport (the same
        // radius-1 framing the mesh kinds get from TargetModelPreview.ScaleForMaxVertexRadius).
        _treasure.DrawDecal(visual, treasureId, Vector3.Zero, view, proj, lighting, half: 1f);
        End(restoreTo);
    }

    /// <summary>P805b — the aleph preview. Native's <c>SetTargetGeo</c> hands the
    /// pane the target's own <c>ThingGeo</c> (<c>WinTrek.cpp:8783-8818</c>); for an
    /// aleph that ThingGeo is <c>LoadAleph</c>'s geometry — an additive textured
    /// funnel/vortex (<c>effect/alephgeo.cpp:80-102,205-232</c>;
    /// <c>WinTrek/trekigc.cpp:1900-1924</c>) — NOT a flat camera-facing surface.
    /// Renders the port's native-fidelity funnel mesh (the same one the world
    /// uses, <see cref="WarpMeshFactory"/>) with the native radius-1 framing: the
    /// preview normalisation is <c>1/m_radiusMesh</c> (<c>effect/thinggeo.cpp:367-381,
    /// 1185-1193,1482-1573</c>), so it is folded into <paramref name="world"/> and
    /// the radius passed to the renderer is 1.</summary>
    public void RenderWarp(Matrix world, Matrix view, Matrix proj, string textureName,
        short warpId, RenderTarget2D? restoreTo)
    {
        Begin();
        _warp.Draw(world, view, proj, 0.0, worldRadius: 1f, textureName, warpId,
            advanceClock: false);
        End(restoreTo);
    }

    public void Dispose()
    {
        _rt?.Dispose();
        _rt = null;
        // Only the fallbacks this type created are ours to dispose; a
        // caller-supplied renderer is owned by the caller (Game1 owns both).
        if (_ownsTreasure) _treasure.Dispose();
        if (_ownsWarp) _warp.Dispose();
    }
}
