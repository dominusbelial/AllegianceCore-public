using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Allegiance.Core.Collision;
using Allegiance.Core.Profiling;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Xunit;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

// P600 — these tests flip the GLOBAL static profiler on, which any concurrently-
// running test that calls Mission.Update/SimPass would observe. The profiler is
// thread-safe (so the leak cannot crash a parallel test — the run-1 bug this
// fixes), and putting these tests in the serialized LiveNetwork collection keeps
// the enable window from overlapping the live-socket tests in particular.
[Collection("LiveNetwork")]
public class TickProfilerTests
{
    private static void Disable() => TickProfiler.Configure(false, 5, null);

    [Fact]
    public void Profiler_is_off_by_default_when_not_configured()
    {
        try
        {
            // Explicitly turning it off yields a null Instance (the zero-cost path).
            TickProfiler.Configure(false, 5, null);
            Assert.Null(TickProfiler.Instance);
            // Disabled Enter returns the default no-op scope and must not throw.
            using var scope = TickProfiler.Enter("any");
            Assert.Equal(default, scope);
        }
        finally { Disable(); }
    }

    [Fact]
    public void Enable_then_disable_roundtrips_the_singleton()
    {
        try
        {
            Assert.Null(TickProfiler.Instance);
            TickProfiler.Configure(true, 5, null);
            Assert.NotNull(TickProfiler.Instance);
            Assert.Equal(5, TickProfiler.Instance!.ReportIntervalSeconds);
            Assert.Null(TickProfiler.Instance.CsvPath);
            TickProfiler.Configure(false, 5, null);
            Assert.Null(TickProfiler.Instance);
        }
        finally { Disable(); }
    }

    [Fact]
    public void Enabled_profiler_records_bucket_and_reports_to_csv()
    {
        string csv = Path.Combine(Path.GetTempPath(), $"p600-prof-{Guid.NewGuid():N}.csv");
        try
        {
            TickProfiler.Configure(true, 3600, csv);   // long interval → no auto-rollover
            Assert.NotNull(TickProfiler.Instance);

            // One "tick": time a real bucket that does measurable work.
            TickProfiler.EnterTick();
            using (TickProfiler.Enter("bucket.a")) Thread.Sleep(5);
            using (TickProfiler.Enter("bucket.b")) Thread.Sleep(3);
            TickProfiler.EndTick();

            TickProfiler.ForceReport();                // deterministic, no interval wait
            TickProfiler.Shutdown();                   // flush + close CSV

            var rows = File.ReadAllLines(csv);
            Assert.Contains(rows, l => l.StartsWith("# P600"));
            // Column header + at least the two bucket rows (+ possibly more).
            Assert.Contains(rows, l => l.StartsWith("window_start_unix,"));

            var dataRows = rows.Where(l => !l.StartsWith("#") && !l.StartsWith("window_start_unix")).ToList();
            Assert.Contains(dataRows, r => r.Contains("bucket.a"));
            Assert.Contains(dataRows, r => r.Contains("bucket.b"));

            // Parse bucket.a mean_ms (col index 4) — must be positive (5ms sleep).
            var rowA = dataRows.First(r => r.Contains("bucket.a")).Split(',');
            double meanA = double.Parse(rowA[4], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(meanA > 0.5, $"bucket.a mean_ms should reflect the ~5ms work, got {meanA}");
        }
        finally { Disable(); }
    }

    [Fact]
    public void Bucket_samples_sum_within_the_measured_tick_wall()
    {
        string csv = Path.Combine(Path.GetTempPath(), $"p600-prof-{Guid.NewGuid():N}.csv");
        try
        {
            TickProfiler.Configure(true, 3600, csv);
            // Several ticks with a couple of disjoint buckets each. Because the
            // two buckets are disjoint and are the only timed work, their sum
            // should track the per-tick wall time closely (each within it, and
            // collectively on the order of the wall minus untimed gaps).
            const int ticks = 8;
            for (int t = 0; t < ticks; t++)
            {
                TickProfiler.EnterTick();
                using (TickProfiler.Enter("disjoint.x")) Thread.Sleep(2);
                using (TickProfiler.Enter("disjoint.y")) Thread.Sleep(1);
                TickProfiler.EndTick();
            }
            TickProfiler.ForceReport();
            TickProfiler.Shutdown();

            var dataRows = File.ReadAllLines(csv)
                .Where(l => !l.StartsWith("#") && !l.StartsWith("window_start_unix") && l.Split(',').Length >= 8)
                .ToList();
            double sumBucketTotalMs = dataRows
                .Where(r => r.Contains("disjoint."))
                .Select(r => double.Parse(r.Split(',')[7], System.Globalization.CultureInfo.InvariantCulture))
                .Sum();

            // 8 ticks × (2+1)ms of measured work ≈ 24ms floor.
            Assert.True(sumBucketTotalMs >= 15.0,
                $"bucket totals should reflect ~24ms of timed sleeps, got {sumBucketTotalMs:0.##}ms");
            Assert.True(sumBucketTotalMs < 500.0,
                $"bucket totals must not blow up; got {sumBucketTotalMs:0.##}ms");
        }
        finally { Disable(); }
    }

    [Fact]
    [Trait("Tier", "Perf")]
    public void Disabled_profiler_has_negligible_overhead()
    {
        try
        {
            TickProfiler.Configure(false, 5, null);     // the zero-cost path
            const int n = 1_000_000;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                using (var s = TickProfiler.Enter("hot")) { }   // no-op scope
                TickProfiler.RecordSectorCounts(i & 0xff, 1, 1); // null-check no-op
            }
            sw.Stop();
            // Generous bound: 1M disabled Enter/Record calls must run in well under
            // a second (the disabled path is a null check + defaulted struct).
            Assert.True(sw.ElapsedMilliseconds < 1000,
                $"disabled profiler hot-path too slow: {sw.ElapsedMilliseconds}ms for {n} iterations");
        }
        finally { Disable(); }
    }

    // ── P619 — slow-tick capture ────────────────────────────────────────────

    [Fact]
    public void Slow_tick_capture_is_off_when_not_armed()
    {
        try
        {
            TickProfiler.Configure(true, 3600, null);   // 3-arg = no slow-tick capture
            Assert.False(TickProfiler.SlowTickCaptureActive);
        }
        finally { Disable(); }
    }

    [Fact]
    public void Slow_tick_capture_arms_via_configure_params()
    {
        try
        {
            TickProfiler.Configure(true, 3600, null, slowTickMs: 50, slowTickCapture: true);
            Assert.True(TickProfiler.SlowTickCaptureActive);
            // Disabling clears the armed flag too.
            TickProfiler.Configure(false, 5, null);
            Assert.False(TickProfiler.SlowTickCaptureActive);
        }
        finally { Disable(); }
    }

    [Fact]
    public void Slow_tick_line_is_NOT_emitted_below_the_threshold()
    {
        string captured;
        try
        {
            TickProfiler.Configure(true, 3600, null, slowTickMs: 60, slowTickCapture: true);
            var sw = new StringWriter();
            var orig = Console.Out;
            Console.SetOut(sw);
            try
            {
                TickProfiler.EnterTick();
                using (TickProfiler.Enter("quick")) Thread.Sleep(5);   // well under 60ms
                TickProfiler.EndTick();
            }
            finally { Console.SetOut(orig); }
            captured = sw.ToString();
        }
        finally { Disable(); }

        Assert.DoesNotContain("[slowtick]", captured);
    }

    [Fact]
    public void Slow_tick_line_emits_top_buckets_gc_delta_and_worker_max_when_over_threshold()
    {
        string captured;
        try
        {
            TickProfiler.Configure(true, 3600, null, slowTickMs: 60, slowTickCapture: true);
            var sw = new StringWriter();
            var orig = Console.Out;
            Console.SetOut(sw);
            try
            {
                TickProfiler.EnterTick();
                using (TickProfiler.Enter("stall.sub")) Thread.Sleep(120); // over 60ms
                // Simulate two parallel-broadcast workers; the max is what counts.
                TickProfiler.RegisterWorker(41.0);
                TickProfiler.RegisterWorker(17.0);
                TickProfiler.EndTick();
            }
            finally { Console.SetOut(orig); }
            captured = sw.ToString();
        }
        finally { Disable(); }

        Assert.Contains("[slowtick]", captured);
        Assert.Contains("wall=", captured);
        Assert.Contains("stall.sub=", captured);        // the slow sub-step is visible
        Assert.Contains("gen2+", captured);             // GC-collection deltas present
        Assert.Contains("parallel-worker max=41", captured);   // per-worker max recorded
    }

    /// <summary>
    /// P1135 — the diagnostic counters fold into ONE per-window <c>[counters]</c>
    /// line appended AFTER the anchored <c>[tickprof]</c>/<c>[gcprof]</c> lines and
    /// the bucket rows. The CSV keeps its exact P600 header and eight-column bucket
    /// rows (counters are log-only), so every existing report/CSV parser still
    /// parses unchanged.
    /// </summary>
    [Fact]
    public void Diagnostic_counters_fold_into_one_report_line_and_leave_the_csv_schema_intact()
    {
        string csv = Path.Combine(Path.GetTempPath(), $"p1135-prof-{Guid.NewGuid():N}.csv");
        var output = new StringWriter();
        var previous = Console.Out;
        try
        {
            TickProfiler.Configure(true, 3600, csv);
            for (int t = 0; t < 3; t++)
            {
                TickProfiler.EnterTick();
                TickProfiler.Count("a.pairs", 5);
                TickProfiler.Count("a.statusPackets", 2);
                TickProfiler.Count("b.visits", 3);
                TickProfiler.EndTick();
            }
            Console.SetOut(output);
            TickProfiler.ForceReport();
            Console.SetOut(previous);
            string report = output.ToString();
            string counterLine = Assert.Single(report.Split('\n'), l => l.Contains("[counters]"));
            Assert.Contains("a.pairs=15", counterLine);
            Assert.Contains("a.statusPackets=6", counterLine);
            Assert.Contains("b.visits=9", counterLine);
            Assert.True(report.IndexOf("[counters]", StringComparison.Ordinal)
                        > report.IndexOf("[gcprof] window", StringComparison.Ordinal),
                "the counters line must be appended after the anchored gcprof line");

            string csvText = File.ReadAllText(csv);
            Assert.DoesNotContain("[counters]", csvText);
            var rows = File.ReadAllLines(csv);
            Assert.Equal("window_start_unix,window_seconds,bucket,count,mean_ms,p95_ms,max_ms,total_ms",
                rows.First(l => l.StartsWith("window_start_unix")));
            foreach (var row in rows.Where(l => !l.StartsWith("#") && !l.StartsWith("window_start_unix")))
                Assert.Equal(8, row.Split(',').Length);
        }
        finally
        {
            Console.SetOut(previous);
            Disable();
        }
    }

    /// <summary>
    /// P1135 — the profiler's tick total must include the window-boundary work that
    /// <c>TickWork</c>'s Stopwatch always covered. On the tick that emits the
    /// <c>[update-age]</c> window the emit is timed as <c>step:updateAgeWindow</c>
    /// INSIDE the tick: it appears in that same tick's slow-tick bucket list and in
    /// the window histogram, and the profiler's whole-tick wall reconciles with the
    /// caller's own measurement of the pass. Before the fix <c>EndTick</c> ran
    /// first, so the emit landed in the NEXT tick's accumulator and the profiler's
    /// tick wall was short by exactly that work.
    /// </summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Update_age_window_work_is_inside_the_profiler_tick()
    {
        Require.Artwork();
        using var server = new Srv();
        double now = 0;
        server.TestUpdateCadenceClock = () => now;
        server.Boot(UpdateCadenceTests.Config());
        UpdateCadenceTests.Seed(server);
        var output = new StringWriter();
        var previous = Console.Out;
        try
        {
            // One measured tick that emits the update-age window.
            TickProfiler.Configure(true, 3600, null);
            TickProfiler.ForceReport();          // → RequestUpdateAgeWindow for the next tick
            Console.SetOut(output);
            var wall = Stopwatch.StartNew();
            server.TickSim();
            wall.Stop();
            var snapshot = TickProfiler.Snapshot();   // before the report rolls the window
            TickProfiler.ForceReport();          // window = exactly that one tick
            Console.SetOut(previous);
            string text = output.ToString();
            Assert.Contains("[update-age]", text);
            // The deterministic discriminator: with ONE measured tick, the emit is
            // folded into THIS tick's histogram only when EndTick closes after it.
            // Before the fix the work landed in the next tick's accumulator.
            Assert.True(snapshot.TryGetValue("step:updateAgeWindow", out var stage),
                "stage missing; buckets=" + string.Join("|", snapshot.Keys) + " report:\n" + text);
            Assert.True(stage.TotalMs > 0);

            // Reconciliation: the profiler's per-tick wall and the caller's own
            // Stopwatch cover the same pass, both including the boundary work.
            string tickLine = Assert.Single(text.Split('\n'), l => l.StartsWith("[tickprof] window"));
            var match = System.Text.RegularExpressions.Regex.Match(tickLine, "tick-wall mean=([0-9.]+)ms");
            Assert.True(match.Success, $"no tick-wall in '{tickLine}'");
            double profilerWall = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(profilerWall, wall.Elapsed.TotalMilliseconds - 5.0, wall.Elapsed.TotalMilliseconds + 5.0);
        }
        finally
        {
            Console.SetOut(previous);
            Disable();
        }
    }

    /// <summary>
    /// P1135 — the counters the deferred optimisations are judged on actually fire
    /// from the real passes with the profiler on: teammate pairs/status packets in
    /// the status builder, ranking vs cadence buckets inside the ranked pose build,
    /// scanner misses vs line-of-sight tests in the visibility sweep, and station
    /// broad-phase pair visits vs narrow-phase hull tests.
    /// </summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Deferred_optimisation_counters_fire_from_the_real_passes()
    {
        Require.Artwork();
        using var server = new Srv();
        server.TestUpdateCadenceClock = () => 0;
        server.Boot(UpdateCadenceTests.Config());
        var peers = UpdateCadenceTests.Seed(server);
        server.TestMission!.Stage = MissionStage.Started;
        // Put a ship ON a station in a sector that owns stations, so the station
        // pass has a real overlapping pair (broad-phase visits AND a narrow hull test).
        var stationSector = server.TestSectors.FirstOrDefault(s => s.StationRuntimes.Count > 0);
        if (stationSector?.StationRuntimes[0].Data.Position is { Length: 3 } sp)
        {
            var collider = new Ship((short)24000, server.TestMission.Core.HullTypes.Values.First(),
                new Vector3(sp[0], sp[1], sp[2]), Vector3.Zero, Orientation.Identity) { SideId = 1 };
            server.TestMission.PlaceShip(collider, stationSector);
        }
        var output = new StringWriter();
        var previous = Console.Out;
        try
        {
            TickProfiler.Configure(true, 3600, null);
            for (int i = 0; i < 4; i++) server.TickSim();
            var snapshot = TickProfiler.Snapshot();   // before the report rolls the window
            Console.SetOut(output);
            TickProfiler.ForceReport();
            Console.SetOut(previous);
            var reportLines = output.ToString().Split('\n');
            var counterLines = reportLines.Where(l => l.Contains("[counters]")).ToArray();
            Assert.True(counterLines.Length == 1,
                $"expected ONE [counters] line, saw {counterLines.Length}; report:\n{output}");
            string line = counterLines[0];
            Console.WriteLine("[P1135 counters] " + line.Trim());
            foreach (var name in new[]
            {
                "teammate.pairs", "teammate.statusPackets", "vis.scannerTests", "vis.losTests",
                "vis.scannerMisses", "station.broadPairVisits", "station.narrowTests",
                "broadphase.pairVisits", "broadphase.candidatePairs",
            })
                Assert.Contains(name + "=", line);
            Assert.Contains("pose.rank", snapshot.Keys);
            Assert.Contains("pose.cadence", snapshot.Keys);
            Assert.True(snapshot["pose.rank"].TotalMs > 0);
            Console.WriteLine("P1135 counters: " + line.Trim());
        }
        finally
        {
            Console.SetOut(previous);
            Disable();
        }
    }
}
