using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Content;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using CollisionEvent = Allegiance.Core.Collision.CollisionEvent;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>MA-045 — the rules of <c>docs/PART_DAMAGE_RULES.md</c> (ruleset <c>modern-1</c>), one by one: which hits count,
/// what breaks, what repairs it, who is told, and that nothing of it exists without the ruleset.</summary>
[Collection("LiveNetwork")]
public sealed class MA045PartDamageTests
{
    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));

    private static CvhHull Box(Vector3 lo, Vector3 hi) => new()
    {
        Center = (lo + hi) * 0.5f, VertexCount = 8, AdjacencyCount = 24,
        Vertices = [.. Enumerable.Range(0, 8).Select(i => new CvhVertex(
            new((i & 1) != 0 ? hi.X : lo.X, (i & 2) != 0 ? hi.Y : lo.Y, (i & 4) != 0 ? hi.Z : lo.Z), [i ^ 1, i ^ 2, i ^ 4]))],
    };

    // Radius 10, so a zone is 3. The nose is at z = -10. Files hold x with the other sign.
    private static readonly CvhFile Body = new()
    {
        Radius = 10f, EllipseEquation = new(10f, 10f, 10f), EllipseRadiusMultiplier = 10f,
        Hulls = [Box(new(-8f, -2f, -10f), new(8f, 2f, 10f))],
        Frames = [new("gun0", new(-6f, 0f, -10f), default), new("gun1", new(6f, 0f, -10f), default), new("gun2", new(0f, 0f, -10f), default)],
    };
    private static readonly Vector3 Engine = new(0f, 0f, 10f), Gun0 = new(6f, 0f, -10f), Gun1 = new(-6f, 0f, -10f), Turret = new(0f, 0f, -10f);

    private sealed class Site : IIgcSite
    {
        public int Rounds;
        public void ProjectileCreatedEvent(Projectile p) => Rounds++;
    }

    private sealed class Field
    {
        public readonly Mission Mission;
        public readonly Sector Sector;
        public readonly Ship Attacker, Target;
        public readonly DataHullTypeIGC Hull;
        public readonly DataPartTypeIGC Gun;
        private short _id = 200;

        public Field(int guns = 2, bool shielded = false, bool rules = true)
        {
            Require.Artwork();
            var core = Core.Value;
            short civ = core.Civilizations.Keys.Min();
            var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc"))).Clusters[0];
            Mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], new Site());
            Mission.Stage = MissionStage.Started;
            Sector = Mission.Sectors[0];
            Sector.CollisionHulls = new(_ => Body);
            var fighter = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter) && !h.HasCapability(DataHullTypeIGC.HabmLifepod));
            DataHullTypeIGC.Hardpoint At(int i, bool pilot) => new(0, 0, $"gun{i}", "", -1, pilot);
            Hull = fighter with { Length = 20f, HitPoints = 1000, MaxWeapons = 3, MaxFixedWeapons = 2, Hardpoints = [At(0, true), At(1, true), At(2, false)] };
            Gun = core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Weapon w && core.ProjectileTypes.TryGetValue(w.ProjectileTypeId, out var r) && r.Power > 0f)
                with { PartMask = 0 };
            Attacker = new Ship(101, Hull, new Vector3(0f, 3000f, 0f), Vector3.Zero, Orientation.Identity) { SideId = 0 };
            Target = new Ship(102, Hull, Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 1 };
            Mission.PlaceShip(Attacker, Sector);
            Mission.PlaceShip(Target, Sector);
            for (byte i = 0; i < guns; i++) Assert.NotNull(Target.MountPart(Gun, 1, i, 255));
            if (shielded) Assert.NotNull(Target.MountPart(core.PartTypes.Values.First(p => p.EquipmentType == EquipmentType.Shield
                && ((DataPartTypeIGC.Shield)p.Type).MaxStrength > 0f), 1, 0, 255));
            if (rules) Mission.PartDamage = new(core.HullTypes.Keys.ToDictionary(id => id, _ => Points(Hull)));
        }

        public static HullPartPoints Points(DataHullTypeIGC hull)
        {
            var points = HullPartPoints.Create(hull, Body, [new(0f, 0f, -10f)], out string? problem);   // models look the other way
            Assert.Null(problem);
            return points!;
        }

        public ShipPartDamage? Parts => Target.PartDamage;

        /// <summary>One direct hit at <paramref name="point"/> that takes <paramref name="share"/> of the hull.</summary>
        public void Hit(Vector3 point, float share, HitKind kind = HitKind.Gun, Ship? ship = null)
        {
            ship ??= Target;
            Mission.PartDamage?.Contacts.Touch(ship, new CollisionEvent(new Collider(ship, Vector3.Zero, Vector3.Zero, Orientation.Identity, Body, 10f, false),
                new Collider(null, point, Vector3.Zero, Orientation.Identity, null, 0.01f, false), 0f, 0, HitShape.Sphere), null);
            ship.PendingHit = new(kind, null, 1, Sector.LastUpdate, 1);
            float before = ship.Fraction;
            ship.ReceiveDamage(1, Amount(ship, share), Sector.LastUpdate, ship.Position, Attacker.Position, Attacker);
            if (!ship.Parts.Any(p => p.Type.EquipmentType == EquipmentType.Shield)) Assert.Equal(before - share, ship.Fraction, 3);
        }

        public void Nanite(float share) =>
            Target.ReceiveDamage(1, -Amount(Target, share), Sector.LastUpdate, Target.Position, Attacker.Position, Attacker);

        private static float Amount(Ship ship, float share) =>
            share * ship.EffectiveMaxHitPoints() / Core.Value.Constants.DamageConstants[1][ship.HullType.DefenseType];

        public void Shoot(Vector3 from, Vector3 direction, float power)
        {
            var type = Core.Value.ProjectileTypes.Values.First(p => p.BlastPower == 0f && p.Power > 0f) with { Power = power, Lifespan = 5f, Radius = 0.1f };
            Sector.Add(new Projectile(_id++, Sector, type, from, direction * 200f, direction, Sector.LastUpdate, Attacker));
            Step(6);
        }

        public void Step(int ticks) { for (int i = 0; i < ticks; i++) Sector.Update(Sector.LastUpdate + 0.05); }

        /// <summary>Holds every trigger for a while and returns the rounds that left the ship.</summary>
        public int Fire(int state)
        {
            var site = (Site)Mission.Site;
            site.Rounds = 0;
            Target.StateM = state;
            for (int i = 0; i < 60; i++) { Target.Energy = 1e6f; Target.Ammo = 30000; Step(1); }
            Target.StateM = 0;
            Step(60);
            return site.Rounds;
        }

        public string Hash()
        {
            var canon = new CanonicalBytes();
            StateCanon.WriteWorld(canon, StateCanon.OrderMissions([Mission]), HashFamilies.Whole, null);
            return StateCanon.Digest(canon).ToString()!;
        }
    }

    // ── where a hit counts ───────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Points_are_in_the_ships_frame_and_a_zone_is_30_percent_of_the_radius()
    {
        Require.Artwork();
        var points = Field.Points(new Field().Hull);
        Assert.Equal(Engine, Assert.Single(points.Engines));
        Assert.Equal([Gun0, Gun1, Turret], points.Guns.Select(g => g!.Value));
        Assert.Equal(HullPart.Engine, points.At(Engine + new Vector3(2.9f, 0f, 0f), 7, out _));
        Assert.Equal(HullPart.None, points.At(Engine + new Vector3(3.1f, 0f, 0f), 7, out _));
        Assert.Equal((HullPart.Gun, 1), (points.At(Gun1 + new Vector3(2f, 0f, 0f), 7, out int mount), mount));
        Assert.Equal((HullPart.Gun, 2), (points.At(new(-2.5f, 0f, -10f), 7, out mount), mount));
        Assert.Equal((HullPart.None, -1), (points.At(Gun1, 5, out mount), mount));   // an empty mount is only hull
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_hull_without_clear_points_says_why_it_has_no_part_damage()
    {
        var hull = new Field().Hull;
        string? Why(CvhFile? body, Vector3[]? engines) { Assert.Null(HullPartPoints.Create(hull, body, engines, out string? why)); return why; }
        Assert.Equal("no collision file", Why(null, [Engine]));
        Assert.Equal("no ship model", Why(Body, null));
        Assert.Equal("the model names no engine", Why(Body, []));
        Assert.Equal("engines and guns too close together", Why(Body, [new(0f, 0f, 5f)]));
        Assert.Equal("no gun mount", Why(new() { Radius = 10f, EllipseEquation = Body.EllipseEquation, EllipseRadiusMultiplier = 10f, Hulls = Body.Hulls, Frames = [] }, [new(0f, 0f, -10f)]));
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(0f, 0f, 20f, "engine")]
    [InlineData(6f, 0f, -20f, "gun")]
    [InlineData(8f, 0f, 20f, "none")]
    public void A_real_round_damages_what_it_lands_near(float x, float y, float z, string part)
    {
        var f = new Field();
        f.Shoot(new(x, y, z), new(0f, 0f, -MathF.Sign(z)), 300f);
        float lost = 1f - f.Target.Fraction;
        Assert.True(lost > 0.01f);
        Assert.Equal(part == "engine" ? Math.Min(lost, 0.36f) : 0f, f.Parts?.EngineDamage ?? 0f, 4);
        Assert.Equal(part == "gun" ? Math.Min(lost, 0.12f) : 0f, f.Parts?.GunDamage[0] ?? 0f, 4);
        Assert.Equal(part == "none", f.Parts is null);
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(HitKind.Blast)] [InlineData(HitKind.Mine)] [InlineData(HitKind.Collision)] [InlineData(HitKind.OutOfBounds)]
    public void Only_guns_and_missiles_count(HitKind kind)
    {
        var f = new Field();
        f.Hit(Engine, 0.2f, kind);
        Assert.Null(f.Parts);
        f.Hit(Engine, 0.2f, HitKind.Missile);
        Assert.Equal(0.2f, f.Parts!.EngineDamage, 3);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_real_collision_leaves_the_parts_whole()
    {
        var f = new Field();
        f.Mission.PlaceShip(new Ship(300, f.Hull, new Vector3(0f, 0f, 24f), new Vector3(0f, 0f, -90f), Orientation.Identity) { SideId = 0 }, f.Sector);
        for (int i = 0; i < 40 && f.Target.Fraction == 1f; i++) f.Step(1);
        Assert.True(f.Target.Fraction < 1f);
        Assert.Null(f.Parts);
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(1f, 0.1f, false)]     // held
    [InlineData(1f, 5f, false)]       // broke, and the rest reached the hull
    [InlineData(0.05f, 0.1f, true)]   // already down
    public void A_raised_shield_covers_the_parts_also_in_the_hit_that_breaks_it(float shield, float share, bool counts)
    {
        var f = new Field(shielded: true);
        f.Target.ChangeHull(f.Hull with { HitPoints = 30000 });
        f.Mission.PartDamage = new(new Dictionary<short, HullPartPoints> { [f.Hull.HullId] = Field.Points(f.Hull) });
        for (byte i = 0; i < 2; i++) f.Target.MountPart(f.Gun, 1, i, 255);
        f.Target.MountPart(Core.Value.PartTypes.Values.First(p => p.EquipmentType == EquipmentType.Shield && ((DataPartTypeIGC.Shield)p.Type).MaxStrength > 0f), 1, 0, 255);
        f.Target.SetShieldFraction(shield);
        f.Hit(Engine, Math.Min(share, 0.9f));
        Assert.Equal(counts, f.Parts is not null);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Drones_and_pods_have_no_parts()
    {
        var f = new Field();
        var drone = new Ship(300, f.Hull, new Vector3(500f, 0f, 0f), Vector3.Zero, Orientation.Identity) { SideId = 1, IsNpc = true };
        var pod = new Ship(301, f.Hull with { HabmCapabilities = (short)(f.Hull.HabmCapabilities | DataHullTypeIGC.HabmLifepod) },
            new Vector3(900f, 0f, 0f), Vector3.Zero, Orientation.Identity) { SideId = 1 };
        foreach (var ship in new[] { drone, pod })
        {
            f.Mission.PlaceShip(ship, f.Sector);
            f.Hit(Engine, 0.2f, ship: ship);
            Assert.Null(ship.PartDamage);
        }
    }

    // ── what breaks ──────────────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Engines_fail_in_four_steps_of_9_percent_down_to_half()
    {
        var f = new Field();
        f.Hit(Engine, 0.08f);
        Assert.Equal(1f, f.Target.EngineShare);
        f.Hit(Engine, 0.01f);
        Assert.Equal(0.875f, f.Target.EngineShare);
        foreach (float share in new[] { 0.75f, 0.625f, 0.5f, 0.5f })
        {
            f.Hit(Engine, 0.09f);
            Assert.Equal(share, f.Target.EngineShare);
        }
        Assert.Equal(0.36f, f.Parts!.EngineDamage, 3);   // no debt beyond the floor
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Top_speed_and_acceleration_fall_with_the_engines_and_turning_does_not()
    {
        (float Speed, float Early, float Turn) Fly(float share)
        {
            var i = Inputs(new Field().Hull, share);
            Vector3 v = Vector3.Zero;
            var o = Orientation.Identity;
            var rates = new float[3];
            float early = 0f;
            for (int n = 0; n < 1200; n++)
            {
                ShipKinematics.Step(in i, ref v, o, rates, 0.05f);
                if (n == 1) early = v.Length();
            }
            return (v.Length(), early, rates[0]);
        }
        var whole = Fly(1f);
        var half = Fly(0.5f);
        Assert.Equal(0.5f, half.Speed / whole.Speed, 2);
        Assert.Equal(0.5f, half.Early / whole.Early, 2);
        Assert.Equal(whole.Turn, half.Turn);
    }

    private static ShipKinematics.Inputs Inputs(DataHullTypeIGC h, float share, float yaw = 0f, float booster = 0f) => new(
        Controls: new(yaw, 0f, 0f, 1f), StateM: 0, Thrust: h.Thrust, MaxSpeed: h.Speed, Mass: h.Mass,
        SideMultiplier: h.SideMultiplier, BackMultiplier: h.BackMultiplier,
        MaxTurnRateYaw: h.MaxTurnRates[0], MaxTurnRatePitch: h.MaxTurnRates[1], MaxTurnRateRoll: h.MaxTurnRates[2],
        TurnTorqueYaw: h.TurnTorques[0], TurnTorquePitch: h.TurnTorques[1], TurnTorqueRoll: h.TurnTorques[2],
        AfterburnerMaxThrust: booster, AfterburnerPower: booster > 0f ? 1f : 0f, Ripcording: false, EngineShare: share);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_afterburner_keeps_its_own_push()
    {
        var hull = new Field().Hull;
        float Speed(float share, float booster)
        {
            var i = Inputs(hull, share, booster: booster);
            Vector3 v = Vector3.Zero;
            for (int n = 0; n < 1200; n++) ShipKinematics.Step(in i, ref v, Orientation.Identity, new float[3], 0.05f);
            return v.Length();
        }
        float gain = Speed(1f, hull.Thrust) - Speed(1f, 0f), hurt = Speed(0.5f, hull.Thrust) - Speed(0.5f, 0f);
        Assert.True(hurt > 0.95f * gain, $"{hurt} of {gain}");
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Server_and_client_fly_a_damaged_ship_to_the_same_place()
    {
        var f = new Field();
        f.Target.SetOrientation(Orientation.Identity);
        f.Hit(Engine, 0.27f);
        Assert.Equal(0.625f, f.Target.EngineShare);
        // What the client learns goes over the wire.
        var world = new ClientWorld();
        var told = world.PartDamage;
        world.Apply(PartDamageUpdate.Decode(new PartDamageUpdate { ShipId = 102, EngineStep = (byte)f.Parts!.EngineStep }.Encode()));
        var side = f.Mission.Sides[1].GlobalAttributes;
        var stats = ShipDeadReckoner.HullStats.FromHull(f.Hull, side.Get(GlobalAttributeSet.Thrust), side.Get(GlobalAttributeSet.MaxSpeed),
            side.Get(GlobalAttributeSet.TurnRate), side.Get(GlobalAttributeSet.TurnTorque)) with { Mass = f.Target.Mass };
        var client = new OwnShipSimulator();
        client.SetHull(stats, 0f);
        client.Seed(f.Target.Position, Vector3.Zero, Orientation.Identity, new float[3]);
        client.SetEngineShare(told.EngineShare(102));
        var whole = new OwnShipSimulator();
        whole.SetHull(stats, 0f);
        whole.Seed(f.Target.Position, Vector3.Zero, Orientation.Identity, new float[3]);
        for (int i = 0; i < 200; i++)
        {
            var stick = new ControlData(i % 80 < 40 ? 0.4f : -0.4f, 0.1f, 0f, 1f);
            f.Target.Controls = stick;
            f.Step(1);
            client.Step(0.05f, stick, 0);
            whole.Step(0.05f, stick, 0);
        }
        Assert.True((client.Position - f.Target.Position).Length() < 0.5f, $"client {client.Position}, server {f.Target.Position}");
        Assert.True((whole.Position - f.Target.Position).Length() > 50f, "the test must notice whole engines");
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void One_gun_goes_offline_and_neither_a_second_nor_the_last_one()
    {
        var f = new Field();
        f.Hit(Gun0, 0.11f);
        Assert.False(f.Target.IsMountOffline(0));
        f.Hit(Gun0, 0.01f);
        Assert.True(f.Target.IsMountOffline(0));
        f.Hit(Gun1, 0.3f);
        Assert.Equal(0, f.Parts!.OfflineMount);
        var single = new Field(guns: 1);
        single.Hit(Gun0, 0.3f);
        Assert.Equal(-1, single.Parts!.OfflineMount);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_pilots_last_gun_is_not_given_up_for_a_turret_but_the_turret_may_fail()
    {
        var f = new Field(guns: 1);
        Assert.NotNull(f.Target.MountPart(f.Gun, 1, 2, 255));
        f.Hit(Gun0, 0.2f);
        Assert.Equal(-1, f.Parts!.OfflineMount);
        f.Hit(Turret, 0.2f);
        Assert.Equal(2, f.Parts!.OfflineMount);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void An_offline_gun_does_not_fire_until_it_is_whole_again()
    {
        var f = new Field();
        int both = f.Fire(ShipControlState.AllWeapons);
        Assert.True(both > 1);
        f.Hit(Gun0, 0.12f);
        Assert.Equal(both / 2, f.Fire(ShipControlState.AllWeapons));
        f.Nanite(0.06f);
        Assert.Equal(both / 2, f.Fire(ShipControlState.AllWeapons));   // half repaired is still offline
        f.Nanite(0.07f);
        Assert.Equal(both, f.Fire(ShipControlState.AllWeapons));
    }

    // ── what repairs it ──────────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_nanite_round_gives_hull_engines_and_guns_the_same_points()
    {
        var f = new Field();
        f.Hit(Engine, 0.3f);
        f.Hit(Gun0, 0.12f);
        float hull = f.Target.Fraction;
        f.Nanite(0.05f);
        Assert.Equal(hull + 0.05f, f.Target.Fraction, 3);
        Assert.Equal(0.25f, f.Parts!.EngineDamage, 3);
        Assert.Equal(0.07f, f.Parts!.GunDamage[0], 3);
        // Parts can still be damaged when the hull is full: hull repaired elsewhere counts no parts.
        f.Target.SetFraction(0.999f);
        for (int i = 0; i < 6 && f.Parts is not null; i++) f.Nanite(0.05f);
        Assert.Null(f.Parts);
        Assert.Equal(1f, f.Target.EngineShare);
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("full")] [InlineData("powerup")] [InlineData("hull")]
    public void Whatever_fills_the_hull_fixes_the_parts(string how)
    {
        var f = new Field();
        f.Hit(Engine, 0.3f);
        Assert.NotNull(f.Parts);
        switch (how)
        {
            case "full": f.Target.SetFraction(1f); break;
            case "powerup": f.Target.ApplyPowerup((int)PowerupCode.Hull); break;
            default: f.Target.ChangeHull(f.Hull); break;
        }
        Assert.Null(f.Parts);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Neither_time_nor_a_partial_repair_or_another_powerup_heals()
    {
        var f = new Field();
        f.Hit(Engine, 0.3f);
        f.Step(1200);
        f.Target.SetFraction(0.9f);
        f.Target.ApplyPowerup((int)PowerupCode.Energy);
        Assert.Equal(0.3f, f.Parts!.EngineDamage, 3);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_gunner_who_takes_over_gets_the_damaged_ship()
    {
        var f = new Field();
        Assert.NotNull(f.Target.MountPart(f.Gun, 1, 2, 255));
        var gunner = new Ship(300, f.Hull, Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 1 };
        f.Mission.PlaceShip(gunner, f.Sector);
        gunner.ParentShip = f.Target; gunner.TurretId = 2; f.Target.AddChildShip(gunner);
        f.Hit(Engine, 0.3f);
        f.Hit(Gun0, 0.12f);
        gunner.Promote();
        Assert.Null(f.Target.PartDamage);
        Assert.Equal((3, 0), (gunner.PartDamage!.EngineStep, gunner.PartDamage.OfflineMount));
    }

    // ── off means off, on is in the state hash ───────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_state_hash_holds_the_parts_only_with_the_ruleset()
    {
        var off = new Field(rules: false);
        string before = off.Hash();
        off.Mission.PartDamage = new(new Dictionary<short, HullPartPoints>());
        Assert.NotEqual(before, off.Hash());
        off.Mission.PartDamage = null;
        Assert.Equal(before, off.Hash());
        off.Hit(Engine, 0.2f);
        Assert.Null(off.Parts);

        // Same hull, same hits, another place: only the parts differ.
        var a = new Field();
        var b = new Field();
        a.Hit(Engine, 0.2f); b.Hit(Engine, 0.2f);
        Assert.Equal(a.Hash(), b.Hash());
        a.Hit(Engine, 0.05f); b.Hit(new(8f, 0f, 0f), 0.05f);
        Assert.Equal(a.Target.Fraction, b.Target.Fraction);
        Assert.NotEqual(a.Hash(), b.Hash());
    }

    // ── the message ──────────────────────────────────────────────────────────

    [Fact]
    public void Message_is_eight_bytes_and_survives_the_round_trip()
    {
        var bytes = new PartDamageUpdate { ShipId = -3, EngineStep = 3, OfflineMount = 1 }.Encode();
        Assert.Equal("0800E100FDFF0301", Convert.ToHexString(bytes));
        var back = PartDamageUpdate.Decode(bytes);
        Assert.Equal(((short)-3, (byte)3, 1), (back.ShipId, back.EngineStep, back.OfflineMount));
        Assert.Equal(-1, PartDamageUpdate.Decode(new PartDamageUpdate().Encode()).OfflineMount);
        bytes[6] = 200;
        Assert.Equal(PartDamageRules.EngineSteps, PartDamageUpdate.Decode(bytes).EngineStep);   // nobody flies backwards
        Assert.Throws<ArgumentException>(() => PartDamageUpdate.Decode(bytes.AsSpan(0, 7)));
        Assert.Throws<ArgumentException>(() => PartDamageUpdate.Decode(new byte[8]));
        Assert.Equal("PART_DAMAGE_UPDATE", FedMessageCatalog.Name(PartDamageUpdate.Fmid));
    }

    private static List<PartDamageUpdate> Told(World w, int conn) => [.. w.SentTo(conn, PartDamageUpdate.Fmid).Select(m => PartDamageUpdate.Decode(m))];
    private static World Ruled() => new(null, configure: c => c.Games[0].Ruleset = "modern-1");

    /// <summary>A pilot whose client knows the ruleset.</summary>
    private static Ship Seat(World w, int conn, string name, short side)
    {
        w.Send(conn, new LogonRequest
        {
            CharacterName = name, CDKey = "", MissionPassword = "", FedsrvVer = LogonRequest.MsgVer, Time = 1u, DwCookie = uint.MaxValue,
            CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 1ul, DrmHash = "ma045", Terms = new() { Rulesets = KnownRulesets.All },
        });
        var ack = LogonAck.Decode(w.SentTo(conn, LogonAck.Fmid)[^1]);
        Assert.True(ack.FValidated, ack.CharNameOrFailureReason);
        w.Send(conn, new PositionReq { SideId = side });
        for (int i = 0; i < 400 && w.Server.Ships.All(s => s.Ship.Id != ack.ShipID); i++) w.Tick();
        return w.Server.Ships.First(s => s.Ship.Id == ack.ShipID).Ship;
    }

    private static (Ship Mine, Ship Enemy) Fight(World w)
    {
        Ship mine = Seat(w, 1, "MINE", 0), enemy = Seat(w, 2, "ENEMY", 1);
        w.Mission.Stage = MissionStage.Started;
        var sector = mine.Sector!;
        w.Launch(mine, sector, new Vector3(4000, 3000, 3000));
        w.Launch(enemy, sector, new Vector3(4600, 3000, 3000));
        w.Tick();
        return (mine, enemy);
    }

    private static void HitEngine(World w, Ship ship, Ship by, float share)
    {
        var points = w.Mission.PartDamage!.PointsOf(ship.HullType)!;
        var body = ship.Sector!.CollisionHulls!.Resolve(ship.HullType.ModelName)!;
        w.Mission.HitContacts!.Touch(ship, new CollisionEvent(new Collider(ship, Vector3.Zero, Vector3.Zero, Orientation.Identity, body, points.Radius, false),
            new Collider(null, points.Engines[0], Vector3.Zero, Orientation.Identity, null, 0.01f, false), 0f, 0, HitShape.Sphere), null);
        w.Hit(ship, by, share);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Only_the_crew_is_told_once_per_change()
    {
        using var w = Ruled();
        var (mine, enemy) = Fight(w);
        Assert.Empty(Told(w, 1));
        HitEngine(w, mine, enemy, 0.05f);
        w.Tick(5);
        Assert.Empty(Told(w, 1));                                   // below the first step nothing changes
        HitEngine(w, mine, enemy, 0.15f);
        w.Tick(20);
        Assert.Equal((mine.Id, (byte)2, -1), Told(w, 1).Select(m => (m.ShipId, m.EngineStep, m.OfflineMount)).Single());
        mine.SetFraction(1f);
        w.Tick(5);
        Assert.Equal(0, Told(w, 1)[^1].EngineStep);
        Assert.Equal(2, Told(w, 1).Count);
        Assert.Empty(Told(w, 2));                                   // the enemy sees nothing new
    }

    // ── the server ───────────────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_pilots_reported_speed_is_held_to_the_damaged_engines_after_a_grace_time()
    {
        var f = new Field();
        float whole = f.Target.MovementSpeedLimit();
        f.Hit(Engine, 0.36f);
        Assert.Equal(whole, f.Target.MovementSpeedLimit(), 2);      // a pose sent before the pilot knew
        f.Step((int)(PartDamageRules.SpeedGraceSeconds / 0.05) + 2);
        Assert.InRange(f.Target.MovementSpeedLimit(), 0.5f * whole, 0.52f * whole);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Without_the_ruleset_the_server_keeps_no_points_and_sends_nothing()
    {
        using var w = new World(null);
        var (human, hive, _) = w.Fight();
        Assert.Null(w.Mission.PartDamage);
        Assert.Null(w.Mission.HitContacts);
        w.Hit(human, hive, 0.4f);
        w.Tick(20);
        Assert.Null(human.PartDamage);
        Assert.DoesNotContain(w.Wire, p => FedPacket.Unpack(Convert.FromHexString(p.Hex)).Any(m => FedMessageHeader.Read(m).Fmid == PartDamageUpdate.Fmid));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_client_that_does_not_know_the_ruleset_is_told_so()
    {
        using var w = Ruled();
        w.Send(5, new LogonRequest { CharacterName = "P", CDKey = "", MissionPassword = "", FedsrvVer = LogonRequest.MsgVer, Time = 1u,
            DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 1ul, DrmHash = "x" });
        var ack = LogonAck.Decode(w.SentTo(5, LogonAck.Fmid)[^1]);
        Assert.False(ack.FValidated);
        Assert.Contains("modern-1", ack.CharNameOrFailureReason);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_server_without_ship_models_starts_and_names_the_hulls_without_part_damage()
    {
        Require.Artwork();
        string dir = Path.Combine(Path.GetTempPath(), $"ma045-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var console = Console.Out;
        var log = new StringWriter();
        try
        {
            foreach (string file in Directory.EnumerateFiles(TestArtRoot.Value))
                if (!file.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) File.CreateSymbolicLink(Path.Combine(dir, Path.GetFileName(file)), file);
            Console.SetOut(log);
            using var w = new World(null, configure: c => { c.ArtPath = dir; c.Games[0].Ruleset = "modern-1"; });
            Console.SetOut(console);
            Assert.All(w.Mission.Core.HullTypes.Values, h => Assert.Null(w.Mission.PartDamage!.PointsOf(h)));
        }
        finally { Console.SetOut(console); Directory.Delete(dir, true); }
        Assert.Contains("engines and guns take damage on 0 of", log.ToString());
        Assert.Contains("part damage is off, no ship model: ", log.ToString());
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_real_core_has_points_for_scout_fighter_and_bomber()
    {
        using var w = Ruled();
        foreach (string name in new[] { "Scout", "Fighter/Bomber", "Bomber" })
            Assert.Contains(w.Mission.Core.HullTypes.Values, h => h.Name == name && w.Mission.PartDamage!.PointsOf(h) is not null);
    }

    [Fact]
    public void A_listed_server_refuses_the_prototype()
    {
        new GameConfig { Ruleset = "modern-1" }.ValidateRuleset();
        Assert.Contains("prototype", Assert.Throws<InvalidDataException>(() => new GameConfig { Ruleset = "modern-1" }.ValidateRuleset(listed: true)).Message);
        new GameConfig { Ruleset = "modern-0" }.ValidateRuleset(listed: true);
    }
}
