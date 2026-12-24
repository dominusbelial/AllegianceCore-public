using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Cfg = global::Allegiance.Server.ServerConfig;
using FltBot = global::Allegiance.Bot.Bot;
using Gm = global::Allegiance.Server.GameConfig;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>NG2 — native lights a ship's shield up whenever it takes damage while it is not
/// already down (<c>Igc/shieldIGC.cpp:145-171</c>), whatever the damage came from, for every
/// viewer who can see the ship.</summary>
[Collection("LiveNetwork")]
public sealed class NG2ShieldFlareTests
{
    // ── simulation: which damage flares ──────────────────────────────────────

    private sealed class Site : IIgcSite
    {
        public readonly List<(Ship Ship, Vector3 Offset)> Flares = [];
        public readonly List<bool> GunHitsAbsorbed = [];
        public readonly List<string> Order = [];
        public int Collisions;
        public void ShieldFlareEvent(Ship ship, Vector3 deltaP) { Flares.Add((ship, deltaP)); Order.Add("flare"); }
        public void ProjectileHitEvent(Projectile p, Vector3 worldImpact, Vector3 worldNormal,
            float targetRadius, short targetId, short clusterId, bool absorbedByShield) => GunHitsAbsorbed.Add(absorbedByShield);
        public void KillShipEvent(double now, IShipIgc ship, IModelIgc? launcher, float amount, Vector3 p1, Vector3 p2) => Order.Add("kill");
        public void CollisionEvent(Ship party1, Ship? party2, short clusterId, Vector3 impact, float jiggle1, float jiggle2) => Collisions++;
    }

    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));

    private static DataPartTypeIGC ShieldPart(StaticCore core) => core.PartTypes.Values.First(p =>
        p.EquipmentType == EquipmentType.Shield && ((DataPartTypeIGC.Shield)p.Type).MaxStrength > 0f);

    private static float ShieldFactor(byte damageType) => Core.Value.Constants
        .DamageConstants[damageType & 0x1f][((DataPartTypeIGC.Shield)ShieldPart(Core.Value).Type).DefenseType];

    private sealed class Field
    {
        public readonly Site Site = new();
        public readonly Mission Mission;
        public readonly Sector Sector;
        public readonly Ship Attacker, Target;
        public readonly float Strength, Radius;

        public Field(short targetSide = 1, bool shielded = true, Vector3? velocity = null)
        {
            var core = Core.Value;
            short civ = core.Civilizations.Keys.Min();
            var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc"))).Clusters[0];
            Mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], Site);
            Mission.Stage = MissionStage.Started;
            Sector = Mission.Sectors[0];
            var hull = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter));
            Radius = 0.5f * hull.Length;
            Attacker = new Ship(101, hull, new Vector3(0f, 3000f, 0f), Vector3.Zero, Orientation.Identity) { SideId = 0 };
            Target = new Ship(102, hull, Vector3.Zero, velocity ?? Vector3.Zero, Orientation.Identity) { SideId = targetSide };
            Mission.PlaceShip(Attacker, Sector);
            Mission.PlaceShip(Target, Sector);
            if (shielded) Assert.NotNull(Target.MountPart(ShieldPart(core), 1, 0, 255));
            Strength = ((DataPartTypeIGC.Shield)ShieldPart(core).Type).MaxStrength;
        }

        /// <summary>The raw damage that takes <paramref name="fraction"/> of a full shield.</summary>
        public float Raw(byte type, float fraction) => fraction * Strength / ShieldFactor(type);

        public void Gun(float fraction)
        {
            var type = Core.Value.ProjectileTypes.Values.First(p => p.BlastPower == 0f && p.Power > 0f && ShieldFactor(p.DamageType) > 0f);
            type = type with { Power = Raw(type.DamageType, fraction), Lifespan = 5f };
            Sector.Add(new Projectile(103, Sector, type, new Vector3(0f, 0f, -(Radius + 6f)), new Vector3(0f, 0f, 100f),
                new Vector3(0f, 0f, 1f), Sector.LastUpdate, Attacker));
            Step(10);
        }

        public void Missile(float fraction, float blastFraction = 0f)
        {
            var type = Core.Value.MissileTypes.Values.First(m => m.Power > 0f && !m.HasWarpBombCapability && ShieldFactor(m.DamageType) > 0f);
            type = type with
            {
                Power = Raw(type.DamageType, fraction), BlastPower = Raw(type.DamageType, blastFraction),
                BlastRadius = 100f, Lifespan = 5f, ReadyTime = 0f,
            };
            Sector.Add(new Missile(104, Sector, type, new Vector3(0f, 0f, -(Radius + 12f)), new Vector3(0f, 0f, 200f),
                new Vector3(0f, 0f, 1f), Sector.LastUpdate, Attacker));
            Step(10);
        }

        public void Step(int ticks) { for (int i = 0; i < ticks; i++) Sector.Update(Sector.LastUpdate + 0.05); }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Missile_hit_flares_towards_the_impact()
    {
        Require.Artwork();
        var f = new Field();
        f.Missile(0.3f);
        Assert.InRange(f.Target.ShieldFraction, 0.6f, 0.8f);
        var flare = Assert.Single(f.Site.Flares);
        Assert.Same(f.Target, flare.Ship);
        Assert.True(flare.Offset.Normalize().Z < -0.9f, $"came from -Z, got {flare.Offset}");
        Assert.Empty(f.Site.GunHitsAbsorbed);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Missile_with_blast_power_flares_for_the_hit_and_for_its_blast()
    {
        Require.Artwork();
        var f = new Field();
        f.Missile(0.2f, 0.2f);
        Assert.Equal(2, f.Site.Flares.Count);                 // missileigc.cpp:473 and clusterIGC.cpp:431
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Blast_splash_flares_towards_the_blast()
    {
        Require.Artwork();
        var f = new Field();
        byte type = Core.Value.MissileTypes.Values.First(m => ShieldFactor(m.DamageType) > 0f).DamageType;
        var at = new Vector3(f.Radius + 20f, 0f, 0f);
        f.Sector.ResolveExplosion(new Explosion(type, f.Raw(type, 0.3f), 200f, f.Sector.LastUpdate, at, f.Attacker), f.Sector.LastUpdate);
        Assert.InRange(f.Target.ShieldFraction, 0.5f, 0.95f);
        Assert.Equal(at, Assert.Single(f.Site.Flares).Offset);   // e.position - p, clusterIGC.cpp:431-435
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Minefield_flares_a_moving_ship()
    {
        Require.Artwork();
        var f = new Field(velocity: new Vector3(0f, 0f, 60f));
        var type = Core.Value.MineTypes.Values.First(m => m.MineRadius > 0f && m.Power > 0f && ShieldFactor(m.DamageType) > 0f);
        f.Sector.Add(new Mine(105, f.Sector, type, Vector3.Zero, f.Sector.LastUpdate - 10, f.Attacker));
        f.Step(1);
        Assert.True(f.Target.ShieldFraction < 1f);
        Assert.Same(f.Target, Assert.Single(f.Site.Flares).Ship);   // one hit per tick, shipIGC.h:2017-2035
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(0.3f, 1f, true, 1)]    // stopped by the shield: flare, no spark
    [InlineData(0.3f, 0.2f, false, 1)] // breaks through: flare and spark together
    [InlineData(0.05f, 0.05f, false, 0)] // shield already down: spark only
    public void Gun_hit_flares_only_while_the_shield_works(float hit, float shieldBefore, bool absorbed, int flares)
    {
        Require.Artwork();
        var f = new Field();
        f.Target.SetShieldFraction(shieldBefore);
        f.Gun(hit);
        Assert.Equal(absorbed, Assert.Single(f.Site.GunHitsAbsorbed));   // what the client sparks and sounds from: unchanged
        Assert.Equal(absorbed, f.Target.Fraction == 1f);
        Assert.Equal(flares, f.Site.Flares.Count);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Killing_hit_flares_before_the_ship_dies()
    {
        Require.Artwork();
        var f = new Field();
        f.Missile(1000f);
        Assert.Equal(["flare", "kill"], f.Site.Order);
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("no-shield")]
    [InlineData("friendly-fire-off")]
    [InlineData("repair")]
    [InlineData("no-flare-flag")]
    public void Damage_that_does_not_reach_a_working_shield_or_is_flagged_does_not_flare(string kind)
    {
        Require.Artwork();
        var f = new Field(targetSide: kind == "friendly-fire-off" ? (short)0 : (short)1, shielded: kind != "no-shield");
        byte type = Core.Value.MissileTypes.Values.First(m => ShieldFactor(m.DamageType) > 0f).DamageType;
        if (kind == "no-flare-flag") type |= 0x80;            // c_dmgidNoFlare, igc.h:561
        f.Target.ReceiveDamage(type, f.Raw(type, 0.3f) * (kind == "repair" ? -1f : 1f), f.Sector.LastUpdate,
            Vector3.Zero, new Vector3(0f, 0f, -5f), f.Attacker);
        if (kind == "no-flare-flag") Assert.InRange(f.Target.ShieldFraction, 0.6f, 0.8f);   // still damaged
        Assert.Empty(f.Site.Flares);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Collision_drains_the_shield_without_a_flare()
    {
        Require.Artwork();
        var f = new Field();
        var rammer = new Ship(106, f.Target.HullType, new Vector3(0f, 0f, -(2f * f.Radius + 4f)), new Vector3(0f, 0f, 90f), Orientation.Identity) { SideId = 0 };
        f.Mission.PlaceShip(rammer, f.Sector);
        for (int i = 0; i < 10 && f.Site.Collisions == 0; i++) f.Step(1);   // look before it recharges
        Assert.Equal(1, f.Site.Collisions);
        Assert.True(f.Target.ShieldFraction < 1f, "the impact must have cost shield");
        Assert.Empty(f.Site.Flares);                          // c_dmgidCollision carries NoFlare, igc.h:564
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Shielded_station_never_flares()
    {
        Require.Artwork();
        var f = new Field();
        var type = Core.Value.StationTypes.Values.First(t => t.MaxShieldHitPoints > 0f && t.MaxArmorHitPoints > 0f);
        var station = new Station(DataStationIGC.Decode(new byte[DataStationIGC.Size]) with
            { StationId = 102, ClusterId = f.Sector.Id, SideId = 1, Position = [0f, 0f, 5000f] }, type);   // same id as the ship
        f.Mission.PlaceStation(station, f.Sector);
        byte gun = Core.Value.ProjectileTypes.Values.First(p => p.Power > 0f
            && Core.Value.Constants.DamageConstants[p.DamageType & 0x1f][type.DefenseTypeShield] > 0f).DamageType;
        station.ReceiveDamage(gun, 50f, f.Sector.LastUpdate, station.Center, new Vector3(0f, 0f, 4000f), f.Attacker);
        Assert.InRange(station.ShieldFraction, 0f, 0.9999f);
        Assert.Empty(f.Site.Flares);                          // stationIGC.cpp:116-205 has no AddFlare
    }

    // ── live server: who is told ─────────────────────────────────────────────

    private sealed class Seat : IDisposable
    {
        public Srv Server = new();
        public FltBot[] Bots = [new(), new(), new()];           // sides A, B, A
        public Ship[] Ships = [];
        public void Dispose() { foreach (var b in Bots) b.Dispose(); Server.Dispose(); }
        public void Pump(Func<bool> done, int max)
        {
            for (int n = 0; n < max && !done(); n++) { Server.TickSim(); Thread.Sleep(1); }
        }
    }

    private static Seat SeatThree()
    {
        var seat = new Seat();
        int placed = 0;
        seat.Server.ShipSpawner = (core, mission, id) =>
        {
            var hull = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter));
            // The enemy sits far outside scanner range, so it only knows what it is sent.
            var ship = new Ship(id, hull, new Vector3(placed == 1 ? 60000f : 0f, placed * 500f, 0f), Vector3.Zero, Orientation.Identity)
                { SideId = mission.Sides[placed++ % 2].Id };
            mission.PlaceShip(ship, mission.Sectors[0]);
            return (ship, mission.Sectors[0]);
        };
        seat.Server.Boot(new Cfg
        {
            ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            Games = [new Gm { Name = "NG2", Map = "XXV_simple.igc", MapSeed = 1, Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        foreach (var m in seat.Server.Missions) m.Stage = MissionStage.Started;
        for (int i = 0; i < 3; i++)
        {
            int n = i;
            seat.Bots[n].Connect(seat.Server.BoundPort, $"ng2_{n}");
            seat.Bots[n].SendLogonRequest(new LogonRequest
            {
                CharacterName = $"ng2_{n}", ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
                FedsrvVer = LogonRequest.MsgVer, Time = 1u, DwCookie = uint.MaxValue, CrcFileList = -1,
                SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0, SteamID = 99500000000000000ul, DrmHash = "ng2",
            });
            seat.Pump(() => seat.Bots[n].ShipAssignment is not null, 4000);   // one at a time: placement order = bot order
            Assert.NotNull(seat.Bots[n].ShipAssignment);
        }
        seat.Ships = seat.Bots.Select(b => seat.Server.Ships.First(s => s.Ship.Id == b.ShipAssignment!.Ship.ShipId).Ship).ToArray();
        Assert.Equal(seat.Ships[0].SideId, seat.Ships[2].SideId);
        Assert.NotEqual(seat.Ships[0].SideId, seat.Ships[1].SideId);
        return seat;
    }

    /// <summary>Hit a freshly charged shield on <paramref name="victim"/>, with no launcher.</summary>
    private static Vector3 Hit(Ship victim)
    {
        var core = victim.Mission!.Core;
        if (victim.ShieldFraction == 0f) Assert.NotNull(victim.MountPart(ShieldPart(core), 1, 0, 255));
        victim.SetShieldFraction(1f);
        byte type = core.MissileTypes.Values.First(m => ShieldFactor(m.DamageType) > 0f).DamageType;
        var offset = new Vector3(3f, -4f, 12f);
        victim.ReceiveDamage(type, 1f, victim.Sector!.LastUpdate, Vector3.Zero, offset, null);
        return offset;
    }

    private static void Cloak(Ship ship) =>
        typeof(Ship).GetField("_cloakEmitterActive", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ship, true);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Flare_reaches_every_viewer_of_the_struck_ship_once()
    {
        Require.Artwork();
        using var seat = SeatThree();
        var victim = seat.Ships[0];
        var offset = Hit(victim);
        seat.Pump(() => seat.Bots.All(b => b.ShieldFlares.Count > 0), 1000);
        seat.Pump(() => false, 40);                             // room for a wrong second one
        foreach (var bot in seat.Bots)
        {
            var flare = Assert.Single(bot.ShieldFlares);
            Assert.Equal((victim.Id, victim.Sector!.Id, offset), (flare.ShipId, flare.ClusterId, flare.Offset));
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Flare_is_withheld_from_an_enemy_who_cannot_see_the_ship_and_from_other_sectors()
    {
        Require.Artwork();
        using var seat = SeatThree();
        var victim = seat.Ships[0];
        var away = seat.Ships[0].Mission!.Sectors.First(s => s != victim.Sector);
        Cloak(victim);
        Assert.True(victim.IsCloaked && !victim.SeenBySide(seat.Ships[1].SideId!.Value));
        victim.Mission!.PlaceShip(seat.Ships[2], away);
        typeof(Srv).GetMethod("SendOwnerSetCluster", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(seat.Server, [seat.Ships[2], away]);        // the server's own bookkeeping for a sector change
        Hit(victim);
        seat.Pump(() => seat.Bots[0].ShieldFlares.Count > 0, 1000);
        seat.Pump(() => false, 60);
        Assert.Single(seat.Bots[0].ShieldFlares);
        Assert.Empty(seat.Bots[1].ShieldFlares);
        Assert.Empty(seat.Bots[2].ShieldFlares);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Gun_hit_from_a_hidden_shooter_still_flares_the_visible_ship()
    {
        Require.Artwork();
        using var seat = SeatThree();
        var (shooter, victim) = (seat.Ships[0], seat.Ships[1]);
        Cloak(shooter);
        Hit(victim);                                            // arms the shield
        seat.Pump(() => seat.Bots[1].ShieldFlares.Count == 1, 1000);
        var type = victim.Mission!.Core.ProjectileTypes.Values.First(p => p.BlastPower == 0f && p.Power > 0f && ShieldFactor(p.DamageType) > 0f)
            with { Power = 1f, Lifespan = 5f };
        var sector = victim.Sector!;
        sector.Add(new Projectile(9003, sector, type, victim.Position - new Vector3(0f, 0f, 0.5f * victim.HullType.Length + 6f),
            new Vector3(0f, 0f, 100f), new Vector3(0f, 0f, 1f), sector.LastUpdate, shooter));
        seat.Pump(() => seat.Bots[1].ShieldFlares.Count > 1, 1000);
        seat.Pump(() => false, 40);
        Assert.False(shooter.SeenBySide(victim.SideId!.Value));
        Assert.Equal(2, seat.Bots[1].ShieldFlares.Count);
        Assert.All(seat.Bots[1].ShieldFlares, f => Assert.Equal(victim.Id, f.ShipId));
    }
}
