//! The durable JSONL play log — the port of `PlayLog.cs`
//! (`PlayLogConfig`, `PlayLogWriter`, `PlaySessionEntry`, `PlayMatchEntry`,
//! `PlayCiv`) and the entry facts of `Server.PlayLog.cs`.
//!
//! C#-port design with **no native counterpart**: native Allegiance kept no
//! play log; this is the port's operator analytics (P-task that introduced
//! the writer: the play-log series landing with P1046's server-analytics
//! work; every rule cites `src/Allegiance.Server/PlayLog.cs` below). One
//! consumer owns all disk I/O; `try_write` never waits on the caller; at the
//! monthly byte cap records are dropped (no unbounded spill files); each
//! complete line is flushed; graceful shutdown drains the queue.
//!
//! Pilot privacy (P761b discipline, `LobbyHeartbeat.cs:150-152`): the log
//! records callsigns and the account/guest **kind** only — never account
//! ids, emails or credentials — and match rows count humans/bots without
//! naming anyone beyond the callsign a session already carries.

use crate::service::directory::json;
use crate::service::results::report;
use std::io::Write as _;
use std::sync::Arc;
use std::sync::Mutex;
use std::sync::atomic::{AtomicU64, Ordering};

/// Default bot patterns (`BotNameRules.Defaults`).
pub const DEFAULT_BOT_NAMES: [&str; 2] = ["mcp-*", "research-cmd*"];

/// `PlayLogConfig` — validated exactly as the C# `Validate` does.
#[derive(Clone, Debug)]
pub struct Config {
    pub enabled: bool,
    pub path: String,
    pub bot_names: Vec<String>,
    pub queue_capacity: usize,
    pub max_file_bytes: i64,
}

impl Default for Config {
    fn default() -> Self {
        Self {
            enabled: false,
            path: "data/plays.jsonl".to_owned(),
            bot_names: DEFAULT_BOT_NAMES
                .iter()
                .map(|name| (*name).to_owned())
                .collect(),
            queue_capacity: 1024,
            max_file_bytes: 64 * 1024 * 1024,
        }
    }
}

impl Config {
    /// `PlayLogConfig.Validate` — the same refusals, in the same order.
    pub fn validate(&self) -> Result<(), String> {
        let trimmed = self.path.trim();
        if trimmed.is_empty() {
            return Err("playLog.path must name a .jsonl file".to_owned());
        }
        let stem = std::path::Path::new(&self.path)
            .file_stem()
            .map(|stem| stem.to_string_lossy().to_string())
            .unwrap_or_default();
        if stem.is_empty()
            || !self.path.to_lowercase().ends_with(".jsonl")
            || self.path.contains(['\0', '*', '?'])
        {
            return Err("playLog.path must name a .jsonl file".to_owned());
        }
        if !(1..=65536).contains(&self.queue_capacity) {
            return Err("playLog.queueCapacity must be 1..65536".to_owned());
        }
        if !(1024..=1_073_741_824).contains(&self.max_file_bytes) {
            return Err("playLog.maxFileBytes must be 1024..1073741824".to_owned());
        }
        if self.bot_names.len() > 128
            || self.bot_names.iter().any(|pattern| {
                let trimmed = pattern.trim();
                let stars = pattern.matches('*').count();
                trimmed.is_empty() || pattern.chars().count() > 128 || pattern == "*" || (stars > 1)
            })
        {
            return Err(
                "playLog.botNames requires exact names or trailing-* prefixes (not *)".to_owned(),
            );
        }
        Ok(())
    }

    /// `BotNameRules.IsBot` — exact or trailing-`*` prefix, case-insensitive.
    pub fn is_bot(&self, name: &str) -> bool {
        self.bot_names.iter().any(|pattern| {
            if pattern.is_empty() || name.is_empty() {
                return false;
            }
            match pattern.strip_suffix('*') {
                Some(prefix)
                    if pattern.chars().count() > 1
                        && name.len() >= prefix.len()
                        && name
                            .get(..prefix.len())
                            .is_some_and(|head| eq_ignore_ascii_case(head, prefix)) =>
                {
                    true
                }
                _ => eq_ignore_ascii_case(pattern, name),
            }
        })
    }
}

fn eq_ignore_ascii_case(a: &str, b: &str) -> bool {
    a.len() == b.len()
        && a.bytes()
            .zip(b.bytes())
            .all(|(x, y)| x.eq_ignore_ascii_case(&y))
}

/// One civilization fact of a match (`PlayCiv`).
#[derive(Clone, Debug)]
pub struct PlayCiv {
    pub side: i16,
    pub id: i32,
    pub name: String,
}

/// A wall-clock instant. The port stores epoch milliseconds and always
/// renders UTC (`+00:00`), the shape the differential drivers pin; C#'s
/// `DateTimeOffset` renders its own offset, and the drivers pin the same
/// zero offset on both arms.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Time {
    pub millis: i64,
}

impl Time {
    /// Render System.Text.Json's `DateTimeOffset` form:
    /// `yyyy-MM-ddTHH:mm:ss[.ffffff]` with the fraction trimmed of trailing
    /// zeros and the offset `+00:00`.
    pub fn write_json(&self, out: &mut Vec<u8>) {
        // System.Text.Json writes a DateTimeOffset as a JSON STRING.
        out.push(b'"');
        let total_days = self.millis.div_euclid(86_400_000);
        let of_day = self.millis.rem_euclid(86_400_000);
        let (year, month, day) = civil_from_days(total_days);
        let hour = of_day / 3_600_000;
        let minute = (of_day / 60_000) % 60;
        let second = (of_day / 1000) % 60;
        let millis = of_day % 1000;
        write_padded(out, year, 4);
        out.push(b'-');
        write_padded(out, month as i64, 2);
        out.push(b'-');
        write_padded(out, day as i64, 2);
        out.push(b'T');
        write_padded(out, hour, 2);
        out.push(b':');
        write_padded(out, minute, 2);
        out.push(b':');
        write_padded(out, second, 2);
        if millis != 0 {
            out.push(b'.');
            let fraction = format!("{millis:03}");
            let fraction = fraction.trim_end_matches('0');
            out.extend_from_slice(fraction.as_bytes());
        }
        out.extend_from_slice(b"+00:00");
        out.push(b'"');
    }
}

fn write_padded(out: &mut Vec<u8>, value: i64, width: usize) {
    let text = format!("{value:0width$}");
    out.extend_from_slice(text.as_bytes());
}

/// Howard Hinnant's `civil_from_days` (the proleptic Gregorian calendar).
fn civil_from_days(days: i64) -> (i64, u32, u32) {
    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let day_of_era = z - era * 146_097;
    let year_of_era =
        (day_of_era - day_of_era / 1460 + day_of_era / 36_524 - day_of_era / 146_096) / 365;
    let mut year = year_of_era + era * 400;
    let day_of_year = day_of_era - (365 * year_of_era + year_of_era / 4 - year_of_era / 100);
    let month_prime = (5 * day_of_year + 2) / 153;
    let day = day_of_year - (153 * month_prime + 2) / 5 + 1;
    let month = if month_prime < 10 {
        month_prime + 3
    } else {
        month_prime - 9
    };
    if month <= 2 {
        year += 1;
    }
    (year, month as u32, day as u32)
}

/// One JSONL record (`PlayLogEntry` and its two records).
#[derive(Clone, Debug)]
pub enum Entry {
    Session(SessionEntry),
    Match(MatchEntry),
}

/// `PlaySessionEntry` — one connected pilot's stint.
#[derive(Clone, Debug)]
pub struct SessionEntry {
    pub start: Time,
    pub end: Time,
    pub seconds: f64,
    pub callsign: String,
    /// `account` or `guest` (`Server.PlayLog.cs:47`) — the kind only, never
    /// the account id (pilot privacy).
    pub kind: String,
    /// `browser`, `desktop` or `unknown` (`Server.PlayLog.cs:48-50`).
    pub client: String,
    pub match_id: String,
    pub civs: Vec<PlayCiv>,
    pub side_civ: Option<PlayCiv>,
    pub kills: i32,
    pub deaths: i32,
    pub ejects: i32,
    pub launched: bool,
}

/// `PlayMatchEntry` — one finished (or abandoned) match.
#[derive(Clone, Debug)]
pub struct MatchEntry {
    pub match_id: String,
    pub start: Time,
    pub end: Time,
    pub civs: Vec<PlayCiv>,
    pub map: String,
    pub humans: usize,
    pub bots: usize,
    /// The winner's side; `None` on a draw or an abandoned match
    /// (`Server.PlayLog.cs:100-106`).
    pub winner: Option<i16>,
}

impl Entry {
    /// Serialize one line exactly as the source-generated C# contract does.
    pub fn write_line(&self, out: &mut Vec<u8>) {
        match self {
            Entry::Session(session) => {
                // The field order is the C# reflection order STJ observes for
                // the derived record: the derived positional properties first
                // (the base `End` is hidden and surfaces LAST), verified
                // byte-for-byte by the differential.
                out.push(b'{');
                json::write_key(out, "start");
                session.start.write_json(out);
                out.push(b',');
                json::write_key(out, "seconds");
                report::write_f64(out, session.seconds);
                out.push(b',');
                json::write_key(out, "callsign");
                json::write_string(out, &session.callsign);
                out.push(b',');
                json::write_key(out, "kind");
                json::write_string(out, &session.kind);
                out.push(b',');
                json::write_key(out, "client");
                json::write_string(out, &session.client);
                out.push(b',');
                json::write_key(out, "matchId");
                json::write_string(out, &session.match_id);
                out.push(b',');
                json::write_key(out, "civs");
                write_civs(out, &session.civs);
                out.push(b',');
                json::write_key(out, "sideCiv");
                match &session.side_civ {
                    Some(civ) => write_civ(out, civ),
                    None => json::write_null(out),
                }
                out.push(b',');
                json::write_key(out, "kills");
                json::write_i64(out, session.kills as i64);
                out.push(b',');
                json::write_key(out, "deaths");
                json::write_i64(out, session.deaths as i64);
                out.push(b',');
                json::write_key(out, "ejects");
                json::write_i64(out, session.ejects as i64);
                out.push(b',');
                json::write_key(out, "launched");
                json::write_bool(out, session.launched);
                out.push(b',');
                json::write_key(out, "end");
                session.end.write_json(out);
                out.push(b'}');
            }
            Entry::Match(entry) => {
                out.push(b'{');
                json::write_key(out, "matchId");
                json::write_string(out, &entry.match_id);
                out.push(b',');
                json::write_key(out, "start");
                entry.start.write_json(out);
                out.push(b',');
                json::write_key(out, "civs");
                write_civs(out, &entry.civs);
                out.push(b',');
                json::write_key(out, "map");
                json::write_string(out, &entry.map);
                out.push(b',');
                json::write_key(out, "humans");
                json::write_i64(out, entry.humans as i64);
                out.push(b',');
                json::write_key(out, "bots");
                json::write_i64(out, entry.bots as i64);
                out.push(b',');
                json::write_key(out, "winner");
                match entry.winner {
                    Some(winner) => json::write_i64(out, winner as i64),
                    None => json::write_null(out),
                }
                out.push(b',');
                json::write_key(out, "type");
                json::write_string(out, "match");
                out.push(b',');
                json::write_key(out, "end");
                entry.end.write_json(out);
                out.push(b'}');
            }
        }
    }
}

fn write_civs(out: &mut Vec<u8>, civs: &[PlayCiv]) {
    out.push(b'[');
    for (index, civ) in civs.iter().enumerate() {
        if index > 0 {
            out.push(b',');
        }
        write_civ(out, civ);
    }
    out.push(b']');
}

fn write_civ(out: &mut Vec<u8>, civ: &PlayCiv) {
    out.push(b'{');
    json::write_key(out, "side");
    json::write_i64(out, civ.side as i64);
    out.push(b',');
    json::write_key(out, "id");
    json::write_i64(out, civ.id as i64);
    out.push(b',');
    json::write_key(out, "name");
    json::write_string(out, &civ.name);
    out.push(b'}');
}

/// The live counters (`PlayLogWriter.Dropped/Failed/Written`).
#[derive(Clone, Debug, Default)]
pub struct Counters {
    dropped: Arc<AtomicU64>,
    failed: Arc<AtomicU64>,
    written: Arc<AtomicU64>,
}

impl Counters {
    pub fn dropped(&self) -> u64 {
        self.dropped.load(Ordering::Relaxed)
    }
    pub fn failed(&self) -> u64 {
        self.failed.load(Ordering::Relaxed)
    }
    pub fn written(&self) -> u64 {
        self.written.load(Ordering::Relaxed)
    }
}

struct Shared {
    failures: u64,
}

/// One consumer owns all disk I/O (`PlayLogWriter`). `try_write` never waits
/// on the caller: a full queue drops the record and counts it. The writer
/// thread owns the monthly files, the twelve-month prune, the byte cap and
/// the flush-per-line discipline; `drop`/[`Writer::close`] drains the queue
/// and logs the C# shutdown line.
pub struct Writer {
    sender: Option<std::sync::mpsc::SyncSender<Entry>>,
    handle: Option<std::thread::JoinHandle<()>>,
    counters: Counters,
}

impl Writer {
    /// Construct and start the writer (the C# constructor). The path must
    /// pass [`Config::validate`] first.
    pub fn new(config: &Config) -> Result<Self, String> {
        config.validate()?;
        let path = std::path::Path::new(&config.path);
        let directory = path
            .parent()
            .filter(|parent| !parent.as_os_str().is_empty())
            .map(std::path::Path::to_path_buf)
            .unwrap_or_else(|| std::path::PathBuf::from("."));
        let stem = path
            .file_stem()
            .map(|stem| stem.to_string_lossy().to_string())
            .ok_or_else(|| "playLog.path must name a .jsonl file".to_owned())?;
        let (sender, receiver) = std::sync::mpsc::sync_channel(config.queue_capacity);
        let counters = Counters {
            dropped: Arc::new(AtomicU64::new(0)),
            failed: Arc::new(AtomicU64::new(0)),
            written: Arc::new(AtomicU64::new(0)),
        };
        let shared = Arc::new(Mutex::new(Shared { failures: 0 }));
        let worker_counters = counters.clone();
        let worker_directory = directory.clone();
        let worker_stem = stem.clone();
        let max_file_bytes = config.max_file_bytes;
        let handle = std::thread::spawn(move || {
            run(
                receiver,
                worker_directory,
                worker_stem,
                max_file_bytes,
                shared,
                worker_counters,
            );
        });
        Ok(Self {
            sender: Some(sender),
            handle: Some(handle),
            counters,
        })
    }

    /// `TryWrite` — never waits; a full queue drops and counts.
    pub fn try_write(&self, entry: Entry) -> bool {
        match &self.sender {
            Some(sender) => match sender.try_send(entry) {
                Ok(()) => true,
                Err(std::sync::mpsc::TrySendError::Full(_)) => {
                    self.counters.dropped.fetch_add(1, Ordering::Relaxed);
                    false
                }
                Err(std::sync::mpsc::TrySendError::Disconnected(_)) => false,
            },
            None => false,
        }
    }

    pub fn counters(&self) -> &Counters {
        &self.counters
    }

    /// Drain the queue and join the writer (the C# `Dispose`). Idempotent.
    pub fn close(&mut self) {
        self.sender = None;
        if let Some(handle) = self.handle.take() {
            let _ = handle.join();
        }
        println!(
            "[playlog] written={} dropped={} writeFailures={}",
            self.counters.written(),
            self.counters.dropped(),
            self.counters.failed()
        );
    }
}

impl Drop for Writer {
    fn drop(&mut self) {
        self.close();
    }
}

fn run(
    receiver: std::sync::mpsc::Receiver<Entry>,
    directory: std::path::PathBuf,
    stem: String,
    max_bytes: i64,
    shared: Arc<Mutex<Shared>>,
    counters: Counters,
) {
    for entry in receiver {
        let result = write_entry(&entry, &directory, &stem, max_bytes);
        match result {
            Ok(Wrote::Written) => {
                counters.written.fetch_add(1, Ordering::Relaxed);
            }
            Ok(Wrote::Dropped) => {
                counters.dropped.fetch_add(1, Ordering::Relaxed);
            }
            Err(()) => {
                let failures = {
                    let mut shared = shared.lock().unwrap_or_else(|e| e.into_inner());
                    shared.failures += 1;
                    shared.failures
                };
                counters.failed.fetch_add(1, Ordering::Relaxed);
                counters.dropped.fetch_add(1, Ordering::Relaxed);
                // Do not echo paths or exception text into analytics
                // diagnostics (PlayLogWriter.WriteAsync).
                if failures == 1 || failures % 100 == 0 {
                    eprintln!(
                        "[playlog] write failures={failures}; dropped={}",
                        counters.dropped()
                    );
                }
            }
        }
    }
}

enum Wrote {
    Written,
    Dropped,
}

fn write_entry(
    entry: &Entry,
    directory: &std::path::Path,
    stem: &str,
    max_bytes: i64,
) -> Result<Wrote, ()> {
    std::fs::create_dir_all(directory).map_err(|_| ())?;
    // The retention window is keyed on the CURRENT month (the C# writer's
    // clock), not the entry's: entries older than the window are dropped.
    let now = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map_err(|_| ())?
        .as_millis() as i64;
    let (year, month, _) = civil_from_days(now.div_euclid(86_400_000));
    // oldest = first of the current month, minus eleven months.
    let (older_year, older_month) = match month as i32 - 11 {
        m if m >= 1 => (year, m as u32),
        m => (year - 1, (m + 12) as u32),
    };
    let oldest = Time {
        millis: days_from_civil(older_year, older_month, 1) * 86_400_000,
    };
    prune(directory, stem, &oldest).map_err(|_| ())?;
    let end = match entry {
        Entry::Session(session) => session.end,
        Entry::Match(entry) => entry.end,
    };
    if end.millis < oldest.millis {
        return Ok(Wrote::Dropped);
    }
    let (year, month, _) = civil_from_days(end.millis.div_euclid(86_400_000));
    let file_name = format!("{stem}-{:04}-{:02}.jsonl", year, month);
    let file = directory.join(file_name);
    let mut line = Vec::new();
    entry.write_line(&mut line);
    line.push(b'\n');
    let existing = std::fs::metadata(&file).map(|meta| meta.len()).unwrap_or(0);
    if existing as i64 + line.len() as i64 > max_bytes {
        return Ok(Wrote::Dropped);
    }
    use std::fs::OpenOptions;
    let mut stream = OpenOptions::new()
        .create(true)
        .append(true)
        .open(&file)
        .map_err(|_| ())?;
    stream.write_all(&line).map_err(|_| ())?;
    stream.flush().map_err(|_| ())?;
    Ok(Wrote::Written)
}

/// Delete monthly files older than the retention window
/// (`PlayLogWriter.WriteAsync`'s prune loop).
fn prune(directory: &std::path::Path, stem: &str, oldest: &Time) -> Result<(), ()> {
    let entries = match std::fs::read_dir(directory) {
        Ok(entries) => entries,
        Err(error) if error.kind() == std::io::ErrorKind::NotFound => return Ok(()),
        Err(_) => return Err(()),
    };
    for entry in entries.flatten() {
        let name = entry.file_name().to_string_lossy().to_string();
        let Some(month) = name
            .strip_prefix(&format!("{stem}-"))
            .and_then(|rest| rest.strip_suffix(".jsonl"))
        else {
            continue;
        };
        let Ok((year, month_no, _)) = parse_year_month(month) else {
            continue;
        };
        let file_month = Time {
            millis: days_from_civil(year, month_no, 1) * 86_400_000,
        };
        if file_month.millis < oldest.millis {
            let _ = std::fs::remove_file(entry.path());
        }
    }
    Ok(())
}

fn parse_year_month(text: &str) -> Result<(i64, u32, ()), ()> {
    let mut parts = text.split('-');
    let year: i64 = parts.next().and_then(|part| part.parse().ok()).ok_or(())?;
    let month: u32 = parts
        .next()
        .and_then(|part| part.parse().ok())
        .filter(|month: &u32| (1..=12).contains(month))
        .ok_or(())?;
    if parts.next().is_some() {
        return Err(());
    }
    Ok((year, month, ()))
}

/// Inverse of [`civil_from_days`].
fn days_from_civil(year: i64, month: u32, day: u32) -> i64 {
    let year = if month <= 2 { year - 1 } else { year };
    let era = if year >= 0 { year } else { year - 399 } / 400;
    let year_of_era = year - era * 400;
    let shifted_month = if month > 2 { month - 3 } else { month + 9 } as i64;
    let day_of_year = (153 * shifted_month + 2) / 5 + day as i64 - 1;
    let day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    era * 146_097 + day_of_era - 719_468
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn time_renders_system_text_json_offsets() {
        let mut out = Vec::new();
        // 2026-12-09T20:25:56.123Z
        let time = Time {
            millis: 1_796_847_956_123,
        };
        time.write_json(&mut out);
        let text = String::from_utf8(out).unwrap();
        assert!(text.starts_with("\"2026-12-09T"), "{text}");
        assert!(text.ends_with(".123+00:00\""), "{text}");
        // A whole second carries no fraction.
        let mut out = Vec::new();
        Time {
            millis: 1_796_847_956_000,
        }
        .write_json(&mut out);
        let text = String::from_utf8(out).unwrap();
        assert!(text.contains("T") && !text.contains('.'), "{text}");
    }

    #[test]
    fn civil_round_trips() {
        for days in [-100_i64, 0, 1, 20_535, 73_900, 100_000] {
            let (year, month, day) = civil_from_days(days);
            assert_eq!(days_from_civil(year, month, day), days, "{days}");
        }
    }

    #[test]
    fn config_validation_matches_csharp() {
        let mut config = Config::default();
        assert!(config.validate().is_ok());
        config.path = "plays.txt".into();
        assert!(config.validate().is_err());
        config.path = "data/plays.jsonl".into();
        config.queue_capacity = 0;
        assert!(config.validate().is_err());
        config.queue_capacity = 1024;
        config.bot_names = vec!["*".into()];
        assert!(config.validate().is_err());
        config.bot_names = vec!["a*b*".into()];
        assert!(config.validate().is_err());
    }

    #[test]
    fn bot_names_are_exact_or_prefixed_case_insensitive() {
        let config = Config::default();
        assert!(config.is_bot("mcp-1"));
        assert!(config.is_bot("MCP-1"));
        assert!(config.is_bot("research-cmd-bot"));
        assert!(!config.is_bot("PilotOne"));
        assert!(!config.is_bot(""));
    }
}
