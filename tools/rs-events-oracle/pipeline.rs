//! Full composition with the unmodified H61/H62/H60 owners.
use super::*;
struct Adapter<'a>(&'a mut dyn Offers);
impl exports::Offers for Adapter<'_> {
    fn offer(&mut self, p: u32, b: &[u8], _: allegiance_server::broadcast::publisher::Category) {
        self.0.offer(p, b, 0, true);
    }
}
impl Run {
    pub(super) fn after_step(
        &mut self,
        stage: Step,
        step: &Value,
        tick: u32,
        now: f64,
        out: &mut dyn Offers,
    ) {
        if !b(step, "periodic", true)
            && stage != Step::SealGunfire
            && stage != Step::Exports
            && stage != Step::Objectives
        {
            return;
        }
        match stage {
            Step::SealGunfire => {
                self.events.complete_gunfire(out);
                if self.full {
                    self.events.set_tick(tick);
                }
            }
            Step::Objectives if self.objective_requested => {
                self.objectives
                    .advance(&self.game, None, now, |peer, bytes| {
                        out.offer(peer, bytes, 0, true)
                    });
            }
            Step::Exports if self.full => {
                self.prefix(tick, now, Phase::After, out);
            }
            Step::Stations => {
                let ew = &mut self.export_world;
                ew.tick = tick as i64;
                let sweeper = &mut self.sweeper;
                self.events
                    .stations(&self.world, out, |side, peers, visible, sink| {
                        sweeper
                            .sweep_station_identities(ew, side, peers, visible, &mut Adapter(sink))
                            .unwrap();
                    });
            }
            Step::Asteroids => self.events.asteroids(&self.world, out),
            Step::Probes => self.events.probes(&self.world, out),
            Step::RankedPoses if self.full && self.schedule.includes(1, Phase::After) => {
                self.poses.ranked(out);
            }
            Step::Threats => self.events.threats(&self.world, out),
            Step::Warnings => self.events.warnings(&self.world, out),
            Step::MissileLock => {
                self.events
                    .locks(&self.world, |_| f(step, "mission_time", 1000.) as f64, out)
            }
            Step::Missiles => self.events.missiles(&self.world, now, out),
            Step::Mining => self.events.mining(&self.world, out),
            Step::Cloak => self.events.cloak(&self.world, out),
            Step::Track => self.events.track(&self.world, out),
            _ => {}
        }
    }

    fn rebuild_exports(&mut self, tick: u32) {
        let ew = &mut self.export_world;
        ew.tick = tick as i64;
        ew.stage_started = self.stage == 1 || self.stage == 2;
        ew.sides = (0..self.sides as i16).collect();
        ew.ships.clear();
        ew.models.clear();
        ew.peers.clear();
        for (j, s) in self.world.ships.iter().enumerate() {
            let mut v = exports::Ship::new(
                s.view.pose.id,
                s.view.side,
                s.view.sector as usize,
                s.hull_id,
            );
            v.cloaked = s.view.cloaked;
            v.alive = !s.view.dead;
            v.station_id = s.station_id.or(if s.view.docked { Some(1) } else { None });
            v.parent_id = s.view.parent.map(|p| self.world.ships[p].view.pose.id);
            v.turret = s.view.turret;
            v.npc = s.view.npc;
            v.loadout_version = s.loadout_version;
            v.parts = s
                .parts
                .chunks_exact(5)
                .map(|p| exports::encode::Part {
                    part_id: i16::from_le_bytes([p[0], p[1]]),
                    amount: i16::from_le_bytes([p[2], p[3]]),
                    mount_id: p[4],
                })
                .collect();
            for side in 0..self.sides as i16 {
                v.vis
                    .set_side_visibility(side, s.view.seen_sides & (1 << side) != 0);
            }
            ew.ships.push(v);
            ew.models.push(exports::ModelRef::Ship(j));
        }
        for p in &self.world.peers {
            let s = &self.world.ships[p.ship];
            ew.peers.push(exports::Peer {
                conn: p.id,
                ship: p.ship,
                side: s.view.side,
                sector: p.roster_sector as usize,
                name: s.name,
            });
        }
    }
    fn detection(&mut self) {
        for j in 0..self.world.ships.len() {
            let mut source = j;
            for _ in 0..16 {
                if let Some(p) = self.world.ships[source].view.parent {
                    source = p;
                } else {
                    break;
                }
            }
            let s = &self.world.ships[source];
            let detected = !s.view.docked
                && s.view.side.is_some_and(|own| {
                    (0..self.sides as i16)
                        .any(|side| side != own && s.view.seen_sides & (1 << side) != 0)
                });
            let ship = &mut self.world.ships[j];
            ship.detected_changed = ship.detected != detected;
            ship.detected = detected;
        }
    }
    pub(super) fn before(&mut self, tick: u32, now: f64, out: &mut dyn Offers) {
        let mut schedule = std::mem::take(&mut self.schedule);
        schedule.before(&[(1, self.stage == 2)], |step, _, _| {
            if step == Step::Mining {
                self.events.mining(&self.world, out);
            }
            if step == Step::Exports {
                self.prefix(tick.wrapping_sub(1), now, Phase::Before, out);
            }
            if step == Step::RankedPoses {
                self.poses.ranked(out);
            }
        });
        self.schedule = schedule;
    }
    pub(super) fn prefix(&mut self, tick: u32, now: f64, phase: Phase, out: &mut dyn Offers) {
        if !self.schedule.includes(1, phase) {
            return;
        }
        self.rebuild_exports(tick);
        self.events.prune(&self.world);
        self.sweeper
            .sweep_ship_exports(&self.export_world, &mut Adapter(out))
            .unwrap();
        self.sweeper
            .sweep_ship_statuses(&self.export_world, &mut Adapter(out))
            .unwrap();
        let flight = self.stage == 1 || self.stage == 2;
        self.state
            .cross_side_legacy(&self.world, tick, |_| true, |_| flight, out);
        self.detection();
        self.state.scan(&self.world, |_| true);
        self.poses
            .capture(&self.world, tick, now, 1000., |_| true)
            .unwrap();
        let cluster = &self.cluster;
        let flight = self.stage == 1 || self.stage == 2;
        self.state.project(
            &self.world,
            &self.poses,
            tick,
            |_| true,
            |_| flight,
            |_| {
                if cluster.is_empty() {
                    None
                } else {
                    Some(cluster.as_slice())
                }
            },
            out,
        );
    }
}
