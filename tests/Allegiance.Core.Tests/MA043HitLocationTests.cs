using System.Reflection;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Allegiance.Tools.P928;
using RsOracle.State;
using CollisionEvent = Allegiance.Core.Collision.CollisionEvent;

namespace Allegiance.Core.Tests;

/// <summary>MA043 — the developer hit log: which convex part a hit touched, where, and what took the
/// damage. It observes; the last tests here prove it changes nothing.</summary>
[Collection("LiveNetwork")]
public sealed class MA043HitLocationTests
{
    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));

    private static CvhHull Box(Vector3 lo, Vector3 hi)
    {
        var vertices = Enumerable.Range(0, 8).Select(i => new CvhVertex(
            new((i & 1) != 0 ? hi.X : lo.X, (i & 2) != 0 ? hi.Y : lo.Y, (i & 4) != 0 ? hi.Z : lo.Z),
            [i ^ 1, i ^ 2, i ^ 4])).ToArray();
        return new() { Center = (lo + hi) * 0.5f, VertexCount = 8, AdjacencyCount = 24, Vertices = vertices };
    }

    /// <summary>A test ship of radius 10: part 0 is the -X wing, part 1 the long body, part 2 the
    /// +X wing. Wings reach z = ±2, the body z = ±10. A file holds x with the opposite sign
    /// (P1171), so the boxes below name the other side.</summary>
    private static readonly CvhFile Winged = new()
    {
        Radius = 10f, EllipseEquation = new(10f, 10f, 10f), EllipseRadiusMultiplier = 10f, Frames = [],
        Hulls =
        [
            Box(new(2f, -1f, -2f), new(10f, 1f, 2f)),
            Box(new(-2f, -2f, -10f), new(2f, 2f, 10f)),
            Box(new(-10f, -1f, -2f), new(-2f, 1f, 2f)),
        ],
    };

    private sealed class Site : IIgcSite
    {
        public Action<Ship>? Killed;
        public void KillShipEvent(double now, IShipIgc ship, IModelIgc? launcher, float amount, Vector3 p1, Vector3 p2) => Killed?.Invoke((Ship)ship);
    }

    private sealed class Field
    {
        public readonly List<HitLocation> Hits = [];
        public readonly Site Site = new();
        public readonly Mission Mission;
        public readonly Sector Sector;
        public readonly Ship Attacker, Target;

        public Field(bool shielded = false, bool hulls = true, Orientation? facing = null, bool log = true)
        {
            var core = Core.Value;
            short civ = core.Civilizations.Keys.Min();
            var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc"))).Clusters[0];
            Mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], Site);
            Mission.Stage = MissionStage.Started;
            if (log) Mission.HitLocations = new(Hits.Add);
            Sector = Mission.Sectors[0];
            Sector.CollisionHulls = new(_ => hulls ? Winged : null);
            // Length 20 makes the collision scale 1, so file and ship coordinates agree.
            var hull = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter)
                && !h.HasCapability(DataHullTypeIGC.HabmLifepod)) with   // a pod takes no collision damage
                 { Length = 20f, HitPoints = 1000 };
            Attacker = new Ship(101, hull, new Vector3(0f, 3000f, 0f), Vector3.Zero, Orientation.Identity) { SideId = 0 };
            Target = new Ship(102, hull, Vector3.Zero, Vector3.Zero, facing ?? Orientation.Identity) { SideId = 1 };
            Mission.PlaceShip(Attacker, Sector);
            Mission.PlaceShip(Target, Sector);
            if (shielded)
            {
                var part = core.PartTypes.Values.First(p => p.EquipmentType == EquipmentType.Shield && ((DataPartTypeIGC.Shield)p.Type).MaxStrength > 0f);
                Assert.NotNull(Target.MountPart(part, 1, 0, 255));
            }
        }

        private short _id = 200;

        public void Shoot(Vector3 from, Vector3 direction, float power = 50f)
        {
            var type = Core.Value.ProjectileTypes.Values.First(p => p.BlastPower == 0f && p.Power > 0f)
                with { Power = power, Lifespan = 5f, Radius = 0.1f };
            Sector.Add(new Projectile(_id++, Sector, type, from, direction * 200f, direction, Sector.LastUpdate, Attacker));
            Step(6);
        }

        public void Step(int ticks) { for (int i = 0; i < ticks; i++) Sector.Update(Sector.LastUpdate + 0.05); }
    }

    private static void Near(Vector3 expected, Vector3? actual, float tolerance = 0.25f)
        => Assert.True(actual is { } a && (a - expected).Length() <= tolerance, $"expected {expected}, got {actual}");

    // ── geometry ─────────────────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(-6f, 0, -2f)]
    [InlineData(0f, 1, -10f)]
    [InlineData(6f, 2, -2f)]
    public void A_round_names_the_part_it_touched_and_the_point(float x, int part, float surfaceZ)
    {
        Require.Artwork();
        var f = new Field();
        f.Shoot(new(x, 0f, -20f), new(0f, 0f, 1f));
        var hit = Assert.Single(f.Hits);
        Assert.Equal((HitPlace.Part, part, HitKind.Gun), (hit.Place, hit.Part, hit.Source.Kind));
        Near(new(x, 0f, surfaceZ), hit.Point);
        Assert.Same(f.Target, hit.Victim);
        Assert.Same(f.Attacker, hit.Attacker);
        Assert.True(hit.HullDamage > 0f && hit.ShieldDamage == 0f && !hit.Killed);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_point_is_in_the_ships_own_frame_when_the_ship_is_turned()
    {
        Require.Artwork();
        var facing = Orientation.Identity;
        facing.Set(new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f));           // forward is -Z in the ship's frame
        var f = new Field(facing: facing);
        Vector3 wing = new Vector3(6f, 0f, 0f) * facing, nose = facing.GetForward();
        f.Shoot(wing + nose * 20f, -nose);
        var hit = Assert.Single(f.Hits);
        Assert.Equal((HitPlace.Part, 2), (hit.Place, hit.Part));
        Near(new(6f, 0f, -2f), hit.Point);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_missile_names_the_part_too()
    {
        Require.Artwork();
        var f = new Field();
        var type = Core.Value.MissileTypes.Values.First(m => m.Power > 0f && !m.HasWarpBombCapability)
            with { Power = 50f, BlastPower = 0f, Lifespan = 5f, ReadyTime = 0f };
        f.Sector.Add(new Missile(104, f.Sector, type, new Vector3(-6f, 0f, -20f), new Vector3(0f, 0f, 200f),
            new Vector3(0f, 0f, 1f), f.Sector.LastUpdate, f.Attacker));
        f.Step(6);
        var hit = Assert.Single(f.Hits);
        Assert.Equal((HitPlace.Part, 0, HitKind.Missile), (hit.Place, hit.Part, hit.Source.Kind));
        Near(new(-6f, 0f, -2f), hit.Point, 2f);                                  // a missile has a real radius
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_ship_without_a_collision_file_is_one_whole()
    {
        Require.Artwork();
        var f = new Field(hulls: false);
        f.Shoot(new(0f, 0f, -20f), new(0f, 0f, 1f));
        var hit = Assert.Single(f.Hits);
        Assert.Equal((HitPlace.Whole, -1), (hit.Place, hit.Part));
        Near(new(0f, 0f, -10f), hit.Point, 0.5f);
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("asteroid")]
    [InlineData("station")]
    [InlineData("ship")]
    public void A_collision_names_the_part_and_what_it_hit(string against)
    {
        Require.Artwork();
        var f = new Field();
        switch (against)
        {
            case "asteroid":
                f.Mission.PlaceAsteroid(new(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with
                    { AsteroidId = 300, ClusterId = f.Sector.Id, Position = [6f, 0f, -22f], Radius = 10, HitPoints = 30000 }), f.Sector);
                f.Sector.CollisionHulls = new(name => name == f.Target.HullType.ModelName ? Winged : null);
                break;
            case "station":
                var type = Core.Value.StationTypes.Values.First(t => t.MaxArmorHitPoints > 0f && !t.HasCapability(DataStationTypeIGC.SabmPedestal));
                var station = new Station(DataStationIGC.Decode(new byte[DataStationIGC.Size]) with
                    { StationId = 300, ClusterId = f.Sector.Id, SideId = 0 }, type);
                station.Data.Position[0] = 6f; station.Data.Position[2] = -station.Radius - 12f;
                f.Mission.PlaceStation(station, f.Sector);
                f.Sector.CollisionHulls = new(name => name == f.Target.HullType.ModelName ? Winged : null);
                break;
            default:
                // Bodies crossed side by side: its +X wing tip meets the target's +X wing.
                f.Mission.PlaceShip(new Ship(300, f.Target.HullType, new Vector3(12.5f, 0f, -24f), new Vector3(0f, 0f, 90f), Orientation.Identity)
                    { SideId = 0 }, f.Sector);
                break;
        }
        if (against != "ship") f.Target.Velocity = new Vector3(0f, 0f, -90f);
        for (int i = 0; i < 40 && f.Hits.Count == 0; i++) f.Step(1);
        var hit = f.Hits.First(h => h.Victim == f.Target);
        Assert.Equal((HitKind.Collision, against), (hit.Source.Kind, hit.Against));
        Assert.Equal(HitPlace.Part, hit.Place);
        if (against == "asteroid") Assert.Contains(hit.Part, new[] { 1, 2 });      // the body's front edge reaches first
        if (against == "ship")
        {
            Assert.Equal(2, hit.Part);
            var other = f.Hits.First(h => h.Victim.Id == 300);
            Assert.Equal(0, other.Part);                                          // each ship logs its own part
            Assert.InRange(hit.Point!.Value.X, 2f, 10.1f);
            Assert.InRange(other.Point!.Value.X, -10.1f, -2f);
        }
    }

    // ── shield, blast and the paths without a place ──────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(1f, 5f, "shield", false)]      // held
    [InlineData(1f, 5000f, "shield", true)]    // broke, and the rest reached the hull in the same step
    [InlineData(0.05f, 5f, "part", true)]      // already down: absorbs nothing
    public void A_raised_shield_is_never_a_part(float shieldBefore, float power, string place, bool hullHurt)
    {
        Require.Artwork();
        var f = new Field(shielded: true);
        f.Target.SetShieldFraction(shieldBefore);
        f.Shoot(new(6f, 0f, -20f), new(0f, 0f, 1f), power);
        var hit = f.Hits[0];
        Assert.Equal(place, hit.Place.ToString().ToLowerInvariant());
        Assert.Equal(place == "part" ? 2 : -1, hit.Part);
        Assert.Equal(place == "part", hit.Point is not null);
        Assert.Equal(place == "shield", hit.ShieldDamage > 0f);
        Assert.Equal(hullHurt, hit.HullDamage > 0f);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Blast_mine_and_sector_edge_have_no_part()
    {
        Require.Artwork();
        var f = new Field();
        byte type = Core.Value.MissileTypes.Values.First(m => m.Power > 0f).DamageType;
        f.Sector.ResolveExplosion(new Explosion(type, 20f, 200f, f.Sector.LastUpdate, new(40f, 0f, 0f), f.Attacker), f.Sector.LastUpdate);
        Assert.Equal((HitPlace.Blast, HitKind.Blast), (f.Hits.Last().Place, f.Hits.Last().Source.Kind));

        f.Target.Velocity = new Vector3(0f, 0f, 60f);
        var mine = Core.Value.MineTypes.Values.First(m => m.MineRadius > 0f && m.Power > 0f);
        f.Sector.Add(new Mine(105, f.Sector, mine, Vector3.Zero, f.Sector.LastUpdate - 10, f.Attacker));
        f.Step(1);
        Assert.Contains(f.Hits, h => h.Source.Kind == HitKind.Mine && h.Place == HitPlace.None);

        f.Hits.Clear();
        f.Target.Position = new Vector3(1e6f, 0f, 0f);
        f.Step(1);
        Assert.Contains(f.Hits, h => h is { Source.Kind: HitKind.OutOfBounds, Place: HitPlace.None, HullDamage: > 0f });
        Assert.All(f.Hits, h => Assert.True(h.Part == -1 && h.Point is null));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Repair_and_suppressed_friendly_fire_are_not_hits_and_leave_no_stale_contact()
    {
        Require.Artwork();
        var f = new Field();
        byte type = Core.Value.ProjectileTypes.Values.First(p => p.Power > 0f).DamageType;
        f.Target.ReceiveDamage(type, -10f, f.Sector.LastUpdate, Vector3.Zero, Vector3.Zero, f.Attacker);
        Assert.Empty(f.Hits);
        f.Shoot(new(6f, 0f, -20f), new(0f, 0f, 1f));
        f.Target.ReceiveDamage(type, 10f, f.Sector.LastUpdate, Vector3.Zero, Vector3.Zero, f.Attacker);
        Assert.Equal([HitPlace.Part, HitPlace.None], f.Hits.Select(h => h.Place));   // the second had no contact
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_killing_hit_is_logged_with_the_hull_that_died()
    {
        Require.Artwork();
        var f = new Field();
        f.Shoot(new(6f, 0f, -20f), new(0f, 0f, 1f), 1e6f);
        var hit = Assert.Single(f.Hits);
        Assert.True(hit.Killed);
        Assert.InRange(hit.HullDamage, 1f, 100000f);                               // capped at what the hull had left
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_round_that_reaches_the_pod_through_the_lost_ship_has_no_part()
    {
        Require.Artwork();
        var f = new Field();
        var pod = Core.Value.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmLifepod) && h.ModelName != f.Target.HullType.ModelName);
        var podBody = new CvhFile { Radius = 10f, EllipseEquation = new(10f, 10f, 10f), EllipseRadiusMultiplier = 10f, Frames = [], Hulls = [Winged.Hulls[1]] };
        f.Sector.CollisionHulls = new(name => name == pod.ModelName ? podBody : Winged);
        f.Site.Killed = ship => { ship.ChangeHull(pod); ship.SetFraction(1f); };       // the server's eject, in short
        var type = Core.Value.ProjectileTypes.Values.First(p => p.BlastPower == 0f && p.Power > 0f) with { Power = 1e6f, Lifespan = 5f, Radius = 0.1f };
        for (short i = 0; i < 2; i++)                                                  // two rounds, one step
            f.Sector.Add(new Projectile((short)(210 + i), f.Sector, type, new Vector3(6f, 0f, -16f - 0.5f * i), new Vector3(0f, 0f, 200f),
                new Vector3(0f, 0f, 1f), f.Sector.LastUpdate, f.Attacker));
        f.Step(6);
        Assert.Equal(2, f.Hits.Count);
        Assert.Equal(f.Hits[0].Time, f.Hits[1].Time, 3);
        Assert.Equal((HitPlace.Part, 2, true), (f.Hits[0].Place, f.Hits[0].Part, f.Hits[0].Killed));
        Assert.Equal((HitPlace.None, -1, null), (f.Hits[1].Place, f.Hits[1].Part, f.Hits[1].Point));
    }

    // ── file and option ──────────────────────────────────────────────────────

    [Fact]
    public void The_option_is_off_by_default_and_reads_from_server_json()
    {
        Assert.Null(new ServerConfig().HitLocationLog);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{\"hitLocationLog\":\"logs/hits.jsonl\"}");
            Assert.Equal("logs/hits.jsonl", ServerConfigLoader.Load(path, []).HitLocationLog);
        }
        finally { File.Delete(path); }
        Assert.Null(HitLocationLog.Open(null, () => 0));
        Assert.Null(HitLocationLog.Open(" ", () => 0));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void One_json_line_per_hit_reaches_the_file()
    {
        Require.Artwork();
        string path = Path.Combine(Path.GetTempPath(), $"ma043-{Guid.NewGuid():N}", "hits.jsonl");
        try
        {
            var f = new Field(log: false);
            using (var log = HitLocationLog.Open(path, () => 77)!)
            {
                f.Mission.HitLocations = log.Recorder();
                f.Shoot(new(6f, 0f, -20f), new(0f, 0f, 1f));
                f.Shoot(new(0f, 0f, -20f), new(0f, 0f, 1f));
            }
            var lines = File.ReadAllLines(path).Select(l => JsonDocument.Parse(l).RootElement).ToArray();
            Assert.Equal(2, lines.Length);
            Assert.Equal([2, 1], lines.Select(l => l.GetProperty("part").GetInt32()));
            var first = lines[0];
            Assert.Equal(77, first.GetProperty("tick").GetInt64());
            Assert.Equal(f.Target.HullType.Name, first.GetProperty("hull").GetString());
            Assert.Equal(("gun", "part", "hull"), (first.GetProperty("source").GetString(), first.GetProperty("place").GetString(), first.GetProperty("took").GetString()));
            Assert.Equal((3, 3), (first.GetProperty("parts").GetInt32(), first.GetProperty("at").GetArrayLength()));
        }
        finally { if (Directory.Exists(Path.GetDirectoryName(path))) Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    // ── nothing changes ──────────────────────────────────────────────────────

    private delegate void Note(Ship ship, in CollisionEvent ev, string? against);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Off_allocates_nothing_in_the_hit_path()
    {
        Require.Artwork();
        var f = new Field(log: false);
        var note = typeof(Sector).GetMethod("NoteHitContact", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Note>();
        var ev = new CollisionEvent(new Collider(f.Target, Vector3.Zero, Vector3.Zero, Orientation.Identity, Winged, 10f, false),
            new Collider(null, new(6f, 0f, -2f), Vector3.Zero, Orientation.Identity, null, 0.1f, false), 0f, 2, HitShape.Sphere);
        byte type = Core.Value.ProjectileTypes.Values.First(p => p.Power > 0f).DamageType;
        long Measure()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                note(f.Target, ev, null);
                f.Target.ReceiveDamage(type, 0.0001f, 1.0, Vector3.Zero, Vector3.Zero, null);
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Measure();                                                                 // warm up
        long allocated;
        using (new NoGcAllocationWindow()) allocated = Measure();
        Assert.Equal(0, allocated);
        f.Mission.HitLocations = new(f.Hits.Add);
        Measure();
        Assert.Equal(1000, f.Hits.Count);                                          // the same loop does log when on
        Assert.All(f.Hits, h => Assert.Equal(2, h.Part));
    }

    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fight_with_guns_collisions_and_kills_is_bit_identical_with_the_log_on(bool supplemental)
    {
        Require.Artwork();
        List<string> exactOff = [], exactOn = [];
        List<HitLocation> hits = [];
        var off = P928Trace.Run(supplemental, exact: exactOff);
        var on = P928Trace.Run(supplemental, new HitLocationRecorder(hits.Add), exactOn);
        Assert.Equal(off, on);                                                     // state, event order, random draws, damage and kill counts
        Assert.Equal(500, exactOff.Count);
        Assert.Equal(exactOff, exactOn);                                           // unrounded state and damage amounts
        Assert.Contains(hits, h => h.Place == HitPlace.Part && h.Source.Kind == HitKind.Collision);
        Assert.Contains(hits, h => h.Place == HitPlace.Part && h.Source.Kind != HitKind.Collision);
        Assert.Contains(hits, h => h.Killed);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Tick_hashes_and_published_packets_are_identical_with_the_log_on()
    {
        Require.Artwork();
        string dir = Path.Combine(Path.GetTempPath(), $"ma043-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string log = Path.Combine(dir, "hits.jsonl");
            // TF14 — both runs wait for the publisher after every tick. Publishing is the
            // one observable that depends on scheduling: a publisher that falls behind
            // coalesces snapshots and sheds superseded pose frames (P608 latest-wins), so
            // without the drains the compared packet set would measure how much CPU the
            // publishing thread got, not whether the hit log changed the match.
            var off = StateHashScenario.Run(new() { DrainPerTick = true }, Path.Combine(dir, "off.alj"));
            var on = StateHashScenario.Run(new() { HitLocationLog = log, DrainPerTick = true }, Path.Combine(dir, "on.alj"));
            Assert.True(off.StateRecords > 0 && off.OfferRecords > 0);
            Assert.Equal(off.HashRecords, on.HashRecords);
            Assert.Equal((off.CaptureDigest, off.WorldDigest), (on.CaptureDigest, on.WorldDigest));
            Assert.NotEmpty(File.ReadAllLines(log));
        }
        finally { Directory.Delete(dir, true); }
    }
}
