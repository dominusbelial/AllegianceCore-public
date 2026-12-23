namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>The kind of an OpenXR action the VR client declares.</summary>
public enum VrActionType { Boolean, Float, Pose, Vibration }

/// <summary>One action of the flight action set: its OpenXR name, its type and
/// the English name shown on a headset's binding UI.</summary>
public readonly record struct VrActionDef(string Name, VrActionType Type, string LocalizedName);

/// <summary>One suggested binding: an action on a component path of an
/// interaction profile (<see cref="VrActionCatalog"/>).</summary>
public readonly record struct VrBinding(string Profile, string Action, string Path);

/// <summary>
/// P1115 — the VR client's one OpenXR action set, the single source of truth for
/// the action names, their types and every suggested binding. The presenter
/// builds the action set and suggests the bindings from this table
/// (<see cref="OpenXrActionSet"/>), the report prints the same table, and the
/// tests check it, so the mapping cannot drift between the three.
///
/// <para><b>Profiles:</b> the Oculus Touch controller (a Quest) and the KHR
/// simple controller (the fallback OpenXR defines for any runtime). A third
/// profile, the HP Mixed Reality controller, is suggested as well: it is the
/// profile Monado's <c>qwerty</c> test controllers present, so the headset-free
/// proof (item 5) drives the same action set through real OpenXR bindings
/// instead of a mock. Its paths are the WMR ones
/// (thumbstick, trigger/value, squeeze/click, menu/click, thumbstick/click),
/// and it has no face buttons, so the targeting and afterburner actions stay
/// unbound there — the touch profile carries them.</para>
///
/// <para><b>Hands:</b> flight is two-handed, as the brief asks: the left hand
/// carries throttle/strafe (left stick), missile (left trigger), menu, roll and
/// the afterburner/targeting face buttons; the right hand carries pitch/yaw
/// (right stick), fire/select (right trigger), roll, targeting and the aim pose.
/// Either thumbstick click recentres; with the snap turn option on (MA-031) the left
/// click turns the view left and the right click right instead.</para>
/// </summary>
public static class VrActionCatalog
{
    public const string ActionSetName = "allegiance_flight";
    public const string ActionSetLocalizedName = "Allegiance flight";

    public const string OculusTouch = "/interaction_profiles/oculus/touch_controller";

    /// <summary>Monado's <c>qwerty</c> controllers are WMR devices, so this is
    /// the profile the headset-free run exercises.</summary>
    public const string MixedReality = "/interaction_profiles/hp/mixed_reality_controller";

    /// <summary>The original Windows Mixed Reality profile. Monado 25 registers
    /// this one (its newer HP table is not in the Debian build), and the same
    /// WMR controller paths serve it, so both are suggested.</summary>
    public const string WindowsMixedReality = "/interaction_profiles/microsoft/motion_controller";

    public const string Simple = "/interaction_profiles/khr/simple_controller";

    // Action names (OpenXR's own name syntax: lower-case, underscores).
    public const string Throttle = "throttle";
    public const string Strafe = "strafe";
    public const string Pitch = "pitch";
    public const string Yaw = "yaw";
    public const string RollLeft = "roll_left";
    public const string RollRight = "roll_right";
    public const string Select = "select";
    public const string Missile = "missile";
    public const string Afterburner = "afterburner";
    public const string NextTarget = "next_target";
    public const string PreviousTarget = "previous_target";
    public const string NearestTarget = "nearest_target";
    public const string Recenter = "recenter";
    public const string Menu = "menu";
    public const string SnapLeft = "snap_left";
    public const string SnapRight = "snap_right";
    public const string Aim = "aim";
    public const string Haptic = "haptic";

    /// <summary>Every action in the set. <see cref="Select"/> is the trigger:
    /// it fires in flight and is the pointer's click in a menu.</summary>
    public static readonly IReadOnlyList<VrActionDef> Actions = new[]
    {
        new VrActionDef(Throttle, VrActionType.Float, "Throttle"),
        new VrActionDef(Strafe, VrActionType.Float, "Strafe"),
        new VrActionDef(Pitch, VrActionType.Float, "Pitch"),
        new VrActionDef(Yaw, VrActionType.Float, "Yaw"),
        new VrActionDef(RollLeft, VrActionType.Float, "Roll left"),
        new VrActionDef(RollRight, VrActionType.Float, "Roll right"),
        new VrActionDef(Select, VrActionType.Boolean, "Fire / select"),
        new VrActionDef(Missile, VrActionType.Boolean, "Fire missile"),
        new VrActionDef(Afterburner, VrActionType.Boolean, "Afterburner"),
        new VrActionDef(NextTarget, VrActionType.Boolean, "Next target"),
        new VrActionDef(PreviousTarget, VrActionType.Boolean, "Previous target"),
        new VrActionDef(NearestTarget, VrActionType.Boolean, "Nearest target"),
        new VrActionDef(Recenter, VrActionType.Boolean, "Recenter view"),
        new VrActionDef(Menu, VrActionType.Boolean, "Menu"),
        new VrActionDef(SnapLeft, VrActionType.Boolean, "Turn view left (snap turn on)"),
        new VrActionDef(SnapRight, VrActionType.Boolean, "Turn view right (snap turn on)"),
        new VrActionDef(Aim, VrActionType.Pose, "Menu pointer aim"),
        new VrActionDef(Haptic, VrActionType.Vibration, "Fire pulse"),
    };

    // Component paths, one per named control. The sticks are split into their
    // x and y components: the actions are one float each, and OpenXR's
    // component paths (.../thumbstick/x) are what a single axis binds to.
    private const string LeftStickX = "/user/hand/left/input/thumbstick/x";
    private const string LeftStickY = "/user/hand/left/input/thumbstick/y";
    private const string RightStickX = "/user/hand/right/input/thumbstick/x";
    private const string RightStickY = "/user/hand/right/input/thumbstick/y";
    private const string LeftStickClick = "/user/hand/left/input/thumbstick/click";
    private const string RightStickClick = "/user/hand/right/input/thumbstick/click";
    private const string LeftTrigger = "/user/hand/left/input/trigger/value";
    private const string RightTrigger = "/user/hand/right/input/trigger/value";
    private const string TouchLeftSqueeze = "/user/hand/left/input/squeeze/value";
    private const string TouchRightSqueeze = "/user/hand/right/input/squeeze/value";
    private const string ClickLeftSqueeze = "/user/hand/left/input/squeeze/click";
    private const string ClickRightSqueeze = "/user/hand/right/input/squeeze/click";
    private const string LeftMenu = "/user/hand/left/input/menu/click";
    private const string LeftX = "/user/hand/left/input/x/click";
    private const string LeftY = "/user/hand/left/input/y/click";
    private const string RightA = "/user/hand/right/input/a/click";
    private const string RightB = "/user/hand/right/input/b/click";
    private const string RightAim = "/user/hand/right/input/aim/pose";
    private const string RightGrip = "/user/hand/right/input/grip/pose";
    private const string RightSelect = "/user/hand/right/input/select/click";
    private const string LeftSelect = "/user/hand/left/input/select/click";
    private const string RightHaptic = "/user/hand/right/output/haptic";

    /// <summary>Every suggested binding, per profile. The defaults are the
    /// brief's: left stick = throttle/strafe, right stick = pitch/yaw, grips =
    /// roll, triggers = fire (right) and missile (left), face buttons =
    /// targeting (A next, B previous, Y nearest, X afterburner), menu button =
    /// menu, and either thumbstick click recentres.</summary>
    public static readonly IReadOnlyList<VrBinding> Bindings = BuildBindings();

    private static IReadOnlyList<VrBinding> BuildBindings()
    {
        var list = new List<VrBinding>
        {
            // Oculus Touch (Quest 3 through WiVRn, Quest standalone later).
            new(OculusTouch, Throttle, LeftStickY),
            new(OculusTouch, Strafe, LeftStickX),
            new(OculusTouch, Pitch, RightStickY),
            new(OculusTouch, Yaw, RightStickX),
            new(OculusTouch, RollLeft, TouchLeftSqueeze),
            new(OculusTouch, RollRight, TouchRightSqueeze),
            new(OculusTouch, Select, RightTrigger),
            new(OculusTouch, Missile, LeftTrigger),
            new(OculusTouch, Afterburner, LeftX),
            new(OculusTouch, NextTarget, RightA),
            new(OculusTouch, PreviousTarget, RightB),
            new(OculusTouch, NearestTarget, LeftY),
            new(OculusTouch, Menu, LeftMenu),
            new(OculusTouch, Recenter, LeftStickClick),
            new(OculusTouch, Recenter, RightStickClick),
            // MA-031 — the same clicks; the presenter uses them for one or the other.
            new(OculusTouch, SnapLeft, LeftStickClick),
            new(OculusTouch, SnapRight, RightStickClick),
            new(OculusTouch, Aim, RightAim),
            new(OculusTouch, Haptic, RightHaptic),
        };
        // The mixed-reality controllers (an HP MR headset's, and the Windows
        // Mixed Reality profile that Monado's qwerty test controllers present):
        // one path set for both profiles.
        foreach (string profile in new[] { MixedReality, WindowsMixedReality })
        {
            list.Add(new(profile, Throttle, LeftStickY));
            list.Add(new(profile, Strafe, LeftStickX));
            list.Add(new(profile, Pitch, RightStickY));
            list.Add(new(profile, Yaw, RightStickX));
            list.Add(new(profile, RollLeft, ClickLeftSqueeze));
            list.Add(new(profile, RollRight, ClickRightSqueeze));
            list.Add(new(profile, Select, RightTrigger));
            list.Add(new(profile, Missile, LeftTrigger));
            list.Add(new(profile, Menu, LeftMenu));
            list.Add(new(profile, Recenter, LeftStickClick));
            list.Add(new(profile, Recenter, RightStickClick));
            list.Add(new(profile, SnapLeft, LeftStickClick));
            list.Add(new(profile, SnapRight, RightStickClick));
            list.Add(new(profile, Aim, RightAim));
            list.Add(new(profile, Haptic, RightHaptic));
        }
        // KHR simple controller: one select button per hand, one menu, one grip.
        // Grips roll; a menu press held recentres (VrMenuButton), so the simple
        // profile needs no spare button for it. No sticks and no face buttons:
        // the flight axes, targeting and afterburner stay unbound here.
        list.Add(new(Simple, Select, RightSelect));
        list.Add(new(Simple, Menu, LeftMenu));
        list.Add(new(Simple, RollLeft, ClickLeftSqueeze));
        list.Add(new(Simple, RollRight, ClickRightSqueeze));
        list.Add(new(Simple, Aim, RightGrip));
        list.Add(new(Simple, Haptic, RightHaptic));
        return list;
    }

    public static readonly IReadOnlyList<string> SuggestedProfiles =
        new[] { OculusTouch, MixedReality, WindowsMixedReality, Simple };

    public static VrActionDef? Find(string action)
    {
        foreach (var def in Actions)
            if (string.Equals(def.Name, action, StringComparison.Ordinal)) return def;
        return null;
    }

    /// <summary>Every binding of <paramref name="profile"/>, for the presenter's
    /// <c>xrSuggestInteractionProfileBindings</c> call and for the report.</summary>
    public static IReadOnlyList<VrBinding> ForProfile(string profile)
    {
        var list = new List<VrBinding>();
        foreach (var binding in Bindings)
            if (string.Equals(binding.Profile, profile, StringComparison.Ordinal)) list.Add(binding);
        return list;
    }

    /// <summary>Checks the table: every bound action is declared, no (profile,
    /// action, path) triple repeats, every action is reachable on at least one
    /// profile, and the two Quest-relevant profiles each carry the actions the
    /// brief lists. Returns one message per problem; empty means consistent.</summary>
    public static IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        var seen = new HashSet<(string, string, string)>();
        var bound = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var binding in Bindings)
        {
            if (Find(binding.Action) is null) problems.Add($"binding names undeclared action '{binding.Action}'");
            if (!SuggestedProfiles.Contains(binding.Profile)) problems.Add($"binding on unsuggested profile '{binding.Profile}'");
            if (!seen.Add((binding.Profile, binding.Action, binding.Path)))
                problems.Add($"duplicate binding {binding.Profile} {binding.Action} {binding.Path}");
            bound[binding.Action] = bound.GetValueOrDefault(binding.Action) + 1;
        }
        foreach (var def in Actions)
        {
            if (!bound.ContainsKey(def.Name)) problems.Add($"action '{def.Name}' has no binding");
            // The touch profile is the full one: every flight, targeting and
            // menu action must reach it. The simple profile has no sticks or
            // face buttons, so it binds only what its three controls can carry.
            if (!ForProfile(OculusTouch).Any(b => b.Action == def.Name))
                problems.Add($"the Oculus Touch profile has no '{def.Name}' binding");
        }
        return problems;
    }

    /// <summary>The table as text (report and log): one line per binding.</summary>
    public static string Describe()
    {
        var text = new System.Text.StringBuilder();
        foreach (var binding in Bindings)
            text.AppendLine($"{binding.Profile} {binding.Action,-16} {binding.Path}");
        return text.ToString();
    }
}
