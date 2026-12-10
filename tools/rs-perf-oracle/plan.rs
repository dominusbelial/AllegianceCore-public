//! Deterministic 20 Hz synthetic workload for RS-H71 (shared by the oracle
//! example `perf_synthetic` and the in-crate test).
//!
//! No wall-clock sleep, no busy loop: the clock is injected and every stage
//! advances it by a plan-declared integer number of microseconds, so the tick
//! wall and every scope duration are exact integers of 100 ns units. The plan
//! (`fixtures/perf/synthetic-plan.json`) names each stage's **exclusive** cost
//! per tick (a cyclic table) and nests children inside a parent; the recorder
//! must therefore report that exclusive cost and an inclusive cost of
//! `own + sum(children inclusive)`.

use allegiance_server::perf::window::{Config, Perf, Transport};
use allegiance_server::service::metrics::{Clock, Output};
use serde_json::Value;
use std::cell::Cell;
use std::rc::Rc;

/// 2026-12-10T00:00:00Z: a fixed synthetic epoch, so the samples CSV timestamps
/// are deterministic and inside the index's ISO-8601 range.
pub const EPOCH_UNIX: i64 = 1_796_860_800;

/// One stage: its own (exclusive) cost cycle and any nested scopes.
pub struct Node {
    pub name: String,
    pub exclusive_us: Vec<u64>,
    pub children: Vec<Node>,
}

pub struct Plan {
    pub period_ms: f64,
    pub windows: usize,
    pub window_ticks: usize,
    pub players: i64,
    pub stages: Vec<Node>,
    pub overhead_us: Vec<u64>,
}

impl Plan {
    pub fn parse(text: &str) -> Result<Plan, String> {
        let value: Value = serde_json::from_str(text).map_err(|e| format!("plan JSON: {e}"))?;
        let period_ms = value["period_ms"]
            .as_f64()
            .ok_or("plan: period_ms must be a number")?;
        let windows = usize::try_from(value["windows"].as_u64().ok_or("plan: windows")?)
            .map_err(|_| "plan: windows")?;
        let window_ticks =
            usize::try_from(value["window_ticks"].as_u64().ok_or("plan: window_ticks")?)
                .map_err(|_| "plan: window_ticks")?;
        let players = i64::try_from(value["players"].as_u64().ok_or("plan: players")?)
            .map_err(|_| "plan: players")?;
        let stages = nodes(&value["stages"])?;
        let overhead_us = cycle(&value["overhead_us"]).ok_or("plan: overhead_us")?;
        Ok(Plan {
            period_ms,
            windows,
            window_ticks,
            players,
            stages,
            overhead_us,
        })
    }

    pub fn total_ticks(&self) -> usize {
        self.windows * self.window_ticks
    }
}

fn cycle(value: &Value) -> Option<Vec<u64>> {
    value
        .as_array()?
        .iter()
        .map(|v| v.as_u64())
        .collect::<Option<Vec<_>>>()
}

fn nodes(value: &Value) -> Result<Vec<Node>, String> {
    value
        .as_array()
        .ok_or("plan: stages must be an array")?
        .iter()
        .map(|v| {
            let name = v["name"].as_str().ok_or("plan: stage name")?.to_owned();
            let exclusive_us = cycle(&v["exclusive_us"]).ok_or("plan: stage exclusive_us")?;
            if exclusive_us.is_empty() {
                return Err("plan: stage exclusive_us must not be empty".to_owned());
            }
            let children = match v.get("children") {
                Some(children) => nodes(children)?,
                None => Vec::new(),
            };
            Ok(Node {
                name,
                exclusive_us,
                children,
            })
        })
        .collect()
}

impl Node {
    fn cost(&self, tick: usize) -> u64 {
        self.exclusive_us[tick % self.exclusive_us.len()]
    }
}

/// Injected clock: `base` advances one period per tick (the cadence boundary),
/// `offset` advances only inside stage scopes (the work measured by `TickWork`).
/// A sample is `base + offset`, so the monotonic wall and UTC seconds both move
/// one whole period per tick while the measured tick wall is exactly the work.
#[derive(Clone)]
pub struct Injected {
    base: Rc<Cell<i64>>,
    offset: Rc<Cell<i64>>,
}

impl Injected {
    /// `start_ms` puts the first tick's boundary one period ahead of zero, so a
    /// 100-tick window lands exactly on a whole-second boundary.
    pub fn new(start_ms: f64) -> Self {
        Self {
            base: Rc::new(Cell::new((start_ms * 1_000_000.) as i64)),
            offset: Rc::new(Cell::new(0)),
        }
    }

    pub fn advance_us(&self, us: u64) {
        self.offset.set(self.offset.get() + (us as i64) * 1000);
    }

    /// Close the tick's cadence: the next tick starts one period later.
    pub fn next_tick(&self, period_us: u64) {
        self.base.set(self.base.get() + (period_us as i64) * 1000);
        self.offset.set(0);
    }

    pub fn clock(&self) -> Clock {
        let ns = self.base.get() + self.offset.get();
        Clock {
            unix_seconds: EPOCH_UNIX + ns.div_euclid(1_000_000_000),
            monotonic_ms: ns as f64 / 1_000_000.,
            monotonic_ns: Some(ns),
            sim_ms: ns as f64 / 1_000_000.,
        }
    }

    pub fn elapsed_ms(&self) -> i64 {
        (self.base.get() + self.offset.get()) / 1_000_000
    }
}

pub struct Run {
    pub stdout: String,
    /// `stdout` with each window block prefixed by its capture timestamp, the
    /// shape the C# log pipeline writes (`2026-12-10T06:53:17Z [tickprof] ...`).
    /// The host owns log capture; `perf` itself never timestamps a line.
    pub log: String,
    pub csv: String,
    pub samples: String,
    pub flushes: usize,
}

/// Drive the plan through the real `perf` API. `on_tick` runs between the tick's
/// stages and `end_tick`, so a caller can update a synthetic `/proc` tree from
/// the injected clock (the example does; the in-crate test writes its own).
pub fn run(
    plan: &Plan,
    config: Config,
    clock: Injected,
    mutant: Option<&str>,
    thread: Option<(&str, i64)>,
    on_tick: &mut dyn FnMut(&Injected),
) -> Run {
    let mut out = Output::default();
    let sample = clock.clone();
    let config = Config {
        period_ms: plan.period_ms,
        stages: plan.stages.len() + 8,
        ticks: plan.window_ticks + 8,
        ..config
    };
    let config_counting = config.counting_allocator;
    let perf = Perf::new(config, move || sample.clock(), &mut out);
    if let Some((label, tid)) = thread {
        perf.register_thread(label, tid);
    }
    if config_counting {
        allegiance_server::perf::alloc::register_thread("sim");
    }
    let mut flushes = 0;
    let mut block_start = 0;
    let mut blocks: Vec<(i64, usize)> = Vec::new();
    for tick in 0..plan.total_ticks() {
        perf.begin_tick();
        for node in &plan.stages {
            enter(&perf, node, tick, mutant, &clock);
        }
        clock.advance_us(plan.overhead_us[tick % plan.overhead_us.len()]);
        perf.players(plan.players);
        perf.counter("step:drain", "frames", 8 + (tick % 3) as i64);
        perf.queue("send", (tick % 5) as i64 * 3, (tick % 5) as i64 * 300);
        perf.pose_age("viewer", (tick % 7) as f64 * 0.1);
        perf.transport(Transport {
            tx_bytes: tick as i64 * 1000,
            rx_bytes: tick as i64 * 100,
        });
        if config_counting {
            allegiance_server::perf::alloc::publish();
        }
        on_tick(&clock);
        if perf.end_tick(&mut out) {
            flushes += 1;
            blocks.push((clock.clock().unix_seconds, block_start));
            block_start = out.stdout.len();
        }
        clock.next_tick((plan.period_ms * 1000.).round() as u64);
    }
    Run {
        log: stamped(&out.stdout, &blocks),
        stdout: out.stdout,
        csv: out.csv,
        samples: perf.drain_samples(),
        flushes,
    }
}

/// Prefix every line of window block `k` with that block's capture seconds.
fn stamped(stdout: &str, blocks: &[(i64, usize)]) -> String {
    let mut log = String::with_capacity(stdout.len() + blocks.len() * 40);
    for (k, (unix, start)) in blocks.iter().enumerate() {
        let end = blocks.get(k + 1).map_or(stdout.len(), |(_, next)| *next);
        let prefix = format!("{}Z ", allegiance_server::perf::samples::timestamp(*unix));
        for line in stdout[*start..end].split_inclusive('\n') {
            log.push_str(&prefix);
            log.push_str(line);
        }
    }
    log
}

fn enter(perf: &Perf, node: &Node, tick: usize, mutant: Option<&str>, clock: &Injected) {
    let _scope = perf.stage(&node.name);
    clock.advance_us(node.cost(tick));
    for child in &node.children {
        enter(perf, child, tick, mutant, clock);
        // Negative control: a workload defect that runs a nested scope twice,
        // so its exclusive and inclusive samples are double-counted.
        if mutant == Some(child.name.as_str()) {
            enter(perf, child, tick, mutant, clock);
        }
    }
}
