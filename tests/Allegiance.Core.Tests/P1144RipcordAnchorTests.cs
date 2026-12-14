using System;
using System.Collections.Generic;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Xunit;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1144 (A-02) — unit proof of the two shared ripcord cores under the new
/// player-autopilot path:
/// <list type="bullet">
/// <item><see cref="RipcordAnchor"/> — native <c>CshipIGC::bShouldUseRipcord</c>'s
/// ripcord-target bracket walk (<c>src/Igc/shipIGC.cpp:4231-4390</c>), bound
/// <c>dShip-- &lt;= 1</c> (<c>:4372-4373</c>), three anchor tiers
/// (<c>:4307-4311</c> station, <c>:4238-4286</c> player ship,
/// <c>:4316-4333</c> probe).</item>
/// <item><see cref="RipcordSafety"/> — native <c>CshipIGC::IsSafeToRipcord</c>
/// (<c>:4200-4229</c>): stopped is safe, otherwise no candidate may have a
/// closest approach inside the drift horizon <c>tMax = 1 + s/v0</c>.</item>
/// </list>
/// Both are now called by the server NPC autopilot AND the P1144 player client
/// autopilot, so these pin the shared rule rather than either caller.
/// </summary>
public sealed class P1144RipcordAnchorTests
{
    private sealed class View(
        Func<short, bool> station,
        Func<short, bool>? ship = null,
        Func<short, bool>? probe = null,
        params (short From, short To)[] edges) : RipcordAnchor.IAnchorView
    {
        public bool HasStation(short cluster) => station(cluster);
        public bool HasShip(short cluster) => ship?.Invoke(cluster) ?? false;
        public bool HasProbe(short cluster) => probe?.Invoke(cluster) ?? false;
        public IReadOnlyList<short> Neighbours(short cluster)
        {
            var into = new List<short>();
            foreach (var e in edges) if (e.From == cluster) into.Add(e.To);
            return into;
        }
    }

    private static View StationIn(short cluster, params (short From, short To)[] edges) =>
        new(c => c == cluster, edges: edges);

    [Fact]
    public void Station_in_the_target_cluster_is_an_anchor()
    {
        Assert.True(RipcordAnchor.Find(2, 1, StationIn(2)) == 2);
    }

    /// <summary>Native's bound: with the ship ONE hop from the target, only the
    /// target cluster itself is searched (<c>dShip-- &lt;= 1</c> trips at once).</summary>
    [Fact]
    public void One_hop_away_search_does_not_leave_the_target_cluster()
    {
        var view = StationIn(3, (1, 2), (2, 3));       // anchor one hop PAST the target
        Assert.Null(RipcordAnchor.Find(2, 1, view));
    }

    /// <summary>With the ship two hops from the target the search may step one
    /// cluster further (<c>shipIGC.cpp:4359-4381</c>) and finds that anchor.</summary>
    [Fact]
    public void Two_hops_away_search_reaches_one_cluster_past_the_target()
    {
        var view = StationIn(3, (1, 2), (2, 3));
        Assert.True(RipcordAnchor.Find(2, 2, view) == 3);
    }

    [Fact]
    public void Three_hops_away_search_reaches_two_clusters_past_the_target()
    {
        var view = StationIn(4, (1, 2), (2, 3), (3, 4));
        Assert.True(RipcordAnchor.Find(2, 3, view) == 4);
        Assert.Null(RipcordAnchor.Find(2, 2, view));   // one bracket less reaches only cluster 3
    }

    [Fact]
    public void Empty_frontier_finds_nothing()
    {
        Assert.Null(RipcordAnchor.Find(2, 5, StationIn(99)));   // no edges at all
    }

    /// <summary>A disconnected pair reports native's <c>0x7fffffff</c>; the
    /// bound then never trips and the frontier-emptiness leg ends the walk.</summary>
    [Fact]
    public void Disconnected_graph_terminates_on_the_empty_frontier()
    {
        Assert.Null(RipcordAnchor.Find(2, int.MaxValue, StationIn(99, (7, 8))));
    }

    [Fact]
    public void Player_ship_tier_is_an_anchor()
    {
        var view = new View(_ => false, ship: c => c == 2);
        Assert.True(RipcordAnchor.Find(2, 1, view) == 2);
    }

    [Fact]
    public void Player_probe_tier_is_an_anchor()
    {
        var view = new View(_ => false, probe: c => c == 3, edges: [(2, 3)]);
        Assert.True(RipcordAnchor.Find(2, 2, view) == 3);
    }

    /// <summary>The NPC (drone) adapter answers false for both player tiers —
    /// native's <c>m_pilotType &gt;= c_ptPlayer</c> gate (<c>:4238</c>, <c>:4316</c>).</summary>
    [Fact]
    public void Drone_view_ignores_ship_and_probe_tiers()
    {
        var view = new View(_ => false);
        Assert.Null(RipcordAnchor.Find(2, 3, view));
    }

    // ── RipcordSafety (IsSafeToRipcord, shipIGC.cpp:4200-4229) ──────────────

    private static readonly ShipDodgeLaw.Obstacle[] None = [];

    [Fact]
    public void Stopped_ship_is_safe_even_with_an_overlapping_hazard()
    {
        ShipDodgeLaw.Obstacle[] overlapping = [new(default, Vector3.Zero, 100f, false)];
        Assert.True(RipcordSafety.IsSafe(default, Vector3.Zero, 21f, 10f, 100f, 50f, 100f, overlapping));
    }

    [Fact]
    public void Hazard_directly_in_the_drift_path_makes_the_ripcord_unsafe()
    {
        ShipDodgeLaw.Obstacle[] ahead = [new(new Vector3(0, 0, 100), Vector3.Zero, 60f, false)];
        Assert.False(RipcordSafety.IsSafe(default, new Vector3(0, 0, 200), 21f, 10f, 100f, 50f, 100f, ahead));
    }

    [Fact]
    public void Hazard_behind_the_ship_is_safe()
    {
        ShipDodgeLaw.Obstacle[] behind = [new(new Vector3(0, 0, -100), Vector3.Zero, 60f, false)];
        Assert.True(RipcordSafety.IsSafe(default, new Vector3(0, 0, 200), 21f, 10f, 100f, 50f, 100f, behind));
    }

    /// <summary>Native's <c>Ignore()</c> filter is applied by the caller through
    /// <see cref="ShipDodgeLaw.Obstacle.Ignore"/> (common.cpp:1642-1690).</summary>
    [Fact]
    public void Ignored_hazards_do_not_block_the_ripcord()
    {
        ShipDodgeLaw.Obstacle[] ignored = [new(new Vector3(0, 0, 100), Vector3.Zero, 60f, Ignore: true)];
        Assert.True(RipcordSafety.IsSafe(default, new Vector3(0, 0, 200), 21f, 10f, 100f, 50f, 100f, ignored));
        Assert.True(RipcordSafety.AnyHazardWithin(None, default, Vector3.Zero, 21f, 5f) == false);
    }
}
