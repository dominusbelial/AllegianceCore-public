//! Ordinary pregame/config consumers. H54 owns team decisions; H55 owns chat
//! debt, readiness and start countdowns. C# Server.Dispatch.cs:1251-1321,
//! 2509-2527; Server.Lobby.cs:1827-1882,2110-2171; Periodic.cs:33-42.
//! Native fsship.h:464-468; fsmission.cpp:5498-5529,2691-2710.
use super::*;
use crate::{
    session::{
        join::{Packet, engine::JoinSession},
        social::{self, SocialSession},
        team::{TeamSeat, TeamSession},
    },
    wire::{frame, messages_036_069 as wire},
};

pub struct Social {
    pub owner: SocialSession,
    pub countdown_start: f64,
    start_deadline: Option<f64>,
    countdown_seconds: f64,
}
impl Social {
    /// A successor has no start countdown from the retired incarnation.
    /// Server.Lobby.cs:700-701 removes both deadline dictionaries.
    pub fn reset_match(&mut self) {
        self.owner.set_stage(0);
        self.countdown_start = 0.;
        self.start_deadline = None;
    }
    pub fn new(settings: &super::super::bootstrap::Settings, join: &JoinSession) -> Self {
        let v = &settings.values;
        let g = &v["games"][0];
        let team = TeamSession::new(
            join.clone(),
            Vec::new(),
            number(g, "maxPlayersPerTeam", 100.) as i32,
            flag(g, "allowDefections", true),
            false,
        );
        let n = |p: &str, d: i32| {
            settings
                .effective
                .get(p)
                .and_then(|v| v.as_i64())
                .unwrap_or(d.into()) as i32
        };
        Self {
            countdown_start: 0.,
            start_deadline: None,
            countdown_seconds: f64::from(number(g, "startCountdownSeconds", 15.) as f32),
            owner: SocialSession::new(
                team,
                social::Config {
                    chat_budget_max: n("transport.chatBudgetMax", 1000),
                    chat_budget_cost: n("transport.chatBudgetCost", 20),
                    chat_budget_refill: n("transport.chatBudgetRefillPerTick", 5),
                    auto_start: flag(g, "autoStart", true),
                    min_players_per_team: number(g, "minPlayersPerTeam", 1.) as i32,
                    max_players_per_team: number(g, "maxPlayersPerTeam", 100.) as i32,
                    max_team_imbalance: number(g, "maxTeamImbalance", 32766.) as i32,
                    allow_empty_teams: flag(g, "allowEmptyTeams", true),
                    minimum_players_per_team: number(g, "minimumPlayersPerTeam", 1.) as i32,
                    start_countdown_seconds: f64::from(
                        number(g, "startCountdownSeconds", 15.) as f32
                    ),
                    npc_ships: join.config().world.npcs.len(),
                    lock_team_settings: flag(g, "lockTeamSettings", false),
                    ..Default::default()
                },
            ),
        }
    }
    pub fn synchronize(&mut self, join: &JoinSession, connected: impl Fn(u32) -> bool) {
        let input = join.snapshot();
        let team = self.owner.team_mut();
        team.ensure_adopted();
        if let Some(owner) = team.live_owner_side_mut() {
            *owner = input.mission_owner_side;
        }
        if let Some(stage) = team.live_stage_mut() {
            *stage = input.stage;
        }
        if let Some(slots) = team.live_seat_slots_mut() {
            slots.clear();
            slots.extend(input.seats.iter().filter(|s| connected(s.peer)).map(|s| {
                Some(TeamSeat {
                    peer: s.peer,
                    name: s.name.clone(),
                    ship_id: s.ship_id,
                    side_id: s.side_id,
                    sector_id: s.sector_id,
                    station_id: s.station_id,
                    hull_id: s.hull_id,
                    money: s.money,
                    score: s.score,
                    position_bits: s.position_bits,
                    wing_id: s.wing_id,
                    ready: false,
                })
            }));
        }
        for (side, leader) in team.live_side_leaders_mut() {
            *leader = input
                .sides
                .iter()
                .find(|s| s.id == side)
                .and_then(|s| s.leader_ship_id);
        }
        self.owner.refresh_live_seats();
    }
    /// H55 advances start/debt state together. Its standalone proof clock is
    /// replaced by H36's actual outer-loop cadence (Broadcast.cs:222-230).
    pub fn advance(&mut self, now: f64) -> Vec<Packet> {
        let packets = self
            .owner
            .tick(now)
            .into_iter()
            .filter(|p| {
                !p.messages
                    .iter()
                    .all(|m| frame::Header::read(m).is_some_and(|h| h.fmid == 35))
            })
            .collect();
        self.project_countdown(now);
        packets
    }
    pub fn clock(&self, now: f64) -> Vec<Packet> {
        if self.owner.stage() != 1 {
            return Vec::new();
        }
        let mut bytes = vec![0; crate::wire::messages::Ping::FIXED_SIZE];
        crate::wire::messages::Ping {
            time_client: 0,
            time_server: (now * 1000.) as u32,
            fmg: 0,
        }
        .encode(&mut bytes)
        .expect("countdown clock");
        self.owner
            .state()
            .seats
            .into_iter()
            .map(|s| Packet::single(s.peer, bytes.clone()))
            .collect()
    }
    pub fn message(&mut self, peer: u32, bytes: &[u8], now: f64) -> Vec<Packet> {
        self.owner.set_now(now);
        let packets = match frame::Header::read(bytes).map(|h| h.fmid) {
            Some(45) => wire::PlayerReady::decode(bytes)
                .map_or_else(|_| Vec::new(), |u| self.owner.player_ready(peer, u.f_ready)),
            Some(47) => wire::ForceTeamReady::decode(bytes).map_or_else(
                |_| Vec::new(),
                |u| {
                    self.owner
                        .force_team_ready(peer, u.side_id, u.f_force_ready)
                },
            ),
            Some(157) => self.owner.start_game(peer),
            _ => Vec::new(),
        };
        self.project_countdown(now);
        packets
    }

    // Keep the f64 target, not the quantized SET_START_TIME milliseconds.
    // CompleteStartCountdown anchors CountdownStart at its recorded deadline,
    // even when a late tick crosses it (Server.Lobby.cs:2159-2171,2237-2241).
    fn project_countdown(&mut self, now: f64) {
        if self.owner.stage() == 1 && self.start_deadline.is_none() {
            self.start_deadline = Some(now + self.countdown_seconds);
        } else if self.owner.stage() == 2
            && let Some(target) = self.start_deadline.take()
        {
            self.countdown_start = target;
        }
    }
}
