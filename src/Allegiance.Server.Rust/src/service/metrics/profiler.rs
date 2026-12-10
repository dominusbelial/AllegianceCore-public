//! P600/P603/P619/P838/P863: `TickProfiler.cs:142-562`.
//! Observed runtime samples and wall/UTC clocks are injected; no OS work here.
use super::{Clock, Output, number};
use std::fmt::Write as _;

pub const CSV_HEADER: &str = "# P600 tick profiler — one row per bucket per report window.\nwindow_start_unix,window_seconds,bucket,count,mean_ms,p95_ms,max_ms,total_ms\n";
#[derive(Clone, Copy, Debug, Default)]
pub struct Runtime {
    pub allocated: i64,
    pub pause_ms: f64,
    pub collections: [i64; 3],
    pub heap_bytes: i64,
    /// Worst duration from the most recent GC info's PauseDurations.
    pub last_pause_ms: f64,
}
#[derive(Clone, Debug)]
pub struct Config {
    pub interval_seconds: i64,
    pub csv: bool,
    pub slow_tick_ms: f64,
    pub slow_capture: bool,
    pub quantiles: bool,
    pub label: String,
}
impl Default for Config {
    fn default() -> Self {
        Self {
            interval_seconds: 5,
            csv: false,
            slow_tick_ms: 0.,
            slow_capture: false,
            quantiles: false,
            label: String::new(),
        }
    }
}
#[derive(Default)]
struct Bucket {
    name: String,
    current: f64,
    active: bool,
    samples: Vec<f64>,
    allocated: i64,
}
/// Single tick owner, insertion-ordered buckets; stable ties match LINQ.
pub struct Profiler {
    pub config: Config,
    start_unix: i64,
    tick_start: Clock,
    seq: i64,
    ticks: Vec<f64>,
    buckets: Vec<Bucket>,
    sectors: Vec<(i32, i32, i32)>,
    runtime_start: Runtime,
    runtime_tick: Runtime,
    last_gen0: i64,
    heap: i64,
    worst_pause: f64,
    worker_max: f64,
    worker_count: i32,
    // _hist is cleared on each report, so its new insertion order follows the
    // first occurrence of a bucket in the following window, not registration.
    hist_order: Vec<usize>,
    cur_order: Vec<usize>,
    alloc_order: Vec<usize>,
}
impl Profiler {
    pub fn new(config: Config, clock: Clock, runtime: Runtime, out: &mut Output) -> Self {
        if config.csv {
            out.csv.push_str(CSV_HEADER);
        }
        Self {
            config,
            start_unix: clock.unix_seconds,
            tick_start: Clock::default(),
            seq: 0,
            ticks: Vec::new(),
            buckets: Vec::new(),
            sectors: Vec::new(),
            runtime_start: runtime,
            runtime_tick: runtime,
            last_gen0: runtime.collections[0],
            heap: 0,
            worst_pause: 0.,
            worker_max: 0.,
            worker_count: 0,
            hist_order: Vec::new(),
            cur_order: Vec::new(),
            alloc_order: Vec::new(),
        }
    }
    pub fn begin_tick(&mut self, clock: Clock, runtime: Runtime) {
        self.tick_start = clock;
        self.seq += 1;
        self.worker_max = 0.;
        self.worker_count = 0;
        self.runtime_tick = runtime;
    }
    pub fn worker(&mut self, ms: f64) {
        if !self.config.slow_capture || self.config.slow_tick_ms <= 0. {
            return;
        }
        self.worker_count += 1;
        self.worker_max = self.worker_max.max(ms);
    }
    fn bucket(&mut self, name: &str) -> usize {
        if let Some(i) = self.buckets.iter().position(|b| b.name == name) {
            i
        } else {
            self.buckets.push(Bucket {
                name: name.into(),
                ..Bucket::default()
            });
            self.buckets.len() - 1
        }
    }
    /// Repeated passes accumulate into ONE sample for this bucket in this tick.
    /// Names/capacity grow only on first use; repeated ticks reuse storage.
    pub fn record(&mut self, name: &str, elapsed_ms: f64) {
        let i = self.bucket(name);
        let b = &mut self.buckets[i];
        if !b.active {
            self.cur_order.push(i);
            b.active = true;
        }
        b.current += elapsed_ms;
    }
    pub fn record_alloc(&mut self, name: &str, bytes: i64) {
        if bytes <= 0 {
            return;
        }
        let i = self.bucket(name);
        if self.buckets[i].allocated == 0 {
            self.alloc_order.push(i);
        }
        self.buckets[i].allocated += bytes;
    }
    pub fn sector(&mut self, id: i32, objects: i32, ships: i32) {
        if let Some(s) = self.sectors.iter_mut().find(|s| s.0 == id) {
            *s = (id, objects, ships);
        } else {
            self.sectors.push((id, objects, ships));
        }
    }
    pub fn end_tick(&mut self, clock: Clock, runtime: Runtime, out: &mut Output) -> bool {
        // Stopwatch.Elapsed is a TimeSpan: truncate to 100ns before exposing
        // TotalMilliseconds (Record(bucket) deliberately keeps raw tick units).
        let nanos = match (clock.monotonic_ns, self.tick_start.monotonic_ns) {
            (Some(end), Some(start)) => end - start,
            _ => ((clock.monotonic_ms - self.tick_start.monotonic_ms) * 1_000_000.).round() as i64,
        };
        let wall = (nanos / 100) as f64 / 10_000.;
        self.ticks.push(wall);
        if runtime.collections[0] != self.last_gen0 {
            self.last_gen0 = runtime.collections[0];
            self.worst_pause = self.worst_pause.max(runtime.last_pause_ms);
            if runtime.heap_bytes > 0 {
                self.heap = runtime.heap_bytes;
            }
        }
        if self.config.slow_capture
            && self.config.slow_tick_ms > 0.
            && wall >= self.config.slow_tick_ms
        {
            self.slow(wall, runtime, out);
        }
        for &i in &self.cur_order {
            let b = &mut self.buckets[i];
            if b.samples.is_empty() {
                self.hist_order.push(i);
            }
            b.samples.push(b.current);
            b.current = 0.;
            b.active = false;
        }
        self.cur_order.clear();
        if clock.unix_seconds - self.start_unix >= self.config.interval_seconds.max(1) {
            self.report(clock, runtime, out);
            true
        } else {
            false
        }
    }
    fn slow(&self, wall: f64, runtime: Runtime, out: &mut Output) {
        let mut top: Vec<_> = self
            .cur_order
            .iter()
            .map(|i| &self.buckets[*i])
            .filter(|b| b.current > 0.)
            .collect();
        top.sort_by(|a, b| b.current.total_cmp(&a.current));
        top.truncate(8);
        let sum: f64 = top.iter().map(|b| b.current).fold(0., |a, b| a + b);
        let text = if top.is_empty() {
            "(no timed sub-steps)".into()
        } else {
            top.iter()
                .map(|b| format!("{}={}ms", b.name, number(b.current, 0, false)))
                .collect::<Vec<_>>()
                .join(", ")
        };
        let dg = std::array::from_fn::<_, 3, _>(|i| {
            runtime.collections[i] - self.runtime_tick.collections[i]
        });
        writeln!(out.stdout, "[slowtick] #{} wall={}ms (≥{}ms) top8[ {} ] bucketSum={}ms unaccounted={}ms gc(gen0+{},gen1+{},gen2+{},pause+{}ms) parallel-worker max={}ms (workers={})", self.seq, number(wall, 0, false), number(self.config.slow_tick_ms, 0, false), text, number(sum, 0, false), number(wall - sum, 0, false), dg[0], dg[1], dg[2], number(runtime.pause_ms - self.runtime_tick.pause_ms, 0, false), number(self.worker_max, 0, false), self.worker_count).expect("string");
    }
    /// Forced reports also print empty windows, and reset window histograms but
    /// retain the last sector populations and heap sample (C# ForceReport).
    pub fn report(&mut self, clock: Clock, runtime: Runtime, out: &mut Output) {
        let seconds = (clock.unix_seconds - self.start_unix) as f64;
        let start = self.start_unix;
        self.start_unix = clock.unix_seconds;
        let sum: f64 = self.ticks.iter().fold(0., |a, b| a + b);
        let label = if self.config.label.is_empty() {
            String::new()
        } else {
            format!(" [{}]", self.config.label)
        };
        writeln!(
            out.stdout,
            "[tickprof] window {}s ticks={}{} tick-wall mean={}ms p95={}ms max={}ms",
            number(seconds, 2, true),
            self.ticks.len(),
            label,
            number(mean(&self.ticks), 2, false),
            number(quantile(&self.ticks, 0.95), 2, false),
            number(max(&self.ticks), 2, false)
        )
        .expect("string");
        if self.config.quantiles && !self.ticks.is_empty() {
            let mut sorted = self.ticks.clone();
            sorted.sort_by(f64::total_cmp);
            let mut histogram: Vec<(i64, i64)> = Vec::new();
            for t in sorted {
                let us = (t * 1000.).round_ties_even() as i64;
                if let Some(last) = histogram.last_mut().filter(|last| last.0 == us) {
                    last.1 += 1;
                } else {
                    histogram.push((us, 1));
                }
            }
            let hist = histogram
                .iter()
                .map(|(k, n)| format!("{k}:{n}"))
                .collect::<Vec<_>>()
                .join(",");
            writeln!(
                out.stdout,
                "[tick-quantiles] ticks={} p50Ms={} p95Ms={} p99Ms={} histogramUs={hist}",
                self.ticks.len(),
                number(quantile(&self.ticks, 0.5), 3, false),
                number(quantile(&self.ticks, 0.95), 3, false),
                number(quantile(&self.ticks, 0.99), 3, false)
            )
            .expect("string");
        }
        let mut order = self.hist_order.clone();
        order.sort_by(|a, b| {
            mean(&self.buckets[*b].samples).total_cmp(&mean(&self.buckets[*a].samples))
        });
        for i in order {
            let b = &self.buckets[i];
            let avg = mean(&b.samples);
            let total = avg * b.samples.len() as f64;
            let pct = if sum > 0. { 100. * total / sum } else { 0. };
            writeln!(
                out.stdout,
                "  {:<34} mean {:>7}  p95 {:>7}  max {:>7}ms  ({:>5}%)",
                b.name,
                number(avg, 2, false),
                number(quantile(&b.samples, 0.95), 2, false),
                number(max(&b.samples), 2, false),
                number(pct, 1, true)
            )
            .expect("string");
            if self.config.csv {
                writeln!(
                    out.csv,
                    "{start},{},{},{},{},{},{},{}",
                    number(seconds, 3, true),
                    b.name,
                    b.samples.len(),
                    number(avg, 4, true),
                    number(quantile(&b.samples, 0.95), 4, true),
                    number(max(&b.samples), 4, true),
                    number(total, 4, true)
                )
                .expect("string");
            }
        }
        let pause = runtime.pause_ms - self.runtime_start.pause_ms;
        let alloc = runtime.allocated - self.runtime_start.allocated;
        let ticks = self.ticks.len();
        let dg = std::array::from_fn::<_, 3, _>(|i| {
            runtime.collections[i] - self.runtime_start.collections[i]
        });
        let per_tick = if ticks > 0 { pause / ticks as f64 } else { 0. };
        let share = if sum > 0. { 100. * pause / sum } else { 0. };
        let kb = if ticks > 0 {
            alloc as f64 / 1024. / ticks as f64
        } else {
            0.
        };
        writeln!(out.stdout, "[gcprof] window {}s ticks={ticks} pause={}ms ({}ms/tick, {}% of tick-wall) gc gen0={} gen1={} gen2={} alloc={}MB ({}KB/tick) heapAfterGc={}MB worstPause={}ms", number(seconds, 2, true), number(pause, 1, false), number(per_tick, 3, false), number(share, 1, false), dg[0], dg[1], dg[2], number(alloc as f64 / 1048576., 1, false), number(kb, 1, false), number(if self.heap > 0 { self.heap } else { runtime.heap_bytes } as f64 / 1048576., 1, false), number(self.worst_pause, 2, false)).expect("string");
        if !self.alloc_order.is_empty() {
            let mut order = self.alloc_order.clone();
            order.sort_by_key(|i| std::cmp::Reverse(self.buckets[*i].allocated));
            order.truncate(5);
            let top = order
                .iter()
                .map(|i| {
                    let b = &self.buckets[*i];
                    format!(
                        "{}={}MB",
                        b.name,
                        number(b.allocated as f64 / 1048576., 1, false)
                    )
                })
                .collect::<Vec<_>>()
                .join(", ");
            writeln!(
                out.stdout,
                "  [gcprof] top-alloc steps (global counter, incl. parallel workers): {top}"
            )
            .expect("string");
        }
        self.runtime_start = runtime;
        self.worst_pause = 0.;
        if !self.sectors.is_empty() {
            out.stdout.push_str("  [sector populations]\n");
            for &(id, objects, ships) in &self.sectors {
                writeln!(
                    out.stdout,
                    "    sector {id}: {ships} ships / {objects} objects"
                )
                .expect("string");
            }
        }
        for b in &mut self.buckets {
            b.samples.clear();
            b.allocated = 0;
        }
        self.ticks.clear();
        self.hist_order.clear();
        self.alloc_order.clear();
    }
}

pub fn mean(values: &[f64]) -> f64 {
    if values.is_empty() {
        0.
    } else {
        values.iter().fold(0., |a, b| a + b) / values.len() as f64
    }
}
pub fn max(values: &[f64]) -> f64 {
    values.iter().copied().fold(0., f64::max)
}
pub fn quantile(values: &[f64], fraction: f64) -> f64 {
    if values.is_empty() {
        return 0.;
    }
    let mut sorted = values.to_vec();
    sorted.sort_by(f64::total_cmp);
    sorted[((values.len() as f64 * fraction).ceil() as usize)
        .saturating_sub(1)
        .min(values.len() - 1)]
}
