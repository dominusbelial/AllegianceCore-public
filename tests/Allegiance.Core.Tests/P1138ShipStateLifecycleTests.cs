using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;
using Host = global::Allegiance.Server.ServerHost;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1138 — the ship-state lifecycle parity pass: the individual resets native
/// performs when a ship's <b>hull changes</b> (<c>CshipIGC::SetBaseHullType</c>,
/// <c>Igc/shipIGC.cpp:1352-1455</c>), when it <b>changes cluster</b> /
/// <b>docks</b> (<c>SetCluster</c> <c>Igc/shipIGC.h:200-214</c>; <c>SetStation</c>
/// <c>Igc/shipIGC.h:423-498</c>) and when its <b>cloak part</b> changes mount
/// (<c>CcloakIGC::SetMountID</c>, <c>Igc/cloakigc.cpp:151-159</c>).
/// <list type="number">
/// <item><b>A-03</b> — a hull swap and every cluster move clear the active
/// ripcord (<c>SetRipcordModel(NULL)</c>, <c>shipIGC.cpp:1403</c> /
/// <c>shipIGC.h:207-210</c>); the port kept it, so a pod or a warping ship
/// stayed armed and the countdown teleported it to the stale anchor.</item>
/// <item><b>A-08</b> — changing a cloak part's mount runs <c>Deactivate()</c>
/// (<c>cloakigc.cpp:151-159</c>), restoring full visibility instantly; the port
/// kept the old emitter/ramp across a swap.</item>
/// <item><b>A-09</b> — the round-robin launch-slot counter resets to 0 on a hull
/// swap (<c>m_nextLaunchSlot = 0</c>, <c>shipIGC.cpp:1432</c>).</item>
/// <item><b>B-01</b> — the collision body is re-loaded for the new hull on every
/// swap (<c>Load(...)</c>, <c>shipIGC.cpp:1411-1417</c>); the port cached the
/// first hull's resolved <c>.cvh</c> on a reused Ship object forever.</item>
/// <item><b>B-03</b> — the damage track resets on dock (<c>shipIGC.h:453</c>) and
/// on a hull swap (<c>shipIGC.cpp:1357</c>), so a pod's death cannot be credited
/// to whoever hit the fighter hardest.</item>
/// </list>
/// The rig is a real <see cref="Mission"/> assembled from PCore001 with two
/// synthetic clusters (the P1137 anchor rig), a bare <see cref="Srv"/>/
/// <see cref="Host"/> pair, and — where geometry matters — the production
/// artwork collision-hull cache.
/// </summary>
[Trait("Requires", "Artwork")]
public sealed class P1138ShipStateLifecycleTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const short RipcordTarget = 0x40;      // c_habmIsRipcordTarget

    private static string ArtRoot => TestArtRoot.Value;

    private sealed class Rig
    {
        public readonly Mission Mission;
        private readonly Srv _server = new();

        public Rig(IIgcSite? site = null)
        {
            Require.Artwork();
            var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ArtRoot, "PCore001.igc")));
            var clusters = Enumerable.Range(0, 2)
                .Select(i => DataClusterIGC.Decode(new byte[DataClusterIGC.Size]) with { ClusterId = (short)i })
                .ToArray();
            var civ = core.Civilizations.Keys.First();
            Mission = Mission.Assemble(core, MissionMap.FromLists(clusters, [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], site ?? new NullIgcSite(),
                initialTime: 1000);
            Mission.Stage = MissionStage.Started;
            foreach (var side in Mission.Sides) side.GlobalAttributes = GlobalAttributeSet.Identity;
            Set(_server, "_host", new Host());
            Set(_server, "_missions", new List<Mission> { Mission });
        }

        public Sector Sector(short id) => Mission.Sectors.First(s => s.Id == id);

        /// <summary>A synthetic but structurally real hull record (the P1137
        /// anchor rig's shape): light, huge energy, ripcord-capable by the
        /// caller's capability mask.</summary>
        public DataHullTypeIGC Hull(short habm = 0) => Mission.Core.HullTypes.Values.First() with
        {
            Mass = 100, Thrust = 1, Speed = 1000, MaxEnergy = 1000, MaxAmmo = 1000, RechargeRate = 0,
            HitPoints = 1000, Length = 10, HabmCapabilities = habm, RipcordSpeed = 1, RipcordCost = 30,
            MaxFixedWeapons = 1, MaxWeapons = 1, CapacityDispenser = 1000,
            Hardpoints = [new(0, 0, "", "", short.MaxValue, true)], ScannerRange = 10000,
        };

        public Ship PlaceShip(short id, short side, short sector, float x, short habm = 0,
            bool npc = true, DataHullTypeIGC? hull = null)
        {
            var ship = new Ship(id, hull ?? Hull(habm), new(x, 0, 0), Vector3.Zero, Orientation.Identity)
            {
                SideId = side,
                IsNpc = npc,
                PilotType = npc ? Ship.PilotTypeWingman : Ship.PilotTypePlayer,
            };
            Mission.PlaceShip(ship, Sector(sector));
            ship.InitClock(1000);
            return ship;
        }

        public Ship.RipcordTarget? Anchor(Ship ship, Sector target) =>
            (Ship.RipcordTarget?)typeof(Srv).GetMethod("FindRipcordModel", Hidden)!.Invoke(_server, [ship, target]);
    }

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, Hidden)!.SetValue(target, value);

    private static Ship.RipcordTarget ActiveRipcord(short anchorShipId = 201) =>
        new((short)IgcObjectType.Ship, anchorShipId, 1);

    // ══ A-03 — ripcord survives nothing: hull swap, cluster move, dock ══════

    /// <summary>⭐ A-03 — a hull swap clears the active ripcord. Native
    /// <c>SetBaseHullType</c> calls <c>SetRipcordModel(NULL)</c>
    /// (<c>shipIGC.cpp:1403</c>) before re-loading the new hull, so a fighter
    /// that dies (the port's ChangeHull(lifepod), Server.Combat.cs) or is
    /// refitted cannot carry a live countdown into the next life. Before this
    /// fix the pod stayed armed and the countdown's UseRipcord teleported it to
    /// the dead fighter's anchor.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Hull_change_clears_an_active_ripcord()
    {
        Require.Artwork();
        var rig = new Rig();
        var ship = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);
        ship.SetRipcordModel(ActiveRipcord());
        Assert.True(ship.IsRipcordActive);

        ship.ChangeHull(rig.Hull(habm: 0));
        Assert.False(ship.IsRipcordActive, "the hull swap must clear the ripcord (shipIGC.cpp:1403)");
        Assert.Null(ship.RipcordModel);

        Console.WriteLine("P1138-A03: hull swap cleared the active ripcord (SetBaseHullType → SetRipcordModel(NULL), shipIGC.cpp:1403).");
    }

    /// <summary>⭐ A-03 — a cluster move clears the active ripcord. Native
    /// <c>SetCluster</c> calls <c>SetRipcordModel(NULL)</c> for any move into or
    /// out of a cluster (<c>shipIGC.h:200-210</c>); the port's warp transit
    /// (ServerHost's aleph move) and every relocation go through
    /// <see cref="Ship.Sector"/>. Before the fix the arriving ship kept the
    /// countdown and teleported back through the old anchor on the next tick.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Cluster_move_clears_an_active_ripcord()
    {
        Require.Artwork();
        var rig = new Rig();
        var from = rig.Sector(0);
        var to = rig.Sector(1);
        var ship = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);
        ship.SetRipcordModel(ActiveRipcord());
        Assert.True(ship.IsRipcordActive);

        // The ServerHost warp path's exact list edit: old.Remove / new.Add /
        // Ship.Sector = dest (ServerHost.cs, cfsship.cpp:134).
        from.Remove(ship);
        to.Add(ship);
        ship.Sector = to;

        Assert.Equal(to.Id, ship.Sector!.Id);
        Assert.False(ship.IsRipcordActive, "SetCluster must clear the ripcord (shipIGC.h:207-210)");

        Console.WriteLine("P1138-A03: cluster move cleared the active ripcord (SetCluster → SetRipcordModel(NULL), shipIGC.h:207-210).");
    }

    /// <summary>⭐ A-03 — docking clears the active ripcord. Native SetStation
    /// docks via <c>s-&gt;AddShip(this)</c>, which is <c>SetCluster(NULL)</c>
    /// (<c>stationIGC.cpp:282-285</c>) and therefore <c>SetRipcordModel(NULL)</c>
    /// (<c>shipIGC.h:207-210</c>). The port keeps docked ships in the sector's
    /// model list, so a berthed ship would otherwise keep ticking
    /// <c>Sector.ResolveRipcordCountdowns</c> and teleport out on launch.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Dock_clears_an_active_ripcord()
    {
        Require.Artwork();
        var rig = new Rig();
        var ship = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);
        ship.SetRipcordModel(ActiveRipcord());
        Assert.True(ship.IsRipcordActive);

        ship.StationId = 4242;   // SetStation → AddShip → SetCluster(NULL)
        Assert.False(ship.IsRipcordActive, "docking must clear the ripcord (SetStation → AddShip → SetCluster(NULL))");

        Console.WriteLine("P1138-A03: dock cleared the active ripcord (SetStation → AddShip → SetCluster(NULL), stationIGC.cpp:282-285).");
    }

    // ══ A-07 — the probe tier uses the current-else-accepted goal ════════════

    /// <summary>⭐ A-07 — the command-target probe tier is fed by
    /// <c>pmodelGoal</c>, i.e. <c>m_commandTargets[c_cmdCurrent]</c> falling back
    /// to <c>c_cmdAccepted</c> when the current slot is empty
    /// (<c>shipIGC.cpp:3778-3791</c>, consumed at <c>:3803-3814</c>). The port
    /// read the current slot only, so an accepted order naming a teleport probe
    /// was ignored and the rip either fell through to a lower tier or was
    /// denied. The ripper is an NPC here so the player-only probe scan (tier 3,
    /// <c>shipIGC.cpp:3841-3896</c>) cannot mask the tier under test.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Probe_tier_uses_the_accepted_goal_when_the_current_slot_is_empty()
    {
        Require.Artwork();
        var rig = new Rig();
        var target = rig.Sector(1);
        var ripper = rig.PlaceShip(100, 0, 0, 0f, RipcordTarget);

        var probeType = rig.Mission.Core.ProbeTypes.Values.First() with
        {
            DtRipcord = 0f, Lifespan = 1000f, ProjectileTypeId = -1,
        };
        var probe = new Probe(500, target, probeType, new Vector3(900f, 0, 0), now: 1000, sideId: 0);
        target.Add(probe);
        Assert.True(probe.CanRipcord(rig.Mission.LastUpdate, ripper.RipcordSpeed));

        // Current slot empty, accepted slot holds the teleport probe.
        Assert.Null(ripper.CommandTarget);
        ripper.AcceptedShipTarget = probe;
        var anchor = rig.Anchor(ripper, target);
        Assert.NotNull(anchor);
        Assert.Equal(500, anchor.Value.Oid);
        Assert.Equal((short)IgcObjectType.Probe, anchor.Value.Ot);

        // A NON-empty current slot still wins: pmodelGoal is the current target,
        // the accepted probe is not consulted, and with no station/ripcord-target
        // ship in the sector the NPC's rip is denied (native's exact fallback
        // order — the fix must not become "current OR accepted").
        ripper.CommandTarget = rig.PlaceShip(101, 0, 1, 100f, habm: 0, npc: false);
        Assert.Null(rig.Anchor(ripper, target));

        Console.WriteLine("P1138-A07: probe tier used the ACCEPTED goal when the current slot was empty (shipIGC.cpp:3778-3814), and ignored it when the current slot held a non-probe.");
    }

    // ══ A-09 — the launch-slot counter resets on a hull swap ═════════════════

    /// <summary>⭐ A-09 — <c>m_nextLaunchSlot = 0</c> on the hull swap
    /// (<c>shipIGC.cpp:1432</c>). The port carried the counter across the swap
    /// (the Ship object is reused on a purchase), so a carrier relaunched on a
    /// new hull continued mid-cycle in the bay instead of starting at slot 0.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Hull_change_resets_the_launch_slot_counter()
    {
        Require.Artwork();
        var rig = new Rig();
        var carrier = rig.PlaceShip(100, 0, 0, 0f);
        Assert.Equal(1, carrier.GetLaunchSlot(2));   // counter 0 → slot 1
        Assert.Equal(0, carrier.GetLaunchSlot(2));   // counter 1 → slot 0, now 0
        carrier.NextLaunchSlot = 1;                  // mid-cycle
        Assert.Equal(1, carrier.NextLaunchSlot);

        carrier.ChangeHull(rig.Hull());
        Assert.Equal(0, carrier.NextLaunchSlot);     // m_nextLaunchSlot = 0, shipIGC.cpp:1432

        Console.WriteLine("P1138-A09: hull change reset NextLaunchSlot to 0 (shipIGC.cpp:1432).");
    }

    // ══ B-01 — the collision body is re-resolved for the new hull ════════════

    /// <summary>A production-shaped collision-hull cache over the artwork
    /// directory (Server.Lifecycle.cs's loader shape).</summary>
    private static CollisionHullCache ArtHulls() => new(name =>
    {
        var p = Path.Combine(ArtRoot, name + ".cvh");
        return File.Exists(p) ? CvhReader.Parse(File.ReadAllText(p)) : null;
    });

    /// <summary>⭐ B-01 — the cached collision body follows the hull. Native
    /// re-loads the hit-test body on every hull swap (<c>Load(0,
    /// m_myHullType.GetModelName(), ...)</c>, <c>shipIGC.cpp:1411-1417</c>), and
    /// the purchase path mutates the SAME <c>Ship</c> object in place
    /// (Server.Docking.cs <c>PerformBuyLoadout</c> → ChangeHull). The port's
    /// <c>Sector.EnsureShipHull</c> fills <see cref="Model.Hull"/> only while it
    /// is null, so every later hull kept colliding with the first hull's .cvh
    /// geometry. The combat pass is forced to run with a parked projectile, as
    /// <c>P621b</c> does.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Hull_change_re_resolves_the_collision_body_for_the_new_hull()
    {
        Require.Artwork();
        var rig = new Rig();
        var mission = rig.Mission;
        var sector = rig.Sector(0);
        sector.CollisionHulls = ArtHulls();

        // Two REAL hull records whose .cvh exists in the artwork.
        var hulls = mission.Core.HullTypes.Values
            .Where(h => !string.IsNullOrEmpty(h.ModelName) &&
                        File.Exists(Path.Combine(ArtRoot, h.ModelName + ".cvh")))
            .OrderBy(h => h.HullId)
            .ToList();
        Assert.True(hulls.Count >= 2, "artwork must provide at least two hull models with a .cvh");
        var oldHull = hulls[0];
        var newHull = hulls.First(h => h.ModelName != oldHull.ModelName);
        var expectedNew = sector.CollisionHulls.Resolve(newHull.ModelName);
        Assert.NotNull(expectedNew);

        var ship = rig.PlaceShip(200, 0, 0, 0f, hull: oldHull);
        var projectileType = mission.Core.ProjectileTypes.Values.First();

        // First combat pass: the hook resolves the OLD hull's body.
        sector.Add(new Projectile(901, sector, projectileType,
            new Vector3(3000f, 0, 0), new Vector3(-200f, 0, 0), new Vector3(-1, 0, 0), mission.LastUpdate, ship));
        for (int i = 0; i < 3; i++) mission.Update(mission.LastUpdate + 0.03125);
        Assert.NotNull(ship.Hull);
        var bodyBefore = ship.Hull!;
        Assert.NotSame(expectedNew, bodyBefore);

        // Hull swap on the same Ship object (the BUY_LOADOUT shape).
        ship.ChangeHull(newHull);
        Assert.Null(ship.Hull);   // B-01: invalidated, not left stale

        // Next combat pass: the hook carries the NEW hull's body.
        sector.Add(new Projectile(902, sector, projectileType,
            new Vector3(3000f, 0, 0), new Vector3(-200f, 0, 0), new Vector3(-1, 0, 0), mission.LastUpdate, ship));
        for (int i = 0; i < 3; i++) mission.Update(mission.LastUpdate + 0.03125);
        Assert.Same(expectedNew, ship.Hull);
        Assert.NotSame(bodyBefore, ship.Hull);

        Console.WriteLine($"P1138-B01: hull {oldHull.ModelName} → {newHull.ModelName} re-resolved its collision body after the swap (shipIGC.cpp:1411-1417).");
    }

    // ══ B-03 — damage track reset on dock / hull change ══════════════════════

    /// <summary>A site that records the kill-credit launcher (the P549
    /// <c>KillCaptureSite</c> shape) and delegates everything else to a
    /// <see cref="NullIgcSite"/> so the mission runs normally.</summary>
    private sealed class KillCaptureSite : IIgcSite
    {
        public Sim.Model? LastKillLauncher;
        public int KillCount;
        public void KillShipEvent(double now, IShipIgc ship, IModelIgc? launcher, float amount, Vector3 p1, Vector3 p2)
        {
            KillCount++;
            LastKillLauncher = launcher as Sim.Model;
        }
        public ThingSite CreateThingSite(IModelIgc pModel) => default!;
        public ClusterSite CreateClusterSite(IClusterIgc pCluster) => default!;
    }

    /// <summary>⭐ B-03 (hull change) — the pod's death is credited to its own
    /// killer. Native <c>SetBaseHullType</c> resets the damage track
    /// (<c>ResetDamageTrack()</c>, <c>shipIGC.cpp:1357</c>), so a fighter's
    /// top damager cannot inherit the pod's kill credit
    /// (<c>shipIGC.cpp:1319-1331</c> reads the track's top bucket). Before the
    /// fix the pod's <c>KillShipEvent</c> credited whoever hit the fighter
    /// hardest, not the ship that actually killed the pod.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Hull_change_resets_the_damage_track_so_the_pod_kill_credits_its_own_killer()
    {
        Require.Artwork();
        var site = new KillCaptureSite();
        var rig = new Rig(site);
        var mission = rig.Mission;

        // The fighter hull must carry a positive armor cell; the pod hull is the
        // side's Lifepod, and the damage type is chosen to be positive for BOTH
        // (the swap changes the victim's armor cell, shipIGC.cpp:1408-1409).
        var fighterHull = mission.Core.HullTypes.Values
            .Where(h => h.HitPoints >= 150f).OrderBy(h => h.HitPoints).First();
        var pod = mission.Core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmLifepod));
        byte dmg = PickDamageType(mission, fighterHull, pod);
        float fighterCell = mission.Core.Constants.DamageConstants[dmg][fighterHull.DefenseType];
        float podCell = mission.Core.Constants.DamageConstants[dmg][pod.DefenseType];

        var victim = rig.PlaceShip(701, 1, 0, 0f, hull: fighterHull);   // side 1 victim
        var fighterAttacker = rig.PlaceShip(702, 0, 0, 100f, hull: fighterHull);
        var podKiller = rig.PlaceShip(703, 0, 0, 200f, hull: fighterHull);

        // The fighter takes a survivable 60%-of-hull hit from fighterAttacker.
        Assert.NotEqual(DamageResult.Killed,
            victim.ReceiveDamage(dmg, 0.6f * fighterHull.HitPoints / fighterCell,
                mission.LastUpdate, victim.Position, fighterAttacker.Position, fighterAttacker));
        Assert.NotNull(victim.DamageTrack);
        Assert.True(ReferenceEquals(victim.DamageTrack!.TopDealer, fighterAttacker));

        // Death → hull swap to the side's lifepod (SetBaseHullType), exactly as
        // Server.Combat.cs runs it after KillShipEvent.
        victim.ChangeHull(pod);
        Assert.Null(victim.DamageTrack);   // ResetDamageTrack(), shipIGC.cpp:1357
        victim.SetFraction(1.0f);          // the hull-swap caller restores the new hull (shipIGC.cpp:1435)

        // Now the POD is killed by podKiller: the credit must be podKiller. The
        // pod's own armor cell and hit points define the lethal amount.
        var dr = victim.ReceiveDamage(dmg, 1.5f * victim.EffectiveMaxHitPoints() / podCell,
            mission.LastUpdate, victim.Position, podKiller.Position, podKiller);
        Assert.Equal(DamageResult.Killed, dr);
        Assert.Equal(1, site.KillCount);
        Assert.True(ReferenceEquals(site.LastKillLauncher, podKiller),
            $"the pod's kill must be credited to the pod's killer, got {(site.LastKillLauncher as Ship)?.Id}");

        Console.WriteLine("P1138-B03: the pod kill was credited to the pod's killer, not the fighter's top damager (ResetDamageTrack, shipIGC.cpp:1357).");
    }

    /// <summary>⭐ B-03 (dock) — a berth resets the damage track. Native
    /// <c>SetStation</c> calls <c>ResetDamageTrack()</c> for a non-boarded ship
    /// (<c>shipIGC.h:453</c>), ending the sortie's damage history: the ship that
    /// relaunches and is later killed is credited to the killer, not to an
    /// attacker from the previous life.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Dock_resets_the_damage_track_so_the_next_sortie_credits_its_own_attacker()
    {
        Require.Artwork();
        var site = new KillCaptureSite();
        var rig = new Rig(site);
        var mission = rig.Mission;
        var (hull, dmg, dtm) = FightCell(mission);
        float amountFor(float fraction) => fraction * hull.HitPoints / dtm;

        var victim = rig.PlaceShip(711, 1, 0, 0f, hull: hull);
        var previousAttacker = rig.PlaceShip(712, 0, 0, 100f, hull: hull);
        var newAttacker = rig.PlaceShip(713, 0, 0, 200f, hull: hull);

        Assert.NotEqual(DamageResult.Killed,
            victim.ReceiveDamage(dmg, amountFor(0.6f), mission.LastUpdate, victim.Position, previousAttacker.Position, previousAttacker));
        Assert.True(ReferenceEquals(victim.DamageTrack!.TopDealer, previousAttacker));

        // Dock at a station and launch again (SetStation / FM_C_DOCKED NA).
        victim.StationId = 4242;
        Assert.Null(victim.DamageTrack);   // ResetDamageTrack(), shipIGC.h:453
        victim.StationId = null;

        // The fresh sortie is killed by newAttacker.
        var dr = victim.ReceiveDamage(dmg, amountFor(0.5f), mission.LastUpdate, victim.Position, newAttacker.Position, newAttacker);
        Assert.Equal(DamageResult.Killed, dr);
        Assert.True(ReferenceEquals(site.LastKillLauncher, newAttacker),
            $"the new sortie's kill must be credited to its own attacker, got {(site.LastKillLauncher as Ship)?.Id}");

        Console.WriteLine("P1138-B03: the dock reset the damage track and the next sortie's kill was credited to its own attacker (shipIGC.h:453).");
    }

    /// <summary>A real hull with a positive damage cell for some damage type —
    /// the <c>KillCreditDamageTrackTests</c> selection, so the fractional hit
    /// amounts below are computable.</summary>
    private static (DataHullTypeIGC Hull, byte DamageType, float Dtm) FightCell(Mission mission)
    {
        var hull = mission.Core.HullTypes.Values
            .Where(h => h.HitPoints >= 150f).OrderBy(h => h.HitPoints).First();
        for (byte dmg = 0; dmg < 20; dmg++)
        {
            float cell = mission.Core.Constants.DamageConstants[dmg][hull.DefenseType];
            if (cell > 0.01f) return (hull, dmg, cell);
        }
        throw new InvalidOperationException("no positive damage cell for the chosen hull");
    }

    /// <summary>The first damage type with a positive armor cell for EVERY given
    /// hull (a hull swap changes the victim's cell row, shipIGC.cpp:1408-1409).</summary>
    private static byte PickDamageType(Mission mission, params DataHullTypeIGC[] hulls)
    {
        for (byte dmg = 0; dmg < 20; dmg++)
            if (hulls.All(h => mission.Core.Constants.DamageConstants[dmg][h.DefenseType] > 0.01f))
                return dmg;
        throw new InvalidOperationException("no damage type has a positive cell for every hull");
    }

    // ══ A-08 — a cloak mount change restores visibility immediately ═════════

    /// <summary>A synthetic cloak part with the <c>CloakSimTests</c> controlled
    /// values (fast rates, near-total opacity, modest draw). <c>PartMask = 0</c>
    /// keeps the swap's hull-capability gate (<c>CanMountPart</c>,
    /// hullTypeIGC.h:163-176) independent of the corpus hull record's
    /// <c>PmEquipment</c> mask.</summary>
    private static DataPartTypeIGC CloakPart(short partId) => new(
        Price: 8800, TimeToBuild: 450, ModelName: "bcl1gncr.igc", IconName: "",
        Name: $"Test Cloak {partId}", Description: "", GroupId: 0,
        TtbmRequired: [], TtbmEffects: [],
        Mass: 955f, Signature: 0.0f, PartId: partId, SuccessorPartId: -1, PartMask: 0,
        InventoryLineMdl: "", Type: new DataPartTypeIGC.Cloak(
            EnergyConsumption: 6.0f, MaxCloaking: 0.997f, OnRate: 4.0f, OffRate: 4.0f,
            EngageSound: -1, DisengageSound: -1));

    /// <summary>⭐ A-08 — swapping the engaged cloak with a cargo cloak restores
    /// full visibility AT ONCE. Native's <c>CcloakIGC::SetMountID</c> runs
    /// <c>Deactivate()</c> for any mount change (<c>cloakigc.cpp:151-159</c>):
    /// the emitter stops, the signature bonus drops and
    /// <c>SetCloaking(1.0)</c> restores the ship's visibility — the NEW cloak
    /// mounts inactive. The port kept the ship-level emitter and ramp, so a
    /// mid-flight cloak swap left the ship cloaked (and the swap was invisible
    /// to every visibility consumer until the next tick's ramp).</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Cloak_swap_with_cargo_restores_full_visibility_immediately()
    {
        Require.Artwork();
        var rig = new Rig();
        var mission = rig.Mission;
        var ship = rig.PlaceShip(300, 0, 0, 0f);

        ship.MountPart(CloakPart(30101), 1, mountId: 0, fractionMounted: 255);
        ship.StateM |= ShipControlState.CloakActive;
        mission.Update(1000.25);
        mission.Update(1000.5);
        Assert.True(ship.IsCloaked, "the cloak must engage before the swap");
        Assert.True(ship.Cloaking < 1.0f);

        // A second cloak waiting in the cargo hold, then the real FM_CS_SWAP_PART
        // shape: cargo cloak → mount 0, old cloak → cargo.
        Assert.NotNull(ship.MountPart(CloakPart(30201), 1, mountId: unchecked((byte)-1), fractionMounted: 255));
        Assert.True(ship.TrySwapPartWithCargo(EquipmentType.Cloak, mountOld: -1, mountNew: 0));

        Assert.False(ship.IsCloaked, "a mount change must Deactivate the old cloak (cloakigc.cpp:151-159)");
        Assert.Equal(1.0f, ship.Cloaking);
        Assert.Equal(0f, ship.EffectiveSignature - ship.HullType.Signature, precision: 4);

        // A hull swap is the same part-termination path (SetBaseHullType asserts
        // no parts are left, shipIGC.cpp:1369) — it also restores visibility
        // instantly rather than after a ramp.
        ship.StateM |= ShipControlState.CloakActive;
        mission.Update(1000.75);
        Assert.True(ship.IsCloaked, "the freshly mounted cloak re-engages while its bit is held");
        ship.ChangeHull(rig.Hull());
        Assert.False(ship.IsCloaked, "a hull swap must not leave the cloak emitter on");
        Assert.Equal(1.0f, ship.Cloaking);

        Console.WriteLine("P1138-A08: the cloak swap and the hull swap both restored full visibility immediately (Deactivate on SetMountID, cloakigc.cpp:151-159).");
    }
}
