using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-022 — the look comparison in the loadout screen's ship preview. It only looks: the ship look option
/// (MA-020), the loadout and the purchase paths are not touched. Without a remodel pack nothing here runs.</summary>
public sealed partial class Game1
{
    // Lazy: headless tests build Game1 without running field initialisers.
    private LookComparison? _lookComparison;
    private LookComparison? Comparison => HasShipLooks ? _lookComparison ??= new() : null;
    /// <summary>Where the classic ship was drawn in this frame, for the hardpoint marker; null without a comparison.</summary>
    private TouchRect? _lookComparisonHalf;

    /// <summary>Once per frame, before the uploads: what is missing is requested here and loads in the background.</summary>
    private void UpdateLookComparison()
    {
        if (Comparison is not { } comparison) return;
        CloseComparisonAtLaunch();
        if (ComparedShip() is not { } ship) { comparison.Leave(); return; }
        comparison.Update(ship, _nativeShipRenderer.MayHaveRemodel,
            stem => _nativeShipRenderer.LookDecided(stem) && !_nativeShipRenderer.HasUsableRemodel(stem), _nativeShipRenderer.BothLooksReady);
    }

    /// <summary>The model in the preview pane, or null when the pane is not on screen or draws a ship without looks.</summary>
    private string? ComparedShip()
    {
        if (!LoadoutV2Shown || _shopModel is not { } shop || _hullById is null) return null;
        short hullId = _previewCarrierHull ?? shop.EffectiveHullId;
        return _hullById.TryGetValue(hullId, out var hull) && hull.ModelName?.Trim() is { Length: > 0 } stem && ShipsNativeFor(hullId)
            && _nativeShipRenderer.MeshFor(stem) is not null ? stem : null;
    }

    /// <summary>It ends with the launch order, or with any other way out of the station.</summary>
    private void CloseComparisonAtLaunch()
    {
        if (_lookComparison is { Wanted: true } comparison && (_launchSent || !_dockedActive || _state != ClientState.Flying)) comparison.Close();
    }

    /// <summary>Both looks with one world matrix, one camera, one light and the classic model's scale. Null when the ship
    /// in the pane is not the one that was made ready; the caller then draws the normal preview.</summary>
    private LoadoutV2PreviewCamera? DrawLookComparison(short hullId, TouchRect area)
    {
        if (_lookComparison?.Stem is not { } stem || ResolveNativeShip(hullId, ShipLook.Classic) is not { } classic
            || !string.Equals(classic.ModelStem, stem, StringComparison.OrdinalIgnoreCase)
            || ResolveNativeShip(hullId, ShipLook.Remodelled) is not { } remodelled
            || _nativeShipRenderer.MeshFor(stem) is not { } classicMesh
            || _nativeShipRenderer.MeshFor(stem, ShipLook.Remodelled) is not { } remodelledMesh) return null;
        // The remodel may reach further than the classic ship. That moves the eye, never the scale.
        float radius = classic.NativeScale * MathF.Max(classicMesh.MaxVertexRadius, remodelledMesh.MaxVertexRadius);
        if (!(radius > 0)) return null;
        var (left, right) = LookComparison.Halves(area);
        var camera = LookComparison.Camera(hullId, _hullPreviewSpin, radius, left.Width / left.Height);
        void Half(TouchRect at, NativeShipRef ship, NativeShipRenderer.NativeShipGeometry mesh)
        {
            GraphicsDevice.Viewport = new Viewport((int)at.X, PageOrigin + (int)at.Y, (int)at.Width, (int)at.Height);
            _nativeShipRenderer.Draw(mesh, ship.TextureStem is null ? null : _nativeShipRenderer.TextureFor(ship.TextureStem, ship.Look),
                camera.World, camera.View, camera.Projection, 1f, classic.NativeScale, null, stem, ship.TextureStem, wanted: ship.Look);
        }
        Half(left, classic, classicMesh);
        Half(right, remodelled, remodelledMesh);
        _lookComparisonHalf = left;
        return camera;
    }
}
