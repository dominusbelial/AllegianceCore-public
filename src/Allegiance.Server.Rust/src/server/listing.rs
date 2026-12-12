//! Live directory facts, sampled on the tick owner, sent by the H64 worker.
//! C# Server.Broadcast.cs:27-42, Server.MissionParams.cs:628-720;
//! native FedSrv/fsmission.cpp:3983-4096. H64 owns HTTP/JSON encoding.
use super::bootstrap::Bootstrap;
use crate::{
    service::directory::client::{GameParams, MissionListing, Payload},
    wire::messages_113_166::MissionParams,
};

pub struct Listing {
    templates: Vec<MissionListing>,
    can_join: [bool; 6],
    joiners: bool,
}
impl Listing {
    pub fn new(boot: &Bootstrap) -> Result<Self, String> {
        let mut templates = Vec::new();
        let mut can_join = [false; 6];
        let mut joiners = false;
        if !boot.join.missions.is_empty() {
            let params =
                MissionParams::decode_params(&boot.join.world.params).map_err(|e| e.to_string())?;
            joiners = params.bit(MissionParams::BIT_ALLOW_JOINERS);
            for (index, mission) in boot.join.missions.iter().enumerate() {
                // C# publishes its constructor snapshot before a process fixture
                // changes the live stage (Lifecycle.cs:1696;
                // Broadcast.cs:27-42). Ordinary boot also starts NotStarted.
                let stage = if boot.sync_to_client {
                    0
                } else {
                    mission.stage
                };
                let b = &params.body;
                let teams = if b.n_teams > 0 {
                    b.n_teams
                } else {
                    mission.sides.len() as i16
                };
                let per_team = i16::from(b.n_max_players_per_team);
                let total = i32::from(teams) * i32::from(per_team);
                let max_players = if b.n_total_max_players_per_game > 0 {
                    total.min(i32::from(b.n_total_max_players_per_game))
                } else {
                    total
                };
                for side in &mission.sides {
                    if (0..6).contains(&side.id) {
                        can_join[side.id as usize] = stage == 0
                            || boot
                                .join
                                .world
                                .sectors
                                .iter()
                                .flat_map(|s| &s.stations)
                                .any(|st| st.side_id == side.id && st.restart);
                    }
                }
                templates.push(MissionListing {
                    cookie: mission.cookie,
                    name: boot.settings.values["games"][index]["name"]
                        .as_str()
                        .unwrap_or("")
                        .into(),
                    player_count: 0,
                    password_required: !mission.password.is_empty(),
                    game: GameParams {
                        allow_developments: params.bit(MissionParams::BIT_ALLOW_DEVELOPMENTS),
                        lives: i32::from(b.i_lives),
                        in_progress: matches!(stage, 1 | 2),
                        goal_conquest: b.conquest_percentage != 0,
                        goal_territory: b.territory_percentage != 100,
                        goal_deathmatch: b.goal_team_kills != 0,
                        goal_flags: b.goal_flags_count != 0,
                        goal_artifacts: b.goal_artifacts_count != 0,
                        goal_prosperity: b.f_goal_team_money != 0.,
                        goal_countdown: b.dt_game_length > 0.,
                        allow_friendly_fire: params.allow_friendly_fire(),
                        allow_allied_viz: params.allow_allied_viz(),
                        teams,
                        max_players_per_game: max_players,
                        min_players_per_team: i16::from(b.n_min_players_per_team),
                        max_players_per_team: per_team,
                        countdown_started: stage == 1
                            || (stage == 0 && params.bit(MissionParams::BIT_AUTO_RESTART)),
                        squad_game: mission.squad_game,
                        invulnerable_stations: params.bit(MissionParams::BIT_INVULNERABLE_STATIONS),
                        ..Default::default()
                    },
                });
            }
        }
        Ok(Self {
            templates,
            can_join,
            joiners,
        })
    }
    pub fn update(&self, payload: &mut Payload, players: i32, per_side: [i32; 6]) {
        let mut missions = self.templates.clone();
        for mission in &mut missions {
            mission.player_count = players;
            let game = &mut mission.game;
            game.num_players = players;
            game.any_slots_available = false;
            game.guaranteed_slots_available = false;
            if (self.joiners || !game.in_progress) && game.teams > 0 {
                for (side, count) in per_side
                    .iter()
                    .enumerate()
                    .take(usize::try_from(game.teams).unwrap_or(0).min(6))
                {
                    if self.can_join[side] && i32::from(game.max_players_per_team) - count != 0 {
                        game.any_slots_available = true;
                        game.guaranteed_slots_available = true;
                    }
                }
            }
        }
        payload.game = missions.first().map(|m| m.game.clone());
        payload.mission_name = missions.first().map(|m| m.name.clone()).unwrap_or_default();
        payload.missions = Some(missions);
    }
}
