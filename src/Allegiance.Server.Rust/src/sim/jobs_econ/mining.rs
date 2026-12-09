//! Igc/shipIGC.cpp:1950-1997,2092-2247 and asteroidigc.h:47-56,221-253.
//! C# gather-before-award, player proximity and sale arithmetic are retained.
use super::*;
impl Jobs {
    pub fn ready(&self, world: &dock::World, ship: u64, rock: u64) -> bool {
        let (Some(s), Some(j), Some(r)) = (world.ship(ship), self.job(ship), self.rock(rock))
        else {
            return false;
        };
        if !s.flying()
            || s.mission.is_none()
            || s.parent.is_some()
            || j.running
            || j.building
            || j.ripcording
            || !r.live
            || !r.mineable()
            || Some(r.sector) != s.sector
            || j.ore >= j.capacity
        {
            return false;
        }
        let npc = s.pilot_type < 10;
        if npc
            && (s.pilot_type != MINER
                || j.mining_target != Some(rock)
                || j.plan.is_some()
                || j.goto)
        {
            return false;
        }
        let radius = r.radius + s.radius() + 30.0;
        let distance = (s.position - r.position).length_squared();
        (if npc {
            distance < radius * radius
        } else {
            distance <= radius * radius
        }) && s.equipment.kinematics.velocity.length_squared() < 1.0
    }
    #[allow(clippy::too_many_arguments)] // Explicit host phase/geometry boundary.
    pub fn mining_tick(
        &mut self,
        world: &mut dock::World,
        sector: i16,
        now: f64,
        dt: f32,
        regeneration: f32,
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) {
        scratch.rocks.clear();
        scratch.rocks.extend(
            self.rocks
                .iter()
                .filter(|r| r.live && r.sector == sector)
                .map(|r| r.id),
        );
        if scratch.rocks.is_empty() {
            for &id in world.members(sector) {
                if let Some(j) = self.job_mut(id) {
                    j.mining = None;
                    j.is_mining = false;
                }
            }
            return;
        }
        // Snapshot before construction callbacks can remove the rock/builder.
        for n in 0..scratch.rocks.len() {
            let id = scratch.rocks[n];
            if let Some(r) = self.rock_mut(id).filter(|r| r.live) {
                r.regenerate(dt, regeneration);
            }
            self.asteroid_build_update(world, id, now, site);
        }
        scratch.ships.clear();
        scratch.ships.extend_from_slice(world.members(sector));
        scratch.previous.clear();
        scratch.contenders.clear();
        for n in 0..scratch.ships.len() {
            let id = scratch.ships[n];
            let Some(j) = self.job_mut(id) else {
                continue;
            };
            if j.mining.is_some() {
                scratch.previous.push(id);
            }
            j.mining = None;
            j.is_mining = false;
            let rock = if world.ship(id).is_some_and(|s| s.pilot_type < 10) {
                j.mining_target
            } else {
                self.rocks
                    .iter()
                    .find(|r| r.live && r.sector == sector && self.ready(world, id, r.id))
                    .map(|r| r.id)
            };
            if let Some(rock) = rock
                && self.ready(world, id, rock)
            {
                scratch.contenders.push((rock, id));
            }
        }
        // Dictionary insertion order is the first contender's rock order.
        for n in 0..scratch.contenders.len() {
            let (rock, first) = scratch.contenders[n];
            if scratch.contenders[..n].iter().any(|&(r, _)| r == rock) {
                continue;
            }
            let side = world.ship(first).and_then(|s| s.side);
            if scratch
                .contenders
                .iter()
                .filter(|&&(r, _)| r == rock)
                .any(|&(_, id)| !self.friendly(side, world.ship(id).and_then(|s| s.side)))
            {
                for k in 0..scratch.contenders.len() {
                    let (r, ship) = scratch.contenders[k];
                    if r == rock {
                        site.crowded(self, world, ship, now);
                    }
                }
                continue;
            }
            let mut winner = first;
            for &(_, id) in scratch.contenders.iter().filter(|&&(r, _)| r == rock) {
                if self.job(id).unwrap().ore < self.job(winner).unwrap().ore {
                    winner = id;
                }
            }
            for k in 0..scratch.contenders.len() {
                let (r, id) = scratch.contenders[k];
                if r == rock
                    && id != winner
                    && world
                        .ship(id)
                        .is_some_and(|s| s.pilot_type < 10 && s.side == side)
                {
                    self.redirect_displaced(world, id, scratch, site);
                }
            }
            // Live recheck accommodates synchronous owner mutation.
            if !world
                .ship(winner)
                .is_some_and(|s| s.flying() && s.sector == Some(sector))
                || !self.rock(rock).is_some_and(|r| r.live)
            {
                continue;
            }
            let pilot = world.ship(winner).unwrap().pilot_type;
            let j = self.job_mut(winner).unwrap();
            j.is_mining = true;
            let mut requested = dt * j.rate;
            if j.ore + requested >= j.capacity {
                requested = j.capacity - j.ore;
            }
            let actual = self.rock_mut(rock).unwrap().mine(requested);
            self.job_mut(winner).unwrap().ore += actual;
            if actual != requested && pilot == MINER {
                self.redirect_tapped(world, winner, scratch, site);
            }
            if let Some(fraction) = self.rock(rock).and_then(|r| r.pending_report) {
                site.event(self, world, Event::OreReport { rock, fraction });
                if let Some(r) = self.rock_mut(rock) {
                    r.pending_report = None;
                }
            }
            if let Some(j) = self.job_mut(winner)
                && (pilot >= 10 || j.mining_target == Some(rock))
            {
                j.mining = Some(rock);
            }
            site.event(
                self,
                world,
                Event::Mine {
                    ship: winner,
                    rock,
                    amount: actual,
                },
            );
        }
    }
    /// Call from H43's dock_complete seam. Igc/shipIGC.h:441-451: own base
    /// AND Unload; C# multiplies value*yield first, then ore*effective value.
    pub fn dock_sale(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        station: u64,
        site: &mut impl Site,
    ) -> bool {
        if let Some(j) = self.job_mut(ship)
            && !j.running
        {
            j.plan = None;
            j.plan_command = -1;
            j.accepted = None;
            j.accepted_command = -1;
        }
        let (Some(s), Some(st), Some(j)) =
            (world.ship(ship), world.station(station), self.job(ship))
        else {
            return false;
        };
        if j.ore <= 0.0
            || j.ore.is_nan()
            || st.capabilities & UNLOAD == 0
            || s.side != Some(st.side)
        {
            return false;
        }
        self.sell(world, ship, site)
    }
    fn sell(&mut self, world: &mut dock::World, ship: u64, site: &mut impl Site) -> bool {
        let Some(side) = world.ship(ship).and_then(|s| s.side) else {
            return false;
        };
        if !self.sides.iter().any(|s| s.id == side) {
            return false;
        }
        let j = self.job(ship).unwrap();
        let ore = j.ore;
        let proceeds = ore * j.value;
        // The .NET 10 oracle saturates float->Int64 (NaN becomes zero),
        // matching Rust's scalar cast. Keep the f32 product before conversion.
        let money = proceeds as i64;
        // StrategyOreSold observes the original hold and pre-credit treasury.
        site.event(
            self,
            world,
            Event::Sale {
                ship,
                side,
                ore,
                proceeds,
            },
        );
        site.credit(side, money);
        site.payday(self, world, side, proceeds);
        if let Some(j) = self.job_mut(ship) {
            j.ore = 0.0;
        }
        true
    }
    /// Teleport offload deliberately has no own-side, Unload or speed gate
    /// (Igc/shipIGC.cpp:1969-1992). Geometry is strict < at radius+100.
    pub fn teleport_unload(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) -> bool {
        let (Some(s), Some(j)) = (world.ship(ship), self.job(ship)) else {
            return false;
        };
        if !s.flying() || s.pilot_type != MINER || j.ore <= 0.0 || j.plan_command != 5 {
            return false;
        }
        let Some(st) = j.plan.and_then(|id| world.station(id)) else {
            return false;
        };
        let radius = st.radius + s.radius() + 100.0;
        if Some(st.sector) != s.sector
            || st.capabilities & TELEPORT_UNLOAD == 0
            || (s.position - st.position).length_squared() >= radius * radius
        {
            return false;
        }
        if !self.sell(world, ship, site) {
            return false;
        }
        let j = self.job_mut(ship).unwrap();
        j.running = false;
        j.plan = None;
        j.plan_command = -1;
        j.accepted = None;
        j.accepted_command = -1;
        j.mining_target = None;
        self.decide_miner(world, ship, false, scratch, site);
        true
    }
}

impl Jobs {
    /// Igc/shipIGC.cpp:2249-2260, C# Ship.NpcUpdates.cs:404-414. Ready NPCs
    /// hold mining controls before H45's ordinary travel/dodge. Facing reuses
    /// H45's exact TurnWingmanToFace port, including side turn/speed factors.
    pub fn mining_controls(
        &self,
        world: &mut dock::World,
        ship: u64,
        now: f64,
        ga: [f32; 4],
    ) -> bool {
        use crate::sim::orders::{combat, navigation};
        let Some(s) = world.ship(ship) else {
            return false;
        };
        let Some(rock) = self.job(ship).and_then(|j| j.mining_target) else {
            return false;
        };
        if s.pilot_type >= 10 || !self.ready(world, ship, rock) {
            return false;
        }
        let direction = self.rock(rock).unwrap().position - s.position;
        let mut controls = s.equipment.inputs.controls;
        if direction.length_squared() > 0.0 {
            let mover = navigation::mover(s, ga);
            let elapsed = now - s.equipment.last_update;
            let dt = if elapsed.is_nan() || elapsed > 0.001 {
                elapsed
            } else {
                0.001
            } as f32;
            controls =
                combat::turn_to_face(&mover, direction / direction.length(), dt, 1.0, controls).0;
        }
        controls.axes[2] = 1.0;
        controls.throttle = -1.0;
        let s = world.ship_mut(ship).unwrap();
        s.equipment.inputs.controls = controls;
        s.equipment.state_m &= 3 | 0x2000;
        true
    }
}
