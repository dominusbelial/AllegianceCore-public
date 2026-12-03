using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.TestInfra;

// Compiled against each actual head. No graphics device/window is constructed.
public sealed class P1124HudInfoFixture : IDisposable
{
    public const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public Game1 Game { get; }
    public ConnectionSession Session { get; } = new();
    public ClientWorld World => Session.World;
    public ShipEntity Own => World.Ships[10];
    public static readonly DataHullTypeIGC Hull = default(DataHullTypeIGC) with
    {
        HullId = 1, Name = "Scout", Length = 24, Mass = 1, Speed = 100, MaxAmmo = 200,
        MaxFuel = 100, MaxEnergy = 100, MaxFixedWeapons = 1, MaxWeapons = 1,
        PmEquipment = new short[8], MaxTurnRates = [1, 1, 1], TurnTorques = [1, 1, 1],
        Hardpoints = [new(0, 0, "", "1", 1, true)], PreferredPartsTypes = []
    };
    public static readonly ShopCatalog Catalog = new([Hull],
    [new(0, 0, "", "", "Gatling", "", 0, [], [], 1, 0, 100, -1, 1, "",
        new DataPartTypeIGC.Weapon(.1f, .125f, 0, 0, 3, 7, 0, 0, 0)),
     new(0, 0, "", "", "Ammo Pack", "", 0, [], [], 1, 0, 101, -1, 1, "", new DataPartTypeIGC.Pack(0, 100))]);

    public P1124HudInfoFixture(string scenario = "flight")
    {
        Game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(Game);
        // Initialize just the shared builders' ownership buffers. This also makes
        // additions to a buffer visible to both compiled versions of the fixture.
        foreach (var field in typeof(Game1).GetFields(Hidden))
        {
            if (!field.Name.StartsWith("_info", StringComparison.Ordinal)) continue;
            if (field.FieldType.IsArray) field.SetValue(Game, Array.CreateInstance(field.FieldType.GetElementType()!, 0));
            else if (field.FieldType.IsGenericType && !field.FieldType.IsValueType)
                field.SetValue(Game, Activator.CreateInstance(field.FieldType));
        }
        Set("_ordinaryTips", new string[HudConsoleFormat.OrdinaryTipSlots]);
        Set("_criticalTips", new List<(string Text, double SetAt)>());
        Set("_paneSlides", new PaneSlideTracker());
        Set("_gameStateInputs", new HudGameStateInputs());
        Set("_weaponReloadTracker", new WeaponReloadTracker());
        Set("_launcherArming", new OwnLauncherArming());
        Set("_ownSim", new OwnShipSimulator());
        Set("_shopCatalog", Catalog);
        Set("_nowSeconds", 10d); Set("_groupFire", true); Set("_queuedCmdAnnouncedId", (short)-1);
        if (typeof(Game1).GetField("_flightSession", Hidden) is { } browserSession) browserSession.SetValue(Game, Session);
        else
        {
            Set("_session", Session);
            var state = typeof(Game1).GetField("_state", Hidden)!;
            state.SetValue(Game, Enum.Parse(state.FieldType, "Flying"));
        }
        SetSelection(-1);
        World.NowSeconds = static () => 10;
        World.Apply(new MissionDef { Stage = MissionStageMessage.StageStarted, TimeStart = 1000,
            GameLengthSeconds = scenario == "countdown" ? 900 : 0, ILives = 3 });
        World.Apply(new SideRoster { Sides = [new(0, 1, 1, "Alpha", .2f, .6f, 1), new(1, 3, 1, "Bravo", 1, .2f, .1f)] });
        World.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromModel(10,
            new Ship(10, Hull, SimVec.Zero, SimVec.Zero, Orientation.Identity), 1000) });
        World.Apply(new ExportShip { ShipId = 10, HullId = 1, SideId = 0, CharacterName = "Pilot" });
        World.Apply(new PlayerInfo { ShipId = 10, ISide = 0, CharacterName = "Pilot", NKills = 4, NDeaths = 1 });
        World.Apply(new ShipStatusMessage { ShipId = 10, HullId = 1, SectorId = 1, StationId = -1, State = ShipStatusMessage.StateFlying });
        World.Apply(new ExportCluster { Cluster = new(1, [0, 0, 1], 0xffffffff, 0, 0, 1, 0, 0, "Sol", "", "", 0, 0, 0, true, false) });
        World.Apply(new ExportCluster { Cluster = new(1, [0, 0, 1], 0xffffffff, 0, 0, 2, 1, 0, "Ceto", "", "", 0, 0, 0, true, false) });
        World.Apply(new ClusterInfo { Clusters = [new(1, true), new(2, false)], Warps = [new(1, 2)] });
        World.Apply(new ExportStation { Station = new([0, 0, 100], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 1, 0, 20, 1, 255, 255, "Home") });
        World.Apply(new Allegiance.Core.Wire.LoadoutChange { SidShip = 10, HullId = 1,
            Parts = [new(100, 200, 0, 255), new(101, 100, 255, 255)], Passengers = [] });
        World.Apply(new ExportShip { ShipId = 12, HullId = 1, SideId = 1, CharacterName = "Enemy" });
        World.Apply(new ShipStatusMessage { ShipId = 12, HullId = 1, SectorId = 2, StationId = -1,
            State = ShipStatusMessage.StateFlying, Unknown = false });
        World.Apply(new ExportStation { Station = new([0, 0, 100], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 1, 1, 21, 1, 255, 255, "Other base") });
        World.Apply(new HighlightCluster { ClusterId = 2, Highlight = true });
        World.Apply(ClusterWarningUpdate.From(2, 13));
        World.Apply(new SetMoney { ShipId = 10, Money = 1234 });
        // Freeze the client clock at a real epoch/sample pair, independent of wall time.
        typeof(ClientWorld).GetField("_missionTimeStartMs", Hidden)!.SetValue(World, (uint?)1000);
        typeof(ClientWorld).GetField("_countdownClockLocalMs", Hidden)!.SetValue(World, (long?)10000);
        typeof(ClientWorld).GetField("_countdownClockServerMs", Hidden)!.SetValue(World, 31000d);
        if (scenario is "order" or "all")
        {
            World.Apply(new OrderChange { ShipID = 10, Command = 1, CommandId = OrderChange.CidGoto, ObjectType = IgcObjectType.Station, ObjectID = 20 });
            World.Apply(new QueuedCommandUpdate { CommandId = OrderChange.CidDefend, TargetType = IgcObjectType.Station, TargetId = 20 });
        }
        if (scenario is "ballot" or "all") World.Apply(new Ballot { BallotId = 3, BallotText = "Change commander?", TimeExpiration = 100000 });
        if (scenario == "docked")
        {
            World.Apply(new ShipStatusMessage { ShipId = 10, HullId = 1, SectorId = 1, StationId = 20, State = ShipStatusMessage.StateDocked });
            typeof(ClientWorld).GetProperty("ViewedClusterId")!.SetValue(World, (short?)2);
        }
        if (scenario == "boarded")
        {
            World.Apply(new ExportShip { ShipId = 11, HullId = 1, SideId = 0, CharacterName = "Carrier" });
            World.Apply(new Allegiance.Core.Wire.LoadoutChange { SidShip = 11, HullId = 1, Parts = [], Passengers = [new(10, 0)] });
            World.Apply(new ShipStatusMessage { ShipId = 10, HullId = 1, SectorId = 1, ParentId = 11, State = ShipStatusMessage.StateTurret });
        }
        Call("PushTip", "Ordinary notice", false); Call("PushTip", "Critical notice", true);
        Set("_consolePanes", new ConsolePaneState(false, true, false, TeamConsoleSize.Hidden));
        ((PaneSlideTracker)Get("_paneSlides")!).SetTarget(SlidingPane.Inventory, 9, 1);
    }

    public void Set(string name, object? value) => typeof(Game1).GetField(name, Hidden)!.SetValue(Game, value);
    public object? Get(string name) => typeof(Game1).GetField(name, Hidden)!.GetValue(Game);
    public void SetSelection(int mount)
    {
        Set(typeof(Game1).GetField("_browserCargoMount", Hidden) is null ? "_selectedCargoMount" : "_browserCargoMount", mount);
    }
    public object? Call(string name, params object?[] args) => typeof(Game1).GetMethods(Hidden)
        .Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(Game, args);
    public T Bind<T>(string name) where T : Delegate => typeof(Game1).GetMethod(name, Hidden)!.CreateDelegate<T>(Game);
    public void Dispose() => Session.DisposeAsync().AsTask().GetAwaiter().GetResult();

    public static string Export(string scenario, string style)
    {
        using var fixture = new P1124HudInfoFixture(scenario);
        var inventory = HudInventoryPaneBuilder.ShouldBuild(true, fixture.Own.StationId >= 0, fixture.Own.IsDead)
            ? fixture.Call("BuildInventoryPane", fixture.Own, fixture.Own.Latest!) : null;
        var info = fixture.Call("CaptureHudInfo", inventory)!;
        object? Value(string name) => info.GetType().GetProperty(name)!.GetValue(info);
        var model = HudModelAdapter.Create(null, CameraMode.Chase,
            notices: (HudNotice[])Value("Notices")!, console: (HudConsoleText)Value("ConsoleText")!,
            cargoLine: (string?)Value("Cargo"), flightPartsLine: (string?)Value("Parts"),
            inventoryPane: (HudInventoryPane?)Value("Inventory"), inventoryVisible: (bool)Value("InventoryVisible")!,
            inventorySlide: (float)Value("InventorySlide")!, missionClockSeconds: (int?)Value("Clock"), missionCountdown: (bool)Value("Countdown")!);
        var map = new FlightMinimapInputs(); map.Capture(fixture.World, Catalog, 10, 10000);
        return JsonSerializer.Serialize(new
        {
            style, model.Context.Console, model.Context.Notices, model.Context.CargoLine, model.Context.FlightPartsLine,
            model.Context.InventoryPane, model.Context.InventoryVisible, model.Context.InventorySlide,
            model.Context.MissionClockSeconds, model.Context.MissionCountdown,
            weapons = fixture.Call("BuildWeaponStatusRows", fixture.Own, .5f),
            sites = map.Sites, edges = map.Edges, current = map.Current, chatCluster = map.ChatCluster,
            warnings = map.Warnings, flashOn = map.FlashOn, owners = map.Owners,
            colors = map.SideColors.Select(p => new { p.Key, p.Value.R, p.Value.G, p.Value.B, p.Value.A }),
            enemies = map.KnownEnemySectors, highlights = map.Highlights,
            gameState = new HudGameStateInputs().Capture(fixture.World, true)
        });
    }
}
