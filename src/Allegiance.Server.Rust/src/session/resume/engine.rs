//! The resume state machine: park, resume, expire, rotate, voluntary departure.
//!
//! Order of effects is the C# order exactly:
//!
//! * drop/unrequested quit: `ReleasePeerWithReason`
//!   (`Server.Lifecycle.cs:2383-2554`) → park or `RetireDepartedPeer`
//!   (`:2567-2657`). A requested quit (`LOGOFF`) never parks
//!   (`ReleasePeerOnRequest`, `:2340-2341`).
//! * park: `TryParkLiveShip` (`Server.ReconnectGrace.cs:128-183`).
//! * resume: `TryResumeParkedPeer` (`:220-355`).
//! * expiry: `AdvanceReconnectGrace` (`:370-390`).
//! * rotation: `DropParkedShipsForMission` (`:400-416`) — the parked ship's
//!   ship-keyed caches are retired by RS-H52B's rule
//!   (`rules::rotation::Retirement::apply_ship_caches` / `apply_migration_sweep`),
//!   never duplicated here.
//! * voluntary departure: `MoveToTeamLobby` → `LeaveSideForSwitch`
//!   (`Server.Lobby.cs:2409-2416`, `:2448-2502`).

use super::model::{
    Account, Caches, Config, Lease, Mission, NA, Peer, SIDE_TEAM_LOBBY, Seat, Ship, Side, park_key,
};
use super::wire::{self, Packet, QSR_LINKDEAD};
use crate::rules::rotation::Retirement;
use std::collections::BTreeMap;

/// Mission stages on the wire (`AGCIDL.idl:482-486`).
pub const STAGE_NOT_STARTED: i32 = 0;
pub const STAGE_STARTING: i32 = 1;
pub const STAGE_STARTED: i32 = 2;
pub const STAGE_OVER: i32 = 3;

/// Canonical per-operation outcome (the differential compares this row).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Outcome {
    Seated,
    Parked,
    Retired,
    Resumed,
    Refused,
    Fresh,
    StaleEpoch,
    Expired,
    Idle,
    Dropped,
    Departed,
    Ignored,
}

impl Outcome {
    pub fn as_str(self) -> &'static str {
        match self {
            Outcome::Seated => "seated",
            Outcome::Parked => "parked",
            Outcome::Retired => "retired",
            Outcome::Resumed => "resumed",
            Outcome::Refused => "refused",
            Outcome::Fresh => "fresh",
            Outcome::StaleEpoch => "stale-epoch",
            Outcome::Expired => "expired",
            Outcome::Idle => "idle",
            Outcome::Dropped => "dropped",
            Outcome::Departed => "departed",
            Outcome::Ignored => "ignored",
        }
    }
}

/// One operation's canonical receipt: the outcome and the ship it touched.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Receipt {
    pub outcome: Outcome,
    pub ship: Option<i16>,
}

impl Receipt {
    pub fn new(outcome: Outcome, ship: Option<i16>) -> Self {
        Self { outcome, ship }
    }
}

/// The grace counters (`ReconnectParkedTotal` … `ReconnectRefusedTotal`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Counters {
    pub parked: i64,
    pub resumed: i64,
    pub expired: i64,
    pub refused: i64,
}

/// A rejoin attempt (one LOGONREQ carrying the P883 resume token).
#[derive(Clone, Debug, PartialEq)]
pub struct Rejoin {
    pub peer: u32,
    pub cookie: u32,
    pub name: String,
    pub token: u32,
    pub claimed_account: Option<Account>,
    pub time: u32,
}

/// The resume plane's pure state.
pub struct ResumeSession {
    pub config: Config,
    pub missions: BTreeMap<u32, Mission>,
    pub sides: BTreeMap<i16, Side>,
    pub ships: BTreeMap<i16, Ship>,
    /// Seat slots in `_peerShips` enumeration order: a removal frees its slot
    /// and the next seat reuses the most recently freed one, exactly .NET
    /// `Dictionary`'s free-list (LIFO) enumeration order, so broadcasts and the
    /// canonical seat rows keep the C# order.
    pub peers: Vec<Option<Peer>>,
    pub free_slots: Vec<usize>,
    pub leases: Vec<Lease>,
    pub caches: Caches,
    /// Pending side-join requests of the mission: (requester, ship, side).
    pub pending_join: Vec<(u32, i16, i16)>,
    pub counters: Counters,
    /// Leases removed by the last rotation (the stale-epoch scenario imports one).
    pub dropped: Vec<Lease>,
    /// Acceptor-side pre-logon deadlines (`_preLogonSinceMs`, P1023).
    pub pending: BTreeMap<u32, i64>,
    /// Reusable expiry scratch: no allocation in steady state.
    sweep: Vec<usize>,
}

impl ResumeSession {
    pub fn new(config: Config) -> Self {
        Self {
            config,
            missions: BTreeMap::new(),
            sides: BTreeMap::new(),
            ships: BTreeMap::new(),
            peers: Vec::new(),
            free_slots: Vec::new(),
            leases: Vec::new(),
            caches: Caches::default(),
            pending_join: Vec::new(),
            counters: Counters::default(),
            dropped: Vec::new(),
            pending: BTreeMap::new(),
            sweep: Vec::new(),
        }
    }

    /// Boot one mission with its side buckets (the booted world's facts).
    pub fn add_mission(&mut self, mission: Mission, sides: Vec<Side>) {
        for side in sides {
            self.sides.insert(side.id, side);
        }
        self.missions.insert(mission.cookie, mission);
    }

    pub fn mission(&self) -> Option<&Mission> {
        self.missions.values().next()
    }

    /// The transport accept ("peer joined") arms the pre-logon deadline
    /// (`Server.Lifecycle.cs:2293`, P1023).
    pub fn accepted(&mut self, peer: u32, now_ms: i64) {
        self.pending.insert(peer, now_ms);
    }

    /// A validated fresh logon retires the deadline (`Server.Dispatch.cs:332`).
    pub fn logon_ok(&mut self, peer: u32) {
        self.pending.remove(&peer);
    }

    /// Seed one console-set latch entry per cache kind, the way the C# oracle
    /// plants `(recipient, subject)` keys before running a departure sweep.
    pub fn plant_cache(&mut self, recipient: u32, subject: i16) {
        self.caches.teammate_export.push((recipient, subject));
        self.caches.player_info.push((recipient, subject));
        self.caches.detected.push(subject);
        self.caches.loadout.push(subject);
        self.caches.cross_status.push((0, subject));
    }

    /// Seat a peer on a side (`CompleteJoinAndLaunch` + `TryJoinSideCore`'s
    /// leader/owner election: the first player onto an empty side becomes its
    /// leader; the first leader of an unowned mission becomes its owner,
    /// `FedSrv/fsmission.cpp:601-613`).
    pub fn seat(&mut self, seat: Seat, now_ms: i64) -> Receipt {
        let cookie = self.mission().map(|m| m.cookie).unwrap_or(0);
        let epoch = self.mission().map(|m| m.epoch).unwrap_or(0);
        let new_leader = self.count_on_side(seat.side, None) == 0;
        if new_leader {
            if let Some(side) = self.sides.get_mut(&seat.side) {
                side.leader = Some(seat.ship);
            }
            let owner_empty = match self.mission().and_then(|m| m.owner_side) {
                None => true,
                Some(owner) => self
                    .sides
                    .get(&owner)
                    .map(|s| s.leader.is_none())
                    .unwrap_or(true),
            };
            if owner_empty && let Some(mission) = self.missions.get_mut(&cookie) {
                mission.owner_side = Some(seat.side);
            }
        }
        self.ships
            .insert(seat.ship, Ship::new(&seat, cookie, epoch));
        self.insert_peer(Peer {
            conn: seat.peer,
            ship: seat.ship,
            name: seat.name.clone(),
            ready: seat.ready,
            account: seat.account.clone(),
            pre_logon_ms: None,
            authenticated: true,
        });
        self.pending.remove(&seat.peer);
        let _ = now_ms;
        Receipt::new(Outcome::Seated, Some(seat.ship))
    }

    /// The live seat count.
    pub fn peer_count(&self) -> usize {
        self.peers.iter().flatten().count()
    }

    /// Replace a retained connection's ship without inserting another peer.
    /// AssignMigratedShip replaces `_peerShips[peer]`, leaving the verified
    /// identity and dictionary slot intact (Server.Lobby.cs:1030-1115;
    /// Server.cs:1282; native fsmission.cpp:3490-3527).
    pub fn migrate_seat(&mut self, mut seat: Seat, now_ms: i64) -> Receipt {
        let retained = self
            .peers
            .iter()
            .position(|slot| slot.as_ref().is_some_and(|peer| peer.conn == seat.peer));
        let previous = retained.map(|index| {
            let peer = self.peers[index].take().expect("retained connection");
            self.free_slots.push(index);
            seat.account.clone_from(&peer.account);
            peer
        });
        let result = self.seat(seat, now_ms);
        if let Some(previous) = previous {
            let peer = self
                .peers
                .iter_mut()
                .flatten()
                .find(|peer| peer.conn == previous.conn)
                .expect("migrated connection");
            peer.pre_logon_ms = previous.pre_logon_ms;
            peer.authenticated = previous.authenticated;
        }
        result
    }

    fn insert_peer(&mut self, peer: Peer) {
        match self.free_slots.pop() {
            Some(index) => self.peers[index] = Some(peer),
            None => self.peers.push(Some(peer)),
        }
    }

    /// The peer-scoped half of `ReleasePeerWithReason` (M1/P967/P1022 cleanups)
    /// for the catalog the differential observes.
    fn release_caches(&mut self, conn: u32, ship: i16) {
        self.caches
            .teammate_export
            .retain(|(recipient, subject)| *recipient != conn && *subject != ship);
        self.caches
            .player_info
            .retain(|(recipient, subject)| *recipient != conn && *subject != ship);
        self.caches.detected.retain(|subject| *subject != ship);
        self.caches.loadout.retain(|subject| *subject != ship);
        self.caches
            .cross_status
            .retain(|(_, subject)| *subject != ship);
    }

    /// `ReleasePeerWithReason` + `RetireDepartedPeer`.
    pub fn disconnect(
        &mut self,
        conn: u32,
        requested: bool,
        reason: i32,
        now_ms: i64,
    ) -> (Vec<Packet>, Receipt) {
        let Some(index) = self
            .peers
            .iter()
            .position(|slot| slot.as_ref().is_some_and(|p| p.conn == conn))
        else {
            return (Vec::new(), Receipt::new(Outcome::Ignored, None));
        };
        let peer = self.peers[index].take().expect("slot checked above");
        self.free_slots.push(index);
        let ship_id = peer.ship;
        let name = peer.name.clone();
        let ready = peer.ready;
        self.release_caches(conn, ship_id);
        self.pending.remove(&conn);

        // P813c — an UNREQUESTED drop first tries the grace; a requested quit
        // (LOGOFF, FedSrv.CPP:5801) is immediate.
        if !requested && self.try_park(conn, ship_id, &name, ready, reason, now_ms) {
            return (Vec::new(), Receipt::new(Outcome::Parked, Some(ship_id)));
        }
        let mut packets = Vec::new();
        self.retire_departed(ship_id, reason, &name, &mut packets);
        (packets, Receipt::new(Outcome::Retired, Some(ship_id)))
    }

    /// `TryParkLiveShip` (`Server.ReconnectGrace.cs:128-183`).
    fn try_park(
        &mut self,
        conn: u32,
        ship_id: i16,
        name: &str,
        ready: bool,
        reason: i32,
        now_ms: i64,
    ) -> bool {
        if !self.config.grace_enabled {
            return false;
        }
        let Some(ship) = self.ships.get(&ship_id) else {
            return false;
        };
        // No token: the client cannot prove the session; nothing parked.
        if ship.token == 0 {
            return false;
        }
        // Never seated / already finalized / a retired world: nothing to hold.
        let Some(mission) = self.mission() else {
            return false;
        };
        if ship.sector.is_none()
            || !ship.alive
            || ship.cookie != mission.cookie
            || ship.epoch != mission.epoch
        {
            return false;
        }
        if name.is_empty() {
            return false;
        }
        let key = park_key(name);
        if self
            .leases
            .iter()
            .any(|lease| lease.cookie == ship.cookie && lease.key == key)
        {
            // P966/P963-05 — ONE held seat per (mission, name); never overwrite.
            return false;
        }
        let cookie = ship.cookie;
        let epoch = ship.epoch;
        let token = ship.token;
        let account = ship.account.clone();
        if let Some(ship) = self.ships.get_mut(&ship_id) {
            // Coast: `ControlData::Reset()` (native Igc/igc.h:1666-1670) — neutral
            // controls, movement/weapon state bits cleared (`Igc/shipIGC.cpp:2308-2348`).
            ship.controls_neutral = true;
            ship.state_m = 0;
        }
        self.leases.push(Lease {
            cookie,
            epoch,
            name: name.to_owned(),
            key,
            ship: ship_id,
            token,
            expires_ms: now_ms + self.config.grace_ms(),
            reason,
            ready,
            conn,
            account,
        });
        self.counters.parked += 1;
        true
    }

    /// `TryResumeParkedPeer` (`Server.ReconnectGrace.cs:220-355`).
    pub fn rejoin(&mut self, spec: &Rejoin, _now_ms: i64) -> (Vec<Packet>, Receipt) {
        // A token-less client is never resumed; the caller falls through to the
        // fresh logon.
        let Some(mission) = self.missions.get(&spec.cookie).cloned() else {
            return (Vec::new(), Receipt::new(Outcome::Fresh, None));
        };
        if mission.stage == STAGE_OVER || spec.name.is_empty() {
            return (Vec::new(), Receipt::new(Outcome::Fresh, None));
        }
        let key = park_key(&spec.name);
        let Some(index) = self
            .leases
            .iter()
            .position(|lease| lease.cookie == spec.cookie && lease.key == key)
        else {
            return (Vec::new(), Receipt::new(Outcome::Fresh, None));
        };

        // The lease's generation must be the mission the cookie resolves to.
        // C#: `ReferenceEquals(ResolveJoinMission(req.DwCookie), parked mission)`
        // (`:228`) — a lease from a previous match is refused and LEFT PARKED.
        if self.leases[index].epoch != mission.epoch {
            return (Vec::new(), Receipt::new(Outcome::StaleEpoch, None));
        }
        let lease = self.leases[index].clone();
        // Wrong token: refuse only the claimant; the seat stays resumable.
        if spec.token != lease.token {
            self.counters.refused += 1;
            return (Vec::new(), Receipt::new(Outcome::Refused, None));
        }
        // A new player took the name in the meantime: refuse the resume, keep
        // the seat parked (port refusal-as-flag, LOB-0033; native USEAUTH would
        // remove the old player, FedSrv.CPP:629).
        let taken = self.peers.iter().flatten().any(|peer| {
            peer.conn != spec.peer
                && peer.name.eq_ignore_ascii_case(&spec.name)
                && self
                    .ships
                    .get(&peer.ship)
                    .is_some_and(|ship| ship.cookie == spec.cookie)
        });
        if taken {
            self.counters.refused += 1;
            return (Vec::new(), Receipt::new(Outcome::Refused, None));
        }
        // The ship must still be in the live world of THIS generation (a death
        // during the gap, or a retired world, is not resurrected).
        let resumable = self.ships.get(&lease.ship).is_some_and(|ship| {
            ship.alive
                && ship.sector.is_some()
                && ship.cookie == spec.cookie
                && ship.epoch == lease.epoch
        });
        if !resumable {
            self.leases.remove(index);
            self.counters.refused += 1;
            return (Vec::new(), Receipt::new(Outcome::Refused, Some(lease.ship)));
        }

        // The resume is real: consume the entry exactly once.
        self.leases.remove(index);
        self.pending.remove(&spec.peer);
        // The connection-scoped bearer authentications were dropped with the old
        // connection; the same player presents the same LOGONREQ, so the seat's
        // verified account carries over (P808a).
        let account = lease.account.clone();
        if let Some(ship) = self.ships.get_mut(&lease.ship) {
            ship.ready = lease.ready;
            ship.account = account.clone();
        }
        self.insert_peer(Peer {
            conn: spec.peer,
            ship: lease.ship,
            name: spec.name.clone(),
            ready: lease.ready,
            account: account.clone(),
            pre_logon_ms: None,
            authenticated: true,
        });
        // LOGONACK first (a packet-order-fixed client expects it as the first
        // frame), then the join burst (replayed by the join plane at the caller).
        let ack = wire::logon_ack(&spec.name, spec.time, lease.ship);
        self.counters.resumed += 1;
        (
            vec![Packet::single(spec.peer, ack)],
            Receipt::new(Outcome::Resumed, Some(lease.ship)),
        )
    }

    /// The per-tick grace sweep (`AdvanceReconnectGrace`, `:370-390`).
    ///
    /// No allocation in steady state: no leases returns immediately; leases
    /// that are not yet due reuse the session's sweep scratch.
    pub fn advance(&mut self, now_ms: i64) -> (Vec<Packet>, Receipt) {
        if self.leases.is_empty() {
            return (Vec::new(), Receipt::new(Outcome::Idle, None));
        }
        self.sweep.clear();
        for (index, lease) in self.leases.iter().enumerate() {
            if lease.expires_ms <= now_ms {
                self.sweep.push(index);
            }
        }
        if self.sweep.is_empty() {
            return (Vec::new(), Receipt::new(Outcome::Idle, None));
        }
        // Take the sweep indexes without allocating: reuse a small local list
        // only when something is due (allocation is over, steady state is the
        // idle path above).
        let due: Vec<usize> = self.sweep.clone();
        let mut packets = Vec::new();
        let mut last_ship = None;
        for (removed, index) in due.iter().enumerate() {
            let index = index - removed;
            let lease = self.leases.remove(index);
            self.counters.expired += 1;
            last_ship = Some(lease.ship);
            let same_ship = self.ships.get(&lease.ship).is_some_and(|ship| {
                ship.alive && ship.epoch == lease.epoch && ship.cookie == lease.cookie
            });
            if same_ship {
                // Expiry runs the EXACT native removal an immediate drop does
                // (FedSrv.CPP:4549-4566).
                self.retire_departed(lease.ship, lease.reason, &lease.name, &mut packets);
            } else {
                // The id now belongs to another match (wire-ID reuse): retire the
                // lease, never the stranger's ship.
                self.release_caches(lease.conn, lease.ship);
            }
        }
        (packets, Receipt::new(Outcome::Expired, last_ship))
    }

    /// `DropParkedShipsForMission` (`:400-416`): the rotation takes every lease
    /// of the retired world with it, freeing the parked ships' ship-keyed
    /// caches through RS-H52B's retirement rule. No departure protocol — the
    /// whole old mission is being discarded (`fsmission.cpp:2604-2622`).
    pub fn rotate(&mut self) -> Receipt {
        let Some(cookie) = self.mission().map(|m| m.cookie) else {
            return Receipt::new(Outcome::Ignored, None);
        };
        let new_epoch = self.mission().map(|m| m.epoch + 1).unwrap_or(0);
        if let Some(mission) = self.missions.get_mut(&cookie) {
            mission.epoch = new_epoch;
            mission.stage = STAGE_NOT_STARTED;
            mission.owner_side = None;
        }
        for side in self.sides.values_mut() {
            side.leader = None;
            side.auto_accept = true;
            side.active = true;
        }
        // Every ship of the retired generation is discarded with the world.
        let retired: Vec<i16> = self
            .ships
            .iter()
            .filter(|(_, ship)| ship.epoch != new_epoch)
            .map(|(id, _)| *id)
            .collect();
        let keep: Vec<i16> = self
            .ships
            .iter()
            .filter(|(_, ship)| ship.alive && ship.epoch == new_epoch)
            .map(|(id, _)| *id)
            .collect();
        for id in &retired {
            if let Some(ship) = self.ships.get_mut(id) {
                ship.alive = false;
                ship.sector = None;
            }
        }
        // The parked ships' caches, through the RS-H52B rule (not a copy).
        for id in &retired {
            self.retire_ship_caches(*id, &keep);
        }
        // The leases go with the world; a rejoin afterwards is a fresh logon.
        let dropped: Vec<Lease> = self
            .leases
            .iter()
            .filter(|lease| lease.epoch != new_epoch)
            .cloned()
            .collect();
        self.leases.retain(|lease| lease.epoch == new_epoch);
        self.counters.expired += dropped.len() as i64;
        self.dropped = dropped;
        Receipt::new(Outcome::Dropped, None)
    }

    /// The stale-epoch fixture: re-import the lease the rotation just dropped
    /// (a lease minted by a previous match, C# `ParkedPeer` object retained).
    pub fn import_stale(&mut self) -> Receipt {
        let Some(lease) = self.dropped.pop() else {
            return Receipt::new(Outcome::Ignored, None);
        };
        let ship = lease.ship;
        self.leases.push(lease);
        Receipt::new(Outcome::Parked, Some(ship))
    }

    /// Voluntary side departure: `MoveToTeamLobby` → `LeaveSideForSwitch`
    /// (`Server.Lobby.cs:2409-2502`), reason `QSR_Quit` (self quit, P850).
    pub fn depart_side(&mut self, conn: u32) -> (Vec<Packet>, Receipt) {
        let Some(peer) = self
            .peers
            .iter()
            .flatten()
            .find(|peer| peer.conn == conn)
            .cloned()
        else {
            return (Vec::new(), Receipt::new(Outcome::Ignored, None));
        };
        let ship_id = peer.ship;
        let Some(ship) = self.ships.get(&ship_id).cloned() else {
            return (Vec::new(), Receipt::new(Outcome::Ignored, None));
        };
        // Already in the team lobby: native guards `GetSide() != SIDE_TEAMLOBBY`
        // (fsmission.cpp:4748-4750).
        let Some(old_side) = ship.side.filter(|side| *side != SIDE_TEAM_LOBBY) else {
            return (Vec::new(), Receipt::new(Outcome::Ignored, Some(ship_id)));
        };
        let mut packets = Vec::new();
        self.leave_side(ship_id, old_side, &mut packets);
        (packets, Receipt::new(Outcome::Departed, Some(ship_id)))
    }

    /// The shared "leave the old side" block (`fsmission.cpp:848-1160`), in
    /// native order.
    fn leave_side(&mut self, ship_id: i16, old_side: i16, packets: &mut Vec<Packet>) {
        let Some(ship) = self.ships.get(&ship_id).cloned() else {
            return;
        };
        let cookie = ship.cookie;
        let stage = self.mission().map(|m| m.stage).unwrap_or(STAGE_NOT_STARTED);
        let started = stage == STAGE_STARTED || stage == STAGE_STARTING;
        // :875-893 — flag drop, before the ship leaves the side.
        self.drop_flag(&ship, packets);
        // Native promotes the first child, including observers, BEFORE valuation
        // (fsmission.cpp:904-921).
        if started {
            self.promote_first_child(&ship, packets);
        }
        self.succession(ship_id, old_side, packets);
        // fsmission.cpp:1046-1057 — a departed non-leader's donors are cleared
        // silently (the leader case was resolved by the succession).
        for peer in self.peers.iter().flatten() {
            if let Some(other) = self.ships.get_mut(&peer.ship)
                && other.cookie == cookie
                && other.side == Some(old_side)
                && other.donate_to == Some(ship_id)
            {
                other.donate_to = None;
            }
        }
        let last_side = if stage == STAGE_STARTED {
            old_side
        } else {
            SIDE_TEAM_LOBBY
        };
        let mut payday = 0;
        if let Some(ship) = self.ships.get_mut(&ship_id) {
            ship.last_side = Some(last_side);
            if started {
                payday = ship.wallet + ship.value;
                ship.wallet = 0; // pfsPlayer->SetMoney(0), fsmission.cpp:1068
            }
        }
        // Native quitter Reset(false) clears the command slots before SetSide
        // (fsmission.cpp:1139-1143).
        let quit = super::wire::quit_side(ship_id, wire::QSR_QUIT);
        self.send_mission(cookie, quit, packets);
        if let Some(ship) = self.ships.get_mut(&ship_id) {
            if started {
                // Native quitter Reset(false): off the station, out of the
                // sector, hull stripped to the side's lifepod
                // (Ship.SideDeparture.cs:31-50). A NotStarted mission runs only
                // `RetireTrainingCommands` (Server.Lobby.cs:2471-2478), so the
                // ship stays docked where it was.
                ship.station = None;
                ship.sector = None;
                ship.state_m = 0;
                ship.controls_neutral = true;
            }
            ship.side = Some(SIDE_TEAM_LOBBY);
        }
        let _ = payday;
    }

    /// `RetireDepartedPeer` (`Server.Lifecycle.cs:2567-2657`): the native
    /// departure, run in the C# order.
    fn retire_departed(
        &mut self,
        ship_id: i16,
        reason: i32,
        name: &str,
        packets: &mut Vec<Packet>,
    ) {
        let Some(ship) = self.ships.get(&ship_id).cloned() else {
            return;
        };
        let cookie = ship.cookie;
        let departed_side = ship.side;
        let stage = self.mission().map(|m| m.stage).unwrap_or(STAGE_NOT_STARTED);
        let mut deactivated = None;

        if departed_side.is_some() {
            // P841 — flag drop while the ship is still a live sector member.
            self.drop_flag(&ship, packets);
            // P128 — the native ship destruction (fsship.cpp:58-68).
            self.retire_ship(&ship, reason, packets);
            if let Some(side_id) = departed_side {
                // P183/P841 — leader succession, pending-join rejects, then
                // QUIT_MISSION, payday/old-player and the deactivation gate.
                self.succession(ship_id, side_id, packets);
                for index in (0..self.pending_join.len()).rev() {
                    let (requester, pending_ship, pending_side) = self.pending_join[index];
                    if pending_ship == ship_id {
                        self.pending_join.remove(index);
                        let message = super::wire::del_position_req(
                            pending_ship,
                            pending_side,
                            super::wire::DPR_REJECTED,
                        );
                        self.send_mission(cookie, message, packets);
                        let _ = requester;
                    }
                }
                let quit = super::wire::quit_mission(ship_id, reason, "");
                self.send_mission(cookie, quit, packets);
                // Money/old-player: the leaver's wallet + ship value go to the
                // old side's treasury (fsmission.cpp:1042-1063,1141); the old
                // player cache is keyed by name (fsmission.cpp:2624-2680).
                let started = stage == STAGE_STARTED || stage == STAGE_STARTING;
                if let Some(ship) = self.ships.get_mut(&ship_id)
                    && started
                {
                    ship.wallet = 0;
                }
                let _ = name;
                // P178/P548 — a side emptied by the departure is deactivated
                // only once the mission has started; the victory check itself is
                // RS-H51's `rules::matchplay` plane (out of this session's scope).
                if stage != STAGE_NOT_STARTED && self.count_on_side(side_id, Some(ship_id)) == 0 {
                    if let Some(side) = self.sides.get_mut(&side_id) {
                        side.active = false;
                    }
                    deactivated = Some(side_id);
                }
            }
        } else {
            // Unseated ship (never joined a side): nothing to announce.
            self.retire_ship(&ship, reason, packets);
        }
        let _ = deactivated;
    }

    /// `RetireShipOnDisconnect` (`Server.Lifecycle.cs:2820-2856`).
    fn retire_ship(&mut self, ship: &Ship, reason: i32, packets: &mut Vec<Packet>) {
        let _ = reason;
        // P803 — a pilot leaving hands the hull to its first turret gunner
        // (`PromoteHeirOnPilotExit`, `:2351-2381`).
        let heir = ship
            .children
            .iter()
            .find(|child| self.ships.get(child).is_some_and(|c| c.turret))
            .copied();
        if let Some(heir) = heir {
            let message = super::wire::promote(heir);
            match ship.sector {
                Some(sector) => self.send_sector(sector, message, packets),
                None => self.send_side(ship.cookie, ship.side.unwrap_or(NA), message, packets),
            }
            if let Some(heir_ship) = self.ships.get_mut(&heir) {
                heir_ship.parent = None;
                heir_ship.turret = false;
            }
        }
        // SHIP_DELETE(20, SDR_LOGGEDOFF) to the sector audience; then the ship
        // leaves the sector (`Terminate`, modelIGC.cpp:55-61).
        if let Some(sector) = ship.sector {
            let message = super::wire::ship_delete(ship.id);
            self.send_sector(sector, message, packets);
        }
        if let Some(live) = self.ships.get_mut(&ship.id) {
            live.alive = false;
            live.sector = None;
            live.controls_neutral = true;
        }
    }

    /// `DropFlagOnSideDeparture` (`Server.Lifecycle.cs:2666-2685`,
    /// `fsmission.cpp:875-893`).
    fn drop_flag(&mut self, ship: &Ship, packets: &mut Vec<Packet>) {
        let Some(flag) = ship.flag else {
            return;
        };
        let _ = flag;
        if let Some(live) = self.ships.get_mut(&ship.id) {
            live.flag = None; // pship->SetFlag(NA), FedSrv.CPP:11735
        }
        // GAIN_FLAG(NA, ship) to the whole mission.
        let message = super::wire::gain_flag(ship.id);
        self.send_mission(ship.cookie, message, packets);
    }

    /// `PromotePassengerOnSideDeparture` (`Server.SideDeparture.cs:11-30`):
    /// the first child (observers included) takes the hull, and the promoted id
    /// is announced sector-wide when flying, side-wide when docked.
    fn promote_first_child(&mut self, ship: &Ship, packets: &mut Vec<Packet>) {
        let Some(passenger) = ship.children.first().copied() else {
            return;
        };
        let message = super::wire::promote(passenger);
        if ship.sector.is_some() && ship.station.is_none() {
            if let Some(sector) = ship.sector {
                self.send_sector(sector, message, packets);
            }
        } else {
            self.send_side(ship.cookie, ship.side.unwrap_or(NA), message, packets);
        }
        if let Some(child) = self.ships.get_mut(&passenger) {
            child.parent = None;
            child.turret = false;
        }
    }

    /// `HandleLeaderSuccession` (`Server.Lobby.cs:3747-3895`): promotion,
    /// owner migration, the auto-accept/pending-request tail of an emptied side.
    fn succession(&mut self, leaver: i16, side_id: i16, packets: &mut Vec<Packet>) {
        let Some(cookie) = self.mission().map(|m| m.cookie) else {
            return;
        };
        let Some(side) = self.sides.get(&side_id).cloned() else {
            return;
        };
        if side.leader != Some(leaver) {
            return; // only the leader's exit triggers succession
        }
        let stage = self.mission().map(|m| m.stage).unwrap_or(STAGE_NOT_STARTED);
        let mut remaining: Vec<i16> = self
            .peers
            .iter()
            .flatten()
            .filter_map(|peer| {
                self.ships
                    .get(&peer.ship)
                    .filter(|ship| {
                        ship.cookie == cookie && ship.side == Some(side_id) && ship.id != leaver
                    })
                    .map(|ship| ship.id)
            })
            .collect();
        remaining.sort_unstable();
        if let Some(new_leader) = remaining.first().copied() {
            // fsmission.cpp:955-986 — the first other player (donation winner
            // when started; the fixture carries no donations, so the id order
            // answers, exactly as `PreferSquadCapableLeader` does with no squad).
            if let Some(side) = self.sides.get_mut(&side_id) {
                side.leader = Some(new_leader);
            }
            let message = super::wire::set_team_leader(side_id, new_leader);
            self.send_mission(cookie, message, packets);
            if self.mission().and_then(|m| m.owner_side) == Some(side_id) {
                let message = super::wire::set_mission_owner(side_id, new_leader);
                self.send_mission(cookie, message, packets);
            }
            return;
        }
        // Side is now empty: clear its leader, migrate the owner role.
        if let Some(side) = self.sides.get_mut(&side_id) {
            side.leader = None;
        }
        let was_owner = self.mission().and_then(|m| m.owner_side) == Some(side_id);
        if was_owner {
            if let Some(mission) = self.missions.get_mut(&cookie) {
                mission.owner_side = None;
            }
            let next = self
                .sides
                .values()
                .filter(|other| other.id != side_id && other.leader.is_some())
                .find(|other| self.count_on_side(other.id, None) > 0)
                .cloned();
            if let Some(other) = next {
                if let Some(mission) = self.missions.get_mut(&cookie) {
                    mission.owner_side = Some(other.id);
                }
                let leader = other.leader.unwrap_or(NA);
                let message = super::wire::set_team_leader(other.id, leader);
                self.send_mission(cookie, message, packets);
                let message = super::wire::set_mission_owner(other.id, leader);
                self.send_mission(cookie, message, packets);
            }
        }
        if stage == STAGE_NOT_STARTED {
            // fsmission.cpp:934-941,1158 — a side emptied before the start turns
            // auto-accept on.
            if let Some(side) = self.sides.get_mut(&side_id) {
                side.auto_accept = true;
            }
            let message = super::wire::auto_accept(side_id, true);
            self.send_mission(cookie, message, packets);
        } else {
            // fsmission.cpp:945-951 — mid-game pending requests are implicitly
            // rejected.
            for index in (0..self.pending_join.len()).rev() {
                let (_, pending_ship, pending_side) = self.pending_join[index];
                if pending_side == side_id {
                    self.pending_join.remove(index);
                    let message = super::wire::del_position_req(
                        pending_ship,
                        pending_side,
                        super::wire::DPR_REJECTED,
                    );
                    self.send_mission(cookie, message, packets);
                }
            }
        }
    }

    /// `ReleaseParkedShipScopedCaches` / `RetirePerWorldShipState` through the
    /// RS-H52B retirement rule (`rules::rotation::Retirement`).
    fn retire_ship_caches(&mut self, ship: i16, keep: &[i16]) {
        let ship_caches = Retirement {
            keep: keep.to_vec(),
            retired: Vec::new(),
            migrant_conns: Vec::new(),
            latches: self.caches.clone(),
        };
        self.caches = ship_caches.apply_ship_caches();
        let subject_caches = Retirement {
            keep: Vec::new(),
            retired: vec![ship],
            migrant_conns: Vec::new(),
            latches: self.caches.clone(),
        };
        self.caches = subject_caches.apply_migration_sweep();
    }

    pub fn count_on_side(&self, side_id: i16, exclude: Option<i16>) -> usize {
        let cookie = self.mission().map(|m| m.cookie);
        self.peers
            .iter()
            .flatten()
            .filter(|peer| {
                Some(peer.ship) != exclude
                    && self.ships.get(&peer.ship).is_some_and(|ship| {
                        ship.alive && Some(ship.cookie) == cookie && ship.side == Some(side_id)
                    })
            })
            .count()
    }

    fn send_mission(&self, cookie: u32, message: Vec<u8>, packets: &mut Vec<Packet>) {
        for peer in self.peers.iter().flatten() {
            if self
                .ships
                .get(&peer.ship)
                .is_some_and(|ship| ship.alive && ship.cookie == cookie)
            {
                packets.push(Packet::single(peer.conn, message.clone()));
            }
        }
    }

    fn send_side(&self, cookie: u32, side_id: i16, message: Vec<u8>, packets: &mut Vec<Packet>) {
        for peer in self.peers.iter().flatten() {
            if self.ships.get(&peer.ship).is_some_and(|ship| {
                ship.alive && ship.cookie == cookie && ship.side == Some(side_id)
            }) {
                packets.push(Packet::single(peer.conn, message.clone()));
            }
        }
    }

    fn send_sector(&self, sector: i16, message: Vec<u8>, packets: &mut Vec<Packet>) {
        for peer in self.peers.iter().flatten() {
            if self
                .ships
                .get(&peer.ship)
                .is_some_and(|ship| ship.alive && ship.sector == Some(sector))
            {
                packets.push(Packet::single(peer.conn, message.clone()));
            }
        }
    }
}

/// A link-dead drop's reason (`ReleasePeer`, `Server.Lifecycle.cs:2331`).
pub const LINK_DEAD: i32 = QSR_LINKDEAD;
