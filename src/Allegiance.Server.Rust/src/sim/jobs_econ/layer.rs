//! Layer default parks; an explicit lay consumes the ship even if the probe
//! factory refuses placement. C# Ship.cs:5140-5225; native shipIGC.cpp:2810-2829,
//! FedSrv/FedSrv.CPP:13770-13860. C# ArmLayerBuild is deterministic, unlike
//! native probe-at-warp's random pitch/yaw; do not invent those random draws.
use super::*;
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Expendable {
    Mine(i16),
    Probe(i16),
}
impl Jobs {
    #[allow(clippy::too_many_arguments)] // Explicit host phase/geometry boundary.
    pub fn arm_layer(
        &mut self,
        world: &dock::World,
        ship: u64,
        sector: i16,
        position: Vector,
        mut forward: Vector,
        warp_radius: f32,
        mine_radius: Option<f32>,
    ) -> bool {
        let (Some(s), Some(j)) = (world.ship(ship), self.job_mut(ship)) else {
            return false;
        };
        if s.mission.is_none() || s.sector.is_none() {
            return false;
        }
        if forward.length_squared() < 1e-6 {
            forward = Vector([0.0, 0.0, 1.0]);
        }
        let transit_radius = warp_radius + s.radius();
        let standoff = transit_radius + mine_radius.unwrap_or(0.0);
        j.running = false;
        j.building = false;
        j.drilling = false;
        j.plan = None;
        j.plan_command = -1;
        j.goto = false;
        j.mining_target = None;
        j.layer_target = None;
        j.builder_target = None;
        j.lay = Some(LayGoal {
            sector,
            position: position - forward * standoff,
            reach: standoff + 80.0,
        });
        j.layer_finished = false;
        true
    }
    pub fn try_lay(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        now: f64,
        site: &mut impl Site,
    ) -> bool {
        world.with_snapshot(|world| self.try_lay_inner(world, ship, now, site))
    }
    fn try_lay_inner(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        now: f64,
        site: &mut impl Site,
    ) -> bool {
        let (Some(s), Some(j)) = (world.ship(ship), self.job(ship)) else {
            return false;
        };
        let Some(goal) = j.lay else {
            return false;
        };
        if s.pilot_type != LAYER || s.sector != Some(goal.sector) {
            return false;
        }
        if j.native {
            if !j.layer_finished || s.station.is_some() {
                return false;
            }
        } else if (goal.position - s.position).length() > goal.reach {
            return false;
        }
        let j = self.job_mut(ship).unwrap();
        j.layer_finished = false;
        j.lay = None;
        let Some(kind) = j.laid_type else {
            return true;
        };
        let slot = world.index(ship).unwrap();
        site.deploy(self, world, ship, kind, now);
        world.ships[slot].clear_loadout();
        site.event(self, world, Event::LoadoutCleared { ship });
        let s = &mut world.ships[slot];
        s.equipment.set_ammo(0);
        s.equipment.set_fuel(0.0);
        site.event(
            self,
            world,
            Event::Lay {
                ship,
                expendable: kind,
                now,
            },
        );
        site.kill_layer(self, world, ship, now);
        true
    }
}
