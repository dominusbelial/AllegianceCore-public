//! Started-side host transition. C# Server.Lobby.cs:2447-2499,3900-4077,
//! Server.SideDeparture.cs:11-66; native FedSrv/fsmission.cpp:562-563,720-831,
//! 875-921,1042-1145. H54 owns permission/leadership; H43 owns the same ship.
use super::*;
use crate::{
    session::{
        join::{Packet, burst, engine::JoinSession},
        team,
    },
    sim::orders::slots,
};

impl LiveWorld {
    #[allow(clippy::too_many_arguments)]
    pub(super) fn side_change(
        &mut self,
        id: u64,
        old_side: i16,
        new_side: i16,
        teams: &team::Snapshot,
        join: &mut JoinSession,
        session: &mut session::Session,
        tick: u32,
        packets: &mut Vec<Packet>,
    ) {
        let Some(peer) = session
            .bindings()
            .find_map(|(peer, key)| (key.identity == id).then_some(peer))
        else {
            return;
        };
        let wire = self.state.wire_for_identity(id).unwrap();
        let now = self.stages.last_update;
        let kernel = std::mem::take(packets);
        let split = kernel
            .iter()
            .rposition(|p| p.messages.iter().any(|m| fmid(m) == 126))
            .map_or(0, |i| i + 1);
        let (departing, joining) = kernel.split_at(split);
        let host_start = self.state.peer_economy.packets.len();
        if old_side >= 0 {
            self.state
                .treasure_obstacles(&self.stages.sectors, &self.sectors);
            self.state.side_drop_flag(id, wire, now);
            drain_host(&mut self.state, host_start, packets);
            // Native promotes the first child before valuing surrendered hardware.
            if let Some(child) = self
                .state
                .ships
                .ship(id)
                .and_then(|s| s.children.first())
                .copied()
            {
                let source = self.state.ships.ship(id).unwrap();
                let audience_sector = source.station.is_none().then_some(source.sector).flatten();
                if self
                    .state
                    .with_docking(|world, site| world.promote(child, true, site))
                {
                    let child_wire = self.state.wire_for_identity(child).unwrap();
                    let mut message = [0; 6];
                    crate::wire::messages_167_200::Promote {
                        ship_id_promoted: child_wire,
                    }
                    .encode(&mut message)
                    .unwrap();
                    if let Some(sector) = audience_sector {
                        let recipients: Vec<_> = self
                            .state
                            .peer_economy
                            .bindings
                            .iter()
                            .filter_map(|&(id, peer)| {
                                (!self.state.peer_economy.parked.contains(&peer)
                                    && self
                                        .state
                                        .ships
                                        .ship(id)
                                        .is_some_and(|s| s.sector == Some(sector)))
                                .then_some(peer)
                            })
                            .collect();
                        for peer in recipients {
                            self.state.peer_send(peer, &message);
                        }
                    } else {
                        self.state.side_send(old_side, &message);
                    }
                }
                drain_host(&mut self.state, host_start, packets);
            }
            let quit = departing
                .iter()
                .position(|p| p.messages.iter().any(|m| fmid(m) == 126))
                .unwrap_or(departing.len());
            packets.extend_from_slice(&departing[..quit]);
            let successor = departing
                .iter()
                .flat_map(|p| &p.messages)
                .find(|m| fmid(m) == 121 && i16::from_le_bytes([m[4], m[5]]) == old_side)
                .map(|m| i16::from_le_bytes([m[6], m[7]]))
                .and_then(|wire| self.state.actor(wire).map(|a| (a.identity, wire)));
            self.state.retarget_side_donors(id, old_side, successor);
            drain_host(&mut self.state, host_start, packets);
            let ship = self.state.ships.ship(id).unwrap();
            let payday = i64::from(self.state.wallets.get(&id).copied().unwrap_or(0))
                + docking::full_ship_value(&self.state.ships, &self.state.core, id);
            let parent = ship.parent;
            let sector = ship.sector;
            self.state.wallets.insert(id, 0);
            self.state.peer_economy.donate.remove(&id);
            self.state.experience.remove(&id);
            self.state.weapon_targets.remove(&id);
            if let Some(parent) = parent
                && let Some(s) = self.state.ships.ship_mut(parent)
            {
                s.children.retain(|&child| child != id);
                s.gunners.retain(|&(_, child)| child != id);
            }
            let hull = self
                .state
                .civilizations
                .iter()
                .find(|&&(s, _)| s == old_side)
                .and_then(|&(_, civ)| self.state.core.civilizations.get(civ))
                .and_then(|civ| self.state.core.base.hulls.get(civ.lifepod))
                .cloned();
            let ship = self.state.ships.ship_mut(id).unwrap();
            ship.station = None;
            ship.parent = None;
            ship.turret = None;
            ship.equipment.parts.clear();
            ship.equipment.shield_fraction = 0.0;
            if let Some(hull) = hull {
                ship.change_hull(&hull, now);
            }
            ship.refundable_hull = 0;
            ship.equipment.state_m = 0;
            ship.equipment.kinematics.velocity = Vector::ZERO;
            ship.side = Some(-2);
            ship.sector = None;
            for (_, members) in &mut self.state.ships.sectors {
                members.retain(|&s| s != id);
            }
            let actor = self
                .state
                .actors
                .iter_mut()
                .find(|a| a.identity == id)
                .unwrap();
            actor.treasure.flag = None;
            actor.treasure.pending_offer = None;
            actor.health.track = fire::DamageTrack::new(now, 8);
            actor.support.slots.commands = [slots::Command::default(); 4];
            actor.support.job = Default::default();
            if let Some(job) = self.state.jobs.job_mut(id) {
                *job = jobs_econ::Job::new(id);
            }
            if let Some(flight) = self.transit.flight_mut(id) {
                flight.ripcord = None;
            }
            if let Some(sector) =
                sector.and_then(|sid| self.stages.sectors.iter().position(|s| s.id == sid))
            {
                self.stages.remove(sector, actor.handle);
                self.stages.model_mut(actor.handle).unwrap().sector = None;
            }
            if let Some(actor) = session.flight.actors.iter_mut().find(|a| a.ship == id) {
                actor.orders.commands = [slots::Command::default(); 4];
            }
            packets.extend_from_slice(&departing[quit..]);
            if payday > 0 {
                self.state.economy_peers();
                self.state.economy.give_side_money(old_side, payday);
                peer_economy::wide_payout(
                    &mut self.state.economy,
                    &mut self.state.peer_economy,
                    &mut self.state.wallets,
                    old_side,
                );
                self.state.economy_commit();
            }
        }
        drain_host(&mut self.state, host_start, packets);
        packets.extend(
            joining
                .iter()
                .filter(|p| !p.messages.iter().any(|m| matches!(fmid(m), 191 | 65)))
                .cloned(),
        );
        self.state.ships.ship_mut(id).unwrap().side = Some(new_side);
        if new_side < 0 {
            return;
        }
        let leader = teams
            .sides
            .iter()
            .find(|s| s.id == new_side)
            .and_then(|s| s.leader_ship_id);
        let target = leader
            .filter(|&leader| leader != wire)
            .and_then(|wire| self.state.actor(wire).map(|a| (a.identity, wire)));
        if let Some((target, wire)) = target {
            if let Some(&(next, next_wire)) = self.state.peer_economy.donate.get(&target) {
                if next == id {
                    self.state.peer_economy.donate.remove(&target);
                    self.state.peer_economy.donate.insert(id, (target, wire));
                } else {
                    self.state.peer_economy.donate.insert(id, (next, next_wire));
                }
            } else {
                self.state.peer_economy.donate.insert(id, (target, wire));
            }
        } else {
            self.state.peer_economy.donate.remove(&id);
        }
        let target_wire = self
            .state
            .peer_economy
            .donate
            .get(&id)
            .map_or(-1, |&(_, wire)| wire);
        let mut update = [0; 12];
        crate::wire::messages_113_166::AutoDonateUpdate {
            sid_donate_by: wire,
            sid_donate_to: target_wire,
            amount: 0,
        }
        .encode(&mut update)
        .unwrap();
        self.state.side_send(new_side, &update);
        drain_host(&mut self.state, host_start, packets);
        for &(other, recipient) in &self.state.peer_economy.bindings {
            if recipient == peer
                || self.state.peer_economy.parked.contains(&recipient)
                || self
                    .state
                    .ships
                    .ship(other)
                    .is_none_or(|s| s.side != Some(new_side))
            {
                continue;
            }
            let other_wire = self.state.wire_for_identity(other).unwrap();
            let mut update = [0; 12];
            crate::wire::messages_113_166::AutoDonateUpdate {
                sid_donate_by: other_wire,
                sid_donate_to: self
                    .state
                    .peer_economy
                    .donate
                    .get(&other)
                    .map_or(-1, |&(_, wire)| wire),
                amount: 0,
            }
            .encode(&mut update)
            .unwrap();
            packets.push(Packet::new(
                peer,
                vec![
                    update.to_vec(),
                    burst::set_money(
                        self.state.wallets.get(&other).copied().unwrap_or(0),
                        other_wire,
                    ),
                ],
            ));
        }
        packets.extend(
            joining
                .iter()
                .filter(|p| p.messages.iter().any(|m| matches!(fmid(m), 191 | 65)))
                .cloned(),
        );
        self.side_join_snapshot(id, peer, wire, new_side, join, session, tick, packets);
    }
    #[allow(clippy::too_many_arguments)]
    fn side_join_snapshot(
        &mut self,
        id: u64,
        peer: u32,
        wire: i16,
        side: i16,
        join: &mut JoinSession,
        session: &mut session::Session,
        tick: u32,
        packets: &mut Vec<Packet>,
    ) {
        let Some(home) = self
            .state
            .ships
            .stations
            .iter()
            .find(|s| !s.dead && s.side == side && s.capabilities & 0x20 != 0)
            .copied()
        else {
            return;
        };
        let now = self.stages.last_update;
        let hull = self
            .state
            .civilizations
            .iter()
            .find(|&&(s, _)| s == side)
            .and_then(|&(_, civ)| self.state.core.civilizations.get(civ))
            .and_then(|c| self.state.core.base.hulls.get(c.lifepod))
            .cloned();
        let ship = self.state.ships.ship_mut(id).unwrap();
        if let Some(hull) = hull {
            ship.change_hull(&hull, now);
        }
        ship.position = home.position;
        ship.equipment.kinematics.velocity = Vector::ZERO;
        ship.last_dock = now;
        ship.equipment.state_m = 0;
        ship.sector = Some(home.sector);
        ship.set_station(Some(home.id), now);
        self.state
            .ships
            .sectors
            .iter_mut()
            .find(|s| s.0 == home.sector)
            .unwrap()
            .1
            .push(id);
        let actor = self.state.actors.iter().find(|a| a.identity == id).unwrap();
        let si = self
            .stages
            .sectors
            .iter()
            .position(|s| s.id == home.sector)
            .unwrap();
        self.stages.model_mut(actor.handle).unwrap().sector = Some(si);
        self.stages.add(si, actor.handle);
        if let Some(view) = join.seat_view_mut(peer) {
            view.side_id = side;
            view.sector_id = home.sector;
            view.station_id = self
                .state
                .static_models
                .iter()
                .find(|s| s.identity == home.id)
                .unwrap()
                .wire_id;
            view.hull_id = self.state.ships.ship(id).unwrap().equipment.hull.hull_id;
            view.money = 0;
            view.position_bits = home.position.0.map(f32::to_bits);
        }
        let cookie = session
            .flight
            .authorized_reposition(id)
            .expect("side-join receipt");
        if let Some(host) = &mut self.state.host {
            host.bind(peer, id, cookie);
        }
        self.seed_starting_visibility();
        let world = &join.config().world;
        packets.push(Packet::single(peer, world.cluster_info.clone()));
        packets.push(Packet::new(
            peer,
            world
                .sectors
                .iter()
                .map(|s| burst::export(13, &s.payload))
                .collect(),
        ));
        for sector in &self.stages.sectors {
            for kind in [
                sight::StaticKind::Warp,
                sight::StaticKind::Rock,
                sight::StaticKind::Station,
            ] {
                for model in self
                    .state
                    .static_models
                    .iter()
                    .filter(|m| m.live && m.sector == sector.id && m.kind == kind)
                {
                    if !self.state.visibility[model.visibility].seen_by_side(side) {
                        continue;
                    }
                    let payload = match kind {
                        sight::StaticKind::Warp => world
                            .sectors
                            .iter()
                            .flat_map(|s| &s.warps)
                            .find(|s| s.warp_id == model.wire_id)
                            .map(|s| (7, s.payload.clone())),
                        sight::StaticKind::Rock => world
                            .sectors
                            .iter()
                            .flat_map(|s| &s.asteroids)
                            .find(|s| s.asteroid_id == model.wire_id)
                            .map(|s| (5, s.payload.clone())),
                        sight::StaticKind::Station => world
                            .sectors
                            .iter()
                            .flat_map(|s| &s.stations)
                            .find(|s| s.station_id == model.wire_id)
                            .map(|s| {
                                let mut bytes = s.payload.clone();
                                for (offset, value) in [
                                    (52, model.sector),
                                    (54, model.side.unwrap_or(-1)),
                                    (58, model.station_type.unwrap_or(-1)),
                                ] {
                                    bytes[offset..offset + 2].copy_from_slice(&value.to_le_bytes());
                                }
                                for (i, value) in model.position.0.into_iter().enumerate() {
                                    bytes[4 * i..4 * i + 4].copy_from_slice(&value.to_le_bytes());
                                }
                                (1, bytes)
                            }),
                    };
                    if let Some((kind, payload)) = payload {
                        packets.push(Packet::single(peer, burst::export(kind, &payload)));
                    }
                }
            }
        }
        packets.push(Packet::single(
            peer,
            session::Session::cluster(self, wire, tick, cookie),
        ));
        // SET_CLUSTER clears the client's pickups, so replay every seen
        // treasure even when its discovery latch was already set.
        let si = self
            .state
            .ships
            .sectors
            .iter()
            .position(|s| s.0 == home.sector)
            .unwrap();
        let visible: Vec<_> = self.state.treasures.mission.sectors[si]
            .treasures
            .iter()
            .enumerate()
            .filter(|(ti, t)| {
                t.alive
                    && self.state.visibility[self.state.treasures.visibility[si][*ti]]
                        .seen_by_side(side)
            })
            .map(|(_, t)| t.data)
            .collect();
        if visible.iter().any(|t| t.v0.iter().any(|&v| v != 0.0)) {
            let mut ping = [0; 16];
            crate::wire::messages::Ping {
                time_server: (now * 1000.0) as u32,
                time_client: 0,
                fmg: 0,
            }
            .encode(&mut ping)
            .unwrap();
            packets.push(Packet::single(peer, ping.to_vec()));
        }
        for data in visible {
            packets.push(Packet::single(
                peer,
                treasure::treasure_message(&data).to_vec(),
            ));
        }
        let home_wire = self
            .state
            .static_models
            .iter()
            .find(|s| s.identity == home.id)
            .unwrap()
            .wire_id;
        let status = self.side_status(id, side);
        packets.push(Packet::new(
            peer,
            vec![
                session::Session::loadout(self, wire),
                burst::docked(home_wire),
                status,
            ],
        ));
        let statuses: Vec<_> = self
            .stages
            .sectors
            .iter()
            .flat_map(|sector| self.state.ships.members(sector.id))
            .copied()
            .filter(|&other| other != id)
            .filter(|&other| {
                self.state
                    .ships
                    .ship(other)
                    .is_some_and(|s| s.side.is_some_and(|s| s >= 0))
            })
            .filter(|&other| {
                self.state
                    .ships
                    .ship(other)
                    .is_some_and(|s| s.side == Some(side))
                    || self
                        .state
                        .actors
                        .iter()
                        .find(|a| a.identity == other)
                        .is_some_and(|a| self.state.visibility[a.visibility].seen_by_side(side))
            })
            .map(|other| self.side_status(other, side))
            .collect();
        if self.state.ship_status_change_gate && !statuses.is_empty() {
            packets.push(Packet::new(peer, statuses));
        }
        if self.stages.stage == Stage::Started {
            packets.push(Packet::single(peer, burst::enter_game()));
        }
    }
    fn side_status(&self, id: u64, viewer: i16) -> Vec<u8> {
        let ship = self.state.ships.ship(id).unwrap();
        let actor = self.state.actors.iter().find(|a| a.identity == id).unwrap();
        let own = ship.side == Some(viewer);
        let station = ship
            .station
            .and_then(|id| self.state.static_models.iter().find(|s| s.identity == id))
            .map_or(-1, |s| s.wire_id);
        let parent = ship
            .parent
            .and_then(|id| self.state.wire_for_identity(id))
            .unwrap_or(-1);
        let detected = ship.station.is_none()
            && ship.side.is_some_and(|side| {
                self.state.sides.iter().any(|s| {
                    s.id != side && self.state.visibility[actor.visibility].seen_by_side(s.id)
                })
            });
        let boarded = own && ship.parent.is_some() && ship.peer;
        burst::ship_status(
            actor.wire_id,
            if boarded {
                -1
            } else {
                ship.equipment.hull.hull_id
            },
            ship.sector.unwrap_or(-1),
            station,
            if own { parent } else { -1 },
            if boarded {
                if ship.turret.is_some() { 5 } else { 4 }
            } else if ship.station.is_some() {
                burst::STATE_DOCKED
            } else {
                burst::STATE_FLYING
            },
            own && detected,
            0,
        )
    }
}

fn fmid(message: &[u8]) -> u16 {
    u16::from_le_bytes([message[2], message[3]])
}
fn drain_host(state: &mut State, start: usize, packets: &mut Vec<Packet>) {
    for (peer, bytes) in state.peer_economy.packets.split_off(start) {
        let frame = crate::wire::frame::Frame::unpack(&bytes).unwrap();
        packets.push(Packet::new(
            peer,
            frame.messages().map(<[u8]>::to_vec).collect(),
        ));
    }
}

impl State {
    /// Server.Economy.cs:497-514 then Lifecycle.cs:2772-2787, native
    /// fsmission.cpp:1046-1057,1103-1115. Leaders re-point; non-leaders clear.
    fn retarget_side_donors(&mut self, departed: u64, side: i16, successor: Option<(u64, i16)>) {
        let mut donors: Vec<_> = self
            .peer_economy
            .bindings
            .iter()
            .filter_map(|&(id, peer)| {
                (!self.peer_economy.parked.contains(&peer)
                    && self.ships.ship(id).is_some_and(|s| s.side == Some(side))
                    && self
                        .peer_economy
                        .donate
                        .get(&id)
                        .is_some_and(|&(target, _)| target == departed))
                .then_some(id)
            })
            .collect();
        if let Some((leader, wire)) = successor {
            if let Some(index) = donors.iter().position(|&id| id == leader) {
                donors.remove(index);
                self.peer_economy.donate.remove(&leader);
                self.donation_notice(leader, -1, side);
            }
            for donor in donors {
                self.peer_economy.donate.insert(donor, (leader, wire));
                self.donation_notice(donor, wire, side);
            }
        } else {
            for donor in donors {
                self.peer_economy.donate.remove(&donor);
            }
        }
    }
    fn donation_notice(&mut self, donor: u64, target: i16, side: i16) {
        let mut message = [0; 12];
        crate::wire::messages_113_166::AutoDonateUpdate {
            sid_donate_by: self.wire_for_identity(donor).unwrap(),
            sid_donate_to: target,
            amount: 0,
        }
        .encode(&mut message)
        .unwrap();
        self.side_send(side, &message);
    }
    /// LeaveSideForSwitch's first operation (Server.Lifecycle.cs:2666-2687;
    /// native fsmission.cpp:875-893). Jettison uses the shared H47 geometry.
    fn side_drop_flag(&mut self, id: u64, wire: i16, now: f64) {
        let Some(actor) = self.actors.iter_mut().find(|a| a.identity == id) else {
            return;
        };
        let Some(flag) = actor.treasure.flag.take() else {
            return;
        };
        let ship = self.ships.ship(id).unwrap();
        if let Some(sector) = ship
            .sector
            .filter(|_| !self.outside_universe(ship.position))
        {
            let si = self
                .ships
                .sectors
                .iter()
                .position(|s| s.0 == sector)
                .unwrap();
            let treasure = crate::sim::treasure::create_flag_treasure(
                flag,
                ship.position,
                ship.equipment.kinematics.velocity,
                ship.equipment.hull.length.value(),
                si,
                sector,
                now,
                (now * 1000.0) as u32,
                0,
                &mut self.random,
            );
            self.place_treasure(si, treasure);
            let ti = self.treasures.mission.sectors[si].treasures.len() - 1;
            self.announce_treasure(si, ti);
        } else {
            self.respawn_side_flag(flag, now);
        }
        let mut message = [0; 12];
        crate::wire::messages_113_166::GainFlag {
            sideid_flag: -1,
            shipid_recipient: wire,
            b_is_treasure_docked: false,
            parttypeid_docked: 0,
        }
        .encode(&mut message)
        .unwrap();
        self.mission_send(&message);
    }
    /// RespawnCarriedFlag (Server.Combat.cs:2396-2452), native
    /// FedSrv.CPP:13842-13944: random eligible pedestal of the flag's side.
    fn respawn_side_flag(&mut self, flag: i16, now: f64) {
        use crate::sim::treasure as t;
        if flag == t::ARTIFACT_SENTINEL_FLAG {
            self.respawn_side_artifact(now);
            return;
        }
        let mut candidates = Vec::new();
        for (si, sector) in self.ships.sectors.iter().enumerate() {
            for station in self.static_models.iter().filter(|s| {
                s.live
                    && s.sector == sector.0
                    && s.kind == sight::StaticKind::Station
                    && s.side == Some(flag)
            }) {
                if station
                    .station_type
                    .and_then(|id| self.core.stations.get(id))
                    .is_none_or(|s| s.sabm_capabilities.0 & 0x400 == 0)
                {
                    continue;
                }
                if self.treasures.mission.sectors[si]
                    .treasures
                    .iter()
                    .any(|t| {
                        t.alive
                            && t.data.code == t::CODE_FLAG
                            && t.data.treasure_id == flag
                            && (t.position - station.position).length_squared() < 300.0 * 300.0
                    })
                {
                    continue;
                }
                candidates.push((si, station.sector, station.position, station.radius));
            }
        }
        if candidates.is_empty() {
            return;
        }
        let pick = if let Some(host) = &mut self.host {
            host.flag_station(candidates.len())
        } else {
            self.random.next_max(candidates.len() as i32).unwrap() as usize
        };
        let (si, sector, position, radius) = candidates[pick];
        let data = t::TreasureData {
            p0: [position.0[0], position.0[1], position.0[2] + radius + 50.0],
            v0: [0.; 3],
            lifespan: 10.0 * 24.0 * 3600.0,
            time0: (now * 1000.0) as u32,
            object_id: 0,
            treasure_id: flag,
            cluster_id: sector,
            amount: 0,
            code: t::CODE_FLAG,
            create_now: false,
        };
        self.place_treasure(si, t::Treasure::new(data, si, now));
        self.announce_treasure(si, self.treasures.mission.sectors[si].treasures.len() - 1);
    }
    fn respawn_side_artifact(&mut self, now: f64) {
        use crate::sim::treasure as t;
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
            .map(|(id, rows)| (*id, rows.as_slice()))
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
            .filter_map(|p| match &p.type_ {
                crate::data::core_parts::PartTail::Pack(pack) => Some((p.part_id, pack.amount)),
                _ => None,
            })
            .collect();
        let before = self.treasures.mission.all.len();
        self.treasures.mission.respawn_artifact(
            now,
            &mut ArtifactRandom(&mut self.random),
            &t::Tables {
                sets: &refs,
                launchers: &launchers,
                packs: &packs,
            },
        );
        for &(si, ti) in &self.treasures.mission.all[before..] {
            let wire = self.object_ids.allocate();
            self.object_ids.retain(wire);
            let data = &mut self.treasures.mission.sectors[si].treasures[ti].data;
            data.object_id = wire;
            data.cluster_id = self.ships.sectors[si].0;
        }
        self.treasure_visibility();
        let created = self.treasures.mission.all[before..].to_vec();
        for (si, ti) in created {
            self.announce_treasure(si, ti);
        }
    }
}

// Mission.RespawnArtifact uses Random.Next(max), whereas ordinary treasure
// generation uses the two-bound draw; both retain the same mission stream.
struct ArtifactRandom<'a>(&'a mut NetRandom);
impl crate::data::topology::MapRandom for ArtifactRandom<'_> {
    fn next(&mut self) -> i32 {
        self.0.next_i32()
    }
    fn next_range(&mut self, min: i32, max: i32) -> i32 {
        self.0.next_range(min, max).expect("valid treasure range")
    }
    fn next_double(&mut self) -> f64 {
        self.0.next_double()
    }
}
impl crate::sim::treasure::TreasureRandom for ArtifactRandom<'_> {
    fn next_max(&mut self, max: i32) -> i32 {
        self.0.next_max(max).expect("positive neutral-sector count")
    }
}
