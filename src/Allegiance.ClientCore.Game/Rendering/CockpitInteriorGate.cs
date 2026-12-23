namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>MA027 — why the cockpit interior is or is not drawn this frame.</summary>
public enum CockpitInteriorState
{
    Drawn,
    FlagOff,
    OtherCamera,
    NoFlight,
    Turret,
    Observer,
    Vr,
    Training,
    ModalScreen,
    HudHidden,
    OtherSkin,
    CameraMoving,
    SceneChanged,
    TouchControls,
    TargetNotKept,
    NoHudLayout,
    ProtectionFailed,
    EyeInsideObject,
}

/// <summary>What the gate reads, all of it from the frame being drawn.</summary>
public readonly record struct CockpitInteriorInputs(
    bool FlagOn,
    CameraMode Camera,
    /// <summary>The pilot flies their own live ship: not docked, dead, a ghost or in a lifepod.</summary>
    bool Flying,
    bool Turret,
    /// <summary>Spectator, director, capture overview or benchmark: not a pilot's seat.</summary>
    bool Observer,
    bool Vr,
    bool Training,
    bool Modal,
    bool HudVisible,
    bool KnownSkin,
    bool CameraMoving,
    /// <summary>Same ship and sector as the frame before.</summary>
    bool SameScene,
    bool Touch,
    /// <summary>The back buffer keeps its pixels across a render target switch.</summary>
    bool TargetKept,
    /// <summary>The HUD laid out the frame before at this size and in this skin.</summary>
    bool HudLayoutKnown);

/// <summary>
/// MA027 — the one place that decides whether a frame may have a cockpit interior. Only the pilot's own
/// cockpit view has one. Native hides the own hull there and draws nothing in its place
/// (<c>WinTrek/WinTrek.cpp:7297-7300</c>), which is what every other answer gives.
/// </summary>
public static class CockpitInteriorGate
{
    public static CockpitInteriorState Evaluate(in CockpitInteriorInputs f)
    {
        if (!f.FlagOn) return CockpitInteriorState.FlagOff;
        if (f.Vr) return CockpitInteriorState.Vr;
        if (f.Camera != CameraMode.Cockpit) return CockpitInteriorState.OtherCamera;
        if (f.Observer) return CockpitInteriorState.Observer;
        if (!f.Flying) return CockpitInteriorState.NoFlight;
        if (f.Turret) return CockpitInteriorState.Turret;
        if (f.Training) return CockpitInteriorState.Training;
        if (f.Modal) return CockpitInteriorState.ModalScreen;
        if (!f.HudVisible) return CockpitInteriorState.HudHidden;
        if (!f.KnownSkin) return CockpitInteriorState.OtherSkin;
        if (f.Touch) return CockpitInteriorState.TouchControls;
        if (!f.TargetKept) return CockpitInteriorState.TargetNotKept;
        if (f.CameraMoving) return CockpitInteriorState.CameraMoving;
        if (!f.SameScene) return CockpitInteriorState.SceneChanged;
        if (!f.HudLayoutKnown) return CockpitInteriorState.NoHudLayout;
        return CockpitInteriorState.Drawn;
    }
}
