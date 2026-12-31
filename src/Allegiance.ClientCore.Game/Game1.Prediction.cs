using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame;

// P508 — the own-ship simulation wiring (replaces the P447b predictor wiring).
// Split into its own partial-class file so the per-frame bookkeeping (server-clock
// feed, hull re-config, first-sight seed, SHIP_RESET re-seed, hard-transition
// freeze/resume) stays together and clear.
//
// Native's own-ship model: the client FLIES ITS OWN SHIP LOCALLY every frame with
// the port's flight step (ShipKinematics, P448a) and the side-GA-scaled hull stats,
// and tells the server where it is (P507 server sanity-checks + SHIP_RESET). The
// rendered own-ship pose IS that local simulation, at full frame rate, with NO
// reconciliation / blending / snap (the P447/P502/P505 OwnShipPredictor is retired).
// Divergence is corrected only by the server's real SHIP_RESET, which snaps the sim
// to the server pose + a new cookie.
//
// Lifecycle (all on the main thread; the "gate" is _session.Gate, the same lock the
// receive thread upserts world.Ships under, so reading ShipEntity.Latest /
// LastUpdateTick / Cookie / HasPendingReset here is race-safe):
//   1. Each frame this runs UNDER THE GATE (right before the render pose is read):
//      feed the server clock, (re)configure the hull, seed the sim at first sight,
//      apply any received SHIP_RESET (snap + new cookie), and the hard-transition
//      freeze/resume edges. The sim itself is STEPPED in FlightInput with the exact
//      controls sent that frame (also on the main thread, outside the gate).
//   2. The render pose / camera / HUD read the simulated pose via _ownSim.
//   3. At the 0.15 s cadence, FlightInput sends a native SHIP_UPDATE from the sim
//      pose + _ownShipCookie + _ownServerClock time.
public sealed partial class Game1
{
    private Allegiance.Core.Wire.ExpandedPartData? _ownBoostPart;
    private short _ownBoostHull = -1;
    private float _ownFuelSeen;
    /// <summary>P1003 — the own ship's mounted afterburner PART TYPE, the source
    /// of native's <c>GetAfterburnerSoundID</c> (its <c>InteriorSound</c> /
    /// <c>ExteriorSound</c>, <c>WinTrek/trekigc.cpp:1115-1130</c>). Null when no
    /// afterburner is mounted (a pod, a removed loadout) — the loop is then NA.
    /// Refreshed by <see cref="ConfigureOwnBooster"/> every frame before the
    /// sound pass reads it.</summary>
    private DataPartTypeIGC.Afterburner? _ownBoostType;

    private void ConfigureOwnBooster(ShipEntity mine, ServerShipUpdate update)
    {
        Allegiance.Core.Wire.ExpandedPartData? mounted = null;
        foreach (var part in mine.Loadout ?? [])
            if (ResolveFlightPart(part.PartId)?.EquipmentType == EquipmentType.Afterburner) { mounted = part; break; }
        // The game burns its own fuel between the updates; only a refill may raise it.
        bool refilled = update.FuelFraction > _ownFuelSeen + .02f;
        _ownFuelSeen = update.FuelFraction;
        if (_ownBoostHull == mine.HullId && mounted == _ownBoostPart && !mine.HasPendingReset)
        {
            if (refilled && _ownBoostType is not null) _ownSim.Refuel(update.FuelFraction * (_shopCatalog?.Hulls.FirstOrDefault(h => h.HullId == mine.HullId).MaxFuel ?? 0));
            return;
        }
        _ownBoostPart = mounted;
        _ownBoostHull = mine.HullId;
        var hull = _shopCatalog?.Hulls.FirstOrDefault(h => h.HullId == mine.HullId);
        var constants = _shopCatalog?.Core?.Constants.FloatConstants;
        float rate = constants is { Length: > 10 } ? constants[10] : 1;
        var type = mounted is { } p ? ResolveFlightPart(p.PartId)?.Type as DataPartTypeIGC.Afterburner : null;
        _ownBoostType = type;   // P1003 — the loop's per-mount interior/exterior SoundIDs
        _ownSim.SetAfterburner(type, mounted?.FractionMounted ?? 255, update.FuelFraction * (hull?.MaxFuel ?? 0), rate, mine.HasPendingReset ? update.Power : 0,
            thrustFactor: _session.World.GlobalAttributesFor(_session.World.MySideId ?? -1).Get(GlobalAttributeSet.Thrust));
    }
    /// <summary>
    /// P508 — drive the own-ship local simulation from the real client world for
    /// this frame. MUST be called under <c>_session.Gate</c> (with the own ship's
    /// <paramref name="mine"/> and its current <paramref name="up"/>), immediately
    /// before the render pose is read, so the sim is seeded from the latest
    /// authoritative state and any hard-transition freeze/resume / SHIP_RESET is
    /// applied first. Steps:
    /// <list type="number">
    /// <item>Feed the own-ship server clock from the pose's tick slot (so a native
    /// SHIP_UPDATE can be stamped with server-converted time).</item>
    /// <item>Reconfigure the hull/afterburner when it first becomes known or changes
    /// (respawn / lifepod / hull swap), so the simulation uses the real stats.</item>
    /// <item>Seed the simulation from the server pose at first sight, adopting the
    /// ship cookie.</item>
    /// <item>Apply a received <c>SHIP_RESET</c>: snap the simulation to the server's
    /// authoritative pose and adopt the new cookie (the server ignores further
    /// updates until we echo it).</item>
    /// <item>Apply the hard-transition freeze/resume edges (dock, death,
    /// warp / sector change), seeding the sim to the server pose across each
    /// discontinuity and holding it until it settles. (P781: a ripcord is no
    /// longer a freeze — the ship flies the frozen flight model.)</item>
    /// </list>
    /// </summary>
    private void UpdateOwnShipSimulation(ClientWorld world, ShipEntity mine, ServerShipUpdate up)
    {
        // 1 — (the server clock is fed from FM_CS_PING echoes in PumpServerClock, not
        //    from the pose tick slot — that slot is a loop counter, not seconds).

        // 2 — hull/afterburner: (re)configure only when the hull identity changes.
        if (TryResolveOwnSimulationHull(world, mine) is { } rs &&
            (mine.HullId != _ownSimHullId || rs.AfterburnerMaxThrust != _ownSimAbThrust))
        {
            _ownSim.SetHull(rs.Stats, rs.AfterburnerMaxThrust);
            _ownSimHullId = mine.HullId;
            _ownSimAbThrust = rs.AfterburnerMaxThrust;
            if (_ownSimSeeded)
                Console.WriteLine("[sim] hull reconfigured (respawn/lifepod/hull-swap)");
            // P522 — a hull change (buy-a-new-hull at the hangar, respawn,
            // lifepod) legitimately changes the hull/shield fractions the wire
            // reports (new hull's starting shield vs the old hull's full one);
            // that is a transition, not damage — abandon the flash baseline so
            // the change never false-arms the red damage flash.
            _flashTracker.ResetBaseline();
        }

        ConfigureOwnBooster(mine, up);
        _ownSim.SetEngineShare(world.PartDamage.EngineShare(mine.ShipId));   // MA-045

        // Adopt the current ship cookie every frame (pick up SET_CLUSTER at join and
        // warp, and SHIP_RESET renewals) — the send path echoes this.
        _ownShipCookie = mine.Cookie;

        // 3 — first sight: seed the simulation from the server pose and start flying.
        if (!_ownSimSeeded)
        {
            SeedSimFrom(up);
            _ownSimSeeded = true;
            Console.WriteLine("[sim] seeded from server pose " + up.Position);
        }

        // 4 — SHIP_RESET: the server rejected our pose; snap to its authoritative pose
        // and adopt the new cookie (updates are ignored until we echo it).
        if (mine.HasPendingReset)
        {
            SeedSimFrom(up);
            world.ClearOwnShipResetFlag(mine.ShipId);
            _shipResetCount++;
            Console.WriteLine($"[sim] SHIP_RESET #{_shipResetCount} — snapped to server pose, cookie 0x{mine.Cookie:X2}");
            // P522 — the reset snap legitimately jumps the wire pose/health
            // (and rotates the cookie); that is a correction, not damage, so
            // abandon the flash baseline so the snap never reads as a hit.
            _flashTracker.ResetBaseline();
        }

        // 4.5 — EJECT (P540): the server broadcast our ship turning into a
        // drifting Lifepod hull. Snap the sim to the pod pose (hull reconfigure
        // in step 2 already adopted the lifepod's stats; this re-seeds the pose
        // + native roll spin) and engage the rescue autopilot toward the nearest
        // friendly station/probe. The pod is alive and in flight, so the freeze
        // logic below leaves it unfrozen.
        if (mine.HasPendingEject)
            HandleOwnShipEject(world, mine);

        // 5 — hard-transition freeze/resume. Each discrete discontinuity seeds the sim
        // to the held server pose and freezes it; once the condition clears, Resume
        // re-arms it and the sim continues from that (server) pose.
        if (_ownSimLastSectorId == -1)
            _ownSimLastSectorId = mine.SectorId;   // first sight: not a transition
        bool sectorChanged = mine.SectorId != _ownSimLastSectorId;
        if (sectorChanged) _ownSimLastSectorId = mine.SectorId;   // latch the new sector

        // P781 — native CshipIGC::SetCluster drops the ripcord model on every
        // cluster move (SetRipcordModel(NULL), Igc/shipIGC.h:200-210). The port's
        // ripcord teleport sends the owner no SET_CLUSTER (PerformRipcordTeleport
        // only moves the ship; the client learns the new sector from SHIP_STATUS),
        // so ClientWorld's own-SET_CLUSTER clear never fires for it: clear here on
        // the own sector-change edge, or the landed ship would keep flying the
        // frozen model (no stick) until the 2 s safety expiry.
        if (sectorChanged && world.RipcordActive)
        {
            world.ClearRipcord();
            Console.WriteLine("[sim] ripcord state cleared on own sector change (native SetCluster -> SetRipcordModel(NULL))");
        }
        // P781 — engage the native frozen flight model while a ripcord countdown
        // runs (native sets the client-side ripcord model on ACTIVATE,
        // appmsg.cpp:940-944, and every CshipIGC with a model runs the frozen
        // ExecuteShipMove: turn rates pinned, drag-only, shipIGC.cpp:2885-3037).
        // The ship keeps FLYING locally from its current state — no re-seed, no
        // freeze at the activation edge (the client is the authority on its own
        // pose; native does not snap) — and keeps sending SHIP_UPDATE (native
        // SendUpdate gates only on flyingF(), clintlib.cpp:1815-1866). The
        // teleport itself is still handled by the sectorChanged freeze/re-seed
        // below and the SHIP_RESET path. RipcordActive survives the countdown's
        // zero (native pins at 0 until the server moves the ship,
        // shipIGC.cpp:286-294) into the port's 2 s safety window
        // (RipcordLeadup.SafetyGraceSeconds) — see Game1.RipcordStatusLabel.
        _ownSim.SetRipcording(world.RipcordActive);

        bool freeze =
            mine.StationId != -1        // docked (own ship off the flight stream; hangar screen)
            || mine.IsNotVisible        // dead / gone (pose meaningless until respawn)
            || sectorChanged;           // warp / sector change / teleport discontinuity
        // (P781 — world.RipcordActive is deliberately NOT a freeze reason any
        // more: a ripcording ship flies the frozen flight model above instead
        // of holding still, exactly native's behaviour.)

        if (freeze)
        {
            if (!_ownSim.Frozen)
            {
                SeedSimFrom(up);         // hold the authoritative pose across the transition
                _ownSim.Freeze();
                // P522 — remember the last server update tick at the freeze, so
                // the resume edge can tell when a FRESH authoritative update
                // (the post-undock SET_CLUSTER launch pose) has arrived and
                // re-seed from it instead of the stale pre-transition pose.
                _ownSimFrozenAtTick = mine.LastUpdateTick;
                Console.WriteLine("[sim] freeze: " +
                    (mine.StationId != -1 ? "docked"
                     : mine.IsNotVisible ? "dead"
                     : "warp/sector-change/teleport"));
                // P522 — dock/death are transitions, not damage; abandon the
                // flash baseline (a docked ship's held fractions differ from
                // the pre-dock ones only by a legitimate transition).
                _flashTracker.ResetBaseline();
            }
        }
        else if (_ownSim.Frozen)
        {
            // P522 — resume from the server's CURRENT authoritative pose, never
            // the stale pre-transition pose. On undock/launch the server places
            // the ship at the station's real launch point and sends SET_CLUSTER
            // (Server.PerformUndock, Server.Docking.cs) which updates `up`; on
            // warp/sector-change/respawn it similarly sends the post-jump pose.
            // Resuming from the frozen pre-transition pose instead sent the
            // first native SHIP_UPDATE ~700 m off the launch point, got it
            // rejected, and SHIP_RESET teleported the ship on every launch —
            // the recurring undock SHIP_RESET (3 consecutive launches in the
            // live log). Gate the re-seed on a FRESH server update having
            // arrived since the freeze (mine.LastUpdateTick != the tick
            // recorded at freeze), so we never resume from a stale pose even
            // when the undock's SHIP_STATUS(NA) clears StationId a frame before
            // the launch SET_CLUSTER lands. Re-seeding then resuming guarantees
            // the first post-transition SHIP_UPDATE matches the server pose →
            // zero rejects, zero SHIP_RESETs.
            if (mine.LastUpdateTick != _ownSimFrozenAtTick)
            {
                SeedSimFrom(up);
                _ownSim.Resume();
                Console.WriteLine("[sim] resume (transition settled; re-seeded from server pose)");
                // P522 — undock/launch is a transition, not damage; abandon the
                // flash baseline so the launch's new-hull values never false-
                // arm the red damage flash.
                _flashTracker.ResetBaseline();
            }
            // else: no fresh authoritative update yet — stay frozen this frame.
        }

        // 6 — OS2: the stations and rocks around the pose just settled.
        UpdateOwnContacts(world, mine);
    }

    private OwnShipContacts? _ownContacts;
    private CollisionShapes? _contactShapes;
    private ClientWorld.ContactKey _ownContactKey;
    private short _ownContactSector = -1;

    /// <summary>OS2 — tell the local simulation what the own ship can bounce off this frame. Under the gate. While the
    /// ship is held (docked, dead, between sectors) there is nothing. Shapes come only from the main artwork, like the
    /// server's (a look can not replace them).</summary>
    private void UpdateOwnContacts(ClientWorld world, ShipEntity mine)
    {
        var contacts = _ownSim.Contacts = _ownContacts ??= new();
        var shapes = _contactShapes ??= new(ReadCollisionShape);
        shapes.Collect();
        if (_ownSim.Frozen || !_ownSim.HaveHull || mine.ParentId >= 0
            || _shopCatalog is not { Core: { } core, StationTypes: { } types } || !core.HullTypes.TryGetValue(mine.HullId, out var hull))
        {
            contacts.Clear();
            _ownContactKey = default;
            return;
        }
        if (_ownContactSector != mine.SectorId)
        {
            _ownContactSector = mine.SectorId;
            shapes.RetryMissing();
        }
        // The same constant as the server's boarding rule (Sector.DownedShieldFraction).
        world.FillOwnShipContacts(contacts, ref _ownContactKey, mine.SectorId, hull, shapes, types, core.Constants.FloatConstants[5]);
    }

    // OS4 — how far the own ship is ahead of its picture. Zero but for a fifth of a second after a hard push.
    private Allegiance.Core.Collision.Vector3 _ownDrawnBehind;
    // OS4 — the last picture's camera, seen from the drawn ship; zero when it did not hang on it.
    private Allegiance.Core.Collision.Vector3 _ownEye;

    /// <summary>OS4 — the own ship as it is drawn: where the simulation has it, but gliding out of the push of a bounce.
    /// Once for each picture, after <see cref="UpdateOwnShipSimulation"/>. Only for what is seen and heard; shots, aim,
    /// sight and the wire use <c>_ownSim</c> (<see cref="OwnRealPose"/>).</summary>
    private Allegiance.Core.Collision.Vector3 OwnDrawnPosition(double wallSeconds)
    {
        var real = _ownSim.Position;
        _ownDrawnBehind = _ownContacts?.DrawnBehind(real, _ownSim.Orientation, _ownEye, (float)wallSeconds) ?? default;
        return real - _ownDrawnBehind;
    }

    /// <summary>OS4 — tell the next glide where this picture's camera is, so that it is not left inside a wall.</summary>
    private void RememberOwnEye(Microsoft.Xna.Framework.Vector3 eye, Microsoft.Xna.Framework.Vector3 ship, bool hangsOnShip) =>
        _ownEye = hangsOnShip && _cameraMode is (Rendering.CameraMode.Cockpit or Rendering.CameraMode.Chase)
            ? new(eye.X - ship.X, eye.Y - ship.Y, eye.Z - ship.Z) : default;

    /// <summary>OS4 — back from the drawn own ship to the real one, where the shots leave from.</summary>
    private Flight.PredictedPose OwnRealPose(Flight.PredictedPose drawn) => drawn with { Position = drawn.Position + _ownDrawnBehind };

    private Allegiance.Core.Collision.CvhFile? ReadCollisionShape(string model)
    {
        string path = model + ".cvh";
        return _assets.Exists(path) ? Allegiance.Core.Collision.CvhReader.Parse(Assets.AssetSources.ReadAllText(_assets, path)) : null;
    }

    /// <summary>Seed the local simulation from a server pose and resume flying.</summary>
    private void SeedSimFrom(ServerShipUpdate up)
        => _ownSim.Seed(up.Position, up.Velocity, up.Orientation, up.TurnRates);

    // Own and remote ships must advance on the same simulation clock under TiDi.
    private void StepOwnShipSimulation(double wallSeconds, ControlData controls, int stateM)
        => _ownSim.Step((float)(wallSeconds * _session.World.TimeScale), controls, stateM);

    private long _ownClockConnectionGeneration = -1;
    private bool _ownClockInitialPingSent;

    /// <summary>Ask a new connection for its clock at once. The world keeps the clock itself
    /// (<c>ClientWorld.ServerClock</c>, SC1): it hears every PING and every change of rate, and a new connection
    /// clears it.</summary>
    private void PumpServerClock()
    {
        lock (_session.Gate)
        {
            if (_ownClockConnectionGeneration != _session.ConnectionGeneration)
            {
                _ownClockConnectionGeneration = _session.ConnectionGeneration;
                _ownClockInitialPingSent = false;
            }
            // Bootstrap immediately instead of waiting up to six seconds for the
            // native keep-alive. All subsequent pings remain session-owned.
            if (!_ownClockInitialPingSent && _session.Connected)
            {
                _session.SendPing();
                _ownClockInitialPingSent = true;
            }
            _session.TakePingEchoes();
        }
    }

    /// <summary>
    /// P508 — emit the native <c>FM_C_SHIP_UPDATE(24)</c> at the native 0.15 s
    /// cadence (<c>c_dsecUpdateClient</c>) from the local simulation: server-converted
    /// time, the current ship cookie, and the full pose (position / orientation /
    /// velocity / turn rates / power) plus the controls/stateM the sim is flying with.
    /// Runs after the pose gather (clock fed, cookie adopted, SHIP_RESET applied) on
    /// the main thread. No-op while the ship is frozen (docked / dead /
    /// warp) or not armed (turret gunner), unseeded, or before a server-clock estimate
    /// exists (pre-flight; controls flow via the mission start only once flying).
    /// P781: a ripcording ship is NOT frozen — it flies the frozen flight model and
    /// keeps sending (native SendUpdate gates only on flyingF(), clintlib.cpp:1815).
    /// Matches native: no send-on-control-change (<c>smSendUpdateNow</c> is commented
    /// out natively) — only the cadence, each emission carrying the controls in effect
    /// at that instant.
    /// </summary>
    /// <param name="sendNow">P1164, not native: send without waiting for the cadence. Only the Crystal Lance's
    /// one-shot press asks for it.</param>
    private void MaybeSendOwnShipUpdate(bool sendNow = false)
    {
        // P518 — compute send ELIGIBILITY and log the stop/resume edges (with the
        // reason) so a silent "client stopped sending" is never invisible again.
        string? blockedReason = null;
        if (!_ownShipSendArmed) blockedReason = "not armed (turret gunner)";
        else if (!_ownSim.HaveHull) blockedReason = "no hull resolved yet";
        else if (_ownSim.Frozen) blockedReason = "sim frozen (docked/dead/warp)";
        else if (!_ownServerClock.Ready) blockedReason = "no server-clock estimate yet";

        bool eligible = blockedReason is null;
        if (eligible != _ownShipEligible)
        {
            _ownShipEligible = eligible;
            Console.WriteLine(eligible
                ? "[sim] RESUMED sending native SHIP_UPDATE"
                : $"[sim] STOPPED sending native SHIP_UPDATE: {blockedReason}");
        }
        if (!eligible) return;

        if (!_shipSendCadence.Update(_nowSeconds) && !sendNow) return;

        var payload = ClientShipUpdate.FromLocalPose(
            _ownServerClock, _ownServerClock.ClientTimeSeconds(ClientNowMilliseconds),
            _ownSim.Position, _ownSim.Velocity, _ownSim.Orientation,
            _ownSim.StateM, _ownSim.Controls, _ownSim.TurnRates,
            _ownSim.Power);
        _session.SendShipPose(payload.Time, _ownShipCookie, payload);
    }

    /// <summary>
    /// P508 — resolve the own ship's already-effective hull stats (hull record × the
    /// local side's global-attribute factors, identity when the side is unknown) plus
    /// the mounted afterburner's max thrust (from the own ship's Loadout, resolved via
    /// the shop catalogue — 0 when absent or unresolvable). Mirrors the P448b remote
    /// resolver but reads the OWN loadout so the simulation boosts realistically under
    /// the afterburner. Returns null when the hull record isn't in the (possibly
    /// absent) catalogue yet — the simulation then waits for a later update.
    /// </summary>
    private (ShipDeadReckoner.HullStats Stats, float AfterburnerMaxThrust)? TryResolveOwnSimulationHull(ClientWorld world, ShipEntity mine)
    {
        var cat = _shopCatalog;
        if (cat is null) return null;
        DataHullTypeIGC? hull = null;
        foreach (var h in cat.Hulls)
            if (h.HullId == mine.HullId) { hull = h; break; }
        if (hull is null) return null;

        var gas = world.GlobalAttributesFor(world.MySideId ?? -1);
        var stats = ShipDeadReckoner.HullStats.FromHull(
            hull.Value,
            gas.Get(Allegiance.Core.Model.GlobalAttributeSet.Thrust),
            gas.Get(Allegiance.Core.Model.GlobalAttributeSet.MaxSpeed),
            gas.Get(Allegiance.Core.Model.GlobalAttributeSet.TurnRate),
            gas.Get(Allegiance.Core.Model.GlobalAttributeSet.TurnTorque));

        // The own ship's mounted afterburner max thrust: scan the real Loadout
        // (BUY_LOADOUT_ACK-granted) for an Afterburner part and use its MaxThrust;
        // 0 = absent / unresolvable (behaviourally identical to no afterburner).
        float abMax = 0f;
        if (mine.Loadout is { Count: > 0 } lo)
        {
            foreach (var p in lo)
            {
                foreach (var pt in cat.Parts)
                {
                    if (pt.PartId != p.PartId) continue;
                    if (pt.Type is DataPartTypeIGC.Afterburner ab) { abMax = ab.MaxThrust * gas.Get(GlobalAttributeSet.Thrust); }
                    break;
                }
            }
        }
        return (stats, abMax);
    }
    /// <summary>
    /// P448b — the <see cref="ClientWorld.RemoteShipHullResolver"/> body: effective
    /// hull stats for a REMOTE ship from the loaded shop-catalogue hull record × that
    /// ship's side's global-attribute factors (identity when the side is unknown —
    /// exactly how the server treats a sideless ship, per <c>ShipDeadReckoner.HullStats.FromHull</c>),
    /// plus the afterburner max thrust. Registered on ClientWorld at construction so
    /// the dead-reckoner can (re-)seed each remote ship from real hull data.
    /// Returns null when the hull record isn't in the (possibly absent) catalogue yet
    /// — the ship is then rendered on its raw pose until a later update resolves it.
    /// Afterburner is treated as ABSENT (0) for remote ships: the client has no
    /// reliable per-ship part/loadout table for arbitrary ships (P448a §5), and a null
    /// afterburner is behaviourally identical to native's no-afterburner branch —
    /// documented, harmless over ≤1 tick of extrapolation.
    /// </summary>
    private (Allegiance.ClientCore.Flight.ShipDeadReckoner.HullStats Stats, float AfterburnerMaxThrust)?
        ResolveRemoteHullStats(short sideId, short hullId)
    {
        var cat = _shopCatalog;
        if (cat is null) return null;
        DataHullTypeIGC? hull = null;
        foreach (var h in cat.Hulls)
            if (h.HullId == hullId) { hull = h; break; }
        if (hull is null) return null;

        var gas = _session.World.GlobalAttributesFor(sideId);
        var stats = Allegiance.ClientCore.Flight.ShipDeadReckoner.HullStats.FromHull(
            hull.Value,
            gas.Get(Allegiance.Core.Model.GlobalAttributeSet.Thrust),
            gas.Get(Allegiance.Core.Model.GlobalAttributeSet.MaxSpeed),
            gas.Get(Allegiance.Core.Model.GlobalAttributeSet.TurnRate),
            gas.Get(Allegiance.Core.Model.GlobalAttributeSet.TurnTorque));
        return (stats, 0f);   // afterburner absent for remote ships (see doc above)
    }

}
