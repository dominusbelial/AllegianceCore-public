using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private readonly RelativeMouse _relativeMouse = new(SdlRelativeMouse.TryCreate, Console.WriteLine, HostPlatform.HoldsMouse);
    private bool _mouseCaptureExiting;

    private void SyncMouseCapture(bool composing = false)
    {
        var owner = MouseCapturePolicy.Choose(IsActive, _state == ClientState.Flying,
            _dockedActive, _mouseCaptureExiting || _proofEnabled || Rewatching || composing || _chatActive || _qcMenuOpen
                || LiveComposeState is NativeComposeState.Command or NativeComposeState.MouseCommand
                || _mainMenuVisible || _keyBindVisible || _graphicsSettingsVisible
                || _helpVisible || _creditsVisible || _playerPingsVisible || _pilotProfile.Editing
                || IsBriefingVisible(out _)
                || _investActive || _teleportActive || _skirmish?.Paused == true || ReconnectBlocksInput,
            _mouseFlightEnabled && (HostPlatform.HoldsMouse || !MouseFilms), _minimapExpanded, CommandCameraActive, SpectatorCameraActive, _freeCamActive,
            _menuConsumedFrame);
        if (_relativeMouse.SetOwner(owner))
        {
            _specMouseInit = false;
            if (owner == MouseCaptureOwner.Flight) _mouseFlight.Enable();
        }
        IsMouseVisible = owner == MouseCaptureOwner.None;
    }

#if !KNI   // KNI: Platform/KniGame.cs
    protected override void OnDeactivated(object sender, EventArgs args)
    {
        _relativeMouse.SetOwner(MouseCaptureOwner.None);
        IsMouseVisible = true;
        base.OnDeactivated(sender, args);
    }

    protected override void OnExiting(object sender, ExitingEventArgs args)
    {
        base.OnExiting(sender, args);
        if (HostKeepsWindowOpen()) args.Cancel = true;   // HO1 — a question first
        _mouseCaptureExiting = !args.Cancel;
        _relativeMouse.SetOwner(MouseCaptureOwner.None);
        IsMouseVisible = true;
    }
#endif

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeVrSink();
            _relativeMouse.Dispose();
        }
        base.Dispose(disposing);
    }
}
