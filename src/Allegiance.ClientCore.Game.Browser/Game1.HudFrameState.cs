namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private Rendering.FeedbackTextures? _feedbackTextures;
    private Rendering.HudNativeTextures? _hudNativeTextures;
    // Browser always uses own prediction. MouseStick is captured from the shared
    // controller and _mouseFlightEnabled (the browser's actual pointer-lock state).
    // There is no transient MouseNotice owner: StepMouseSensitivity in
    // Game1.Browser.cs persists the setting without creating a notice.
    // ThrottleBound is the desktop's physical joystick binding, absent here;
    // gamepad throttle uses the same separate fold in both heads.
    private FlightHudFrameState HudFrameState => new(_ownSim.Controls, false, null);
    private long _lastFlashHitVersion;
    // No browser command-camera screen exists; Watch is a director, not command view.
    private static bool CommandCameraActive => false;
    private static bool SpectatorCameraActive => false;

    private void UpdateBrowserHitConfirmation()
    {
        var world = _session.World;
        if (world.HitSoundEvents.Count == 0) return;
        short? id = world.MyShipId;
        short? sector = id is { } me && world.Ships.TryGetValue(me, out var own) && own.Latest is not null ? own.SectorId : null;
        CaptureHudHitConfirmation(world.TakeHitSoundEvents(), id, sector);
    }
}
