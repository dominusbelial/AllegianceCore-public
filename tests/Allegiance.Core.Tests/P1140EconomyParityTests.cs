using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using ServerHost = global::Allegiance.Server.ServerHost;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1140 — economy/resupply parity, Core-level slices:
///   C-02 — the bucket invested-time accumulator keeps the native integer-clock
///          total (bucketigc.h:49) instead of losing a millisecond per tick;
///   C-05 — first-dock tech recovery reads CARGO parts too (native's
///          GetParts() walk, FedSrv.CPP:13201-13205);
///   C-08 — the restock successor walk stops at the first locked successor
///          (RefillPart, FedSrv.CPP:12596-12602), unlike the buy-gate walk;
///   C-09 — a tick mines BEFORE the rocks regrow (PlotShipMove before the
///          models-Update loop, clusterIGC.cpp:205-247).
/// Each test fails on the pre-fix code (see the per-test notes).
/// </summary>
[Trait("Requires", "Artwork")]
public sealed class P1140EconomyParityTests
{
    private static readonly string ArtRoot = TestArtRoot.Value;

    private static StaticCore Core() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(ArtRoot, "PCore001.igc")));

    // ── C-02 — Bucket invested-time carry ──────────────────────────────────

    /// <summary>⭐ P1140 C-02 — native adds integer-millisecond clock deltas
    /// (<c>bucketigc.h:49</c>), which telescope: the running sum is the exact
    /// integer-ms span of the interval. The port truncated every tick's delta,
    /// losing up to 1 ms PER TICK. Ten 100.5 ms ticks must accumulate to
    /// exactly 1005 ms. Red on old code (10 × 100 = 1000).</summary>
    [Fact]
    public void Bucket_invested_time_keeps_the_exact_fractional_millisecond_total()
    {
        var host = new ServerHost();
        var bucket = new Bucket(host, 1, BucketItemType.BitDevelopment, 1000, 90, "research", "");
        Assert.Equal(1000, bucket.AddMoney(1000));   // fully funded (mim never clamps below)
        for (int i = 1; i <= 10; i++) bucket.Update(i * 0.1005);   // 100.5 ms per tick
        Assert.Equal(1005, bucket.InvestedMilliseconds);           // old code: 1000
    }

    /// <summary>⭐ P1140 C-02 — the brief's 90 s build scenario: at ~20 Hz with
    /// sub-millisecond tick fractions, the old per-tick truncation stretched a
    /// 90 s build (a 50.5 ms tick adds only 50 ms → 1800 ticks = 90.9 s of sim
    /// time, and with coarser fractions the native-measured 91.6 s). The fixed
    /// accumulator completes at the tick whose CUMULATIVE time first reaches
    /// 90000 ms: 1783 ticks × 50.5 ms = 90041.5 ms (1782 × 50.5 = 89991 &lt;
    /// 90000). Red on old code (completes at tick 1800 instead).</summary>
    [Fact]
    public void Fully_funded_90s_build_completes_at_the_cumulative_90s_mark()
    {
        var host = new ServerHost();
        var bucket = new Bucket(host, 1, BucketItemType.BitDevelopment, 1000, 90, "research", "");
        bucket.AddMoney(1000);
        int ticks = 0;
        while (!bucket.Completed && ticks < 4000) { ticks++; bucket.Update(ticks * 0.0505); }
        Assert.True(bucket.Completed, "the build must complete");
        Assert.Equal(1783, ticks);          // old code: 1800
    }

    // ── C-05 — first-dock tech recovery covers cargo ───────────────────────

    /// <summary>⭐ P1140 C-05 — native's ChangeStation tech recovery walks
    /// <c>pship-&gt;GetParts()</c> (FedSrv.CPP:13201-13205), and a cargo-mounted
    /// part IS an m_parts member (negative mount — CmagazineIGC::SetShip →
    /// AddPart, magazineigc.cpp:65-88), so a part the ship merely CARRIES hands
    /// its effect techs to the side on first own-side dock. The port walked only
    /// the equipped list. Red on old code (cargo part's techs never recovered).</summary>
    [SkippableFact]
    public void First_dock_recovers_effect_tech_from_a_CARGO_part()
    {
        Require.Artwork();
        var core = Core();
        var civ = core.Civilizations.Values.OrderBy(c => c.CivilizationId).First().CivilizationId;
        var mission = Mission.Assemble(core, SomeMap(), [new SideSpec(0, "Team 1", civ), new SideSpec(1, "Team 2", civ)], new NullIgcSite());
        mission.Stage = MissionStage.Started;
        var sector = mission.Sectors.First(s => s.Stations.Count > 0);
        var station = sector.Stations.First();
        var hull = core.HullTypes.Values.First();
        var ship = new Ship(1, hull, Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = station.SideId };
        mission.PlaceShip(ship, sector);

        var techPart = core.PartTypes.Values.First(p => p.TtbmEffects.Any(b => b != 0));
        Assert.True(ship.MountPart(techPart, 1, unchecked((byte)-1), ExpandedPartData.FullyMounted) is not null,
            "precondition: the tech part must land in the cargo hold");
        Assert.Null(ship.Parts.FirstOrDefault(p => p.PartId == techPart.PartId));   // it is cargo, not equipped

        var host = new ServerHost();
        var side = mission.Sides.First(s => s.Id == ship.SideId);
        var before = side.DevelopmentTechs;
        Assert.True(host.ChangeStation(ship, null, new DockStation(station)));
        Assert.NotEqual(before, side.DevelopmentTechs);   // old code: unchanged — cargo skipped
        Console.WriteLine($"P1140-C05: cargo part {techPart.PartId} '{techPart.Name}' recovered its effect techs on first own-side dock");
    }

    // ── C-08 — the restock successor walk stops at the first locked ────────

    /// <summary>Finds a real corpus chain A→B→C and a side-tech mask under which
    /// A and C are buyable but B (the intermediate successor) is NOT — exactly
    /// the situation the two native walks disagree on.</summary>
    private static (DataPartTypeIGC A, DataPartTypeIGC B, DataPartTypeIGC C, TechTreeBitMask Mask) LockedMiddleChain(StaticCore core)
    {
        foreach (var a in core.PartTypes.Values)
        {
            if (a.SuccessorPartId < 0 || !core.PartTypes.TryGetValue(a.SuccessorPartId, out var b)) continue;
            if (b.SuccessorPartId < 0 || !core.PartTypes.TryGetValue(b.SuccessorPartId, out var c)) continue;
            // Mask = A's reqs | C's reqs: A and C are buyable by construction;
            // the scenario discriminates exactly when B (the intermediate) is NOT
            // — i.e. B requires a bit neither A nor C requires.
            var maskBytes = new byte[TechTreeBitMask.ByteCount];
            for (int i = 0; i < TechTreeBitMask.ByteCount; i++)
            {
                byte ab = i < a.TtbmRequired.Length ? a.TtbmRequired[i] : (byte)0;
                byte cb = i < c.TtbmRequired.Length ? c.TtbmRequired[i] : (byte)0;
                maskBytes[i] = (byte)(ab | cb);
            }
            var mask = new TechTreeBitMask(maskBytes);
            if (!TechTreeBitMask.RequiredTechsBuyable(a.TtbmRequired, null, mask)) continue;
            if (TechTreeBitMask.RequiredTechsBuyable(b.TtbmRequired, null, mask)) continue;   // B must stay locked
            if (!TechTreeBitMask.RequiredTechsBuyable(c.TtbmRequired, null, mask)) continue;
            return (a, b, c, mask);
        }
        throw new InvalidOperationException("corpus has no A→B→C part chain with a lockable middle");
    }

    /// <summary>⭐ P1140 C-08 — the two native part-successor walks differ:
    /// <c>Station::GetSuccessor</c> (stationIGC.h:398-433, the BUY gate) advances
    /// THROUGH locked successors and returns the furthest buyable one, while
    /// <c>RefillPart</c> (FedSrv.CPP:12596-12602) and both desired-loadout walks
    /// (:12682-12691, :12913-12922) STOP at the first locked successor. The new
    /// <see cref="SuccessorUpgrade.PartSuccessorRefill"/> is the strict walk;
    /// the pre-existing <see cref="SuccessorUpgrade.PartSuccessor"/> keeps the
    /// buy-gate semantics. (The fail-first evidence for the restock behaviour is
    /// the server-side test in P1140DockRestockParityTests — this API did not
    /// exist before, so it cannot compile against the old code.)</summary>
    [SkippableFact]
    public void Refill_successor_walk_stops_at_the_first_locked_successor()
    {
        Require.Artwork();
        var core = Core();
        var (a, b, c, mask) = LockedMiddleChain(core);

        // Buy-gate walk (Station::GetSuccessor): passes THROUGH locked B, lands on C.
        Assert.Equal(c.PartId, SuccessorUpgrade.PartSuccessor(core, a, null, mask).PartId);
        // Restock walk (RefillPart): stops at locked B, keeps A.
        Assert.Equal(a.PartId, SuccessorUpgrade.PartSuccessorRefill(core, a, null, mask).PartId);
        Console.WriteLine($"P1140-C08: chain {a.PartId}->{b.PartId}(locked)->{c.PartId}: buy-gate walk reaches {c.PartId}, restock walk stops at {a.PartId}");
    }

    // ── C-09 — mine-then-regrow tick order ─────────────────────────────────

    private static MissionMap SomeMap()
    {
        foreach (var path in Directory.EnumerateFiles(ArtRoot, "*.igc"))
        {
            IgcFile file;
            try { file = IgcReader.ParseFile(path); }
            catch { continue; }
            if (file.Wrapper != IgcWrapper.DataSize) continue;
            var map = MissionMap.Load(file);
            if (map.Clusters.Count > 0) return map;
        }
        throw new InvalidOperationException("no suitable map found in corpus");
    }

    /// <summary>⭐ P1140 C-09 — native's Cluster::Update runs the miners' ore
    /// accrual in PlotShipMove (shipIGC.cpp:2088-2247, clusterIGC.cpp:205-213)
    /// BEFORE the models-Update loop regrows the rocks (CasteroidIGC::Update,
    /// asteroidigc.h:47-56, clusterIGC.cpp:233-247). A rock drained by last
    /// tick's mining must give THIS tick's miner nothing and only then regrow —
    /// the port regrew first, handing the miner the fresh ore. Red on old code
    /// (the miner collects the regrown ore in the same tick).</summary>
    [SkippableFact]
    public void Tick_mines_before_the_rocks_regrow()
    {
        Require.Artwork();
        var core = Core();
        var civ = core.Civilizations.Values.OrderBy(c => c.CivilizationId).First().CivilizationId;
        var mission = Mission.Assemble(core, SomeMap(), [new SideSpec(0, "Team 1", civ)], new RecordingIgcSite());
        mission.Stage = MissionStage.Started;

        // A completely drained He3 rock in a spot far (> 1200) from every real
        // He3-capable rock of the chosen sector (MiningTests.CleanSpot's idea,
        // inlined) so no coincidental rock can answer the miner instead.
        var sector = mission.Sectors
            .OrderBy(s => s.Asteroids.Count(a => (a.AabmCapabilities & Asteroid.CapMineHe3) != 0))
            .First();
        var he3 = sector.Asteroids
            .Where(a => (a.AabmCapabilities & Asteroid.CapMineHe3) != 0 && a.Position is { Length: 3 })
            .Select(a => new Vector3(a.Position[0], a.Position[1], a.Position[2]))
            .ToList();
        Vector3 anchor = he3.Count == 0 ? Vector3.Zero
            : new Vector3(he3.Average(p => p.X), he3.Average(p => p.Y), he3.Average(p => p.Z));
        Vector3 spot = anchor + new Vector3(1f, 0f, 0f) * 4000f;
        foreach (var d in new[] { new Vector3(-1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f) })
        {
            var cand = anchor + d * 4000f;
            if (he3.All(p => (p - cand).Length() > 1200f)) { spot = cand; break; }
        }
        var rock = new Asteroid(new DataAsteroidIGC(
            Signature: 1.0f,
            Position: [spot.X, spot.Y, spot.Z], Up: [0f, 1f, 0f], Forward: [1f, 0f, 0f],
            Rotation: [0f, 0f, 0f, 1f],
            Ore: 0f,                        // drained
            OreMax: 10000f,
            AabmCapabilities: Asteroid.CapMineHe3,
            AsteroidId: 1140, HitPoints: 0f, Radius: 60,
            ModelName: "roid.mdl", TextureName: "", IconName: "",
            ClusterId: sector.Id, Name: "ROID_1140", Fraction: 0));
        mission.PlaceAsteroid(rock, sector);

        var hull = core.HullTypes.Values.OrderBy(h => h.HullId).First();
        var ship = new Ship(9140, hull, spot, Vector3.Zero, Orientation.Identity);
        ship.MiningRateOverridePerSecond = 100f;   // P528 seam: a measurable request per tick
        mission.PlaceShip(ship, sector);

        // One 0.25 s sector step (sector.Update directly — a mission.Update would
        // chunk into 0.125 s sub-steps, and the second sub-step would legitimately
        // mine the ore the first sub-step regrew). Mining draws on the EMPTY pool
        // first (yields nothing), then the rock regrows (asteroidigc.h:52-55:
        // dt × regen × (max − ore)).
        sector.Update(sector.LastUpdate + 0.25);

        Assert.Equal(0f, ship.Ore);                          // old code: ~the regrown sliver
        Assert.True(rock.OreRemaining > 0f,                  // …and the rock regrew afterwards
            $"rock must have regrown after the mining pass, ore {rock.OreRemaining}");
        Console.WriteLine($"P1140-C09: drained rock yielded 0 to this tick's miner, then regrew to {rock.OreRemaining:0.####} ore");
    }
}
