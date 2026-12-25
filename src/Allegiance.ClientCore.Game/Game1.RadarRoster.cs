using Allegiance.Core.Sim;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    // P1126: one native roster, compiled by both presentation heads. Per-head
    // adapters supply the captured world, real camera/poses and compose state.
    private static bool IsExternalFlightCamera(CameraMode mode) =>
        mode is CameraMode.Chase or CameraMode.External
            or CameraMode.ExternalTurret or CameraMode.ExternalMissile
            or CameraMode.ExternalFlyBy or CameraMode.ExternalFlyByTarget
            or CameraMode.ExternalOrbit or CameraMode.ExternalTarget
            or CameraMode.ExternalBase or CameraMode.ExternalStation
            or CameraMode.ExternalOverride;

    private readonly HudAutoLevel _hudAutoLevel = new();
    private double _nextHudAutoSample;

    /// <summary>P836 — sample the in-sector ship count and resolve the Auto HUD
    /// level. Runs at most once a second (wall-clock) so the resolver's
    /// hysteresis hold is stable across frame rates. When a MANUAL level is set
    /// this just keeps <see cref="HudSettings.ActiveLevel"/> agreeing with it.</summary>
    private void UpdateHudAutoLevel(double now)
    {
        if (now < _nextHudAutoSample) return;
        _nextHudAutoSample = now + 1.0;
        var world = _session.World;
        int ships = 0;
        lock (_session.Gate)
        {
            if (RenderShipId(world) is not { } me)
            { _hudSettings.ActiveLevel = _hudSettings.Level == HudLevel.Auto ? _hudAutoLevel.Level : _hudSettings.Level; return; }
            if (!world.Ships.TryGetValue(me, out var ownEnt))
            { _hudSettings.ActiveLevel = _hudSettings.Level == HudLevel.Auto ? _hudAutoLevel.Level : _hudSettings.Level; return; }
            short mySector = RenderSector(ownEnt.SectorId);
            // Count living, visible craft in MY sector (same filter the radar
            // uses) — the brief's "ships in the player's sector".
            foreach (var (id, ship) in world.Ships)
            {
                if (id == me || !ship.Visible || ship.ParentId >= 0) continue;
                if (ship.SectorId != mySector) continue;
                ships++;
            }
        }
        if (_hudSettings.Level != HudLevel.Auto) { _hudSettings.ActiveLevel = _hudSettings.Level; return; }
        bool changed = _hudAutoLevel.Advance(now, ships);
        _hudSettings.ActiveLevel = _hudAutoLevel.Level;
        if (changed)
            Console.WriteLine($"[monogame] HUD AUTO → {HudLevels.Label(_hudAutoLevel.Level)} ({ships} ships in sector)");
    }

    private RadarMode _radarMode = RadarMode.Default;
    private bool _cycleRadarKeyWasDown;
    private readonly List<HudContact> _drawRadarContacts = new();
    private readonly List<RadarLabelModel.NearestEnemyCandidate> _nearestEnemyScratch = new();
    private readonly bool _radarProofEnabled = Environment.GetEnvironmentVariable("ALLEGIANCE_RADAR_PROOF") == "1";
    private string? _radarProofLine;
    private Rendering.RadarIconNameCache? _radarIconNames;

    // Native TK_CycleRadar: WinTrek/WinTrek.cpp:9955-9975. Both heads use
    // the same held-key/composing gate and the same state.
    private void HandleRadarKey(KeyboardState keys, bool composing)
    {
        bool down = ActionDown(keys, "CycleRadar");
        if (!composing && down && !_cycleRadarKeyWasDown)
        {
            _radarMode = RadarLod.Next(_radarMode);
            RadarModeChanged();
            Console.WriteLine($"[monogame] radar mode: {RadarLod.Label(_radarMode)}");
        }
        _cycleRadarKeyWasDown = down;
    }
    private ShopCatalog? _radarTechCatalog;
    private Allegiance.Core.Model.StaticCore? _radarTechCore;
    private readonly Dictionary<byte[], Allegiance.Core.Model.TechTreeBitMask> _radarPartTechs = new();
    private Allegiance.Core.Model.TechTreeBitMask RadarEffectTechs(byte[] effects)
    {
        // HUD-4b: catalogue definitions are immutable; retain their converted
        // masks alongside the existing part-id cache, never clone them per RAF.
        if (!ReferenceEquals(_radarTechCatalog, _shopCatalog) || !ReferenceEquals(_radarTechCore, RadarFrame.MissionCore))
        { _radarPartTechs.Clear(); _radarTechCatalog = _shopCatalog; _radarTechCore = RadarFrame.MissionCore; }
        if (_radarPartTechs.TryGetValue(effects, out var mask)) return mask;
        mask = Allegiance.Core.Model.TechTreeBitMask.FromBytes(effects);
        _radarPartTechs.Add(effects, mask);
        return mask;
    }

    // Snapshot native radar inputs under the session gate (desktop) or the
    // single browser event loop; no receive-owned entities escape to drawing.
    private void CaptureRadarShips(FlightRenderSnapshot frame, short me, short sector)
    {
        var world = _session.World;
        frame.Ships.Clear(); frame.OwnLoadout.Clear();
        short side = frame.Identity.Side ?? -1;
        bool fade = _visuals.IsOn(VisualFlags.ContactMarkerFadeKey);
        void Add(short id, ShipEntity ship)
        {
            bool visible = ship.Visible && ship.ParentId < 0 && ship.SectorId == sector;
            if ((!visible && id != me) || ship.Latest is not { } up) return;
            if (id == me && ship.Loadout is { } loadout) frame.OwnLoadout.AddRange(loadout);
            int? rip = world.TryGetRemoteRipcord(id, out long start)
                ? RadarOverlayRules.FriendlyRipcordSeconds(false, ship.SideId == side, true, start,
                    (long)(world.NowSeconds() * 1000), RipcordDurationSecondsFor(world, ship)) : null;
            frame.Ships.Add(id, new(ship.HullId, ship.SideId, ship.WingId, ship.CharacterName,
                ship.CarriedFlagSideId, up, RadarOverlayRules.PilotTypeOf(ship.Player),
                RadarLabelModel.ShowDetectionEyeFor(ship, side, false), visible, rip,
                fade ? ContactMarkerFade.At(world.NowSeconds() - ship.SeenSince) : 1f));
        }
        if (world.Ships is Dictionary<short, ShipEntity> ships)
            foreach (var (id, ship) in ships) Add(id, ship);
        else // shared bot view; desktop/browser presentation use the dictionary
            foreach (var (id, ship) in world.Ships) Add(id, ship);
    }

    private float RipcordDurationSecondsFor(ClientWorld world, ShipEntity ent)
    {
        if (_shopCatalog is not { } catalog) return 0f;
        float ripcordSpeed = 0f;
        for (int i = 0; i < catalog.Hulls.Count; i++)
            if (catalog.Hulls[i].HullId == ent.HullId) { ripcordSpeed = catalog.Hulls[i].RipcordSpeed; break; }
        if (ripcordSpeed <= 0f) return 0f;
        float ga = world.GlobalAttributesFor(ent.SideId)
            .Get(Allegiance.Core.Model.GlobalAttributeSet.RipcordTime);
        return ga > 0f ? ripcordSpeed / ga : ripcordSpeed;
    }

    /// <summary>
    /// P250 — gather the nearby objects in the local player's CURRENT sector
    /// (ships, stations, warps) under the Gate lock, project each to screen via
    /// <see cref="RadarProjection"/>, apply the native LOD filters and draw them
    /// through <see cref="RadarBracketRenderer"/>. HUD-4 adds the own-ship marker,
    /// missile/probe/mine/treasure/tech contacts, ordinary asteroids and the
    /// native per-kind LOD presence rules. Native has no distance fade
    /// (radarimage.cpp:689-700 is commented out), so contacts are full opacity.
    /// No new wire/data plumbing: this reuses the exact per-sector filtering the
    /// draw loops already do (<c>ClusterId/SectorId == mySector</c>).
    /// </summary>


    private void DrawRadar(Matrix view, Matrix proj, Vector3 cameraEye, double timeSeconds)
        => BuildRadarRoster(view, proj, cameraEye, RadarViewport, timeSeconds);

    private void BuildRadarRoster(Matrix view, Matrix proj, Vector3 cameraEye, Viewport vp, double timeSeconds)
    {
        var world = RadarFrame;
        float w = vp.Width, h = vp.Height;
        // Native c_flBorderSide = 10 px (WinTrek/radarimage.h:20): the radar
        // image rect is shrunk by it before the eye-space clamp and it is the
        // constant in the native round-radar radius (WinTrek.cpp:7726).
        const float inset = RadarBracketLayout.NativeBorderSide;
        // Native has no distance-alpha fade (radarimage.cpp:689-700 is commented
        // out), so every contact is full opacity; pinned by the parity test.
        const float op = RadarBracketLayout.NativeContactOpacity;

        // P495 — resolve this frame's investment-pane model + the hovered
        // station-type bucket's build mask (native SetInvestAsteroid). Builds
        // the model here (before the pane draw reuses it) so the radar's
        // build-spot highlight and the pane list always agree this frame.

        // P436 — the selected-target highlight. Resolve the player's current
        // _autoTarget to its radar-contact type.
        var sel = _autoTarget;
        var selType = sel?.Kind switch
        {
            TargetKind.Ship => RadarBracketRenderer.RadarContactType.Ship,
            TargetKind.Station => RadarBracketRenderer.RadarContactType.Station,
            TargetKind.Asteroid => RadarBracketRenderer.RadarContactType.Asteroid,
            TargetKind.Warp => RadarBracketRenderer.RadarContactType.Warp,
            TargetKind.Probe => RadarBracketRenderer.RadarContactType.Probe,
            TargetKind.Treasure => RadarBracketRenderer.RadarContactType.Treasure,
            _ => (RadarBracketRenderer.RadarContactType?)null,
        };

        if (world.Identity.Reference is not { } me || !world.Ships.TryGetValue(me, out var ownEnt)) return;
        var radarMode = _radarMode;
        short mySide = world.Identity.Side ?? -1;
        // Native bRangeLabels = !CommandCamera (radarimage.cpp:523-524). It
        // suppresses the range text AND is the gate for the nearest-enemy
        // lookup (radarimage.cpp:582-583) — HUD-5b no longer resolves a
        // nearest enemy in the command camera / every mode.
        bool commandCamera = RadarCommandCamera;
        bool rangeLabels = RadarLabelModel.RangeLabelsEnabled(commandCamera);
        bool rangeZero = !rangeLabels;   // native asteroid LOD reuses bRangeLabels
        // P786 — the miner shipload both ore fills divide by
        // (radarimage.cpp:576-577): FloatConstants[c_fcidCapacityHe3 = 7]
        // (default 90) × the OWN side's GA[c_gaMiningCapacity = 19].
        float minerCapacityHe3 = HudWireValues.MinerCapacityHe3(
            _shopCatalog?.Core?.Constants.FloatConstants is { Length: > 7 } fc ? fc[7] : null,
            world.MiningCapacity);
        // P786 — native probe/mine GetTimeFraction reads GetMyLastUpdate()
        // in the client simulation epoch after the session conversion.
        // It is only usable once a PING has seeded that epoch.
        double simSeconds = world.SimSeconds;
        var accepted = world.Accepted;
        var queued = world.Queued;
        float ownRadius = HullLength(ownEnt.HullId) * 0.5f;
        // HUD-12 — native c_maskSubject source: the console's chat-subject
        // list, non-null in every compose state except NotComposing and Shell
        // (console.cpp:2327-2333). P818 makes the individual/group
        // recipients real: the chat states read m_chsChat's ship list and the
        // mouse-command/command states read m_chsCommand's (the port's
        // commandee/group selection), so a picked or dragged set is exactly
        // what the brackets mark.
        var (subjectComposing, subjectShips, subjectTarget, subjectWingId) = RadarSubjects(ownEnt.WingId);
        long radarNowMs = (long)(_nowSeconds * 1000);

        Color? SideColor(short side)
            => world.Colors.TryGetValue(side, out var c) ? new Color(c.R, c.G, c.B) : null;
        HudColor? SideHud(short side)
            => world.Colors.TryGetValue(side, out var c) ? c : null;
        bool OwnOrAllied(short side) => side == mySide || world.Allies.Contains(side);
        bool IsPedestalType(short typeId)
            => _shopCatalog?.StationTypes is { } stationTypes
               && stationTypes.TryGetValue(typeId, out var stationType)
               && stationType.HasCapability(Allegiance.Core.DataStationTypeIGC.SabmPedestal);
        // Native LOD predicates use the adjusted surface separation
        // (radarimage.cpp:626-636); range labels use the centre distance.
        float LodSeparation(float centre, float objectRadius) => TargetContactSurfaceSeparation(centre, ownRadius, objectRadius);

        // HUD-13 — native per-contact bracket-sizing inputs
        // (radarimage.cpp:307-319): GetScreenRadius() from the SAME
        // projection the selected-target / missile-lock bracket uses
        // (ProjectedRadius, Game1.Camera.cs:215) and GetDistanceToEdge()
        // from the placed (possibly edge-clamped) point. Pure value math -
        // no allocation. An off-screen contact takes native's fixed
        // CmdViewMaxIconScreenSize radius (WinTrek.cpp:7876-7878), so only
        // on-screen contacts pay for the projection.
        RadarScreenRadius.ContactBracket Bracketing(
            RadarBracketLayout.RadarSite site, float objectRadius, Vector3 worldPos)
            => TargetContactGeometry(site, objectRadius, worldPos, cameraEye, vp, proj);

        // P828 — the contact's real distance from the RENDER CAMERA eye (not
        // the own-ship centre distance the range line prints). Only the
        // Modern-HUD radar label declutter reads it: the distance fade and the
        // nearest-N order must follow the camera the player is looking through
        // (chase/external cameras sit away from the own ship).
        float CameraRange(Vector3 worldPos) => (worldPos - cameraEye).Length();

        // HUD-16 — the native radar icon surface for each contact
        // (pmodel->GetIcon(), radarimage.cpp:591-593), resolved from the
        // core's per-type iconName through the once-built cache, exactly
        // like native's LoadRadarIcon(name) (trekigc.cpp:2731-2744).
        var iconNames = _radarIconNames;

        // P527 — the radar EYE uses the own-ship RENDER pose (P508 local
        // sim), not the raw 20 Hz ServerShipUpdate pose, so every contact's
        // projection shares the frame's own position. Falls back to the raw
        // update only when the own ship wasn't rendered this frame.
        var ownSimPos = RadarAnchor(me, ownEnt);

        var ownForward = PoseConverter.ToXna(HudWireValues.ReadAttitude(ownEnt.Latest!).GetForward());
        var ownAnchorXna = PoseConverter.ToXna(ownSimPos);
        float? Bearing(Vector3 worldPos) => RadarBearing.Relative(
            ownForward, HudFlightReference.SectorUp, worldPos - ownAnchorXna);

        // HUD-5 — native nearest-enemy bracket: FindTarget(pshipSource,
        // c_ttShip | c_ttEnemy | c_ttNearest) over the current sector
        // (radarimage.cpp:582-583; Igc/common.cpp:470-630). Native only
        // resolves it while bRangeLabels is on, so the command camera never
        // pays for the scan and never draws the bracket.
        short? nearestEnemyId = null;
        if (rangeLabels)
        {
            _nearestEnemyScratch.Clear();
            foreach (var (id, ship) in world.Ships)
            {
                if (id == me || !ship.RadarVisible) continue;
                var enemyPos = RadarAnchor(id, ship);
                float distance = (ownSimPos - enemyPos).Length();
                _nearestEnemyScratch.Add(new(id,
                    Enemy: ship.SideId != mySide && !world.Allies.Contains(ship.SideId),
                    DistanceSquared: distance * distance));
            }
            nearestEnemyId = RadarLabelModel.NearestEnemy(_nearestEnemyScratch);
        }

        bool MatchesCommand(QueuedCommandState? command, IgcObjectType type, short id)
            => command is { } c && c.TargetType == type && c.TargetId == id;
        bool MatchesStandin((IgcObjectType Type, short Id)? standin, IgcObjectType type, short id)
            => standin is { } s && s.Type == type && s.Id == id;
        (int? CommandId, bool CommandAccepted) CommandFor(IgcObjectType type, short id)
        {
            if (MatchesCommand(accepted, type, id) || MatchesStandin(world.AcceptedStandin, type, id))
                return (accepted!.Value.CommandId, true);
            if (MatchesCommand(queued, type, id) || MatchesStandin(world.QueuedStandin, type, id))
                return (queued!.Value.CommandId, false);
            return (null, false);
        }
        // RD1 — why this contact matters, for every kind and before the mode filter (native fills maskBrackets at
        // radarimage.cpp:594-673 and reads the mode only at :724). VICTIM_DAMAGED names ships alone, so no other
        // kind can be a threat here; native also counts a probe that shot and a rock or station that was rammed.
        (RadarReasons Reasons, int? CommandId) ReasonsFor(HudContactKind kind, short id, RadarReasons own = RadarReasons.None)
        {
            var type = kind switch
            {
                HudContactKind.Ship => IgcObjectType.Ship, HudContactKind.Station => IgcObjectType.Station,
                HudContactKind.Warp => IgcObjectType.Warp, HudContactKind.Asteroid => IgcObjectType.Asteroid,
                HudContactKind.Probe => IgcObjectType.Probe, HudContactKind.Mine => IgcObjectType.Mine,
                HudContactKind.Missile => (IgcObjectType)2,   // OT_missile, Igc/igc.h; no order in this port names one yet
                _ => IgcObjectType.Treasure,
            };
            var (commandId, isAccepted) = CommandFor(type, id);
            if (commandId is not null) own |= isAccepted ? RadarReasons.Accepted : RadarReasons.Queued;
            if (RadarTargetSelection.IsSelected((RadarBracketRenderer.RadarContactType)kind, id, selType, sel?.Id)
                || MatchesStandin(world.CurrentStandin, type, id)) own |= RadarReasons.Target;
            if (type == IgcObjectType.Ship && _hostileTracker.Threat(id, radarNowMs)) own |= RadarReasons.Threat;
            return (own, commandId);
        }
        static bool Has(RadarReasons reasons, RadarReasons one) => (reasons & one) != 0;

        // Own ship — native c_maskMe marker (radarimage.cpp:733-735). The
        // marker only makes sense when the own hull is actually drawn:
        // external/chase cameras, and only when the own ship projects in
        // front (cockpit would otherwise edge-clamp it to bottom-centre).
        if (RadarOwnHullVisible)
        {
            var ownXna = PoseConverter.ToXna(ownSimPos);
            var ownSite = RadarProjection.Project(
                ownXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            if (ownSite.Placement == RadarBracketLayout.RadarPlacement.OnScreen)
            {
                var ownBracket = Bracketing(ownSite, ownRadius, ownXna);
                var (reasons, commandId) = ReasonsFor(HudContactKind.Ship, me, RadarImportance.Carrying(ownEnt.CarriedFlagSideId));
                _drawRadarContacts.Add(new HudContact(
                    HudContactKind.Ship,
                    new HudPoint(ownSite.Point.X, ownSite.Point.Y),
                    true, op, SideHud(mySide), Has(reasons, RadarReasons.Target), false,
                    // P783 — the native ship All tier labels the own ship too
                    // (bLabel = bStats = true, radarimage.cpp:740-745), so it
                    // carries its real name and its own hull/shield readings;
                    // every other LOD suppresses them again.
                    Name: string.IsNullOrEmpty(ownEnt.CharacterName) ? null : ownEnt.CharacterName,
                    Shield: ownEnt.Latest?.ShieldFraction,
                    Hull: ownEnt.Latest?.HullFraction,
                    IsSelf: true, IsSameSide: true,
                    AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                    Threat: Has(reasons, RadarReasons.Threat),
                    CarriedFlag: Has(reasons, RadarReasons.Flag), CarriedArtifact: Has(reasons, RadarReasons.Artifact),
                    CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                    Range: rangeLabels ? 0 : null,
                    ClipSeparation: LodSeparation(0f, ownRadius),
                    ScreenRadius: ownBracket.ScreenRadius,
                    DistanceToEdge: ownBracket.DistanceToEdge,
                    IconStem: iconNames?.Ship(ownEnt.HullId),
                    CameraDistance: CameraRange(ownXna), RelativeBearingRadians: 0f));
            }
        }

        // Ships — other, living craft in my sector (skip corpses + unknown +
        // parented gunners; a departed ship's stale SectorId would otherwise
        // still match mySector and show on the radar frozen).
        foreach (var (id, ship) in world.Ships)
        {
            if (id == me || !ship.RadarVisible) continue;
            var shipPos = RadarAnchor(id, ship);
            bool isEnemy = ship.SideId != mySide && !world.Allies.Contains(ship.SideId);
            var (reasons, commandId) = ReasonsFor(HudContactKind.Ship, id, RadarImportance.Carrying(ship.CarriedFlagSideId));
            bool important = RadarImportance.IsImportant(reasons);
            // P624 — native per-kind LOD (friendly ships leave Target/Minimal).
            if (!RadarLod.ShowShip(radarMode, OwnOrAllied(ship.SideId), isSelf: false, important)) continue;
            var shipXna = PoseConverter.ToXna(shipPos);
            var site = RadarProjection.Project(
                shipXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            // HUD-13 — this contact's native bracket-sizing inputs
            // (GetScreenRadius/GetDistanceToEdge, radarimage.cpp:307-319).
            var shipBracket = Bracketing(site, HullLength(ship.HullId) * 0.5f, shipXna);
            // P372 — resolve the contact's REAL side colour from the side
            // roster (native pside->GetColor(), radarimage.cpp:682-685);
            // null keeps the type-based teal fallback only while no roster
            // colour is known yet (TryGetSideColor returns false).
            Color? sideCol = SideColor(ship.SideId);
            // SI1/RD1 — a contact that matters (picked, ordered, shooting at me, carrying a flag) is never held back.
            float fadeIn = important ? 1f : ship.MarkerFade;
            float separation = (ownSimPos - shipPos).Length();
            // HUD-12 — native radar overlays that had no data source before:
            // command-chat subjects (radarimage.cpp:572-574,651), threat
            // damage buckets (radarimage.cpp:660-671), drone ripcord
            // (radarimage.cpp:999-1005) and friendly ripcord seconds
            // (radarimage.cpp:1015-1030).
            bool sameSide = ship.SideId == mySide;
            bool subject = RadarOverlayRules.SubjectsApply(commandCamera, subjectComposing)
                && RadarOverlayRules.IsSubject(
                    subjectTarget, subjectComposing, sameSide, sameSector: true,
                    ship.WingId, subjectWingId, shipId: id, subjectShips: subjectShips);
            bool threat = Has(reasons, RadarReasons.Threat);
            bool threatFlash = threat && _hostileTracker.Flash(id, radarNowMs);
            byte pilotType = ship.PilotType;
            bool droneRip = RadarOverlayRules.DroneRipcord(
                ship.Latest?.StateM ?? 0, sameSide, pilotType);
            // P783 — native ship ore fill is gated on the pilot being a MINER
            // of the exact own side (radarimage.cpp:992-997), not merely on
            // the contact being friendly.
            bool minerFill = sameSide && pilotType == Allegiance.Core.Sim.Ship.PilotTypeMiner;
            // Remote ripcord start times are stamped with the world's wall
            // clock (ClientWorld.NowSeconds); the HUD's _nowSeconds is a
            // different base, so read the ripcord countdown on the world
            // clock (native measures GetRipcordTimeLeft, not a HUD frame).
            int? ripSeconds = ship.RipSeconds;
            _drawRadarContacts.Add(new HudContact(
                HudContactKind.Ship,
                new HudPoint(site.Point.X, site.Point.Y),
                site.Placement == RadarBracketLayout.RadarPlacement.OnScreen, op, SideHud(ship.SideId), Has(reasons, RadarReasons.Target), false,
                Name: string.IsNullOrEmpty(ship.CharacterName) ? null : ship.CharacterName,
                Range: rangeLabels ? (int)(separation + 0.5f) : null,
                Hull: ship.Latest?.HullFraction,
                Shield: ship.Latest?.ShieldFraction,
                Fill: minerFill ? ship.Latest?.OreFraction : null,
                IsEnemy: isEnemy, IsSameSide: sameSide,
                IsAllied: !sameSide && world.Allies.Contains(ship.SideId),
                AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                Threat: threat, ThreatFlash: threatFlash,
                Subject: subject,
                CarriedFlag: Has(reasons, RadarReasons.Flag), CarriedArtifact: Has(reasons, RadarReasons.Artifact),
                Ripcord: droneRip, RipcordSeconds: ripSeconds,
                NearestEnemy: nearestEnemyId == id,
                CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                // HUD-17 — native friendly detection eye: another SAME-SIDE
                // PLAYER-piloted ship whose own-side ShipStatus carries the
                // raw Detected bit (radarimage.cpp:1006-1019). The server now
                // sends that bit for same-side player ships (the ship's own
                // side's copy), so `ship.Detected` is real data, not a
                // constant. The gate itself is RadarLabelModel's pure native
                // port (ShowDetectionEyeFor), unit-pinned.
                DetectionEye: ship.DetectionEye,
                // P783 — the native clip runs on the surface separation, not
                // the printed centre distance (radarimage.cpp:626-636).
                ClipSeparation: LodSeparation(separation, HullLength(ship.HullId) * 0.5f),
                ScreenRadius: shipBracket.ScreenRadius,
                DistanceToEdge: shipBracket.DistanceToEdge,
                IconStem: iconNames?.Ship(ship.HullId),
                CameraDistance: CameraRange(shipXna), RelativeBearingRadians: Bearing(shipXna),
                Fade: fadeIn));
            // P372 — the in-world hull "team tag": drawn only for ON-SCREEN
            // ships (an off-screen ship's edge-clamped bracket already
            // carries its side colour), always in the contact's real side
            // colour, so the 3D-view hull itself carries the side indicator
            // without recolouring the real per-civ art.
            CollectShipSideTag(site, sideCol, fadeIn);
        }

        // Stations in my sector.
        foreach (var (sid, st) in world.Stations)
        {

            var sp = Vec(st.Position);
            float centre = (ownSimPos - sp).Length();
            float objectRadius = _shopCatalog?.StationTypes is { } stationTypes
                && stationTypes.TryGetValue(st.StationTypeId, out var stationType) ? stationType.Radius : 0f;
            bool pedestal = IsPedestalType(st.StationTypeId);
            var (reasons, commandId) = ReasonsFor(HudContactKind.Station, sid);
            var stationXna = PoseConverter.ToXna(sp);
            var site = RadarProjection.Project(
                stationXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            bool onScreen = site.Placement == RadarBracketLayout.RadarPlacement.OnScreen;
            if (!RadarLod.ShowStation(radarMode, pedestal, OwnOrAllied(st.SideId), onScreen,
                LodSeparation(centre, objectRadius), RadarImportance.IsImportant(reasons))) continue;
            var stationBracket = Bracketing(site, objectRadius, stationXna);
            _drawRadarContacts.Add(new HudContact(
                HudContactKind.Station,
                new HudPoint(site.Point.X, site.Point.Y),
                onScreen, op, SideHud(st.SideId), Has(reasons, RadarReasons.Target), false,
                Name: string.IsNullOrEmpty(st.Name) ? null : st.Name,
                Range: rangeLabels ? (int)(centre + 0.5f) : null,
                Hull: world.StationLive.TryGetValue(sid, out var live) ? live.HullFraction : null,
                Shield: world.StationLive.TryGetValue(sid, out var liveShield) ? liveShield.ShieldFraction : null,
                IsEnemy: st.SideId != mySide && !world.Allies.Contains(st.SideId),
                IsSameSide: st.SideId == mySide,
                IsAllied: st.SideId != mySide && world.Allies.Contains(st.SideId),
                AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                // P783 — the pedestal capability chooses the fixed 1000 m label
                // tier (radarimage.cpp:784-791) and the clip uses the surface
                // separation (:626-636).
                IsPedestalStation: pedestal,
                ClipSeparation: LodSeparation(centre, objectRadius),
                ScreenRadius: stationBracket.ScreenRadius,
                DistanceToEdge: stationBracket.DistanceToEdge,
                IconStem: iconNames?.Station(st.StationTypeId),
                CameraDistance: CameraRange(stationXna), RelativeBearingRadians: Bearing(stationXna)));
        }

        // Warps in my sector.
        foreach (var wp in world.Warps)
        {

            var (reasons, commandId) = ReasonsFor(HudContactKind.Warp, wp.WarpId);
            if (!RadarLod.ShowWarp(radarMode, RadarImportance.IsImportant(reasons))) continue;
            var wPos = Vec(wp.Position);
            var warpXna = PoseConverter.ToXna(wPos);
            var site = RadarProjection.Project(
                warpXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            float separation = (ownSimPos - wPos).Length();
            var warpBracket = Bracketing(site, wp.Radius, warpXna);
            _drawRadarContacts.Add(new HudContact(
                HudContactKind.Warp,
                new HudPoint(site.Point.X, site.Point.Y),
                site.Placement == RadarBracketLayout.RadarPlacement.OnScreen, op, null, Has(reasons, RadarReasons.Target), false,
                Name: string.IsNullOrEmpty(wp.Name) ? null : wp.Name,
                Range: rangeLabels ? (int)(separation + 0.5f) : null,
                AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                // P783 — the Target-mode range clip (radarimage.cpp:955-956)
                // compares the surface separation (:626-636).
                ClipSeparation: LodSeparation(separation, wp.Radius),
                ScreenRadius: warpBracket.ScreenRadius,
                DistanceToEdge: warpBracket.DistanceToEdge,
                // Native warp icon = the map's warpDef.iconName, which the
                // wire's DataWarpIGC carries (warpIGC.cpp:34).
                IconStem: iconNames?.Warp(wp.IconName),
                CameraDistance: CameraRange(warpXna), RelativeBearingRadians: Bearing(warpXna)));
        }

        // Missiles — outside All only missiles aimed at the player's own side
        // are shown (radarimage.cpp:819-832).
        foreach (var ms in world.Missiles)
        {

            bool aimsAtOwnSide = ms.TargetsOwnSide;
            short launcherSide = ms.LauncherSide;
            Color? sideCol = launcherSide >= 0 ? SideColor(launcherSide) : null;
            var (reasons, commandId) = ReasonsFor(HudContactKind.Missile, ms.MissileId);
            if (!RadarLod.ShowMissile(radarMode, aimsAtOwnSide, RadarImportance.IsImportant(reasons))) continue;
            float centre = (ownSimPos - ms.Position).Length();
            // P786 — the missile's MODEL radius from the static core: native
            // clips its range line on the surface separation
            // (radarimage.cpp:626-636, separation -= radiusSource +
            // pmodel->GetRadius()), and a missile's GetRadius() is its
            // type's radius (missileIGC.cpp Load radius). The wire's
            // FIRE_MISSILE/MISSILE_UPDATE carry the type id; the core the
            // client loaded carries DataMissileTypeIGC.Radius.
            float missileRadius = _shopCatalog?.MissileTypes is { } missileTypes
                && missileTypes.TryGetValue(ms.TypeId, out var missileType)
                    ? missileType.Radius : 0f;
            var missileXna = PoseConverter.ToXna(ms.Position);
            var site = RadarProjection.Project(
                missileXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            // HUD-13 — a missile carries no overlay bracket, so the
            // bracket-sizing radius stays unused.
            var missileBracket = Bracketing(site, 0f, missileXna);
            _drawRadarContacts.Add(new HudContact(
                HudContactKind.Missile,
                new HudPoint(site.Point.X, site.Point.Y),
                site.Placement == RadarBracketLayout.RadarPlacement.OnScreen, op,
                sideCol is { } c ? new HudColor(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f) : null,
                Has(reasons, RadarReasons.Target), false,
                // P783 — the missile tier (radarimage.cpp:819-832) is a range
                // line only: native keeps it in All and, outside All, only for
                // a missile aimed at the exact own side (GetSide() == mine).
                Range: rangeLabels ? (int)(centre + 0.5f) : null,
                AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                MissileTargetsOwnSide: aimsAtOwnSide,
                ClipSeparation: LodSeparation(centre, missileRadius),
                ScreenRadius: missileBracket.ScreenRadius,
                DistanceToEdge: missileBracket.DistanceToEdge,
                // Native missile icon = dataMissileType->iconName
                // (missileigc.cpp:50,60), keyed by the wire's type id.
                IconStem: iconNames?.Missile(ms.TypeId),
                CameraDistance: CameraRange(missileXna), RelativeBearingRadians: Bearing(missileXna)));
        }

        // Probes in my sector.
        foreach (var (pid, pb) in world.Probes)
        {

            float centre = (ownSimPos - pb.Position).Length();
            float objectRadius = _shopCatalog?.ProbeTypes is { } probeTypes
                && probeTypes.TryGetValue(pb.ProbetypeId, out var probeType)
                    ? probeType.Radius : 0f;
            string? probeTypeName = _shopCatalog?.ProbeTypes is { } probeTypesNamed
                && probeTypesNamed.TryGetValue(pb.ProbetypeId, out var probeTypeNamed)
                    ? probeTypeNamed.ModelName : null;
            var (reasons, commandId) = ReasonsFor(HudContactKind.Probe, pid);
            bool bomb = WarnsOfBomb(pb.ProbetypeId, OwnOrAllied(pb.SideId));
            if (bomb) reasons |= RadarReasons.Threat;
            if (!RadarLod.ShowProbeOrMine(radarMode, OwnOrAllied(pb.SideId),
                LodSeparation(centre, objectRadius), RadarImportance.IsImportant(reasons))) continue;
            var probeXna = PoseConverter.ToXna(pb.Position);
            var site = RadarProjection.Project(
                probeXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            var probeBracket = Bracketing(site, objectRadius, probeXna);
            bool probeSameSide = pb.SideId == mySide;
            _drawRadarContacts.Add(new HudContact(
                HudContactKind.Probe,
                new HudPoint(site.Point.X, site.Point.Y),
                site.Placement == RadarBracketLayout.RadarPlacement.OnScreen, op,
                SideHud(pb.SideId), Has(reasons, RadarReasons.Target), false,
                // P783 — native probe/mine tier (radarimage.cpp:834-875): the
                // model name is the All-mode enemy name line, hull is the real
                // probe health (GetFraction, :1080). P786 — the fill bar is
                // native GetTimeFraction (:1079, probeigc.h:271-279): the
                // export's m_time0 rides in DataProbeExport.Time0
                // (probeigc.cpp:542) and the lifespan in the core's probe
                // type, so the fraction is computed client-side exactly as
                // native does.
                Name: bomb ? "Nova Bomb" : string.IsNullOrEmpty(probeTypeName) ? null : probeTypeName,
                Range: rangeLabels ? (int)(centre + 0.5f) : null,
                Hull: pb.Fraction,
                Fill: !double.IsNaN(simSeconds)
                      && _shopCatalog?.ProbeTypes is { } probeTypesFill
                      && probeTypesFill.TryGetValue(pb.ProbetypeId, out var probeTypeFill)
                      ? HudWireValues.ProbeMineTimeFraction(pb.Time0ClientSeconds,
                            probeTypeFill.Lifespan, simSeconds)
                      : null,
                IsEnemy: !probeSameSide && !world.Allies.Contains(pb.SideId),
                IsSameSide: probeSameSide,
                IsAllied: !probeSameSide && world.Allies.Contains(pb.SideId),
                AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                ClipSeparation: LodSeparation(centre, objectRadius),
                ScreenRadius: probeBracket.ScreenRadius,
                DistanceToEdge: probeBracket.DistanceToEdge,
                IconStem: iconNames?.Probe(pb.ProbetypeId),
                Threat: bomb, ThreatFlash: bomb && radarNowMs / 250 % 2 == 0,
                CameraDistance: CameraRange(probeXna), RelativeBearingRadians: Bearing(probeXna)));
        }

        // Mines in my sector.
        foreach (var mine in world.Mines)
        {

            float centre = (ownSimPos - mine.Position).Length();
            float objectRadius = Rendering.MineModelSource.ResolveRadius(mine.MinetypeId, _shopCatalog?.MineTypes);
            string? mineTypeName = _shopCatalog?.MineTypes is { } mineTypes
                && mineTypes.TryGetValue(mine.MinetypeId, out var mineType)
                    ? mineType.ModelName : null;
            var (reasons, commandId) = ReasonsFor(HudContactKind.Mine, mine.MineId);
            if (!RadarLod.ShowProbeOrMine(radarMode, OwnOrAllied(mine.SideId),
                LodSeparation(centre, objectRadius), RadarImportance.IsImportant(reasons))) continue;
            var mineXna = PoseConverter.ToXna(mine.Position);
            var site = RadarProjection.Project(
                mineXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            var mineBracket = Bracketing(site, objectRadius, mineXna);
            bool mineSameSide = mine.SideId == mySide;
            _drawRadarContacts.Add(new HudContact(
                HudContactKind.Mine,
                new HudPoint(site.Point.X, site.Point.Y),
                site.Placement == RadarBracketLayout.RadarPlacement.OnScreen, op,
                SideHud(mine.SideId), Has(reasons, RadarReasons.Target), false,
                // P783 — native mine tier (radarimage.cpp:834-875): name for an
                // on-screen enemy in All. P786 — the fill bar is native
                // GetTimeFraction (:1073, mineigc.h:183-191): the export's
                // m_time0 rides in DataMineExport.Time0 (mineigc.cpp:167) and
                // the lifespan in the core's mine type.
                Name: string.IsNullOrEmpty(mineTypeName) ? null : mineTypeName,
                Range: rangeLabels ? (int)(centre + 0.5f) : null,
                Fill: !double.IsNaN(simSeconds)
                      && _shopCatalog?.MineTypes is { } mineTypesFill
                      && mineTypesFill.TryGetValue(mine.MinetypeId, out var mineTypeFill)
                      ? HudWireValues.ProbeMineTimeFraction(mine.Time0ClientSeconds,
                            mineTypeFill.Lifespan, simSeconds)
                      : null,
                IsEnemy: !mineSameSide && !world.Allies.Contains(mine.SideId),
                IsSameSide: mineSameSide,
                IsAllied: !mineSameSide && world.Allies.Contains(mine.SideId),
                AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                ClipSeparation: LodSeparation(centre, objectRadius),
                ScreenRadius: mineBracket.ScreenRadius,
                DistanceToEdge: mineBracket.DistanceToEdge,
                IconStem: iconNames?.Mine(mine.MinetypeId),
                CameraDistance: CameraRange(mineXna), RelativeBearingRadians: Bearing(mineXna)));
        }

        // HUD-4b — resolve the own loadout/hull once per frame so every
        // treasure reuses the same pack-usefulness and launcher-mountability
        // answers instead of rescanning the catalogue and passing constant
        // trues (radarimage.cpp:480-508).
        DataHullTypeIGC? ownHull = _hullById.TryGetValue(ownEnt.HullId, out var ownHullType) ? ownHullType : null;
        bool ownHasAfterburner = false, ownHasAmmoWeapon = false;
        if (world.OwnLoadout is { Count: > 0 } ownLoadout)
        {
            foreach (var p in ownLoadout)
            {
                if (ResolveFlightPart(p.PartId) is not { } mountedPart) continue;
                if (mountedPart.Type is DataPartTypeIGC.Afterburner) ownHasAfterburner = true;
                else if (mountedPart.Type is DataPartTypeIGC.Weapon { CAmmoPerShot: not 0 }) ownHasAmmoWeapon = true;
            }
        }

        // Treasures in my sector — useful part vs tech vs not-useful
        // (radarimage.cpp:437-511).
        // P783 — the native treasure NAME the All-mode label prints
        // (Igc/treasureIGC.cpp:121-167): the buyable's model name for a part
        // or development, "Flag"/"Artifact" for a flag (SetName), and the
        // literal "acs14" model name for cash/powerup.
        string? TreasureName(FlightRenderSnapshot.Treasure te)
        {
            switch (te.Code)
            {
                case TreasureCode.Flag:
                    return te.PayloadId == Allegiance.Core.Model.Side.ArtifactSentinelFlag
                        ? "Artifact" : "Flag";
                case TreasureCode.Part:
                    return ResolveFlightPart(te.PayloadId)?.ModelName;
                case TreasureCode.Development:
                    return world.MissionCore?.Developments.TryGetValue(te.PayloadId, out var dev) == true
                        ? dev.ModelName : null;
                default:
                    return "acs14";
            }
        }
        foreach (var te in world.Treasures)
        {

            float centre = (ownSimPos - te.Position).Length();
            var treasurePart = ResolveFlightPart(te.PayloadId);
            EquipmentType? partEquipmentType = treasurePart?.EquipmentType;
            bool packUseful = true;
            bool launcherMountable = false;
            if (treasurePart is { } tp)
            {
                if (tp.EquipmentType == EquipmentType.Pack && tp.Type is DataPartTypeIGC.Pack pack)
                    packUseful = pack.PackType == 1 ? ownHasAfterburner : ownHasAmmoWeapon;   // c_packFuel=1, c_packAmmo=0
                if (RadarTreasure.IsLauncherType(tp.EquipmentType) && ownHull is { } hull)
                    launcherMountable = InFlightPartRules.CanMount(hull, tp, 0);
            }
            // P805 — the live dev-tech split is now real (radarimage.cpp:452-463,
            // :506-511): the own side's development-tech mask arrives on
            // CREATE_BUCKETS(191) (ClientWorld.DevelopmentTechsBySideId, P284),
            // so a Part treasure's effect-tech test and a Development treasure's
            // IsObsolete (developmentigc.h:110-113) both run live. Pack
            // usefulness + launcher mountability were already live.
            bool partEffectsSatisfied = true;
            bool developmentObsolete = false;
            var ownDevTechs = world.Techs;
            if (ownDevTechs is { } devTechs)
            {
                if (treasurePart is { } tpEff)
                    partEffectsSatisfied = RadarEffectTechs(tpEff.TtbmEffects).IsSubsetOf(devTechs);
                if (te.Code == TreasureCode.Development
                    && world.MissionCore?.Developments.TryGetValue(te.PayloadId, out var obsoleteDev) == true)
                    developmentObsolete = Allegiance.Core.Model.DevelopmentLogic.IsTechOnly(obsoleteDev)
                        && RadarEffectTechs(obsoleteDev.TtbmEffects).IsSubsetOf(devTechs);
            }
            var use = RadarTreasure.Usefulness(te.Code, partEquipmentType,
                partEffectsSatisfied, packUseful, launcherMountable, developmentObsolete);
            bool useful = use != RadarTreasureUse.NotUseful;
            bool isTech = use == RadarTreasureUse.UsefulTech;
            // P805 — a flag lying in space takes c_maskHighlight, so every mode keeps it (radarimage.cpp:638-641).
            var (reasons, commandId) = ReasonsFor(HudContactKind.Treasure, te.TreasureId,
                te.Code == TreasureCode.Flag ? RadarReasons.Highlight : RadarReasons.None);
            if (!RadarLod.ShowTreasure(radarMode, useful, LodSeparation(centre, 5f), RadarImportance.IsImportant(reasons))) continue;
            var treasureXna = PoseConverter.ToXna(te.Position);
            var site = RadarProjection.Project(
                treasureXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            // HUD-13 — the wire carries no treasure model radius; native's
            // minimum icon radius applies (a treasure carries only the
            // flag highlight, which has no art in this checkout).
            var treasureBracket = Bracketing(site, 0f, treasureXna);
            _drawRadarContacts.Add(new HudContact(
                isTech ? HudContactKind.Tech : HudContactKind.Treasure,
                new HudPoint(site.Point.X, site.Point.Y),
                site.Placement == RadarBracketLayout.RadarPlacement.OnScreen, op,
                null, Has(reasons, RadarReasons.Target), false,
                // P783 — the treasure tier (radarimage.cpp:877-899): a useful
                // treasure/tech prints its name in All only, its range in
                // every LOD except the Target clip, and never any stat bar.
                Name: TreasureName(te),
                Range: rangeLabels ? (int)(centre + 0.5f) : null,
                IsSelf: false, IsTech: isTech, TreasureUseful: useful,
                // P805 (rows 428/437) — the native flag-treasure highlight:
                // a treasure whose code is c_tcFlag takes c_maskHighlight
                // (radarimage.cpp:637-640), which has NO bracket surface —
                // it only keeps the contact at FULL label/bracket brightness
                // (radarimage.cpp:1094-1096) and forces the label gate
                // (radarimage.cpp:707). Native c_maskHighlight is the flag
                // treasure, NOT asteroid construction.
                Highlight: Has(reasons, RadarReasons.Highlight),
                AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                // Native SetRadius(5.0f) for a treasure (treasureIGC.cpp:193).
                ClipSeparation: LodSeparation(centre, 5f),
                ScreenRadius: treasureBracket.ScreenRadius,
                DistanceToEdge: treasureBracket.DistanceToEdge,
                // Native treasure icon = the treasure model's own icon, with
                // the useful-tech override to icontechbmp (radarimage.cpp:719,890).
                IconStem: iconNames?.Treasure(te.Code, te.PayloadId, isTech),
                CameraDistance: CameraRange(treasureXna), RelativeBearingRadians: Bearing(treasureXna)));
        }

        // Asteroids — native ordinary-rock LOD (radarimage.cpp:903-930) plus
        // the P495 build-spot highlight for a hovered station-type investment.
        var investAabm = _investAsteroidAabm;
        foreach (var (aid, ast) in world.Asteroids)
        {

            var astPos = Vec(ast.Position);
            float centre = (ownSimPos - astPos).Length();
            float separation = LodSeparation(centre, ast.Radius);
            var (reasons, commandId) = ReasonsFor(HudContactKind.Asteroid, aid);
            bool namedSpecial = !string.IsNullOrEmpty(ast.Name) && ast.Name[0] != 'A';
            bool buildSpot = investAabm is { } activeAabm && RadarInvestAsteroidSelection.IsBuildSpot(activeAabm, ast.AabmCapabilities);
            // Project only asteroids the radar will actually draw (HUD-4b —
            // avoid a per-frame matrix projection for every rock in sector).
            if (!buildSpot && !RadarLod.ShowAsteroid(radarMode, namedSpecial, rangeZero, separation, RadarImportance.IsImportant(reasons))) continue;
            var asteroidXna = PoseConverter.ToXna(astPos);
            var aSite = RadarProjection.Project(
                asteroidXna, cameraEye, view, proj, w, h, inset, roundRadar: _hudSettings.RoundRadar);
            world.AsteroidLive.TryGetValue(aid, out var asteroidLive);
            var asteroidBracket = Bracketing(aSite, ast.Radius, asteroidXna);
            _drawRadarContacts.Add(new HudContact(
                HudContactKind.Asteroid,
                new HudPoint(aSite.Point.X, aSite.Point.Y),
                aSite.Placement == RadarBracketLayout.RadarPlacement.OnScreen, op,
                null, Has(reasons, RadarReasons.Target), buildSpot,
                Name: string.IsNullOrEmpty(ast.Name) ? null : ast.Name,
                Range: rangeLabels ? (int)(centre + 0.5f) : null,
                Hull: world.AsteroidLive.TryGetValue(aid, out var liveRock) ? liveRock.Fraction : null,
                // P786 — native fill = GetOreSeenBySide / (2 · miner
                // shipload capacity) (radarimage.cpp:1051-1069), drawn only
                // when the side-known ore is non-zero. The client's live
                // fraction IS the side's oreSeen (the P797 wire only ever
                // delivers ore its side has seen).
                Fill: world.AsteroidLive.TryGetValue(aid, out var liveOre)
                      ? HudWireValues.OreSeenFill(liveOre.OreFraction, ast.OreMax, minerCapacityHe3)
                      : null,
                AcceptedOrder: Has(reasons, RadarReasons.Accepted), QueuedOrder: Has(reasons, RadarReasons.Queued),
                CommandId: commandId, CommandAccepted: Has(reasons, RadarReasons.Accepted),
                // P783 — the asteroid tier clips on the surface separation
                // (radarimage.cpp:626-636,909,926,939).
                ClipSeparation: separation,
                ScreenRadius: asteroidBracket.ScreenRadius,
                DistanceToEdge: asteroidBracket.DistanceToEdge,
                // Native asteroid icon = AsteroidDef.iconName, carried by the
                // wire's DataAsteroidIGC.IconName (asteroidigc.cpp:35).
                IconStem: iconNames?.Asteroid(ast.IconName),
                CameraDistance: CameraRange(asteroidXna), RelativeBearingRadians: Bearing(asteroidXna)));
        }

        // HUD-5b — opt-in evidence line for the frame (see _radarProofEnabled).
        if (_radarProofEnabled)
        {
            int ships = 0, enemies = 0;
            var proofLabels = new RadarLabelCache();
            var enemyProof = new System.Text.StringBuilder();
            for (int i = 0; i < _drawRadarContacts.Count; i++)
            {
                var c = _drawRadarContacts[i];
                if (c.Kind != HudContactKind.Ship || c.IsSelf) continue;
                ships++;
                if (!c.IsEnemy) continue;
                enemies++;
                var proofLabel = proofLabels.Resolve(i, c, radarMode, commandCamera);
                if (enemyProof.Length > 0) enemyProof.Append("; ");
                enemyProof.Append($"{c.Name ?? "?"}@{c.Position.X:0},{c.Position.Y:0}")
                    .Append(c.OnScreen ? " on" : " off")
                    .Append(c.NearestEnemy ? " nearest" : "")
                    .Append($" name='{proofLabel.NameLine ?? "-"}' range='{proofLabel.RangeLine ?? "-"}'")
                    // HUD-13 — the native bracket-sizing inputs this frame.
                    .Append($" screenRadius={c.ScreenRadius:0.##} distanceToEdge={c.DistanceToEdge:0.##}");
            }
            _radarProofLine = $"contacts={_drawRadarContacts.Count} ships={ships} enemies={enemies}"
                + $" nearestEnemy={(nearestEnemyId is { } nid ? nid.ToString() : "none")}"
                + $" rangeLabels={rangeLabels} enemy[{enemyProof}]";
        }

    }
}
