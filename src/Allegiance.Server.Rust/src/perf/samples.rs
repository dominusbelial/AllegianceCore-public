//! The C# 10 s samples CSV (`ts,peers,proc_cpu_pct,main_thread_cpu_pct,
//! threads,rss_mb,tx_bytes,rx_bytes,tx_kbps,rx_kbps`). The V0 baseline files are
//! written by C#'s external sampler; Rust emits the identical header/columns so
//! `scripts/allegiance-index.py` (`read_samples`, :236-248) reads Rust output
//! unchanged. Timestamps are ISO 8601 seconds: `Z` for UTC or an explicit
//! offset (`+HH:MM`), both matched by the index's `STAMP` regex (:39).

use crate::service::metrics::number as n;

pub const HEADER: &str =
    "ts,peers,proc_cpu_pct,main_thread_cpu_pct,threads,rss_mb,tx_bytes,rx_bytes,tx_kbps,rx_kbps";

/// One sampler row. `offset_seconds` is `None` for UTC (`Z`) or a fixed zone
/// offset in seconds (e.g. -18000 for -05:00).
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Row {
    pub utc_seconds: i64,
    pub offset_seconds: Option<i32>,
    pub peers: i64,
    pub proc_cpu_pct: f64,
    pub main_thread_cpu_pct: f64,
    pub threads: i64,
    pub rss_mb: f64,
    pub tx_bytes: i64,
    pub rx_bytes: i64,
    pub tx_kbps: f64,
    pub rx_kbps: f64,
}

/// `YYYY-MM-DDTHH:MM:SS` for a UTC second count (proleptic Gregorian, days from
/// the Unix epoch; Howard Hinnant's civil-from-days).
pub fn timestamp(utc_seconds: i64) -> String {
    let days = utc_seconds.div_euclid(86_400);
    let seconds = utc_seconds.rem_euclid(86_400);
    let (year, month, day) = civil_from_days(days);
    format!(
        "{year:04}-{month:02}-{day:02}T{:02}:{:02}:{:02}",
        seconds / 3600,
        seconds / 60 % 60,
        seconds % 60
    )
}

fn civil_from_days(days: i64) -> (i64, u32, u32) {
    let z = days + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z.rem_euclid(146_097);
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let y = yoe + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let m = if mp < 10 { mp + 3 } else { mp - 9 } as u32;
    (if m <= 2 { y + 1 } else { y }, m, d)
}

/// One CSV line (no trailing newline; the caller owns the line ending).
pub fn line(row: &Row) -> String {
    let zone = match row.offset_seconds {
        None => "Z".to_owned(),
        Some(offset) => {
            let sign = if offset < 0 { '-' } else { '+' };
            let minutes = offset.unsigned_abs() / 60;
            format!("{sign}{:02}:{:02}", minutes / 60, minutes % 60)
        }
    };
    format!(
        "{}{zone},{},{},{},{},{},{},{},{},{}",
        timestamp(row.utc_seconds),
        row.peers,
        n(row.proc_cpu_pct, 1, false),
        n(row.main_thread_cpu_pct, 1, false),
        row.threads,
        n(row.rss_mb, 1, false),
        row.tx_bytes,
        row.rx_bytes,
        n(row.tx_kbps, 1, false),
        n(row.rx_kbps, 1, false)
    )
}
