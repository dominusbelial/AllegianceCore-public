using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>LV1 — the launch view in the game: what starts it, who never gets it, what ends it, the throttle it leaves, and the keys.
/// A <c>Game1</c> without a window, as in <see cref="OS4DrawnShipTests"/>.</summary>
public sealed class LV1LaunchGameTests : IDisposable
{
    private const short Me = 5, Station = 7;
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Game1 _game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
    private readonly ConnectionSession _session = new();
    private readonly VisualOptions _visuals = new();
    private short _hull;
    private uint _tick = 1;

    public LV1LaunchGameTests() => GC.SuppressFinalize(_game);
    public void Dispose() => _session.Dispose();

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private T Get<T>(string name) => (T)Info(name).GetValue(_game)!;
    private object? Call(string name, params object?[] args) =>
        (typeof(Game1).GetMethods(Hidden).Single(m => m.Name == name && m.GetParameters().Length == args.Length)).Invoke(_game, args);
    private LaunchView? View => Get<LaunchView?>("_launchView");
    private CameraMode Mode => Get<CameraMode>("_cameraMode");
    private bool Running => View is { Running: true };

    private ServerShipUpdate Pose(Vector3 at) => ServerShipUpdate.FromValues(Me, 0, new ControlData(0, 0, 0, 1f), ++_tick, new(at.X, at.Y, at.Z),
        SimOrientation(), new SimVec(0, 0, -50f), new float[3], 1f, 1f, 1f, 1f, 1f, 0f, 0f);
    private static Allegiance.Core.Sim.Orientation SimOrientation() => Allegiance.Core.Sim.Orientation.Identity;

    private void Status(short sector = 1, short station = -1, short parent = -1) => _session.World.Apply(new ShipStatusMessage
        { ShipId = Me, HullId = _hull, SectorId = sector, StationId = station, ParentId = parent, State = ShipStatusMessage.StateFlying });

    /// <summary>In the hangar of station 7, with the throttle at a third and the engine cut.</summary>
    private void Docked(string look)
    {
        Require.Artwork();
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc")));
        _hull = core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.Name.Contains("Scout")).HullId;
        _visuals.ApplySpec("launchView=" + look, []);
        _session.World.Apply(new SetCluster { SectorId = 1, Ship = Pose(new(0, 0, 0)) });
        Status(station: Station);
        ((Dictionary<short, DataStationIGC>)_session.World.Stations)[Station] = new DataStationIGC() with
            { StationId = Station, ClusterId = 1, Position = [0f, 0f, 300f], Forward = [1f, 0f, 0f], Up = [0f, 0f, 1f] };
        Set("_session", _session); Set("_visuals", _visuals); Set("_shopCatalog", ShopCatalog.FromCore(core));
        Set("_hullById", core.HullTypes.Values.ToDictionary(h => h.HullId));
        Set("_hullLengthById", core.HullTypes.Values.ToDictionary(h => h.HullId, h => h.Length));
        Set("_ownSim", new OwnShipSimulator()); Set("_contactShapes", new CollisionShapes(_ => null));
        Set("_flashTracker", new DamageFlashTracker()); Set("_ownSimHullId", (short)-1); Set("_ownSimLastSectorId", (short)-1);
        Set("_hangarLaunch", new HangarLaunchSequence());
        Set("_joystickFlight", new JoystickFlightController()); Set("_gamePadFlight", new JoystickFlightController());
        Set("_chaseCamera", new ChaseCamera(350f, 90f, 10f, 10000f)); Set("_cockpitCamera", new CockpitCamera());
        Set("_lastFramingKey", ""); Set("_state", Enum.Parse(Info("_state").FieldType, "Flying")); Set("_cameraMode", CameraMode.Cockpit);
        Set("_turretCarrierId", (short)-1);
        Set("_dockedActive", true); Set("_throttle", -0.3f); Set("_coastToggled", true);
        Update();
        Call("ClearUndockedHangar");
    }

    private void Update()
    {
        Call("ClearUndockedHangar"); Call("UpdateLaunchView");
        var mine = _session.World.Ships[Me];
        Call("UpdateOwnShipSimulation", _session.World, mine, mine.Latest!);
        Call("BeginLaunchView", _session.World, mine);
    }

    private void Launch()
    {
        Status();
        _session.World.Apply(new SetCluster { SectorId = 1, Ship = Pose(new(0, 0, -20)) });
        Update();
    }

    private void Wait(float seconds)
    {
        for (float t = 0f; t < seconds; t += 0.05f)
        {
            Set("_nowSeconds", Get<double>("_nowSeconds") + 0.05);
            Update();
            object?[] step = [new Vector3(0, 0, -20), Matrix.Identity, 16f / 9f, 0.05f, null];
            typeof(Game1).GetMethod("TryStepLaunchView", Hidden)!.Invoke(_game, step);
        }
    }

    // ---- start and length ----
    [SkippableTheory]
    [InlineData("classic", CameraMode.Cockpit, 4f)]
    [InlineData("a", CameraMode.Cockpit, 4f)]
    [InlineData("b", CameraMode.Cockpit, 4f)]
    [InlineData("classic", CameraMode.Chase, 5f)]
    [InlineData("a", CameraMode.Chase, 5f)]
    public void A_launch_shows_three_seconds_and_returns_to_the_view_of_before(string look, CameraMode stored, float end)
    {
        Docked(look); Set("_cameraMode", stored);
        Assert.False(Running);
        Launch();
        Assert.True(Running); Assert.Equal(CameraMode.ExternalOverride, Mode);
        // OverrideThrottle(1.0f) and the coast bit (trekigc.cpp:2922-2924).
        Assert.Equal(1f, Get<float>("_throttle")); Assert.False(Get<bool>("_coastToggled"));
        Wait(2.9f);
        Assert.Equal(CameraMode.ExternalOverride, Mode);
        Wait(0.2f);
        Assert.Equal(stored, Mode); Assert.True(Running);          // the HUD is back, the camera glides
        Wait(end - 3.2f); Assert.True(Running);
        Wait(0.3f); Assert.False(Running); Assert.Equal(stored, Mode);
    }

    [SkippableFact]
    public void Off_changes_nothing_at_all()
    {
        Docked("off"); Launch();
        Assert.Null(View); Assert.Equal(CameraMode.Cockpit, Mode);
        Assert.Equal(-0.3f, Get<float>("_throttle")); Assert.True(Get<bool>("_coastToggled"));
        object?[] step = [Vector3.Zero, Matrix.Identity, 1f, 0.05f, null];
        Assert.Equal(false, typeof(Game1).GetMethod("TryStepLaunchView", Hidden)!.Invoke(_game, step));
        // The camera is the cockpit's, to the bit.
        var seen = ((Matrix View, Matrix Proj, Vector3 Eye))Call("ComputeFlightCamera", new Vector3(1, 2, 3), Matrix.Identity, SimOrientation(), 1.5f, 0.05f)!;
        var (view, proj) = new CockpitCamera().Matrices(new Vector3(1, 2, 3), Matrix.Identity, 1.5f, out var eye, 0f);
        Assert.Equal((view, proj, eye), seen);
        // A carrier keeps the port's camera of before.
        Assert.Equal(false, Call("ArmCarrierLaunchView", (short)9, new SimVec(0, 0, 0)));
    }

    [SkippableFact]
    public void The_station_may_be_gone_when_the_ship_is_out()
    {
        Docked("classic");
        ((Dictionary<short, DataStationIGC>)_session.World.Stations).Clear();
        Launch(); Assert.True(Running);
        Wait(0.1f);
        Assert.True(Vector3.Dot(View!.Pose.Forward, Vector3.Backward) > 0.99f);   // it still looks at where it was
    }

    [SkippableFact]
    public void A_carrier_launch_has_the_view_but_leaves_the_throttle()
    {
        Docked("a"); Set("_dockedActive", false); Launch(); Assert.False(Running);
        Set("_throttle", 0.2f);
        Assert.Equal(true, Call("ArmCarrierLaunchView", (short)9, new SimVec(0, 0, 100)));
        Update();
        Assert.True(Running); Assert.Equal(0.2f, Get<float>("_throttle"));       // trekigc.cpp:4238 has no OverrideThrottle
    }

    // ---- who never gets it ----
    [SkippableTheory]
    [InlineData("nothing")]
    [InlineData("training")]
    [InlineData("vr")]
    [InlineData("freecam")]
    [InlineData("director")]
    [InlineData("capture")]
    [InlineData("rewatch")]
    [InlineData("recording run")]
    [InlineData("gunner")]
    [InlineData("spawn in space")]
    public void Some_never_get_it(string who)
    {
        Docked("a");
        void Fake(string field) => Set(field, RuntimeHelpers.GetUninitializedObject(Nullable.GetUnderlyingType(Info(field).FieldType) ?? Info(field).FieldType));
        switch (who)
        {
            case "training": Fake("_trainingSession"); break;
            case "vr": Fake("_vrHost"); break;
            case "freecam": Set("_freeCamActive", true); break;
            case "director": Set("_directorActive", true); break;
            case "capture": Fake("_captureSpec"); break;
            case "rewatch": Fake("_rewatch"); break;
            case "recording run": Set("_autoPlan", new LiveProof.AutoProofPlan { AutoSide = 0 }); break;
            case "spawn in space": Set("_dockedActive", false); break;
        }
        if (who == "gunner") Status(parent: 9);
        else Launch();
        Update();
        Assert.Equal(who == "nothing", Running);
        if (who == "gunner") { Launch(); Assert.False(Running); }      // out of the turret later: no launch
        foreach (string field in new[] { "_trainingSession", "_vrHost", "_rewatch" }) Set(field, null);
    }

    // ---- what ends it ----
    [SkippableTheory]
    [InlineData("dock")]
    [InlineData("warp")]
    [InlineData("leave")]
    [InlineData("die")]
    public void Docking_warping_leaving_and_dying_end_it_at_once(string what)
    {
        foreach (float at in new[] { 0.5f, 3.3f })
        {
            Docked("b"); Launch(); Wait(at); Assert.True(Running);
            switch (what)
            {
                case "dock": Status(station: Station); break;
                case "warp": Status(sector: 2); break;
                case "leave": Set("_state", Enum.Parse(Info("_state").FieldType, "Lobby")); break;
                case "die": Call("RequestOverrideCamera", new SimVec(0, 0, 0), 10f, 5.0); break;
            }
            if (what != "die") { Update(); Call("UpdateLaunchView"); }
            Assert.False(Running);
            Assert.Equal(what == "die" ? CameraMode.ExternalOverride : CameraMode.Cockpit, Mode);
            if (what == "die")
            {
                Set("_nowSeconds", Get<double>("_nowSeconds") + 5.1); Call("UpdateOverrideCameraExpiry");
                Assert.Equal(CameraMode.Cockpit, Mode);
            }
            Assert.Null(Info("_launchPending").GetValue(_game));
        }
    }

    [SkippableFact]
    public void It_ends_when_no_picture_is_drawn()
    {
        Docked("classic"); Launch();
        Set("_nowSeconds", 3.05); Update(); Assert.Equal(CameraMode.Cockpit, Mode);
        Set("_nowSeconds", 7.0); Update(); Assert.False(Running);
    }

    [SkippableTheory]
    [InlineData("classic", false)]
    [InlineData("a", true)]
    [InlineData("b", true)]
    public void Steering_ends_looks_a_and_b_but_not_natives(string look, bool ends)
    {
        Docked(look); Launch(); Wait(0.5f);
        Call("WatchLaunchControls", new FlightCommand(new ControlData(0f, 0f, 0f, 1f), 0), new MouseState());
        Assert.Equal(CameraMode.ExternalOverride, Mode);
        Call("WatchLaunchControls", new FlightCommand(new ControlData(1f, 0f, 0f, 1f), 0), new MouseState());
        Assert.Equal(ends ? CameraMode.Cockpit : CameraMode.ExternalOverride, Mode);
        if (!ends) return;
        Wait(0.5f); Assert.False(Running);
    }

    // ---- the hands ----
    private static FlightCommand Hands(float yaw = 0f, int state = 0, float throttle = 1f) => new(new ControlData(yaw, 0f, 0f, throttle), state);

    [Fact]
    public void What_is_held_since_the_launch_is_not_taking_over()
    {
        var keys = new LaunchKeys(); keys.Begin();
        int fire = ShipControlState.AllWeapons;
        Assert.False(keys.TookOver(Hands(0.4f, fire), false));       // a stick off its middle, fire still held
        Assert.False(keys.TookOver(Hands(0.5f, fire), false));
        Assert.False(keys.TookOver(Hands(0.4f), false));
        Assert.True(keys.TookOver(Hands(0.4f, fire), false));        // pressed again
        keys.Begin();
        Assert.False(keys.TookOver(Hands(), false));
        // Booster, thrusters and throttle leave the view alone.
        Assert.False(keys.TookOver(Hands(0f, ShipControlState.AfterburnerButton | ShipControlState.LeftButton, -1f), false));
        Assert.True(keys.TookOver(Hands(), true));                   // a missile
        keys.Begin(); keys.TookOver(Hands(), false); Assert.True(keys.TookOver(Hands(-0.3f), false));
    }

    [Fact]
    public void A_view_key_ends_looks_a_and_b_and_does_nothing_else()
    {
        var keys = new LaunchKeys(); keys.Begin();
        Assert.False(keys.LetsThrough("ViewChase", true, LaunchViewLook.Orbit));     // still down from the hangar
        Assert.False(keys.TookOver(Hands(), false));
        Assert.False(keys.LetsThrough("CycleView", true, LaunchViewLook.Orbit));
        Assert.True(keys.TookOver(Hands(), false));
        Assert.False(keys.LetsThrough("CycleView", true, LaunchViewLook.Off));       // the shot is over, the key still down
        Assert.True(keys.LetsThrough("CycleView", false, LaunchViewLook.Off));
        Assert.True(keys.LetsThrough("CycleView", true, LaunchViewLook.Off));
        Assert.True(keys.LetsThrough("TargetEnemy", true, LaunchViewLook.FlyBy));    // everything else works
        Assert.True(keys.LetsThrough("PitchUp", true, LaunchViewLook.FlyBy));
    }

    [Fact]
    public void Classic_is_deaf_to_the_keys_native_does_not_hear()
    {
        foreach (string action in new[] { "PitchUp", "YawLeft", "RollRight", "ThrottleUp", "ThrottleDown", "LockVector", "ToggleCloak", "TargetEnemy",
            "ToggleAutopilot", "CycleView", "ViewRear", "Ripcord", "Suicide", "SwapWeapon1", "Reload", "QuickChat" })
            Assert.True(LaunchKeys.NativeIsDeaf(action), action);
        foreach (string action in new[] { "ThrustForward", "ThrustLeft", "FireBooster", "FireWeapon", "FireMissile", "DropMine", "DropChaff", "ThrottleZero",
            "Throttle33", "Throttle66", "ThrottleFull", "MatchSpeed", "ToggleMouse", "StartChat", "Help", "ScreenShot", "ChatPageUp", "ToggleHud", "Quit" })
            Assert.False(LaunchKeys.NativeIsDeaf(action), action);
        // Every name is one of the action map's.
        var known = InputActionCatalog.Definitions.Select(a => a.Name).ToHashSet();
        foreach (string action in known) { _ = LaunchKeys.NativeIsDeaf(action); }
        Assert.Contains("LockVector", known); Assert.Contains("CycleView", known);
        // Steering held through the end takes hold; a command does not fire late.
        var keys = new LaunchKeys(); keys.Begin();
        Assert.False(keys.LetsThrough("YawLeft", true, LaunchViewLook.Classic)); Assert.False(keys.LetsThrough("Suicide", true, LaunchViewLook.Classic));
        Assert.True(keys.LetsThrough("YawLeft", true, LaunchViewLook.Off)); Assert.False(keys.LetsThrough("Suicide", true, LaunchViewLook.Off));
    }
}
