//! P480/P765/P807 — migrating the finished mission's connected peers into the
//! rotated mission, and the rotation-plane packets the C# path emits.
//!
//! Mirror of `Server.Lobby.cs:873-1246`:
//!
//! * `MigrateConnectedPeersIntoRotatedMission` — every `_peerShips` entry whose
//!   ship belongs to the old mission, in dictionary order; the side-fallback
//!   policy (`:1060-1062`), a fresh ship id from the shared allocator
//!   (`AllocateShipId`, `Server.Docking.cs:2252-2275`), and `AssignMigratedShip`
//!   (`:4300-4305`): a docked/lobby ship at the side's home station, side
//!   `null` (still in the mission) or `SIDE_TEAMLOBBY` (unseated).
//! * `DrainPendingRotation` phases in their fixed order — prep, reseat
//!   (owner side first, then the old leaders, then side id), join burst — a
//!   bounded batch of `GameOverMigrationBatchPerTick = 8` per tick, and the
//!   synchronous drain when the migration fits in one batch.
//! * `FinishPendingRotation` — the P598 side-ready recompute, then the P660
//!   intermission countdown (`BroadcastCountdownTime`), then retirement.
//!
//! The packets are the rotation plane's own messages, byte-identical through
//! the existing encoders: MISSION_STAGE(37), SET_START_TIME(14) (+ the PING(35)
//! of `CountdownPacket`), TEAM_READY(46), PLAYER_READY(45), SET_TEAM_LEADER(121)
//! and SET_MISSION_OWNER(123). The fresh-joiner join burst's own body is RS-H53's
//! plane (called, not rebuilt); this module composes the roster-driven messages
//! of the burst's lobby-state packet that the migration itself determines.

use crate::rules::rotation::SIDE_TEAM_LOBBY;
use crate::wire::messages::Ping;
use crate::wire::messages_001_035::SetStartTime;
use crate::wire::messages_036_069::{MissionStage, PlayerReady, TeamReady};

/// A physical packet: one recipient and the ordered message bodies.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct RotationPacket {
    pub recipient: u32,
    pub messages: Vec<Vec<u8>>,
}

impl RotationPacket {
    pub fn single(recipient: u32, message: Vec<u8>) -> Self {
        Self {
            recipient,
            messages: vec![message],
        }
    }

    pub fn batch(recipient: u32, messages: Vec<Vec<u8>>) -> Self {
        Self {
            recipient,
            messages,
        }
    }
}

/// `BroadcastTeamReady` (`Server.Lobby.cs:1890`) — `TEAM_READY(46)`.
pub fn team_ready(side_id: i16, ready: bool) -> Vec<u8> {
    let mut out = vec![0u8; TeamReady::FIXED_SIZE];
    TeamReady {
        side_id,
        f_ready: ready,
    }
    .encode(&mut out)
    .expect("TEAM_READY fits");
    out
}

/// `PLAYER_READY(45)` (`Messages.h:380-384`).
pub fn player_ready(ship_id: i16, ready: bool) -> Vec<u8> {
    let mut out = vec![0u8; PlayerReady::FIXED_SIZE];
    PlayerReady {
        f_ready: ready,
        ship_id,
    }
    .encode(&mut out)
    .expect("PLAYER_READY fits");
    out
}

/// `MISSION_STAGE(37)`.
pub fn mission_stage(stage: i32) -> Vec<u8> {
    let mut out = vec![0u8; MissionStage::FIXED_SIZE];
    MissionStage { stage }
        .encode(&mut out)
        .expect("MISSION_STAGE fits");
    out
}

/// `CountdownPacket` (`Server.Lobby.cs:2143-2147`): PING(35) at the current sim
/// clock, then `SET_START_TIME(14)` carrying the absolute target in milliseconds.
pub fn countdown_packet(now_seconds: f64, target_seconds: f64) -> Vec<Vec<u8>> {
    let mut ping = vec![0u8; Ping::FIXED_SIZE];
    Ping {
        time_client: 0,
        time_server: (now_seconds * 1000.0) as u32,
        fmg: 0,
    }
    .encode(&mut ping)
    .expect("PING fits");
    let mut start = vec![0u8; SetStartTime::FIXED_SIZE];
    SetStartTime {
        time_start: (target_seconds * 1000.0) as u32,
    }
    .encode(&mut start)
    .expect("SET_START_TIME fits");
    vec![ping, start]
}

/// `SET_TEAM_LEADER(121)` (`Messages.h:767-771`), through the RS-H53 encoder.
pub fn set_team_leader(side_id: i16, ship_id: i16) -> Vec<u8> {
    crate::session::join::burst::set_team_leader(side_id, ship_id)
}

/// `SET_MISSION_OWNER(123)` (`Messages.h:781-785`), through the RS-H53 encoder.
pub fn set_mission_owner(side_id: i16, ship_id: i16) -> Vec<u8> {
    crate::session::join::burst::set_mission_owner(side_id, ship_id)
}

/// One seated peer (`_peerShips` entry) — plain facts only.
#[derive(Debug, Clone, PartialEq)]
pub struct PeerSeat {
    pub conn: u32,
    /// The live ship's id in the finished mission.
    pub ship_id: i16,
    pub side_id: Option<i16>,
    /// The peer's individual ready flag: `None` when `_playerReady` has no entry
    /// (a seat that never sent PLAYER_READY), `Some(value)` otherwise.
    pub ready: Option<bool>,
    /// The request character name (`_peerRequests`); `None` falls back to the
    /// seat name and then `"Ship {id}"`.
    pub request_name: Option<String>,
    pub name: String,
    /// Index of the mission the peer is seated in.
    pub mission: usize,
}

/// One side of the fresh mission, as the migration reads it.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct FreshSide {
    pub id: i16,
    /// The side's home station id in the successor world (placement anchor).
    pub home_station: Option<i16>,
}

/// The input the migration needs from the game-over record and the fresh world.
#[derive(Debug, Clone, PartialEq)]
pub struct MigrationInput {
    pub seats: Vec<PeerSeat>,
    pub old_mission: usize,
    /// The old mission's side ids and leaders (`Side.LeaderShipId`).
    pub old_sides: Vec<(i16, Option<i16>)>,
    pub old_owner_side: Option<i16>,
    pub fresh_sides: Vec<FreshSide>,
    /// `_nextShipId` at the game-over tick.
    pub next_ship_id: i32,
    /// Every id the allocator must skip (`IsShipIdLive`): seated ships of other
    /// missions, NPCs placed in any mission, and pending side selects.
    pub live_ids: Vec<i16>,
    /// `SpawnInitialMiners(fresh)` consumes this many ids before the migration.
    pub initial_miners: usize,
    /// `liveSettings.autoNextMatch.enabled` (the side-fallback gate).
    pub auto_next_match: bool,
    /// `TimedAutoSeatEnabled` (P1078 opt-in automatic seating).
    pub timed_auto_seat: bool,
    /// `GameOverMigrationBatchPerTick`.
    pub batch: usize,
    /// The armed intermission deadline, for the burst's countdown packet.
    pub countdown_target: Option<f64>,
    /// The injected simulation clock (seconds) for the countdown packet.
    pub now: f64,
}

/// A prepared migrant (`PendingRotationTail.Prepared`).
#[derive(Debug, Clone, PartialEq)]
pub struct MigratedPeer {
    pub conn: u32,
    pub old_ship_id: i16,
    pub new_ship_id: i16,
    /// The re-seat target side (`SIDE_TEAM_LOBBY` when the old side is absent
    /// from the fresh mission).
    pub side_id: i16,
    pub request_name: String,
    pub is_old_leader: bool,
    /// The seat's preserved individual ready flag.
    pub ready: Option<bool>,
}

/// The observable result of a migration walk.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct MigrationOutcome {
    /// The Prepared roster, in prep order.
    pub prepared: Vec<MigratedPeer>,
    /// The ordered re-seat sequence (owner side first, leaders first, side id).
    pub reseated: Vec<u32>,
    /// The packets the migration emitted this call, in order.
    pub packets: Vec<RotationPacket>,
    /// `_nextShipId` after the walk.
    pub next_ship_id: i32,
    /// The fresh mission's owner side after the re-seat.
    pub owner_side: Option<i16>,
    /// Each fresh side's aggregate ready flag after Phase 4.
    pub side_ready: Vec<bool>,
}

/// The resumable P765 state machine for one rotation.
#[derive(Debug, Clone)]
pub struct Migration {
    input: MigrationInput,
    prepared: Vec<MigratedPeer>,
    ordered: Option<Vec<MigratedPeer>>,
    prep_cursor: usize,
    reseat_cursor: usize,
    burst_cursor: usize,
    finished: bool,
    next_ship_id: i32,
    live: Vec<i16>,
    /// Per fresh side: its leader ship id.
    leaders: Vec<Option<i16>>,
    /// Per fresh side: how many peers are seated on it.
    side_players: Vec<usize>,
    owner_side: Option<i16>,
    side_ready: Vec<bool>,
    packets: Vec<RotationPacket>,
}

impl Migration {
    /// The synchronous setup `MigrateConnectedPeersIntoRotatedMission` performs
    /// before the first drain (`:873-947`).
    pub fn new(input: MigrationInput) -> Self {
        let mut next_ship_id = input.next_ship_id;
        let mut live = input.live_ids.clone();
        for _ in 0..input.initial_miners {
            match allocate(&mut next_ship_id, &live) {
                Some(id) => live.push(id),
                None => break,
            }
        }
        let sides = input.fresh_sides.len();
        Self {
            side_ready: vec![false; sides],
            leaders: vec![None; sides],
            side_players: vec![0; sides],
            owner_side: None,
            input,
            prepared: Vec::new(),
            ordered: None,
            prep_cursor: 0,
            reseat_cursor: 0,
            burst_cursor: 0,
            finished: false,
            next_ship_id,
            live,
            packets: Vec::new(),
        }
    }

    fn migrant_seats(&self) -> Vec<PeerSeat> {
        self.input
            .seats
            .iter()
            .filter(|s| s.mission == self.input.old_mission)
            .cloned()
            .collect()
    }

    pub fn migrants_len(&self) -> usize {
        self.input
            .seats
            .iter()
            .filter(|s| s.mission == self.input.old_mission)
            .count()
    }

    /// Whether the migration completes inside the rotation call
    /// (`completesSynchronously` at `:910-911`).
    pub fn completes_synchronously(&self) -> bool {
        self.migrants_len() <= self.input.batch
    }

    pub fn finished(&self) -> bool {
        self.finished
    }

    /// `_nextShipId` after the initial-miner allocations (`SpawnInitialMiners`
    /// runs before the first prep batch).
    pub fn next_ship_id(&self) -> i32 {
        self.next_ship_id
    }

    pub fn packets(&self) -> &[RotationPacket] {
        &self.packets
    }

    /// One `DrainPendingRotation` call: advance the first unfinished phase by one
    /// batch (`Server.Lobby.cs:998-1200`).
    pub fn drain(&mut self) -> MigrationOutcome {
        let before = self.packets.len();
        if !self.finished {
            if self.prep_cursor < self.migrants_len() {
                self.prep_batch();
            } else if self.ordered.is_none() || self.reseat_cursor < self.ordered_len() {
                self.reseat_batch();
            } else if self.burst_cursor < self.prepared.len() {
                self.burst_batch();
            } else {
                self.finish();
            }
        }
        self.outcome(before)
    }

    /// Drain until the rotation tail is empty (bounded like the synchronous
    /// guard loop at `:936-937`).
    pub fn drain_to_completion(&mut self, guard: usize) -> MigrationOutcome {
        let before = self.packets.len();
        for _ in 0..guard {
            if self.finished {
                break;
            }
            self.drain();
        }
        self.outcome(before)
    }

    fn outcome(&self, before: usize) -> MigrationOutcome {
        MigrationOutcome {
            prepared: self.prepared.clone(),
            reseated: self
                .ordered
                .as_ref()
                .map(|o| o.iter().take(self.reseat_cursor).map(|p| p.conn).collect())
                .unwrap_or_default(),
            packets: self.packets[before..].to_vec(),
            next_ship_id: self.next_ship_id,
            owner_side: self.owner_side,
            side_ready: self.side_ready.clone(),
        }
    }

    fn ordered_len(&self) -> usize {
        self.ordered.as_ref().map_or(0, Vec::len)
    }

    /// Phase 1 — a batch of fresh ships (`Server.Lobby.cs:1030-1123`).
    fn prep_batch(&mut self) {
        let migrants = self.migrant_seats();
        let slice = self.input.batch.min(migrants.len() - self.prep_cursor);
        for seat in migrants.iter().skip(self.prep_cursor).take(slice) {
            let mut old_side = seat.side_id;
            let afk = !matches!(seat.ready, Some(true));
            if (!self.input.timed_auto_seat || !afk)
                && !self.fresh_has(old_side)
                && self.input.auto_next_match
            {
                old_side = self.fallback_side(seat);
            }
            let Some(new_ship_id) = allocate(&mut self.next_ship_id, &self.live) else {
                break;
            };
            self.live.push(new_ship_id);
            let request_name = seat
                .request_name
                .clone()
                .or_else(|| (!seat.name.is_empty()).then(|| seat.name.clone()))
                .unwrap_or_else(|| format!("Ship {}", seat.ship_id));
            let side_id = old_side
                .filter(|s| self.fresh_has(Some(*s)))
                .unwrap_or(SIDE_TEAM_LOBBY);
            let is_old_leader = old_side.is_some_and(|_side| {
                self.input
                    .old_sides
                    .iter()
                    .any(|(id, leader)| Some(*id) == old_side && *leader == Some(seat.ship_id))
            });
            self.prepared.push(MigratedPeer {
                conn: seat.conn,
                old_ship_id: seat.ship_id,
                new_ship_id,
                side_id,
                request_name,
                is_old_leader,
                ready: seat.ready,
            });
        }
        self.prep_cursor += slice;
    }

    fn fresh_has(&self, side: Option<i16>) -> bool {
        side.is_some_and(|id| self.input.fresh_sides.iter().any(|s| s.id == id))
    }

    /// The `:1060-1062` fallback: least (prepared + remaining migrants whose old
    /// side is that side) first, then the lowest side id.
    fn fallback_side(&self, seat: &PeerSeat) -> Option<i16> {
        let migrants = self.migrant_seats();
        let mut best: Option<(usize, i16)> = None;
        for side in &self.input.fresh_sides {
            let prepared = self
                .prepared
                .iter()
                .filter(|p| p.side_id == side.id)
                .count();
            let pending = migrants
                .iter()
                .filter(|s| s.side_id == Some(side.id) && s.ship_id != seat.ship_id)
                .count();
            let key = (prepared + pending, side.id);
            if best.is_none() || Some(key) < best {
                best = Some(key);
            }
        }
        best.map(|(_, id)| id)
    }

    /// Phase 2 — a batch of re-seats (`Server.Lobby.cs:1125-1169`).
    fn reseat_batch(&mut self) {
        if self.ordered.is_none() {
            let owner = self.input.old_owner_side;
            let mut ordered: Vec<MigratedPeer> = self
                .prepared
                .iter()
                .filter(|p| self.fresh_has(Some(p.side_id)))
                .cloned()
                .collect();
            ordered.sort_by_key(|p| {
                (
                    i32::from(Some(p.side_id) != owner),
                    i32::from(!p.is_old_leader),
                    p.side_id,
                )
            });
            self.ordered = Some(ordered);
        }
        let slice = self
            .input
            .batch
            .min(self.ordered_len() - self.reseat_cursor);
        for k in 0..slice {
            let peer = self.ordered.as_ref().expect("ordered")[self.reseat_cursor + k].clone();
            self.seat(&peer);
        }
        self.reseat_cursor += slice;
    }

    /// `TryJoinSideCore(ship, side, announce:false)` (`Server.Lobby.cs:3904-4045`):
    /// the first player onto an empty side becomes its leader, and the mission
    /// owner when no side owns it (native `fsmission.cpp:601-624`).
    fn seat(&mut self, peer: &MigratedPeer) {
        let Some(index) = self
            .input
            .fresh_sides
            .iter()
            .position(|s| s.id == peer.side_id)
        else {
            return;
        };
        self.side_players[index] += 1;
        if self.side_players[index] == 1 && self.leaders[index].is_none() {
            self.leaders[index] = Some(peer.new_ship_id);
            let owner_empty = match self.owner_side {
                None => true,
                Some(owner) => self
                    .input
                    .fresh_sides
                    .iter()
                    .position(|s| s.id == owner)
                    .is_none_or(|slot| self.side_players[slot] == 0),
            };
            if owner_empty {
                self.owner_side = Some(peer.side_id);
            }
        }
    }

    /// Phase 3 — a batch of fresh-joiner join bursts (`Server.Lobby.cs:1171-1197`).
    /// Only the burst's lobby-state messages belong to this plane.
    fn burst_batch(&mut self) {
        let slice = self
            .input
            .batch
            .min(self.prepared.len() - self.burst_cursor);
        let prepared = self.prepared.clone();
        let mut lobby = Vec::new();
        for (k, side) in self.input.fresh_sides.iter().enumerate() {
            if let Some(leader) = self.leaders[k] {
                lobby.push(set_team_leader(side.id, leader));
                if Some(side.id) == self.owner_side {
                    lobby.push(set_mission_owner(side.id, leader));
                }
            }
        }
        for seat in &self.input.seats {
            if seat.mission != self.input.old_mission {
                continue;
            }
            if let Some(ready) = seat.ready {
                let ship = prepared
                    .iter()
                    .find(|p| p.conn == seat.conn)
                    .map_or(seat.ship_id, |p| p.new_ship_id);
                lobby.push(player_ready(ship, ready));
            }
        }
        for peer in prepared.iter().skip(self.burst_cursor).take(slice) {
            self.packets
                .push(RotationPacket::batch(peer.conn, lobby.clone()));
            self.packets.push(RotationPacket::single(
                peer.conn,
                mission_stage(crate::session::join::burst::STAGE_NOT_STARTED),
            ));
            if let Some(target) = self.input.countdown_target {
                self.packets.push(RotationPacket::batch(
                    peer.conn,
                    countdown_packet(self.input.now, target),
                ));
            }
        }
        self.burst_cursor += slice;
    }

    /// Phase 4 — `FinishPendingRotation` (`Server.Lobby.cs:1207-1246`): the side
    /// ready recompute, then the P660 countdown broadcast.
    fn finish(&mut self) {
        let mut seen = Vec::new();
        for peer in &self.prepared {
            if !seen.contains(&peer.side_id) {
                seen.push(peer.side_id);
            }
        }
        let peers: Vec<u32> = self.input.seats.iter().map(|s| s.conn).collect();
        for side_id in seen {
            // `RecomputeSideReady`: every peer on the side must be individually
            // ready (a seat with no `_playerReady` entry reads false).
            let ready = self
                .prepared
                .iter()
                .filter(|p| p.side_id == side_id)
                .all(|p| p.ready == Some(true));
            let Some(index) = self.input.fresh_sides.iter().position(|s| s.id == side_id) else {
                continue;
            };
            if ready && !self.side_ready[index] {
                self.side_ready[index] = true;
                for peer in &peers {
                    self.packets
                        .push(RotationPacket::single(*peer, team_ready(side_id, true)));
                }
            }
        }
        if let Some(target) = self.input.countdown_target {
            for peer in &peers {
                self.packets.push(RotationPacket::batch(
                    *peer,
                    countdown_packet(self.input.now, target),
                ));
            }
        }
        self.finished = true;
    }
}

/// `AllocateShipId` (`Server.Docking.cs:2252-2275`): the next id not held by a
/// live ship, seeded peer or pending side select.
fn allocate(next: &mut i32, live: &[i16]) -> Option<i16> {
    for _ in 0..65536 {
        let candidate = *next as u16 as i16;
        *next = next.wrapping_add(1);
        if !live.contains(&candidate) {
            return Some(candidate);
        }
    }
    None
}
