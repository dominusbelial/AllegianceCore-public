//! P318/P619c/P829/P964/P1055: `ConsoleLog.cs:31-480`.
//! Single-owner bounded queue. The host owns synchronization and the drain.
use std::collections::{BTreeMap, VecDeque};
use std::fmt::Write as _;

pub const CAPACITY: usize = 8192;
#[derive(Default, Debug, Clone, Copy, PartialEq, Eq)]
pub struct Counts {
    pub attempts: u64,
    pub emitted: u64,
    pub dropped: u64,
}

pub struct Console {
    pub verbose: bool,
    pub counts: Counts,
    queue: VecDeque<String>,
    partial: String,
    complete: bool,
}
impl Default for Console {
    fn default() -> Self {
        Self::new(false)
    }
}
impl Console {
    pub fn new(verbose: bool) -> Self {
        Self {
            verbose,
            counts: Counts::default(),
            queue: VecDeque::with_capacity(CAPACITY),
            partial: String::new(),
            complete: false,
        }
    }
    /// Laziness matches the C# interpolated-string handler (P1039): no hole
    /// evaluation or allocation while the verbosity gate is off.
    pub fn verbose(&mut self, line: impl FnOnce() -> String) {
        self.counts.attempts += 1;
        if self.verbose {
            self.enqueue(line());
        }
    }
    pub fn enqueue(&mut self, line: String) -> bool {
        if self.complete || self.queue.len() == CAPACITY {
            self.counts.dropped += 1;
            false
        } else {
            self.queue.push_back(line);
            self.counts.emitted += 1;
            true
        }
    }
    /// Installed Console.Out and Console.Error share one partial buffer and one
    /// emission destination. String writes preserve CR exactly as C# does;
    /// Write(char) removes CR (`ConsoleLog.cs:427-474`).
    pub fn write(&mut self, value: &str) {
        for piece in value.split_inclusive('\n') {
            if let Some(line) = piece.strip_suffix('\n') {
                self.partial.push_str(line);
                let text = std::mem::take(&mut self.partial);
                self.enqueue(text);
            } else {
                self.partial.push_str(piece);
            }
        }
    }
    pub fn write_char(&mut self, ch: char) {
        if ch == '\n' {
            let text = std::mem::take(&mut self.partial);
            self.enqueue(text);
        } else if ch != '\r' {
            self.partial.push(ch);
        }
    }
    pub fn flush_partial(&mut self) {
        if !self.partial.is_empty() {
            let text = std::mem::take(&mut self.partial);
            self.enqueue(text);
        }
    }
    pub fn drain(&mut self, out: &mut String) {
        for line in self.queue.drain(..) {
            out.push_str(&line);
            out.push('\n');
        }
    }
    pub fn complete(&mut self) {
        self.complete = true;
    }
    /// Retiring a generation abandons its backlog; late writes to a completed
    /// generation drop. Host swaps this object atomically at a reset boundary.
    pub fn reset(&mut self) {
        let partial = std::mem::take(&mut self.partial);
        *self = Self::default();
        self.partial = partial;
    }
}

/// P654: truncation counts UTF-16 code units, escaping Unicode Cc/Cf characters.
/// An unpaired surrogate cut at the boundary becomes U+FFFD at the UTF-8 sink.
pub fn sanitize(value: Option<&str>, max_len: usize) -> String {
    let units: Vec<u16> = value.unwrap_or("").encode_utf16().collect();
    let mut out = String::new();
    for ch in char::decode_utf16(units.iter().take(max_len).copied()) {
        let ch = ch.unwrap_or('\u{fffd}');
        let code = ch as u32;
        let format = matches!(code, 0xad | 0x600..=0x605 | 0x61c | 0x6dd | 0x70f | 0x890..=0x891 | 0x8e2 | 0x180e | 0x200b..=0x200f | 0x202a..=0x202e | 0x2060..=0x2064 | 0x2066..=0x206f | 0xfeff | 0xfff9..=0xfffb);
        if ch.is_control() || format {
            write!(out, "\\u{code:04X}").expect("string");
        } else {
            out.push(ch);
        }
    }
    if units.len() > max_len {
        out.push('…');
    }
    out
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Ticket {
    pub emit: bool,
    pub suppressed: u64,
    pub summarize: bool,
}
#[derive(Default)]
struct Bucket {
    start: i64,
    emitted: u64,
    suppressed: u64,
}
/// P315, `PerPeerRateLimiter.cs:31-80`. Host removes peers on departure.
pub struct RateLimiter {
    pub window_ms: i64,
    pub max_per_window: u64,
    pub summary_every: u64,
    buckets: BTreeMap<i64, Bucket>,
}
impl Default for RateLimiter {
    fn default() -> Self {
        Self::new(5000, 5, 100)
    }
}
impl RateLimiter {
    pub fn new(window_ms: i64, max_per_window: u64, summary_every: u64) -> Self {
        assert!(window_ms > 0 && summary_every > 0);
        Self {
            window_ms,
            max_per_window,
            summary_every,
            buckets: BTreeMap::new(),
        }
    }
    pub fn ticket(&mut self, key: i64, now: i64) -> Ticket {
        let b = self.buckets.entry(key).or_insert(Bucket {
            start: now,
            ..Bucket::default()
        });
        if now - b.start >= self.window_ms {
            *b = Bucket {
                start: now,
                ..Bucket::default()
            };
        }
        let emit = b.emitted < self.max_per_window;
        if emit {
            b.emitted += 1;
        } else {
            b.suppressed += 1;
        }
        Ticket {
            emit,
            suppressed: b.suppressed,
            summarize: !emit && b.suppressed > 0 && b.suppressed.is_multiple_of(self.summary_every),
        }
    }
    /// P315 `Server.Dispatch.cs:2486-2490`, including periodic suppressed totals.
    pub fn unsupported(&mut self, peer: u32, fmid: i32, now: i64) -> Option<String> {
        let t = self.ticket(peer as i64, now);
        if t.emit {
            Some(format!(
                "[wire] from {peer}: unsupported fmid {fmid} — ignored at headless milestone"
            ))
        } else if t.summarize {
            Some(format!(
                "[wire] from {peer}: {} more unsupported-fmid messages suppressed (P315 rate limit)",
                t.suppressed
            ))
        } else {
            None
        }
    }
    pub fn remove(&mut self, key: i64) {
        self.buckets.remove(&key);
    }
}

/// P855/SIM-0809, `TrapHack.cs:75-134`. Unlike P315 it does not summarize
/// every hundred. C# resets suppression on rollover before TakeSuppressed;
/// preserve that observable behavior, even though its comment promises otherwise.
pub struct TrapLimiter {
    max: u64,
    window: i64,
    buckets: BTreeMap<String, Bucket>,
}
impl TrapLimiter {
    pub fn new(max: u64, window: i64) -> Self {
        Self {
            max,
            window,
            buckets: BTreeMap::new(),
        }
    }
    pub fn acquire(&mut self, source: &str, now: i64) -> bool {
        if !self.buckets.contains_key(source) {
            if self.buckets.len() >= 1024 {
                self.buckets.retain(|_, b| now - b.start < self.window);
            }
            self.buckets.insert(
                source.into(),
                Bucket {
                    start: now,
                    emitted: 1,
                    suppressed: 0,
                },
            );
            return true;
        }
        let b = self.buckets.get_mut(source).expect("source");
        if now - b.start >= self.window {
            *b = Bucket {
                start: now,
                emitted: 1,
                suppressed: 0,
            };
            return true;
        }
        if b.emitted < self.max {
            b.emitted += 1;
            true
        } else {
            b.suppressed += 1;
            false
        }
    }
    pub fn take_suppressed(&mut self, source: &str) -> u64 {
        self.buckets
            .get_mut(source)
            .map(|b| std::mem::take(&mut b.suppressed))
            .unwrap_or(0)
    }
}

pub fn trap_line(
    kind: &str,
    player: Option<&str>,
    ship: Option<i32>,
    connection: Option<&str>,
    check: &str,
    site: &str,
) -> String {
    let mut out = format!("[traphack] kind={kind} check=\"{check}\" site={site}");
    if let Some(player) = player {
        write!(out, " player=\"{}\"", sanitize(Some(player), 64)).expect("string");
    }
    if let Some(ship) = ship {
        write!(out, " ship={ship}").expect("string");
    }
    if let Some(connection) = connection {
        write!(out, " conn={connection}").expect("string");
    }
    out.push_str(" action=log-and-ignore (native boots; this port does not disconnect)");
    out
}
