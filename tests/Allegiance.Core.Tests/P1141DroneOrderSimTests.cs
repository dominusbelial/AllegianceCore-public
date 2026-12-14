using System.Reflection;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;
using Host = global::Allegiance.Server.ServerHost;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1141 — drone/ship order parity, sim-level items (D-01, D-03, D-05, D-06,
/// D-09, D-11, D-12, D-13, D-14). Each test drives the real Core objects
/// (<see cref="Mission"/>, <see cref="Sector.Update"/>, the ship tick) on a
/// synthetic two-cluster mission built from the artwork core, so the assertions
/// are about the sim rule and not about the wire.
/// </summary>
[Trait("Requires", "Artwork")]
public sealed class P1141DroneOrderSimTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly short TeleportUnload = 0x800; // c_sabmTeleportUnload, igc.h:755

    private static object? Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, Hidden)!.Invoke(target, args);

    private static object? Field(object target, string name) =>
        target.GetType().GetField(name, Hidden | BindingFlags.Static)?.GetValue(target);

    internal sealed class Rig
    {
        public readonly Mission Mission;

        public Rig(int sectors = 2)
        {
            Require.Artwork();
            var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc")));
            var clusters = Enumerable.Range(0, sectors)
                .Select(i => DataClusterIGC.Decode(new byte[DataClusterIGC.Size]) with { ClusterId = (short)i, Name = $"S{i}" })
                .ToArray();
            var civ = core.Civilizations.Keys.First();
            Mission = Mission.Assemble(core, MissionMap.FromLists(clusters, [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], new NullIgcSite(),
                initialTime: 1000);
            Mission.Stage = MissionStage.Started;
            foreach (var side in Mission.Sides) side.GlobalAttributes = GlobalAttributeSet.Identity;
        }

        public Sector Sector(short id) => Mission.Sectors.First(s => s.Id == id);

        private DataStationTypeIGC Type(short typeId, short abilities)
        {
            var type = Mission.Core.StationTypes.Values.First() with
            {
                SabmCapabilities = abilities,
                StationTypeId = typeId,
            };
            ((IDictionary<short, DataStationTypeIGC>)Mission.Core.StationTypes)[typeId] = type;
            return type;
        }

        public Station Station(short id, short side, short sector, float x, short abilities)
        {
            var type = Type((short)(7000 + id), abilities);
            var data = DataStationIGC.Decode(new byte[DataStationIGC.Size]) with
            {
                StationId = id, StationTypeId = type.StationTypeId, SideId = side,
                ClusterId = sector, Position = [x, 0, 0], Name = $"Synthetic {id}",
            };
            var station = new Station(data, type);
            Mission.PlaceStation(station, Sector(sector));
            return station;
        }

        public Ship PlaceShip(short id, short side, short sector, Vector3 position, short habm,
            byte pilotType, bool npc = true, float scannerRange = 1000f)
        {
            var hull = Mission.Core.HullTypes.Values.First() with
            {
                Mass = 100, Thrust = 1, Speed = 100, MaxEnergy = 1000, MaxAmmo = 1000, RechargeRate = 0,
                HitPoints = 1000, Length = 10, HabmCapabilities = habm, ScannerRange = scannerRange,
                Signature = 1, MaxFixedWeapons = 0, MaxWeapons = 0,
                Hardpoints = [new(0, 0, "", "", short.MaxValue, true)],
            };
            var ship = new Ship(id, hull, position, Vector3.Zero, Orientation.Identity)
            {
                SideId = side, IsNpc = npc, PilotType = pilotType,
            };
            Mission.PlaceShip(ship, Sector(sector));
            ship.InitClock(1000);
            return ship;
        }

        public Asteroid Rock(short id, short sector, Vector3 position, short caps, float ore = 1000f)
        {
            var data = new DataAsteroidIGC(1, [position.X, position.Y, position.Z],
                [0, 1, 0], [1, 0, 0], [0, 0, 0, 1], ore, 1000, caps,
                id, 1000, 60, "roid.mdl", "", "", sector, $"rock {id}", 0);
            var rock = new Asteroid(data);
            Mission.PlaceAsteroid(rock, Sector(sector));
            return rock;
        }
    }

    // ── D-01: full miner keeps the mine order ("will come back") ─────────────

    /// <summary>D-01 ⭐ — native shipIGC.cpp:2224-2233 decides the sell leg from
    /// inside the mining tick with the asteroid still the plan target: a rock
    /// that still holds half a capacity leaves <c>c_cmdAccepted</c> as the mine
    /// order ("will come back") and only a nearly mined-out rock replaces it.
    /// Driven through the REAL tick (<see cref="Sector.Update"/>) — the old port
    /// code nulled <see cref="Ship.MiningAsteroidTarget"/> before the decision,
    /// so this assertion (target kept) failed there.</summary>
    [SkippableFact]
    public void Full_miner_runs_the_sell_decision_from_the_tick_and_keeps_the_mine_order()
    {
        var rig = new Rig();
        var sector = rig.Sector(0);
        rig.Station(310, 0, 0, 900f, DataStationTypeIGC.SabmUnload);
        var rock = rig.Rock(6401, 0, Vector3.Zero, DataAsteroidIGC.AabmMineHe3);
        rock.SetOreWithFraction(0.75f, false);                       // plenty left: native "will come back"
        var miner = rig.PlaceShip(100, 0, 0, Vector3.Zero, 0, Ship.PilotTypeMiner);
        miner.MineCapacityOverrideUnits = 100f;
        miner.Ore = 100f;                                            // a full bag
        miner.MiningAsteroidTarget = rock;

        sector.Update(1000.1);                                       // the real NPC tick (ValidateNpcPlan)

        Assert.Equal(100f, miner.Ore);
        Assert.NotNull(miner.PlanTarget);                            // the sell leg became the plan
        Assert.Equal(OrderChange.CidGoto, miner.PlanCommandId);
        Assert.Same(rock, miner.MiningAsteroidTarget);               // native: c_cmdAccepted unchanged
        Console.WriteLine($"P1141-D01: full miner tick → sell plan at station {miner.PlanTarget?.StationId}, mine order kept on rock {rock.Data.AsteroidId}");
    }

    /// <summary>D-01 (second half) — a rock the miner actually emptied
    /// (<c>GetOre() &lt; capacity * 0.5</c>) replaces the accepted mine order
    /// with the sell (shipIGC.cpp:2226-2227), so the target IS cleared. Same
    /// real tick.</summary>
    [SkippableFact]
    public void Tapped_out_rock_replaces_the_mine_order_with_the_sell()
    {
        var rig = new Rig();
        var sector = rig.Sector(0);
        var station = rig.Station(311, 0, 0, 900f, DataStationTypeIGC.SabmUnload);
        var rock = rig.Rock(6402, 0, Vector3.Zero, DataAsteroidIGC.AabmMineHe3);
        rock.SetOreWithFraction(0.02f, false);                       // 20 ore, capacity 100 → nearly mined out
        var miner = rig.PlaceShip(101, 0, 0, Vector3.Zero, 0, Ship.PilotTypeMiner);
        miner.MineCapacityOverrideUnits = 100f;
        miner.Ore = 100f;
        miner.MiningAsteroidTarget = rock;

        sector.Update(1000.1);

        Assert.Null(miner.MiningAsteroidTarget);
        Assert.Null(miner.PlanTarget);
        Assert.Equal(station.Data, miner.AcceptedTarget);             // the sell replaced the accepted mine order
        Assert.Equal(OrderChange.CidGoto, miner.AcceptedCommandId);
        Console.WriteLine($"P1141-D01b: tapped-out rock {rock.Data.AsteroidId} → accepted sell at station {miner.AcceptedTarget?.StationId}");
    }

    // ── D-03: a rock lost to a new enemy cluster ──────────────────────────────

    /// <summary>D-03 — <c>CsideIGC::HandleNewEnemyCluster</c> (sideigc.cpp:370-397)
    /// drops a miner's orders whose target sits in the newly hostile cluster;
    /// a miner's plan IS its asteroid (shipIGC.cpp:1955), so the mining target
    /// must go with it. The old port cleared only the command slots.</summary>
    [SkippableFact]
    public void Newly_hostile_cluster_clears_the_mining_target()
    {
        var rig = new Rig();
        var home = rig.Sector(0);
        var remote = rig.Sector(1);
        var rock = rig.Rock(6411, 1, Vector3.Zero, DataAsteroidIGC.AabmMineHe3);
        // The miner sits in ANOTHER cluster with its plan pointing into Remote.
        var miner = rig.PlaceShip(110, 0, 0, new Vector3(10, 0, 0), 0, Ship.PilotTypeMiner);
        miner.MiningAsteroidTarget = rock;
        Assert.Same(rock, miner.MiningAsteroidTarget);
        // A side-0 scout in Remote is the scanner that discovers the station.
        rig.PlaceShip(111, 0, 1, new Vector3(400, 0, 0), 0, Ship.PilotTypeWingman);
        // An enemy station appears in Remote; side 0's scanner sees it for the
        // first time on this sweep.
        var hostile = rig.Station(320, 1, 1, 500f, DataStationTypeIGC.SabmUnload);
        Assert.False(hostile.SideVisibility.SeenBySide(0), "precondition: the station is new to side 0");

        remote.ResolveCrossSideVisibility();

        Assert.True(hostile.SideVisibility.SeenBySide(0), "precondition: the sweep revealed the station to side 0");
        Assert.Null(miner.MiningAsteroidTarget);
        Console.WriteLine($"P1141-D03: side-0 miner with a plan into the newly hostile cluster lost rock {rock.Data.AsteroidId} (mining target cleared)");
        _ = home;
    }

    // ── D-05: a cross-sector target the side can see is not dropped ───────────

    /// <summary>D-05 — native's unseen-attack branch is gated on
    /// <c>!CanSee(target)</c> (shipIGC.cpp:2706-2707), and <c>CanSee</c> is
    /// side-visibility OR own scanner (shipIGC.h:380-389): an enemy another
    /// sector away that the side can SEE stays a live attack. The old port
    /// dropped every cross-sector target on the bare cluster difference.</summary>
    [SkippableFact]
    public void Side_visible_cross_sector_attack_survives_the_travel_leg()
    {
        var rig = new Rig();
        var home = rig.Sector(0);
        var remote = rig.Sector(1);
        var wing = rig.PlaceShip(120, 0, 0, Vector3.Zero, 0, Ship.PilotTypeWingman);
        var enemy = rig.PlaceShip(121, 1, 1, new Vector3(50, 0, 0), 0, Ship.PilotTypeWingman);
        enemy.SideVisibility.SetSideVisibility(0, true);              // side 0 has seen this enemy
        wing.SetWingmanAttackOrder(enemy);
        Assert.Same(enemy, wing.AttackTarget);

        Call(wing, "UpdateWingmanTravel", 1000.5);

        Assert.Same(enemy, wing.AttackTarget);
        Console.WriteLine("P1141-D05: side-visible enemy in another sector kept as the accepted attack");
        _ = home;
        _ = remote;
    }

    /// <summary>D-05 (control) — an enemy the side can NOT see and no aleph
    /// leads to it: native unsets the plan and, when accepted == plan, the
    /// accepted order too (shipIGC.cpp:2731-2741).</summary>
    [SkippableFact]
    public void Unseen_cross_sector_attack_is_still_unset()
    {
        var rig = new Rig();
        var wing = rig.PlaceShip(122, 0, 0, Vector3.Zero, 0, Ship.PilotTypeWingman);
        var enemy = rig.PlaceShip(123, 1, 1, new Vector3(50, 0, 0), 0, Ship.PilotTypeWingman);
        wing.SetWingmanAttackOrder(enemy);

        Call(wing, "UpdateWingmanTravel", 1000.5);

        Assert.Null(wing.AttackTarget);
        Console.WriteLine("P1141-D05b: unseen cross-sector enemy unset (native !handled branch)");
    }

    // ── D-06: the repair-capable SHIP search uses c_habmCarrier ───────────────

    /// <summary>D-06 — <c>FindTarget</c> interprets a station ability for OT_ship
    /// targets as a hull capability (common.cpp:541-557: c_sabmRepair →
    /// c_habmCarrier = 0x400). The old port tested the STATION bit 0x40 on a
    /// hull, so a real carrier was never found.</summary>
    [SkippableFact]
    public void Retreat_repair_destination_finds_a_carrier_by_its_hull_bit()
    {
        var rig = new Rig();
        var sector = rig.Sector(0);
        var wing = rig.PlaceShip(130, 0, 0, Vector3.Zero, DataHullTypeIGC.HabmLandOnCarrier, Ship.PilotTypeWingman);
        var carrier = rig.PlaceShip(131, 0, 0, new Vector3(400, 0, 0), DataHullTypeIGC.HabmCarrier, Ship.PilotTypeCarrier);

        var (station, found) = ((DataStationIGC?, Ship?))Call(wing, "FindRetreatRepairDestination")!;

        Assert.Null(station);
        Assert.Same(carrier, found);
        Console.WriteLine($"P1141-D06: retreat repair picked carrier {found!.Id} by c_habmCarrier");
        _ = sector;
    }

    // ── D-09: a commanded goto to a refinery teleport-unloads ────────────────

    /// <summary>D-09 — native teleport-unloads whenever the miner's PLAN is a
    /// goto to a <c>c_sabmTeleportUnload</c> station (shipIGC.cpp:1969-1992).
    /// A player-issued goto cascades into that plan natively, but the port
    /// keeps it on <see cref="Ship.GotoWaypoint"/> and cleared PlanTarget, so a
    /// COMMANDED goto never unloaded. Old code: <c>Ore</c> stayed full.</summary>
    [SkippableFact]
    public void Commanded_goto_to_a_refinery_teleport_unloads()
    {
        var rig = new Rig();
        var sector = rig.Sector(0);
        var station = rig.Station(330, 0, 0, 300f, TeleportUnload);
        var miner = rig.PlaceShip(140, 0, 0, new Vector3(310, 0, 0), 0, Ship.PilotTypeMiner);
        miner.MineCapacityOverrideUnits = 100f;
        miner.Ore = 100f;
        miner.SetGoto(new GotoOrder(GotoKind.Waypoint, sector.Id, station.Center, station.StationId,
            IgcObjectType.Station, station.StationId));
        Assert.Null(miner.PlanTarget);                               // SetGoto cleared the station plan

        miner.PreplotMove(1000.1);                                   // TryTeleportUnload runs here

        Assert.Equal(0f, miner.Ore);
        Assert.Null(miner.GotoWaypoint);
        Console.WriteLine($"P1141-D09: commanded goto to refinery {station.StationId} teleport-unloaded {100f:0} ore");
    }

    // ── D-11: the wingman scanner's rear ×4 ──────────────────────────────────

    /// <summary>D-11 — native measures the displacement in the ship's local frame
    /// and multiplies the rear component by four (shipIGC.h:358-363), so a
    /// target directly astern is only seen within a quarter of the spherical
    /// range. Old code used a plain sphere (<see cref="VisibilityMath.InDetectRange"/>).</summary>
    [SkippableFact]
    public void Wingman_scanner_sees_a_quarter_of_the_sphere_astern()
    {
        var rig = new Rig();
        var sector = rig.Sector(0);
        var wing = rig.PlaceShip(150, 0, 0, Vector3.Zero, 0, Ship.PilotTypeWingman, scannerRange: 1000f);
        float radius = VisibilityMath.DetectionRadius(0.5f * wing.HullType.Length, wing.EffectiveScannerRange(),
            0.5f * wing.HullType.Length, wing.EffectiveSignature);
        Assert.True(radius > 100f);
        float distance = radius * 0.7f;                              // inside the sphere, outside radius/4
        var ahead = rig.PlaceShip(151, 1, 0, wing.Orientation.GetForward() * distance, 0, Ship.PilotTypeWingman);
        Assert.True((ahead.Position - wing.Position).Length() < radius, "precondition: the front target is in the sphere");

        bool front = (bool)Call(wing, "CanSeeForTest", ahead)!;
        ahead.Position = wing.Position - wing.Orientation.GetForward() * distance;   // directly astern
        bool rear = (bool)Call(wing, "CanSeeForTest", ahead)!;

        Assert.True(front, "a target at 0.7 r ahead must be in the scanner");
        Assert.False(rear, "a target at 0.7 r astern is outside the ×4 rear limit (r/4)");
        Console.WriteLine($"P1141-D11: scanner radius {radius:0} u — ahead visible, astern at {distance:0} u invisible (native rear ×4)");
        _ = sector;
    }

    // ── D-12: the miner rock search uses the BASE He3 capacity ───────────────

    /// <summary>D-12 — the least-targeted/quarter-load rejection uses
    /// <c>capacity = GetFloatConstant(c_fcidCapacityHe3)</c> with NO side
    /// mining-capacity GA (common.cpp:534-536,608-611). The old port scaled it
    /// by <see cref="GlobalAttributeSet.MiningCapacity"/>, so a mining-capacity
    /// development made miners ignore rocks native still accepts.</summary>
    [SkippableFact]
    public void Minable_rock_search_uses_the_base_capacity_not_the_side_attribute()
    {
        var rig = new Rig();
        var sector = rig.Sector(0);
        var miner = rig.PlaceShip(160, 0, 0, Vector3.Zero, 0, Ship.PilotTypeMiner);
        var side = rig.Mission.Sides.First(s => s.Id == 0);
        var ga = side.GlobalAttributes.ToArray();
        ga[GlobalAttributeSet.MiningCapacity] = 4f;                  // a mining-capacity development
        side.GlobalAttributes = GlobalAttributeSet.FromArray(ga);
        float baseCapacity = rig.Mission.Core.Constants.FloatConstants[7];
        var rock = rig.Rock(6421, 0, new Vector3(100, 0, 0), DataAsteroidIGC.AabmMineHe3);
        rock.SetOreWithFraction(0.5f * baseCapacity / rock.OreMax, false);

        var found = miner.FindNearestMinableAsteroid();

        Assert.Same(rock, found);
        Console.WriteLine($"P1141-D12: base capacity {baseCapacity:0} (side GA ×4 ignored) → rock with {rock.OreRemaining:0} ore accepted");
        _ = sector;
    }

    // ── D-13: the defend cooldown survives a plan write as 0 ─────────────────

    /// <summary>D-13 — native sets <c>m_checkCooldown = 200</c> BEFORE the defend
    /// scan (shipIGC.cpp:2687) and the scan's <c>SetCommand(c_cmdPlan, …)</c>
    /// (the closer-threat retarget, :2389) resets it to 0 (shipIGC.h:763). The
    /// old port wrote 200 in a <c>finally</c>, overwriting the reset.</summary>
    [SkippableFact]
    public void Defend_retarget_leaves_the_shared_cooldown_reset()
    {
        var rig = new Rig();
        var wing = rig.PlaceShip(170, 0, 0, Vector3.Zero, 0, Ship.PilotTypeWingman, scannerRange: 20000f);
        var charge = rig.PlaceShip(171, 0, 0, new Vector3(4000, 0, 0), 0, Ship.PilotTypeWingman);
        var far = rig.PlaceShip(172, 1, 0, new Vector3(7000, 0, 0), 0, Ship.PilotTypeWingman);
        var closer = rig.PlaceShip(173, 1, 0, new Vector3(4500, 0, 0), 0, Ship.PilotTypeWingman);
        wing.DefendTarget = charge;
        wing.AttackTarget = far;                                     // 3000 u from the charge (> 2200, :2382)
        Assert.True(closer.Position.X < far.Position.X);

        Call(wing, "UpdateWingmanDefend");

        Assert.Same(closer, wing.AttackTarget);                      // the closer-threat retarget fired
        Assert.Equal(0, (int)Field(wing, "_wingmanCheckCooldown")!);
        Console.WriteLine($"P1141-D13: defend retarget to {closer.Id} reset the shared cooldown to 0");
    }

    // ── D-14: the escort afterburner latch ───────────────────────────────────

    /// <summary>D-14 — while the defend cooldown holds, native carries the tick's
    /// afterburner input into <c>bWingmanUseAfterburner</c>
    /// (shipIGC.cpp:2683-2686) and applies it after movement when the throttle
    /// is full (:2832-2835). The old port had no latch at all.</summary>
    [SkippableFact]
    public void Defending_wingman_latches_the_afterburner_input()
    {
        var rig = new Rig();
        var wing = rig.PlaceShip(180, 0, 0, Vector3.Zero, 0, Ship.PilotTypeWingman);
        var charge = rig.PlaceShip(181, 0, 0, new Vector3(500, 0, 0), 0, Ship.PilotTypeWingman);
        wing.DefendTarget = charge;
        wing.StateM |= ShipControlState.AfterburnerButton;
        Set(wing, "_wingmanCheckCooldown", 5);

        Call(wing, "UpdateWingmanDefend");

        Assert.Equal(4, (int)Field(wing, "_wingmanCheckCooldown")!);
        Assert.NotNull(typeof(Ship).GetField("_wingmanUseAfterburner", Hidden));
        Assert.True((bool)Field(wing, "_wingmanUseAfterburner")!);
        Console.WriteLine("P1141-D14: defending wingman latched bWingmanUseAfterburner from the tick's boost input");
    }

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, Hidden)!.SetValue(target, value);
}
