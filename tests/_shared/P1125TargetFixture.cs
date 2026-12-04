using System.Reflection;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.TestInfra;

// This fixture is source-compiled against both real heads, with no window/device.
public sealed class P1125TargetFixture : IDisposable
{
    public P1124HudInfoFixture Head { get; } = new();
    public Game1 Game => Head.Game;
    public ClientWorld World => Head.World;
    public Matrix View = Matrix.Identity;
    public Matrix Projection;
    public Vector3 Eye = new(0, 20, 200);
    public P1125TargetFixture(int width = 1920, int height = 1080, string camera = "Chase", string style = "Classic")
    {
        Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50), (float)width / height, 1, 10000);
        short[] roles = [DataHullTypeIGC.HabmFighter, DataHullTypeIGC.HabmThreatToStation, DataHullTypeIGC.HabmMiner,
            DataHullTypeIGC.HabmBuilder, DataHullTypeIGC.HabmLifepod, DataHullTypeIGC.HabmRescue];
        var hulls = roles.Select((role, i) => P1124HudInfoFixture.Hull with { HullId = (short)(i + 1),
            Name = "Hull " + i, HabmCapabilities = (short)(role | DataHullTypeIGC.HabmLeadIndicator),
            ScannerRange = 10000, Signature = 1 }).ToArray();
        var station = default(DataStationTypeIGC) with { StationTypeId = 1, Name = "Garrison", Radius = 100,
            Signature = 1, ScannerRange = 10000, SabmCapabilities = DataStationTypeIGC.SabmLand | DataStationTypeIGC.SabmFlag };
        var projectile = default(DataProjectileTypeIGC) with { ProjectileTypeId = 7, Speed = 1200,
            Lifespan = 10, Power = 10, AbsoluteF = true };
        var catalog = P1124HudInfoFixture.Catalog with { Hulls = hulls,
            StationTypes = new Dictionary<short, DataStationTypeIGC> { [1] = station },
            ProjectileTypes = new Dictionary<short, DataProjectileTypeIGC> { [7] = projectile } };
        Head.Set("_shopCatalog", catalog); Head.Set("_hullById", hulls.ToDictionary(h => h.HullId));
        if (typeof(Game1).GetField("_hullLengthById", P1124HudInfoFixture.Hidden) is not null)
            Head.Set("_hullLengthById", hulls.ToDictionary(h => h.HullId, h => h.Length));
        Head.Set("_muzzleOffsetsById", hulls.ToDictionary(h => h.HullId, _ => new SimVec[1]));
        Head.Set("_targetHudIdentity", new Orientation());
        Head.Set("_poses", new Dictionary<short, PredictedPose>());
        Head.Set("_targetPressEdges", new ActionPressEdges());
        Head.Set("_hostileTracker", new Game1.HostileDamageTracker());
        Head.Set("_orderOccluders", new List<VisibilityMath.SightBody>());
        Head.Set("_orderSideScanners", new List<TargetVisibility.SideScanner>());
        Head.Set("_orderScannerFrame", uint.MaxValue);
        Head.Set("_hudSettings", new HudSettings { Style = Enum.Parse<HudStyle>(style) });
        Head.Set("_targetHudViewport", new Viewport(0, 0, width, height));
        Head.Set("_selectedMount", 0); Head.Set("_cameraMode", Enum.Parse<CameraMode>(camera));
        Head.Set("_ownShipPrediction", false);
        ((PaneSlideTracker)Head.Get("_paneSlides")!).SetTarget(SlidingPane.TargetPane, 9,
            PaneSlideTracker.Target(PaneSlideTracker.FlightCamera(Enum.Parse<CameraMode>(camera)), SlidingPane.TargetPane));
        for (int i = 0; i < roles.Length; i++)
            for (short side = 0; side < 2; side++)
                for (int n = 0; n < 2; n++)
                {
                    short id = (short)(100 + i * 10 + side * 2 + n);
                    AddShip(id, (short)(i + 1), side, new(20 + i * 10 + n * 40, 0, -200 - n * 30), new(0, 0, 10));
                }
        AddShip(900, 1, 1, new(0, 0, -1), default, 2);
        AddShip(10, 1, 0, default, new(0, 0, -50));
        World.Apply(new Allegiance.Core.Wire.LoadoutChange { SidShip = 10, HullId = 1, Parts = [new(100, 200, 0, 255)], Passengers = [] });
        World.Apply(MissileTrackWarningUpdate.From(true, .75f));
    }
    public void SeedCommandTargets()
    {
        World.Apply(new ChangeAlliances { Allies = [0, -1, 0, -1, -1, -1] });
        foreach (var (id, side, distance) in new (short, short, float)[] { (22,0,400), (23,1,400), (26,2,200), (27,2,500) })
            World.Apply(new ExportStation { Station = new([distance,0,-200], [0,1,0], [0,0,1], [0,0,0,0],
                1, side, id, 1, 255, 255, "Base " + id) });
        foreach (var (id, destination, sector, distance) in new (short, short, short, float)[] { (30,32,1,300), (31,33,1,600), (32,30,2,300), (33,31,2,600) })
            World.Apply(new ExportWarp { Warp = new(id, destination, 50, "", "", "Warp " + id,
                [distance,0,-200], [0,0,1], [0,0,0], 1, sector) });
        foreach (var (id, payload, distance) in new (short, short, float)[] { (40,1,300), (41,1,600), (42,-1,300), (43,-1,600) })
            World.Apply(new TreasureSpawn { Data = new([distance,0,-200], [0,0,0], 600, 0, id, payload, 1, 1, TreasureCode.Flag, false) });
    }
    public void AddShip(short id, short hull, short side, SimVec position, SimVec velocity, short sector = 1)
    {
        var pose = ServerShipUpdate.FromValues(id, 0, new ControlData(0, 0, 0, 1), 1, position,
            Orientation.Identity, velocity, [0,0,0], .8f, .6f, 1, 1, 1, 0, 1);
        World.Apply(new SingleShipUpdate { OidTarget = id, Ship = pose });
        World.Apply(new ShipStatusMessage { ShipId = id, SectorId = sector, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        World.Apply(new ExportShip { ShipId = id, HullId = hull, SideId = side, CharacterName = "Ship " + id });
        ((Dictionary<short, PredictedPose>)Head.Get("_poses")!)[id] = new(position, Orientation.Identity);
    }
    public void Select(string kind, short id, string name) => Head.Set("_autoTarget", new Game1.AutopilotTarget(Enum.Parse<Game1.TargetKind>(kind), id, name));
    public void Key(string action)
    {
        var map = KeyBindingStore.Instance.Map;
        var old = map.BindingOf(action);
        try
        {
            map.SetBinding(action, new(Keys.F24, 0), force: true);
            Dispatch(new(Keys.F24)); Dispatch(default);
        }
        finally { map.SetBinding(action, old, force: true); }
    }
    private void Dispatch(KeyboardState keys)
    {
        Head.Call("HandleRemainderTargetKeys", keys, false);
        Head.Call("HandleP623TargetingKeys", keys, false);
        Head.Call("HandleSimpleTargetingKeys", keys);
    }
    private P1126RadarFixture? _radar;
    public HudContact? SelectedStaticContact() => (_radar ??= new P1126RadarFixture(this)).SelectedStatic();
    public HudModel Model()
    {
        object? Call(string method) => Head.Call(method, View, Projection, Eye);
        var leadMethod = typeof(Game1).GetMethod("ComputeLeadIndicators", P1124HudInfoFixture.Hidden)!;
        object?[] args = [View, Projection, Eye, null, null]; leadMethod.Invoke(Game, args);
        return HudModelAdapter.Create(null, (CameraMode)Head.Get("_cameraMode")!,
            lockBracket: (LockBracketView?)Call("ComputeLockBracket"), lead: (LeadIndicatorView?)args[3],
            target: (TargetSelectionView?)Call("ComputeTargetSelectionBracket"), bearing: (Vector2?)Call("ComputeTargetBearing"),
            targetPane: (HudTargetPane?)Head.Call("ComputeTargetPane"),
            velocityMarker: (Vector2?)Head.Call("ComputeVelocityMarker", View, Projection), chaseAim: (Vector2?)args[4],
            flightReference: (HudFlightReference?)Head.Call("ComputeFlightReference"),
            targetPaneSlide: ((PaneSlideTracker)Head.Get("_paneSlides")!).Progress(SlidingPane.TargetPane, 10), selectionBracket: ((HudSettings)Head.Get("_hudSettings")!).SelectionBracketOn, missileTrack: World.MissileTrack,
            radarPulse: (MathF.Sin(50) + 1) * .5f);
    }
    public void Dispose() => Head.Dispose();
    public static string ExportSelection(string family)
    {
        using var f = new P1125TargetFixture(); f.SeedCommandTargets();
        var selected = new List<object?>();
        foreach (string action in new[] { family + "Nearest", family, family, family + "Prev" })
        {
            f.Key(action);
            selected.Add(new { action, target = f.Head.Get("_autoTarget"), command = f.World.MyCurrentCommand,
                feedback = f.Head.Get("_targetNoMatchNoun") });
        }
        return JsonSerializer.Serialize(selected, new JsonSerializerOptions { IncludeFields = true });
    }
    public static string ExportSpecial()
    {
        using var f = new P1125TargetFixture(); var sequence = new List<object>();
        void Record(string action) => sequence.Add(new { action, target = f.Head.Get("_autoTarget"), command = f.World.MyCurrentCommand });
        f.Key("TargetCenter"); Record("center");
        f.Key("TargetSelf"); Record("self");
        f.World.Apply(new VictimDamaged { AttackerId = 102, Damage = 10 });
        f.World.Apply(new VictimDamaged { AttackerId = 103, Damage = 20 }); f.Head.Call("UpdateHostileTracking");
        f.Key("TargetHostile"); Record("hostile-first"); f.Key("TargetHostile"); Record("hostile-next");
        f.World.Apply(KillShip.FromVictim(102, IgcObjectType.Ship, 10)); f.Head.Call("UpdateTargetKilled"); Record("killed-next");
        f.Key("TargetNothing"); Record("clear");
        return JsonSerializer.Serialize(sequence);
    }
    public static string ExportHud(string scenario, int width, int height, string camera, string style)
    {
        using var f = new P1125TargetFixture(width, height, camera, style);
        if (scenario == "station") f.Select("Station", 20, "Home");
        else if (scenario != "none")
        {
            f.Select("Ship", 102, "Ship 102");
            if (scenario == "offscreen") f.AddShip(102, 1, 1, new(10000,0,0), default);
            f.Head.Call("SendCurrentCommandToServer", f.Head.Get("_autoTarget"));
            if (scenario == "lock") f.World.Apply(MissileLockUpdate.From(10, 102, 1, new(20,0,-200), "Missile"));
        }
        var context = f.Model().Context;
        return JsonSerializer.Serialize(new { context.Lock, context.Lead, context.Target, context.TargetBearing,
            NativeSelectedContact = f.SelectedStaticContact(),
            context.TargetPane, context.TargetPaneSlide, context.VelocityMarker, context.ChaseAim, context.FlightReference,
            context.MissileTrack, context.RadarPulse, context.CentreHudVisible, context.TargetHudVisible, context.SelectionBracket },
            new JsonSerializerOptions { IncludeFields = true });
    }
}
