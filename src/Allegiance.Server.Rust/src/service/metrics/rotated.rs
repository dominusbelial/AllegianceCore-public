//! Monthly telemetry receipts, `PlayLog.cs:48-134` (P1071). Reuses H64's
//! byte-compatible entry serializer; retention time is explicitly injected.
//! The sender is a bounded nonblocking tick endpoint; only Drain performs I/O.
use super::{
    Output,
    receipts::playlog::{Config, Entry, Time},
};
use std::{
    fmt::Write as _,
    io::Write as _,
    path::{Path, PathBuf},
    sync::{
        Arc,
        atomic::{AtomicU64, Ordering},
        mpsc,
    },
};
#[derive(Default)]
struct Counts {
    written: AtomicU64,
    dropped: AtomicU64,
    failed: AtomicU64,
}
pub struct Sender {
    sender: Option<mpsc::SyncSender<Receipt>>,
    counts: Arc<Counts>,
}
pub struct Drain {
    receiver: mpsc::Receiver<Receipt>,
    counts: Arc<Counts>,
    directory: PathBuf,
    stem: String,
    max_bytes: i64,
    finished: bool,
}
pub fn channel(config: &Config) -> Result<(Sender, Drain), String> {
    config.validate()?;
    let path = Path::new(&config.path);
    let directory = path.parent().unwrap_or(Path::new(".")).to_owned();
    let stem = path
        .file_stem()
        .expect("validated")
        .to_string_lossy()
        .into_owned();
    let (sender, receiver) = mpsc::sync_channel(config.queue_capacity);
    let counts = Arc::new(Counts::default());
    Ok((
        Sender {
            sender: Some(sender),
            counts: counts.clone(),
        },
        Drain {
            receiver,
            counts,
            directory,
            stem,
            max_bytes: config.max_file_bytes,
            finished: false,
        },
    ))
}
impl Sender {
    pub fn try_write(&self, entry: impl Into<Receipt>) -> bool {
        let entry = entry.into();
        if self
            .sender
            .as_ref()
            .is_some_and(|s| s.try_send(entry).is_ok())
        {
            true
        } else {
            self.counts.dropped.fetch_add(1, Ordering::Relaxed);
            false
        }
    }
    pub fn close(&mut self) {
        self.sender.take();
    }
}
impl Drain {
    /// Worker-only. Never called by the tick endpoint. Every record samples the
    /// caller's current UTC; no process clock or sleeping is hidden in this layer.
    pub fn drain(&mut self, now: Time, out: &mut Output) {
        self.drain_with_clock(|| now, out);
    }
    /// Match PlayLog.WriteAsync's one UTC observation per dequeued entry,
    /// including a midnight/month boundary inside a single queued batch.
    pub fn drain_with_clock(&mut self, mut clock: impl FnMut() -> Time, out: &mut Output) {
        while let Ok(entry) = self.receiver.try_recv() {
            match self.write(&entry, clock()) {
                Ok(true) => {
                    self.counts.written.fetch_add(1, Ordering::Relaxed);
                }
                Ok(false) => {
                    self.counts.dropped.fetch_add(1, Ordering::Relaxed);
                }
                Err(_) => {
                    let failed = self.counts.failed.fetch_add(1, Ordering::Relaxed) + 1;
                    let dropped = self.counts.dropped.fetch_add(1, Ordering::Relaxed) + 1;
                    if failed == 1 || failed.is_multiple_of(100) {
                        writeln!(
                            out.stderr,
                            "[playlog] write failures={failed}; dropped={dropped}"
                        )
                        .expect("string");
                    }
                }
            }
        }
    }
    pub fn close_receipt(&mut self, out: &mut Output) {
        if self.finished {
            return;
        }
        self.finished = true;
        writeln!(
            out.stdout,
            "[playlog] written={} dropped={} writeFailures={}",
            self.counts.written.load(Ordering::Relaxed),
            self.counts.dropped.load(Ordering::Relaxed),
            self.counts.failed.load(Ordering::Relaxed)
        )
        .expect("string");
    }
    fn write(&self, receipt: &Receipt, now: Time) -> std::io::Result<bool> {
        std::fs::create_dir_all(&self.directory)?;
        let (year, month) = year_month(now);
        let oldest_month = year * 12 + month - 1 - 11;
        for entry in std::fs::read_dir(&self.directory)? {
            let entry = entry?;
            if entry.file_type()?.is_dir() {
                continue;
            }
            let name = entry.file_name();
            let Some(name) = name.to_str() else { continue };
            let Some(month) = name
                .strip_prefix(&format!("{}-", self.stem))
                .and_then(|s| s.strip_suffix(".jsonl"))
            else {
                continue;
            };
            if month.len() != 7 || month.as_bytes()[4] != b'-' {
                continue;
            }
            if let (Ok(y), Ok(m)) = (month[..4].parse::<i64>(), month[5..].parse::<i64>())
                && (1..=12).contains(&m)
                && (1..=9999).contains(&y)
                && y * 12 + m - 1 < oldest_month
            {
                std::fs::remove_file(entry.path())?;
            }
        }
        let end = match &receipt.entry {
            Entry::Match(e) => e.end,
            Entry::Session(e) => e.end,
        };
        let (y, m) = year_month(end);
        if y * 12 + m - 1 < oldest_month {
            return Ok(false);
        }
        let file = self
            .directory
            .join(format!("{}-{y:04}-{m:02}.jsonl", self.stem));
        let mut bytes = Vec::new();
        receipt.write_line(&mut bytes);
        bytes.push(b'\n');
        let mut stream = std::fs::OpenOptions::new()
            .create(true)
            .append(true)
            .open(file)?;
        if stream.metadata()?.len() as i64 + bytes.len() as i64 > self.max_bytes {
            return Ok(false);
        }
        stream.write_all(&bytes)?;
        stream.flush()?;
        Ok(true)
    }
}
fn year_month(time: Time) -> (i64, i64) {
    let mut bytes = Vec::new();
    time.write_json(&mut bytes);
    let text = std::str::from_utf8(&bytes).expect("date");
    (
        text[1..5].parse().expect("year"),
        text[6..8].parse().expect("month"),
    )
}

/// H64's record schema with the full UTC precision of C# DateTimeOffset.
/// Ordinary H64 entries convert losslessly; a host with 100ns samples uses
/// `precise`. Its millisecond carrier dates are derived from those same ticks.
#[derive(Clone, Debug)]
pub struct Receipt {
    pub entry: Entry,
    start_ticks: i64,
    end_ticks: i64,
}
impl From<Entry> for Receipt {
    fn from(entry: Entry) -> Self {
        let (start, end) = match &entry {
            Entry::Match(e) => (e.start, e.end),
            Entry::Session(e) => (e.start, e.end),
        };
        Self {
            entry,
            start_ticks: start.millis * 10000,
            end_ticks: end.millis * 10000,
        }
    }
}
impl Receipt {
    pub fn precise(mut entry: Entry, start_ticks: i64, end_ticks: i64) -> Self {
        let start = Time {
            millis: start_ticks.div_euclid(10000),
        };
        let end = Time {
            millis: end_ticks.div_euclid(10000),
        };
        match &mut entry {
            Entry::Match(e) => {
                e.start = start;
                e.end = end;
            }
            Entry::Session(e) => {
                e.start = start;
                e.end = end;
            }
        }
        Self {
            entry,
            start_ticks,
            end_ticks,
        }
    }
    pub fn write_line(&self, out: &mut Vec<u8>) {
        let mut bytes = Vec::new();
        self.entry.write_line(&mut bytes);
        for (key, ticks) in [
            (b"\"start\":".as_slice(), self.start_ticks),
            (b"\"end\":".as_slice(), self.end_ticks),
        ] {
            let at = bytes
                .windows(key.len())
                .position(|w| w == key)
                .expect("H64 date field")
                + key.len();
            let end = at
                + 1
                + bytes[at + 1..]
                    .iter()
                    .position(|b| *b == b'"')
                    .expect("date end")
                + 1;
            bytes.splice(at..end, super::json::utc_ticks(ticks).bytes());
        }
        out.extend_from_slice(&bytes);
    }
}
