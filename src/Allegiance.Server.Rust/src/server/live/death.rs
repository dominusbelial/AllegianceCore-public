//! Synchronous H41 lethal callback -> H51 host rules -> canonical H43 state.
//! C# Lifecycle.cs:946; Combat.cs:1788-2185,2656-2768;
//! native FedSrv.CPP:11637-12085. H51 owns scores, eject/death choices and bytes.
//! H47 drop-world publication remains a separate adapter family.
use super::*;
use crate::rules::loss::{self, Loss, LossConfig};

/// A projectile retains its launcher object after model-list retirement. This
/// is reference metadata, not a second registered entity. Ship.cs:1132-1144,
/// 9004-9008; Combat.cs:1804-1811; native shipIGC.cpp:1211-1334.
#[derive(Clone, Copy)]
pub(super) struct Retired {
    hull: i16,
    sector: Option<i16>,
    station: Option<u64>,
    position: Vector,
    velocity: Vector,
    parent: Option<u64>,
    pilot: u8,
}
impl Retired {
    pub fn from_ship(ship: &dock::Ship) -> Self {
        Self {
            hull: ship.equipment.hull.hull_id,
            sector: ship.sector,
            station: ship.station,
            position: ship.position,
            velocity: ship.equipment.kinematics.velocity,
            parent: ship.parent,
            pilot: ship.pilot_type,
        }
    }
}
/// Ship.PendingHit is consumed by ReceiveDamage, and its lethal value survives
/// pod conversion (Core/Sim/Ship.cs:5485-5486,5524,5633-5640; port telemetry).
#[derive(Clone, Copy, Debug, Default)]
pub struct HitSource {
    pub kind: u8,
    pub damage_type: u8,
    pub time: f64,
    pub source: i16,
    pub weapon_kind: u8,
}
#[derive(Clone, Copy)]
pub struct Peer {
    pub id: u32,
    pub entity: u64,
    pub cookie: u8,
}
pub struct Host {
    pub peers: Vec<Peer>,
    pub scores: BTreeMap<u32, loss::Score>,
    pub sides: BTreeMap<i16, loss::SideCounters>,
    pub packets: Vec<(u32, Vec<u8>)>,
    pub loot: Vec<(u64, u16)>,
    pub lives: i16,
    pub side_names: BTreeMap<i16, Vec<u8>>,
    server_random: NetRandom,
}
impl Host {
    pub fn new(seed: i32, lives: i16) -> Self {
        Self {
            peers: Vec::new(),
            scores: BTreeMap::new(),
            sides: BTreeMap::new(),
            packets: Vec::new(),
            loot: Vec::new(),
            lives,
            side_names: BTreeMap::new(),
            server_random: NetRandom::new(seed),
        }
    }
    pub fn bind(&mut self, peer: u32, entity: u64, cookie: u8) {
        if let Some(p) = self.peers.iter_mut().find(|p| p.id == peer) {
            p.entity = entity;
            p.cookie = cookie;
        } else {
            self.peers.push(Peer {
                id: peer,
                entity,
                cookie,
            });
        }
    }
    pub(super) fn flag_station(&mut self, count: usize) -> usize {
        self.server_random
            .next_max(count as i32)
            .expect("nonempty pedestal candidates") as usize
    }
    pub fn unbind(&mut self, peer: u32) {
        self.peers.retain(|p| p.id != peer);
    }
    fn kill(
        &mut self,
        state: &mut State,
        victim: u64,
        credit: Option<fire::Dealer>,
        hit: fire::Hit,
    ) {
        let mut cfg = LossConfig::empty();
        cfg.lives = self.lives;
        cfg.rating_add = state.core.base.constants.float_constants[28].value();
        cfg.rating_divide = state.core.base.constants.float_constants[29].value();
        for side in &state.sides {
            let out = &mut cfg.sides[cfg.side_count];
            out.id = side.id;
            if let Some(name) = self.side_names.get(&side.id) {
                let n = name.len().min(out.name.len());
                out.name[..n].copy_from_slice(&name[..n]);
                out.name_len = n as u8;
            }
            out.lifepod_hull = state
                .civilizations
                .iter()
                .find(|(id, _)| *id == side.id)
                .and_then(|(_, c)| state.core.civilizations.get(*c))
                .map_or(-1, |c| c.lifepod);
            out.ga_ship_max_armor = state.economy.side(side.id).map_or(1., |s| s.ga[8]);
            cfg.side_count += 1;
        }
        for hull in state.core.base.hulls.rows() {
            let out = &mut cfg.hulls[cfg.hull_count];
            out.id = hull.hull_id;
            out.lifepod = hull.habm_capabilities.0 & 4 != 0;
            out.fighter = hull.habm_capabilities.0 & 0x80 != 0;
            out.carrier = hull.habm_capabilities.0 & 0x400 != 0;
            out.miner = hull.habm_capabilities.0 & 0x4000 != 0;
            out.builder = hull.habm_capabilities.0 & i16::MIN != 0;
            out.length = hull.length.value();
            out.hit_points = hull.hit_points.value();
            out.defense_type = hull.defense_type;
            cfg.hull_count += 1;
        }
        // Preserve sector registration order for H51's elimination sweeps.
        let mut identities = Vec::new();
        for (sector, members) in &state.ships.sectors {
            cfg.sectors[cfg.sector_count] = *sector;
            cfg.sector_count += 1;
            identities.extend(
                members
                    .iter()
                    .copied()
                    .filter(|id| state.ships.ship(*id).is_some()),
            );
        }
        for actor in &state.actors {
            if state.ships.ship(actor.identity).is_some() && !identities.contains(&actor.identity) {
                identities.push(actor.identity);
            }
        }
        assert!(
            identities.len() <= loss::MAX_SHIPS,
            "fixture H51 ship capacity checked at admission"
        );
        assert!(
            self.peers.len() <= loss::MAX_PEERS,
            "fixture H51 peer capacity checked at admission"
        );
        for &identity in &identities {
            let ship = state.ships.ship(identity).unwrap();
            let actor = state
                .actors
                .iter()
                .find(|a| a.identity == identity)
                .unwrap();
            let out = &mut cfg.ships[cfg.ship_count];
            out.id = actor.wire_id;
            out.side = ship.side.unwrap_or(-1);
            out.hull = ship.equipment.hull.hull_id;
            out.sector = ship.sector.unwrap_or(-1);
            out.station = ship
                .station
                .and_then(|id| {
                    state
                        .static_models
                        .iter()
                        .find(|s| s.identity == id)
                        .map(|s| s.wire_id)
                })
                .unwrap_or(-1);
            [out.x, out.y, out.z] = ship.position.0;
            [out.vx, out.vy, out.vz] = ship.equipment.kinematics.velocity.0;
            out.owner = self
                .peers
                .iter()
                .position(|p| p.entity == identity)
                .map_or(-1, |i| i as i16);
            out.child = ship.parent.is_some();
            out.parent = ship
                .parent
                .and_then(|id| state.wire_for_identity(id))
                .unwrap_or(-1);
            out.pilot_npc = ship.pilot_type < 10;
            out.ammo = ship.equipment.ammo;
            out.fuel = ship.equipment.fuel;
            for part in &ship.equipment.parts {
                assert!(
                    out.part_count < loss::MAX_PARTS,
                    "fixture H51 part capacity"
                );
                out.parts[out.part_count] = (part.part_id, part.amount);
                out.part_count += 1;
            }
            cfg.ship_count += 1;
        }
        // Include only referenced retired launchers/dealers. Their sector
        // pointer may survive Terminate, while Sector.Models no longer owns
        // them. Build absent model membership, then restore reference facts.
        let mut needed: Vec<_> = self.peers.iter().map(|p| p.entity).collect();
        if let Some(dealer) = credit.filter(|d| d.kind == fire::DealerKind::Ship) {
            needed.push(dealer.id);
        }
        for actor in &state.actors {
            for bucket in actor.health.track.buckets() {
                if !needed.contains(&bucket.dealer) {
                    needed.push(bucket.dealer);
                }
            }
        }
        let mut retired_sectors = Vec::new();
        for identity in needed {
            if identities.contains(&identity) {
                continue;
            }
            let Some(source) = state.retired_sources.get(&identity) else {
                continue;
            };
            assert!(
                cfg.ship_count < loss::MAX_SHIPS,
                "fixture H51 referenced-source capacity"
            );
            let fact = &source.host;
            let out = &mut cfg.ships[cfg.ship_count];
            out.id = source.wire;
            out.side = source.dealer.side.unwrap_or(-1);
            out.hull = fact.hull;
            out.sector = -1;
            out.station = fact
                .station
                .and_then(|id| {
                    state
                        .static_models
                        .iter()
                        .find(|m| m.identity == id)
                        .map(|m| m.wire_id)
                })
                .unwrap_or(-1);
            [out.x, out.y, out.z] = fact.position.0;
            [out.vx, out.vy, out.vz] = fact.velocity.0;
            out.owner = self
                .peers
                .iter()
                .position(|p| p.entity == identity)
                .map_or(-1, |i| i as i16);
            out.child = fact.parent.is_some();
            out.parent = fact
                .parent
                .and_then(|id| state.wire_for_identity(id))
                .unwrap_or(-1);
            out.pilot_npc = fact.pilot < 10;
            retired_sectors.push((cfg.ship_count, fact.sector.unwrap_or(-1)));
            identities.push(identity);
            cfg.ship_count += 1;
        }
        for peer in &self.peers {
            let Some(index) = identities.iter().position(|id| *id == peer.entity) else {
                continue;
            };
            let out = &mut cfg.peers[cfg.peer_count];
            out.conn = peer.id;
            out.ship = index as i16;
            out.side = cfg.ships[index].side;
            out.cookie = peer.cookie;
            out.deaths = self.scores.get(&peer.id).map_or(0, |s| s.deaths);
            cfg.peer_count += 1;
        }
        for model in state
            .static_models
            .iter()
            .filter(|s| s.kind == sight::StaticKind::Station && s.live)
        {
            let out = &mut cfg.stations[cfg.station_count];
            out.id = model.wire_id;
            out.side = model.side.unwrap_or(-1);
            out.cluster = model.sector;
            out.type_id = model.station_type.unwrap_or(-1);
            [out.x, out.y, out.z] = model.position.0;
            let ty = state.core.stations.get(out.type_id).unwrap();
            out.restart = ty.sabm_capabilities.0 & 0x20 != 0;
            out.rescue = ty.sabm_capabilities.0 & 0x2000 != 0;
            out.has_mission = true;
            cfg.station_count += 1;
        }
        let mut owner = Loss::new(cfg);
        for (i, sector) in retired_sectors {
            owner.cfg.ships[i].sector = sector;
            owner.ships[i].sector = sector;
        }
        for (i, id) in identities.iter().enumerate() {
            owner.ships[i].experience = state.experience.get(id).copied().unwrap_or(0.0);
        }
        for (pi, peer) in owner.cfg.peers[..owner.cfg.peer_count].iter().enumerate() {
            if let Some(score) = self.scores.get(&peer.conn) {
                owner.scores[pi] = *score;
            }
        }
        for (si, side) in owner.cfg.sides[..owner.cfg.side_count].iter().enumerate() {
            if let Some(counters) = self.sides.get(&side.id) {
                owner.sides[si] = *counters;
            }
        }
        for (i, &id) in identities.iter().enumerate() {
            let Some(actor) = state.actors.iter().find(|a| a.identity == id) else {
                continue;
            };
            for bucket in actor.health.track.buckets() {
                if let Some(dealer) = identities.iter().position(|id| *id == bucket.dealer) {
                    let count = owner.ships[i].track_count;
                    owner.ships[i].track[count] = (dealer, bucket.total);
                    owner.ships[i].track_count += 1;
                }
            }
        }
        let target = identities.iter().position(|id| *id == victim).unwrap();
        let launcher = credit.map_or(loss::Launcher::None, |d| {
            if d.kind == fire::DealerKind::Ship {
                identities
                    .iter()
                    .position(|id| *id == d.id)
                    .map_or(loss::Launcher::None, loss::Launcher::Ship)
            } else {
                state
                    .static_models
                    .iter()
                    .find(|s| s.identity == d.id)
                    .and_then(|m| owner.station_index(m.wire_id))
                    .map_or(loss::Launcher::None, loss::Launcher::Station)
            }
        });
        let mut eject_random = self.server_random.clone();
        {
            let (mission, server) = owner.randoms_mut();
            std::mem::swap(mission, &mut state.random);
            std::mem::swap(server, &mut self.server_random);
        }
        owner.kill_ship(
            target,
            launcher,
            hit.amount,
            (hit.position1.0[0], hit.position1.0[1], hit.position1.0[2]),
            (hit.position2.0[0], hit.position2.0[1], hit.position2.0[2]),
        );
        {
            let (mission, server) = owner.randoms_mut();
            std::mem::swap(mission, &mut state.random);
            std::mem::swap(server, &mut self.server_random);
        }
        for (i, peer) in owner.cfg.peers[..owner.cfg.peer_count].iter().enumerate() {
            self.scores.insert(peer.conn, owner.scores[i]);
            if let Some(p) = self.peers.iter_mut().find(|p| p.id == peer.conn) {
                p.cookie = owner.cookies[i];
            }
        }
        for (i, side) in owner.cfg.sides[..owner.cfg.side_count].iter().enumerate() {
            self.sides.insert(side.id, owner.sides[i]);
        }
        // H51 chooses and scores the branch; H43 owns the actual ship transform.
        // Its Vector division matches C# Vector3's reciprocal multiply. H51's
        // isolated tuple projection uses component division and is not reused.
        let mut eject = None;
        if owner.ships[target].ejected {
            for _ in 0..owner.server_draws {
                eject_random.next_max(5).expect("H51 loot draw");
            }
            let hull = state
                .core
                .base
                .hulls
                .get(owner.ships[target].hull)
                .unwrap()
                .clone();
            let look = match launcher {
                loss::Launcher::Ship(i) => (owner.cfg.ships[i].sector
                    == owner.cfg.ships[target].sector)
                    .then_some(Vector([
                        owner.cfg.ships[i].x,
                        owner.cfg.ships[i].y,
                        owner.cfg.ships[i].z,
                    ])),
                loss::Launcher::Station(i) => Some(Vector([
                    owner.cfg.stations[i].x,
                    owner.cfg.stations[i].y,
                    owner.cfg.stations[i].z,
                ])),
                loss::Launcher::None => Some(hit.position2),
            };
            state.ships.mission_time = hit.time;
            let mut site = EjectSite {
                hull: &hull,
                eject: None,
            };
            assert!(
                state
                    .ships
                    .eject(victim, hit.position1, look, &mut eject_random, &mut site)
            );
            eject = site.eject;
        }
        for message in owner.messages()[..owner.msg_count()].iter().flatten() {
            let mut bytes = message.bytes[..message.len].to_vec();
            if let Some((position, velocity, forward)) = eject {
                let frame = crate::wire::frame::Frame::unpack(&bytes).expect("H51 frame");
                if let Some(raw) = frame
                    .messages()
                    .next()
                    .filter(|m| crate::wire::frame::Header::read(m).is_some_and(|h| h.fmid == 77))
                {
                    let mut notice =
                        crate::wire::messages_070_112::Eject::decode(raw).expect("H51 EJECT");
                    notice.body.position = position.0;
                    notice.body.velocity = velocity.0;
                    notice.body.forward = forward.0;
                    let mut msg = [0u8; 48];
                    let n = notice.encode(&mut msg).expect("H43 EJECT");
                    bytes.resize(n + 4, 0);
                    crate::wire::frame::pack_into(&[&msg[..n]], &mut bytes)
                        .expect("H43 eject frame");
                }
            }
            self.packets.push((message.conn, bytes));
        }
        for (i, &id) in identities.iter().enumerate() {
            let next = &owner.ships[i];
            state.experience.insert(id, next.experience);
            if owner.loot_counts()[i] > 0 {
                self.loot.push((id, owner.loot_counts()[i]));
            }
            let Some(ship) = state.ships.ship_mut(id) else {
                continue;
            };
            if id != victim
                && !next.dead
                && !next.ejected
                && !next.pod_at_station
                && owner.loot_counts()[i] == 0
            {
                continue;
            }
            ship.fraction = next.fraction;
            if id == victim || next.dead {
                ship.clear_loadout();
                ship.equipment.ammo = 0;
                ship.equipment.fuel = 0.;
                ship.equipment.energy = 0.;
                let hull = state.core.base.hulls.get(next.hull).unwrap();
                ship.change_hull(hull, hit.time);
                if !next.ejected {
                    ship.position = Vector([next.x, next.y, next.z]);
                    ship.equipment.kinematics.velocity = Vector([next.vx, next.vy, next.vz]);
                }
                let station = state
                    .static_models
                    .iter()
                    .find(|s| s.kind == sight::StaticKind::Station && s.wire_id == next.station)
                    .map(|s| s.identity);
                ship.set_station(station, hit.time);
                let actor = state.actors.iter_mut().find(|a| a.identity == id).unwrap();
                actor.health.fraction = next.fraction;
                actor.health.max_hp = hull.hit_points.value();
                actor.health.defense = hull.defense_type;
                actor.health.shield = None;
                actor.treasure.pending_offer = None;
                actor.treasure.flag = None;
            }
            if next.sector < 0 {
                ship.sector = None;
                for (_, members) in &mut state.ships.sectors {
                    members.retain(|member| *member != id);
                }
            } else if ship.sector != Some(next.sector) {
                state.ships.move_to(id, next.sector, &mut NoSite);
            }
        }
    }
}
struct EjectSite<'a> {
    hull: &'a crate::data::core_parts::Hull,
    eject: Option<(Vector, Vector, Vector)>,
}
impl dock::Site for EjectSite<'_> {
    fn lifepod(&self, _side: Option<i16>) -> Option<&crate::data::core_parts::Hull> {
        Some(self.hull)
    }
    fn event(&mut self, _world: &mut dock::World, event: dock::Event) {
        if let dock::Event::Eject {
            position,
            velocity,
            forward,
            ..
        } = event
        {
            self.eject = Some((position, velocity, forward));
        }
    }
}
struct NoSite;
impl dock::Site for NoSite {}
impl State {
    /// Native shipIGC.cpp:361-363, C# Ship.cs:9660-9691: direct kill event
    /// before flight; equality does not expire and a dock cancels the timer.
    pub(super) fn oxygen_death(&mut self, e: stages::Event) {
        let Some(actor) = self.actors.iter_mut().find(|a| a.wire_id == e.object) else {
            return;
        };
        let Some(ship) = self.ships.ship(actor.identity) else {
            return;
        };
        let identity = actor.identity;
        actor.killing_hit = HitSource {
            kind: 7,
            damage_type: 0,
            time: e.time,
            source: -1,
            weapon_kind: 0,
        };
        self.effects.push(Effect::Kill {
            victim: identity,
            credit: None,
            hit: fire::Hit {
                damage_type: 0,
                amount: 1.,
                time: e.time,
                position1: ship.position,
                position2: Vector::ZERO,
                launcher: None,
            },
            offer: actor.treasure.pending_offer,
        });
        self.host_death(identity);
    }
    pub(super) fn host_death(&mut self, victim: u64) {
        let Some(mut host) = self.host.take() else {
            return;
        };
        let event = self.effects.iter().rev().find_map(|e| {
            if let Effect::Kill {
                victim: id,
                credit,
                hit,
                ..
            } = e
            {
                (*id == victim).then_some((*credit, *hit))
            } else {
                None
            }
        });
        if let Some((credit, hit)) = event {
            let first = host.packets.len();
            host.kill(self, victim, credit, hit);
            let dead: Vec<_> = self
                .actors
                .iter()
                .filter(|a| self.ships.ship(a.identity).is_some_and(|s| s.dead()))
                .map(|a| a.identity)
                .collect();
            for id in dead {
                self.retire_damage_target(id);
            }
            self.effects
                .extend((first..host.packets.len()).map(|index| Effect::HostPacket { index }));
        }
        self.host = Some(host);
    }
}
