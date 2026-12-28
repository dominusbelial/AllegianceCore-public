using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

// Browser lifecycle adapter. Prediction and manual key sampling are source-shared
// Game1 partials; the platform owns only cadence, resident scene setup and DOM input.
public sealed partial class Game1
{
    private ConnectionSession? _flightSession;
    private ConnectionSession _session => _flightSession!;
    private ShopCatalog? _shopCatalog;
    private readonly OwnShipSimulator _ownSim = new();
    private OwnShipServerClock _ownServerClock => _session.World.ServerClock;
    private readonly ShipUpdateCadence _shipSendCadence = new();
    private readonly DamageFlashTracker _flashTracker = new();
    private byte _ownShipCookie;
    private bool _ownShipSendArmed, _ownShipEligible, _ownSimSeeded;
    private long _shipResetCount;
    private short _ownSimHullId = -1, _ownSimLastSectorId = -1;
    private float _ownSimAbThrust;
    private uint _ownSimFrozenAtTick;
    private double _nowSeconds, _flightElapsedSeconds;
    private long ClientNowMilliseconds => Environment.TickCount64;
    private CameraMode _cameraMode = CameraMode.Chase;
    private readonly CockpitCamera _browserCockpit = new();
    private bool _browserViewChaseWasDown;
    private readonly ChaseCamera _browserChase = new(350, 90, nearPlane: BrowserCombatEffects.FlightNearPlane, farPlane: 10000, fieldOfViewDegrees: 50);
    public void ToggleContactView() { Watch.Stop(); _cameraMode = _cameraMode == CameraMode.Chase ? CameraMode.ExternalFlyBy : CameraMode.Chase; }
    public bool ViewingContact => _cameraMode == CameraMode.ExternalFlyBy;
    // P1067 — the parked director b-roll camera ("Watch"): the desktop P580
    // director over a browser battle. The shared pure Renderer.Director owns the
    // editorial decisions; DirectorWatch owns the browser snapshot.
    // Lazily created so a headless Game1 image (RuntimeHelpers.GetUninitializedObject,
    // used by the browser key tests) never depends on a field initializer.
    private DirectorWatch? _watchField;
    private DirectorWatch Watch => _watchField ??= new();
    private int? _watchSeedOverride;
    public bool Watching => Watch.Active;
    public int WatchSeed => Watch.Seed;
    /// <summary>Dev-only deterministic seed (?dev=1&amp;director-seed=N), the
    /// browser equivalent of the desktop's ALLEGIANCE_DIRECTOR_SEED.</summary>
    public void ConfigureWatchSeed(int? seed) => _watchSeedOverride = seed;
    public void ToggleWatch()
    {
        // The planner copies the own-ship attitude (Orientation is a mutable
        // class) and drifts only its own copy.
        if (!Watch.Toggle(NextWatchSeed(), _ownSim is { } sim ? sim.Orientation : null))
            Console.WriteLine("[browser] watch OFF");
        else
        {
            _cameraMode = CameraMode.Chase;   // the director owns the camera
            Console.WriteLine($"[browser] watch ACTIVE seed={Watch.Seed}");
        }
    }
    private int NextWatchSeed() => _watchSeedOverride ?? unchecked((int)DateTime.Now.Ticks ^ 0x5EED);

    private int _contactViewAngle;
    private static readonly Vector3[] ContactViewBackwards = [-Vector3.UnitZ, Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitY];
    public void RotateContactView() => _contactViewAngle = (_contactViewAngle + 1) % ContactViewBackwards.Length;
    private bool _cloakToggled, _coastToggled, _groupFire = true;
    private int _selectedMount = 0;
    private float _throttle = -1;
    private KeyboardState _flightKeys, _lastFlightKeys;
    private int _pointerDx, _pointerDy;
    private bool _pointerLocked;
    private int _mouseButtons;
    private readonly JoystickFlightController _gamePadFlight = new();
    private bool _padRbWasDown, _padLbWasDown;
    private GamePadState? _browserPad;
    private GamePadState? CurrentPadState() => _browserPad;
    public void FlightGamepad(float[] axes, float[] buttons)
    {
        if (axes.Length != 4) return;
        float Axis(int i) => float.IsFinite(axes[i]) ? Math.Clamp(axes[i], -1, 1) : 0;
        float Button(int i) => i < buttons.Length && float.IsFinite(buttons[i]) ? Math.Clamp(buttons[i], 0, 1) : 0;
        // W3C standard slots -> MonoGame physical controls. Bindings remain in
        // the source-shared ApplyGamePadFlight, with no browser action table.
        var pressed = new List<Buttons>();
        if (Button(0) > .5f) pressed.Add(Buttons.A);
        if (Button(1) > .5f) pressed.Add(Buttons.B);
        if (Button(4) > .5f) pressed.Add(Buttons.LeftShoulder);
        if (Button(5) > .5f) pressed.Add(Buttons.RightShoulder);
        _browserPad = new GamePadState(new Vector2(Axis(0), Axis(1)), new Vector2(Axis(2), Axis(3)),
            Button(6), Button(7), pressed.ToArray());
    }
    public void FlightMouseButtons(int buttons) => _mouseButtons = buttons;
    private HudRenderer? _classicFlightHud;
    private ModernHudRenderer? _modernFlightHud;
    private NativeShipRenderer? _flightShips;
    private NativeStationRenderer? _flightStations;
    private NativeAsteroidRenderer? _flightRocks;
    private NativeSkyRenderer? _flightSky;
    private short _skySector = -1;
    private bool _flightLoaded;
    private HdMaterialRenderer? _browserNativeMaterials;
    private readonly bool _ownShipPrediction = true;
    private float _autopilotDeltaSeconds;
    private int _autopilotMovementButtons;
    private bool _autoPilotEngaged;
    private AutopilotTarget? BrowserAutopilotTarget => _autoPilotEngaged ? _autoTarget : null;

    /// <summary>P1144 (A-02) — the auto-ripcord request pacing latch (native's
    /// <c>m_pclusterRequestRipcord</c>/<c>m_timeRequestRipcord</c>, shipIGC.cpp
    /// 4151-4172 / 2059-2080). Same rule as the desktop head; both heads share
    /// <see cref="AutopilotRipcord"/> so the decision cannot drift. Lazily
    /// created — the headless browser harness also builds the head uninitialized.</summary>
    private AutopilotRipcordLatch? _autoRipcordLatch;
    private AutopilotRipcordLatch AutoRipcord => _autoRipcordLatch ??= new();

    /// <summary>
    /// P1144 (A-02) — the browser head's player-autopilot auto-ripcord request
    /// (desktop's twin lives in <c>Game1.FlightInput.cs</c>). Native
    /// <c>CshipIGC::ResetWaypoint</c> runs <c>bShouldUseRipcord</c> +
    /// <c>IsSafeToRipcord</c> for an engaged player autopilot and asks its site
    /// for a ripcord (<c>src/Igc/shipIGC.cpp:4151-4172</c>); the real player's
    /// site sends <c>FM_C_RIPCORD_REQUEST</c> (<c>clintlib/clintlib.h:1089-1113</c>).
    /// The server's existing validation stays the authority; the aleph route
    /// remains the fallback.
    /// </summary>
    private void MaybeRequestAutopilotRipcord(AutopilotTarget tgt, short targetSector, SimVec pos, SimVec vel)
    {
        if (_shopCatalog?.Core is not { } core) return;
        var tables = AutopilotRipcord.Tables.From(core);
        bool send;
        string reason;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is not { } meId || !world.Ships.TryGetValue(meId, out var me)) return;
            if (!core.HullTypes.TryGetValue(me.HullId, out var ownHull)) return;
            var ga = world.GlobalAttributesFor(me.SideId);
            bool targetVisible = tgt.Kind switch
            {
                TargetKind.Station => world.Stations.ContainsKey(tgt.Id),
                TargetKind.Probe => world.Probes.ContainsKey(tgt.Id),
                TargetKind.Ship => world.Ships.ContainsKey(tgt.Id),
                TargetKind.Asteroid => world.Asteroids.ContainsKey(tgt.Id),
                TargetKind.Warp => world.Warps.ContainsKey(tgt.Id),
                _ => true,
            };
            if (!AutopilotRipcord.Observe(world, meId, pos, vel, targetSector, targetVisible, ownHull,
                    ga.Get(GlobalAttributeSet.Thrust), ga.Get(GlobalAttributeSet.MaxSpeed), tables,
                    _nowSeconds, out var facts)) return;
            send = AutoRipcord.ShouldSend(facts.OwnCluster, targetSector,
                AutopilotRipcord.EligibleIgnoringSafety(facts), facts.SafeToRipcord, _nowSeconds);
            reason = AutopilotRipcord.Explain(facts);
        }
        if (!send) return;
        _session.SendRipcordRequest(targetSector);
        Console.WriteLine($"[browser] autopilot ripcord → sector {targetSector} for {tgt.Name} ({tgt.Kind}#{tgt.Id}): {reason}; RIPCORD_REQUEST(184) sent");
    }
    private MouseDeflection _browserAutoMouseBaseline;
    private ProjectileRenderer? _flightBolts;
    private WarpRenderer? _flightWarps;
    private BrowserHullUploads? _hullUploads;
    private readonly BrowserRockSpins _browserSpins = new();
    private DockedScreenRenderer? _flightDocked;
    private readonly HashSet<short> _seenShotLaunchers = new();
    private long _drawnProjectiles;
    private static SimVec Vec(float[] p) => new(p[0], p[1], p[2]);
    private void EngageAutopilotToward(AutopilotTarget target, string reason)
    {
        _autoTarget = target; _autoPilotEngaged = true; _browserAutoMouseBaseline = _mouseFlight.Current;
        // P1144 — a new order re-arms the auto-ripcord attempt window (native
        // re-checks at each ResetWaypoint, shipIGC.cpp:4151-4172).
        AutoRipcord.Reset();
        Console.WriteLine("[browser] " + reason);
    }
    public void BeginFlight() { _throttle = FlightInput.DefaultThrottle; _waitForPilot = false; }
    /// <summary>Quick play puts a newcomer into space without a click: the ship brakes and
    /// waits there until the pilot touches a control, instead of flying into the first rock.</summary>
    public void BeginFlightWaiting() { _throttle = -1; _waitForPilot = true; }
    private bool _waitForPilot;
    public bool WaitingForPilot => _waitForPilot && Flying;
    public void DockHome()
    {
        if (!Flying) return;
        var world = _session.World;
        var own = world.Ships[world.MyShipId!.Value];
        // Nearest own/allied dock in any known sector (native any-cluster
        // FindTarget order); the autopilot routes through the alephs to it.
        if (ChooseDockTarget(world, world.MySideId ?? -1, _ownSim.Position, StationSabm, own.SectorId) is { } target)
            EngageAutopilotToward(target, "Docking at " + target.Name);
        else Console.WriteLine("[browser] no friendly dock in any known sector");
    }
    public bool Flying => _flightSession?.World.MyShipId is { } id &&
        _flightSession.World.Ships.TryGetValue(id, out var ship) && ship.StationId < 0 && ship.Latest is not null;
    public long FlightFrames { get; private set; }
    public long AppliedResets => _shipResetCount;
    public int DrawnShips { get; private set; }
    private BattleShipScene? _battleScene;
    private readonly List<string> _visibleShipNames = new(32);
    private readonly HudSnapshotBuffers _flightHudBuffers = new();
    private readonly BoundingFrustum _rockFrustum = new(Matrix.Identity);
    private readonly Dictionary<short, DataAsteroidIGC[]> _sectorRocks = new();
    private long _rockMissionGeneration = -1;
    private int _rockCount = -1;
    private long _rockExports = -1;
    public Action<string>? RequestBattlePack { get; set; }
    public int SectorShipCount { get; private set; }
    public int DrawnMeshes { get; private set; }
    public int DrawnStandIns { get; private set; }
    public int CulledRocks { get; private set; }
    public double ShipPassMilliseconds { get; private set; }
    /// <summary>P1069 — worst ship-pass time since flight start (the hull-upload
    /// hitch metric the harness reads).</summary>
    public double MaxShipPassMilliseconds { get; private set; }
    public string[] VisibleShipNames => _visibleShipNames.ToArray();
    private DataAsteroidIGC[] RocksInSector(ClientWorld world, short sector)
    {
        if (_rockMissionGeneration != world.MissionGeneration || _rockCount != world.Asteroids.Count
            || _rockExports != world.AsteroidExports)
        {
            if (_rockMissionGeneration != world.MissionGeneration) _browserSpins.Clear();
            _sectorRocks.Clear();
            foreach (var group in world.Asteroids.Values.GroupBy(r => r.ClusterId))
            {
                var rocks = group.ToArray(); _sectorRocks[group.Key] = rocks;
                foreach (var rock in rocks) _browserSpins.Register(rock);
            }
            _rockMissionGeneration = world.MissionGeneration; _rockCount = world.Asteroids.Count;
            _rockExports = world.AsteroidExports;
        }
        return _sectorRocks.GetValueOrDefault(sector) ?? [];
    }
    public object FlightMetrics => new {
        keyboard = KeyboardMetrics,
        viewport = new { width = GraphicsDevice.Viewport.Width, height = GraphicsDevice.Viewport.Height },
        controls = new { yaw = _ownSim.Controls.Yaw, pitch = _ownSim.Controls.Pitch, throttle = _ownSim.Controls.Throttle, stateM = _ownSim.StateM },
        authoritative = _flightSession?.World.MyShipId is { } ownId && _flightSession.World.Ships.TryGetValue(ownId, out var ownShip) ? ownShip.Latest?.Position.ToString() : null,
        sectorId = _flightSession?.World.MyShipId is { } sid && _flightSession.World.Ships.TryGetValue(sid, out var sectorShip) ? (short?)sectorShip.SectorId : null,
        textures = SectorTextureMetrics, starmapOpen = StarmapOpen, selectedMapSector = SelectedMapSector,
        drawnRockSurfaces = _drawnRockSurfaces,
        sky = SectorSkyMetrics, scene = SceneMetrics, combat = CombatMetrics,
        // P1073 — live generated-map/live-battle evidence for the browser harness.
        sectorArt = SectorArtMetrics,
        research = _flightSession?.World.ResearchBriefing is { } briefing
            ? new { received = true, TechMode = (string?)briefing.TechMode, Epoch = (string?)briefing.Epoch, steps = briefing.Plan.Steps.Count, briefing.SideId }
            : new { received = false, TechMode = (string?)null, Epoch = (string?)null, steps = 0, SideId = (short)-1 },
        docked = _flightSession?.World.MyShipId is { } dockId && _flightSession.World.Ships.TryGetValue(dockId, out var dockShip)
            && dockShip.StationId >= 0,
        hud = new { readoutActive = _ownSim.Power > 0f, power = _ownSim.Power, afterburnerActive = (_ownSim.StateM & Allegiance.Core.Sim.ShipControlState.AfterburnerButton) != 0,
            serverPower = _flightSession?.World.MyShipId is { } hpId && _flightSession.World.Ships.TryGetValue(hpId, out var hpShip) ? hpShip.Latest?.Power : null },
        waitingForPilot = WaitingForPilot,
        battle = new { sectorShips = SectorShipCount, contacts = _drawRadarContacts.Count, meshes = DrawnMeshes,
            standIns = DrawnStandIns, hullIds = _battleScene?.Ships.Select(s => s.HullId).Distinct().ToArray(),
            culledRocks = CulledRocks, shipPassMs = ShipPassMilliseconds, maxShipPassMs = MaxShipPassMilliseconds,
            // P1069 — first-draw hitch accounting: how long a promoted hull waited
            // for its budgeted decode/upload, the queue depth and the last upload.
            firstDrawMs = _hullUploads?.LastFirstDrawMs ?? 0, maxFirstDrawMs = _hullUploads?.MaxFirstDrawMs ?? 0,
            hullUploadMs = _hullUploads?.LastUploadMs ?? 0, hullQueued = _hullUploads?.PendingCount ?? 0,
            hullUploaded = _hullUploads?.UploadedCount ?? 0 },
        // P1067 — Watch provenance: the seed makes a capture reproducible, the
        // planner state names the shot framed, and the subject categories come
        // from the same snapshot the camera used this frame.
        watch = new { active = Watch.Active, seed = Watch.Seed, kind = Watch.Planner.Kind.ToString(),
            shotChanges = Watch.Planner.ShotChanges, subjectIndex = Watch.Planner.SubjectIndex,
            subjects = Watch.Subjects.Count,
            categories = Watch.Subjects.GroupBy(s => s.Category.ToString()).ToDictionary(g => g.Key, g => g.Count()) },
        flying = Flying, frames = FlightFrames, drawnShips = DrawnShips,
        ships = VisibleShipNames, appliedResets = AppliedResets, position = _ownSim.Position.ToString(),
        selectedMount = _selectedMount, fixedMountCount = _flightSession is null ? 0 : FixedMountCount(),
        shotLaunchers = _seenShotLaunchers.ToArray(), drawnProjectiles = _drawnProjectiles, receivedProjectiles = _flightSession?.World.Diag.TotalReceived, autopilot = BrowserAutopilotTarget?.Name, clockReady = _flightSession?.World.ServerClock.Ready == true, seeded = _ownSimSeeded, pointerLocked = _pointerLocked };

    public void AttachOnlineSession(ConnectionSession? session)
    {
        ReleaseFlightInput();
        Watch.Stop();
        if (CommandCameraActive) _cameraMode = CameraMode.Chase;
        ResetBrowserHangar();   // P1070 — a new (or detached) session has no dock state
        if (_flightSession is { } previous)
        {
            // Late packets may drain while LOGOFF is being flushed. Their world
            // must no longer call a renderer whose session field is detached.
            lock (previous.Gate)
            {
                previous.World.RemoteShipHullResolver = null;
                previous.World.LifepodHullResolver = static _ => null;
            }
        }
        // A session can retire before any renderer was loaded (including the
        // headless lifecycle fixture). The first actual scene initializes itself.
        if (_flightLoaded) ResetScene();
        _flightSession = session;
        if (_chatBuffer is not null) { SetComposeState(NativeComposeState.NotComposing); CloseQuickChat(); }
        _browserChatPrevious = default; _browserChatConsumedFrame = false;
        _enterWasDown = _backWasDown = _chatTabKeyWasDown = _qcRWasDown = false;
        _consolePanes = default; _paneSlides?.Reset();
        if (_ordinaryTips is not null) Array.Clear(_ordinaryTips);
        _criticalTips?.Clear(); _queuedCmdAnnouncedId = -1;
        _commandHeld?.Clear(); _commandCentered = false; _commandViewVersion = 0;
        _commandee = null; _commandGroup?.Clear(); _leaderBotCommand = null;
        _commandActionInput?.Prime(default, KeyBindingStore.Instance.Map);
        _pageDownKeyWasDown = _insertKeyWasDown = _xKeyWasDown = false;
        _ptrLeftDown = _ptrRightDown = _ptrLeftWasDown = _ptrRightWasDown = false;
        _flightPointerX = _flightPointerY = -1;
        _autoTarget = null; _autoPilotEngaged = false; _browserKeyHelp = false; _browserBoosterToggle = false; _browserCargoMount = 0; _browserInventoryPart = null;
        if (session is null) return;
        _shopCatalog ??= ShopCatalog.TryLoad(_assets);
        _battleScene = new(_shopCatalog!.Core!.HullTypes);
        _hullById.Clear();
        foreach (var hull in _shopCatalog.Hulls) _hullById[hull.HullId] = hull;
        _sectorRocks.Clear(); _browserSpins.Clear(); _rockCount = -1; _rockMissionGeneration = -1;
        _ownSimSeeded = false; _ownSimHullId = -1; _ownSimLastSectorId = -1;
        MaxShipPassMilliseconds = 0;
        _ownSim.Freeze();
        _ownClockConnectionGeneration = -1; _ownClockInitialPingSent = false; _shipSendCadence.Reset();
        session.World.LifepodHullResolver = ResolveLifepodHull;
        session.World.RemoteShipHullResolver = ResolveRemoteHullStats;
    }
    private bool ActionDown(KeyboardState keys, string action) => KeyBindingStore.Instance.Map.IsDownMostSpecific(keys, action);
    private static bool HeardAtLaunch(string action, bool down) => down;   // LV1 — the launch view is desktop only
    public void FlightKeys(string[] codes) => _flightKeys = BrowserKeyboard.State(codes);
    public bool MouseToggleKey(string[] codes) => ActionDown(BrowserKeyboard.State(codes), "ToggleMouse");
    public void PointerMotion(int dx, int dy) { if (_pointerLocked) { _pointerDx += dx; _pointerDy += dy; } }
    public void PointerCapture(bool locked)
    {
        _pointerLocked = locked; _pointerDx = _pointerDy = 0;
        _mouseFlightEnabled = locked;
        if (locked) _mouseFlight.Enable(); else _mouseFlight.Reset();
    }
    public void ReleaseFlightInput()
    {
        _browserPad = null; _gamePadFlight.Reset(); _padRbWasDown = _padLbWasDown = false;
        _flightKeys = _lastFlightKeys = default;
        _throttle = -1; _mouseButtons = 0; _autoPilotEngaged = false; _waitForPilot = false;
        PointerCapture(false);
        if (_flightSession is not null && Flying)
        {
            // Zero-duration physics steps divide by dt in the native turn law.
            // Publish neutral controls directly; the next ordinary frame steps them.
            if (_ownSim.HaveHull && !_ownSim.Frozen && _ownServerClock.Ready)
            {
                var payload = ClientShipUpdate.FromLocalPose(_ownServerClock,
                    _ownServerClock.ClientTimeSeconds(ClientNowMilliseconds), _ownSim.Position, _ownSim.Velocity,
                    _ownSim.Orientation, 0, ControlData.Neutral, _ownSim.TurnRates, _ownSim.Power);
                _session.SendShipPose(payload.Time, _ownShipCookie, payload);
            }
            _shipSendCadence.Reset();
        }
    }
    private void UpdateOnlineFlight(GameTime time)
    {
        if (_flightSession is null || time.ElapsedGameTime <= TimeSpan.Zero) return;
        _flightElapsedSeconds = time.ElapsedGameTime.TotalSeconds;
        _nowSeconds += _flightElapsedSeconds;
        _sceneGameSeconds += _flightElapsedSeconds * _session.World.TimeScale;
        PumpServerClock();
        var rawKeys = _flightKeys;
        bool helpOwnsKeys = UpdateBrowserKeyHelp(ChatOwnsKeyboard ? default : rawKeys);
        var world = _session.World;
        if (world.MyShipId is not { } id || !world.Ships.TryGetValue(id, out var own))
        { _lastFlightKeys = rawKeys; return; }
        StepWingMenuMouse(ReadRawMouse(), _paneSlides.Progress(SlidingPane.CommandPane, _nowSeconds));
        if (helpOwnsKeys) WingMenu.Close();
        HandleCommandKeys(rawKeys, helpOwnsKeys || ChatOwnsKeyboard || _wingMenuFrame, (float)_flightElapsedSeconds);
        UpdateHostileTracking();   // before the pose test: docking has no pose, and it clears the attackers
        if (!TryBrowserRenderPose(own, out var up)) { _lastFlightKeys = rawKeys; return; }
        UpdateHudAutoLevel(time.TotalGameTime.TotalSeconds);
        UpdateBrowserHudFeedback();
        UpdateBrowserHitConfirmation();
        UpdateTargetKilled();
        if (own.Latest is not null) UpdateOwnShipSimulation(world, own, up);
        // P1067 — Watch needs a live flying ship: a docked hangar screen or a
        // death view is not b-roll, so the mode ends with the flight.
        if (Watch.Active && (!Flying || own.IsDead))
        {
            Watch.Stop();
            Console.WriteLine("[browser] watch OFF (not flying)");
        }
        if (!Flying && !CommandCameraActive) { _lastFlightKeys = rawKeys; _autoPilotEngaged = false; return; }
        if (BrowserAutopilotTarget is { Kind: TargetKind.Warp } warpTarget && world.Warps.TryGetValue(warpTarget.Id, out var oldWarp) && oldWarp.ClusterId != own.SectorId)
            _autoPilotEngaged = false;
        bool composing = UpdateFlightChat(rawKeys) | _wingMenuFrame;
        var keys = helpOwnsKeys || composing ? default : rawKeys;
        UpdateChatComposition();
        UpdateCommanderBuildOrders();
        HandleCommandActionKeys(rawKeys, helpOwnsKeys || composing);
        if (!helpOwnsKeys && !composing)
        {
            HandleFlightCommandKeys(keys);
            HandleLeaderCommandKey(keys);
        }
        else
        {
            _pageDownKeyWasDown = ActionDown(rawKeys, "CycleCommandee");
            _insertKeyWasDown = ActionDown(rawKeys, "IssueBuild");
            _xKeyWasDown = ActionDown(rawKeys, "LeaderCommand");
        }
        HandleBrowserCommandPointer(helpOwnsKeys || (_cameraMode == CameraMode.Command ? LiveComposeState == NativeComposeState.Shell : composing));
        bool Edge(string action) => ActionDown(keys, action) && !ActionDown(_lastFlightKeys, action);
        // P1067 — desktop F2 (action "Director", Game1.Director.cs:514-523).
        if (Edge("Director")) ToggleWatch();
        // P1067 — any flight control returns the camera (Game1.Director.cs:557-571).
        if (Watch.CancelOnFlightInput(keys))
        {
            _cameraMode = CameraMode.Chase;
            Console.WriteLine("[browser] watch cancelled by flight input -> chase");
        }
        // P1145 A-01b / P1146 A-01c — the pilot throttle WRITERS this frame are
        // native's bThrottleChange sources (WinTrek.cpp:8253, :10917-10975, :11015),
        // which disengage the autopilot (:8302-8317). Native sets the flag at each
        // writer site unconditionally — the value is never compared — so a preset
        // pressed at the value the axis already holds still counts, and the presets
        // and MatchSpeed are LEVELS (every frame held). Cleared here, before the
        // frame's writers run; folded in with the analogue take-over edge at the
        // disengage check below.
        _throttleWriters = FlightInput.ThrottleWriter.None;
        if (Edge("ThrottleUp"))
        {
            _throttle = FlightInput.StepThrottleUp(_throttle);
            _throttleWriters |= FlightInput.ThrottleWriter.Step;
        }
        if (Edge("ThrottleDown"))
        {
            _throttle = FlightInput.StepThrottleDown(_throttle);
            _throttleWriters |= FlightInput.ThrottleWriter.Step;
        }
        // The WRITE stays press-edge (P445); the disengage flag is native's LEVEL
        // (IsTrekKeyDown, :10939-10961). `keys` is already neutral while chat/help
        // owns the keyboard (:9441-9446 removes flight focus), which is the gate.
        if (Edge("ThrottleZero")) _throttle = -1;
        if (Edge("ThrottleFull")) _throttle = 1;
        if (ActionDown(keys, "ThrottleZero") || ActionDown(keys, "ThrottleFull"))
            _throttleWriters |= FlightInput.ThrottleWriter.Preset;
        if (Edge("ToggleStarmap")) ToggleStarmap();
        if (Edge("ConModeNav")) ToggleStarmap();
        if (Edge("ConModeInventory")) _consolePanes = ConsoleModeRules.Switch(_consolePanes, "ConModeInventory");
        if (Edge("ConModeGameState")) _consolePanes = ConsoleModeRules.Switch(_consolePanes, "ConModeGameState");
        if (Edge("ConModeCombat")) _consolePanes = ConsoleModeRules.Switch(_consolePanes, "ConModeCombat");
        _paneSlides.SetTarget(SlidingPane.TargetPane, _nowSeconds,
            PaneSlideTracker.Target(PaneSlideTracker.FlightCamera(_cameraMode), SlidingPane.TargetPane));
        _paneSlides.SetTarget(SlidingPane.Inventory, _nowSeconds, _consolePanes.Inventory ? 1 : 0);
        _paneSlides.SetTarget(SlidingPane.CommandPane, _nowSeconds, CommandCameraActive ? 1 : 0);
        if (Edge("ToggleGrid")) ToggleCommandGrid();
        // Scene residency/spin belongs to the viewed sector even when the
        // reference cannot fly (docked or ghost). Keep it outside pilot simulation.
        UpdateSceneModels(world, own);
        if (!Flying) { _lastFlightKeys = rawKeys; _autoPilotEngaged = false; return; }
        if (Edge("ToggleGroupFire")) _groupFire = !_groupFire;
        // Same hull-limited shared cycling as desktop (clintlib.cpp:1935-1975).
        if (Edge("PrevWeapon")) _selectedMount = FlightInput.PrevMount(_selectedMount, FixedMountCount());
        if (Edge("NextWeapon")) _selectedMount = FlightInput.NextMount(_selectedMount, FixedMountCount());
        if (Edge("ToggleCloak")) _cloakToggled = !_cloakToggled;
        if (Edge("LockVector")) _coastToggled = !_coastToggled;
        ApplyBrowserKeyboardActions(keys, own);
        if (_autoTarget is null) _autoPilotEngaged = false;
        ApplyBrowserKeyboardUtility(keys, own);
        var input = SampleManualFlightInput(keys, ActionDown(keys, "ThrustUp"), ActionDown(keys, "FireBooster") || _browserBoosterToggle);
        input = input with { Fire = input.Fire || (_pointerLocked && (_mouseButtons & 1) != 0) };
        var command = FlightInput.Translate(input);
        var deflection = _pointerLocked ? _mouseFlight.Update(_pointerDx, _pointerDy) : default;
        var (yaw, pitch) = MouseFlightController.MapResponse(deflection, _mouseFlight.Deadzone, _mouseFlight.LinearControls);
        command = BrowserFlightSteering.Combine(command, input, _pointerLocked, yaw, pitch);
        // Same modal gate as desktop ApplyAnalogFlightSources: StartChat
        // removes flight focus (native WinTrek.cpp:9441-9446).
        if (!composing && _browserPad is not null) command = ApplyGamePadFlight(command);
        // P1145 A-01b / P1146 A-01c — native's throttle-change flag: any writer that
        // fired this frame (the keys above, MatchSpeed/Throttle33/66 in
        // ApplyBrowserKeyboardActions, the pad's shoulder steps in the fold just
        // above — all counted whether or not the value moved) OR the analogue
        // take-over edge. A resting axis (the persistent _throttle value, the
        // autopilot plan's throttle) never sets it.
        input = input with { ThrottleChanged = FlightInput.ThrottleChange(_throttleWriters, _analogThrottleMoved) };
        _analogThrottleMoved = false;
        _throttleWriters = FlightInput.ThrottleWriter.None;
        if (_waitForPilot && QuickPlayWait.PilotTookOver(composing, input, _autoPilotEngaged,
            _pointerLocked && (_pointerDx != 0 || _pointerDy != 0), !composing && _browserPad is { } held && QuickPlayWait.PadUsed(held)))
        {
            _waitForPilot = false;
            if (!input.ThrottleChanged && _throttle == -1) _throttle = FlightInput.DefaultThrottle;   // felt from the next frame
        }
        if (composing) command = new(new ControlData(0, 0, 0, _throttle), 0);
        _pointerDx = _pointerDy = 0;
        bool padTurnActive = _browserPad is { } pad &&
            (Math.Abs(pad.ThumbSticks.Left.X) > JoystickFlightController.DeadZone ||
             Math.Abs(pad.ThumbSticks.Right.X) > JoystickFlightController.DeadZone ||
             Math.Abs(pad.ThumbSticks.Right.Y) > JoystickFlightController.DeadZone);
        // P1143 A-01 — same native disengage key set as desktop
        // (FlightInputState.DisengagesAutopilot; WinTrek.cpp:8254-8280 +
        // SenseJoystick's TK_FireWeapon/TK_FireMissile/TK_FireBooster mapping at
        // WinTrek.cpp:10876-10878, 10999-11001): StrafeUp/StrafeDown,
        // Afterburner, Fire and MissileFire dump a running autopilot here too.
        // (The pointer-locked mouse-fire OR at the SampleManualFlightInput call
        // above rides in through input.Fire.)
        if (!composing && !CommandCameraActive && (padTurnActive || input.DisengagesAutopilot()
            || (_pointerLocked && _mouseFlight.DeflectionMovedPast(_browserAutoMouseBaseline, MouseFlightController.AutopilotDisengageThreshold))))
            _autoPilotEngaged = false;
        if (BrowserAutopilotTarget is { } target)
        {
            _autopilotDeltaSeconds = (float)_flightElapsedSeconds;
            _autopilotMovementButtons = 0;
            if (target.Kind == TargetKind.Station && world.Stations.TryGetValue(target.Id, out var dockStation) && dockStation.ClusterId == own.SectorId
                && TryComputeDockSteer(target, _ownSim.Position, _ownSim.Orientation, _ownSim.Velocity, out var dockControls))
                command = new(dockControls, FlightInput.AutopilotStateM(_autopilotMovementButtons, _cloakToggled));
            else
            {
                SimVec? targetPosition = null; short? sector = null;
                if (target.Kind == TargetKind.Ship && world.Ships.TryGetValue(target.Id, out var targetShip) && targetShip.Latest is { } targetPose) { targetPosition = targetPose.Position; sector = targetShip.SectorId; }
                if (target.Kind == TargetKind.Asteroid && world.Asteroids.TryGetValue(target.Id, out var asteroid)) { targetPosition = Vec(asteroid.Position); sector = asteroid.ClusterId; }
                if (target.Kind == TargetKind.Station && world.Stations.TryGetValue(target.Id, out var station)) { targetPosition = Vec(station.Position); sector = station.ClusterId; }
                if (target.Kind == TargetKind.Probe && world.Probes.TryGetValue(target.Id, out var probe)) { targetPosition = probe.Position; sector = probe.ClusterId; }
                if (target.Kind == TargetKind.Warp && world.Warps.TryGetValue(target.Id, out var warp)) { targetPosition = Vec(warp.Position); sector = warp.ClusterId; }
                if (target.Kind == TargetKind.Buoy && world.TryCommandBuoy(target.Sender, target.Id, out var buoy)) { targetPosition = Vec(buoy.Position); sector = buoy.ClusterId; }
                var warps = world.Warps.Values.Where(w => world.Warps.ContainsKey(w.DestinationId)).Select(w => new StarmapGotoRouter.AllWarp(new System.Numerics.Vector3(w.Position[0], w.Position[1], w.Position[2]), w.ClusterId, world.Warps[w.DestinationId].ClusterId)).ToArray();
                // P1144 (A-02) — native's autopilot ripcord intent ahead of the
                // aleph route (shipIGC.cpp:4151-4172 → CClientIgcSite::
                // RequestRipcord, clintlib.h:1089-1113), the same wire message
                // the manual ripcord sends. Server validation stays the authority;
                // the aleph steering below is the fallback.
                if (sector is { } ripSector && ripSector != own.SectorId)
                    MaybeRequestAutopilotRipcord(target, ripSector, _ownSim.Position, _ownSim.Velocity);
                if (TryResolveAutopilotGoal(own.SectorId, sector, targetPosition, warps, out var goal, out bool routed))
                    command = new(routed || target.Kind == TargetKind.Warp ? AutopilotSteering.Pursue(_ownSim.Position, _ownSim.Orientation, goal) : AutopilotSteering.SteerToward(_ownSim.Position, _ownSim.Orientation, goal, _ownSim.Velocity), FlightInput.AutopilotStateM(0, _cloakToggled));
                if (target.Kind is TargetKind.Warp or TargetKind.Buoy && _shopCatalog?.Core is { } core && core.HullTypes.TryGetValue(own.HullId, out var hull) &&
                    ClientAutopilotDodge.TryComputeDodgeGoal(world, id, own.SideId, _ownSim.Position, _ownSim.Velocity,
                        new(hull.Length, hull.Thrust, hull.Mass), true,
                        hullId => core.HullTypes.TryGetValue(hullId, out var other) ? other.Length : null,
                        stationId => core.StationTypes.TryGetValue(stationId, out var stationType) ? stationType.Radius : null,
                        null, out var dodgeGoal, hullAbilities: hullId => core.HullTypes.TryGetValue(hullId, out var other) ? other.HabmCapabilities : (short)0))
                    command = new(AutopilotSteering.Pursue(_ownSim.Position, _ownSim.Orientation, dodgeGoal), FlightInput.AutopilotStateM(0, _cloakToggled));
            }
        }
        lock (_session.Gate) UpdateBombWarning(_session.World, flying: true);   // no voice: the browser has none
        if (CommandCameraActive && !_autoPilotEngaged) command = new(new ControlData(0, 0, 0, -1), 0);
        _ownShipSendArmed = true;
        StepOwnShipSimulation(_flightElapsedSeconds, command.Controls, command.StateM);
        MaybeSendOwnShipUpdate();
        _lastFlightKeys = rawKeys;
    }
    /// <summary>P1069 — decode a hull's original mesh and upload its GPU
    /// buffers/texture (the exact NativeShipRenderer calls the draw path already
    /// caches). Runs off the draw path, one hull per frame. Returns false when
    /// the model is unreadable; the ship then keeps its stand-in.</summary>
    private bool UploadHull(short hullId)
    {
        if (_battleScene?.Hull(hullId) is not { } hull || string.IsNullOrEmpty(hull.ModelName)) return false;
        if (_flightShips!.MeshFor(hull.ModelName) is null) return false;
        if (_flightShips.TextureStemFor(hull.ModelName, hull.TextureName) is { } texture)
            _flightShips.TextureFor(texture);
        return true;
    }

    /// <summary>P1154/NG4 — a hull's authored hardpoint frames + uniform native scale, for the engine
    /// glows (every <c>"thrust"</c> frame) and the motion-trail anchor (<c>"trail"</c>, or the
    /// <c>"thrust"</c> frames with <c>trail.perEngine</c>). Null frames for a stand-in or a hull whose native
    /// mesh is not resident yet → the radius-based anchors.</summary>
    private (IReadOnlyList<MdlFrame>? Frames, float Scale) EngineFrames(short hullId, DataHullTypeIGC? hull)
    {
        if (hull is not { } known || string.IsNullOrEmpty(known.ModelName) || _hullUploads?.Uploaded(hullId) != true) return (null, 1f);
        var geo = _flightShips!.MeshFor(known.ModelName);
        if (geo is null) return (null, 1f);
        return (_flightShips.FramesFor(known.ModelName),
            geo.ScaleForLength(known.Length));
    }

    private void LoadFlightRenderers()
    {
        if (_flightLoaded) return;
        _targetChime = Content.Load<Microsoft.Xna.Framework.Audio.SoundEffect>("Sounds/newtargetneutral");
        _chatKeySound = Content.Load<Microsoft.Xna.Framework.Audio.SoundEffect>("Sounds/text");
        try { _commandOverSound = Content.Load<Microsoft.Xna.Framework.Audio.SoundEffect>("Sounds/mouseover"); }
        catch (Exception error) { Console.WriteLine("[browser] No mouse-over sound in this build: " + error.Message); }   // packs from before CB2
        _commandAcceptedSound = Content.Load<Microsoft.Xna.Framework.Audio.SoundEffect>("Sounds/accept");
        _commandIssuedSound = Content.Load<Microsoft.Xna.Framework.Audio.SoundEffect>("Sounds/vo_sal_autopilotengage");
        // Browser packs carry native materials. Select that path explicitly so
        // native preview/scene draws do not enter desktop HD lazy-buffer closures.
        _browserNativeMaterials = new(GraphicsDevice, NativeMaterialParts.NativeReader(_assets)) { Mode = HdDrawMode.Off };
        _flightShips = new NativeShipRenderer(GraphicsDevice, _assets, hd: _browserNativeMaterials) { HdTexturesEnabled = false };
        // P1069 — decode/upload a newly promoted hull's mesh off the draw path,
        // one hull per frame; the ship keeps its stand-in until then.
        _hullUploads = new BrowserHullUploads(
            hullId => _battleScene?.MeshBytesReady(hullId, (Allegiance.ClientCore.Browser.Assets.StagedAssetSource)_assets) == true,
            UploadHull);
        _flightStations = new NativeStationRenderer(GraphicsDevice, _assets, _browserNativeMaterials);
        _flightRocks = new NativeAsteroidRenderer(GraphicsDevice, _assets, _browserNativeMaterials);

        _flightBolts = new ProjectileRenderer(GraphicsDevice);
        _flightWarps = new WarpRenderer(GraphicsDevice, _assets, _browserNativeMaterials)
        { Visuals = _visuals, BombCountdowns = _sceneEffects.BombCountdowns };
        _flightDocked = new DockedScreenRenderer(_spriteBatch, _whitePixel, _hudSmall, _hudBig);
        var gauges = GaugeTextures.Load(GraphicsDevice, _assets);
        var nativeFonts = new NativeFonts(Enum.GetValues<NativeFont>().ToDictionary(font => font,
            font => (Content.Load<SpriteFont>(NativeFontCatalog.Spec(font).Asset1x), Content.Load<SpriteFont>(NativeFontCatalog.Spec(font).Asset2x))));
        _nativeFonts = nativeFonts;
        var locks = LockTextures.Load(GraphicsDevice, _assets);
        var status = StatusTextures.Load(GraphicsDevice, _assets);
        var indicators = IndicatorTextures.Load(GraphicsDevice, _assets);
        var target = TargetPaneTextures.Load(GraphicsDevice, _assets);
        var inventory = InventoryPaneTextures.Load(GraphicsDevice, _assets);
        using (var qc = new System.IO.StreamReader(typeof(Game1).Assembly.GetManifestResourceStream("FlightChat.quickchat.mdl")!))
        using (var sounds = new System.IO.StreamReader(typeof(Game1).Assembly.GetManifestResourceStream("FlightChat.sounddef.mdl")!))
            _quickChatDb = QuickChat.QuickChatMdlParser.Parse(qc.ReadToEnd(), sounds.ReadToEnd());
        var nativeHud = _hudNativeTextures = HudNativeTextures.Load(GraphicsDevice, _assets);
        _feedbackTextures = FeedbackTextures.Load(GraphicsDevice, _assets);
        _chatRenderer = new ChatRenderer(_spriteBatch, _whitePixel, _hudSmall, nativeHud, nativeFonts);
        _classicFlightHud = new HudRenderer(_spriteBatch, _whitePixel, _hudSmall, _hudBig, gauges, locks, status, indicators, target, inventory,
            damageWash: _hudSettings.DamageWash, nativeHudTextures: nativeHud, gaugePercentage: _hudSettings.GaugePercentage,
            nativeFonts: nativeFonts, selectionBracket: _hudSettings.SelectionBracketOn, joystickMesh: JoystickMeshTexture.Create(GraphicsDevice));
        // P1107 — the browser client shares this renderer, so it shares the
        // `visuals.compactHud` flag (off by default: identical output).
        _modernFlightHud = new ModernHudRenderer(_spriteBatch, _whitePixel, _hudSmall, _hudBig, _hudSettings,
            Content.Load<SpriteFont>("HUDModern"), nativeArt: status, nativeHudTextures: nativeHud, visuals: _visuals);
        _shipTagRenderer = new(_spriteBatch, _whitePixel);
        _targetRadarRenderer = new(_spriteBatch, _whitePixel, status);
        _radarIconNames = new RadarIconNameCache(_shopCatalog);
        _browserRadarIcons = RadarIconTextures.Load(GraphicsDevice, _assets, _radarIconNames);
        _targetRadarRenderer.SetRadarIcons(_browserRadarIcons);
        _modernFlightHud.SetRadarIcons(_browserRadarIcons);
        _flightLoaded = true;
    }
    private static Vector3 V(SimVec value) => new(value.X, value.Y, value.Z);
    private static Vector3 V(float[] value) => new(value[0], value[1], value[2]);
    /// <summary>P1067 — advance the Watch director for this frame and return the
    /// camera that replaces the chase view. Mirrors the desktop
    /// <c>UpdateDirectorPose</c> (Game1.Director.cs:363-374): a gentle free
    /// orientation drift, the browser snapshot, then the shared pure planner.</summary>
    private (Matrix View, Matrix Proj, Vector3 Eye) UpdateWatchPose(Vector3 position, float aspect, float dt, float hullLength)
    {
        var snapshot = Watch.BuildSnapshot(_session.World, position);
        var (view, proj, eye, _) = Watch.Update(dt, snapshot, hullLength * .5f, hullLength, aspect);
        return (view, proj, eye);
    }
    private HudModel CaptureBrowserGhostHud(ClientWorld world, ShipEntity own)
    {
        var life = CaptureHudLife(world, own, own.StationId >= 0);
        HudFrame? frame = own.Latest is { } update
            ? CaptureHudFrame(world, own, update, Array.Empty<WeaponStatusRow>(), false, 0)
            : null;
        return HudModelAdapter.Create(frame, CameraMode.Chase,
            docked: life.Docked, dead: life.Dead, ghost: life.Ghost, commandView: CommandCameraActive,
            lastBaseObjectives: _lastBaseHud, hitConfirmation: _nowSeconds < _hudHitUntil,
            podReturnInstruction: PodReturnInstruction(), buffers: _flightHudBuffers);
    }

    // The docked ghost keeps the existing hangar explanation. Draw only the HUD
    // allowed by its real docked/ghost gates; no command camera or scene is needed.
    private void DrawBrowserGhostHud(ClientWorld world, ShipEntity own)
    {
        var model = CaptureBrowserGhostHud(world, own);
        var hud = _hudSettings.Style == HudStyle.Classic ? _classicFlightHud! : _modernFlightHud!;
        hud.Draw(model, GraphicsDevice.Viewport);
        if (_hudSettings.Style == HudStyle.Classic) DrawEjectDeathOverlays(model);
    }

    private void DrawOnlineFlight()
    {
        LoadFlightRenderers();
        var world = _session.World;
        if (world.MyShipId is not { } id || !world.Ships.TryGetValue(id, out var own)) return;
        // SI1 — native asks CanSee of every model every frame (WinTrek.cpp:7969); the scene, the radar and the
        // targeting below read the answer. Same call as the desktop's GatherRenderPoses.
        world.UpdateOwnSight(_hullById, _ownSim.Position, _ownSim.Orientation.GetBackward());
        if (own.StationId >= 0 && !CommandCameraActive)
        {
            // P1070 — the docked screen is the desktop hangar / loadout screen inside
            // the game window (the browser copy of Game1.Hangar.cs/Game1.LoadoutV2.cs).
            ResetCombat();
            DrawBrowserHangar();
            return;
        }
        if (!TryBrowserRenderPose(own, out var up)) return;
        // Undocked: the hangar model only updates from DrawBrowserHangar, so leave the dock
        // here. Without this a launched pilot kept the old shop, and the next dock (respawn,
        // re-dock) skipped EnterDock and showed that stale shop (desktop: Game1.Panes.cs:127-206
        // builds a fresh shop on every dock).
        if (_hangarField is { Active: true } leftDock) leftDock.Reset();
        var orientation = _ownSim.Orientation;
        var drawnPosition = OwnDrawnPosition(_flightElapsedSeconds);   // OS4
        var position = V(drawnPosition);
        var forward = V(orientation.GetForward()); var above = V(orientation.GetUp());
        var ownHull = _battleScene?.Hull(own.HullId);
        float length = ownHull?.Length ?? 1;
        Matrix view, projection; Vector3 eye;
        if (TryComputeCommandCamera(position, GraphicsDevice.Viewport.AspectRatio, (float)_flightElapsedSeconds, out var commandCamera))
            (view, projection, eye) = commandCamera;
        else if (_cameraMode == CameraMode.Cockpit)
            (view, projection) = _browserCockpit.Matrices(position, PoseConverter.ToXnaRotation(orientation), GraphicsDevice.Viewport.AspectRatio, out eye);
        else
            (view, projection) = _browserChase.Matrices(position, PoseConverter.ToXnaRotation(orientation),
                GraphicsDevice.Viewport.AspectRatio, (float)_flightElapsedSeconds, out eye, shipRadius: length * .5f);
        if (Watch.Active)
        {
            (view, projection, eye) = UpdateWatchPose(position, GraphicsDevice.Viewport.AspectRatio, (float)_flightElapsedSeconds, length);
        }
        else if (_cameraMode == CameraMode.ExternalFlyBy)
        {
            var viewContacts = world.ShipsInSector(RenderSector(own.SectorId)).Where(s => s.ShipId != id && s.CanDrawInSector(RenderSector(own.SectorId)) && s.StationId < 0)
                .OrderBy(s => (s.Latest!.Position - _ownSim.Position).LengthSquared()).Take(1).ToArray();
            if (viewContacts.Length != 0)
            {
                var camera = ExternalCameras.FlyBy(V(viewContacts[0].Latest!.Position), position,
                    ContactViewBackwards[_contactViewAngle], length * .5f, 0);
                eye = camera.Eye; view = camera.View();
            }
        }
        if (_viewRock && !Watch.Active)
        {
            var rocks = RocksInSector(world, RenderSector(own.SectorId))
                .OrderBy(r => (Vec(r.Position) - _ownSim.Position).LengthSquared()).Take(1).ToArray();
            if (rocks.Length != 0)
            {
                var rock = rocks[0];
                var camera = ExternalCameras.Target(V(rock.Position), ContactViewBackwards[_contactViewAngle], rock.Radius, 0);
                eye = camera.Eye; view = camera.View();
            }
        }
        // Read-only dev camera for the loopback art/promotion proof. It changes
        // neither the pilot's pose nor commands sent to the authoritative server.
        float[]? proofPosition = null; float proofRadius = 100;
        if (_proofViewKind == "station" && world.Stations.TryGetValue(_proofViewId, out var proofStation)
            && proofStation.ClusterId == RenderSector(own.SectorId))
        { proofPosition = proofStation.Position; proofRadius = _shopCatalog?.StationTypes?.GetValueOrDefault(proofStation.StationTypeId).Radius ?? 100; }
        else if (_proofViewKind == "warp" && world.Warps.TryGetValue(_proofViewId, out var proofWarp)
            && proofWarp.ClusterId == RenderSector(own.SectorId))
        { proofPosition = proofWarp.Position; proofRadius = proofWarp.Radius; }
        if (proofPosition is not null)
        {
            var center = V(proofPosition); eye = center + new Vector3(0, proofRadius, proofRadius * 5);
            view = Matrix.CreateLookAt(Vector3.Zero, center - eye, Vector3.Up);
        }
        if (_proofViewKind == "volumetric")
        {
            // Existing dev-only ProofView gate: same world axes, 150-unit
            // distance and 50-degree FOV as P834's desktop reference.
            eye = position + Vector3.Up * 200;
            view = Matrix.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.Up);
        }
        _rockFrustum.Matrix = view * projection;
        _targetCamera = (view, projection, eye);
        RememberOwnEye(eye, position, hangsOnShip: !Watch.Active && !_viewRock);
        _sectorArtEye = eye; _sectorArtCameraReady = true;
        DrawBrowserTargetPreview(id, view, eye);
        BeginScene(world, own, view, projection, eye);
        BeginCombat(world, own);
        long shipPassStart = System.Diagnostics.Stopwatch.GetTimestamp();
        DrawnShips = DrawnMeshes = DrawnStandIns = 0;
        _visibleShipNames.Clear(); _drawRadarContacts.Clear(); _poses.Clear(); _drawShipTags.Clear();
        unchecked { _hudFrame++; }
        CollectSceneModels(world, own, eye);
        SectorShipCount = world.ShipsInSector(RenderSector(own.SectorId)).Count;
        long nowMs = ClientNowMilliseconds;
        foreach (var ship in _battleScene!.Ships)
        {
            var pose = ship.Latest!;
            var hull = _battleScene.Hull(ship.HullId);
            var p = ship.ShipId == id ? drawnPosition : pose.Position;
            var o = ship.ShipId == id ? orientation : pose.Orientation;
            if (ship.ShipId != id && world.TryGetRenderPose(ship.ShipId, world.NowSeconds(), out var remotePosition, out var remoteOrientation))
            { p = remotePosition; o = remoteOrientation; }
            _poses[ship.ShipId] = new(p, o);
            if (hull is { } knownHull) _hullById[knownHull.HullId] = knownHull;
            HudColor? sideColor = world.TryGetSideColor(ship.SideId, out float red, out float green, out float blue) ? new HudColor(red, green, blue) : null;
            var matrix = PoseConverter.ToXnaWorldRelative(V(p), o, eye);
            // P1069 — queue a newly promoted hull (once) and keep its stand-in
            // until the budgeted decode/upload has completed.
            _hullUploads!.Observe(ship.HullId, nowMs);
            // P1069 — the engine effects for every drawn roster ship, stand-ins
            // included: exhaust/glow/ribbon at the radius-based aft anchor until
            // the native mesh and its authored frames are resident.
            bool ownCockpit = (ship.ShipId == id && _cameraMode == CameraMode.Cockpit) || (_cameraMode == CameraMode.DroneCockpit && ship.ShipId == _commandee?.Id);
            var (frames, nativeScale) = EngineFrames(ship.HullId, hull);
            _sceneEffects.GatherEngines(world, ship, p, ship.ShipId == id ? _ownSim.Velocity : pose.Velocity,
                o, hull, (float)_flightElapsedSeconds, frames, nativeScale, drawGlow: !ownCockpit,
                nozzles: frames is not null && _visuals.IsOn(VisualFlags.EngineNozzleGlowKey) ? _flightShips!.NozzlesFor(hull!.Value.ModelName) : null);
            bool standIn = false;
            if (!ownCockpit && _hullUploads.Uploaded(ship.HullId) && hull is { } h && _flightShips!.MeshFor(h.ModelName) is { } mesh)
            {
                string? texture = _flightShips.TextureStemFor(h.ModelName, h.TextureName);
                _flightShips.Draw(mesh, texture is null ? null : _flightShips.TextureFor(texture), matrix, view, projection,
                    NativeScene.Opacity(CloakVisual.IsCloaked(pose.StateM), _nowSeconds),
                    mesh.ScaleForLength(h.Length), _sceneLighting, h.ModelName, texture, false);
                DrawnMeshes++;
                NativeScene.AppendModelLights(ModelLightsLook.Classic, _flightShips.LightsFor(h.ModelName), V(p), PoseConverter.ToXnaRotation(o),
                    h.Length * .5f, mesh.ScaleForLength(h.Length), eye, view, projection, GraphicsDevice.Viewport.Width, (float)_nowSeconds,
                    NativeScene.Opacity(CloakVisual.IsCloaked(pose.StateM), _nowSeconds), _sceneEffects.Strobes, null);   // NL1
                _hullUploads.NoteDrawn(ship.HullId, nowMs);
            }
            else if (!ownCockpit)
            {
                float side = BattleShipScene.StandInSide(hull?.Length ?? 2);
                _flightBolts!.Draw(Matrix.CreateScale(side) * matrix,
                    sideColor is { } color ? new Vector3(color.R, color.G, color.B) : new Vector3(.6f, .8f, 1), view, projection,
                    NativeScene.Opacity(CloakVisual.IsCloaked(pose.StateM), _nowSeconds));
                DrawnStandIns++;
                standIn = true;
            }
            if (BattleShipScene.RockInView(V(p) - eye, (hull?.Length ?? 2) * .5f, _rockFrustum))
                _sceneEffects.GatherShip(world, ship, p, ship.ShipId == id ? _ownSim.Velocity : pose.Velocity,
                    o, hull, (float)_flightElapsedSeconds, nowMs, _flightWarps, standIn,
                    NativeScene.Opacity(CloakVisual.IsCloaked(pose.StateM), _nowSeconds));
            _combat.ObserveShip(ship.ShipId, p, ship.ShipId == id ? _ownSim.Velocity : pose.Velocity, hull, o, !ownCockpit);
            if (!ownCockpit)   // DS1 — native hides it from inside (WinTrek/WinTrek.cpp:6602-6621)
                _combat.GatherDamage(ship, p, ship.ShipId == id ? _ownSim.Velocity : pose.Velocity,
                o, (hull?.Length ?? 2) * .5f, (float)_flightElapsedSeconds, Vector3.Distance(V(p), eye), _fullEffectLoad);
            if (hull?.HasCapability(DataHullTypeIGC.HabmLifepod) == true)
            {
                _combatPodCount++;
                if (ship.ShipId == id)
                {
                    _combatOwnPodCount++;
                    if (_hullUploads.Uploaded(ship.HullId) && hull is { } pod && _flightShips!.MeshFor(pod.ModelName) is not null)
                        _combatOwnPodMeshes++;
                }
            }
            DrawnShips++; _visibleShipNames.Add(ship.CharacterName ?? $"Ship {ship.ShipId}");
        }
        // P1069 — ribbons for ships that left the drawn roster vanish at once
        // (desktop _motionTrail.PruneUntouched after the pose gather).
        _sceneEffects.Motion.PruneUntouched();
        ShipPassMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(shipPassStart).TotalMilliseconds;
        if (ShipPassMilliseconds > MaxShipPassMilliseconds) MaxShipPassMilliseconds = ShipPassMilliseconds;
        foreach (var station in world.Stations.Values)
        {
            if (station.ClusterId != RenderSector(own.SectorId)) continue;
            if (_shopCatalog?.StationTypes?.GetValueOrDefault(station.StationTypeId) is not { } type)
            { RecordMissingStationModel(station.StationTypeId, null); continue; }
            if (_flightStations!.MeshFor(type.ModelName) is not { } mesh)
            {
                RecordMissingStationModel(station.StationTypeId, type.ModelName);
                continue;
            }
            string? texture = _flightStations.TextureStemFor(type.ModelName, type.TextureName);
            var facing = _stationFacing; facing.Reset();
            if (station.Forward is { Length: 3 } sf && station.Up is { Length: 3 } su) facing.Set(Vec(sf), Vec(su));
            var matrix = Matrix.CreateWorld(V(station.Position) - eye, V(facing.GetForward()), V(facing.GetUp()));
            _flightStations.Draw(mesh, texture is null ? null : _flightStations.TextureFor(texture), matrix, view, projection,
                (type.Radius / Math.Max(.001f, mesh.MeshRadius)), _sceneLighting, type.ModelName, texture);
            _stationDrawFrames[station.StationId] = _stationDrawFrames.GetValueOrDefault(station.StationId) + 1;
            if (BattleShipScene.RockInView(V(station.Position) - eye, type.Radius, _rockFrustum))
                NativeScene.AppendStationLights(_flightStations, type.ModelName, V(station.Position),
                    PoseConverter.ToXnaRotation(facing), type.Radius, NativeStationResolver.ScaleForRadius(type.Radius, mesh.MeshRadius),
                    eye, view, projection, GraphicsDevice.Viewport.Width, (float)_nowSeconds, _sceneEffects.Strobes);
        }
        _drawnRockSurfaces.Clear();
        _rockFrustum.Matrix = view * projection;
        _targetCamera = (view, projection, eye);
        foreach (var rock in _sceneRocks)
        {
            if (_flightRocks!.GeometryFor(rock.ModelName) is not { } mesh) continue;
            string? texture = _flightRocks.TextureStemFor(rock.ModelName, rock.TextureName);
            var rotation = _browserSpins.Attitude(rock.AsteroidId, _session.World.AsteroidSpinSeconds(rock.AsteroidId));
            var surface = texture is null ? null : _flightRocks.TextureFor(texture);
            if (texture is not null && !_drawnRockSurfaces.ContainsKey(texture)) _drawnRockSurfaces[texture] = [surface?.Width ?? 0, surface?.Height ?? 0];
            _flightRocks.Draw(mesh, surface, rotation * Matrix.CreateTranslation(V(rock.Position) - eye), view, projection,
                mesh.ScaleForRadius(rock.Radius), _sceneLighting, rock.ModelName, texture);
        }
        _flightWarps!.LookSeconds = _nowSeconds;   // AL1 — the browser has no AlephLook.fx: the looks are simple meshes here
        foreach (var warp in _sceneEffects.Warps)
        {
            var facing = _warpFacing; facing.Set(Vec(warp.Forward));
            var matrix = PoseConverter.ToXnaRotation(facing) * Matrix.CreateScale(warp.Radius * WarpRenderer.VisualScaleMultiplier)
                * Matrix.CreateTranslation(V(warp.Position) - eye);
            bool bombed = _sceneEffects.BombCountdowns.TryGetValue(warp.WarpId, out var countdown);
            _flightWarps!.Draw(matrix, view, projection, _flightElapsedSeconds,
                warp.Radius * WarpRenderer.VisualScaleMultiplier, warp.TextureName, warp.WarpId,
                funnelBoost: 1f + (WarpRenderer.PeakFunnelBoost - 1f) * _sceneEffects.PulseStrength(warp.WarpId),
                destabilize: bombed ? WarpBombVisual.OptionalPulse(_visuals, countdown, _nowSeconds) : 0f);
        }
        world.PruneExpiredProjectiles(ClientNowMilliseconds);
        foreach (var bolt in world.Projectiles)
        {
            _seenShotLaunchers.Add(bolt.LauncherId);
            var p = bolt.PositionAt(ClientNowMilliseconds);
            var direction = bolt.Velocity.LengthSquared() > 1e-6f ? bolt.Velocity.Normalize() : bolt.Forward;
            var style = Allegiance.Core.Visual.ProjectileStyle.For(bolt.ProjectileTypeId, _shopCatalog?.ProjectileTypes);
            var lengthBolt = Math.Clamp(bolt.Velocity.Length() * ProjectileVisibility.BoltLengthPerUnitSeconds, ProjectileVisibility.MinBoltLength, ProjectileVisibility.MaxBoltLength);
            var matrix = Matrix.CreateScale(style.Width, style.Width, lengthBolt) * Matrix.CreateWorld(V(p) - eye, V(direction), Vector3.Up);
            _flightBolts!.Draw(matrix, new(style.R, style.G, style.B), view, projection);
            _drawnProjectiles++;
        }
        DrawCombatObjects(world, own, view, projection, eye);
        DrawCombatTrails(view, projection, eye);
        DrawSceneExtras(world, own, view, projection, eye);
        DrawCombatHits(world, own, view, projection, eye);
        float warpFlash = _sceneEffects.EndFrame(own, drawnPosition, _ownSim.Velocity, orientation, length * .5f);
        if (_weaponFrameShipId != id) { _weaponReloadTracker.Reset(); _weaponFrameShipId = id; }
        var weaponRows = BuildWeaponStatusRows(own, up.AmmoFraction);
        UpdateLauncherArming(own);
        var inventoryPane = HudInventoryPaneBuilder.ShouldBuild(_consolePanes.Inventory, own.StationId >= 0, own.IsDead)
            ? BuildInventoryPane(own, up) : null;
        long hitVersion = world.VictimDamageVersion;
        if (hitVersion != _lastFlashHitVersion)
        {
            _lastFlashHitVersion = hitVersion;
            _flashTracker.Arm((float)_nowSeconds);
        }
        bool flashing = _flashTracker.Update((float)_nowSeconds, up.HullFraction, up.ShieldFraction);
        var frame = CaptureHudFrame(world, own, up, weaponRows, flashing, warpFlash);
        var life = CaptureHudLife(world, own, own.StationId >= 0);
        ComputeLastBaseHud(view, projection, eye);
        var hud = _hudSettings.Style == HudStyle.Classic ? _classicFlightHud! : _modernFlightHud!;
        _targetHudViewport = GraphicsDevice.Viewport;
        DrawCommandGrid(view, projection, eye);
        var commands = CaptureFlightCommands(view, projection, eye);
        var info = CaptureHudInfo(inventoryPane);
        var chatInput = BuildChatModel();
        foreach (string warning in _stationNotices) _flightChatWindow.AddSystem(warning);
        var chat = ProjectChatModel(chatInput);
        CaptureRadarFrame();
        DrawRadar(view, projection, eye, _nowSeconds);
        ComputeLeadIndicators(view, projection, eye, out var leadIndicator, out var chaseAim);
        var model = HudModelAdapter.Create(frame, _cameraMode,
            lockBracket: ComputeLockBracket(view, projection, eye), lead: leadIndicator,
            target: ComputeTargetSelectionBracket(view, projection, eye), bearing: ComputeTargetBearing(view, projection, eye),
            velocityMarker: ComputeVelocityMarker(view, projection), chaseAim: chaseAim,
            commandLines: BuildCommandHudLines(),
            commandPaneSlide: _paneSlides.Progress(SlidingPane.CommandPane, _nowSeconds),
            commandWing: _commandWing, commandRecipientColumn: _commandRecipientColumn, commandVerb: _commandVerb,
            commandHover: _commandBarHoverState?.Text ?? "",
            centreReticleInWorld: false, flightReferenceInWorld: false, diagnostics: null, hidden: false,
            trainingOverlayId: 0, showJoystickIndicator: true, controlHint: WaitingForPilot ? QuickPlayWait.Hint : null,
            orderArrows: commands.Arrows,
            leaderCommand: commands.Leader, ripcord: commands.Ripcord,
            commandee: commands.Commandee, turret: commands.Turret,
            flightReference: ComputeFlightReference(), targetPane: ComputeTargetPane(),
            centreHudVisible: _hudSettings.ShowCenterHud, targetHudVisible: _hudSettings.ShowTargetHud,
            targetPaneSlide: _paneSlides.Progress(SlidingPane.TargetPane, _nowSeconds),
            selectionBracket: _hudSettings.SelectionBracketOn,
            missileTrack: world.MissileTrack, radarPulse: (MathF.Sin((float)_nowSeconds * 5f) + 1f) * .5f,
            roundRadar: _hudSettings.RoundRadar, radarMode: _radarMode, contacts: _drawRadarContacts, buffers: _flightHudBuffers,
            cameraLabel: Watch.Active ? DirectorWatch.HudLabel : null,
            docked: life.Docked, dead: life.Dead, commandView: CommandCameraActive, ghost: life.Ghost,
            lastBaseObjectives: _lastBaseHud, hitConfirmation: _nowSeconds < _hudHitUntil,
            podReturnInstruction: PodReturnInstruction(),
            chat: chat, chatHistoryVisible: _chatHistoryVisible,
            notices: info.Notices, console: info.ConsoleText,
            cargoLine: info.Cargo, flightPartsLine: info.Parts,
            inventoryPane: info.Inventory, inventoryVisible: info.InventoryVisible,
            inventorySlide: info.InventorySlide,
            missionClockSeconds: info.Clock,
            missionCountdown: info.Countdown);
        if (_hudSettings.Style == HudStyle.Classic) _targetRadarRenderer.Draw(model, GraphicsDevice.Viewport);
        DrawHudShipTags(model, _hudSettings.Style == HudStyle.Modern);
        Rendering.Skins.HudSkinRenderer.ApplyTargetPresentation(hud, hud.TargetModelPreview, model.Context.SelectionBracket);
        hud.Draw(model, GraphicsDevice.Viewport);
        if (_hudSettings.Style == HudStyle.Classic) DrawEjectDeathOverlays(model);
        DrawCommandHud(model, _hudSettings.Style == HudStyle.Classic);
        DrawTargetNoMatchFeedback();
        if (!Watch.Active) DrawBrowserStarmap(RenderSector(own.SectorId));
        if (_hudSettings.Style == HudStyle.Classic && !Watch.Active) { DrawChat(model); DrawCargoHud(model); DrawFlightPartsHud(model); }
        DrawBrowserGameState();
        if (_qcMenuOpen && _qcMenuNode is { } quickNode)
            (_gameStatePainter ??= new(_spriteBatch, _whitePixel, _hudSmall, _hudBig)).Draw(
                Rendering.Screens.PanelScreenFrames.QuickChatFrame(quickNode, _qcMenuPath, GraphicsDevice.Viewport, _hudSmall));
        foreach (string warning in _stationNotices) world.PostSystemLine(warning);
        _stationNotices.Clear();
        DrawWingMenu();   // CB2: above everything
        FlightFrames++;
    }
}
