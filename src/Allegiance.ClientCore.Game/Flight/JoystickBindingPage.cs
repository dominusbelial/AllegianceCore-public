using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Allegiance.ClientCore.MonoGame.Flight;

public enum JoystickPagePhase
{
    /// <summary>The cursor moves; Enter binds the row.</summary>
    Browse,
    /// <summary>The next axis moved, or button or hat pressed, becomes the row's input.</summary>
    Capture,
    /// <summary>The input is in use: move it, use it for both, or cancel.</summary>
    Conflict,
    ConfirmReset,
    /// <summary>The file cannot be parsed: replace it, or leave it.</summary>
    ConfirmReplace,
    /// <summary>Leaving with unsaved changes.</summary>
    ConfirmDiscard,
    Closed,
}

/// <summary>One line of the page the cursor can stand on: a device, an axis role or a command.</summary>
public readonly record struct JoystickPageRow(
    int DeviceIndex = -1, string DeviceName = "", JoystickRole? Role = null, JoystickCommand? Command = null)
{
    public bool IsDevice => Role is null && Command is null;
}

/// <summary>
/// The joystick page of the Controls screen (MA-013): which devices are connected, what each
/// one does, and binding by doing. Pure state, no drawing and no MonoGame type; the game feeds
/// it the same device samples the flight input reads.
/// <para>Native's <c>InputMapPopup</c> is the model (<c>WinTrek/trekinput.cpp:1631</c>): Enter
/// edits the row, the first axis moved by more than 0.9 or the first button pressed is taken
/// (<c>:2722-2760</c>), an input in use asks before the old mapping is lost (<c>:2615-2720</c>),
/// Escape cancels and Space saves. Unlike native, an input can also be kept for both.</para>
/// <para>A row is not tied to a device: whichever device moves gets the binding, so a separate
/// stick and throttle need no choosing. Changes stay on the page until <see cref="Save"/>.</para>
/// </summary>
public sealed class JoystickBindingPage
{
    /// <summary>How far an axis must move from where it was, of its -1 to 1 range, to be taken
    /// (native <c>trekinput.cpp:2742</c>).</summary>
    public const float AxisCaptureTravel = 0.9f;
    /// <summary>One press of Left or Right on a dead zone.</summary>
    public const float DeadZoneStep = 0.02f;
    /// <summary>A hat passes a neighbour on its way to a diagonal, so a direction is taken once
    /// it has been held this long, or when the hat is let go.</summary>
    public const double HatSettleSeconds = 0.15;

    public const string NoDevices = "No joystick connected. Plug one in to set it up here.";

    private static readonly JoystickRole[] Roles =
        [JoystickRole.Pitch, JoystickRole.Yaw, JoystickRole.Roll, JoystickRole.Throttle];

    private readonly JoystickBindingStore _store;
    private readonly Func<JoystickBindingResolver> _live;
    private readonly Action<IReadOnlyList<JoystickDeviceProfile>> _saved;
    private readonly Dictionary<string, JoystickDeviceProfile> _edited = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reset = new(StringComparer.Ordinal);
    private readonly Dictionary<(int Index, string Name), Start> _starts = new();
    private List<(JoystickDeviceSample Sample, JoystickDeviceProfile Profile)> _bound = [];
    private bool _adding;
    private Input? _pending;

    /// <summary>What a device read when capture began.</summary>
    private sealed class Start
    {
        public float[] Axes = [];
        public bool[] Released = [];
        public JoystickHatDirection[] Rest = [];
        public double[][] HatHeld = [];
    }

    /// <summary>An input the player moved or pressed. A side of an axis is an axis with a
    /// <see cref="Pair"/>; no device at all means "clear the row".</summary>
    private sealed record Input(string Device, int Axis = -1, bool Invert = false, int Button = -1,
        int Hat = -1, JoystickHatDirection Direction = default, JoystickAxisCommandBinding? Pair = null)
    {
        public bool Clears => Device.Length == 0;
        public bool Is(JoystickButtonBinding b) => Button >= 0 && b.Button == Button;
        public bool Is(JoystickHatBinding b) => Hat >= 0 && b.Hat == Hat && b.Direction == Direction;
        public bool IsAxis(int axis) => Axis >= 0 && axis == Axis;
        public string Label => Button >= 0 ? "button " + Button : Hat >= 0 ? HatLabel(Hat, Direction) : "axis " + Axis;
    }

    public JoystickPagePhase Phase { get; private set; } = JoystickPagePhase.Browse;
    public string Message { get; private set; } = "";
    /// <summary>Why the player's file is not in use, or null. Shown until it is replaced.</summary>
    public string? FileError { get; private set; }
    public IReadOnlyList<JoystickDeviceSample> Devices { get; private set; } = [];
    public IReadOnlyList<JoystickPageRow> Rows { get; private set; }
    public JoystickPageRow Selected { get; private set; }
    public bool Changed => _edited.Count > 0 || _reset.Count > 0;
    /// <summary>The conflict offers "use it for both".</summary>
    public bool CanKeepBoth => Phase == JoystickPagePhase.Conflict && _pending is { Clears: false };

    /// <param name="live">The resolver the game flies with now.</param>
    /// <param name="saved">Called with the file's profiles after a save, to put them to use.</param>
    public JoystickBindingPage(JoystickBindingStore store, Func<JoystickBindingResolver> live,
        Action<IReadOnlyList<JoystickDeviceProfile>> saved)
    {
        _store = store;
        _live = live;
        _saved = saved;
        FileError = store.Read().Error;
        Rows = BuildRows();
        Selected = Rows[0];
    }

    private List<JoystickPageRow> BuildRows()
    {
        var rows = Devices.Select(d => new JoystickPageRow(d.Index, d.Name)).ToList();
        rows.AddRange(Roles.Select(r => new JoystickPageRow(Role: r)));
        rows.AddRange(Enum.GetValues<JoystickCommand>().Select(c => new JoystickPageRow(Command: c)));
        return rows;
    }

    /// <summary>One frame with the connected devices, empty when there are none.</summary>
    public void Update(IReadOnlyList<JoystickDeviceSample> devices, double seconds)
    {
        Devices = devices;
        Rows = BuildRows();
        if (!Rows.Contains(Selected)) Selected = Rows.First(r => !r.IsDevice);
        _bound = _live().Bind(devices);

        if (Phase == JoystickPagePhase.Conflict && _pending is { Clears: false } p && devices.All(d => d.Name != p.Device)
            || Phase == JoystickPagePhase.Capture && devices.Count == 0)
        {
            Back("The device was unplugged. Nothing changed.");
            return;
        }
        if (Phase == JoystickPagePhase.Capture && Moved(seconds) is { } input) Take(input);
    }

    // ── what the page shows ──────────────────────────────────────────────────

    /// <summary>What a device does now, unsaved changes included.</summary>
    public JoystickDeviceProfile BindingsOf(string device)
    {
        if (_edited.TryGetValue(device, out var edited)) return edited;
        if (_reset.Contains(device))
            return JoystickBindingResolver.BuiltInFor(device)
                ?? (Devices.Count > 0 && Devices[0].Name == device && Devices.All(NoProfile)
                    ? JoystickBindingResolver.Legacy : Empty);
        foreach (var (sample, profile) in _bound)
            if (sample.Name == device) return profile;
        return Empty;
    }

    private static readonly JoystickDeviceProfile Empty = new("", [], []);

    /// <summary>Saving now would leave this device without a profile.</summary>
    private bool NoProfile(JoystickDeviceSample d) => !_edited.ContainsKey(d.Name)
        && JoystickBindingResolver.BuiltInFor(d.Name) is null
        && (_reset.Contains(d.Name) || _live().ProfileFor(d.Name) is null);

    public string ProfileLabel(string device)
    {
        if (string.IsNullOrWhiteSpace(device)) return "has no name, so it cannot be bound";
        if (_edited.ContainsKey(device)) return "changed, not saved yet";
        var builtIn = JoystickBindingResolver.BuiltInFor(device);
        if (_reset.Contains(device))
            return builtIn is null ? "reset, not saved yet" : $"built-in profile \"{builtIn.Match}\", not saved yet";
        foreach (var (sample, profile) in _bound)
            if (sample.Name == device)
                return ReferenceEquals(profile, JoystickBindingResolver.Legacy) ? "no profile, basic layout"
                    : ReferenceEquals(profile, builtIn) ? $"built-in profile \"{profile.Match}\""
                    : $"your profile \"{profile.Match}\"";
        return "no profile yet, not used";
    }

    /// <summary>Each connected name once, with the number the page gives it.</summary>
    private IEnumerable<(int Number, string Name)> Named()
    {
        for (int i = 0; i < Devices.Count; i++)
            if (!string.IsNullOrWhiteSpace(Devices[i].Name) && Devices.Take(i).All(d => d.Name != Devices[i].Name))
                yield return (i + 1, Devices[i].Name);
    }

    /// <summary>The inputs bound to a row, "[2] axis 3, inverted"; empty when there are none.</summary>
    public string BindingLabel(JoystickPageRow row)
    {
        if (row.IsDevice) return ProfileLabel(row.DeviceName);
        var parts = new List<string>();
        foreach (var (number, name) in Named())
        {
            var b = BindingsOf(name);
            string at = $"[{number}] ";
            foreach (var a in b.Axes.Where(a => a.Role == row.Role))
                parts.Add($"{at}axis {a.Axis}{(a.Invert ? ", inverted" : "")}, dead zone {Percent(a.DeadZone)}");
            if (row.Command is not { } command) continue;
            parts.AddRange(b.Buttons.Where(x => x.Command == command).Select(x => at + "button " + x.Button));
            parts.AddRange((b.Hats ?? []).Where(x => x.Command == command).Select(x => at + HatLabel(x.Hat, x.Direction)));
            foreach (var c in b.AxisCommands ?? [])
            {
                if (c.Negative == command) parts.Add($"{at}axis {c.Axis} -");
                if (c.Positive == command) parts.Add($"{at}axis {c.Axis} +");
            }
        }
        return string.Join("  ", parts);
    }

    /// <summary>What the row does right now, "turn right 45%" or "pressed"; empty at rest.
    /// The signs are the sim's, so a player sees at once whether an axis needs inverting.</summary>
    public string LiveLabel(JoystickPageRow row)
    {
        foreach (var device in Devices)
        {
            var b = BindingsOf(device.Name);
            foreach (var a in b.Axes)
                if (a.Role == row.Role)
                {
                    float raw = JoystickBindingResolver.Normalize(device.Axes, a.Axis, a.Invert);
                    if (a.Role == JoystickRole.Throttle) return Percent((raw + 1f) / 2f);
                    float turn = JoystickFlightController.MapJoystick(raw, a.DeadZone);
                    if (turn == 0f) return "centred";
                    var (positive, negative) = TurnWords(a.Role);
                    return (turn > 0f ? positive : negative) + " " + Percent(MathF.Abs(turn));
                }
            if (row.Command is { } command && Holds(device, b, command)) return "pressed";
        }
        return "";
    }

    private static bool Holds(in JoystickDeviceSample d, JoystickDeviceProfile b, JoystickCommand command)
    {
        foreach (var x in b.Buttons)
            if (x.Command == command && x.Button >= 0 && x.Button < d.Buttons.Count && d.Buttons[x.Button]) return true;
        foreach (var x in b.Hats ?? [])
            if (x.Command == command && d.Hats is { } hats && x.Hat < hats.Count && hats[x.Hat] == x.Direction) return true;
        foreach (var x in b.AxisCommands ?? [])
        {
            float v = JoystickBindingResolver.Normalize(d.Axes, x.Axis, false);
            if (x.Negative == command && v <= -x.Threshold || x.Positive == command && v >= x.Threshold) return true;
        }
        return false;
    }

    /// <summary>The words for a control value of +1 and -1 (the arrow keys' signs,
    /// <c>FlightInput.Translate</c>, native <c>WinTrek.cpp:10880-10912</c>).</summary>
    private static (string Positive, string Negative) TurnWords(JoystickRole role) => role switch
    {
        JoystickRole.Yaw => ("turn left", "turn right"),
        JoystickRole.Pitch => (PitchPositive, PitchNegative),
        _ => ("roll left", "roll right"),
    };

    private const string PitchPositive = "nose down", PitchNegative = "nose up";

    /// <summary>The pressed buttons and hats of a device, "buttons 3 5  hat 0 up-right".</summary>
    public static string PressedLabel(in JoystickDeviceSample device)
    {
        var text = new StringBuilder();
        for (int i = 0; i < device.Buttons.Count; i++)
            if (device.Buttons[i]) text.Append(text.Length == 0 ? "buttons " : " ").Append(i);
        for (int h = 0; h < (device.Hats?.Count ?? 0); h++)
            if (device.Hats![h] != JoystickHatDirection.Centered)
                text.Append(text.Length == 0 ? "" : "  ").Append(HatLabel(h, device.Hats[h]));
        return text.Length > 0 ? text.ToString()
            : "nothing pressed";
    }

    private static string HatLabel(int hat, JoystickHatDirection direction) => $"hat {hat} " + direction switch
    {
        JoystickHatDirection.Centered => "centre",
        JoystickHatDirection.UpRight => "up-right",
        JoystickHatDirection.UpLeft => "up-left",
        JoystickHatDirection.DownRight => "down-right",
        JoystickHatDirection.DownLeft => "down-left",
        _ => JoystickHatButtons.Suffix(direction),
    };

    private static string Percent(float value) => MathF.Round(value * 100f).ToString(CultureInfo.InvariantCulture) + "%";

    public static string RowLabel(JoystickPageRow row) => row switch
    {
        { Role: { } role } => role.ToString(),
        { Command: { } command } => CommandLabel(command),
        _ => row.DeviceName,
    };

    public static string CommandLabel(JoystickCommand command) => command switch
    {
        JoystickCommand.FireMissile => "Fire missile",
        JoystickCommand.Booster => "Afterburner",
        JoystickCommand.StrafeLeft => "Strafe left",
        JoystickCommand.StrafeRight => "Strafe right",
        JoystickCommand.StrafeUp => "Strafe up",
        JoystickCommand.StrafeDown => "Strafe down",
        JoystickCommand.DropChaff => "Drop chaff",
        JoystickCommand.ViewRecenter => "Recenter VR view",
        JoystickCommand.Target => "Next target",
        JoystickCommand.TargetCenter => "Target ahead",
        JoystickCommand.TargetNothing => "Clear target",
        JoystickCommand.TargetHostile => "Target attacker",
        JoystickCommand.ToggleAutopilot => "Autopilot",
        JoystickCommand.TargetEnemy => "Next enemy",
        JoystickCommand.TargetEnemyNearest => "Nearest enemy",
        JoystickCommand.TargetEnemyPrev => "Previous enemy",
        JoystickCommand.TargetFriendly => "Next friendly",
        JoystickCommand.TargetFriendlyNearest => "Nearest friendly",
        JoystickCommand.TargetFriendlyPrev => "Previous friendly",
        JoystickCommand.TargetEnemyBaseNearest => "Nearest enemy base",
        JoystickCommand.TargetFriendlyBaseNearest => "Nearest friendly base",
        JoystickCommand.TargetWarpNearest => "Nearest aleph",
        JoystickCommand.VrSnapLeft => "Turn VR view left",
        JoystickCommand.VrSnapRight => "Turn VR view right",
        _ => command.ToString(),
    };

    // ── browsing ─────────────────────────────────────────────────────────────

    public void Move(int step)
    {
        if (Phase != JoystickPagePhase.Browse) return;
        int at = Enumerable.Range(0, Rows.Count).First(i => Rows[i] == Selected);
        Selected = Rows[Math.Clamp(at + step, 0, Rows.Count - 1)];
        Message = "";
    }

    /// <summary>Wait for an input for the row. <paramref name="add"/> keeps the row's present
    /// inputs, for a command on two buttons; an axis role has one axis.</summary>
    public void Bind(bool add = false)
    {
        if (Phase != JoystickPagePhase.Browse) return;
        if (Selected.IsDevice) { Message = "Pick an axis or a command below to bind it."; return; }
        if (Devices.Count == 0) { Message = NoDevices; return; }
        _adding = add && Selected.Command is not null;
        _starts.Clear();
        foreach (var d in Devices) _starts[(d.Index, d.Name)] = StartOf(d);
        Phase = JoystickPagePhase.Capture;
        Message = Selected.Role switch
        {
            JoystickRole.Yaw => "Move the control all the way to the RIGHT, to turn right.",
            JoystickRole.Pitch => "PULL the control all the way back, for nose up.",
            JoystickRole.Roll => "Move the control all the way to the RIGHT, to roll right.",
            JoystickRole.Throttle => "Push the throttle from low to FULL.",
            _ when Opposite(Selected.Command!.Value) is not null =>
                $"Press a button or a hat direction, or push a small stick, for {RowLabel(Selected)}.",
            _ => $"Press a button or a hat direction for {RowLabel(Selected)}.",
        };
    }

    public void ToggleInvert() => EditAxis(a => a with { Invert = !a.Invert });

    public void ChangeDeadZone(int steps) => EditAxis(a => a with
    {
        DeadZone = Math.Clamp(MathF.Round(a.DeadZone + steps * DeadZoneStep, 2), 0f, JoystickAxisBinding.MaxDeadZone),
    });

    private void EditAxis(Func<JoystickAxisBinding, JoystickAxisBinding> change)
    {
        if (Phase != JoystickPagePhase.Browse || Selected.Role is not { } role) return;
        bool any = false;
        foreach (var (_, name) in Named())
        {
            var b = BindingsOf(name);
            if (b.Axes.All(a => a.Role != role)) continue;
            any = true;
            Edit(name, b with { Axes = b.Axes.Select(a => a.Role == role ? change(a) : a).ToList() });
        }
        Message = any ? "" : "Bind an axis to this row first (Enter).";
    }

    /// <summary>Remove the row's inputs.</summary>
    public void Clear()
    {
        if (Phase != JoystickPagePhase.Browse || Selected.IsDevice) return;
        if (BindingLabel(Selected).Length == 0) { Message = "Nothing is bound here."; return; }
        _adding = false;
        Take(new Input(""));
    }

    /// <summary>Reset the selected device, or every connected one from another row.</summary>
    public void RequestReset()
    {
        if (Phase != JoystickPagePhase.Browse) return;
        if (!Named().Any()) { Message = NoDevices; return; }
        Phase = JoystickPagePhase.ConfirmReset;
        Message = $"Reset {(Selected.IsDevice ? $"\"{Selected.DeviceName}\"" : "every connected device")} to the built-in profile?";
    }

    // ── capture ──────────────────────────────────────────────────────────────

    private static Start StartOf(in JoystickDeviceSample d)
    {
        var axes = d.Axes;
        return new Start
        {
            Axes = Enumerable.Range(0, axes.Count).Select(i => JoystickBindingResolver.Normalize(axes, i, false)).ToArray(),
            Released = d.Buttons.Select(pressed => !pressed).ToArray(),
            Rest = d.Hats?.ToArray() ?? [],
            HatHeld = (d.Hats ?? []).Select(_ => new double[JoystickHatButtons.DirectionCount]).ToArray(),
        };
    }

    /// <summary>The input the player used since capture began. What was already held then is
    /// the device's rest state and does not count, the same rule flying uses.</summary>
    private Input? Moved(double seconds)
    {
        foreach (var d in Devices)
        {
            if (string.IsNullOrWhiteSpace(d.Name)) continue;
            if (!_starts.TryGetValue((d.Index, d.Name), out var start) || start.Axes.Length != d.Axes.Count
                || start.Released.Length != d.Buttons.Count || start.Rest.Length != (d.Hats?.Count ?? 0))
            {
                _starts[(d.Index, d.Name)] = StartOf(d);   // plugged in just now
                continue;
            }
            if ((Selected.Role is not null || Opposite(Selected.Command!.Value) is not null)
                && MovedAxis(d, start) is { } axis) return axis;
            if (Selected.Role is not null) continue;
            for (int i = 0; i < start.Released.Length; i++)
                if (!d.Buttons[i]) start.Released[i] = true;
                else if (start.Released[i]) return new Input(d.Name, Button: i);
            for (int h = 0; h < start.Rest.Length; h++)
                if (MovedHat(d.Hats![h], start, h, seconds) is { } direction)
                    return new Input(d.Name, Hat: h, Direction: direction);
        }
        return null;
    }

    private Input? MovedAxis(in JoystickDeviceSample d, Start start)
    {
        int axis = -1;
        float most = AxisCaptureTravel;
        for (int i = 0; i < start.Axes.Length; i++)
        {
            float moved = JoystickBindingResolver.Normalize(d.Axes, i, false) - start.Axes[i];
            if (MathF.Abs(moved) <= MathF.Abs(most)) continue;
            axis = i;
            most = moved;
        }
        if (axis < 0) return null;
        // The prompt asks for the direction that reads positive (right, back, full), so an
        // axis that went the other way is one the device sends inverted.
        if (Selected.Command is not { } command) return new Input(d.Name, Axis: axis, Invert: most < 0f);
        var other = Opposite(command)!.Value;
        return new Input(d.Name, Axis: axis, Pair: most < 0f ? new(axis, command, other) : new(axis, other, command));
    }

    private static JoystickHatDirection? MovedHat(JoystickHatDirection now, Start start, int hat, double seconds)
    {
        var held = start.HatHeld[hat];
        if (now != start.Rest[hat] && now != JoystickHatDirection.Centered)
        {
            held[(int)now] += seconds;
            return held[(int)now] >= HatSettleSeconds ? now : null;
        }
        if (now != JoystickHatDirection.Centered) return null;
        start.Rest[hat] = now;   // let go, so the direction it rested in can be pressed now
        double most = held.Max();
        return most > 0d ? (JoystickHatDirection)Array.IndexOf(held, most) : null;
    }

    /// <summary>The thruster on the other side, for the commands a small stick can drive in
    /// both directions (<see cref="JoystickAxisCommandBinding"/>).</summary>
    private static JoystickCommand? Opposite(JoystickCommand command) => command switch
    {
        JoystickCommand.StrafeLeft => JoystickCommand.StrafeRight,
        JoystickCommand.StrafeRight => JoystickCommand.StrafeLeft,
        JoystickCommand.StrafeUp => JoystickCommand.StrafeDown,
        JoystickCommand.StrafeDown => JoystickCommand.StrafeUp,
        _ => null,
    };

    // ── binding ──────────────────────────────────────────────────────────────

    /// <summary>Bind the input to the selected row, or ask first when something else would
    /// lose a binding.</summary>
    private void Take(Input input)
    {
        var lost = new List<string>();
        if (!input.Clears)
        {
            var b = BindingsOf(input.Device);
            lost.AddRange(b.Axes.Where(a => input.IsAxis(a.Axis) && a.Role != Selected.Role).Select(a => a.Role.ToString()));
            lost.AddRange(b.Buttons.Where(x => input.Is(x) && x.Command != Selected.Command)
                .Select(x => CommandLabel(x.Command)));
            lost.AddRange((b.Hats ?? []).Where(x => input.Is(x) && x.Command != Selected.Command)
                .Select(x => CommandLabel(x.Command)));
            lost.AddRange((b.AxisCommands ?? []).Where(c => input.IsAxis(c.Axis) && !IsMine(c))
                .SelectMany(c => new[] { CommandLabel(c.Negative), CommandLabel(c.Positive) }));
        }
        string question = lost.Count > 0
            ? $"{input.Label} is already used for {string.Join(" and ", lost.Distinct())}."
            : "";
        // A small stick drives two commands with one entry, so losing one loses both. A pair
        // that is being bound again brings its other side back with it.
        var pairs = _adding || input.Pair is not null ? [] : Named().SelectMany(d => BindingsOf(d.Name).AxisCommands ?? []).Where(IsMine)
            .Select(c => $"axis {c.Axis} also drives {CommandLabel(c.Negative == Selected.Command ? c.Positive : c.Negative)}").ToList();
        if (pairs.Count > 0) question += (question.Length > 0 ? " " : "") + $"Its {string.Join(" and ", pairs)}, which goes too.";
        if (question.Length == 0) { Apply(input, keepBoth: false); return; }
        _pending = input;
        Phase = JoystickPagePhase.Conflict;
        Message = char.ToUpperInvariant(question[0]) + question[1..];
    }

    private bool IsMine(JoystickAxisCommandBinding c) => c.Negative == Selected.Command || c.Positive == Selected.Command;

    private void Apply(Input input, bool keepBoth)
    {
        float deadZone = JoystickFlightController.DeadZone;
        foreach (var (_, name) in Named())
        {
            var b = BindingsOf(name);
            if (b.Axes.FirstOrDefault(a => a.Role == Selected.Role) is { } old) deadZone = old.DeadZone;
            var axes = b.Axes.Where(a => a.Role != Selected.Role).ToList();
            var buttons = b.Buttons.Where(x => _adding || x.Command != Selected.Command).ToList();
            var hats = (b.Hats ?? []).Where(x => _adding || x.Command != Selected.Command).ToList();
            var pairs = (b.AxisCommands ?? []).Where(c => _adding || keepBoth || !IsMine(c)).ToList();
            if (name == input.Device)
            {
                if (!keepBoth)
                {
                    axes.RemoveAll(a => input.IsAxis(a.Axis));
                    buttons.RemoveAll(input.Is);
                    hats.RemoveAll(input.Is);
                    pairs.RemoveAll(c => input.IsAxis(c.Axis));
                }
                if (input.Pair is { } pair) { pairs.Remove(pair); pairs.Add(pair); }
                else if (Selected.Role is { } role) axes.Add(new(role, input.Axis, input.Invert, deadZone));
                else if (Selected.Command is { } command)
                {
                    if (input.Button >= 0 && !buttons.Contains(new(command, input.Button))) buttons.Add(new(command, input.Button));
                    if (input.Hat >= 0 && !hats.Contains(new(input.Hat, input.Direction, command)))
                        hats.Add(new(input.Hat, input.Direction, command));
                }
            }
            Edit(name, b with { Axes = axes, Buttons = buttons, Hats = hats, AxisCommands = pairs });
        }
        // The dead zone of a role that moves to another device is only known now.
        if (Selected.Role is { } moved && !input.Clears)
        {
            var b = BindingsOf(input.Device);
            Edit(input.Device, b with { Axes = b.Axes.Select(a => a.Role == moved ? a with { DeadZone = deadZone } : a).ToList() });
        }
        Back(input.Clears ? $"{RowLabel(Selected)} has no input now. Space = save"
            : $"{RowLabel(Selected)} is on {input.Label} of \"{input.Device}\". Space = save");
    }

    private void Edit(string device, JoystickDeviceProfile bindings)
    {
        if (JoystickBindingStore.SameBindings(BindingsOf(device), bindings)) return;
        _edited[device] = bindings;
        _reset.Remove(device);
    }

    private void Back(string message)
    {
        Phase = JoystickPagePhase.Browse;
        _pending = null;
        Message = message;
    }

    // ── answers, saving, leaving ─────────────────────────────────────────────

    /// <summary>Use the input for both, at a conflict.</summary>
    public void KeepBoth()
    {
        if (CanKeepBoth) Apply(_pending!, keepBoth: true);
    }

    public void Answer(bool yes)
    {
        switch (Phase)
        {
            case JoystickPagePhase.Conflict when yes: Apply(_pending!, keepBoth: false); break;
            case JoystickPagePhase.Conflict: Back("Cancelled. Nothing changed."); break;
            case JoystickPagePhase.ConfirmReset when yes:
                foreach (var name in Selected.IsDevice ? [Selected.DeviceName] : Named().Select(d => d.Name).ToList())
                {
                    _edited.Remove(name);
                    if (!string.IsNullOrWhiteSpace(name)) _reset.Add(name);
                }
                Back("Reset. Space = save");
                break;
            case JoystickPagePhase.ConfirmReset: Back("Reset cancelled."); break;
            case JoystickPagePhase.ConfirmReplace when yes: Save(replaceBroken: true); break;
            case JoystickPagePhase.ConfirmReplace: Back("Not saved. Your file was not touched."); break;
            case JoystickPagePhase.ConfirmDiscard when yes: Phase = JoystickPagePhase.Closed; break;
            case JoystickPagePhase.ConfirmDiscard: Back(""); break;
        }
    }

    public void Escape()
    {
        if (Phase == JoystickPagePhase.Capture) Back("Cancelled. Nothing changed.");
        else if (Phase != JoystickPagePhase.Browse) Answer(false);
        else if (!Changed) Phase = JoystickPagePhase.Closed;
        else
        {
            Phase = JoystickPagePhase.ConfirmDiscard;
            Message = "Leave without saving your changes?";
        }
    }

    public void Save()
    {
        if (Phase != JoystickPagePhase.Browse) return;
        if (Changed) Save(replaceBroken: false);
        else Message = "Nothing to save.";
    }

    private void Save(bool replaceBroken)
    {
        var result = _store.Save(new(_edited, _reset, Devices, _live()), replaceBroken);
        switch (result.Outcome)
        {
            case JoystickSaveOutcome.Saved:
                _edited.Clear();
                _reset.Clear();
                FileError = null;
                _saved(result.Profiles);
                _bound = _live().Bind(Devices);
                Back($"Saved to {JoystickBindingFile.FileName}."
                    + (result.BackedUp ? $" The old file is kept as {JoystickBindingFile.FileName}.bak." : ""));
                break;
            case JoystickSaveOutcome.Broken:
                FileError = result.Reason;
                Phase = JoystickPagePhase.ConfirmReplace;
                Message = $"{JoystickBindingFile.FileName} is broken. Replace it? The broken file is kept as {JoystickBindingFile.FileName}.bak.";
                break;
            default:
                Back($"NOT SAVED: {result.Reason}");
                break;
        }
    }
}
