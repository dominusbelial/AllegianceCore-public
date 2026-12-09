//! SP-6/P727/P789/P799/P837/P953/P1093/P1116 C# preset projection,
//! `Allegiance.SinglePlayer/SkirmishOptions.cs:128-180,240-298`. Presets
//! override native starting-money/tech/visibility/lives parameters; the
//! underlying native rules remain H48/H49/H50/H51, not this orchestration.
use super::{Config, Harness, Unlock};

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Speed {
    #[default]
    Normal,
    Fast,
    Showcase,
}
#[derive(Clone, Copy, Debug)]
pub struct Skirmish {
    pub team_size: i32,
    pub speed: Speed,
    pub research_speed: f64,
    pub research: bool,
    pub lan: bool,
    pub lives: i16,
}
#[derive(Clone, Debug)]
pub struct SkirmishPreset {
    pub config: Config,
    pub preset: bool,
    pub show_map: bool,
    pub lives: i16,
    pub max_players_per_team: i32,
    pub max_team_imbalance: i16,
    pub npc_wingman_ammo_resupply: bool,
    pub side_select_auto_seat: Option<f64>,
    pub min_update_hz: f64,
}
impl Skirmish {
    pub fn project(self) -> SkirmishPreset {
        let (income, research) = match self.speed {
            Speed::Normal => (1.0, self.research_speed),
            Speed::Fast => (8.0, 4.0),
            Speed::Showcase => (5000.0, 8.0),
        };
        let enabled = !self.lan && !self.research;
        SkirmishPreset {
            config: Config {
                tech_mode: if self.research {
                    "research"
                } else {
                    "unlocked"
                }
                .into(),
                income_multiplier: income,
                research_time_scale: research,
                finale_timeout_seconds: 300.0,
                match_cap_seconds: 0.0,
                harness: Harness {
                    enabled,
                    money: 1_000_000,
                    ignore_tech: !self.research,
                    ignore_tech_explicit: true,
                    ..Harness::default()
                },
                unlock: Unlock {
                    enabled,
                    money: 1_000_000,
                    ..Unlock::default()
                },
                ..Config::default()
            },
            preset: !self.lan,
            show_map: self.team_size < 30,
            lives: self.lives,
            max_players_per_team: self.team_size + if self.lan { 6 } else { 10 },
            max_team_imbalance: if self.lan { 1 } else { i16::MAX },
            npc_wingman_ammo_resupply: !self.lan,
            side_select_auto_seat: (self.speed == Speed::Showcase).then_some(30.0),
            min_update_hz: if self.lan || self.team_size == 200 {
                2.0
            } else {
                20.0
            },
        }
    }
}
