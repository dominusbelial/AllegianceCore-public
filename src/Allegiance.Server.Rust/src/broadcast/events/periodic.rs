//! Native per-side batches: FedSrv/fsship.cpp:817-915. P324 cadence,
//! P230/P234/P255/HUD-12 feedback and P374 server warnings are C# policy.
//! Native warning selection: Igc/common.cpp:2490-2526, igc.h:5361-5405;
//! missile warning: WinTrek/trekigc.cpp:5025-5071, Igc/shipIGC.h:1481-1484.
use super::{Events, Offers, Ship, Threat, World, encode, seen};
use crate::wire::compact::Percent;
use crate::wire::extensions::{
    ClusterWarningUpdate, MissileLockUpdate, MissileTrackWarningUpdate, OwnShipCloakUpdate,
    OwnShipMiningUpdate, ShipWarningUpdate,
};
fn percent(v: f32) -> u8 {
    Percent::from_fraction(v.clamp(0., 1.)).raw()
}
fn first_side(world: &World, mission: u32, index: usize) -> Option<i16> {
    let s = &world.ships[world.peers[index].ship];
    let side = s.view.side?;
    if s.view.mission != mission
        || world.peers[..index].iter().any(|p| {
            world.ships[p.ship].view.mission == mission
                && world.ships[p.ship].view.side == Some(side)
        })
    {
        None
    } else {
        Some(side)
    }
}
impl Events {
    /// Called at the H61 sweep boundary, rather than during a hit callback:
    /// pending rounds may still refer to a now-dead launcher's prior pose.
    pub fn prune(&mut self, world: &World) {
        self.sync(world);
        for state in &mut self.states {
            let viewer = &world.ships[state.peer.ship];
            state.poses.retain(|p| {
                world.ships.iter().any(|s| {
                    s.view.identity == p.identity
                        && s.active()
                        && s.view.sector == state.peer.sector
                        && s.visible(viewer, state.peer.admin)
                })
            });
        }
    }
    fn gather(&mut self, world: &World, mission: u32, side: i16) {
        self.audience.clear();
        for p in &world.peers {
            let s = &world.ships[p.ship];
            if s.view.mission == mission && s.view.side == Some(side) {
                self.audience.push(p.id);
            }
        }
    }
    fn due(&self, side: i16) -> bool {
        self.tick.is_multiple_of(10) || self.dirty_sides.contains(&side)
    }
    /// The H61 caller uses the callback to `sweep_station_identities` before
    /// the health frame; indices retain the supplied station registration order.
    pub fn stations(
        &mut self,
        world: &World,
        out: &mut dyn Offers,
        mut identities: impl FnMut(i16, &[u32], &[usize], &mut dyn Offers),
    ) {
        for &mission in &world.missions {
            for i in 0..world.peers.len() {
                let Some(side) = first_side(world, mission, i) else {
                    continue;
                };
                if !self.due(side) {
                    continue;
                }
                self.visible.clear();
                for (j, s) in world.stations.iter().enumerate() {
                    if s.mission == mission && seen(s.seen, side) {
                        self.visible.push(j);
                    }
                }
                if self.visible.is_empty() {
                    continue;
                }
                self.gather(world, mission, side);
                identities(side, &self.audience, &self.visible, out);
                encode::array(&mut self.message, 57, self.visible.len(), 4);
                for (j, &idx) in self.visible.iter().enumerate() {
                    let s = &world.stations[idx];
                    let at = 8 + 4 * j;
                    encode::i16_at(&mut self.message, at, s.id);
                    self.message[at + 2] = percent(s.hull);
                    self.message[at + 3] = percent(s.shield);
                }
                for j in 0..self.audience.len() {
                    self.offer_message(self.audience[j], 3, out);
                }
            }
        }
    }
    pub fn asteroids(&mut self, world: &World, out: &mut dyn Offers) {
        for &mission in &world.missions {
            for i in 0..world.peers.len() {
                let Some(side) = first_side(world, mission, i) else {
                    continue;
                };
                if !self.due(side) {
                    continue;
                }
                let count = world
                    .asteroids
                    .iter()
                    .filter(|a| a.mission == mission && seen(a.seen, side))
                    .count();
                if count == 0 {
                    continue;
                }
                encode::array(&mut self.message, 179, count, 13);
                for (j, a) in world
                    .asteroids
                    .iter()
                    .filter(|a| a.mission == mission && seen(a.seen, side))
                    .enumerate()
                {
                    let at = 8 + 13 * j;
                    encode::i16_at(&mut self.message, at, a.id);
                    encode::u16_at(&mut self.message, at + 2, 0);
                    encode::i16_at(&mut self.message, at + 4, 0);
                    encode::i16_at(&mut self.message, at + 6, 0);
                    encode::i16_at(&mut self.message, at + 8, 0);
                    encode::i16_at(
                        &mut self.message,
                        at + 10,
                        a.ore.clamp(-32768., 32767.) as i16,
                    );
                    self.message[at + 12] = percent(a.fraction);
                }
                self.gather(world, mission, side);
                for j in 0..self.audience.len() {
                    self.offer_message(self.audience[j], 4, out);
                }
            }
        }
    }
    pub fn probes(&mut self, world: &World, out: &mut dyn Offers) {
        for &mission in &world.missions {
            for i in 0..world.peers.len() {
                let Some(side) = first_side(world, mission, i) else {
                    continue;
                };
                if !self.due(side) {
                    continue;
                }
                let count = world
                    .probes
                    .iter()
                    .filter(|p| p.mission == mission && seen(p.seen, side))
                    .count();
                if count == 0 {
                    continue;
                }
                encode::array(&mut self.message, 92, count, 3);
                for (j, p) in world
                    .probes
                    .iter()
                    .filter(|p| p.mission == mission && seen(p.seen, side))
                    .enumerate()
                {
                    let at = 8 + 3 * j;
                    encode::i16_at(&mut self.message, at, p.id);
                    self.message[at + 2] = percent(p.fraction);
                }
                self.gather(world, mission, side);
                for j in 0..self.audience.len() {
                    self.offer_message(self.audience[j], 5, out);
                }
            }
        }
        self.dirty_sides.clear();
    }
    pub fn warnings(&mut self, world: &World, out: &mut dyn Offers) {
        for p in &world.peers {
            let s = &world.ships[p.ship];
            self.message.resize(8, 0);
            ShipWarningUpdate {
                ship_id: s.view.pose.id,
                mask: if !s.view.docked && s.view.parent.is_none() && !s.view.dead {
                    s.warning
                } else {
                    0
                },
                reserved: 0,
            }
            .encode(&mut self.message)
            .expect("warning");
            self.offer_message(p.id, 0, out);
        }
    }
    pub fn locks(
        &mut self,
        world: &World,
        mission_time: impl Fn(u32) -> f64,
        out: &mut dyn Offers,
    ) {
        for p in &world.peers {
            let s = &world.ships[p.ship];
            let Some(l) = &s.lock else {
                continue;
            };
            self.message.resize(35, 0);
            let ready = l.amount > 0 && l.mounted >= 1. && mission_time(s.view.mission) > l.loaded;
            MissileLockUpdate {
                ship_id: s.view.pose.id,
                target_ship_id: l.target_id,
                lock_percent: percent(l.fraction),
                target_type: l.target_type | if ready { 0 } else { 0x80 },
                target_position: l.target_position,
                missile_name: l.name,
            }
            .encode(&mut self.message)
            .expect("lock");
            self.offer_message(p.id, 7, out);
        }
    }
    pub fn mining(&mut self, world: &World, out: &mut dyn Offers) {
        for p in &world.peers {
            let (a, b) = world.ships[p.ship].mining.unwrap_or((-1, -1));
            self.message.resize(8, 0);
            OwnShipMiningUpdate {
                cluster_id: a,
                asteroid_id: b,
            }
            .encode(&mut self.message)
            .expect("mining");
            self.offer_message(p.id, 9, out);
        }
    }
    pub fn cloak(&mut self, world: &World, out: &mut dyn Offers) {
        for p in &world.peers {
            let s = &world.ships[p.ship];
            let source = &world.ships[s.view.parent.unwrap_or(p.ship)];
            self.message.resize(8, 0);
            OwnShipCloakUpdate {
                cloaking: source.cloaking,
            }
            .encode(&mut self.message)
            .expect("cloak");
            self.offer_message(p.id, 13, out);
        }
    }
    pub fn track(&mut self, world: &World, out: &mut dyn Offers) {
        for p in &world.peers {
            let s = &world.ships[p.ship];
            let source = s.view.parent.unwrap_or(p.ship);
            let mut tracked = false;
            let mut best = 0.;
            for m in &world.missiles {
                if m.mission == s.view.mission
                    && m.sector == world.ships[source].view.sector
                    && m.target == Some(source)
                {
                    tracked = true;
                    if m.lock > best {
                        best = m.lock;
                    }
                }
            }
            self.message.resize(6, 0);
            MissileTrackWarningUpdate {
                tracked,
                best_lock_percent: if tracked { percent(best) } else { 0 },
            }
            .encode(&mut self.message)
            .expect("track");
            self.offer_message(p.id, 8, out);
        }
    }
    pub fn missiles(&mut self, world: &World, now: f64, out: &mut dyn Offers) {
        self.sync(world);
        for index in 0..self.states.len() {
            let peer = self.states[index].peer;
            if !world.peers.iter().any(|p| p.id == peer.id) {
                continue;
            }
            let mission = world.ships[peer.ship].view.mission;
            self.visible.clear();
            for (j, m) in world.missiles.iter().enumerate() {
                if m.mission != mission || m.sector != peer.sector {
                    continue;
                }
                let Some(source) = m.launcher else {
                    continue;
                };
                let known = self.states[index].missiles.contains(&m.identity);
                if Self::source_visible(world, peer, source) {
                    if world.ships[source].active() {
                        self.ensure_pose(world, index, source, now, out);
                    } else if !known {
                        continue;
                    }
                } else if !known {
                    continue;
                }
                if !known {
                    self.states[index].missiles.push(m.identity);
                }
                self.visible.push(j);
            }
            if self.visible.is_empty() {
                continue;
            }
            encode::array(&mut self.message, 205, self.visible.len(), 32);
            for (j, &idx) in self.visible.iter().enumerate() {
                let m = &world.missiles[idx];
                let at = 8 + 32 * j;
                encode::i16_at(&mut self.message, at, m.id);
                encode::i16_at(&mut self.message, at + 2, m.type_id);
                encode::i16_at(&mut self.message, at + 4, m.sector);
                encode::vector(&mut self.message, at + 8, m.position);
                encode::vector(&mut self.message, at + 20, m.forward);
            }
            self.offer_message(peer.id, 6, out);
        }
    }
    pub fn threats(&mut self, world: &World, out: &mut dyn Offers) {
        self.threats.retain(|t| {
            world.peers.iter().any(|p| {
                world.ships[p.ship].view.mission == t.mission
                    && world.ships[p.ship].view.side == Some(t.side)
            })
        });
        for &mission in &world.missions {
            for i in 0..world.peers.len() {
                let Some(side) = first_side(world, mission, i) else {
                    continue;
                };
                self.gather(world, mission, side);
                for &(m, sector) in &world.sectors {
                    if m != mission {
                        continue;
                    }
                    let mut mask = 0;
                    for s in &world.ships {
                        if s.view.mission == mission
                            && s.view.sector == sector
                            && !s.view.dead
                            && !s.view.docked
                            && s.view.parent.is_none()
                        {
                            mask |= asset_mask(s, s.view.side == Some(side));
                        }
                    }
                    for s in &world.stations {
                        if s.mission == mission && s.sector == sector && !s.dead {
                            mask |= if s.side == side { 8 } else { 256 };
                        }
                    }
                    let prior = self
                        .threats
                        .iter()
                        .position(|t| t.mission == mission && t.side == side && t.sector == sector);
                    let last = prior.map_or(0, |j| self.threats[j].mask);
                    if last == mask {
                        continue;
                    }
                    let has = mask & 8 != 0;
                    let enemy = mask & 256 != 0;
                    let old = last & 8 != 0;
                    let old_enemy = last & 256 != 0;
                    self.message.resize(10, 0);
                    ClusterWarningUpdate {
                        sector_id: sector,
                        warning: warning(mask),
                        secured: has && !enemy && (!old || old_enemy),
                        lost: !has && old,
                    }
                    .encode(&mut self.message)
                    .expect("threat");
                    for j in 0..self.audience.len() {
                        self.offer_message(self.audience[j], 0, out);
                    }
                    if let Some(j) = prior {
                        self.threats[j].mask = mask;
                    } else {
                        self.threats.push(Threat {
                            mission,
                            side,
                            sector,
                            mask,
                        });
                    }
                }
            }
        }
    }
}
pub fn asset_mask(s: &Ship, friendly: bool) -> i16 {
    let h = s.capabilities;
    match s.pilot_type {
        5 | 6 => {
            if friendly {
                4
            } else {
                64
            }
        }
        0 => {
            if friendly {
                2
            } else {
                32
            }
        }
        9 => {
            if friendly {
                2048
            } else {
                1024
            }
        }
        _ => {
            if friendly {
                return if h & 4 != 0 { 0 } else { 1 };
            }
            let mut am = if h & 9 != 0 {
                if h & 128 != 0 { 16 | 128 } else { 512 | 128 }
            } else if h & 512 != 0 {
                if h & 128 != 0 {
                    16 | 16384
                } else {
                    512 | 16384
                }
            } else if h & 4 != 0 {
                0
            } else {
                16
            };
            if h & 64 != 0 {
                am |= 8192;
            }
            am
        }
    }
}
pub fn warning(am: i16) -> i16 {
    for (mask, required, result) in [
        (128, 8, 15),
        (4096 | 8192, 8, 14),
        (16384, 8, 13),
        (128, 0, 12),
        (8192, 0, 11),
        (512, 0, 10),
        (1024, 0, 9),
        (16384, 0, 8),
        (16, 2048, 7),
        (16, 4, 6),
        (16, 2, 5),
        (16, 1, 4),
        (64, 0, 3),
        (32, 0, 2),
        (16, 0, 1),
    ] {
        if am & mask != 0 && (required == 0 || am & required != 0) {
            return result;
        }
    }
    0
}
