//! Whole-window process and cgroup facts from Linux files (`RUST_SERVER_PLAN.md`
//! §3: "record summed worker CPU and whole-window process CPU ... and server
//! cgroup RSS"). C# obtains the same numbers from an external 10 s sampler
//! (the `ts,peers,proc_cpu_pct,...` CSV in the V0 baseline); Rust reads them
//! in-process. Every field is `Option`/`absent`: a missing kernel file is
//! reported as absent, never as zero and never as a panic.
//!
//! Units follow the kernel: `/proc/<pid>/stat` utime/stime are `USER_HZ` ticks
//! (100 on linux-x64; the caller passes the scale), cgroup v2 `cpu.stat` is
//! microseconds, `memory.current`/`memory.peak` are bytes, `VmRSS` is kB.

use std::fs;
use std::path::Path;

/// One immutable read of the process/cgroup facts. Absent fields are `None`.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Snapshot {
    pub proc_cpu_ms: Option<f64>,
    pub main_thread_cpu_ms: Option<f64>,
    pub threads: Option<u64>,
    pub rss_bytes: Option<u64>,
    pub cgroup_cpu_us: Option<u64>,
    pub cgroup_throttled_us: Option<u64>,
    pub cgroup_memory_current: Option<u64>,
    pub cgroup_memory_peak: Option<u64>,
}

/// `utime`/`stime` (fields 14/15) of a `/proc/.../stat` body. Field 2 (`comm`)
/// may contain spaces and parentheses, so parsing resumes after the last `)`.
pub fn parse_stat_cpu(text: &str) -> Option<(u64, u64)> {
    let tail = &text[text.rfind(')')? + 1..];
    let fields: Vec<&str> = tail.split_whitespace().collect();
    // state = field 3 at index 0, so utime (field 14) is index 11.
    let utime = fields.get(11)?.parse().ok()?;
    let stime = fields.get(12)?.parse().ok()?;
    Some((utime, stime))
}

/// `VmRSS:   1234 kB` from `/proc/.../status`, converted to bytes.
pub fn parse_rss_bytes(text: &str) -> Option<u64> {
    for line in text.lines() {
        if let Some(rest) = line.strip_prefix("VmRSS:") {
            let kb: u64 = rest.split_whitespace().next()?.parse().ok()?;
            return Some(kb * 1024);
        }
    }
    None
}

/// cgroup v2 `cpu.stat`: `(usage_usec, throttled_usec, nr_throttled)`.
pub fn parse_cpu_stat(text: &str) -> Option<(u64, u64, u64)> {
    let mut usage = None;
    let mut throttled = None;
    let mut count = 0u64;
    for line in text.lines() {
        let mut parts = line.split_whitespace();
        match (
            parts.next(),
            parts.next().and_then(|v| v.parse::<u64>().ok()),
        ) {
            (Some("usage_usec"), Some(v)) => usage = Some(v),
            (Some("throttled_usec"), Some(v)) => throttled = Some(v),
            (Some("nr_throttled"), Some(v)) => count = v,
            _ => {}
        }
    }
    Some((usage?, throttled.unwrap_or(0), count))
}

/// Unified cgroup v2 path from `/proc/self/cgroup` (`0::/path`).
pub fn parse_cgroup_path(text: &str) -> Option<String> {
    for line in text.lines() {
        if let Some(path) = line.strip_prefix("0::") {
            return Some(path.trim().to_owned());
        }
    }
    None
}

fn read(path: &Path) -> Option<String> {
    fs::read_to_string(path).ok()
}

/// The calling thread's kernel tid, from the `/proc/thread-self` magic link.
pub fn current_tid(proc_root: &Path) -> Option<i64> {
    let link = fs::read_link(proc_root.join("thread-self")).ok()?;
    link.file_name()?.to_string_lossy().parse().ok()
}

/// CPU milliseconds of one registered thread (`/proc/self/task/<tid>/stat`).
pub fn thread_cpu_ms(proc_root: &Path, tid: i64, user_hz: f64) -> Option<f64> {
    let text = read(
        &proc_root
            .join("self")
            .join("task")
            .join(tid.to_string())
            .join("stat"),
    )?;
    let (u, s) = parse_stat_cpu(&text)?;
    Some((u + s) as f64 * 1000. / user_hz)
}

/// Read every fact once. `cgroup_root` absent means the host reports cgroup
/// fields as absent (e.g. a non-cgroup sandbox).
pub fn snapshot(proc_root: &Path, cgroup_root: Option<&Path>, user_hz: f64) -> Snapshot {
    let mut snapshot = Snapshot::default();
    if let Some(text) = read(&proc_root.join("self").join("stat"))
        && let Some((u, s)) = parse_stat_cpu(&text)
    {
        snapshot.proc_cpu_ms = Some((u + s) as f64 * 1000. / user_hz);
    }
    if let Some(text) = read(&proc_root.join("thread-self").join("stat"))
        && let Some((u, s)) = parse_stat_cpu(&text)
    {
        snapshot.main_thread_cpu_ms = Some((u + s) as f64 * 1000. / user_hz);
    }
    if let Ok(entries) = fs::read_dir(proc_root.join("self").join("task")) {
        snapshot.threads = Some(entries.flatten().count() as u64);
    }
    if let Some(text) = read(&proc_root.join("self").join("status")) {
        snapshot.rss_bytes = parse_rss_bytes(&text);
    }
    if let Some(root) = cgroup_root {
        let dir = read(&proc_root.join("self").join("cgroup"))
            .as_deref()
            .and_then(parse_cgroup_path)
            .map(|path| root.join(path.trim_start_matches('/')))
            .filter(|dir| dir.is_dir())
            .unwrap_or_else(|| root.to_path_buf());
        if let Some(text) = read(&dir.join("cpu.stat"))
            && let Some((usage, throttled, _)) = parse_cpu_stat(&text)
        {
            snapshot.cgroup_cpu_us = Some(usage);
            snapshot.cgroup_throttled_us = Some(throttled);
        }
        if let Some(text) = read(&dir.join("memory.current")) {
            snapshot.cgroup_memory_current = text.trim().parse().ok();
        }
        if let Some(text) = read(&dir.join("memory.peak")) {
            snapshot.cgroup_memory_peak = text.trim().parse().ok();
        }
    }
    snapshot
}
