using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    // The browser has no training or observer-seat mode. Watch is its director.
    private FlightInfoOptions InfoOptions => new(_flightSession?.World.MyShipId is not null, Watch.Active, false,
        _browserCargoMount, _browserBoosterToggle, _browserInventoryPart,
        (_ownSim.StateM & Allegiance.Core.Sim.ShipControlState.WeaponsMask) != 0);
    private static bool HudInfoTraining => false;
    private short _queuedCmdAnnouncedId = -1, _weaponFrameShipId = -1;
    private long _lastWeaponReloadCount;
    private readonly WeaponReloadTracker _weaponReloadTracker = new();
    private ConsolePaneState _consolePanes;
    private readonly PaneSlideTracker _paneSlides = new();

    private Rendering.Screens.PanelScreenPainter? _gameStatePainter;
    private IReadOnlyList<TeamPaneLayout.Line>? _gameStateFrameLines;
    private Rendering.Screens.ScreenPanelFrame _gameStateFrame;

    private void DrawBrowserGameState()
    {
        if (!_consolePanes.GameState) return;
        var lines = _gameStateInputs.Capture(_session.World, true);
        var viewport = GraphicsDevice.Viewport;
        if (!ReferenceEquals(lines, _gameStateFrameLines) || (_gameStateFrame.Viewport.Bounds != viewport.Bounds
            || _gameStateFrame.Viewport.MinDepth != viewport.MinDepth || _gameStateFrame.Viewport.MaxDepth != viewport.MaxDepth))
        {
            _gameStateFrameLines = lines;
            _gameStateFrame = Rendering.Screens.PanelScreenFrames.TeamPaneFrame(lines, viewport, _hudSmall, _hudBig);
        }
        _gameStatePainter ??= new(_spriteBatch, _whitePixel, _hudSmall, _hudBig);
        _gameStatePainter.Draw(_gameStateFrame);
    }

    private void UpdateBrowserHudFeedback()
    {
        AnnounceQueuedHudOrder();
        // TakeFeedbackLines returns an owned copy. Drain only real events;
        // an empty RAF must not allocate an empty List on every frame.
        if (_session.World.FeedbackLines.Count > 0)
            foreach (var line in _session.World.TakeFeedbackLines()) PushTip(line.Text, line.IsCritical);
        PruneHudTips();
    }
}
