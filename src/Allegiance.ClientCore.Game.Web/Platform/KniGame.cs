using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>KNI has its own signatures for the focus and exit callbacks.</summary>
public sealed partial class Game1
{
    protected override void OnDeactivated(EventArgs args)
    {
        _relativeMouse.SetOwner(MouseCaptureOwner.None);
        IsMouseVisible = true;
        base.OnDeactivated(args);
    }

    protected override void OnExiting(EventArgs args)
    {
        base.OnExiting(args);
        _mouseCaptureExiting = true;
        _relativeMouse.SetOwner(MouseCaptureOwner.None);
        IsMouseVisible = true;
    }
}
