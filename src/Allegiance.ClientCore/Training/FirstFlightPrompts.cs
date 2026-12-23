namespace Allegiance.ClientCore.Training;

/// <summary>The five steps of First Flight, in lesson order.</summary>
public enum FirstFlightStep { Launch = 1, Throttle, Turn, Shoot, Dock }

/// <summary>
/// MA-008 — the controls the player has right now, as First Flight's prompts need them. Labels are the
/// ones the Controls popup shows (<c>ActionMap.LabelOf</c>), empty when the action is unbound; the
/// client rebuilds this every frame, so a prompt follows a rebind, a stick or mouse flight at once.
/// </summary>
public sealed record FirstFlightControls
{
    public string Launch { get; init; } = "";
    public string FullThrottle { get; init; } = "";
    public string ZeroThrottle { get; init; } = "";
    public string ThrottleUp { get; init; } = "";
    public string ThrottleDown { get; init; } = "";
    public string TurnUp { get; init; } = "";
    public string TurnDown { get; init; } = "";
    public string TurnLeft { get; init; } = "";
    public string TurnRight { get; init; } = "";
    public string Fire { get; init; } = "";
    public string Autopilot { get; init; } = "";
    public string MouseFlightToggle { get; init; } = "";
    /// <summary>The mouse steers the ship now.</summary>
    public bool MouseFlight { get; init; }
    /// <summary>A connected stick has yaw and pitch assigned.</summary>
    public bool StickSteers { get; init; }
    /// <summary>A connected stick or throttle unit has the throttle assigned.</summary>
    public bool StickThrottle { get; init; }
    /// <summary>A connected stick has a fire button.</summary>
    public bool StickFires { get; init; }
}

/// <summary>
/// MA-008 — the exact on-screen text of First Flight: one plain sentence per step. No key name is
/// written here; every one comes from <see cref="FirstFlightControls"/>. Pure, so the prompt audit can
/// check it against any layout.
/// </summary>
public static class FirstFlightPrompts
{
    public static string For(FirstFlightStep step, FirstFlightControls c) => step switch
    {
        FirstFlightStep.Launch => c.Launch.Length > 0
            ? $"Press {Name(c.Launch)} or click Launch to leave the station."
            : "Click Launch to leave the station.",
        FirstFlightStep.Throttle => Throttle(c),
        FirstFlightStep.Turn => Turn(c),
        FirstFlightStep.Shoot => Shoot(c),
        FirstFlightStep.Dock => c.Autopilot.Length > 0
            ? $"Fly into the station's docking bay, or press {Name(c.Autopilot)} to let the autopilot dock for you."
            : "Fly into the station's docking bay.",
        _ => "",
    };

    private static string Throttle(FirstFlightControls c)
    {
        if (c.StickThrottle)
            return "Push the throttle on your stick fully forward, then pull it back to slow down.";
        if (c.FullThrottle.Length > 0 && c.ZeroThrottle.Length > 0)
            return $"Press {Name(c.FullThrottle)} for full speed, then {Name(c.ZeroThrottle)} to slow down.";
        if (c.ThrottleUp == "Wheel Up" && c.ThrottleDown == "Wheel Down")
            return "Roll the mouse wheel up until you are fast, then down to slow down.";
        if (c.ThrottleUp.Length > 0 && c.ThrottleDown.Length > 0)
            return $"Press {Name(c.ThrottleUp)} until you are fast, then {Name(c.ThrottleDown)} to slow down.";
        return "Set a throttle key in the Controls menu, then speed up and slow down.";
    }

    private static string Turn(FirstFlightControls c)
    {
        const string goal = "until the marked ship is in the center of your screen.";
        if (c.StickSteers) return $"Move your stick {goal}";
        if (c.MouseFlight) return $"Move the mouse {goal}";
        if (c.TurnUp.Length > 0 && c.TurnDown.Length > 0 && c.TurnLeft.Length > 0 && c.TurnRight.Length > 0)
            return $"Press {c.TurnUp}, {c.TurnDown}, {c.TurnLeft} and {c.TurnRight} to turn {goal}";
        return c.MouseFlightToggle.Length > 0
            ? $"Press {Name(c.MouseFlightToggle)} to steer with the mouse, then turn {goal}"
            : $"Turn {goal}";
    }

    private static string Shoot(FirstFlightControls c)
    {
        const string goal = "to destroy it.";
        if (c.StickFires) return $"Fly close to the marked ship and hold the trigger on your stick {goal}";
        // The left mouse button fires only while the mouse steers the ship (TK_ToggleMouse).
        if (c.Fire.StartsWith("Mouse ", StringComparison.Ordinal) && !c.MouseFlight && c.MouseFlightToggle.Length > 0)
            return $"Press {Name(c.MouseFlightToggle)} to use the mouse, fly close to the marked ship and hold {Name(c.Fire)} {goal}";
        return c.Fire.Length > 0
            ? $"Fly close to the marked ship and hold {Name(c.Fire)} {goal}"
            : "Set a key to fire weapons in the Controls menu, then destroy the marked ship.";
    }

    /// <summary>A binding label as words: "the L key", "the left mouse button", "Ctrl + L".</summary>
    internal static string Name(string label) => label switch
    {
        "Mouse Left" => "the left mouse button",
        "Mouse Right" => "the right mouse button",
        "Mouse Middle" => "the middle mouse button",
        "Wheel Up" or "Wheel Down" => "the mouse wheel",
        _ when label.Contains(" + ", StringComparison.Ordinal) => label,
        _ => $"the {label} key",
    };
}
