using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Flight;

/// <summary>
/// AP1 — what counts as the player taking the ship back from the AI pilot. Port addition, no native counterpart; the thresholds are
/// those with which native's autopilot gives way (<c>WinTrek/WinTrek.cpp:8253-8317</c>), but measured from where every control stood
/// at the hand-over.
/// <para>A press counts once: what was already held at the hand-over counts only after it was let go. A stick counts from where it
/// rested, so one that rests beside its centre does not end the flight; the rest point only ever moves towards the centre.</para>
/// </summary>
internal sealed class AiPilotTakeover
{
    /// <summary>How far a turn axis has to move from its rest, after the dead zone.</summary>
    internal const float StickMove = 0.1f;

    private const int Buttons = ShipControlState.MoveButtonsMask | ShipControlState.AfterburnerButton | ShipControlState.MissileFire | ShipControlState.WeaponsMask;

    /// <summary>The hands on the flight mouse. In pointer mode only the right one flies: it picks a target and starts the autopilot.</summary>
    [Flags] internal enum Mouse { None = 0, Left = 1, Middle = 2, Right = 4 }

    private readonly HashSet<string> _held = new(16, StringComparer.Ordinal);
    private int _joystick, _bits;
    private Mouse _mouse;
    private (float Yaw, float Pitch, float Roll) _rest;
    private bool _keysKnown, _stickKnown;

    /// <summary>Every key that flies, shoots or handles the ship's parts. By group, so that a new action of these groups is one of them
    /// too. A key that only picks a target is none: see <see cref="TargetActions"/>.</summary>
    internal static readonly string[] FlightActions = [.. InputActionCatalog.Definitions
        .Where(a => (a.Category is "MOVEMENT" or "CRUISE THROTTLE" or "WEAPONS" or "INVENTORY / CARGO"
            || a.Name is "ExecuteCommand" or "ToggleAutopilot") && a.Name != Toggle)
        .Select(a => a.Name)];

    /// <summary>They pick what the ship aims at, which is the bot's business while it flies: they do nothing then.</summary>
    internal static readonly string[] TargetActions = [.. InputActionCatalog.Definitions
        .Where(a => a.Category == "TARGETING / AUTOPILOT" && a.Name is not ("ToggleAutopilot" or Toggle)).Select(a => a.Name)];

    /// <summary>In the hangar also the keys that shop and launch.</summary>
    internal static readonly string[] HangarActions = [.. InputActionCatalog.Definitions
        .Where(a => a.Name is "MenuUp" or "MenuDown" or "MenuLeft" or "MenuRight" or "MenuSelect" or "MenuConfirm" or "ToggleTeleportPane"
            || a.Name.StartsWith("Shop", StringComparison.Ordinal) || a.Name.StartsWith("Loadout", StringComparison.Ordinal))
        .Select(a => a.Name)];

    internal const string Toggle = "ToggleAiPilot";
    /// <summary>What the bot says when it takes the ship: the original's "On my way." (<c>quickchat.mdl</c> onMyWaySonicChat).</summary>
    internal const string HandOverVoice = "vo_player_onmyway";

    /// <summary>The joystick commands that only turn the player's head.</summary>
    private const int LookCommands = 1 << (int)JoystickCommand.ViewRecenter | 1 << (int)JoystickCommand.VrSnapLeft | 1 << (int)JoystickCommand.VrSnapRight;

    /// <summary>The ship was just handed over: the next look at each control is its rest.</summary>
    public void Begin()
    {
        _held.Clear();
        (_joystick, _bits, _mouse, _rest) = (0, 0, Mouse.None, default);
        _keysKnown = _stickKnown = false;
        (ModifierHeld, _modifierUsed) = (false, true);
    }

    /// <summary>A flight key that is Shift, Ctrl or Alt alone, as the booster is, may be the first half of another key such as Shift+V.
    /// It counts after this many seconds without another key.</summary>
    internal const double ModifierSeconds = 0.35;

    private double _modifierSince;
    private bool _modifierUsed;
    public bool ModifierHeld { get; private set; }

    /// <summary>Once a frame for such a key. True: it is meant by itself.</summary>
    public bool Modifier(bool down, bool otherKey, double now)
    {
        if (!down) { ModifierHeld = _modifierUsed = false; return false; }
        if (!ModifierHeld) (ModifierHeld, _modifierSince) = (true, now);
        _modifierUsed |= otherKey && now - _modifierSince < ModifierSeconds;
        return !_modifierUsed && now - _modifierSince >= ModifierSeconds;
    }

    /// <summary>Once a frame, before any key does its work. The press is returned, not only noticed, so that the frame can go on with it.</summary>
    /// <param name="down">Is the key of this action down? Null while the whole keyboard rests, which is nearly always.</param>
    /// <param name="counts">False while a menu, a panel or the chat line has the keys. What is pressed then is only remembered.</param>
    public string? Pressed(Func<string, bool>? down, bool docked, int joystickMask, Mouse mouse, bool counts)
    {
        bool first = !_keysKnown;
        _keysKnown = true;
        string? fresh = null;
        if (down is null) _held.Clear();
        else
        {
            foreach (string action in FlightActions) Look(action);
            if (docked) foreach (string action in HangarActions) Look(action);
        }

        joystickMask &= ~LookCommands;
        if ((joystickMask & ~_joystick) != 0) fresh ??= "joystick button";
        if ((mouse & ~_mouse) != 0) fresh ??= "mouse button";
        (_joystick, _mouse) = (joystickMask, mouse);
        return first || !counts ? null : fresh;

        void Look(string action)
        {
            if (!down!(action)) _held.Remove(action);
            else if (_held.Add(action)) fresh ??= action;
        }
    }

    /// <summary>Once a flying frame, when the player's own command is complete. Not while a menu has the keys: the sticks are not read
    /// then and would seem to be let go.</summary>
    /// <param name="stick">Yaw, pitch and roll as the sticks alone give them, after their dead zone.</param>
    /// <param name="stateM">Every button of the frame, from whatever device.</param>
    /// <param name="throttle">The throttle was moved in this frame: lever, wheel or shoulder button.</param>
    /// <param name="mouse">The mouse has pushed its virtual stick past the threshold.</param>
    public string? Moved(in ControlData stick, int stateM, bool throttle, bool mouse)
    {
        int bits = stateM & Buttons & ~ShipControlState.WeaponsMask;
        if ((stateM & ShipControlState.WeaponsMask) != 0) bits |= ShipControlState.WeaponsMask;   // which gun is chosen does not matter
        if (!_stickKnown)
        {
            (_stickKnown, _rest, _bits) = (true, (stick.Yaw, stick.Pitch, stick.Roll), bits);
            return null;
        }
        int fresh = bits & ~_bits;
        _bits = bits;
        return throttle ? "throttle" : mouse ? "mouse" : fresh != 0 ? "button"
            : Off(stick.Yaw, ref _rest.Yaw) | Off(stick.Pitch, ref _rest.Pitch) | Off(stick.Roll, ref _rest.Roll) ? "stick" : null;
    }

    private static bool Off(float now, ref float rest)
    {
        if (rest != 0 && (now * rest <= 0 || MathF.Abs(now) < MathF.Abs(rest))) rest = now * rest <= 0 ? 0 : now;
        return MathF.Abs(now - rest) > StickMove;
    }
}
