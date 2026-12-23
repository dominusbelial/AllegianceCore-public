using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Allegiance.ClientCore.MonoGame.Flight;

/// <summary>A flight axis role a joystick axis can feed (native's
/// <c>numericValuesNew</c> outputs 0-3, <c>WinTrek.cpp:10822-10843</c>).</summary>
public enum JoystickRole { Yaw, Pitch, Roll, Throttle }

/// <summary>A flight command a joystick button (or an axis past a threshold) can
/// drive. Native's <c>buttonCommandMap</c> binds joystick buttons to TK commands
/// (<c>trekinput.cpp:675-730</c>): TK_FireWeapon (55), TK_FireMissile (56),
/// TK_FireBooster, the four side thrusters TK_ThrustLeft/Right/Up/Down, TK_Ripcord
/// and TK_DropChaff. Of these flight commands, <see cref="Ripcord"/> and
/// <see cref="DropChaff"/> act once per press, like their keys; the others are held.
/// <para>The commands from <see cref="Target"/> on are named exactly like the key
/// actions they press (<c>InputActionCatalog</c>), act once per press like those keys,
/// and are read through <see cref="JoystickKeyActions"/>.</para></summary>
public enum JoystickCommand
{
    Fire, FireMissile, Booster, StrafeLeft, StrafeRight, StrafeUp, StrafeDown, Ripcord, DropChaff, ViewRecenter,
    Target, TargetCenter, TargetNothing, TargetHostile, ToggleAutopilot,
    TargetEnemy, TargetEnemyNearest, TargetEnemyPrev,
    TargetFriendly, TargetFriendlyNearest, TargetFriendlyPrev,
    TargetEnemyBaseNearest, TargetFriendlyBaseNearest, TargetWarpNearest,
    VrSnapLeft, VrSnapRight,
}

/// <summary>The joystick commands that stand for a key action of the same name.</summary>
public static class JoystickKeyActions
{
    private static readonly Dictionary<string, JoystickCommand> ByAction = Build();

    /// <summary>The key action names a joystick command can press.</summary>
    public static IReadOnlyCollection<string> Names => ByAction.Keys;

    public static bool TryGet(string action, out JoystickCommand command) => ByAction.TryGetValue(action, out command);

    private static Dictionary<string, JoystickCommand> Build()
    {
        var map = new Dictionary<string, JoystickCommand>(StringComparer.Ordinal);
        foreach (var command in Enum.GetValues<JoystickCommand>())
            if (command >= JoystickCommand.Target) map[command.ToString()] = command;
        return map;
    }
}

/// <summary>One axis binding inside a <see cref="JoystickDeviceProfile"/>.
/// <paramref name="DeadZone"/> is this axis's own dead zone, a fraction of full travel
/// (<c>deadZone</c> in <c>joystick.json</c>, optional). Native has one dead zone for every
/// axis, 0.04, 0.1 or 0.3 (<c>WinTrek.cpp:93-98</c>); the default is native's 0.1. On the
/// throttle it is how far the lever must move before it takes over from the keys
/// (<c>WinTrek.cpp:10866</c>).</summary>
public sealed record JoystickAxisBinding(
    JoystickRole Role, int Axis, bool Invert = false, float DeadZone = JoystickFlightController.DeadZone)
{
    /// <summary>The largest dead zone a binding may have; at 1 the axis would do nothing.</summary>
    public const float MaxDeadZone = 0.9f;
}

/// <summary>The dead zone of each role for one frame, from the binding that feeds it.</summary>
public readonly record struct JoystickDeadZones(float Yaw, float Pitch, float Roll, float Throttle)
{
    public static JoystickDeadZones Default { get; } = new(JoystickFlightController.DeadZone,
        JoystickFlightController.DeadZone, JoystickFlightController.DeadZone, JoystickFlightController.DeadZone);
}

/// <summary>One button binding inside a <see cref="JoystickDeviceProfile"/>.</summary>
public sealed record JoystickButtonBinding(JoystickCommand Command, int Button);

/// <summary>
/// One position a hat (POV switch) reports: its eight directions and centre. Each
/// position of each hat is a virtual button, named <c>hat0_up</c>, <c>hat0_upright</c>,
/// … <c>hat0_center</c> (<see cref="JoystickHatButtons.Name"/>). Native has the same
/// idea — it calls these "Hat as Buttons" inputs (<c>WinTrek/trekinput.cpp:1101-1102</c>)
/// and binds them with a negative button index in an input map's buttonCommandMap
/// (<c>trekinput.cpp:696-701</c>) — but it keeps only four (forward, right, backward,
/// left, <c>trekinput.cpp:1849-1852</c>) because it reads the hat as one scalar axis
/// (<c>trekinput.cpp:976-1002</c>). This port reads the position the device reports,
/// so it can name all eight plus centre.
/// </summary>
public enum JoystickHatDirection { Centered, Up, UpRight, Right, DownRight, Down, DownLeft, Left, UpLeft }

/// <summary>The virtual buttons a hat's positions are read as, and the position a hat's
/// four cardinal bits mean.</summary>
public static class JoystickHatButtons
{
    /// <summary>Positions per hat: the eight directions plus centre.</summary>
    public const int DirectionCount = 9;

    /// <summary>The virtual button name of one hat position: <c>hat0_up</c>,
    /// <c>hat1_downleft</c>, <c>hat0_center</c>. Used in error messages and the game log;
    /// a binding names the hat and the position separately (see
    /// <see cref="JoystickHatBinding"/>).</summary>
    public static string Name(int hat, JoystickHatDirection direction) => "hat" + hat + "_" + Suffix(direction);

    /// <summary>The <c>hat0_</c> suffix of a position.</summary>
    public static string Suffix(JoystickHatDirection direction) => direction switch
    {
        JoystickHatDirection.Up => "up",
        JoystickHatDirection.UpRight => "upright",
        JoystickHatDirection.Right => "right",
        JoystickHatDirection.DownRight => "downright",
        JoystickHatDirection.Down => "down",
        JoystickHatDirection.DownLeft => "downleft",
        JoystickHatDirection.Left => "left",
        JoystickHatDirection.UpLeft => "upleft",
        _ => "center",
    };

    /// <summary>
    /// The position a hat's four cardinal bits mean. A real hat reports ONE position at a
    /// time, and SDL encodes a diagonal as the two cardinal bits of that one position
    /// (<c>SDL_JoystickGetHat</c>'s <c>SDL_HAT_UP|SDL_HAT_RIGHT</c>), so up+right is the
    /// up-right position, not "up and right at once". Opposite bits together (up+down, or
    /// left+right) cannot come from a real hat; they read as centre, so a faulty report
    /// never holds a real direction.
    /// </summary>
    public static JoystickHatDirection FromCardinals(bool up, bool right, bool down, bool left)
    {
        if (up && down || left && right) return JoystickHatDirection.Centered;
        if (up) return right ? JoystickHatDirection.UpRight : left ? JoystickHatDirection.UpLeft : JoystickHatDirection.Up;
        if (down) return right ? JoystickHatDirection.DownRight : left ? JoystickHatDirection.DownLeft : JoystickHatDirection.Down;
        if (right) return JoystickHatDirection.Right;
        if (left) return JoystickHatDirection.Left;
        return JoystickHatDirection.Centered;
    }
}

/// <summary>One hat-position binding inside a <see cref="JoystickDeviceProfile"/>: the hat
/// position is a virtual button, bound to a command exactly like
/// <see cref="JoystickButtonBinding"/> binds a physical button — same press/release
/// semantics, rest-state rule and reconnect behaviour.</summary>
public sealed record JoystickHatBinding(int Hat, JoystickHatDirection Direction, JoystickCommand Command);

/// <summary>An axis read as two buttons: <paramref name="Negative"/> is held while the
/// axis is past <paramref name="Threshold"/> (a fraction of full deflection) on its
/// negative side, <paramref name="Positive"/> on its positive side. Allegiance's side
/// thrusters are on/off, so this is how an analog thumb stick drives them.</summary>
public sealed record JoystickAxisCommandBinding(
    int Axis, JoystickCommand Negative, JoystickCommand Positive, float Threshold = JoystickAxisCommandBinding.DefaultThreshold)
{
    public const float DefaultThreshold = 0.5f;
}

/// <summary>
/// The bindings for one physical device, chosen by a case-insensitive substring of
/// the device's name (MonoGame <c>JoystickCapabilities.DisplayName</c>). A device is
/// matched by name, never by its SDL index, because the index can change between
/// runs and a split HOTAS is two or more devices (native bound each axis and command
/// to a (joystick, input) pair, <c>trekinput.cpp:675-800</c>).
/// </summary>
public sealed record JoystickDeviceProfile(
    string Match,
    IReadOnlyList<JoystickAxisBinding> Axes,
    IReadOnlyList<JoystickButtonBinding> Buttons,
    IReadOnlyList<JoystickAxisCommandBinding>? AxisCommands = null,
    IReadOnlyList<JoystickHatBinding>? Hats = null)
{
    public bool Matches(string deviceName) =>
        Match.Length > 0 && deviceName.Contains(Match, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One connected device's raw sample for a frame. <paramref name="Hats"/> is one
/// reported position per hat, in the device's hat order; null when the platform reports no
/// hats (an old sample, or a device with none).</summary>
public readonly record struct JoystickDeviceSample(
    int Index,
    string Name,
    IReadOnlyList<int> Axes,
    IReadOnlyList<bool> Buttons,
    IReadOnlyList<JoystickHatDirection>? Hats = null);

/// <summary>The bound result of one frame: the role axes (feeding
/// <see cref="JoystickFlightController.Update"/>), whether any device binds the
/// throttle role, the held commands, and whether any device can turn the ship and fire its
/// guns (what an instruction may tell the player to use, MA-008).</summary>
public readonly record struct JoystickBindingFrame(bool AnyBound, JoystickAxes Axes, bool ThrottleBound, int HeldMask,
    bool SteeringBound = false, bool FireBound = false)
{
    /// <summary>The dead zone of each role's binding.</summary>
    public JoystickDeadZones DeadZones { get; init; } = JoystickDeadZones.Default;

    public bool Holds(JoystickCommand command) => (HeldMask & (1 << (int)command)) != 0;
    public bool Fire => Holds(JoystickCommand.Fire);
    public bool FireMissile => Holds(JoystickCommand.FireMissile);
    public bool Booster => Holds(JoystickCommand.Booster);
    public bool StrafeLeft => Holds(JoystickCommand.StrafeLeft);
    public bool StrafeRight => Holds(JoystickCommand.StrafeRight);
    public bool StrafeUp => Holds(JoystickCommand.StrafeUp);
    public bool StrafeDown => Holds(JoystickCommand.StrafeDown);
    public bool Ripcord => Holds(JoystickCommand.Ripcord);
    public bool DropChaff => Holds(JoystickCommand.DropChaff);

    /// <summary>True while a joystick command named <paramref name="action"/> is held.</summary>
    public bool HoldsAction(string action) => JoystickKeyActions.TryGet(action, out var command) && Holds(command);
}

/// <summary>
/// Resolves the connected devices against the device profiles and produces one
/// frame of role axes and commands. Pure (no MonoGame type), so the whole split-HOTAS
/// path is testable with synthetic samples.
/// <para><b>Order.</b> The player's profiles are tried before the built-in ones, and
/// for each device the first matching profile wins. When two devices bind the same
/// role or command, the device with the lower SDL index wins the axis, and a command
/// is held when any device holds it.</para>
/// <para><b>Fallback.</b> When no connected device matches any profile, and none has
/// matched since the resolver was made, the first connected device is read with
/// <see cref="Legacy"/>, the port's layout before per-device bindings
/// (<see cref="JoystickAxisLayout.DjiFpvRc3"/>, fire on button 1, booster on button 2),
/// so a setup that worked before still works. A device that matches no profile while
/// another device does, or after one has, is ignored (racing pedals left connected when
/// the stick is unplugged, a second pad) rather than read as a stick or a throttle.</para>
/// <para><b>Held at start.</b> A button counts as pressed only after it has been seen
/// released since its device appeared: switches latched on at start (throttle mode
/// switches, a hat some sticks report as held while idle) are their rest state, not a
/// press. The rule is applied per hat position too, so a hat that reports up at rest holds
/// nothing until it has left up once. A device that goes away forgets this state, so a
/// reconnect starts again.</para>
/// <para><b>Hats.</b> Each position of a hat is a virtual button
/// (<see cref="JoystickHatButtons.Name"/>), bound to a command exactly like a physical
/// button (<see cref="JoystickHatBinding"/>). A hat reports one position at a time, so a
/// diagonal holds only its own position: <c>hat0_upright</c> does not also hold
/// <c>hat0_up</c> and <c>hat0_right</c>. Native's hat likewise sets exactly one of its
/// four direction buttons per frame (<c>trekinput.cpp:987-1001</c>); it has no diagonal
/// position because it reads the hat as one scalar axis, and folds a diagonal onto the
/// nearest cardinal (up-right reads as up, down-right as right, down-left as down,
/// up-left as left; <c>trekinput.cpp:991-1001</c>). A player who wants that fold here
/// binds the diagonal position to the same command as the cardinal.</para>
/// </summary>
public sealed class JoystickBindingResolver
{
    /// <summary>The port's layout before per-device bindings, used for the fallback.</summary>
    public static JoystickDeviceProfile Legacy { get; } = new(
        "",
        [
            new(JoystickRole.Yaw, JoystickAxisLayout.DjiFpvRc3.YawAxis, JoystickAxisLayout.DjiFpvRc3.InvertYaw),
            new(JoystickRole.Pitch, JoystickAxisLayout.DjiFpvRc3.PitchAxis, JoystickAxisLayout.DjiFpvRc3.InvertPitch),
            new(JoystickRole.Roll, JoystickAxisLayout.DjiFpvRc3.RollAxis, JoystickAxisLayout.DjiFpvRc3.InvertRoll),
            new(JoystickRole.Throttle, JoystickAxisLayout.DjiFpvRc3.ThrottleAxis, JoystickAxisLayout.DjiFpvRc3.InvertThrottle),
        ],
        [
            new(JoystickCommand.Fire, JoystickFlightController.FireButton),
            new(JoystickCommand.Booster, JoystickFlightController.BoosterButton),
        ]);

    /// <summary>
    /// Built-in profiles for devices read out on real hardware. The stick follows
    /// native's role order (X yaw, Y pitch, the third value, a twist, roll) and fires
    /// on button 0 like native's TK_FireWeapon default (<c>defaultinputmap.mdl</c>
    /// buttonCommandMap). Native's button 1 = TK_FireMissile is not taken: on this
    /// stick button 1 is the trigger's second stage, which ragesaq does not want as
    /// missile fire. The three thumb face buttons, left to right (buttons 3, 4 and 5),
    /// are missiles, chaff and ripcord (ragesaq's choice). The throttle device feeds the
    /// throttle role as the device sends it: ragesaq's Virpil configurator already inverts
    /// the levers, so idle reads the minimum. A throttle at Virpil's own direction needs
    /// <c>"invert": true</c> in <c>joystick.json</c>, as native negates its throttle
    /// (<c>WinTrek.cpp:10842</c>). Its index-finger thumb stick drives the side
    /// thrusters (ragesaq's choice; native gives the thrusters keys only).
    /// </summary>
    public static IReadOnlyList<JoystickDeviceProfile> BuiltIn { get; } =
    [
        // VKB-Sim Gunfighter (Modern Combat Pro Twist): axis 0 X, 1 Y, 2 twist; buttons
        // 0 and 1 are the trigger's two stages; the second stage is left unbound.
        // Buttons 3, 4 and 5 are the thumb face buttons, left to right.
        new("VKB-Sim Gunfighter",
            [new(JoystickRole.Yaw, 0), new(JoystickRole.Pitch, 1), new(JoystickRole.Roll, 2)],
            [
                new(JoystickCommand.Fire, 0),
                new(JoystickCommand.FireMissile, 3),
                new(JoystickCommand.DropChaff, 4),
                new(JoystickCommand.Ripcord, 5),
            ]),
        // Virpil MT-50CM2 (SDL name "LEFT VPC Throttle MT-50CM2"): axis 3 is the left
        // lever, set in the Virpil configurator to read -32767 at idle and +32767 at
        // full; it is full already at the afterburner detent, and past the detent the
        // configurator holds logical button 76 (75 here) for the afterburner. Axes 0 and 1
        // are the index-finger thumb stick: left/right and up/down thrust. The grip's
        // targeting controls, by Virpil's diagram numbers: push buttons 15, 16 and 21,
        // and the 5-way castle switches 20 (enemies) and 19 (friendlies and navigation),
        // each read as up, right, down, left and centre.
        new("VPC Throttle",
            [new(JoystickRole.Throttle, 3)],
            [
                new(JoystickCommand.Booster, 75),                   // past the afterburner detent
                new(JoystickCommand.TargetNothing, 32),             // 15
                new(JoystickCommand.TargetCenter, 20),              // 16
                new(JoystickCommand.ToggleAutopilot, 31),           // 21
                new(JoystickCommand.TargetEnemy, 29),               // 20 up
                new(JoystickCommand.Target, 30),                    // 20 right
                new(JoystickCommand.TargetEnemyPrev, 27),           // 20 down
                new(JoystickCommand.TargetHostile, 28),             // 20 left
                new(JoystickCommand.TargetEnemyNearest, 26),        // 20 centre
                new(JoystickCommand.TargetFriendly, 24),            // 19 up
                new(JoystickCommand.TargetWarpNearest, 25),         // 19 right
                new(JoystickCommand.TargetFriendlyPrev, 22),        // 19 down
                new(JoystickCommand.TargetFriendlyBaseNearest, 23), // 19 left
                new(JoystickCommand.TargetFriendlyNearest, 21),     // 19 centre
                new(JoystickCommand.ViewRecenter, 42),              // logical 43 in VPC (ragesaq, 2026-11-25)
            ],
            [
                new(0, JoystickCommand.StrafeLeft, JoystickCommand.StrafeRight),
                new(1, JoystickCommand.StrafeUp, JoystickCommand.StrafeDown),
            ]),
    ];

    /// <summary>The built-in profile of a device, or null when it has none.</summary>
    public static JoystickDeviceProfile? BuiltInFor(string deviceName)
    {
        foreach (var p in BuiltIn)
            if (p.Matches(deviceName)) return p;
        return null;
    }

    private readonly IReadOnlyList<JoystickDeviceProfile> _profiles;
    private readonly Dictionary<string, ArmState> _armed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenThisFrame = new(StringComparer.Ordinal);
    private readonly HashSet<string> _everMatched = new(StringComparer.Ordinal);

    /// <summary>One device's held-at-start state: a flag per button, and a flag per hat
    /// position (its index = hat × <see cref="JoystickHatButtons.DirectionCount"/> +
    /// direction).</summary>
    private sealed class ArmState
    {
        public bool[] Buttons = [];
        public bool[] Hats = [];
    }

    public JoystickBindingResolver(IReadOnlyList<JoystickDeviceProfile>? userProfiles = null)
    {
        var all = new List<JoystickDeviceProfile>();
        if (userProfiles is not null) all.AddRange(userProfiles);
        all.AddRange(BuiltIn);
        _profiles = all;
    }

    /// <summary>The profile a device name resolves to, or null when none matches.</summary>
    public JoystickDeviceProfile? ProfileFor(string deviceName)
    {
        foreach (var p in _profiles)
            if (p.Matches(deviceName)) return p;
        return null;
    }

    /// <summary>Whether <see cref="Legacy"/> may still be used: no profile has matched
    /// a device since this resolver was made.</summary>
    public bool LegacyAllowed => _everMatched.Count == 0;

    /// <summary>A resolver for new player profiles that remembers which devices a profile
    /// has fed, so pedals left connected still do not become a stick after a save.</summary>
    public JoystickBindingResolver WithProfiles(IReadOnlyList<JoystickDeviceProfile> userProfiles)
    {
        var next = new JoystickBindingResolver(userProfiles);
        foreach (var name in _everMatched)
            if (next.ProfileFor(name) is not null) next._everMatched.Add(name);
        return next;
    }

    /// <summary>The devices that feed the game this frame, each with its profile. Changes
    /// nothing, so the binding page can ask it too.</summary>
    public List<(JoystickDeviceSample Sample, JoystickDeviceProfile Profile)> Bind(
        IReadOnlyList<JoystickDeviceSample> devices)
    {
        var bound = new List<(JoystickDeviceSample, JoystickDeviceProfile)>();
        foreach (var d in devices)
            if (ProfileFor(d.Name) is { } p) bound.Add((d, p));
        if (bound.Count == 0 && devices.Count > 0 && LegacyAllowed)
            bound.Add((devices[0], Legacy));
        return bound;
    }

    /// <summary>Forget every device's armed state, so a button held now counts only
    /// after it is released once. Called on entering flight, like the key latches'
    /// prime, so a button held through launch does not act on the first frame.</summary>
    public void Disarm() => _armed.Clear();

    /// <summary>Resolve one frame. <paramref name="devices"/> are the connected devices
    /// in SDL index order.</summary>
    public JoystickBindingFrame Resolve(IReadOnlyList<JoystickDeviceSample> devices)
    {
        var bound = Bind(devices);
        foreach (var (s, p) in bound)
            if (!ReferenceEquals(p, Legacy)) _everMatched.Add(s.Name);

        _seenThisFrame.Clear();
        float? yaw = null, pitch = null, roll = null, throttle = null;
        var zones = JoystickDeadZones.Default;
        int held = 0;
        bool fire = false;
        foreach (var (s, p) in bound)
        {
            fire |= p.Buttons.Any(b => b.Command == JoystickCommand.Fire)
                || p.Hats?.Any(h => h.Command == JoystickCommand.Fire) == true
                || p.AxisCommands?.Any(c => c.Negative == JoystickCommand.Fire || c.Positive == JoystickCommand.Fire) == true;
            foreach (var a in p.Axes)
            {
                float v = Normalize(s.Axes, a.Axis, a.Invert);
                switch (a.Role)
                {
                    case JoystickRole.Yaw when yaw is null: yaw = v; zones = zones with { Yaw = a.DeadZone }; break;
                    case JoystickRole.Pitch when pitch is null: pitch = v; zones = zones with { Pitch = a.DeadZone }; break;
                    case JoystickRole.Roll when roll is null: roll = v; zones = zones with { Roll = a.DeadZone }; break;
                    case JoystickRole.Throttle when throttle is null: throttle = v; zones = zones with { Throttle = a.DeadZone }; break;
                }
            }

            if (p.AxisCommands is { } axisCommands)
                foreach (var c in axisCommands)
                {
                    float v = Normalize(s.Axes, c.Axis, false);
                    if (v <= -c.Threshold) held |= 1 << (int)c.Negative;
                    else if (v >= c.Threshold) held |= 1 << (int)c.Positive;
                }

            var arm = Armed(s);
            foreach (var b in p.Buttons)
                if (IsPressed(s, b.Button, arm.Buttons)) held |= 1 << (int)b.Command;
            if (p.Hats is { Count: > 0 } hatBindings && s.Hats is { } hatPositions)
                foreach (var h in hatBindings)
                    if (IsHatHeld(hatPositions, h, arm.Hats)) held |= 1 << (int)h.Command;
        }

        // A device that has gone away forgets its button state, so a reconnect
        // starts from its own rest state again.
        List<string>? gone = null;
        foreach (var key in _armed.Keys)
            if (!_seenThisFrame.Contains(key)) (gone ??= new()).Add(key);
        if (gone is not null)
            foreach (var key in gone) _armed.Remove(key);

        return new JoystickBindingFrame(
            bound.Count > 0,
            new JoystickAxes(yaw ?? 0f, pitch ?? 0f, roll ?? 0f, throttle ?? 0f),
            throttle.HasValue,
            held,
            SteeringBound: yaw.HasValue && pitch.HasValue,
            FireBound: fire) { DeadZones = zones };
    }

    private ArmState Armed(in JoystickDeviceSample s)
    {
        string key = s.Index + "|" + s.Name;
        _seenThisFrame.Add(key);
        int hatCount = s.Hats?.Count ?? 0;
        if (!_armed.TryGetValue(key, out var arm)
            || arm.Buttons.Length != s.Buttons.Count
            || arm.Hats.Length != hatCount * JoystickHatButtons.DirectionCount)
        {
            arm = new ArmState
            {
                Buttons = new bool[s.Buttons.Count],
                Hats = new bool[hatCount * JoystickHatButtons.DirectionCount],
            };
            _armed[key] = arm;
        }
        for (int i = 0; i < arm.Buttons.Length; i++)
            if (!s.Buttons[i]) arm.Buttons[i] = true;
        // A hat position counts only after the hat has left it: a hat that reads up at
        // rest is at rest, not pressed (knowledge/joystick-input.md, the stick's hat 1).
        for (int h = 0; h < hatCount; h++)
        {
            var position = s.Hats![h];
            for (int d = 0; d < JoystickHatButtons.DirectionCount; d++)
                if (position != (JoystickHatDirection)d)
                    arm.Hats[h * JoystickHatButtons.DirectionCount + d] = true;
        }
        return arm;
    }

    private static bool IsPressed(in JoystickDeviceSample s, int button, bool[] armed) =>
        button >= 0 && button < s.Buttons.Count && armed[button] && s.Buttons[button];

    /// <summary>One hat position is held: the hat reports exactly that position (a diagonal
    /// is its own position, never its two cardinals) and it has been seen elsewhere since
    /// the device appeared.</summary>
    private static bool IsHatHeld(IReadOnlyList<JoystickHatDirection> hats, in JoystickHatBinding binding, bool[] armed) =>
        binding.Hat >= 0 && binding.Hat < hats.Count
        && (int)binding.Direction >= 0 && (int)binding.Direction < JoystickHatButtons.DirectionCount
        && hats[binding.Hat] == binding.Direction
        && armed[binding.Hat * JoystickHatButtons.DirectionCount + (int)binding.Direction];

    internal static float Normalize(IReadOnlyList<int> axes, int index, bool invert)
    {
        if (index < 0 || index >= axes.Count) return 0f;
        float v = axes[index] / JoystickFlightController.AxisNormDivisor;
        if (v > 1f) v = 1f;
        else if (v < -1f) v = -1f;
        return invert ? -v : v;
    }
}

/// <summary>
/// Reads the player's device profiles from <c>joystick.json</c> beside the other
/// client settings. The file is optional: without it the built-in profiles and the
/// fallback apply. A file that cannot be read or parsed is reported and ignored,
/// never fatal.
/// <para>A hat position is bound like a button: <c>hat</c> is the hat's index on the device,
/// <c>direction</c> one of <c>Up</c>, <c>UpRight</c>, <c>Right</c>, <c>DownRight</c>,
/// <c>Down</c>, <c>DownLeft</c>, <c>Left</c>, <c>UpLeft</c> or <c>Centered</c>, and
/// <c>command</c> the action. Each position is a virtual button named
/// <c>hat0_up</c>, <c>hat0_upright</c>, … <c>hat0_center</c>
/// (<see cref="JoystickHatButtons.Name"/>).</para>
/// <code>
/// { "devices": [ { "match": "Sim Pedals",
///     "axes": [ { "role": "Yaw", "axis": 0, "invert": false, "deadZone": 0.1 } ],
///     "buttons": [ { "command": "Fire", "button": 0 } ],
///     "hats": [ { "hat": 0, "direction": "Up", "command": "FireMissile" } ],
///     "axisCommands": [ { "axis": 1, "negative": "StrafeUp", "positive": "StrafeDown", "threshold": 0.5 } ] } ] }
/// </code>
/// </summary>
public static class JoystickBindingFile
{
    public const string FileName = "joystick.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private sealed record FileModel(List<DeviceModel?>? Devices);
    private sealed record DeviceModel(
        string? Match,
        List<JoystickAxisBinding?>? Axes,
        List<JoystickButtonBinding?>? Buttons,
        List<JoystickAxisCommandBinding?>? AxisCommands,
        List<JoystickHatBinding?>? Hats);

    /// <summary>Parse the file's text. Returns the profiles and null, or an empty list
    /// and the reason the text was rejected.</summary>
    public static (IReadOnlyList<JoystickDeviceProfile> Profiles, string? Error) Parse(string json)
    {
        FileModel? model;
        try
        {
            model = JsonSerializer.Deserialize<FileModel>(json, Options);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
        {
            return ([], e.Message);
        }
        var result = new List<JoystickDeviceProfile>();
        foreach (var d in model?.Devices ?? [])
        {
            if (d is null)
                return ([], "a device entry is null");
            if (string.IsNullOrWhiteSpace(d.Match))
                return ([], "a device entry has no \"match\"");
            var axes = new List<JoystickAxisBinding>();
            foreach (var a in d.Axes ?? [])
            {
                if (a is null) return ([], $"device \"{d.Match}\": an axes entry is null");
                if (!(a.DeadZone >= 0f && a.DeadZone <= JoystickAxisBinding.MaxDeadZone))
                    return ([], $"device \"{d.Match}\": an axes deadZone is not in [0, {JoystickAxisBinding.MaxDeadZone.ToString(System.Globalization.CultureInfo.InvariantCulture)}]");
                axes.Add(a);
            }
            var buttons = new List<JoystickButtonBinding>();
            foreach (var b in d.Buttons ?? [])
            {
                if (b is null) return ([], $"device \"{d.Match}\": a buttons entry is null");
                buttons.Add(b);
            }
            var axisCommands = new List<JoystickAxisCommandBinding>();
            foreach (var c in d.AxisCommands ?? [])
            {
                if (c is null) return ([], $"device \"{d.Match}\": an axisCommands entry is null");
                if (!(c.Threshold > 0f && c.Threshold <= 1f))
                    return ([], $"device \"{d.Match}\": an axisCommands threshold is not in (0, 1]");
                axisCommands.Add(c);
            }
            var hatBindings = new List<JoystickHatBinding>();
            foreach (var h in d.Hats ?? [])
            {
                if (h is null) return ([], $"device \"{d.Match}\": a hats entry is null");
                if (h.Hat < 0) return ([], $"device \"{d.Match}\": a hats entry has a negative hat index");
                if ((int)h.Direction < 0 || (int)h.Direction >= JoystickHatButtons.DirectionCount)
                    return ([], $"device \"{d.Match}\": a hats entry has an unknown direction");
                hatBindings.Add(h);
            }
            result.Add(new JoystickDeviceProfile(d.Match, axes, buttons, axisCommands,
                hatBindings.Count > 0 ? hatBindings : null));
        }
        return (result, null);
    }
}
