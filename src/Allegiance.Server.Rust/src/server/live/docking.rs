//! H43 station arrival and H46 own-station ore sale. C# Sector.cs:4941-4942,
//! ServerHost.cs:1282-1452; native shipIGC.h:441-451,
//! FedSrv.CPP:13089-13178. Rescue recognition runs at H39 contact / H36
//! proximity phases; placement drains at Server.Broadcast.cs:315-337.
use super::*;
struct Site<'a> {
    jobs: &'a mut jobs_econ::Jobs,
    jobs_site: economy::JobSite<'a>,
}
impl dock::Site for Site<'_> {
    fn event(&mut self, _: &mut dock::World, event: dock::Event) {
        self.jobs_site.effects.push(Effect::Dock(event));
    }
    fn dock_complete(&mut self, world: &mut dock::World, ship: u64, station: u64, _: Option<bool>) {
        self.jobs
            .dock_sale(world, ship, station, &mut self.jobs_site);
    }
}
impl State {
    fn with_docking<R>(&mut self, action: impl FnOnce(&mut dock::World, &mut Site<'_>) -> R) -> R {
        let mut site = Site {
            jobs: &mut self.jobs,
            jobs_site: economy::JobSite {
                core: &self.core,
                actors: &self.actors,
                models: &mut self.static_models,
                visibility: &mut self.visibility,
                economy: &mut self.economy,
                effects: &mut self.effects,
                next_station_wire: &mut self.next_station_wire,
                object_ids: &mut self.object_ids,
            },
        };
        action(&mut self.ships, &mut site)
    }
    pub(super) fn dock(&mut self, event: stages::Event, scratch: &mut dock::Scratch) {
        self.ships.mission_time = event.time;
        let first = self.effects.len();
        self.with_docking(|world, site| world.docks(event.sector, event.time, scratch, site));
        // Server.Combat.cs:3087-3121: `OnShipDocked`'s flag leg, raised by the
        // host's dock callback right after the latch. Flag secure touches only
        // the carrier and the side counters, so it runs once per successful
        // dock of this pass in the sector's own order.
        let docks = self.effects[first..].to_vec();
        for effect in docks {
            if let Effect::Dock(dock::Event::Dock { ship, station }) = effect {
                self.secure_flag_at(ship, station);
            }
        }
    }
    /// Native `pside == psideOld` gate plus the artifact-sentinel branch
    /// (`FedSrv.CPP:13111-13137`); H47's `secure_flag` owns both counters.
    fn secure_flag_at(&mut self, ship: u64, station: u64) {
        let Some(ship_side) = self.ships.ship(ship).and_then(|s| s.side) else {
            return;
        };
        let Some(station_side) = self.ships.station(station).map(|s| s.side) else {
            return;
        };
        let Some(index) = self.actors.iter().position(|a| a.identity == ship) else {
            return;
        };
        let carried = self.actors[index].treasure.flag;
        let Some(side) = self.sides.iter().position(|s| s.id == ship_side) else {
            return;
        };
        if crate::sim::treasure::secure_flag(
            carried,
            Some(ship_side),
            Some(station_side),
            &mut self.counters[side],
        )
        .is_some()
        {
            self.actors[index].treasure.flag = None;
        }
    }
    pub(super) fn contact_rescue(&mut self, a: u64, b: u64, scratch: &mut dock::Scratch) -> bool {
        self.with_docking(|world, site| scratch.contact_rescue(world, a, b, site))
    }
    pub(super) fn rescue_pass(&mut self, event: stages::Event, scratch: &mut dock::Scratch) {
        self.with_docking(|world, site| {
            if event.stage == "rescue" {
                scratch.rescue_pairs(world, event.sector, site);
            } else {
                scratch.station_rescue_pairs(world, event.sector, site);
            }
        });
    }
    pub(super) fn rescue_drain(&mut self, stage: &str, now: f64, scratch: &mut dock::Scratch) {
        self.ships.mission_time = now;
        self.with_docking(|world, site| {
            if stage == "rescues" {
                for &(pod, rescuer) in &scratch.rescues {
                    world.rescue(pod, Some(rescuer), None, now, site);
                }
                scratch.rescues.clear();
            } else {
                for &(pod, station) in &scratch.station_rescues {
                    world.rescue(pod, None, station, now, site);
                }
                scratch.station_rescues.clear();
            }
        });
    }
}
impl LiveWorld {
    /// H24's actual post-Mission.Update host phase. Recognition may span several
    /// chunks; queues and their per-sector done bits remain with H43 Scratch.
    /// Native FedSrv.CPP:13033-13076; C# Server.Broadcast.cs:315-337.
    pub fn host_phase(&mut self, stage: &str, now: f64) {
        if stage == "treasurePickups" {
            self.state.treasure_drain();
            return;
        }
        if !matches!(stage, "rescues" | "stationRescues") {
            return;
        }
        if !self.docking.iter().any(|scratch| {
            if stage == "rescues" {
                !scratch.rescues.is_empty()
            } else {
                !scratch.station_rescues.is_empty()
            }
        }) {
            return;
        }
        for scratch in &mut self.docking {
            self.state.rescue_drain(stage, now, scratch);
        }
        for index in 0..self.stages.sectors.len() {
            let sector = self.stages.sectors[index].id;
            self.state
                .publish(&mut self.stages, sector, &mut self.transit);
        }
    }
}
