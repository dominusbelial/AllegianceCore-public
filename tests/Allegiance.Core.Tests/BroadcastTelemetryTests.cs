using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>
/// P983 — the default-off broadcast byte/update-age diagnostic
/// (<c>profiler.broadcastBudget</c>). Unit half: config grammar, the rolling
/// window, the heavy/light split, zero allocation on the record path and
/// retirement. Fixture half: wire identity on vs off, counters equal the bytes
/// handed to the transport, and the update-age math against a recorded tick.
/// </summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class BroadcastTelemetryUnitTests
{
    [Fact]
    public void Profiler_broadcast_budget_default_is_off_and_json_binds()
    {
        Assert.False(new ProfilerConfig().BroadcastBudget);
        Assert.Null(new ServerConfig().Profiler);
        string path = Path.Combine(Path.GetTempPath(), $"p983-config-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"profiler":{"broadcastBudget":true}}""");
            var config = ServerConfigLoader.Load(path, []);
            Assert.True(config.Profiler!.BroadcastBudget);
            Assert.False(config.Profiler.Enabled);   // the diagnostic does not imply the tick profiler
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, true)]
    [InlineData(false, "1", true)]
    [InlineData(true, "false", false)]
    [InlineData(false, "TRUE", true)]
    public void Flag_follows_config_and_environment_wins(bool configured, string? env, bool expected)
        => Assert.Equal(expected, Srv.ResolveBroadcastBudgetFlag(configured, env));

    [Fact]
    public void Invalid_environment_is_rejected()
        => Assert.Throws<InvalidDataException>(() => Srv.ResolveBroadcastBudgetFlag(true, "tru"));

    [Fact]
    public void Rolling_window_keeps_five_one_second_buckets_per_category_and_peer()
    {
        var telemetry = new BroadcastTelemetry();
        var peer = new ConnectionId(7);
        for (int second = 0; second < 5; second++)
        {
            telemetry.SetSecond(1000 + second);
            telemetry.RecordSend(peer, 0, BroadcastCategory.ChatLobby, 100 * (second + 1), 0);
        }
        Assert.Equal(1500, telemetry.WindowBytes(BroadcastCategory.ChatLobby, 1004));
        Assert.Equal(100 + 200 + 300, telemetry.WindowBytes(BroadcastCategory.ChatLobby, 1002));
        Assert.Equal(5, telemetry.WindowMessages(BroadcastCategory.ChatLobby, 1004));
        // One more second: the oldest slot expires, the window always holds five.
        telemetry.SetSecond(1005);
        telemetry.RecordSend(peer, 0, BroadcastCategory.ChatLobby, 600, 0);
        Assert.Equal(200 + 300 + 400 + 500 + 600, telemetry.WindowBytes(BroadcastCategory.ChatLobby, 1005));
        Assert.Equal(200 + 300 + 400 + 500 + 600, telemetry.Peer(peer).WindowBytes(BroadcastCategory.ChatLobby, 1005));
    }

    [Fact]
    public void Keyed_sends_are_booked_to_the_reliable_lane_and_light_bytes_leave_heavy()
    {
        var telemetry = new BroadcastTelemetry();
        telemetry.SetSecond(2000);
        var peer = new ConnectionId(3);
        telemetry.RecordSend(peer, key: 12, category: BroadcastCategory.Other, bytes: 70, splitBytes: 0);
        telemetry.RecordSend(peer, key: 0, category: BroadcastCategory.Other, bytes: 30, splitBytes: 0);
        telemetry.RecordSend(peer, key: 2, category: BroadcastCategory.HeavyShipUpdates, bytes: 500, splitBytes: 120);
        telemetry.RecordSend(peer, key: 0, category: BroadcastCategory.ChatLobby, bytes: 40, splitBytes: 0);
        var window = telemetry.Peer(peer);
        Assert.Equal(70, window.WindowBytes(BroadcastCategory.ReliableKeyed, 2000));
        Assert.Equal(30, window.WindowBytes(BroadcastCategory.Other, 2000));
        Assert.Equal(380, window.WindowBytes(BroadcastCategory.HeavyShipUpdates, 2000));
        Assert.Equal(120, window.WindowBytes(BroadcastCategory.LightRankedPose, 2000));
        Assert.Equal(40, window.WindowBytes(BroadcastCategory.ChatLobby, 2000));
        // Every byte the transport was handed is booked to exactly one category.
        Assert.Equal(70 + 30 + 500 + 40, window.WindowTotal(2000));
        Assert.Equal(2, window.WindowMessages(BroadcastCategory.HeavyShipUpdates, 2000)
            + window.WindowMessages(BroadcastCategory.LightRankedPose, 2000));
        Assert.Equal(4, telemetry.Probes);
    }

    [Fact]
    public void Record_path_allocates_nothing_after_warmup()
    {
        var telemetry = new BroadcastTelemetry();
        telemetry.SetSecond(3000);
        var peer = new ConnectionId(9);
        for (int i = 0; i < 64; i++) telemetry.RecordSend(peer, i % 3, BroadcastCategory.ReliableKeyed, i, 0);
        for (int i = 0; i < 400; i++) telemetry.Peer(peer).MarkPose((short)i, i);
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                telemetry.RecordSend(peer, i % 3, BroadcastCategory.ReliableKeyed, i, 0);
                telemetry.Peer(peer).MarkPose((short)(i % 400), i);
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void Retirement_drops_peer_and_ship_state()
    {
        var telemetry = new BroadcastTelemetry();
        telemetry.SetSecond(4000);
        var peerA = new ConnectionId(1);
        var peerB = new ConnectionId(2);
        telemetry.RecordSend(peerA, 0, BroadcastCategory.Other, 10, 0);
        telemetry.RecordSend(peerB, 0, BroadcastCategory.Other, 20, 0);
        telemetry.Peer(peerA).MarkPose(100, 0);
        telemetry.Peer(peerA).MarkPose(101, 0);
        telemetry.Peer(peerB).MarkPose(100, 0);
        Assert.Equal((2, 3), (telemetry.PeerCount, telemetry.PoseStampCount()));
        telemetry.RetireShips(new HashSet<short> { 100 });
        Assert.Equal(2, telemetry.PoseStampCount());
        telemetry.RetirePeer(peerB);
        Assert.Equal((1, 1), (telemetry.PeerCount, telemetry.PoseStampCount()));
        telemetry.RetireShips(new HashSet<short>());
        Assert.Equal(0, telemetry.PoseStampCount());
    }
}

/// <summary>
/// P983 — the fixture half: a real server broadcast projection, recorded
/// off/on, byte-identical, with the diagnostic's totals equal to the bytes the
/// transport sink actually received.
/// </summary>
[Collection("LiveNetwork")]
public sealed class BroadcastTelemetryFixtureTests
{
    private static ServerConfig Config(bool budget = false, bool profiler = false) => new()
    {
        ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
        Profiler = new() { Enabled = profiler, BroadcastBudget = budget },
        Broadcast = new() { MinUpdateHz = 2, ShipUpdateModel = "native" },
        Games = [new() { Name = "P983", Map = "XXV_simple.igc", Teams = 2,
            CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
    };

    private sealed record Frame(uint Tick, uint Peer, int Key, bool Guaranteed, byte[] Bytes);

    private static List<Frame> Replay(Srv server, IReadOnlyList<(ConnectionId Conn, Ship Ship, Sector Sector)> peers,
        int ticks = 24)
    {
        server.TestResetSnapshotReplay();
        server.TestSeedPeers(peers);
        var frames = new List<Frame>();
        uint tick = 0;
        server.TestPublicationCapture = (peer, bytes, key, guaranteed) => frames.Add(new(tick, peer.Value, key, guaranteed, bytes));
        try
        {
            for (; tick < ticks; tick++)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    var ship = peers[i].Ship;
                    ship.Position = new(i * 13 + tick * (i % 3 + 1), (i % 7) * 100, tick * 2);
                    ship.Velocity = new(i % 3, 0, 2);
                    ship.Orientation.Reset();
                    ship.Orientation.Yaw(0.11f * (i + tick));
                }
                server.TestProjectRecordedTick(tick, snapshot: true);
                server.FlushBroadcastSnapshots();
            }
        }
        finally { server.TestPublicationCapture = null; }
        return frames;
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Wire_transcript_is_byte_identical_and_counters_equal_transport_bytes()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        var config = Config(budget: false);
        server.Boot(config);
        var peers = UpdateCadenceTests.Seed(server, ships: 24, viewers: 4);
        server.TestMission!.Stage = MissionStage.Started;

        var off = Replay(server, peers);

        // Enable the diagnostic with a frozen clock so the whole replay lands in
        // one window and the totals are comparable to the captured bytes.
        server.TestSetBroadcastTelemetry(true);
        var telemetry = server.BroadcastBudgetTelemetry!;
        telemetry.Clock = () => 5000;
        telemetry.SetSecond(5000);
        telemetry.SimNowMs = 20 * 50;
        var on = Replay(server, peers);

        Assert.Equal(off.Count, on.Count);
        Assert.Equal(off.Select(f => (f.Tick, f.Peer, f.Key, f.Guaranteed)), on.Select(f => (f.Tick, f.Peer, f.Key, f.Guaranteed)));
        Assert.Equal(off.Select(f => f.Bytes), on.Select(f => f.Bytes));

        long captured = on.Sum(f => (long)f.Bytes.Length);
        Assert.True(telemetry.Probes > 0, "the diagnostic recorded no send while enabled");
        Assert.Equal(captured, telemetry.WindowTotal(5000));
        Assert.True(telemetry.WindowBytes(BroadcastCategory.HeavyShipUpdates, 5000) > 0,
            "no heavy ship-update bytes were booked");
        Assert.True(telemetry.WindowBytes(BroadcastCategory.LightRankedPose, 5000) > 0,
            "the ranked path's LIGHT(175) tail was not booked separately");
        Assert.True(telemetry.WindowBytes(BroadcastCategory.ReliableKeyed, 5000) > 0,
            "no keyed lane bytes were booked");
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Off_mode_records_nothing_and_on_mode_allocates_nothing_extra()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        var config = Config();
        // P991 default ON (2026-11-10): with the change gate the number of
        // SHIP_STATUS sends differs from call to call (edges, not a fixed
        // refresh), so consecutive Measure() calls send different packets and
        // the off/on byte comparison would measure the gate, not the
        // telemetry. Pin the refresh path here; the telemetry's own send-path
        // hooks are identical for both.
        config.Broadcast!.ShipStatusChangeGate = false;
        server.Boot(config);
        var peers = UpdateCadenceTests.Seed(server, ships: 24, viewers: 4);
        server.TestMission!.Stage = MissionStage.Started;
        Assert.Null(server.BroadcastBudgetTelemetry);
        Replay(server, peers, ticks: 8);
        Assert.Equal(0, server.TestBroadcastTelemetryProbes);   // off: no counter work at all

        // Warm the projection AND the diagnostic's first-touch dictionaries (the
        // rank budget re-poses only a few ships per tick, so several ticks are
        // needed before every visible ship holds a stamp). Measure the send path
        // itself — a whole projection tick also allocates for latches that grow
        // with new (peer, ship) pairs, which is noise unrelated to the counters.
        server.TestSetBroadcastTelemetry(true);
        Replay(server, peers, ticks: 40);
        Assert.True(server.TestBroadcastTelemetryProbes > 0);
        //
        // Two costs are not the counters': each arm's first call (off: 16 overdue
        // status frames; on: one 3,280-byte record per viewer, because the seam
        // starts a new BroadcastTelemetry), and the ranking, which sends 974, 1,013
        // or 1,052 bytes in turn. So one call per arm is not measured, and only
        // calls that sent the same bytes are compared. The smallest of several
        // calls drops one-time pool growth, never an allocation made per send.
        Dictionary<(int Packets, long Sent), long> Measure(bool on)
        {
            server.TestSetBroadcastTelemetry(on);
            server.TestCollectBroadcast(120, parallel: false, "both");
            var smallest = new Dictionary<(int, long), long>();
            for (int call = 0; call < 12; call++)
            {
                int packets = 0;
                long sent = 0;
                server.TestPublicationSizeCapture = (_, size, _, _) => { packets++; sent += size; };
                long allocated = Allocated(() => server.TestCollectBroadcast(120, parallel: false, "both"), server);
                server.TestPublicationSizeCapture = null;
                var key = (packets, sent);
                smallest[key] = smallest.TryGetValue(key, out long seen) ? Math.Min(seen, allocated) : allocated;
            }
            return smallest;
        }
        var off = Measure(on: false);
        var on = Measure(on: true);
        Assert.True(server.TestBroadcastTelemetryProbes > 0);
        var shared = off.Keys.Intersect(on.Keys).ToArray();
        Assert.NotEmpty(shared);
        Assert.All(shared, key => Assert.True(on[key] <= off[key],
            $"the enabled diagnostic allocated extra bytes on the send path ({key.Packets} packets, {key.Sent} bytes sent: off={off[key]} on={on[key]})"));
    }

    private static long Allocated(Action action, Srv server)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        server.FlushBroadcastSnapshots();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Update_age_reports_sim_ms_percentiles_against_the_recorded_transcript()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(Config(budget: true));
        var peers = UpdateCadenceTests.Seed(server, ships: 24, viewers: 4);
        var mission = server.TestMission!;
        mission.Stage = MissionStage.Started;
        var telemetry = server.BroadcastBudgetTelemetry!;
        telemetry.SetSecond(6000);
        const int ticks = 20;
        var frames = new List<Frame>();
        uint tick = 0;
        server.TestPublicationCapture = (peer, bytes, key, guaranteed) => frames.Add(new(tick, peer.Value, key, guaranteed, bytes));
        var lastPose = new Dictionary<(uint Peer, short Ship), uint>();
        try
        {
            for (; tick < ticks; tick++)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    var ship = peers[i].Ship;
                    ship.Position = new(i * 13 + tick * (i % 3 + 1), (i % 7) * 100, tick * 2);
                    ship.Velocity = new(i % 3, 0, 2);
                }
                telemetry.SimNowMs = tick * 50.0;   // 20 ups → 50 ms per tick
                server.TestProjectRecordedTick(tick, snapshot: true);
                server.FlushBroadcastSnapshots();
                foreach (var frame in frames.Where(f => f.Tick == tick))
                    foreach (var heavy in UpdateCadenceTests.Heavy([frame.Bytes]))
                        foreach (var entry in heavy.HeavyShipEntries)
                            lastPose[(frame.Peer, entry.ShipId)] = tick;
            }
        }
        finally { server.TestPublicationCapture = null; }

        double simNowMs = (ticks - 1) * 50.0;
        telemetry.SimNowMs = simNowMs;
        var report = server.TakeBroadcastBudgetReport(6000, 5);
        Assert.Contains("[broadcast-budget]", report);
        Assert.Contains("[bb-category]", report);
        Assert.Contains("[bb-age]", report);
        Assert.Contains("[bb-queue]", report);
        Assert.Contains("[bb-top]", report);

        var ages = lastPose.Values.Select(t => simNowMs - t * 50.0).OrderBy(v => v).ToArray();
        string ageLine = report.Split('\n').First(line => line.Contains("[bb-age]"));
        var (samples, p50, p95, max) = ParseAge(ageLine);
        Assert.Equal(ages.Length, samples);
        Assert.True(Math.Abs(p95 - PercentileUpper(ages, 0.95)) <= 50,
            $"p95 {p95}ms does not match the transcript's {PercentileUpper(ages, 0.95)}ms (50 ms bins)");
        Assert.True(Math.Abs(max - ages[^1]) <= 1, $"max {max}ms does not match the transcript's {ages[^1]}ms");
        Assert.True(p50 > 0, "no peer library was ever re-posed, so the age sample is empty");
        Assert.Contains("older1s=", ageLine);
    }

    private static double PercentileUpper(double[] sorted, double fraction)
    {
        int rank = (int)Math.Ceiling(sorted.Length * fraction);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }

    private static (long Samples, double P50, double P95, double Max) ParseAge(string line)
    {
        long samples = (long)Field(line, "samples=");
        return (samples, Field(line, "p50="), Field(line, "p95="), Field(line, "max="));
    }

    private static double Field(string line, string key)
    {
        int start = line.IndexOf(key, StringComparison.Ordinal) + key.Length;
        int end = start;
        while (end < line.Length && (char.IsDigit(line[end]) || line[end] is '.' or '-')) end++;
        return double.Parse(line[start..end], System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The profiler's CSV path carries the diagnostic's rows when set
    /// (bb-total/bb-peer kinds; the P600 header rows stay untouched).</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Report_writes_bb_rows_to_the_profiler_csv()
    {
        Require.Artwork();
        string csv = Path.Combine(Path.GetTempPath(), $"p983-broadcast-budget-{Guid.NewGuid():N}.csv");
        try
        {
            using var server = new Srv { SpawnInitialMinersAtBoot = false };
            server.Boot(Config(budget: true));
            // AFTER Boot: ApplyProfilerConfig(config.Profiler) would turn it off.
            Allegiance.Core.Profiling.TickProfiler.Configure(true, 3600, csv);
            var peers = UpdateCadenceTests.Seed(server, ships: 24, viewers: 4);
            server.TestMission!.Stage = MissionStage.Started;
            var telemetry = server.BroadcastBudgetTelemetry!;
            telemetry.SetSecond(9000);
            for (uint tick = 0; tick < 3; tick++) server.TestProjectRecordedTick(tick, snapshot: true);
            server.FlushBroadcastSnapshots();
            server.TestEmitBroadcastBudgetWindow();
            string[] lines = File.ReadAllLines(csv);
            Assert.Contains(lines, line => line.Contains(",bb-total,"));
            Assert.Contains(lines, line => line.Contains(",bb-peer,"));
        }
        finally
        {
            Allegiance.Core.Profiling.TickProfiler.Configure(false, 5, null);
            File.Delete(csv);
        }
    }

    /// <summary>The PORT ship-update model also stamps poses (its HEAVY builder is
    /// the live loopback path; the native ranked builder is the rig baseline).</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Port_model_also_stamps_poses()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        var config = Config(budget: true);
        config.Broadcast = new() { MinUpdateHz = 2, ShipUpdateModel = "port" };
        server.Boot(config);
        var peers = UpdateCadenceTests.Seed(server, ships: 24, viewers: 4);
        server.TestMission!.Stage = MissionStage.Started;
        var telemetry = server.BroadcastBudgetTelemetry!;
        telemetry.SetSecond(8000);
        for (uint tick = 0; tick < 5; tick++)
        {
            telemetry.SimNowMs = tick * 50.0;
            server.TestProjectRecordedTick(tick, snapshot: true);
        }
        server.FlushBroadcastSnapshots();
        Assert.True(server.BroadcastTelemetryCounts().PoseStamps > 0,
            $"the port model sent heavy poses but the update-age table stayed empty " +
            $"(counts={server.BroadcastTelemetryCounts()} probes={server.TestBroadcastTelemetryProbes})");
    }

    /// <summary>What the diagnostic does per tick, counted, on the largest fixture
    /// this suite runs locally (144 seated peers, one sector): one record per frame
    /// handed to the transport, one sweep mark per peer, one stamp per pose sent.
    /// Counted, not timed: its share of the tick moved between 0.6 and 4 % on
    /// unchanged code with the build mode and the machine's other work. That a
    /// record allocates nothing is checked by the two allocation tests above.</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Enabled_diagnostic_does_each_piece_of_work_once_per_tick()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(Config(budget: true));
        var peers = UpdateCadenceTests.Seed(server, ships: 144, viewers: 144);
        server.TestMission!.Stage = MissionStage.Started;
        for (int i = 0; i < peers.Count; i++) peers[i].Ship.SideId = (short)(i % 2);
        var telemetry = server.BroadcastBudgetTelemetry!;
        telemetry.SetSecond(7000);
        long frames = 0;
        server.TestPublicationSizeCapture = (_, _, _, _) => Interlocked.Increment(ref frames);
        for (uint tick = 1; tick <= 20; tick++)
        {
            for (int i = 0; i < peers.Count; i++)
                peers[i].Ship.Position = new(i * 13 + tick * (i % 3 + 1), (i % 7) * 100, tick * 2);
            telemetry.SimNowMs = tick * 50.0;
            long framesBefore = frames, recordsBefore = telemetry.Probes;
            long posesBefore = server.ShipEncodingCounters.RelativePositions;
            server.TestProjectRecordedTick(tick, snapshot: true);
            server.FlushBroadcastSnapshots();

            Assert.True(frames - framesBefore >= peers.Count, $"tick {tick}: only {frames - framesBefore} frames were sent");
            Assert.Equal(frames - framesBefore, telemetry.Probes - recordsBefore);
            int stamps = 0;
            foreach (var (_, peer) in telemetry.SnapshotPeers())
            {
                Assert.Equal(tick, peer.Sweeps);
                foreach (var stamp in peer.LastPoses)
                    if (stamp.SimMs == telemetry.SimNowMs) stamps++;
            }
            Assert.Equal(peers.Count, telemetry.PeerCount);
            Assert.Equal(server.ShipEncodingCounters.RelativePositions - posesBefore, stamps);
        }
    }

    /// <summary>P983 loopback showcase: the largest local fixture (144 peers, one
    /// sector, all four send families live) with the diagnostic on, emitting the
    /// report block the report doc quotes as its sample table.</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    public void Loopback_showcase_emits_a_bytes_and_update_age_table()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(Config(budget: true));
        var peers = UpdateCadenceTests.Seed(server, ships: 144, viewers: 144);
        var mission = server.TestMission!;
        mission.Stage = MissionStage.Started;
        var telemetry = server.BroadcastBudgetTelemetry!;
        var core = mission.Core;
        var sector = peers[0].Sector;
        var probe = new Probe(25000, sector, core.ProbeTypes.Values.First(), new(10, 20, 30), 0, 0, peers[0].Ship);
        var mine = new Mine(25001, sector, core.MineTypes.Values.First(), new(20, 30, 40), 0, peers[0].Ship);
        sector.Add(probe); sector.Add(mine);
        foreach (var station in sector.StationRuntimes) station.SideVisibility.SetSideVisibility(0, true);
        for (int i = 0; i < peers.Count; i++)
        {
            peers[i].Ship.SideId = 0;
            peers[i].Ship.CommandTarget = peers[(i + 1) % peers.Count].Ship;
        }
        // Real wall clock: the rolling 5 × 1 s buckets then hold the fixture's
        // own elapsed seconds (the trend line is not degenerate).
        double startWall = telemetry.Clock();
        uint tick = 0;
        for (; tick < 400; tick++)
        {
            for (int i = 0; i < peers.Count; i++)
            {
                var ship = peers[i].Ship;
                ship.Position = new(i * 13 + tick * (i % 3 + 1), (i % 7) * 100, tick * 2);
                ship.Velocity = new(i % 3, 0, 2);
                ship.Orientation.Reset();
                ship.Orientation.Yaw(0.11f * (i + tick));
            }
            telemetry.SimNowMs = tick * 50.0;
            telemetry.RefreshSecond();
            server.TestProjectRecordedTick(tick, snapshot: true);
        }
        server.FlushBroadcastSnapshots();
        double now = telemetry.Clock();
        var report = server.TakeBroadcastBudgetReport(now, Math.Max(0.001, now - startWall));
        Console.WriteLine(report);
        Assert.Contains("[bb-category]", report);
        Assert.Contains("heavy=", report);
        Assert.Contains("ageShips=", report);
        Assert.Contains("[bb-age] visiblePairs=", report);
        Assert.True(telemetry.WindowTotal((long)now) > 0);
    }
}
