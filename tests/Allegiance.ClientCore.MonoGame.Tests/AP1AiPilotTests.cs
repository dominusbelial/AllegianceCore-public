using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// AP1 — hand the ship to the AI pilot and take it back. A <c>Game1</c> without a window goes through the steps of a flight frame in
/// the order of <c>UpdateFlying</c>; the "brain" is a thread that never stops giving orders of its own mark, faster and ruder than a
/// real one. The real brain, the real frame and a real battle are in <c>tools/ap1-pilot-proof</c>.
/// </summary>
[Collection("LiveNetwork")]
public sealed partial class AP1AiPilotTests : IDisposable
{
    private const short Me = 5;
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const float Mark = 0.777f;                       // no key and no stick of these tests gives it
    private static readonly ControlData Its = new(Mark, 0.111f, -0.333f, 0.5f);
    private const int ItsState = ShipControlState.AllWeapons | ShipControlState.LeftButton;

    private readonly string _dir = Directory.CreateTempSubdirectory("ap1-").FullName;
    private readonly string? _profileBefore = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
    private readonly Game1 _game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
    private readonly ConnectionSession _session = new();
    private readonly Wire _wire = new();
    private readonly SkirmishHost _host = (SkirmishHost)RuntimeHelpers.GetUninitializedObject(typeof(SkirmishHost));
    private readonly int[] _axes = new int[4];
    private readonly bool[] _buttons = new bool[8];
    private readonly List<Thread> _brains = [];
    private volatile bool _stop;
    private bool _stick;
    private long _ticks;
    private int _dx;
    private ButtonState _left, _middle, _right;

    public AP1AiPilotTests()
    {
        GC.SuppressFinalize(_game); GC.SuppressFinalize(_host);
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(_dir, "player.json"));
        typeof(ConnectionSession).GetField("_transport", Hidden)!.SetValue(_session, _wire);
        _session.World.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(Me, 0, new ControlData(0, 0, 0, 1f), 1, default,
            Allegiance.Core.Sim.Orientation.Identity, default, new float[3], 1f, 1f, 1f, 1f, 1f, 0f, 0f) });
        Status();
        _session.World.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageStarted });
        Side(0);

        typeof(SkirmishHost).GetField("<Options>k__BackingField", Hidden)!.SetValue(_host, new SkirmishOptions());
        typeof(SkirmishHost).GetField("_server", Hidden)!.SetValue(_host, RuntimeHelpers.GetUninitializedObject(typeof(Allegiance.Server.Server)));
        Set("_skirmish", _host); Set("_session", _session); Set("_proofEnabled", true);
        Set("_ownSim", new OwnShipSimulator()); Set("_hangarLaunch", new HangarLaunchSequence());
        Set("_joystickFlight", new JoystickFlightController()); Set("_gamePadFlight", new JoystickFlightController());
        Set("_joystickSamples", new List<JoystickDeviceSample>()); Set("_joystickDevicesLogged", ""); Set("_joystickFrameTicks", -1L); Set("_joystickBindings", new JoystickBindingResolver());
        Set("_mouseFlight", new MouseFlightController()); Set("_mouseFlightEnabled", true); Set("_spectatorFollowId", (short)-1);
        Set("_groupFire", true); Set("_turretOrientation", new Allegiance.Core.Sim.Orientation());
        Set("_autoPlan", new AutoProofPlan());
        Set("_touchChecked", true); Set("_proofMouse", new MouseState());
        Set("_state", Enum.Parse(Info("_state").FieldType, "Flying")); Set("_cameraMode", CameraMode.Cockpit);
        // The port's layout before per-device bindings: roll 0, pitch 1, throttle 2, yaw 3; fire on 1, booster on 2.
        _game.JoystickSource = () => _stick ? [new(0, "AP1 test stick", (int[])_axes.Clone(), (bool[])_buttons.Clone())] : [];
    }

    public void Dispose()
    {
        _stop = true;
        foreach (var brain in _brains) brain.Join();
        _session.Dispose();
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", _profileBefore);
        Directory.Delete(_dir, true);
    }

    /// <summary>Keeps the message number of every packet that would have gone out.</summary>
    private sealed class Wire : ITransport
    {
        public readonly ConcurrentQueue<ushort> Sent = new();
        public bool IsConnected => true;
        public ConnectionId LocalId => default;
        public ushort BoundPort => 0;
        public void Host(ushort port = 0) { }
        public void Join(string address, ushort port, string playerName) { }
        public void Shutdown() { }
        public void Send(ConnectionId to, ReadOnlySpan<byte> payload, bool guaranteed) => Sent.Enqueue(BitConverter.ToUInt16(payload[2..]));
        public void SendCoalescing(ConnectionId to, ReadOnlySpan<byte> payload, int key) => Send(to, payload, false);
        public void SendGuaranteedCoalescing(ConnectionId to, ReadOnlySpan<byte> payload, int key) => Send(to, payload, true);
    }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private T Get<T>(string name) => (T)Info(name).GetValue(_game)!;
    private static readonly ConcurrentDictionary<(string, int), MethodInfo> Methods = new();
    private object? Call(string name, params object?[] args)
    {
        var method = Methods.GetOrAdd((name, args.Length), key => typeof(Game1).GetMethods(Hidden).Single(m => m.Name == key.Item1 && m.GetParameters().Length == key.Item2));
        try { return method.Invoke(_game, args); }
        catch (TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
    }
    private void Side(short side) => typeof(ClientWorld).GetProperty("MySideId")!.SetValue(_session.World, (short?)side);
    private void Status(short station = -1, short parent = -1, short sector = 1) => _session.World.Apply(new ShipStatusMessage
        { ShipId = Me, HullId = 1, SectorId = sector, StationId = station, ParentId = parent, State = ShipStatusMessage.StateFlying });
    private bool BotFlies => Get<PilotLease?>("_aiPilot") is not null;
    private PilotLease Lease => Get<PilotLease>("_aiPilot");

    /// <summary>What <c>AiPilot.HandOver</c> does, with a brain that shouts.</summary>
    private void HandOver(bool brain = true)
    {
        Call("LetPilotFly", (Func<ConnectionSession, PilotLease?>)(session =>
        {
            var lease = session.LendToPilot();
            if (!brain) return lease;
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                using var scope = lease.Enter();
                for (int i = 0, late = 0; !_stop && late < 40; i++)
                {
                    if (!lease.Valid) late++;                         // it goes on for a while after its end, as a late decision does
                    session.CommandControls(Its, ItsState);
                    if (i % 7 == 0) session.SendFireMissile();
                    lease.Beat(null);
                    ready.Set();
                    if (i % 16 == 0) Thread.Sleep(1);
                }
            }) { IsBackground = true };
            _brains.Add(thread);
            thread.Start();
            ready.Wait();
            return lease;
        }));
    }

    /// <summary>One flight frame as far as the controls go. Returns the player's own command and the one the ship gets.</summary>
    private (FlightCommand Mine, FlightCommand Flown) Frame(params Keys[] down)
    {
        const float dt = 1 / 60f;
        var keys = (KeyboardState)Call("WithoutAiPilotKey", new KeyboardState(down))!;
        Set("_proofMouse", new MouseState(0, 0, 0, _left, _middle, _right, ButtonState.Released, ButtonState.Released));
        var time = new GameTime(TimeSpan.FromTicks(++_ticks), TimeSpan.FromSeconds(dt));
        Call("UpdateAiPilotKeys", keys, time, false);
        if (Get<bool>("_dockedActive")) { Call("WatchAiPilot"); return default; }

        var input = (FlightInputState)Call("SampleManualFlightInput", keys, false, keys.IsKeyDown(Keys.LeftShift))!;
        var cmd = FlightInput.Translate(input);
        var mouse = Get<MouseFlightController>("_mouseFlight");
        if (BotFlies) mouse.Settle(dt);
        var (yaw, pitch) = MouseFlightController.MapResponse(mouse.Update(_dx, 0), mouse.Deadzone, mouse.LinearControls);
        if (yaw != 0 || pitch != 0) cmd = cmd with { Controls = cmd.Controls with { Yaw = yaw, Pitch = pitch } };
        var before = cmd.Controls;
        object?[] sticks = [cmd, Call("CurrentJoystickFrame", time), false, false, false];
        cmd = (FlightCommand)typeof(Game1).GetMethod("ApplyJoystickFlight", Hidden)!.Invoke(_game, sticks)!;
        var flown = (FlightCommand)Call("AiPilotCommand", cmd, before, (bool)sticks[4]!, false)!;
        Call("WatchAiPilot");
        return (cmd, flown);
    }

    private static bool IsIts(in FlightCommand c) => c.Controls.Yaw == Its.Yaw && c.Controls.Pitch == Its.Pitch && c.Controls.Roll == Its.Roll;

    // ---- never both ----

    private enum Place { Flying, Fighting, Aleph, Docking, Hangar, Pod, Turret }

    [Fact]
    public void The_bot_says_on_my_way_in_the_originals_voice() =>
        Assert.Equal(AiPilotTakeover.HandOverVoice, Allegiance.Core.Audio.NativeVoiceCatalog.Definitions["voOnMyWaySound"].Stem);

    [Fact]
    public void In_a_thousand_random_hand_overs_no_frame_has_the_controls_of_both()
    {
        var random = new Random(20261225);
        int handOvers = 0, frames = 0, itsFrames = 0, mineFrames = 0;
        var seen = new Dictionary<Place, int>();
        _stick = true;
        for (; handOvers < 1000;)
        {
            var place = (Place)random.Next(7);
            Status(station: place == Place.Hangar ? (short)7 : (short)-1, parent: place == Place.Turret ? (short)9 : (short)-1,
                sector: place == Place.Aleph ? (short)(1 + random.Next(2)) : (short)1);
            Set("_dockedActive", place == Place.Hangar);
            Set("_turretSeeded", place == Place.Turret);
            Array.Clear(_axes); Array.Clear(_buttons); _dx = 0; _left = _middle = _right = ButtonState.Released;
            Get<MouseFlightController>("_mouseFlight").Reset();
            Frame();                                                  // hands off
            HandOver();
            handOvers++;
            seen[place] = seen.GetValueOrDefault(place) + 1;
            for (int i = random.Next(4); i >= 0; i--) Check(Frame(), place, itsTurn: true);

            // One press or push of any device takes it back.
            Keys[] keys = [];
            bool hangar = place == Place.Hangar;
            switch (random.Next(hangar ? 3 : 8))
            {
                case 0: keys = [Any(Keys.W, Keys.S, Keys.Left, Keys.Up, Keys.Space, Keys.OemPlus, Keys.C)]; break;
                case 1: keys = [Keys.LeftAlt, Keys.P]; break;
                case 2: _left = ButtonState.Pressed; break;
                case 3: _axes[3] = 9000 * random.Next(1, 4) * (random.Next(2) * 2 - 1); break;
                case 4: _buttons[1 + random.Next(2)] = true; break;
                case 5: _dx = random.Next(300, 900); break;
                case 6: _axes[2] = -20000; break;
                case 7: _middle = ButtonState.Pressed; break;
            }
            var lease = Lease;
            var (mine, flown) = Frame(keys);
            Assert.False(BotFlies);
            Assert.False(lease.Valid);
            Assert.Equal(mine, flown);                                // and the press is in it
            for (int i = random.Next(3); i >= 0; i--) Check(Frame(keys), place, itsTurn: false);
        }
        Assert.Equal(7, seen.Count);
        Assert.True(itsFrames > 800 && mineFrames > 800);
        // Not one plain bot command went out, in none of the frames and none of the bursts after the end.
        Assert.DoesNotContain(ShipUpdate.Fmid, _wire.Sent);

        Keys Any(params Keys[] of) => of[random.Next(of.Length)];
        void Check((FlightCommand Mine, FlightCommand Flown) frame, Place place, bool itsTurn)
        {
            frames++;
            Assert.Equal(itsTurn, BotFlies);
            if (place == Place.Hangar) return;
            if (!itsTurn) { Assert.Equal(frame.Mine, frame.Flown); mineFrames++; return; }
            Assert.True(IsIts(frame.Flown), $"{frame.Flown}");
            Assert.Equal(ItsState, frame.Flown.StateM);
            itsFrames++;
        }
    }

    [Fact]
    public void Looking_through_the_turrets_and_the_target_keys_leave_the_bot_at_the_controls()
    {
        Status(station: -1, parent: -1, sector: 1);
        Frame();
        HandOver();
        Set("_nowSeconds", 100.0);
        Frame(Keys.LeftShift);
        Set("_nowSeconds", 100.1);
        Frame(Keys.LeftShift, Keys.V);
        Set("_nowSeconds", 101.0);
        Frame(Keys.LeftShift);
        Frame();
        Frame(Keys.K);
        Frame(Keys.LeftShift, Keys.Z);
        Assert.True(BotFlies);

        Frame();
        Set("_nowSeconds", 102.0);
        Frame(Keys.LeftShift);
        Assert.True(BotFlies);
        Set("_nowSeconds", 102.5);
        Frame(Keys.LeftShift);
        Assert.False(BotFlies);           // the booster
    }

    [Fact]
    public void After_the_end_nothing_the_bot_still_does_reaches_the_server_or_the_ship()
    {
        HandOver();
        Frame(); Thread.Sleep(20); Frame();
        var lease = Lease;
        Assert.NotEmpty(_wire.Sent);                                  // its missiles go out through the player's own call
        Frame(Keys.W);
        while (_wire.Sent.TryDequeue(out _)) { }
        foreach (var brain in _brains) brain.Join();                  // it shouted on meanwhile
        Assert.Empty(_wire.Sent);
        Assert.True(lease.Dropped > 0);
        Assert.False(lease.TryRead(Environment.TickCount64, out _, out _));
        _session.CommandControls(Its);                                // the game's own thread was never restricted
        Assert.Single(_wire.Sent);
    }

    // ---- what the player finds, and what counts ----

    [Fact]
    public void The_ship_keeps_its_throttle_cloak_and_target_and_the_camera_is_the_players()
    {
        Set("_cameraMode", CameraMode.Chase); Set("_throttle", 1f);
        HandOver(brain: false);
        using (Lease.Enter()) { _session.CommandControls(new(0.2f, 0f, 0f, -0.4f), ShipControlState.CloakActive); Lease.Beat(null); }
        Frame();
        Set("_directorActive", true); Set("_freeCamActive", true);
        var (mine, flown) = Frame(Keys.Left);
        Assert.False(BotFlies);
        Assert.Equal((false, false, CameraMode.Chase), (Get<bool>("_directorActive"), Get<bool>("_freeCamActive"), Get<CameraMode>("_cameraMode")));
        Assert.Equal(-0.4f, flown.Controls.Throttle);
        Assert.NotEqual(0, flown.StateM & ShipControlState.CloakActive);
        Assert.NotEqual(0f, flown.Controls.Yaw);                      // the press is flown in this very frame
        Assert.Equal(mine, flown);
    }

    [Fact]
    public void A_key_held_at_the_hand_over_counts_only_when_it_is_pressed_again()
    {
        HandOver(brain: false);
        Set("_aiPilot", null);
        Frame(Keys.W);
        // The hand-over itself, with W held: the real chord.
        HandOver(brain: false);
        Frame(Keys.W); Frame(Keys.W);
        Assert.True(BotFlies);
        Frame(); Assert.True(BotFlies);
        Frame(Keys.W); Assert.False(BotFlies);
    }

    [Fact]
    public void Letting_go_of_Alt_before_P_presses_nothing_else()
    {
        HandOver(brain: false);
        Frame(); Frame(Keys.LeftAlt);
        Frame(Keys.LeftAlt, Keys.P);
        Assert.False(BotFlies);                                       // the same key gives it back
        var left = (KeyboardState)Call("WithoutAiPilotKey", new KeyboardState(Keys.P))!;
        Assert.False(left.IsKeyDown(Keys.P));
        Assert.True(((KeyboardState)Call("WithoutAiPilotKey", new KeyboardState(Keys.LeftAlt, Keys.P))!).IsKeyDown(Keys.P));
        Assert.False(((KeyboardState)Call("WithoutAiPilotKey", new KeyboardState())!).IsKeyDown(Keys.P));
        Assert.True(((KeyboardState)Call("WithoutAiPilotKey", new KeyboardState(Keys.P))!).IsKeyDown(Keys.P));   // let go: P is P again
    }

    /// <summary>Ten minutes of a stick at rest: 12 bits, up to 8 % beside the centre, two counts of noise and now and then a spike of
    /// 1.5 %. A worn one rests far outside the dead zone.</summary>
    [Theory]
    [InlineData(0.00f)] [InlineData(0.05f)] [InlineData(-0.08f)] [InlineData(0.11f)] [InlineData(0.30f)]
    public void The_idle_noise_of_a_stick_does_not_take_over(float centre)
    {
        var random = new Random(7);
        _stick = true;
        HandOver(brain: false);
        for (int frame = 0; frame < 36_000; frame++)
        {
            for (int axis = 0; axis < 4; axis++)
            {
                double noise = (random.NextDouble() + random.NextDouble() - 1) * 0.004 + (random.Next(500) == 0 ? 0.015 * (random.Next(2) * 2 - 1) : 0);
                _axes[axis] = (int)(Math.Round((centre + noise) * 2048) * 16);
            }
            Frame();
            Assert.True(BotFlies, $"frame {frame}");
        }
        _axes[3] = (int)((centre + (centre < 0 ? -0.25f : 0.25f)) * 32767);
        var (mine, flown) = Frame();
        Assert.False(BotFlies);
        Assert.Equal(mine, flown);
        Assert.NotEqual(0f, flown.Controls.Yaw);
    }

    [Fact]
    public void A_bumped_or_creeping_mouse_does_not_take_over_and_a_moved_one_does()
    {
        HandOver(brain: false);
        for (int i = 0; i < 6000; i++)
        {
            _dx = i % 2 == 0 ? 2 : 0;                                 // it creeps 60 points a second
            if (i % 600 == 0) _dx = 60;                               // and is bumped every ten seconds
            Frame();
            Assert.True(BotFlies, $"frame {i}");
        }
        int moved = 0;
        for (_dx = 25; BotFlies && moved < 20; moved++) Frame();
        Assert.InRange(moved, 1, 15);                                 // a quarter of a second of an easy movement
        Assert.NotEqual(0f, Get<MouseFlightController>("_mouseFlight").Current.Yaw);   // which goes on steering
    }

    [Fact]
    public void Typing_does_not_take_over()
    {
        HandOver(brain: false);
        var time = new GameTime();
        Call("UpdateAiPilotKeys", new KeyboardState(), time, false);
        Call("UpdateAiPilotKeys", new KeyboardState(Keys.W, Keys.A, Keys.Space), time, true);
        Call("UpdateAiPilotKeys", new KeyboardState(Keys.W), time, false);   // still held when the line is sent
        Assert.True(BotFlies);
        Call("UpdateAiPilotKeys", new KeyboardState(), time, false);
        Call("UpdateAiPilotKeys", new KeyboardState(Keys.W), time, false);
        Assert.False(BotFlies);
    }

    /// <summary>F2H — filming, the keys that steer and the mouse move the camera and never reach the ship.</summary>
    [Fact]
    public void While_it_is_filmed_the_flight_keys_are_the_cameras_and_a_weapon_still_takes_over()
    {
        HandOver(brain: false);
        var time = new GameTime();
        KeyboardState Frame(params Keys[] keys) => (KeyboardState)Call("UpdateAiPilotKeys", new KeyboardState(keys), time, false)!;
        Set("_directorActive", true);
        Frame();
        foreach (var key in new[] { Keys.W, Keys.S, Keys.A, Keys.D, Keys.Q, Keys.E, Keys.Insert, Keys.X, Keys.Up, Keys.Down, Keys.Left, Keys.Right })
        {
            Assert.Equal([Keys.F1], Frame(key, Keys.F1).GetPressedKeys());
            Assert.True(BotFlies, key.ToString());
            Frame();
        }
        Assert.True(Get<Director>("_aiDirector").Held);
        Set("_proofMouse", new MouseState(0, 0, 0, ButtonState.Pressed, ButtonState.Pressed, ButtonState.Pressed, ButtonState.Released, ButtonState.Released));
        Frame();
        Assert.True(BotFlies);
        Set("_proofMouse", new MouseState());

        // Out of the view with a key still down: it means nothing until it is pressed again.
        Frame(Keys.W);
        Set("_directorActive", false);
        Assert.Empty(Frame(Keys.W).GetPressedKeys());
        Assert.True(BotFlies);
        Frame();
        Frame(Keys.W);
        Assert.False(BotFlies);

        HandOver(brain: false);
        Set("_directorActive", true);
        Frame();
        Frame(Keys.Space);   // fire
        Assert.False(BotFlies);
    }

    [Fact]
    public void A_silent_brain_lets_go_of_the_trigger_and_then_of_the_stick()
    {
        var lease = _session.LendToPilot();
        using (lease.Enter()) { _session.CommandControls(Its, ItsState); lease.Beat(null); }
        long now = Environment.TickCount64;
        Assert.True(lease.TryRead(now, out _, out int state)); Assert.Equal(ItsState, state);
        Assert.True(lease.TryRead(now + PilotLease.TriggerMs + 50, out _, out state)); Assert.Equal(ShipControlState.LeftButton, state);
        Assert.False(lease.TryRead(now + PilotLease.SilentMs + 50, out _, out _));
    }

    // ---- every end ----

    [Fact]
    public void It_ends_with_the_battle()
    {
        Ends("game over", () => _session.World.Apply(new GameOver()));
        typeof(ClientWorld).GetField("_gameOver", Hidden)!.SetValue(_session.World, null);
        Ends("stage", () => _session.World.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageStarted + 1 }),
            () => _session.World.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageStarted }));
        Ends("new match", () => typeof(ClientWorld).GetProperty("MissionGeneration")!.SetValue(_session.World, _session.World.MissionGeneration + 1));
        Ends("other side", () => Side(1));
        Ends("left the flight", () => Set("_state", Enum.Parse(Info("_state").FieldType, "ReadyCheck")), () => Set("_state", Enum.Parse(Info("_state").FieldType, "Flying")));
        Ends("spectator", () => Set("_localSpectating", true), () => Set("_localSpectating", false));
        Ends("skirmish gone", () => Set("_skirmish", null), () => Set("_skirmish", _host));
        var other = new ConnectionSession();
        Ends("another session", () => Set("_session", other), () => Set("_session", _session));
        other.Dispose();
        Ends("connection lost", () => ((ITransportSite)_session).OnSessionLost());

        void Ends(string how, Action end, Action? back = null)
        {
            HandOver(brain: false);
            Set("_aiBattle", Call("AiPilotBattle"));
            Call("WatchAiPilot");
            var lease = Lease;
            end();
            Call("WatchAiPilot");
            Assert.False(BotFlies, how);
            Assert.False(lease.Valid, how);
            back?.Invoke();
            Call("WatchAiPilot");
            Assert.False(BotFlies, how + ": it must not come back by itself");
        }
    }

    [Fact]
    public async Task Leaving_and_closing_end_it()
    {
        HandOver(brain: false);
        var lease = Lease;
        Set("_skirmish", null);                                       // the host is only half a one here
        Set("_skirmishStop", Task.CompletedTask);
        Call("RetireSkirmish", false);
        Assert.False(BotFlies);
        Assert.False(lease.Valid);
        await Get<Task>("_skirmishStop");
    }

    [Fact]
    public void Death_pod_hangar_and_relaunch_do_not_end_it()
    {
        HandOver(brain: false);
        foreach (var (station, docked) in new[] { ((short)-1, false), ((short)7, true), ((short)-1, false), ((short)7, true) })
        {
            Status(station: station);
            Set("_dockedActive", docked);
            Frame();
            Assert.True(BotFlies);
        }
    }

    [Fact]
    public void It_is_for_the_offline_skirmish_and_for_servers_that_allow_it()
    {
        Assert.Null(Call("WhyNoAiPilot"));
        var options = typeof(SkirmishHost).GetField("<Options>k__BackingField", Hidden)!;
        options.SetValue(_host, new SkirmishOptions { HostLan = true });
        Assert.Contains("does not allow the AI pilot", (string?)Call("WhyNoAiPilot"));   // AP1D: elsewhere the server has to allow it
        Set("_skirmish", null);                                       // an online game
        Assert.Contains("does not allow the AI pilot", (string?)Call("WhyNoAiPilot"));
        Frame(Keys.LeftAlt, Keys.P);
        Assert.False(BotFlies);
        Assert.Contains(_session.World.Events.Chats, l => l.Message.Contains("This server does not allow the AI pilot"));
    }

    [Fact]
    public void A_profile_written_while_it_was_on_knows_nothing_of_it()
    {
        var off = Written();
        HandOver(brain: false);
        Assert.Equal(off, Written());
        Assert.DoesNotContain("pilot\": true", off, StringComparison.OrdinalIgnoreCase);
        var fresh = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(fresh);
        Assert.Null(Info("_aiPilot").GetValue(fresh));
        // Nor is there a switch for it: not on the command line, and the Options row only opens the key list.
        Assert.DoesNotContain(typeof(Game1.LaunchOptions).GetProperties(), p => p.Name.Contains("AiPilot"));

        static string Written() { var p = IntroPreferences.Load(); p.Pilot = "AP1"; p.Save(); return File.ReadAllText(IntroPreferences.FilePath); }
    }

    [Fact]
    public void The_options_row_explains_the_key_and_the_browser_has_none()
    {
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, 0.1f);
        var menu = new OptionsMenuModel { Row0 = 2 };
        menu.Activate(state);
        Assert.Equal(OptionsMenuModel.Page.Game, menu.Current);
        Assert.DoesNotContain(menu.Rows(state), r => r.Label.Contains("AI pilot"));
        var row = menu.Rows(state with { AiPilotKey = "Alt+P" }).Single(r => r.Label.Contains("AI pilot"));
        Assert.StartsWith("AI pilot: Alt+P - a bot flies your ship", row.Label);
        Assert.EndsWith(row.Detail!, row.Label);
        Assert.Equal(OptionsMenuModel.OptionsCommand.MapKeysAndControls, row.Command);
    }

    [Fact]
    public void The_key_is_free_in_both_layouts_and_every_flight_key_takes_over()
    {
        var mine = InputActionCatalog.Definitions.Single(a => a.Name == AiPilotTakeover.Toggle);
        Assert.DoesNotContain(InputActionCatalog.Definitions, a => a != mine && (a.Default == mine.Default || a.NativeDefault == mine.Default));
        foreach (string action in new[] { "ThrustForward", "YawLeft", "FireWeapon", "FireMissile", "FireBooster", "DropChaff", "DropMine", "ToggleCloak",
            "ThrottleFull", "MatchSpeed", "LockVector", "Ripcord", "ToggleAutopilot", "ExecuteCommand" })
            Assert.Contains(action, AiPilotTakeover.FlightActions);
        foreach (string action in new[] { "ViewChase", "ViewCommand", "StartChat", "ToggleStarmap", "Scoreboard", "ViewTurret", "TargetFriendlyBomber", "TargetEnemyBaseNearest",
            AiPilotTakeover.Toggle })
            Assert.DoesNotContain(action, AiPilotTakeover.FlightActions);
    }

    [Fact]
    public void Shift_alone_is_the_booster_but_Shift_with_another_key_is_not()
    {
        var hands = new AiPilotTakeover();
        hands.Begin();
        Assert.False(hands.Modifier(down: true, otherKey: false, 0));     // held since before the hand-over
        Assert.False(hands.Modifier(true, false, 5));
        hands.Modifier(false, false, 6);

        Assert.False(hands.Modifier(true, false, 7));                     // Shift, then V
        Assert.False(hands.Modifier(true, true, 7.2));
        Assert.False(hands.Modifier(true, false, 9));
        hands.Modifier(false, false, 10);

        Assert.False(hands.Modifier(true, false, 11));                    // the booster
        Assert.True(hands.Modifier(true, false, 11.01 + AiPilotTakeover.ModifierSeconds));
        Assert.True(hands.Modifier(true, true, 12));
    }
}
