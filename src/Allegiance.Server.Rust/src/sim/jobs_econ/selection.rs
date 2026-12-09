//! Native FindTarget intent (Igc/common.cpp:474-741); C# BFS and same-side
//! contention are deliberate port policies (Ship.cs:2682-2855).
use super::*;
impl Jobs {
    fn traverse(
        &self,
        world: &dock::World,
        ship: u64,
        coward: bool,
        scratch: &mut Scratch,
        site: &impl Site,
    ) {
        scratch.sectors.clear();
        let Some(s) = world.ship(ship) else {
            return;
        };
        let Some(sector) = s.sector else {
            return;
        };
        scratch.sectors.push(sector);
        let mut n = 0;
        while n < scratch.sectors.len() {
            let current = scratch.sectors[n];
            n += 1;
            for e in &self.edges {
                if e.from == current
                    && !scratch.sectors.contains(&e.to)
                    && (!coward
                        || s.side
                            .is_none_or(|side| site.friendly_cluster(world, e.to, side)))
                {
                    // The C# visited set is written before the cowardly filter.
                    // Friendly facts stay immutable throughout this search.
                    scratch.sectors.push(e.to);
                }
            }
        }
    }
    pub fn nearest_rock(
        &self,
        world: &dock::World,
        ship: u64,
        scratch: &mut Scratch,
        site: &impl Site,
    ) -> Option<u64> {
        self.traverse(world, ship, false, scratch, site);
        let s = world.ship(ship)?;
        let j = self.job(ship)?;
        for &sector in &scratch.sectors {
            let mut best = None;
            let mut distance = f32::MAX;
            for r in self
                .rocks
                .iter()
                .filter(|r| r.live && r.sector == sector && r.mineable())
            {
                if s.pilot_type == MINER {
                    let reserved = self
                        .jobs
                        .iter()
                        .filter(|o| {
                            o.ship != ship
                                && o.mining_target == Some(r.id)
                                && world.ship(o.ship).is_some_and(|other| {
                                    other.pilot_type < 10
                                        && other.side == s.side
                                        && other.sector.is_some()
                                })
                        })
                        .count();
                    if r.ore - reserved as f32 * j.capacity <= j.capacity * 0.25 {
                        continue;
                    }
                }
                let d = (r.position - s.position).length_squared();
                if d < distance {
                    distance = d;
                    best = Some(r.id);
                }
            }
            if best.is_some() {
                return best;
            }
        }
        None
    }
    pub fn nearest_station(
        &self,
        world: &dock::World,
        ship: u64,
        ability: i16,
        coward: bool,
        scratch: &mut Scratch,
        site: &impl Site,
    ) -> Option<u64> {
        self.traverse(world, ship, coward, scratch, site);
        let s = world.ship(ship)?;
        for &sector in &scratch.sectors {
            let mut best = None;
            let mut distance = f32::MAX;
            for st in world.stations.iter().filter(|st| {
                st.sector == sector
                    && st.resolved
                    && st.capabilities & ability != 0
                    && (s.side == Some(st.side)
                        || self.friendly(s.side, Some(st.side)) && ability & (UNLOAD | 4 | 8) == 0)
            }) {
                let d = (st.position - s.position).length_squared();
                if d < distance {
                    distance = d;
                    best = Some(st.id);
                }
            }
            if best.is_some() {
                return best;
            }
        }
        None
    }
    /// C# counts LayerAsteroidTarget even for builder selection; it does not
    /// substitute BuilderAsteroidTarget. Strict first-found tie across BFS.
    pub fn least_targeted(
        &self,
        world: &dock::World,
        ship: u64,
        mask: Option<i16>,
        scratch: &mut Scratch,
        site: &impl Site,
    ) -> Option<u64> {
        let s = world.ship(ship)?;
        s.side?;
        self.traverse(world, ship, true, scratch, site);
        let mut best = None;
        let mut contention = usize::MAX;
        for &sector in &scratch.sectors {
            for r in self.rocks.iter().filter(|r| {
                r.live && r.sector == sector && mask.is_none_or(|mask| r.capabilities & mask != 0)
            }) {
                let n = self
                    .jobs
                    .iter()
                    .filter(|j| {
                        j.layer_target == Some(r.id)
                            && world.ship(j.ship).is_some_and(|c| {
                                c.pilot_type < 10
                                    && c.side == s.side
                                    && c.flying()
                                    && c.parent.is_none()
                            })
                    })
                    .count();
                if n < contention {
                    contention = n;
                    best = Some(r.id);
                }
            }
        }
        best
    }
    pub fn decide_miner(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        tapped: bool,
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) {
        if site.take_cover(self, world, ship) {
            return;
        }
        let Some(j) = self.job(ship) else {
            return;
        };
        if j.ore < j.capacity * if tapped { 0.5 } else { 1.0 } {
            if let Some(rock) = self.nearest_rock(world, ship, scratch, site) {
                let j = self.job_mut(ship).unwrap();
                j.mining_target = Some(rock);
                j.plan = None;
            }
        } else if let Some(station) = self
            .nearest_station(world, ship, UNLOAD, true, scratch, site)
            .or_else(|| self.nearest_station(world, ship, UNLOAD, false, scratch, site))
        {
            let nearly = j
                .departing
                .and_then(|id| self.rock(id))
                .is_some_and(|r| r.ore < j.capacity * 0.5);
            let j = self.job_mut(ship).unwrap();
            if nearly {
                j.accepted = Some(station);
                j.accepted_command = 5;
                j.plan = None;
                j.plan_command = -1;
                j.mining_target = None;
            } else {
                j.plan = Some(station);
                j.plan_command = 5;
            }
        }
    }
    pub fn redirect_tapped(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) {
        let j = self.job_mut(ship).unwrap();
        j.departing = j.mining_target;
        j.mining_target = None;
        j.mining = None;
        j.is_mining = false;
        self.decide_miner(world, ship, true, scratch, site);
        let j = self.job(ship).unwrap();
        if j.mining_target.is_none() && j.plan.is_none() && j.ore > 0.0 {
            let st = self.nearest_station(world, ship, UNLOAD, false, scratch, site);
            let j = self.job_mut(ship).unwrap();
            j.plan = st;
            j.plan_command = if st.is_some() { 5 } else { -1 };
        }
    }
    pub fn redirect_displaced(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        scratch: &mut Scratch,
        site: &impl Site,
    ) {
        let st = self.nearest_station(world, ship, UNLOAD | LAND, false, scratch, site);
        let j = self.job_mut(ship).unwrap();
        j.departing = j.mining_target;
        j.mining = None;
        j.mining_target = None;
        j.is_mining = false;
        j.plan = st;
        j.plan_command = if st.is_some() { 5 } else { -1 };
        if st.is_none() {
            j.accepted = None;
            j.accepted_command = -1;
        }
    }
}
