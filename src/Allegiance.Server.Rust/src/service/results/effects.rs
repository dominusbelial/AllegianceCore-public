//! The lobby side-effect driver: one pump per injected-clock tick, issuing
//! exactly the requests `LobbyHeartbeat.PumpAsync` issues, in its order —
//! completed-game acknowledgements, the claim poll, then the listing
//! heartbeat (RS-H32's `service::directory::client`, composed over the owned
//! [`crate::service::http_client`]) — plus the fire-and-forget career report
//! (`ReportResultsAsync`, P808b) and the reserved-callsign refresh
//! (`RegisteredCallsignCache`, P808c, ported in RS-H33's `identity` module).
//!
//! Like C#, the driver owns **two** clients: the heartbeat's one client
//! (register, claim, ready and career results share one connection pool,
//! `LobbyHeartbeat._http`) and the callsign cache's own
//! (`RegisteredCallsignCache._http`).
//!
//! Rules and their C# sources (all C#-port design; the native origins are
//! `FedSrv/FedSrv.CPP:1045-1140` SetCharStats, `lobby/client.cpp:390-465`
//! CREATE_MISSION_REQ and `FedSrv/fsmission.cpp:2757-2915`
//! RecordGameResults/RecordTeamResults):
//!
//! - **ready acknowledgements** drain in order; a failure keeps the head of
//!   the queue for the next pump ("retry; don't lose an acknowledgement",
//!   `LobbyHeartbeat.cs:377-388`);
//! - the **claim poll** runs at most every five seconds
//!   (`LobbyHeartbeat.ClaimPollSeconds`), only while the capacity predicate
//!   says the server can host (P871b, native full test
//!   `WinTrek/CreateGameDialog.h:20`) and only with an id/token pair; it
//!   claims the FIRST `Queued` request for this server
//!   (`LobbyHeartbeat.cs:390-456`);
//! - the **career report** is a no-op without an enrollment (verified servers
//!   only, P808b) and injects the enrollment proof when the report has none
//!   (`LobbyHeartbeat.cs:502-517`);
//! - the **callsign cache** refreshes at most every 60 s and fails open
//!   (`RegisteredCallsignCache.cs`); RS-H33 owns its rules and is driven
//!   through the same owned client.
//!
//! Nothing sleeps; every schedule is `now_ms` input. Everything runs on the
//! driving (sim) thread, so the shared client is `Rc<RefCell<..>>` — the
//! C# async seams never overlap on one client either.

use super::report::MatchReport;
use crate::service::directory;
use crate::service::http_client::{self, Error as HttpError, Response};
use crate::service::identity;
use std::cell::RefCell;
use std::collections::VecDeque;
use std::rc::Rc;

/// The claim poll interval (`LobbyHeartbeat.ClaimPollSeconds`).
pub const CLAIM_POLL_MS: i64 = 5_000;

/// One claimed game request (`PlayerGameProvisioning.ClaimedGame`, the
/// lobby's `GameDto` subset).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ClaimedGame {
    pub id: String,
    pub server_id: String,
    pub core: String,
    pub map: String,
    pub game_name: String,
    pub params_wire: String,
    pub state: String,
}

/// A finished game awaiting its ready acknowledgement
/// (`LobbyHeartbeat.GameReadyRequest`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ReadyRequest {
    pub id: String,
    pub cookie: Option<u32>,
}

/// The shared owned client behind one C# `HttpClient` seam.
#[derive(Clone)]
struct Shared(Rc<RefCell<http_client::Client>>);

impl directory::client::Transport for Shared {
    fn post_json(
        &mut self,
        path: &str,
        body: &[u8],
    ) -> Result<directory::client::Response, directory::client::TransportError> {
        map(self.0.borrow_mut().post_json(path, body))
    }
    fn delete(
        &mut self,
        path: &str,
    ) -> Result<directory::client::Response, directory::client::TransportError> {
        map(self.0.borrow_mut().delete(path))
    }
}

impl identity::http::Transport for Shared {
    fn post_json(
        &mut self,
        path: &str,
        body: &[u8],
    ) -> Result<identity::http::Response, identity::http::TransportError> {
        map_identity(self.0.borrow_mut().post_json(path, body))
    }
    fn get(
        &mut self,
        path: &str,
    ) -> Result<identity::http::Response, identity::http::TransportError> {
        map_identity(self.0.borrow_mut().get(path))
    }
}

fn map(
    result: Result<Response, HttpError>,
) -> Result<directory::client::Response, directory::client::TransportError> {
    result
        .map(|response| directory::client::Response {
            status: response.status as i32,
            body: response.body,
        })
        .map_err(|error| match error.kind {
            http_client::ErrorKind_::Timeout => {
                directory::client::TransportError::Timeout(error.message)
            }
            _ => directory::client::TransportError::Network(error.message),
        })
}

fn map_identity(
    result: Result<Response, HttpError>,
) -> Result<identity::http::Response, identity::http::TransportError> {
    result
        .map(|response| identity::http::Response {
            status: response.status as i32,
            body: response.body,
        })
        .map_err(|error| match error.kind {
            http_client::ErrorKind_::Timeout => {
                identity::http::TransportError::Timeout(error.message)
            }
            _ => identity::http::TransportError::Network(error.message),
        })
}

/// What one pump decided (the differential's retry outcomes).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct PumpOutcome {
    pub directory: directory::client::Outcome,
    pub claims: ClaimsOutcome,
    pub ready: ReadyOutcome,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ClaimsOutcome {
    /// No capacity predicate, or no id/token pair yet.
    Disabled,
    NotDue,
    NoCapacity,
    NothingQueued,
    Refused(i32),
    Claimed,
    PollFailed,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ReadyOutcome {
    None,
    Sent,
    Retry,
}

/// The observable side-effect state.
#[derive(Clone, Debug, PartialEq)]
pub struct EffectsState {
    pub directory: directory::client::State,
    pub queued_ready: usize,
    pub claimed: usize,
    pub next_claim_poll_ms: i64,
}

/// The lobby side-effect driver.
pub struct Effects {
    directory: directory::client::Client<Shared>,
    /// The heartbeat client the claim/ready/result paths share.
    http: Shared,
    callsigns: identity::callsign::CallsignCache<Shared>,
    can_host: Option<bool>,
    next_claim_poll_ms: i64,
    ready_queue: VecDeque<ReadyRequest>,
    claimed: VecDeque<ClaimedGame>,
    server_id: Option<String>,
    server_secret: Option<String>,
    disposed: bool,
    /// The structured log lines, in issue order (the differential compares
    /// them alongside the request bytes).
    pub log: Vec<String>,
    /// Test seam (RS-H64 negative control): skip the claim poll's five-second
    /// backoff. Production never sets this.
    pub skip_claim_backoff: bool,
    /// Test seam (RS-H64 negative control): leak a private pilot field into
    /// the career-results body. Production never sets this.
    pub leak_private_field: bool,
}

impl Effects {
    /// Build the driver. `enrollment` is the verified-server proof
    /// (`ServerEnrollment`): `None` keeps the career report a no-op
    /// (`LobbyHeartbeat.cs:504`, P808b). `settings.publish_player_names`
    /// enforces the P761b privacy rule: the roster leaves the server ONLY on
    /// an explicit opt-in (`LobbyHeartbeat.cs:150-152`) — the payload's
    /// player list is dropped otherwise, whatever the caller supplied.
    pub fn new(
        settings: directory::client::Settings,
        mut payload: directory::client::Payload,
        limits: http_client::Limits,
        enrollment: Option<(String, String)>,
    ) -> Result<Self, HttpError> {
        if !settings.publish_player_names {
            payload.players = None;
        }
        // C#: the heartbeat carries its enrollment proof on every register
        // (`LobbyHeartbeat.cs:262-263`, P808b anti-abuse).
        if let Some((server_id, server_secret)) = &enrollment {
            payload.identity_server_id = Some(server_id.clone());
            payload.identity_server_secret = Some(server_secret.clone());
        }
        let callsign_url = settings.url.clone();
        let heartbeat = Shared(Rc::new(RefCell::new(http_client::Client::new(
            &settings.url,
            limits.clone(),
        )?)));
        let directory = directory::client::Client::new(settings, payload, heartbeat.clone());
        let callsigns = identity::callsign::CallsignCache::new(Shared(Rc::new(RefCell::new(
            http_client::Client::new(&callsign_url, limits)?,
        ))));
        Ok(Self {
            directory,
            http: heartbeat,
            callsigns,
            can_host: None,
            next_claim_poll_ms: 0,
            ready_queue: VecDeque::new(),
            claimed: VecDeque::new(),
            server_id: enrollment.as_ref().map(|(id, _)| id.clone()),
            server_secret: enrollment.as_ref().map(|(_, secret)| secret.clone()),
            disposed: false,
            log: Vec::new(),
            skip_claim_backoff: false,
            leak_private_field: false,
        })
    }

    /// The capacity predicate (P871b): `None` disables the claim path
    /// entirely (`LobbyHeartbeat.cs:87`).
    pub fn set_can_host(&mut self, can_host: Option<bool>) {
        self.can_host = can_host;
    }

    /// `CompleteGame` — queue a finished game's ready acknowledgement
    /// (`LobbyHeartbeat.cs:73`).
    pub fn complete_game(&mut self, id: &str, cookie: Option<u32>) {
        self.ready_queue.push_back(ReadyRequest {
            id: id.to_owned(),
            cookie,
        });
    }

    /// P871b — take one claimed game request (sim thread,
    /// `LobbyHeartbeat.cs:459`).
    pub fn take_claimed(&mut self) -> Option<ClaimedGame> {
        self.claimed.pop_front()
    }

    /// One pump: ready acknowledgements, the claim poll, then the listing
    /// heartbeat — `LobbyHeartbeat.PumpAsync`'s order
    /// (`LobbyHeartbeat.cs:212-224`).
    pub fn pump(&mut self, now_ms: i64) -> PumpOutcome {
        if self.disposed {
            return PumpOutcome {
                directory: directory::client::Outcome::Skipped,
                claims: ClaimsOutcome::Disabled,
                ready: ReadyOutcome::None,
            };
        }
        let ready = self.publish_completed();
        let claims = self.poll_claims(now_ms);
        let directory = self.directory.tick(now_ms, true);
        PumpOutcome {
            directory,
            claims,
            ready,
        }
    }

    /// `ReportResultsAsync` (P808b): fire-and-forget POST of the finished
    /// match's results; a no-op without an enrollment; injects the
    /// enrollment proof when the report carries none.
    pub fn report_results(&mut self, report: &mut MatchReport) {
        if self.disposed {
            return;
        }
        let (Some(server_id), Some(server_secret)) =
            (self.server_id.clone(), self.server_secret.clone())
        else {
            return; // verified servers only
        };
        if report.server_id.is_none() {
            report.server_id = Some(server_id);
            report.server_secret = Some(server_secret);
        }
        let mut body = Vec::with_capacity(2048);
        report.write_body(&mut body);
        if self.leak_private_field {
            // RS-H64 negative control: a private pilot field must never ride
            // the report (P761b/P808c privacy discipline).
            body.truncate(body.len() - 1);
            body.extend_from_slice(b",\"pilotPrivateEmail\":\"pilot@example.invalid\"}");
        }
        match self
            .http
            .0
            .borrow_mut()
            .post_json("/api/career/results", &body)
        {
            Ok(response) if (200..300).contains(&response.status) => {}
            Ok(response) => self
                .log
                .push(format!("[lobby] career report status {}", response.status)),
            Err(error) => self
                .log
                .push(format!("[lobby] career report failed: {}", error.message)),
        }
    }

    /// The callsign cache pump (P808c, RS-H33's rules over the owned client).
    pub fn pump_callsigns(&mut self, now_ms: i64) -> identity::callsign::Outcome {
        self.callsigns.pump(now_ms)
    }

    /// The normalized snapshot size (the differential's callsign observation).
    pub fn callsign_count(&self) -> usize {
        self.callsigns.state().snapshot.len()
    }

    /// Whether a name is registered (fail-open, P808c).
    pub fn callsign_contains(&self, name: &str) -> bool {
        self.callsigns.contains(name)
    }

    /// The clean-shutdown deregistration (`LobbyHeartbeat.Dispose`), through
    /// the directory plane.
    pub fn shutdown(&mut self) -> directory::client::Outcome {
        self.disposed = true;
        self.directory.shutdown()
    }

    /// The observable state the differential compares.
    pub fn state(&self) -> EffectsState {
        let directory = self.directory.state();
        EffectsState {
            directory,
            queued_ready: self.ready_queue.len(),
            claimed: self.claimed.len(),
            next_claim_poll_ms: self.next_claim_poll_ms,
        }
    }

    fn publish_completed(&mut self) -> ReadyOutcome {
        let state = self.directory.state();
        if state.id.is_none() || state.token.is_none() {
            return ReadyOutcome::None;
        }
        let mut sent = false;
        while let Some(game) = self.ready_queue.front() {
            let state = self.directory.state();
            let (Some(id), Some(token)) = (state.id, state.token) else {
                break;
            };
            let mut body = Vec::with_capacity(128);
            body.push(b'{');
            directory::json::write_key(&mut body, "serverId");
            directory::json::write_string(&mut body, &id);
            body.push(b',');
            directory::json::write_key(&mut body, "token");
            directory::json::write_string(&mut body, &token);
            body.push(b',');
            directory::json::write_key(&mut body, "cookie");
            match game.cookie {
                Some(cookie) => directory::json::write_u64(&mut body, cookie as u64),
                None => directory::json::write_null(&mut body),
            }
            body.push(b'}');
            let path = format!("/api/games/{}/ready", game.id);
            match self.http.0.borrow_mut().post_json(&path, &body) {
                Ok(response) if (200..300).contains(&response.status) => {
                    self.ready_queue.pop_front();
                    sent = true;
                }
                // Retry; don't lose an acknowledgement.
                Ok(_) | Err(_) => {
                    return if sent {
                        ReadyOutcome::Sent
                    } else {
                        ReadyOutcome::Retry
                    };
                }
            }
        }
        if sent {
            ReadyOutcome::Sent
        } else if self.ready_queue.is_empty() {
            ReadyOutcome::None
        } else {
            ReadyOutcome::Retry
        }
    }

    fn poll_claims(&mut self, now_ms: i64) -> ClaimsOutcome {
        let Some(can_host) = self.can_host else {
            return ClaimsOutcome::Disabled; // null disables the claim path
        };
        let state = self.directory.state();
        let (Some(id), Some(token)) = (state.id, state.token) else {
            return ClaimsOutcome::Disabled;
        };
        if now_ms < self.next_claim_poll_ms && !self.skip_claim_backoff {
            return ClaimsOutcome::NotDue;
        }
        self.next_claim_poll_ms = now_ms + CLAIM_POLL_MS;
        if !can_host {
            return ClaimsOutcome::NoCapacity;
        }
        let games = match self.http.0.borrow_mut().get("/api/games") {
            Ok(response) if (200..300).contains(&response.status) => response.body,
            Ok(response) => {
                self.log
                    .push(format!("[provision] claim poll status {}", response.status));
                return ClaimsOutcome::PollFailed;
            }
            Err(error) => {
                self.log.push(format!(
                    "[provision] game-request poll failed: {}",
                    error.message
                ));
                return ClaimsOutcome::PollFailed;
            }
        };
        let Some(requests) = read_games(&games) else {
            return ClaimsOutcome::NothingQueued;
        };
        let Some(mine) = requests.iter().find(|request| {
            request.state.eq_ignore_ascii_case("Queued") && request.server_id == id
        }) else {
            return ClaimsOutcome::NothingQueued;
        };
        let mut body = Vec::with_capacity(128);
        body.push(b'{');
        directory::json::write_key(&mut body, "serverId");
        directory::json::write_string(&mut body, &id);
        body.push(b',');
        directory::json::write_key(&mut body, "token");
        directory::json::write_string(&mut body, &token);
        body.push(b'}');
        let path = format!("/api/games/{}/claim", mine.id);
        match self.http.0.borrow_mut().post_json(&path, &body) {
            Ok(response) if (200..300).contains(&response.status) => {
                // C#: `ReadGames($"[{claimed}]")?.FirstOrDefault() ?? mine`.
                let wrapped = format!("[{}]", String::from_utf8_lossy(&response.body));
                let claimed = read_games(wrapped.as_bytes())
                    .and_then(|games| games.into_iter().next())
                    .unwrap_or_else(|| mine.clone());
                self.log.push(format!(
                    "[provision] claimed game request {} '{}' (map {}) — handing it to the \
                     simulation thread",
                    mine.id, mine.game_name, mine.map
                ));
                self.claimed.push_back(claimed);
                ClaimsOutcome::Claimed
            }
            Ok(response) => {
                self.log.push(format!(
                    "[provision] claim of {} refused ({})",
                    mine.id, response.status
                ));
                ClaimsOutcome::Refused(response.status as i32)
            }
            Err(error) => {
                self.log.push(format!(
                    "[provision] game-request poll failed: {}",
                    error.message
                ));
                ClaimsOutcome::PollFailed
            }
        }
    }
}

/// Parse the lobby's live request array (case-insensitive keys, exactly the
/// C# `ServerJsonContext.Default.ClaimedGameArray` read; a malformed body is
/// `None`, which the poll treats as "nothing queued").
pub fn read_games(bytes: &[u8]) -> Option<Vec<ClaimedGame>> {
    let value: serde_json::Value = serde_json::from_slice(bytes).ok()?;
    let array = value.as_array()?;
    let mut games = Vec::with_capacity(array.len());
    for entry in array {
        let object = entry.as_object()?;
        let field = |name: &str| -> Option<String> {
            object
                .iter()
                .find(|(key, _)| key.eq_ignore_ascii_case(name))
                .and_then(|(_, value)| value.as_str())
                .map(str::to_owned)
        };
        games.push(ClaimedGame {
            id: field("id")?,
            server_id: field("serverId")?,
            core: field("core")?,
            map: field("map")?,
            game_name: field("gameName")?,
            params_wire: field("paramsWire")?,
            state: field("state")?,
        });
    }
    Some(games)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn read_games_is_case_insensitive_and_strict() {
        let games = read_games(
            b"[{\"id\":\"g1\",\"SERVERID\":\"srv\",\"core\":\"a.igc\",\"map\":\"m\",\
              \"gamename\":\"N\",\"paramswire\":\"\",\"state\":\"queued\"}]",
        )
        .unwrap();
        assert_eq!(games.len(), 1);
        assert_eq!(games[0].id, "g1");
        assert!(read_games(b"not json").is_none());
        assert!(read_games(b"{}").is_none());
    }
}
