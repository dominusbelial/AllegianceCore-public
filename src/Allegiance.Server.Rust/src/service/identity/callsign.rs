// The reserved-callsign cache — the port of `RegisteredCallsignCache.cs`
// (P808c): a short-TTL, fail-open cache of the lobby's registered
// (account-held) callsigns so an anonymous logon cannot take a registered
// player's name.
//
// Native classification: none — native's club database was local; the HTTP
// poll, the 60-second TTL, the fail-open rule and the shared skeleton key are
// C#-port policy. See `docs/parity/rs-h33-identity.csv`.

use super::http::{Transport, TransportError};
use super::token::callsign_skeleton;
use std::collections::BTreeSet;

/// `RegisteredCallsignCache.RefreshSeconds` (`RegisteredCallsignCache.cs:47`).
pub const REFRESH_INTERVAL_MS: i64 = 60_000;

/// The observable cache state the differential compares.
#[derive(Clone, Debug, PartialEq)]
pub struct State {
    /// The normalized skeleton set (sorted for the canonical dump).
    pub snapshot: Vec<String>,
    pub last_attempt_ms: Option<i64>,
}

/// What one pump cycle decided.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Outcome {
    /// Inside the 60-second window — no request.
    Skipped,
    /// The fetch returned the list; the snapshot was replaced.
    Refreshed,
    /// A non-2xx status — the last snapshot is kept (fail open).
    StatusKept,
    /// A transport/JSON failure — the last snapshot is kept (fail open).
    FetchFailed,
    /// The body was the literal `null` — nothing changed, nothing logged.
    NullBody,
}

impl Outcome {
    pub fn as_str(self) -> &'static str {
        match self {
            Outcome::Skipped => "skipped",
            Outcome::Refreshed => "refreshed",
            Outcome::StatusKept => "status-kept",
            Outcome::FetchFailed => "fetch-failed",
            Outcome::NullBody => "null-body",
        }
    }
}

/// The cache. `last_attempt_ms == None` models `default(DateTimeOffset)` —
/// the first pump always proceeds. Single-threaded: the C# `SemaphoreSlim`
/// re-entrancy guard and the atomic snapshot swap have no observable effect
/// inside one scripted replay.
#[derive(Debug)]
pub struct CallsignCache<T: Transport> {
    transport: T,
    normalized: BTreeSet<String>,
    last_attempt_ms: Option<i64>,
    pub log: Vec<String>,
}

impl<T: Transport> CallsignCache<T> {
    pub fn new(transport: T) -> Self {
        Self {
            transport,
            normalized: BTreeSet::new(),
            last_attempt_ms: None,
            log: Vec::new(),
        }
    }

    pub fn transport_mut(&mut self) -> &mut T {
        &mut self.transport
    }

    pub fn transport(&self) -> &T {
        &self.transport
    }

    pub fn state(&self) -> State {
        State {
            snapshot: self.normalized.iter().cloned().collect(),
            last_attempt_ms: self.last_attempt_ms,
        }
    }

    /// `RegisteredCallsignCache.Contains` (`:118`): the skeleton comparison;
    /// false when the cache is empty (fail open).
    pub fn contains(&self, name: &str) -> bool {
        !name.is_empty() && self.normalized.contains(&callsign_skeleton(name))
    }

    /// One `PumpAsync` cycle (`RegisteredCallsignCache.cs:66-105`).
    pub fn pump(&mut self, now_ms: i64) -> Outcome {
        // At least RefreshSeconds between attempts (a failed lobby is not
        // hammered). The first attempt (`default`) always proceeds.
        if let Some(last) = self.last_attempt_ms
            && now_ms - last < REFRESH_INTERVAL_MS
        {
            return Outcome::Skipped;
        }
        self.last_attempt_ms = Some(now_ms);
        let response = match self.transport.get("/api/identity/callsigns") {
            Ok(response) => response,
            Err(error) => {
                let detail = match error {
                    TransportError::Network(detail) | TransportError::Timeout(detail) => detail,
                };
                // The exception message is .NET-specific; the drivers
                // normalise it to `$detail` (RS-H32 pattern).
                let _ = detail;
                self.log.push(
                    "[identity] reserved-callsign fetch failed ($detail) — fail open, \
                     protecting last snapshot"
                        .to_owned(),
                );
                return Outcome::FetchFailed;
            }
        };
        if !(200..300).contains(&response.status) {
            self.log.push(format!(
                "[identity] reserved-callsign fetch status {} — keeping last snapshot",
                response.status
            ));
            return Outcome::StatusKept;
        }
        let names = match parse_string_array(&response.body) {
            Ok(names) => names,
            Err(()) => {
                self.log.push(
                    "[identity] reserved-callsign fetch failed ($detail) — fail open, \
                     protecting last snapshot"
                        .to_owned(),
                );
                return Outcome::FetchFailed;
            }
        };
        let Some(names) = names else {
            // `names is null` — silent return (`:96`).
            return Outcome::NullBody;
        };
        let count = names.len();
        // P1024 (R1 F9): the skeleton key, empty names dropped (`:103`).
        self.normalized = names
            .iter()
            .filter(|name| !name.is_empty())
            .map(|name| callsign_skeleton(name))
            .collect();
        self.log.push(format!(
            "[identity] reserved-callsign cache refreshed with {count} registered callsign(s)"
        ));
        Outcome::Refreshed
    }
}

/// `resp.Content.ReadFromJsonAsync(StringArray)`: a JSON array of strings;
/// the literal `null` binds null; anything else is the `JsonException` the
/// catch turns into the fail-open log.
fn parse_string_array(body: &[u8]) -> Result<Option<Vec<String>>, ()> {
    let value: serde_json::Value = serde_json::from_slice(body).map_err(|_| ())?;
    if value.is_null() {
        return Ok(None);
    }
    let array = value.as_array().ok_or(())?;
    let mut out = Vec::with_capacity(array.len());
    for member in array {
        match member {
            serde_json::Value::String(text) => out.push(text.clone()),
            _ => return Err(()),
        }
    }
    Ok(Some(out))
}
