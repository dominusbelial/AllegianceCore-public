//! H49 completion records become real H43 entities at the side-update call
//! site. C# Server.Economy.cs:854-895,1027-1092; Server.cs:1353-1418;
//! native FedSrv.CPP:2228-2270,11343-11372,11518-11548.
use super::*;
use crate::{data::core_parts::F32, rules::production as p, sim::equipment};

#[derive(Clone, Copy)]
pub struct Npc {
    pub wire: i16,
    pub drone: i16,
    pub builder: Option<i16>,
    pub waits: bool,
    pub laid: Option<i16>,
}
#[derive(Default)]
pub struct Host {
    pub npcs: BTreeMap<u64, Npc>,
    pub(super) pending: Vec<p::SpawnedShip>,
    pub fresh: Vec<i16>,
}
fn collect(engine: &mut p::Production, pending: &mut Vec<p::SpawnedShip>) {
    let (records, count) = engine.spawned_storage_mut();
    pending.extend_from_slice(&records[..*count]);
    *count = 0;
}
/// Native CreateDrone mounts preferred types without price/availability gates
/// (common.cpp:2462-2484; Server.cs:1398-1417), including cold initial miners.
pub(super) fn preferred(ship: &mut dock::Ship, core: &StaticCore) {
    let hull = ship.equipment.hull.clone();
    for part in hull.preferred_parts_types {
        if part == -1 {
            break;
        }
        let resolved = core
            .base
            .parts
            .get(part)
            .map(|p| (p.equipment_type, p.part_mask.0))
            .or_else(|| {
                crate::sim::launcher::Type::resolve(core, part)
                    .map(|t| (t.equipment(), t.part_mask))
            });
        let Some((et, mask)) = resolved else {
            continue;
        };
        let mounts = if et == crate::data::core_parts::Equipment::Weapon {
            hull.max_weapons
        } else {
            1
        };
        for mount in 0..mounts {
            if ship
                .equipment
                .parts
                .iter()
                .any(|p| p.equipment == et && p.mount_id == mount)
                || !equipment::can_mount_part(&hull, mask, et, i32::from(mount))
            {
                continue;
            }
            if let Some(part) = core.base.parts.get(part) {
                ship.equipment
                    .mount_part(part, i32::from(i16::MAX), mount, 240);
            } else {
                ship.equipment
                    .mount_launcher(core, part, i32::from(i16::MAX), mount, 240);
            }
        }
    }
}
impl LiveWorld {
    /// Actual peer investment, sharing the H49 buckets advanced below.
    /// Server.Economy.cs:548-632; native FedSrv.CPP:7137-7211.
    pub(super) fn donate_bucket(
        &mut self,
        peer: u32,
        id: u64,
        request: crate::wire::messages_036_069::BucketDonate,
    ) {
        let Some(side) = self.state.ships.ship(id).and_then(|s| s.side) else {
            return;
        };
        let Some(index) = self.state.research.iter().position(|r| r.side == side) else {
            return;
        };
        let mut research = self.state.research.remove(index);
        let engine = &mut research.engine;
        self.state.research_building_techs(engine, side);
        engine.set_started(self.stages.stage == Stage::Started);
        engine.cfg.player_count = 1;
        engine.cfg.players[0].conn = u32::MAX;
        engine.cfg.players[0].ship_id = self.state.wire_for_identity(id).unwrap();
        engine.cfg.players[0].side = side;
        engine.cfg.players[0].wallet = self.state.wallets.get(&id).copied().unwrap_or(0);
        engine.clear_messages();
        if let Some(bucket) = engine.cfg.buckets[..engine.cfg.bucket_count]
            .iter_mut()
            .find(|b| b.id == request.i_bucket && b.item_type == 0)
        {
            // H49's research tape handles dev/drone/station buckets. The
            // published hull bucket uses H48's existing generic investment
            // law with real Side.AnyStationBuilds facts (Side.cs:244-245,
            // 285-294; native sideigc.h:265-280, FedSrv.CPP:7137-7211).
            use crate::rules::economy as e;
            let mut techs = engine.cfg.sides[0].dev_techs;
            for (t, b) in techs.iter_mut().zip(engine.cfg.sides[0].building_techs) {
                *t |= b;
            }
            let can_buy = self
                .state
                .core
                .base
                .hulls
                .get(bucket.item_id)
                .is_some_and(|h| {
                    self.state
                        .static_models
                        .iter()
                        .filter(|m| m.live && m.side == Some(side))
                        .filter_map(|m| {
                            m.station_type.and_then(|t| self.state.core.stations.get(t))
                        })
                        .any(|st| {
                            p::required_techs_buyable(&h.ttbm_required.0, &st.ttbm_local.0, &techs)
                        })
                });
            let economy = &mut self.state.economy;
            economy.clear_messages();
            economy.set_started(self.stages.stage == Stage::Started);
            economy.cfg.players[0] = e::Player {
                conn: u32::MAX,
                ship_id: engine.cfg.players[0].ship_id,
                side,
                wallet: engine.cfg.players[0].wallet,
                donate_to: -1,
            };
            economy.cfg.player_count = 1;
            let old_bucket_count = economy.cfg.bucket_count;
            let old_bucket = economy.cfg.buckets[0];
            economy.cfg.bucket_count = 1;
            let input = &mut economy.cfg.buckets[0];
            input.id = bucket.id;
            input.side = side;
            input.dev_id = -1;
            input.price = bucket.price;
            input.time_to_build = bucket.time_to_build;
            input.can_buy = can_buy;
            input.invested_money = bucket.invested_money;
            input.invested_ms = bucket.invested_ms;
            economy.bucket_donate(0, request.i_bucket, request.money_given);
            bucket.invested_money = economy.cfg.buckets[0].invested_money;
            engine.cfg.players[0].wallet = economy.cfg.players[0].wallet;
            let messages: Vec<_> = economy
                .messages()
                .iter()
                .map(|m| m.bytes[..m.len - 4].to_vec())
                .collect();
            economy.clear_messages();
            economy.cfg.bucket_count = old_bucket_count;
            economy.cfg.buckets[0] = old_bucket;
            for relay in messages {
                if relay.get(2..4) == Some(&60u16.to_le_bytes())
                    && i16::from_le_bytes([relay[10], relay[11]]) == -1
                {
                    self.state.peer_send(peer, &relay);
                } else {
                    self.state.side_send(side, &relay);
                }
            }
        } else {
            engine.bucket_donate(0, request.i_bucket, request.money_given);
        }
        self.state.wallets.insert(id, engine.cfg.players[0].wallet);
        for packet in engine.messages() {
            let message = &packet.bytes[..packet.len - 4];
            let fmid = u16::from_le_bytes([message[2], message[3]]);
            if fmid == 60 && i16::from_le_bytes([message[10], message[11]]) == -1 {
                self.state.peer_send(peer, message);
            } else if fmid == 65
                && engine.cfg.buckets[..engine.cfg.bucket_count]
                    .iter()
                    .any(|b| {
                        b.id == request.i_bucket
                            && b.item_type == p::ITEM_DEVELOPMENT
                            && b.item_id == p::TEAM_MONEY_DEV_ID
                    })
            {
                self.state.mission_send(message);
            } else {
                self.state.side_send(side, message);
            }
        }
        engine.clear_messages();
        self.state.research.insert(index, research);
    }
    /// Server.AllocateShipId's scalar continues across peers and worlds;
    /// reservations include other missions and pending/retained H53 seats.
    pub fn server_ship_counter(&self) -> i32 {
        self.state.server_ship_ids.counter()
    }
    pub fn set_server_ship_allocator(&mut self, next: i32, reserved: &[i16]) {
        let state = &mut self.state;
        for wire in state.server_reservations.drain(..) {
            state.server_ship_ids.release(wire);
        }
        state.server_reservations.extend_from_slice(reserved);
        for &wire in reserved {
            state.server_ship_ids.retain(wire);
        }
        state.server_ship_ids.set_counter(next);
    }
}
impl State {
    pub(super) fn advance_research(
        &mut self,
        mission: &mut stages::Mission,
        transit: &mut crate::sim::transit::Transit,
        side: i16,
        now: f64,
    ) {
        let Some(index) = self.research.iter().position(|r| r.side == side) else {
            return;
        };
        let Some(money) = self.economy.side(side).map(|s| s.money) else {
            return;
        };
        // Move the boxed owner out while its synchronous completion callbacks
        // borrow the canonical graph. No simulated state is copied.
        let mut research = self.research.remove(index);
        let engine = &mut research.engine;
        engine.clear_messages();
        engine.set_started(mission.stage == Stage::Started);
        // Capture one publication per owner call, then use the real audience.
        engine.cfg.player_count = 1;
        engine.cfg.players[0].conn = u32::MAX;
        engine.cfg.players[0].side = side;
        engine.cfg.players[0].ship_id = -1;
        engine.set_side_money(0, money);
        if let Some(active) = self.host.as_ref().and_then(|h| h.sides.get(&side)) {
            engine.cfg.sides[0].active = active.active;
        }
        let (owned, count) = engine.owned_station_storage_mut();
        *count = 0;
        for model in self
            .static_models
            .iter()
            .filter(|m| m.live && m.kind == sight::StaticKind::Station && m.side == Some(side))
        {
            if *count < owned.len() {
                owned[*count] = p::OwnedStation {
                    side,
                    station_id: model.wire_id,
                    station_type_id: model.station_type.unwrap(),
                };
                *count += 1;
            }
        }
        self.research_building_techs(engine, side);
        // Split only a pass that can complete work. H49's bounded spawn tape
        // is scratch, not history; consume every completion before advancing
        // the next bucket, at the native synchronous callback boundary.
        let completes = engine.cfg.buckets[..engine.cfg.bucket_count]
            .iter()
            .any(|b| {
                b.invested_money > 0
                    && b.invested_money >= i64::from(b.price)
                    && b.invested_ms < i64::from(b.time_to_build) * 1000
                    && (now - b.last_update) * 1000.0
                        >= (i64::from(b.time_to_build) * 1000 - b.invested_ms - 1) as f64
            });
        if completes {
            engine.reconcile_live_side(0);
            for current in 0..engine.cfg.bucket_count {
                for (i, bucket) in engine.cfg.buckets[..engine.cfg.bucket_count]
                    .iter_mut()
                    .enumerate()
                {
                    if i != current {
                        bucket.side = i16::MIN;
                    }
                }
                engine.tick_side(0, now);
                for bucket in &mut engine.cfg.buckets[..engine.cfg.bucket_count] {
                    bucket.side = side;
                }
                self.upgrade_station_views(engine, side);
                self.research_building_techs(engine, side);
                engine.reconcile_live_side(0);
                self.finish_research_step(engine, mission, transit, side);
            }
        } else {
            engine.tick_side(0, now);
            self.upgrade_station_views(engine, side);
            self.finish_research_step(engine, mission, transit, side);
        }
        self.research.insert(index, research);
    }
    fn research_building_techs(&self, engine: &mut p::Production, side: i16) {
        let mut effects = [0; 50];
        for model in self
            .static_models
            .iter()
            .filter(|m| m.live && m.kind == sight::StaticKind::Station && m.side == Some(side))
        {
            if let Some(ty) = model.station_type.and_then(|id| self.core.stations.get(id)) {
                for (dst, src) in effects.iter_mut().zip(ty.ttbm_effects.0) {
                    *dst |= src;
                }
            }
        }
        engine.cfg.sides[0].building_techs = effects;
    }
    fn upgrade_station_views(&mut self, engine: &p::Production, side: i16) {
        let dev = *engine.side_dev_techs(side).unwrap();
        // Development callbacks replace the type of the same station. Keep
        // armor/shield fractions while refreshing the type-derived facts.
        for model in self
            .static_models
            .iter_mut()
            .filter(|m| m.live && m.kind == sight::StaticKind::Station && m.side == Some(side))
        {
            let id = model.station_type.unwrap();
            let next = engine.station_successor_view(id, &dev).id;
            if id == next {
                continue;
            }
            let ty = self.core.stations.get(next).unwrap();
            model.station_type = Some(next);
            model.radius = ty.radius.value();
            model.signature = ty.signature.value();
            model.scanner_range = ty.scanner_range.value();
            if let sight::Health::Station(h) = &mut model.health {
                h.max_armor = ty.max_armor_hit_points.value();
                h.max_shield = ty.max_shield_hit_points.value();
                h.armor_defense = ty.defense_type_armor;
                h.shield_defense = ty.defense_type_shield;
                h.pedestal = ty.sabm_capabilities.0 & 0x400 != 0;
            }
            if let Some(st) = self
                .ships
                .stations
                .iter_mut()
                .find(|s| s.id == model.identity)
            {
                st.radius = model.radius;
                st.capabilities = ty.sabm_capabilities.0;
            }
        }
    }
    fn finish_research_step(
        &mut self,
        engine: &mut p::Production,
        mission: &mut stages::Mission,
        transit: &mut crate::sim::transit::Transit,
        side: i16,
    ) {
        let economy = self.economy.side_mut(side).unwrap();
        let changed = economy.dev_techs != *engine.side_dev_techs(side).unwrap();
        economy.money = engine.side_money(side).unwrap();
        economy.ga = *engine.side_ga(side).unwrap();
        economy.dev_techs = *engine.side_dev_techs(side).unwrap();
        if changed {
            self.upgrade_docked_npcs(side, mission.last_update);
        }
        collect(engine, &mut self.production.pending);
        let mut pending = std::mem::take(&mut self.production.pending);
        for spawn in pending.drain(..) {
            self.spawn_production(mission, transit, spawn);
        }
        self.production.pending = pending;
        let messages: Vec<_> = engine
            .messages()
            .iter()
            .map(|m| m.bytes[..m.len - 4].to_vec())
            .collect();
        for message in messages {
            let fmid = u16::from_le_bytes([message[2], message[3]]);
            let team_money = fmid == 65
                && engine.cfg.buckets[..engine.cfg.bucket_count]
                    .iter()
                    .any(|b| {
                        b.id == i16::from_le_bytes([message[16], message[17]])
                            && b.item_type == p::ITEM_DEVELOPMENT
                            && b.item_id == p::TEAM_MONEY_DEV_ID
                    });
            if fmid == 76 || team_money {
                self.mission_send(&message);
            } else {
                self.side_send(side, &message);
            }
        }
        engine.clear_messages();
    }
    fn spawn_production(
        &mut self,
        mission: &mut stages::Mission,
        transit: &mut crate::sim::transit::Transit,
        spawn: p::SpawnedShip,
    ) {
        let home = mission
            .sectors
            .iter()
            .find(|sector| {
                self.ships.stations.iter().any(|s| {
                    s.side == spawn.side
                        && s.sector == sector.id
                        && s.capabilities & dock::RESTART != 0
                        && !s.dead
                })
            })
            .or_else(|| {
                mission.sectors.iter().find(|sector| {
                    self.ships
                        .stations
                        .iter()
                        .any(|s| s.side == spawn.side && s.sector == sector.id && !s.dead)
                })
            })
            .map(|sector| sector.id);
        let Some(home) = home else {
            return;
        };
        let Some(station) = self
            .ships
            .stations
            .iter()
            .find(|s| s.sector == home && s.side == spawn.side && !s.dead)
            .copied()
        else {
            return;
        };
        let core = Arc::clone(&self.core);
        let Some(hull) = core
            .base
            .hulls
            .get(spawn.hull_id)
            .or_else(|| core.base.hulls.rows().iter().min_by_key(|h| h.hull_id))
        else {
            return;
        };
        let wire = self.server_ship_ids.allocate();
        let ga = self
            .economy
            .side(spawn.side)
            .map(|s| s.ga.map(|v| F32(v.to_bits())));
        let identity = self
            .insert_ship(
                mission,
                transit,
                wire,
                hull.hull_id,
                Some(spawn.side),
                home,
                station.position,
                mission.last_update,
                ga.as_ref(),
            )
            .expect("resolved production placement");
        let ship = self.ships.ship_mut(identity).unwrap();
        ship.pilot_type = spawn.pilot_type as u8;
        preferred(ship, &core);
        self.actors
            .iter_mut()
            .find(|a| a.identity == identity)
            .unwrap()
            .autopilot = true;
        transit.flight_mut(identity).unwrap().npc = true;
        // SpawnNpcShip announces before its constructor caller attaches the
        // building-station metadata (Server.cs:1417; Economy.cs:886-887).
        let name = format!(
            "{}{}",
            core.drones
                .get(spawn.drone_type_id)
                .map(|d| d.name.text())
                .unwrap_or_else(|| "Drone".into()),
            wire
        );
        let info = crate::session::join::burst::player_info(
            &name,
            spawn.side,
            wire,
            spawn.pilot_type as u8,
            spawn.drone_type_id,
            0.0,
            0,
            0,
            0,
            0,
        );
        self.mission_send(&info);
        self.production.fresh.push(wire);
        let builder = (spawn.builder_station_type_id >= 0).then_some(spawn.builder_station_type_id);
        if let Some(ty) = builder.and_then(|id| core.stations.get(id)) {
            let job = self.jobs.job_mut(identity).unwrap();
            job.waits_for_build = spawn.waits_for_build_order;
            job.build_type = Some(jobs_econ::building::StationType {
                id: ty.station_type_id,
                build_mask: ty.aabm_build.0,
                radius: ty.radius.value(),
                capabilities: ty.sabm_capabilities.0,
            });
        }
        let laid = (spawn.pilot_type == p::PILOT_LAYER)
            .then(|| core.drones.get(spawn.drone_type_id).map(|d| d.etid_laid))
            .flatten();
        if let Some(id) = laid {
            self.jobs.job_mut(identity).unwrap().laid_type = if core.mines.get(id).is_some() {
                Some(jobs_econ::layer::Expendable::Mine(id))
            } else {
                core.probes
                    .get(id)
                    .map(|_| jobs_econ::layer::Expendable::Probe(id))
            };
        }
        self.production.npcs.insert(
            identity,
            Npc {
                wire,
                drone: spawn.drone_type_id,
                builder,
                waits: spawn.waits_for_build_order,
                laid,
            },
        );
    }
    /// Current GetShips/BuildPlayerInfo projection for H53's later join burst.
    /// Native fsmission.cpp:3958-3968; Server.Broadcast.cs:1919-1970.
    /// SendSideRoster walks sectors and their model registration order, while
    /// CompleteJoinAndLaunch walks the mission registry. C# Lobby.cs:5760-5762
    /// versus 5080-5083; native fsmission.cpp:3958-3968 supplies the roster.
    pub fn lobby_ship_order(&self, sectors: &[crate::sim::stages::Sector]) -> Vec<i16> {
        let mut ordered = Vec::new();
        for sector in sectors {
            let mut actors = self
                .actors
                .iter()
                .filter(|a| {
                    self.ships
                        .ship(a.identity)
                        .is_some_and(|s| s.sector == Some(sector.id))
                })
                .collect::<Vec<_>>();
            actors.sort_by_key(|a| a.model_order);
            ordered.extend(actors.into_iter().map(|a| a.wire_id));
        }
        ordered
    }
    pub fn production_views(&self) -> Vec<crate::session::join::world::Npc> {
        self.actors
            .iter()
            .filter_map(|actor| {
                let npc = self.production.npcs.get(&actor.identity)?;
                let ship = self.ships.ship(actor.identity)?;
                let side = ship.side?;
                let name = npc
                    .builder
                    .and_then(|id| self.core.stations.get(id))
                    .map(|s| s.builder_name.text())
                    .or_else(|| self.core.drones.get(npc.drone).map(|d| d.name.text()))
                    .unwrap_or_else(|| "Drone".into());
                Some(crate::session::join::world::Npc {
                    id: actor.wire_id,
                    hull_id: ship.equipment.hull.hull_id,
                    side_id: side,
                    sector_id: ship.sector.unwrap_or(-1),
                    station_id: ship
                        .station
                        .and_then(|id| {
                            self.static_models
                                .iter()
                                .find(|m| m.identity == id)
                                .map(|m| m.wire_id)
                        })
                        .unwrap_or(-1),
                    player_info: crate::session::join::burst::player_info(
                        &format!("{name}{}", actor.wire_id),
                        side,
                        actor.wire_id,
                        ship.pilot_type,
                        npc.drone,
                        self.experience.get(&actor.identity).copied().unwrap_or(0.0),
                        0,
                        0,
                        0,
                        0,
                    ),
                })
            })
            .collect()
    }
}
