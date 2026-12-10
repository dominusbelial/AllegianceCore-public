//! P907: `DelayHistogram.cs:8-37`, `ThreadPoolTelemetry.cs:7-52`,
//! `Server.SchedulingMetrics.cs:10-30`. The host schedules one reusable probe;
//! this module never queues work, starts a timer, samples a runtime or sleeps.
use super::number as n;
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Delay {
    pub samples: i64,
    pub mean_ms: f64,
    pub p95_upper_ms: f64,
    pub max_ms: f64,
}
pub struct Histogram {
    bins: [i64; 64],
    count: i64,
    sum: i64,
    max: i64,
    frequency: i64,
}
impl Histogram {
    pub fn new(frequency: i64) -> Self {
        assert!(frequency > 0);
        Self {
            bins: [0; 64],
            count: 0,
            sum: 0,
            max: 0,
            frequency,
        }
    }
    pub fn record(&mut self, ticks: i64) {
        let ticks = ticks.max(0);
        let us = (ticks as f64 * (1_000_000. / self.frequency as f64)).ceil() as u64;
        let bin = if us <= 1 {
            0
        } else {
            64 - (us - 1).leading_zeros() as usize
        };
        self.bins[bin.min(63)] += 1;
        self.count += 1;
        self.sum += ticks;
        self.max = self.max.max(ticks);
    }
    pub fn drain(&mut self) -> Delay {
        let max_ms = self.max as f64 * (1000. / self.frequency as f64);
        let rank = (self.count as f64 * 0.95).ceil() as i64;
        let mut cumulative = 0;
        let mut p95 = 0.;
        for (i, count) in self.bins.iter().enumerate() {
            cumulative += count;
            if self.count != 0 && cumulative >= rank {
                p95 = max_ms.min(2_f64.powi(i as i32) / 1000.);
                break;
            }
        }
        let out = Delay {
            samples: self.count,
            mean_ms: if self.count == 0 {
                0.
            } else {
                self.sum as f64 * (1000. / self.frequency as f64) / self.count as f64
            },
            p95_upper_ms: p95,
            max_ms,
        };
        self.bins.fill(0);
        self.count = 0;
        self.sum = 0;
        self.max = 0;
        out
    }
}
#[derive(Clone, Copy, Debug, Default)]
pub struct PoolFacts {
    pub threads: i32,
    pub pending: i64,
    pub completed: i64,
}
#[derive(Clone, Copy, Debug, Default)]
pub struct Window {
    pub seconds: f64,
    pub threads: i32,
    pub pending: i64,
    pub completed_per_second: f64,
    pub delay: Delay,
    pub probe_pending_ms: f64,
}
pub struct Probe {
    delay: Histogram,
    window_start: i64,
    completed: i64,
    last_queued: i64,
    queued_at: i64,
    elapsed: i64,
    state: u8,
    disposed: bool,
    frequency: i64,
}
impl Probe {
    pub fn new(now: i64, completed: i64, frequency: i64) -> Self {
        Self {
            delay: Histogram::new(frequency),
            window_start: now,
            completed,
            last_queued: 0,
            queued_at: 0,
            elapsed: 0,
            state: 0,
            disposed: false,
            frequency,
        }
    }
    /// true requests one host probe; pending probes suppress further requests.
    pub fn sample(&mut self, now: i64) -> bool {
        if self.disposed {
            return false;
        }
        if self.state == 2 {
            self.delay.record(self.elapsed);
            self.state = 0;
        }
        if self.state != 0 || now - self.last_queued < self.frequency {
            return false;
        }
        self.queued_at = now;
        self.last_queued = now;
        self.state = 1;
        true
    }
    pub fn complete(&mut self, now: i64) {
        if self.state == 1 {
            self.elapsed = now - self.queued_at;
            self.state = 2;
        }
    }
    pub fn dispose(&mut self) {
        self.disposed = true;
    }
    /// Drain also harvests a completed probe, even without another simulation tick.
    /// The boolean tells the host if that harvest queued the next probe.
    pub fn drain(&mut self, now: i64, facts: PoolFacts) -> (Window, bool) {
        let queued = self.sample(now);
        let seconds = time_span_ticks(now - self.window_start, self.frequency) as f64 / 10_000_000.;
        let out = Window {
            seconds,
            threads: facts.threads,
            pending: facts.pending,
            completed_per_second: (facts.completed - self.completed) as f64 / seconds.max(1e-9),
            delay: self.delay.drain(),
            probe_pending_ms: if self.state == 1 {
                time_span_ticks(now - self.queued_at, self.frequency) as f64 / 10_000.
            } else {
                0.
            },
        };
        self.window_start = now;
        self.completed = facts.completed;
        (out, queued)
    }
}
pub fn pool_line(w: Window) -> String {
    format!(
        "[thread-pool] scope=process windowSecs={} threads={} pendingItems={} completedPerSecond={} probeSamples={} probeMeanMs={} probeP95UpperMs={} probeMaxMs={} probePendingMs={}",
        n(w.seconds, 3, false),
        w.threads,
        w.pending,
        n(w.completed_per_second, 3, true),
        w.delay.samples,
        n(w.delay.mean_ms, 3, true),
        n(w.delay.p95_upper_ms, 3, true),
        n(w.delay.max_ms, 3, true),
        n(w.probe_pending_ms, 3, true)
    )
}
pub fn udp_line(seconds: f64, synchronous: i64, delay: Delay) -> String {
    format!(
        "[udp-receive] windowSecs={} asyncSamples={} syncReceives={} completionToWorkerMeanMs={} completionToWorkerP95UpperMs={} completionToWorkerMaxMs={} kernelArrivalToCompletion=unavailable schedulingProxy=thread-pool-probe",
        n(seconds, 3, false),
        delay.samples,
        synchronous,
        n(delay.mean_ms, 3, true),
        n(delay.p95_upper_ms, 3, true),
        n(delay.max_ms, 3, true)
    )
}

fn time_span_ticks(elapsed: i64, frequency: i64) -> i64 {
    if (frequency as u64).is_multiple_of(10_000_000) {
        elapsed / (frequency / 10_000_000)
    } else {
        (elapsed as f64 * (10_000_000. / frequency as f64)) as i64
    }
}
