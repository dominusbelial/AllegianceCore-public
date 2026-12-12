//! H46/H48 callbacks share the live H43 world. C# Server.Lifecycle.cs:953,
//! 967-1007; Server.Economy.cs:OnPayday/GiveSideMoney; Sector.cs:4979-5108.
//! Native shipIGC.cpp:1950-1997,2092-2303; fsmission.cpp:2514-2552.
use super::*;
use crate::rules::economy::{Economy, WorldConfig};

pub(super) fn boot(boot: &BootWorld<'_>) -> Economy {
    let fc = &boot.core.base.constants.float_constants;
    let mut cfg = WorldConfig::empty();
    cfg.payday_interval = f64::from(fc[6].value());
    cfg.income_per_payday = fc[30].value();
    cfg.starting_money_per_side = fc[11].value();
    cfg.allow_developments =
        boot.options.research.allow_developments && boot.options.population.treasure_developments;
    cfg.side_count = boot.sides.len();
    for (index, side) in boot.sides.iter().enumerate() {
        let s = &mut cfg.sides[index];
        s.id = side.id;
        s.ally_group = -1;
        s.ga = side.civilization.gas_base_attributes.map(|v| v.value());
        s.civ_income = side.civilization.income_money.value();
        s.civ_bonus = side.civilization.bonus_money.value();
        s.dev_techs = side.development_techs.0;
        s.leader = -1;
        s.station_income = boot
            .stations
            .iter()
            .filter(|st| st.runtime && st.data.side_id == side.id)
            .map(|st| {
                boot.core
                    .stations
                    .get(st.data.station_type_id)
                    .expect("resolved type")
                    .income as i64
            })
            .sum();
    }
    let mut economy = Economy::new(cfg);
    economy.set_started(true);
    economy
}
pub(super) struct JobSite<'a> {
    pub(super) core: &'a StaticCore,
    pub(super) purchase: &'a purchases::Host,
    pub(super) wallets: &'a mut BTreeMap<u64, i32>,
    pub(super) peers: &'a mut peer_economy::Peers,
    pub(super) actors: &'a [Actor],
    pub(super) models: &'a mut Vec<sight::StaticModel>,
    pub(super) visibility: &'a mut Vec<SideVisibility>,
    pub(super) economy: &'a mut Economy,
    pub(super) effects: &'a mut Vec<Effect>,
    pub(super) next_station_wire: &'a mut i32,
    pub(super) object_ids: &'a mut crate::world::ids::WireIds,
}
impl JobSite<'_> {
    pub(super) fn send(&mut self, peer: u32, message: &[u8]) {
        let mut bytes = vec![0; message.len() + 4];
        crate::wire::frame::pack_into(&[message], &mut bytes).expect("host callback packet");
        self.peers.packets.push((peer, bytes));
    }
    pub(super) fn money(&mut self, world: &dock::World, ship: u64, delta: i32) {
        let Some(side) = world.ship(ship).and_then(|s| s.side) else {
            return;
        };
        let wire = self
            .actors
            .iter()
            .find(|a| a.identity == ship)
            .unwrap()
            .wire_id;
        let mut message = [0; 12];
        crate::wire::messages_036_069::MoneyChange {
            d_money: delta,
            sid_to: wire,
            sid_from: -1,
        }
        .encode(&mut message)
        .unwrap();
        let peers: Vec<_> = self
            .peers
            .bindings
            .iter()
            .filter_map(|&(id, p)| {
                world
                    .ship(id)
                    .filter(|s| s.side == Some(side) && !self.peers.parked.contains(&p))
                    .map(|_| p)
            })
            .collect();
        for peer in peers {
            self.send(peer, &message);
        }
    }
}
impl jobs_econ::Site for JobSite<'_> {
    fn station_type(
        &mut self,
        requested: jobs_econ::building::StationType,
        side: i16,
    ) -> jobs_econ::building::StationType {
        let dev = self
            .economy
            .side(side)
            .map(|s| s.dev_techs)
            .unwrap_or([0; 50]);
        let next = self
            .purchase
            .selector
            .station_successor_view(requested.id, &dev)
            .id;
        self.core
            .stations
            .get(next)
            .map(|s| jobs_econ::building::StationType {
                id: next,
                build_mask: s.aabm_build.0,
                radius: s.radius.value(),
                capabilities: s.sabm_capabilities.0,
            })
            .unwrap_or(requested)
    }
    fn event(&mut self, _: &mut jobs_econ::Jobs, _: &mut dock::World, event: jobs_econ::Event) {
        self.effects.push(Effect::Job(event));
    }
    fn credit(&mut self, side: i16, money: i64) {
        self.economy.clear_messages();
        for p in &mut self.economy.cfg.players[..self.economy.cfg.player_count] {
            if let Some(&(id, _)) = self
                .peers
                .bindings
                .iter()
                .find(|&&(_, peer)| peer == p.conn)
            {
                p.wallet = self.wallets.get(&id).copied().unwrap_or(0);
            }
        }
        self.economy.give_side_money(side, money);
        peer_economy::wide_payout(self.economy, self.peers, self.wallets, side);
        for p in &self.economy.cfg.players[..self.economy.cfg.player_count] {
            if let Some(&(id, _)) = self
                .peers
                .bindings
                .iter()
                .find(|&&(_, peer)| peer == p.conn)
            {
                self.wallets.insert(id, p.wallet);
            }
        }
        self.peers.packets.extend(
            self.economy
                .messages()
                .iter()
                .map(|m| (m.conn, m.bytes[..m.len].to_vec())),
        );
        self.economy.clear_messages();
    }
    fn station_created(
        &mut self,
        jobs: &mut jobs_econ::Jobs,
        world: &mut dock::World,
        station: u64,
        rock: u64,
        _: f64,
    ) {
        let effect = jobs
            .effects
            .iter()
            .find(|e| e.rock == rock && e.completed)
            .expect("construction callback");
        let ty = self
            .core
            .stations
            .get(effect.station_type.id)
            .expect("resolved requested station");
        let fraction = jobs.rock(rock).expect("retained consumed rock").fraction;
        let wire = *self.next_station_wire as i16;
        *self.next_station_wire = self.next_station_wire.wrapping_add(1);
        if let Some(model) = self.models.iter_mut().find(|m| m.identity == rock) {
            model.live = false;
            self.object_ids.release(model.wire_id);
        }
        let visibility = self.visibility.len();
        let mut vis = SideVisibility::new(true);
        // BuildStation resolves knowledge immediately, before the next every-10
        // sweep. C# Sector.cs:5981-5993,6030-6040; native common.cpp:2324-2398.
        let occluders: Vec<_> = self
            .models
            .iter()
            .filter(|m| {
                m.kind == sight::StaticKind::Rock
                    && m.sector == effect.sector
                    && (m.live || m.identity == rock)
            })
            .map(|m| crate::visibility::math::SightBody::new(m.position, m.radius))
            .collect();
        let resistance = self.economy.side(effect.side).map_or(1.0, |s| s.ga[12]);
        let target =
            crate::visibility::math::SightBody::new(effect.position_stop, ty.radius.value());
        for side in self.economy.cfg.sides[..self.economy.cfg.side_count]
            .iter()
            .map(|s| s.id)
        {
            let sees =
                |wire_id: i16, owner: Option<i16>, position: Vector, radius: f32, range: f32| {
                    owner == Some(side)
                        && wire_id != wire
                        && crate::visibility::math::in_scanner_range(
                            crate::visibility::math::SightBody::new(position, radius),
                            range,
                            Some(effect.sector),
                            target,
                            ty.signature.value() / resistance,
                            Some(effect.sector),
                            &occluders,
                            false,
                        )
                };
            let ships = world.members(effect.sector).iter().any(|id| {
                let Some(ship) = world
                    .ship(*id)
                    .filter(|s| s.station.is_none() && s.parent.is_none())
                else {
                    return false;
                };
                let Some(actor) = self.actors.iter().find(|a| a.identity == *id) else {
                    return false;
                };
                let range = ship.equipment.hull.scanner_range.value()
                    * ship
                        .side
                        .and_then(|id| self.economy.side(id))
                        .map_or(1.0, |s| s.ga[11]);
                sees(
                    actor.wire_id,
                    ship.side,
                    ship.position,
                    ship.radius(),
                    range,
                )
            });
            let stations = self
                .models
                .iter()
                .filter(|m| m.kind == sight::StaticKind::Station && m.sector == effect.sector)
                .any(|m| {
                    let range = m.scanner_range
                        * m.side
                            .and_then(|id| self.economy.side(id))
                            .map_or(1.0, |s| s.ga[11]);
                    sees(m.wire_id, m.side, m.position, m.radius, range)
                });
            vis.set_side_visibility(side, side == effect.side || ships || stations);
        }
        self.visibility.push(vis);
        self.object_ids.retain(wire);
        self.models.push(sight::StaticModel {
            identity: station,
            wire_id: wire,
            // BuildStationRecord preserves the build-time name across type
            // upgrades (Sector.cs:6091; native FedSrv.CPP:11387).
            name: Some(ty.name.text()),
            kind: sight::StaticKind::Station,
            sector: effect.sector,
            side: Some(effect.side),
            position: effect.position_stop,
            radius: ty.radius.value(),
            signature: ty.signature.value(),
            scanner_range: ty.scanner_range.value(),
            visibility,
            live: true,
            partner: None,
            station_type: Some(ty.station_type_id),
            health: sight::Health::Station(fire::StationHealth {
                armor: fraction,
                shield: 0.0,
                max_armor: ty.max_armor_hit_points.value(),
                max_shield: ty.max_shield_hit_points.value(),
                armor_defense: ty.defense_type_armor,
                shield_defense: ty.defense_type_shield,
                pedestal: ty.sabm_capabilities.0 & 0x400 != 0,
                destruction_recorded: false,
            }),
        });
        // H46 registered the actual H43 station before this callback. The same
        // instance becomes visible to contacts, scanners and the income walk.
        assert!(world.station(station).is_some());
        self.economy
            .side_mut(effect.side)
            .expect("world side")
            .station_income += i64::from(ty.income);
        let techs = self.economy.side(effect.side).unwrap().dev_techs;
        for base in self.models.iter().filter(|m| {
            m.live && m.kind == sight::StaticKind::Station && m.side == Some(effect.side)
        }) {
            let ships: Vec<_> = world
                .ships
                .iter()
                .filter(|s| s.station == Some(base.identity) && s.pilot_type < 10)
                .map(|s| s.id)
                .collect();
            for ship in ships {
                npc_upgrades::at_station(
                    world,
                    self.core,
                    &self.purchase.selector,
                    ship,
                    base.station_type.unwrap(),
                    &techs,
                    world.mission_time,
                );
            }
        }
    }
}
impl State {
    pub(super) fn preplot(&mut self, e: stages::Event, scratch: &mut jobs_econ::Scratch) {
        if let Some(index) = self.actors.iter().position(|a| a.wire_id == e.object) {
            self.wingman_default(index);
        }
        let Some(ship) = self.actor(e.object).map(|s| s.identity) else {
            return;
        };
        let mut site = JobSite {
            core: &self.core,
            purchase: &self.purchase,
            wallets: &mut self.wallets,
            peers: &mut self.peer_economy,
            actors: &self.actors,
            models: &mut self.static_models,
            visibility: &mut self.visibility,
            economy: &mut self.economy,
            effects: &mut self.effects,
            next_station_wire: &mut self.next_station_wire,
            object_ids: &mut self.object_ids,
        };
        self.jobs
            .preplot(&mut self.ships, ship, e.time, scratch, &mut site);
    }
    pub(super) fn mining(&mut self, e: stages::Event, scratch: &mut jobs_econ::Scratch) {
        if !self.ships.started {
            return;
        }
        self.ships.mission_time = e.time;
        self.jobs.next_station = self.next_identity;
        let mut site = JobSite {
            core: &self.core,
            purchase: &self.purchase,
            wallets: &mut self.wallets,
            peers: &mut self.peer_economy,
            actors: &self.actors,
            models: &mut self.static_models,
            visibility: &mut self.visibility,
            economy: &mut self.economy,
            effects: &mut self.effects,
            next_station_wire: &mut self.next_station_wire,
            object_ids: &mut self.object_ids,
        };
        self.jobs.mining_tick(
            &mut self.ships,
            e.sector,
            e.time,
            e.delta as f32,
            self.core.base.constants.float_constants[14].value(),
            scratch,
            &mut site,
        );
        self.next_identity = self.jobs.next_station;
    }
    pub(super) fn building(&mut self, e: stages::Event, scratch: &mut jobs_econ::Scratch) {
        if !self.ships.started {
            return;
        }
        self.jobs.next_station = self.next_identity;
        let mut site = JobSite {
            core: &self.core,
            purchase: &self.purchase,
            wallets: &mut self.wallets,
            peers: &mut self.peer_economy,
            actors: &self.actors,
            models: &mut self.static_models,
            visibility: &mut self.visibility,
            economy: &mut self.economy,
            effects: &mut self.effects,
            next_station_wire: &mut self.next_station_wire,
            object_ids: &mut self.object_ids,
        };
        self.jobs
            .effects_tick(&mut self.ships, e.sector, e.time, scratch, &mut site);
        self.next_identity = self.jobs.next_station;
    }
    pub(super) fn payday(&mut self, now: f64) {
        self.economy_peers();
        // Mission.StationIncomeFor reads current runtime membership, including
        // the preceding combat removals (Mission.cs:1182,1247-1255; native
        // FedSrv/fsmission.cpp:2538-2546), rather than boot-time station facts.
        for side in &mut self.economy.cfg.sides[..self.economy.cfg.side_count] {
            side.station_income = self
                .static_models
                .iter()
                .filter(|s| {
                    s.live && s.kind == sight::StaticKind::Station && s.side == Some(side.id)
                })
                .filter_map(|s| s.station_type.and_then(|id| self.core.stations.get(id)))
                .map(|s| i64::from(s.income))
                .sum();
        }
        self.economy.tick(now);
        if self.peer_economy.wide_players.len() > crate::rules::economy::MAX_PLAYERS {
            let sides: Vec<_> = self.economy.events().iter().map(|e| e.side).collect();
            for side in sides {
                peer_economy::wide_payout(
                    &mut self.economy,
                    &mut self.peer_economy,
                    &mut self.wallets,
                    side,
                );
            }
        }
        self.economy_commit();
    }
}
impl LiveWorld {
    pub fn start_build(&mut self, wire: i16, rock: i16, station_type: i16, now: f64) -> bool {
        let state = &mut self.state;
        let Some(actor) = state.actor(wire) else {
            return false;
        };
        let ship = actor.identity;
        let Some(rock) = state
            .static_models
            .iter()
            .find(|s| s.kind == sight::StaticKind::Rock && s.wire_id == rock && s.live)
            .map(|s| s.identity)
        else {
            return false;
        };
        let Some(ty) = state.core.stations.get(station_type) else {
            return false;
        };
        if ty.successor_station_type_id >= 0 && ty.successor_station_type_id != ty.station_type_id {
            // H49's successor selector has no public composition entry point.
            // Refuse this cold action until that owner is available here.
            return false;
        }
        let Some(job) = state.jobs.job_mut(ship) else {
            return false;
        };
        job.build_type = Some(jobs_econ::building::StationType {
            id: station_type,
            build_mask: ty.aabm_build.0,
            radius: ty.radius.value(),
            capabilities: ty.sabm_capabilities.0,
        });
        let mut site = JobSite {
            core: &state.core,
            purchase: &state.purchase,
            wallets: &mut state.wallets,
            peers: &mut state.peer_economy,
            actors: &state.actors,
            models: &mut state.static_models,
            visibility: &mut state.visibility,
            economy: &mut state.economy,
            effects: &mut state.effects,
            next_station_wire: &mut state.next_station_wire,
            object_ids: &mut state.object_ids,
        };
        state
            .jobs
            .start_build(&mut state.ships, ship, rock, now, &mut site)
            .is_some()
    }
}
