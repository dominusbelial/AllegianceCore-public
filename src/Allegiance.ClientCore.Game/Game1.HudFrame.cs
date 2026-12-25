using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Wire;
using Allegiance.Core;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame;

// P1129: one telemetry capture for DesktopGL and KNI. Head-local prediction and
// controls enter through HudFrameState; all wire/native rules remain here.
public sealed partial class Game1
{
    private readonly record struct FlightHudFrameState(ControlData Controls,
        bool ThrottleBound, MouseOptionNotice? MouseNotice);

    private HudFrame CaptureHudFrame(ClientWorld world, ShipEntity entity, ServerShipUpdate up,
        IReadOnlyList<WeaponStatusRow> weaponRows, bool flashing, float warpFlash)
    {
        var state = HudFrameState;
        // HUD-6b — resolve the native data sources once per frame from
        // the same client state the wire already carries (parent/source
        // ship for flag + signature, echoed CoastButton for vector lock).
        bool firing = (up.StateM & (Allegiance.Core.Sim.ShipControlState.AllWeapons | Allegiance.Core.Sim.ShipControlState.OneWeapon)) != 0;
        bool afterburnerActive = (up.StateM & Allegiance.Core.Sim.ShipControlState.AfterburnerButton) != 0;
        bool cloakActive = (up.StateM & Allegiance.Core.Sim.ShipControlState.CloakActive) != 0;
        // HUD-12 — the continuous native GetCloaking() fraction from the
        // owner-only OwnShipCloakUpdate(220). Strength is native's
        // 100·(1−Cloaking) (consoledata.cpp:480-489); IsCloaked is
        // Cloaking < 1 (consoledata.cpp:563-575), so the icon persists
        // through the decloak ramp.
        float? cloakStrength = world.MyCloaking is { } cloaking
            ? Allegiance.Core.Wire.OwnShipCloakUpdate.StrengthPercent(cloaking)
            : null;
        bool cloaked = world.MyCloaking is { } cv
            ? Allegiance.Core.Wire.OwnShipCloakUpdate.IsCloaked(cv)
            : cloakActive;
        var ownStatus = OwnStatusData.FromClientState(entity, world.Ships, _autoPilotEngaged, up.StateM);
        // P377 — is the LOCAL ship an actively-drifting Lifepod whose
        // oxygen is genuinely burning? (lifepod capability from the own
        // hull id resolved via the loaded core + still in space — the
        // same gate that keeps the server's oxygen draining; a
        // docked/rescued pod reads full/inactive). While adrift the
        // own-ship update's FUEL slot carries the server-computed
        // oxygen FRACTION (a pod has no real fuel), which we surface as
        // an OXYGEN countdown.
        bool adriftLifepod = Rendering.LifepodHud.IsAdriftLifepod(_shopCatalog, entity.HullId, entity.StationId);
        int oxygenSeconds = adriftLifepod
            ? Rendering.LifepodHud.OxygenSeconds(up.FuelFraction, _shopCatalog)
            : 0;

        return new HudFrame(
            HullFraction: up.HullFraction,
            ShieldFraction: up.ShieldFraction,
            // P578 — while in an eject pod the ammo/energy gauges read
            // zero (native IsNotEjected zeroes them in a pod,
            // dialog.mdl:208,435,470,507). The FUEL slot keeps carrying
            // the oxygen countdown (P377), so it is intentionally NOT
            // zeroed — it shows the pod's endurance instead.
            AmmoFraction: adriftLifepod ? 0f : up.AmmoFraction,
            FuelFraction: up.FuelFraction,
            EnergyFraction: adriftLifepod ? 0f : up.EnergyFraction,
            // P1073 — native's afterburner power: the owning client reads its
            // own simulated part (CafterburnerIGC::GetPower); the wire byte is
            // the same value for remote ships (Igc/shipIGC.h:1137).
            Power: HudFormat.AfterburnerPower(_ownShipPrediction && _ownSim.HaveHull, _ownSim.Power, up.Power),
            // P508 — the HUD speed readout uses the local SIMULATION velocity
            // when the own-ship sim is rendering (so the gauge tracks the
            // same-frame ship the player flies); server-truth velocity otherwise
            // (the --noPrediction debug toggle). All the OTHER HUD values
            // (hull/shield/fuel/ammo/power) stay server truth.
            // P803 — native's speed readout (and every other Me-derived
            // value) reads the SOURCE ship (console.cpp:783:
            // m_pmodelDataMe->SetModel(GetSourceShip())), so a boarded
            // gunner's speed gauge shows the CARRIER's |velocity| — the
            // boarded child streams no pose of its own.
            Speed: (entity.ParentId >= 0
                    && world.Ships.TryGetValue(entity.ParentId, out var speedSrc)
                    && speedSrc.Latest is { } srcUp
                      ? srcUp.Velocity.Length()
                      : _ownShipPrediction && _ownSim.HaveHull
                        ? _ownSim.Velocity.Length()
                        : up.Velocity.Length()),
            // P445 — the HUD Thrust gauge now reads the client-owned
            // PERSISTENT throttle (the setting the pilot steps with = / -
            // and the wheel), not the server-echoed control value. They
            // normally coincide, but the persistent value is exact and
            // lag-free, and during autopilot it shows the cruise speed
            // the ship will return to on disengage (autopilot sends its
            // own throttle). The gauge's fraction mapping is
            // 0.5*(1+throttle) = % of max cruise speed. A bound
            // joystick throttle shows the throttle sent (HudThrottle).
            Throttle: HudThrottle.Gauge(_throttle, state.Controls.Throttle, state.ThrottleBound,
                _autoPilotEngaged),
            AfterburnerActive: afterburnerActive,
            // P221 — firing readout: true while StateM carries a fire
            // bit. Group-fire ORs AllWeapons; single-weapon mode (P225)
            // ORs OneWeapon instead, so both are detected (the sim sets
            // exactly one when firing — Weapon.cs:363-375).
            Firing: firing,
            // P225 — the pilot's fire-mode selection (client-local,
            // not from the wire: group-fire vs the selected fixed mount).
            // Drives the WEAPONS readout next to the firing indicator.
            GroupFire: _groupFire,
            SelectedMount: _selectedMount,
            Flashing: flashing,
            WarpFlash: warpFlash,
            // P255 — true while the server says our own ship is actively
            // mining (the owner-only 206 stream; id != NA).
            Mining: world.MiningAsteroidId != -1,
            // P270/HUD-12 — true while OUR OWN ship is cloaked. Native
            // IsCloaked = GetCloaking() < 1, so this is true through the
            // decloak ramp too (consoledata.cpp:563-575); the state bit
            // remains the fallback before the first 220 message.
            Cloaked: cloaked,
            // P773 — the local player's own Kill Bonus, DERIVED
            // client-side from the own ship's experience (seeded by
            // PLAYERINFO.fExperience, updated by KILL_SHIP —
            // console.cpp:824-828, appmsg.cpp:2280,2769,2807-2811).
            // The port-only per-tick kill-bonus stream (fmid 212) is retired.
            KillBonusPercent: world.KillBonusPercent,
            // P298 — the ship's real current roll angle about its forward
            // axis, derived from the SAME orientation this client already
            // tracks for the chase/cockpit cameras (up.Orientation is the
            // compact-quaternion attitude the server broadcasts each tick).
            RollDegrees: CaptureHudRoll(up),
            WeaponSystems: weaponRows,
            IsAdriftLifepod: adriftLifepod,
            OxygenSecondsRemaining: oxygenSeconds,
            // P442 — the local player's live wallet from the money sync
            // (SET_MONEY/MONEY_CHANGE/AUTODONATE/PAYDAY). Null until the
            // first SET_MONEY — the HUD then renders nothing.
            Money: world.MyMoney,
            // P506 — the virtual-joystick HUD indicator, present only
            // while mouse flight is ON: the raw integrated deflection
            // (stick position), the active deadzone, and the curve mode,
            // so the pilot can SEE when the stick is centred inside the
            // deadzone (and hold it there) — the steadiness fix.
            MouseStick: _mouseFlightEnabled
                ? new MouseStickView(_mouseFlight.Current.Yaw, _mouseFlight.Current.Pitch,
                    _mouseFlight.Deadzone, _mouseFlight.LinearControls)
                : null,
            // P948 — the transient sensitivity readout (null once faded).
            MouseNotice: state.MouseNotice,
            // P618 — the live sim time scale as a percent (100 = full
            // speed). Hidden by the renderer at full speed; shown as
            // "TIME DILATION nn%" when the server slows the game clock.
            TimeDilationPercent: 100f * (float)_session.World.TimeScale,
            WarningMask: world.ShipWarnings.Mask,
            BombDistance: _bombWarning.Distance,
            Infection: HudInfection.From(world.Infection),
            ControlState: up.StateM,
            // HUD-6 — own-ship centre-HUD status telemetry.
            // P786 — the signature gauge multiplies the accumulated
            // signature by the LIVE GetCloaking() ramp
            // (shipIGC.h:268-270), streamed owner-only per tick by
            // OwnShipCloakUpdate(220) — not the engaged end state.
            SignaturePercent: CaptureOwnSignaturePercent(world, entity, up.StateM, _groupFire, _selectedMount),
            Detected: entity.Detected,
            AutopilotEngaged: ownStatus.AutopilotEngaged,
            VectorLockEngaged: ownStatus.VectorLockEngaged,
            CarriedFlag: ownStatus.CarriedFlag,
            CarriedArtifact: ownStatus.CarriedArtifact,
            // HUD-8 — the live turn control vector this frame actually sent
            // (jsValues[c_axisYaw]/[c_axisPitch] equivalent).
            TurnYaw: state.Controls.Yaw,
            TurnPitch: state.Controls.Pitch,
            // HUD-12 — continuous cloak strength (native
            // 100·(1−GetCloaking()), consoledata.cpp:480-489).
            CloakStrengthPercent: cloakStrength,
            // HUD-12 — own source-ship type name for the command-view
            // summary (native GetModelTypeDesc(Me), dialog.mdl:4717-4733).
            // HUD-12b — the turret suffix comes from the value-keyed
            // cache instead of concatenating a new string every frame.
            ShipTypeName: (_hullById.TryGetValue(ownStatus.SourceShip.HullId, out var ownHullType)
                ? ownHullType.Name : null) is { Length: > 0 } typeName
                    ? (IsTurretGunner() ? HudStringCache.TurretShipType(typeName) : typeName)
                    : null);
    }

    private ServerShipUpdate? _hudRollUpdate;
    private float _hudRoll;
    private float CaptureHudRoll(ServerShipUpdate update)
    {
        if (!ReferenceEquals(update, _hudRollUpdate))
        { _hudRollUpdate = update; _hudRoll = HudWireValues.ReadAttitude(update).GetRollDegrees(); }
        return _hudRoll;
    }

    private readonly record struct HudLifeState(bool Docked, bool Dead, bool Ghost);
    private HudLifeState CaptureHudLife(ClientWorld world, ShipEntity? entity, bool docked)
        => new(entity?.Latest is not null ? entity.StationId >= 0 : docked,
            entity?.Latest is not null && entity.IsDead, world.OwnIsGhost);

    private string? _podReturnInstruction;
    private KeyBinding _podBaseBinding, _podAutopilotBinding;
    private string PodReturnInstruction()
    {
        var baseBinding = KeyBindingStore.Instance.Map.BindingOf("TargetFriendlyBaseNearest");
        var autopilotBinding = KeyBindingStore.Instance.Map.BindingOf("ToggleAutopilot");
        if (_podReturnInstruction is null || baseBinding != _podBaseBinding || autopilotBinding != _podAutopilotBinding)
        {
            _podBaseBinding = baseBinding; _podAutopilotBinding = autopilotBinding;
            _podReturnInstruction = $"{baseBinding.Label} / {autopilotBinding.Label} AUTOPILOT TO BASE";
        }
        return _podReturnInstruction;
    }

    private double _hudHitUntil;
    // Existing desktop rule (P463): the own pilot is the hit source, another
    // target, in the own sector. Keep the 160 ms pulse independent of playback.
    private void CaptureHudHitConfirmation(IReadOnlyList<HitSoundEntity> events, short? myShipId, short? mySector)
    {
        for (int i = 0; i < events.Count; i++)
            if (events[i].SourceId == myShipId && events[i].TargetId != myShipId && events[i].ClusterId == mySector)
            { _hudHitUntil = _nowSeconds + .16; return; }
    }
}
