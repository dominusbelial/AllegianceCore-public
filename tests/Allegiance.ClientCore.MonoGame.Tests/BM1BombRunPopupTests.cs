using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using static Allegiance.TestInfra.BM1BombRunWorld;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BM1 — the popup that asks a commanding player who leads the next bomb run. A <c>Game1</c> without a window, a client world as the
/// server would fill it, and the messages the game sends.</summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class BM1BombRunPopupTests : IDisposable
{
    private const short Me = 5, Viper = 7, Falcon = 8, Chief = 9;
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Keys[] Assign = [Keys.LeftAlt, Keys.R], Next = [Keys.LeftAlt, Keys.N], NotNow = [Keys.LeftAlt, Keys.X];
    private readonly string _dir = Directory.CreateTempSubdirectory("bm1-").FullName;
    private readonly string? _profileBefore = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
    private readonly Game1 _game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
    private readonly ConnectionSession _session = new();
    private readonly Wire _wire = new();
    private readonly SkirmishHost _host = (SkirmishHost)RuntimeHelpers.GetUninitializedObject(typeof(SkirmishHost));
    private double _now;

    public BM1BombRunPopupTests()
    {
        Require.Artwork();
        GC.SuppressFinalize(_game); GC.SuppressFinalize(_host);
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(_dir, "player.json"));
        typeof(ConnectionSession).GetField("_transport", Hidden)!.SetValue(_session, _wire);
        var world = _session.World;
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(Me, 0, new ControlData(0, 0, 0, 1f), 0u, default,
            Allegiance.Core.Sim.Orientation.Identity, default, new float[3], 1f, 1f, 1f, 1f, 1f, 0f, 0f) });
        foreach (var (id, name) in new[] { (Me, "Ada"), (Viper, "Viper_bot"), (Falcon, "Falcon_bot"), (Chief, "Admiral_bot") }) { Docked(world, id, Fighter); Pilot(world, id, name); }
        world.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageStarted });
        Fill(world);
        Own("MySideId", (short?)0);
        world.Apply(new SetTeamLeader { SideId = 0, ShipId = Me });
        Purse(world, Me, 50_000);
        Battle(new() { Commander = SkirmishCommander.You, EarlyBotStrikes = true });   // without a truce
        Set("_session", _session); Set("_proofEnabled", true); Set("_playerName", "Ada"); Set("_skirmish", _host);
        Set("_chatBuffer", new System.Text.StringBuilder());
        State("Flying");
    }

    public void Dispose()
    {
        _session.Dispose();
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", _profileBefore);
        Directory.Delete(_dir, true);
    }

    private sealed class Wire : ITransport
    {
        public readonly ConcurrentQueue<byte[]> Sent = new();
        public bool IsConnected => true;
        public ConnectionId LocalId => default;
        public ushort BoundPort => 0;
        public void Host(ushort port = 0) { }
        public void Join(string address, ushort port, string playerName) { }
        public void Shutdown() { }
        public void Send(ConnectionId to, ReadOnlySpan<byte> payload, bool guaranteed) => Sent.Enqueue(payload.ToArray());
        public void SendCoalescing(ConnectionId to, ReadOnlySpan<byte> payload, int key) => Send(to, payload, false);
        public void SendGuaranteedCoalescing(ConnectionId to, ReadOnlySpan<byte> payload, int key) => Send(to, payload, true);
    }

    private void Battle(SkirmishOptions options)
    {
        void Put(string name, object? value) => typeof(SkirmishHost).GetField(name, Hidden)!.SetValue(_host, value);
        Put("<Options>k__BackingField", options);
        Put("_commandGate", new object());
        var server = RuntimeHelpers.GetUninitializedObject(typeof(SkirmishHost).GetField("_server", Hidden)!.FieldType);
        GC.SuppressFinalize(server);
        Put("_server", server);
        Put("_playerOrders", Array.Empty<DroneOrder>());
        Put("_commandTeller", new TaskCompletionSource().Task);
        _host.CommanderSource = side => side == 0 ? Chief : null;
        _host.DeskSource = side => side == 0 ? new HashSet<short> { Chief } : [];
    }
    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private object? Call(string name, params object?[] args)
    {
        var method = typeof(Game1).GetMethods(Hidden).Single(m => m.Name == name && m.GetParameters().Length == args.Length);
        try { return method.Invoke(_game, args); }
        catch (TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
    }
    private void State(string state) => Set("_state", Enum.Parse(Info("_state").FieldType, state));
    private void Own(string name, object? value) => typeof(ClientWorld).GetProperty(name)!.SetValue(_session.World, value);
    private BombRunPopup? Popup => (BombRunPopup?)Info("_bombPopup").GetValue(_game);
    private bool Open => Popup is { IsOpen: true };

    private void Frame(params Keys[] keys) => Frame(0.016, default, keys);
    private void Frame(double seconds, MouseState mouse = default, params Keys[] keys)
    {
        _now += seconds; Set("_nowSeconds", _now);
        Call("UpdateBombRun", new KeyboardState(keys), mouse);
    }
    private void Pass(double seconds) { for (double t = 0; t < seconds; t += .25) Frame(.25); }
    private void Press(Keys[] keys) { Frame(keys); Frame(); }
    private bool Told(string part) => _session.World.Events.Chats.Any(l => l.Message.Contains(part));

    /// <summary>The order as the server would get it: the ship and the base; and the line for the side.</summary>
    private (short Leader, short Base)? Order()
    {
        (short, short)? order = null;
        while (_wire.Sent.TryDequeue(out var packet))
            foreach (byte[] p in FedPacket.Unpack(packet))
            {
                ushort id = BitConverter.ToUInt16(p, 2);
                if (id == ChatMessage.Fmid && ChatMessage.Decode(p) is var chat)
                {
                    if (chat.ChatTarget == (int)ChatTarget.Team) { _session.World.Apply(chat); continue; }   // the server's echo
                    if (chat.CommandID == OrderChange.CidAttack) order = (chat.OidRecipient, chat.OidTarget);
                }
                else if (id == OrderChange.Fmid && OrderChange.Decode(p) is { CommandId: OrderChange.CidAttack } own) order = (own.ShipID, own.ObjectID);
            }
        return order;
    }

    private void Proposed() { Frame(1); Assert.True(Open); }

    // ---- the countdown ----

    [SkippableFact]
    public void Who_does_nothing_gets_the_suggestion_after_ten_seconds()
    {
        Proposed();
        Assert.Equal((Viper, Enemy, false), (Popup!.Marked, Popup.Base, Popup.ByHand));
        Assert.Equal("BOMB RUN on Outpost Nine - 10 s", Popup.Title(_now));
        Pass(9.5); Assert.True(Open); Assert.Null(Order());
        Pass(.75); Assert.False(Open);
        Assert.Equal((Viper, Enemy), Order());
        Frame(); Pass(5); Assert.False(Open);       // one mission at a time
    }

    [SkippableFact]
    public void Another_pilot_can_be_chosen_and_assigned_at_once()
    {
        Proposed();
        Press(Next); Assert.Equal(Falcon, Popup!.Marked);
        Press(Next); Assert.Equal(Me, Popup.Marked);
        Press(Next); Press(Next); Assert.Equal(Falcon, Popup.Marked);
        Press(Assign);
        Assert.False(Open);
        Assert.Equal((Falcon, Enemy), Order());
    }

    [SkippableFact]
    public void Choosing_starts_the_time_again_and_the_choice_stays()
    {
        Proposed(); Pass(8);
        Press(Next); Pass(8); Assert.True(Open); Assert.Equal(Falcon, Popup!.Marked);
        Pass(2.5); Assert.Equal((Falcon, Enemy), Order());
    }

    [SkippableFact]
    public void Persons_stand_first_and_the_player_is_me()
    {
        Proposed();
        Assert.Equal([Me, Viper, Falcon], Popup!.Pilots.Select(p => p.Ship));
        Assert.StartsWith("me - docked", BombRunPopup.Row(Popup.Pilots[0]));
        Assert.Contains("you pay $", BombRunPopup.Row(Popup.Pilots[1]));
        Press(Next); Press(Next); Press(Assign);
        Assert.Equal((Me, Enemy), Order());
        Frame();
        Assert.True(Told("You lead the bomb run on Outpost Nine. Your team gathers outside."));
    }

    [SkippableFact]
    public void Not_now_means_two_minutes_without_a_question()
    {
        Proposed(); Press(NotNow); Assert.False(Open);
        Pass(BombMissionBook.NotNowSeconds - 2); Assert.False(Open); Assert.Null(Order());
        Pass(3); Assert.True(Open);
    }

    [SkippableTheory]
    [InlineData("no")] [InlineData("silent")] [InlineData("shot")]
    public void When_the_pilot_does_not_launch_the_next_one_is_asked_with_a_new_countdown(string how)
    {
        Proposed(); Press(Assign); Assert.Equal((Viper, Enemy), Order()); Frame();
        if (how == "no") _session.World.Apply(new ChatMessage { SidSender = Viper, ChatTarget = (int)ChatTarget.Individual, OidRecipient = Me, VoiceOver = 1185, Message = "Negative.", OtTarget = -1, OidTarget = -1, CommandID = -1 });
        if (how == "shot") { Accepted(_session.World, Viper, Enemy); Frame(); Flying(_session.World, Viper, Pod); }
        if (how == "silent") Pass(BombMissionBook.AcceptSeconds - 1);
        Pass(2);
        Assert.True(Open);
        Assert.Equal(Falcon, Popup!.Marked);
        Assert.DoesNotContain(Popup.Pilots, p => p.Ship == Viper);
        Assert.InRange(Popup.Left(_now)!.Value, 8, 10);
    }

    [SkippableFact]
    public void When_nobody_is_left_all_are_asked_again_after_the_pause()
    {
        Proposed();
        foreach (short pilot in new[] { Viper, Falcon, Me })
        {
            Assert.True(Open); Assert.Equal(pilot, Popup!.Marked);
            Press(Assign); Assert.Equal((pilot, Enemy), Order()); Frame();
            Accepted(_session.World, pilot, Enemy);
            if (pilot == Me) Own("MyAcceptedCommand", new QueuedCommandState(OrderChange.CidAttack, IgcObjectType.Station, Enemy));
            Frame();
            Accepted(_session.World, pilot, -1);
            if (pilot == Me) Own("MyAcceptedCommand", null);
            Pass(1);
        }
        Assert.False(Open);
        Pass(BombMissionBook.PauseSeconds - 3); Assert.False(Open);
        Pass(5); Assert.True(Open); Assert.Equal(Viper, Popup!.Marked);
    }

    [SkippableFact]
    public void After_a_run_that_launched_there_is_a_pause()
    {
        Proposed(); Press(Assign); Order(); Frame();
        Accepted(_session.World, Viper, Enemy); Frame();
        Flying(_session.World, Viper, Bomber); Frame();
        Flying(_session.World, Viper, Pod); Frame();
        Pass(BombMissionBook.PauseSeconds - 2); Assert.False(Open);
        Pass(3); Assert.True(Open);
    }

    [SkippableTheory]
    [InlineData("game over")] [InlineData("side change")] [InlineData("the AI commands")] [InlineData("disconnect")] [InlineData("left the battle")]
    public void An_open_question_ends_with_the_command_and_nothing_is_ordered(string how)
    {
        Proposed(); Pass(9.5); Assert.True(Open);
        switch (how)
        {
            case "game over": typeof(ClientWorld).GetField("_gameOver", Hidden)!.SetValue(_session.World, RuntimeHelpers.GetUninitializedObject(typeof(GameOver))); break;
            case "side change": Own("MySideId", (short?)1); break;
            case "the AI commands": _host.SetPlayerCommands(false); break;
            case "disconnect": typeof(ConnectionSession).GetField("_lost", Hidden)!.SetValue(_session, true); break;
            case "left the battle": State("SideSelect"); break;
        }
        Frame(1);
        Assert.False(Open);
        Assert.Null(Order());
    }

    // ---- when it asks ----

    [SkippableTheory]
    [InlineData("option off")] [InlineData("truce")] [InlineData("AI commands")] [InlineData("challenge")] [InlineData("no enemy known")] [InlineData("no bomber sold")]
    public void It_does_not_ask(string why)
    {
        switch (why)
        {
            case "option off": Call("ToggleBombProposals"); Assert.False(IntroPreferences.Load().BombRunProposals); break;
            case "truce": Battle(new() { Commander = SkirmishCommander.You }); break;
            case "AI commands": Battle(new() { Commander = SkirmishCommander.AI, EarlyBotStrikes = true }); break;
            case "challenge": Battle(new() { Commander = SkirmishCommander.You, EarlyBotStrikes = true, StartSeed = 3 }); break;
            case "no enemy known": foreach (short id in new[] { Enemy, FarEnemy }) _session.World.Apply(new StationDestroyed { StationId = id }); break;
            case "no bomber sold": Techs(_session.World, all: false); foreach (short id in new[] { Me }) Docked(_session.World, id, Fighter); break;
        }
        Pass(30);
        Assert.False(Open);
        Assert.Null(Order());
    }

    [SkippableFact]
    public void The_first_question_comes_when_the_truce_is_over()
    {
        Battle(new() { Commander = SkirmishCommander.You });
        Pass(8 * 60 - 2); Assert.False(Open);
        Press(Assign); Assert.True(Told("leave the enemy bases alone for another 1 min"));
        Pass(4); Assert.True(Open);
    }

    [SkippableFact]
    public void The_commander_opens_it_by_hand_and_then_it_waits()
    {
        Call("ToggleBombProposals");
        Press(Assign);
        Assert.True(Open); Assert.True(Popup!.ByHand);
        Assert.Equal("BOMB RUN on Outpost Nine", Popup.Title(_now));
        Pass(60); Assert.True(Open); Assert.Null(Order());
        Press(Assign); Assert.Equal((Viper, Enemy), Order());
    }

    [SkippableFact]
    public void While_the_AI_commands_the_key_only_says_so()
    {
        Battle(new() { Commander = SkirmishCommander.AI, EarlyBotStrikes = true });
        Press(Assign); Assert.False(Open);
        Assert.True(Told("The AI commands and orders the bomb runs."));
    }

    // ---- it takes nothing from the pilot ----

    [SkippableFact]
    public void Only_its_own_chords_are_taken_and_the_other_two_only_while_it_is_open()
    {
        KeyboardState Left(params Keys[] keys) { Frame(keys); return (KeyboardState)Call("WithoutBombRunKey", new KeyboardState(keys))!; }
        Call("ToggleBombProposals");
        Assert.Equal(new KeyboardState(Next), Left(Next)); Frame();
        Assert.Equal(new KeyboardState(NotNow), Left(NotNow)); Frame();
        Call("ToggleBombProposals");
        Pass(1); Assert.True(Open);
        foreach (var key in new[] { Keys.W, Keys.A, Keys.S, Keys.D, Keys.R, Keys.N, Keys.X, Keys.Space, Keys.Enter, Keys.Escape, Keys.Up, Keys.LeftAlt, Keys.D1 })
        { Assert.Equal(new KeyboardState(key), Left(key)); Frame(); }
        Assert.True(Open); Assert.Equal(Viper, Popup!.Marked);
        var flying = Left(Keys.W, Keys.LeftAlt, Keys.N);
        Assert.True(flying.IsKeyDown(Keys.W)); Assert.False(flying.IsKeyDown(Keys.N));
        Assert.Equal(Falcon, Popup.Marked);
    }

    [SkippableTheory]
    [InlineData("_dockedActive")] [InlineData("_minimapExpanded")] [InlineData("_chatActive")] [InlineData("_investActive")] [InlineData("_hudHidden")]
    public void It_works_with_everything_open(string open)
    {
        Set(open, true);
        Proposed();
        Press(Next); Press(Assign);
        Assert.Equal((Falcon, Enemy), Order());
    }

    [SkippableFact]
    public void The_mouse_counts_only_where_the_pointer_is_free_and_a_click_does_not_fall_through()
    {
        Proposed();
        Set("_bombBox", new Rectangle(10, 150, 300, 200));
        Set("_bombButtons", new List<(Rectangle, string?, short)> { (new(10, 170, 300, 20), null, Falcon), (new(10, 300, 100, 20), Game1.BombRunAssignKey, -1) });
        MouseState At(int x, int y, bool down) => new(x, y, 0, down ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        var field = typeof(Game).GetField("Platform", Hidden)!;                       // the window's part of a game that has no window
        var platform = RuntimeHelpers.GetUninitializedObject(typeof(Game).Assembly.GetType("Microsoft.Xna.Framework.SdlGamePlatform")!);
        GC.SuppressFinalize(platform); field.SetValue(_game, platform);
        void Pointer(bool free) => field.FieldType.GetField("_isMouseVisible", Hidden)!.SetValue(platform, free);
        MouseState Rest(MouseState m) => (MouseState)Call("WithoutBombRunClick", m)!;
        Pointer(false);
        Frame(.016, At(50, 180, true)); Assert.Equal(Viper, Popup!.Marked);
        Assert.Equal(ButtonState.Pressed, Rest(At(50, 180, true)).LeftButton);        // in flight the button is the ship's
        Frame(.016, At(50, 180, false));
        Pointer(true);
        Frame(.016, At(50, 180, true)); Assert.Equal(Falcon, Popup.Marked);
        Assert.Equal(ButtonState.Released, Rest(At(50, 180, true)).LeftButton);
        Frame(.016, At(50, 180, false));
        Frame(.016, At(50, 310, true)); Assert.False(Open);
        Assert.Equal((Falcon, Enemy), Order());
        Assert.Equal(ButtonState.Released, Rest(At(50, 310, true)).LeftButton);       // closed by this press: still not the hangar's
        Frame(.016, At(50, 310, false));
        Assert.Equal(ButtonState.Pressed, Rest(At(50, 310, true)).LeftButton);
    }

    // ---- the leader's own screen, in any game ----

    [SkippableFact]
    public void A_person_who_is_asked_reads_what_for_and_how_to_answer()
    {
        Set("_skirmish", null);                                                    // a guest in somebody's LAN game
        _session.World.Apply(new SetTeamLeader { SideId = 0, ShipId = Chief });
        Frame();
        _session.World.Apply(Line(Chief, Me, "Ada")); Frame();
        Assert.True(Told("You are asked to lead the bomb run on Outpost Nine. Accept: Home, refuse: End."));
        Assert.False(Told("You lead the bomb run"));
        _session.SendOrderChange(Me, OrderChange.CidAttack, OrderChange.CmdAccepted, IgcObjectType.Station, Enemy); Frame();
        Assert.True(Told("You lead the bomb run on Outpost Nine. Your team gathers outside."));
        Flying(_session.World, Me, Bomber); Frame();
        Flying(_session.World, Me, Pod); Frame();
        Assert.Null(_session.World.MyAcceptedCommand);                             // so that the next one is seen as new
    }

    // ---- the list ----

    [SkippableFact]
    public void A_long_list_shows_five_and_always_the_marked_one()
    {
        var popup = new BombRunPopup();
        popup.Open(1, "X", Enumerable.Range(1, 12).Select(i => new BombRunPilot((short)i, $"P{i}", "docked", i != 2)), 1, 0, byHand: false);
        for (int i = 0; i < 25; i++)
        {
            Assert.Contains(popup.Pilots.Skip(popup.FirstRow).Take(BombRunPopup.VisibleRows), p => p.Ship == popup.Marked);
            Assert.NotEqual(2, popup.Marked);
            popup.Next(i);
        }
        popup.Refresh([new(3, "P3", "flying", false)], null);
        Assert.False(popup.TimeIsUp(1000));                                        // with nobody to lead it waits
        Assert.Equal("No pilot can lead now", popup.AssignText("Alt+R"));
    }
}
