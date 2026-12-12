//! C# Server.Timescale.cs:68-86,96-159,239-269,276-305 and
//! Server.Lifecycle.cs:1790-1809. TiDi is a C# port policy, absent in native.
use super::*;
use crate::sim::stages::tidi::{Controller, Params};

pub struct Dilation {
    pub controller: Option<Controller>,
    pub scale: f64,
    previous_ms: u128,
}
impl Dilation {
    pub fn new(config: &ResolvedConfig, period: f64) -> Self {
        Self::from_values(&config.values, period)
    }
    pub fn from_settings(settings: &super::super::bootstrap::Settings, period: f64) -> Self {
        Self::from_values(&settings.values, period)
    }
    fn from_values(v: &serde_json::Value, period: f64) -> Self {
        let fixed = v["liveSettings"]["timeScale"].as_f64();
        let scale = fixed.unwrap_or(1.).clamp(0.1, 1.);
        let enabled = fixed.is_none()
            && text(v, "liveSettings.timeDilation", "auto")
                .trim()
                .eq_ignore_ascii_case("auto");
        let controller = enabled.then(|| {
            Controller::new(Params {
                nominal_period: period,
                min_scale: 0.1,
                max_scale: 1.,
                alpha: number(v, "liveSettings.timeDilationAlpha", 0.07),
                engage_ratio: number(v, "liveSettings.timeDilationEngageRatio", 1.005),
                release_ratio: number(v, "liveSettings.timeDilationReleaseRatio", 0.965),
                deadband: number(v, "liveSettings.timeDilationDeadband", 0.010),
                max_change_per_second: number(
                    v,
                    "liveSettings.timeDilationMaxChangePerSecond",
                    0.040,
                ),
                control_interval: number(v, "liveSettings.timeDilationControlIntervalSeconds", 0.5),
            })
        });
        Self {
            controller,
            scale,
            previous_ms: 0,
        }
    }
    pub fn manual(&mut self, scale: f64) {
        self.scale = scale.clamp(0.1, 1.);
        if let Some(c) = &mut self.controller {
            c.set_manual(self.scale);
        }
    }
    pub fn observe(&mut self, cost: f64, wall: f64, paused: bool) -> bool {
        if paused {
            return false;
        }
        let Some(c) = &mut self.controller else {
            return false;
        };
        if c.observe(cost, wall) && (c.scale - self.scale).abs() >= 1e-9 {
            self.scale = c.scale;
            true
        } else {
            false
        }
    }
    pub fn tick(&mut self, cost: f64, elapsed_ms: u128, paused: bool) -> bool {
        let wall = elapsed_ms.saturating_sub(self.previous_ms) as f64 / 1000.;
        self.previous_ms = elapsed_ms;
        self.observe(cost, wall, paused)
    }
}
