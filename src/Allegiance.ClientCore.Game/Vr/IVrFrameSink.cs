namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>Receives each finished frame for a head-mounted display. The game
/// library knows only this seam; the OpenXR code lives in the
/// <c>Allegiance.ClientCore.Vr</c> project, which both heads reference (the
/// DesktopGL head at
/// <c>src/Allegiance.ClientCore.MonoGame/Allegiance.ClientCore.MonoGame.csproj:34</c>,
/// and the Android/Quest head at P1117,
/// <c>src/Allegiance.ClientCore.Android/Allegiance.ClientCore.Android.csproj:111</c>
/// — its <c>VrActivity.cs</c> runs the immersive OpenXR activity). Only the
/// browser head carries no OpenXR dependency
/// (<c>src/Allegiance.ClientCore.Game.Browser/Allegiance.ClientCore.Game.Browser.csproj</c>
/// compiles this seam with the shared library and nothing from
/// <c>Allegiance.ClientCore.Vr</c>).</summary>
public interface IVrFrameSink : IDisposable
{
    /// <summary>Called once per frame on the render thread at the start of the
    /// frame's drawing, with the graphics context current. Waits for the headset
    /// and returns the two eye views the game should draw this frame, or null
    /// when the frame is drawn flat only (the headset is not showing the app, or
    /// the session is not running).</summary>
    VrStereoFrame? BeginFrame();

    /// <summary>Called once per frame on the render thread, after the frame is
    /// complete in the back buffer and before it is presented to the window.
    /// The graphics context is current. <paramref name="eyes"/> holds the eye
    /// images, with the HUD drawn into them, when the game drew the views
    /// <see cref="BeginFrame"/> returned; the back buffer then holds a mirror of
    /// the left eye for the window. Otherwise the back buffer holds the whole
    /// flat frame. A sink that cannot continue sets <see cref="Failed"/>; the
    /// game drops it, and drops one that throws the same way.</summary>
    void SubmitFrame(int backBufferWidth, int backBufferHeight, VrEyeImages eyes);

    /// <summary>True once the sink has given up; the game then runs flat.</summary>
    bool Failed { get; }

    /// <summary>The controller state the sink polled for the frame it last
    /// began (<see cref="VrControllerState"/>), in the seat space the screen quad
    /// is placed in. The game reads it once per update to fly and to point; a
    /// sink without controller input leaves it <see cref="VrControllerState.None"/>.</summary>
    VrControllerState Controllers => VrControllerState.None;

    /// <summary>Asks the sink to make the head's current position and facing the
    /// seated origin of the view, from the next headset frame on. Called on the
    /// game thread; a sink with no tracked head ignores it.</summary>
    void Recenter() { }

    /// <summary>While on, the controllers' thumbstick clicks turn the view in steps
    /// (<see cref="VrControllerState.SnapLeft"/>, <see cref="VrControllerState.SnapRight"/>)
    /// and no longer recentre it; holding the menu button still does. Off until the
    /// game says otherwise. A sink without controllers ignores it.</summary>
    void UseStickClicksForSnapTurn(bool on) { }
}
