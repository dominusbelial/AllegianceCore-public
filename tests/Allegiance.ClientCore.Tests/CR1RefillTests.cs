using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Tools.McpSpawner;
using static Allegiance.Tools.McpSpawner.RefillWay;

namespace Allegiance.ClientCore.Tests;

/// <summary>CR1 — when a bot goes to be repaired, and by which way.</summary>
public sealed class CR1RefillPolicyTests
{
    private const double No = double.PositiveInfinity;

    private static RefillWay Go(float hull, float ammo = 1, bool gun = true, bool bombs = false, double carrier = No, double station = No, double ripcord = No,
        double calm = 100, RefillWay now = None) => RefillPolicy.Decide(new(hull, ammo, gun, bombs, carrier, station, ripcord, calm, now));

    [Fact]
    public void A_ship_in_order_stays() => Assert.Equal(None, Go(.9f, carrier: 5, station: 5, ripcord: 5));

    [Fact]
    public void A_hurt_or_empty_ship_uses_a_carrier_that_is_near_and_nothing_else()
    {
        Assert.Equal(Carrier, Go(.5f, carrier: 20, station: 5));
        Assert.Equal(None, Go(.5f, carrier: 60, station: 5, ripcord: 5));
        Assert.Equal(Carrier, Go(1, ammo: 0, carrier: 20));
        Assert.Equal(None, Go(1, ammo: 0, gun: false, carrier: 20));
    }

    [Fact]
    public void A_ship_about_to_explode_takes_the_quickest_way()
    {
        Assert.Equal(Carrier, Go(.2f, carrier: 40, station: 60, ripcord: 50));
        Assert.Equal(RefillWay.Station, Go(.2f, carrier: 90, station: 30, ripcord: 50));
        Assert.Equal(Ripcord, Go(.2f, carrier: 90, station: 80, ripcord: 15));
        Assert.Equal(None, Go(.2f));
    }

    [Fact]
    public void Nobody_starts_a_ripcord_under_fire() => Assert.Equal(RefillWay.Station, Go(.2f, station: 80, ripcord: 15, calm: 1));

    [Fact]
    public void With_a_ripcord_at_hand_it_leaves_at_half_hull()
    {
        Assert.Equal(Ripcord, Go(.45f, station: 80, ripcord: 25));
        Assert.Equal(RefillWay.Station, Go(.45f, station: 10, ripcord: 25));
        Assert.Equal(None, Go(.45f, station: 80));
        Assert.Equal(None, Go(.45f, station: 80, ripcord: 25, calm: 1));
        Assert.Equal(Ripcord, Go(.45f, station: 80, ripcord: 25, calm: 1, now: Ripcord));
        Assert.Equal(None, Go(.55f, station: 80, ripcord: 25));
    }

    [Theory]
    [InlineData(10, false)] [InlineData(16, true)] [InlineData(48, true)] [InlineData(50, false)]
    public void A_teleport_probe_receives_only_while_it_outlives_the_countdown(double age, bool receives)
    {
        Assert.Equal(receives, RefillPolicy.ProbeReceives(age, 15, 60, 10));
        Assert.False(RefillPolicy.ProbeReceives(age, -1, 60, 10));
    }

    [Fact]
    public void A_bomber_on_its_run_flies_on() => Assert.Equal(None, Go(.1f, bombs: true, carrier: 5, station: 5));

    [Fact]
    public void On_the_way_it_goes_on_until_it_is_whole()
    {
        Assert.Equal(Carrier, Go(.7f, carrier: 30, now: Carrier));
        Assert.Equal(None, Go(1, carrier: 1, now: Carrier));
        Assert.Equal(Carrier, Go(.2f, carrier: 34, station: 30, now: Carrier));    // no wavering
        Assert.Equal(RefillWay.Station, Go(.2f, carrier: 60, station: 30, now: Carrier));
    }

    [Fact]
    public void One_ship_at_a_time_uses_a_carrier()
    {
        var queue = new RefillPolicy.Queue();
        Assert.True(queue.IsFreeFor(10, 1, 0));
        queue.Comes(10, 1, 0);
        Assert.True(queue.IsFreeFor(10, 1, 1));      // it goes on
        Assert.False(queue.IsFreeFor(11, 1, 1));
        Assert.True(queue.IsExpected(1, 1));
        Assert.False(queue.IsExpected(1, 3));
        Assert.True(queue.IsFreeFor(11, 2, 1));      // another carrier
        queue.Leaves(10);
        Assert.True(queue.IsFreeFor(11, 1, 1));
        queue.Comes(11, 1, 1);
        Assert.True(queue.IsFreeFor(12, 1, 4));      // shot on the way
        for (double clock = 0; clock < 100; clock += 3)
            Assert.Single(new[] { 0, 1 }, program => RefillPolicy.MayStart(clock, program, 2));
        Assert.True(RefillPolicy.MayStart(15, 0, 1));
    }

    [Fact]
    public void Its_carrier_is_lost()
    {
        Assert.Equal(None, Go(.5f, station: 20, now: Carrier));
        Assert.Equal(RefillWay.Station, Go(.2f, station: 20, now: Carrier));
    }
}

public sealed partial class BotFixRegressionTests
{
    /// <summary>A stock fighter, flown by the bots' own approach, comes into the bays of a stock carrier by the server's own test.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(0f, 0f, 0f, 1500f)]
    [InlineData(0f, 0f, 0f, -1500f)]
    [InlineData(0f, 1200f, 900f, 0f)]
    [InlineData(40f, 0f, 0f, 1500f)]
    [InlineData(40f, 0f, 0f, -1500f)]
    [InlineData(40f, 1200f, 900f, 0f)]
    public void CR1_a_fighter_lands_on_a_carrier_even_when_that_moves(float carrierSpeed, float x, float y, float z)
    {
        Allegiance.TestInfra.Require.Artwork();
        var core = Catalog.RepresentativeCore();
        var decks = core.HullTypes.Values.Where(h => h.HasCapability(DataHullTypeIGC.HabmCarrier)).DistinctBy(h => h.ModelName).ToArray();
        Assert.NotEmpty(decks);
        var failed = new List<string>();
        int flown = 0;
        foreach (var deck in decks)
        {
            if (Call("CarrierBay", null, deck) is not HullLandingBayGeometry bay) continue;
            flown++;
            using var cs = Session();
            var bot = Bot(cs);
            var nose = new Orientation(); nose.Set(new Vector3(0, 0, -1), new Vector3(0, 1, 0));
            var carrier = new Ship(2, deck, Vector3.Zero, new Vector3(0, 0, -carrierSpeed), nose);
            var from = new Vector3(x, y, z);
            var look = new Orientation(); look.Set(-from.Normalize(), MathF.Abs(from.Y) > 1000 ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0));
            var fighter = new Ship(1, core.HullTypes[15], from, Vector3.Zero, look); fighter.Hull = CvhReader.Parse(File.ReadAllText(Allegiance.Core.Content.ExpansionPack.Locate(Catalog.ArtRoot, core.HullTypes[15].ModelName + ".cvh")));
            cs.World.Apply(new ExportShip { ShipId = 2, SideId = 0, HullId = deck.HullId, CharacterName = "deck" });
            cs.World.Apply(new ShipStatusMessage { ShipId = 2, HullId = deck.HullId, SectorId = 1, StationId = -1, ParentId = -1 });
            bool landed = false;
            const double step = .05;
            for (double t = 0; t < 90 && !landed; t += step)
            {
                cs.World.Apply(new SetCluster { Ship = ServerShipUpdate.FromModel(1, fighter, (uint)(t * 1000)), SectorId = 1 });
                cs.World.Apply(new SingleShipUpdate { OidTarget = 2, Ship = ServerShipUpdate.FromModel(2, carrier, (uint)(t * 1000)) });
                object?[] args = [cs, bot, (short)2, null, 0];
                Assert.True((bool)typeof(BotManager).GetMethod("TryCarrierApproach", System.Reflection.BindingFlags.Static | Fields)!.Invoke(null, args)!);
                fighter.Controls = (ControlData)args[3]!;
                fighter.StateM = (int)args[4]!;
                fighter.ExecuteMove(t, t + step);
                fighter.Position += fighter.Velocity * (float)step;
                carrier.Position += carrier.Velocity * (float)step;
                landed = (fighter.Position - carrier.Position).Length() <= (deck.Length + fighter.HullType.Length) * .5f && carrier.InGarage(fighter, 0f, bay);
            }
            // cap501's bay is on its back: while the carrier moves a ship cannot follow it sideways, and waits until it stops.
            if (!landed && !(carrierSpeed > 0 && deck.ModelName == "cap501")) failed.Add($"{deck.Name} ({deck.ModelName}): {(fighter.Position - carrier.Position).Length():F0} m away");
        }
        Assert.True(flown > 0 && failed.Count == 0, $"{flown} flown; " + string.Join("; ", failed));
    }

    /// <summary>It waits on the home side, out of reach, and goes further back when the fight stretches towards it.</summary>
    [Fact]
    public void CR1_a_carrier_stays_behind_the_fight()
    {
        Vector3 home = new(0, 0, 8000), at = new(300, 0, 500);
        var melee = new[] { new Vector3(400, 0, 0), new Vector3(-400, 100, 0), new Vector3(0, -100, 0) };
        var place = CarrierPolicy.Place(at, home, melee);
        Assert.InRange(place.Z, 2900, 3100);
        Vector3[] pursued = [.. melee, new Vector3(0, 0, 2400)];
        place = CarrierPolicy.Place(at, home, pursued);
        Assert.All(pursued, enemy => Assert.True((enemy - place).Length() >= CarrierPolicy.KeepAway - 1));
        Assert.True((CarrierPolicy.Place(at, null, melee) - at).Length() < (CarrierPolicy.Place(at * -1, null, melee) - at).Length());   // no way home: straight back
        Assert.True(float.IsFinite(CarrierPolicy.Place(Vector3.Zero, null, [Vector3.Zero]).Length()));
    }

    [Theory]
    [InlineData(true, 2500, 2500, true)]      // it has set off: from then on
    [InlineData(false, 300, 2500, true)]
    [InlineData(false, 900, 2500, false)]     // nobody about to land: it may aim and move
    [InlineData(true, 300, 700, false)]       // under attack
    public void CR1_a_carrier_keeps_steady_for_a_ship_that_lands(bool expected, float lander, float enemy, bool steady) =>
        Assert.Equal(steady, CarrierPolicy.Steady(expected, lander, enemy));

    /// <summary>The nearest friendly carrier; neither an enemy's nor one in the hangar.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void CR1_only_a_friendly_carrier_in_flight_counts()
    {
        Allegiance.TestInfra.Require.Artwork();
        var core = Catalog.RepresentativeCore();
        short deck = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmCarrier)).HullId;
        using var cs = Session();
        P1171bMap(cs.World);
        void Carrier(short id, short side, float x, short station = -1)
        {
            cs.World.Apply(new ExportShip { ShipId = id, SideId = side, HullId = deck, CharacterName = $"c{id}" });
            cs.World.Apply(new ShipStatusMessage { ShipId = id, HullId = deck, SectorId = 1, StationId = -1, ParentId = -1 });
            cs.World.Apply(new SingleShipUpdate { OidTarget = id, Ship = KillPose(id, 1, x) });
            if (station >= 0) cs.World.Apply(new ShipStatusMessage { ShipId = id, HullId = deck, SectorId = 1, StationId = station, ParentId = -1 });
        }
        var world = cs.World;
        var bot = Bot(cs);
        var trip = bot.GetType().GetField("Refill")!.GetValue(bot);
        (short? Id, double Seconds) Nearest()
        {
            var found = ((Allegiance.ClientCore.State.ShipEntity? Carrier, double Seconds))Call("NearestCarrier", Manager(bot), world, world.Ships[1], trip, 0d, 0d)!;
            return (found.Carrier?.ShipId, found.Seconds);
        }
        Carrier(2, 1, 500);
        Carrier(3, 0, 600, station: 7);
        Assert.Null(Nearest().Id);
        Carrier(4, 0, 1500);
        Carrier(5, 0, 900);
        Assert.Equal((short)5, Nearest().Id);
        Assert.InRange(Nearest().Seconds, 1, RefillPolicy.CarrierReach);
        cs.World.Apply(new ExportShip { ShipId = 6, SideId = 0, HullId = 15, CharacterName = "landing" });
        cs.World.Apply(new ShipStatusMessage { ShipId = 6, HullId = 15, SectorId = 1, StationId = -1, ParentId = -1 });
        cs.World.Apply(new SingleShipUpdate { OidTarget = 6, Ship = KillPose(6, 1, 1000) });
        Assert.Equal((short)4, Nearest().Id);        // somebody is landing on the nearest one
    }
}
