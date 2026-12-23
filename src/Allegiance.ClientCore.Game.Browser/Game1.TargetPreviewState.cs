using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private PreviewSubject? _framePreview;
    private long _previewArtRevision = -1;
    private readonly Orientation _previewOri = new();
    private TargetPreviewCache<PreviewArt>? _previewCache;
    private TargetModelPreviewRenderer? _browserPreviewRenderer;
    private TargetModelPreviewRenderer _targetModelPreviewRenderer => _browserPreviewRenderer!;
    private NativeShipRenderer _nativeShipRenderer => _flightShips!;
    private NativeStationRenderer _nativeStationRenderer => _flightStations!;
    private NativeAsteroidRenderer _nativeAsteroidRenderer => _flightRocks!;
    private NativeTreasureRenderer _nativeTreasureRenderer => _combatTreasures!;
    private PreviewArt? ResolvePreviewArtWithLog(TargetPreviewKey key) => ResolvePreviewArt(key);
    private double PreviewTreasureAge(short id) => _treasureBorn.TryGetValue(id, out var began) ? _nowSeconds - began : 0;
    private Matrix PreviewAsteroidRotation(short id) => _browserSpins.Rotation(id, _session.World.AsteroidSpinSeconds(id));

    private void DrawBrowserTargetPreview(short ownId, Matrix view, Vector3 eye)
    {
        _combatTreasures ??= new(GraphicsDevice, _assets, _browserNativeMaterials);
        _browserPreviewRenderer ??= new(GraphicsDevice, _flightShips!, _flightStations!, _flightRocks!, _combatTreasures, _flightWarps);
        long revision = (_assets as Assets.IAssetContentRevision)?.ContentRevision ?? 0;
        if (_previewArtRevision != revision) { _previewCache?.Invalidate(); _previewArtRevision = revision; }
        _framePreview = CapturePreviewSubject(ownId);
        var preview = RenderTargetModelPreview(eye, view, null) ? _targetModelPreviewRenderer.Target : null;
        _classicFlightHud!.TargetModelPreview = preview;
        _modernFlightHud!.TargetModelPreview = preview;
    }
}
