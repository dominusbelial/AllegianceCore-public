//! RS-H66: observation only; clocks and runtime counters are supplied by the host.
//!
//! All CSV/JSONL and diagnostic layouts are C# port policy (P600/P619/P661/
//! P819/P838/P907/P942/P983/P990/SC1), not native telemetry. Native counter
//! meanings remain with the transport owner; this module only formats samples.
//! No process clock, filesystem, console, timer or worker is touched by a tick.
//! The host drains enabled output to its bounded logging/capture worker (H69).

pub mod broadcast;
pub mod cadence;
pub mod capture;
pub mod console;
pub mod profiler;
pub mod receipts;
pub mod rotated;
pub mod scheduling;
pub mod windows;

/// System.Text.Json-compatible ordered serialization for telemetry records.
pub mod json;

/// C# custom fixed-point formats (`0`, `0.###`, `0.000`), invariant culture.
/// Custom formats round midpoints away from zero, unlike Rust's Display.
pub fn number(value: f64, places: usize, trim: bool) -> String {
    if !value.is_finite() {
        return if value.is_nan() {
            "NaN"
        } else if value.is_sign_negative() {
            "-Infinity"
        } else {
            "Infinity"
        }
        .into();
    }
    // .NET custom numeric formats first build a 15-significant-digit decimal
    // number buffer, then round that decimal buffer (TickProfiler uses custom
    // formats). Rounding value*10^n instead would misformat 1.005 as 1.00.
    let scientific = format!("{:.14e}", value.abs());
    let (mantissa, exponent) = scientific.split_once('e').expect("scientific");
    let digits: Vec<u8> = mantissa.bytes().filter(|b| *b != b'.').collect();
    let cutoff = exponent.parse::<i32>().expect("exponent") + 1 + places as i32;
    let mut units = if cutoff <= 0 {
        vec![b'0']
    } else {
        let mut v = digits[..(cutoff as usize).min(digits.len())].to_vec();
        v.resize(cutoff as usize, b'0');
        v
    };
    if cutoff >= 0 && (cutoff as usize) < digits.len() && digits[cutoff as usize] >= b'5' {
        let mut carry = true;
        for digit in units.iter_mut().rev() {
            if *digit == b'9' {
                *digit = b'0';
            } else {
                *digit += 1;
                carry = false;
                break;
            }
        }
        if carry {
            units.insert(0, b'1');
        }
    }
    let mut text = String::new();
    if value.is_sign_negative() {
        text.push('-');
    }
    if units.len() <= places {
        text.push_str(&"0".repeat(places + 1 - units.len()));
    }
    text.push_str(std::str::from_utf8(&units).expect("digits"));
    if places > 0 {
        text.insert(text.len() - places, '.');
    }
    if trim && text.contains('.') {
        while text.ends_with('0') {
            text.pop();
        }
        if text.ends_with('.') {
            text.pop();
        }
    }
    text
}

/// A host sample, never an implicit system clock read. UTC seconds are separate
/// from monotonic milliseconds and simulation milliseconds by design.
#[derive(Clone, Copy, Debug, Default)]
pub struct Clock {
    pub unix_seconds: i64,
    pub monotonic_ms: f64,
    /// Exact Linux Stopwatch sample, when available; avoids subtracting large f64 epochs.
    pub monotonic_ns: Option<i64>,
    pub sim_ms: f64,
}

/// Output accumulated only while enabled. The caller drains between windows.
#[derive(Default, Debug)]
pub struct Output {
    pub stdout: String,
    pub stderr: String,
    pub csv: String,
}

/// Null interiors preserve the C# disabled-path contract. Lazy tick callbacks
/// prevent clock/runtime/format argument evaluation when every switch is off.
#[derive(Default)]
pub struct Metrics {
    pub profiler: Option<profiler::Profiler>,
    pub broadcast: Option<broadcast::Broadcast>,
    pub scheduling: Option<scheduling::Probe>,
    pub skills: Option<receipts::Skills>,
    pub pods: Option<receipts::Pods>,
    pub console: Option<console::Console>,
    pub capture: Option<Vec<u8>>,
}

impl Metrics {
    pub fn enabled(&self) -> bool {
        self.profiler.is_some()
            || self.broadcast.is_some()
            || self.scheduling.is_some()
            || self.skills.is_some()
            || self.pods.is_some()
            || self.console.is_some()
            || self.capture.is_some()
    }

    /// Refresh the broadcast write-side cache. Console/capture-only hosts do
    /// not need a tick clock, even when their process-wide sink is installed.
    pub fn tick(&mut self, sample: impl FnOnce() -> Clock) {
        if let Some(b) = &mut self.broadcast {
            let clock = sample();
            let seconds = if let Some(ns) = clock.monotonic_ns {
                ns as f64 / 1_000_000_000.
            } else {
                clock.monotonic_ms / 1000.
            };
            b.advance(seconds as i64);
            b.sim_ms = clock.sim_ms;
        }
    }

    pub fn capture(&mut self, sent: bool, packet: &[u8]) {
        if let Some(out) = &mut self.capture {
            capture::append(out, sent, packet);
        }
    }
}
