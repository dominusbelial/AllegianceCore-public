//! RS-H71 synthetic window driver (oracle arm).
//!
//! `perf_synthetic <plan.json> <outdir> [--mutant double-nested]`
//!
//! Drives the deterministic 20 Hz plan through the production `perf` API with an
//! injected clock and a synthetic `/proc` + cgroup v2 tree whose values are
//! functions of the injected clock (never the wall clock). Writes `stdout.log`,
//! `profile.csv` (P600 rows) and `samples.csv` (the C# 10 s columns). No sleeps
//! and no busy loops; the run is byte-identical on every host.

#[path = "plan.rs"]
mod plan;

// The counting allocator is opt-in (feature `perf-count-alloc`); installing it
// here is the host's crate-root duty, exactly what a production binary does.
#[cfg(feature = "perf-count-alloc")]
#[global_allocator]
static ALLOC: allegiance_server::perf::alloc::Counting = allegiance_server::perf::alloc::Counting;

use allegiance_server::perf::window::Config;
use std::path::Path;

fn main() {
    let mut args = std::env::args().skip(1);
    let plan_path = args.next().unwrap_or_else(|| usage());
    let outdir = args.next().unwrap_or_else(|| usage());
    let mut mutant = None;
    while let Some(arg) = args.next() {
        match arg.as_str() {
            "--mutant" => mutant = args.next(),
            other => panic!("unknown argument {other}"),
        }
    }
    let text = std::fs::read_to_string(&plan_path).expect("plan");
    let plan = plan::Plan::parse(&text).expect("parse plan");
    let out = Path::new(&outdir);
    let proc_root = out.join("proc");
    let cgroup_root = out.join("cgroup");
    std::fs::create_dir_all(&proc_root).expect("proc dir");
    write_proc(&proc_root, &cgroup_root, 0);
    let config = Config {
        interval_seconds: 5,
        period_ms: plan.period_ms,
        label: "synthetic-20hz".to_owned(),
        csv: true,
        quantiles: true,
        samples_csv: true,
        samples_seconds: 10,
        proc_root: proc_root.clone(),
        cgroup_root: Some(cgroup_root.clone()),
        sample_offset_seconds: None,
        counting_allocator: cfg!(feature = "perf-count-alloc"),
        ..Config::default()
    };
    let clock = plan::Injected::new(plan.period_ms);
    let mut on_tick = |clock: &plan::Injected| {
        write_proc(&proc_root, &cgroup_root, clock.elapsed_ms());
    };
    let run = plan::run(
        &plan,
        config,
        clock,
        mutant.as_deref(),
        Some(("sim", 77)),
        &mut on_tick,
    );
    std::fs::write(out.join("stdout.log"), &run.log).expect("stdout");
    std::fs::write(out.join("profile.csv"), &run.csv).expect("profile csv");
    std::fs::write(out.join("samples.csv"), &run.samples).expect("samples csv");
    println!(
        "synthetic: ticks={} windows={} flushes={} stdout={} csv={} samples={}",
        plan.total_ticks(),
        plan.windows,
        run.flushes,
        run.stdout.len(),
        run.csv.len(),
        run.samples.len()
    );
}

fn usage() -> ! {
    eprintln!("usage: perf_synthetic <plan.json> <outdir> [--mutant NAME]");
    std::process::exit(2)
}

/// A synthetic kernel tree: monotone functions of elapsed simulated ms, so the
/// window deltas Perf reports are exact and reproducible.
fn write_proc(root: &Path, cgroup: &Path, elapsed_ms: i64) {
    let ms = elapsed_ms.max(0);
    let utime = 1845 + ms / 10;
    let stime = 320 + ms / 20;
    let stat = format!(
        "4242 (allegiance server (h71)) S 1 4242 4242 0 -1 4194560 118 0 0 0 {utime} {stime} 0 0 20 0 51 0 1000 412000000 2450 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 17 3 0 0 0 0 0\n"
    );
    let rss_kb = 409600 + (ms / 5000) * 4096;
    let status = format!("Name:\tallegiance-server\nVmRSS:\t  {rss_kb} kB\nThreads:\t51\n");
    let main = format!(
        "4242 (allegiance server (h71)) S 1 4242 4242 0 -1 4194560 1 0 0 0 {} 0 0 0 20 0 51 0 1000 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 17 3 0 0 0 0 0\n",
        ms / 10
    );
    let worker = format!(
        "4243 (broadcast builder) S 1 4242 4242 0 -1 4194560 1 0 0 0 {} 0 0 0 20 0 51 0 1000 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 17 3 0 0 0 0 0\n",
        ms / 25
    );
    let dir = root.join("self");
    let task = dir.join("task").join("77");
    let extra = [dir.join("task").join("78"), dir.join("task").join("79")];
    let cgroup_dir = cgroup.join("h71");
    let dirs = [
        &dir,
        &root.join("thread-self"),
        &task,
        &extra[0],
        &extra[1],
        &cgroup_dir,
    ];
    for path in dirs {
        std::fs::create_dir_all(path).expect("synthetic proc dir");
    }
    std::fs::write(dir.join("stat"), stat).expect("stat");
    std::fs::write(dir.join("status"), status).expect("status");
    std::fs::write(root.join("thread-self").join("stat"), main).expect("thread stat");
    std::fs::write(task.join("stat"), worker).expect("task stat");
    std::fs::write(dir.join("cgroup"), "0::/h71\n").expect("cgroup link");
    std::fs::write(
        cgroup_dir.join("cpu.stat"),
        format!(
            "usage_usec {}\nuser_usec {}\nsystem_usec {}\nnr_periods 1800\nnr_throttled 0\nthrottled_usec 0\n",
            ms * 1500,
            ms * 900,
            ms * 600
        ),
    )
    .expect("cpu.stat");
    let rss_bytes = rss_kb * 1024;
    std::fs::write(
        cgroup_dir.join("memory.current"),
        format!("{}\n", rss_bytes * 6 / 5),
    )
    .expect("memory.current");
    std::fs::write(
        cgroup_dir.join("memory.peak"),
        format!("{}\n", rss_bytes * 7 / 5),
    )
    .expect("memory.peak");
}
