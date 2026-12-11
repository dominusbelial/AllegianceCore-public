//! Incarnation-qualified entity views and the H24 cold-to-live handoff.
//! C# Mission.cs:734-819, Server.Docking.cs:2252-2284; native Igc/igc.h:477-480.
//! The live graph owns object allocation. H24 retains lifecycle clocks and a
//! non-allocating compatibility projection; session bindings use opaque keys.
use super::*;
use crate::world::{Entity, KINDS, Kind, World, WorldHandle};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Key {
    pub world: WorldKey,
    pub identity: u64,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ObjectKind {
    Ship,
    Station,
    Rock,
    Warp,
    Projectile,
    Missile,
    Probe,
    Chaff,
    Mine,
    Treasure,
}
#[derive(Clone, Copy, Debug)]
pub struct Entry {
    pub key: Key,
    pub kind: ObjectKind,
    pub wire: i16,
    pub sector: Option<i16>,
}
impl Entry {
    fn outer_kind(self) -> Option<Kind> {
        Some(match self.kind {
            ObjectKind::Ship => Kind::Ship,
            ObjectKind::Station => Kind::Station,
            ObjectKind::Rock => Kind::Rock,
            ObjectKind::Warp => Kind::Warp,
            ObjectKind::Mine => Kind::Mine,
            ObjectKind::Probe => Kind::Probe,
            ObjectKind::Treasure => Kind::Treasure,
            // H24 predates projectiles. They resolve through this canonical
            // view rather than being mislabeled as a different H24 kind.
            ObjectKind::Projectile | ObjectKind::Missile | ObjectKind::Chaff => return None,
        })
    }
}
#[derive(Default)]
pub struct Projection {
    entries: Vec<(Key, WorldHandle)>,
}
impl Projection {
    /// Clear the old owning model registry before adopting its counter. This
    /// occurs once, before admission/listener binding (Lifecycle.cs:87-91).
    pub fn adopt(live: &mut LiveWorld, outer: &mut World<'_>) -> Self {
        assert_eq!(live.state.key, outer.key);
        for kind in KINDS
            .into_iter()
            .filter(|k| !matches!(k, Kind::Sector | Kind::Side))
        {
            let handles: Vec<_> = outer.members(kind).map(|(h, _, _)| h).collect();
            for h in handles {
                outer.destroy(h);
            }
        }
        // Move the post-H23 counter, not a copy. The empty placeholder never
        // allocates. Every subsequent compatibility operation lends this same
        // allocator and balances the projection's temporary reservation.
        live.state.object_ids =
            std::mem::replace(&mut outer.object_ids, crate::world::ids::WireIds::new(0));
        for entry in live
            .entities()
            .filter(|e| e.kind == ObjectKind::Ship || e.sector.is_some())
            .collect::<Vec<_>>()
        {
            live.state.object_ids.retain(entry.wire);
        }
        let mut projection = Self::default();
        projection.refresh(live, outer);
        projection
    }
    pub fn refresh(&mut self, live: &mut LiveWorld, outer: &mut World<'_>) {
        assert_eq!(live.state.key, outer.key);
        let entries: Vec<_> = live
            .entities()
            .filter(|e| e.outer_kind().is_some())
            .collect();
        std::mem::swap(&mut live.state.object_ids, &mut outer.object_ids);
        self.entries.retain(|(key, handle)| {
            if entries.iter().any(|e| e.key == *key) {
                return true;
            }
            if let Some(entity) = outer.get(*handle).copied() {
                if entity.sector.is_some() {
                    outer.object_ids.retain(entity.id);
                }
                outer.destroy(*handle);
            }
            false
        });
        for entry in entries {
            let sector = entry
                .sector
                .and_then(|id| outer.sectors.iter().position(|s| s.id == id));
            if let Some((_, h)) = self.entries.iter().find(|(key, _)| *key == entry.key) {
                outer.get_mut(*h).expect("projected handle").sector = sector;
                continue;
            }
            let h = outer.insert(
                entry.outer_kind().unwrap(),
                Entity {
                    id: entry.wire,
                    sector,
                    peer: None,
                },
            );
            if sector.is_some() {
                outer.object_ids.release(entry.wire);
            }
            self.entries.push((entry.key, h));
        }
        std::mem::swap(&mut live.state.object_ids, &mut outer.object_ids);
    }
    pub fn session_peers(&self, session: &super::session::Session, outer: &mut World<'_>) {
        for actor in &session.flight.actors {
            if let Some(peer) = actor.peer
                && let Some(key) = session.binding(peer)
            {
                self.bind_peer(key, peer, outer);
            }
        }
    }
    pub fn bind_peer(&self, key: Key, peer: u32, outer: &mut World<'_>) -> bool {
        let Some(handle) = self.resolve(key) else {
            return false;
        };
        let Some(entity) = outer.get_mut(handle) else {
            return false;
        };
        entity.peer = Some(peer);
        true
    }
    pub fn resolve(&self, key: Key) -> Option<WorldHandle> {
        self.entries
            .iter()
            .find(|(k, _)| *k == key)
            .map(|(_, h)| *h)
    }
}
impl LiveWorld {
    /// Borrowed registry view; no second simulated entity or identity allocator.
    pub fn entities(&self) -> impl Iterator<Item = Entry> + '_ {
        let key = self.state.key;
        let entry = move |identity, kind, wire, sector| Entry {
            key: Key {
                world: key,
                identity,
            },
            kind,
            wire,
            sector,
        };
        let ships = self.state.actors.iter().filter_map(move |a| {
            let s = self.state.ships.ship(a.identity)?;
            // Reset(false) retains the session's object reference while the
            // team-lobby ship is absent from the mission model registry.
            let sector = s.sector?;
            Some(entry(a.identity, ObjectKind::Ship, a.wire_id, Some(sector)))
        });
        let statics = self
            .state
            .static_models
            .iter()
            .filter(|s| s.live)
            .map(move |s| {
                entry(
                    s.identity,
                    match s.kind {
                        sight::StaticKind::Station => ObjectKind::Station,
                        sight::StaticKind::Warp => ObjectKind::Warp,
                        sight::StaticKind::Rock => ObjectKind::Rock,
                    },
                    s.wire_id,
                    Some(s.sector),
                )
            });
        let mines = self
            .state
            .mines
            .iter()
            .filter(|m| m.value.live)
            .map(move |m| entry(m.identity, ObjectKind::Mine, m.wire, Some(m.value.sector)));
        let treasures = self
            .state
            .treasures
            .mission
            .sectors
            .iter()
            .enumerate()
            .flat_map(move |(si, s)| {
                s.treasures
                    .iter()
                    .enumerate()
                    .filter(|(_, t)| t.alive)
                    .map(move |(ti, t)| {
                        entry(
                            self.state.treasures.identities[si][ti],
                            ObjectKind::Treasure,
                            t.data.object_id,
                            Some(t.data.cluster_id),
                        )
                    })
            });
        let rounds = self.sectors.iter().enumerate().flat_map(move |(si, s)| {
            s.registry_rounds().map(move |(id, wire)| {
                entry(
                    id,
                    ObjectKind::Projectile,
                    wire,
                    Some(self.stages.sectors[si].id),
                )
            })
        });
        let armament = self
            .state
            .armament
            .iter()
            .filter(|m| m.value.live())
            .map(move |m| {
                entry(
                    m.identity,
                    match m.value {
                        crate::sim::expendable::Body::Missile(_) => ObjectKind::Missile,
                        crate::sim::expendable::Body::Probe(_) => ObjectKind::Probe,
                        crate::sim::expendable::Body::Chaff(_) => ObjectKind::Chaff,
                        crate::sim::expendable::Body::Mine(_) => ObjectKind::Mine,
                    },
                    m.wire,
                    Some(m.sector),
                )
            });
        ships
            .chain(statics)
            .chain(mines)
            .chain(treasures)
            .chain(rounds)
            .chain(armament)
    }
    pub fn resolve_entity(&self, key: Key) -> Option<Entry> {
        if key.world != self.state.key {
            return None;
        }
        self.entities().find(|e| e.key == key)
    }
    pub fn object_counter(&self) -> i32 {
        self.state.object_ids.counter()
    }
    /// Replay/cold input only; mirrors the C# probe's raw counter seam.
    pub fn set_object_counter(&mut self, next: i32) {
        self.state.object_ids.set_counter(next);
    }
}
