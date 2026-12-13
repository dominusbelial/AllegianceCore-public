//! The LOGONREQ admission decision — `Server.Dispatch.cs:113-418` — plus the
//! ping echo (`:68-104`) and the leave / disconnect release
//! (`Server.Lifecycle.cs:2383-2560`, `:2331-2341`).
//!
//! Native order, as C# implements it: packet CRC → credential-guess gate →
//! name policy → one-logon-per-connection → mission lookup → identity bind →
//! file-set CRC → minimum client version → reserved callsign → USEAUTH
//! duplicate replacement → duplicate name → validated → ship-id reservation →
//! LOGONACK → STATIC_MAPINFO → mission password gate → SIDE_ROSTER. Every
//! refusal class C# can send is reproduced verbatim, including the priority
//! order of `failureReason` (`:315-320`).
//!
//! Classification (see `docs/parity/rs-h34-logon.csv` for the row per rule):
//!
//! * **native**: the version-match nack (`FedSrv.CPP:6076-6082`), the
//!   duplicate-name refusal and USEAUTH removal (`FedSrv.CPP:600-629`,
//!   `fsmission.cpp:1248-1276`), the mission password gate
//!   (`FedSrv.CPP:648-661`), one logon per connection
//!   (`FedSrv.CPP:4830-4832`), the PING echo (`FedSrv.CPP:4897-4911`), the
//!   graceful LOGOFF delete (`FedSrv.CPP:5787-5802`) and the disconnect
//!   `delete pfsPlayer` (`FedSrv.CPP:4549-4566`).
//! * **C#-port policy**: the name length/chars check (P654), the file-set CRC
//!   gate (P871), the client-version gate (P894), the reserved-callsign refusal
//!   (P808c), the credential-guess guard and its timers (P1022), the
//!   replacement-on-duplicate *port* policy (P864c — native USEAUTH removes the
//!   old player at `FedSrv.CPP:629`; requiring the SAME verified account first
//!   is the port's rule, the 2026-10-28 parity ruling), the ship-id
//!   reservation plus the pending side-select hold (P316/P281), the bounded
//!   idempotent re-ack (P963-02) and the 1 s ping reply throttle (P645).
//!
//! Nothing here allocates on the steady-state ping or re-ack drop path; the
//! logon path allocates exactly the frames it emits.

use crate::service::identity::bind::{
    Config as BindConfig, IdentityBinder, Verdict, identity_welcome,
};
use crate::service::identity::token::callsign_skeleton;
use crate::session::logon::guard::{Guard, Limits};
use crate::session::logon::ping::PingThrottle;
use crate::session::logon::policy::{self, VersionGate};
use crate::wire::frame;
use crate::wire::messages::Ping;
use crate::wire::messages_001_035::{Logoff, LogonAck};
use crate::wire::messages_036_069::DelPositionReq;
use crate::wire::messages_113_166::QuitMission;
use std::collections::{BTreeMap, BTreeSet};

/// `LogonRequest.MsgVer` (`MessageVersion.h:21`).
pub const MSG_VER: u16 = 216;

/// The three client message ids this module answers (`Messages.h`).
pub const LOGONREQ_FMID: u16 = 1;
pub const LOGOFF_FMID: u16 = 3;
pub const PING_FMID: u16 = 35;

/// The message ids the admission dump observes: LOGONACK(2), PLAYERINFO(10),
/// STATIC_MAP_INFO(11), PING echo(35), DELPOSITIONREQ(42), QUIT_MISSION(124)
/// and SIDE_ROSTER(211). Mission/broadcast traffic outside the admission path
/// is filtered out on both sides.
pub const OBSERVED_FRAME_IDS: &[u16] = &[2, 3, 11, 35, 42, 124, 211];

/// `DelPositionReqReason` values this path sends.
pub const DPR_NO_MISSION: i32 = 5;
pub const DPR_BAD_PASSWORD: i32 = 6;
pub const DPR_SERVER_PAUSED: i32 = 20;

/// `QuitSideReason` values this path sends.
pub const QSR_QUIT: i32 = 8;
pub const QSR_LINK_DEAD: i32 = 9;
pub const QSR_DUPLICATE_LOCAL_LOGON: i32 = 11;

/// The team-lobby side sentinel (`SIDE_TEAMLOBBY`, `igc.h:514`).
pub const SIDE_TEAM_LOBBY: i16 = -2;

/// One static-map catalog record (`StaticMapRecord`, `StaticMapInfo.cs:15`).
#[derive(Clone, Debug, Default, PartialEq)]
pub struct MapRecord {
    pub file_name: String,
    pub friendly_name: String,
    pub teams: i32,
}

/// One joinable side of a mission (`SideRoster.SideRecord`).
#[derive(Clone, Debug, PartialEq)]
pub struct Side {
    pub id: i16,
    pub civ_id: i16,
    pub name: String,
    /// The RGBA colour as the four raw `float` bit patterns
    /// (`BitConverter.SingleToUInt32Bits`).
    pub color_bits: [u32; 4],
}

/// The admission view of a mission (`ResolveJoinMission`, `JoinMission` and the
/// `BuildSideRoster` inputs). Sectors and ships themselves are other sessions'
/// scope.
#[derive(Clone, Debug, PartialEq)]
pub struct Mission {
    /// The lobby cookie the client sends in `dwCookie`; `u32::MAX` = "first".
    pub cookie: u32,
    /// `MissionStage.Over` → `DPR_ServerPaused` at the join.
    pub over: bool,
    /// `ParamsOf(mission).StrGamePassword`; empty = no password gate.
    pub password: String,
    pub sides: Vec<Side>,
    /// Squad games relay `SET_TEAM_INFO`; outside the admission observation set.
    pub squad_game: bool,
}

impl Mission {
    /// `SideRoster.Encode` (`SideRoster.cs:243-268`): 8-byte header then one
    /// 46-byte record per side (`i16` × 3, `char[24]`, 4 × raw float bits).
    fn roster(&self, counts: &BTreeMap<i16, i16>, lobby: i16) -> Vec<u8> {
        let mut out = vec![0u8; 8];
        let n = self.sides.len() as i16;
        out[2..4].copy_from_slice(&211u16.to_le_bytes());
        out[4..6].copy_from_slice(&n.to_le_bytes());
        out[6..8].copy_from_slice(&lobby.to_le_bytes());
        for side in &self.sides {
            let mut record = [0u8; 46];
            record[0..2].copy_from_slice(&side.id.to_le_bytes());
            record[2..4].copy_from_slice(&side.civ_id.to_le_bytes());
            let count = counts.get(&side.id).copied().unwrap_or(0);
            record[4..6].copy_from_slice(&count.to_le_bytes());
            write_latin1(&mut record[6..30], &side.name);
            for (index, bits) in side.color_bits.iter().enumerate() {
                record[30 + index * 4..34 + index * 4].copy_from_slice(&bits.to_le_bytes());
            }
            out.extend_from_slice(&record);
        }
        let length = out.len() as u16;
        out[0..2].copy_from_slice(&length.to_le_bytes());
        out
    }
}

/// The admission configuration (the subset of `ServerConfig` this path reads).
#[derive(Clone, Debug)]
pub struct Config {
    pub missions: Vec<Mission>,
    pub maps: Vec<MapRecord>,
    pub identity: BindConfig,
    pub limits: Limits,
    pub ping_interval_ms: i64,
    pub require_file_list: bool,
    pub expected_file_list_crc: Option<i32>,
    pub minimum_client_version: Option<String>,
    pub always_refuse_duplicate_logons: bool,
    /// The reserved-callsign keys (already skeletonised).
    pub reserved_callsigns: Vec<String>,
    /// `PendingSideSelect.ReackRetrySeconds` (sim seconds).
    pub reack_retry_seconds: f64,
    /// `transport.preLogonTimeoutSeconds * 1000`; 0 disables the deadline.
    pub pre_logon_timeout_ms: i64,
    /// The source-address key the guard counts under. The C# oracle injects the
    /// same value (`Server.TestPeerAddressOverride`), because a synthetic peer
    /// has no transport address.
    pub peer_address: String,
    /// Ship ids the map's own (NPC) ships already hold, so the allocator skips
    /// them exactly like C#'s `IsShipIdLive` scan of the mission sectors. The
    /// list is fixture data: the map is RS-H22/H23's.
    pub reserved_ship_ids: Vec<i16>,
}

impl Default for Config {
    fn default() -> Self {
        Self {
            missions: Vec::new(),
            maps: Vec::new(),
            identity: BindConfig::default(),
            limits: Limits::default(),
            ping_interval_ms: 1000,
            require_file_list: false,
            expected_file_list_crc: None,
            minimum_client_version: None,
            always_refuse_duplicate_logons: false,
            reserved_callsigns: Vec::new(),
            reack_retry_seconds: 1.0,
            pre_logon_timeout_ms: 60_000,
            peer_address: "127.0.0.1".to_owned(),
            reserved_ship_ids: Vec::new(),
        }
    }
}

/// A decoded LOGONREQ as the admission decision consumes it.
#[derive(Clone, Debug, Default)]
pub struct Request {
    pub peer: u32,
    pub character_name: Option<String>,
    pub zone_ticket: Option<Vec<u8>>,
    pub mission_password: Option<String>,
    pub crc_file_list: i32,
    pub client_version: Option<String>,
    pub time: u32,
    pub dw_cookie: u32,
    pub fedsrv_ver: u16,
}

impl Request {
    pub fn version_matches(&self) -> bool {
        self.fedsrv_ver == MSG_VER
    }
}

/// The decoded LOGONACK fields the dump reports.
#[derive(Clone, Debug, PartialEq)]
pub struct AckView {
    pub validated: bool,
    pub reason: String,
    pub time_server: u32,
    pub ship_id: i16,
    pub f_retry: bool,
    pub cookie: u8,
}

/// What the logon action did, named for the dump.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Action {
    /// A LOGONACK (validated or refused) was emitted.
    Acked,
    /// Dropped before any evaluation (back-off, illegal name, one-logon rule).
    Dropped,
    /// A duplicate inside the re-ack interval: no reply.
    ReackSuppressed,
    /// The pending peer's same LOGONACK was re-sent.
    Reacked,
}

/// The result of one LOGONREQ.
#[derive(Clone, Debug)]
pub struct LogonOutcome {
    pub action: Action,
    pub refusal: Option<String>,
    pub ack: Option<AckView>,
    pub ship_id: Option<i16>,
    /// Packed frames, in send order.
    pub frames: Vec<Vec<u8>>,
}

impl LogonOutcome {
    fn dropped(action: Action) -> Self {
        Self {
            action,
            refusal: None,
            ack: None,
            ship_id: None,
            frames: Vec::new(),
        }
    }
}

/// The result of one PING.
#[derive(Clone, Debug)]
pub struct PingOutcome {
    pub answered: bool,
    pub frames: Vec<Vec<u8>>,
}

/// A seated peer (the side-select result, supplied by the harness/scripts).
#[derive(Clone, Debug, PartialEq)]
pub struct Seated {
    pub name: String,
    pub account: Option<String>,
    pub ship_id: i16,
    pub mission_cookie: u32,
    pub side_id: i16,
}

#[derive(Clone, Debug)]
struct Pending {
    ship_id: i16,
    request: Request,
    mission_index: usize,
    connect_ms: i64,
    join_seq: u64,
    last_reack_ms: i64,
}

/// The observable per-peer state the admission dump reports.
#[derive(Clone, Debug, PartialEq)]
pub struct PeerSnapshot {
    pub pending: Option<PendingView>,
    pub seated: Option<Seated>,
    pub guard_connection_failures: u32,
    pub guard_locked_until: f64,
    pub guard_address_failures: u32,
    pub guard_lockouts: u32,
    pub ping_next_reply_ms: Option<i64>,
    pub pre_logon_deadline_ms: Option<i64>,
    pub identity_account: Option<String>,
    pub standalone_id: Option<i32>,
}

#[derive(Clone, Debug, PartialEq)]
pub struct PendingView {
    pub ship_id: i16,
    pub mission_cookie: u32,
    pub connect_ms: i64,
    pub last_reack_ms: i64,
    pub reack_deadline_ms: i64,
    pub join_seq: u64,
}

/// The session admission engine. Pure state plus an injected millisecond clock.
#[derive(Clone, Debug)]
pub struct Session {
    config: Config,
    binder: IdentityBinder,
    guard: Guard,
    ping: PingThrottle,
    seated: BTreeMap<u32, Seated>,
    pending: BTreeMap<u32, Pending>,
    pre_logon: BTreeMap<u32, i64>,
    standalone_names: BTreeMap<String, i32>,
    standalone_peers: BTreeMap<u32, i32>,
    next_standalone_id: i32,
    next_ship_id: i32,
    next_join_seq: u64,
    reserved: BTreeSet<String>,
}

impl Session {
    pub fn new(config: Config) -> Self {
        let reserved = config
            .reserved_callsigns
            .iter()
            .map(|name| callsign_skeleton(name))
            .collect();
        let binder = IdentityBinder {
            config: config.identity.clone(),
            ..IdentityBinder::default()
        };
        let guard = Guard::new(config.limits);
        let ping = PingThrottle::new(config.ping_interval_ms);
        Self {
            config,
            binder,
            guard,
            ping,
            seated: BTreeMap::new(),
            pending: BTreeMap::new(),
            pre_logon: BTreeMap::new(),
            standalone_names: BTreeMap::new(),
            standalone_peers: BTreeMap::new(),
            next_standalone_id: 0,
            next_ship_id: 8096,
            next_join_seq: 0,
            reserved,
        }
    }

    pub fn config(&self) -> &Config {
        &self.config
    }
    /// H69K publishes the first claimed mission's admission/catalog projection
    /// while retaining connection guards, identity replay history and ship IDs.
    pub fn claimed_config_mut(&mut self) -> &mut Config {
        &mut self.config
    }
    /// H52B replaces a seated ship without re-authenticating its connection.
    /// H69E updates this same H34 seat projection, preserving identity/guards.
    pub fn seated_projection_mut(&mut self, peer: u32) -> Option<&mut Seated> {
        self.seated.get_mut(&peer)
    }

    pub fn guard(&self) -> &Guard {
        &self.guard
    }

    pub fn ping_throttle(&self) -> &PingThrottle {
        &self.ping
    }

    pub fn binder(&self) -> &IdentityBinder {
        &self.binder
    }

    /// The identity store, for fixtures that seed a verified predecessor
    /// without reissuing a token (the token path is RS-H33's differential).
    pub fn binder_mut(&mut self) -> &mut IdentityBinder {
        &mut self.binder
    }

    /// The transport's accept-time admission: start the pre-logon clock
    /// (`Server.Lifecycle.cs:2293`, the `PeerJoinedEvt` case).
    pub fn peer_joined(&mut self, peer: u32, now_ms: i64) {
        if self.config.pre_logon_timeout_ms > 0 {
            self.pre_logon
                .insert(peer, now_ms + self.config.pre_logon_timeout_ms);
        }
    }

    /// The side-select drain's result: the peer now owns a ship (out of scope
    /// for this engine; the harness and the scripts supply it).
    pub fn seat(&mut self, peer: u32, mission_cookie: u32, side_id: i16) {
        let (name, account, ship_id) = match self.pending.remove(&peer) {
            Some(pending) => (
                pending.request.character_name.unwrap_or_default(),
                self.account_id(peer),
                pending.ship_id,
            ),
            None => (String::new(), self.account_id(peer), 0),
        };
        self.seated.insert(
            peer,
            Seated {
                name,
                account,
                ship_id,
                mission_cookie,
                side_id,
            },
        );
    }

    /// The full LOGONREQ decision (`Server.Dispatch.cs:113-418`).
    pub fn logon(&mut self, now_ms: i64, request: &Request) -> LogonOutcome {
        let peer = request.peer;
        let address = self.config.peer_address.clone();
        let now_s = now_ms as f64 / 1000.0;

        // P1022 — a connection/address already spent on failed credentials is
        // not evaluated at all: no comparison, no reply.
        if self.guard.is_locked_out(peer, &address, now_s) {
            return LogonOutcome::dropped(Action::Dropped);
        }

        // P654 — out-of-range / control-character CharacterName.
        if let Some(name) = request.character_name.as_deref().filter(|n| !n.is_empty())
            && policy::illegal_name(name)
        {
            return LogonOutcome::dropped(Action::Dropped);
        }

        // P646 — one logon per connection: a seated peer never re-logs on.
        if self.seated.contains_key(&peer) {
            return LogonOutcome::dropped(Action::Dropped);
        }

        // P963-02 — a pending peer's duplicate: bounded idempotent re-ack.
        if let Some(pending) = self.pending.get(&peer).cloned() {
            let last_reack_s = pending.last_reack_ms as f64 / 1000.0;
            if now_s - last_reack_s < self.config.reack_retry_seconds {
                return LogonOutcome::dropped(Action::ReackSuppressed);
            }
            let mission_index = pending.mission_index;
            if let Some(entry) = self.pending.get_mut(&peer) {
                entry.last_reack_ms = now_ms;
            }
            let matches = pending.request.version_matches();
            let ack = AckView {
                validated: matches,
                reason: if matches {
                    identity_welcome(pending.request.character_name.as_deref())
                } else {
                    "wrong client version".to_owned()
                },
                time_server: pending.request.time.wrapping_add(1),
                ship_id: if matches { pending.ship_id } else { 0 },
                f_retry: false,
                cookie: 0,
            };
            let mut frames = vec![self.pack_ack(&ack)];
            if matches && !self.config.missions.is_empty() {
                frames.extend(self.roster_frames(mission_index));
            }
            return LogonOutcome {
                action: Action::Reacked,
                refusal: None,
                ack: Some(ack),
                ship_id: None,
                frames,
            };
        }

        let mission_index = self.resolve_mission(request.dw_cookie);
        let name = request.character_name.clone().unwrap_or_default();

        // Identity bind (RS-H33) — before the file/version gates; a replay
        // consumes its jti even when a later gate refuses.
        let (verdict, identity_failure, _) =
            self.binder
                .bind(peer, request.zone_ticket.as_deref(), now_ms);
        let identity_accepted = matches!(
            verdict,
            Verdict::Standalone | Verdict::Verified | Verdict::Anonymous { accepted: true }
        );

        let file_list_accepted = policy::file_list_accepted(
            request.crc_file_list,
            self.config.require_file_list,
            self.config.expected_file_list_crc,
        );
        let version_gate = policy::check_client_version(
            request.client_version.as_deref(),
            self.config.minimum_client_version.as_deref(),
        );
        let client_version_accepted = version_gate == VersionGate::Accepted;

        // P808c — an anonymous logon may not take a registered callsign.
        let mut reserved_conflict = false;
        let mut reserved_failure = "";
        if self.config.identity.identity.is_some()
            && !self.binder.peers.contains_key(&peer)
            && self.reserved.contains(&callsign_skeleton(&name))
        {
            reserved_conflict = true;
            reserved_failure = "that callsign is registered — sign in to use it";
        }

        // P864c — USEAUTH replacement: the SAME verified account may replace
        // its own seated player of the same name in this mission.
        let mut replacement_frames = Vec::new();
        if request.version_matches()
            && identity_accepted
            && !reserved_conflict
            && !self.config.always_refuse_duplicate_logons
            && mission_index.is_some()
            && self
                .account_id(peer)
                .is_some_and(|account| !account.is_empty())
        {
            let account = self.account_id(peer).unwrap_or_default();
            let target = self.seated.iter().find_map(|(key, seat)| {
                (seat.name.eq_ignore_ascii_case(&name)
                    && seat.account.as_deref() == Some(account.as_str()))
                .then_some(*key)
            });
            if let Some(old) = target {
                let seat = self.seated.remove(&old).expect("seated peer");
                let quit = QuitMission {
                    ship_id: seat.ship_id,
                    message: None,
                    reason: QSR_DUPLICATE_LOCAL_LOGON,
                };
                let mut buf = [0u8; 64];
                let used = quit.encode(&mut buf).expect("QUIT_MISSION fits");
                // `RemovePlayerByName` sends QUIT_MISSION to the target first
                // (`fsmission.cpp:482-488`), then the release broadcasts it to
                // the mission's survivors.
                replacement_frames.push(self.pack_frame(&buf[..used]));
                for survivor in self.seated.values() {
                    let _ = survivor;
                    replacement_frames.push(self.pack_frame(&buf[..used]));
                }
            }
        }

        let duplicate_name = request.version_matches()
            && mission_index.is_some()
            && (self.pending.values().any(|pending| {
                Some(pending.mission_index) == mission_index
                    && pending
                        .request
                        .character_name
                        .as_deref()
                        .is_some_and(|other| other.eq_ignore_ascii_case(&name))
            }) || self
                .seated
                .values()
                .any(|seat| seat.name.eq_ignore_ascii_case(&name)));

        let validated = request.version_matches()
            && !duplicate_name
            && identity_accepted
            && !reserved_conflict
            && file_list_accepted
            && client_version_accepted;
        let failure_reason = if !client_version_accepted {
            policy::version_failure(
                version_gate,
                request.client_version.as_deref(),
                self.config.minimum_client_version.as_deref().unwrap_or(""),
            )
        } else if !identity_accepted {
            identity_failure
        } else if !file_list_accepted {
            policy::file_list_failure(request.crc_file_list).to_owned()
        } else if duplicate_name {
            "character name already in use in this mission".to_owned()
        } else if reserved_conflict {
            reserved_failure.to_owned()
        } else {
            "wrong client version".to_owned()
        };
        if !validated {
            self.binder.peers.remove(&peer);
        }

        let mut frames = std::mem::take(&mut replacement_frames);
        let mut ship_id = 0i16;
        if validated {
            // P1023 — a validated logon is no longer a pre-logon connection.
            self.pre_logon.remove(&peer);
            // P316 — allocate only for a validated logon with a mission to join.
            if let Some(index) = mission_index
                && !self.config.missions[index].over
            {
                ship_id = self.allocate_ship_id();
                let join_seq = self.next_join_seq;
                self.next_join_seq += 1;
                self.pending.insert(
                    peer,
                    Pending {
                        ship_id,
                        request: request.clone(),
                        mission_index: index,
                        connect_ms: now_ms,
                        join_seq,
                        last_reack_ms: now_ms,
                    },
                );
            }
            // Standalone identity (`Server.Dispatch.cs:325`).
            if self.account_id(peer).is_none() {
                let id = match self.standalone_names.get(&name) {
                    Some(id) => *id,
                    None => {
                        self.next_standalone_id += 1;
                        self.standalone_names
                            .insert(name.clone(), self.next_standalone_id);
                        self.next_standalone_id
                    }
                };
                self.standalone_peers.insert(peer, id);
            }
        }

        let ack = AckView {
            validated,
            reason: if validated {
                identity_welcome(request.character_name.as_deref())
            } else {
                failure_reason.clone()
            },
            time_server: request.time.wrapping_add(1),
            ship_id: if validated { ship_id } else { 0 },
            f_retry: false,
            cookie: 0,
        };
        frames.push(self.pack_ack(&ack));

        // The welcome burst: LOGONACK, then STATIC_MAPINFO, then the mission's
        // SIDE_ROSTER (or the join's DELPOSITIONREQ refusal).
        if validated {
            frames.push(self.static_map_info_frame());
            // `JoinMission` resolves the mission again: with no mission at all
            // it still answers `DPR_NoMission` (`Server.MissionCookies.cs:35-50`).
            let join = match mission_index {
                Some(index) => {
                    self.join_mission(index, ship_id, request.mission_password.as_deref())
                }
                None => Err(JoinRefusal {
                    reason: DPR_NO_MISSION,
                    frame: self.del_position_frame(ship_id, DPR_NO_MISSION),
                }),
            };
            match join {
                Ok(()) => {
                    // P1022 — a correct password clears the connection count.
                    self.guard.record_success(peer);
                    if let Some(index) = mission_index {
                        frames.extend(self.roster_frames(index));
                    }
                }
                Err(refusal) => {
                    self.pending.remove(&peer);
                    frames.push(refusal.frame);
                    if refusal.reason == DPR_BAD_PASSWORD {
                        self.guard.record_failure(peer, &address, now_s);
                    }
                }
            }
        }

        LogonOutcome {
            action: Action::Acked,
            refusal: (!validated).then_some(failure_reason),
            ack: Some(ack),
            ship_id: (ship_id != 0).then_some(ship_id),
            frames,
        }
    }

    /// The PING echo (`Server.Dispatch.cs:68-104`): stamp the server time and
    /// echo to the sender, subject to the reply throttle.
    pub fn ping(&mut self, now_ms: i64, peer: u32, time_client: u32, fmg: i32) -> PingOutcome {
        if !self.ping.should_answer(peer, now_ms) {
            return PingOutcome {
                answered: false,
                frames: Vec::new(),
            };
        }
        let echo = Ping {
            time_client,
            time_server: now_ms as u32,
            fmg,
        };
        let mut buf = [0u8; 16];
        let used = echo.encode(&mut buf).expect("PING fits");
        PingOutcome {
            answered: true,
            frames: vec![self.pack_frame(&buf[..used])],
        }
    }

    /// A graceful LOGOFF (`Server.Dispatch.cs:1962-2015` → `ReleasePeerOnRequest`)
    /// or an abrupt disconnect (`ReleasePeer`, `Server.Lifecycle.cs:2331`).
    /// Returns the frames the release emits: a seated peer's departure is
    /// `QUIT_MISSION` to the mission's survivors (`:2380-2386`); the leaver
    /// itself is already out of the mission.
    pub fn leave(&mut self, peer: u32, requested: bool) -> Vec<Vec<u8>> {
        self.pending.remove(&peer);
        self.pre_logon.remove(&peer);
        self.binder.peers.remove(&peer);
        self.standalone_peers.remove(&peer);
        self.guard.forget_peer(peer);
        self.ping.forget_peer(peer);
        let mut frames = Vec::new();
        if requested {
            // The LOGOFF handler echoes the exact empty message shape back to
            // the sender before releasing it (`Server.Dispatch.cs:1993`).
            let mut buf = [0u8; 4];
            let used = Logoff {}.encode(&mut buf).expect("LOGOFF fits");
            frames.push(self.pack_frame(&buf[..used]));
        }
        if let Some(seat) = self.seated.remove(&peer) {
            let reason = if requested { QSR_QUIT } else { QSR_LINK_DEAD };
            let quit = QuitMission {
                ship_id: seat.ship_id,
                message: None,
                reason,
            };
            let mut buf = [0u8; 64];
            let used = quit.encode(&mut buf).expect("QUIT_MISSION fits");
            for survivor in self.seated.values() {
                if survivor.mission_cookie == seat.mission_cookie {
                    frames.push(self.pack_frame(&buf[..used]));
                }
            }
        }
        frames
    }

    /// The per-peer observable state (the `snapshot` dump op).
    pub fn snapshot(&self, peer: u32, now_ms: i64) -> PeerSnapshot {
        let address = self.config.peer_address.clone();
        let now_s = now_ms as f64 / 1000.0;
        let (failures, lockouts, locked_until) =
            self.guard.address_state(&address).unwrap_or((0, 0, 0.0));
        PeerSnapshot {
            pending: self.pending.get(&peer).map(|pending| PendingView {
                ship_id: pending.ship_id,
                mission_cookie: self.config.missions[pending.mission_index].cookie,
                connect_ms: pending.connect_ms,
                last_reack_ms: pending.last_reack_ms,
                reack_deadline_ms: pending.last_reack_ms
                    + (self.config.reack_retry_seconds * 1000.0) as i64,
                join_seq: pending.join_seq,
            }),
            seated: self.seated.get(&peer).cloned(),
            guard_connection_failures: self.guard.connection_failures(peer),
            guard_locked_until: if locked_until > now_s {
                locked_until
            } else {
                0.0
            },
            guard_address_failures: failures,
            guard_lockouts: lockouts,
            ping_next_reply_ms: self.ping.next_reply_ms(peer),
            pre_logon_deadline_ms: self.pre_logon.get(&peer).copied(),
            identity_account: self.account_id(peer),
            standalone_id: self.standalone_peers.get(&peer).copied(),
        }
    }

    /// The standalone character id (`StandaloneCharacterIds.Get`,
    /// `StandaloneCharacterIds.cs:9-16`; native `FedSrv.CPP:65-84,5881-5886`).
    pub fn standalone_id(&self, peer: u32) -> Option<i32> {
        self.standalone_peers.get(&peer).copied()
    }

    // ── internals ───────────────────────────────────────────────────────────

    fn account_id(&self, peer: u32) -> Option<String> {
        self.binder
            .peers
            .get(&peer)
            .map(|identity| identity.claims.sub.clone())
    }

    /// `ResolveJoinMission` (`Server.MissionCookies.cs:11-12`): NA = first.
    fn resolve_mission(&self, cookie: u32) -> Option<usize> {
        if cookie == u32::MAX {
            (!self.config.missions.is_empty()).then_some(0)
        } else {
            self.config
                .missions
                .iter()
                .position(|mission| mission.cookie == cookie)
        }
    }

    /// `JoinMission` (`Server.MissionCookies.cs:33-51`): `Over` → password, and
    /// only a password refusal counts as a credential guess. Success emits no
    /// frame of its own (`BeginPlaySession` is bookkeeping); SIDE_ROSTER
    /// follows at the call site.
    fn join_mission(
        &self,
        index: usize,
        ship_id: i16,
        password: Option<&str>,
    ) -> Result<(), JoinRefusal> {
        let mission = &self.config.missions[index];
        let reason = if mission.over {
            Some(DPR_SERVER_PAUSED)
        } else if !mission.password.is_empty() && mission.password != password.unwrap_or("") {
            Some(DPR_BAD_PASSWORD)
        } else {
            None
        };
        match reason {
            None => Ok(()),
            Some(reason) => Err(JoinRefusal {
                reason,
                frame: self.del_position_frame(ship_id, reason),
            }),
        }
    }

    fn del_position_frame(&self, ship_id: i16, reason: i32) -> Vec<u8> {
        let refusal = DelPositionReq {
            ship_id,
            side_id: -1,
            reason,
        };
        let mut buf = [0u8; 12];
        let used = refusal.encode(&mut buf).expect("DELPOSITIONREQ fits");
        self.pack_frame(&buf[..used])
    }

    /// `SendSideRoster` (`Server.Lobby.cs:5724-5776`) for a mission: the cached
    /// SIDE_ROSTER packet with the live per-side counts and the team-lobby
    /// count (`BuildSideRoster`, `:5649-5665`), then the PLAYERINFO burst for
    /// seated peers (none in the admission scenarios) and, for squad games,
    /// `SET_TEAM_INFO` (outside the observation set — not emitted).
    fn roster_frames(&self, index: usize) -> Vec<Vec<u8>> {
        let cookie = self.config.missions[index].cookie;
        let mut counts: BTreeMap<i16, i16> = BTreeMap::new();
        let mut lobby = 0i16;
        for seat in self.seated.values() {
            if seat.mission_cookie == cookie {
                if seat.side_id == SIDE_TEAM_LOBBY {
                    lobby += 1;
                } else {
                    *counts.entry(seat.side_id).or_insert(0) += 1;
                }
            }
        }
        vec![self.pack_frame(&self.config.missions[index].roster(&counts, lobby))]
    }

    /// `StaticMapInfo.Encode` (`StaticMapInfo.cs:17-34`): 8-byte header then one
    /// 44-byte record per map (file[13], friendly[25], teams i32 at 40).
    fn static_map_info_frame(&self) -> Vec<u8> {
        let records = self.config.maps.len();
        let size = 8 + 44 * records;
        let mut bytes = vec![0u8; size];
        bytes[0..2].copy_from_slice(&(size as u16).to_le_bytes());
        bytes[2..4].copy_from_slice(&11u16.to_le_bytes());
        bytes[4..6].copy_from_slice(&8u16.to_le_bytes());
        bytes[6..8].copy_from_slice(&((size - 8) as u16).to_le_bytes());
        for (index, map) in self.config.maps.iter().enumerate() {
            let record = &mut bytes[8 + index * 44..8 + (index + 1) * 44];
            write_latin1(&mut record[..13], &map.file_name);
            write_latin1(&mut record[13..38], &map.friendly_name);
            record[40..44].copy_from_slice(&map.teams.to_le_bytes());
        }
        self.pack_frame(&bytes)
    }

    fn pack_ack(&self, ack: &AckView) -> Vec<u8> {
        let reason = latin1_bytes(&ack.reason);
        let message = LogonAck {
            time_server: ack.time_server,
            ship_id: ack.ship_id,
            f_validated: ack.validated,
            f_retry: ack.f_retry,
            cookie: ack.cookie,
            char_name_or_failure_reason: Some(std::borrow::Cow::Borrowed(&reason)),
        };
        let mut buf = vec![0u8; LogonAck::FIXED_SIZE + reason.len() + 1];
        let used = message.encode(&mut buf).expect("LOGONACK fits");
        self.pack_frame(&buf[..used])
    }

    fn pack_frame(&self, message: &[u8]) -> Vec<u8> {
        let mut out = vec![0u8; message.len() + 4];
        let used = frame::pack_into(&[message], &mut out).expect("frame fits");
        out.truncate(used);
        out
    }

    /// H69F lends H24's server-wide counter and current live-ship
    /// reservations at the logon boundary; admission still allocates only
    /// after validation. No session rule or allocation loop changes.
    pub fn ship_allocation_mut(&mut self) -> (&mut i32, &mut Vec<i16>) {
        (&mut self.next_ship_id, &mut self.config.reserved_ship_ids)
    }

    /// `AllocateShipId` (`Server.Docking.cs:2252-2263`): skip ids still held by
    /// a seated ship or a pending reservation.
    fn allocate_ship_id(&mut self) -> i16 {
        for _ in 0..65536 {
            let candidate = self.next_ship_id as i16;
            self.next_ship_id = self.next_ship_id.wrapping_add(1);
            if !self.ship_id_live(candidate) {
                return candidate;
            }
        }
        (self.next_ship_id - 1) as i16
    }

    fn ship_id_live(&self, id: i16) -> bool {
        self.config.reserved_ship_ids.contains(&id)
            || self.seated.values().any(|seat| seat.ship_id == id)
            || self.pending.values().any(|pending| pending.ship_id == id)
    }
}

struct JoinRefusal {
    reason: i32,
    frame: Vec<u8>,
}

fn latin1_bytes(text: &str) -> Vec<u8> {
    text.chars().map(latin1_byte).collect()
}

fn write_latin1(slot: &mut [u8], text: &str) {
    for (target, ch) in slot.iter_mut().zip(text.chars()) {
        *target = latin1_byte(ch);
    }
}

/// `Encoding.Latin1.GetBytes` as .NET actually behaves: ISO-8859-1 for the
/// mapped range, with the best-fit substitutions .NET's Latin1 encoder applies
/// (the admission texts' only non-Latin-1 character is U+2014 EM DASH, which
/// .NET writes as '-'; everything else falls back to '?').
fn latin1_byte(ch: char) -> u8 {
    match ch {
        '\u{2014}' => b'-',
        _ if (ch as u32) <= 0xFF => ch as u32 as u8,
        _ => b'?',
    }
}
