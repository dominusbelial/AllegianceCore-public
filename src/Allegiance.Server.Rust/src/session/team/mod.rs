//! RS-H54 — teams, mission owner and mission parameters.
//!
//! The Rust port of the unchanged C# server's team plane:
//! `Server.MissionParams.cs` (`FM_CS_MISSIONPARAMS(113)`,
//! `FM_CS_SET_TEAM_INFO(15)`, `SetMissionParams`, `SetSideName`,
//! `SendMissionDef`), `Server.NativeOwnership.cs`
//! (`FM_CS_SET_MISSION_OWNER(123)`), `Server.Squads.cs` (the side squad and
//! its boots), the mission-parameter half of `Server.Lobby.cs`
//! (`UpdateAlliances`, `HandleLeaderSuccession`, `TryJoinSideCore`,
//! `MoveToTeamLobby`, `LockSides`/`LockLobby`, `BroadcastSideRoster`), plus the
//! lobby dirty marker.
//!
//! The plane layers over the RS-H53 join session: seating/logon/join-burst
//! stay with [`crate::session::join`] (called, never modified); this module
//! adopts that session's live seats once and then owns the team mutations.
//!
//! Native authority (`/srv/corpus/Allegiance/src`):
//! `FedSrv/FedSrv.CPP:7430-7467` SET_TEAM_INFO, `:7518-7597` MISSIONPARAMS,
//! `:7690-7715` SET_MISSION_OWNER, `:6908-6936` AUTO_ACCEPT,
//! `:6953-6962` LOCK_SIDES; `FedSrv/fsmission.cpp:1796-1895`
//! `SetMissionParams`, `:1564-1600` `SetSideName`, `:1612-1641`
//! `SetSideSquad`, `:1683-1739` `MaintainSquadLeadership`, `:539-661`
//! `AddPlayerToSide`, `:848-1160` `RemovePlayerFromSide`, `:5638-5811`
//! `UpdateAlliances`, `:584-645` leader/owner election. Each rule is
//! classified in `docs/parity/rs-h54-teams.csv`.
//!
//! Pure state plus the injected join plane. No sockets, no clocks.

use crate::session::join::burst::{
    Packet, SIDE_TEAM_LOBBY, STAGE_NOT_STARTED, STAGE_OVER, STAGE_STARTED,
};
use crate::session::join::engine::{JoinSession, Score};
use crate::session::join::world::Side as WorldSide;
use crate::wire::messages_113_166::MissionParams;
use std::collections::{BTreeMap, BTreeSet};

pub mod wire;

// ── wire-level constants (native / C# enum values) ────────────────────────

/// `c_cSidesMax = 6` (`Igc/igc.h:507`).
pub const C_SIDES_MAX: i16 = 6;
/// Native `SIDE_TEAMLOBBY` (`igc.h:514`).
pub const TEAM_LOBBY: i16 = SIDE_TEAM_LOBBY;
/// Native `NA` (`igc.h:471`).
pub const NA: i16 = -1;

// `DelPositionReqReason` values (`Wire/DelPositionReqReason.cs`).
pub const DPR_REJECTED: i32 = 0;
pub const DPR_NO_BASE: i32 = 2;
pub const DPR_TEAM_FULL: i32 = 3;
pub const DPR_TEAM_BALANCE: i32 = 4;
pub const DPR_NO_DEFECTIONS: i32 = 10;
pub const DPR_WRONG_SQUAD: i32 = 11;
pub const DPR_SIDE_GONE: i32 = 14;
pub const DPR_SIDES_LOCKED: i32 = 17;
pub const DPR_SERVER_PAUSED: i32 = 20;
pub const DPR_CANT_LEAD_SQUAD: i32 = 19;

// `QuitSideReason` values (`Wire/QuitSideReason.cs`).
pub const QSR_SQUAD_CHANGE: i32 = 4;
pub const QSR_SIDE_DESTROYED: i32 = 5;
pub const QSR_RANK_LIMITS: i32 = 6;
pub const QSR_QUIT: i32 = 8;
pub const QSR_LINK_DEAD: i32 = 9;
pub const QSR_SWITCHING_SIDES: i32 = 13;

// `MissionParams` bit indices (`MissionParamsMsg.cs:113-148`).
pub const BIT_ALLOW_EMPTY_TEAMS: u32 = 4;
pub const BIT_ALLOW_DEFECTIONS: u32 = 13;
pub const BIT_LOCK_LOBBY: u32 = 15;
pub const BIT_LOCK_SIDES: u32 = 16;
pub const BIT_LOCK_GAME_OPEN: u32 = 18;
pub const BIT_SQUAD_GAME: u32 = 21;
pub const BIT_OBJECT_MODEL_CREATED: u32 = 29;
pub const BIT_CLUB_GAME: u32 = 31;

/// One squad membership of a verified peer — the join token's `SquadClaim`
/// (`Allegiance.Core/Identity/JoinTokens.cs:21`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SquadClaim {
    pub id: String,
    pub name: String,
    pub can_lead: bool,
}

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Identity {
    pub squads: Vec<SquadClaim>,
}

#[derive(Clone, Debug, PartialEq)]
pub struct TeamSeat {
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
    pub ready: bool,
}

#[derive(Clone, Debug, PartialEq)]
struct TeamSide {
    id: i16,
    civ_id: i16,
    name: String,
    color_bits: [u32; 4],
    active: bool,
    auto_accept: bool,
    ready: bool,
    force_ready: bool,
    leader_ship_id: Option<i16>,
    squad_id: Option<String>,
    squad_name: Option<String>,
    ally: Option<i8>,
    /// The side's join-sync tech state (`SendSideTechToPeer`,
    /// `Server.Lobby.cs:4595-4634`).
    buckets: Vec<crate::session::join::world::Bucket>,
    development_techs: Vec<u8>,
    initial_techs: Vec<u8>,
}

/// The scripted mission-parameter edits one `missionparams` step applies to the
/// mission's current block (`FM_CS_MISSIONPARAMS`, `MissionParamsMsg.cs`).
#[derive(Clone, Debug, Default, PartialEq)]
pub struct ParamsChange {
    pub n_teams: Option<i16>,
    pub n_max_players_per_team: Option<u8>,
    pub i_max_imbalance: Option<i16>,
    pub i_min_rank: Option<i16>,
    pub i_max_rank: Option<i16>,
    pub i_lives: Option<i16>,
    pub conquest: Option<i16>,
    pub territory: Option<i16>,
    pub flags: Option<i16>,
    pub artifacts: Option<i16>,
    pub team_kills: Option<i16>,
    pub rg_civ: Vec<(usize, i16)>,
    pub bits: Vec<(u32, bool)>,
}

/// The observable team-plane state the differential dump reports (the same
/// shape the C# oracle prints from the live mission).
#[derive(Clone, Debug, PartialEq, Default)]
pub struct Snapshot {
    pub cookie: u32,
    pub mission_owner_side: Option<i16>,
    pub sides: Vec<SideView>,
    pub seats: Vec<SeatRow>,
    pub stage: i32,
}

#[derive(Clone, Debug, PartialEq)]
pub struct SideView {
    pub id: i16,
    pub active: bool,
    pub force_ready: bool,
    pub leader_ship_id: Option<i16>,
    pub ready: bool,
    pub squad_id: Option<String>,
}

#[derive(Clone, Debug, PartialEq)]
pub struct SeatRow {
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

/// The team plane around one mission: the adopted RS-H53 seats plus the live
/// team, owner, alliance, squad and mission-parameter state.
#[derive(Clone, Debug)]
pub struct TeamSession {
    join: JoinSession,
    team: Option<Team>,
    /// Static-core civilisation ids (`mission.Core.Civilizations` keys).
    civ_ids: Vec<i16>,
    /// `GameConfig.MaxPlayersPerTeam` — the seating cap
    /// (`Server.SideIntegrity.cs:70`; MISSIONPARAMS does not update it).
    seat_cap: i32,
    /// `GameConfig.AllowDefections` (`ServerConfig.cs:230`, default true).
    allow_defections: bool,
    /// `GameConfig.LockTeamSettings` (the SET_TEAM_INFO gate,
    /// `FedSrv.CPP:7433-7436`).
    lock_team_settings: bool,
    /// The bot-authenticated peers (`_botAuthenticated`, the SET_MISSION_OWNER
    /// gate, `FedSrv.CPP:7700`).
    bot_authenticated: BTreeSet<u32>,
    /// `_peerIdentities` — only verified peers carry squad claims.
    identities: BTreeMap<u32, Identity>,
    /// `_pendingJoinRequests`, in insertion order.
    pending_requests: Vec<(u32, (i16, i16))>,
    /// The request removed by the last POSITIONACK decline.
    last_removed_request: Option<(i16, i16)>,
}

#[derive(Clone, Debug)]
struct Team {
    cookie: u32,
    stage: i32,
    sides: Vec<TeamSide>,
    /// `_peerShips` slot order (the .NET Dictionary's reused-free-slot order).
    seats: Vec<Option<TeamSeat>>,
    params: MissionParams,
    owner_side: Option<i16>,
    lock_sides: bool,
    lock_lobby: bool,
    squad_game: bool,
    /// `GameConfig.LockTeamSettings` — SET_TEAM_INFO's locked-name rule
    /// (`fsmission.cpp:1645-1668`).
    lock_team_settings: bool,
    /// Sides with a restart-capable station (`GetBase`,
    /// `fsmission.cpp:1433-1447`) — the join world fixture's map data.
    base_sides: BTreeSet<i16>,
    /// `m_fLobbyDirty` version (`fsmission.cpp:90,5624-5628`), counted from the
    /// adoption point: every native `SetLobbyIsDirty` site bumps it.
    dirty: u64,
}

impl TeamSession {
    /// Build the plane over an already-configured RS-H53 join session.
    pub fn new(
        join: JoinSession,
        civ_ids: Vec<i16>,
        seat_cap: i32,
        allow_defections: bool,
        lock_team_settings: bool,
    ) -> Self {
        Self {
            join,
            team: None,
            civ_ids,
            seat_cap,
            allow_defections,
            lock_team_settings,
            bot_authenticated: BTreeSet::new(),
            identities: BTreeMap::new(),
            pending_requests: Vec::new(),
            last_removed_request: None,
        }
    }

    /// H69F adoption accessors: physical seat metadata is projected from the
    /// host's one live graph; the team owner keeps its side/ready decisions.
    /// These expose storage only and change no H54 rule or packet builder.
    pub fn live_seat_slots_mut(&mut self) -> Option<&mut Vec<Option<TeamSeat>>> {
        self.team.as_mut().map(|team| &mut team.seats)
    }
    /// H69I projects the tick owner's current mission stage without replaying
    /// adoption or replacing H54's membership/permission decisions.
    pub fn live_stage_mut(&mut self) -> Option<&mut i32> {
        self.team.as_mut().map(|team| &mut team.stage)
    }
    /// H69J projects the canonical host's existing mission-owner identity into
    /// the pregame policy view without running ownership election twice.
    pub fn live_owner_side_mut(&mut self) -> Option<&mut Option<i16>> {
        self.team.as_mut().map(|team| &mut team.owner_side)
    }
    pub fn live_side_leaders_mut(&mut self) -> impl Iterator<Item = (i16, &mut Option<i16>)> {
        self.team.iter_mut().flat_map(|team| {
            team.sides
                .iter_mut()
                .map(|side| (side.id, &mut side.leader_ship_id))
        })
    }
    pub fn join(&self) -> &JoinSession {
        &self.join
    }

    pub fn join_mut(&mut self) -> &mut JoinSession {
        &mut self.join
    }

    /// One seated peer's ship id (the POSITIONACK target resolution).
    pub fn ship_id_of(&mut self, peer: u32) -> Option<i16> {
        self.ensure_adopted();
        self.team
            .as_ref()
            .and_then(|team| team.seat(peer))
            .map(|seat| seat.ship_id)
    }

    /// `m_fLobbyDirty` version (`fsmission.cpp:90,5624-5628`): every native
    /// `SetLobbyIsDirty` call site bumps it.
    pub fn lobby_dirty(&self) -> u64 {
        self.team.as_ref().map(|team| team.dirty).unwrap_or(0)
    }

    /// The bump count since adoption — the observable form of the C#
    /// `Server.LobbyDirtyVersion` (the plane adopts the seats the C# mission
    /// produced, so the baseline is the version at adoption).
    pub fn lobby_marks(&mut self) -> u64 {
        self.lobby_dirty()
    }

    /// Adopt the join plane's live seats/sides once, exactly as the C# server's
    /// `_peerShips`/mission table holds them after the seats landed.
    pub fn ensure_adopted(&mut self) {
        if self.team.is_some() {
            return;
        }
        let config = self.join.config().clone();
        let snapshot = self.join.snapshot();
        let Some(mission) = config.missions.first().cloned() else {
            return;
        };
        let world = config.world.clone();
        let params = MissionParams::decode_params(&world.params).unwrap_or_else(|_| empty_params());
        let sides: Vec<TeamSide> = mission
            .sides
            .iter()
            .map(|side| {
                let view = snapshot.sides.iter().find(|view| view.id == side.id);
                TeamSide {
                    id: side.id,
                    civ_id: side.civ_id,
                    name: side.name.clone(),
                    color_bits: side.color_bits,
                    active: view.map(|v| v.active).unwrap_or(true),
                    auto_accept: true,
                    ready: view.map(|v| v.ready).unwrap_or(false),
                    force_ready: view.map(|v| v.force_ready).unwrap_or(false),
                    leader_ship_id: view.and_then(|v| v.leader_ship_id),
                    squad_id: None,
                    squad_name: None,
                    ally: None,
                    buckets: side.buckets.clone(),
                    development_techs: side.development_techs.clone(),
                    initial_techs: side.initial_techs.clone(),
                }
            })
            .collect();
        let mut seats: Vec<Option<TeamSeat>> = Vec::new();
        for seat in &snapshot.seats {
            let entry = TeamSeat {
                peer: seat.peer,
                name: seat.name.clone(),
                ship_id: seat.ship_id,
                side_id: seat.side_id,
                sector_id: seat.sector_id,
                station_id: seat.station_id,
                hull_id: seat.hull_id,
                money: seat.money,
                score: seat.score,
                position_bits: seat.position_bits,
                wing_id: seat.wing_id,
                ready: false,
            };
            match seats.iter().position(Option::is_none) {
                Some(slot) => seats[slot] = Some(entry),
                None => seats.push(Some(entry)),
            }
        }
        let mut base_sides = BTreeSet::new();
        for sector in &world.sectors {
            for station in &sector.stations {
                if station.restart && station.side_id >= 0 {
                    base_sides.insert(station.side_id);
                }
            }
        }
        self.team = Some(Team {
            cookie: mission.cookie,
            stage: mission.stage,
            sides,
            seats,
            params,
            owner_side: snapshot.mission_owner_side,
            lock_sides: mission.lock_sides,
            lock_lobby: false,
            squad_game: mission.squad_game,
            lock_team_settings: self.lock_team_settings,
            base_sides,
            dirty: 0,
        });
    }

    /// The observable state; before adoption this is the join plane's own
    /// snapshot (identical to the C# mission at that point).
    pub fn snapshot(&self) -> Snapshot {
        match &self.team {
            None => {
                let snapshot = self.join.snapshot();
                Snapshot {
                    cookie: snapshot.cookie,
                    mission_owner_side: snapshot.mission_owner_side,
                    sides: snapshot
                        .sides
                        .iter()
                        .map(|side| SideView {
                            id: side.id,
                            active: side.active,
                            force_ready: side.force_ready,
                            leader_ship_id: side.leader_ship_id,
                            ready: side.ready,
                            squad_id: None,
                        })
                        .collect(),
                    seats: snapshot
                        .seats
                        .iter()
                        .map(|seat| SeatRow {
                            peer: seat.peer,
                            name: seat.name.clone(),
                            ship_id: seat.ship_id,
                            side_id: seat.side_id,
                            sector_id: seat.sector_id,
                            station_id: seat.station_id,
                            hull_id: seat.hull_id,
                            money: seat.money,
                            score: seat.score,
                            position_bits: seat.position_bits,
                            wing_id: seat.wing_id,
                        })
                        .collect(),
                    stage: snapshot.stage,
                }
            }
            Some(team) => Snapshot {
                cookie: team.cookie,
                mission_owner_side: team.owner_side,
                sides: team
                    .sides
                    .iter()
                    .map(|side| SideView {
                        id: side.id,
                        active: side.active,
                        force_ready: side.force_ready,
                        leader_ship_id: side.leader_ship_id,
                        ready: side.ready,
                        squad_id: side.squad_id.clone(),
                    })
                    .collect(),
                seats: team
                    .seats
                    .iter()
                    .flatten()
                    .map(|seat| SeatRow {
                        peer: seat.peer,
                        name: seat.name.clone(),
                        ship_id: seat.ship_id,
                        side_id: seat.side_id,
                        sector_id: seat.sector_id,
                        station_id: seat.station_id,
                        hull_id: seat.hull_id,
                        money: seat.money,
                        score: seat.score,
                        position_bits: seat.position_bits,
                        wing_id: seat.wing_id,
                    })
                    .collect(),
                stage: team.stage,
            },
        }
    }

    /// A scripted rank override (`PlayerScore.Rank`, the C# oracle sets the
    /// same public property; test-only state control).
    pub fn set_rank(&mut self, peer: u32, rank: i16) {
        self.ensure_adopted();
        let Some(team) = &mut self.team else {
            return;
        };
        let Some(seat) = team.seat_mut(peer) else {
            return;
        };
        seat.score.rank = rank;
    }

    /// Attach the verified lobby identity (squad claims) a token would carry.
    pub fn set_identity(&mut self, peer: u32, squads: Vec<SquadClaim>) {
        self.identities.insert(peer, Identity { squads });
    }

    /// Authorise a peer for the bot-only SET_MISSION_OWNER gate.
    pub fn authorize_bot(&mut self, peer: u32) {
        self.bot_authenticated.insert(peer);
    }

    // ── FM_CS_MISSIONPARAMS (113) ───────────────────────────────────────────

    /// The port of `Server.MissionParams.cs:148-236` (native
    /// `FedSrv.CPP:7518-7597`) plus `SetMissionParams` (`:266-400`).
    pub fn mission_params(&mut self, peer: u32, change: &ParamsChange) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        // :7529-7531 — owner-only.
        if !team.is_owner_peer(peer) {
            return Vec::new();
        }
        let current = team.params;
        let mut msg = current;
        apply_change(&mut msg, change);
        // :7536-7537 / :7540-7541 — server overrides.
        set_bit(&mut msg, BIT_OBJECT_MODEL_CREATED, true);
        set_bit(&mut msg, BIT_CLUB_GAME, false);
        // :7543-7548 — the player-immutable echo guards.
        if msg.bit(BIT_LOCK_GAME_OPEN) != current.bit(BIT_LOCK_GAME_OPEN) {
            return Vec::new();
        }
        if msg.body.n_total_max_players_per_game != current.body.n_total_max_players_per_game {
            return Vec::new();
        }
        // :7550-7557 — a locked-open game's team-size rule.
        if current.bit(BIT_LOCK_GAME_OPEN)
            && msg.body.n_max_players_per_team != current.body.n_max_players_per_team
            && i16::from(msg.body.n_max_players_per_team)
                < msg.body.n_total_max_players_per_game / msg.body.n_teams.max(1)
        {
            return Vec::new();
        }
        // :7560 — a started mission silently ignores the edit.
        if team.stage != STAGE_NOT_STARTED {
            return Vec::new();
        }
        let mut packets = Vec::new();
        set_mission_params(
            team,
            &current,
            msg,
            &self.civ_ids,
            &self.identities,
            &mut packets,
        );
        // :7577 — the whole MISSIONDEF forward; :7579 — SetLobbyIsDirty.
        packets.extend(team.send_mission_def());
        if let Some(team) = &mut self.team {
            team.dirty += 1;
        }
        packets
    }

    // ── FM_CS_SET_TEAM_INFO (15) ────────────────────────────────────────────

    /// The port of `Server.MissionParams.cs:452-527` (native
    /// `FedSrv.CPP:7430-7467`).
    pub fn team_info(&mut self, peer: u32, squad_id: i32, side_id: i16, name: &str) -> Vec<Packet> {
        self.ensure_adopted();
        // :7439-7442 — squad membership first (this consults the identity table).
        if squad_id != i32::from(NA) && !peer_is_member_of_squad(&self.identities, peer, squad_id) {
            return Vec::new();
        }
        let identities = &self.identities;
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        // :7433-7436 — only a not-started mission with unlocked settings.
        if team.stage != STAGE_NOT_STARTED || self.lock_team_settings {
            return Vec::new();
        }
        if !(0..C_SIDES_MAX).contains(&side_id) || name.chars().count() >= 25 {
            return Vec::new();
        }
        let Some(seat) = team.seat(peer) else {
            return Vec::new();
        };
        let Some(side) = team.sides.iter().position(|side| side.id == side_id) else {
            return Vec::new();
        };
        if team.sides[side].leader_ship_id != Some(seat.ship_id) || seat.side_id != side_id {
            return Vec::new();
        }
        let mut packets = Vec::new();
        if team.squad_game {
            // :7451-7459 — a squad re-point; NA is a no-op.
            if squad_id == i32::from(NA) {
                return packets;
            }
            let claim = peer_squad(identities, peer, squad_id);
            let allowed = match &claim {
                Some(claim) => {
                    claim.can_lead
                        || team.sides[side].squad_id.as_deref() == Some(claim.id.as_str())
                }
                None => false,
            };
            if !allowed {
                return packets; // :7455 TrapHackBoot
            }
            if let Some(claim) = claim {
                let (id, name) = (claim.id.clone(), claim.name.clone());
                team.apply_side_squad(side, Some(id), Some(name), identities, &mut packets);
            }
        } else if squad_id == i32::from(NA) {
            // :7461-7462 — a non-squad game with NA renames the side.
            team.set_side_name(side, name, &mut packets);
        }
        packets
    }

    // ── FM_CS_SET_MISSION_OWNER (123) ───────────────────────────────────────

    /// The port of `Server.NativeOwnership.cs:19-38` (native
    /// `FedSrv.CPP:7690-7715`): bot-authenticated, own side in range, and the
    /// target side must have a leader (`CFSMission::SetOwner` uses that leader).
    pub fn set_mission_owner(&mut self, peer: u32, side_id: i16) -> Vec<Packet> {
        self.ensure_adopted();
        if !self.bot_authenticated.contains(&peer) {
            return Vec::new();
        }
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        let Some(seat) = team.seat(peer) else {
            return Vec::new();
        };
        if !(0..C_SIDES_MAX).contains(&seat.side_id) {
            return Vec::new();
        }
        let Some(side) = team.sides.iter().position(|side| side.id == side_id) else {
            return Vec::new();
        };
        let Some(leader) = team.sides[side].leader_ship_id else {
            return Vec::new();
        };
        team.owner_side = Some(side_id);
        let out = team.broadcast_mission(&wire::set_mission_owner(side_id, leader), None);
        if let Some(team) = &mut self.team {
            team.dirty += 1;
        }
        out
    }

    // ── FM_CS_LOCK_SIDES (44) / FM_CS_LOCK_LOBBY (43) ──────────────────────

    pub fn lock_sides(&mut self, peer: u32, lock: bool) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        if !team.is_owner_peer(peer) {
            return Vec::new();
        }
        team.lock_sides = lock;
        let out = team.broadcast_mission(&wire::lock_sides(lock), None);
        if let Some(team) = &mut self.team {
            team.dirty += 1;
        }
        out
    }

    pub fn lock_lobby(&mut self, peer: u32, lock: bool) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        if !team.is_owner_peer(peer) || team.params.bit(BIT_LOCK_GAME_OPEN) {
            return Vec::new();
        }
        team.lock_lobby = lock;
        let out = team.broadcast_mission(&wire::lock_lobby(lock), None);
        if let Some(team) = &mut self.team {
            team.dirty += 1;
        }
        out
    }

    // ── FM_CS_AUTO_ACCEPT (52) ──────────────────────────────────────────────

    /// The port of the `Server.Dispatch.cs:1688-1755` handler (native
    /// `FedSrv.CPP:6908-6936`, `SetAutoAccept fsmission.cpp:4974-5011`).
    pub fn auto_accept(&mut self, peer: u32, accept: bool) -> Vec<Packet> {
        self.ensure_adopted();
        let identities = &self.identities;
        let caps = (self.seat_cap, self.allow_defections);
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        let Some(seat) = team.seat(peer) else {
            return Vec::new();
        };
        if seat.side_id < 0 {
            return Vec::new();
        }
        let side_id = seat.side_id;
        let Some(position) = team.sides.iter().position(|side| side.id == side_id) else {
            return Vec::new();
        };
        if team.sides[position].leader_ship_id != Some(seat.ship_id) {
            return Vec::new();
        }
        if team.params.bit(BIT_LOCK_GAME_OPEN) {
            return Vec::new();
        }
        team.sides[position].auto_accept = accept;
        team.dirty += 1;
        let mut packets = team.broadcast_mission(&wire::auto_accept(side_id, accept), None);
        if accept {
            // `fsmission.cpp:4982-5009` — the accept sweep seats every pending
            // requester of the side, removing each entry regardless of outcome.
            let requesters: Vec<u32> = self
                .pending_requests
                .iter()
                .filter(|(_, (_, side))| *side == side_id)
                .map(|(peer, _)| *peer)
                .collect();
            for requester in requesters {
                if !remove_pending(
                    &mut self.pending_requests,
                    requester,
                    Some(side_id),
                    &mut self.last_removed_request,
                ) {
                    continue;
                }
                if let Some(reason) = team.refusal(side_id, requester, caps.0, caps.1, identities) {
                    packets.push(Packet::single(
                        requester,
                        wire::del_position_req(
                            team.seat(requester).map(|seat| seat.ship_id).unwrap_or(-1),
                            side_id,
                            reason,
                        ),
                    ));
                } else {
                    team.try_join_side(requester, side_id, identities, &mut packets);
                }
            }
        }
        packets
    }

    // ── FM_C_CHANGE_ALLIANCE (196) ──────────────────────────────────────────

    /// The port of the `Server.Dispatch.cs:1853-1895` gate plus
    /// `UpdateAlliances` (`Server.Lobby.cs:3536-3652`; native
    /// `fsmission.cpp:5638-5811`).
    pub fn change_alliance(&mut self, peer: u32, side_id: i16, side_ally: i16) -> Vec<Packet> {
        self.ensure_adopted();
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        if !team.is_owner_peer(peer) || team.stage != STAGE_NOT_STARTED {
            return Vec::new();
        }
        let sides = team.sides.len() as i16;
        if !(side_id == NA || (0..sides).contains(&side_id))
            || !(side_ally == NA || (0..sides).contains(&side_ally))
        {
            return Vec::new();
        }
        team.update_alliances(side_id, side_ally)
    }

    // ── POSITIONREQ / POSITIONACK (side switch, invite accept/decline) ─────

    /// A seated player's `FM_C_POSITIONREQ(39)` (`Server.Dispatch.cs:1063-1122`
    /// plus `CheckPositionRequest`, `Server.SideIntegrity.cs:38-121`).
    pub fn position(&mut self, peer: u32, side_id: i16) -> Vec<Packet> {
        self.ensure_adopted();
        let identities = &self.identities;
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        let Some(seat) = team.seat(peer) else {
            return Vec::new();
        };
        let ship_id = seat.ship_id;
        let caps = (self.seat_cap, self.allow_defections);
        if let Some(reason) = team.refusal(side_id, peer, caps.0, caps.1, identities) {
            return vec![Packet::single(
                peer,
                wire::del_position_req(ship_id, side_id, reason),
            )];
        }
        let Some(side) = team.sides.iter().position(|side| side.id == side_id) else {
            return Vec::new();
        };
        let mut packets = Vec::new();
        let auto = team.sides[side].leader_ship_id.is_none() || team.sides[side].auto_accept;
        if auto {
            team.try_join_side(peer, side_id, identities, &mut packets);
            return packets;
        }
        let parked = seat.side_id == TEAM_LOBBY;
        if !parked {
            team.leave_side(peer, QSR_SWITCHING_SIDES, identities, &mut packets);
        }
        packets
            .extend(team.broadcast_mission(&wire::position_req_broadcast(ship_id, side_id), None));
        push_pending(&mut self.pending_requests, peer, (ship_id, side_id));
        packets
    }

    /// A leader's `FM_C_POSITIONACK(41)` (`Server.Dispatch.cs:1130-1191`; native
    /// `FedSrv.CPP:6709-6747`) — accept or decline a pending join request.
    pub fn position_ack(
        &mut self,
        peer: u32,
        ship_id: i16,
        side_id: i16,
        accepted: bool,
    ) -> Vec<Packet> {
        self.ensure_adopted();
        let identities = &self.identities;
        let caps = (self.seat_cap, self.allow_defections);
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        let Some(sender) = team.seat(peer) else {
            return Vec::new();
        };
        if sender.side_id != side_id {
            return Vec::new();
        }
        let Some(side) = team.sides.iter().position(|side| side.id == side_id) else {
            return Vec::new();
        };
        if team.sides[side].leader_ship_id != Some(sender.ship_id) {
            return Vec::new();
        }
        let Some(target_peer) = team.seat_by_ship(ship_id).map(|seat| seat.peer) else {
            return Vec::new();
        };
        let mut packets = Vec::new();
        if accepted {
            // `FedSrv.CPP:6735-6736` — recheck first.
            if team
                .refusal(side_id, target_peer, caps.0, caps.1, identities)
                .is_some()
            {
                return packets;
            }
            if remove_pending(
                &mut self.pending_requests,
                target_peer,
                Some(side_id),
                &mut self.last_removed_request,
            ) {
                team.try_join_side(target_peer, side_id, identities, &mut packets);
            }
        } else if remove_pending(
            &mut self.pending_requests,
            target_peer,
            None,
            &mut self.last_removed_request,
        ) {
            // `FedSrv.CPP:6744` — a decline removes any request by this player.
            let pending = self.last_removed_request.unwrap_or((ship_id, side_id));
            packets.extend(team.broadcast_mission(
                &wire::del_position_req(pending.0, pending.1, DPR_REJECTED),
                None,
            ));
        }
        packets
    }

    /// A graceful LOGOFF: the guaranteed echo to the leaver
    /// (`Server.Dispatch.cs` LOGOFF case) then `ReleasePeerOnRequest`
    /// (`Server.Lifecycle.cs:2340`).
    pub fn leave(&mut self, peer: u32) -> Vec<Packet> {
        if self.team.is_none() {
            return self.join.leave(peer, true);
        }
        let mut packets = vec![Packet::single(peer, wire::logoff_echo())];
        packets.extend(self.release(peer, QSR_QUIT));
        packets
    }

    /// An abrupt disconnect (`ReleasePeer`, reason `QSR_LinkDead`), no echo.
    pub fn disconnect(&mut self, peer: u32) -> Vec<Packet> {
        if self.team.is_none() {
            return self.join.leave(peer, false);
        }
        self.release(peer, QSR_LINK_DEAD)
    }

    /// RS-H55 additive accessor — the moderation release: a leader/owner boot
    /// leaves the mission with `QSR_LeaderBooted`/`QSR_OwnerBooted`, reasons the
    /// LOGOFF (`leave`) and abrupt (`disconnect`) entry points cannot express.
    /// It is the SAME private `release` those call, so the packet order is the
    /// RS-H54-validated one; no RS-H54 behaviour changes.
    pub fn release_with_reason(&mut self, peer: u32, reason: i32) -> Vec<Packet> {
        self.release(peer, reason)
    }

    /// The port of `ReleasePeerWithReason`/`RetireDepartedPeer`
    /// (`Server.Lifecycle.cs:2383-2650`): the seat is removed first, then the
    /// leader succession, pending-request rejects and whole-mission
    /// `QUIT_MISSION(124)`.
    fn release(&mut self, peer: u32, reason: i32) -> Vec<Packet> {
        let identities = &self.identities;
        let pending = &mut self.pending_requests;
        let last_removed = &mut self.last_removed_request;
        let Some(team) = &mut self.team else {
            return Vec::new();
        };
        let mut packets = Vec::new();
        let Some(seat) = team.take_seat(peer) else {
            return packets;
        };
        team.handle_leader_succession(seat.ship_id, seat.side_id, identities, &mut packets);
        // `fsmission.cpp:460-525` — the leaver's pending requests are rejected.
        for index in (0..pending.len()).rev() {
            if pending[index].1.0 == seat.ship_id {
                let (_, (pending_ship, pending_side)) = pending.remove(index);
                *last_removed = Some((pending_ship, pending_side));
                packets.extend(team.broadcast_mission(
                    &wire::del_position_req(pending_ship, pending_side, DPR_REJECTED),
                    None,
                ));
            }
        }
        packets.extend(team.broadcast_mission(&wire::quit_mission(seat.ship_id, reason), None));
        team.dirty += 1;
        packets
    }
}

/// `Server.MissionParams.cs:266-400` — `SetMissionParams`, in native order.
fn set_mission_params(
    team: &mut Team,
    current: &MissionParams,
    mut msg: MissionParams,
    civ_ids: &[i16],
    identities: &BTreeMap<u32, Identity>,
    packets: &mut Vec<Packet>,
) {
    // :1803-1806 — the IGC static identity is immutable; :1809-1817 the club
    // flag forced off; FedSrv.CPP:7562-7572 keeps name/password.
    msg.body.ver_igc_core = current.body.ver_igc_core;
    msg.body.sz_igc_static_file = current.body.sz_igc_static_file;
    msg.body.str_game_name = current.body.str_game_name;
    msg.body.str_game_password = current.body.str_game_password;
    set_bit(&mut msg, BIT_CLUB_GAME, false);
    let old_teams = current.body.n_teams;
    let mut new_teams = msg.body.n_teams;

    // :1846-1852 — grow the mission with InitSide; :1821-1835 the shrink.
    if new_teams > team.sides.len() as i16 {
        for side_id in team.sides.len() as i16..new_teams {
            let slot = side_id as usize;
            match team.create_side(slot, &msg, civ_ids) {
                Some(civ) => write_civ(&mut msg, slot, civ),
                None => {
                    msg.body.n_teams = side_id;
                    new_teams = side_id;
                    break;
                }
            }
            packets.extend(
                team.broadcast_mission(&wire::side_inactive(side_id, true, false, false), None),
            );
        }
        if new_teams > old_teams {
            packets.extend(team.broadcast_side_roster());
        }
    }
    let mut side_index = team.sides.len() as i16 - 1;
    while side_index >= new_teams {
        if let Some(position) = team.sides.iter().position(|side| side.id == side_index) {
            let boots: Vec<u32> = team
                .seats
                .iter()
                .flatten()
                .filter(|seat| seat.side_id == side_index)
                .map(|seat| seat.peer)
                .collect();
            for peer in boots {
                team.leave_side(peer, QSR_SIDE_DESTROYED, identities, packets);
            }
            team.sides[position].active = false;
            team.sides[position].ready = false;
            packets.extend(
                team.broadcast_mission(&wire::side_inactive(side_index, false, false, false), None),
            );
        }
        side_index -= 1;
    }

    // :1837 — the squad-game flip detection.
    let squad_change = current.bit(BIT_SQUAD_GAME) != msg.bit(BIT_SQUAD_GAME);

    // :1840-1842 — adopt the new params block.
    team.params = msg;
    team.squad_game = msg.bit(BIT_SQUAD_GAME);

    // :1846-1852 — a side an earlier shrink deactivated comes back.
    for side_id in old_teams..new_teams {
        let Some(position) = team.sides.iter().position(|side| side.id == side_id) else {
            continue;
        };
        if !team.sides[position].active {
            team.sides[position].active = true;
            packets.extend(
                team.broadcast_mission(&wire::side_inactive(side_id, true, false, false), None),
            );
        }
    }

    // :1861 — #ALLY: some teams may have been removed, revalidate.
    packets.extend(team.update_alliances(NA, NA));

    // :1864-1869 — see if that changed the ready state of anyone.
    let side_ids: Vec<i16> = team.sides.iter().map(|side| side.id).collect();
    for side_id in side_ids {
        if team
            .seats
            .iter()
            .flatten()
            .any(|seat| seat.side_id == side_id)
        {
            packets.extend(team.recompute_side_ready(side_id));
        }
    }

    // :1871-1890 — boot anyone outside the rank window (QSR_RankLimits).
    let (min_rank, max_rank) = (msg.body.i_min_rank, msg.body.i_max_rank);
    if min_rank > -1 || max_rank < 1000 {
        let outside: Vec<u32> = team
            .seats
            .iter()
            .flatten()
            .filter(|seat| seat.score.rank < min_rank || seat.score.rank > max_rank)
            .map(|seat| seat.peer)
            .collect();
        for peer in outside {
            release_from_team(team, peer, QSR_RANK_LIMITS, identities, packets);
        }
    }

    // :1885-1893 — the squad-game flip maintains (or clears) every side.
    if squad_change {
        for side_id in 0..new_teams.min(team.sides.len() as i16) {
            let Some(position) = team.sides.iter().position(|side| side.id == side_id) else {
                continue;
            };
            if team.params.bit(BIT_SQUAD_GAME) {
                team.maintain_squad_leadership(position, None, identities, packets);
            } else {
                team.apply_side_squad(position, None, None, identities, packets);
            }
        }
    }
}

/// The rank-limit boot's removal tail, factored from `TeamSession::release`.
fn release_from_team(
    team: &mut Team,
    peer: u32,
    reason: i32,
    identities: &BTreeMap<u32, Identity>,
    packets: &mut Vec<Packet>,
) {
    let Some(seat) = team.take_seat(peer) else {
        return;
    };
    team.handle_leader_succession(seat.ship_id, seat.side_id, identities, packets);
    packets.extend(team.broadcast_mission(&wire::quit_mission(seat.ship_id, reason), None));
    team.dirty += 1;
}

fn apply_change(msg: &mut MissionParams, change: &ParamsChange) {
    if let Some(value) = change.n_teams {
        msg.body.n_teams = value;
    }
    if let Some(value) = change.n_max_players_per_team {
        msg.body.n_max_players_per_team = value;
    }
    if let Some(value) = change.i_max_imbalance {
        msg.body.i_max_imbalance = value;
    }
    if let Some(value) = change.i_min_rank {
        msg.body.i_min_rank = value;
    }
    if let Some(value) = change.i_max_rank {
        msg.body.i_max_rank = value;
    }
    if let Some(value) = change.i_lives {
        msg.body.i_lives = value;
    }
    if let Some(value) = change.conquest {
        msg.body.conquest_percentage = value;
    }
    if let Some(value) = change.territory {
        msg.body.territory_percentage = value;
    }
    if let Some(value) = change.flags {
        msg.body.goal_flags_count = value;
    }
    if let Some(value) = change.artifacts {
        msg.body.goal_artifacts_count = value;
    }
    if let Some(value) = change.team_kills {
        msg.body.goal_team_kills = value;
    }
    for (slot, civ) in &change.rg_civ {
        if *slot < 6 {
            write_civ(msg, *slot, *civ);
        }
    }
    for (bit, value) in &change.bits {
        set_bit(msg, *bit, *value);
    }
}

fn set_bit(params: &mut MissionParams, bit: u32, value: bool) {
    if bit >= MissionParams::BITFIELD_COUNT {
        return;
    }
    let at = (bit / 8) as usize;
    let mask = 1u8 << (bit % 8);
    if value {
        params.body.bool_bitfields[at] |= mask;
    } else {
        params.body.bool_bitfields[at] &= !mask;
    }
}

fn civ_slot(params: &MissionParams, slot: usize) -> i16 {
    if slot >= 6 {
        return -1;
    }
    let at = slot * 2;
    i16::from_le_bytes([params.body.rg_civ_id[at], params.body.rg_civ_id[at + 1]])
}

fn write_civ(params: &mut MissionParams, slot: usize, value: i16) {
    if slot >= 6 {
        return;
    }
    let at = slot * 2;
    params.body.rg_civ_id[at..at + 2].copy_from_slice(&value.to_le_bytes());
}

/// The bare 252-byte block `MissionParamsMsg.Encode` produces
/// (`MissionParamsMsg.cs:254-333`): encode the full frame and drop the 4-byte
/// fedmsg header, exactly like `MissionDef.Encode` stamps it.
fn encode_block(params: &MissionParams) -> [u8; 252] {
    let mut frame = [0u8; 256];
    let _ = params.encode(&mut frame);
    let mut block = [0u8; 252];
    block.copy_from_slice(&frame[4..256]);
    block
}

/// The native six-colour side palette (`Model/SidePalette.cs:27-35`).
fn palette(side_id: i16) -> [u32; 4] {
    let (r, g, b) = match side_id {
        0 => (188.0f32 / 255.0, 160.0f32 / 255.0, 0.0f32 / 255.0),
        1 => (0.0f32 / 255.0, 138.0f32 / 255.0, 217.0f32 / 255.0),
        2 => (156.0f32 / 255.0, 16.0f32 / 255.0, 102.0f32 / 255.0),
        3 => (50.0f32 / 255.0, 140.0f32 / 255.0, 20.0f32 / 255.0),
        4 => (1.0f32, 145.0f32 / 255.0, 145.0f32 / 255.0),
        5 => (50.0f32 / 255.0, 200.0f32 / 255.0, 125.0f32 / 255.0),
        _ => (0.5f32, 0.5f32, 0.5f32),
    };
    [r.to_bits(), g.to_bits(), b.to_bits(), 1.0f32.to_bits()]
}

/// A blank params block (only when the fixture is malformed).
fn empty_params() -> MissionParams {
    let mut block = [0u8; 252];
    block[218..220].copy_from_slice(&2i16.to_le_bytes());
    block[220..222].copy_from_slice(&(-1i16).to_le_bytes());
    block[222..224].copy_from_slice(&1000i16.to_le_bytes());
    block[246] = 1;
    block[247] = 100;
    block[250..252].copy_from_slice(&0x7fffi16.to_le_bytes());
    MissionParams::decode_params(&block).expect("blank params")
}

fn push_pending(pending: &mut Vec<(u32, (i16, i16))>, peer: u32, request: (i16, i16)) {
    if let Some(entry) = pending.iter_mut().find(|(p, _)| *p == peer) {
        entry.1 = request;
    } else {
        pending.push((peer, request));
    }
}

fn remove_pending(
    pending: &mut Vec<(u32, (i16, i16))>,
    peer: u32,
    side: Option<i16>,
    removed: &mut Option<(i16, i16)>,
) -> bool {
    *removed = None;
    if let Some(index) = pending
        .iter()
        .position(|(p, (_, s))| *p == peer && side.map(|side| side == *s).unwrap_or(true))
    {
        let (_, request) = pending.remove(index);
        *removed = Some(request);
        return true;
    }
    false
}

fn peer_is_member(identities: &BTreeMap<u32, Identity>, peer: u32, squad: &str) -> bool {
    identities
        .get(&peer)
        .is_some_and(|id| id.squads.iter().any(|claim| claim.id == squad))
}

fn peer_is_member_of_squad(identities: &BTreeMap<u32, Identity>, peer: u32, squad_id: i32) -> bool {
    if squad_id == i32::from(NA) {
        return true;
    }
    identities.get(&peer).is_some_and(|id| {
        id.squads
            .iter()
            .any(|claim| wire::squad_wire_id(Some(&claim.id)) == squad_id)
    })
}

fn peer_squad(
    identities: &BTreeMap<u32, Identity>,
    peer: u32,
    squad_id: i32,
) -> Option<SquadClaim> {
    identities.get(&peer).and_then(|id| {
        id.squads
            .iter()
            .find(|claim| wire::squad_wire_id(Some(&claim.id)) == squad_id)
            .cloned()
    })
}

fn preferred_squad_of(identities: &BTreeMap<u32, Identity>, peer: u32) -> Option<(String, String)> {
    let squads = &identities.get(&peer)?.squads;
    if squads.is_empty() {
        return None;
    }
    let chosen = squads
        .iter()
        .find(|squad| squad.can_lead)
        .unwrap_or_else(|| &squads[0]);
    Some((chosen.id.clone(), chosen.name.clone()))
}

impl Team {
    fn seat(&self, peer: u32) -> Option<&TeamSeat> {
        self.seats.iter().flatten().find(|seat| seat.peer == peer)
    }

    fn seat_mut(&mut self, peer: u32) -> Option<&mut TeamSeat> {
        self.seats
            .iter_mut()
            .flatten()
            .find(|seat| seat.peer == peer)
    }

    fn seat_by_ship(&self, ship_id: i16) -> Option<&TeamSeat> {
        self.seats
            .iter()
            .flatten()
            .find(|seat| seat.ship_id == ship_id)
    }

    fn take_seat(&mut self, peer: u32) -> Option<TeamSeat> {
        for slot in &mut self.seats {
            if slot.as_ref().is_some_and(|seat| seat.peer == peer) {
                return slot.take();
            }
        }
        None
    }

    /// `SendToMissionPeers` (`Server.Lobby.cs:2319-2330`): one packet per peer
    /// in `_peerShips` order.
    fn broadcast_mission(&self, message: &[u8], exclude: Option<u32>) -> Vec<Packet> {
        self.seats
            .iter()
            .flatten()
            .filter(|seat| Some(seat.peer) != exclude)
            .map(|seat| Packet::single(seat.peer, message.to_vec()))
            .collect()
    }

    fn count_on_side(&self, side_id: i16, exclude_peer: Option<u32>) -> i32 {
        self.seats
            .iter()
            .flatten()
            .filter(|seat| seat.side_id == side_id)
            .filter(|seat| Some(seat.peer) != exclude_peer)
            .count() as i32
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
        self.sides
            .iter()
            .find(|side| side.id == owner)
            .is_some_and(|side| side.leader_ship_id == Some(seat.ship_id))
    }

    /// `InitSide` growth (`Server.MissionParams.cs:247-260`, native
    /// `fsmission.cpp:33-62,1846-1852`): the slot's civ (or the first unused
    /// one), the native side name and the slot palette.
    fn create_side(&mut self, slot: usize, msg: &MissionParams, civ_ids: &[i16]) -> Option<i16> {
        let mut civ_id = civ_slot(msg, slot);
        if !civ_ids.contains(&civ_id) {
            civ_id = civ_ids
                .iter()
                .copied()
                .find(|id| self.sides.iter().all(|side| side.civ_id != *id))
                .or_else(|| civ_ids.first().copied())
                .unwrap_or(-1);
        }
        if civ_id < 0 {
            return None;
        }
        self.sides.push(TeamSide {
            id: slot as i16,
            civ_id,
            name: format!("Team {}", slot + 1),
            color_bits: palette(slot as i16),
            active: true,
            auto_accept: true,
            ready: false,
            force_ready: false,
            leader_ship_id: None,
            squad_id: None,
            squad_name: None,
            ally: None,
            buckets: Vec::new(),
            development_techs: vec![0; 50],
            initial_techs: vec![0; 50],
        });
        Some(civ_id)
    }

    /// `BuildSideRoster` + `BroadcastSideRoster` (`Server.Lobby.cs:5651-5679`,
    /// `:5716-5727`): a fresh SIDE_ROSTER(211) to every mission peer.
    fn broadcast_side_roster(&self) -> Vec<Packet> {
        let world_sides: Vec<WorldSide> = self
            .sides
            .iter()
            .map(|side| WorldSide {
                id: side.id,
                civ_id: side.civ_id,
                name: side.name.clone(),
                color_bits: side.color_bits,
                buckets: Vec::new(),
                development_techs: vec![0; 50],
                initial_techs: vec![0; 50],
            })
            .collect();
        let mut counts: Vec<(i16, i16)> = Vec::new();
        let mut lobby = 0i16;
        for seat in self.seats.iter().flatten() {
            if seat.side_id == TEAM_LOBBY {
                lobby += 1;
            } else {
                match counts.iter_mut().find(|(id, _)| *id == seat.side_id) {
                    Some((_, count)) => *count += 1,
                    None => counts.push((seat.side_id, 1)),
                }
            }
        }
        let roster = wire::side_roster(&world_sides, &counts, lobby);
        self.broadcast_mission(&roster, None)
    }

    /// `SendMissionDef` (`Server.MissionParams.cs:407-448`): the whole
    /// `MissionDef` with the live params block stamped in.
    fn send_mission_def(&self) -> Vec<Packet> {
        // The native setters update the cached def: LockLobby/LockSides live on
        // the mission, not the player's message.
        let mut params = self.params;
        set_bit(&mut params, BIT_LOCK_LOBBY, self.lock_lobby);
        set_bit(&mut params, BIT_LOCK_SIDES, self.lock_sides);
        let block = encode_block(&params);
        // The C# arrays are `mission.Sides.Select(...)`, so slots beyond the
        // live side count stay at the codec's zero default (leaders 0, allies 0).
        let mut leaders = [0i16; 6];
        let mut players = [0u8; 6];
        let mut auto_accept = [false; 6];
        let mut ready = [false; 6];
        let mut force_ready = [false; 6];
        let mut active = [false; 6];
        let mut allies = [0i8; 6];
        for (index, side) in self.sides.iter().enumerate().take(6) {
            leaders[index] = side.leader_ship_id.unwrap_or(-1);
            players[index] = self.count_on_side(side.id, None).min(255) as u8;
            auto_accept[index] = side.auto_accept;
            ready[index] = side.ready;
            force_ready[index] = side.force_ready;
            active[index] = side.active;
            allies[index] = side.ally.unwrap_or(-1);
        }
        let def = wire::mission_def(
            &block,
            self.cookie,
            self.owner_side,
            self.stage,
            &leaders,
            &players,
            &auto_accept,
            &ready,
            &force_ready,
            &active,
            &allies,
        );
        self.broadcast_mission(&def, None)
    }

    /// `UpdateAlliances` (`Server.Lobby.cs:3536-3652`, native
    /// `fsmission.cpp:5638-5811`), always broadcasting CHANGE_ALLIANCES(197).
    /// The index loops mirror the native bitmask array arithmetic one-to-one.
    #[allow(clippy::needless_range_loop)]
    fn update_alliances(&mut self, side_id: i16, side_ally: i16) -> Vec<Packet> {
        let n = self.sides.len();
        const ALLIANCES_MAX: usize = 3;
        let mut masks = vec![0i32; n];
        for i in 0..n {
            if let Some(group) = self.sides[i].ally {
                masks[i] = 1 << i;
                for j in 0..n {
                    if self.sides[j].ally == Some(group) {
                        masks[i] |= 1 << j;
                    }
                }
            } else {
                masks[i] = 0;
            }
        }
        if side_id != NA && (side_id as usize) < n {
            let index = side_id as usize;
            if self.sides[index].active && side_ally != NA {
                masks[index] |= (1 << side_ally) | (1 << index);
            } else {
                masks[index] = 0;
            }
        }
        let mut activesides = 0;
        for i in 0..n {
            if !self.sides[i].active {
                masks[i] = 0;
                continue;
            }
            activesides += 1;
            if side_id == NA || i as i16 == side_id {
                continue;
            }
            let source = side_id as usize;
            if masks[source] & (1 << i) != 0 {
                let merged = masks[source] | masks[i];
                masks[source] = merged;
                masks[i] = merged;
            } else {
                masks[i] &= !(1 << source);
            }
        }
        let mut allies = vec![-1i8; n];
        if activesides >= 3 {
            for i in 0..n {
                if masks[i] == 1 << i {
                    masks[i] = 0;
                }
            }
            let mut stop = false;
            while !stop {
                stop = true;
                for i in 0..n {
                    for j in 0..n {
                        let (ai, aj) = (masks[i], masks[j]);
                        if ai & aj != 0 {
                            let merged = ai | aj;
                            if ai != merged || aj != merged {
                                stop = false;
                                masks[i] = merged;
                                masks[j] = merged;
                            }
                        }
                    }
                }
            }
            let mut groups = [0i32; ALLIANCES_MAX];
            let (mut soloteams, mut numgroups) = (0, 0);
            for i in 0..n {
                if masks[i] != 0 {
                    let mut found = false;
                    for (g, group) in groups.iter().enumerate() {
                        if masks[i] == *group {
                            allies[i] = g as i8;
                            found = true;
                        }
                    }
                    if !found {
                        groups[numgroups] = masks[i];
                        allies[i] = numgroups as i8;
                        numgroups += 1;
                    }
                } else {
                    allies[i] = -1;
                    if self.sides[i].active {
                        soloteams += 1;
                    }
                }
            }
            if numgroups == 0 || (soloteams == 0 && numgroups == 1) {
                allies.fill(-1);
            }
        }
        for i in 0..n {
            self.sides[i].ally = if allies[i] == -1 {
                None
            } else {
                Some(allies[i])
            };
        }
        let mut wire_allies = [-1i8; 6];
        for (index, value) in allies.iter().enumerate().take(6) {
            wire_allies[index] = *value;
        }
        self.broadcast_mission(&wire::change_alliances(&wire_allies), None)
    }

    /// `CheckPositionRequest` (`Server.SideIntegrity.cs:38-121`): the refusal
    /// reason for seating `peer` on `side_id`, or `None`.
    fn refusal(
        &self,
        side_id: i16,
        peer: u32,
        seat_cap: i32,
        allow_defections: bool,
        identities: &BTreeMap<u32, Identity>,
    ) -> Option<i32> {
        let seat = self.seat(peer)?;
        let Some(side) = self.sides.iter().find(|side| side.id == side_id) else {
            return Some(DPR_SIDE_GONE);
        };
        if !side.active {
            return Some(DPR_SIDE_GONE);
        }
        // `:4583-4590` — defections.
        if self.stage == STAGE_STARTED && !allow_defections {
            if seat.side_id != TEAM_LOBBY && seat.side_id != side_id {
                return Some(DPR_NO_DEFECTIONS);
            }
            if seat.side_id >= 0 {
                return Some(DPR_NO_DEFECTIONS);
            }
        }
        if self.lock_sides {
            return Some(DPR_SIDES_LOCKED);
        }
        if self.stage == STAGE_OVER {
            return Some(DPR_SERVER_PAUSED);
        }
        let count = self.count_on_side(side_id, Some(peer));
        // `:4626-4635` — no base before capacity.
        if self.stage != STAGE_NOT_STARTED && !self.base_sides.contains(&side_id) {
            return Some(DPR_NO_BASE);
        }
        if count >= seat_cap {
            return Some(DPR_TEAM_FULL);
        }
        if self.stage != STAGE_NOT_STARTED {
            let imbalance = i64::from(self.params.body.i_max_imbalance);
            let mut max_players = i64::from(seat_cap);
            if imbalance != 0x7fff {
                for other in self.sides.iter().filter(|side| side.active) {
                    max_players = max_players
                        .min(i64::from(self.count_on_side(other.id, Some(peer))) + imbalance);
                }
            }
            let rank = seat.score.rank;
            if i64::from(count) >= max_players && !(rank <= 4 && i64::from(count) < max_players + 2)
            {
                return Some(DPR_TEAM_BALANCE);
            }
            if self.params.body.i_max_imbalance == 0x7ffe {
                let rank_sum = |sid: i16| -> i64 {
                    self.seats
                        .iter()
                        .flatten()
                        .filter(|seat| seat.side_id == sid)
                        .map(|seat| i64::from(seat.score.rank.max(1)))
                        .sum()
                };
                if self
                    .sides
                    .iter()
                    .filter(|side| side.active)
                    .any(|other| rank_sum(side_id) > rank_sum(other.id))
                {
                    return Some(DPR_TEAM_BALANCE);
                }
            }
        }
        // `:4708-4721` — the squad-game join gates.
        if self.squad_game {
            if count > 0
                && side
                    .squad_id
                    .as_deref()
                    .is_some_and(|squad| !peer_is_member(identities, peer, squad))
            {
                return Some(DPR_WRONG_SQUAD);
            } else if let Some((preferred, _)) = preferred_squad_of(identities, peer) {
                if !peer_is_member(identities, peer, &preferred) {
                    return Some(DPR_CANT_LEAD_SQUAD);
                }
            } else {
                return Some(DPR_CANT_LEAD_SQUAD);
            }
        }
        None
    }

    /// `TryJoinSideCore` (`Server.Lobby.cs:3894-4055`; native
    /// `fsmission.cpp:539-661`): quit the old side, elect leader/owner, set the
    /// squad, then announce. The Started-stage money/dock halves
    /// (`fsmission.cpp:720-831`) are the combat plane's; the scripts reach this
    /// only in the lobby, where native emits none of them.
    fn try_join_side(
        &mut self,
        peer: u32,
        new_side_id: i16,
        identities: &BTreeMap<u32, Identity>,
        packets: &mut Vec<Packet>,
    ) {
        let Some(seat) = self.seat(peer) else {
            return;
        };
        let old_side = seat.side_id;
        let ship_id = seat.ship_id;
        if old_side != new_side_id && old_side != TEAM_LOBBY && old_side >= 0 {
            self.leave_side(peer, QSR_SWITCHING_SIDES, identities, packets);
        }
        let new_leader = self.count_on_side(new_side_id, Some(peer)) == 0;
        let mut new_owner = false;
        if new_leader {
            new_owner = match self.owner_side {
                None => true,
                Some(owner) => self.count_on_side(owner, Some(peer)) == 0,
            };
            if let Some(position) = self.sides.iter().position(|side| side.id == new_side_id) {
                self.sides[position].leader_ship_id = Some(ship_id);
                self.establish_side_squad(position, peer, identities, packets);
            }
            if new_owner {
                self.owner_side = Some(new_side_id);
            }
        }
        if let Some(seat) = self.seat_mut(peer) {
            seat.side_id = new_side_id;
        }
        // `fsmission.cpp:736` — a real side change marks the lobby dirty.
        if old_side != new_side_id {
            self.dirty += 1;
        }
        packets.extend(self.broadcast_mission(&wire::join_side(new_side_id, ship_id), None));
        if old_side != new_side_id && old_side >= TEAM_LOBBY {
            // `fsmission.cpp:736` / `Server.Lobby.cs:4030-4037` — a real side
            // change re-sends the new side's development/initial tech masks and
            // bucket statuses to the switcher (`SendSideTechToPeer`).
            if let Some(position) = self.sides.iter().position(|side| side.id == new_side_id) {
                packets.extend(self.side_tech(peer, position));
            }
        }
        if new_leader {
            packets
                .extend(self.broadcast_mission(&wire::set_team_leader(new_side_id, ship_id), None));
            if new_owner {
                packets.extend(
                    self.broadcast_mission(&wire::set_mission_owner(new_side_id, ship_id), None),
                );
            }
        }
    }

    /// `SendSideTechToPeer` (`Server.Lobby.cs:4595-4634`): CREATE_BUCKETS(191)
    /// with the side's development/initial masks, then one BUCKET_STATUS(65)
    /// per bucket, to the joining peer only.
    fn side_tech(&self, peer: u32, side: usize) -> Vec<Packet> {
        let s = &self.sides[side];
        let world_side = WorldSide {
            id: s.id,
            civ_id: s.civ_id,
            name: s.name.clone(),
            color_bits: s.color_bits,
            buckets: s.buckets.clone(),
            development_techs: s.development_techs.clone(),
            initial_techs: s.initial_techs.clone(),
        };
        let mut out = vec![Packet::single(
            peer,
            crate::session::join::burst::create_buckets(&world_side),
        )];
        for bucket in &s.buckets {
            out.push(Packet::single(
                peer,
                crate::session::join::burst::bucket_status(s.id, bucket),
            ));
        }
        out
    }

    /// `LeaveSideForSwitch` (`Server.Lobby.cs:2417-2492`) as used by a side
    /// switch or a squad boot: leader succession, then the whole-mission
    /// QUIT_SIDE(126), then the team-lobby park.
    fn leave_side(
        &mut self,
        peer: u32,
        reason: i32,
        identities: &BTreeMap<u32, Identity>,
        packets: &mut Vec<Packet>,
    ) {
        let Some(seat) = self.seat(peer) else {
            return;
        };
        if seat.side_id < 0 {
            return;
        }
        let ship_id = seat.ship_id;
        let side_id = seat.side_id;
        self.handle_leader_succession(ship_id, side_id, identities, packets);
        packets.extend(self.broadcast_mission(&wire::quit_side(ship_id, reason), None));
        if let Some(seat) = self.seat_mut(peer) {
            seat.side_id = TEAM_LOBBY;
        }
        // `fsmission.cpp:1070-1080` — team-lobby park marks the lobby dirty.
        self.dirty += 1;
    }

    /// `HandleLeaderSuccession` (`Server.Lobby.cs:3747-3940`; native
    /// `fsmission.cpp:917-1099`).
    fn handle_leader_succession(
        &mut self,
        ship_id: i16,
        side_id: i16,
        identities: &BTreeMap<u32, Identity>,
        packets: &mut Vec<Packet>,
    ) {
        let Some(position) = self.sides.iter().position(|side| side.id == side_id) else {
            return;
        };
        if self.sides[position].leader_ship_id != Some(ship_id) {
            return;
        }
        let mut remaining: Vec<i16> = self
            .seats
            .iter()
            .flatten()
            .filter(|seat| seat.side_id == side_id && seat.ship_id != ship_id)
            .map(|seat| seat.ship_id)
            .collect();
        if !remaining.is_empty() {
            remaining.sort_unstable();
            let new_leader = remaining[0];
            self.sides[position].leader_ship_id = Some(new_leader);
            packets
                .extend(self.broadcast_mission(&wire::set_team_leader(side_id, new_leader), None));
            if self.owner_side == Some(side_id) {
                packets.extend(
                    self.broadcast_mission(&wire::set_mission_owner(side_id, new_leader), None),
                );
            }
            // `fsmission.cpp:1154-1155` — a pre-start leader exit re-fits the
            // side's squad.
            if self.stage == STAGE_NOT_STARTED && self.sides[position].squad_id.is_some() {
                self.maintain_squad_leadership(position, Some(ship_id), identities, packets);
            }
            return;
        }
        // The side is now empty.
        self.sides[position].leader_ship_id = None;
        if self.stage == STAGE_NOT_STARTED {
            // `fsmission.cpp:1008-1009` — an empty pre-start side clears its squad.
            self.apply_side_squad(position, None, None, identities, packets);
        }
        let was_owner = self.owner_side == Some(side_id);
        if was_owner {
            self.owner_side = None;
            for other in 0..self.sides.len() {
                if self.sides[other].id == side_id {
                    continue;
                }
                let Some(leader) = self.sides[other].leader_ship_id else {
                    continue;
                };
                if self.count_on_side(self.sides[other].id, None) == 0 {
                    continue;
                }
                let owner = self.sides[other].id;
                self.owner_side = Some(owner);
                packets.extend(self.broadcast_mission(&wire::set_team_leader(owner, leader), None));
                packets
                    .extend(self.broadcast_mission(&wire::set_mission_owner(owner, leader), None));
                break;
            }
        }
        // `fsmission.cpp:930-958,1158` — last-player rules for the side.
        if self.stage == STAGE_NOT_STARTED {
            self.sides[position].auto_accept = true;
            packets.extend(self.broadcast_mission(&wire::auto_accept(side_id, true), None));
        }
    }

    /// `EstablishSideSquadFromLeader` (`Server.Squads.cs:80-107`; native
    /// `fsmission.cpp:661-690`).
    fn establish_side_squad(
        &mut self,
        side: usize,
        peer: u32,
        identities: &BTreeMap<u32, Identity>,
        packets: &mut Vec<Packet>,
    ) {
        if !self.squad_game {
            self.apply_side_squad(side, None, None, identities, packets);
            return;
        }
        let (id, name) = match preferred_squad_of(identities, peer) {
            Some((id, name)) => (Some(id), Some(name)),
            None => (None, None),
        };
        self.apply_side_squad(side, id, name, identities, packets);
    }

    /// `SetSideSquad` (`Server.Squads.cs:121-150`; native
    /// `fsmission.cpp:1612-1641`): set the squad, boot non-members (squad games
    /// only) and relay SET_TEAM_INFO(15).
    fn apply_side_squad(
        &mut self,
        side: usize,
        squad_id: Option<String>,
        squad_name: Option<String>,
        identities: &BTreeMap<u32, Identity>,
        packets: &mut Vec<Packet>,
    ) {
        let changed = self.sides[side].squad_id != squad_id;
        self.sides[side].squad_id = squad_id.clone();
        self.sides[side].squad_name = squad_name;
        if !changed {
            return;
        }
        if self.squad_game && squad_id.is_some() {
            let side_id = self.sides[side].id;
            let boots: Vec<u32> = self
                .seats
                .iter()
                .flatten()
                .filter(|seat| seat.side_id == side_id)
                .filter(|seat| identities.contains_key(&seat.peer))
                .filter(|seat| {
                    !squad_id
                        .as_deref()
                        .is_some_and(|squad| peer_is_member(identities, seat.peer, squad))
                })
                .map(|seat| seat.peer)
                .collect();
            for peer in boots {
                self.leave_side(peer, QSR_SQUAD_CHANGE, identities, packets);
            }
        }
        // `fsmission.cpp:1669` — SetSideSquad ends in SetLobbyIsDirty.
        self.dirty += 1;
        self.relay_side_squad(side, packets);
    }

    /// `RelaySideSquad` (`Server.Squads.cs:270-294`, native
    /// `fsmission.cpp:1580-1590,1645-1668`).
    fn relay_side_squad(&self, side: usize, packets: &mut Vec<Packet>) {
        let s = &self.sides[side];
        let name = if self.lock_team_settings {
            s.name.clone()
        } else if s.squad_id.is_some() {
            s.squad_name.clone().unwrap_or_default()
        } else {
            s.name.clone()
        };
        let message = wire::set_team_info(wire::squad_wire_id(s.squad_id.as_deref()), s.id, &name);
        packets.extend(self.broadcast_mission(&message, None));
    }

    /// `SetSideName` (`Server.MissionParams.cs:545-558`; native
    /// `fsmission.cpp:1564-1600`): truncate to 24 characters and broadcast
    /// SET_TEAM_INFO(15) with the side's current squad id.
    fn set_side_name(&mut self, side: usize, name: &str, packets: &mut Vec<Packet>) {
        let trimmed: String = name.chars().take(24).collect();
        self.sides[side].name = trimmed.clone();
        let message = wire::set_team_info(
            wire::squad_wire_id(self.sides[side].squad_id.as_deref()),
            self.sides[side].id,
            &trimmed,
        );
        packets.extend(self.broadcast_mission(&message, None));
    }

    /// `MaintainSquadLeadership` (`Server.Squads.cs:174-227`; native
    /// `fsmission.cpp:1683-1739`): the current leader's preferred squad, then
    /// the first teammate who can lead one, then a boot of the whole side.
    fn maintain_squad_leadership(
        &mut self,
        side: usize,
        departed_leader: Option<i16>,
        identities: &BTreeMap<u32, Identity>,
        packets: &mut Vec<Packet>,
    ) {
        let side_id = self.sides[side].id;
        let Some(leader_ship) = self.sides[side].leader_ship_id else {
            return;
        };
        let Some(leader_peer) = self.seat_by_ship(leader_ship).map(|seat| seat.peer) else {
            return;
        };
        let leader_can_lead = self.sides[side]
            .squad_id
            .as_deref()
            .is_none_or(|squad| peer_is_member(identities, leader_peer, squad));
        if self.sides[side].squad_id.is_some() && leader_can_lead {
            return;
        }
        let mut chosen = preferred_squad_of(identities, leader_peer);
        if chosen.is_none() {
            let mut candidates: Vec<i16> = self
                .seats
                .iter()
                .flatten()
                .filter(|seat| seat.side_id == side_id && Some(seat.ship_id) != departed_leader)
                .map(|seat| seat.ship_id)
                .collect();
            candidates.sort_unstable();
            for ship_id in candidates {
                let Some(peer) = self.seat_by_ship(ship_id).map(|seat| seat.peer) else {
                    continue;
                };
                if let Some((id, name)) = preferred_squad_of(identities, peer) {
                    chosen = Some((id, name));
                    self.sides[side].leader_ship_id = Some(ship_id);
                    packets.extend(
                        self.broadcast_mission(&wire::set_team_leader(side_id, ship_id), None),
                    );
                    break;
                }
            }
        }
        let (id, name) = match chosen {
            Some((id, name)) => (Some(id), Some(name)),
            None => (None, None),
        };
        self.apply_side_squad(side, id.clone(), name, identities, packets);
        if id.is_some() {
            return;
        }
        // No squad leader at all: boot every player on the side
        // (`fsmission.cpp:1724-1737`).
        let boots: Vec<u32> = self
            .seats
            .iter()
            .flatten()
            .filter(|seat| seat.side_id == side_id && Some(seat.ship_id) != departed_leader)
            .map(|seat| seat.peer)
            .collect();
        for peer in boots {
            self.leave_side(peer, QSR_SQUAD_CHANGE, identities, packets);
        }
    }

    /// `RecomputeSideReady` (`Server.Lobby.cs:1827-1889`): only a real flip
    /// broadcasts TEAM_READY(46).
    fn recompute_side_ready(&mut self, side_id: i16) -> Vec<Packet> {
        let Some(position) = self.sides.iter().position(|side| side.id == side_id) else {
            return Vec::new();
        };
        let peers: Vec<u32> = self
            .seats
            .iter()
            .flatten()
            .filter(|seat| seat.side_id == side_id)
            .map(|seat| seat.peer)
            .collect();
        let floor = i32::from(self.params.body.n_min_players_per_team).max(1);
        let new_ready = if (peers.len() as i32) < floor {
            false
        } else if self.sides[position].force_ready {
            true
        } else {
            peers
                .iter()
                .all(|peer| self.seat(*peer).is_some_and(|seat| seat.ready))
        };
        if self.sides[position].ready == new_ready {
            return Vec::new();
        }
        self.sides[position].ready = new_ready;
        self.broadcast_mission(&wire::team_ready(side_id, new_ready), None)
    }
}
