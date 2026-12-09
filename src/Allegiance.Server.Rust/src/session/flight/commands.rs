//! Dispatch-only gates; H40/H43/H44/H45 and the synchronous owner site perform
//! equipment, membership, transit and job effects. Native FedSrv.CPP citations
//! below identify every original branch; the policy ledger records C# changes.
use super::*;
use crate::sim::orders::slots;
impl FlightSession {
    pub(super) fn board(
        &mut self,
        i: usize,
        parent: i16,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let a = &self.actors[i];
        let id = a.ship;
        let s = w.ship(id).unwrap();
        if s.mission.is_none() || !w.started {
            return Outcome::NotStarted;
        }
        if a.ghost {
            return Outcome::Ignored;
        }
        // FedSrv.CPP:6393-6409, same-side lookup; NA leaves the current parent.
        let target = if parent == -1 {
            s.parent
        } else {
            self.same_side(w, id, parent)
                .filter(|&j| !self.actors[j].ghost)
                .map(|j| self.actors[j].ship)
        };
        let success = target.is_some_and(|target| {
            if parent == -1 {
                w.leave(id, target, site)
            } else {
                w.board(id, target, self.now, site)
            }
        });
        if success {
            site.refresh_status(w, id);
            Outcome::Accepted
        } else {
            let msg = d::BoardNack {
                sid_requested_parent: parent,
            };
            let mut b = [0u8; 6];
            msg.encode(&mut b).unwrap();
            self.send(self.actors[i].peer.unwrap(), &b, site);
            Outcome::Refused
        }
    }
    pub(super) fn promote(
        &mut self,
        i: usize,
        mount: i8,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let a = &self.actors[i];
        let s = w.ship(a.ship).unwrap();
        if s.mission.is_none() || !w.started {
            return Outcome::NotStarted;
        }
        if a.ghost {
            return Outcome::Ignored;
        }
        let parent = a.ship;
        let mission = s.mission;
        let child = s
            .children
            .iter()
            .find(|&&c| w.ship(c).is_some_and(|s| s.turret == Some(mount as i16)))
            .copied();
        let Some(child) = child else {
            return Outcome::Ignored;
        };
        if !w.promote(child, false, site) {
            return Outcome::Refused;
        }
        let Some(wire_id) = self
            .actors
            .iter()
            .find(|a| a.ship == child)
            .map(|a| a.wire_id)
        else {
            return Outcome::Refused;
        };
        let source = w.ship(parent).unwrap();
        let sector = source.sector;
        let side = source.side;
        let flying = source.station.is_none();
        let mut b = [0u8; 6];
        d::Promote {
            ship_id_promoted: wire_id,
        }
        .encode(&mut b)
        .unwrap();
        for a in &self.actors {
            if let Some(peer) = a.peer
                && let Some(s) = w.ship(a.ship)
                && if flying && sector.is_some() {
                    s.sector == sector
                } else {
                    s.mission == mission && s.side == side
                }
            {
                self.send(peer, &b, site);
            }
        }
        site.promoted(w, parent, child);
        Outcome::Accepted
    }
    pub(super) fn view(
        &mut self,
        i: usize,
        u: b::ViewClusterRequest,
        w: &dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let a = &mut self.actors[i];
        let s = w.ship(a.ship).unwrap();
        if s.station.is_none() {
            // P612 admin free-camera adaptation.
            if a.spectator_admin {
                a.viewed_sector = Some(u.cluster_id);
                return Outcome::Accepted;
            }
            return Outcome::Ignored;
        }
        if s.mission.is_none() || u.cluster_id == -1 {
            return Outcome::Ignored;
        }
        let target = if u.ot_target != -1 && site.sector_exists(u.cluster_id) {
            site.view_target(w, a.ship, u.ot_target, u.oid_target)
                .filter(|t| t.sector == u.cluster_id && t.seen)
        } else {
            None
        };
        let msg = d::ViewCluster {
            position: target.map_or([0.0; 3], |t| t.position.0),
            cluster_id: u.cluster_id,
            b_use_position: target.is_some(),
        };
        if self.local_training && site.sector_exists(u.cluster_id) {
            a.viewed_sector = Some(u.cluster_id);
        }
        let mut b = [0u8; 19];
        msg.encode(&mut b).unwrap();
        self.send(self.actors[i].peer.unwrap(), &b, site);
        Outcome::Accepted
    }
    pub(super) fn reload(
        &mut self,
        i: usize,
        u: c::Reload<'_>,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Result<Outcome, SchemaError> {
        let id = self.actors[i].ship;
        let s = w.ship(id).unwrap();
        if s.mission.is_none() || !w.started {
            return Ok(Outcome::NotStarted);
        }
        if !s.flying() || s.side.is_none_or(|s| s < 0) {
            return Ok(Outcome::NotFlying);
        }
        if s.parent.is_some() {
            self.trap(
                i,
                Trap::boot(
                    "pfsPlayer->GetIGCShip()->GetParentShip() == NULL",
                    "FedSrv.CPP:6509",
                ),
                site,
            );
            return Ok(Outcome::Boarded);
        }
        if s.equipment.parts.is_empty() {
            return Ok(Outcome::Ignored);
        }
        let count = u.entries().count();
        if count == 0 || count > 5 {
            self.trap(
                i,
                Trap::boot("(nReloads > 0) && (nReloads <= 5)", "FedSrv.CPP:6523"),
                site,
            );
            return Ok(Outcome::Refused);
        }
        let sector = s.sector;
        for entry in u.entries() {
            if !w
                .ship_mut(id)
                .unwrap()
                .equipment
                .apply_reload_entry(entry.mount, entry.amount_transfered)
            {
                self.trap(i, Trap::boot("!bBoot", "FedSrv.CPP:6647"), site);
                return Ok(Outcome::Refused);
            }
        }
        // Canonical re-encoding preserves entry padding as C# decode/encode does.
        let mut entries = [0u8; 20];
        for (j, entry) in u.entries().enumerate() {
            entry.encode(&mut entries[j * 4..j * 4 + 4])?;
        }
        let relay = c::Reload {
            body: c::ReloadBody {
                ship_id: self.actors[i].wire_id,
                entries: Some(std::borrow::Cow::Borrowed(&entries[..count * 4])),
            },
        };
        let mut b = [0u8; 30];
        let n = relay.encode(&mut b)?;
        self.sector_send(w, sector, &b[..n], site);
        Ok(Outcome::Accepted)
    }
    pub(super) fn wing(
        &mut self,
        i: usize,
        u: b::SetWingId,
        w: &dock::World,
        site: &mut impl Site,
    ) -> Result<Outcome, SchemaError> {
        let a = &self.actors[i];
        let s = w.ship(a.ship).unwrap();
        if s.mission.is_none() {
            return Ok(Outcome::Ignored);
        }
        if u.wing_id >= 10 {
            self.trap(
                i,
                Trap::boot("pfmSW->wingID < c_widMax", "FedSrv.CPP:5324"),
                site,
            );
            return Ok(Outcome::Refused);
        }
        let j = if u.ship_id == a.wire_id {
            Some(i)
        } else if a.leader {
            self.same_side(w, a.ship, u.ship_id)
        } else {
            None
        };
        let Some(j) = j else {
            return Ok(Outcome::Refused);
        };
        if !site.charge_relay(a.peer.unwrap()) {
            return Ok(Outcome::Refused);
        }
        let relay = b::SetWingId {
            ship_id: self.actors[j].wire_id,
            wing_id: u.wing_id,
            b_commanded: j != i,
        };
        let mut msg = [0u8; 10];
        relay.encode(&mut msg)?;
        for a in &self.actors {
            if let Some(peer) = a.peer
                && w.ship(a.ship)
                    .is_some_and(|t| t.mission == s.mission && t.side == s.side)
            {
                self.send(peer, &msg, site);
            }
        }
        self.actors[j].wing = u.wing_id;
        Ok(Outcome::Accepted)
    }
    pub(super) fn fire(
        &mut self,
        i: usize,
        lock: Option<f32>,
        et: i16,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let id = self.actors[i].ship;
        let s = w.ship(id).unwrap();
        if s.station.is_some() || s.sector.is_none() {
            return Outcome::NotFlying;
        }
        if s.mission.is_none() || !w.started {
            return Outcome::NotStarted;
        }
        if s.parent.is_some() {
            self.trap(
                i,
                Trap::boot(
                    if lock.is_some() {
                        "dm.pLauncher->GetParentShip() == NULL"
                    } else {
                        "pShip->GetParentShip() == NULL"
                    },
                    if lock.is_some() {
                        "FedSrv.CPP:5418"
                    } else {
                        "FedSrv.CPP:5625"
                    },
                ),
                site,
            );
            return Outcome::Boarded;
        }
        let equipment = if lock.is_some() { 2 } else { et };
        let Some(part) = s
            .equipment
            .parts
            .iter()
            .find(|p| p.equipment as i16 == equipment && p.mount_id == 0)
        else {
            return Outcome::Ignored;
        };
        if part.amount <= 0 {
            self.trap(
                i,
                Trap::boot(
                    if lock.is_some() {
                        "pmagazine->GetAmount() > 0"
                    } else {
                        "pdispenser->GetAmount() > 0"
                    },
                    if lock.is_some() {
                        "FedSrv.CPP:5423"
                    } else {
                        "FedSrv.CPP:5630"
                    },
                ),
                site,
            );
            return Outcome::Refused;
        }
        // H42 owns launcher subtype readiness, tracked-lock bounding, draws,
        // creation and ordered emission callbacks; never trust request IDs/time.
        if if let Some(lock) = lock {
            site.fire_missile(w, id, lock)
        } else {
            site.fire_expendable(w, id, et)
        } {
            Outcome::Accepted
        } else {
            Outcome::Refused
        }
    }
    pub(super) fn order(
        &mut self,
        i: usize,
        u: b::OrderChange,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let sender = self.actors[i].ship;
        let s = w.ship(sender).unwrap();
        if s.mission.is_none() || !w.started {
            return Outcome::NotStarted;
        }
        let j = self.same_side(w, sender, u.ship_id).unwrap_or(i);
        let target = self.actors[j].ship;
        // C# P590 pickup branch precedes NPC dispatch (native shipIGC.h:1661-1678).
        if u.command_id as i16 == slots::PICKUP {
            return self.pickup(i, j, w, site);
        }
        if self.actors[j].orders.npc {
            return self.npc_order(i, j, u, w, site);
        }
        if s.side.is_none_or(|s| s < 0) {
            return Outcome::Ignored;
        }
        if j == i && u.command as usize == slots::QUEUED {
            let leader_wing = self.actors[i].orders.commands[slots::QUEUED]
                .target
                .and_then(|r| self.actors.iter().find(|a| a.ship == r.handle))
                .map(|a| a.wing);
            let actor = &mut self.actors[i];
            let joining = actor.orders.commands[slots::QUEUED].id == slots::JOIN
                && u.command_id as i16 == slots::JOIN
                && leader_wing.is_some();
            let changed = actor.queued.respond(
                &mut actor.orders,
                u.command_id as i16,
                leader_wing.map(|w| w as u8),
            );
            if changed {
                if joining {
                    actor.wing = leader_wing.unwrap();
                }
                let peer = actor.peer.unwrap();
                self.queued_update(peer, orders::Command::default(), (-1, -1), -1, site);
            }
            return if changed {
                Outcome::Accepted
            } else {
                Outcome::Ignored
            };
        }
        // C# H-25 player slot ownership. Current/accepted never mutate a peer.
        if j != i {
            return Outcome::Refused;
        }
        if !matches!(u.command as usize, slots::ACCEPTED | slots::CURRENT) {
            return Outcome::Ignored;
        }
        if u.command_id as i16 == slots::BUILD {
            return if site.build_order(w, sender, target, u) {
                Outcome::Accepted
            } else {
                Outcome::Refused
            };
        }
        let reference = if u.object_id == -1 {
            None
        } else {
            site.command_target(w, s.mission, u.object_type, u.object_id)
        };
        let command = orders::Command {
            target: reference,
            id: u.command_id as i16,
        };
        let mut bridge = CommandSite { site, ship: target };
        self.actors[i]
            .orders
            .set(u.command as usize, command, &mut bridge);
        Outcome::Accepted
    }
    /// Same H45 player queue transition used by relayed chat/mission orders.
    /// The wire extension is owner-only (C# P424, WinTrek.cpp:10713-10727).
    pub fn queue_command(
        &mut self,
        peer: u32,
        command: orders::Command,
        wire: (i16, i16),
        sender: i16,
        site: &mut impl Site,
    ) -> bool {
        let Some(i) = self.peer_index(peer) else {
            return false;
        };
        let a = &mut self.actors[i];
        let changed = a.queued.queue(&mut a.orders, command, wire, self.now, true);
        if changed {
            self.queued_update(peer, command, wire, sender, site);
        }
        changed
    }
    pub fn expire_queued(&mut self, site: &mut impl Site) {
        for i in 0..self.actors.len() {
            let a = &mut self.actors[i];
            if a.queued.expire(&mut a.orders, self.now)
                && let Some(peer) = a.peer
            {
                self.queued_update(peer, orders::Command::default(), (-1, -1), -1, site);
            }
        }
    }
    pub(super) fn queued_update(
        &self,
        peer: u32,
        command: orders::Command,
        wire: (i16, i16),
        sender: i16,
        site: &mut impl Site,
    ) {
        let (kind, id) = command
            .target
            .map_or(wire, |r| (r.kind.object_type(), r.wire_id));
        let u = crate::wire::extensions::QueuedCommandUpdate {
            command_id: command.id,
            target_type: kind,
            target_id: id,
            sender_id: sender,
        };
        let mut bytes = [0u8; 12];
        u.encode(&mut bytes).unwrap();
        self.send(peer, &bytes, site);
    }
    pub(super) fn suicide(
        &mut self,
        i: usize,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let a = &self.actors[i];
        let s = w.ship(a.ship).unwrap();
        if s.mission.is_none() || !w.started {
            return Outcome::NotStarted;
        }
        if s.sector.is_none() || s.station.is_some() {
            return Outcome::NotFlying;
        }
        if s.parent.is_none() && !a.spectator_admin {
            return Outcome::Ignored;
        }
        if site.suicide(w, a.ship) {
            Outcome::Accepted
        } else {
            Outcome::Refused
        }
    }
    /// Native FedSrv.CPP:7743-7808; C# mission scoping/debounce policy.
    pub(super) fn ping_data(
        &mut self,
        peer: u32,
        w: &dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let mission = self
            .actor(peer)
            .and_then(|a| w.ship(a.ship))
            .and_then(|s| s.mission);
        let entry = self.ping_queries.binary_search_by_key(&peer, |p| p.0);
        let full = entry.is_err() || self.now - self.ping_queries[entry.unwrap()].1 > 5.0;
        if full {
            match entry {
                Ok(i) => self.ping_queries[i].1 = self.now,
                Err(i) => self.ping_queries.insert(i, (peer, self.now)),
            };
        }
        self.reply_scratch.clear();
        if full {
            for a in &self.actors {
                if a.peer.is_none()
                    || w.ship(a.ship)
                        .is_none_or(|s| mission.is_some() && s.mission != mission)
                {
                    continue;
                }
                let n = self.reply_scratch.len();
                self.reply_scratch.resize(n + 10, 0);
                d::PingData {
                    ship_id: a.wire_id,
                    ping: 0,
                    loss: 0,
                }
                .encode(&mut self.reply_scratch[n..])
                .unwrap();
            }
        }
        // FedPacket.Pack refuses more than 256 messages; the C# catch leaves
        // the successful-query timestamp spent and sends no partial roster.
        if self.reply_scratch.len() / 10 >= 256 {
            return Outcome::Refused;
        }
        let n = self.reply_scratch.len();
        self.reply_scratch.resize(n + 10, 0);
        d::PingData {
            ship_id: -1,
            ping: 1,
            loss: 0,
        }
        .encode(&mut self.reply_scratch[n..])
        .unwrap();
        let crc = frame::crc(&self.reply_scratch);
        self.reply_scratch.extend_from_slice(&crc.to_le_bytes());
        site.send(peer, &self.reply_scratch);
        Outcome::Accepted
    }
    pub(super) fn sector_send(
        &self,
        w: &dock::World,
        sector: Option<i16>,
        msg: &[u8],
        site: &mut impl Site,
    ) {
        for a in &self.actors {
            if let Some(peer) = a.peer
                && w.ship(a.ship).is_some_and(|s| s.sector == sector)
            {
                self.send(peer, msg, site);
            }
        }
    }
}
struct CommandSite<'a, S: Site> {
    site: &'a mut S,
    ship: u64,
}
impl<S: Site> slots::Site for CommandSite<'_, S> {
    fn changed(&mut self, _: &mut orders::Slots, slot: usize, command: orders::Command) {
        self.site.command_changed(self.ship, slot, command);
    }
    fn consumer(&mut self, _: &mut orders::Slots, target: slots::Reference, add: bool) {
        self.site.buoy_consumer(target, add);
    }
}
