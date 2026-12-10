//! RS-H24 world incarnation, mission registries and cold H23 boot ownership.
//! Native Igc/igc.h:5130-5197; missionigc.cpp:3073-3185. C# Mission.Registry,
//! Mission.Lifetime and Server.Lobby rotation are the behavioral oracle.
pub mod arena;
pub mod ids;

use crate::data::file_map::BootWorld;
use arena::{Arena, Handle, Registry};
use ids::WireIds;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(usize)]
pub enum Kind {
    Ship,
    Station,
    Rock,
    Warp,
    Treasure,
    Side,
    Sector,
    Probe,
    Mine,
    Buoy,
}
pub const KINDS: [Kind; 10] = [
    Kind::Ship,
    Kind::Station,
    Kind::Rock,
    Kind::Warp,
    Kind::Treasure,
    Kind::Side,
    Kind::Sector,
    Kind::Probe,
    Kind::Mine,
    Kind::Buoy,
];
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Stage {
    NotStarted,
    Starting,
    Started,
    Over,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct WorldKey {
    pub cookie: u32,
    /// Server-local incarnation, independent of the retained wire cookie.
    pub incarnation: u64,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct WorldHandle {
    pub world: WorldKey,
    pub kind: Kind,
    pub entity: Handle,
}
#[derive(Clone, Copy, Debug)]
pub struct Entity {
    pub id: i16,
    pub sector: Option<usize>,
    /// Connected/pending player IDs stay live even while docked or in the lobby.
    pub peer: Option<u32>,
}
#[derive(Debug)]
pub struct SectorClock {
    pub id: i16,
    pub last_update: f64,
    pub updates: i64,
    pub active: bool,
    pub visibility_pass: i32,
}
#[derive(Debug)]
pub struct World<'a> {
    pub key: WorldKey,
    pub stage: Stage,
    pub last_update: f64,
    pub disposed: bool,
    /// Immutable assembled data; no positions or equipment are simulated here.
    pub boot: BootWorld<'a>,
    pub sectors: Vec<SectorClock>,
    arenas: [Arena<Entity>; 10],
    registries: [Registry; 10],
    pub object_ids: WireIds,
    next_station: i32,
    next_buoy: i16,
}
impl<'a> World<'a> {
    pub fn from_boot(boot: BootWorld<'a>, key: WorldKey, now: f64) -> Self {
        let sectors = boot
            .sectors
            .iter()
            .map(|s| SectorClock {
                id: s.data.cluster_id,
                last_update: now,
                updates: 0,
                active: s.data.active,
                visibility_pass: 0,
            })
            .collect();
        let mut world = Self {
            key,
            stage: Stage::NotStarted,
            last_update: now,
            disposed: false,
            arenas: std::array::from_fn(|_| Arena::with_capacity(128)),
            registries: std::array::from_fn(|_| Registry::with_capacity(128)),
            object_ids: WireIds::new(boot.population.as_ref().map_or(71000, |p| p.next_object_id)),
            next_station: boot.population.as_ref().map_or(9187, |p| p.next_station_id),
            next_buoy: 0,
            sectors,
            boot,
        };
        // Registration order is C# assembly order, not arena slot or wire-ID order.
        for i in 0..world.boot.sectors.len() {
            world.insert(
                Kind::Sector,
                Entity {
                    id: world.boot.sectors[i].data.cluster_id,
                    sector: None,
                    peer: None,
                },
            );
        }
        for i in 0..world.boot.sides.len() {
            world.insert(
                Kind::Side,
                Entity {
                    id: world.boot.sides[i].id,
                    sector: None,
                    peer: None,
                },
            );
        }
        for i in 0..world.boot.warps.len() {
            if world.boot.warps[i].active {
                world.insert(
                    Kind::Warp,
                    Entity {
                        id: world.boot.warps[i].data.warp_id,
                        sector: None,
                        peer: None,
                    },
                );
            }
        }
        // Static station records register globally in import order; later
        // goal/debug stations append, even when their sector was visited first.
        for i in 0..world.boot.stations.len() {
            if world.boot.stations[i].runtime {
                world.insert(
                    Kind::Station,
                    Entity {
                        id: world.boot.stations[i].data.station_id,
                        sector: None,
                        peer: None,
                    },
                );
            }
        }
        if let Some(pop) = &world.boot.population {
            let rocks: Vec<_> = pop
                .rock_registry
                .iter()
                .map(|&i| world.boot.map.asteroids[i].asteroid_id)
                .collect();
            let treasures: Vec<_> = pop
                .treasures
                .iter()
                .map(|t| (t.data.object_id, t.sector))
                .collect();
            for id in rocks {
                world.insert(
                    Kind::Rock,
                    Entity {
                        id,
                        sector: None,
                        peer: None,
                    },
                );
            }
            for (id, sector) in treasures {
                world.insert(
                    Kind::Treasure,
                    Entity {
                        id,
                        sector: Some(sector),
                        peer: None,
                    },
                );
            }
        }
        for i in 0..world.boot.initial_spawns.len() {
            let s = &world.boot.initial_spawns[i];
            let e = Entity {
                id: s.id,
                sector: s.station_id.is_none().then_some(s.sector),
                peer: None,
            };
            world.insert(Kind::Ship, e);
        }
        world
    }
    pub fn insert(&mut self, kind: Kind, entity: Entity) -> WorldHandle {
        assert!(!self.disposed, "retired world");
        if entity.sector.is_some() {
            self.object_ids.retain(entity.id);
        }
        let handle = self.arenas[kind as usize].insert(entity);
        self.registries[kind as usize].add(handle);
        WorldHandle {
            world: self.key,
            kind,
            entity: handle,
        }
    }
    pub fn get(&self, h: WorldHandle) -> Option<&Entity> {
        if self.disposed || h.world != self.key {
            return None;
        }
        self.arenas[h.kind as usize].get(h.entity)
    }
    /// H69F updates the H24 compatibility projection without replacing the
    /// generation-qualified handle. Allocation remains with the live owner.
    pub fn get_mut(&mut self, h: WorldHandle) -> Option<&mut Entity> {
        if self.disposed || h.world != self.key {
            return None;
        }
        self.arenas[h.kind as usize].get_mut(h.entity)
    }
    pub fn find(&self, kind: Kind, id: i16) -> Option<WorldHandle> {
        self.members(kind)
            .find(|&(_, e, _)| e.id == id)
            .map(|(h, _, _)| h)
    }
    pub fn members(&self, kind: Kind) -> impl Iterator<Item = (WorldHandle, &Entity, u64)> {
        self.registries[kind as usize]
            .iter()
            .filter_map(move |(h, ordinal)| {
                self.arenas[kind as usize].get(h).map(|e| {
                    (
                        WorldHandle {
                            world: self.key,
                            kind,
                            entity: h,
                        },
                        e,
                        ordinal,
                    )
                })
            })
    }
    pub fn register(&mut self, h: WorldHandle) -> bool {
        if self.get(h).is_none() {
            return false;
        }
        self.registries[h.kind as usize].add(h.entity);
        true
    }
    pub fn unregister(&mut self, h: WorldHandle) -> bool {
        if self.get(h).is_none() {
            return false;
        }
        self.registries[h.kind as usize].delete(h.entity)
    }
    pub fn destroy(&mut self, h: WorldHandle) -> Option<Entity> {
        self.get(h)?;
        while self.registries[h.kind as usize].delete(h.entity) {}
        let e = self.arenas[h.kind as usize].remove(h.entity)?;
        if e.sector.is_some() {
            self.object_ids.release(e.id);
        }
        Some(e)
    }
    pub fn next_station_id(&mut self) -> i16 {
        let id = self.next_station as i16;
        self.next_station = self.next_station.wrapping_add(1);
        id
    }
    pub fn set_station_counter(&mut self, value: i32) {
        self.next_station = value;
    }
    pub fn set_buoy_counter(&mut self, value: i16) {
        self.next_buoy = value;
    }
    pub fn station_counter(&self) -> i32 {
        self.next_station
    }
    pub fn next_buoy_id(&mut self) -> i16 {
        let id = self.next_buoy;
        self.next_buoy = self.next_buoy.wrapping_add(1);
        id
    }
    pub fn buoy_counter(&self) -> i16 {
        self.next_buoy
    }
    pub fn release_quiescent(&mut self) {
        for arena in &mut self.arenas {
            arena.release_quiescent();
        }
    }
    /// Idempotent, ships before clusters/sides; no callback can resolve a model
    /// through this retired incarnation. Native missionigc.cpp:3085-3125.
    pub fn dispose(&mut self) {
        if self.disposed {
            return;
        }
        self.disposed = true;
        self.stage = Stage::Over;
        for registry in &mut self.registries {
            registry.clear();
        }
        for s in &mut self.sectors {
            s.active = false;
        }
    }
}
