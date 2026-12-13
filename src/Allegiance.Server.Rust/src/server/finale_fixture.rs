//! Opt-in public fixture initial conditions, never a timer-triggered result.
//! H41 collisions/H51 kills/H52 goals remain the only path to match completion.
use super::{StartupError, live::LiveWorld};
use crate::sim::motion::{Controls, Vector};

pub struct Fixture {
    at: Option<f64>,
    armed: bool,
}
impl Fixture {
    pub fn new(at: Option<f64>) -> Self {
        Self { at, armed: false }
    }
    pub fn advance(
        &mut self,
        world: &mut LiveWorld,
        now: f64,
        peers: usize,
    ) -> Result<bool, StartupError> {
        if self.armed || peers < 3 || self.at.is_none_or(|at| now < at) {
            return Ok(false);
        }
        let core = world.state.core.clone();
        let sector = world.stages.sectors[0].id;
        for (wire, side, z) in [(900, 0, 0.), (901, 1, -65.)] {
            let ga = core.civilizations.get(side).map(|c| &c.gas_base_attributes);
            world.insert_ship(
                wire,
                0,
                Some(side),
                sector,
                Vector([20000., 0., z]),
                now,
                ga,
            )?;
        }
        if !world.mount(900, 101, 0, 1) {
            return Err(StartupError(
                "live victory fixture weapon unavailable".into(),
            ));
        }
        let id = world.state.actor(901).unwrap().identity;
        world.state.ship_mut(901).unwrap().fraction = 0.01;
        world
            .state
            .actors
            .iter_mut()
            .find(|a| a.identity == id)
            .unwrap()
            .health
            .fraction = 0.01;
        world.controls(
            900,
            Controls {
                axes: [0.; 3],
                throttle: -1.,
            },
            32768,
        );
        self.armed = true;
        Ok(true)
    }
}
