//! C# port policy P473/P509/P655/P703/P727/P930, `ServerConfig.cs:9-40,
//! 635-727,1277-1298`. No native preset; money/tech overrides native
//! `FedSrv/fsmission.cpp:1948,1992-2004`, `Igc/sideigc.h:194-210`.

#[derive(Clone, Debug)]
pub struct Config {
    pub tech_mode: String,
    pub income_multiplier: f64,
    pub research_time_scale: f64,
    pub finale_timeout_seconds: f64,
    pub match_cap_seconds: f64,
    pub station_kills_decide_deadline: bool,
    pub loop_plans: bool,
    pub goal_rotation: bool,
    pub debug: bool,
    pub harness: Harness,
    pub unlock: Unlock,
}
impl Default for Config {
    fn default() -> Self {
        Self {
            tech_mode: "unlocked".into(),
            income_multiplier: 1.0,
            research_time_scale: 1.0,
            finale_timeout_seconds: 300.0,
            match_cap_seconds: 3600.0,
            station_kills_decide_deadline: false,
            loop_plans: false,
            goal_rotation: false,
            debug: false,
            harness: Harness::default(),
            unlock: Unlock::default(),
        }
    }
}
#[derive(Clone, Debug)]
pub struct Harness {
    pub enabled: bool,
    pub prefix: String,
    pub secret: Option<String>,
    pub money: i32,
    pub ignore_tech: bool,
    pub ignore_tech_explicit: bool,
}
impl Default for Harness {
    fn default() -> Self {
        Self {
            enabled: false,
            prefix: "mcp-".into(),
            secret: None,
            money: 0,
            ignore_tech: true,
            ignore_tech_explicit: false,
        }
    }
}
#[derive(Clone, Debug)]
pub struct Unlock {
    pub enabled: bool,
    pub all_tech: bool,
    pub all_tech_explicit: bool,
    pub money: i32,
}
impl Default for Unlock {
    fn default() -> Self {
        Self {
            enabled: false,
            all_tech: true,
            all_tech_explicit: false,
            money: 0,
        }
    }
}
/// Assembly context; the preset scope never follows a peer between worlds.
#[derive(Clone, Copy, Debug, Default)]
pub struct Game {
    pub player_created: bool,
    pub lan: bool,
    pub skirmish: bool,
}
impl Config {
    pub fn validate(&self) -> Result<(), &'static str> {
        if !matches!(self.tech_mode.as_str(), "unlocked" | "research") {
            return Err("showcase.techMode must be unlocked|research");
        }
        if !self.income_multiplier.is_finite() || !(1.0..=10000.0).contains(&self.income_multiplier)
        {
            return Err("showcase.incomeMultiplier must be finite and between 1 and 10000");
        }
        if !self.finale_timeout_seconds.is_finite()
            || !(1.0..=3600.0).contains(&self.finale_timeout_seconds)
        {
            return Err("showcase.finaleTimeoutSeconds must be finite and between 1 and 3600");
        }
        if !self.match_cap_seconds.is_finite()
            || self.match_cap_seconds != 0.0 && !(60.0..=86400.0).contains(&self.match_cap_seconds)
        {
            return Err(
                "showcase.matchCapSeconds must be finite and either 0 or between 60 and 86400",
            );
        }
        if !self.research_time_scale.is_finite()
            || !(1.0..=64.0).contains(&self.research_time_scale)
        {
            return Err("showcase.researchTimeScale must be finite and between 1 and 64");
        }
        Ok(())
    }
    /// Caller validates map/goal rotation first, as C# ResolveShowcaseMode does.
    /// `games` preserves config order and names for the first refusal.
    pub fn resolve(&mut self, games: &[(&str, bool)]) -> Result<(), String> {
        self.validate().map_err(str::to_owned)?;
        if self.tech_mode != "research" {
            return Ok(());
        }
        let conflict = if self.unlock.enabled {
            Some("liveSettings.testUnlock.enabled=true (wallet/tech grant)")
        } else if self.unlock.all_tech_explicit && self.unlock.all_tech {
            Some("liveSettings.testUnlock.allTech=true")
        } else if self.harness.enabled {
            Some("liveSettings.testHarness.enabled=true (purchase grant)")
        } else if self.harness.ignore_tech_explicit && self.harness.ignore_tech {
            Some("liveSettings.testHarness.ignoreTechGate=true")
        } else {
            None
        };
        if let Some(key) = conflict {
            return Err(format!("showcase.techMode=research conflicts with {key}"));
        }
        for &(name, allow) in games {
            if !allow {
                return Err(format!(
                    "showcase.techMode=research conflicts with games[{name}].allowDevelopments=false"
                ));
            }
        }
        self.unlock.all_tech = false;
        self.unlock.all_tech_explicit = true;
        self.harness.ignore_tech = false;
        self.harness.ignore_tech_explicit = true;
        Ok(())
    }
    pub fn effective_research_scale(&self) -> f64 {
        if self.tech_mode == "research" {
            self.research_time_scale
        } else {
            1.0
        }
    }
    /// P473/P509 seat order; P883 resume never re-grants. The buy path consumes
    /// only the returned tech bypass and still enforces pricing/mount legality.
    /// `Server.Lobby.cs:4711-4749`, `Server.Privileges.cs:16-22`.
    pub fn seat(
        &self,
        current: i32,
        name: Option<&str>,
        loopback: bool,
        authenticated: bool,
        resumed: bool,
    ) -> (i32, bool) {
        let privileged = if self.harness.secret.as_deref().is_none_or(str::is_empty) {
            loopback
        } else {
            authenticated
        };
        let harness = self.harness.enabled
            && !self.harness.prefix.is_empty()
            && name.is_some_and(|n| n.starts_with(&self.harness.prefix))
            && privileged;
        let mut money = current;
        if !resumed {
            if harness {
                money = self.harness.money;
            }
            if self.unlock.enabled {
                money = self.unlock.money;
            }
        }
        (money, harness && self.harness.ignore_tech)
    }
    /// P509 ORs buyability only; never marks development buckets complete nor
    /// applies global attributes. Caller announces SIDE_TECH_CHANGE to own side
    /// on EVERY call with peers, including idempotent grants.
    pub fn unlock_tech(&self, mask: &mut [u8; 50], required: &[u8; 50]) {
        if self.unlock.enabled && self.unlock.all_tech {
            for (byte, required) in mask.iter_mut().zip(required) {
                *byte |= required;
            }
        }
    }
}
