using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>When does a quick-play ship stop waiting in front of its station? At the first
/// thing the pilot does with the ship: a flight key, the mouse in flight, a pad, or an
/// autopilot order. Typing in the chat and looking around do not count.</summary>
public static class QuickPlayWait
{
    public const string Hint = "Press any flight key to take off";
    private const float PadDeadZone = .25f;

    public static bool PilotTookOver(bool typing, FlightInputState input, bool autopilot, bool flightMouseMoved, bool padUsed)
        => autopilot || (!typing && (input.DisengagesAutopilot() || flightMouseMoved || padUsed));

    public static bool PadUsed(GamePadState pad)
        => pad.ThumbSticks.Left.Length() > PadDeadZone || pad.ThumbSticks.Right.Length() > PadDeadZone
            || pad.Buttons != default || pad.Triggers.Left > PadDeadZone || pad.Triggers.Right > PadDeadZone;
}
