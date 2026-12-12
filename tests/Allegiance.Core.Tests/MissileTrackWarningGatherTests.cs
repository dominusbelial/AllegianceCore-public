using System.Diagnostics;
using Allegiance.Core.Collision;
using Allegiance.Core.Profiling;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;
using Sector = Allegiance.Core.Model.Sector;
using SimModel = Allegiance.Core.Sim.Model;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1135 — the missile-warning pass used to walk every model of the peer's sector
/// once PER PEER (O(peers × models)); it now builds each sector's incoming-missile
/// index once per pass and looks it up per peer. These tests pin the two things
/// that make the rewrite safe:
///  (1) the wire bytes are byte-identical to the former per-peer scan on a crowded
///      fixture — presence tracked separately from the lock fraction, strict
///      <c>&gt;</c> from 0, <c>ParentShip ?? ship</c>, the same packet every tick in
///      the same peer order, and a missile in ANOTHER cluster never counting; and
///  (2) the stage cost (measured with the tick profiler) before/after.
/// </summary>
[Collection("LiveNetwork")]
public sealed class MissileTrackWarningGatherTests
{
    private sealed record World(
        Srv Server, List<(ConnectionId Conn, Ship Ship, Sector Sector)> Peers,
        Ship Carrier, Ship Gunner, Ship ZeroLock, Ship TwoLock, Sector Home);

    /// <summary>Crowded fixture: 10 peers in the home sector, 3 in another sector, a
    /// gunner child whose warning must follow its CARRIER, one target tracked by a
    /// zero-lock missile (presence only), one tracked by two missiles (strict max),
    /// a missile targeting a non-ship model, and a cross-cluster missile that must
    /// never count.</summary>
    private static World Build()
    {
        var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(UpdateCadenceTests.Config());
        var mission = server.TestMission!;
        var home = server.TestSectors[0];
        var away = server.TestSectors[1];
        var hull = mission.Core.HullTypes.Values.First();
        var missileType = mission.Core.MissileTypes.Values.First();
        short nextId = 20000;
        var peers = new List<(ConnectionId, Ship, Sector)>();
        Ship Place(Sector sector, short side, float x)
        {
            var ship = new Ship(nextId++, hull, new Vector3(x, 0, 0), Vector3.Zero, Orientation.Identity) { SideId = side };
            mission.PlaceShip(ship, sector);
            return ship;
        }
        var homePeers = new List<Ship>();
        for (int i = 0; i < 10; i++)
        {
            var ship = Place(home, (short)(i % 2), 100 + i * 50);
            homePeers.Add(ship);
            peers.Add((new ConnectionId((uint)(600 + i)), ship, home));
        }
        for (int i = 0; i < 3; i++)
            peers.Add((new ConnectionId((uint)(620 + i)), Place(away, 0, -100 - i * 50), away));
        var carrier = homePeers[0];
        var gunner = new Ship(nextId++, hull, carrier.Position + new Vector3(5, 0, 0), Vector3.Zero,
            Orientation.Identity) { SideId = carrier.SideId, TurretId = 1, ParentShip = carrier };
        mission.PlaceShip(gunner, home);
        peers.Add((new ConnectionId(640), gunner, home));

        Missile Fire(Sector sector, SimModel? target, float lockFraction)
        {
            var missile = new Missile(nextId++, sector, missileType, new Vector3(0, 0, 0),
                new Vector3(0, 0, -10), new Vector3(0, 0, -1), 0, target: target, lockFraction: lockFraction);
            sector.Add(missile);
            return missile;
        }
        Fire(home, homePeers[1], 0f);                 // presence tracked, best lock stays 0
        Fire(home, homePeers[2], 0.25f);              // two missiles → strict max
        Fire(home, homePeers[2], 0.75f);
        Fire(home, carrier, 0.4f);                    // the gunner's warning follows the carrier
        Fire(home, homePeers[3], 0.6f);               // another tracked ship
        var decoyTarget = Fire(home, null, 0f);       // a missile that tracks nothing
        Fire(home, decoyTarget, 0.9f);                // non-ship target: must never track a peer
        Fire(away, homePeers[4], 0.95f);              // another cluster: must never count
        return new World(server, peers, carrier, gunner, homePeers[1], homePeers[2], home);
    }

    private static Dictionary<ConnectionId, List<byte[]>> Collect(World world, bool legacy, uint tick)
    {
        world.Server.TestLegacyMissileTrackScan = legacy;
        try { return world.Server.TestCollectBroadcast(tick, parallel: false, "missileTrack"); }
        finally { world.Server.TestLegacyMissileTrackScan = false; }
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Sector_gather_is_byte_identical_to_the_legacy_per_peer_scan()
    {
        Require.Artwork();
        var world = Build();
        using var server = world.Server;
        server.TestSeedPeers(world.Peers);

        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (uint tick in new uint[] { 0, 7, 26 })
        {
            var legacy = Collect(world, legacy: true, tick);
            var gathered = Collect(world, legacy: false, tick);
            Assert.Equal(
                legacy.Keys.OrderBy(k => k.Value).Select(k => k.Value),
                gathered.Keys.OrderBy(k => k.Value).Select(k => k.Value));
            foreach (var conn in legacy.Keys)
            {
                Assert.True(gathered.ContainsKey(conn), $"peer {conn.Value} missing from the gathered pass");
                Assert.Equal(legacy[conn], gathered[conn]);
                Assert.Single(gathered[conn]);                       // one clear packet every tick
                distinct.Add(Convert.ToHexString(gathered[conn][0]));
            }
        }
        // The fixture really produced both states (tracked and clear), not one.
        Assert.True(distinct.Count >= 2, "the fixture must emit both tracked and untracked warnings");
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Sector_gather_stage_time_versus_the_legacy_scan()
    {
        Require.Artwork();
        var world = Build();
        using var server = world.Server;
        // Crowd the home sector: the deferred-optimisation question is the 200v200
        // shape (many peers in one sector), where the old walk cost peers×models.
        var peers = new List<(ConnectionId Conn, Ship Ship, Sector Sector)>(world.Peers);
        var hull = server.TestMission!.Core.HullTypes.Values.First();
        short id = 24000;
        for (int i = 0; i < 100; i++)
        {
            var ship = new Ship(id++, hull, new Vector3(-2000 - i * 7, 0, 0), Vector3.Zero, Orientation.Identity)
                { SideId = (short)(i % 2) };
            server.TestMission.PlaceShip(ship, world.Home);
            peers.Add((new ConnectionId((uint)(1000 + i)), ship, world.Home));
        }
        server.TestSeedPeers(peers);

        double Measure(bool legacy, int warmup, int iterations)
        {
            TickProfiler.Configure(true, 3600, null);
            try
            {
                void Batch(int count)
                {
                    for (int i = 0; i < count; i++)
                    {
                        TickProfiler.EnterTick();
                        using (TickProfiler.Enter("missileTrack.stage")) Collect(world, legacy, (uint)i);
                        TickProfiler.EndTick();
                    }
                }
                Batch(warmup);                  // tiering/JIT warm-up, not measured
                TickProfiler.ForceReport();     // roll the window: the next batch is the sample
                Batch(iterations);
                var snapshot = TickProfiler.Snapshot();
                double total = snapshot.TryGetValue("missileTrack.stage", out var bucket) ? bucket.TotalMs : 0;
                return total / iterations;
            }
            finally
            {
                server.TestLegacyMissileTrackScan = false;
                TickProfiler.Configure(false, 3600, null);
            }
        }

        const int Warmup = 300, Iterations = 1000;
        // Measured in both orders so a warm-up/drift effect cannot masquerade as a win.
        double gathered1 = Measure(legacy: false, Warmup, Iterations);
        double legacy1 = Measure(legacy: true, Warmup, Iterations);
        double legacy2 = Measure(legacy: true, Warmup, Iterations);
        double gathered2 = Measure(legacy: false, Warmup, Iterations);
        Console.WriteLine($"P1135-MISSILETRACK: {peers.Count} peers — legacy {legacy1:0.0000}/{legacy2:0.0000} ms/pass, " +
                          $"sector gather {gathered1:0.0000}/{gathered2:0.0000} ms/pass " +
                          $"(mean over {Iterations} passes after {Warmup} warm-up)");
        Assert.True(legacy1 > 0 && legacy2 > 0, "the profiler recorded no time for the legacy scan");
        Assert.True(gathered1 > 0 && gathered2 > 0, "the profiler recorded no time for the sector gather");
    }
}
