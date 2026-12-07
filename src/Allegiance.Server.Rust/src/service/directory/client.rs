//! Lobby directory client — port of the listing half of `LobbyHeartbeat.cs`
//! (register/refresh/delete, payload, publication coalesce window, 409
//! re-register, shutdown delete) with the retry cadence driven by an injected
//! millisecond clock, plus the register payload contract the directory validates
//! (`LobbyEndpoints.cs:22-85`, `ServerRegistry.cs:103-240`).
//!
//! Native rules reproduced: the ten-second lobby coalesce window and the
//! publish-on-dirty rule (`FedSrv/fsmission.cpp:21,5606-5621`), the per-mission
//! player/slot/capacity payload (`FedSrv/fsmission.cpp:3983-4096`), the lobby's
//! exact protocol-version gate (`lobby/server.cpp:93,141-151`) and the
//! approved-server/roll-call identity rules are the lobby's own
//! (`lobby/lobbyapp.cpp:426-446`). Enrollment, device grants and trust are
//! RS-H33 and are not part of this module: the identity members ride the payload
//! only as caller-supplied optional facts.

use super::json;
use std::io::{Read, Write};
use std::net::{TcpStream, ToSocketAddrs};
use std::time::Duration;

/// `LobbyRegisterRequest` / `LobbyHeartbeat` constants.
pub const DIRTY_INTERVAL_MS: i64 = 10_000;
pub const DEFAULT_INTERVAL_SECONDS: i64 = 25;
/// `LobbyGameParams.UnlimitedLives` (`igc.h:1007`).
pub const UNLIMITED_LIVES: i32 = 0x7fff;

/// The static lobby block (`LobbyConfig`).
#[derive(Clone, Debug, Default)]
pub struct Settings {
    pub url: String,
    pub display_name: String,
    pub public_address: String,
    pub heartbeat_interval_seconds: i32,
    pub publish_player_names: bool,
    pub minimum_client_version: Option<String>,
    pub location: String,
}

/// The resolved per-server payload facts (`Server.Lifecycle.cs:320-377`).
#[derive(Clone, Debug, Default)]
pub struct Payload {
    pub mission_name: String,
    pub core_file: String,
    pub version: String,
    pub port: i32,
    pub players: Option<Vec<String>>,
    pub game: Option<GameParams>,
    pub missions: Option<Vec<MissionListing>>,
    pub udp_port: Option<i32>,
    pub web_socket_url: Option<String>,
    pub accepts_guests: bool,
    pub max_games: i32,
    pub identity_server_id: Option<String>,
    pub identity_server_secret: Option<String>,
}

/// `LobbyGameParams` — every published mission setting, in wire order.
#[derive(Clone, Debug, PartialEq)]
pub struct GameParams {
    pub allow_developments: bool,
    pub lives: i32,
    pub scores_count: bool,
    pub object_model_created: bool,
    pub in_progress: bool,
    pub goal_conquest: bool,
    pub goal_deathmatch: bool,
    pub goal_prosperity: bool,
    pub goal_countdown: bool,
    pub goal_artifacts: bool,
    pub goal_flags: bool,
    pub goal_territory: bool,
    pub min_rank: i16,
    pub max_rank: i16,
    pub allow_friendly_fire: bool,
    pub allow_allied_viz: bool,
    pub num_players: i32,
    pub num_noat_players: i32,
    pub teams: i16,
    pub max_players_per_game: i32,
    pub min_players_per_team: i16,
    pub max_players_per_team: i16,
    pub start_time_offset_ms: u32,
    pub countdown_started: bool,
    pub squad_game: bool,
    pub eject_pods: bool,
    pub invulnerable_stations: bool,
    pub any_slots_available: bool,
    pub guaranteed_slots_available: bool,
    pub squad_ids: Option<Vec<String>>,
}

impl Default for GameParams {
    fn default() -> Self {
        // Native `MissionParams::Reset` shape (igc.h:1243-1310): developments on,
        // unlimited lives, scores count, conquest, rank window -1..1000, pods on.
        Self {
            allow_developments: true,
            lives: UNLIMITED_LIVES,
            scores_count: true,
            object_model_created: true,
            in_progress: false,
            goal_conquest: true,
            goal_deathmatch: false,
            goal_prosperity: false,
            goal_countdown: false,
            goal_artifacts: false,
            goal_flags: false,
            goal_territory: false,
            min_rank: -1,
            max_rank: 1000,
            allow_friendly_fire: false,
            allow_allied_viz: false,
            num_players: 0,
            num_noat_players: 0,
            teams: 0,
            max_players_per_game: 0,
            min_players_per_team: 0,
            max_players_per_team: 0,
            start_time_offset_ms: 0,
            countdown_started: false,
            squad_game: false,
            eject_pods: true,
            invulnerable_stations: false,
            any_slots_available: false,
            guaranteed_slots_available: false,
            squad_ids: None,
        }
    }
}

impl GameParams {
    /// `LobbyGameParams.LimitedLives` — `iLives != 0x7fff` (fsmission.cpp:4092).
    pub fn limited_lives(&self) -> bool {
        self.lives != UNLIMITED_LIVES
    }

    /// `LobbyGameParams.MSArena` — the arena bit (fsmission.cpp:4087).
    pub fn ms_arena(&self) -> bool {
        self.object_model_created
    }
}

/// One advertised game (`LobbyMissionListing`).
#[derive(Clone, Debug)]
pub struct MissionListing {
    pub cookie: u32,
    pub name: String,
    pub player_count: i32,
    pub game: GameParams,
    pub password_required: bool,
}

/// What one heartbeat cycle decided (the named failure classes).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Outcome {
    Skipped,
    Published,
    Rejected409,
    UnexpectedStatus,
    EmptyResponse,
    BadResponse,
    NetworkError,
    TimeoutError,
    DeleteNone,
    Deleted,
    DeleteError,
}

impl Outcome {
    pub fn as_str(self) -> &'static str {
        match self {
            Outcome::Skipped => "skipped",
            Outcome::Published => "published",
            Outcome::Rejected409 => "rejected-409",
            Outcome::UnexpectedStatus => "unexpected-status",
            Outcome::EmptyResponse => "empty-response",
            Outcome::BadResponse => "bad-response",
            Outcome::NetworkError => "network-error",
            Outcome::TimeoutError => "timeout-error",
            Outcome::DeleteNone => "delete-none",
            Outcome::Deleted => "deleted",
            Outcome::DeleteError => "delete-error",
        }
    }
}

/// The observable directory-facing state a differential compares.
#[derive(Clone, Debug, PartialEq)]
pub struct State {
    pub id: Option<String>,
    pub token: Option<String>,
    pub published_players: Option<i32>,
    pub last_attempt_ms: Option<i64>,
    pub published_dirty_version: Option<i64>,
    pub next_deadline_ms: Option<i64>,
}

/// A tiny HTTP transport (loopback/LAN plaintext) or a scripted one.
pub trait Transport {
    fn post_json(&mut self, path: &str, body: &[u8]) -> Result<Response, TransportError>;
    fn delete(&mut self, path: &str) -> Result<Response, TransportError>;
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Response {
    pub status: i32,
    pub body: Vec<u8>,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub enum TransportError {
    Network(String),
    Timeout(String),
}

/// The heartbeat client. All scheduling is `now_ms` input; nothing sleeps.
#[derive(Debug)]
pub struct Client<T: Transport> {
    pub settings: Settings,
    pub payload: Payload,
    transport: T,
    id: Option<String>,
    token: Option<String>,
    published_players: Option<i32>,
    published_dirty_version: Option<i64>,
    last_attempt_ms: Option<i64>,
    players: i32,
    dirty: Option<i64>,
    interval_seconds: i64,
    disposed: bool,
    pub log: Vec<String>,
    body: Vec<u8>,
}

impl<T: Transport> Client<T> {
    pub fn new(settings: Settings, payload: Payload, transport: T) -> Self {
        let interval_seconds = if settings.heartbeat_interval_seconds > 0 {
            settings.heartbeat_interval_seconds as i64
        } else {
            DEFAULT_INTERVAL_SECONDS
        };
        Self {
            settings,
            payload,
            transport,
            id: None,
            token: None,
            published_players: None,
            published_dirty_version: None,
            last_attempt_ms: None,
            players: 0,
            dirty: None,
            interval_seconds,
            disposed: false,
            log: Vec::new(),
            body: Vec::with_capacity(2048),
        }
    }

    pub fn set_players(&mut self, players: i32) {
        self.players = players;
    }

    pub fn set_dirty(&mut self, dirty: Option<i64>) {
        self.dirty = dirty;
    }

    pub fn transport(&self) -> &T {
        &self.transport
    }

    /// Mutable access for the scripted-transport harness (queue a canned reply,
    /// drain the recorded requests).
    pub fn transport_mut(&mut self) -> &mut T {
        &mut self.transport
    }

    fn is_dirty(&self) -> bool {
        matches!(self.dirty, Some(version) if Some(version) != self.published_dirty_version)
    }

    /// The instant the next publish could plausibly be due (the coalesce window
    /// is the floor; an unchanged listing waits for the lease interval).
    pub fn next_deadline_ms(&self) -> Option<i64> {
        let attempt = self.last_attempt_ms?;
        let unchanged = !self.is_dirty()
            && self.token.is_some()
            && self.published_players == Some(self.players);
        let due = if unchanged {
            (self.interval_seconds * 1000).max(DIRTY_INTERVAL_MS)
        } else {
            DIRTY_INTERVAL_MS
        };
        Some(attempt + due)
    }

    pub fn state(&self) -> State {
        State {
            id: self.id.clone(),
            token: self.token.clone(),
            published_players: self.published_players,
            last_attempt_ms: self.last_attempt_ms,
            published_dirty_version: self.published_dirty_version,
            next_deadline_ms: self.next_deadline_ms(),
        }
    }

    /// One heartbeat cycle (`LobbyHeartbeat.PumpAsync`, listing half).
    pub fn tick(&mut self, now_ms: i64, periodic: bool) -> Outcome {
        if self.disposed {
            return Outcome::Skipped;
        }
        if periodic && let Some(previous) = self.last_attempt_ms {
            let elapsed = now_ms - previous;
            // Nothing publishes inside the ten-second coalesce window; the dirty
            // flag simply stays set for the next tick.
            if elapsed < DIRTY_INTERVAL_MS {
                return Outcome::Skipped;
            }
            if !self.is_dirty()
                && self.token.is_some()
                && self.published_players == Some(self.players)
                && elapsed < self.interval_seconds * 1000
            {
                return Outcome::Skipped;
            }
        }
        self.last_attempt_ms = Some(now_ms);
        let player_count = self.players;
        let dirty = self.dirty;
        let token = self.token.clone();
        write_register_body(
            &mut self.body,
            &self.settings,
            &self.payload,
            token.as_deref(),
            player_count,
        );
        let response = match self
            .transport
            .post_json("/api/servers/register", &self.body)
        {
            Ok(response) => response,
            Err(TransportError::Timeout(detail)) => {
                self.log.push(format!("[lobby] heartbeat failed: {detail}"));
                return Outcome::TimeoutError;
            }
            Err(TransportError::Network(detail)) => {
                self.log.push(format!("[lobby] heartbeat failed: {detail}"));
                return Outcome::NetworkError;
            }
        };
        if (200..300).contains(&response.status) {
            match parse_register_response(&response.body) {
                Some(RegisterResponse::Null) => {
                    self.log
                        .push("[lobby] heartbeat: empty register response".to_owned());
                    Outcome::EmptyResponse
                }
                None => {
                    self.log.push(
                        "[lobby] heartbeat: bad register response: the JSON value could not \
                         be converted to LobbyRegisterResponse"
                            .to_owned(),
                    );
                    Outcome::BadResponse
                }
                Some(RegisterResponse::Fields { id, token }) => {
                    self.id = Some(id.clone());
                    self.token = Some(token);
                    self.published_players = Some(player_count);
                    if dirty.is_some() {
                        self.published_dirty_version = dirty;
                    }
                    self.log.push(format!(
                        "[lobby] heartbeat ok -> {id}, {player_count} player(s)"
                    ));
                    Outcome::Published
                }
            }
        } else if response.status == 409 {
            self.log.push(
                "[lobby] heartbeat rejected (409) — dropping token, re-registering next tick"
                    .to_owned(),
            );
            self.token = None;
            self.id = None;
            Outcome::Rejected409
        } else {
            self.log.push(format!(
                "[lobby] heartbeat unexpected status {}",
                response.status
            ));
            Outcome::UnexpectedStatus
        }
    }

    /// One best-effort deregistration (`LobbyHeartbeat.Dispose`): the ownership
    /// token in the query string, bounded wait, no retry — a listing that was not
    /// removed expires on the directory's sweep.
    pub fn shutdown(&mut self) -> Outcome {
        if self.disposed {
            // C# Dispose is idempotent: a second call makes no request.
            return Outcome::DeleteNone;
        }
        self.disposed = true;
        let (Some(id), Some(token)) = (self.id.clone(), self.token.clone()) else {
            // C# makes no call (and logs nothing) without an id/token pair.
            return Outcome::DeleteNone;
        };
        let path = format!(
            "/api/servers/{}?token={}",
            escape_uri(&id),
            escape_uri(&token)
        );
        // `DeleteAsync(path).Wait(5 s)` completes for any HTTP status (404 and
        // 204 alike) and throws for a transport failure or its own request
        // timeout, so both error classes share the C# catch path. The
        // "not answered within 5 s" branch is only reachable when the task
        // outlives the wait, which the same 5 s request timeout pre-empts.
        match self.transport.delete(&path) {
            Ok(_) => Outcome::Deleted,
            Err(TransportError::Timeout(detail)) | Err(TransportError::Network(detail)) => {
                self.log
                    .push(format!("[lobby] deregister failed: {detail}"));
                Outcome::DeleteError
            }
        }
    }
}

/// Write the register body exactly as the source-generated C# contract does
/// (camelCase, declaration order, `null` for the non-ignored optional members,
/// and the two derived game members last).
pub fn write_register_body(
    out: &mut Vec<u8>,
    settings: &Settings,
    payload: &Payload,
    token: Option<&str>,
    player_count: i32,
) {
    out.clear();
    out.push(b'{');
    json::write_field(out, "name", &settings.display_name);
    out.push(b',');
    json::write_field(out, "address", &settings.public_address);
    out.push(b',');
    json::write_key(out, "port");
    json::write_i64(out, payload.port as i64);
    out.push(b',');
    json::write_key(out, "playerCount");
    json::write_i64(out, player_count as i64);
    out.push(b',');
    json::write_key(out, "maxPlayers");
    let max_players = match &payload.missions {
        Some(missions) => missions.iter().map(|m| m.game.max_players_per_game).sum(),
        None => payload.game.as_ref().map_or(0, |g| g.max_players_per_game),
    };
    json::write_i64(out, max_players as i64);
    out.push(b',');
    json::write_field(out, "missionName", &payload.mission_name);
    out.push(b',');
    json::write_field(out, "coreFile", &payload.core_file);
    out.push(b',');
    json::write_field(out, "version", &payload.version);
    out.push(b',');
    json::write_key(out, "players");
    match (&payload.players, settings.publish_player_names) {
        (players, true) => {
            out.push(b'[');
            for (index, name) in players.iter().flatten().enumerate() {
                if index > 0 {
                    out.push(b',');
                }
                json::write_string(out, name);
            }
            out.push(b']');
        }
        _ => json::write_null(out),
    }
    out.push(b',');
    json::write_key(out, "publishPlayers");
    json::write_bool(out, settings.publish_player_names);
    out.push(b',');
    json::write_key(out, "token");
    match token {
        Some(token) => json::write_string(out, token),
        None => json::write_null(out),
    }
    out.push(b',');
    json::write_key(out, "game");
    match &payload.game {
        Some(game) => write_game(out, game),
        None => json::write_null(out),
    }
    // Identity members are omitted while absent (WhenWritingNull); enrollment
    // and trust are RS-H33, so the listing half only carries caller facts.
    if let Some(id) = &payload.identity_server_id {
        out.push(b',');
        json::write_field(out, "identityServerId", id);
    }
    if let Some(secret) = &payload.identity_server_secret {
        out.push(b',');
        json::write_field(out, "identityServerSecret", secret);
    }
    out.push(b',');
    json::write_opt_string(
        out,
        "minClientVersion",
        settings.minimum_client_version.as_deref(),
    );
    // `Missions` is omitted while absent (WhenWritingNull), like the identity
    // members; an empty list is still written as `[]`.
    if let Some(missions) = &payload.missions {
        out.push(b',');
        json::write_key(out, "missions");
        {
            out.push(b'[');
            for (index, mission) in missions.iter().enumerate() {
                if index > 0 {
                    out.push(b',');
                }
                out.push(b'{');
                json::write_key(out, "cookie");
                json::write_u64(out, mission.cookie as u64);
                out.push(b',');
                json::write_field(out, "name", &mission.name);
                out.push(b',');
                json::write_key(out, "playerCount");
                json::write_i64(out, mission.player_count as i64);
                out.push(b',');
                json::write_key(out, "game");
                write_game(out, &mission.game);
                out.push(b',');
                json::write_key(out, "passwordRequired");
                json::write_bool(out, mission.password_required);
                out.push(b'}');
            }
            out.push(b']');
        }
    }
    out.push(b',');
    json::write_key(out, "currentGames");
    json::write_i64(out, payload.missions.as_ref().map_or(0, |m| m.len()) as i64);
    out.push(b',');
    json::write_key(out, "maxGames");
    json::write_i64(out, payload.max_games as i64);
    out.push(b',');
    json::write_field(out, "location", &settings.location);
    out.push(b',');
    json::write_key(out, "lobbyProtocolVersion");
    json::write_i64(out, 1);
    if let Some(port) = payload.udp_port {
        out.push(b',');
        json::write_key(out, "udpPort");
        json::write_i64(out, port as i64);
    }
    // `PasswordRequired` is derived from the advertised missions, exactly like
    // the C# constructor expression (`missions?.Any(m => m.PasswordRequired)`).
    let password_required = payload
        .missions
        .as_ref()
        .is_some_and(|missions| missions.iter().any(|mission| mission.password_required));
    if password_required {
        out.push(b',');
        json::write_key(out, "passwordRequired");
        json::write_bool(out, true);
    }
    if let Some(route) = &payload.web_socket_url {
        out.push(b',');
        json::write_field(out, "webSocketUrl", route);
    }
    if payload.accepts_guests {
        out.push(b',');
        json::write_key(out, "acceptsGuests");
        json::write_bool(out, true);
    }
    out.push(b'}');
}

fn write_game(out: &mut Vec<u8>, game: &GameParams) {
    out.push(b'{');
    json::write_key(out, "allowDevelopments");
    json::write_bool(out, game.allow_developments);
    out.push(b',');
    json::write_key(out, "lives");
    json::write_i64(out, game.lives as i64);
    out.push(b',');
    json::write_key(out, "scoresCount");
    json::write_bool(out, game.scores_count);
    out.push(b',');
    json::write_key(out, "objectModelCreated");
    json::write_bool(out, game.object_model_created);
    out.push(b',');
    for (key, value) in [
        ("inProgress", game.in_progress),
        ("goalConquest", game.goal_conquest),
        ("goalDeathmatch", game.goal_deathmatch),
        ("goalProsperity", game.goal_prosperity),
        ("goalCountdown", game.goal_countdown),
        ("goalArtifacts", game.goal_artifacts),
        ("goalFlags", game.goal_flags),
        ("goalTerritory", game.goal_territory),
    ] {
        json::write_key(out, key);
        json::write_bool(out, value);
        out.push(b',');
    }
    json::write_key(out, "minRank");
    json::write_i64(out, game.min_rank as i64);
    out.push(b',');
    json::write_key(out, "maxRank");
    json::write_i64(out, game.max_rank as i64);
    out.push(b',');
    for (key, value) in [
        ("allowFriendlyFire", game.allow_friendly_fire),
        ("allowAlliedViz", game.allow_allied_viz),
    ] {
        json::write_key(out, key);
        json::write_bool(out, value);
        out.push(b',');
    }
    json::write_key(out, "numPlayers");
    json::write_i64(out, game.num_players as i64);
    out.push(b',');
    json::write_key(out, "numNoatPlayers");
    json::write_i64(out, game.num_noat_players as i64);
    out.push(b',');
    json::write_key(out, "teams");
    json::write_i64(out, game.teams as i64);
    out.push(b',');
    json::write_key(out, "maxPlayersPerGame");
    json::write_i64(out, game.max_players_per_game as i64);
    out.push(b',');
    json::write_key(out, "minPlayersPerTeam");
    json::write_i64(out, game.min_players_per_team as i64);
    out.push(b',');
    json::write_key(out, "maxPlayersPerTeam");
    json::write_i64(out, game.max_players_per_team as i64);
    out.push(b',');
    json::write_key(out, "startTimeOffsetMs");
    json::write_u64(out, game.start_time_offset_ms as u64);
    out.push(b',');
    for (key, value) in [
        ("countdownStarted", game.countdown_started),
        ("squadGame", game.squad_game),
        ("ejectPods", game.eject_pods),
        ("invulnerableStations", game.invulnerable_stations),
        ("anySlotsAvailable", game.any_slots_available),
        ("guaranteedSlotsAvailable", game.guaranteed_slots_available),
    ] {
        json::write_key(out, key);
        json::write_bool(out, value);
        out.push(b',');
    }
    json::write_key(out, "squadIds");
    match &game.squad_ids {
        Some(ids) => {
            out.push(b'[');
            for (index, id) in ids.iter().enumerate() {
                if index > 0 {
                    out.push(b',');
                }
                json::write_string(out, id);
            }
            out.push(b']');
        }
        None => json::write_null(out),
    }
    out.push(b',');
    json::write_key(out, "limitedLives");
    json::write_bool(out, game.limited_lives());
    out.push(b',');
    json::write_key(out, "msArena");
    json::write_bool(out, game.ms_arena());
    out.push(b'}');
}

/// One parsed register response.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum RegisterResponse {
    /// The literal `null` body the C# reader maps to "empty register response".
    Null,
    /// The id/token pair the directory issued.
    Fields { id: String, token: String },
}

/// Parse `LobbyRegisterResponse` (`{"id":..,"token":..}`); `None` is the
/// unparseable body the C# reader reports as a bad register response.
pub fn parse_register_response(body: &[u8]) -> Option<RegisterResponse> {
    std::str::from_utf8(body).ok()?;
    let trimmed = body.trim_ascii();
    if trimmed.is_empty() {
        return None;
    }
    if trimmed == b"null" {
        return Some(RegisterResponse::Null);
    }
    let mut scanner = json::Scanner::new(body);
    scanner.begin_object()?;
    let mut id: Option<String> = None;
    let mut token: Option<String> = None;
    while let Some(Some(member)) = scanner.next_member() {
        if member.is(body, "id") {
            let span = scanner.expect_string()?;
            id = Some(decode_string(&body[span.0..span.1]));
        } else if member.is(body, "token") {
            let span = scanner.expect_string()?;
            token = Some(decode_string(&body[span.0..span.1]));
        } else {
            scanner.skip_value()?;
        }
        if !scanner.end_member()? {
            break;
        }
    }
    scanner.end_document()?;
    let (id, token) = (id?, token?);
    Some(RegisterResponse::Fields { id, token })
}

fn decode_string(raw: &[u8]) -> String {
    json::decode_string(raw)
}

/// `Uri.EscapeDataString`: RFC 3986 unreserved characters stay, everything else
/// is percent-encoded from its UTF-8 bytes with uppercase hex.
pub fn escape_uri(input: &str) -> String {
    const HEX: &[u8; 16] = b"0123456789ABCDEF";
    let mut out = String::with_capacity(input.len());
    for byte in input.bytes() {
        if byte.is_ascii_alphanumeric() || matches!(byte, b'-' | b'_' | b'.' | b'~') {
            out.push(byte as char);
        } else {
            out.push('%');
            out.push(HEX[(byte >> 4) as usize] as char);
            out.push(HEX[(byte & 0xF) as usize] as char);
        }
    }
    out
}

/// Plaintext HTTP/1.1 transport for the genuine-lobby proof (loopback/LAN). One
/// connection per call, short timeouts, `Content-Length` and chunked bodies.
#[derive(Clone, Debug)]
pub struct HttpTransport {
    host: String,
    port: u16,
    prefix: String,
    timeout: Duration,
}

impl HttpTransport {
    pub fn new(url: &str, timeout: Duration) -> Result<Self, TransportError> {
        let rest = url.strip_prefix("http://").ok_or_else(|| {
            TransportError::Network("lobby url must be http://host[:port]/".into())
        })?;
        let (authority, prefix) = match rest.find('/') {
            Some(index) => (&rest[..index], &rest[index..]),
            None => (rest, "/"),
        };
        let (host, port) = match authority.rsplit_once(':') {
            Some((host, port)) => (
                host.to_owned(),
                port.parse().map_err(|_| {
                    TransportError::Network("lobby url port is not a number".into())
                })?,
            ),
            None => (authority.to_owned(), 80),
        };
        Ok(Self {
            host,
            port,
            prefix: prefix.trim_end_matches('/').to_owned(),
            timeout,
        })
    }

    fn exchange(
        &self,
        method: &str,
        path: &str,
        content_type: Option<&str>,
        body: &[u8],
    ) -> Result<Response, TransportError> {
        let address = (self.host.as_str(), self.port)
            .to_socket_addrs()
            .map_err(|error| TransportError::Network(error.to_string()))?
            .next()
            .ok_or_else(|| TransportError::Network("lobby address did not resolve".into()))?;
        let mut stream = TcpStream::connect_timeout(&address, self.timeout)
            .map_err(|error| map_io(error, "connect"))?;
        stream
            .set_read_timeout(Some(self.timeout))
            .map_err(|error| map_io(error, "read timeout"))?;
        stream
            .set_write_timeout(Some(self.timeout))
            .map_err(|error| map_io(error, "write timeout"))?;
        let mut request = format!(
            "{method} {}{path} HTTP/1.1\r\nHost: {}:{}\r\nConnection: close\r\nContent-Length: {}\r\n",
            self.prefix,
            self.host,
            self.port,
            body.len()
        );
        if let Some(content_type) = content_type {
            request.push_str(&format!("Content-Type: {content_type}\r\n"));
        }
        request.push_str("\r\n");
        stream
            .write_all(request.as_bytes())
            .map_err(|error| map_io(error, "write"))?;
        stream
            .write_all(body)
            .map_err(|error| map_io(error, "write"))?;
        stream.flush().map_err(|error| map_io(error, "flush"))?;

        let mut raw = Vec::new();
        let mut chunk = [0u8; 4096];
        let mut header_end = None;
        let mut expected: Option<usize> = None;
        let mut chunked = false;
        loop {
            let read = match stream.read(&mut chunk) {
                Ok(read) => read,
                Err(error) => return Err(map_io(error, "read")),
            };
            if read == 0 {
                break;
            }
            raw.extend_from_slice(&chunk[..read]);
            if header_end.is_none() {
                header_end = find_header_end(&raw);
                if let Some(end) = header_end {
                    let head = String::from_utf8_lossy(&raw[..end]).to_lowercase();
                    expected = content_length(&head);
                    chunked = head.contains("transfer-encoding: chunked");
                }
            }
            if let (Some(end), Some(length)) = (header_end, expected)
                && raw.len() >= end + 4 + length
            {
                break;
            }
        }
        let end = header_end.ok_or_else(|| TransportError::Network("no HTTP header".into()))?;
        let status = status_code(&raw[..end])
            .ok_or_else(|| TransportError::Network("bad HTTP status line".into()))?;
        let mut payload = raw[end + 4..].to_vec();
        if chunked {
            payload = decode_chunked(&payload);
        }
        Ok(Response {
            status,
            body: payload,
        })
    }
}

impl Transport for HttpTransport {
    fn post_json(&mut self, path: &str, body: &[u8]) -> Result<Response, TransportError> {
        self.exchange("POST", path, Some("application/json; charset=utf-8"), body)
    }

    fn delete(&mut self, path: &str) -> Result<Response, TransportError> {
        self.exchange("DELETE", path, None, &[])
    }
}

fn map_io(error: std::io::Error, what: &str) -> TransportError {
    match error.kind() {
        std::io::ErrorKind::WouldBlock | std::io::ErrorKind::TimedOut => {
            TransportError::Timeout(format!("The request timed out ({what})"))
        }
        _ => TransportError::Network(format!("{what}: {error}")),
    }
}

fn find_header_end(bytes: &[u8]) -> Option<usize> {
    bytes.windows(4).position(|window| window == b"\r\n\r\n")
}

fn status_code(head: &[u8]) -> Option<i32> {
    let text = std::str::from_utf8(head).ok()?;
    let line = text.lines().next()?;
    let mut parts = line.split(' ');
    if !parts.next()?.starts_with("HTTP/") {
        return None;
    }
    parts.next()?.parse().ok()
}

fn content_length(head: &str) -> Option<usize> {
    head.lines()
        .find_map(|line| line.strip_prefix("content-length:"))
        .and_then(|value| value.trim().parse().ok())
}

fn decode_chunked(bytes: &[u8]) -> Vec<u8> {
    let mut out = Vec::new();
    let mut rest = bytes;
    while let Some(end) = rest.windows(2).position(|window| window == b"\r\n") {
        let size_text = String::from_utf8_lossy(&rest[..end]);
        let size = usize::from_str_radix(size_text.split(';').next().unwrap_or("0").trim(), 16)
            .unwrap_or(0);
        rest = &rest[end + 2..];
        if size == 0 || rest.len() < size {
            break;
        }
        out.extend_from_slice(&rest[..size]);
        rest = rest.get(size + 2..).unwrap_or(&[]);
    }
    out
}
