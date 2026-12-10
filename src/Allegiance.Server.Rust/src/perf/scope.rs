//! Tick and stage scopes, `TickProfiler.cs:224-347` (`EnterTick`/`Enter`/`EndTick`)
//! and `Server.Lifecycle.cs:1796` (`TickWork`) / :2174 (`Step`).
//!
//! C# records one inclusive duration per `step:` bucket per tick. This plane
//! additionally keeps the **exclusive** time of every scope (its own duration
//! minus the inclusive duration of the scopes nested inside it), so a nested
//! scope is charged once to the tick and the parent never double-counts it.
//! The `[tickprof]` bucket lines keep C#'s inclusive number byte-shape; the
//! exclusive/inclusive pair rides the additive `[stage]` line.

use crate::service::metrics::Clock;

/// `Stopwatch.Elapsed` is a `TimeSpan` truncated to 100 ns before
/// `TotalMilliseconds` exposes it (`TickProfiler.cs:145-152`); `Record` keeps
/// raw tick units (`TickProfiler.cs:339-347`). Both are reproduced here.
pub fn elapsed_ms(start: Clock, end: Clock) -> f64 {
    let nanos = match (end.monotonic_ns, start.monotonic_ns) {
        (Some(end), Some(start)) => end - start,
        _ => ((end.monotonic_ms - start.monotonic_ms) * 1_000_000.).round() as i64,
    };
    (nanos / 100) as f64 / 10_000.
}

/// One named scope's per-tick accumulation and per-window samples.
struct Entry {
    name: String,
    inclusive: f64,
    exclusive: f64,
    active: bool,
    inclusive_samples: Vec<f64>,
    exclusive_samples: Vec<f64>,
}

/// A scope still open inside the current tick.
struct Frame {
    bucket: usize,
    start: Clock,
    children: f64,
}

/// Insertion-ordered buckets, a live frame stack and the window histograms.
#[derive(Default)]
pub struct Buckets {
    entries: Vec<Entry>,
    frames: Vec<Frame>,
    cur_order: Vec<usize>,
    hist_order: Vec<usize>,
    /// Samples per window, so a new bucket's histograms are pre-sized.
    ticks: usize,
}

impl Buckets {
    /// Pre-size for a known stage count and tick count so the steady path does
    /// not allocate after the first window.
    pub fn reserve(&mut self, stages: usize, ticks: usize) {
        self.ticks = ticks;
        self.entries.reserve_exact(stages);
        self.frames.reserve_exact(stages);
        self.cur_order.reserve_exact(stages);
    }

    /// Interning is the only allocation: a bucket's name and sample vectors are
    /// created once, on its first use in this process.
    pub fn index(&mut self, name: &str) -> usize {
        if let Some(i) = self.entries.iter().position(|b| b.name == name) {
            return i;
        }
        self.entries.push(Entry {
            name: name.into(),
            inclusive: 0.,
            exclusive: 0.,
            active: false,
            inclusive_samples: Vec::with_capacity(self.ticks),
            exclusive_samples: Vec::with_capacity(self.ticks),
        });
        self.entries.len() - 1
    }

    /// Open a scope; `elapsed` is only computed when it closes.
    pub fn enter(&mut self, bucket: usize, start: Clock) {
        self.frames.push(Frame {
            bucket,
            start,
            children: 0.,
        });
    }

    /// Close the innermost scope. Its exclusive time excludes its children; the
    /// inclusive duration is credited to its parent's child total exactly once.
    pub fn leave(&mut self, now: Clock) {
        let Some(frame) = self.frames.pop() else {
            return;
        };
        let inclusive = elapsed_ms(frame.start, now);
        let exclusive = inclusive - frame.children;
        let entry = &mut self.entries[frame.bucket];
        if !entry.active {
            entry.active = true;
            self.cur_order.push(frame.bucket);
        }
        entry.inclusive += inclusive;
        entry.exclusive += exclusive;
        if let Some(parent) = self.frames.last_mut() {
            parent.children += inclusive;
        }
    }

    /// Fold this tick's accumulators into the window (one sample per bucket per
    /// tick, like `TickProfiler.cs:312-321`).
    pub fn end_tick(&mut self) {
        for &i in &self.cur_order {
            let entry = &mut self.entries[i];
            if entry.inclusive_samples.is_empty() {
                self.hist_order.push(i);
            }
            entry.inclusive_samples.push(entry.inclusive);
            entry.exclusive_samples.push(entry.exclusive);
            entry.inclusive = 0.;
            entry.exclusive = 0.;
            entry.active = false;
        }
        self.cur_order.clear();
    }

    /// Bucket insertion order for this window, i.e. C# `_hist` order.
    pub fn hist_order(&self) -> &[usize] {
        &self.hist_order
    }

    pub fn name(&self, index: usize) -> &str {
        &self.entries[index].name
    }

    pub fn inclusive(&self, index: usize) -> &[f64] {
        &self.entries[index].inclusive_samples
    }

    pub fn exclusive(&self, index: usize) -> &[f64] {
        &self.entries[index].exclusive_samples
    }

    /// Sum of every exclusive sample of this window: the accounted part of the
    /// tick wall. Nested scopes appear exactly once.
    pub fn exclusive_total(&self) -> f64 {
        self.entries
            .iter()
            .map(|e| e.exclusive_samples.iter().fold(0., |a, b| a + b))
            .fold(0., |a, b| a + b)
    }

    pub fn clear(&mut self) {
        for entry in &mut self.entries {
            entry.inclusive_samples.clear();
            entry.exclusive_samples.clear();
            entry.inclusive = 0.;
            entry.exclusive = 0.;
            entry.active = false;
        }
        self.cur_order.clear();
        self.hist_order.clear();
        self.frames.clear();
    }
}
