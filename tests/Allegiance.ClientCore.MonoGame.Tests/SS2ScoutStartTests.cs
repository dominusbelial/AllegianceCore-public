using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;
using Outcome = Allegiance.ClientCore.MonoGame.ScoutStartRun.Outcome;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>SS2 — the scout start against a real server in this process, and the main menu's Quick Skirmish row.</summary>
[Collection("LiveNetwork")]
public sealed class SS2ScoutStartTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ss2-").FullName;
    private readonly string? _settings = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
    private static readonly Lazy<ShopCatalog?> Catalog = new(() => ShopCatalog.TryLoad(ExternalPaths.Resolve(ExternalResourceKind.Artwork)));

    public SS2ScoutStartTests() => Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(_folder, "player.json"));
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", _settings);
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A seated, docked pilot on a server whose match has not started.</summary>
    private sealed class Seat : IDisposable
    {
        public readonly Srv Server = new() { SpawnInitialMinersAtBoot = false };
        public readonly ConnectionSession Session = new();
        public readonly ScoutStartRun Run;
        public long Skipped;
        public bool ShopOpen = true;

        public Seat(int race, short side, Func<DataHullTypeIGC, bool>? isScout = null, Func<ShopModel, ShopModel>? change = null, string tech = "research", string[]? keep = null)
        {
            Require.Artwork();
            Server.Boot(new ServerConfig
            {
                ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
                Showcase = new() { TechMode = tech },
                LiveSettings = new() { TestUnlock = new() { Enabled = keep is not null, Money = 500000, KeepShips = keep ?? [] } },
                Games = [new GameConfig { Name = "Scout", Map = "XXV_simple.igc", Teams = 2, CivIds = side == 0 ? [race, 3] : [3, race],
                    SideNames = ["Alpha", "Bravo"], AutoStart = false }],
            });
            Run = new(() => Environment.TickCount64 + Skipped, () => Session,
                () => ShopOpen && Shop() is { } shop ? change?.Invoke(shop) ?? shop : null, isScout ?? SkirmishScout.Is);
            var join = Session.JoinAsync((ushort)Server.BoundPort, "SS2", new LogonRequest
            { CharacterName = "SS2", FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, Time = 1 }, "127.0.0.1");
            Until(() => join.IsCompleted, "join");
            Assert.Null(join.GetAwaiter().GetResult());
            Until(() => Session.World.SideRoster is not null, "sides");
            Session.SendPositionReq(side);
            Until(() => Session.World.MySideId == side && Session.World.MyShipId is { } me && Session.World.Ships.ContainsKey(me), "seat");
        }

        public ShopModel? Shop()
        {
            var world = Session.World;
            if (world.MyMoney is null || !world.Ships.TryGetValue(world.MyShipId!.Value, out var ship) || ship.StationId < 0) return null;
            var station = Catalog.Value!.StationTypes![world.Stations[ship.StationId].StationTypeId];
            return new ShopModel(Catalog.Value.FilteredFor(station.TtbmLocal, world.DevelopmentTechsFor(world.MySideId!.Value)),
                ship.HullId, ship.Loadout ?? [], world.MyMoney);
        }

        public void Start()
        {
            Server.Missions[0].Stage = MissionStage.Started;
            // The server's own announcement, so it comes after the stage the join burst carries.
            typeof(Srv).GetMethod("BroadcastMissionStageToMission", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Server, [Server.Missions[0], MissionStage.Started]);
        }
        public Ship Ship => Server.Missions[0].Sectors.SelectMany(x => x.Models.OfType<Ship>()).Single();

        public void Until(Func<bool> done, string what)
        {
            long deadline = Environment.TickCount64 + 15000;
            while (true)
            {
                lock (Session.Gate) if (done()) return;
                Assert.True(Environment.TickCount64 < deadline, $"timeout: {what} ({Run?.State} {Run?.Reason})");
                Server.TickSim();
                Run?.Update();
                Thread.Sleep(1);
            }
        }

        public void Dispose() { Session.Dispose(); Server.Dispose(); }
    }

    public static TheoryData<int, short> EveryRace()
    {
        var rows = new TheoryData<int, short>();
        for (int i = 0; i < SkirmishOptions.Civilizations.Length; i++) rows.Add(SkirmishOptions.Civilizations[i].Id, (short)(i % 2));
        return rows;
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [MemberData(nameof(EveryRace))]
    public void Who_comes_to_watch_starts_in_the_fighter_when_the_station_has_one(int race, short side)
    {
        using var seat = new Seat(race, side, tech: "unlocked");
        ShopModel? shop = null;
        seat.Until(() => (shop = seat.Shop()) is not null && QuickPlaySteps.ShopReady(seat.Session, shop), "shop");
        lock (seat.Session.Gate) Assert.True(QuickPlaySteps.SendDefaultPurchase(seat.Session, shop!, fighterFirst: true));
        seat.Until(() => QuickPlaySteps.PurchaseAnswer(seat.Session) is not null, "purchase");
        Assert.True(QuickPlaySteps.PurchaseAnswer(seat.Session));
        var ship = seat.Ship.HullType!;
        if (shop!.BuyableHulls.Any(QuickPlaySteps.IsFighter)) Assert.True(QuickPlaySteps.IsFighter(ship), ship.Name);
        else Assert.Equal(shop.BuyableHulls[0].HullId, ship.HullId);   // four races have none in their first base
        if (race == 3) Assert.Equal("wc_gtfig", ship.ModelName, ignoreCase: true);
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(true, "wc_gtfig"), InlineData(false, "wc_gtadv")]
    public void With_everything_unlocked_a_base_can_go_on_selling_the_first_fighter_and_has_bombers_too(bool keep, string shape)
    {
        using var seat = new Seat(3, 0, tech: "unlocked", keep: keep ? ["wc_gtfig"] : []);
        ShopModel? shop = null;
        seat.Until(() => (shop = seat.Shop()) is not null && QuickPlaySteps.ShopReady(seat.Session, shop), "shop");
        Assert.Contains(shop!.BuyableHulls, h => h.Name.Contains("Bomber") && h.ModelName.StartsWith("wc_gt", StringComparison.OrdinalIgnoreCase));
        lock (seat.Session.Gate) Assert.True(QuickPlaySteps.SendDefaultPurchase(seat.Session, shop, fighterFirst: true));
        seat.Until(() => QuickPlaySteps.PurchaseAnswer(seat.Session) is not null, "purchase");
        Assert.Equal(shape, seat.Ship.HullType!.ModelName, ignoreCase: true);
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [MemberData(nameof(EveryRace))]
    public void Every_race_flies_its_own_armed_scout_when_the_match_starts(int race, short side)
    {
        using var seat = new Seat(race, side);
        for (int i = 0; i < 50; i++) { seat.Server.TickSim(); seat.Run.Update(); }
        Assert.Equal(Outcome.Running, seat.Run.State);      // nothing is bought or launched before the server says the match runs
        Assert.NotNull(seat.Ship.StationId);

        seat.Start();
        seat.Until(() => seat.Run.State != Outcome.Running, "launch");
        Assert.True(seat.Run.State == Outcome.Flying, $"race {race}: {seat.Run.Reason}");
        Assert.Null(seat.Ship.StationId);
        Assert.Equal(side, seat.Ship.SideId);
        Assert.True(SkirmishScout.Is(seat.Ship.HullType), seat.Ship.HullType.Name);
        lock (seat.Session.Gate)
        {
            var parts = seat.Session.World.Ships[seat.Session.World.MyShipId!.Value].Loadout!;
            var core = seat.Server.Missions[0].Core;
            Assert.Contains(parts, p => core.PartTypes.TryGetValue(p.PartId, out var type) && type.EquipmentType == EquipmentType.Weapon);
        }
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Every_way_that_does_not_fly_ends_in_the_hangar_with_its_reason()
    {
        using (var none = new Seat(25, 1, isScout: _ => false))
        {
            none.Start();
            none.Until(() => none.Run.State != Outcome.Running, "answer");
            Assert.Equal((Outcome.Hangar, ScoutStartRun.NotOffered), (none.Run.State, none.Run.Reason));
            Assert.NotNull(none.Ship.StationId);
        }
        // A side with nothing left to spend.
        using (var poor = new Seat(25, 0, change: shop => { shop.RefreshMoney(-1); return shop; }))
        {
            poor.Start();
            poor.Until(() => poor.Run.State != Outcome.Running, "answer");
            Assert.Equal((Outcome.Hangar, ScoutStartRun.NoMoney), (poor.Run.State, poor.Run.Reason));
        }
        using var silent = new Seat(25, 0) { ShopOpen = false };
        silent.Start();
        silent.Until(() => silent.Session.World.Mission?.Stage == MissionStageMessage.StageStarted, "start");
        silent.Run.Update();
        Assert.Equal(Outcome.Running, silent.Run.State);
        silent.Skipped = QuickPlaySteps.AnswerMilliseconds + 1;
        silent.Run.Update();
        Assert.Equal((Outcome.Hangar, ScoutStartRun.NoAnswer), (silent.Run.State, silent.Run.Reason));
        Assert.All(new[] { ScoutStartRun.NotOffered, ScoutStartRun.NoMoney, ScoutStartRun.Refused, ScoutStartRun.NoAnswer },
            line => Assert.True(line.Length < 120 && line.Contains("hangar")));
    }

    // ── the main menu's row ────────────────────────────────────────────────
    private static IntroEntry[] Menu(bool panel = false) => IntroScreenModel.Entries(!panel, !panel, recordings: !panel, challenges: !panel,
        quickSkirmish: "Quick Skirmish: Small 5v5");

    [Fact]
    public void The_row_stands_below_Single_Player_and_moves_no_other_row_out_of_order()
    {
        foreach (bool panel in new[] { false, true })
        {
            var with = Menu(panel);
            Assert.Equal((IntroCommand.SinglePlayer, IntroCommand.QuickSkirmish), (with[0].Command, with[1].Command));
            Assert.Equal(IntroScreenModel.Entries(!panel, !panel, !panel, !panel), with.Where(e => e.Command != IntroCommand.QuickSkirmish));
            foreach (var entry in with) Assert.Equal(entry, with[IntroScreenModel.IndexOf(with, entry.Command)]);
        }
        Assert.DoesNotContain(IntroScreenModel.Entries(true, true), e => e.Command == IntroCommand.QuickSkirmish);   // the browser
    }

    [Theory]
    [InlineData(960, 540)]
    [InlineData(800, 480)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public void The_menu_fits_and_the_arrows_cover_nothing(float w, float h)
    {
        var entries = Menu();
        var layout = IntroScreenModel.MainLayout(w, h, entries);
        Assert.True(layout.LastRowBottom <= layout.PilotY - 6f, $"{layout.LastRowBottom} > {layout.PilotY}");
        var arrows = IntroScreenModel.QuickSkirmishArrows(w, h, entries)!.Value;
        Assert.Equal((-1, 1, 0), (arrows.Hit(arrows.Left.CenterX, arrows.Left.CenterY), arrows.Hit(arrows.Right.CenterX, arrows.Right.CenterY),
            arrows.Hit(layout.Rows[1].CenterX, layout.Rows[1].CenterY)));
        // The longest size fits between the arrows: 11 pixels a letter in the menu's font.
        Assert.True(layout.Rows[1].Width >= "Quick Skirmish: Grand 200v200".Length * 11f * layout.RowTextScale);
        Assert.Equal(IntroLayout.Compute(w, h, entries.Length).Rows.Where((_, i) => i != 1), layout.Rows.Where((_, i) => i != 1));
        var others = layout.Rows.ToList();
        if (QuickPlayScreenModel.Entry(w, h, entries) is { } quickPlay) others.Add(quickPlay);
        else Assert.True(w < 960);
        foreach (var arrow in new[] { arrows.Left, arrows.Right })
        {
            Assert.True(arrow.Width >= 40 && arrow.Height >= 40 && arrow.X >= 0 && arrow.Right <= w);
            Assert.DoesNotContain(others, r => arrow.X < r.Right && r.X < arrow.Right && arrow.Y < r.Bottom && r.Y < arrow.Bottom);
        }
    }

    [Fact]
    public void It_takes_the_remembered_match_in_its_own_size_and_always_flies()
    {
        var remembered = new SkirmishPrefs(Size: SkirmishSize.Epic, Difficulty: SkirmishDifficulty.Hard, PlayerCiv: 18, Start: SkirmishStart.Watch);
        var options = Game1.QuickSkirmishOptions(remembered, [SkirmishCore.Stock], SkirmishProfile.Desktop, SkirmishSize.Medium);
        Assert.Equal((SkirmishSize.Medium, SkirmishDifficulty.Hard, 18, SkirmishStart.Scout), (options.Size, options.Difficulty, options.PlayerCiv, options.Start));
        var fresh = Game1.QuickSkirmishOptions(null, [SkirmishCore.Stock], SkirmishProfile.Panel, SkirmishSize.Duo);
        Assert.Equal((SkirmishSize.Duo, SkirmishDifficulty.Normal, SkirmishStart.Scout, true), (fresh.Size, fresh.Difficulty, fresh.Start, fresh.OfflinePanel));
        Assert.Equal((SkirmishStart.Hangar, (short)0, (int?)null), (Game1.HandoffSkirmish.Start, Game1.HandoffSkirmish.PlayerSide, Game1.HandoffSkirmish.SideSeed));
    }

    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private static object? Get(Game1 game, string name) => Field(name).GetValue(game);
    private static void Set(Game1 game, string name, object? value) => Field(name).SetValue(game, value);

    private static Game1 Client()
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        foreach (var field in typeof(Game1).GetFields(Hidden).Where(f => f.DeclaringType == typeof(Game1) && f.IsInitOnly && f.GetValue(game) is null
            && f.FieldType is { IsAbstract: false, IsClass: true } type && type.GetConstructor(Type.EmptyTypes) is not null))
            field.SetValue(game, Activator.CreateInstance(field.FieldType));
        Set(game, "_skirmishScreen", new SkirmishScreenModel());
        Set(game, "_session", new ConnectionSession());
        Set(game, "_identityScreen", new IdentityScreenModel());
        Set(game, "_pilotBuf", new StringBuilder("SS2"));
        Set(game, "_directBuf", new StringBuilder());
        Set(game, "_lanJoinPassword", new StringBuilder());
        Set(game, "_lobbyUrl", "");
        Set(game, "_introLobbyLock", new object());
        Set(game, "_introFoundLock", new object());
        Set(game, "_introProofDelayMs", -1L);
        // An already cancelled start stands in for the match itself; the menu is under test.
        Set(game, "_skirmishStop", Task.FromCanceled(new CancellationToken(true)));
        Set(game, "_state", Enum.Parse(Field("_state").FieldType, "Intro"));
        return game;
    }

    private static void Keys(Game1 game, params Keys[] keys) => typeof(Game1).GetMethod("UpdateIntro", Hidden)!.Invoke(game, [new KeyboardState(keys)]);
    private static void Press(Game1 game, Keys key) { Keys(game, key); Keys(game); }
    private static string Row(Game1 game) => ((IntroEntry[])typeof(Game1).GetProperty("IntroEntries", Hidden)!.GetValue(game)!)[1].Label;

    [Fact]
    public void Keys_step_the_size_remember_it_and_one_enter_starts()
    {
        new IntroPreferences { Skirmish = new SkirmishPrefs(Size: SkirmishSize.Large, Start: SkirmishStart.Watch) }.Save();
        var game = Client();
        Assert.Equal("Quick Skirmish: Small 5v5", Row(game));              // the skirmish default, not the other screen's Large
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);              // on Single Player: still the way to Quick play
        Assert.Equal((true, "Quick Skirmish: Small 5v5"), ((bool)Get(game, "_quickPlayFocused")!, Row(game)));
        Press(game, Microsoft.Xna.Framework.Input.Keys.Left);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Down);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);
        Assert.Equal("Quick Skirmish: Medium 15v15", Row(game));
        Press(game, Microsoft.Xna.Framework.Input.Keys.Left);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Left);
        Assert.Equal("Quick Skirmish: Grand 200v200", Row(game));          // wraps like the skirmish screen
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);
        Press(game, Microsoft.Xna.Framework.Input.Keys.Right);

        var saved = IntroPreferences.Load();
        Assert.Equal((SkirmishSize.Medium, SkirmishSize.Large, SkirmishStart.Watch), (saved.QuickSkirmishSize, saved.Skirmish!.Size, saved.Skirmish.Start));
        Assert.Equal("Quick Skirmish: Medium 15v15", Row(Client()));       // the next run of the game

        Keys(game, Microsoft.Xna.Framework.Input.Keys.Enter);
        Assert.Equal("QuickSkirmish", Get(game, "_introView")!.ToString());
        Assert.NotNull(Get(game, "_skirmishStart"));
        Assert.Equal((true, true), ((bool)Get(game, "_quickSkirmish")!, (bool)Get(game, "_skirmishNotRemembered")!));
    }

    [Fact]
    public void A_click_on_an_arrow_steps_and_a_click_on_the_row_starts()
    {
        var game = Client();
        _ = Row(game);
        Set(game, "_quickPlayWindow", (960f, 540f));
        void Mouse(IntroRect r, bool down)
        {
            Set(game, "_quickPlayMouse", new MouseState((int)r.CenterX, (int)r.CenterY, 0, down ? ButtonState.Pressed : ButtonState.Released,
                ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
            Keys(game);
        }
        var entries = (IntroEntry[])typeof(Game1).GetProperty("IntroEntries", Hidden)!.GetValue(game)!;
        var arrows = IntroScreenModel.QuickSkirmishArrows(960, 540, entries)!.Value;
        Mouse(arrows.Right, false);
        Mouse(arrows.Right, true); Mouse(arrows.Right, true); Mouse(arrows.Right, false);   // held is one step
        Assert.Equal(("Quick Skirmish: Medium 15v15", 1), (Row(game), (int)Get(game, "_introIndex")!));
        Mouse(arrows.Left, true); Mouse(arrows.Left, false);
        Assert.Equal("Quick Skirmish: Small 5v5", Row(game));
        Assert.Equal("Main", Get(game, "_introView")!.ToString());

        var row = IntroLayout.Compute(960, 540, entries.Length).Rows[1];
        Mouse(row, false); Mouse(row, true);
        Assert.Equal("QuickSkirmish", Get(game, "_introView")!.ToString());
        Assert.NotNull(Get(game, "_skirmishStart"));
    }
}
