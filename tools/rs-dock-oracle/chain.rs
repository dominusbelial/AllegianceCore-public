//! Proof composition only. Include H42's already-checked adapter read-only and
//! add boundary transfers around its original H35-H42 world. Equipment is moved
//! between owners with swap, never simulated in two pools; health/pose and the
//! single mission RNG are published at the same boundary as the C# callbacks.
#[allow(dead_code)]
mod combat {
    include!("../rs-expendable-oracle/driver.rs");
    pub struct Bridge {
        world: World,
    }
    impl Bridge {
        pub fn new(root: &Value) -> Self {
            Self {
                world: World::new(root),
            }
        }
        fn push(&mut self, dock: &mut crate::driver::Driver) {
            let w = &mut self.world;
            w.tick = dock.trace.borrow().tick;
            w.rng = dock.random.rng.clone();
            w.draws = dock.random.draws as u64;
            for (a, s) in w.ships.iter_mut().zip(&mut dock.world.ships) {
                std::mem::swap(&mut a.live.as_mut().unwrap().eq, &mut s.equipment);
                let eq = &a.live.as_ref().unwrap().eq;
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
        pub fn advance(&mut self, dock: &mut crate::driver::Driver, c: &Value) {
            self.push(dock);
            self.world.apply(c);
            self.pull(dock);
        }
        pub fn dump(&mut self, dock: &mut crate::driver::Driver) {
            self.push(dock);
            self.world.dump();
            self.pull(dock);
        }
    }
}
pub fn run(root: &serde_json::Value) -> String {
    let mut combat = combat::Bridge::new(root);
    let mut dock = crate::driver::Driver::new(root);
    for (tick, c) in root["steps"].as_array().unwrap().iter().enumerate() {
        dock.trace.borrow_mut().tick = tick;
        for a in c["before"].as_array().unwrap() {
            dock.apply(a);
        }
        combat.advance(&mut dock, c);
        for a in c["after"].as_array().unwrap() {
            dock.apply(a);
        }
        combat.dump(&mut dock);
        dock.dump();
    }
    std::mem::take(&mut dock.trace.borrow_mut().out)
}
