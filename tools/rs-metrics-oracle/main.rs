//! Script adapter only. All Rust telemetry behavior is in service::metrics.
use allegiance_server::service::metrics::{
    self as m, broadcast as bb, capture, console, profiler, scheduling,
};
use serde_json::Value as J;
use std::{fmt::Write as _, path::Path};
mod driver_cadence;
mod driver_matches;
mod driver_receipts;
mod driver_windows;
pub fn f(v: &J, key: &str, fallback: f64) -> f64 {
    v.get(key).and_then(J::as_f64).unwrap_or(fallback)
}
pub fn i(v: &J, key: &str, fallback: i64) -> i64 {
    v.get(key).and_then(J::as_i64).unwrap_or(fallback)
}
pub fn b(v: &J, key: &str, fallback: bool) -> bool {
    v.get(key).and_then(J::as_bool).unwrap_or(fallback)
}
pub fn s<'a>(v: &'a J, key: &str, fallback: &'a str) -> &'a str {
    v.get(key).and_then(J::as_str).unwrap_or(fallback)
}
pub fn arr<'a>(v: &'a J, key: &str) -> &'a [J] {
    v.get(key).and_then(J::as_array).map_or(&[], Vec::as_slice)
}
pub fn vec3(v: &J) -> [f32; 3] {
    std::array::from_fn(|j| v.get(j).and_then(J::as_f64).unwrap_or(0.) as f32)
}
pub fn hex(v: &str) -> Vec<u8> {
    v.as_bytes()
        .chunks(2)
        .map(|b| u8::from_str_radix(std::str::from_utf8(b).unwrap(), 16).unwrap())
        .collect()
}
#[derive(Default)]
pub struct Context {
    pub clock: m::Clock,
    pub runtime: profiler::Runtime,
    pub out: m::Output,
    pub state: String,
}
impl Context {
    pub fn time(&mut self, v: &J) {
        if v.get("ms").is_some() {
            self.clock.monotonic_ns = Some((f(v, "ms", 0.) * 1_000_000.) as i64);
            self.clock.monotonic_ms = f(v, "ms", 0.);
        }
        if v.get("ns").is_some() {
            let ns = i(v, "ns", 0);
            self.clock.monotonic_ns = Some(ns);
            self.clock.monotonic_ms = ns as f64 / 1_000_000.;
        }
        if v.get("unix").is_some() {
            self.clock.unix_seconds = i(v, "unix", 0);
        }
        if let Some(rt) = v.get("runtime") {
            self.runtime = profiler::Runtime {
                allocated: i(rt, "allocated", 0),
                pause_ms: f(rt, "pause", 0.),
                collections: std::array::from_fn(|j| rt["gc"][j].as_i64().unwrap_or(0)),
                heap_bytes: i(rt, "heap", 0),
                last_pause_ms: arr(rt, "pauses")
                    .iter()
                    .map(|n| n.as_f64().unwrap())
                    .fold(0., f64::max),
            };
        }
    }
}
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let root: J = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    let dir = Path::new(&args[2]);
    std::fs::create_dir_all(dir).unwrap();
    let mut c = Context::default();
    c.clock.unix_seconds = 1796864400;
    c.time(&root);
    match s(&root, "kind", "") {
        "matches" => driver_matches::run(&root, &mut c),
        "cadence" => driver_cadence::run(&root, &mut c),
        "numbers" => numbers_tape(&root, &mut c),
        "capture" => capture_tape(&root, dir, &mut c),
        "profiler" => profiler_tape(&root, &mut c),
        "broadcast" => broadcast_tape(&root, &mut c),
        "console" => console_tape(&root, &mut c),
        "scheduling" => scheduling_tape(&root, &mut c),
        "windows" => driver_windows::run(&root, &mut c),
        "receipts" => driver_receipts::run(&root, dir, &mut c),
        _ => panic!("unknown tape"),
    }
    if !c.out.csv.is_empty() {
        std::fs::write(dir.join("profile.csv"), c.out.csv).unwrap();
    }
    std::fs::write(dir.join("state.trace"), c.state).unwrap();
    print!("{}", c.out.stdout);
    eprint!("{}", c.out.stderr);
}
fn capture_tape(root: &J, dir: &Path, c: &mut Context) {
    let mut bytes = Vec::new();
    for step in arr(root, "steps") {
        if s(step, "op", "") == "append" {
            capture::append(&mut bytes, b(step, "sent", false), &hex(s(step, "hex", "")));
        } else {
            let buffer = step
                .get("hex")
                .map(|v| hex(v.as_str().unwrap()))
                .unwrap_or_else(|| bytes.clone());
            let p = capture::read(
                &buffer,
                i(step, "start", 0) as usize,
                i(step, "count", buffer.len() as i64) as usize,
            );
            writeln!(
                c.state,
                "read|{}|{}|{}|{}",
                p.records.len(),
                if p.truncated { "True" } else { "False" },
                p.offset,
                p.diagnostic.unwrap_or_default()
            )
            .unwrap();
            for r in p.records {
                writeln!(
                    c.state,
                    "frame|{}|{}",
                    if r.sent { "Send" } else { "Receive" },
                    capture::hex(r.packet)
                )
                .unwrap();
            }
        }
    }
    std::fs::write(dir.join("capture.bin"), bytes).unwrap();
}
fn profiler_tape(root: &J, c: &mut Context) {
    let cfg = &root["config"];
    let mut p = profiler::Profiler::new(
        profiler::Config {
            interval_seconds: i(cfg, "interval", 5),
            csv: b(cfg, "csv", false),
            slow_tick_ms: f(cfg, "slow", 0.),
            slow_capture: b(cfg, "slowCapture", false),
            quantiles: true,
            label: s(cfg, "label", "").into(),
        },
        c.clock,
        c.runtime,
        &mut c.out,
    );
    for step in arr(root, "steps") {
        c.time(step);
        match s(step, "op", "") {
            "tick" => {
                p.begin_tick(c.clock, c.runtime);
                for r in arr(step, "buckets") {
                    p.record(s(r, "name", ""), f(r, "ms", 0.));
                    p.record_alloc(s(r, "name", ""), i(r, "allocated", 0));
                }
                for w in arr(step, "workers") {
                    p.worker(w.as_f64().unwrap());
                }
                for sector in arr(step, "sectors") {
                    p.sector(
                        sector[0].as_i64().unwrap() as i32,
                        sector[1].as_i64().unwrap() as i32,
                        sector[2].as_i64().unwrap() as i32,
                    );
                }
                let wall_ns = i(step, "wallNs", (f(step, "wall", 0.) * 1_000_000.) as i64);
                if let Some(ns) = &mut c.clock.monotonic_ns {
                    *ns += wall_ns;
                    c.clock.monotonic_ms = *ns as f64 / 1_000_000.;
                } else {
                    c.clock.monotonic_ms += wall_ns as f64 / 1_000_000.;
                }
                if let Some(rt) = step.get("endRuntime") {
                    c.time(&serde_json::json!({"runtime":rt}));
                }
                p.end_tick(c.clock, c.runtime, &mut c.out);
            }
            "report" => p.report(c.clock, c.runtime, &mut c.out),
            "label" => p.config.label = s(step, "value", "").into(),
            _ => panic!("profiler op"),
        }
    }
}
fn broadcast_tape(root: &J, c: &mut Context) {
    let mut t = bb::Broadcast::with_concurrency(i(root, "concurrency", 4) as usize);
    let subjects: Vec<_> = arr(root, "subjects")
        .iter()
        .map(|v| bb::Subject {
            ship: i(v, "id", 0) as i16,
            docked: b(v, "docked", false),
            dead: b(v, "dead", false),
            lifepod: b(v, "lifepod", false),
            parented: b(v, "parented", false),
            sector: Some(i(v, "sector", 0) as i16),
            position: vec3(&v["pos"]),
            velocity: vec3(&v["vel"]),
        })
        .collect();
    if b(root, "profiler", true) {
        c.out.csv.push_str(profiler::CSV_HEADER);
    }
    for p in arr(root, "peers") {
        let id = i(p, "id", 0) as u32;
        t.peer(id);
        t.set_viewer(
            id,
            bb::Viewer {
                ship: p.get("ship").map(|v| v.as_i64().unwrap() as i16),
                side: p.get("ship").map(|v| {
                    arr(root, "subjects")
                        .iter()
                        .find(|s| i(s, "id", 0) == v.as_i64().unwrap())
                        .map(|s| i(s, "side", 0) as i16)
                        .unwrap()
                }),
                sector: p.get("ship").map(|_| i(p, "sector", 0) as i16),
                tracked: p.get("tracked").map(|_| {
                    arr(p, "tracked")
                        .iter()
                        .map(|v| v.as_i64().unwrap() as i16)
                        .collect()
                }),
            },
        );
        if let Some(sweep) = p.get("sweep") {
            t.peer(id).sweep(sweep.as_f64().unwrap());
        }
    }
    for step in arr(root, "steps") {
        c.time(step);
        let peer = i(step, "peer", 0) as u32;
        match s(step, "op", "") {
            "boot" => {
                if b(step, "enabled", false) {
                    writeln!(
                        c.out.stdout,
                        "{}",
                        bb::boot_banner(b(root, "profiler", true))
                    )
                    .unwrap();
                }
                t = bb::Broadcast::with_concurrency(i(root, "concurrency", 4) as usize);
            }
            "flag" => {
                match bb::resolve_flag(
                    b(step, "configured", false),
                    step.get("environment").and_then(J::as_str),
                ) {
                    Ok(flag) => {
                        writeln!(c.state, "flag|{}", if flag { "True" } else { "False" }).unwrap();
                    }
                    Err(error) => {
                        writeln!(c.state, "flag-error|{error}").unwrap();
                    }
                }
            }
            "meta" => {
                writeln!(c.state, "registry|{}", t.registry_trace()).unwrap();
            }
            "advance" => t.advance(i(step, "second", 0)),
            "send" => {
                let frame = hex(s(step, "hex", ""));
                let category = match i(step, "category", 0) {
                    1 => bb::Category::Heavy,
                    2 => bb::Category::Light,
                    3 => bb::Category::Keyed,
                    4 => bb::Category::Chat,
                    _ => bb::Category::Other,
                };
                t.record(
                    peer,
                    i(step, "key", 0) as i32,
                    category,
                    i(step, "bytes", frame.len() as i64),
                    if step.get("bytes").is_some() {
                        &[]
                    } else {
                        &frame
                    },
                    i(step, "split", 0),
                );
            }
            "stamp" => t.peer(peer).mark(bb::Stamp {
                ship: i(step, "ship", 0) as i16,
                sim_ms: f(step, "sim", 0.),
                position: step.get("pos").map(vec3),
            }),
            "sweep" => t.peer(peer).sweep(f(step, "sim", 0.)),
            "retirePeer" => t.retire_peer(peer),
            "retireShips" => t.retire_ships(
                &arr(step, "keep")
                    .iter()
                    .map(|v| v.as_i64().unwrap() as i16)
                    .collect::<Vec<_>>(),
            ),
            "reset" => t.reset(),
            "report" => {
                t.sim_ms = f(step, "sim", 0.);
                let q = &step["queues"];
                t.report(
                    bb::Report {
                        now_seconds: f(step, "now", 0.),
                        window_seconds: f(step, "seconds", 5.),
                        unix: c.clock.unix_seconds,
                        subjects: &subjects,
                        queues: bb::Queues {
                            total_bytes: i(q, "totalBytes", 0),
                            max_bytes: i(q, "maxBytes", 0),
                            ordered: i(q, "ordered", 0),
                            stream: i(q, "stream", 0),
                            oldest_guaranteed_ms: i(q, "oldest", 0),
                            coalesced: i(q, "coalesced", 0),
                            dropped: i(q, "dropped", 0),
                        },
                        csv: b(step, "csv", true),
                    },
                    &mut c.out,
                );
            }
            _ => panic!("broadcast op"),
        }
    }
}
fn console_tape(root: &J, c: &mut Context) {
    let mut log = console::Console::default();
    let mut installed = false;
    let mut rate = console::RateLimiter::default();
    let mut trap = console::TrapLimiter::new(8, 1000);
    for step in arr(root, "steps") {
        c.time(step);
        let now = c.clock.monotonic_ms as i64;
        match s(step, "op", "") {
            "verbose" => log.verbose = b(step, "value", false),
            "gated" => {
                for _ in 0..i(step, "count", 1) {
                    log.verbose(|| s(step, "text", "").into());
                }
            }
            "install" => installed = true,
            "uninstall" => installed = false,
            "out" | "err" => {
                let text = s(step, "text", "");
                if installed {
                    log.write(text);
                } else if s(step, "op", "") == "err" {
                    c.out.stderr.push_str(text);
                } else {
                    c.out.stdout.push_str(text);
                }
            }
            "char" => {
                let ch = s(step, "text", "").chars().next().unwrap();
                if installed {
                    log.write_char(ch);
                } else {
                    c.out.stdout.push(ch);
                }
            }
            "flush" => {
                if installed {
                    log.flush_partial();
                }
            }
            "drain" => log.drain(&mut c.out.stdout),
            "counts" => {
                writeln!(
                    c.state,
                    "console|{}|{}|{}",
                    log.counts.attempts, log.counts.emitted, log.counts.dropped
                )
                .unwrap();
            }
            "reset" => log.reset(),
            "complete" => log.complete(),
            "sanitize" => {
                writeln!(
                    c.state,
                    "sanitize|{}",
                    console::sanitize(
                        step.get("text").and_then(J::as_str),
                        i(step, "max", 128) as usize
                    )
                )
                .unwrap();
            }
            "rate" => {
                for _ in 0..i(step, "count", 1) {
                    let text = rate.unsupported(
                        i(step, "peer", 0) as u32,
                        i(step, "fmid", 999) as i32,
                        now,
                    );
                    if let Some(text) = text {
                        if installed {
                            log.write(&format!("{text}\n"));
                        } else {
                            writeln!(c.out.stdout, "{text}").unwrap();
                        }
                    }
                }
            }
            "remove" => rate.remove(i(step, "peer", 0)),
            "trap" => {
                for _ in 0..i(step, "count", 1) {
                    let source = s(step, "source", "");
                    if trap.acquire(source, now) {
                        let suppressed = trap.take_suppressed(source);
                        if suppressed > 0 {
                            writeln!(c.out.stdout,"[traphack] conn={source}: suppressed {suppressed} further trap-hack event(s) within the rate-limit window").unwrap();
                        }
                        writeln!(
                            c.out.stdout,
                            "{}",
                            console::trap_line(
                                "boot",
                                Some(s(step, "player", "")),
                                Some(i(step, "ship", 0) as i32),
                                Some(source),
                                "false",
                                "FedSrv.CPP:7814"
                            )
                        )
                        .unwrap();
                    }
                }
            }
            _ => panic!("console op"),
        }
    }
    log.drain(&mut c.out.stdout);
}
fn scheduling_tape(root: &J, c: &mut Context) {
    let mut p = scheduling::Probe::new(
        c.clock
            .monotonic_ns
            .unwrap_or((c.clock.monotonic_ms * 1_000_000.) as i64),
        i(root, "completed", 0),
        1_000_000_000,
    );
    let mut h = scheduling::Histogram::new(1_000_000_000);
    for step in arr(root, "steps") {
        c.time(step);
        let now = c
            .clock
            .monotonic_ns
            .unwrap_or((c.clock.monotonic_ms * 1_000_000.) as i64);
        match s(step, "op", "") {
            "sample" => {
                p.sample(now);
            }
            "complete" => p.complete(now),
            "delay" => h.record(i(step, "ticks", 0)),
            "dispose" => p.dispose(),
            "drain" => {
                let (w, _) = p.drain(
                    now,
                    scheduling::PoolFacts {
                        threads: i(step, "threads", 4) as i32,
                        pending: i(step, "pending", 0),
                        completed: i(step, "completed", 0),
                    },
                );
                writeln!(c.out.stdout, "{}", scheduling::pool_line(w)).unwrap();
                let delay = h.drain();
                if b(root, "udp", true) {
                    writeln!(
                        c.out.stdout,
                        "{}",
                        scheduling::udp_line(w.seconds, i(step, "sync", 0), delay)
                    )
                    .unwrap();
                }
            }
            _ => panic!("scheduling op"),
        }
    }
}

fn numbers_tape(root: &J, c: &mut Context) {
    for (index, v) in arr(root, "values").iter().enumerate() {
        let value = v.as_str().unwrap().parse::<f64>().unwrap();
        for (fmt, places, trim) in [
            ("0", 0, false),
            ("0.0", 1, false),
            ("0.00", 2, false),
            ("0.###", 3, true),
            ("0.0000", 4, false),
        ] {
            writeln!(
                c.state,
                "number|{index}|{fmt}|{}",
                m::number(value, places, trim)
            )
            .unwrap();
        }
        writeln!(c.state, "double|{index}|{}", m::json::float(value)).unwrap();
        writeln!(c.state, "single|{index}|{}", m::json::single(value as f32)).unwrap();
    }
}
