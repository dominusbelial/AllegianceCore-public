//! Work counters, queue depths and pose ages (RUST_SERVER_PLAN.md §3: "the
//! work counter kept alongside elapsed time"). C# has no equivalent: its
//! transport/animation counters live with their owners, so this plane only
//! aggregates the facts the owning stage hands it. Names are interned on first
//! use (slow path); recording reuses the arena afterwards.

/// One named work counter inside a stage (e.g. `step:drain`, `frames`).
struct Counter {
    stage: String,
    name: String,
    total: i64,
    max: i64,
}

#[derive(Default)]
pub struct Counters {
    rows: Vec<Counter>,
}

impl Counters {
    fn index(&mut self, stage: &str, name: &str) -> usize {
        if let Some(i) = self
            .rows
            .iter()
            .position(|c| c.stage == stage && c.name == name)
        {
            return i;
        }
        self.rows.push(Counter {
            stage: stage.into(),
            name: name.into(),
            total: 0,
            max: 0,
        });
        self.rows.len() - 1
    }

    /// Accumulate one observation; `total`/`max` reset per report window.
    pub fn record(&mut self, stage: &str, name: &str, value: i64) {
        let i = self.index(stage, name);
        let row = &mut self.rows[i];
        row.total += value;
        if value > row.max {
            row.max = value;
        }
    }

    /// `(stage, name, total)` in insertion order for the current window.
    pub fn report(&self) -> impl Iterator<Item = (&str, &str, i64)> {
        self.rows
            .iter()
            .filter(|c| c.total != 0)
            .map(|c| (c.stage.as_str(), c.name.as_str(), c.total))
    }

    pub fn clear(&mut self) {
        for row in &mut self.rows {
            row.total = 0;
            row.max = 0;
        }
    }
}

/// A send/receive queue's depth and byte high-water inside the window.
struct Queue {
    name: String,
    depth_max: i64,
    bytes_max: i64,
    depth_last: i64,
}

#[derive(Default)]
pub struct Queues {
    rows: Vec<Queue>,
}

impl Queues {
    pub fn record(&mut self, name: &str, depth: i64, bytes: i64) {
        let i = match self.rows.iter().position(|q| q.name == name) {
            Some(i) => i,
            None => {
                self.rows.push(Queue {
                    name: name.into(),
                    depth_max: 0,
                    bytes_max: 0,
                    depth_last: 0,
                });
                self.rows.len() - 1
            }
        };
        let row = &mut self.rows[i];
        row.depth_last = depth;
        if depth > row.depth_max {
            row.depth_max = depth;
        }
        if bytes > row.bytes_max {
            row.bytes_max = bytes;
        }
    }

    pub fn report(&self) -> impl Iterator<Item = (&str, i64, i64, i64)> {
        self.rows
            .iter()
            .map(|q| (q.name.as_str(), q.depth_max, q.bytes_max, q.depth_last))
    }

    pub fn clear(&mut self) {
        self.rows.clear();
    }
}

/// End-to-end pose age samples (seconds) for one audience/bucket.
struct Ages {
    name: String,
    samples: Vec<f64>,
}

#[derive(Default)]
pub struct PoseAges {
    rows: Vec<Ages>,
}

/// One bucket's window summary; `count = 0` means never posed.
#[derive(Clone, Copy, Debug, Default)]
pub struct AgeBand {
    pub count: usize,
    pub p50: f64,
    pub p95: f64,
    pub max: f64,
}

impl PoseAges {
    pub fn record(&mut self, name: &str, seconds: f64) {
        let i = match self.rows.iter().position(|a| a.name == name) {
            Some(i) => i,
            None => {
                self.rows.push(Ages {
                    name: name.into(),
                    samples: Vec::new(),
                });
                self.rows.len() - 1
            }
        };
        self.rows[i].samples.push(seconds);
    }

    pub fn report(&self) -> impl Iterator<Item = (&str, AgeBand)> {
        self.rows.iter().map(|a| {
            let mut band = AgeBand {
                count: a.samples.len(),
                ..AgeBand::default()
            };
            if !a.samples.is_empty() {
                let mut sorted = a.samples.clone();
                sorted.sort_by(f64::total_cmp);
                let at = |fraction: f64| {
                    sorted[((sorted.len() as f64 * fraction).ceil() as usize)
                        .saturating_sub(1)
                        .min(sorted.len() - 1)]
                };
                band.p50 = at(0.5);
                band.p95 = at(0.95);
                band.max = at(1.0);
            }
            (a.name.as_str(), band)
        })
    }

    pub fn clear(&mut self) {
        for a in &mut self.rows {
            a.samples.clear();
        }
    }
}
