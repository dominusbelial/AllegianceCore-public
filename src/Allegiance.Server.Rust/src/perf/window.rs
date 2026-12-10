//! The window owner: tick/pass scopes, counters, whole-window facts and the
//! C#-shaped report lines.
//!
//! C# boundaries reproduced here:
//! - `TickWork`: `Stopwatch` around `SimPass` only, cadence sleep excluded
//!   (`Server.Lifecycle.cs:1796-1819`, `TickCadence` :1823).
//! - `EnterTick`/`EndTick`/`Report` window cadence and the `[tickprof]` header
//!   (`TickProfiler.cs:224-244,451-548`).
//! - `_cur` folding: one sample per bucket per tick, `[tickprof]` rows in
//!   descending mean order, nearest-rank p95 (`TickProfiler.cs:312-321,481-491`).
//! - `[gcprof]` field order and units (`TickProfiler.cs:509-514`), with the
//!   managed-GC fields this port cannot produce mapped by [`FIELD_MAP`].
//! - the 10 s samples CSV columns ([`crate::perf::samples`]).
//!
//! Additive lines (Rust-only, documented): `[stage]` (exclusive/inclusive per
//! scope, `[tickprof]` keeps C#'s inclusive numbers), `[budget]` (process and
//! cgroup CPU/RSS, player-seconds, players per busy core), `[allocprof]`
//! (counting-allocator window delta and per-thread totals), `[queues]` and
//! `[pose-age]`.

use crate::perf::alloc;
use crate::perf::counters::{Counters, PoseAges, Queues};
use crate::perf::linux;
use crate::perf::samples;
use crate::perf::scope::{Buckets, elapsed_ms};
use crate::service::metrics::profiler::{CSV_HEADER, max, mean, quantile};
use crate::service::metrics::{Clock, Output, number as n};
use std::cell::RefCell;
use std::fmt::Write as _;
use std::path::PathBuf;

/// Every C# field and what this port reports instead. Managed heap in Rust does
/// not exist, so the `[gcprof]` shape is kept with truthful substitutes.
pub const FIELD_MAP: &[(&str, &str)] = &[
    (
        "[gcprof] gc gen0/gen1/gen2",
        "no managed GC: always 0; real allocator activity is [allocprof]",
    ),
    (
        "[gcprof] pause / worstPause",
        "no managed pause: 0.0ms; scheduler stalls stay with the cadence owner",
    ),
    (
        "[gcprof] heapAfterGc",
        "no GC heap: process VmRSS, absent when /proc is unavailable",
    ),
    (
        "[gcprof] alloc",
        "counting allocator window delta when perf-count-alloc is installed, else absent",
    ),
    (
        "CSV window_start_unix/window_seconds/count",
        "identical: host UTC clock and raw tick durations",
    ),
    (
        "10 s samples tx/rx bytes",
        "host-owned transport totals supplied to Perf::transport",
    ),
];

#[derive(Clone, Debug)]
pub struct Config {
    /// C# `reportIntervalSeconds` (`TickProfiler.cs:142-147`), min 1.
    pub interval_seconds: i64,
    /// Simulation period, for player-seconds (`TickWork` cadence).
    pub period_ms: f64,
    /// P603 report label.
    pub label: String,
    /// P600 CSV rows.
    pub csv: bool,
    /// `ALLEGIANCE_BENCHMARK_METRICS` quantiles (`TickProfiler.cs:473-479`).
    pub quantiles: bool,
    /// Emit the C# 10 s samples CSV.
    pub samples_csv: bool,
    pub samples_seconds: i64,
    /// `USER_HZ` for `/proc` tick counters (100 on linux-x64).
    pub user_hz: f64,
    pub proc_root: PathBuf,
    pub cgroup_root: Option<PathBuf>,
    /// Expected stage count and ticks per window (pre-sized arenas).
    pub stages: usize,
    pub ticks: usize,
    /// ISO 8601 zone for the samples CSV (`None` = UTC `Z`).
    pub sample_offset_seconds: Option<i32>,
    /// Set by the host when it installed `perf::alloc::Counting`.
    pub counting_allocator: bool,
}

impl Default for Config {
    fn default() -> Self {
        Self {
            interval_seconds: 5,
            period_ms: 50.,
            label: String::new(),
            csv: false,
            quantiles: false,
            samples_csv: false,
            samples_seconds: 10,
            user_hz: 100.,
            proc_root: PathBuf::from("/proc"),
            cgroup_root: Some(PathBuf::from("/sys/fs/cgroup")),
            stages: 32,
            ticks: 128,
            sample_offset_seconds: None,
            counting_allocator: false,
        }
    }
}

/// Cumulative transport totals; the sampler differences them per row.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Transport {
    pub tx_bytes: i64,
    pub rx_bytes: i64,
}

struct Inner {
    window_start_unix: i64,
    sample_start_unix: i64,
    seq: i64,
    tick_start: Clock,
    last_tick_ms: f64,
    ticks: Vec<f64>,
    buckets: Buckets,
    counters: Counters,
    queues: Queues,
    ages: PoseAges,
    seated: i64,
    player_ticks: f64,
    proc_base: linux::Snapshot,
    sample_base: linux::Snapshot,
    alloc_base: Option<alloc::Totals>,
    threads: Vec<(String, i64)>,
    transport: Transport,
    sample_transport: Transport,
    samples: String,
}

/// One tick/stage budget recorder. Single owner (the sim thread); not `Sync`.
pub struct Perf {
    config: Config,
    enabled: bool,
    clock: Box<dyn Fn() -> Clock>,
    inner: RefCell<Inner>,
}

/// RAII stage scope. The disabled form has a null interior, so `Drop` is one
/// comparison and no clock read (`TickProfiler.cs:332-337,566-606`).
pub struct Stage<'a> {
    perf: Option<&'a Perf>,
}

impl Drop for Stage<'_> {
    fn drop(&mut self) {
        if let Some(perf) = self.perf {
            let now = (perf.clock)();
            perf.inner.borrow_mut().buckets.leave(now);
        }
    }
}

impl Perf {
    /// Disabled recorder: no clock, no arena, no allocation.
    pub fn disabled() -> Self {
        Self {
            config: Config::default(),
            enabled: false,
            clock: Box::new(Clock::default),
            inner: RefCell::new(Inner {
                window_start_unix: 0,
                sample_start_unix: 0,
                seq: 0,
                tick_start: Clock::default(),
                last_tick_ms: 0.,
                ticks: Vec::new(),
                buckets: Buckets::default(),
                counters: Counters::default(),
                queues: Queues::default(),
                ages: PoseAges::default(),
                seated: 0,
                player_ticks: 0.,
                proc_base: linux::Snapshot::default(),
                sample_base: linux::Snapshot::default(),
                alloc_base: None,
                threads: Vec::new(),
                transport: Transport::default(),
                sample_transport: Transport::default(),
                samples: String::new(),
            }),
        }
    }

    /// Enable recording. `clock` is the host's injected sample source; it is
    /// never called while disabled. CSV headers are written once, here.
    pub fn new(config: Config, clock: impl Fn() -> Clock + 'static, out: &mut Output) -> Self {
        let now = clock();
        if config.csv {
            out.csv.push_str(CSV_HEADER);
        }
        let mut samples = String::new();
        if config.samples_csv {
            samples.push_str(samples::HEADER);
            samples.push('\n');
        }
        let mut inner = Inner {
            window_start_unix: now.unix_seconds,
            sample_start_unix: now.unix_seconds,
            seq: 0,
            tick_start: Clock::default(),
            last_tick_ms: 0.,
            ticks: Vec::with_capacity(config.ticks),
            buckets: Buckets::default(),
            counters: Counters::default(),
            queues: Queues::default(),
            ages: PoseAges::default(),
            seated: 0,
            player_ticks: 0.,
            proc_base: linux::Snapshot::default(),
            sample_base: linux::Snapshot::default(),
            alloc_base: alloc::snapshot(),
            threads: Vec::new(),
            transport: Transport::default(),
            sample_transport: Transport::default(),
            samples,
        };
        inner.buckets.reserve(config.stages, config.ticks);
        inner.proc_base = linux::snapshot(
            &config.proc_root,
            config.cgroup_root.as_deref(),
            config.user_hz,
        );
        inner.sample_base = inner.proc_base;
        Self {
            config,
            enabled: true,
            clock: Box::new(clock),
            inner: RefCell::new(inner),
        }
    }

    pub fn enabled(&self) -> bool {
        self.enabled
    }

    pub fn config(&self) -> &Config {
        &self.config
    }

    /// Wall time of the last closed tick (the `TickWork` pass cost, no sleep).
    pub fn last_tick_ms(&self) -> f64 {
        self.inner.borrow().last_tick_ms
    }

    /// `TickProfiler.EnterTick`: start the pass, reset per-tick accumulation.
    pub fn begin_tick(&self) {
        if !self.enabled {
            return;
        }
        let now = (self.clock)();
        let mut inner = self.inner.borrow_mut();
        inner.tick_start = now;
        inner.seq += 1;
    }

    /// `TickProfiler.Enter` + `ProfilerScope`: one named stage scope. Nesting is
    /// charged once — the parent's exclusive time excludes its children.
    pub fn stage(&self, name: &str) -> Stage<'_> {
        if !self.enabled {
            return Stage { perf: None };
        }
        let now = (self.clock)();
        let mut inner = self.inner.borrow_mut();
        let bucket = inner.buckets.index(name);
        inner.buckets.enter(bucket, now);
        Stage { perf: Some(self) }
    }

    /// `TickProfiler.EndTick`: fold the tick, flush the window when due.
    pub fn end_tick(&self, out: &mut Output) -> bool {
        if !self.enabled {
            return false;
        }
        let now = (self.clock)();
        let mut inner = self.inner.borrow_mut();
        let wall = elapsed_ms(inner.tick_start, now);
        inner.last_tick_ms = wall;
        inner.ticks.push(wall);
        inner.player_ticks += inner.seated as f64;
        inner.buckets.end_tick();
        let due = now.unix_seconds - inner.window_start_unix >= self.config.interval_seconds.max(1);
        if due {
            self.report(&mut inner, now, out);
        }
        due
    }

    /// Forced report (`TickProfiler.ForceReport`, :351-355): empty windows are
    /// printed and histograms reset, sector-like last samples retained.
    pub fn flush(&self, out: &mut Output) {
        if !self.enabled {
            return;
        }
        let now = (self.clock)();
        self.report(&mut self.inner.borrow_mut(), now, out);
    }

    pub fn counter(&self, stage: &str, name: &str, value: i64) {
        if !self.enabled {
            return;
        }
        self.inner.borrow_mut().counters.record(stage, name, value);
    }

    pub fn queue(&self, name: &str, depth: i64, bytes: i64) {
        if !self.enabled {
            return;
        }
        self.inner.borrow_mut().queues.record(name, depth, bytes);
    }

    pub fn pose_age(&self, name: &str, seconds: f64) {
        if !self.enabled {
            return;
        }
        self.inner.borrow_mut().ages.record(name, seconds);
    }

    /// Active seated players, sampled once per tick by the host.
    pub fn players(&self, seated: i64) {
        if !self.enabled {
            return;
        }
        self.inner.borrow_mut().seated = seated;
    }

    /// Cumulative socket bytes, for the 10 s samples row.
    pub fn transport(&self, totals: Transport) {
        if !self.enabled {
            return;
        }
        self.inner.borrow_mut().transport = totals;
    }

    /// Register a worker thread's kernel tid for per-thread CPU reporting.
    pub fn register_thread(&self, label: &str, tid: i64) {
        if !self.enabled {
            return;
        }
        let mut inner = self.inner.borrow_mut();
        if !inner.threads.iter().any(|(l, _)| l == label) {
            inner.threads.push((label.to_owned(), tid));
        }
    }

    /// Drain the 10 s samples CSV accumulated since the last drain.
    pub fn drain_samples(&self) -> String {
        std::mem::take(&mut self.inner.borrow_mut().samples)
    }

    fn report(&self, inner: &mut Inner, now: Clock, out: &mut Output) {
        // P863: sample the process facts before formatting allocates.
        let proc_now = linux::snapshot(
            &self.config.proc_root,
            self.config.cgroup_root.as_deref(),
            self.config.user_hz,
        );
        let alloc_now = alloc::snapshot();
        let seconds = (now.unix_seconds - inner.window_start_unix) as f64;
        let start = inner.window_start_unix;
        inner.window_start_unix = now.unix_seconds;
        let ticks = inner.ticks.len();
        let total: f64 = inner.ticks.iter().fold(0., |a, b| a + b);
        let label = if self.config.label.is_empty() {
            String::new()
        } else {
            format!(" [{}]", self.config.label)
        };
        writeln!(
            out.stdout,
            "[tickprof] window {}s ticks={}{} tick-wall mean={}ms p95={}ms max={}ms",
            n(seconds, 2, true),
            ticks,
            label,
            n(mean(&inner.ticks), 2, false),
            n(quantile(&inner.ticks, 0.95), 2, false),
            n(max(&inner.ticks), 2, false)
        )
        .expect("string");
        if self.config.quantiles && !inner.ticks.is_empty() {
            let mut sorted = inner.ticks.clone();
            sorted.sort_by(f64::total_cmp);
            let mut histogram: Vec<(i64, i64)> = Vec::new();
            for t in &sorted {
                let us = (t * 1000.).round_ties_even() as i64;
                if let Some(last) = histogram.last_mut().filter(|last| last.0 == us) {
                    last.1 += 1;
                } else {
                    histogram.push((us, 1));
                }
            }
            let hist = histogram
                .iter()
                .map(|(k, c)| format!("{k}:{c}"))
                .collect::<Vec<_>>()
                .join(",");
            writeln!(
                out.stdout,
                "[tick-quantiles] ticks={} p50Ms={} p95Ms={} p99Ms={} histogramUs={hist}",
                ticks,
                n(quantile(&inner.ticks, 0.5), 3, false),
                n(quantile(&inner.ticks, 0.95), 3, false),
                n(quantile(&inner.ticks, 0.99), 3, false)
            )
            .expect("string");
        }
        // C# orders the `[tickprof]` bucket lines by descending mean of the
        // inclusive samples (`TickProfiler.cs:481`).
        let mut order = inner.buckets.hist_order().to_vec();
        order.sort_by(|a, b| {
            mean(inner.buckets.inclusive(*b)).total_cmp(&mean(inner.buckets.inclusive(*a)))
        });
        for &i in &order {
            let samples_inclusive = inner.buckets.inclusive(i);
            let avg = mean(samples_inclusive);
            let bucket_total = avg * samples_inclusive.len() as f64;
            let pct = if total > 0. {
                100. * bucket_total / total
            } else {
                0.
            };
            writeln!(
                out.stdout,
                "  {:<34} mean {:>7}  p95 {:>7}  max {:>7}ms  ({:>5}%)",
                inner.buckets.name(i),
                n(avg, 2, false),
                n(quantile(samples_inclusive, 0.95), 2, false),
                n(max(samples_inclusive), 2, false),
                n(pct, 1, true)
            )
            .expect("string");
            if self.config.csv {
                writeln!(
                    out.csv,
                    "{start},{},{},{},{},{},{},{}",
                    n(seconds, 3, true),
                    inner.buckets.name(i),
                    samples_inclusive.len(),
                    n(avg, 4, true),
                    n(quantile(samples_inclusive, 0.95), 4, true),
                    n(max(samples_inclusive), 4, true),
                    n(bucket_total, 4, true)
                )
                .expect("string");
            }
        }
        // `[gcprof]`: C# shape and field order, managed fields mapped per
        // FIELD_MAP. `alloc` is the counting-allocator delta when installed.
        let alloc_delta = match (alloc_now, inner.alloc_base) {
            (Some(end), Some(base)) if self.config.counting_allocator => Some(alloc::Totals {
                allocs: end.allocs - base.allocs,
                bytes: end.bytes - base.bytes,
                reallocs: end.reallocs - base.reallocs,
                deallocs: end.deallocs - base.deallocs,
                freed_bytes: end.freed_bytes - base.freed_bytes,
            }),
            _ => None,
        };
        let alloc_mb = alloc_delta.map_or_else(
            || "absent".to_owned(),
            |d| n(d.bytes as f64 / 1048576., 1, false),
        );
        let alloc_kb = alloc_delta.map_or_else(
            || "absent".to_owned(),
            |d| {
                if ticks > 0 {
                    n(d.bytes as f64 / 1024. / ticks as f64, 1, false)
                } else {
                    "0.0".to_owned()
                }
            },
        );
        let heap = proc_now
            .rss_bytes
            .map_or_else(|| "absent".to_owned(), |b| n(b as f64 / 1048576., 1, false));
        writeln!(
            out.stdout,
            "[gcprof] window {}s ticks={ticks} pause=0.0ms (0.000ms/tick, 0.0% of tick-wall) gc gen0=0 gen1=0 gen2=0 alloc={alloc_mb}MB ({alloc_kb}KB/tick) heapAfterGc={heap}MB worstPause=0.00ms",
            n(seconds, 2, true)
        )
        .expect("string");
        // `[stage]`: exclusive and inclusive means for every scope, then the
        // unattributed remainder (RUST_SERVER_PLAN.md §3 "Unattributed" row).
        let exclusive_total = inner.buckets.exclusive_total();
        for &i in &order {
            let exclusive = inner.buckets.exclusive(i);
            writeln!(
                out.stdout,
                "  [stage] {:<34} exclusive mean {}ms p95 {}ms max {}ms  inclusive mean {}ms",
                inner.buckets.name(i),
                n(mean(exclusive), 2, false),
                n(quantile(exclusive, 0.95), 2, false),
                n(max(exclusive), 2, false),
                n(mean(inner.buckets.inclusive(i)), 2, false)
            )
            .expect("string");
        }
        let unattributed = if ticks > 0 {
            total / ticks as f64 - exclusive_total / ticks as f64
        } else {
            0.
        };
        // `[budget]`: whole-window process/cgroup facts and player-seconds.
        let window_ms = seconds * 1000.;
        let cpu_delta = proc_now
            .proc_cpu_ms
            .zip(inner.proc_base.proc_cpu_ms)
            .map(|(e, b)| e - b);
        let cgroup_delta = proc_now
            .cgroup_cpu_us
            .zip(inner.proc_base.cgroup_cpu_us)
            .map(|(e, b)| (e - b) as f64 / 1000.);
        let throttled_delta = proc_now
            .cgroup_throttled_us
            .zip(inner.proc_base.cgroup_throttled_us)
            .map(|(e, b)| (e - b) as f64 / 1000.);
        let main_delta = proc_now
            .main_thread_cpu_ms
            .zip(inner.proc_base.main_thread_cpu_ms)
            .map(|(e, b)| e - b);
        let player_seconds = inner.player_ticks * self.config.period_ms / 1000.;
        let per_core = cpu_delta.map(|ms| {
            if ms > 0. {
                player_seconds / (ms / 1000.)
            } else {
                0.
            }
        });
        let mut absent = Vec::new();
        if proc_now.rss_bytes.is_none() {
            absent.push("rssMb");
        }
        if proc_now.threads.is_none() {
            absent.push("threads");
        }
        if cpu_delta.is_none() {
            absent.push("procCpuMs");
        }
        if cgroup_delta.is_none() {
            absent.push("cgroupCpuMs");
        }
        let absent = if absent.is_empty() {
            "none".to_owned()
        } else {
            absent.join(",")
        };
        writeln!(
            out.stdout,
            "[budget] window={}s ticks={ticks} periodMs={} playerSeconds={} playersPerBusyCore={} procCpuMs={} procCpuPct={} cgroupCpuMs={} cgroupThrottledMs={} mainThreadCpuMs={} rssMb={} threads={} unattributedMeanMs={} absent=[{absent}]",
            n(seconds, 3, true),
            n(self.config.period_ms, 3, true),
            n(player_seconds, 3, false),
            per_core.map_or_else(|| "absent".to_owned(), |v| n(v, 3, false)),
            cpu_delta.map_or_else(|| "absent".to_owned(), |v| n(v, 1, false)),
            cpu_delta.map_or_else(
                || "absent".to_owned(),
                |v| n(if window_ms > 0. { 100. * v / window_ms } else { 0. }, 1, false)
            ),
            cgroup_delta.map_or_else(|| "absent".to_owned(), |v| n(v, 1, false)),
            throttled_delta.map_or_else(|| "absent".to_owned(), |v| n(v, 1, false)),
            main_delta.map_or_else(|| "absent".to_owned(), |v| n(v, 1, false)),
            proc_now
                .rss_bytes
                .map_or_else(|| "absent".to_owned(), |b| n(b as f64 / 1048576., 1, false)),
            proc_now
                .threads
                .map_or_else(|| "absent".to_owned(), |t| t.to_string()),
            n(unattributed, 2, false)
        )
        .expect("string");
        if !inner.threads.is_empty() {
            let mut text = String::new();
            write!(&mut text, "[threads]").expect("string");
            for (label, tid) in &inner.threads {
                match linux::thread_cpu_ms(&self.config.proc_root, *tid, self.config.user_hz) {
                    Some(ms) => {
                        write!(&mut text, " {label}={}ms", n(ms, 1, false)).expect("string")
                    }
                    None => write!(&mut text, " {label}=absent").expect("string"),
                }
            }
            writeln!(out.stdout, "{text}").expect("string");
        }
        if self.config.counting_allocator {
            match (alloc_now, inner.alloc_base) {
                (Some(end), Some(base)) => {
                    let mut text = format!(
                        "[allocprof] window={}s mode=counting allocs={} bytes={} reallocs={} deallocs={} freedBytes={} liveBytes={}",
                        n(seconds, 3, true),
                        end.allocs - base.allocs,
                        end.bytes - base.bytes,
                        end.reallocs - base.reallocs,
                        end.deallocs - base.deallocs,
                        end.freed_bytes - base.freed_bytes,
                        end.live_bytes()
                    );
                    for (label, totals) in alloc::threads() {
                        write!(
                            &mut text,
                            " {label}[allocs={},bytes={},live={}]",
                            totals.allocs,
                            totals.bytes,
                            totals.live_bytes()
                        )
                        .expect("string");
                    }
                    writeln!(out.stdout, "{text}").expect("string");
                }
                _ => writeln!(
                    out.stdout,
                    "[allocprof] window={}s mode=absent",
                    n(seconds, 3, true)
                )
                .expect("string"),
            }
        }
        let mut queues = String::new();
        for (name, depth_max, bytes_max, depth_last) in inner.queues.report() {
            write!(
                &mut queues,
                " {name}[depthMax={depth_max},bytesMax={bytes_max},depthLast={depth_last}]"
            )
            .expect("string");
        }
        if !queues.is_empty() {
            writeln!(out.stdout, "[queues]{queues}").expect("string");
        }
        let mut ages = String::new();
        for (name, band) in inner.ages.report() {
            write!(
                &mut ages,
                " {name}[n={},p50={}s,p95={}s,max={}s]",
                band.count,
                n(band.p50, 3, true),
                n(band.p95, 3, true),
                n(band.max, 3, true)
            )
            .expect("string");
        }
        if !ages.is_empty() {
            writeln!(out.stdout, "[pose-age]{ages}").expect("string");
        }
        let mut counters = String::new();
        for (stage, name, total) in inner.counters.report() {
            write!(&mut counters, " {stage}.{name}={total}").expect("string");
        }
        if !counters.is_empty() {
            writeln!(out.stdout, "[counters]{counters}").expect("string");
        }
        // Contiguous endpoints: the next window starts where this one ended.
        inner.proc_base = proc_now;
        inner.alloc_base = alloc_now;
        inner.buckets.clear();
        inner.counters.clear();
        inner.queues.clear();
        inner.ages.clear();
        inner.ticks.clear();
        inner.player_ticks = 0.;
        self.sample(inner, now, proc_now);
    }

    /// The C# 10 s samples row. Percentages and rates are window deltas, like
    /// the external sampler the V0 baseline used.
    fn sample(&self, inner: &mut Inner, now: Clock, proc_now: linux::Snapshot) {
        if !self.config.samples_csv {
            return;
        }
        if now.unix_seconds - inner.sample_start_unix < self.config.samples_seconds.max(1) {
            return;
        }
        let elapsed = (now.unix_seconds - inner.sample_start_unix) as f64;
        let cpu = proc_now
            .proc_cpu_ms
            .zip(inner.sample_base.proc_cpu_ms)
            .map(|(e, b)| e - b);
        let main = proc_now
            .main_thread_cpu_ms
            .zip(inner.sample_base.main_thread_cpu_ms)
            .map(|(e, b)| e - b);
        let tx = inner.transport.tx_bytes - inner.sample_transport.tx_bytes;
        let rx = inner.transport.rx_bytes - inner.sample_transport.rx_bytes;
        let seconds = if elapsed > 0. { elapsed } else { 1. };
        let row = samples::Row {
            utc_seconds: now.unix_seconds,
            offset_seconds: self.config.sample_offset_seconds,
            peers: inner.seated,
            proc_cpu_pct: cpu.map_or(0., |ms| 100. * ms / (seconds * 1000.)),
            main_thread_cpu_pct: main.map_or(0., |ms| 100. * ms / (seconds * 1000.)),
            threads: proc_now.threads.unwrap_or(0) as i64,
            rss_mb: proc_now.rss_bytes.map_or(0., |b| b as f64 / 1048576.),
            tx_bytes: tx,
            rx_bytes: rx,
            tx_kbps: tx as f64 * 8. / 1000. / seconds,
            rx_kbps: rx as f64 * 8. / 1000. / seconds,
        };
        inner.samples.push_str(&samples::line(&row));
        inner.samples.push('\n');
        inner.sample_start_unix = now.unix_seconds;
        inner.sample_base = proc_now;
        inner.sample_transport = inner.transport;
    }
}
