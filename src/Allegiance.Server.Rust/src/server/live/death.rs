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
#[derive(Clone)]
pub struct Host {
    pub peers: Vec<Peer>,
    pub scores: BTreeMap<u32, loss::Score>,
    pub sides: BTreeMap<i16, loss::SideCounters>,
    pub packets: Vec<(u32, Vec<u8>)>,
    pub loot: Vec<(u64, u16)>,
    pub lives: i16,
    pub secured: BTreeMap<u32, (i32, i32)>,
    pub side_names: BTreeMap<i16, Vec<u8>>,
    server_random: NetRandom,
    /// The named death failures this host recovered from (RS-F10): each one is
    /// logged loudly and the match keeps running.
    pub failures: Vec<String>,
    /// The test-only injected-failure seam (RS-F10 item 2): the next death
    /// fails with a named error before any rule runs, so the panic-safe host
    /// can be proven without corrupting a real world.
    fail_next_death: bool,
}
impl Host {
    /// Server._rand survives AssembleMission; per-match scores and peers do
    /// not (Lifecycle.cs:78; Lobby.cs:713-800,4300-4305). The retained stream
    /// was seeded from the configured mission at boot.
    pub fn successor(&self) -> Self {
        Self::with_random(self.server_random.clone(), self.lives)
    }
    #[cfg(test)]
    pub(crate) fn server_draw_for_test(&mut self) -> i32 {
        self.server_random.next_i32()
    }
    pub fn new(seed: i32, lives: i16) -> Self {
        Self::with_random(NetRandom::new(seed), lives)
    }
    fn with_random(server_random: NetRandom, lives: i16) -> Self {
        Self {
            peers: Vec::new(),
            scores: BTreeMap::new(),
            sides: BTreeMap::new(),
            packets: Vec::new(),
            loot: Vec::new(),
            lives,
            secured: BTreeMap::new(),
            side_names: BTreeMap::new(),
            server_random,
            failures: Vec::new(),
            fail_next_death: false,
        }
    }
    /// Test-only seam (the C# oracle's `TestSeedPeers`/`TestPublicationCapture`
    /// shape): make the next handled death fail with a named error.
    pub fn fail_next_death(&mut self, fail: bool) {
        self.fail_next_death = fail;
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
    ) -> Result<(), loss::LossError> {
        if self.fail_next_death {
            self.fail_next_death = false;
            return Err(loss::LossError {
                what: "injected death failure",
                detail: "test-only seam (Host::fail_next_death)".into(),
            });
        }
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
                out.parts.push((part.part_id, part.amount));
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
        let outcome = owner.kill_ship(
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
        // A failed death applies nothing (its own effects are dropped) and the
        // host keeps the match running: the next death is handled as if this
        // one never happened.
        outcome?;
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
                eject_random.next_max(5).map_err(|_| loss::LossError {
                    what: "death: H51 loot draw bound is invalid",
                    detail: "Next(5)".into(),
                })?;
            }
            let Some(hull) = state.core.base.hulls.get(owner.ships[target].hull).cloned() else {
                return Err(loss::LossError {
                    what: "death: eject hull is not in the core catalog",
                    detail: format!("hull {}", owner.ships[target].hull),
                });
            };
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
            if !state
                .ships
                .eject(victim, hit.position1, look, &mut eject_random, &mut site)
            {
                return Err(loss::LossError {
                    what: "death: H43 eject refused the pod conversion",
                    detail: "dock::World::eject returned false".into(),
                });
            }
            eject = site.eject;
        }
        for message in owner.messages().iter().flatten() {
            let mut bytes = message.bytes[..message.len].to_vec();
            if let Some((position, velocity, forward)) = eject {
                let frame =
                    crate::wire::frame::Frame::unpack(&bytes).map_err(|_| loss::LossError {
                        what: "death: captured H51 frame does not unpack",
                        detail: format!("conn {}", message.conn),
                    })?;
                if let Some(raw) = frame
                    .messages()
                    .next()
                    .filter(|m| crate::wire::frame::Header::read(m).is_some_and(|h| h.fmid == 77))
                {
                    let mut notice =
                        crate::wire::messages_070_112::Eject::decode(raw).map_err(|_| {
                            loss::LossError {
                                what: "death: captured EJECT does not decode",
                                detail: format!("conn {}", message.conn),
                            }
                        })?;
                    notice.body.position = position.0;
                    notice.body.velocity = velocity.0;
                    notice.body.forward = forward.0;
                    let mut msg = [0u8; 48];
                    let n = notice.encode(&mut msg).map_err(|_| loss::LossError {
                        what: "death: H43 EJECT re-encode failed",
                        detail: format!("conn {}", message.conn),
                    })?;
                    bytes.resize(n + 4, 0);
                    crate::wire::frame::pack_into(&[&msg[..n]], &mut bytes).map_err(|_| {
                        loss::LossError {
                            what: "death: H43 eject frame does not fit",
                            detail: format!("conn {}", message.conn),
                        }
                    })?;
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
                let Some(hull) = state.core.base.hulls.get(next.hull) else {
                    return Err(loss::LossError {
                        what: "death: next hull is not in the core catalog",
                        detail: format!("ship {id} hull {}", next.hull),
                    });
                };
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
                let Some(actor) = state.actors.iter_mut().find(|a| a.identity == id) else {
                    return Err(loss::LossError {
                        what: "death: dead ship has no actor record",
                        detail: format!("ship {id}"),
                    });
                };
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
        Ok(())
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
    /// The synchronous lethal callback into the H51 host rules.
    ///
    /// RS-F10: the host is restored on every exit path — a named failure or a
    /// panic while handling ONE death is logged loudly and the match keeps
    /// running, so later deaths still emit their KILL_SHIP/eject exactly as
    /// the C# server does. (The old `take()`-then-panic path left `host` as
    /// `None`, silently skipping every later death for the rest of the match.)
    pub(super) fn host_death(&mut self, victim: u64) {
        let Some(host) = self.host.take() else {
            return;
        };
        // The recovery copy: a panic drops the closure's host value, and the
        // pre-death host (scores, cookies, RNG stream) must survive it.
        let backup = host.clone();
        let outcome = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            self.apply_death(host, victim)
        }));
        let (mut host, error) = match outcome {
            Ok(pair) => pair,
            Err(payload) => {
                let reason = panic_text(payload);
                eprintln!(
                    "[H51 death] ship {victim} panicked: {reason}; host restored, later deaths continue"
                );
                let mut host = backup;
                host.failures
                    .push(format!("death of ship {victim} panicked: {reason}"));
                (host, None)
            }
        };
        if let Some(error) = error {
            host.failures
                .push(format!("death of ship {victim}: {error}"));
            eprintln!("[H51 death] ship {victim}: {error}; host restored, later deaths continue");
        }
        self.host = Some(host);
        self.record_victory(super::victory::Trigger::Kill);
    }

    /// One death's host work, single-exit: the host value is always returned so
    /// the caller can restore it (no `take()` across fallible code without a
    /// recovery path).
    fn apply_death(&mut self, mut host: Host, victim: u64) -> (Host, Option<loss::LossError>) {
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
            if let Err(error) = host.kill(self, victim, credit, hit) {
                // The failed death's own packets are dropped: the next death's
                // output is exactly what the C# server would emit.
                host.packets.truncate(first);
                host.loot.truncate(first.min(host.loot.len()));
                return (host, Some(error));
            }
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
        (host, None)
    }
}

/// The panic payload as text (a string panic keeps its message; anything else
/// is named by type, since `Any::type_id` is the stable identifier here).
fn panic_text(payload: Box<dyn std::any::Any + Send>) -> String {
    if let Some(text) = payload.downcast_ref::<&str>() {
        (*text).to_owned()
    } else if let Some(text) = payload.downcast_ref::<String>() {
        text.clone()
    } else {
        "non-string panic payload".to_owned()
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::data::catalog::{MissionMap, StaticCore};
    use crate::data::file_map::BootOptions;
    use crate::data::igc::File;
    use crate::server::live::LiveWorld;
    use crate::tick::Owner;
    use std::path::PathBuf;
    use std::sync::Arc;

    fn fixture() -> PathBuf {
        std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process/live")
    }

    /// RS-F10 item 2: a failure in ONE death must not disable later deaths. The
    /// test-only seam fails the first handled death (a named, logged error);
    /// the second death in the same match still emits its KILL_SHIP and its
    /// EJECT, exactly as the C# server does.
    #[test]
    fn one_failed_death_does_not_disable_later_deaths() {
        let dir = fixture();
        let core = Arc::new(
            StaticCore::load(
                &File::parse(&std::fs::read(dir.join("core.igc")).unwrap(), false).unwrap(),
            )
            .unwrap(),
        );
        let map = MissionMap::load(
            &File::parse(&std::fs::read(dir.join("map.igc")).unwrap(), false).unwrap(),
        )
        .unwrap();
        let options = BootOptions {
            teams: 2,
            civ_ids: vec![0, 1],
            side_names: vec![Some("Gold".into()), Some("Blue".into())],
            spawn_count: 0,
            initial_population: false,
            replace_stations: false,
            civ_seed: 123,
            ..Default::default()
        };
        let boot = crate::data::population::boot(&core, &map, &options).unwrap();
        let mut owner = Owner::new(20);
        let key = owner.bring_up(boot);
        let mut world = LiveWorld::from_boot(
            key,
            &owner.world(key).unwrap().boot,
            Arc::clone(&core),
            0.0,
            NetRandom::new(123),
        )
        .unwrap();
        world.set_server_ship_allocator(0, &[]);
        let sector = map.clusters[0].cluster_id;
        let hull = core.base.hulls.rows()[0].hull_id;
        let ga = core.civilizations.get(0).map(|c| &c.gas_base_attributes);
        let victim = world
            .insert_ship(900, hull, Some(0), sector, Vector::default(), 0.0, ga)
            .unwrap();
        let killer = world
            .insert_ship(
                901,
                hull,
                Some(1),
                sector,
                Vector::default(),
                0.0,
                core.civilizations.get(1).map(|c| &c.gas_base_attributes),
            )
            .unwrap();
        world.state.host = Some(Host::new(123, 32767));
        let host = world.state.host.as_mut().unwrap();
        host.bind(700, victim, 0);
        host.bind(701, killer, 0);
        let identity_to_wire = |world: &LiveWorld, id: u64| world.state.wire_for_identity(id);
        let victim_wire = identity_to_wire(&world, victim).unwrap();
        let dealer = fire::Dealer {
            id: killer,
            mission: key.incarnation,
            side: Some(1),
            kind: fire::DealerKind::Ship,
            player: true,
            experience: 0.0,
        };
        let hit = fire::Hit {
            damage_type: 0,
            amount: 500.0,
            time: 1.0,
            position1: Vector::default(),
            position2: Vector::default(),
            launcher: Some(dealer),
        };
        let kill = |victim: u64| Effect::Kill {
            victim,
            credit: Some(dealer),
            hit,
            offer: None,
        };
        // 1. The injected failure: the death is skipped, logged and recovered.
        world.state.effects.push(kill(victim));
        world.state.host.as_mut().unwrap().fail_next_death(true);
        world.state.host_death(victim);
        let host = world
            .state
            .host
            .as_ref()
            .expect("host restored after failure");
        assert!(
            host.failures
                .iter()
                .any(|f| f.contains("injected death failure")),
            "the failure must be logged loudly: {:?}",
            host.failures
        );
        assert!(host.packets.is_empty(), "the failed death emitted nothing");
        // 2. The next death in the same match still runs the real rules.
        world.state.effects.push(kill(victim));
        world.state.host_death(victim);
        let host = world.state.host.as_ref().expect("host present");
        let mut fmids = Vec::new();
        for (_, bytes) in &host.packets {
            let frame = crate::wire::frame::Frame::unpack(bytes).expect("captured frame");
            for message in frame.messages() {
                if let Some(header) = crate::wire::frame::Header::read(message) {
                    fmids.push(header.fmid);
                }
            }
        }
        assert!(
            fmids.contains(&105),
            "the second death must emit KILL_SHIP (ship {victim_wire}): {fmids:?}"
        );
        assert!(
            fmids.contains(&77),
            "the second death must emit EJECT: {fmids:?}"
        );
    }
}
