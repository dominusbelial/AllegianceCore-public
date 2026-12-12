//! H52/H52B process scenario over the canonical live world. C#
//! Server.Periodic.cs:33-69, Server.Lobby.cs:650-785,1030-1234;
//! native fsmission.cpp:2339-2504,3066-3454,3490-3527.
use super::{
    bootstrap::{Bootstrap, StartupError, flag, number, text},
    world::RuntimeWorld,
};
use crate::{
    rules::{matchplay as m, rotation as r},
    session::join::engine::JoinSession,
    world::Stage,
};

pub struct Game {
    pub matcher: m::Match,
    pub rotation: r::Rotation,
    pub rotations: u32,
}
impl Game {
    pub fn new(boot: &Bootstrap, world: &RuntimeWorld) -> Result<Self, StartupError> {
        Self::build(boot, world, false)
    }
    /// Ordinary assembly retains H52B's restart policy from the real config.
    /// C# Lifecycle.cs:98-101,1696; Lobby.cs:781-785,2192-2197.
    pub fn configured(boot: &Bootstrap, world: &RuntimeWorld) -> Result<Self, StartupError> {
        Self::build(boot, world, true)
    }
    fn build(boot: &Bootstrap, world: &RuntimeWorld, ordinary: bool) -> Result<Self, StartupError> {
        let v = &boot.settings.values;
        let g = &v["games"][0];
        let goals = &g["goals"];
        let duration = number(
            g,
            "gameLengthSeconds",
            number(goals, "gameLengthSeconds", 0.),
        ) as f32;
        // This public fixture closes the ordinary countdown path; other finale
        // policies keep their existing startup gate and separate family owners.
        if !ordinary
            && (!boot.session_flight
                || duration <= 0.
                || world.live.stages.stage != Stage::Started
                || number(goals, "conquestPercentage", 0.) != 0.
                || number(goals, "territoryPercentage", 100.) != 100.
                || ["teamKills", "flags", "artifacts", "teamMoney"]
                    .iter()
                    .any(|k| number(goals, k, 0.) != 0.)
                || flag(g, "autoRestart", false)
                || flag(v, "liveSettings.autoNextMatch.enabled", false)
                || !boot.join.world.npcs.is_empty()
                || !world.live.state.actors.is_empty()
                || !g["mapGen"].is_null()
                || boot.cold[0].options.home_swap != "off"
                || boot.cold[0].options.civ_rotation != "off"
                || boot.cold[0].options.civ_ids.iter().any(|&id| id < 0))
        {
            return Err(StartupError("normalGameScenario requires one Started countdown fixture, fixed map, zero NPCs and disabled auto-restart".into()));
        }
        let config = r::RotationConfig {
            name: text(g, "name", ""),
            teams: boot.join.world.sides.len(),
            side_names: boot
                .join
                .world
                .sides
                .iter()
                .map(|s| s.name.clone())
                .collect(),
            civ_ids: world
                .live
                .state
                .civilizations
                .iter()
                .map(|(_, c)| *c)
                .collect(),
            legal_civs: world
                .live
                .state
                .core
                .civilizations
                .rows()
                .iter()
                .map(|c| c.civilization_id)
                .collect(),
            civ_seed: Some(number(g, "civSeed", 20261207.) as i32),
            civ_rotation: r::CivRotation::Off,
            civ_rotation_text: "off".into(),
            home_swap: r::HomeSwap::Off,
            home_swap_text: "off".into(),
            map: Some(text(g, "map", "")),
            map_gen: None,
            map_rotation: None,
            goal_rotation: None,
            goals: r::Goals {
                game_length_seconds: duration,
                ..Default::default()
            },
            auto_restart: false,
            restart_countdown_seconds: None,
            auto_next_match: r::AutoNextMatch {
                enabled: ordinary && flag(v, "liveSettings.autoNextMatch.enabled", true),
                intermission_seconds: if ordinary {
                    number(v, "liveSettings.autoNextMatch.intermissionSeconds", 30.)
                } else {
                    0.
                },
            },
            initial_miners_per_team: if ordinary {
                boot.cold[0].options.research.initial_miners_per_team.max(0) as usize
            } else {
                0
            },
            debug_mode: false,
            match_cap_seconds: None,
            showcase_preset: false,
            allow_empty_teams: flag(g, "allowEmptyTeams", true),
        };
        config.validate().map_err(|e| StartupError(e.message()))?;
        let mut rotation = r::Rotation::new(config);
        rotation
            .advance_match()
            .map_err(|e| StartupError(e.message()))?;
        let sides = boot
            .join
            .world
            .sides
            .iter()
            .map(|side| {
                let mut out = m::Side::new(side.id, side.name.clone());
                out.civ = side.civ_id;
                out.color = side.color_bits.map(f32::from_bits);
                out
            })
            .collect();
        let mut matcher = m::Match::new(
            sides,
            Vec::new(),
            world.live.stages.sectors.len(),
            Vec::new(),
            world
                .live
                .state
                .core
                .base
                .constants
                .float_constants
                .iter()
                .map(|v| v.value())
                .collect(),
        );
        matcher.stage = if ordinary {
            Stage::NotStarted
        } else {
            Stage::Started
        };
        matcher.goals.duration = duration;
        matcher.policy.allow_empty = if ordinary {
            flag(g, "allowEmptyTeams", true)
        } else {
            true
        };
        matcher.policy.start_allow_empty = matcher.policy.allow_empty;
        Ok(Self {
            matcher,
            rotation,
            rotations: 0,
        })
    }
    pub fn refresh(
        &mut self,
        world: &RuntimeWorld,
        join: &JoinSession,
        now: f64,
        connected: impl Fn(u32) -> bool,
    ) {
        let snapshot = join.snapshot();
        for seat in &snapshot.seats {
            let index = if let Some(i) = self
                .matcher
                .players
                .iter()
                .position(|p| p.connection == seat.peer)
            {
                i
            } else {
                let mut player = m::Player::new(seat.peer, seat.name.clone(), Some(seat.side_id));
                player.connect_time = now;
                player.rank = seat.score.rank;
                player.score.commanding = snapshot
                    .sides
                    .iter()
                    .any(|s| s.leader_ship_id == Some(seat.ship_id));
                player.score.command_start = now;
                self.matcher.players.push(player);
                self.matcher.players.len() - 1
            };
            let player = &mut self.matcher.players[index];
            player.connected = connected(seat.peer);
            player.side = Some(seat.side_id);
            if let Some(loss) = world
                .live
                .state
                .host
                .as_ref()
                .and_then(|h| h.scores.get(&seat.peer))
            {
                player.score.apply_loss(*loss);
            }
        }
        for side in &mut self.matcher.sides {
            side.players = self
                .matcher
                .players
                .iter()
                .filter(|p| p.connected && p.side == Some(side.id))
                .count();
            if let Some(score) = world
                .live
                .state
                .host
                .as_ref()
                .and_then(|h| h.sides.get(&side.id))
            {
                side.kills = score.kills as i16;
                side.deaths = score.deaths as i16;
                side.ejections = score.ejections as i16;
            }
        }
    }
}
