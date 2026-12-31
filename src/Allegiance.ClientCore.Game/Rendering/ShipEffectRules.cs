using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Client presentation rules shared by both HUD styles.</summary>
public static class ShipEffectRules
{
    /// <summary>
    /// P915 visual adjustment to native's fixed 1.5–2.5-unit vent puffs
    /// (effect/thinggeo.cpp:739). Only the own hull in external views is scaled.
    /// Full size at length >= 12 and camera distance >= 24 world units;
    /// smaller/closer hulls use the smaller ratio. Unknown dimensions retain
    /// native size. Thresholds, vent counts and lifetime are independent.
    /// </summary>
    public static float DamageSmokeScale(bool ownShip, bool externalView, float hullLength, float cameraDistance)
    {
        if (!ownShip || !externalView || !float.IsFinite(hullLength) || hullLength <= 0
            || !float.IsFinite(cameraDistance) || cameraDistance <= 0) return 1f;
        return Math.Min(1f, Math.Min(hullLength / 12f, cameraDistance / 24f));
    }

    /// <summary>
    /// Native WinTrek.cpp:7999-8006 requires a mounted afterburner. Only the
    /// owner's granted loadout is known on this client. Remote lifepods are
    /// excluded; other remote hulls retain the button-based approximation.
    /// </summary>
    public static bool HasAfterburner(bool ownShip, bool ownMounted, bool lifepod)
        => !lifepod && (!ownShip || ownMounted);

    /// <summary>The state bits the engine effects may use: the booster's bit counts only while the booster has power. With an empty tank
    /// the key can be held and nothing burns (<c>Igc/afterburnerIGC.cpp:127-161</c>, <c>WinTrek/WinTrek.cpp:7999-8006</c>).</summary>
    public static int EngineState(int stateM, float power)
        => power > 0f ? stateM : stateM & ~Allegiance.Core.Sim.ShipControlState.AfterburnerButton;

    /// <summary>No residual ramp survives removal of the part (e.g. ejection).
    /// Native sets thrust power directly to zero when absent (WinTrek.cpp:8005-8006).
    /// The existing client ramp for mounted parts is preserved.</summary>
    public static float ThrustPower(bool mounted, bool button, float previous, float dt, float onRate, float offRate)
        => !mounted ? 0f : button ? Math.Min(1f, previous + onRate * dt) : Math.Max(0f, previous - offRate * dt);

    /// <summary>Native keeps ordinary throttle glow without an afterburner;
    /// only the boost override depends on the part (thinggeo.cpp:442-455).</summary>
    public static float NozzleGlow(bool mounted, bool button, float throttle)
        => mounted && button ? 1f : Math.Clamp(0.5f * (throttle + 1f), 0f, 1f);

    /// <summary>NG4C — the glow levels of <c>visuals.engine.glowFromThrust</c>: full throttle, and
    /// thrust-forward held. Only the afterburner gives 1, so the three can be told apart.</summary>
    public const float CruiseGlow = 0.5f, ForwardGlow = 0.75f;

    /// <summary>NG4C — the engine glow with <c>visuals.engine.glowFromThrust</c> on, before the afterburner
    /// and the ramp (<see cref="EngineGlowRamp"/>). Native uses the throttle alone
    /// (<c>WinTrek/WinTrek.cpp:8008</c>) although a held thrust button replaces the throttle for movement
    /// (<c>Igc/shipIGC.cpp:2962-2983</c>). Here only-forward raises the level, only-backward turns the
    /// engines off, and both together cancel as in native (<c>shipIGC.cpp:2973</c>). Strafe and up/down
    /// change nothing: the glows sit on the main engines.</summary>
    public static float ThrustGlow(int stateM, float throttle)
    {
        float cruise = CruiseGlow * NozzleGlow(false, false, throttle);
        return (stateM & (ShipControlState.ForwardButton | ShipControlState.BackwardButton)) switch
        {
            ShipControlState.ForwardButton => MathF.Max(ForwardGlow, cruise),
            ShipControlState.BackwardButton => 0f,
            _ => cruise,
        };
    }
}
