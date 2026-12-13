using System.Reflection;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;
using Host = global::Allegiance.Server.ServerHost;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1137 — the two numeric rules of native <c>CshipIGC::FindRipcordModel</c>:
/// <list type="number">
/// <item>the station tier is <b>nearest</b> (<c>Igc/common.cpp:492-493,534-541,
/// 622-630</c> — FindTarget's <c>c_ttNearest</c> measured from the goal position
/// when one was passed, else the searching ship's own position), not the first
/// station in sector order (<c>Igc/shipIGC.cpp:3835-3838</c>);</item>
/// <item>the ship tier is the <b>lowest ripcord debt</b>, tie-broken by squared
/// distance to the goal (<c>Igc/shipIGC.cpp:3898-3930</c>), over the native
/// candidate list — every mission ship except <c>GetSourceShip()</c> with the
/// ripcord-target hull capability in that sector (<c>Igc/shipIGC.cpp:3724-3770</c>,
/// <c>Igc/shipIGC.h:1481-1484</c>) — instead of the port's player-connection list.</item>
/// </list>
/// The rig is a real <see cref="Mission"/> built from the artwork core plus a
/// bare <see cref="Srv"/> and <see cref="Host"/>; the anchor search is invoked
/// directly so the assertions are about the pick, not the wire.
/// </summary>
[Trait("Requires", "Artwork")]
public sealed class P1137RipcordAnchorTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const short RipcordTarget = 0x40;      // c_habmIsRipcordTarget

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, Hidden)!.SetValue(target, value);

    internal sealed class Rig
    {
        public readonly Mission Mission;
        public readonly short[] StationOrder;
        private readonly Srv _server = new();

        public Rig()
        {
            Require.Artwork();
            var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc")));
            var clusters = Enumerable.Range(0, 2)
                .Select(i => DataClusterIGC.Decode(new byte[DataClusterIGC.Size]) with { ClusterId = (short)i })
                .ToArray();
            var civ = core.Civilizations.Keys.First();
            Mission = Mission.Assemble(core, MissionMap.FromLists(clusters, [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], new NullIgcSite(),
                initialTime: 1000);
            Mission.Stage = MissionStage.Started;
            foreach (var side in Mission.Sides) side.GlobalAttributes = GlobalAttributeSet.Identity;
            Set(_server, "_host", new Host());
            Set(_server, "_missions", new List<Mission> { Mission });
            StationOrder = [];
        }

        public Sector Sector(short id) => Mission.Sectors.First(s => s.Id == id);

        public static DataStationTypeIGC RipcordStationType(Mission m)
        {
            var type = m.Core.StationTypes.Values.First() with
            {
                SabmCapabilities = DataStationTypeIGC.SabmRipcord,
                StationTypeId = 7001,
            };
            ((IDictionary<short, DataStationTypeIGC>)m.Core.StationTypes)[type.StationTypeId] = type;
            return type;
        }

        public Station Station(short id, short side, short sector, float x, DataStationTypeIGC type)
        {
            var data = DataStationIGC.Decode(new byte[DataStationIGC.Size]) with
            {
                StationId = id, StationTypeId = type.StationTypeId, SideId = side,
                ClusterId = sector, Position = [x, 0, 0], Name = $"Synthetic {id}",
            };
            var station = new Station(data, type);
            Mission.PlaceStation(station, Sector(sector));
            return station;
        }

        public Ship PlaceShip(short id, short side, short sector, float x, short habm, float ripcordCost = 30f,
            bool npc = true)
        {
            var hull = Mission.Core.HullTypes.Values.First() with
            {
                Mass = 100, Thrust = 1, Speed = 1000, MaxEnergy = 1000, MaxAmmo = 1000, RechargeRate = 0,
                HitPoints = 1000, Length = 10, HabmCapabilities = habm, RipcordSpeed = 1, RipcordCost = ripcordCost,
                MaxFixedWeapons = 1, MaxWeapons = 1, CapacityDispenser = 1000,
                Hardpoints = [new(0, 0, "", "", short.MaxValue, true)], ScannerRange = 10000,
            };
            var ship = new Ship(id, hull, new(x, 0, 0), Vector3.Zero, Orientation.Identity)
            {
                SideId = side, IsNpc = npc, PilotType = npc ? Ship.PilotTypeWingman : Ship.PilotTypePlayer,
            };
            Mission.PlaceShip(ship, Sector(sector));
            ship.InitClock(1000);
            return ship;
        }

        public Ship.RipcordTarget? Anchor(Ship ship, Sector target) =>
            (Ship.RipcordTarget?)typeof(Srv).GetMethod("FindRipcordModel", Hidden)!.Invoke(_server, [ship, target]);
    }

    [SkippableFact]
    public void Station_tier_picks_nearest_by_ship_position_when_no_goal_exists()
    {
        var rig = new Rig();
        var type = Rig.RipcordStationType(rig.Mission);
        var target = rig.Sector(1);
        // The far station is placed FIRST, so list order would pick it.
        rig.Station(301, 0, 1, 5000f, type);
        rig.Station(302, 0, 1, 1000f, type);
        var ripper = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);
        var anchor = rig.Anchor(ripper, target);
        Assert.NotNull(anchor);
        Assert.Equal(302, anchor.Value.Oid);
        Assert.Equal((short)IgcObjectType.Station, anchor.Value.Ot);
    }

    [SkippableFact]
    public void Station_tier_picks_nearest_to_the_goal_when_one_exists()
    {
        var rig = new Rig();
        var type = Rig.RipcordStationType(rig.Mission);
        var target = rig.Sector(1);
        rig.Station(301, 0, 1, 5000f, type);
        rig.Station(302, 0, 1, 1000f, type);
        var ripper = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);
        // A same-side goal model in the searched sector at (4000,0,0): the
        // station at 5000 is the nearest to the GOAL, not to the ship.
        ripper.CommandTarget = rig.PlaceShip(101, 0, 1, 4000f, 0, npc: false);
        var anchor = rig.Anchor(ripper, target);
        Assert.NotNull(anchor);
        Assert.Equal(301, anchor.Value.Oid);
    }

    [SkippableFact]
    public void Ship_tier_picks_lowest_ripcord_debt_before_mission_order()
    {
        var rig = new Rig();
        var target = rig.Sector(1);
        rig.PlaceShip(201, 0, 1, 10f, RipcordTarget);
        rig.PlaceShip(202, 0, 1, 900f, RipcordTarget);
        var ripper = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);
        // A third hull (no ripcord-target capability, so it is never a
        // candidate) is anchored to ship 201: its RipcordCost (30) becomes
        // 201's debt, exactly the counter SetRipcordModel maintains
        // (Igc/shipIGC.h:1841-1859).
        var debtor = rig.PlaceShip(203, 0, 1, 0f, 0);
        debtor.SetRipcordModel(new Ship.RipcordTarget((short)IgcObjectType.Ship, 201, 1));
        var anchor = rig.Anchor(ripper, target);
        Assert.NotNull(anchor);
        Assert.Equal(202, anchor.Value.Oid);
        Assert.Equal((short)IgcObjectType.Ship, anchor.Value.Ot);
    }

    [SkippableFact]
    public void Ship_tier_breaks_equal_debt_by_goal_distance_then_mission_order()
    {
        var rig = new Rig();
        var target = rig.Sector(1);
        rig.PlaceShip(201, 0, 1, 10f, RipcordTarget);
        rig.PlaceShip(202, 0, 1, 900f, RipcordTarget);
        var ripper = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);
        // Equal (zero) debt and no goal: the first mission ship wins.
        Assert.Equal(201, rig.Anchor(ripper, target)!.Value.Oid);
        // Equal debt with a goal: squared distance to the goal decides, so the
        // later ship at (900,0,0) wins for a goal there.
        ripper.CommandTarget = rig.PlaceShip(101, 0, 1, 900f, 0, npc: false);
        Assert.Equal(202, rig.Anchor(ripper, target)!.Value.Oid);
    }

    [SkippableFact]
    public void Ship_tier_uses_mission_ships_including_npcs_and_skips_the_source_ship()
    {
        var rig = new Rig();
        var target = rig.Sector(1);
        // No player-connection entry exists for this hull: native's pairs list is
        // built from the mission ship list, so an NPC ripcord-target hull is a
        // candidate (Igc/shipIGC.cpp:3724-3770).
        var npc = rig.PlaceShip(201, 0, 1, 10f, RipcordTarget);
        var ripper = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);
        Assert.Equal(201, rig.Anchor(ripper, target)!.Value.Oid);
        // A turret/passenger may not ripcord to its own parent (GetSourceShip,
        // Igc/shipIGC.h:1481-1484).
        ripper.ParentShip = npc;
        Assert.Null(rig.Anchor(ripper, target));
    }
}

/// <summary>
/// P1137 item 4 — the mission-wide buoy counter (<c>Igc/missionigc.h:389,852-855</c>)
/// must never hand out an id another buoy source owns. Native training scripts draw
/// their waypoint ids from that very counter (<c>training/mission4.cpp:317,874</c>),
/// so a script buoy and a goto buoy cannot collide; the port fixes the training ids
/// (700+, 950+, 5001+, 8801+) and therefore has to claim them in the mission.
/// </summary>
[Trait("Requires", "Artwork")]
public sealed class P1137BuoyIdTests
{
    private static readonly short[] TrainingIds = [700, 701, 950, 5001, 5002, 5003, 8801, 8802];

    [SkippableFact]
    public void Mission_counter_never_returns_a_reserved_or_registered_buoy_id()
    {
        var rig = new P1137RipcordAnchorTests.Rig();
        var mission = rig.Mission;
        // A training script claims its declared waypoints (see
        // ClientTrainingSite.ReserveBuoyIds → Mission.ReserveBuoyId).
        foreach (var id in TrainingIds) mission.ReserveBuoyId(id);
        // A buoy registered with an explicit id owns it too (Igc/buoyigc.cpp:58).
        mission.AddBuoy(new Buoy(new Allegiance.Core.DataBuoyIGC(
            [0f, 0f, 0f], 0, Allegiance.Core.DataBuoyIGC.CBuoyWaypoint, 702, false)));

        var seen = new HashSet<short>();
        for (int i = 0; i < 9000; i++)
            Assert.True(seen.Add(mission.GenerateNewBuoyID()), $"the counter returned a duplicate id at step {i}");
        foreach (var id in TrainingIds) Assert.DoesNotContain(id, seen);
        Assert.DoesNotContain((short)702, seen);
        // One monotone counter, as native: the reserved block was consumed first,
        // so the counter steps past it and the first goto id is above the block.
        Assert.True(seen.Min() > TrainingIds.Max(), $"first goto id {seen.Min()} inside the reserved block");
        Assert.Equal(9000, seen.Count);

        // The goto path (Ship.GotoWaypoint → GenerateNewBuoyID) draws from the
        // same counter, so a ship's waypoint buoy can never take a script id.
        var ship = rig.PlaceShip(100, 0, 0, 0f, 0);
        ship.GotoWaypoint = new GotoOrder(GotoKind.Waypoint, 0, Vector3.Zero);
        var gotoIds = mission.GetBuoys().Select(b => b.Id).Where(id => id != 702).ToArray();
        Assert.NotEmpty(gotoIds);
        foreach (var id in gotoIds) Assert.DoesNotContain(id, TrainingIds);
    }
}
