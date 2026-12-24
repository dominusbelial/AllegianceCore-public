using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Discovery;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;
using Outcome = Allegiance.ClientCore.MonoGame.QuickPlayRun.Outcome;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA007 — quick play against a real in-process server on loopback, and against a
/// scripted peer for the answers a healthy server never gives. No other host is contacted.</summary>
[Collection("LiveNetwork")]
public sealed class MA007QuickPlayLiveTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ma007-").FullName;
    private readonly string? _settings = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
    private readonly string? _passwords = Environment.GetEnvironmentVariable("ALLEGIANCE_GAME_PASSWORDS");

    public MA007QuickPlayLiveTests()
    {
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(_folder, "player.json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_GAME_PASSWORDS", Path.Combine(_folder, "passwords.json"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", _settings);
        Environment.SetEnvironmentVariable("ALLEGIANCE_GAME_PASSWORDS", _passwords);
        Directory.Delete(_folder, recursive: true);
    }

    private static Srv Server(bool started = true)
    {
        Require.Artwork();
        var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(new ServerConfig
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            Games = [new GameConfig { Name = "Quick", Map = "XXV_simple.igc", Teams = 2, CivIds = [25, 3],
                SideNames = ["Alpha", "Bravo"], AutoStart = false }],
        });
        if (started) server.Missions[0].Stage = MissionStage.Started;
        return server;
    }

    /// <summary>Every ship in the match; this one has no miners and no bots.</summary>
    private static Ship[] Seats(Srv server) => server.Missions.SelectMany(m => m.Sectors).SelectMany(x => x.Models.OfType<Ship>()).ToArray();

    private static ServerListing Listing(int port) => MA007QuickPlayTests.Listing("Loopback", port: port);

    private sealed class Host(params ServerListing[] rows) : IQuickPlayHost
    {
        private static readonly Lazy<ShopCatalog?> Catalog = new(() => ShopCatalog.TryLoad(ExternalPaths.Resolve(ExternalResourceKind.Artwork)));
        public long Skipped;
        public int Joins, Leaves;
        public Func<ShopModel?>? Shop;
        public Task<IReadOnlyList<ServerListing>>? List;
        public ConnectionSession? Left;
        public ConnectionSession Session { get; private set; } = new();
        public long NowMilliseconds => Environment.TickCount64 + Skipped;
        public string? InstalledVersion => "2.0.0";
        public bool SignedIn { get; init; }
        public int? DelayMilliseconds(ServerListing server) => null;
        public Task<IReadOnlyList<ServerListing>> FetchServersAsync(CancellationToken cancellation)
            => List ?? Task.FromResult<IReadOnlyList<ServerListing>>(rows);
        public Task<DelPositionReq?> Join(ServerListing server)
        {
            Joins++;
            return Session.JoinAsync((ushort)server.Port, "MA007", new LogonRequest
            { CharacterName = "MA007", FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, DwCookie = server.MissionCookie, Time = 1 }, server.Address);
        }
        public ShopModel? DockedShop()
        {
            if (Shop is not null) return Shop();
            var world = Session.World;
            if (world.MyMoney is null || !world.Ships.TryGetValue(world.MyShipId!.Value, out var ship) || ship.StationId < 0) return null;
            var station = Catalog.Value!.StationTypes![world.Stations[ship.StationId].StationTypeId];
            return new ShopModel(Catalog.Value.FilteredFor(station.TtbmLocal, world.DevelopmentTechsFor(world.MySideId!.Value)),
                ship.HullId, ship.Loadout ?? [], world.MyMoney);
        }
        public Task LeaveAsync()
        {
            Leaves++;
            var session = Left = Session;
            Session = new ConnectionSession();
            return Task.Run(async () => { await session.LeaveAsync(); session.Dispose(); });
        }
    }

    private static void Pump(QuickPlayRun run, Srv? server, Func<bool> until, string what)
    {
        long deadline = Environment.TickCount64 + 15000;
        while (!until())
        {
            Assert.True(Environment.TickCount64 < deadline, $"timeout: {what} (state {run.State}, step {run.StepNumber}: {run.StepText} {run.Reason})");
            server?.TickSim();
            run.Update();
            Thread.Sleep(1);
        }
    }

    private static void AssertNothingLeft(Host host, Srv server, QuickPlayRun run)
    {
        Assert.True(run.Settled);
        Assert.False(host.Session.Connected);
        if (host.Left is { } left) Assert.True(left.IsDisposed && !left.Connected);
        for (int i = 0; i < 200 && Seats(server).Length > 0; i++) { server.TickSim(); Thread.Sleep(1); }
        Assert.Empty(Seats(server));   // no half-joined seat
    }

    // ── the whole way ──────────────────────────────────────────────────────
    [SkippableFact, Trait("Requires", "Artwork")]
    public void A_run_buys_a_ship_and_flies()
    {
        using var server = Server();
        var host = new Host(Listing(server.BoundPort));
        var run = new QuickPlayRun(host);
        Pump(run, server, () => run.State != Outcome.Running, "flight");
        Assert.Equal((Outcome.Flight, QuickPlayFlow.Step.Flight), (run.State, run.Flow.Current));
        Assert.Equal((1, 1), (run.Flow.BuyAttempts, run.Flow.LaunchAttempts));
        Assert.Null(Assert.Single(Seats(server)).StationId);
        host.Session.Dispose();
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void A_run_waits_for_a_match_that_has_not_started()
    {
        using var server = Server(started: false);
        var host = new Host(Listing(server.BoundPort));
        var run = new QuickPlayRun(host);
        Pump(run, server, () => run.StepNumber == 5, "ready");
        Assert.Equal(Outcome.Running, run.State);
        Assert.Contains("start", run.StepText);
        for (int i = 0; i < 20; i++) { server.TickSim(); run.Update(); }
        Assert.NotNull(Assert.Single(Seats(server)).StationId);   // held in the hangar until the start
        server.Missions[0].Stage = MissionStage.Started;
        host.Session.World.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageStarted });
        Pump(run, server, () => run.State != Outcome.Running, "flight");
        Assert.Equal(Outcome.Flight, run.State);
        host.Session.Dispose();
    }

    // ── cancel at every step ───────────────────────────────────────────────
    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Cancel_at_every_step_leaves_no_connection_and_no_seat(int step)
    {
        using var server = Server(started: false);   // step 5 waits for the start
        var host = new Host(Listing(server.BoundPort));
        if (step == 1) host.List = new TaskCompletionSource<IReadOnlyList<ServerListing>>().Task;
        if (step == 4) host.Shop = () => null;
        var run = new QuickPlayRun(host);
        run.Update();
        Pump(run, server, () => run.StepNumber == step, $"step {step}");
        Assert.Equal(Outcome.Running, run.State);
        if (step >= 3) Assert.True(host.Session.Connected);
        run.Cancel();
        Assert.Equal(step == 1 ? Outcome.Cancelled : Outcome.Cancelling, run.State);
        Pump(run, server, () => run.State == Outcome.Cancelled, "cancelled");
        Assert.Equal(step == 1 ? 0 : 1, host.Leaves);
        AssertNothingLeft(host, server, run);
        run.Cancel(); run.Update();   // a second Escape changes nothing
        Assert.Equal(Outcome.Cancelled, run.State);
    }

    // ── disconnect in the middle ───────────────────────────────────────────
    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_server_that_disappears_ends_the_run_with_one_sentence(int step)
    {
        var server = Server(started: false);
        var host = new Host(Listing(server.BoundPort));
        if (step == 4) host.Shop = () => null;
        var run = new QuickPlayRun(host);
        Pump(run, server, () => run.StepNumber == step, $"step {step}");
        server.Dispose();
        Pump(run, null, () => run.State != Outcome.Running && run.Settled, "loss");
        Assert.Equal((Outcome.Failed, 1), (run.State, host.Leaves));   // never the hangar of a dead server
        Assert.Matches("connection|shut down", run.Reason!);
        Assert.False(host.Session.Connected);
    }

    // ── only the purchase or the launch fails ──────────────────────────────
    [SkippableFact, Trait("Requires", "Artwork")]
    public void No_affordable_ship_lands_in_the_hangar_after_one_retry()
    {
        using var server = Server();
        var host = new Host(Listing(server.BoundPort));
        host.Shop = () => host.Session.World.MyMoney is { } money ? new ShopModel(ShopCatalog.Empty, 0, [], money) : null;
        var run = new QuickPlayRun(host);
        Pump(run, server, () => run.State != Outcome.Running, "hangar");
        Assert.Equal((Outcome.Hangar, 2, 0), (run.State, run.Flow.BuyAttempts, host.Leaves));
        Assert.Equal(QuickPlaySteps.NoAffordableShip, run.Reason);
        Assert.True(host.Session.Connected);   // the seat is kept: the player goes on from the hangar
        host.Session.Dispose();
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void A_shop_that_never_opens_or_a_match_that_never_starts_lands_in_the_hangar()
    {
        using (var server = Server())
        {
            var host = new Host(Listing(server.BoundPort)) { Shop = () => null };
            var run = new QuickPlayRun(host);
            Pump(run, server, () => run.StepNumber == 4, "shop");
            host.Skipped += QuickPlaySteps.AnswerMilliseconds; run.Update();
            Assert.Equal((Outcome.Running, 2), (run.State, run.Flow.BuyAttempts));
            Assert.Contains("second try", run.StepText);
            host.Skipped += QuickPlaySteps.AnswerMilliseconds; run.Update();
            Assert.Equal((Outcome.Hangar, QuickPlayText.NoAnswer), (run.State, run.Reason));
            host.Session.Dispose();
        }
        using (var server = Server(started: false))
        {
            var host = new Host(Listing(server.BoundPort));
            var run = new QuickPlayRun(host);
            Pump(run, server, () => run.StepNumber == 5, "start");
            host.Skipped += QuickPlaySteps.StartMilliseconds; run.Update();
            Assert.Equal((Outcome.Running, 2), (run.State, run.Flow.LaunchAttempts));
            host.Skipped += QuickPlaySteps.StartMilliseconds; run.Update();
            Assert.Equal((Outcome.Hangar, QuickPlayText.StartTimeout), (run.State, run.Reason));
            Assert.True(host.Session.Connected);
            host.Session.Dispose();
        }
    }

    // ── failures before a seat ─────────────────────────────────────────────
    [Fact]
    public void List_and_choice_failures_never_open_a_connection()
    {
        var never = new Host { List = new TaskCompletionSource<IReadOnlyList<ServerListing>>().Task };
        var run = new QuickPlayRun(never);
        run.Update();
        never.Skipped += QuickPlaySteps.AnswerMilliseconds; run.Update();
        Assert.Equal((Outcome.Failed, "The lobby did not answer in time."), (run.State, run.Reason));

        var down = new Host { List = Task.FromException<IReadOnlyList<ServerListing>>(new HttpRequestException("x")) };
        run = new QuickPlayRun(down); run.Update();
        Assert.Equal((Outcome.Failed, "The lobby could not be reached."), (run.State, run.Reason));

        run = new QuickPlayRun(new Host()); run.Update();
        Assert.Equal((Outcome.Failed, "No servers are online right now."), (run.State, run.Reason));

        var account = Listing(6073) with { AcceptsGuests = false, Verified = true, IdentityServerId = "issuer" };
        var guest = new Host(account);
        run = new QuickPlayRun(guest); run.Update();
        Assert.Equal((Outcome.NeedsSignIn, QuickPlayText.SignIn), (run.State, run.Reason));
        Assert.Equal((0, 0, 0), (never.Joins, down.Joins, guest.Joins));
    }

    [Fact]
    public void An_unreachable_server_is_named()
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
        var host = new Host(Listing(port));
        var run = new QuickPlayRun(host);
        Pump(run, null, () => run.State != Outcome.Running && run.Settled, "refused connection");
        Assert.Equal(Outcome.Failed, run.State);
        Assert.StartsWith("Loopback ", run.Reason);
        Assert.False(host.Session.Connected);
    }

    [Theory]
    [InlineData("logon", "That callsign is already in use in this mission. Try another name.")]
    [InlineData("join", "That match is private and needs a password.")]
    [InlineData("side", "Both teams are full.")]
    [InlineData("silence", QuickPlayText.NoAnswer)]
    public void A_refusal_is_said_in_plain_words_and_disconnects(string at, string expected)
    {
        var site = new RefusingSite { At = at };
        var transport = site.Transport = new TcpTransport(site);
        transport.Host();
        try
        {
            var host = new Host(Listing(transport.BoundPort));
            var run = new QuickPlayRun(host);
            if (at == "silence")
            {
                Pump(run, null, () => run.StepNumber == 3 && site.SideRequests > 0, "side request");
                host.Skipped += QuickPlaySteps.AnswerMilliseconds;
            }
            Pump(run, null, () => run.State != Outcome.Running && run.Settled, at);
            Assert.Equal((Outcome.Failed, expected), (run.State, run.Reason));
            Assert.Equal(1, host.Leaves);
            if (at is "side" or "silence") Assert.Equal((1, (short)-1), (site.SideRequests, site.Side));   // the server picks
        }
        finally { transport.Shutdown(); }
    }

    private sealed class RefusingSite : ITransportSite
    {
        internal ITransport Transport = null!;
        internal string At = "";
        internal volatile int SideRequests;
        internal short Side;
        public void OnPeerJoined(ConnectionId id, string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data)
        {
            foreach (var message in FedPacket.Unpack(data))
            {
                ushort id = FedMessageHeader.Read(message).Fmid;
                if (id == LogonRequest.Fmid)
                {
                    var ack = new LogonAck { FValidated = At != "logon", ShipID = 7, CharNameOrFailureReason = "callsign already in use" }.Encode();
                    byte[][] answer = At switch
                    {
                        "logon" => [ack],
                        "join" => [ack, Refuse(DelPositionReqReason.BadPassword)],
                        _ => [ack, new SideRoster().Encode()],
                    };
                    Transport.Send(from, FedPacket.Pack(answer), true);
                }
                else if (id == PositionReq.Fmid)
                {
                    Side = PositionReq.Decode(message).SideId;
                    SideRequests++;
                    if (At == "side") Transport.Send(from, FedPacket.Pack([Refuse(DelPositionReqReason.TeamFull)]), true);
                }
            }
        }
        private static byte[] Refuse(DelPositionReqReason reason) => new DelPositionReq { ShipId = 7, SideId = -1, Reason = reason }.Encode();
    }

    // ── the real client, from its main menu ────────────────────────────────
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private static void Set(Game1 game, string name, object? value) => Field(name).SetValue(game, value);
    private static object? Get(Game1 game, string name) => Field(name).GetValue(game);
    private static string State(Game1 game) => Get(game, "_state")!.ToString()!;
    private static string View(Game1 game) => Get(game, "_introView")!.ToString()!;

    private sealed class Lobby : HttpMessageHandler
    {
        public ServerListing[] Rows = [];
        public bool Down;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Down ? throw new HttpRequestException("local fixture") : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(JsonSerializer.Serialize(Rows), Encoding.UTF8, "application/json") });
    }

    private static Game1 Client(HudStyle style, Lobby lobby)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        // The collections and small models a constructed client always has.
        foreach (var field in typeof(Game1).GetFields(Hidden).Where(f => f.DeclaringType == typeof(Game1) && f.IsInitOnly && f.GetValue(game) is null
            && f.FieldType is { IsAbstract: false, IsClass: true } type && type.GetConstructor(Type.EmptyTypes) is not null))
            field.SetValue(game, Activator.CreateInstance(field.FieldType));
        Set(game, "_session", new ConnectionSession());
        Set(game, "_moderation", new ModerationModel());
        Set(game, "_hudSettings", new HudSettings { Style = style });
        Set(game, "_identityScreen", new IdentityScreenModel());
        Set(game, "_lanJoinPassword", new StringBuilder());
        Set(game, "_pilotBuf", new StringBuilder("MA007"));
        Set(game, "_directBuf", new StringBuilder());
        Set(game, "_teamNameBuffer", new StringBuilder());
        Set(game, "_lobbyUrl", "");
        Set(game, "_playerName", "MA007");
        Set(game, "_sessionRecording", true);
        Set(game, "_introLobbyLock", new object());
        Set(game, "_introFoundLock", new object());
        Set(game, "_introProofDelayMs", -1L);
        Set(game, "_shopCustomLoadouts", new ShopCustomLoadouts());
        Set(game, "_http", new HttpClient(lobby) { BaseAddress = new Uri("http://127.0.0.1:5000/") });
        Set(game, "_state", Enum.Parse(Field("_state").FieldType, "Intro"));
        if (Require.ArtworkAvailable) Set(game, "_shopCatalog", ShopCatalog.TryLoad(ExternalPaths.Resolve(ExternalResourceKind.Artwork)));
        return game;
    }

    private static void Keys(Game1 game, params Keys[] keys)
    {
        // The same screen dispatch as the client's own update.
        string screen = State(game) == "ReadyCheck" ? "UpdateReadyCheck" : "UpdateIntro";
        try { typeof(Game1).GetMethod(screen, Hidden)!.Invoke(game, [new KeyboardState(keys)]); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error.InnerException); }
    }

    private static void Press(Game1 game, Keys key) { Keys(game, key); Keys(game); }

    private static void Pump(Game1 game, Srv? server, Func<bool> until, string what)
    {
        long deadline = Environment.TickCount64 + 15000;
        while (!until())
        {
            Assert.True(Environment.TickCount64 < deadline, $"timeout: {what} ({State(game)}/{View(game)})");
            server?.TickSim();
            Keys(game);
            Thread.Sleep(1);
        }
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(HudStyle.Classic)]
    [InlineData(HudStyle.Modern)]
    public void From_the_main_menu_two_keys_reach_flight(HudStyle style)
    {
        using var server = Server();
        var game = Client(style, new Lobby { Rows = [Listing(server.BoundPort)] });
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);
        Assert.Equal(("Intro", "Main"), (State(game), View(game)));
        Press(game, Microsoft.Xna.Framework.Input.Keys.Enter);
        Assert.Equal("QuickPlay", View(game));
        Pump(game, server, () => State(game) != "Intro", "flight");
        Assert.Equal("Flying", State(game));
        Assert.Null(Assert.Single(Seats(server)).StationId);
        Assert.Null(Get(game, "_quickPlayNotice"));
        Assert.Null(Get(game, "_connectOperation"));
        Assert.Null(Get(game, "_connectCancellation"));   // a later join cannot cancel this session
        var session = (ConnectionSession)Get(game, "_session")!;
        Assert.True(session.Connected);
        session.Dispose();
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(HudStyle.Classic)]
    [InlineData(HudStyle.Modern)]
    public void A_failed_purchase_opens_the_ready_or_hangar_screen_with_the_reason(HudStyle style)
    {
        using var server = Server();
        var game = Client(style, new Lobby { Rows = [Listing(server.BoundPort)] });
        Set(game, "_shopCatalog", ShopCatalog.Empty);   // nothing this client can offer
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Enter);
        // The purchase can fail before the "match started" message arrives. The ready screen shows
        // until then and must go on to the hangar by itself. "Flying" is the state that shows the hangar.
        Pump(game, server, () => State(game) != "Intro", "ready screen or hangar");
        Pump(game, server, () => State(game) == "Flying", "hangar");
        Assert.NotNull(Assert.Single(Seats(server)).StationId);
        Assert.Contains(QuickPlaySteps.NoAffordableShip, (string)Get(game, "_quickPlayNotice")!);
        ((ConnectionSession)Get(game, "_session")!).Dispose();
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Escape_returns_to_the_menu_and_the_seat_is_free_again()
    {
        using var server = Server(started: false);
        var game = Client(HudStyle.Classic, new Lobby { Rows = [Listing(server.BoundPort)] });
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Enter);
        Pump(game, server, () => Seats(server).Length == 1, "seat");
        Press(game, Microsoft.Xna.Framework.Input.Keys.Escape);
        Pump(game, server, () => View(game) == "Main", "menu");
        Assert.Equal("Intro", State(game));
        Assert.False(((ConnectionSession)Get(game, "_session")!).Connected);
        for (int i = 0; i < 200 && Seats(server).Length > 0; i++) { server.TickSim(); Thread.Sleep(1); }
        Assert.Empty(Seats(server));
        // The same callsign can go straight back in.
        Press(game, Microsoft.Xna.Framework.Input.Keys.Enter);
        Pump(game, server, () => Seats(server).Length == 1, "second seat");
        Press(game, Microsoft.Xna.Framework.Input.Keys.Escape);
        Pump(game, server, () => View(game) == "Main", "menu again");
    }

    [Fact]
    public void Every_way_on_from_a_failure_works()
    {
        var lobby = new Lobby { Down = true };
        Game1 Failed()
        {
            var game = Client(HudStyle.Modern, lobby);
            Press(game, Microsoft.Xna.Framework.Input.Keys.Right);
            Press(game, Microsoft.Xna.Framework.Input.Keys.Enter);
            Pump(game, null, () => ((QuickPlayRun)Get(game, "_quickPlay")!).State == Outcome.Failed, "failure");
            return game;
        }
        var again = Failed();
        var first = Get(again, "_quickPlay");
        Press(again, Microsoft.Xna.Framework.Input.Keys.Enter);
        Assert.Equal("QuickPlay", View(again));
        Assert.NotSame(first, Get(again, "_quickPlay"));

        var list = Failed();
        Press(list, Microsoft.Xna.Framework.Input.Keys.Down);
        Keys(list, Microsoft.Xna.Framework.Input.Keys.Enter);
        Assert.Equal("Lobby", State(list));
        Assert.Equal(true, Get(list, "_enterWasDown"));   // the held ENTER joins nothing there

        var menu = Failed();
        Press(menu, Microsoft.Xna.Framework.Input.Keys.Escape);
        Assert.Equal(("Intro", "Main"), (State(menu), View(menu)));

        var bots = Failed();
        // An already cancelled start stands in for the match itself; the routing is under test.
        Set(bots, "_skirmishStop", Task.FromCanceled(new CancellationToken(true)));
        Press(bots, Microsoft.Xna.Framework.Input.Keys.Up);   // wraps to the last row
        Keys(bots, Microsoft.Xna.Framework.Input.Keys.Enter);
        Assert.Equal("SkirmishSetup", View(bots));
        Assert.NotNull(Get(bots, "_skirmishStart"));
        Assert.Equal(true, Get(bots, "_skirmishNotRemembered"));
    }

    [Fact]
    public void Needing_an_account_returns_to_the_sign_in_line_with_the_reason()
    {
        var account = Listing(6073) with { AcceptsGuests = false, Verified = true, IdentityServerId = "issuer" };
        var game = Client(HudStyle.Classic, new Lobby { Rows = [account] });
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Enter);
        Pump(game, null, () => View(game) == "Main", "menu");
        Assert.Equal(QuickPlayText.SignIn, ((IdentityScreenModel)Get(game, "_identityScreen")!).ApprovalLine);
    }

    [Fact]
    public void The_mouse_starts_quick_play_and_cancels_it_and_the_native_keys_are_untouched()
    {
        var game = Client(HudStyle.Classic, new Lobby { Down = true });
        Set(game, "_quickPlayWindow", (1280f, 720f));
        MouseState At(IntroRect r, bool down) => new((int)r.CenterX, (int)r.CenterY, 0, down ? ButtonState.Pressed : ButtonState.Released,
            ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        void Mouse(IntroRect r, bool down) { Set(game, "_quickPlayMouse", At(r, down)); Keys(game); }

        var entries = (IntroEntry[])typeof(Game1).GetProperty("IntroEntries", Hidden)!.GetValue(game)!;
        var column = IntroLayout.Compute(1280, 720, entries.Length).Rows;
        Mouse(column[2], true); Mouse(column[2], false);   // the native column takes no clicks, as before
        Assert.Equal(("Intro", "Main"), (State(game), View(game)));
        Press(game, Microsoft.Xna.Framework.Input.Keys.Down);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Down);   // past Quick Skirmish, where Right steps the size (SS2)
        Assert.Equal(2, Get(game, "_introIndex"));
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Down);   // back to the column, same row
        Assert.Equal((2, false), ((int)Get(game, "_introIndex")!, (bool)Get(game, "_quickPlayFocused")!));

        var entry = QuickPlayScreenModel.Entry(1280, 720, entries)!.Value;
        Mouse(entry, false); Mouse(entry, true);
        Assert.Equal("QuickPlay", View(game));
        Mouse(entry, false);
        Pump(game, null, () => ((QuickPlayRun)Get(game, "_quickPlay")!).State == Outcome.Failed, "failure");
        var rows = QuickPlayScreenModel.Rows(1280, 720, 3, 0);
        Mouse(rows[1], false); Mouse(rows[1], true);
        Assert.Equal("Lobby", State(game));
    }
}
