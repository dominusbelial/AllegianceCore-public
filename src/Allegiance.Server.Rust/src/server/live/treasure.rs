//! H47 live treasure ownership. C# Mission.cs:1172-1190, Sector.cs:1941-2026,
//! Treasure.cs:56-74 and Server.Docking.cs:1066-1215; native treasureIGC.cpp:
//! 220-277, FedSrv.CPP:12493-12509,13562-13641. H47 keeps trajectory, scan,
//! acceptance and award arithmetic; this adapter lends the canonical ships.
use super::*;
use crate::sim::treasure as t;

#[derive(Default)]
struct Scratch {
    models: Vec<t::ModelRef>,
    ships: Vec<t::ShipScan>,
    identities: Vec<u64>,
    output: t::ScanOut,
}
pub struct Treasures {
    pub mission: t::Mission,
    scratch: Vec<Scratch>,
    queued: Vec<(u64, usize, usize)>,
    pub visibility: Vec<Vec<usize>>,
    pub identities: Vec<Vec<u64>>,
}
pub(super) fn boot(boot: &BootWorld<'_>, now: f64) -> Treasures {
    let mut mission = t::Mission::new(
        &boot
            .sectors
            .iter()
            .map(|s| s.data.home_sector)
            .collect::<Vec<_>>(),
    );
    let p = &boot.options.population;
    mission.allow_developments = p.allow_developments;
    mission.params = t::Params {
        player_sector_rate: p.home_rate,
        neutral_sector_rate: p.neutral_rate,
        player_regen_set: 1,
        neutral_regen_set: 1,
        player_start_set: p.home_set,
        neutral_start_set: p.neutral_set,
        allow_developments: p.treasure_developments,
    };
    if let Some(population) = &boot.population {
        for entry in &population.treasures {
            let data = &entry.data;
            // H23 and H47 share the mission object allocator contract. Advance
            // through the imported IDs, retaining its continuation without an
            // accessor in the fixed owner.
            assert_eq!(mission.alloc_object_id(), data.object_id);
            insert(
                &mut mission,
                entry.sector,
                t::TreasureData {
                    p0: data.p0.map(|v| v.value()),
                    v0: data.v0.map(|v| v.value()),
                    lifespan: data.lifespan.value(),
                    time0: data.time0,
                    object_id: data.object_id,
                    treasure_id: data.treasure_id,
                    cluster_id: data.cluster_id,
                    amount: data.amount,
                    code: data.treasure_code.0,
                    create_now: data.create_now,
                },
                now,
            );
        }
    }
    Treasures {
        mission,
        scratch: (0..boot.sectors.len())
            .map(|_| Scratch::default())
            .collect(),
        queued: Vec::new(),
        visibility: vec![Vec::new(); boot.sectors.len()],
        identities: vec![Vec::new(); boot.sectors.len()],
    }
}
pub(super) fn insert(mission: &mut t::Mission, sector: usize, data: t::TreasureData, now: f64) {
    let index = mission.sectors[sector].treasures.len();
    mission.sectors[sector]
        .treasures
        .push(t::Treasure::new(data, sector, now));
    mission.all.push((sector, index));
}
impl LiveWorld {
    /// A real directly placed treasure, as used by drops and public fixtures.
    /// H24 allocates its wire ID from the shared live-model namespace.
    pub fn insert_treasure(
        &mut self,
        mut data: t::TreasureData,
        now: f64,
    ) -> Result<i16, StartupError> {
        let si = self
            .stages
            .sectors
            .iter()
            .position(|s| s.id == data.cluster_id)
            .ok_or_else(|| StartupError("treasure sector absent from live world".into()))?;
        data.object_id = self.state.object_ids.allocate();
        self.state.object_ids.retain(data.object_id);
        insert(&mut self.state.treasures.mission, si, data, now);
        self.state.treasure_visibility();
        Ok(data.object_id)
    }
}
impl State {
    /// A drop created by the kill callback: the canonical H24 allocator owns
    /// the wire ID (Mission.NextObjectId, Mission.cs:786-798) and the instant
    /// visibility refresh runs before any other owner observes it.
    pub(super) fn place_treasure(&mut self, sector: usize, mut treasure: t::Treasure) {
        treasure.data.object_id = self.object_ids.allocate();
        self.object_ids.retain(treasure.data.object_id);
        let index = self.treasures.mission.sectors[sector].treasures.len();
        self.treasures.mission.sectors[sector]
            .treasures
            .push(treasure);
        self.treasures.mission.all.push((sector, index));
        self.treasure_visibility();
    }

    /// P1031 refresh at creation, then the same H50 state participates in the
    /// regular sweep. C# Sector.cs:5140-5233; native treasureIGC.cpp:167-177.
    pub(super) fn treasure_visibility(&mut self) {
        use crate::visibility::math::{SightBody, in_scanner_range};
        for (si, sector) in self.treasures.mission.sectors.iter().enumerate() {
            for index in self.treasures.visibility[si].len()..sector.treasures.len() {
                let treasure = &sector.treasures[index];
                let sid = treasure.data.cluster_id;
                let rocks: Vec<_> = self
                    .static_models
                    .iter()
                    .filter(|m| m.live && m.sector == sid && m.kind == sight::StaticKind::Rock)
                    .map(|m| SightBody::new(m.position, m.radius))
                    .collect();
                let mut visibility = SideVisibility::new(true);
                for side in &self.sides {
                    let scan = self.economy.side(side.id).map_or(1.0, |s| s.ga[11]);
                    let target = SightBody::new(treasure.position, t::PICKUP_RADIUS);
                    let ship = self
                        .ships
                        .members(sid)
                        .iter()
                        .filter_map(|&id| self.ships.ship(id))
                        .find(|s| {
                            s.side == Some(side.id)
                                && s.station.is_none()
                                && s.parent.is_none()
                                && in_scanner_range(
                                    SightBody::new(s.position, s.radius()),
                                    s.equipment.hull.scanner_range.value() * scan,
                                    Some(sid),
                                    target,
                                    1.0,
                                    Some(sid),
                                    &rocks,
                                    false,
                                )
                        });
                    let station = self.static_models.iter().find(|m| {
                        m.live
                            && m.sector == sid
                            && m.kind == sight::StaticKind::Station
                            && m.side == Some(side.id)
                            && in_scanner_range(
                                SightBody::new(m.position, m.radius),
                                m.scanner_range * scan,
                                Some(sid),
                                target,
                                1.0,
                                Some(sid),
                                &rocks,
                                false,
                            )
                    });
                    visibility.set_side_visibility(side.id, ship.is_some() || station.is_some());
                    if let Some(ship) = ship {
                        let wire = self
                            .actors
                            .iter()
                            .find(|a| a.identity == ship.id)
                            .unwrap()
                            .wire_id;
                        visibility.set_last_spotter(side.id, 0, wire);
                    } else if let Some(station) = station {
                        visibility.set_last_spotter(side.id, 1, station.wire_id);
                    }
                }
                self.treasures.identities[si].push(self.next_identity);
                self.next_identity = self
                    .next_identity
                    .checked_add(1)
                    .expect("world identity exhausted");
                self.treasures.visibility[si].push(self.visibility.len());
                self.visibility.push(visibility);
            }
        }
    }
    pub(super) fn treasure_regenerate(
        &mut self,
        now: f64,
        elapsed: f64,
        sectors: &[stages::Sector],
        combat: &[combat::Sector],
    ) {
        for (si, sector) in self.treasures.mission.sectors.iter_mut().enumerate() {
            sector.obstacles.clear();
            for &id in self.ships.members(sectors[si].id) {
                if let Some(ship) = self.ships.ship(id) {
                    sector.obstacles.push(t::Placed {
                        position: ship.position,
                        kind: t::Obstacle::Ship {
                            hull_length: ship.equipment.hull.length.value(),
                        },
                    });
                }
            }
            combat[si].treasure_obstacles(&mut sector.obstacles);
            for mine in self
                .mines
                .iter()
                .filter(|m| m.value.live && m.value.sector == sectors[si].id)
            {
                sector.obstacles.push(t::Placed {
                    position: mine.value.position,
                    kind: t::Obstacle::Mine {
                        mine_radius: mine.value.kind.mine_radius,
                        radius: mine.value.kind.base.radius,
                    },
                });
            }
            for body in self
                .static_models
                .iter()
                .filter(|s| s.live && s.sector == sectors[si].id)
            {
                let kind = match body.kind {
                    sight::StaticKind::Station => t::Obstacle::Station {
                        radius: body.radius,
                    },
                    sight::StaticKind::Warp => t::Obstacle::Warp {
                        radius: body.radius,
                    },
                    sight::StaticKind::Rock => t::Obstacle::Rock {
                        radius: body.radius,
                    },
                };
                sector.obstacles.push(t::Placed {
                    position: body.position,
                    kind,
                });
            }
        }
        let sets: Vec<_> = self
            .core
            .treasure_sets
            .rows()
            .iter()
            .map(|s| {
                (
                    s.treasure_set_id,
                    s.entries
                        .iter()
                        .map(|e| (e.treasure_id, e.code.0, e.chance))
                        .collect::<Vec<_>>(),
                )
            })
            .collect();
        let refs: Vec<_> = sets
            .iter()
            .map(|(id, entries)| (*id, entries.as_slice()))
            .collect();
        let launchers: Vec<_> = self
            .core
            .base
            .launchers
            .rows()
            .iter()
            .map(|p| (p.part_id, p.amount))
            .collect();
        let packs: Vec<_> = self
            .core
            .base
            .parts
            .rows()
            .iter()
            .filter_map(|p| {
                if let crate::data::core_parts::PartTail::Pack(pack) = &p.type_ {
                    Some((p.part_id, pack.amount))
                } else {
                    None
                }
            })
            .collect();
        let before = self.treasures.mission.all.len();
        self.treasures.mission.regenerate(
            now,
            elapsed,
            &mut self.random,
            &t::Tables {
                sets: &refs,
                launchers: &launchers,
                packs: &packs,
            },
        );
        // H47's local ID is provisional. The canonical H24 allocator sees
        // live ships and rounds too (Mission.cs:786-810), and publishes the
        // real wire ID before any new treasure is visible to another owner.
        for &(si, ti) in &self.treasures.mission.all[before..] {
            let wire = self.object_ids.allocate();
            self.object_ids.retain(wire);
            self.treasures.mission.sectors[si].treasures[ti]
                .data
                .object_id = wire;
        }
        for (si, sector) in self.treasures.mission.sectors.iter_mut().enumerate() {
            for treasure in &mut sector.treasures {
                treasure.data.cluster_id = sectors[si].id;
            }
        }
    }
    pub(super) fn treasure_models(&mut self, sector: usize, now: f64) {
        // These independent OnUpdate bodies have no ship-state callbacks.
        // Finish them at the model boundary, before collision and pickup passes.
        for treasure in &mut self.treasures.mission.sectors[sector].treasures {
            if treasure.alive {
                treasure.update(now, false);
                if !treasure.alive {
                    self.object_ids.release(treasure.data.object_id);
                }
            }
        }
    }
    pub(super) fn treasure_scan(&mut self, sector: usize, event: stages::Event) {
        let loot = &mut self.treasures;
        let scratch = &mut loot.scratch[sector];
        scratch.models.clear();
        scratch.ships.clear();
        scratch.identities.clear();
        for &id in self.ships.members(event.sector) {
            let Some(ship) = self.ships.ship(id) else {
                continue;
            };
            let Some(actor) = self.actors.iter().find(|a| a.identity == id) else {
                continue;
            };
            let index = scratch.ships.len();
            scratch.identities.push(id);
            scratch.models.push(t::ModelRef::Ship(index));
            scratch.ships.push(t::ShipScan {
                index,
                position: ship.position,
                collision_velocity: ship.equipment.kinematics.velocity,
                hull_length: ship.equipment.hull.length.value(),
                pilot_type: ship.pilot_type,
                side_id: ship.side,
                dead: ship.dead(),
                station_docked: ship.station.is_some(),
                habm_rescue: ship.has(dock::RESCUE),
                flag: actor.treasure.flag,
            });
        }
        let owner = &mut loot.mission.sectors[sector];
        for (index, treasure) in owner.treasures.iter().enumerate() {
            if treasure.alive {
                scratch.models.push(t::ModelRef::Treasure(index));
            }
        }
        t::scan_pickups(
            owner,
            &scratch.models,
            &scratch.ships,
            event.time,
            event.delta as f32,
            &mut scratch.output,
        );
        for &(ship, grid_index) in &owner.pickups {
            let ti = owner.grid.treasures[grid_index].index;
            loot.queued.push((scratch.identities[ship], sector, ti));
        }
        owner.pickups.clear();
    }
    pub(super) fn treasure_drain(&mut self) {
        for (id, si, ti) in self.treasures.queued.drain(..) {
            let Some(actor) = self.actors.iter_mut().find(|a| a.identity == id) else {
                continue;
            };
            let Some(ship) = self.ships.ship_mut(id) else {
                continue;
            };
            let eq = &mut ship.equipment;
            let mut resources = t::PowerupResources {
                hull_fraction: ship.fraction,
                shield_fraction: eq.shield_fraction,
                has_shield: eq
                    .parts
                    .iter()
                    .any(|p| p.equipment == crate::data::core_parts::Equipment::Shield),
                energy: eq.energy,
                max_energy: eq.effective_max_energy(),
                fuel: eq.fuel,
                max_fuel: eq.hull.max_fuel.value(),
                ammo: eq.ammo,
                max_ammo: eq.hull.max_ammo,
            };
            let treasure = &mut self.treasures.mission.sectors[si].treasures[ti];
            let award = t::apply_award(&mut actor.treasure, Some(&mut resources), treasure);
            ship.fraction = resources.hull_fraction;
            eq.shield_fraction = resources.shield_fraction;
            eq.energy = resources.energy;
            eq.set_fuel(resources.fuel);
            eq.set_ammo(i32::from(resources.ammo));
            if let t::Award::Cash { amount } = award {
                // No session peers are registered yet. This is C#'s real
                // non-peer GiveSideMoney branch, not an invented player wallet.
                if let Some(side) = ship.side {
                    self.economy.give_side_money(side, i64::from(amount));
                }
            }
            if treasure.alive {
                self.object_ids.release(treasure.data.object_id);
            }
            treasure.alive = false;
        }
    }
}
