//! RS-H55 — lobby commands and moderation.
//!
//! The Rust port of the unchanged C# server's lobby/social plane:
//! `Server.Dispatch.cs` CHATMESSAGE (23), VOTE (19), CHATBUOY-free chat
//! routing and the ballot hooks, `Server.DispatchParity.cs`
//! (`TryHandleLobbyChatCommand`: `#ban`, `#list`), `Server.PlayerActivity.cs`
//! (`HandlePlayerReady`, `RecomputeSideReady`), `Server.Lobby.cs`'s
//! `SelectChatTargets`, `FAllReady`, `StartCountdown`, the ballot
//! create/cast/resolve/tally paths and `BroadcastTeamReady`, `Server.Moderation.cs`
//! (`HandleQuitMission`, the moderator branch and `BootAdminPlayer`),
//! `Server.CommandRelay.cs` (`SweepAcceptedCommands`) and the per-peer chat
//! budget (`Server.Dispatch.cs` `TryChargeChatBudget`,
//! `Server.Periodic.cs` refill).
//!
//! The plane layers over the RS-H53 join session and the RS-H54 team plane
//! (both called, never modified except one additive release accessor, justified
//! at its definition).
//!
//! Native authority (`/srv/corpus/Allegiance/src`):
//! `FedSrv/FedSrv.CPP:3355-3599` `ForwardChatMessage` (audience switch,
//! budget gate at `:3372`), `:5127-5231` the chat controls (`#ban` `:5130-5160`,
//! ballot commands `:5164-5196`, `#autoaccept`/`#autobalance` team controls,
//! `#list` `:5223-5229`), `:6989-7015` PLAYER_READY/FORCE_TEAM_READY,
//! `:7597-7622` START_GAME, `:6749-6818` QUIT_MISSION (moderator branch,
//! `TrapHackBoot` reason check, leader boot, locked team settings);
//! `FedSrv/fsmission.cpp:5817-5834` `Ballot::Update`, `:5836-5854`
//! `HasPassed`, `:5847-5865` `CastVote`, `:5867-5875` `AllVotesAreIn`,
//! `:5887-5985` the two `Ballot::Init` shapes, `:5999-6052` the tally and the
//! verdict announcements, `:6182-6188` OfferDraw→AcceptDraw; `:4375-4432`
//! `FAllReady`, `:5452-5529` `SetReady`/`CheckForSideAllReady`,
//! `:1926-1938` `StartCountdown`; `FedSrv.CPP:13695-13732`
//! `CommandChangedEvent`. Each rule is classified in
//! `docs/parity/rs-h55-social.csv`.
//!
//! Pure state plus an injected millisecond clock. No sockets, no threads.

pub mod wire;

use crate::session::join::burst::{
    Packet, STAGE_NOT_STARTED, STAGE_OVER, STAGE_STARTED, STAGE_STARTING,
};
use crate::session::team::TeamSession;
use std::collections::BTreeMap;

// ── wire-level constants (native / C# enum values) ────────────────────────

/// `ChatTarget` (`Igc/igc.h:2729-2739`; C# `Sim/IgcEnums.cs:12-30`).
pub const CHAT_EVERYONE: i32 = 0;
pub const CHAT_LEADERS: i32 = 1;
pub const CHAT_TEAM: i32 = 5;
pub const CHAT_INDIVIDUAL: i32 = 6;
pub const CHAT_INDIVIDUAL_NOFILTER: i32 = 7;
pub const CHAT_WING: i32 = 8;
pub const CHAT_ALL_SECTOR: i32 = 10;
pub const CHAT_FRIENDLY_SECTOR: i32 = 11;
pub const CHAT_GROUP: i32 = 12;
pub const CHAT_GROUP_NOECHO: i32 = 13;

/// `QuitSideReason` (`Wire/QuitSideReason.cs:13-42`, native `Messages.h:789-799`).
pub const QSR_LEADER_BOOTED: i32 = 0;
pub const QSR_OWNER_BOOTED: i32 = 1;
pub const QSR_QUIT: i32 = 8;

/// `BallotType` (`Model/PendingBallot.cs:10-16`, native `fsmission.h:79-83`).
pub const BALLOT_RESIGN: i32 = 1;
pub const BALLOT_OFFER_DRAW: i32 = 2;
pub const BALLOT_ACCEPT_DRAW: i32 = 3;
pub const BALLOT_MUTINY: i32 = 4;

/// `c_cSidesMax = 6` (`Igc/igc.h:507`).
pub const C_SIDES_MAX: usize = 6;
/// Native `NA` (`igc.h:471`).
pub const NA: i16 = -1;
/// Native `SIDE_TEAMLOBBY` (`igc.h:514`).
pub const TEAM_LOBBY: i16 = -2;
/// `OT_ship` / `OT_side` (`IgcObjectType.cs`).
pub const OT_SHIP: i16 = 0;
pub const OT_SIDE: i16 = 12;
/// `c_cidNone` (`igc.h:897`).
pub const CID_NONE: i8 = -1;
/// Native `c_fVoteDuration = 30.0f` (`fsmission.cpp:5887,5894`).
pub const VOTE_DURATION: f64 = 30.0;
/// The briefing countdown (`c_fMissionBriefingCountdown`, 15 s).
pub const BRIEFING_COUNTDOWN: f64 = 15.0;

/// The lopsided rank-balance sentinel (`0x7ffe`), native `MissionParams`.
pub const RANK_BALANCE: i32 = 0x7ffe;

/// The plane's knobs — the C# `ServerConfig`/`GameConfig` values the rules
/// read, plus the two harness seams (npc ship count for the rank threshold and
/// the moderator bearer allow-list).
#[derive(Clone, Debug)]
pub struct Config {
    /// `transport.chatBudgetMax` (default dedicated profile 1000).
    pub chat_budget_max: i32,
    /// `transport.chatBudgetCost` (20, native `c_chatBudgetCost`).
    pub chat_budget_cost: i32,
    /// `transport.chatBudgetRefillPerTick` (5 in the dedicated profile).
    pub chat_budget_refill: i32,
    /// `GameConfig.AutoStart` (`ServerConfig.cs:290`, default true).
    pub auto_start: bool,
    /// `GameConfig.MinPlayersPerTeam` — `RecomputeSideReady`'s floor.
    pub min_players_per_team: i32,
    /// `GameConfig.MaxPlayersPerTeam` — `FAllReady`'s cap.
    pub max_players_per_team: i32,
    /// `GameConfig.MaxTeamImbalance` — `0x7ffe` = rank-balance mode.
    pub max_team_imbalance: i32,
    /// `GameConfig.AllowEmptyTeams` (default true).
    pub allow_empty_teams: bool,
    /// `GameConfig.MinimumPlayersPerTeam` — `FAllReady`'s minimum.
    pub minimum_players_per_team: i32,
    /// `GameConfig.StartCountdownSeconds ?? 15`.
    pub start_countdown_seconds: f64,
    /// The fixture's spawned NPC ships (the rank threshold's divisor counts the
    /// mission's whole ship list, `fsmission.cpp:1405`); this plane has no
    /// sector-model list, so the caller supplies the count.
    pub npc_ships: usize,
    /// `ServerConfig.ModeratorAccounts` (`ServerConfig.cs:1246`) — bearer
    /// secrets, compared fixed-time against the peer's presented CD key
    /// (`Server.Moderation.cs:93-105`).
    pub moderator_accounts: Vec<String>,
    /// `GameConfig.LockTeamSettings` (`ServerConfig.cs:309`) — a locked team's
    /// settings forbid leader boots (`FedSrv.CPP:6802`).
    pub lock_team_settings: bool,
}

impl Default for Config {
    fn default() -> Self {
        Self {
            chat_budget_max: 1000,
            chat_budget_cost: 20,
            chat_budget_refill: 5,
            auto_start: true,
            min_players_per_team: 1,
            max_players_per_team: 100,
            max_team_imbalance: RANK_BALANCE,
            allow_empty_teams: true,
            minimum_players_per_team: 1,
            start_countdown_seconds: BRIEFING_COUNTDOWN,
            npc_ships: 0,
            moderator_accounts: Vec::new(),
            lock_team_settings: false,
        }
    }
}

/// One inbound CHATMESSAGE's routing fields (the client packet's values).
#[derive(Clone, Debug, PartialEq)]
pub struct Chat {
    pub target: i32,
    pub recipient: i16,
    pub message: String,
    pub voice_over: i16,
    pub command_id: i16,
    pub object_model: bool,
    pub oid_target: i16,
    pub ot_target: i16,
}

impl Default for Chat {
    fn default() -> Self {
        Self {
            target: CHAT_EVERYONE,
            recipient: NA,
            message: String::new(),
            voice_over: -1,
            command_id: CID_NONE as i16,
            object_model: false,
            oid_target: NA,
            ot_target: NA,
        }
    }
}

#[derive(Clone, Debug, PartialEq)]
struct Seat {
    peer: u32,
    name: String,
    ship_id: i16,
    side_id: i16,
    sector_id: i16,
    station_id: i16,
    wing_id: i16,
    rank: i16,
}

#[derive(Clone, Debug, PartialEq)]
struct Side {
    id: i16,
    name: String,
    active: bool,
    leader: Option<i16>,
    ready: bool,
    force_ready: bool,
}

#[derive(Clone, Debug, PartialEq)]
struct Pending {
    id: u32,
    kind: i32,
    initiator_ship: i16,
    voting_side: i16,
    excluded_side: i16,
    proposal: String,
    text: String,
    expiration: f64,
    canceled: bool,
    in_favor: [i32; C_SIDES_MAX],
    opposed: [i32; C_SIDES_MAX],
    abstaining: [i32; C_SIDES_MAX],
    eligible: Vec<i16>,
}

impl Pending {
    fn mission_wide(&self) -> bool {
        self.voting_side < 0
    }

    fn add_eligible(&mut self, ship_id: i16, side_id: i16) {
        if side_id < 0 || side_id as usize >= C_SIDES_MAX {
            return;
        }
        self.abstaining[side_id as usize] += 1;
        self.eligible.push(ship_id);
    }

    fn cast(&mut self, ship_id: i16, side_id: i16, agree: bool) -> bool {
        let Some(index) = self.eligible.iter().position(|id| *id == ship_id) else {
            return false;
        };
        self.eligible.remove(index);
        if side_id < 0 || side_id as usize >= C_SIDES_MAX {
            return false;
        }
        let side = side_id as usize;
        if self.abstaining[side] <= 0 {
            return false;
        }
        self.abstaining[side] -= 1;
        if agree {
            self.in_favor[side] += 1;
        } else {
            self.opposed[side] += 1;
        }
        true
    }

    fn all_votes_in(&self) -> bool {
        self.abstaining.iter().all(|count| *count == 0)
    }

    fn has_passed(&self) -> bool {
        for side in 0..C_SIDES_MAX {
            if self.abstaining[side] + self.in_favor[side] + self.opposed[side] == 0 {
                continue;
            }
            if self.in_favor[side] <= self.opposed[side] {
                return false;
            }
        }
        true
    }

    fn should_resolve(&self, now: f64) -> bool {
        !self.canceled && (now > self.expiration || self.all_votes_in())
    }
}

/// One seat as the differential dump reports it (the social plane's fields: the
/// ready flag plus the routing identity).
#[derive(Clone, Debug, PartialEq)]
pub struct SeatRow {
    pub peer: u32,
    pub name: String,
    pub ship_id: i16,
    pub side_id: i16,
    pub sector_id: i16,
    pub station_id: i16,
    pub wing_id: i16,
    pub ready: bool,
}

#[derive(Clone, Debug, PartialEq)]
pub struct SideRow {
    pub id: i16,
    pub active: bool,
    pub ready: bool,
    pub force_ready: bool,
    pub leader_ship_id: Option<i16>,
}

#[derive(Clone, Debug, PartialEq)]
pub struct BallotRow {
    pub id: u32,
    pub kind: i32,
    pub initiator_ship_id: i16,
    pub voting_side_id: i16,
    pub excluded_side_id: i16,
    pub canceled: bool,
    pub in_favor: [i32; C_SIDES_MAX],
    pub opposed: [i32; C_SIDES_MAX],
    pub abstaining: [i32; C_SIDES_MAX],
    pub eligible_ships: Vec<i16>,
    pub expiration_bits: u64,
    pub proposal: String,
    pub ballot_text: String,
}

/// The observable social state after a step.
#[derive(Clone, Debug, PartialEq)]
pub struct State {
    pub stage: i32,
    pub lobby_marks: u64,
    pub owner_side: Option<i16>,
    pub sides: Vec<SideRow>,
    pub seats: Vec<SeatRow>,
    pub budgets: Vec<(u32, i32)>,
    pub ballots: Vec<BallotRow>,
}

/// The lobby/social plane: chat routing and budget, ballots, readiness, the
/// start countdown, moderation and the accepted-command relay.
#[derive(Debug)]
pub struct SocialSession {
    team: TeamSession,
    config: Config,
    now: f64,
    /// The social plane's own stage (native `CFSMission::m_stage`): the team
    /// plane's stage is the join-time snapshot; the countdown transition is
    /// owned here.
    stage: i32,
    adopted: bool,
    seats: BTreeMap<u32, Seat>,
    /// The `_peerShips` insertion order (`Dictionary` enumeration order the C#
    /// broadcasts, ballots and chat routing walk), kept beside the peer-keyed
    /// map the lookups use.
    order: Vec<u32>,
    sides: Vec<Side>,
    owner_side: Option<i16>,
    /// `_chatBudgets` (`Server.cs:497-503`): peer → token budget.
    budgets: BTreeMap<u32, i32>,
    /// `_playerReady` (`Server.cs`): peer → the player's own ready flag.
    ready: BTreeMap<u32, bool>,
    ballots: Vec<Pending>,
    /// `_nextBallotId` (`Server.cs:529`), starting at 0.
    next_ballot_id: u32,
    /// The presented CD key per peer (`LOGONREQ.CDKey`, the bearer-secret
    /// moderator gate).
    credentials: BTreeMap<u32, String>,
    /// `_lastRelayedAcceptedCommand` (`Server.CommandRelay.cs:41-42`).
    relay_latch: BTreeMap<i16, (i16, i16, i16)>,
    /// Each ship's scripted accepted slot (`Ship.AcceptedShipCommandId` +
    /// the wire target triple).
    commands: BTreeMap<i16, (i16, i16, i16)>,
    /// `MarkLobbyDirty` bumps this plane owns (stage changes); the team plane's
    /// own counter is added for the dump.
    extra_dirty: u64,
    /// Reused target scratch (`_acceptedCommandTargets` precedent) so chat
    /// routing allocates nothing steady-state.
    targets: Vec<u32>,
    /// `_startCountdownDeadline` (`Server.Lobby.cs:2127`).
    deadline: Option<f64>,
    /// The last whole second the countdown clock sample (P660) was sent for.
    clock_second: i64,
}

impl SocialSession {
    pub fn new(team: TeamSession, config: Config) -> Self {
        Self {
            team,
            config,
            now: 0.0,
            stage: STAGE_NOT_STARTED,
            adopted: false,
            seats: BTreeMap::new(),
            order: Vec::new(),
            sides: Vec::new(),
            owner_side: None,
            budgets: BTreeMap::new(),
            ready: BTreeMap::new(),
            ballots: Vec::new(),
            next_ballot_id: 0,
            credentials: BTreeMap::new(),
            relay_latch: BTreeMap::new(),
            commands: BTreeMap::new(),
            extra_dirty: 0,
            targets: Vec::new(),
            deadline: None,
            clock_second: 0,
        }
    }

    pub fn team(&self) -> &TeamSession {
        &self.team
    }

    pub fn team_mut(&mut self) -> &mut TeamSession {
        &mut self.team
    }

    /// Advance the plane's clock (`_simNow`); set by the driver before each step.
    pub fn set_now(&mut self, now: f64) {
        self.now = now;
    }

    pub fn stage(&self) -> i32 {
        self.stage
    }

    /// The harness stage seam: a scripted mission stage (the real
    /// NotStarted→Starting→Started transition is the countdown's, above; the
    /// world/economy planes own the launch effects, so the differential flips
    /// the stage between seating and the ballot steps).
    pub fn set_stage(&mut self, stage: i32) {
        self.ensure_adopted();
        self.stage = stage;
    }

    /// Present the `LOGONREQ.CDKey` bearer (the identity seam: the production
    /// path verifies it in RS-H33's admission plane, which this harness drives
    /// directly).
    pub fn set_credential(&mut self, peer: u32, cd_key: &str) {
        self.credentials.insert(peer, cd_key.to_owned());
    }

    /// Adopt the team plane's live seats and sides once — the state the
    /// unchanged server holds after the seats landed.
    pub fn ensure_adopted(&mut self) {
        if self.adopted {
            return;
        }
        // The team plane owns the seat table and the release path; adopting it
        // here is the one-time hand-off (it is a no-op once adopted).
        self.team.ensure_adopted();
        let snapshot = self.team.snapshot();
        self.stage = snapshot.stage;
        self.owner_side = snapshot.mission_owner_side;
        let names: Vec<(i16, String)> = self
            .team
            .join()
            .config()
            .missions
            .first()
            .map(|mission| {
                mission
                    .sides
                    .iter()
                    .map(|side| (side.id, side.name.clone()))
                    .collect()
            })
            .unwrap_or_default();
        self.sides = snapshot
            .sides
            .iter()
            .map(|side| Side {
                id: side.id,
                name: names
                    .iter()
                    .find(|(id, _)| *id == side.id)
                    .map(|(_, name)| name.clone())
                    .unwrap_or_else(|| format!("side{}", side.id)),
                active: side.active,
                leader: side.leader_ship_id,
                ready: side.ready,
                force_ready: side.force_ready,
            })
            .collect();
        self.seats = snapshot
            .seats
            .iter()
            .map(|seat| {
                (
                    seat.peer,
                    Seat {
                        peer: seat.peer,
                        name: seat.name.clone(),
                        ship_id: seat.ship_id,
                        side_id: seat.side_id,
                        sector_id: seat.sector_id,
                        station_id: seat.station_id,
                        wing_id: seat.wing_id,
                        rank: seat.score.rank,
                    },
                )
            })
            .collect();
        self.order = snapshot.seats.iter().map(|seat| seat.peer).collect();
        self.adopted = true;
    }

    /// Re-read the team plane's seats after a release (leader succession and
    /// owner migration happen in that plane); the social readiness flags stay
    /// this plane's.
    fn refresh_seats(&mut self) {
        let snapshot = self.team.snapshot();
        self.owner_side = snapshot.mission_owner_side;
        self.seats = snapshot
            .seats
            .iter()
            .map(|seat| {
                (
                    seat.peer,
                    Seat {
                        peer: seat.peer,
                        name: seat.name.clone(),
                        ship_id: seat.ship_id,
                        side_id: seat.side_id,
                        sector_id: seat.sector_id,
                        station_id: seat.station_id,
                        wing_id: seat.wing_id,
                        rank: seat.score.rank,
                    },
                )
            })
            .collect();
        self.order = snapshot.seats.iter().map(|seat| seat.peer).collect();
        for view in &snapshot.sides {
            if let Some(side) = self.sides.iter_mut().find(|side| side.id == view.id) {
                side.active = view.active;
                side.leader = view.leader_ship_id;
            }
        }
    }

    /// H69J refreshes the existing H54 seat projection after host admission.
    /// This accessor preserves H55 budgets, readiness and countdown history.
    pub fn refresh_live_seats(&mut self) {
        self.ensure_adopted();
        self.refresh_seats();
    }

    fn seat(&self, peer: u32) -> Option<&Seat> {
        self.seats.get(&peer)
    }

    fn seat_of_ship(&self, ship_id: i16) -> Option<&Seat> {
        self.seats.values().find(|seat| seat.ship_id == ship_id)
    }

    fn side(&self, side_id: i16) -> Option<&Side> {
        self.sides.iter().find(|side| side.id == side_id)
    }

    fn side_mut(&mut self, side_id: i16) -> Option<&mut Side> {
        self.sides.iter_mut().find(|side| side.id == side_id)
    }

    fn peers_on_side(&mut self, side_id: i16) -> Vec<u32> {
        self.targets.clear();
        for peer in &self.order {
            if let Some(seat) = self.seats.get(peer)
                && seat.side_id == side_id
            {
                self.targets.push(*peer);
            }
        }
        self.targets.clone()
    }

    fn is_owner_peer(&self, peer: u32) -> bool {
        let Some(seat) = self.seat(peer) else {
            return false;
        };
        let Some(owner) = self.owner_side else {
            return false;
        };
        if seat.side_id != owner {
            return false;
        }
        self.side(owner).and_then(|side| side.leader) == Some(seat.ship_id)
    }

    /// RS-H56 accessor for the existing paid relay operation. Flight wing
    /// changes share this exact connection budget with chat/team commands;
    /// exposing the operation avoids a second budget store or copied policy.
    pub fn charge_flight_relay(&mut self, peer: u32) -> bool {
        self.charge(peer, true)
    }

    /// `TryChargeChatBudget` (`Server.Dispatch.cs:2509-2527`): bPay charges the
    /// cost, floors the debt at `-cost`; bPay=false only tests `budget >= 0`.
    fn charge(&mut self, peer: u32, pay: bool) -> bool {
        let budget = *self
            .budgets
            .get(&peer)
            .unwrap_or(&self.config.chat_budget_max);
        let (send, next) = if pay {
            let send = budget >= self.config.chat_budget_cost;
            (
                send,
                (budget - self.config.chat_budget_cost).max(-self.config.chat_budget_cost),
            )
        } else {
            (budget >= 0, budget)
        };
        self.budgets.insert(peer, next);
        send
    }

    fn broadcast_mission(&mut self, message: &[u8]) -> Vec<Packet> {
        let mut out = Vec::with_capacity(self.order.len());
        for peer in &self.order {
            out.push(Packet::single(*peer, message.to_vec()));
        }
        out
    }

    fn broadcast_side(&mut self, side_id: i16, message: &[u8]) -> Vec<Packet> {
        let mut out = Vec::new();
        for peer in &self.order {
            if let Some(seat) = self.seats.get(peer)
                && seat.side_id == side_id
            {
                out.push(Packet::single(*peer, message.to_vec()));
            }
        }
        out
    }

    /// A private no-filter reply to one sender (`SendBallotReply`).
    fn reply(&self, peer: u32, ship_id: i16, text: &str) -> Packet {
        Packet::single(
            peer,
            wire::chat_message(
                -1, // native SendChatf(NULL, ...): no sender ship (`Server.Lobby.cs:2729`)
                CHAT_INDIVIDUAL_NOFILTER,
                ship_id,
                -1,
                CID_NONE,
                false,
                NA,
                NA,
                text,
            ),
        )
    }

    // ── chat ──────────────────────────────────────────────────────────────

    /// Relay one inbound CHATMESSAGE exactly as `Server.Dispatch.cs` does:
    /// admin-cheat/lobby/ballot command hooks first (consuming), then the
    /// per-peer budget, then the audience switch, then a re-encoded relay with
    /// the sender's own ship id stamped.
    pub fn chat(&mut self, peer: u32, chat: &Chat) -> Vec<Packet> {
        self.ensure_adopted();
        // Only the sender's two routing scalars are needed: the whole chat path
        // stays allocation-free until an accepted relay builds its packet.
        let Some((ship_id, side_id)) = self.seat(peer).map(|seat| (seat.ship_id, seat.side_id))
        else {
            return Vec::new();
        };
        // P554's admin-cheat hook runs first in C#; this plane has no cheat
        // tokens configured (the privilege gate itself is RS-H33/P655's), so
        // every line falls through — exactly the default-off C# server.
        if let Some(packets) = self.lobby_chat_command(peer, ship_id, side_id, chat) {
            return packets;
        }
        if let Some(packets) = self.ballot_command(peer, ship_id, side_id, &chat.message) {
            return packets;
        }
        if !self.charge(peer, chat.target != CHAT_GROUP_NOECHO) {
            return Vec::new();
        }
        self.targets.clear();
        self.select_targets(side_id, chat);
        if self.targets.is_empty() {
            return Vec::new();
        }
        let body = wire::chat_message(
            ship_id,
            chat.target,
            chat.recipient,
            chat.voice_over,
            chat.command_id as i8,
            chat.object_model,
            chat.oid_target,
            chat.ot_target,
            &chat.message,
        );
        let mut out = Vec::with_capacity(self.targets.len());
        for index in 0..self.targets.len() {
            out.push(Packet::single(self.targets[index], body.clone()));
        }
        out
    }

    /// `Server.Lobby.cs:4114-4208` `SelectChatTargets` into the reused scratch.
    fn select_targets(&mut self, sender_side: i16, chat: &Chat) {
        match chat.target {
            CHAT_EVERYONE => {
                for peer in &self.order {
                    self.targets.push(*peer);
                }
            }
            CHAT_TEAM => {
                for peer in &self.order {
                    if let Some(seat) = self.seats.get(peer)
                        && seat.side_id == sender_side
                    {
                        self.targets.push(*peer);
                    }
                }
            }
            CHAT_INDIVIDUAL | CHAT_INDIVIDUAL_NOFILTER | CHAT_GROUP | CHAT_GROUP_NOECHO => {
                // Group/GroupNoEcho are the native rewrite to CHAT_INDIVIDUAL
                // (`FedSrv.CPP:3531-3536`).
                for peer in &self.order {
                    if let Some(seat) = self.seats.get(peer)
                        && seat.ship_id == chat.recipient
                        && seat.side_id == sender_side
                    {
                        self.targets.push(*peer);
                    }
                }
            }
            CHAT_ALL_SECTOR => {
                for peer in &self.order {
                    if let Some(seat) = self.seats.get(peer)
                        && seat.sector_id == chat.recipient
                    {
                        self.targets.push(*peer);
                    }
                }
            }
            CHAT_FRIENDLY_SECTOR => {
                for peer in &self.order {
                    if let Some(seat) = self.seats.get(peer)
                        && seat.sector_id == chat.recipient
                        && seat.side_id == sender_side
                    {
                        self.targets.push(*peer);
                    }
                }
            }
            CHAT_LEADERS => {
                let leaders: Vec<i16> = self.sides.iter().filter_map(|side| side.leader).collect();
                for peer in &self.order {
                    if let Some(seat) = self.seats.get(peer)
                        && leaders.contains(&seat.ship_id)
                    {
                        self.targets.push(*peer);
                    }
                }
            }
            CHAT_WING => {
                for peer in &self.order {
                    if let Some(seat) = self.seats.get(peer)
                        && seat.side_id == sender_side
                        && seat.wing_id == chat.recipient
                    {
                        self.targets.push(*peer);
                    }
                }
            }
            _ => {}
        }
    }

    /// `TryHandleLobbyChatCommand` (`Server.DispatchParity.cs:14-88`): the
    /// owner `#ban` (team-lobby boot) and the private `#list` help reply.
    /// Returns `Some(packets)` when the line was consumed.
    fn lobby_chat_command(
        &mut self,
        peer: u32,
        ship_id: i16,
        side_id: i16,
        chat: &Chat,
    ) -> Option<Vec<Packet>> {
        let text = chat.message.as_str();
        if self.is_owner_peer(peer) && starts_with_case_insensitive(text, "#ban ") {
            // Native `#ban: <name>` (`FedSrv.CPP:5130-5160`): an exact
            // case-insensitive name match among team-lobby players only.
            let wanted = &text[5..];
            let target = self
                .order
                .iter()
                .filter_map(|peer| self.seats.get(peer))
                .find(|seat| seat.side_id < 0 && seat.name.eq_ignore_ascii_case(wanted))
                .cloned();
            if let Some(target) = target {
                return Some(self.boot(&target, QSR_OWNER_BOOTED, ""));
            }
            return Some(Vec::new());
        }
        if self.stage != STAGE_STARTED || side_id < 0 {
            return None;
        }
        self.side(side_id)?;
        if ballot_command(text, "#list") {
            return Some(vec![self.reply(
                peer,
                ship_id,
                "#draw | #resign | #autoaccept | #autobalance [1|2|a|n] | #ban | #mutiny",
            )]);
        }
        None
    }

    /// `TryHandleBallotCommand` (`Server.Lobby.cs:2677-2718`), gated on a
    /// STARTED mission and a real side (`FedSrv.CPP:5164-5168`). Returns
    /// `Some(packets)` when the line was a ballot command (it is then never
    /// forwarded as chat, native `bForward = false`).
    fn ballot_command(
        &mut self,
        peer: u32,
        ship_id: i16,
        side_id: i16,
        message: &str,
    ) -> Option<Vec<Packet>> {
        if self.stage != STAGE_STARTED || side_id < 0 || self.side(side_id).is_none() {
            return None;
        }
        if ballot_command(message, "#resign") {
            if !self.has_ballot(BALLOT_RESIGN) {
                return Some(self.create_ballot(peer, ship_id, side_id, BALLOT_RESIGN));
            }
            return Some(vec![self.reply(
                peer,
                ship_id,
                "Resign vote already in progress...",
            )]);
        }
        if ballot_command(message, "#draw") {
            if !self.has_ballot(BALLOT_OFFER_DRAW) {
                return Some(self.create_ballot(peer, ship_id, side_id, BALLOT_OFFER_DRAW));
            }
            return Some(vec![self.reply(
                peer,
                ship_id,
                "Draw vote already in progress...",
            )]);
        }
        if ballot_command(message, "#mutiny") {
            let leader = self.side(side_id).and_then(|side| side.leader);
            if leader == Some(ship_id) {
                // "leader cant mutiny" (`FedSrv.CPP:5186`): silently consumed.
                return Some(Vec::new());
            }
            if !self.has_ballot(BALLOT_MUTINY) {
                return Some(self.create_ballot(peer, ship_id, side_id, BALLOT_MUTINY));
            }
            return Some(vec![self.reply(
                peer,
                ship_id,
                "Mutiny vote already in progress...",
            )]);
        }
        None
    }

    fn has_ballot(&self, kind: i32) -> bool {
        self.ballots.iter().any(|ballot| ballot.kind == kind)
    }

    /// `CreateBallotFromChat` (`Server.Lobby.cs:2741-2779`): eligible voters are
    /// every seated player on the proposer's side; the proposer votes yes after
    /// the BALLOT announcement.
    fn create_ballot(&mut self, peer: u32, ship_id: i16, side_id: i16, kind: i32) -> Vec<Packet> {
        let name = match self.seat(peer) {
            Some(seat) if !seat.name.is_empty() => seat.name.clone(),
            _ => format!("Ship {ship_id}"),
        };
        let (proposal, text) = match kind {
            BALLOT_MUTINY => (
                format!("{name}'s proposal to mutiny"),
                format!("{name} has proposed to mutiny.  "),
            ),
            BALLOT_RESIGN => (
                format!("{name}'s proposal to resign"),
                format!("{name} has proposed resigning.  "),
            ),
            _ => (
                format!("{name}'s proposal to offer a draw"),
                format!("{name} has proposed offering a draw.  "),
            ),
        };
        let mut ballot = Pending {
            id: self.next_ballot_id,
            kind,
            initiator_ship: ship_id,
            voting_side: side_id,
            excluded_side: NA,
            proposal,
            text,
            expiration: self.now + VOTE_DURATION,
            canceled: false,
            in_favor: [0; C_SIDES_MAX],
            opposed: [0; C_SIDES_MAX],
            abstaining: [0; C_SIDES_MAX],
            eligible: Vec::new(),
        };
        self.next_ballot_id = self.next_ballot_id.wrapping_add(1);
        let voters: Vec<(i16, i16)> = self
            .order
            .iter()
            .filter_map(|peer| self.seats.get(peer))
            .filter(|seat| seat.side_id == side_id)
            .map(|seat| (seat.ship_id, seat.side_id))
            .collect();
        for (ship_id, voter_side) in voters {
            ballot.add_eligible(ship_id, voter_side);
        }
        self.ballots.push(ballot);
        let mut out = {
            let ballot = self.ballots.last().expect("just pushed").clone();
            self.broadcast_ballot(&ballot)
        };
        if let Some(last) = self.ballots.last_mut() {
            last.cast(ship_id, side_id, true);
        }
        out.shrink_to_fit();
        out
    }

    /// `CreateAcceptDrawBallot` (`Server.Lobby.cs:2786-2817`).
    fn create_accept_draw_ballot(&mut self, offering_side: i16) -> Vec<Packet> {
        let side_name = self
            .side(offering_side)
            .map(|side| side.name.clone())
            .unwrap_or_else(|| format!("side{offering_side}"));
        let mut ballot = Pending {
            id: self.next_ballot_id,
            kind: BALLOT_ACCEPT_DRAW,
            initiator_ship: NA,
            voting_side: NA,
            excluded_side: offering_side,
            proposal: format!("{side_name}'s offer of a draw"),
            text: format!("{side_name} has offered a draw.  "),
            expiration: self.now + VOTE_DURATION,
            canceled: false,
            in_favor: [0; C_SIDES_MAX],
            opposed: [0; C_SIDES_MAX],
            abstaining: [0; C_SIDES_MAX],
            eligible: Vec::new(),
        };
        self.next_ballot_id = self.next_ballot_id.wrapping_add(1);
        let voters: Vec<(i16, i16, bool)> = self
            .order
            .iter()
            .filter_map(|peer| self.seats.get(peer))
            .map(|seat| {
                let active = self
                    .side(seat.side_id)
                    .map(|side| side.active)
                    .unwrap_or(false);
                (seat.ship_id, seat.side_id, active)
            })
            .collect();
        for (ship_id, side_id, active) in voters {
            if side_id < 0 || side_id == offering_side || !active {
                continue;
            }
            ballot.add_eligible(ship_id, side_id);
        }
        self.ballots.push(ballot);
        let ballot = self.ballots.last().expect("just pushed").clone();
        self.broadcast_ballot(&ballot)
    }

    fn broadcast_ballot(&mut self, ballot: &Pending) -> Vec<Packet> {
        let body = wire::ballot(
            &ballot.text,
            if ballot.mission_wide() {
                OT_SIDE
            } else {
                OT_SHIP
            },
            if ballot.mission_wide() {
                ballot.excluded_side
            } else {
                ballot.initiator_ship
            },
            ballot.id as i16,
            (ballot.expiration * 1000.0) as u32,
            ballot.kind == BALLOT_MUTINY,
        );
        if ballot.mission_wide() {
            self.broadcast_mission(&body)
        } else {
            self.broadcast_side(ballot.voting_side, &body)
        }
    }

    /// `Ballot::CastVote` through the mission's ballot list — read-only when
    /// nothing matches (P884b: a VOTE never creates the list).
    pub fn vote(&mut self, peer: u32, ballot_id: u32, agree: bool) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(voter) = self.seat(peer).cloned() else {
            return Vec::new();
        };
        let Some(ballot) = self
            .ballots
            .iter_mut()
            .find(|ballot| ballot.id == ballot_id)
        else {
            return Vec::new();
        };
        let _ = ballot.cast(voter.ship_id, voter.side_id, agree);
        Vec::new()
    }

    /// The per-tick driver (`SimPass` order): start-countdown expiry, the
    /// periodic chat-budget refill, then ballot resolution.
    pub fn tick(&mut self, now: f64) -> Vec<Packet> {
        // No adoption here: `tick` may run before the first social message, and
        // the plane must adopt the seats as they are when that message arrives.
        self.now = now;
        let mut out = Vec::new();
        // `AdvanceStartCountdowns` (`Server.Lobby.cs:2159-2171`): strict expiry.
        if self.stage == STAGE_STARTING {
            // The countdown deadline is recorded below by `start_countdown`.
            if let Some(target) = self.deadline
                && now > target
            {
                self.stage = STAGE_STARTED;
                self.extra_dirty += 1;
                out.extend(self.broadcast_mission(&crate::session::join::burst::enter_game()));
                out.extend(self.broadcast_mission(&wire::mission_stage(STAGE_STARTED)));
                self.deadline = None;
            }
        }
        // P660's absolute-clock sample while a start countdown is armed
        // (`Server.Broadcast.cs:220-228`, a port adaptation): one PING per whole
        // second to the mission.
        if self.deadline.is_some() {
            let second = now.floor() as i64;
            if second > self.clock_second {
                self.clock_second = second;
                let mut ping = vec![0u8; crate::wire::messages::Ping::FIXED_SIZE];
                crate::wire::messages::Ping {
                    time_client: 0,
                    time_server: (now * 1000.0) as u32,
                    fmg: 0,
                }
                .encode(&mut ping)
                .expect("ping fits");
                out.extend(self.broadcast_mission(&ping));
            }
        }
        // `AdvancePeriodicRules` (`Server.Periodic.cs:33-42`): one refill per
        // tick for connected players of a mission below STAGE_OVER.
        if self.stage < STAGE_OVER {
            let keys: Vec<u32> = self.budgets.keys().copied().collect();
            for peer in keys {
                if self.seats.contains_key(&peer) {
                    let budget = self.budgets[&peer];
                    self.budgets.insert(
                        peer,
                        (budget + self.config.chat_budget_refill).min(self.config.chat_budget_max),
                    );
                }
            }
        }
        self.resolve_ballots(&mut out);
        out
    }

    /// `ResolveBallots` (`Server.Lobby.cs:2861-2881`) in reverse list order.
    fn resolve_ballots(&mut self, out: &mut Vec<Packet>) {
        for index in (0..self.ballots.len()).rev() {
            let ballot = self.ballots[index].clone();
            if ballot.canceled {
                self.ballots.remove(index);
                continue;
            }
            if !ballot.should_resolve(self.now) {
                continue;
            }
            let passed = ballot.has_passed();
            let announcement = format!(
                "{} {}  {}",
                ballot.proposal,
                if passed {
                    "has passed."
                } else {
                    "has been defeated."
                },
                self.tally_string(&ballot)
            );
            out.extend(self.announce_ballot(&ballot, &announcement));
            let kind = ballot.kind;
            let voting_side = ballot.voting_side;
            self.ballots.remove(index);
            // `OfferDrawBallot::OnPassed` sends through the PASSING ballot's
            // chat target (CHAT_TEAM, the offering side) and then opens the
            // AcceptDraw ballot (`fsmission.cpp:6182-6188`). Mutiny/Resign/
            // AcceptDraw pass effects transfer leadership, deactivate a side or
            // end the match — the RS-H54 team plane's SetLeader/DeactivateSide
            // and the world plane's game-over.
            if passed && kind == BALLOT_OFFER_DRAW && self.stage == STAGE_STARTED {
                let offering = voting_side;
                out.extend(
                    self.announce_ballot(&ballot, "A draw is being offered to the other teams."),
                );
                out.extend(self.create_accept_draw_ballot(offering));
            }
        }
    }

    /// What the ballot's chat target resolves to (`Ballot::OnPassed/Failed`):
    /// the voting side for a side-scoped ballot, the whole mission otherwise.
    fn announce_ballot(&mut self, ballot: &Pending, text: &str) -> Vec<Packet> {
        self.announce_text(
            if ballot.mission_wide() {
                CHAT_EVERYONE
            } else {
                CHAT_TEAM
            },
            if ballot.mission_wide() {
                NA
            } else {
                ballot.voting_side
            },
            text,
        )
    }

    fn announce_text(&mut self, target: i32, recipient: i16, text: &str) -> Vec<Packet> {
        let body = wire::chat_message(-1, target, recipient, -1, 0, false, 0, 0, text);
        if target == CHAT_EVERYONE {
            self.broadcast_mission(&body)
        } else {
            self.broadcast_side(recipient, &body)
        }
    }

    /// `Ballot::GetTallyString` (`fsmission.cpp:5999-6034`).
    fn tally_string(&self, ballot: &Pending) -> String {
        let mut out = String::new();
        let mut first = true;
        for side in 0..C_SIDES_MAX {
            if ballot.abstaining[side] + ballot.in_favor[side] + ballot.opposed[side] == 0 {
                continue;
            }
            out.push_str(if first { "(" } else { ", " });
            first = false;
            if ballot.mission_wide() {
                out.push_str(
                    &self
                        .sides
                        .iter()
                        .find(|entry| entry.id == side as i16)
                        .map(|entry| entry.name.clone())
                        .unwrap_or_else(|| format!("side{side}")),
                );
                out.push(':');
            }
            if ballot.in_favor[side] > 0 {
                out.push_str(&format!(" {} for", ballot.in_favor[side]));
            }
            if ballot.opposed[side] > 0 {
                out.push_str(&format!(" {} against", ballot.opposed[side]));
            }
            if ballot.abstaining[side] > 0 {
                out.push_str(&format!(" {} abstained", ballot.abstaining[side]));
            }
        }
        if !first {
            out.push(')');
        }
        out
    }

    // ── ready / start ────────────────────────────────────────────────────

    /// `HandlePlayerReady` (`Server.PlayerActivity.cs:14-34`): charge first,
    /// then relay the sender's own ship id to the whole mission, then recompute
    /// its side's aggregate.
    pub fn player_ready(&mut self, peer: u32, ready: bool) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(seat) = self.seat(peer).cloned() else {
            return Vec::new();
        };
        if !self.charge(peer, true) {
            return Vec::new();
        }
        self.ready.insert(peer, ready);
        let body = wire::player_ready(ready, seat.ship_id);
        let mut out = self.broadcast_mission(&body);
        self.recompute_side_ready(seat.side_id, &mut out);
        out
    }

    /// `HandlePlayerReady`'s FORCE_TEAM_READY branch (`Server.Dispatch.cs:1267-1321`):
    /// the sender must lead the named (own) side; the relay precedes the
    /// recompute (`FedSrv.CPP:7003-7010`).
    pub fn force_team_ready(&mut self, peer: u32, side_id: i16, force_ready: bool) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(seat) = self.seat(peer).cloned() else {
            return Vec::new();
        };
        if seat.side_id != side_id {
            return Vec::new();
        }
        let Some(side) = self.side(side_id) else {
            return Vec::new();
        };
        if side.leader != Some(seat.ship_id) {
            return Vec::new();
        }
        if !self.charge(peer, true) {
            return Vec::new();
        }
        let body = wire::force_team_ready(side_id, force_ready);
        let mut out = self.broadcast_mission(&body);
        if let Some(side) = self.side_mut(side_id) {
            side.force_ready = force_ready;
        }
        self.recompute_side_ready(side_id, &mut out);
        out
    }

    /// `RecomputeSideReady` (`Server.Lobby.cs:1827-1882` / native
    /// `CheckForSideAllReady`, `fsmission.cpp:5498-5529`).
    fn recompute_side_ready(&mut self, side_id: i16, out: &mut Vec<Packet>) {
        let peers: Vec<u32> = self.peers_on_side(side_id);
        if self.side(side_id).is_none() {
            return;
        }
        let new_ready = if (peers.len() as i32) < self.config.min_players_per_team.max(1) {
            false
        } else if self.side(side_id).is_some_and(|side| side.force_ready) {
            true
        } else {
            peers
                .iter()
                .all(|peer| self.ready.get(peer).copied().unwrap_or(false))
        };
        let Some(side) = self.side_mut(side_id) else {
            return;
        };
        if side.ready == new_ready {
            return;
        }
        side.ready = new_ready;
        let body = wire::team_ready(side_id, new_ready);
        out.extend(self.broadcast_mission(&body));
        self.try_auto_start(out);
    }

    /// `TryAutoStart` (`Server.Lobby.cs:1935-1973`): the port's occupied-side
    /// readiness gate (P180 policy) plus the native `FAllReady` balance check.
    fn try_auto_start(&mut self, out: &mut Vec<Packet>) {
        if self.stage != STAGE_NOT_STARTED || !self.config.auto_start {
            return;
        }
        let occupied_ready = self
            .sides
            .iter()
            .filter(|side| self.seats.values().any(|seat| seat.side_id == side.id))
            .all(|side| side.ready);
        if !occupied_ready {
            return;
        }
        if !self.f_all_ready() && !self.config.allow_empty_teams {
            return;
        }
        self.start_countdown(self.config.start_countdown_seconds, out);
    }

    /// `FAllReady` (`Server.Lobby.cs:2003-2040`, native `fsmission.cpp:4375-4432`):
    /// the balance check only.
    fn f_all_ready(&self) -> bool {
        let mut min_players = self.config.max_players_per_team;
        let mut max_players = 0;
        let mut min_rank = 1_000_000;
        let mut max_rank = 1;
        for side in &self.sides {
            let mut count = 0;
            let mut rank_sum = 0;
            for seat in self.seats.values() {
                if seat.side_id != side.id {
                    continue;
                }
                count += 1;
                rank_sum += i32::from(seat.rank.max(1));
            }
            if self.config.allow_empty_teams && count == 0 && !side.active {
                continue;
            }
            if count < min_players {
                min_players = count;
            }
            if count > max_players {
                max_players = count;
            }
            if rank_sum < min_rank {
                min_rank = rank_sum;
            }
            if rank_sum > max_rank {
                max_rank = rank_sum;
            }
        }
        let threshold = self.rank_threshold();
        if min_players < self.config.minimum_players_per_team
            || max_players > self.config.max_players_per_team
            || min_players + self.config.max_team_imbalance < max_players
            || (self.config.max_team_imbalance == RANK_BALANCE && max_rank - min_rank > threshold)
        {
            return false;
        }
        true
    }

    /// `GetRankThreshold` (`Server.Lobby.cs:2058-2078`).
    fn rank_threshold(&self) -> i32 {
        let ship_count = self.seats.len() + self.config.npc_ships;
        let mut highest: i32 = 1;
        let mut total: i32 = 0;
        for seat in self.seats.values() {
            let rank = i32::from(seat.rank);
            if rank > highest {
                highest = rank;
            }
            total += rank;
        }
        let average = if ship_count > 0 {
            total / ship_count as i32
        } else {
            0
        };
        highest + (average * average) / (highest + average)
    }

    /// `StartCountdownAt` (`Server.Lobby.cs:2113-2138`): stage, lobby dirty,
    /// `MISSION_STAGE(Starting)` to the mission, then the PING + SET_START_TIME
    /// countdown packet.
    fn start_countdown(&mut self, seconds: f64, out: &mut Vec<Packet>) {
        if self.stage != STAGE_NOT_STARTED {
            return;
        }
        self.stage = STAGE_STARTING;
        self.extra_dirty += 1;
        self.deadline = Some(self.now + seconds);
        self.clock_second = self.now.floor() as i64;
        out.extend(self.broadcast_mission(&wire::mission_stage(STAGE_STARTING)));
        let pair = wire::countdown_packet(
            (self.now * 1000.0) as u32,
            ((self.now + seconds) * 1000.0) as u32,
        );
        let mut packet = Vec::with_capacity(self.order.len());
        for peer in &self.order {
            packet.push(Packet::new(*peer, pair.clone()));
        }
        out.extend(packet);
    }

    /// `FM_C_START_GAME` (`Server.Dispatch.cs:1322-1359`, native
    /// `FedSrv.CPP:7597-7622`): owner + STAGE_NOTSTARTED + FAllReady.
    pub fn start_game(&mut self, peer: u32) -> Vec<Packet> {
        self.ensure_adopted();
        if self.seat(peer).is_none() {
            return Vec::new();
        }
        if !self.is_owner_peer(peer) || self.stage != STAGE_NOT_STARTED {
            return Vec::new();
        }
        if !self.f_all_ready() {
            return Vec::new();
        }
        let mut out = Vec::new();
        self.start_countdown(BRIEFING_COUNTDOWN, &mut out);
        out
    }

    // ── moderation ───────────────────────────────────────────────────────

    fn is_moderator(&self, peer: u32) -> bool {
        if self.config.moderator_accounts.is_empty() {
            return false;
        }
        let Some(presented) = self.credentials.get(&peer) else {
            return false;
        };
        if presented.is_empty() {
            return false;
        }
        self.config
            .moderator_accounts
            .iter()
            .any(|account| fixed_time_equals(account, presented))
    }

    /// The release tail shared by the quit and lobby-ban boots: the guaranteed
    /// `QUIT_MISSION` notice to the leaver, then the `SHIP_DELETE(20,
    /// SDR_LOGGEDOFF)` sector audience (`Server.Lifecycle.cs:2837-2856`), then
    /// the team plane's release (leader succession, pending-request rejects and
    /// the whole-mission `QUIT_MISSION(124)`).
    fn boot(&mut self, target: &Seat, reason: i32, message: &str) -> Vec<Packet> {
        let mut out = vec![Packet::single(
            target.peer,
            wire::quit_mission(target.ship_id, reason, message),
        )];
        let same_sector: Vec<u32> = self
            .order
            .iter()
            .filter_map(|peer| self.seats.get(peer))
            .filter(|seat| seat.peer != target.peer && seat.sector_id == target.sector_id)
            .map(|seat| seat.peer)
            .collect();
        if !same_sector.is_empty() {
            let delete = wire::ship_delete(target.ship_id, 4); // SdrLoggedOff
            for peer in same_sector {
                out.push(Packet::single(peer, delete.clone()));
            }
        }
        out.extend(self.team.release_with_reason(target.peer, reason));
        // `ReleasePeer` drops the peer's chat budget and ready flag
        // (`Server.Lifecycle.cs:2432` `RemoveChatBudget`).
        self.budgets.remove(&target.peer);
        self.ready.remove(&target.peer);
        self.refresh_seats();
        out
    }

    /// `HandleQuitMission` (`Server.Moderation.cs:25-66`, native
    /// `FedSrv.CPP:6749-6818`): the moderator branch, the exact-reason
    /// `TrapHackBoot`, the leader/self gate and the locked-team-settings gate.
    pub fn quit_mission(
        &mut self,
        peer: u32,
        ship_id: i16,
        reason: i32,
        message: &str,
    ) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(sender) = self.seat(peer).cloned() else {
            return Vec::new();
        };
        let Some(target) = self.seat_of_ship(ship_id).cloned() else {
            return Vec::new();
        };
        let is_self = target.peer == peer;
        if self.is_moderator(peer) {
            return self.boot(&target, reason, message);
        }
        if reason != if is_self { QSR_QUIT } else { QSR_LEADER_BOOTED } {
            return Vec::new();
        }
        if !is_self {
            if sender.side_id < 0 {
                return Vec::new();
            }
            let Some(side) = self.side(sender.side_id) else {
                return Vec::new();
            };
            if target.side_id != sender.side_id || side.leader != Some(sender.ship_id) {
                return Vec::new();
            }
            if self.config.lock_team_settings {
                return Vec::new();
            }
        }
        self.boot(&target, reason, message)
    }

    // ── delegated team actions (charged, like the C# handlers) ───────────

    /// `FM_CS_AUTO_ACCEPT` (52), delegated to the team plane with the P654
    /// charge the C# handler takes after its leader gate
    /// (`Server.Dispatch.cs:1736-1744`).
    pub fn auto_accept(&mut self, peer: u32, accept: bool) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(seat) = self.seat(peer).cloned() else {
            return Vec::new();
        };
        let leader = self
            .side(seat.side_id)
            .is_some_and(|side| side.leader == Some(seat.ship_id));
        if !leader {
            return Vec::new();
        }
        if !self.charge(peer, true) {
            return Vec::new();
        }
        let out = self.team.auto_accept(peer, accept);
        self.refresh_seats();
        out
    }

    /// `FM_C_POSITIONREQ` (39)'s seated side switch, delegated to the team plane
    /// with the same charge (`Server.Dispatch.cs:1067-1078`); the initial
    /// side-select request (a peer with no ship yet) is not charged.
    pub fn switch_side(&mut self, peer: u32, side_id: i16) -> Vec<Packet> {
        self.ensure_adopted();
        if self.seat(peer).is_none() {
            return self.team.position(peer, side_id);
        }
        if !self.charge(peer, true) {
            return Vec::new();
        }
        let out = self.team.position(peer, side_id);
        self.refresh_seats();
        out
    }

    // ── accepted-command relay ───────────────────────────────────────────

    /// A scripted change of a ship's accepted command slot (`Ship.AcceptedShipCommandId`
    /// plus the wire target triple; the client's accepted order).
    pub fn set_accepted_command(
        &mut self,
        ship_id: i16,
        cid: i16,
        object_type: i16,
        object_id: i16,
    ) {
        self.commands.insert(ship_id, (cid, object_type, object_id));
    }

    /// `SweepAcceptedCommands` (`Server.CommandRelay.cs:53-110`): a first
    /// observation only latches; a change relays `ORDER_CHANGE(93,
    /// c_cmdAccepted)` to the side's peers except the ship's own connection.
    pub fn relay_sweep(&mut self) -> Vec<Packet> {
        self.ensure_adopted();
        let ships: Vec<Seat> = self
            .order
            .iter()
            .filter_map(|peer| self.seats.get(peer))
            .filter(|seat| seat.side_id >= 0)
            .cloned()
            .collect();
        let live: Vec<i16> = ships.iter().map(|seat| seat.ship_id).collect();
        self.relay_latch.retain(|ship_id, _| live.contains(ship_id));
        let mut out = Vec::new();
        for ship in ships {
            let Some(triple) = self.commands.get(&ship.ship_id).copied() else {
                continue;
            };
            let changed = self
                .relay_latch
                .get(&ship.ship_id)
                .is_some_and(|previous| *previous != triple);
            self.relay_latch.insert(ship.ship_id, triple);
            if !changed {
                continue;
            }
            let body = wire::order_change(ship.ship_id, triple.2, triple.1, triple.0);
            for peer in &self.order {
                if let Some(seat) = self.seats.get(peer) {
                    if *peer == ship.peer || seat.side_id != ship.side_id {
                        continue;
                    }
                    out.push(Packet::single(*peer, body.clone()));
                }
            }
        }
        out
    }

    /// The observable state (the differential dump). Before the plane adopts
    /// (its first social message), the join/team planes own the seats and the
    /// social readiness flags are theirs.
    pub fn state(&self) -> State {
        if !self.adopted {
            let snapshot = self.team.snapshot();
            return State {
                stage: snapshot.stage,
                lobby_marks: self.team.lobby_dirty() + self.extra_dirty,
                owner_side: snapshot.mission_owner_side,
                sides: snapshot
                    .sides
                    .iter()
                    .map(|side| SideRow {
                        id: side.id,
                        active: side.active,
                        ready: side.ready,
                        force_ready: side.force_ready,
                        leader_ship_id: side.leader_ship_id,
                    })
                    .collect(),
                seats: {
                    let mut rows: Vec<SeatRow> = snapshot
                        .seats
                        .iter()
                        .map(|seat| SeatRow {
                            peer: seat.peer,
                            name: seat.name.clone(),
                            ship_id: seat.ship_id,
                            side_id: seat.side_id,
                            sector_id: seat.sector_id,
                            station_id: seat.station_id,
                            wing_id: seat.wing_id,
                            ready: false,
                        })
                        .collect();
                    rows.sort_by_key(|row| row.peer);
                    rows
                },
                budgets: Vec::new(),
                ballots: Vec::new(),
            };
        }
        State {
            stage: self.stage,
            lobby_marks: self.team.lobby_dirty() + self.extra_dirty,
            owner_side: self.owner_side,
            sides: self
                .sides
                .iter()
                .map(|side| SideRow {
                    id: side.id,
                    active: side.active,
                    ready: side.ready,
                    force_ready: side.force_ready,
                    leader_ship_id: side.leader,
                })
                .collect(),
            seats: self
                .seats
                .values()
                .map(|seat| SeatRow {
                    peer: seat.peer,
                    name: seat.name.clone(),
                    ship_id: seat.ship_id,
                    side_id: seat.side_id,
                    sector_id: seat.sector_id,
                    station_id: seat.station_id,
                    wing_id: seat.wing_id,
                    ready: self.ready.get(&seat.peer).copied().unwrap_or(false),
                })
                .collect(),
            budgets: self
                .budgets
                .iter()
                .map(|(peer, budget)| (*peer, *budget))
                .collect(),
            ballots: self
                .ballots
                .iter()
                .map(|ballot| BallotRow {
                    id: ballot.id,
                    kind: ballot.kind,
                    initiator_ship_id: ballot.initiator_ship,
                    voting_side_id: ballot.voting_side,
                    excluded_side_id: ballot.excluded_side,
                    canceled: ballot.canceled,
                    in_favor: ballot.in_favor,
                    opposed: ballot.opposed,
                    abstaining: ballot.abstaining,
                    eligible_ships: ballot.eligible.clone(),
                    expiration_bits: ballot.expiration.to_bits(),
                    proposal: ballot.proposal.clone(),
                    ballot_text: ballot.text.clone(),
                })
                .collect(),
        }
    }
}

/// Native `_strnicmp`-shaped prefix match (`FedSrv.CPP:5170-5200`): C# compares
/// `Length >= prefix.Length` with `StartsWith(..., OrdinalIgnoreCase)`.
fn ballot_command(message: &str, prefix: &str) -> bool {
    message.len() >= prefix.len() && starts_with_case_insensitive(message, prefix)
}

fn starts_with_case_insensitive(text: &str, prefix: &str) -> bool {
    text.len() >= prefix.len() && text[..prefix.len()].eq_ignore_ascii_case(prefix)
}

/// Constant-time string comparison (the bearer-secret gate,
/// `Server.AdminCheats.cs:81-86`).
fn fixed_time_equals(a: &str, b: &str) -> bool {
    let left = a.as_bytes();
    let right = b.as_bytes();
    if left.len() != right.len() {
        return false;
    }
    let mut difference = 0u8;
    for index in 0..left.len() {
        difference |= left[index] ^ right[index];
    }
    difference == 0
}
