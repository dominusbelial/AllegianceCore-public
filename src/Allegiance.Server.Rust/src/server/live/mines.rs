//! H42 mines at H36's model/contact boundaries. C# Mine.cs:91-125,174-311,
//! Sector.cs:3871-4013; native mineigc.cpp:88-156, mineigc.h:75-142,170-181,
//! clusterIGC.cpp:322-335. All decay/dwell/worst-hit math stays in H42.
use super::*;
use crate::sim::expendable as ex;

pub struct Mine {
    pub wire: i16,
    pub identity: u64,
    pub visibility: usize,
    pub value: ex::Mine,
    pub(super) order: u64,
}
pub(super) struct Scratch {
    ships: Vec<u64>,
    pass: ex::MinePass,
}
impl Default for Scratch {
    fn default() -> Self {
        Self {
            ships: Vec::new(),
            pass: ex::MinePass::new(128),
        }
    }
}
// The mine's only lifecycle callbacks are synchronous notification facts. The
// owner has committed its fraction/live bit before the next participant runs.
struct Lifecycle<'a> {
    random: &'a mut NetRandom,
    destroyed: bool,
}
impl ex::Site for Lifecycle<'_> {
    fn random(&mut self) -> f64 {
        self.random.next_double()
    }
    fn target(&self, _: u64) -> Option<ex::Target> {
        None
    }
    fn target_at(&self, _: usize) -> Option<ex::Target> {
        None
    }
    fn event(&mut self, event: ex::Event) {
        if matches!(event, ex::Event::MineDestroyed(_)) {
            self.destroyed = true;
        }
    }
}
impl LiveWorld {
    /// Direct deployment seam. Launcher inventory/control admission remains
    /// gated; a public fixture supplies deployment inputs, never damage output.
    pub fn insert_mine(
        &mut self,
        kind: i16,
        launcher: Option<i16>,
        sector: i16,
        position: Vector,
        now: f64,
    ) -> Result<i16, StartupError> {
        if !self.stages.sectors.iter().any(|s| s.id == sector) {
            return Err(StartupError("mine sector absent from live world".into()));
        }
        let kind = ex::MineType::from(
            self.state
                .core
                .mines
                .get(kind)
                .ok_or_else(|| StartupError("mine type absent from live core".into()))?,
        );
        let launcher = launcher
            .map(|wire| {
                self.state
                    .actor(wire)
                    .map(|a| a.identity)
                    .ok_or_else(|| StartupError("mine launcher absent from live world".into()))
            })
            .transpose()?;
        let side = launcher
            .and_then(|id| self.state.ships.ship(id))
            .and_then(|s| s.side);
        let identity = self.state.allocate_identity();
        let wire = self.state.object_ids.allocate();
        self.state.object_ids.retain(wire);
        let order = self.state.allocate_model_order();
        self.state
            .model_tails
            .iter_mut()
            .find(|s| s.0 == sector)
            .unwrap()
            .1 = order;
        let visibility = self.state.visibility.len();
        self.state.visibility.push(SideVisibility::new(true));
        self.state.mines.push(Mine {
            wire,
            identity,
            visibility,
            order,
            value: ex::Mine::new(identity, kind, position, launcher, side, sector, now),
        });
        Ok(wire)
    }
}
impl State {
    pub(super) fn mine_models(&mut self, now: f64, before: u64) {
        for mine in self
            .mines
            .iter_mut()
            .filter(|m| m.value.live && m.value.sector == self.active_sector && m.order < before)
        {
            let mut site = Lifecycle {
                random: &mut self.random,
                destroyed: false,
            };
            mine.value.update(now, &mut site);
            if site.destroyed {
                self.effects.push(Effect::MineDestroyed {
                    mine: mine.identity,
                    fraction: mine.value.fraction,
                });
            }
            if !mine.value.live {
                self.object_ids.release(mine.wire);
            }
        }
    }
    pub(super) fn mine_contacts(&mut self, event: stages::Event, scratch: &mut Scratch) {
        scratch.ships.clear();
        scratch
            .ships
            .extend_from_slice(self.ships.members(event.sector));
        scratch.pass.clear();
        for mine in self
            .mines
            .iter_mut()
            .filter(|m| m.value.live && m.value.sector == event.sector)
        {
            for &identity in &scratch.ships {
                let Some(ship) = self.ships.ship(identity) else {
                    continue;
                };
                if mine.value.launcher == Some(identity) {
                    continue;
                }
                let actor = self.actors.iter().find(|a| a.identity == identity).unwrap();
                let mut target = ex::Target::ship(
                    actor.wire_id as i64 as u64,
                    ship.side,
                    event.sector,
                    ship.position,
                    ship.equipment.kinematics.velocity,
                    ship.radius(),
                );
                target.dead = ship.dead();
                target.docked = ship.station.is_some();
                target.parent = ship.parent;
                let launcher = mine.value.launcher;
                // H42's deterministic spark seed is specified in WIRE IDs
                // (Sector.cs:3976), while graph references are opaque. Lend
                // those wire values only for this native law invocation. The
                // real self-launcher predicate above uses object identity, so
                // a recycled launcher wire ID never gains false immunity.
                mine.value.id = mine.wire as i64 as u64;
                mine.value.launcher = launcher.map(|_| u64::MAX - 65536);
                let mut site = Lifecycle {
                    random: &mut self.random,
                    destroyed: false,
                };
                let hit = mine
                    .value
                    .contact(target, event.time, event.delta as f32, &mut site);
                mine.value.id = mine.identity;
                mine.value.launcher = launcher;
                if let Some(mut hit) = hit {
                    hit.mine = mine.identity;
                    hit.ship = identity;
                    hit.launcher = launcher;
                    scratch.pass.record(hit);
                }
                if site.destroyed {
                    self.effects.push(Effect::MineDestroyed {
                        mine: mine.identity,
                        fraction: mine.value.fraction,
                    });
                }
                if !mine.value.live {
                    self.object_ids.release(mine.wire);
                    break;
                }
            }
        }
        for &identity in scratch.ships.iter().rev() {
            let Some(actor) = self.actors.iter().find(|a| a.identity == identity) else {
                continue;
            };
            let mut last = actor.last_mine_explosion;
            scratch.pass.apply(identity, &mut last, &mut Damage(self));
            if let Some(actor) = self.actors.iter_mut().find(|a| a.identity == identity) {
                actor.last_mine_explosion = last;
            }
        }
    }
    pub(super) fn reduce_mine(&mut self, id: u64, amount: f32) {
        let Some(mine) = self
            .mines
            .iter_mut()
            .find(|m| m.identity == id && m.value.live)
        else {
            return;
        };
        let mut site = Lifecycle {
            random: &mut self.random,
            destroyed: false,
        };
        mine.value.reduce_strength(amount, &mut site);
        if site.destroyed {
            self.effects.push(Effect::MineDestroyed {
                mine: mine.identity,
                fraction: mine.value.fraction,
            });
        }
        if !mine.value.live {
            self.object_ids.release(mine.wire);
        }
    }
}
struct Damage<'a>(&'a mut State);
impl ex::Site for Damage<'_> {
    fn random(&mut self) -> f64 {
        self.0.random.next_double()
    }
    fn target(&self, id: u64) -> Option<ex::Target> {
        let ship = self.0.ships.ship(id)?;
        let mut target = ex::Target::ship(
            id,
            ship.side,
            ship.sector?,
            ship.position,
            ship.equipment.kinematics.velocity,
            ship.radius(),
        );
        target.dead = ship.dead();
        target.docked = ship.station.is_some();
        target.parent = ship.parent;
        Some(target)
    }
    fn target_at(&self, index: usize) -> Option<ex::Target> {
        self.target(*self.0.ships.members(self.0.active_sector).get(index)?)
    }
    fn present(&self, id: u64) -> bool {
        self.0.ships.ship(id).is_some() && self.0.ships.members(self.0.active_sector).contains(&id)
    }
    fn dealer(&self, id: u64) -> Option<fire::Dealer> {
        fire::CombatSite::dealer(self.0, id)
    }
    fn receive(&mut self, id: u64, hit: fire::Hit) -> fire::DamageResult {
        self.0.receive(id, hit)
    }
    fn event(&mut self, event: ex::Event) {
        if let ex::Event::MineHit { mine, ship, p1, p2 } = event {
            self.0.effects.push(Effect::MineHit { mine, ship, p1, p2 });
        }
    }
}
