//! UdpTransport.ReceiveDelay.cs:7-23 / Profiling/DelayHistogram.cs:12-41.
//! Caller supplies callback-to-worker timestamps; this is not kernel arrival.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct DelayWindow {
    pub samples: i64,
    pub mean_ms: f64,
    pub p95_upper_ms: f64,
    pub max_ms: f64,
}
pub struct ReceiveDelay {
    bins: [i64; 64],
    count: i64,
    sum: i64,
    max: i64,
    frequency: i64,
    pub synchronous: i64,
}
impl ReceiveDelay {
    pub fn new(frequency: i64) -> Self {
        assert!(frequency > 0);
        Self {
            bins: [0; 64],
            count: 0,
            sum: 0,
            max: 0,
            frequency,
            synchronous: 0,
        }
    }
    pub fn observe_receive(&mut self, completed_at: Option<i64>, worker_at: i64) {
        if let Some(completed_at) = completed_at.filter(|t| *t != 0) {
            self.record(worker_at - completed_at);
        } else {
            self.synchronous += 1;
        }
    }
    pub fn record(&mut self, ticks: i64) {
        let ticks = ticks.max(0);
        let us = (ticks as f64 * (1_000_000.0 / self.frequency as f64)).ceil() as u64;
        let bin = if us <= 1 {
            0
        } else {
            (64 - (us - 1).leading_zeros()) as usize
        };
        self.bins[bin] += 1;
        self.count += 1;
        self.sum += ticks;
        self.max = self.max.max(ticks);
    }
    pub fn drain(&mut self) -> (DelayWindow, i64) {
        let rank = (self.count as f64 * 0.95).ceil() as i64;
        let mut cumulative = 0;
        let mut p95 = 0.0;
        let max = self.max as f64 * (1000.0 / self.frequency as f64);
        for (i, bin) in self.bins.iter().enumerate() {
            cumulative += bin;
            if self.count != 0 && cumulative >= rank {
                p95 = max.min(2f64.powi(i as i32) / 1000.0);
                break;
            }
        }
        let result = DelayWindow {
            samples: self.count,
            mean_ms: if self.count == 0 {
                0.0
            } else {
                self.sum as f64 * (1000.0 / self.frequency as f64) / self.count as f64
            },
            p95_upper_ms: p95,
            max_ms: max,
        };
        self.bins.fill(0);
        self.count = 0;
        self.sum = 0;
        self.max = 0;
        let synchronous = self.synchronous;
        self.synchronous = 0;
        (result, synchronous)
    }
}
