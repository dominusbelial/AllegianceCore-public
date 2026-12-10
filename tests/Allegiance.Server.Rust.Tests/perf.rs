//! RS-H71 budget instrumentation: disabled cost, C#-shaped windows, nested
//! scope accounting, `/proc` + cgroup parsing and the 10 s samples CSV.
#[path = "../../tools/rs-perf-oracle/plan.rs"]
mod plan;

use allegiance_server::perf::linux;
use allegiance_server::perf::samples;
use allegiance_server::perf::window::{Config, Perf};
use allegiance_server::service::metrics::profiler::CSV_HEADER;
use allegiance_server::service::metrics::{Clock, Output};
use std::alloc::{GlobalAlloc, Layout, System};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicUsize, Ordering};

struct Counting;
static ALLOCS: AtomicUsize = AtomicUsize::new(0);
thread_local! {
    /// Per-thread counter: the test binary runs its cases in parallel threads,
    /// so only the calling thread's allocations may be compared.
    static THREAD_ALLOCS: std::cell::Cell<usize> = const { std::cell::Cell::new(0) };
}
fn count() {
    ALLOCS.fetch_add(1, Ordering::SeqCst);
    THREAD_ALLOCS.with(|c| c.set(c.get() + 1));
}
fn thread_allocs() -> usize {
    THREAD_ALLOCS.with(|c| c.get())
}
// SAFETY: test-only counter forwards each pointer/layout unchanged to System.
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, l: Layout) -> *mut u8 {
        count();
        unsafe { System.alloc(l) }
    }
    unsafe fn alloc_zeroed(&self, l: Layout) -> *mut u8 {
        count();
        unsafe { System.alloc_zeroed(l) }
    }
    unsafe fn realloc(&self, p: *mut u8, l: Layout, s: usize) -> *mut u8 {
        count();
        unsafe { System.realloc(p, l, s) }
    }
    unsafe fn dealloc(&self, p: *mut u8, l: Layout) {
        unsafe { System.dealloc(p, l) }
    }
}
#[global_allocator]
static A: Counting = Counting;

fn fixtures() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/perf")
}

fn synthetic() -> plan::Run {
    let text = std::fs::read_to_string(fixtures().join("synthetic-plan.json")).expect("plan");
    let plan = plan::Plan::parse(&text).expect("parse plan");
    let config = Config {
        label: "synthetic-20hz".to_owned(),
        csv: true,
        quantiles: true,
        samples_csv: true,
        proc_root: fixtures().join("proc"),
        cgroup_root: Some(fixtures().join("cgroup")),
        ..Config::default()
    };
    let clock = plan::Injected::new(plan.period_ms);
    let mut no_proc = |_: &plan::Injected| {};
    plan::run(
        &plan,
        config,
        clock,
        None,
        Some(("sim", 1234)),
        &mut no_proc,
    )
}

/// `TickProfiler.cs:332-337,566-606` disabled path: null interior, no clock, no
/// allocation. A counting global allocator proves the allocation half.
#[test]
fn disabled_path_allocates_zero_and_never_samples_the_clock() {
    let perf = Perf::disabled();
    let mut out = Output::default();
    assert!(!perf.enabled());
    let before = thread_allocs();
    for _ in 0..100_000 {
        perf.begin_tick();
        {
            let _stage = perf.stage("step:drain");
        }
        perf.counter("step:drain", "frames", 3);
        perf.queue("send", 1, 1);
        perf.pose_age("viewer", 0.1);
        perf.players(400);
        assert!(!perf.end_tick(&mut out));
    }
    assert_eq!(thread_allocs() - before, 0);
    assert!(out.stdout.is_empty() && out.csv.is_empty());
    assert!(perf.drain_samples().is_empty());
    assert_eq!(perf.last_tick_ms(), 0.);
    // Positive control: the allocator is counting.
    let before = thread_allocs();
    std::hint::black_box(vec![0u8; 512]);
    assert!(thread_allocs() > before && ALLOCS.load(Ordering::SeqCst) > 0);
    println!("100000 disabled ticks: allocations=0, sampler calls=0, allocator control passed");
}

/// The exit test: a deterministic 20 Hz workload with known exclusive per-stage
/// costs; the emitted window reproduces the known means/p95/max.
#[test]
fn synthetic_window_reproduces_known_means_p95_and_max() {
    let run = synthetic();
    assert_eq!(run.flushes, 12);
    // The host log capture prefixes every window block with its UTC capture
    // second; the raw stdout has no timestamps.
    assert!(run.log.starts_with(
        "2026-12-10T00:00:05Z [tickprof] window 5s ticks=100 [synthetic-20hz] tick-wall mean=8.80ms"
    ));
    assert_eq!(run.log.lines().count(), run.stdout.lines().count());
    let clock = plan::Injected::new(0.);
    clock.advance_us(1500);
    assert_eq!(clock.elapsed_ms(), 1);
    let windows: Vec<&str> = run
        .stdout
        .lines()
        .filter(|l| l.starts_with("[tickprof] window "))
        .collect();
    assert_eq!(windows.len(), 12);
    // Window 0 covers ticks 0..99 of the plan (period 50 ms, 5 s window).
    assert_eq!(
        windows[0],
        "[tickprof] window 5s ticks=100 [synthetic-20hz] tick-wall mean=8.80ms p95=9.12ms max=9.12ms"
    );
    let stage = |name: &str| -> String {
        run.stdout
            .lines()
            .find(|l| l.contains(&format!("[stage] {name:<34} exclusive")))
            .expect("stage line")
            .to_owned()
    };
    // Exclusive means are the plan's own costs; inclusive adds nested children.
    assert_eq!(
        stage("step:drain"),
        "  [stage] step:drain                         exclusive mean 0.50ms p95 0.52ms max 0.52ms  inclusive mean 0.50ms"
    );
    assert_eq!(
        stage("step:update"),
        "  [stage] step:update                        exclusive mean 0.90ms p95 0.90ms max 0.90ms  inclusive mean 2.40ms"
    );
    assert_eq!(
        stage("step:update/sector"),
        "  [stage] step:update/sector                 exclusive mean 1.50ms p95 1.60ms max 1.60ms  inclusive mean 1.50ms"
    );
    assert_eq!(
        stage("step:collision"),
        "  [stage] step:collision                     exclusive mean 2.30ms p95 2.40ms max 2.40ms  inclusive mean 3.10ms"
    );
    assert_eq!(
        stage("step:visibility"),
        "  [stage] step:visibility                    exclusive mean 1.25ms p95 1.40ms max 1.40ms  inclusive mean 1.25ms"
    );
    // Per-thread CPU from /proc/self/task/<tid>/stat (fixture: 95000 ms).
    assert!(
        run.stdout.lines().any(|l| l == "[threads] sim=95000.0ms"),
        "per-thread CPU line missing"
    );
    // P600 CSV rows: C# header and one row per bucket per window.
    assert!(run.csv.starts_with(CSV_HEADER));
    assert_eq!(run.csv.lines().count(), CSV_HEADER.lines().count() + 7 * 12);
    // The 10 s samples CSV keeps C#'s exact columns and 6 rows over 60 s.
    assert!(run.samples.starts_with(&format!("{}\n", samples::HEADER)));
    assert_eq!(run.samples.lines().count(), 7);
    println!(
        "synthetic: {} windows, tick-wall {} , {} csv rows, {} samples rows",
        windows.len(),
        windows[0],
        run.csv.lines().count(),
        run.samples.lines().count()
    );
}

/// Nested scopes are charged once: sum of exclusive means equals the tick wall
/// minus the unattributed remainder, and each parent's inclusive mean is its
/// exclusive plus its children's inclusive.
#[test]
fn nested_scopes_are_counted_once() {
    let run = synthetic();
    // Window 0 is the text before the second `[tickprof] window` header.
    let second = run
        .stdout
        .match_indices("[tickprof] window ")
        .nth(1)
        .map(|(i, _)| i)
        .unwrap();
    let window0 = &run.stdout[..second];
    let exclusive_total: f64 = window0
        .lines()
        .filter(|l| l.contains("[stage] ") && l.contains("exclusive mean"))
        .map(|l| {
            l.split("exclusive mean ")
                .nth(1)
                .and_then(|rest| rest.split("ms").next())
                .and_then(|v| v.parse::<f64>().ok())
                .expect("exclusive mean")
        })
        .sum();
    // 8.45 exclusive + 0.35 unattributed = 8.80 tick wall (window 0).
    assert!(
        (exclusive_total - 8.45).abs() < 0.005,
        "exclusive total {exclusive_total}"
    );
    let budget = window0
        .lines()
        .find(|l| l.starts_with("[budget] ") && l.contains("unattributedMeanMs=0.35 "))
        .expect("window 0 unattributed remainder is the tick overhead only");
    assert!(
        budget.contains("playerSeconds=2000.000"),
        "players 400 x 100 ticks x 50ms"
    );
    println!("exclusive mean total {exclusive_total}ms; unattributed 0.35ms; {budget}");
}

/// `/proc` and cgroup v2 fixtures: absent fields stay absent, values use kernel
/// units (USER_HZ ticks, microseconds, kB).
#[test]
fn proc_and_cgroup_fixtures_parse_in_kernel_units() {
    let root = fixtures();
    let snapshot = linux::snapshot(&root.join("proc"), Some(&root.join("cgroup")), 100.);
    assert_eq!(snapshot.proc_cpu_ms, Some(216_550.));
    assert_eq!(snapshot.main_thread_cpu_ms, Some(15_400.));
    assert_eq!(snapshot.rss_bytes, Some(412_345 * 1024));
    assert_eq!(snapshot.threads, Some(2));
    assert_eq!(snapshot.cgroup_cpu_us, Some(38_000_000));
    assert_eq!(snapshot.cgroup_throttled_us, Some(4_500));
    assert_eq!(snapshot.cgroup_memory_current, Some(612_345_678));
    assert_eq!(snapshot.cgroup_memory_peak, Some(701_234_567));
    assert_eq!(
        linux::thread_cpu_ms(&root.join("proc"), 1234, 100.),
        Some(95_000.)
    );
    assert_eq!(
        linux::thread_cpu_ms(&root.join("proc"), 1235, 100.),
        Some(29_000.)
    );
    // A `comm` containing spaces and parentheses must not shift the fields.
    // After the last ')': index 0 is field 3 (state), so utime (field 14) is
    // index 11 and stime (field 15) index 12.
    assert_eq!(
        linux::parse_stat_cpu("1 (a) b (c) S 11 12 13 14 15 16 17 18 19 20 21 22 23"),
        Some((21, 22))
    );
    // Absent paths are absent, never zero.
    let missing = linux::snapshot(&root.join("does-not-exist"), None, 100.);
    assert_eq!(missing, linux::Snapshot::default());
    println!("proc fixture: cpu=216550ms main=15400ms rss=412345kB threads=2 cgroup=38000ms");
}

/// The C# 10 s samples CSV: exact header, ISO-8601 seconds, UTC `Z` or a real
/// offset, and the columns `scripts/allegiance-index.py:236-248` reads.
#[test]
fn samples_csv_matches_the_csharp_columns() {
    assert_eq!(
        samples::HEADER,
        "ts,peers,proc_cpu_pct,main_thread_cpu_pct,threads,rss_mb,tx_bytes,rx_bytes,tx_kbps,rx_kbps"
    );
    assert_eq!(samples::timestamp(1_796_860_800), "2026-12-10T00:00:00");
    let row = samples::Row {
        utc_seconds: 1_796_860_800,
        offset_seconds: Some(-18_000),
        peers: 411,
        proc_cpu_pct: 230.9,
        main_thread_cpu_pct: 18.5,
        threads: 475,
        rss_mb: 291.0,
        tx_bytes: 111_919_358,
        rx_bytes: 4_354_116,
        tx_kbps: 89_534.8,
        rx_kbps: 3_483.3,
    };
    assert_eq!(
        samples::line(&row),
        "2026-12-10T00:00:00-05:00,411,230.9,18.5,475,291.0,111919358,4354116,89534.8,3483.3"
    );
    let utc = samples::Row {
        offset_seconds: None,
        ..row
    };
    assert!(samples::line(&utc).starts_with("2026-12-10T00:00:00Z,411,"));
}

/// The enabled path with no `/proc` reports the fields as absent instead of
/// inventing numbers, and keeps C#'s `[gcprof]` field order.
#[test]
fn absent_proc_and_allocator_are_reported_as_absent() {
    let mut out = Output::default();
    let clock = plan::Injected::new(50.);
    let sample = clock.clone();
    let config = Config {
        interval_seconds: 5,
        csv: true,
        samples_csv: true,
        proc_root: fixtures().join("does-not-exist"),
        cgroup_root: None,
        ..Config::default()
    };
    let perf = Perf::new(config, move || sample.clock(), &mut out);
    let mut flushed = false;
    for _ in 0..100 {
        perf.begin_tick();
        clock.advance_us(900);
        flushed |= perf.end_tick(&mut out);
        clock.next_tick(50_000);
    }
    assert!(flushed);
    let gc = out
        .stdout
        .lines()
        .find(|l| l.starts_with("[gcprof] "))
        .unwrap();
    assert!(gc.contains("alloc=absentMB (absentKB/tick)"), "{gc}");
    assert!(gc.contains("heapAfterGc=absentMB"), "{gc}");
    assert!(gc.contains("gc gen0=0 gen1=0 gen2=0"), "{gc}");
    let budget = out
        .stdout
        .lines()
        .find(|l| l.starts_with("[budget] "))
        .unwrap();
    assert!(
        budget.contains("absent=[rssMb,threads,procCpuMs,cgroupCpuMs]"),
        "{budget}"
    );
    assert!(budget.contains("playersPerBusyCore=absent"), "{budget}");
    println!("absent path: {gc}\n{budget}");
}

/// Forced flush prints an empty window instead of dividing by zero
/// (`TickProfiler.ForceReport`, :351-355).
#[test]
fn forced_report_prints_an_empty_window() {
    let mut out = Output::default();
    let clock = plan::Injected::new(50.);
    let sample = clock.clone();
    let config = Config {
        proc_root: fixtures().join("does-not-exist"),
        ..Config::default()
    };
    let perf = Perf::new(config, move || sample.clock(), &mut out);
    perf.flush(&mut out);
    assert_eq!(
        out.stdout.lines().next().unwrap(),
        "[tickprof] window 0s ticks=0 tick-wall mean=0.00ms p95=0.00ms max=0.00ms"
    );
    assert!(out.stdout.contains("[budget] window=0s ticks=0"));
}

/// A host-supplied clock sample is the only time source; the module never reads
/// one itself (the closure counts its invocations).
#[test]
fn clock_samples_come_only_from_the_host() {
    let mut out = Output::default();
    let calls = std::rc::Rc::new(std::cell::Cell::new(0));
    let counter = calls.clone();
    let clock = Clock {
        unix_seconds: 10,
        monotonic_ms: 0.,
        monotonic_ns: Some(0),
        sim_ms: 0.,
    };
    let perf = Perf::new(
        Config {
            proc_root: fixtures().join("does-not-exist"),
            interval_seconds: 1000,
            ..Config::default()
        },
        move || {
            counter.set(counter.get() + 1);
            clock
        },
        &mut out,
    );
    for _ in 0..10 {
        perf.begin_tick();
        drop(perf.stage("step:drain"));
        perf.end_tick(&mut out);
    }
    // 1 at construction + begin + stage enter + stage drop + end per tick.
    assert_eq!(calls.get(), 1 + 10 * 4);
    assert!(out.stdout.is_empty());
    println!(
        "caller clock sampled {} times, no window flushed",
        calls.get()
    );
}
