using Allegiance.ClientCore.MonoGame.Vr;
using Silk.NET.OpenXR;
using XrAction = Silk.NET.OpenXR.Action;
using XrSession = Silk.NET.OpenXR.Session;
using XnaQuaternion = Microsoft.Xna.Framework.Quaternion;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.Vr;

/// <summary>
/// P1115 — the VR client's OpenXR action set: one action set built from
/// <see cref="VrActionCatalog"/> (the single table of action names, types and
/// suggested bindings), attached to the session, synchronised once per headset
/// frame and read into a <see cref="VrControllerState"/> the game maps onto its
/// own flight path. Nothing here decides what an action MEANS: the flight
/// mapping is <see cref="VrFlightMapping"/> and the menu hold
/// <see cref="VrMenuButton"/>, both in the game library, so the headset-free
/// tests exercise the same code this class feeds.
///
/// <para><b>Frame order (OpenXR 1.0 chapter 6):</b> the bindings are suggested
/// per profile at creation, the action set is attached once the session exists,
/// and the actions are synchronised once per frame after <c>xrBeginFrame</c>,
/// which is when the predicted display time the aim pose is located at is
/// known. The aim pose is an action space the runtime fills for the active
/// binding, so one pose action serves the Touch aim pose and the simple
/// controller's grip pose.</para>
///
/// <para><b>Recenter:</b> the recenter action's rising edge asks for a recentre,
/// and so does the menu button held past <see cref="VrMenuButton.HoldSeconds"/>
/// (a tap opens the menu instead). The joystick's ViewRecenter binding is
/// untouched: the game still calls the sink's <c>Recenter</c> from there.</para>
/// </summary>
internal sealed unsafe class OpenXrActionSet : IDisposable
{
    private const uint MaxActionNameSize = 64;
    private const uint MaxLocalizedNameSize = 128;

    private readonly XR _xr;
    private readonly Instance _instance;
    private readonly XrSession _session;
    private readonly Action<string> _log;
    private readonly Dictionary<string, XrAction> _actions = new(StringComparer.Ordinal);
    private readonly VrMenuButton _menuButton = new();
    private ActionSet _set;
    private Space _aimSpace;
    private bool _recenterWasDown;
    private bool _selectWasDown;
    private bool _disposed;

    public OpenXrActionSet(XR xr, in Instance instance, in XrSession session, Action<string> log)
    {
        _xr = xr;
        _instance = instance;
        _session = session;
        _log = log;
        Build();
    }

    /// <summary>The session starts with no action sets attached; this runs once,
    /// right after the session and its spaces exist.</summary>
    public void Attach()
    {
        var info = new SessionActionSetsAttachInfo { Type = StructureType.SessionActionSetsAttachInfo, CountActionSets = 1 };
        var set = _set;
        info.ActionSets = &set;
        Check(_xr.AttachSessionActionSets(_session, &info), "xrAttachSessionActionSets");

        var spaceInfo = new ActionSpaceCreateInfo
        {
            Type = StructureType.ActionSpaceCreateInfo,
            Action = _actions[VrActionCatalog.Aim],
            PoseInActionSpace = new Posef { Orientation = new Quaternionf(0, 0, 0, 1), Position = new Vector3f(0, 0, 0) },
        };
        Space space;
        Check(_xr.CreateActionSpace(_session, &spaceInfo, &space), "xrCreateActionSpace (aim)");
        _aimSpace = space;
        _log($"[vr] action set '{VrActionCatalog.ActionSetName}': {_actions.Count} actions, " +
             $"{VrActionCatalog.Bindings.Count} bindings suggested (touch, mixed reality, simple)");
    }

    private void Build()
    {
        var setInfo = new ActionSetCreateInfo { Type = StructureType.ActionSetCreateInfo, Priority = 0 };
        CopyName(VrActionCatalog.ActionSetName, setInfo.ActionSetName, MaxActionNameSize);
        CopyName(VrActionCatalog.ActionSetLocalizedName, setInfo.LocalizedActionSetName, MaxLocalizedNameSize);
        ActionSet set;
        Check(_xr.CreateActionSet(_instance, &setInfo, &set), "xrCreateActionSet");
        _set = set;

        foreach (var def in VrActionCatalog.Actions)
        {
            var info = new ActionCreateInfo
            {
                Type = StructureType.ActionCreateInfo,
                ActionType = def.Type switch
                {
                    VrActionType.Boolean => ActionType.BooleanInput,
                    VrActionType.Float => ActionType.FloatInput,
                    VrActionType.Pose => ActionType.PoseInput,
                    _ => ActionType.VibrationOutput,
                },
            };
            CopyName(def.Name, info.ActionName, MaxActionNameSize);
            CopyName(def.LocalizedName, info.LocalizedActionName, MaxLocalizedNameSize);
            XrAction action;
            Check(_xr.CreateAction(_set, &info, &action), $"xrCreateAction ({def.Name})");
            _actions[def.Name] = action;
        }

        foreach (string profile in VrActionCatalog.SuggestedProfiles)
        {
            var bindings = VrActionCatalog.ForProfile(profile);
            ulong profilePath = ToPath(profile);
            var suggested = new ActionSuggestedBinding[bindings.Count];
            for (int i = 0; i < bindings.Count; i++)
                suggested[i] = new ActionSuggestedBinding
                {
                    Action = _actions[bindings[i].Action],
                    Binding = ToPath(bindings[i].Path),
                };
            if (Suggest(profilePath, suggested) >= 0) continue;

            // A runtime that does not know every component path of a profile
            // rejects the whole suggestion (Monado 25 has no squeeze/click, the
            // KHR spelling its older tables miss). Suggesting one at a time
            // keeps the rest of the profile, so the device still drives the
            // actions its runtime does understand; the skipped paths are logged.
            int accepted = 0;
            var skipped = new List<string>();
            for (int i = 0; i < suggested.Length; i++)
            {
                var single = new[] { suggested[i] };
                if (Suggest(profilePath, single) >= 0) accepted++;
                else skipped.Add(bindings[i].Path);
            }
            _log($"[vr] interaction profile {profile}: {accepted} bindings suggested, {skipped.Count} skipped by the runtime" +
                 (skipped.Count > 0 ? $" ({string.Join(", ", skipped)})" : ""));
        }
    }

    private Result Suggest(ulong profilePath, ActionSuggestedBinding[] suggested)
    {
        var info = new InteractionProfileSuggestedBinding
        {
            Type = StructureType.InteractionProfileSuggestedBinding,
            InteractionProfile = profilePath,
            CountSuggestedBindings = (uint)suggested.Length,
        };
        fixed (ActionSuggestedBinding* p = suggested)
        {
            info.SuggestedBindings = p;
            return _xr.SuggestInteractionProfileBinding(_instance, &info);
        }
    }

    /// <summary>Syncs the actions for the frame begun at
    /// <paramref name="displayTime"/> and reads them into the game's controller
    /// state, locating the aim pose relative to <paramref name="seatSpace"/> (the
    /// space the eyes and the screen quad are placed in, so the pointer ray is in
    /// the same space as the quad). <paramref name="deltaSeconds"/> is the time
    /// since the previous poll, used only by the menu button's hold. True in
    /// <paramref name="recenterRequested"/> when this frame asks for a recentre
    /// (the recenter action's edge, or a menu hold). With <paramref name="stickClicksSnap"/>
    /// the thumbstick clicks turn the view (MA-031) and do not recentre.</summary>
    public VrControllerState Poll(Space seatSpace, long displayTime, double deltaSeconds, bool stickClicksSnap, out bool recenterRequested)
    {
        recenterRequested = false;
        Sync();

        bool select = ReadBool(VrActionCatalog.Select);
        bool menu = ReadBool(VrActionCatalog.Menu);
        var menuEdges = _menuButton.Observe(menu, deltaSeconds);
        if (menuEdges.Recenter) recenterRequested = true;
        bool recenterDown = ReadBool(VrActionCatalog.Recenter);
        if (recenterDown && !_recenterWasDown && !stickClicksSnap) recenterRequested = true;
        _recenterWasDown = recenterDown;

        if (select && !_selectWasDown) Pulse();
        _selectWasDown = select;

        bool aimValid = false;
        XnaVector3 origin = default, direction = default;
        if (_aimSpace.Handle != 0)
        {
            var location = new SpaceLocation { Type = StructureType.SpaceLocation };
            if (_xr.LocateSpace(_aimSpace, seatSpace, displayTime, &location) >= 0)
            {
                var flags = location.LocationFlags;
                if ((flags & SpaceLocationFlags.PositionValidBit) != 0 && (flags & SpaceLocationFlags.OrientationValidBit) != 0)
                {
                    var pose = location.Pose;
                    var orientation = new XnaQuaternion(
                        pose.Orientation.X, pose.Orientation.Y, pose.Orientation.Z, pose.Orientation.W);
                    var originNow = new XnaVector3(pose.Position.X, pose.Position.Y, pose.Position.Z);
                    // An OpenXR pose looks down its own -Z.
                    var directionNow = XnaVector3.Transform(-XnaVector3.UnitZ, orientation);
                    if (Finite(originNow) && Finite(directionNow))
                    {
                        aimValid = true;
                        origin = originNow;
                        direction = directionNow;
                    }
                }
            }
        }

        return new VrControllerState(
            Tracked: aimValid,
            Throttle: ReadFloat(VrActionCatalog.Throttle),
            Strafe: ReadFloat(VrActionCatalog.Strafe),
            Pitch: ReadFloat(VrActionCatalog.Pitch),
            Yaw: ReadFloat(VrActionCatalog.Yaw),
            RollLeft: ReadFloat(VrActionCatalog.RollLeft),
            RollRight: ReadFloat(VrActionCatalog.RollRight),
            Select: select,
            Missile: ReadBool(VrActionCatalog.Missile),
            Afterburner: ReadBool(VrActionCatalog.Afterburner),
            NextTarget: ReadBool(VrActionCatalog.NextTarget),
            PreviousTarget: ReadBool(VrActionCatalog.PreviousTarget),
            NearestTarget: ReadBool(VrActionCatalog.NearestTarget),
            Menu: menuEdges.Menu,
            Recenter: recenterRequested,
            AimValid: aimValid,
            AimOrigin: origin,
            AimDirection: direction,
            SnapLeft: stickClicksSnap && ReadBool(VrActionCatalog.SnapLeft),
            SnapRight: stickClicksSnap && ReadBool(VrActionCatalog.SnapRight));
    }

    private void Sync()
    {
        var active = new ActiveActionSet { ActionSet = _set };
        var info = new ActionsSyncInfo { Type = StructureType.ActionsSyncInfo, CountActiveActionSets = 1 };
        info.ActiveActionSets = &active;
        Check(_xr.SyncAction(_session, &info), "xrSyncActions");
    }

    private bool ReadBool(string action)
    {
        var getInfo = new ActionStateGetInfo { Type = StructureType.ActionStateGetInfo, Action = _actions[action] };
        var state = new ActionStateBoolean { Type = StructureType.ActionStateBoolean };
        if (_xr.GetActionStateBoolean(_session, &getInfo, &state) < 0) return false;
        return state.IsActive != 0 && state.CurrentState != 0;
    }

    private float ReadFloat(string action)
    {
        var getInfo = new ActionStateGetInfo { Type = StructureType.ActionStateGetInfo, Action = _actions[action] };
        var state = new ActionStateFloat { Type = StructureType.ActionStateFloat };
        if (_xr.GetActionStateFloat(_session, &getInfo, &state) < 0) return 0f;
        return state.IsActive != 0 ? state.CurrentState : 0f;
    }

    /// <summary>One short pulse on the trigger hand when fire is pressed: the
    /// brief's optional single fire pulse, the only haptic in scope.</summary>
    private void Pulse()
    {
        if (!_actions.TryGetValue(VrActionCatalog.Haptic, out var haptic)) return;
        var info = new HapticActionInfo { Type = StructureType.HapticActionInfo, Action = haptic };
        var vibration = new HapticVibration
        {
            Type = StructureType.HapticVibration,
            Duration = 30_000_000, // 30 ms
            Frequency = float.NaN, // the runtime's default frequency
            Amplitude = 0.6f,
        };
        _xr.ApplyHapticFeedback(_session, &info, (HapticBaseHeader*)&vibration);
    }

    private ulong ToPath(string value)
    {
        ulong path = 0;
        Check(_xr.StringToPath(_instance, value, ref path), $"xrStringToPath ({value})");
        return path;
    }

    private static bool Finite(XnaVector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static void CopyName(string text, byte* destination, uint capacity)
    {
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(text);
        int length = (int)Math.Min((uint)bytes.Length, capacity - 1);
        for (int i = 0; i < length; i++) destination[i] = bytes[i];
        destination[length] = 0;
    }

    private static void Check(Result result, string call)
    {
        if (result < 0) throw new VrUnavailableException($"{call} failed: {result}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_aimSpace.Handle != 0) _xr.DestroySpace(_aimSpace);
        _aimSpace = default;
        if (_set.Handle != 0) _xr.DestroyActionSet(_set);
        _set = default;
    }
}
