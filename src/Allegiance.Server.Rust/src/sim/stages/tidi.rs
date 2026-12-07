//! C#-port policy: Sim/TimeDilationController.cs:141-239 (no native TiDi).
#[derive(Clone, Copy, Debug)]
pub struct Params {
    pub nominal_period: f64,
    pub min_scale: f64,
    pub max_scale: f64,
    pub alpha: f64,
    pub engage_ratio: f64,
    pub release_ratio: f64,
    pub deadband: f64,
    pub max_change_per_second: f64,
    pub control_interval: f64,
}
impl Params {
    pub fn new(nominal_period: f64) -> Self {
        Self {
            nominal_period,
            min_scale: 0.1,
            max_scale: 1.0,
            alpha: 0.05,
            engage_ratio: 1.0,
            release_ratio: 0.9,
            deadband: 0.012,
            max_change_per_second: 0.033,
            control_interval: 0.5,
        }
    }
}
#[derive(Clone, Debug)]
pub struct Controller {
    pub params: Params,
    pub scale: f64,
    pub smoothed_cost: f64,
    pub engaged: bool,
    pub manual: bool,
    has_cost: bool,
    accrued_wall: f64,
}
// Math.Clamp in C# preserves NaN, including when used as the input.
fn clamp(v: f64, lo: f64, hi: f64) -> f64 {
    assert!(
        lo.partial_cmp(&hi) != Some(std::cmp::Ordering::Greater),
        "invalid TiDi bounds"
    );
    if v < lo {
        lo
    } else if v > hi {
        hi
    } else {
        v
    }
}
impl Controller {
    pub fn new(params: Params) -> Self {
        Self {
            params,
            scale: 1.0,
            smoothed_cost: 0.0,
            engaged: false,
            manual: false,
            has_cost: false,
            accrued_wall: 0.0,
        }
    }
    pub fn set_manual(&mut self, scale: f64) {
        self.manual = true;
        self.scale = clamp(scale, self.params.min_scale, self.params.max_scale);
    }
    pub fn clear_manual(&mut self) -> bool {
        std::mem::replace(&mut self.manual, false)
    }
    pub fn observe(&mut self, mut cost: f64, mut wall: f64) -> bool {
        let p = self.params;
        if cost < 0.0 {
            cost = 0.0;
        }
        if wall < 0.0 {
            wall = 0.0;
        }
        self.smoothed_cost = if self.has_cost {
            p.alpha * cost + (1.0 - p.alpha) * self.smoothed_cost
        } else {
            cost
        };
        self.has_cost = true;
        if self.manual {
            return false;
        }
        self.accrued_wall += wall;
        if self.accrued_wall < p.control_interval {
            return false;
        }
        let ratio = self.smoothed_cost / p.nominal_period;
        if !self.engaged && ratio > p.engage_ratio {
            self.engaged = true;
        } else if self.engaged && ratio < p.release_ratio {
            self.engaged = false;
        }
        let target = if self.engaged {
            clamp(
                p.nominal_period / self.smoothed_cost,
                p.min_scale,
                p.max_scale,
            )
        } else {
            1.0
        };
        let mut changed = false;
        if (target - self.scale).abs() > p.deadband {
            let max_step = p.max_change_per_second * self.accrued_wall;
            let step = clamp((target - self.scale).abs(), 0.0, max_step);
            if step > 0.0 {
                self.scale += if target > self.scale { step } else { -step };
                changed = true;
            }
        }
        self.accrued_wall = 0.0;
        changed
    }
}
