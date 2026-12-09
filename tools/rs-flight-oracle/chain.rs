//! Proof composition only. Include H42's already-checked adapter read-only and
//! add boundary transfers around its original H35-H42 world. Equipment is moved
//! between owners with swap, never simulated in two pools; health/pose and the
//! single mission RNG are published at the same boundary as the C# callbacks.
#[allow(dead_code)]
pub mod combat {
    include!("../rs-transit-oracle/combat_driver.rs");
    pub struct Bridge {
        world: World,
    }
    impl Bridge {
        pub fn new(root: &Value) -> Self {
            Self {
                world: World::new(root),
            }
        }
        fn push(
            &mut self,
            dock: &mut crate::driver::Driver,
            transit: &allegiance_server::sim::transit::Transit,
        ) {
            let w = &mut self.world;
            w.tick = dock.trace.borrow().tick;
            for s in &dock.world.ships {
                if s.sector == Some(0) && dock.world.sectors[0].1.contains(&s.id) {
                    w.members.insert(s.id);
                } else {
                    w.members.remove(&s.id);
                }
            }
            w.rng = dock.random.rng.clone();
            w.draws = dock.random.draws as u64;
            for (a, s) in w.ships.iter_mut().zip(&mut dock.world.ships) {
                std::mem::swap(&mut a.live.as_mut().unwrap().eq, &mut s.equipment);
                let live = a.live.as_mut().unwrap();
                live.eq.inputs.ripcording =
                    transit.flight(s.id).is_some_and(|f| f.ripcord.is_some());
                // Warp InitClock rebases the actual H36 model as well as H40.
                live.rebase_clock();
                let eq = &live.eq;
                a.target.position = s.position;
                a.target.velocity = eq.kinematics.velocity;
                a.orientation = eq.kinematics.orientation;
                a.target.radius = 0.5 * eq.hull.length.value();
                a.target.side = s.side;
                a.target.parent = s.parent;
                a.target.docked = s.station.is_some();
                a.target.lifepod = eq.hull.habm_capabilities.0 & 4 != 0;
                a.target.signature = eq.hull.signature.value();
                a.target.ecm = eq.hull.ecm.value();
                a.health.fraction = s.fraction;
                a.health.max_hp = eq.hull.hit_points.value();
                a.health.defense = eq.hull.defense_type;
                a.shield = eq.shield_fraction;
                if !eq.parts.iter().any(|p| p.shield_type.is_some()) {
                    a.health.shield = None;
                }
                a.last_update = eq.last_update;
            }
        }
        fn pull(&mut self, dock: &mut crate::driver::Driver) {
            let w = &mut self.world;
            for (a, s) in w.ships.iter_mut().zip(&mut dock.world.ships) {
                s.position = a.target.position;
                s.fraction = a.health.fraction;
                std::mem::swap(&mut a.live.as_mut().unwrap().eq, &mut s.equipment);
                // H39 can change the velocity after the equipment phase.
                s.equipment.kinematics.velocity = a.target.velocity;
                s.equipment.kinematics.orientation = a.orientation;
            }
            dock.random.rng = w.rng.clone();
            dock.random.draws = w.draws as usize;
            dock.trace
                .borrow_mut()
                .out
                .push_str(&std::mem::take(&mut w.out));
        }
        pub fn advance(
            &mut self,
            dock: &mut crate::driver::Driver,
            c: &Value,
            transit: &allegiance_server::sim::transit::Transit,
        ) {
            self.push(dock, transit);
            self.world.apply(c);
            self.pull(dock);
        }
        pub fn dump(
            &mut self,
            dock: &mut crate::driver::Driver,
            transit: &allegiance_server::sim::transit::Transit,
        ) {
            self.push(dock, transit);
            self.world.dump();
            self.pull(dock);
        }
    }
}
