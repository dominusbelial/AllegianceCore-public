using System.Collections.Concurrent;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using MA041MovementProof;
using OS2BounceLab;

namespace Allegiance.Core.Tests;

/// <summary>OS2 — the client works out the own ship's bounce itself. What it may bounce off comes from the client's own
/// world, filled by wire messages; shapes and rules are the real ones.</summary>
public sealed class OS2OwnShipBounceTests
{
    private const short Sector = 5;
    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));
    private static readonly ConcurrentDictionary<string, CvhFile?> Files = new();
    private static CvhFile? Load(string model) => Files.GetOrAdd(model, m =>
        Path.Combine(TestArtRoot.Value, m + ".cvh") is var f && File.Exists(f) ? CvhReader.Parse(File.ReadAllText(f)) : null);

    private static DataHullTypeIGC Hull(Func<DataHullTypeIGC, bool> want) =>
        Core.Value.HullTypes.Values.OrderBy(h => h.HullId).First(h => want(h) && Load(h.ModelName) is not null);
    private static DataHullTypeIGC Fighter => Hull(h => h.Name.Contains("Scout") && !h.HasCapability(DataHullTypeIGC.HabmBoard));
    private static DataHullTypeIGC Boarder => Hull(h => h.HasCapability(DataHullTypeIGC.HabmBoard) && h.HasCapability(DataHullTypeIGC.HabmFighter));
    private static DataHullTypeIGC Pod => Hull(h => h.HasCapability(DataHullTypeIGC.HabmLifepod));
    private static DataHullTypeIGC Miner => Hull(h => h.HasCapability(DataHullTypeIGC.HabmMiner));
    private static DataHullTypeIGC Builder => Hull(h => h.HasCapability(DataHullTypeIGC.HabmBuilder));
    private static DataStationTypeIGC Garrison => Core.Value.StationTypes.Values.OrderBy(t => t.StationTypeId)
        .First(t => t.HasCapability(DataStationTypeIGC.SabmLand) && t.HasCapability(DataStationTypeIGC.SabmRestart) && Load(t.ModelName) is not null);

    /// <summary>A client world with what the server told it, and the own ship flying at the origin in it.</summary>
    private sealed class Client
    {
        public readonly ClientWorld World = new() { NowSeconds = () => 100 };
        public readonly OwnShipContacts Contacts = new();
        public CollisionShapes Shapes = new(Load);
        public ClientWorld.ContactKey Key;

        public Client(bool knowsItsSide = true)
        {
            World.Apply(new EnterGame());
            if (knowsItsSide) World.Apply(new ExportShip { ShipId = -1, SideId = 0, CharacterName = "Me" });
        }

        public void Station(DataStationTypeIGC type, short side, short sector = Sector) => World.Apply(ExportStation.FromStation(
            new DataStationIGC([0, 0, 0], [0, 0, 1], [1, 0, 0], [0, 0, 1, 0], sector, side, 7, type.StationTypeId, 240, 240, "Base")));
        public void Health(byte hull, byte shield) => World.Apply(new StationsUpdate { Entries = [new(7, hull, shield)] });
        public void Rock(short sector = Sector, short can = 0, float spin = 0) => World.Apply(ExportAsteroid.FromAsteroid(
            new DataAsteroidIGC(0, [0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 1, 0, spin], 0, 0, can, 9, 100, 200, RockModel, "", "", sector, "rock", 255)));

        /// <summary>Fly straight at the origin the way a frame does. True when the client bounced its ship.</summary>
        public bool Bounces(DataHullTypeIGC hull, Vector3 at, Vector3 velocity, Action? onTheWay = null, float seconds = 0)
        {
            Fill(hull);
            Shapes.Finish();
            var sim = Sim(hull, at, velocity);
            var plain = Sim(hull, at, velocity);
            sim.Contacts = Contacts;
            int frames = (int)((seconds > 0 ? seconds : 2 * at.Length() / velocity.Length()) * 60);
            for (int i = 0; i < frames; i++)
            {
                if (i == 3) onTheWay?.Invoke();
                Fill(hull);
                sim.Step(1 / 60f, default, ShipControlState.CoastButton);
                plain.Step(1 / 60f, default, ShipControlState.CoastButton);
                if (Contacts.TryTakeBounce(out _)) return true;
                Assert.Equal(plain.Position, sim.Position);       // not a bit different without a bounce
                Assert.Equal(plain.Velocity, sim.Velocity);
            }
            return false;
        }

        private void Fill(DataHullTypeIGC hull) =>
            World.FillOwnShipContacts(Contacts, ref Key, Sector, hull, Shapes, Core.Value.StationTypes, Core.Value.Constants.FloatConstants[5]);
    }

    private static string RockModel => "bgrnd03";

    private static OwnShipSimulator Sim(DataHullTypeIGC hull, Vector3 at, Vector3 velocity)
    {
        var sim = new OwnShipSimulator();
        sim.SetHull(ShipDeadReckoner.HullStats.FromHull(hull, 1, 1, 1, 1), 0f);
        var facing = new Orientation();
        facing.Set(velocity.Normalize());
        sim.Seed(at, velocity, facing, new float[3]);
        return sim;
    }

    private static readonly Orientation Facing = new Func<Orientation>(() => { var o = new Orientation(); o.Set(new(1, 0, 0), new(0, 0, 1)); return o; })();

    private static (Vector3 At, Vector3 Velocity) Door(DataStationTypeIGC type, DataHullTypeIGC hull)
    {
        var door = HullLandingBay.ReconstructStation(Load(type.ModelName)!, type.Radius).LandSlots[0].Planes[0];
        var outward = door.Direction * Facing;
        return (door.Position * Facing + outward * (type.Radius + hull.Length), outward * -60f);
    }

    private static (Vector3 At, Vector3 Velocity) Wall(DataStationTypeIGC type, DataHullTypeIGC hull)
    {
        var doors = HullLandingBay.ReconstructStation(Load(type.ModelName)!, type.Radius).LandSlots.Select(s => s.Planes[0].Direction * Facing).ToArray();
        int[] r = [-1, 0, 1];
        var from = (from x in r from y in r from z in r where x != 0 || y != 0 || z != 0 select new Vector3(x, y, z).Normalize()).MinBy(d => doors.Max(o => d * o));
        return (from * (type.Radius + hull.Length), from * -60f);
    }

    private static readonly (Vector3 At, Vector3 Velocity) AtRock = (new(400, 3, 2), new(-60, 0, 0));

    // ── what is solid ────────────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(0, false, true)]        // the own base away from its doors
    [InlineData(1, false, true)]
    [InlineData(0, true, false)]        // its door: the server docks the ship
    [InlineData(1, true, true)]         // an enemy's door is a wall
    public void Stations(short side, bool door, bool bounces)
    {
        Require.Artwork();
        var client = new Client();
        client.Station(Garrison, side);
        client.Health(240, 240);
        var (at, velocity) = door ? Door(Garrison, Fighter) : Wall(Garrison, Fighter);
        Assert.Equal(bounces, client.Bounces(Fighter, at, velocity));
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(240, true)]
    [InlineData(0, false)]              // shields down: it boards
    [InlineData(-1, false)]             // the client has not heard: in doubt no wall
    public void A_boarding_ship_at_an_enemy_door(int shield, bool bounces)
    {
        Require.Artwork();
        var client = new Client();
        client.Station(Garrison, 1);
        if (shield >= 0) client.Health(240, (byte)shield);
        var (at, velocity) = Door(Garrison, Boarder);
        Assert.Equal(bounces, client.Bounces(Boarder, at, velocity));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_lifepod_is_taken_in_by_its_own_rescue_station_and_bounces_off_an_enemy()
    {
        Require.Artwork();
        // One that rescues pods but has no bay for this one.
        var station = Core.Value.StationTypes.Values.OrderBy(t => t.StationTypeId).FirstOrDefault(t => Load(t.ModelName) is not null
            && t.HasCapability(DataStationTypeIGC.SabmRescue) && !t.HasCapability(Station.LandingAbility(Pod)));
        Skip.If(station.ModelName is null, "every rescue station of this core also lands pods");
        foreach (short side in new short[] { 0, 1 })
        {
            var client = new Client();
            client.Station(station, side);
            client.Health(240, 240);
            Assert.Equal(side == 1, client.Bounces(Pod, new(station.Radius + 60, 0, 0), new(-60, 0, 0)));
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_station_that_is_gone_unknown_elsewhere_or_dead_is_no_wall()
    {
        Require.Artwork();
        var (at, velocity) = Wall(Garrison, Fighter);

        Assert.False(new Client().Bounces(Fighter, at, velocity));                              // never told
        var elsewhere = new Client(); elsewhere.Station(Garrison, 1, sector: 6);
        Assert.False(elsewhere.Bounces(Fighter, at, velocity));
        var dead = new Client(); dead.Station(Garrison, 1); dead.Health(0, 0);
        Assert.False(dead.Bounces(Fighter, at, velocity));
        var destroyed = new Client(); destroyed.Station(Garrison, 1);
        Assert.False(destroyed.Bounces(Fighter, at, velocity, onTheWay: () => destroyed.World.Apply(new StationDestroyed { StationId = 7, Launcher = -1 })));
        var noSide = new Client(knowsItsSide: false); noSide.Station(Garrison, 0);
        Assert.False(noSide.Bounces(Fighter, at, velocity));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_rock_is_solid_until_it_is_gone_or_being_built_on()
    {
        Require.Artwork();
        var (at, velocity) = AtRock;
        var rock = new Client(); rock.Rock(spin: 0.1f);
        Assert.True(rock.Bounces(Fighter, at, velocity));

        Assert.False(new Client().Bounces(Fighter, at, velocity));
        var elsewhere = new Client(); elsewhere.Rock(sector: 6);
        Assert.False(elsewhere.Bounces(Fighter, at, velocity));
        foreach (bool explodes in new[] { true, false })
        {
            var gone = new Client(); gone.Rock();
            Assert.False(gone.Bounces(Fighter, at, velocity, onTheWay: () =>
                gone.World.Apply(new AsteroidDestroyed { ClusterId = Sector, AsteroidId = 9, ExplodeF = explodes })));
        }
        var building = new Client(); building.Rock();
        Assert.False(building.Bounces(Fighter, at, velocity, onTheWay: () =>
            building.World.Apply(new ExportBuildingEffect { Effect = new DataBuildingEffectExport { AsteroidId = 9, ClusterId = Sector } })));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Miners_and_builders_reach_the_rock_they_work_at()
    {
        Require.Artwork();
        var (at, velocity) = AtRock;
        foreach (var (hull, can, bounces) in new[] { (Miner, Asteroid.CapMineHe3, false), (Miner, (short)0, true), (Builder, (short)0, false) })
        {
            var client = new Client(); client.Rock(can: can);
            Assert.Equal(bounces, client.Bounces(hull, at, velocity));
        }
    }

    // ── without shapes, and far from everything ──────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Without_shapes_it_flies_as_before()
    {
        Require.Artwork();
        var (at, velocity) = AtRock;
        var client = new Client { Shapes = new(_ => null) }; client.Rock(); client.Station(Garrison, 1);
        Assert.False(client.Bounces(Fighter, at, velocity));
        var broken = new Client { Shapes = new(_ => throw new InvalidDataException("bad file")) }; broken.Rock();
        Assert.False(broken.Bounces(Fighter, at, velocity));
        var noShip = new Client { Shapes = new(m => m == Fighter.ModelName ? null : Load(m)) }; noShip.Rock();
        Assert.False(noShip.Bounces(Fighter, at, velocity));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Away_from_everything_every_number_is_the_same()
    {
        Require.Artwork();
        var client = new Client(); client.Rock(spin: .2f); client.Station(Garrison, 1);
        client.Bounces(Fighter, new(9000, 0, 0), new(0, 60, 0), seconds: .1f);
        var (with, plain) = (Sim(Fighter, new(3000, 0, 0), new(0, 60, 0)), Sim(Fighter, new(3000, 0, 0), new(0, 60, 0)));
        with.Contacts = client.Contacts;
        for (int i = 0; i < 6000; i++)
        {
            // Turns, boosts, side thrust; it stays outside of 1,500 m.
            var controls = new ControlData(MathF.Sin(i * .01f) * .4f, .2f, MathF.Cos(i * .013f), .8f);
            int state = i % 500 < 100 ? ShipControlState.AfterburnerButton : i % 700 < 60 ? ShipControlState.LeftButton : 0;
            with.Step(1 / 60f, controls, state);
            plain.Step(1 / 60f, controls, state);
            Assert.True(plain.Position.Length() > 1500 || plain.Position == with.Position);
            Assert.Equal((plain.Position, plain.Velocity, plain.Orientation.GetForward(), plain.Orientation.GetUp()),
                (with.Position, with.Velocity, with.Orientation.GetForward(), with.Orientation.GetUp()));
        }
    }

    // ── the bounce itself ────────────────────────────────────────────────────

    /// <summary>Two walls at once: both contacts of one step count, each at its own moment, and none is passed.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Two_contacts_in_one_step()
    {
        Require.Artwork();
        var contacts = new OwnShipContacts();
        contacts.SetShip(Fighter, Load(Fighter.ModelName));
        // A slot a little wider than the ship, crossed fast enough to meet both sides in one long step.
        foreach (var (id, y) in new[] { ((short)1, 230f), ((short)2, -230f) })
            contacts.AddRock(new DataAsteroidIGC(0, [0, y, 0], [0, 1, 0], [0, 0, 1], [0, 1, 0, 0], 0, 0, 0, id, 100, 200, RockModel, "", "", Sector, "rock", 255), Load(RockModel), 0);
        contacts.Commit(0);
        var sim = Sim(Fighter, new(0, 0, 0), new(0, 800, 1));
        sim.Contacts = contacts;
        sim.Step(1f, default, ShipControlState.CoastButton);
        var bodies = new List<short>();
        while (contacts.TryTakeBounce(out var bounce)) bodies.Add(bounce.BodyId);
        Assert.Equal([1, 2], bodies.Take(2));
        Assert.InRange(sim.Position.Y, -230f, 230f);
    }

    /// <summary>After the ship is put somewhere by the server — launch, ripcord, aleph, a correction — inside a hull or
    /// not, the first touch counts again, and a ship on its way out is let out.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Launches_leave_the_station_without_a_bounce()
    {
        Require.Artwork();
        int launches = 0;
        foreach (var type in Core.Value.StationTypes.Values.Where(t => t.HasCapability(DataStationTypeIGC.SabmLand) && Load(t.ModelName) is not null).GroupBy(t => t.ModelName).Select(g => g.First()))
        {
            foreach (var slot in HullLandingBay.ReconstructStation(Load(type.ModelName)!, type.Radius).LaunchSlots)
            {
                var client = new Client();
                client.Station(type, 0);
                var forward = slot.Direction * Facing;
                float speed = Core.Value.Constants.FloatConstants[4];
                // Station.Launch without its jitter.
                Assert.False(client.Bounces(Fighter, slot.Position * Facing + forward * (Fighter.Length * .5f + speed * .5f + 5), forward * speed, seconds: 6), type.Name);
                launches++;
            }
        }
        Assert.True(launches > 50);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_ship_put_inside_a_hull_gets_out_like_on_the_server()
    {
        Require.Artwork();
        foreach (float depth in new[] { 0f, 50f, 100f, 180f })
        {
            using var lab = new BounceLab();
            var rock = lab.AddRock(RockModel, new(0, 0, 0), 200);
            var pilot = lab.Add("in", new(depth, 5, 0), new(1, 0, 0), 40, Fighter with { HitPoints = 1_000_000 }, up: new(.06), down: new(.06));
            lab.Seat();
            lab.Run(12);
            Assert.True((pilot.Ship.Position - pilot.Sim.Position).Length() < 2f, $"{depth}: {pilot.Ship.Position} {pilot.Sim.Position}");
            Assert.True(pilot.Sim.Position.Length() > 200, $"{depth}: still inside at {pilot.Sim.Position}");
        }
    }

    // ── one noise for each bounce ────────────────────────────────────────────

    [Fact]
    public void One_noise_for_each_bounce()
    {
        var here = new Vector3(100, 0, 0);
        var feedback = new BounceFeedback();
        Assert.True(feedback.Predicted(here, 10));                       // at the contact
        Assert.False(feedback.FromServer(here + new Vector3(8, 0, 0), 10.3));
        Assert.True(feedback.FromServer(here, 20));                      // the client missed this one
        Assert.True(feedback.Predicted(here, 30));
        Assert.True(feedback.FromServer(new(900, 0, 0), 30.2));          // another wall

        feedback = new();                                                // no delay: the server is a tick early
        Assert.True(feedback.FromServer(here, 10));
        Assert.False(feedback.Predicted(here, 10.05));
        Assert.True(feedback.Predicted(here, 12));                       // the next one is heard

        feedback = new();                                                // jammed: in every frame a bounce
        int heard = 0;
        for (int i = 0; i < 120; i++) if (feedback.Predicted(here, 10 + i / 60.0)) heard++;
        Assert.InRange(heard, 10, 21);
    }
}

/// <summary>OS2 — client and server together, on a line with delay and loss.</summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class OS2BounceAgreementTests
{
    private static DataStationTypeIGC Garrison(BounceLab lab) => lab.Lab.Mission.Core.StationTypes.Values.OrderBy(t => t.StationTypeId)
        .First(t => t.HasCapability(DataStationTypeIGC.SabmLand) && t.HasCapability(DataStationTypeIGC.SabmRestart) && lab.Shape(t.ModelName) is not null);
    private static string Rock(BounceLab lab) => "bgrnd03";

    private static BounceLab Fly(double oneWay, double loss, bool predict = true, bool queue = false)
    {
        var lab = new BounceLab(queue) { Predict = predict };
        int n = 0;
        foreach (float speed in new[] { 30f, 120f, 250f })
            for (int kind = 0; kind < 3; kind++)
            {
                var at = lab.Place(n, 4000);
                float radius = 200;
                var from = new Vector3(1, 0, 0);
                object target;
                if (kind == 2) target = lab.AddRock(Rock(lab), at, 200, .1f);
                else
                {
                    var st = lab.AddStation(Garrison(lab), at, (short)kind);
                    var doors = HullLandingBay.ReconstructStation(lab.Shape(st.Type.ModelName)!, st.Type.Radius).LandSlots.Select(s => s.Planes[0].Direction * st.Orientation).ToArray();
                    int[] r = [-1, 0, 1];
                    from = (from x in r from y in r from z in r where x != 0 || y != 0 || z != 0 select new Vector3(x, y, z).Normalize()).MinBy(d => doors.Max(o => d * o));
                    (target, radius) = (st, st.Radius);
                }
                var hull = lab.Lab.Fighter with { Speed = speed };
                lab.Add($"{speed} {kind}", at + from * (radius + hull.Length + speed * (.5f + n * .023f)), -from, speed, hull,
                    up: new(oneWay, 0, loss, 10 + n), down: new(oneWay, 0, loss, 90 + n)).Target = target;
                n++;
            }
        lab.Seat();
        lab.Run(5);
        return lab;
    }

    /// <summary>The client turns back at the wall, the server agrees, and nothing is corrected.</summary>
    [SkippableTheory]
    [InlineData(0, 0, false)]
    [InlineData(.06, 0, false)]
    [InlineData(.06, 0, true)]
    [InlineData(.15, .05, false)]
    public void A_bounce_needs_no_correction(double oneWay, double loss, bool queue)
    {
        Require.Artwork();
        using var lab = Fly(oneWay, loss, queue: queue);
        Assert.All(lab.Pilots, p =>
        {
            Assert.True(p.Predicted >= 1, p.Seat.Name);
            Assert.True(p.ServerBounces <= p.Predicted, $"{p.Seat.Name}: server {p.ServerBounces}, client {p.Predicted}");
            Assert.Equal(p.Predicted, p.Sounds);
            Assert.Equal(0, p.Corrections);
            Assert.True(p.TurnedBack - p.FirstTouch < 0.03, $"{p.Seat.Name}: {p.TurnedBack - p.FirstTouch}");
            Assert.True(p.Deepest < 1f, $"{p.Seat.Name}: {p.Deepest}");
        });
    }

    /// <summary>The control: the same flights without the prediction are corrected, so the lab does see it.</summary>
    [SkippableFact]
    public void Without_the_prediction_the_same_flights_are_corrected()
    {
        Require.Artwork();
        using var lab = Fly(.06, 0, predict: false);
        Assert.All(lab.Pilots, p => Assert.True(p.Corrections > 0 && p.Deepest > 15f, $"{p.Seat.Name}: {p.Corrections} {p.Deepest}"));
    }

    /// <summary>A pose sent before the bounce and heard after it must not put the ship into the wall again.</summary>
    [Fact]
    public void A_pose_from_before_the_bounce_is_told_apart()
    {
        var ship = new Ship(1, default, Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 0 };
        var (into, away) = (new Vector3(-50, 0, 0), new Vector3(40, 0, 0));
        Assert.False(ship.PredatesBounce(9.9, into));                    // never bounced
        ship.LastStaticBounce = (10, new(1, 0, 0));
        Assert.True(ship.PredatesBounce(9.9, into));
        Assert.True(ship.PredatesBounce(10.05, into));
        Assert.False(ship.PredatesBounce(9.9, away));                    // the client bounced earlier than the server
        Assert.False(ship.PredatesBounce(10.2, into));                   // back at the wall: a new touch
    }

    /// <summary>Straight at the door of every station shape: as many land as before (all), none is bounced or corrected.</summary>
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(.06)]
    [InlineData(.12)]
    public void Every_straight_docking_approach_lands(double oneWay)
    {
        Require.Artwork();
        using var lab = new BounceLab();
        int n = 0;
        foreach (var type in lab.Lab.Mission.Core.StationTypes.Values.Where(t => t.HasCapability(DataStationTypeIGC.SabmLand) && lab.Shape(t.ModelName) is not null)
                     .GroupBy(t => t.ModelName).Select(g => g.MinBy(t => t.StationTypeId)))
            foreach (var slot in HullLandingBay.ReconstructStation(lab.Shape(type.ModelName)!, type.Radius).LandSlots)
            {
                float speed = new[] { 60f, 120f, 250f }[n % 3];
                var at = lab.Place(n++, 5000);
                var st = lab.AddStation(type, at);
                var outward = (slot.Planes[0].Direction * st.Orientation).Normalize();
                var hull = lab.Lab.Fighter with { Speed = speed };
                lab.Add($"{type.ModelName} {n}", at + slot.Planes[0].Position * st.Orientation + outward * (st.Radius + hull.Length), -outward, speed, hull,
                    up: new(oneWay), down: new(oneWay));
            }
        lab.Seat();
        lab.Run(20);
        Assert.All(lab.Pilots, p => Assert.True(!double.IsNaN(p.DockedAt) && p.Predicted == 0 && p.Corrections == 0,
            $"{p.Seat.Name}: docked {p.DockedAt}, bounces {p.Predicted}, corrections {p.Corrections}"));
    }
}

/// <summary>OS2 — a step allocates nothing, in the open and against the wall.</summary>
[Collection(AllocationMeasurementCollection.Name)]
[Trait("Requires", "Artwork")]
public sealed class OS2OwnShipAllocationTests
{
    [SkippableFact]
    public void A_step_allocates_nothing()
    {
        Require.Artwork();
        CvhFile Load(string m) => CvhReader.Parse(File.ReadAllText(Path.Combine(TestArtRoot.Value, m + ".cvh")));
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc")));
        var hull = core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.Name.Contains("Scout"));
        var contacts = new OwnShipContacts();
        contacts.SetShip(hull, Load(hull.ModelName));
        var rock = Load("bgrnd03");
        for (short i = 0; i < 100; i++)
            contacts.AddRock(new DataAsteroidIGC(0, [i * 1000, 0, 0], [0, 1, 0], [0, 0, 1], [0, 1, 0, .1f], 0, 0, 0, i, 100, 200, "bgrnd03", "", "", 1, "rock", 255), rock, 0);
        contacts.Commit(0);
        var sim = new OwnShipSimulator { Contacts = contacts };
        sim.SetHull(ShipDeadReckoner.HullStats.FromHull(hull, 1, 1, 1, 1), 0f);
        var facing = new Orientation(); facing.Set(new(0, -1, 0), new(0, 0, 1));
        var still = new float[3];
        int bounces = 0;
        void Fly()
        {
            for (int i = 0; i < 2000; i++)
            {
                if (i % 200 == 0) sim.Seed(new(0, 260, 0), new(0, -60, 0), facing, still);
                sim.Step(1 / 60f, new(0, 0, 0, 1f), 0);
                while (contacts.TryTakeBounce(out _)) bounces++;
            }
        }
        for (int i = 0; i < 50; i++) Fly();                              // compiled for good
        bounces = 0;
        long bytes;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Fly();
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.True(bounces >= 10);
        Assert.Equal(0, bytes);
    }
}
