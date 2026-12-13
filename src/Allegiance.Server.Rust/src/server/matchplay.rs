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
    pub failure: Option<String>,
    pub end_cookies: Vec<(u32, u8)>,
    facts: Vec<super::live::victory::Fact>,
    fact_world: Option<crate::world::WorldKey>,
    fact_epoch: u64,
    fact_cursor: usize,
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
        // The explicit fixture uses native goal decisions against the live
        // graph. Research/preset finales retain their separate admission gate.
        if !ordinary
            && (!boot.session_flight
                || world.live.stages.stage != Stage::Started
                || flag(g, "autoRestart", false)
                || flag(v, "liveSettings.autoNextMatch.enabled", false)
                || !boot.join.world.npcs.is_empty()
                || !world.live.state.actors.is_empty()
                || !g["mapGen"].is_null()
                || boot.cold[0].options.home_swap != "off"
                || boot.cold[0].options.civ_rotation != "off"
                || boot.cold[0].options.civ_ids.iter().any(|&id| id < 0))
        {
            return Err(StartupError("normalGameScenario requires one Started fixed-map fixture, zero NPCs and disabled auto-restart".into()));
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
                conquest_percentage: number(goals, "conquestPercentage", 0.) as i16,
                territory_percentage: number(goals, "territoryPercentage", 100.) as i16,
                team_kills: number(goals, "teamKills", 0.) as i16,
                flags: number(goals, "flags", 0.) as i16,
                artifacts: number(goals, "artifacts", 0.) as i16,
                team_money: number(goals, "teamMoney", 0.) as f32,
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
        matcher.goals.conquest = number(goals, "conquestPercentage", 0.) as i16;
        matcher.goals.territory = number(goals, "territoryPercentage", 100.) as i16;
        matcher.goals.kills = number(goals, "teamKills", 0.) as i16;
        matcher.goals.flags = number(goals, "flags", 0.) as i16;
        matcher.goals.artifacts = number(goals, "artifacts", 0.) as i16;
        matcher.goals.money = number(goals, "teamMoney", 0.) as f32;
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
            failure: None,
            end_cookies: Vec::new(),
            facts: Vec::new(),
            fact_world: None,
            fact_epoch: 0,
            fact_cursor: 0,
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
        if self.fact_world != Some(world.key) || self.fact_epoch != world.live.state.victory_epoch {
            self.fact_world = Some(world.key);
            self.fact_epoch = world.live.state.victory_epoch;
            self.fact_cursor = 0;
            self.facts.clear();
        }
        self.facts
            .extend_from_slice(&world.live.state.victory_facts[self.fact_cursor..]);
        self.fact_cursor = world.live.state.victory_facts.len();
        for player in &mut self.matcher.players {
            player.connected = connected(player.connection)
                && snapshot.seats.iter().any(|s| s.peer == player.connection);
        }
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
            if let Some(&(flags, artifacts)) = world
                .live
                .state
                .host
                .as_ref()
                .and_then(|h| h.secured.get(&seat.peer))
            {
                player.score.flags = flags;
                player.score.artifacts = artifacts;
            }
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
            if let Some(bucket) = world.live.state.economy.cfg.buckets
                [..world.live.state.economy.cfg.bucket_count]
                .iter()
                .find(|b| b.side == side.id && b.item_type == 3 && b.dev_id == 1)
            {
                side.money_completed = bucket.completed;
                side.money_milliseconds = bucket.invested_ms;
            }
            if let Some(i) = world.live.state.sides.iter().position(|s| s.id == side.id) {
                side.ally = world.live.state.sides[i].ally_group.map(i16::from);
                side.flags = world.live.state.counters[i].flags;
                side.artifacts = world.live.state.counters[i].artifacts;
                side.base_captures = world.live.state.base_captures[i] as i16;
            }
        }
    }

    /// A fresh mission has fresh score, goal and timeout state, while the
    /// server's rotation selection streams survive (Lobby.cs:713-800).
    pub fn reset_successor(&mut self, world: &RuntimeWorld) {
        let mut matcher = m::Match::new(
            self.matcher
                .sides
                .iter()
                .map(|s| {
                    let mut fresh = m::Side::new(s.id, s.name.clone());
                    fresh.civ = s.civ;
                    fresh.color = s.color;
                    fresh
                })
                .collect(),
            Vec::new(),
            world.live.stages.sectors.len(),
            Vec::new(),
            self.matcher.float_constants.clone(),
        );
        matcher.goals = self.matcher.goals;
        matcher.policy = self.matcher.policy;
        self.matcher = matcher;
        self.failure = None;
        self.end_cookies.clear();
        self.facts.clear();
        self.fact_world = None;
        self.fact_epoch = 0;
        self.fact_cursor = 0;
    }
}

/// Borrowed H52 output is frozen before any successor state is installed.
/// Native fsmission.cpp:3427-3454; C# Lobby.cs:582-618.
#[derive(Default)]
pub struct Finished {
    pub packets: Vec<(u32, Vec<u8>)>,
    pub terminal: bool,
    pub update: bool,
}
impl crate::rules::matchplay::Sink for Finished {
    fn emit(&mut self, output: m::Output<'_>) {
        match output {
            m::Output::Publish { connection, packet } => {
                self.packets.push((connection, packet.to_vec()))
            }
            m::Output::RotationMayStart => self.terminal = true,
            m::Output::UpdateCheckMayStart => self.update = true,
            _ => {}
        }
    }
}
impl Game {
    /// Read the real committed simulation counters. No tick number or fixture
    /// countdown can fabricate a native goal win (Combat.cs:1669-1749).
    pub fn resolve_live(&mut self, now: f64) -> Finished {
        let mut output = Finished::default();
        if self.failure.is_none() {
            let facts = std::mem::take(&mut self.facts);
            for fact in facts {
                fact.apply(&mut self.matcher);
                let cookies = fact.cookies;
                match fact.trigger {
                    super::live::victory::Trigger::Kill => {
                        self.matcher.resolve_flags_kills(now, &mut output);
                    }
                    super::live::victory::Trigger::Secure { flag, pilot } => {
                        // OnShipDocked supplies its native pilot-specific text
                        // (Combat.cs:3152-3170; FedSrv.CPP:13149-13158).
                        let decision = if flag == -2 && self.matcher.goals.artifacts != 0 {
                            self.matcher.prosperity_artifacts()
                        } else if flag >= 0 && self.matcher.goals.flags != 0 {
                            self.matcher.flags_kills()
                        } else {
                            m::Decision::default()
                        };
                        if let Some(winner) = decision.winner {
                            output.game_state(&self.matcher);
                            let name = &self.matcher.side(winner).unwrap().name;
                            let kind = if flag == -2 { "artifact" } else { "flag" };
                            let reason =
                                format!("{name} wins with the {kind} recovered by {pilot}");
                            self.matcher
                                .declare(now, Some(winner), &reason, &mut output);
                        }
                    }
                }
                if output.terminal {
                    self.end_cookies = cookies;
                    return output;
                }
            }
            self.matcher.resolve_prosperity_artifacts(now, &mut output);
            self.matcher.resolve_flags_kills(now, &mut output);
        }
        output
    }
    pub fn resolve_clock(&mut self, now: f64) -> Finished {
        let mut output = Finished::default();
        if self.failure.is_none() {
            self.matcher.resolve_countdown(now, false, &mut output);
        }
        output
    }
}

impl Finished {
    // Host GAME_STATE projection, through the fixed H14 codec. The winner and
    // changed gate remain H52's (Server.Combat.cs:3154-3156,3165-3167).
    fn game_state(&mut self, game: &m::Match) {
        use crate::wire::{frame, messages_113_166::GameState};
        let mut body = GameState {
            conquest: [0; 6],
            territory: [0; 6],
            n_flags: [0; 6],
            n_artifacts: [0; 6],
        };
        for s in &game.sides {
            let i = s.id as usize;
            body.conquest[i] = s.conquest;
            body.territory[i] = s.territory;
            body.n_flags[i] = s.flags as u8;
            body.n_artifacts[i] = s.artifacts as u8;
        }
        let mut bytes = [0; 28];
        body.encode(&mut bytes).expect("GAME_STATE codec");
        let mut packet = vec![0; 32];
        frame::pack_into(&[&bytes], &mut packet).expect("GAME_STATE frame");
        for p in game.players.iter().filter(|p| p.connected && p.in_scope) {
            self.packets.push((p.connection, packet.clone()));
        }
    }
}
