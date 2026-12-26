using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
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
/// AC1 — the game's side of handing the command to the AI and taking it back: the key, the acts that take it, the player's messages about
/// leader and money, and the end of every battle. A <c>Game1</c> without a window; what the bots do with it is in <c>AC1CommandSeatTests</c>.
/// </summary>
[Collection("LiveNetwork")]
public sealed class AC1AiCommanderTests : IDisposable
{
    private const short Me = 5, Bot = 7, Chief = 9;
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string _dir = Directory.CreateTempSubdirectory("ac1-").FullName;
    private readonly string? _profileBefore = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
    private readonly Game1 _game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
    private readonly ConnectionSession _session = new();
    private readonly Wire _wire = new();
    private SkirmishHost _host;
    private double _now;

    public AC1AiCommanderTests()
    {
        GC.SuppressFinalize(_game);
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(_dir, "player.json"));
        typeof(ConnectionSession).GetField("_transport", Hidden)!.SetValue(_session, _wire);
        _session.World.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(Me, 0, new ControlData(0, 0, 0, 1f), 1, default,
            Allegiance.Core.Sim.Orientation.Identity, default, new float[3], 1f, 1f, 1f, 1f, 1f, 0f, 0f) });
        foreach (var (id, name) in new[] { (Me, "Ada"), (Bot, "mcp-1"), (Chief, "Raptor_bot") })
        {
            _session.World.Apply(new ShipStatusMessage { ShipId = id, HullId = 1, SectorId = 1, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
            _session.World.Apply(new PlayerInfo { ShipId = id, ISide = 0, CharacterName = name });
        }
        _session.World.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageStarted });
        Side(0);
        Leader(Bot);
        _host = Battle(SkirmishCommander.AI);
        Set("_session", _session); Set("_proofEnabled", true); Set("_playerName", "Ada");
        State("Flying");
        Set("_chatBuffer", new System.Text.StringBuilder());
        Frame();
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

    /// <summary>A battle whose bots are never told: the teller seems to be at work for ever.</summary>
    private SkirmishHost Battle(SkirmishCommander menu, Func<SkirmishOptions, SkirmishOptions>? also = null)
    {
        var host = (SkirmishHost)RuntimeHelpers.GetUninitializedObject(typeof(SkirmishHost));
        GC.SuppressFinalize(host);
        void Put(string name, object value) => typeof(SkirmishHost).GetField(name, Hidden)!.SetValue(host, value);
        var options = new SkirmishOptions { Commander = menu };
        Put("<Options>k__BackingField", also is null ? options : also(options));
        Put("_commandGate", new object());
        Put("_playerOrders", Array.Empty<Allegiance.Tools.McpSpawner.DroneOrder>());
        Put("_commandTeller", new TaskCompletionSource().Task);
        host.CommanderSource = side => side == 0 ? Chief : null;       // the game shows it as Raptor_bot, so only the server knows it
        _host = host;
        Set("_skirmish", host);
        return host;
    }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private object? Get(string name) => Info(name).GetValue(_game);
    private object? Call(string name, params object?[] args)
    {
        var method = typeof(Game1).GetMethods(Hidden).Single(m => m.Name == name && m.GetParameters().Length == args.Length);
        try { return method.Invoke(_game, args); }
        catch (TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
    }
    private void State(string state) => Set("_state", Enum.Parse(Info("_state").FieldType, state));
    private void Side(short side) => typeof(ClientWorld).GetProperty("MySideId")!.SetValue(_session.World, (short?)side);
    private void Leader(short ship) => _session.World.Apply(new SetTeamLeader { SideId = 0, ShipId = ship });
    private void Generation() => typeof(ClientWorld).GetProperty("MissionGeneration")!.SetValue(_session.World, _session.World.MissionGeneration + 1);
    private void Frame(params Keys[] keys)
    {
        _now += 0.016; Set("_nowSeconds", _now);
        Call("UpdateAiCommander", new KeyboardState(keys));
    }
    private void Press() { Frame(Keys.LeftAlt, Keys.E); Frame(); }
    private List<(ushort Id, short A, short B)> Sent()
    {
        var all = new List<(ushort, short, short)>();
        while (_wire.Sent.TryDequeue(out var p)) all.Add((BitConverter.ToUInt16(p, 2), p.Length > 5 ? BitConverter.ToInt16(p, 4) : (short)0, p.Length > 7 ? BitConverter.ToInt16(p, 6) : (short)0));
        return all;
    }
    private bool Told(string part) => _session.World.Events.Chats.Any(l => l.Message.Contains(part));

    [Theory]
    [InlineData(SkirmishCommander.AI)] [InlineData(SkirmishCommander.You)]
    public void The_key_moves_the_command_from_both_starts_and_back(SkirmishCommander menu)
    {
        Battle(menu);
        bool first = menu == SkirmishCommander.You;
        Assert.Equal(first, _host.PlayerCommands);
        Press(); Assert.Equal(!first, _host.PlayerCommands);
        Frame(Keys.LeftAlt, Keys.E); Frame(Keys.LeftAlt, Keys.E); Frame(Keys.LeftAlt, Keys.E);   // held: once
        Assert.Equal(first, _host.PlayerCommands);
        Assert.Equal(menu, _host.Options.Commander);
    }

    [Theory]
    [InlineData("_dockedActive")] [InlineData("_minimapExpanded")] [InlineData("_mainMenuVisible")] [InlineData("_investActive")]
    [InlineData("_chatActive")] [InlineData("_helpVisible")] [InlineData("_graphicsSettingsVisible")] [InlineData("_directorActive")]
    public void The_key_works_with_everything_open(string open)
    {
        Set(open, true);
        Press();
        Assert.True(_host.PlayerCommands);
        Press();
        Assert.False(_host.PlayerCommands);
    }

    [Fact]
    public void The_key_works_dead_in_a_pod_and_between_ships()
    {
        foreach (string state in new[] { "Flying", "ReadyCheck", "SideSelect" }) { State(state); Press(); Press(); Assert.False(_host.PlayerCommands); }
        State("Flying");
        _session.World.Apply(new ShipStatusMessage { ShipId = Me, HullId = 1, SectorId = -1, StationId = 4, ParentId = -1, State = ShipStatusMessage.StateDead });
        Press();
        Assert.True(_host.PlayerCommands);
    }

    [Fact]
    public void A_letter_as_the_key_still_types()
    {
        Assert.Equal("Alt + E", KeyBindingStore.Instance.Map.BindingOf(Game1.AiCommanderKey).Label);
        Frame(Keys.E);
        Assert.False(_host.PlayerCommands);
        // Letting go of Alt first presses nothing else: E alone would thrust to the right.
        Frame(Keys.LeftAlt, Keys.E);
        Assert.False(((KeyboardState)Call("WithoutAiCommanderKey", new KeyboardState(Keys.E))!).IsKeyDown(Keys.E));
        Assert.False(((KeyboardState)Call("WithoutAiCommanderKey", new KeyboardState())!).IsKeyDown(Keys.E));
        Assert.True(((KeyboardState)Call("WithoutAiCommanderKey", new KeyboardState(Keys.E))!).IsKeyDown(Keys.E));
    }

    [Fact]
    public void Commanding_takes_the_command_and_flying_does_not()
    {
        Frame(Keys.W, Keys.Space, Keys.G);
        Call("PlayerOrders", Me, OrderChange.CidGoto, (short)-1, (short)-1);            // an order to oneself is flying
        Assert.False(_host.PlayerCommands);

        Call("PlayerOrders", Bot, OrderChange.CidAttack, (short)Allegiance.Core.IgcObjectType.Ship, (short)20);
        Assert.True(_host.PlayerCommands);
        Press();
        Call("PlayerBuys");
        Assert.True(_host.PlayerCommands);
        Press();
        Assert.False((bool)Call("TakeCommandWithoutVote", "#mutiny please")!);
        Assert.True((bool)Call("TakeCommandWithoutVote", "#mutiny")!);
        Assert.True(_host.PlayerCommands);
        Assert.False((bool)Call("TakeCommandWithoutVote", "#mutiny")!);                  // nothing to take: native's vote is left alone
    }

    [Fact]
    public void Handing_back_tells_the_bots_the_last_order_of_each_ship()
    {
        Call("PlayerOrders", Bot, OrderChange.CidGoto, (short)-1, (short)-1);
        Call("PlayerOrders", Bot, OrderChange.CidBuild, (short)Allegiance.Core.IgcObjectType.Asteroid, (short)44);
        Press();
        var orders = (Allegiance.Tools.McpSpawner.DroneOrder[])typeof(SkirmishHost).GetField("_playerOrders", Hidden)!.GetValue(_host)!;
        Assert.Equal(new(Bot, OrderChange.CidBuild, (short)Allegiance.Core.IgcObjectType.Asteroid, 44), Assert.Single(orders));
    }

    [Fact]
    public void Leader_and_money_go_to_the_bot_commander_and_nothing_is_sent_before_the_first_change()
    {
        for (int i = 0; i < 200; i++) Frame();
        Assert.Empty(Sent());
        Press(); Leader(Me); Frame(); Sent();
        Press();
        var sent = Sent();
        Assert.Contains((SetTeamLeader.Fmid, (short)0, Chief), sent);
        Assert.Single(sent, s => s.Id == AutoDonate.Fmid);
        Frame(); Assert.Empty(Sent());                               // the answer is on its way
        _now += 1; Frame(); Assert.NotEmpty(Sent());                  // it did not come: again
        Leader(Chief);
        _now += 1; Frame(); Assert.Single(Sent(), s => s.Id == AutoDonate.Fmid);   // the own pay follows
    }

    [Fact]
    public void In_a_thousand_random_acts_the_game_has_one_answer_and_never_gives_the_leader_away_while_the_player_commands()
    {
        var random = new Random(1);
        bool expected = false;
        int moves = 0;
        for (int i = 0; i < 1000; i++)
        {
            switch (random.Next(4))
            {
                case 0: case 1: Press(); expected = !expected; moves++; break;
                case 2: Call("PlayerOrders", Bot, OrderChange.CidGoto, (short)-1, (short)-1); if (!expected) moves++; expected = true; break;
                default: Call("PlayerBuys"); if (!expected) moves++; expected = true; break;
            }
            if (random.Next(3) == 0) Leader(expected ? Me : Chief);
            _now += random.NextDouble() * 1.5;
            Sent();
            Frame();
            Assert.Equal(expected, _host.PlayerCommands);
            if (expected) Assert.DoesNotContain(Sent(), s => s.Id == SetTeamLeader.Fmid);
        }
        Assert.True(moves > 500, $"{moves} moves");
    }

    [Theory]
    [InlineData(SkirmishCommander.AI)] [InlineData(SkirmishCommander.You)]
    public void Every_end_of_a_battle_ends_the_change(SkirmishCommander menu)
    {
        Ends("game over", () => _session.World.Apply(new GameOver()), () => typeof(ClientWorld).GetField("_gameOver", Hidden)!.SetValue(_session.World, null));
        Ends("a new match", Generation);
        Ends("the other side", () => Side(1), () => Side(0));

        // Left, lost, closed: the battle's object goes, and the next one asks its own menu.
        Battle(menu); Frame(); Press();
        Set("_skirmish", null); Frame();
        Assert.False((bool)Get("_commandMoved")!);
        Assert.Null(Get("_commandBattle"));
        Assert.Equal(menu == SkirmishCommander.You, Battle(menu).PlayerCommands);

        void Ends(string how, Action end, Action? back = null)
        {
            Battle(menu); Frame();
            Press();
            Assert.NotEqual(_host.MenuSaysPlayer, _host.PlayerCommands);
            end(); Frame();
            Assert.True(_host.MenuSaysPlayer == _host.PlayerCommands, how);
            Assert.False((bool)Get("_commandMoved")!, how);
            back?.Invoke(); Frame();
            Assert.True(_host.MenuSaysPlayer == _host.PlayerCommands, how + ": it must not come back");
        }
    }

    [Fact]
    public void Online_and_in_a_counted_battle_the_key_says_so_and_does_nothing()
    {
        foreach (var other in new Func<SkirmishOptions, SkirmishOptions>[] { o => o with { HostLan = true }, o => o with { Seed = 3 } })
        {
            Battle(SkirmishCommander.AI, other);
            Press();
            Assert.False(_host.PlayerCommands);
            Assert.Contains("offline skirmish", (string?)Call("WhyNoAiCommander"));
        }
        Set("_skirmish", null);
        Sent();
        Press();
        Assert.True(Told("AI commander is only available in the offline skirmish"));
        Call("PlayerOrders", Bot, OrderChange.CidGoto, (short)-1, (short)-1);
        Call("PlayerBuys");
        Assert.False((bool)Call("TakeCommandWithoutVote", "#mutiny")!);                   // online it is native's vote
        Assert.Empty(Sent());
        int lines = _session.World.Events.Chats.Count;
        State("Intro"); Press();
        Assert.Equal(lines, _session.World.Events.Chats.Count);                         // in the menus the key is no key
    }

    [Fact]
    public void A_profile_written_while_it_was_changed_knows_nothing_of_it()
    {
        string off = Written();
        Press();
        Assert.True(_host.PlayerCommands);
        Assert.Equal(off, Written());

        string Written()
        {
            var p = IntroPreferences.Load(); p.Pilot = "AC1"; p.Skirmish = SkirmishPrefs.From(_host.Options); p.Save();
            return File.ReadAllText(IntroPreferences.FilePath);
        }
    }

    [Fact]
    public void The_key_is_free_and_the_options_row_explains_it()
    {
        var mine = InputActionCatalog.Definitions.Single(a => a.Name == Game1.AiCommanderKey);
        Assert.DoesNotContain(InputActionCatalog.Definitions, a => a != mine && (a.Default == mine.Default || a.NativeDefault == mine.Default));
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, 0.1f);
        var menu = new OptionsMenuModel { Row0 = 2 };
        menu.Activate(state);
        Assert.DoesNotContain(menu.Rows(state), r => r.Label.Contains("AI commander"));   // the browser
        var row = menu.Rows(state with { AiCommanderKey = "Alt + E" }).Single(r => r.Label.Contains("AI commander"));
        Assert.StartsWith("AI commander: Alt + E - the AI commands your side, or you again", row.Label);
        Assert.EndsWith(row.Detail!, row.Label);
        Assert.Equal("AI COMMANDS - Alt + E: you", Game1.AiCommanderLine(false, "Alt + E"));
        Assert.Equal("YOU COMMAND - Alt + E: AI", Game1.AiCommanderLine(true, "Alt + E"));
    }
}
