//! The mission join / roster state machine — `Server.Lobby.cs`
//! create/join/export/seat, `Server.MissionCookies.cs` and the pending
//! side-select drain (`Server.cs` P281/P368), ported onto the RS-H34 admission
//! plane ([`crate::session::logon`]) without changing it.
//!
//! Native authority (`/srv/corpus/Allegiance/src`): mission create/join and
//! password gates (`FedSrv/FedSrv.CPP:489-515`, `:581-594`, `:648-661`), the
//! side/roster rules (`FedSrv/fsmission.cpp:4575-4649` `CheckPositionRequest`,
//! `:4454-4524` `PickNewSide`, `:4729-4774` `RequestPosition`), leader/owner
//! election (`:584-613`), home base (`:1433-1447` `GetBase`) and the join-sync
//! burst (`:4108-4341` `SendMissionInfo`) with the wire order the port's
//! `CompleteJoinAndLaunch` reproduces. Every rule is classified per row in
//! `docs/parity/rs-h53-join.csv`.
//!
//! Pure state plus an injected millisecond clock. No sockets, no threads, no
//! sleeps. The burst is built in `SendPeer` order, one [`Packet`] per send.

use crate::session::join::burst::{self, Packet, SIDE_TEAM_LOBBY};
use crate::session::join::world::{self, Side, World};
use crate::session::logon::admission::{
    self, Config as LogonConfig, MapRecord, Request, Session as LogonSession,
};
use std::collections::BTreeMap;

// `DelPositionReqReason` values (`Wire/DelPositionReqReason.cs`).
pub const DPR_NO_BASE: i32 = 2;
pub const DPR_TEAM_FULL: i32 = 3;
pub const DPR_TEAM_BALANCE: i32 = 4;
pub const DPR_NO_MISSION: i32 = 5;
pub const DPR_BAD_PASSWORD: i32 = 6;
pub const DPR_NO_DEFECTIONS: i32 = 10;
pub const DPR_SIDE_GONE: i32 = 14;
pub const DPR_PRIVATE_GAME: i32 = 16;
pub const DPR_SIDES_LOCKED: i32 = 17;
pub const DPR_SERVER_PAUSED: i32 = 20;

/// One mission as the join plane reads it (`ResolveJoinMission`,
/// `ParamsOf(mission)`'s limits and the side table).
#[derive(Clone, Debug, PartialEq)]
pub struct Mission {
    pub cookie: u32,
    pub over: bool,
    pub password: String,
    /// `MissionStage` wire value (`NotStarted` = 0 … `Over` = 3).
    pub stage: i32,
    pub sides: Vec<Side>,
    pub squad_game: bool,
    /// `GameConfig.MaxPlayersPerTeam` (`ParamsOf`).
    pub max_players_per_team: i32,
    /// `GameConfig.MaxTeamImbalance` — `0x7ffe` = rank mode, `0x7fff` = off.
    pub max_team_imbalance: i32,
    pub lock_sides: bool,
    pub require_invitation: bool,
    pub allow_defections: bool,
    /// The fixture's invite list (private-game signal, out of the shipped
    /// mission creation UI's scope).
    pub invited: Vec<String>,
}

impl Mission {
    pub fn active(&self) -> bool {
        self.stage != burst::STAGE_OVER && !self.over
    }
}

/// The join plane's configuration: the world fixture, the scripted mission(s)
/// and the RS-H34 admission knobs.
#[derive(Clone, Debug)]
pub struct Config {
    pub world: World,
    pub missions: Vec<Mission>,
    pub maps: Vec<MapRecord>,
    /// Caller-supplied admission knobs; `missions`/`maps` are filled by the
    /// engine from the join fixture.
    pub logon: LogonConfig,
    /// `ServerConfig.SideSelectAutoSeatSeconds` (0/negative = native wait).
    pub side_select_auto_seat_seconds: f64,
    /// `ServerConfig.QuickPlayBalance` (default off).
    pub quick_play_balance: bool,
}

impl Default for Config {
    fn default() -> Self {
        Self {
            world: World::default(),
            missions: Vec::new(),
            maps: Vec::new(),
            logon: LogonConfig::default(),
            side_select_auto_seat_seconds: 0.0,
            quick_play_balance: false,
        }
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Score {
    pub kills: i16,
    pub deaths: i16,
    pub ejections: i16,
    pub rank: i16,
}

/// One peer logging on but not yet seated (`Server.cs` `PendingSideSelect`).
#[derive(Clone, Debug, PartialEq)]
pub struct PendingView {
    pub peer: u32,
    pub ship_id: i16,
    pub join_seq: u64,
    pub connect_ms: i64,
    pub requested_side: Option<i16>,
}

/// One seated peer (`_peerShips` + `LiveShip`).
#[derive(Clone, Debug, PartialEq)]
pub struct SeatView {
    pub peer: u32,
    pub name: String,
    pub ship_id: i16,
    pub side_id: i16,
    pub sector_id: i16,
    pub station_id: i16,
    pub hull_id: i16,
    pub money: i32,
    pub score: Score,
    pub position_bits: [u32; 3],
    pub wing_id: i16,
}

#[derive(Clone, Debug, PartialEq)]
pub struct SideView {
    pub id: i16,
    pub active: bool,
    pub force_ready: bool,
    pub leader_ship_id: Option<i16>,
    pub ready: bool,
    pub squad_id: Option<i16>,
}

/// The observable join-plane state the differential dump reports.
#[derive(Clone, Debug, PartialEq)]
pub struct Snapshot {
    pub cookie: u32,
    pub mission_owner_side: Option<i16>,
    pub sides: Vec<SideView>,
    pub seats: Vec<SeatView>,
    pub pending: Vec<PendingView>,
    pub stage: i32,
}

/// The result of one LOGONREQ through the join plane.
#[derive(Clone, Debug)]
pub struct LogonResult {
    pub action: admission::Action,
    pub validated: bool,
    pub refusal: Option<String>,
    /// The packets the admission plane emitted (recipient = the peer) plus the
    /// lobby NPC `PLAYERINFO` burst on a validated welcome.
    pub packets: Vec<Packet>,
}

#[derive(Clone, Debug)]
struct Pending {
    ship_id: i16,
    cookie: u32,
    join_seq: u64,
    connect_ms: i64,
    requested_side: Option<i16>,
    /// The LOGONREQ mission password, re-checked at the seat (`P970`).
    password: Option<String>,
}

#[derive(Clone, Debug)]
struct Seat {
    view: SeatView,
    mission_cookie: u32,
    cookie_counter: u8,
}

/// The join plane. Owns the RS-H34 session and layers the mission join,
/// side-select drain and launch burst on top of it.
#[derive(Clone, Debug)]
pub struct JoinSession {
    config: Config,
    logon: LogonSession,
    pending: BTreeMap<u32, Pending>,
    seats: BTreeMap<u32, Seat>,
    /// `_peerShips` enumeration order: .NET Dictionary slot order, where a
    /// removed entry's slot is reused by the next insert.
    seat_slots: Vec<Option<u32>>,
    names: BTreeMap<u32, String>,
    player_info_latch: std::collections::BTreeSet<(u32, i16)>,
    old_last_side: BTreeMap<String, i16>,
    old_scores: BTreeMap<String, Score>,
    side_leaders: BTreeMap<i16, i16>,
    mission_owner_side: Option<i16>,
    tick: u32,
}

impl JoinSession {
    pub fn new(config: Config) -> Self {
        let mut logon_config = config.logon.clone();
        logon_config.missions = config
            .missions
            .iter()
            .map(|mission| admission::Mission {
                cookie: mission.cookie,
                over: mission.over || mission.stage == burst::STAGE_OVER,
                password: mission.password.clone(),
                sides: mission
                    .sides
                    .iter()
                    .map(|side| admission::Side {
                        id: side.id,
                        civ_id: side.civ_id,
                        name: side.name.clone(),
                        color_bits: side.color_bits,
                    })
                    .collect(),
                squad_game: mission.squad_game,
            })
            .collect();
        logon_config.maps = config.maps.clone();
        let logon = LogonSession::new(logon_config);
        Self {
            config,
            logon,
            pending: BTreeMap::new(),
            seats: BTreeMap::new(),
            seat_slots: Vec::new(),
            names: BTreeMap::new(),
            player_info_latch: std::collections::BTreeSet::new(),
            old_last_side: BTreeMap::new(),
            old_scores: BTreeMap::new(),
            side_leaders: BTreeMap::new(),
            mission_owner_side: None,
            tick: 0,
        }
    }

    pub fn config(&self) -> &Config {
        &self.config
    }
    /// H69K appends the first ordinary claimed mission without replacing the
    /// session's pending connections, identity binder, guards or ID allocator.
    pub fn claimed_config_mut(&mut self) -> &mut Config {
        &mut self.config
    }
    /// H69E lends the existing match projection and departed-player archives
    /// to H52B's reset boundary (Server.Lobby.cs:695-709). No join rule runs.
    pub fn match_reset_projection_mut(
        &mut self,
    ) -> (
        &mut [Mission],
        &mut BTreeMap<String, Score>,
        &mut BTreeMap<String, i16>,
    ) {
        (
            &mut self.config.missions,
            &mut self.old_scores,
            &mut self.old_last_side,
        )
    }
    /// H69H refreshes live NPC membership and its existing identity latch.
    /// Admission, join ordering and encoders keep reading this same world.
    pub fn live_world_projection_mut(
        &mut self,
    ) -> (&mut World, &mut std::collections::BTreeSet<(u32, i16)>) {
        (&mut self.config.world, &mut self.player_info_latch)
    }

    /// H69F composes the existing admission allocator with H24 live ships.
    pub fn logon_session_mut(&mut self) -> &mut LogonSession {
        &mut self.logon
    }

    /// H69F refreshes the existing seat projection from its live entity. This
    /// accessor changes no admission, side selection or replay ordering rule.
    pub fn seat_view_mut(&mut self, peer: u32) -> Option<&mut SeatView> {
        self.seats.get_mut(&peer).map(|seat| &mut seat.view)
    }

    /// H69F keeps H53's join/replay ownership projection coherent with H54.
    pub fn ownership_projection_mut(&mut self) -> (&mut BTreeMap<i16, i16>, &mut Option<i16>) {
        (&mut self.side_leaders, &mut self.mission_owner_side)
    }

    pub fn logon_session(&self) -> &LogonSession {
        &self.logon
    }

    /// The pre-logon accept clock (`Server.Lifecycle.cs:2293`).
    pub fn peer_joined(&mut self, peer: u32, now_ms: i64) {
        self.logon.peer_joined(peer, now_ms);
    }

    /// The full LOGONREQ decision through the admission plane, plus the lobby
    /// NPC `PLAYERINFO` burst `SendSideRoster` appends after the roster
    /// (`Server.Lobby.cs:5739-5767`).
    pub fn logon(&mut self, now_ms: i64, request: &Request) -> LogonResult {
        let peer = request.peer;
        let outcome = self.logon.logon(now_ms, request);
        let mut packets: Vec<Packet> = outcome
            .frames
            .iter()
            .map(|frame| unpack(peer, frame))
            .collect();
        let validated = outcome
            .ack
            .as_ref()
            .map(|ack| ack.validated)
            .unwrap_or(false);
        if validated {
            self.names
                .insert(peer, request.character_name.clone().unwrap_or_default());
            // P281 — a validated logon with a mission to join reserves the
            // ship id and pends the peer for the side-select drain.
            if let Some(pending) = self.logon.snapshot(peer, now_ms).pending {
                if let Some(mission) = self.mission_by_cookie(pending.mission_cookie)
                    && mission.active()
                {
                    let join_seq = pending.join_seq;
                    self.pending.insert(
                        peer,
                        Pending {
                            ship_id: pending.ship_id,
                            cookie: pending.mission_cookie,
                            join_seq,
                            connect_ms: now_ms,
                            requested_side: None,
                            password: request.mission_password.clone(),
                        },
                    );
                }
                // The lobby NPC list rides the same welcome as `SendSideRoster`.
                if let Some(packet) = self.lobby_player_info_packet(peer, pending.mission_cookie) {
                    packets.push(packet);
                }
            }
        }
        LogonResult {
            action: outcome.action,
            validated,
            refusal: outcome.refusal,
            packets,
        }
    }

    /// `FM_C_POSITIONREQ` from a pending peer: record the choice (NA = -1
    /// recorded as an immediate auto-pick, `Server.Dispatch.cs:1010-1030`).
    pub fn position(&mut self, peer: u32, side_id: i16) {
        if let Some(pending) = self.pending.get_mut(&peer) {
            pending.requested_side = Some(side_id);
        }
    }

    /// The per-tick side-select drain (`AdvanceSideSelection`,
    /// `Server.Lobby.cs:5843-5877`): peers in **logon order**, not request
    /// order, so side assignment is deterministic.
    pub fn advance(&mut self, now_ms: i64) -> Vec<Packet> {
        if self.pending.is_empty() {
            return Vec::new();
        }
        let auto_seconds = self.config.side_select_auto_seat_seconds;
        let auto_seat = auto_seconds > 0.0 && auto_seconds.is_finite();
        let mut ready: Vec<(u64, u32, Option<i16>)> = self
            .pending
            .iter()
            .filter(|(_, pending)| {
                pending.requested_side.is_some()
                    || (auto_seat && (now_ms - pending.connect_ms) as f64 / 1000.0 >= auto_seconds)
            })
            .map(|(peer, pending)| (pending.join_seq, *peer, pending.requested_side))
            .collect();
        ready.sort_by_key(|(join_seq, _, _)| *join_seq);
        let mut packets = Vec::new();
        for (_, peer, requested) in ready {
            let side = match requested {
                Some(side) if side != -1 => side,
                _ => -1,
            };
            packets.extend(self.complete_side_selection(peer, side, now_ms));
        }
        packets
    }

    /// One peer's seat + launch (`CompleteSideSelection`,
    /// `Server.Lobby.cs:4470-4577`).
    fn complete_side_selection(
        &mut self,
        peer: u32,
        requested_side_id: i16,
        now_ms: i64,
    ) -> Vec<Packet> {
        let Some(pending) = self.pending.remove(&peer) else {
            return Vec::new();
        };
        let mission_cookie = pending.cookie;
        let name = self.names.get(&peer).cloned().unwrap_or_default();
        let mut packets = Vec::new();
        // P970 — re-run the mission gate for a host that changed the password.
        let Some(mission) = self.mission_by_cookie(mission_cookie) else {
            packets.push(Packet::single(
                peer,
                del_position(pending.ship_id, -1, DPR_NO_MISSION),
            ));
            self.pending.insert(
                peer,
                Pending {
                    connect_ms: now_ms,
                    requested_side: None,
                    ..pending
                },
            );
            return packets;
        };
        if let Some(reason) = self.join_gate(&mission, pending.password.as_deref()) {
            if mission.over || mission.stage == burst::STAGE_OVER {
                packets.push(Packet::single(
                    peer,
                    del_position(pending.ship_id, -1, DPR_SERVER_PAUSED),
                ));
            } else {
                packets.push(Packet::single(
                    peer,
                    del_position(pending.ship_id, -1, reason),
                ));
            }
            self.pending.insert(
                peer,
                Pending {
                    connect_ms: now_ms,
                    requested_side: None,
                    ..pending
                },
            );
            return packets;
        }
        // P854 — the private-game invitation gate runs before side checks.
        if mission.require_invitation && !self.is_invited(&mission, &name) {
            packets.push(Packet::single(
                peer,
                del_position(pending.ship_id, -1, DPR_PRIVATE_GAME),
            ));
            self.pending.insert(
                peer,
                Pending {
                    connect_ms: now_ms,
                    requested_side: None,
                    ..pending
                },
            );
            return packets;
        }
        let auto_selection = requested_side_id == -1;
        let mut side_id = requested_side_id;
        let mut auto_refusal = DPR_TEAM_FULL;
        if auto_selection {
            let (picked, refusal) = self.auto_pick_side(&mission, peer, &name, now_ms);
            side_id = picked;
            auto_refusal = refusal;
        }
        let refusal = if side_id == -1 {
            Some(auto_refusal)
        } else {
            self.check_initial_position_request(&mission, peer, &name, side_id, now_ms)
        };
        if let Some(reason) = refusal {
            packets.push(Packet::single(
                peer,
                del_position(pending.ship_id, side_id, reason),
            ));
            self.pending.insert(
                peer,
                Pending {
                    connect_ms: now_ms,
                    requested_side: None,
                    ..pending
                },
            );
            return packets;
        }

        // Assign the ship: default spawn places it once in its final side's
        // home sector (P368), docks it (native SetStation), names it.
        let hull = self.config.world.spawn_hull().cloned();
        let Some(hull) = hull else {
            return packets;
        };
        let seat_count = self.seats.len();
        let home = self
            .config
            .world
            .home_sector(side_id)
            .or_else(|| self.config.world.sectors.first())
            .cloned();
        let Some(home) = home else {
            return packets;
        };
        let column = seat_count % 12;
        let row = seat_count / 12;
        let position = [
            720.0 * (1.0 + column as f32),
            730.0,
            920.0 + row as f32 * 720.0,
        ];
        let station = self
            .config
            .world
            .dock_station(&home, side_id)
            .map(|station| station.station_id)
            .unwrap_or(-1);
        let score = self.old_scores.remove(&name).unwrap_or_default();
        self.old_last_side.remove(&name);
        let cookie_counter = 0u8;
        let seat = Seat {
            view: SeatView {
                peer,
                name: name.clone(),
                ship_id: pending.ship_id,
                side_id,
                sector_id: home.id,
                station_id: station,
                hull_id: hull.id,
                money: 0,
                score,
                position_bits: position.map(f32::to_bits),
                wing_id: 0,
            },
            mission_cookie,
            cookie_counter,
        };

        // P775 — announce the joiner to the whole mission BEFORE it is seated
        // (`fsmission.cpp:408-411`), with `iSide = SIDE_TEAMLOBBY`.
        let announce = burst::player_info(
            &name,
            SIDE_TEAM_LOBBY,
            pending.ship_id,
            10,
            -1,
            0.0,
            score.kills,
            score.deaths,
            score.ejections,
            score.rank,
        );
        self.player_info_latch
            .retain(|(_, ship)| *ship != pending.ship_id);
        for other in self.seat_peers() {
            let Some(other_seat) = self.seats.get(&other) else {
                continue;
            };
            if other_seat.mission_cookie != mission_cookie {
                continue;
            }
            if self.player_info_latch.insert((other, pending.ship_id)) {
                packets.push(Packet::single(other, announce.clone()));
            }
        }

        // TryJoinSideCore: leader and mission-owner election, then the
        // side-change announcements to the mission.
        let new_leader = self.count_on_side(side_id, None) == 0;
        let mut new_owner = false;
        if new_leader {
            let owner_has_players = match self.mission_owner_side {
                None => true,
                Some(owner_side) => self.count_on_side(owner_side, None) == 0,
            };
            new_owner = owner_has_players;
            self.side_leaders.insert(side_id, pending.ship_id);
            if new_owner {
                self.mission_owner_side = Some(side_id);
            }
        }
        let join = burst::join_side(side_id, pending.ship_id);
        for other in self.seat_peers() {
            if self
                .seats
                .get(&other)
                .is_some_and(|seat| seat.mission_cookie == mission_cookie)
            {
                packets.push(Packet::single(other, join.clone()));
                if new_leader {
                    packets.push(Packet::single(
                        other,
                        burst::set_team_leader(side_id, pending.ship_id),
                    ));
                    if new_owner {
                        packets.push(Packet::single(
                            other,
                            burst::set_mission_owner(side_id, pending.ship_id),
                        ));
                    }
                }
            }
        }

        // Same-side teammate money state (native SendMissionInfo's money
        // loop) — only while the game runs, exactly `SyncMoneyStateToJoiner`.
        if mission.stage == burst::STAGE_STARTED || mission.stage == burst::STAGE_STARTING {
            for other in self.seat_peers() {
                let Some(other_seat) = self.seats.get(&other) else {
                    continue;
                };
                if other_seat.mission_cookie != mission_cookie || other_seat.view.side_id != side_id
                {
                    continue;
                }
                packets.push(Packet::new(
                    peer,
                    vec![
                        auto_donate(other_seat.view.ship_id, -1, 0),
                        burst::set_money(other_seat.view.money, other_seat.view.ship_id),
                    ],
                ));
            }
        }

        // The new occupancy shows in every still-choosing peer's roster.
        for (other, pending_other) in self.pending.clone() {
            if pending_other.cookie == mission_cookie {
                packets.extend(self.send_side_roster(other, mission_cookie));
            }
        }

        // The admission plane's own seat view (RS-H34 `seat`): a seated peer
        // counts in the roster and in the duplicate-name rule.
        self.logon.seat(peer, mission_cookie, side_id);
        // Register the seat (`CompleteJoinAndLaunch`), then its burst.
        self.seat_insert(peer);
        self.seats.insert(peer, seat.clone());
        self.names.insert(peer, name.clone());
        self.complete_join_and_launch(peer, &seat, hull.id, &home, &mut packets, now_ms);
        packets
    }

    /// `CompleteJoinAndLaunch` (`Server.Lobby.cs:4648-5481`): the ordered
    /// per-recipient join/launch burst to the joiner.
    fn complete_join_and_launch(
        &mut self,
        peer: u32,
        seat: &Seat,
        hull_id: i16,
        home: &world::Sector,
        packets: &mut Vec<Packet>,
        now_ms: i64,
    ) {
        let _ = now_ms;
        let world = &self.config.world;
        let mission = self.mission_by_cookie(seat.mission_cookie);
        let stage = mission
            .as_ref()
            .map(|m| m.stage)
            .unwrap_or(burst::STAGE_NOT_STARTED);
        let sides: Vec<Side> = mission
            .as_ref()
            .map(|m| m.sides.clone())
            .unwrap_or_default();
        let cookie = seat.mission_cookie;
        let ship_id = seat.view.ship_id;
        let name = seat.view.name.clone();

        // P612 — the current sim time scale first.
        packets.push(Packet::single(peer, burst::timescale(1.0)));
        // FM_S_MISSIONDEF(38) + FM_S_JOINED_MISSION(95): the client's static
        // core load, before any object creation.
        let definition = burst::mission_def(
            world,
            cookie,
            mission.as_ref().map(|m| m.password.as_str()).unwrap_or(""),
        );
        packets.push(Packet::new(
            peer,
            vec![definition.clone(), burst::joined_mission(ship_id, cookie)],
        ));
        // The side-creating MISSIONDEF, then the mission's alliance snapshot.
        packets.push(Packet::single(peer, definition));
        packets.push(Packet::single(peer, burst::change_alliances(sides.len())));
        // Own-ship EXPORT(26) (NA ship id), then the mission→joiner PLAYERINFO
        // list and the joiner's own side carrier in ONE packet.
        packets.push(Packet::single(
            peer,
            burst::ship_export(hull_id, seat.view.side_id, &name),
        ));
        let mut infos = Vec::new();
        for other in self.seat_peers() {
            let Some(other_seat) = self.seats.get(&other).cloned() else {
                continue;
            };
            if other == peer || other_seat.mission_cookie != cookie {
                continue;
            }
            if self
                .player_info_latch
                .insert((peer, other_seat.view.ship_id))
            {
                infos.push(burst::player_info(
                    &other_seat.view.name,
                    if other_seat.view.side_id >= 0 {
                        other_seat.view.side_id
                    } else {
                        SIDE_TEAM_LOBBY
                    },
                    other_seat.view.ship_id,
                    10,
                    -1,
                    0.0,
                    other_seat.view.score.kills,
                    other_seat.view.score.deaths,
                    other_seat.view.score.ejections,
                    other_seat.view.score.rank,
                ));
            }
        }
        for npc in &world.npcs {
            if self.player_info_latch.insert((peer, npc.id)) {
                infos.push(npc.player_info.clone());
            }
        }
        infos.push(burst::player_info(
            &name,
            seat.view.side_id,
            ship_id,
            10,
            -1,
            0.0,
            seat.view.score.kills,
            seat.view.score.deaths,
            seat.view.score.ejections,
            seat.view.score.rank,
        ));
        packets.push(Packet::new(peer, infos));
        // SET_MONEY, CREATE_BUCKETS + one BUCKET_STATUS per bucket, the
        // briefing text and the briefing projection.
        if seat.view.side_id >= 0 {
            if let Some(side) = sides.iter().find(|side| side.id == seat.view.side_id) {
                packets.push(Packet::single(
                    peer,
                    burst::set_money(seat.view.money, ship_id),
                ));
                packets.push(Packet::single(peer, burst::create_buckets(side)));
                for bucket in &side.buckets {
                    packets.push(Packet::single(peer, burst::bucket_status(side.id, bucket)));
                }
            }
            let friendly = home
                .stations
                .iter()
                .find(|station| station.side_id == seat.view.side_id)
                .map(|_| home.name.clone());
            if let Some(cluster) = friendly {
                let briefing_cluster = cluster;
                packets.push(Packet::single(
                    peer,
                    burst::set_briefing_text(&briefing_cluster),
                ));
                if let Some(message) = world.briefing(seat.view.side_id, &briefing_cluster) {
                    packets.push(Packet::single(peer, message.message.clone()));
                }
            }
        }
        // RANK_INFO, TREASURE_SETS, CLUSTERINFO and the world snapshot.
        packets.push(Packet::single(peer, world.rank_info.clone()));
        if let Some(sets) = &world.treasure_sets {
            packets.push(Packet::single(peer, sets.clone()));
        }
        packets.push(Packet::single(peer, world.cluster_info.clone()));
        let cluster_exports: Vec<Vec<u8>> = world
            .sectors
            .iter()
            .map(|sector| burst::export(13, &sector.payload))
            .collect();
        packets.push(Packet::new(peer, cluster_exports));
        let side_id = seat.view.side_id;
        for sector in &world.sectors {
            for warp in &sector.warps {
                if side_id >= 0 && warp.seen[side_id as usize] {
                    packets.push(Packet::single(peer, burst::export(7, &warp.payload)));
                }
            }
            for asteroid in &sector.asteroids {
                if side_id >= 0 && asteroid.seen[side_id as usize] {
                    packets.push(Packet::single(peer, burst::export(5, &asteroid.payload)));
                    if let Some(effect) = &asteroid.building_effect {
                        packets.push(Packet::single(peer, effect.clone()));
                    }
                }
            }
            for station in &sector.stations {
                if side_id >= 0 && station.seen[side_id as usize] {
                    packets.push(Packet::single(peer, burst::export(1, &station.payload)));
                }
            }
        }
        // SET_CLUSTER (the launch flip) with the next per-peer cookie.
        let cookie_value = {
            let next = self
                .seats
                .get(&peer)
                .map(|seat| seat.cookie_counter + 1)
                .unwrap_or(1);
            if let Some(seat) = self.seats.get_mut(&peer) {
                seat.cookie_counter = next;
            }
            next
        };
        if let Some(body) = world.fresh_update(side_id, hull_id) {
            let mut bits = [0f32; 3];
            for (slot, bits_value) in bits.iter_mut().zip(seat.view.position_bits) {
                *slot = f32::from_bits(bits_value);
            }
            packets.push(Packet::single(
                peer,
                burst::set_cluster(&body, home.id, ship_id, bits, self.tick, cookie_value),
            ));
        }
        // BUY_LOADOUT_ACK (the authoritative loadout) and the dock state.
        packets.push(Packet::single(peer, burst::buy_loadout_ack(world, hull_id)));
        if seat.view.station_id >= 0 {
            packets.push(Packet::single(peer, burst::docked(seat.view.station_id)));
        }
        // The lobby state snapshot: leaders, owner, then the mission stage.
        let mut lobby_state = Vec::new();
        for side in &sides {
            if let Some(leader) = self.side_leaders.get(&side.id) {
                lobby_state.push(burst::set_team_leader(side.id, *leader));
                if self.mission_owner_side == Some(side.id) {
                    lobby_state.push(burst::set_mission_owner(side.id, *leader));
                }
            }
        }
        if !lobby_state.is_empty() {
            packets.push(Packet::new(peer, lobby_state));
        }
        packets.push(Packet::single(peer, burst::mission_stage(stage)));
        // SHIP_STATUS of the own ship, then the join-time dump of the ships
        // this side knows (the same-side NPCs), then GAME_STATE and ENTER_GAME.
        packets.push(Packet::single(
            peer,
            burst::ship_status(
                ship_id,
                hull_id,
                home.id,
                seat.view.station_id,
                -1,
                if seat.view.station_id >= 0 {
                    burst::STATE_DOCKED
                } else {
                    burst::STATE_FLYING
                },
                false,
                self.tick,
            ),
        ));
        let mut dump = Vec::new();
        for npc in &world.npcs {
            if npc.side_id == side_id {
                dump.push(burst::npc_status(npc, self.tick));
            }
        }
        if !dump.is_empty() {
            packets.push(Packet::new(peer, dump));
        }
        packets.push(Packet::single(peer, world.game_state.clone()));
        if stage == burst::STAGE_STARTED {
            packets.push(Packet::single(peer, burst::enter_game()));
        }
    }

    /// RS-H69 process accessor for H57's accepted same-seat resume. Reads the
    /// retained seat and reuses the existing join encoder; it never allocates a
    /// ship, re-elects a leader, announces a join or grants starting money.
    /// C# Server.ReconnectGrace.cs:340-350 calls CompleteJoinAndLaunch likewise.
    pub fn replay_join(&mut self, peer: u32, now_ms: i64) -> Vec<Packet> {
        // Join cookies are connection-scoped in C#; a replacement socket starts
        // at zero even though this logical seat remains registered.
        if let Some(seat) = self.seats.get_mut(&peer) {
            seat.cookie_counter = 0;
        }
        let Some(seat) = self.seats.get(&peer).cloned() else {
            return Vec::new();
        };
        let Some(home) = self
            .config
            .world
            .sectors
            .iter()
            .find(|sector| sector.id == seat.view.sector_id)
            .cloned()
        else {
            return Vec::new();
        };
        self.player_info_latch
            .retain(|(recipient, _)| *recipient != peer);
        let mut packets = Vec::new();
        self.complete_join_and_launch(peer, &seat, seat.view.hull_id, &home, &mut packets, now_ms);
        packets
    }

    /// H69E exposes the existing join encoder for H52B's retained physical
    /// connection. Unlike H57 socket replacement, its H56 cookie survives.
    /// C# Server.Lobby.cs:5633-5640 uses NextCookie(EnsurePeerUpdate(from)).
    pub fn replay_retained_connection(
        &mut self,
        peer: u32,
        now_ms: i64,
        cookie_counter: u8,
    ) -> Vec<Packet> {
        let Some(seat) = self.seats.get_mut(&peer) else {
            return Vec::new();
        };
        seat.cookie_counter = cookie_counter;
        let seat = seat.clone();
        let Some(home) = self
            .config
            .world
            .sectors
            .iter()
            .find(|sector| sector.id == seat.view.sector_id)
            .cloned()
        else {
            return Vec::new();
        };
        self.player_info_latch
            .retain(|(recipient, _)| *recipient != peer);
        let mut packets = Vec::new();
        self.complete_join_and_launch(peer, &seat, seat.view.hull_id, &home, &mut packets, now_ms);
        packets
    }

    /// A graceful LOGOFF or abrupt disconnect (RS-H34's release), plus the
    /// join plane's own seat cleanup and the old-player memory native keeps
    /// for a re-join (`SaveAsOldPlayer`, `fsmission.cpp:2624-2631`).
    pub fn leave(&mut self, peer: u32, requested: bool) -> Vec<Packet> {
        let frames = self.logon.leave(peer, requested);
        let mut packets: Vec<Packet> = frames.iter().map(|frame| unpack(peer, frame)).collect();
        // The release's QUIT_MISSION frames are broadcast to survivors, not the
        // leaver: re-attribute every non-echo frame to each survivor in order.
        if let Some(seat) = self.seats.remove(&peer) {
            let survivors: Vec<u32> = self
                .seat_peers()
                .into_iter()
                .filter(|other| *other != peer)
                .filter(|other| {
                    self.seats
                        .get(other)
                        .is_some_and(|s| s.mission_cookie == seat.mission_cookie)
                })
                .collect();
            // The admission plane emits the LOGOFF echo first (requested) and
            // then one QUIT_MISSION packet per survivor, in seat order.
            packets.clear();
            let first = if requested { 1 } else { 0 };
            if requested {
                packets.push(Packet::single(peer, logoff_echo()));
            }
            // A side left with no players loses its leader; the mission owner
            // moves to another side's leader and the empty side opens to
            // auto-accept (`HandleLeaderSuccession` / `RemovePlayerFromSide`,
            // `fsmission.cpp:584-613`, `:1090-1114`).
            if self.count_on_side(seat.view.side_id, None) == 0 {
                self.side_leaders.remove(&seat.view.side_id);
                let mut lobby_change = Vec::new();
                if self.mission_owner_side == Some(seat.view.side_id) {
                    let next = self
                        .config
                        .missions
                        .iter()
                        .flat_map(|mission| mission.sides.iter())
                        .find_map(|side| {
                            self.side_leaders
                                .get(&side.id)
                                .map(|leader| (side.id, *leader))
                        });
                    match next {
                        Some((owner, leader)) => {
                            self.mission_owner_side = Some(owner);
                            lobby_change.push(burst::set_team_leader(owner, leader));
                            lobby_change.push(burst::set_mission_owner(owner, leader));
                        }
                        None => self.mission_owner_side = None,
                    }
                }
                lobby_change.push(burst::auto_accept(seat.view.side_id, true));
                for survivor in &survivors {
                    packets.push(Packet::single(*survivor, lobby_change[0].clone()));
                    for message in &lobby_change[1..] {
                        packets.push(Packet::single(*survivor, message.clone()));
                    }
                }
            }
            for (index, survivor) in survivors.iter().enumerate() {
                if let Some(frame) = frames.get(first + index) {
                    packets.push(unpack(*survivor, frame));
                }
            }
            self.seat_remove(peer);
            self.old_last_side
                .insert(seat.view.name.clone(), seat.view.side_id);
            self.old_scores
                .insert(seat.view.name.clone(), seat.view.score);
        }
        if self.pending.remove(&peer).is_some() {
            // A pending peer leaves nothing behind.
        }
        self.names.remove(&peer);
        self.player_info_latch
            .retain(|(recipient, _)| *recipient != peer);
        packets
    }

    /// The observable state for the differential dump.
    pub fn snapshot(&self) -> Snapshot {
        let mission = self.config.missions.first();
        Snapshot {
            cookie: mission.map(|m| m.cookie).unwrap_or(0),
            mission_owner_side: self.mission_owner_side,
            sides: mission
                .map(|mission| {
                    mission
                        .sides
                        .iter()
                        .map(|side| SideView {
                            id: side.id,
                            active: true,
                            force_ready: false,
                            leader_ship_id: self.side_leaders.get(&side.id).copied(),
                            ready: false,
                            squad_id: None,
                        })
                        .collect()
                })
                .unwrap_or_default(),
            seats: self
                .seat_peers()
                .iter()
                .filter_map(|peer| self.seats.get(peer).map(|seat| seat.view.clone()))
                .collect(),
            pending: self
                .pending
                .iter()
                .map(|(peer, pending)| PendingView {
                    peer: *peer,
                    ship_id: pending.ship_id,
                    join_seq: pending.join_seq,
                    connect_ms: pending.connect_ms,
                    requested_side: pending.requested_side,
                })
                .collect(),
            stage: mission.map(|m| m.stage).unwrap_or(-1),
        }
    }

    /// The set of ship ids the join plane has seated (test/fixture support).
    pub fn seated_ship_ids(&self) -> Vec<i16> {
        self.seat_peers()
            .iter()
            .filter_map(|peer| self.seats.get(peer).map(|seat| seat.view.ship_id))
            .collect()
    }

    // ── internals ───────────────────────────────────────────────────────────

    fn mission_by_cookie(&self, cookie: u32) -> Option<Mission> {
        self.config
            .missions
            .iter()
            .find(|mission| mission.cookie == cookie)
            .cloned()
    }

    fn is_invited(&self, mission: &Mission, name: &str) -> bool {
        mission
            .invited
            .iter()
            .any(|invited| invited.eq_ignore_ascii_case(name))
    }

    /// `JoinMission` (`Server.MissionCookies.cs:33-52`): over, then the case-
    /// sensitive password gate.
    fn join_gate(&self, mission: &Mission, password: Option<&str>) -> Option<i32> {
        if mission.over || mission.stage == burst::STAGE_OVER {
            return Some(DPR_SERVER_PAUSED);
        }
        // Native `Strcmp` is case-sensitive (`FedSrv.CPP:650`).
        if !mission.password.is_empty() && mission.password != password.unwrap_or("") {
            return Some(DPR_BAD_PASSWORD);
        }
        None
    }

    /// `CheckInitialPositionRequest` (`Server.SideIntegrity.cs:20-119`), the
    /// non-squad subset of `CheckPositionRequest`.
    fn check_initial_position_request(
        &self,
        mission: &Mission,
        _peer: u32,
        name: &str,
        side_id: i16,
        _now_ms: i64,
    ) -> Option<i32> {
        let Some(side) = mission.sides.iter().find(|side| side.id == side_id) else {
            return Some(DPR_SIDE_GONE);
        };
        if !mission.active() {
            return Some(DPR_SIDE_GONE);
        }
        let last_side = self
            .old_last_side
            .get(name)
            .copied()
            .unwrap_or(SIDE_TEAM_LOBBY);
        if mission.stage == burst::STAGE_STARTED
            && !mission.allow_defections
            && last_side != SIDE_TEAM_LOBBY
            && last_side != side_id
        {
            return Some(DPR_NO_DEFECTIONS);
        }
        if mission.lock_sides {
            return Some(DPR_SIDES_LOCKED);
        }
        if mission.stage == burst::STAGE_OVER {
            return Some(DPR_SERVER_PAUSED);
        }
        if mission.require_invitation && !self.is_invited(mission, name) {
            return Some(DPR_PRIVATE_GAME);
        }
        let count = self.count_on_side(side_id, None);
        if mission.stage != burst::STAGE_NOT_STARTED
            && !self
                .config
                .world
                .sectors
                .iter()
                .any(|sector| sector.stations.iter().any(|st| st.side_id == side_id))
        {
            return Some(DPR_NO_BASE);
        }
        if count >= mission.max_players_per_team {
            return Some(DPR_TEAM_FULL);
        }
        if mission.stage != burst::STAGE_NOT_STARTED {
            let active: Vec<&Side> = mission.sides.iter().collect();
            let mut max_players = mission.max_players_per_team as i64;
            if mission.max_team_imbalance != 0x7fff {
                for other in &active {
                    max_players = max_players.min(
                        (self.count_on_side(other.id, None) as i64)
                            + mission.max_team_imbalance as i64,
                    );
                }
            }
            // Initial selection carries no ship yet: native reads rank 0.
            let rank: i16 = 0;
            if i64::from(count) >= max_players && !(rank <= 4 && (count as i64) < max_players + 2) {
                return Some(DPR_TEAM_BALANCE);
            }
            if mission.max_team_imbalance == 0x7ffe {
                let rank_sum = |sid: i16| -> i64 {
                    self.seats
                        .values()
                        .filter(|seat| seat.view.side_id == sid)
                        .map(|seat| (seat.view.score.rank.max(1)) as i64)
                        .sum()
                };
                if active
                    .iter()
                    .any(|other| rank_sum(side_id) > rank_sum(other.id))
                {
                    return Some(DPR_TEAM_BALANCE);
                }
            }
        }
        let _ = side;
        None
    }

    /// `AutoPickSide` (`Server.Lobby.cs:4416-4457`), the port of native
    /// `PickNewSide` (`fsmission.cpp:4454-4524`): lowest rank sum, then the
    /// fewest-players imbalance override. Returns `(-1, refusal)` when no side
    /// qualifies.
    fn auto_pick_side(&self, mission: &Mission, peer: u32, name: &str, now_ms: i64) -> (i16, i32) {
        let mut fewest_players = i32::MAX;
        let mut lowest_rank_sum = i64::MAX;
        let mut chosen_side: Option<&Side> = None;
        let mut fewest_side: Option<&Side> = None;
        let mut chosen_players = 0;
        let mut first_refusal: Option<i32> = None;
        for side in &mission.sides {
            if let Some(reason) =
                self.check_initial_position_request(mission, peer, name, side.id, now_ms)
            {
                if reason != DPR_TEAM_FULL && first_refusal.is_none() {
                    first_refusal = Some(reason);
                }
                continue;
            }
            let players = self.count_on_side(side.id, None);
            let rank_sum: i64 = self
                .seats
                .values()
                .filter(|seat| seat.view.side_id == side.id)
                .map(|seat| (seat.view.score.rank.max(1)) as i64)
                .sum();
            if rank_sum < lowest_rank_sum {
                lowest_rank_sum = rank_sum;
                chosen_side = Some(side);
                chosen_players = players;
            }
            if players < fewest_players {
                fewest_players = players;
                fewest_side = Some(side);
            }
        }
        if chosen_side.is_some()
            && mission.max_team_imbalance != 0x7fff
            && chosen_players + 1 > fewest_players + mission.max_team_imbalance
        {
            chosen_side = fewest_side;
        }
        match chosen_side {
            Some(side) => (side.id, DPR_TEAM_FULL),
            None => (-1, first_refusal.unwrap_or(DPR_TEAM_FULL)),
        }
    }

    /// `_peerShips` enumeration order (filled dictionary slots).
    fn seat_peers(&self) -> Vec<u32> {
        self.seat_slots.iter().flatten().copied().collect()
    }

    fn seat_insert(&mut self, peer: u32) {
        match self.seat_slots.iter_mut().find(|slot| slot.is_none()) {
            Some(slot) => *slot = Some(peer),
            None => self.seat_slots.push(Some(peer)),
        }
    }

    fn seat_remove(&mut self, peer: u32) {
        for slot in &mut self.seat_slots {
            if *slot == Some(peer) {
                *slot = None;
            }
        }
    }

    fn count_on_side(&self, side_id: i16, exclude: Option<u32>) -> i32 {
        self.seats
            .values()
            .filter(|seat| seat.view.side_id == side_id && Some(seat.view.peer) != exclude)
            .count() as i32
    }

    /// `SendSideRoster` (`Server.Lobby.cs:5726-5777`): the mission's roster
    /// packet (with live counts and the team-lobby pool) then, latched, the
    /// lobby NPC player list.
    fn send_side_roster(&mut self, peer: u32, mission_cookie: u32) -> Vec<Packet> {
        let Some(mission) = self.mission_by_cookie(mission_cookie) else {
            return Vec::new();
        };
        let mut counts: Vec<(i16, i16)> = Vec::new();
        let mut lobby = 0i16;
        for seat in self.seats.values() {
            if seat.mission_cookie != mission_cookie {
                continue;
            }
            if seat.view.side_id == SIDE_TEAM_LOBBY {
                lobby += 1;
            } else {
                let entry = counts.iter_mut().find(|(id, _)| *id == seat.view.side_id);
                match entry {
                    Some((_, count)) => *count += 1,
                    None => counts.push((seat.view.side_id, 1)),
                }
            }
        }
        let mut packets = vec![Packet::single(
            peer,
            burst::side_roster(&mission.sides, &counts, lobby),
        )];
        if let Some(packet) = self.lobby_player_info_packet(peer, mission_cookie) {
            packets.push(packet);
        }
        packets
    }

    /// The mission's player list, latched per (recipient, ship): every seated
    /// peer of the mission (`SendSideRoster`, `Server.Lobby.cs:5751-5758`) and
    /// then every NPC (`:5759-5762`).
    fn lobby_player_info_packet(&mut self, peer: u32, mission_cookie: u32) -> Option<Packet> {
        self.mission_by_cookie(mission_cookie)?;
        let mut messages = Vec::new();
        for other in self.seat_peers() {
            let Some(seat) = self.seats.get(&other).cloned() else {
                continue;
            };
            if seat.mission_cookie != mission_cookie {
                continue;
            }
            if self.player_info_latch.insert((peer, seat.view.ship_id)) {
                messages.push(burst::player_info(
                    &seat.view.name,
                    if seat.view.side_id >= 0 {
                        seat.view.side_id
                    } else {
                        SIDE_TEAM_LOBBY
                    },
                    seat.view.ship_id,
                    10,
                    -1,
                    0.0,
                    seat.view.score.kills,
                    seat.view.score.deaths,
                    seat.view.score.ejections,
                    seat.view.score.rank,
                ));
            }
        }
        for npc in &self.config.world.npcs {
            if self.player_info_latch.insert((peer, npc.id)) {
                messages.push(npc.player_info.clone());
            }
        }
        (!messages.is_empty()).then(|| Packet::new(peer, messages))
    }
}

fn del_position(ship_id: i16, side_id: i16, reason: i32) -> Vec<u8> {
    let mut out = vec![0u8; 12];
    out[0..2].copy_from_slice(&12u16.to_le_bytes());
    out[2..4].copy_from_slice(&42u16.to_le_bytes());
    out[4..6].copy_from_slice(&ship_id.to_le_bytes());
    out[6..8].copy_from_slice(&side_id.to_le_bytes());
    out[8..12].copy_from_slice(&reason.to_le_bytes());
    out
}

fn auto_donate(ship_id: i16, donate_to: i16, amount: i32) -> Vec<u8> {
    let mut out = vec![0u8; 12];
    out[0..2].copy_from_slice(&12u16.to_le_bytes());
    out[2..4].copy_from_slice(&116u16.to_le_bytes());
    out[4..6].copy_from_slice(&ship_id.to_le_bytes());
    out[6..8].copy_from_slice(&donate_to.to_le_bytes());
    out[8..12].copy_from_slice(&amount.to_le_bytes());
    out
}

fn logoff_echo() -> Vec<u8> {
    let mut out = vec![0u8; 4];
    out[0..2].copy_from_slice(&4u16.to_le_bytes());
    out[2..4].copy_from_slice(&3u16.to_le_bytes());
    out
}

/// Split one packed frame into its messages, in packet order.
fn unpack(recipient: u32, frame: &[u8]) -> Packet {
    match crate::wire::frame::Frame::unpack(frame) {
        Ok(unpacked) => Packet::new(recipient, unpacked.messages().map(<[u8]>::to_vec).collect()),
        Err(_) => Packet::single(recipient, frame.to_vec()),
    }
}
