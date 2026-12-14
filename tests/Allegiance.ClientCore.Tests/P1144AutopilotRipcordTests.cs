using System;
using System.Collections.Generic;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Xunit;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1144 (A-02) — unit proof of the player autopilot auto-ripcord decision,
/// one test per native condition. Native: <c>CshipIGC::ResetWaypoint</c>
/// (<c>src/Igc/shipIGC.cpp:4151-4172</c>) requests a ripcord for an engaged
/// autopilot iff <c>bShouldUseRipcord(targetCluster)</c> (<c>:4231-4390</c>) and
/// <c>IsSafeToRipcord()</c> (<c>:4200-4229</c>), with the destination cluster
/// resolvable through the visible-model gate (<c>igc.h:4909-4913</c>); the server
/// additionally refuses flag carriers (<c>FedSrv.CPP:7720</c>, <c>:13385</c>) and
/// hulls with <c>c_habmNoRipcord</c> (<c>:7721</c>).
/// <para>Before P1144 the port had no such path at all (the autopilot only
/// routed through alephs), so every "no request" case below is a behaviour that
/// simply did not exist: <see cref="AutopilotRipcord.ShouldRequest"/> returning
/// true at all is the new behaviour, and the Live-tier
/// <c>P1144AutoRipcordLiveTests</c> proves the request actually travels and the
/// ship lands by ripcord.</para>
/// </summary>
public sealed class P1144AutopilotRipcordTests
{
    // ── native condition (a): eligible → request ────────────────────────────
    [Fact]
    public void Eligible_target_requests_a_ripcord()
    {
        var facts = new AutopilotRipcord.RipcordFacts(OwnCluster: 1, TargetCluster: 2, TargetVisible: true,
            HullRipcordCapable: true, CarryingFlag: false, AnchorReachable: true, SafeToRipcord: true);
        Assert.True(AutopilotRipcord.ShouldRequest(facts));
        Assert.Contains("eligible", AutopilotRipcord.Explain(facts));
    }

    // ── native condition (b): flag carrier → no request ─────────────────────
    [Fact]
    public void Flag_carrier_never_requests()
    {
        var facts = new AutopilotRipcord.RipcordFacts(1, 2, true, true, CarryingFlag: true, true, true);
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
        Assert.Contains("flag", AutopilotRipcord.Explain(facts));
    }

    // ── native condition (c): unsafe → no request ───────────────────────────
    [Fact]
    public void Unsafe_ship_never_requests()
    {
        var facts = new AutopilotRipcord.RipcordFacts(1, 2, true, true, false, true, SafeToRipcord: false);
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
        // ...but it IS eligible up to the safety test, which is what makes the
        // latch defer at native's 5 s cadence (shipIGC.cpp:4162-4166,2067).
        Assert.True(AutopilotRipcord.EligibleIgnoringSafety(facts));
        Assert.Contains("unsafe", AutopilotRipcord.Explain(facts));
    }

    // ── native condition (d): same sector → no request ──────────────────────
    [Fact]
    public void Same_cluster_never_requests()
    {
        var facts = new AutopilotRipcord.RipcordFacts(OwnCluster: 7, TargetCluster: 7, true, true, false, true, true);
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
        Assert.Contains("already in the target cluster", AutopilotRipcord.Explain(facts));
    }

    // ── native condition (e): no ripcord hull → no request ──────────────────
    [Fact]
    public void Hull_without_ripcord_never_requests()
    {
        var facts = new AutopilotRipcord.RipcordFacts(1, 2, true, HullRipcordCapable: false, false, true, true);
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
        Assert.Contains("c_habmNoRipcord", AutopilotRipcord.Explain(facts));
    }

    // ── native condition (f): invalid/unseen destination → no request ───────
    [Fact]
    public void Unseen_destination_never_requests()
    {
        var facts = new AutopilotRipcord.RipcordFacts(1, 2, TargetVisible: false, true, false, true, true);
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
        Assert.Contains("GetCluster NULL", AutopilotRipcord.Explain(facts));
    }

    // ── native condition (g): no anchor → no request ────────────────────────
    [Fact]
    public void No_reachable_anchor_never_requests()
    {
        var facts = new AutopilotRipcord.RipcordFacts(1, 2, true, true, false, AnchorReachable: false, true);
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
        Assert.Contains("no ripcord anchor", AutopilotRipcord.Explain(facts));
    }

    // ── bShouldUseRipcord over the client's real world data ─────────────────

    private const short RipcordStationType = 41;
    private const short PlainStationType = 42;
    private const short RipcordHull = 500;
    private const short NoRipcordHull = 501;
    private const short VictimHull = 502;

    private static readonly AutopilotRipcord.Tables Tables = new(
        HullHabm: id => id switch
        {
            RipcordHull => 0,
            NoRipcordHull => DataHullTypeIGC.HabmNoRipcord,
            VictimHull => DataHullTypeIGC.HabmIsRipcordTarget,
            _ => null,
        },
        StationSabm: id => id == RipcordStationType ? DataStationTypeIGC.SabmRipcord : (short)0,
        ProbeType: _ => null,
        StationRadius: _ => 200f,
        HullLength: id => id switch { RipcordHull or NoRipcordHull or VictimHull => 40f, _ => null });

    private static DataHullTypeIGC Hull(short id, short habm) => new(
        Price: 0, TimeToBuild: 0, ModelName: "", IconName: "", Name: "hull", Description: "",
        GroupId: 0, TtbmRequired: [], TtbmEffects: [],
        Mass: 100f, Signature: 1f, Speed: 100f,
        MaxTurnRates: [1f, 1f, 1f], TurnTorques: [1f, 1f, 1f], Thrust: 50f,
        SideMultiplier: 1f, BackMultiplier: 1f, ScannerRange: 1000f, MaxFuel: 100f, Ecm: 0f,
        Length: 40f, MaxEnergy: 100f, RechargeRate: 1f, RipcordSpeed: 10f, RipcordCost: 10f,
        MaxAmmo: 0, HullId: id, SuccessorHullId: -1, MaxWeapons: 0, MaxFixedWeapons: 0,
        HitPoints: 100f, HardpointOffset: 540, DefenseType: 0,
        CapacityMagazine: 0, CapacityDispenser: 0, CapacityChaffLauncher: 0,
        PreferredPartsTypes: [], HabmCapabilities: habm, TextureName: "", PmEquipment: [],
        InteriorSound: -1, ExteriorSound: -1, MainThrusterInteriorSound: -1, MainThrusterExteriorSound: -1,
        ManuveringThrusterInteriorSound: -1, ManuveringThrusterExteriorSound: -1, Hardpoints: []);

    private static void Warp(ClientWorld world, short from, short to, short warpId)
    {
        world.Apply(new ExportWarp
        {
            Warp = new DataWarpIGC
            {
                WarpId = warpId, DestinationId = (short)(warpId + 1), ClusterId = from,
                Radius = 30, Position = [0, 0, 0], Forward = [0, 0, 1], Rotation = [0, 0, 0, 1],
                Signature = 1f, Name = $"w{from}->{to}",
            },
        });
        // The destination warp lives in `to` and points back, so the client's
        // warp table resolves ids exactly as the wire does (EXPORT/OT_warp).
        world.Apply(new ExportWarp
        {
            Warp = new DataWarpIGC
            {
                WarpId = (short)(warpId + 1), DestinationId = warpId, ClusterId = to,
                Radius = 30, Position = [0, 0, 1000], Forward = [0, 0, -1], Rotation = [0, 0, 0, 1],
                Signature = 1f, Name = $"w{to}->{from}",
            },
        });
    }

    private static DataAsteroidIGC Rock(short id, short cluster, Vector3 position) => new(
        Signature: 1f, Position: [position.X, position.Y, position.Z], Up: [0, 1, 0], Forward: [0, 0, 1],
        Rotation: [0, 0, 0, 1], Ore: 0f, OreMax: 0f, AabmCapabilities: 0, AsteroidId: id, HitPoints: 100f,
        Radius: 60, ModelName: "", TextureName: "", IconName: "", ClusterId: cluster, Name: "rock", Fraction: 255);

    private static void AddStation(ClientWorld world, short id, short type, short cluster, short side) =>
        world.Apply(new ExportStation
        {
            Station = new DataStationIGC([500, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0, 1],
                cluster, side, id, type, 240, 240, "St" + id),
        });

    private static void Seat(ClientWorld world, short id, short hull, short cluster, short side,
        Vector3 position = default, Vector3 velocity = default)
    {
        world.Apply(new ExportShip { ShipId = id, HullId = hull, SideId = side, CharacterName = "s" + id });
        world.Apply(new SetCluster { SectorId = cluster, Ship = Pose(id, position, velocity) });
    }

    private static ServerShipUpdate Pose(short id, Vector3 position, Vector3 velocity) =>
        ServerShipUpdate.FromValues(id, stateM: 0, ControlData.Neutral, time: 0, position,
            Orientation.Identity, velocity, [0f, 0f, 0f], 1f, 1f, 1f, 1f, 1f, 0f, 1f);

    [Fact]
    public void Friendly_ripcord_station_in_the_target_sector_is_an_anchor()
    {
        var world = new ClientWorld();
        Seat(world, 1, RipcordHull, cluster: 1, side: 0);
        Warp(world, 1, 2, warpId: 10);
        AddStation(world, 100, RipcordStationType, cluster: 2, side: 0);

        var me = world.Ships[1];
        Assert.True(AutopilotRipcord.HasAnchor(world, 1, me, 1, 2, Hull(RipcordHull, 0), 10f, Tables, 0));
    }

    [Fact]
    public void Station_without_the_ripcord_ability_is_not_an_anchor()
    {
        var world = new ClientWorld();
        Seat(world, 1, RipcordHull, cluster: 1, side: 0);
        Warp(world, 1, 2, warpId: 10);
        AddStation(world, 100, PlainStationType, cluster: 2, side: 0);

        Assert.False(AutopilotRipcord.HasAnchor(world, 1, world.Ships[1], 1, 2, Hull(RipcordHull, 0), 10f, Tables, 0));
    }

    [Fact]
    public void Enemy_station_is_not_an_anchor()
    {
        var world = new ClientWorld();
        Seat(world, 1, RipcordHull, cluster: 1, side: 0);
        Warp(world, 1, 2, warpId: 10);
        AddStation(world, 100, RipcordStationType, cluster: 2, side: 1);   // other side, no alliance

        Assert.False(AutopilotRipcord.HasAnchor(world, 1, world.Ships[1], 1, 2, Hull(RipcordHull, 0), 10f, Tables, 0));
    }

    /// <summary>
    /// Native's search bound (<c>dShip-- &lt;= 1</c>, <c>shipIGC.cpp:4372-4373</c>):
    /// a station one hop past the target IS found when the ship is two hops from
    /// the target, and NOT found when the ship is one hop away (the target is
    /// then searched alone).
    /// </summary>
    [Fact]
    public void Anchor_search_is_bounded_by_the_ships_warp_distance()
    {
        // Ship two hops from the target (1 -> 2 -> 3): the walk reaches one
        // cluster past the target, so an anchor at 4 is reachable.
        var twoHops = new ClientWorld();
        Warp(twoHops, 1, 2, warpId: 10);
        Warp(twoHops, 2, 3, warpId: 20);
        Warp(twoHops, 3, 4, warpId: 30);
        Seat(twoHops, 1, RipcordHull, cluster: 1, side: 0);
        AddStation(twoHops, 100, RipcordStationType, cluster: 4, side: 0);
        Assert.True(AutopilotRipcord.HasAnchor(twoHops, 1, twoHops.Ships[1], 1, 3, Hull(RipcordHull, 0), 10f, Tables, 0));

        // Ship ADJACENT to the target (2 -> 3): native's `dShip-- <= 1` trips
        // immediately, so only the target cluster itself is searched and an
        // anchor one hop past it is NOT reachable.
        var oneHop = new ClientWorld();
        Warp(oneHop, 1, 2, warpId: 10);
        Warp(oneHop, 2, 3, warpId: 20);
        Warp(oneHop, 3, 4, warpId: 30);
        Seat(oneHop, 1, RipcordHull, cluster: 2, side: 0);
        AddStation(oneHop, 100, RipcordStationType, cluster: 4, side: 0);
        Assert.False(AutopilotRipcord.HasAnchor(oneHop, 1, oneHop.Ships[1], 2, 3, Hull(RipcordHull, 0), 10f, Tables, 0));
    }

    /// <summary>Player tier (<c>shipIGC.cpp:4238-4286</c>): a friendly ship with
    /// a ripcord-target hull in the target cluster makes that cluster a ripcord
    /// destination even with no station at all.</summary>
    [Fact]
    public void Friendly_ripcord_target_ship_is_an_anchor()
    {
        var world = new ClientWorld();
        Seat(world, 1, RipcordHull, cluster: 1, side: 0);
        Seat(world, 2, VictimHull, cluster: 2, side: 0);   // no Station anywhere
        Warp(world, 1, 2, warpId: 10);

        Assert.True(AutopilotRipcord.HasAnchor(world, 1, world.Ships[1], 1, 2, Hull(RipcordHull, 0), 10f, Tables, 0));
    }

    [Fact]
    public void Enemy_ripcord_target_ship_is_not_an_anchor()
    {
        var world = new ClientWorld();
        Seat(world, 1, RipcordHull, cluster: 1, side: 0);
        Seat(world, 2, VictimHull, cluster: 2, side: 1);
        Warp(world, 1, 2, warpId: 10);

        Assert.False(AutopilotRipcord.HasAnchor(world, 1, world.Ships[1], 1, 2, Hull(RipcordHull, 0), 10f, Tables, 0));
    }

    /// <summary>Hull leg (<c>:4232-4233</c>): the ripper's own
    /// <c>c_habmNoRipcord</c> hull short-circuits the anchor search too.</summary>
    [Fact]
    public void No_ripcord_hull_has_no_anchor()
    {
        var world = new ClientWorld();
        Seat(world, 1, NoRipcordHull, cluster: 1, side: 0);
        Warp(world, 1, 2, warpId: 10);
        AddStation(world, 100, RipcordStationType, cluster: 2, side: 0);

        Assert.False(AutopilotRipcord.HasAnchor(world, 1, world.Ships[1], 1, 2, Hull(NoRipcordHull, DataHullTypeIGC.HabmNoRipcord), 10f, Tables, 0));
    }

    // ── IsSafeToRipcord (shipIGC.cpp:4200-4229) over client data ────────────

    [Fact]
    public void Stopped_ship_is_safe_to_ripcord()
    {
        var world = new ClientWorld();
        Seat(world, 1, RipcordHull, cluster: 1, side: 0);
        AddStation(world, 100, PlainStationType, cluster: 1, side: 0);   // directly in the way
        Assert.True(AutopilotRipcord.IsSafeToRipcord(world, world.Ships[1], default, Vector3.Zero,
            Hull(RipcordHull, 0), 1f, 1f, Tables, 10f));
    }

    /// <summary>Native's <c>Dodge(..., tMax)</c> horizon: a rock dead ahead in
    /// the drift path makes the ripcord unsafe (<c>state != 0</c>).</summary>
    [Fact]
    public void Hazard_in_the_drift_path_is_unsafe()
    {
        var world = new ClientWorld();
        var start = new Vector3(0, 0, 0);
        var velocity = new Vector3(0, 0, 200);           // 200 u/s: tMax ≈ 1 + drift/v0
        Seat(world, 1, RipcordHull, cluster: 1, side: 0, start, velocity);
        world.Apply(new ExportAsteroid { Asteroid = Rock(9, cluster: 1, new Vector3(0, 0, 100)) });

        Assert.False(AutopilotRipcord.IsSafeToRipcord(world, world.Ships[1], start, velocity,
            Hull(RipcordHull, 0), 1f, 1f, Tables, 10f));

        // Move the rock out of the drift path → safe again.
        var clear = new ClientWorld();
        Seat(clear, 1, RipcordHull, cluster: 1, side: 0, start, velocity);
        clear.Apply(new ExportAsteroid { Asteroid = Rock(9, cluster: 1, new Vector3(0, 0, -100)) });
        Assert.True(AutopilotRipcord.IsSafeToRipcord(clear, clear.Ships[1], start, velocity,
            Hull(RipcordHull, 0), 1f, 1f, Tables, 10f));
    }

    // ── the whole decision over the world (Observe) ─────────────────────────

    [Fact]
    public void Observe_eligible_cross_sector_station_target_requests()
    {
        var world = BuildJourney(out var me, out var stationId);
        Assert.True(AutopilotRipcord.Observe(world, me, default, Vector3.Zero, 2, true,
            Hull(RipcordHull, 0), 1f, 1f, Tables, 0, out var facts));
        Assert.True(AutopilotRipcord.ShouldRequest(facts));
        Assert.Equal(stationId, world.Stations[stationId].StationId);
    }

    [Fact]
    public void Observe_flag_carrier_does_not_request()
    {
        var world = BuildJourney(out var me, out _);
        world.Apply(new GainFlag { SideidFlag = 0, ShipidRecipient = me });   // picks up a flag
        Assert.True(AutopilotRipcord.Observe(world, me, default, Vector3.Zero, 2, true,
            Hull(RipcordHull, 0), 1f, 1f, Tables, 0, out var facts));
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
    }

    [Fact]
    public void Observe_no_ripcord_hull_does_not_request()
    {
        var world = BuildJourney(out var me, out _);
        Assert.True(AutopilotRipcord.Observe(world, me, default, Vector3.Zero, 2, true,
            Hull(NoRipcordHull, DataHullTypeIGC.HabmNoRipcord), 1f, 1f, Tables, 0, out var facts));
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
    }

    [Fact]
    public void Observe_station_without_a_ripcord_ability_does_not_request()
    {
        var world = new ClientWorld();
        Warp(world, 1, 2, warpId: 10);
        Seat(world, 1, RipcordHull, cluster: 1, side: 0);
        AddStation(world, 100, PlainStationType, cluster: 2, side: 0);
        Assert.True(AutopilotRipcord.Observe(world, 1, default, Vector3.Zero, 2, true,
            Hull(RipcordHull, 0), 1f, 1f, Tables, 0, out var facts));
        Assert.False(AutopilotRipcord.ShouldRequest(facts));
    }

    private static ClientWorld BuildJourney(out short myShipId, out short stationId)
    {
        var world = new ClientWorld();
        Warp(world, 1, 2, warpId: 10);
        Seat(world, 1, RipcordHull, cluster: 1, side: 0);
        stationId = 100;
        AddStation(world, stationId, RipcordStationType, cluster: 2, side: 0);
        myShipId = 1;
        return world;
    }

    // ── the pacing latch (native m_pclusterRequestRipcord / m_timeRequestRipcord) ──

    [Fact]
    public void Latch_sends_once_per_target_and_cluster()
    {
        var latch = new AutopilotRipcordLatch();
        Assert.True(latch.ShouldSend(ownCluster: 1, targetCluster: 2, eligible: true, safe: true, nowSeconds: 0));
        Assert.False(latch.ShouldSend(1, 2, true, true, 0.05));   // never re-seed the countdown
        Assert.False(latch.ShouldSend(1, 2, true, true, 4));      // ...not even later in the same sector
    }

    [Fact]
    public void Latch_rearms_after_the_ship_warps()
    {
        var latch = new AutopilotRipcordLatch();
        Assert.True(latch.ShouldSend(1, 2, true, true, 0));
        Assert.True(latch.ShouldSend(ownCluster: 3, targetCluster: 2, true, true, 1));   // new waypoint
    }

    [Fact]
    public void Latch_defers_an_unsafe_target_at_native_five_second_cadence()
    {
        var latch = new AutopilotRipcordLatch();
        Assert.False(latch.ShouldSend(1, 2, eligible: true, safe: false, nowSeconds: 0));
        Assert.False(latch.ShouldSend(1, 2, true, false, 1));     // inside the 5 s window
        Assert.False(latch.ShouldSend(1, 2, true, false, 4.9));
        Assert.True(latch.ShouldSend(1, 2, true, safe: true, nowSeconds: 5.1));   // re-test → fires
    }

    [Fact]
    public void Latch_never_fires_without_an_anchor()
    {
        var latch = new AutopilotRipcordLatch();
        Assert.False(latch.ShouldSend(1, 2, eligible: false, safe: true, nowSeconds: 0));
        Assert.False(latch.ShouldSend(1, 2, false, true, 100));
    }

    [Fact]
    public void Latch_reset_allows_a_fresh_order()
    {
        var latch = new AutopilotRipcordLatch();
        Assert.True(latch.ShouldSend(1, 2, true, true, 0));
        latch.Reset();
        Assert.True(latch.ShouldSend(1, 2, true, true, 1));
    }
}
