using System.Collections.Concurrent;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>OS1 — a ship that touches a station, in native's order (<c>Igc/shipIGC.cpp:719-1012</c>):
/// dock or board in front of the bay, rescue, otherwise bounce — its own side's ships too, and friends
/// unharmed while friendly fire is off (<c>shipIGC.cpp:1222-1228</c>, <c>stationIGC.cpp:126-133</c>).
/// Real station shape and bay planes, both collision paths.</summary>
[Trait("Requires", "Artwork")]
public sealed class OS1StationContactTests
{
    private const float Speed = 30f;     // an unshielded scout survives the ram
    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));
    private static readonly ConcurrentDictionary<string, CvhFile?> Files = new();
    private static CvhFile? Load(string model) => Files.GetOrAdd(model, m =>
        Path.Combine(TestArtRoot.Value, m + ".cvh") is var f && File.Exists(f) ? CvhReader.Parse(File.ReadAllText(f)) : null);

    public enum Side { Own, Allied, Enemy }

    private static DataHullTypeIGC Hull(Func<DataHullTypeIGC, bool> want) =>
        Core.Value.HullTypes.Values.OrderBy(h => h.HullId).First(want);
    private static DataHullTypeIGC Fighter => Hull(h => h.Name.Contains("Scout") && !h.HasCapability(DataHullTypeIGC.HabmBoard));
    private static DataHullTypeIGC Pod => Hull(h => h.HasCapability(DataHullTypeIGC.HabmLifepod) && h.HasCapability(DataHullTypeIGC.HabmFighter));
    private static DataHullTypeIGC Boarder => Hull(h => h.HasCapability(DataHullTypeIGC.HabmBoard) && h.HasCapability(DataHullTypeIGC.HabmFighter));
    private static DataHullTypeIGC Carrier => Hull(h => h.HasCapability(DataHullTypeIGC.HabmCarrier));

    private static DataStationTypeIGC Base(Func<DataStationTypeIGC, bool> want) => Core.Value.StationTypes.Values
        .OrderBy(t => t.StationTypeId).First(t => want(t) && Load(t.ModelName) is not null
            && Core.Value.Constants.DamageConstants[0][t.DefenseTypeArmor] > 0
            && Core.Value.Constants.DamageConstants[0][t.DefenseTypeShield] > 0);
    private static DataStationTypeIGC Garrison => Base(t => t.HasCapability(DataStationTypeIGC.SabmLand) && t.HasCapability(DataStationTypeIGC.SabmRestart));

    private sealed class Site : IIgcSite
    {
        public int Docks, Captures, Bumps;
        public bool Refuse;
        public bool DockWithStationEvent(IShipIgc ship, IStationIgc station)
        {
            if (Refuse) return false;
            Docks++;
            ((Ship)ship).StationId = ((DockStation)station).Station.StationId;
            return true;
        }
        public void CaptureStationEvent(IShipIgc ship, IStationIgc station) => Captures++;
        public void CollisionEvent(Ship party1, Ship? party2, short clusterId, Vector3 impact, float jiggle1, float jiggle2) => Bumps++;
    }

    private sealed class Field
    {
        public readonly Site Site = new();
        public readonly Mission Mission;
        public readonly Sector Sector;
        public readonly Station Station;

        public Field(DataStationTypeIGC type, bool queue, bool friendlyFire = false, bool shieldsUp = true)
        {
            short civ = Core.Value.Civilizations.Keys.Min();
            var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc"))).Clusters[0];
            Mission = Mission.Assemble(Core.Value, MissionMap.FromLists([cluster], [], [], []),
                [new SideSpec(0, "Owner", civ), new SideSpec(1, "Ally", civ), new SideSpec(2, "Enemy", civ)], Site);
            Mission.Stage = MissionStage.Started;
            Mission.NativeCollisionQueueEnabled = queue;
            Mission.AllowFriendlyFire = friendlyFire;
            Mission.AlliedSidePairs.Add((0, 1));
            Mission.Random = new Random(1);
            Sector = Mission.Sectors[0];
            Sector.CollisionHulls = new(Load);
            Sector.StationLandingBays = new(Load);
            type = type with { ShieldRegeneration = 0f, ArmorRegeneration = 0f };
            Station = new Station(new([0, 0, 0], [0, 0, 1], [1, 0, 0], [0, 0, 1, 0], Sector.Id, 0, 1, type.StationTypeId, 1, 1, type.Name), type);
            Mission.PlaceStation(Station, Sector);
            if (!shieldsUp)
            {
                while (Station.ShieldFraction >= 0.05f)
                    Station.ReceiveDamage(0, 20f, 0, Vector3.Zero, Vector3.Zero, null);
                Assert.True(Station.ArmorFraction > 0.9f);
            }
        }

        public Ship Fly(DataHullTypeIGC hull, Side side, Vector3 at, Vector3 velocity, byte? drone = null)
        {
            var ship = new Ship(100, hull, at, velocity, Orientation.Identity)
                { SideId = (short)side, StateM = ShipControlState.CoastButton, IsNpc = drone is not null, PilotType = drone ?? Ship.PilotTypePlayer };
            if (velocity.LengthSquared() > 0) ship.Orientation.Set(velocity.Normalize());
            Mission.PlaceShip(ship, Sector);
            return ship;
        }

        /// <summary>Straight at a bay door from outside.</summary>
        public Ship FlyIn(DataHullTypeIGC hull, Side side, byte? drone = null)
        {
            var bay = Sector.StationLandingBays!.Bay(Station.Type)!;
            var door = bay.LandSlots[0].Planes[0];
            var outward = door.Direction * Station.Orientation;
            return Fly(hull, side, door.Position * Station.Orientation + outward * (Station.Radius + hull.Length), outward * -Speed, drone);
        }

        /// <summary>At the wall farthest from every door: the ship is behind the door planes when it touches.</summary>
        public Ship FlyAtWall(DataHullTypeIGC hull, Side side, byte? drone = null)
        {
            var bay = Sector.StationLandingBays!.Bay(Station.Type)!;
            var doors = bay.LandSlots.Select(s => s.Planes[0].Direction * Station.Orientation).ToArray();
            var from = (from x in Range from y in Range from z in Range where x != 0 || y != 0 || z != 0
                        select new Vector3(x, y, z).Normalize()).MinBy(d => doors.Max(o => d * o));
            return Fly(hull, side, from * (Station.Radius + hull.Length), from * -Speed, drone);
        }

        private static readonly int[] Range = [-1, 0, 1];

        public void Until(Func<bool> done, float seconds = 60f)
        {
            for (int i = 0; i < seconds * 20 && !done(); i++) Sector.Update(Sector.LastUpdate + 0.05);
        }

        public bool StationHurt => Station.ShieldFraction < 0.99999f || Station.ArmorFraction < 0.99999f;
    }

    public static TheoryData<Side, bool, bool, bool, bool> Contacts()
    {
        var data = new TheoryData<Side, bool, bool, bool, bool>();
        foreach (var side in Enum.GetValues<Side>())
            foreach (bool bay in (bool[])[true, false])
                foreach (bool friendlyFire in (bool[])[false, true])
                    foreach (bool shieldsUp in (bool[])[true, false])
                        foreach (bool queue in (bool[])[false, true]) data.Add(side, bay, friendlyFire, shieldsUp, queue);
        return data;
    }

    /// <summary>The report's table: own and allied ships dock in front of the bay and bounce elsewhere,
    /// unharmed unless friendly fire is on; an enemy always bounces and both are hurt.</summary>
    [SkippableTheory]
    [MemberData(nameof(Contacts))]
    public void A_fighter_touching_a_station(Side side, bool bay, bool friendlyFire, bool shieldsUp, bool queue)
    {
        Require.Artwork();
        var field = new Field(Garrison, queue, friendlyFire, shieldsUp);
        float armor = field.Station.ArmorFraction, shield = field.Station.ShieldFraction;
        var ship = bay ? field.FlyIn(Fighter, side) : field.FlyAtWall(Fighter, side);
        var approach = ship.Velocity;
        field.Until(() => ship.StationId is not null || field.Site.Bumps > 0);

        if (bay && side != Side.Enemy)
        {
            Assert.Equal((1, 0), (field.Site.Docks, field.Site.Bumps));
            Assert.Equal(1f, ship.Fraction);
            Assert.Equal(0, field.Station.SideId);
            return;
        }
        Assert.Equal((0, 1), (field.Site.Docks, field.Site.Bumps));      // sound and shake for every bounce (shipIGC.cpp:1003-1006)
        Assert.InRange(ship.Velocity.Length(), 0.74f * Speed, 0.76f * Speed);
        Assert.True(ship.Velocity * approach < 0.99f * ship.Velocity.Length() * Speed, "the ship is turned away");
        bool hurt = side == Side.Enemy || friendlyFire;
        Assert.Equal(hurt, ship.Fraction < 1f);
        Assert.Equal(hurt, field.Station.ArmorFraction < armor || field.Station.ShieldFraction < shield);
    }

    public static TheoryData<bool, bool, bool> Boards()
    {
        var data = new TheoryData<bool, bool, bool>();
        foreach (bool bay in (bool[])[true, false])
            foreach (bool shieldsUp in (bool[])[true, false])
                foreach (bool queue in (bool[])[false, true]) data.Add(bay, shieldsUp, queue);
        return data;
    }

    /// <summary>An enemy boarding hull takes the station only with its shields down and in front of the bay
    /// (<c>shipIGC.cpp:849-858</c>); anywhere else it bounces, where the port let it fly through.</summary>
    [SkippableTheory]
    [MemberData(nameof(Boards))]
    public void An_enemy_boarding_ship_needs_the_bay_and_shields_down(bool bay, bool shieldsUp, bool queue)
    {
        Require.Artwork();
        var field = new Field(Garrison, queue, shieldsUp: shieldsUp);
        var ship = bay ? field.FlyIn(Boarder, Side.Enemy) : field.FlyAtWall(Boarder, Side.Enemy);
        field.Until(() => ship.StationId is not null || field.Site.Bumps > 0);
        bool boards = bay && !shieldsUp;
        Assert.Equal(boards ? (1, 1, 0) : (0, 0, 1), (field.Site.Docks, field.Site.Captures, field.Site.Bumps));
        Assert.Equal(boards ? 2 : 0, field.Station.SideId);
    }

    /// <summary>A station without the landing ability stops its own side's ships (<c>shipIGC.cpp:727-729,868</c>).</summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_own_station_that_cannot_land_the_ship_stops_it(bool queue)
    {
        Require.Artwork();
        var field = new Field(Garrison with { SabmCapabilities = (short)(Garrison.SabmCapabilities & ~DataStationTypeIGC.SabmCapLand) }, queue);
        var big = Hull(h => !h.HasCapability(DataHullTypeIGC.HabmFighter) && Load(h.ModelName) is not null && h.Length < 400);
        var ship = field.FlyIn(big, Side.Own);
        field.Until(() => ship.StationId is not null || field.Site.Bumps > 0);
        Assert.Equal((0, 1, 1f), (field.Site.Docks, field.Site.Bumps, ship.Fraction));
    }

    /// <summary>A lifepod at a rescue station that has no bay for it is taken aboard on the hull contact, by
    /// the owner's and by an allied station (<c>shipIGC.cpp:861-867</c>); a refusal and an enemy bounce it.
    /// The allied station sends the pod home (<c>FedSrv.CPP:13063-13073</c>).</summary>
    [SkippableTheory]
    [InlineData(Side.Own, false)]
    [InlineData(Side.Own, true)]
    [InlineData(Side.Allied, false)]
    [InlineData(Side.Allied, true)]
    [InlineData(Side.Enemy, false)]
    [InlineData(Side.Enemy, true)]
    public void A_lifepod_is_rescued_by_own_and_allied_stations(Side side, bool queue)
    {
        Require.Artwork();
        var field = new Field(Base(t => t.HasCapability(DataStationTypeIGC.SabmRescue) && !t.HasCapability(DataStationTypeIGC.SabmLand)), queue);
        var pod = field.Fly(Pod, side, new(field.Station.Radius + 60f, 0f, 0f), new(-Speed, 0f, 0f));
        IReadOnlyList<(Ship Rescuee, Station? Station)> rescues = [];
        field.Until(() => field.Site.Bumps > 0 || (rescues = field.Sector.DrainStationRescues()).Count > 0);
        Assert.Equal(1f, pod.Fraction);
        Assert.Equal(side == Side.Enemy ? 1 : 0, field.Site.Bumps);
        if (side == Side.Enemy) { Assert.Empty(rescues); return; }
        var rescue = Assert.Single(rescues);
        Assert.Same(pod, rescue.Rescuee);
        Assert.Same(side == Side.Own ? field.Station : null, rescue.Station);
    }

    /// <summary>Allied lifepods and allied drone carriers: natively bounced first, yet still docked when in
    /// front of the bay (<c>shipIGC.cpp:737-847</c>). Outside the bay they are stopped, unharmed.</summary>
    [SkippableTheory]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    public void Allied_pods_and_drone_carriers_at_a_shipyard(bool pod, bool bay, bool queue)
    {
        Require.Artwork();
        var yard = Base(t => t.HasCapability(DataStationTypeIGC.SabmCapLand) && t.HasCapability(DataStationTypeIGC.SabmLand));
        var field = new Field(yard, queue);
        byte? drone = pod ? null : Ship.PilotTypeCarrier;
        var ship = bay ? field.FlyIn(pod ? Pod : Carrier, Side.Allied, drone) : field.FlyAtWall(pod ? Pod : Carrier, Side.Allied, drone);
        field.Until(() => ship.StationId is not null || field.Site.Bumps > 0);
        Assert.Equal(1f, ship.Fraction);
        Assert.False(field.StationHurt);
        Assert.Equal(bay ? (1, 0) : (0, 1), (field.Site.Docks, field.Site.Bumps));
    }

    /// <summary>A site that refuses the dock leaves the ship to the bounce (<c>shipIGC.cpp:845,868</c>).</summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refused_dock_bounces(bool queue)
    {
        Require.Artwork();
        var field = new Field(Garrison, queue) { Site = { Refuse = true } };
        var ship = field.FlyIn(Fighter, Side.Own);
        field.Until(() => field.Site.Bumps > 0);
        Assert.Equal((0, 1, 1f), (field.Site.Docks, field.Site.Bumps, ship.Fraction));
        Assert.Null(ship.StationId);
    }

    /// <summary>A launched ship leaves without touching the station and without docking again; a player who
    /// turns straight back is stopped for two seconds (<c>fsship.cpp:1018-1024,1185-1191</c>), a drone is not.</summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_launched_ship_gets_away_and_can_come_back(bool queue)
    {
        Require.Artwork();
        for (int launch = 0; launch < 8; launch++)
        {
            var field = new Field(Garrison, queue);
            var geometry = new StationLandingBayCache(Load).LaunchGeometry(field.Station.Type);
            var ship = new Ship(100, Fighter, default, default, Orientation.Identity) { SideId = 0, Mission = field.Mission };
            for (int i = 0; i <= launch; i++) field.Station.Launch(ship, geometry, field.Sector.LastUpdate - 5 * (launch - i), field.Mission.Random);
            ship.LastLaunchTime = field.Sector.LastUpdate;
            ship.StateM = ShipControlState.CoastButton;
            field.Mission.PlaceShip(ship, field.Sector);
            field.Until(() => false, 6f);
            Assert.Equal((0, 0), (field.Site.Docks, field.Site.Bumps));
            Assert.True(ship.Position.Length() > 100f);
        }

        foreach (var (npc, age, docks) in new[] { (false, 0.0, false), (false, 2.5, true), (true, 0.0, true) })
        {
            var field = new Field(Garrison, queue);
            var ship = field.FlyIn(Fighter, Side.Own, npc ? Ship.PilotTypeWingman : null);
            // Close to the door, so the contact comes within the first second.
            var step = ship.Velocity * 0.05f;
            for (int i = 0; i < 4000 && !NarrowTouch(field, ship, step); i++) ship.Position += step;
            ship.LastLaunchTime = field.Sector.LastUpdate - age;
            field.Until(() => ship.StationId is not null || field.Site.Bumps > 0, 1.5f);
            Assert.Equal(docks ? (1, 0) : (0, 1), (field.Site.Docks, field.Site.Bumps));
        }
    }

    private static bool NarrowTouch(Field field, Ship ship, Vector3 step)
    {
        var a = new Collider(ship, ship.Position + step, ship.Velocity, ship.Orientation, Load(ship.HullType.ModelName), ship.HullType.Length * .5f, false);
        var b = new Collider(field.Station, field.Station.Center, Vector3.Zero, field.Station.Orientation, Load(field.Station.Type.ModelName), field.Station.Radius, true);
        return NarrowPhase.TestPair(a, b, 0.05f).Found;
    }

    /// <summary>A station finished or captured around a ship: it rests where it is until it moves, then gets
    /// out of the hull in one push no longer than the station and is free.</summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_ship_inside_a_new_station_comes_free(bool queue)
    {
        Require.Artwork();
        foreach (var direction in new Vector3[] { new(1, 0, 0), new(0, 1, 0), new(0, 0, -1), new(1, 1, 1) })
        {
            var field = new Field(Garrison, queue);
            var ship = field.Fly(Fighter, Side.Own, new(5f, 3f, 2f), default);
            field.Until(() => false, 1f);
            if (ship.StationId is not null) continue;                      // stood in front of the door
            Assert.True((ship.Position - new Vector3(5f, 3f, 2f)).Length() < 2f * field.Station.Radius);
            ship.Velocity = direction.Normalize() * 60f;
            field.Until(() => ship.StationId is not null, 30f);
            Assert.True(ship.StationId is not null || ship.Position.Length() > field.Station.Radius, $"stuck at {ship.Position}");
            Assert.True(ship.Velocity.Length() <= 60.1f);
            Assert.Equal(1f, ship.Fraction);
        }
    }

    /// <summary>Ship against ship already had the right cause; an allied lifepod now counts as a friend's
    /// there too, even with friendly fire on (<c>shipIGC.cpp:1027,1166-1168</c>).</summary>
    [SkippableTheory]
    [InlineData(Side.Own, false, false)]
    [InlineData(Side.Allied, false, false)]
    [InlineData(Side.Allied, true, false)]
    [InlineData(Side.Enemy, false, true)]
    public void Ships_that_touch_hurt_only_enemies(Side other, bool friendlyFire, bool hurt)
    {
        Require.Artwork();
        var field = new Field(Garrison, queue: false, friendlyFire);
        var far = new Vector3(0f, 9000f, 0f);
        var plain = Fighter with { HabmCapabilities = (short)(Fighter.HabmCapabilities & ~DataHullTypeIGC.HabmRescue) };
        var fighter = field.Fly(plain, Side.Own, far, new(-Speed, 0f, 0f));
        var hull = friendlyFire ? Pod : plain;
        var second = new Ship(101, hull, far - new Vector3(80f, 0f, 0f), new(Speed, 0f, 0f), Orientation.Identity)
            { SideId = (short)other, StateM = ShipControlState.CoastButton };
        field.Mission.PlaceShip(second, field.Sector);
        field.Until(() => field.Site.Bumps > 0, 3f);
        Assert.Equal(1, field.Site.Bumps);
        Assert.Equal((hurt, hurt), (fighter.Fraction < 1f, second.Fraction < 1f));
    }

    /// <summary>A ship that can pick up lifepods takes an ally's too (<c>shipIGC.cpp:1027-1042</c>).</summary>
    [SkippableTheory]
    [InlineData(Side.Own, true)]
    [InlineData(Side.Allied, true)]
    [InlineData(Side.Enemy, false)]
    public void A_rescue_ship_takes_an_allied_lifepod(Side other, bool rescued)
    {
        Require.Artwork();
        var field = new Field(Garrison, queue: false);
        var far = new Vector3(0f, 9000f, 0f);
        Assert.True(Fighter.HasCapability(DataHullTypeIGC.HabmRescue));
        field.Fly(Fighter, Side.Own, far, new(-Speed, 0f, 0f));
        var pod = new Ship(101, Pod, far - new Vector3(40f, 0f, 0f), default, Orientation.Identity) { SideId = (short)other };
        field.Mission.PlaceShip(pod, field.Sector);
        int rescues = 0;
        field.Until(() => field.Site.Bumps > 0 || (rescues = field.Sector.DrainRescues().Count) > 0, 3f);
        Assert.Equal(rescued ? (1, 0) : (0, 1), (rescues, field.Site.Bumps));
    }

    /// <summary>A gunner riding in another ship is no body of its own: when the ship docks or bounces, the
    /// gunner neither bounces nor is hurt.</summary>
    [SkippableTheory]
    [InlineData(Side.Own, false)]
    [InlineData(Side.Own, true)]
    [InlineData(Side.Enemy, false)]
    [InlineData(Side.Enemy, true)]
    public void A_boarded_gunner_does_not_touch_the_station(Side side, bool queue)
    {
        Require.Artwork();
        var field = new Field(Garrison, queue);
        var ship = field.FlyAtWall(Fighter, side);
        var gunner = new Ship(101, Fighter, ship.Position, ship.Velocity, ship.Orientation) { SideId = (short)side, StateM = ShipControlState.CoastButton };
        field.Mission.PlaceShip(gunner, field.Sector);
        gunner.ParentShip = ship;
        field.Until(() => field.Site.Bumps > 0);
        Assert.Equal((1, 1f), (field.Site.Bumps, gunner.Fraction));
    }
}
