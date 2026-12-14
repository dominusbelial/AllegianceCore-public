using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1139 — combat-behaviour parity items proven at the simulation level:
/// <list type="bullet">
/// <item><b>B-02</b> — a round that expires AND impacts in the same tick produces
/// ONE blast (native keeps one <c>m_pExplosionData</c>, <c>projectileIGC.h:97</c>,
/// re-timed by <c>HandleCollision</c>, <c>projectileIGC.cpp:200-205</c>, and the
/// cluster applies its explosion queue once at the end of the update,
/// <c>clusterIGC.cpp:361-480</c>).</item>
/// <item><b>B-04</b> — a turret round's launcher is the GUNNER and the gunner's
/// PARENT (the carrier) is the body excluded from its hit test
/// (<c>CprojectileIGC::SetGunner</c>, <c>projectileIGC.h:84-94</c>;
/// <c>weaponIGC.cpp:296-299</c>).</item>
/// <item><b>B-05</b> — a missile launch scatters inside the type's Dispersion cone
/// and starts <c>InitialSpeed·random(0.1,0.2)</c> ahead of the ship
/// (<c>clintlib.cpp:3145-3168</c>).</item>
/// <item><b>B-06</b> — a warp-bomb missile damages no non-warp body and is still
/// consumed on impact (<c>missileigc.cpp:459-466,512-513</c>).</item>
/// <item><b>B-07</b> — a round's clock (and therefore its expiry) starts at the
/// instant it is fired, not at the tick that fired it
/// (<c>CreateObject(m_nextFire, ...)</c>, <c>weaponIGC.cpp:290-304</c>).</item>
/// <item><b>B-08</b> — the <c>KillShipEvent</c> seam receives the VICTIM's point as
/// <c>p1</c> (native's <c>ReceiveDamage(position2, position1)</c> frame,
/// <c>projectileIGC.cpp:181-182</c>), which is where the eject pod is placed
/// (<c>FedSrv.CPP:12000</c>).</item>
/// <item><b>B-10</b> — the legacy mine pass ignores an ALLIED ship
/// (<c>mineigc.h:77</c>).</item>
/// <item><b>B-12</b> — a missile retarget resets its lock to 1
/// (<c>missileigc.h:161-171</c>).</item>
/// </list>
/// </summary>
public sealed class P1139CombatParityTests
{
    private const double Chunk = 0.05;

    private static readonly Lazy<StaticCore> CoreLazy = new(() =>
    {
        foreach (var path in Corpus.Files)
        {
            IgcFile file;
            try { file = IgcReader.ParseFile(path); }
            catch { continue; }
            if (file.Wrapper != IgcWrapper.VersionAndDataSize) continue;
            var core = StaticCore.Load(file);
            if (core.ProjectileTypes.Count > 0 && core.HullTypes.Count > 0) return core;
        }
        throw new InvalidOperationException("no static core found in corpus");
    });

    private static readonly Lazy<DataClusterIGC> ClusterLazy = new(() =>
    {
        foreach (var path in Corpus.Files)
        {
            IgcFile file;
            try { file = IgcReader.ParseFile(path); }
            catch { continue; }
            if (file.Wrapper != IgcWrapper.DataSize) continue;
            var map = MissionMap.Load(file);
            if (map.Clusters.Count > 0) return map.Clusters[0];
        }
        throw new InvalidOperationException("no map cluster found in corpus");
    });

    /// <summary>A hull with real hit points and a positive half-length, so a round
    /// can be aimed at its collision sphere.</summary>
    private static readonly Lazy<DataHullTypeIGC> HullLazy = new(() =>
        CoreLazy.Value.HullTypes.Values
            .Where(h => h.HitPoints >= 500f && h.Length >= 4f && h.MaxEnergy > 0)
            .OrderBy(h => h.HitPoints)
            .First());

    private static DataHullTypeIGC Hull() => HullLazy.Value;

    /// <summary>A projectile type whose damage row actually damages
    /// <paramref name="hull"/>'s defense type (a positive
    /// <c>GetDamageConstant</c> cell), so the test's hit is not silently
    /// absorbed by a zero matrix cell.</summary>
    private static DataProjectileTypeIGC ProjectileVs(DataHullTypeIGC hull)
    {
        var core = CoreLazy.Value;
        foreach (var p in core.ProjectileTypes.Values)
        {
            int row = p.DamageType & 0x1f;
            if (row >= DataConstantsIGC.DmgidMax) continue;
            if (core.Constants.DamageConstants[row][hull.DefenseType] > 0.01f) return p;
        }
        throw new InvalidOperationException("no projectile type damages the chosen hull");
    }

    /// <summary>A missile type whose damage row actually reaches a body with
    /// <paramref name="defenseType"/>, so a hit's damage is observable.</summary>
    private static DataMissileTypeIGC MissileVs(byte defenseType)
    {
        var core = CoreLazy.Value;
        foreach (var m in core.MissileTypes.Values)
        {
            if (m.Power <= 0f || m.Lifespan <= 1f) continue;
            int row = m.DamageType & 0x1f;
            if (row >= DataConstantsIGC.DmgidMax) continue;
            if (core.Constants.DamageConstants[row][defenseType] > 0.01f) return m;
        }
        throw new InvalidOperationException("no damaging missile type for the chosen defense type");
    }

    /// <summary>Records the events the items observe: per-ship damage (B-02), the
    /// kill seam's credited launcher and p1 (B-08), and missile destroys (B-06).</summary>
    private sealed class RecSite : IIgcSite
    {
        public readonly List<(IShipIgc Ship, float Amount)> ShipDamaged = new();
        public int KillCount;
        public Sim.Model? KillLauncher;
        public Vector3 KillP1, KillP2;
        public int MissileDestroys;

        public void KillShipEvent(double now, IShipIgc ship, IModelIgc? launcher, float amount, Vector3 p1, Vector3 p2)
        {
            KillCount++;
            KillLauncher = launcher as Sim.Model;
            KillP1 = p1;
            KillP2 = p2;
        }

        public void DamageShipEvent(double now, IShipIgc ship, IModelIgc? launcher,
            byte type, float amount, float leakage, Vector3 p1, Vector3 p2)
            => ShipDamaged.Add((ship, amount));

        public void MissileDestroyedEvent(Missile missile) => MissileDestroys++;

        public ThingSite CreateThingSite(IModelIgc pModel) => default!;
        public ClusterSite CreateClusterSite(IClusterIgc pCluster) => default!;
    }

    private sealed class FixedRandom(double value) : Random
    {
        public override double NextDouble() => value;
    }

    /// <summary>A one-cluster, rock-free, station-free map: nothing but the two
    /// ships under test can intercept a round.</summary>
    private static Mission NewMission(RecSite site, out Sector sector)
    {
        var core = CoreLazy.Value;
        var civ = core.Civilizations.Values.OrderBy(c => c.CivilizationId).First();
        var map = MissionMap.FromLists([ClusterLazy.Value], [], [], []);
        var m = Mission.Assemble(core, map,
            [new SideSpec(0, "Alpha", civ.CivilizationId), new SideSpec(1, "Bravo", civ.CivilizationId)], site,
            random: new Random(1139));   // deterministic: B-05 asserts on the launch dispersion draws
        m.Stage = MissionStage.Started;
        sector = m.Sectors[0];
        return m;
    }

    private static Ship Place(Mission m, Sector sector, short id, DataHullTypeIGC hull,
        Vector3 position, Vector3? velocity = null, short? side = null)
    {
        var ship = new Ship(id, hull, position, velocity ?? Vector3.Zero, Orientation.Identity) { SideId = side };
        m.PlaceShip(ship, sector);
        return ship;
    }

    // ══ B-02 — one blast when expiry and impact share a tick ═════════════════

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Round_expiring_and_impacting_in_one_tick_blasts_once()
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        var hull = Hull();
        var victim = Place(m, sector, 101, hull, Vector3.Zero);
        var bystander = Place(m, sector, 102, hull, new Vector3(0f, 100f, 0f));

        var type = ProjectileVs(hull)
            with { Power = 1f, BlastPower = 5f, BlastRadius = 300f, Lifespan = 0.05f };

        // Inside the victim's collision sphere at t=tImpact (0.01 s), expired at
        // t=0.05 s: both inside the one 0.05 s sector chunk.
        float r = 0.5f * hull.Length;
        var round = new Projectile(103, sector, type,
            new Vector3(0f, 0f, -(r + 1f)), new Vector3(0f, 0f, 100f), new Vector3(0f, 0f, 1f), sector.LastUpdate);
        sector.Add(round);

        // 0.06 s: > the expiry (0.05f widens to 0.0500000007 as a double) and still
        // spans the 0.01 s impact, so both happen in THIS one chunk.
        sector.Update(sector.LastUpdate + 0.06);

        Assert.DoesNotContain(round, sector.Models);                    // the impact consumed it
        int bystanderHits = site.ShipDamaged.Count(d => ReferenceEquals(d.Ship, bystander));
        Assert.Equal(1, bystanderHits);                                 // ONE blast, not the impact blast + a burnout blast
        Assert.True(bystander.Fraction < 1f, "the single impact blast must still reach the bystander");
        Assert.False(bystander.Dead);
        Console.WriteLine($"P1139-B02: bystander took {bystanderHits} blast(s) from a round that expired and hit in one tick; fraction {bystander.Fraction:F3}");
    }

    // ══ B-04 — gunner launcher, carrier excluded ═════════════════════════════

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Turret_round_is_launched_by_the_gunner_and_never_hits_the_carrier()
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        var (hull, turretMount, weaponType, _) = TurretFight();
        var carrier = Place(m, sector, 201, hull, new Vector3(50f, 0f, 0f));
        var gunnerHull = m.Core.HullTypes.Values.OrderBy(h => h.HullId).First();
        var gunner = Place(m, sector, 202, gunnerHull, Vector3.Zero);
        gunner.ParentShip = carrier;

        var weapon = carrier.MountWeapon(weaponType, (short)turretMount);
        weapon.SetGunner(gunner);
        gunner.StateM |= ShipControlState.WeaponsMask;
        if (weaponType.CAmmoPerShot > 0) carrier.Ammo = 1; else carrier.Energy = weaponType.EnergyPerShot;

        weapon.Update(0.0);
        weapon.Update(weapon.GetDtBurst() + 0.005f);
        var fired = Assert.Single(sector.Models.OfType<Projectile>());

        // native CprojectileIGC::SetGunner: m_launcher = the gunner, no-hit = its PARENT
        Assert.Same(gunner, fired.Launcher);
        Assert.Same(carrier, fired.LaunchNoHit);

        // The carrier is the excluded body: a round sitting inside its collision
        // sphere passes through untouched and is not consumed.
        float carrierFraction = carrier.Fraction;
        var through = new Projectile(203, sector, fired.ProjectileType,
            carrier.Position, new Vector3(100f, 0f, 0f), new Vector3(1f, 0f, 0f), sector.LastUpdate, gunner)
        { LaunchNoHit = carrier };
        sector.Add(through);
        sector.Update(sector.LastUpdate + Chunk);
        Assert.Equal(carrierFraction, carrier.Fraction, 5);             // no self-damage through the carrier
        Assert.Contains(through, sector.Models);                        // passed through, not terminated by it
        Console.WriteLine("P1139-B04: turret round launcher = gunner, no-hit = carrier; the carrier takes no damage");
    }

    private static readonly Lazy<(DataHullTypeIGC Hull, int TurretMount, DataPartTypeIGC.Weapon Weapon, DataProjectileTypeIGC Projectile)> TurretFightLazy = new(() =>
    {
        var core = CoreLazy.Value;
        foreach (var h in core.HullTypes.Values
                     .Where(h => h.MaxEnergy > 0 && h.Hardpoints.Length > 0
                                 && Enumerable.Range(0, h.Hardpoints.Length).Any(i => !h.Hardpoints[i].Fixed))
                     .OrderBy(h => h.HullId))
        {
            int mount = Enumerable.Range(0, h.Hardpoints.Length).First(i => !h.Hardpoints[i].Fixed);
            foreach (var w in core.PartTypes.Values.Where(p => p.EquipmentType == EquipmentType.Weapon)
                         .Select(p => (DataPartTypeIGC.Weapon)p.Type)
                         .Where(w => w.Dispersion == 0f && w.EnergyPerShot <= h.MaxEnergy
                                     && core.ProjectileTypes.TryGetValue(w.ProjectileTypeId, out var pt) && pt.Power > 0f)
                         .OrderBy(w => w.EnergyPerShot))
            {
                if (core.ProjectileTypes.TryGetValue(w.ProjectileTypeId, out var pt))
                    return (h, mount, w, pt);
            }
        }
        throw new InvalidOperationException("no turret-fightable hull+weapon in the corpus core");
    });

    private static (DataHullTypeIGC Hull, int TurretMount, DataPartTypeIGC.Weapon Weapon, DataProjectileTypeIGC Projectile) TurretFight()
        => TurretFightLazy.Value;

    // ══ B-05 — missile launch dispersion + forward placement ═════════════════

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Missile_launch_scatters_inside_the_cone_and_starts_ahead_of_the_ship()
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        var shooter = Place(m, sector, 301, Hull(), Vector3.Zero, side: 0);
        var type = m.Core.MissileTypes.Values.First(x => x.InitialSpeed > 0f && x.Lifespan > 1f)
            with { Dispersion = 0.5f, InitialSpeed = 100f, ReadyTime = 0f };
        double now = sector.LastUpdate;

        var launches = new List<Missile>();
        for (int i = 0; i < 8; i++) launches.Add(shooter.FireMissile(type, now));
        var forward = shooter.Orientation.GetForward();

        float minPairDot = 1f, maxDeviation = 0f;
        foreach (var missile in launches)
        {
            // vecPosition = launch + vecForward·(InitialSpeed·random(0.1,0.2))
            float ahead = (missile.Position - shooter.Position).Length();
            Assert.InRange(ahead, 0.1f * type.InitialSpeed - 0.5f, 0.2f * type.InitialSpeed + 0.5f);
            float dot = missile.Forward.X * forward.X + missile.Forward.Y * forward.Y + missile.Forward.Z * forward.Z;
            Assert.True(dot > 0.9f, $"a dispersed forward must stay inside the launch cone (dot {dot:F4})");
            maxDeviation = MathF.Max(maxDeviation, 1f - dot);
        }
        for (int i = 0; i < launches.Count; i++)
            for (int j = i + 1; j < launches.Count; j++)
            {
                var a = launches[i].Forward; var b = launches[j].Forward;
                minPairDot = MathF.Min(minPairDot, a.X * b.X + a.Y * b.Y + a.Z * b.Z);
            }
        // Scatter is random, so assert it across the launch set rather than on one
        // pair: at least one pair of the eight launches must be visibly apart.
        Assert.True(minPairDot < 0.99f, $"dispersed launches must not all share one heading (closest pair dot {minPairDot:F6})");
        Assert.True(maxDeviation > 1e-4f, "at least one launch must be off the ship's forward");
        Console.WriteLine($"P1139-B05: 8 launches, closest pair dot {minPairDot:F5}, max deviation {maxDeviation:F5}");
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Zero_dispersion_missile_flies_exactly_along_the_ship_forward()
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        var shooter = Place(m, sector, 311, Hull(), Vector3.Zero, side: 0);
        var type = m.Core.MissileTypes.Values.First(x => x.InitialSpeed > 0f && x.Lifespan > 1f)
            with { Dispersion = 0f, InitialSpeed = 100f, ReadyTime = 0f };

        var missile = shooter.FireMissile(type, sector.LastUpdate);
        var forward = shooter.Orientation.GetForward();
        Assert.Equal(forward, missile.Forward);
        // The forward placement applies regardless of dispersion.
        Assert.InRange((missile.Position - shooter.Position).Length(), 9.5f, 20.5f);
    }

    // ══ B-06 — warp bomb vs non-warp bodies ═════════════════════════════════

    [SkippableTheory]
    [InlineData("probe")]
    [InlineData("asteroid")]
    [InlineData("station")]
    [Trait("Requires", "Artwork")]
    public void Warp_bomb_missile_deals_no_damage_to_a_non_warp_body(string kind)
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        var hull = Hull();
        var type = MissileVs(0)
            with { EabmCapabilities = 0x06, Acceleration = 0f, ReadyTime = 0f };   // c_eabmWarpBomb

        var launcher = Place(m, sector, 401, hull, new Vector3(0f, 3000f, 0f), side: 0);
        Func<float> fraction;
        switch (kind)
        {
            case "probe":
            {
                var probe = new Probe(402, sector, DataProbeTypeIGC.Decode(new byte[DataProbeTypeIGC.Size]) with
                {
                    HitPoints = 100, Radius = 5, Lifespan = 100, ProjectileTypeId = -1, EabmCapabilities = 0
                }, Vector3.Zero, sector.LastUpdate, 1, launcher);
                sector.Add(probe);
                fraction = () => probe.Fraction;
                break;
            }
            case "asteroid":
            {
                var rock = new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with
                {
                    AsteroidId = 403, ClusterId = sector.Id, Position = [0f, 0f, 0f], HitPoints = 100, Radius = 5
                });
                m.PlaceAsteroid(rock, sector);
                fraction = () => rock.Fraction;
                break;
            }
            default:
            {
                var station = new Station(DataStationIGC.Decode(new byte[DataStationIGC.Size]) with
                {
                    StationId = 404, ClusterId = sector.Id, SideId = 1, Position = [0f, 0f, 0f]
                }, DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size]) with
                {
                    MaxArmorHitPoints = 1000, MaxShieldHitPoints = 1000, Radius = 5
                });
                m.PlaceStation(station, sector);
                fraction = () => station.ShieldFraction + station.ArmorFraction;
                break;
            }
        }

        var missile = new Missile(405, sector, type, new Vector3(0f, 0f, 40f), new Vector3(0f, 0f, -100f),
            new Vector3(0f, 0f, -1f), sector.LastUpdate, launcher);
        sector.Add(missile);

        float before = fraction();
        for (int i = 0; i < 8; i++) sector.Update(sector.LastUpdate + Chunk);

        Assert.Equal(before, fraction(), 4);              // the warp bomb deals no damage
        Assert.DoesNotContain(missile, sector.Models);    // still consumed on impact (KillMissileEvent)
        Assert.Equal(1, site.MissileDestroys);
        Console.WriteLine($"P1139-B06: warp bomb vs {kind}: no damage, missile consumed (destroy events {site.MissileDestroys})");
    }

    // ══ B-07 — the round's clock starts at the fire instant ═════════════════

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Round_clock_and_expiry_start_at_the_fire_instant()
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        var (hull, turretMount, weaponType, _) = TurretFight();
        var carrier = Place(m, sector, 501, hull, Vector3.Zero, side: 0);
        var gunner = Place(m, sector, 511, m.Core.HullTypes.Values.OrderBy(h => h.HullId).First(), Vector3.Zero, side: 0);
        gunner.ParentShip = carrier;
        var weapon = carrier.MountWeapon(weaponType, (short)turretMount);
        weapon.SetGunner(gunner);
        gunner.StateM |= ShipControlState.WeaponsMask;
        if (weaponType.CAmmoPerShot > 0) carrier.Ammo = (short)Math.Max(1, 4 * weaponType.CAmmoPerShot);
        else carrier.Energy = weaponType.EnergyPerShot;

        const double Tick = 5.0;    // a tick far past the burst window the rounds fire in
        weapon.Update(0.0);
        weapon.Update(Tick);

        var rounds = sector.Models.OfType<Projectile>().ToList();
        Assert.NotEmpty(rounds);
        foreach (var round in rounds)
        {
            Assert.True(round.LastUpdate < Tick - 1e-6,
                $"round must be clocked at its fire instant (_nextFire), not the tick time ({round.LastUpdate} vs {Tick})");
            Assert.Equal(round.LastUpdate + round.InitialLifespan, round.TimeExpire, 6);
        }
        Console.WriteLine($"P1139-B07: {rounds.Count} round(s) clocked at fire instant {rounds[0].LastUpdate:F3} inside tick {Tick}");
    }

    // ══ B-08 — the kill seam's p1 is the victim's point ═════════════════════

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Kill_event_p1_is_the_victim_point_not_the_round_impact_point()
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        var hull = Hull();
        var victim = Place(m, sector, 601, hull, Vector3.Zero, side: 1);
        var killer = Place(m, sector, 602, hull, new Vector3(0f, 500f, 0f), side: 0);
        victim.SetFraction(1e-4f);                            // any hit kills it

        var type = ProjectileVs(hull) with { Power = 1000f, BlastPower = 0f, Lifespan = 1f };
        float r = 0.5f * hull.Length;
        var round = new Projectile(603, sector, type, new Vector3(0f, 0f, -(r + 1f)),
            new Vector3(0f, 0f, 100f), new Vector3(0f, 0f, 1f), sector.LastUpdate, killer);
        sector.Add(round);

        sector.Update(sector.LastUpdate + Chunk);

        Assert.Equal(1, site.KillCount);
        Assert.Same(killer, site.KillLauncher);
        Assert.True((site.KillP1 - victim.Position).Length() < 0.5f,
            $"KillShipEvent p1 must be the victim's point {victim.Position}, got {site.KillP1}");
        Assert.True((site.KillP2 - victim.Position).Length() > 0.5f,
            $"KillShipEvent p2 is the ordnance's point, which must differ from the victim's ({site.KillP2})");
        Console.WriteLine($"P1139-B08: KillShipEvent p1 {site.KillP1} = victim point, p2 {site.KillP2} = round point");
    }

    // ══ B-10 — the legacy mine pass ignores allied ships ════════════════════

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Legacy_mine_pass_ignores_an_allied_ship()
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        foreach (var side in m.Sides) side.AllyGroup = 1;      // Alpha and Bravo allied

        var hull = Hull();
        var victim = Place(m, sector, 701, hull, Vector3.Zero, new Vector3(60f, 0f, 0f), side: 1);
        var launcher = Place(m, sector, 702, hull, new Vector3(5000f, 0f, 0f), side: 0);
        var mineType = m.Core.MineTypes.Values.First(x => x.MineRadius > 0f && x.Power > 0f)
            with { Lifespan = 1000f };
        var mine = new Mine(703, sector, mineType, Vector3.Zero, sector.LastUpdate - 5.0, launcher);
        sector.Add(mine);

        float victimBefore = victim.Fraction, enduranceBefore = mine.Fraction;
        sector.Update(sector.LastUpdate + Chunk);

        Assert.Equal(victimBefore, victim.Fraction, 5);        // no allied damage
        Assert.Equal(enduranceBefore, mine.Fraction, 5);       // the field is not worn by an ally
        Console.WriteLine($"P1139-B10: allied ship inside the field took no damage (fraction {victim.Fraction:F4})");
    }

    // ══ B-12 — retarget resets the lock ═════════════════════════════════════

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Chaff_spoof_retarget_resets_the_missile_lock_to_one()
    {
        Require.Artwork();
        var site = new RecSite();
        var m = NewMission(site, out var sector);
        var hull = Hull();
        var ship = Place(m, sector, 801, hull, Vector3.Zero, side: 0);
        var type = m.Core.MissileTypes.Values.First(x => x.Lifespan > 2f) with { ChaffResistance = 0f };
        var missile = new Missile(802, sector, type, new Vector3(0f, 0f, -100f), Vector3.Zero,
            new Vector3(0f, 0f, -1f), sector.LastUpdate, ship, target: ship, lockFraction: 0.25f);
        sector.Add(missile);
        Assert.Equal(0.25f, missile.LockFraction);

        var chaffType = m.Core.ChaffTypes.Values.First(x => x.ChaffStrength > 0f && x.Lifespan >= 2f);
        var result = ship.DeployChaff(chaffType, sector.LastUpdate, new FixedRandom(1.0));

        Assert.Contains(missile, result.Spoofed);
        Assert.NotNull(missile.Target);
        Assert.NotSame(ship, missile.Target);
        Assert.Equal(1f, missile.LockFraction);                // SetTarget resets m_lock (missileigc.h:161-171)
        Console.WriteLine("P1139-B12: spoofed missile re-acquired at full lock (0.25 -> 1.0)");
    }
}
