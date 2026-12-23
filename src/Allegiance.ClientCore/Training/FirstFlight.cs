using System.Numerics;
using static Allegiance.ClientCore.Training.TrainingMissionIds;

namespace Allegiance.ClientCore.Training;

/// <summary>
/// MA-008 — "First Flight", a PORT ADDITION: no native mission corresponds to it. Five short steps on
/// the native goal machinery teach the least a newcomer needs before a first battle: launch, throttle,
/// turn, shoot, dock. It borrows Basic Flight's map, ship and sector (mission2.cpp:84-99) and its
/// straying guard (mission2.cpp:124-132); instructions are text only (no voice was recorded).
/// <para>There is no way to fail: a lost ship is restored and the current step starts again, and so
/// does landing before the last step.</para>
/// </summary>
public sealed class FirstFlight : TrainingMission
{
    public const int Sector = 1010;
    public const int StationId = 1010;
    /// <summary>"Derelict Hull", the unarmed practice target Basic Weaponry parks (mission3.cpp:222).</summary>
    public const int TargetHull = 800;
    public const int FirstTargetId = 1000;
    /// <summary>Native <c>c_ptPlayer</c>: no server AI, so the ship never moves or fires (mission3.cpp:222).</summary>
    private const int InertPilot = 10;

    /// <summary>Used only if the site cannot report the ship's top speed (the interceptor's).</summary>
    private const float FallbackTopSpeed = 90f;
    /// <summary>Launching leaves the ship at 50 of 90, so this always needs the player's throttle.</summary>
    public const float FastFraction = 2f / 3f;
    public const float SlowFraction = 0.2f;
    public const float AimDegrees = 5f;
    public const float AimHoldSeconds = 0.5f;
    public const float ReminderSeconds = 30f;
    private const float RearmSeconds = 5f;
    private const int RearmBelow = 20;
    private const float MarkSeconds = 1f;

    /// <summary>Fixed places for the parked target, about 1.2 km out on each side of the station and
    /// clear of the sector's asteroids.</summary>
    public static readonly Vector3[] TargetSpots =
    [
        new(2700, -250, -200), new(300, -250, -200), new(1800, 900, 0), new(1500, -1450, -200),
    ];

    private readonly Func<FirstFlightControls> _controls;
    private TargetRef? _ship;
    private readonly TargetRef _station = new(ObjectType.Station, StationId);
    private readonly GoalList _steps = new();
    private TargetRef? _target;
    private TargetRef? _mark;
    private int _nextTargetId = FirstTargetId;
    private bool _wasFast, _landedEarly;
    private float _aimSince = -1, _rearmedAt = float.NegativeInfinity, _markedAt = float.NegativeInfinity;
    private string _prompt = "";
    private float _promptAt;

    public FirstFlight(ITrainingSite site, Func<FirstFlightControls> controls) : base(site)
        => _controls = controls;

    public override int GetMissionID() => PortFirstFlight;
    public override int GetStartSectorId() => Sector;

    /// <summary>The step the player is on now.</summary>
    public FirstFlightStep Step => (FirstFlightStep)Math.Min(_steps.CurrentNumber, (int)FirstFlightStep.Dock);

    /// <summary>The parked target of steps 3 and 4, or null before it exists.</summary>
    public TargetRef? Target => _target;

    /// <summary>The sentence the player should be reading now. A docked player is always told how to launch.</summary>
    public string CurrentPrompt => FirstFlightPrompts.For(InFlight ? Step : FirstFlightStep.Launch, _controls());

    private TargetRef Own => _ship ??= Site.PlayerShip.Ref;
    private bool InFlight => _ship is { } ship && !Site.PlayerDocked && Site.GetSector(ship) == Sector;
    private float Speed => Site.Resolve(Own)?.Velocity.Length() ?? 0f;
    private float TopSpeed => Site.GetTopSpeed(Own) is > 0f and var top ? top : FallbackTopSpeed;
    private bool TargetGone => _target is not { } t || Site.IsShipDestroyed(t);

    protected override void CreateUniverse() { }

    protected override Condition CreateMission()
    {
        _ship = Site.PlayerShip.Ref;
        // Guns stay locked until there is something to shoot.
        var lockGuns = new SetControlConstraintsAction();
        lockGuns.DisableInputAction(WeaponsMask | MissileFire);
        lockGuns.Execute();

        AddStep(() => { }, () => true);
        AddStep(BeginThrottle, ThrottleDone);
        AddStep(BeginTurn, TurnDone);
        AddStep(BeginShoot, () => TargetGone);
        AddStep(BeginDock, () => false); // only landing ends the lesson (ShipLanded)

        var root = new Goal(_steps);
        // The straying guard of Basic Flight (mission2.cpp:124-132): beyond 7500 m the ship is turned
        // home, and between 7500 m and 7000 m the player gets the controls back.
        var far = new ObjectWithinRadiusCondition(Site, Own, _station, 7500f);
        var near = new ObjectWithinRadiusCondition(Site, Own, _station, 7000f);
        root.AddConstraintCondition(new ConditionalAction(NotCondition.Of(far), new TurnToAction(Site, Own, _station)));
        root.AddConstraintCondition(new ConditionalAction(
            new AndCondition(NotCondition.Of(near), new ProxyCondition(far)), new SetControlsAction()));
        root.AddConstraintCondition(new EveryFrame(Upkeep));
        return root;
    }

    // A step never counts while the ship is docked, dead or waiting to restart it.
    private void AddStep(System.Action begin, Func<bool> done)
        => _steps.AddGoal(new Goal(new StepCondition(begin, () => InFlight && !_landedEarly && done())));

    // ── 2. Throttle ─────────────────────────────────────────────────────────
    private void BeginThrottle()
    {
        _wasFast = false;
        Site.SetDisplayMode(CameraCockpit); // lessons open on the orbit camera (trainingmission.cpp:142-149)
        Site.SetHudOverlay(OverlaySpeed);
    }

    private bool ThrottleDone()
    {
        if (!_wasFast) { _wasFast = Speed >= TopSpeed * FastFraction; return false; }
        return Speed <= TopSpeed * SlowFraction;
    }

    // ── 3. Turn ─────────────────────────────────────────────────────────────
    private void BeginTurn()
    {
        Site.SetHudOverlay(OverlayNone);
        _aimSince = -1;
        EnsureTarget();
    }

    private bool TurnDone()
    {
        if (TargetGone) { EnsureTarget(); _aimSince = -1; return false; } // rammed before the guns unlock
        var aim = new ObjectPointingAtCondition(Site, Own, _target!.Value);
        aim.SetMinimumAngle(AimDegrees);
        if (!aim.Evaluate()) { _aimSince = -1; return false; }
        if (_aimSince < 0) _aimSince = Site.TimeSeconds;
        return Site.TimeSeconds - _aimSince >= AimHoldSeconds; // sweeping past does not count
    }

    // ── 4. Shoot ────────────────────────────────────────────────────────────
    private void BeginShoot()
    {
        Site.SetHudOverlay(OverlayNone);
        EnsureTarget();
        var unlock = new SetControlConstraintsAction();
        unlock.EnableInputAction(WeaponsMask | MissileFire);
        unlock.Execute();
    }

    // ── 5. Dock ─────────────────────────────────────────────────────────────
    private void BeginDock()
    {
        Site.SetHudOverlay(OverlayNone);
        Mark(_station);
    }

    private void EnsureTarget()
    {
        if (TargetGone && Site.Resolve(Own) is { } ship)
        {
            int id = _nextTargetId++;
            var station = Site.Resolve(_station);
            var spot = ChooseSpot(ship.Position, ship.Forward, station?.Position ?? Vector3.Zero, station?.Radius ?? 0f);
            var drone = new CreateDroneAction(Site, "Practice Target", id, TargetHull, sideId: 1, InertPilot);
            drone.SetCreatedLocation(Sector, spot);
            drone.Execute();
            _target = new TargetRef(ObjectType.Ship, id);
        }
        if (_target is { } t) Mark(t);
    }

    /// <summary>The nearest spot that needs a real turn (40 to 120 degrees), is not on top of the
    /// player and is not hidden behind the station.</summary>
    public static Vector3 ChooseSpot(Vector3 from, Vector3 forward, Vector3 station, float stationRadius)
    {
        float Angle(Vector3 p) => MathF.Acos(Math.Clamp(
            Vector3.Dot(Vector3.Normalize(forward), Vector3.Normalize(p - from)), -1f, 1f)) * 180f / MathF.PI;
        bool Clear(Vector3 p)
        {
            var line = p - from;
            float along = Math.Clamp(Vector3.Dot(station - from, line) / line.LengthSquared(), 0f, 1f);
            return Vector3.Distance(from + line * along, station) > stationRadius;
        }
        var open = TargetSpots.Where(p => Vector3.Distance(p, from) >= 300f && Clear(p))
            .OrderBy(p => Vector3.Distance(p, from)).ToList();
        foreach (var p in open) if (Angle(p) is >= 40f and <= 120f) return p;
        foreach (var p in open) if (Angle(p) >= 40f) return p;
        return TargetSpots.MaxBy(Angle);
    }

    private void Mark(TargetRef target)
    {
        _mark = target;
        _markedAt = Site.TimeSeconds;
        Site.IssueCommand(Own, CommandCurrent, target, CmdGoto);
    }

    /// <summary>Runs every frame, after the current step was checked.</summary>
    private void Upkeep()
    {
        if (_landedEarly && InFlight)
        {
            _landedEarly = false;
            RestartStep();
        }
        // Steps 3 to 5 name "the marked ship" or fly to the station: keep it selected.
        if (InFlight && Step >= FirstFlightStep.Turn && _mark is { } mark && Site.TimeSeconds - _markedAt >= MarkSeconds
            && Site.GetCommandTarget(Own, CommandCurrent) != mark)
            Mark(mark);
        // The guns cannot run dry in the shooting step.
        if (InFlight && Step == FirstFlightStep.Shoot && Site.GetAmmo(Own) < RearmBelow
            && Site.TimeSeconds - _rearmedAt >= RearmSeconds)
        {
            _rearmedAt = Site.TimeSeconds;
            Site.RepairAndRearm();
        }
        ShowPrompt();
    }

    /// <summary>Show the instruction when it changes (next step, docked, another device or key) and
    /// again every 30 s, the interval of native's reminders (mission2.cpp:747).</summary>
    private void ShowPrompt()
    {
        string text = CurrentPrompt;
        if (text == _prompt && Site.TimeSeconds - _promptAt < ReminderSeconds) return;
        _prompt = text;
        _promptAt = Site.TimeSeconds;
        Site.ShowMessage(text);
    }

    private void RestartStep()
    {
        new SetControlsAction().Execute(); // drop a turn home that was under way
        Site.SetDisplayMode(CameraCockpit);
        _prompt = "";
        _steps.RestartCurrent();
    }

    /// <summary>Landing ends the lesson on the last step, as in Basic Flight (mission2.cpp:90-94).
    /// Before that the hangar opens as usual and the step restarts after the next launch.</summary>
    public override bool ShipLanded()
    {
        if (Step == FirstFlightStep.Dock)
        {
            Terminate();
            return false;
        }
        _landedEarly = Step != FirstFlightStep.Launch;
        return true;
    }

    /// <summary>The lost ship is back (trainingmission.cpp:478-512): begin the current step again.</summary>
    public override bool RestoreShip()
    {
        bool restored = base.RestoreShip();
        if (restored) RestartStep();
        return restored;
    }

    /// <summary>The autopilot key is swallowed in lessons without the command view
    /// (trainingmission.cpp:397-401); the last step offers it, so it works there.</summary>
    public override bool RecordKeyPress(int key)
    {
        if (key != KeyToggleAutoPilot || Step != FirstFlightStep.Dock) return base.RecordKeyPress(key);
        Site.RecordKeyPress(key);
        return true;
    }

    /// <summary>A step that begins with an action and is only ever finished by a later frame, so no
    /// step can be skipped because its goal already happens to be true.</summary>
    private sealed class StepCondition(System.Action begin, Func<bool> done) : Condition
    {
        public override bool Start() { begin(); return false; }
        public override bool Evaluate() => done();
    }

    private sealed class EveryFrame(System.Action run) : Condition
    {
        public override bool Start() { run(); return true; }
        public override bool Evaluate() { run(); return true; }
    }
}
