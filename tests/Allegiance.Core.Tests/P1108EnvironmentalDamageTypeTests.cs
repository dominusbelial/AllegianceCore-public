using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

// Native Igc/shipIGC.cpp:368-423; igc.h:558-564. Fast by default.
[Collection("LiveNetwork")]
public sealed class P1108EnvironmentalDamageTypeTests
{
    private sealed class Site : IIgcSite
    {
        internal readonly List<(byte Type, float Amount, float Leakage, IModelIgc? Launcher)> Hits = [];
        internal int ProjectileHits, VictimHits;
        public void DamageShipEvent(double now, IShipIgc ship, IModelIgc? launcher, byte type,
            float amount, float leakage, Vector3 p1, Vector3 p2) => Hits.Add((type, amount, leakage, launcher));
        public void ProjectileHitEvent(Projectile p, Vector3 impact, Vector3 normal,
            float radius, short targetId, short clusterId, bool absorbedByShield) => ProjectileHits++;
        public void VictimDamagedEvent(short attackerShipId, short victimShipId, float damage) => VictimHits++;
    }

    private static Ship Add(Mission mission, short id = 1, short side = 0, byte pilot = Ship.PilotTypePlayer)
    {
        var hull = mission.Core.HullTypes.Values.First() with
        {
            HabmCapabilities = 0, HitPoints = 1000, RechargeRate = 0, Thrust = 0,
            Length = 1, DefenseType = 1, MaxWeapons = 0, MaxFixedWeapons = 0, Hardpoints = []
        };
        var ship = new Ship(id, hull, new(4000, 4000, 0), Vector3.Zero, Orientation.Identity)
        { SideId = side, PilotType = pilot };
        mission.PlaceShip(ship, mission.Sectors[0]);
        return ship;
    }

    private static void Configure(Mission mission, bool bounds = false, bool overrideMatrix = true)
    {
        var fc = mission.Core.Constants.FloatConstants;
        fc[0] = .5f; fc[1] = 1000; fc[2] = 1; fc[5] = .1f;
        fc[36] = 1; fc[37] = 0; fc[38] = 1;
        mission.CrowdingPenaltyEnabled = !bounds;
        if (!bounds) fc[1] = 10000; // crowding fixture stays inside the universe
        if (overrideMatrix)
        {
            mission.Core.Constants.DamageConstants[0][1] = .5f;
            mission.Core.Constants.DamageConstants[0][2] = 2f;
        }
        var ga = Enumerable.Repeat(1f, GlobalAttributeSet.Count).ToArray();
        ga[GlobalAttributeSet.MaxArmorShip] = 2;
        ga[GlobalAttributeSet.MaxShieldShip] = 3;
        mission.Sides[0].GlobalAttributes = new GlobalAttributeSet(ga);
    }

    private static void Shield(Mission mission, Ship ship, float fraction)
    {
        var part = mission.Core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Shield) with
        { Type = new DataPartTypeIGC.Shield(0, 500, 2, 0, 0) };
        ship.MountPart(part, 1, 0, 255);
        ship.SetShieldFraction(fraction);
    }

    private static void AssertCollision(byte type)
    {
        // Literal expectations deliberately independent of the shared production constant.
        Assert.Equal((byte)0xe0, type);
        Assert.Equal(0, type & 0x1f);
        Assert.Equal(0x20, type & 0x20); // NoWarn
        Assert.Equal(0x40, type & 0x40); // NoDebris
        Assert.Equal(0x80, type & 0x80); // NoFlare
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(false, 0f, .95f, 0f)]
    [InlineData(true, 1f, 1f, .5333333f)]
    [InlineData(true, .2f, .93125f, 0f)]
    [InlineData(true, 0f, .9125f, 0f)]
    public void Crowding_delivers_collision_flags_with_identical_row_zero_damage_and_split(
        bool shield, float initialShield, float expectedHull, float expectedShield)
    {
        Require.Artwork();
        var site = new Site(); var mission = P629SectorPenaltyTests.Domain(site);
        Configure(mission);
        var ship = Add(mission);
        if (shield) Shield(mission, ship, initialShield);
        var incoming = new List<(HitKind Kind, float Amount)>();
        mission.ObserveIncomingDamage = (_, kind, amount) => incoming.Add((kind, amount));

        // The old type-zero path is an independent control with the same loaded core/GA.
        var controlSite = new Site(); var control = P629SectorPenaltyTests.Domain(controlSite);
        Configure(control);
        var reference = Add(control);
        if (shield) Shield(control, reference, initialShield);
        float amount = .1f * (2000 + (shield ? 1500 : 0));
        reference.ReceiveDamage(0, amount, .1, ship.Position, Vector3.Zero, null);

        mission.Sectors[0].Update(.1);
        var hit = Assert.Single(site.Hits);
        AssertCollision(hit.Type);
        Assert.Equal(amount, hit.Amount, 4);
        Assert.Null(hit.Launcher);
        Assert.Equal(Assert.Single(controlSite.Hits).Leakage, hit.Leakage);
        Assert.Equal(reference.Fraction, ship.Fraction);
        Assert.Equal(expectedHull, ship.Fraction, 6);
        if (shield)
        {
            Assert.Equal(reference.ShieldFraction, ship.ShieldFraction);
            Assert.Equal(expectedShield, ship.ShieldFraction, 6);
        }
        Assert.Equal((HitKind.Crowding, amount), Assert.Single(incoming));
        Assert.Equal(ShipWarningMask.CrowdedSector, ship.WarningMask);
        // Neither penalty goes through the projectile cue that feeds sparks/flares/sounds.
        Assert.Equal(0, site.ProjectileHits);
        Assert.Equal(0, site.VictimHits);
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(1f)] [InlineData(1.21f)] [InlineData(2.5f)]
    public void Bounds_delivers_collision_flags_with_identical_direct_hull_loss_and_untouched_shield(float bound)
    {
        Require.Artwork();
        var site = new Site(); var mission = P629SectorPenaltyTests.Domain(site);
        Configure(mission, bounds: true);
        mission.Core.Constants.FloatConstants[2] = bound;
        var ship = Add(mission); Shield(mission, ship, .8f); ship.SetFraction(.8f);
        ship.Position = new(0, 0, 1000 * MathF.Sqrt(bound)); // r² = 4 * boundary²
        int observations = 0;
        mission.ObserveIncomingDamage = (_, _, _) => observations++;

        mission.Sectors[0].Update(.1);
        var hit = Assert.Single(site.Hits);
        AssertCollision(hit.Type);
        Assert.Equal(.006f, hit.Amount, 6); // native dt * (4 - 1) / 50
        Assert.Equal(hit.Amount, hit.Leakage);
        Assert.Null(hit.Launcher);
        Assert.Equal(.794f, ship.Fraction, 6); // unaffected by armor row's .5 multiplier
        Assert.Equal(.8f, ship.ShieldFraction);
        Assert.Equal(ShipWarningMask.OutOfBounds, ship.WarningMask);
        Assert.Equal(0, observations); // native bounds bypasses ReceiveDamage
        Assert.Equal(0, site.ProjectileHits);
        Assert.Equal(0, site.VictimHits);
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void Environmental_kills_keep_server_cause_labels_loss_tallies_and_credit(bool bounds, bool priorAttacker)
    {
        Require.Artwork();
        var saved = Console.Out;
        using var log = new StringWriter(); Console.SetOut(log);
        try
        {
            using var server = new Srv { SpawnInitialMinersAtBoot = false };
            server.Boot(new ServerConfig
            {
                ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0,
                Games = [new() { Name = "P1108", Map = "XXV_simple.igc", Teams = 2,
                    CivIds = [1, 3], SideNames = ["A", "B"] }],
            });
            var mission = server.Missions.Single(); mission.Stage = MissionStage.Started;
            // A server can share its cached core with other missions. SetFloatConstant
            // detaches this mission's float array; only private-core tests override the matrix.
            var sharedCore = mission.Core;
            var sharedFloats = (float[])sharedCore.Constants.FloatConstants.Clone();
            var sharedRowZero = (float[])sharedCore.Constants.DamageConstants[0].Clone();
            mission.SetFloatConstant(0, sharedCore.Constants.FloatConstants[0]);
            Assert.NotSame(sharedCore, mission.Core);
            Assert.NotSame(sharedCore.Constants.FloatConstants, mission.Core.Constants.FloatConstants);
            Configure(mission, bounds, overrideMatrix: false);
            var ship = Add(mission);
            if (bounds) ship.Position = new(0, 0, 2000); // r² = 16 * boundary²; .03 hull loss per .1 s
            var attacker = Add(mission, 2, 1, Ship.PilotTypeMiner); // no crowding damage on attacker
            attacker.Position = new(5000, 5000, 0);
            if (priorAttacker)
                ship.ReceiveDamage(0, 1, 0, ship.Position, ship.Position, attacker);
            double lastReport = ship.LastDamageReport;
            var damaged = server.Host.ShipDamaged;
            var delivered = new List<byte>();
            server.Host.ShipDamaged = (s, launcher, now, type, amount) =>
            { if (ReferenceEquals(s, ship)) delivered.Add(type); damaged?.Invoke(s, launcher, now, type, amount); };
            IModelIgc? credit = null;
            var killed = server.Host.ShipKilled;
            server.Host.ShipKilled = (now, s, launcher, amount, p1, p2) =>
            { if (ReferenceEquals(s, ship)) credit = launcher; killed?.Invoke(now, s, launcher, amount, p1, p2); };
            mission.Sectors[0].Update(.1);
            AssertCollision(Assert.Single(delivered));
            Assert.Equal(lastReport, ship.LastDamageReport);
            Assert.DoesNotContain("under attack", log.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Watch your fire", log.ToString());
            ship.SetFraction(.001f);
            mission.Sectors[0].Update(.2);

            AssertCollision(ship.KillingHit.DamageType);
            var kind = bounds ? HitKind.OutOfBounds : HitKind.Crowding;
            var label = bounds ? "outofbounds" : "crowding";
            Assert.Equal(kind, ship.KillingHit.Kind);
            // B-13 — the kill handler re-derives the credit from the victim's
            // damage-track leader (FedSrv.CPP:11644-11654), so a leaked prior
            // attacker is credited for an out-of-bounds death too. Before B-13 the
            // bounds kill passed NULL and awarded no killer at all.
            bool credited = priorAttacker;
            Assert.Same(credited ? attacker : null, credit);
            Assert.Equal(credited ? 1 : 0, mission.Sides.Single(s => s.Id == 1).Kills);
            Assert.Equal(1, mission.Sides[0].Deaths);
            Assert.Equal(0, mission.Sides[0].Ejections);
            Assert.Contains($"killed {label} 1", mission.ShipLossSummary()[0]);
            var killLine = Assert.Single(log.ToString().Split('\n'), l => l.StartsWith($"[kill] ship {ship.Id} "));
            Assert.Contains($"via {label} dmgtype 224 sector", killLine);
            Assert.Contains(credited ? "by ship 2" : "by none", killLine);
            Assert.Single(delivered); // lethal path raises KillShipEvent, not DamageShipEvent
            Assert.Equal(lastReport, ship.LastDamageReport); // environmental damage generates no attack alert
            Assert.Equal(sharedFloats, sharedCore.Constants.FloatConstants);
            Assert.Equal(sharedRowZero, sharedCore.Constants.DamageConstants[0]);
        }
        finally { Console.SetOut(saved); }
    }
}
