namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private FlightHudFrameState HudFrameState => new(_lastSentControls,
        _joystickThrottleWasBound, MouseOptionNoticeView);
}
