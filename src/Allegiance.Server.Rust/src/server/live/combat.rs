//! Synchronous H37/H38/H39/H41 bridge. C# Server.Lifecycle.cs:994-1007,
//! Core/Model/Sector.cs:1123-1185,2383-2524; native shipIGC.cpp:479-1195,
//! 1211-1334, weaponIGC.cpp:142-348, clusterIGC.cpp:255-343.
use super::{
    sight::{Health as StaticHealth, StaticKind},
    *,
};
use crate::collision::{
    broadphase::{Body, Collider, Formation, Kind, Pass},
    contacts,
};
use std::collections::VecDeque;

struct Rounds {
    order: u64,
    updated: f64,
    fire: fire::FireSystem,
    wires: Vec<(u64, i16)>,
}
impl Rounds {
    fn release_wires(&mut self, ids: &mut crate::world::ids::WireIds) {
        self.wires.retain(|&(id, wire)| {
            if self.fire.get(id).is_some() {
                true
            } else {
                ids.release(wire);
                false
            }
        });
    }
}
pub(super) struct Sector {
    rounds: Vec<Rounds>,
    round_cursor: usize,
    pending_model: Option<(u64, Handle)>,
    predictions_adopted: bool,
    combat: crate::sim::expendable::CombatPass,
    bodies: Vec<Body<'static>>,
    formation: Formation<'static>,
    rocks: Vec<Body<'static>>,
    stations: Vec<Body<'static>>,
    contact_bodies: Vec<contacts::Body<'static>>,
    contacts: contacts::Contacts<'static>,
}
impl Sector {
    pub fn new() -> Self {
        Self {
            rounds: Vec::new(),
            round_cursor: 0,
            pending_model: None,
            predictions_adopted: false,
            combat: crate::sim::expendable::CombatPass::new(128, 256),
            bodies: Vec::with_capacity(128),
            formation: Formation::new(128),
            rocks: Vec::new(),
            stations: Vec::new(),
            contact_bodies: Vec::with_capacity(128),
            contacts: Default::default(),
        }
    }
    /// Consecutive rounds form one bulk H41 owner between model-registration
    /// boundaries. Updating before the next ship reproduces C# _models order,
    /// including a late join or cross-sector move, without copying H41 math.
    /// C# Sector.cs:1083-1092; Projectile.cs:111-136; native projectileIGC.cpp:120-143.
    pub fn begin_models(&mut self) {
        self.round_cursor = 0;
        self.pending_model = None;
        self.predictions_adopted = false;
    }
    fn flush_model_clock(&mut self, state: &mut State, mission: &stages::Mission) {
        if let Some((id, handle)) = self.pending_model.take() {
            state.synchronize_model_clock(mission, id, handle);
        }
    }
    pub fn before_model(
        &mut self,
        state: &mut State,
        mission: &stages::Mission,
        event: stages::Event,
    ) {
        self.flush_model_clock(state, mission);
        if mission.native_ship_phases && !self.predictions_adopted {
            state.adopt_predictions(mission, event.sector);
            self.predictions_adopted = true;
        }
        if let Some(actor) = state.actor(event.object) {
            let (order, id, handle) = (actor.model_order, actor.identity, actor.handle);
            self.update_rounds(state, event.time, order);
            self.pending_model = Some((id, handle));
        }
    }
    pub fn after_models(
        &mut self,
        state: &mut State,
        mission: &stages::Mission,
        event: stages::Event,
    ) {
        self.flush_model_clock(state, mission);
        state.finish_models(mission, event.sector, event.time);
        self.update_rounds(state, event.time, u64::MAX);
    }
    fn update_rounds(&mut self, state: &mut State, now: f64, before: u64) {
        while self.round_cursor < self.rounds.len() && self.rounds[self.round_cursor].order < before
        {
            state.mine_models(now, self.rounds[self.round_cursor].order);
            let batch = &mut self.rounds[self.round_cursor];
            if now > batch.updated {
                batch.fire.update(now, false, state);
                batch.updated = now;
                batch.release_wires(&mut state.object_ids);
            }
            self.round_cursor += 1;
        }
        state.mine_models(now, before);
    }
    pub fn treasure_obstacles(&self, out: &mut Vec<crate::sim::treasure::Placed>) {
        for group in &self.rounds {
            for projectile in group.fire.projectiles() {
                out.push(crate::sim::treasure::Placed {
                    position: projectile.position,
                    kind: crate::sim::treasure::Obstacle::Ordnance {
                        radius: projectile.projectile_type.radius,
                    },
                });
            }
        }
    }
    pub fn combat(&mut self, state: &mut State, now: f64, dt: f32) {
        self.bodies.clear();
        let sector = state.active_sector;
        let mut batch = 0;
        for &id in state.ships.members(sector) {
            let Some(ship) = state.ships.ship(id) else {
                continue;
            };
            let order = state
                .actors
                .iter()
                .find(|a| a.identity == id)
                .unwrap()
                .model_order;
            while batch < self.rounds.len() && self.rounds[batch].order < order {
                append_rounds(&self.rounds[batch].fire, &mut self.bodies);
                batch += 1;
            }
            let mut body = Body::new(
                id,
                Kind::Ship,
                ship.position,
                ship.equipment.kinematics.velocity,
                ship.equipment.hull.length.value(),
            );
            body.orientation = ship.equipment.kinematics.orientation;
            body.dead = ship.dead();
            body.docked = ship.station.is_some();
            body.parent = ship.parent.is_some();
            self.bodies.push(body);
        }
        while batch < self.rounds.len() {
            append_rounds(&self.rounds[batch].fire, &mut self.bodies);
            batch += 1;
        }
        self.rocks.clear();
        self.stations.clear();
        for body in state
            .static_models
            .iter()
            .filter(|s| s.sector == sector && s.live && s.kind != StaticKind::Warp)
        {
            let kind = if body.kind == StaticKind::Station {
                Kind::Station
            } else {
                Kind::Asteroid
            };
            let colliders = if body.kind == StaticKind::Station {
                &mut self.stations
            } else {
                &mut self.rocks
            };
            colliders.push(Body::new(
                body.identity,
                kind,
                body.position,
                Vector::ZERO,
                body.radius,
            ));
        }
        self.formation
            .build(Pass::Combat, &self.bodies, &self.rocks, &self.stations, 0.0);
        self.formation.set_step(Pass::Combat, dt);
        if dt > 0.0 {
            // H42 supplies the already-ported global detection/tie order. H41
            // still dispatches each real round and owns its lifetime/impacts.
            let hits = self
                .combat
                .detect(&self.formation.colliders, &[], dt)
                .expect("positive H36 chunk");
            for hit in hits {
                let (a, b) = (
                    &self.formation.colliders[hit.a],
                    &self.formation.colliders[hit.b],
                );
                let (round, target) = if a.kind == Kind::Projectile {
                    (a, b)
                } else if b.kind == Kind::Projectile {
                    (b, a)
                } else {
                    continue;
                };
                if let Some(batch) = self
                    .rounds
                    .iter_mut()
                    .find(|s| s.fire.get(round.object).is_some())
                {
                    // Exact selected round, before the synchronous H41 hit.
                    // C# Sector.cs:2472-2474 records its source part, not credit.
                    state.round_source = batch.fire.get(round.object).and_then(|p| p.launcher);
                    state.pending_hit = batch.fire.get(round.object).map(|p| (1, p.source_part, 0));
                    batch.fire.resolve_hit(
                        round.object,
                        target,
                        round.position,
                        hit.time,
                        now,
                        state,
                    );
                    state.pending_hit = None;
                    state.round_source = None;
                }
            }
        }
        for batch in &mut self.rounds {
            batch.fire.compact();
            batch.release_wires(&mut state.object_ids);
        }
        let tail = state.model_tails.iter().find(|s| s.0 == sector).unwrap().1;
        self.rounds
            .retain(|batch| batch.order == tail || batch.fire.projectiles().next().is_some());
    }
    pub fn contacts(
        &mut self,
        state: &mut State,
        start: f64,
        now: f64,
        rescue: &mut dock::Scratch,
    ) {
        let sector = state.active_sector;
        self.contact_bodies.clear();
        for &id in state.ships.members(sector) {
            let Some(s) = state
                .ships
                .ship(id)
                .filter(|s| s.flying() && s.parent.is_none())
            else {
                continue;
            };
            let mut c = Collider::new(
                id,
                Kind::Ship,
                s.position,
                s.equipment.kinematics.velocity,
                None,
                s.radius(),
                false,
            );
            c.orientation = s.equipment.kinematics.orientation;
            let mut body = contacts::Body::new(c);
            body.mass = s.equipment.mass();
            body.side = s.side;
            body.hp = collision_hp(
                s,
                state
                    .actors
                    .iter()
                    .find(|a| a.identity == id)
                    .unwrap()
                    .health
                    .max_hp,
            );
            body.lifepod = s.has(dock::LIFE_POD);
            self.contact_bodies.push(body);
        }
        for s in state
            .static_models
            .iter()
            .filter(|s| s.sector == sector && s.live && s.kind != StaticKind::Warp)
        {
            let mut body = contacts::Body::new(Collider::new(
                s.identity,
                if s.kind == StaticKind::Rock {
                    Kind::Asteroid
                } else {
                    Kind::Station
                },
                s.position,
                Vector::ZERO,
                None,
                s.radius,
                true,
            ));
            body.hp = match s.health {
                StaticHealth::Rock(h) => h.fraction * h.max_hp,
                // C# Sector.cs:3586 collision pool uses raw MaxArmor;
                // Station.ReceiveDamage independently uses EffectiveMaxArmor.
                StaticHealth::Station(h) => {
                    h.armor
                        * s.station_type
                            .and_then(|id| state.core.stations.get(id))
                            .map_or(h.max_armor, |ty| ty.max_armor_hit_points.value())
                }
                StaticHealth::None => 0.0,
            };
            self.contact_bodies.push(body);
        }
        // One RNG stream crosses weapon dispersion and contact separation. A
        // temporary move avoids borrowing State twice; no reseeding or cloning.
        let mut rng = std::mem::replace(&mut state.random, NetRandom::new(0));
        self.contacts.resolve(
            &mut self.contact_bodies,
            &[],
            start,
            now,
            contacts::Mode::Legacy,
            &mut || rng.next_double(),
            &mut ContactSite { state, rescue },
        );
        state.random = rng;
    }
    pub(super) fn registry_rounds(&self) -> impl Iterator<Item = (u64, i16)> + '_ {
        self.rounds.iter().flat_map(|r| {
            r.wires
                .iter()
                .copied()
                .filter(|(id, _)| r.fire.get(*id).is_some())
        })
    }
    pub fn projectile_count(&self) -> usize {
        self.rounds
            .iter()
            .map(|s| s.fire.projectiles().count())
            .sum()
    }
}
fn append_rounds(fire: &fire::FireSystem, out: &mut Vec<Body<'static>>) {
    for p in fire.projectiles() {
        out.push(Body::new(
            p.id,
            Kind::Projectile,
            p.position,
            p.velocity,
            p.projectile_type.radius,
        ));
    }
}
fn collision_hp(s: &dock::Ship, max_hp: f32) -> f32 {
    let shield = s
        .equipment
        .parts
        .iter()
        .find(|p| p.equipment == crate::data::core_parts::Equipment::Shield && p.mount_id == 0)
        .and_then(|p| p.shield_type)
        .map_or(0.0, |p| {
            s.equipment.shield_fraction * (p.max_strength * s.equipment.env.ga[1])
        });
    s.fraction * max_hp + shield
}
pub(super) struct Shots<'a> {
    pub launcher: u64,
    pub sector: &'a mut Sector,
    pub order: &'a mut u64,
    pub tail: &'a mut u64,
    pub next: &'a mut u64,
    pub object_ids: &'a mut crate::world::ids::WireIds,
    pub effects: &'a mut Vec<Effect>,
}
impl fire::ShotSink for Shots<'_> {
    fn spawn(&mut self, shot: fire::Shot) {
        let id = *self.next;
        *self.next = id.checked_add(1).expect("world identity exhausted");
        if self
            .sector
            .rounds
            .last()
            .is_none_or(|s| s.order != *self.tail)
        {
            let order = *self.order;
            *self.order = order
                .checked_add(1)
                .expect("model registration order exhausted");
            *self.tail = order;
            self.sector.rounds.push(Rounds {
                order,
                updated: shot.born,
                fire: fire::FireSystem::new(16, 0),
                wires: Vec::new(),
            });
        }
        let wire = self.object_ids.allocate();
        self.object_ids.retain(wire);
        self.sector
            .rounds
            .last_mut()
            .unwrap()
            .wires
            .push((id, wire));
        self.sector
            .rounds
            .last_mut()
            .unwrap()
            .fire
            .insert(fire::Projectile::from_shot(id, Some(self.launcher), shot));
        self.effects.push(Effect::Shot {
            ship: self.launcher,
            projectile: id,
            wire,
            shot,
        });
    }
}
struct DamageSite<'a> {
    ships: &'a dock::World,
    sides: &'a [SideInfo],
    pairs: &'a [(i16, i16)],
    retired: &'a BTreeMap<u64, RetiredSource>,
    experience: &'a BTreeMap<u64, f32>,
    effects: &'a mut Vec<Effect>,
    offer: Option<&'a mut Option<(i16, i16)>>,
    repair: &'a mut Option<(u64, f32)>,
}
impl fire::DamageSite for DamageSite<'_> {
    /// Mission friendly-fire gate's alliance term (`Ship.ReceiveDamage`,
    /// shipIGC.cpp:1223-1224): `AreSidesFriendly` over the live groups/pairs.
    fn allied(&self, a: Option<i16>, b: Option<i16>) -> bool {
        sides_friendly(self.sides, self.pairs, a, b)
    }

    fn repaired(&mut self, launcher: fire::Dealer, fraction: f32) {
        *self.repair = Some((launcher.id, fraction));
    }

    fn killed(
        &mut self,
        event: fire::DamageEvent,
        credit: Option<fire::Dealer>,
        _: &mut fire::Health,
        _: &mut f32,
    ) {
        // Ship.cs:5617,5629-5639: clear the buffered offer, then synchronously
        // expose the actual H41 best-damage dealer for the future host adapter.
        if let Some(offer) = &mut self.offer {
            **offer = None;
        }
        self.effects.push(Effect::Kill {
            victim: event.victim.id,
            credit,
            hit: event.hit,
            offer: self.offer.as_deref().copied().flatten(),
        });
    }

    fn dealer(&self, id: u64) -> Option<fire::Dealer> {
        dealer(self.ships, self.retired, self.experience, id)
    }
}
fn dealer(
    world: &dock::World,
    retired: &BTreeMap<u64, RetiredSource>,
    experience: &BTreeMap<u64, f32>,
    id: u64,
) -> Option<fire::Dealer> {
    let Some(s) = world.ship(id) else {
        return retired.get(&id).map(|s| {
            let mut d = s.dealer;
            d.experience = fire::experience_multiplier(experience.get(&id).copied().unwrap_or(0.0));
            d
        });
    };
    Some(fire::Dealer {
        id,
        mission: s.mission?,
        side: s.side,
        kind: fire::DealerKind::Ship,
        player: s.peer,
        experience: fire::experience_multiplier(experience.get(&id).copied().unwrap_or(0.0)),
    })
}
impl fire::StationDamageSite for DamageSite<'_> {
    /// StationDamageSite's own allied gate (stationIGC.cpp:150-170 uses the
    /// same mission rule).
    fn allied(&self, a: Option<i16>, b: Option<i16>) -> bool {
        sides_friendly(self.sides, self.pairs, a, b)
    }
}

impl State {
    /// IGC sector removal, distinct from the still-uncomposed host's H51
    /// kill/eject/loot callback. C# Sector.cs:2523,3098,3379-3380,3615,4167;
    /// native projectileIGC.cpp:230 and shipIGC.cpp:1211-1334.
    pub(super) fn retire_damage_target(&mut self, target: u64) {
        if let Some(ship) = self.ships.ship(target).filter(|s| s.dead()) {
            let actor = self.actors.iter().find(|a| a.identity == target).unwrap();
            self.retired_sources.insert(
                target,
                RetiredSource::from_ship(actor.wire_id, ship, actor.support.credit),
            );
            self.object_ids.release(actor.wire_id);
            self.ships.retire(target);
        }
    }
    /// Called at the contact, with no queued damage task. The next impact reads
    /// the changed fraction/membership before applying its own result.
    pub fn receive(&mut self, target: u64, hit: fire::Hit) -> fire::DamageResult {
        let source = self.pending_hit.take();
        let mut repair = None;
        let rules = fire::DamageRules {
            matrix: Some(&self.matrix),
            shield_down: self.core.base.constants.float_constants[5].value(),
            friendly_fire: self.friendly_fire,
            clock: Some(self.damage_clock),
        };
        let result = if let Some(index) = self.actors.iter().position(|a| a.identity == target) {
            let Some(ship) = self.ships.ship(target) else {
                return fire::DamageResult::None;
            };
            if ship.dead() {
                return fire::DamageResult::None;
            }
            let victim = fire::Victim {
                id: target,
                mission: self.key.incarnation,
                side: ship.side,
            };
            let mut shield = ship.equipment.shield_fraction;
            let actor = &mut self.actors[index];
            let health = &mut actor.health;
            health.fraction = ship.fraction;
            // A round registered before a late ship may hit before its first
            // parts phase. C# ReceiveDamage queries the ready shield live.
            health.shield = super::ships::ready_shield(&self.core, &ship.equipment);
            let result = health.receive(
                &mut shield,
                victim,
                hit,
                rules,
                &mut DamageSite {
                    ships: &self.ships,
                    sides: &self.sides,
                    pairs: &self.allied_pairs,
                    retired: &self.retired_sources,
                    experience: &self.experience,
                    effects: &mut self.effects,
                    offer: Some(&mut actor.treasure.pending_offer),
                    repair: &mut repair,
                },
            );
            let ship = self.ships.ship_mut(target).unwrap();
            ship.fraction = health.fraction;
            ship.equipment.shield_fraction = shield;
            if result == fire::DamageResult::Killed {
                let (kind, source, weapon_kind) =
                    source.unwrap_or((if hit.damage_type & 0x1f == 0 { 5 } else { 0 }, -1, 0));
                actor.killing_hit = super::death::HitSource {
                    kind,
                    source,
                    weapon_kind,
                    damage_type: hit.damage_type,
                    time: hit.time,
                };
            }
            result
        } else if let Some(index) = self
            .static_models
            .iter()
            .position(|s| s.identity == target && s.live)
        {
            let s = &mut self.static_models[index];
            let victim = fire::Victim {
                id: target,
                mission: self.key.incarnation,
                side: s.side,
            };
            let result = match &mut s.health {
                StaticHealth::Rock(h) => h.receive(hit, rules),
                StaticHealth::Station(h) => h.receive(
                    victim,
                    hit,
                    rules,
                    &mut DamageSite {
                        ships: &self.ships,
                        sides: &self.sides,
                        pairs: &self.allied_pairs,
                        retired: &self.retired_sources,
                        experience: &self.experience,
                        effects: &mut self.effects,
                        offer: None,
                        repair: &mut repair,
                    },
                ),
                StaticHealth::None => fire::DamageResult::None,
            };
            if result == fire::DamageResult::Killed {
                s.live = false;
                self.object_ids.release(s.wire_id);
            }
            if let StaticHealth::Rock(h) = s.health
                && let Some(rock) = self.jobs.rock_mut(target)
            {
                rock.fraction = h.fraction;
                rock.live = s.live;
            }
            if let StaticHealth::Station(h) = s.health
                && let Some(station) = self.ships.stations.iter_mut().find(|s| s.id == target)
            {
                station.shield = h.shield;
                station.dead = !s.live;
            }
            result
        } else {
            fire::DamageResult::None
        };
        if result == fire::DamageResult::Killed {
            // Server.Combat.cs:1830-1833: the host kill callback rolls the
            // root-ship loot block before any later death path clears it. The
            // host's own death/eject/scoring path stays RS-H69F's.
            self.kill_drops(target, hit.time);
        }
        if let Some((source, fraction)) = repair {
            // H41 has already clipped restoration and applied the P299 bonus.
            // No later callback occurs in its repair branch before returning.
            if let Some(actor) = self.actors.iter_mut().find(|a| a.identity == source) {
                actor.support.credit.add(fraction);
            } else if let Some(source) = self.retired_sources.get_mut(&source) {
                source.repair.add(fraction);
            }
        }
        self.effects.push(Effect::Damage {
            target,
            result,
            hit,
        });
        if result == fire::DamageResult::Killed && self.ships.ship(target).is_some() {
            self.host_death(target);
        }
        result
    }
}
impl fire::CombatSite for State {
    fn terminate_target(&mut self, target: u64) {
        self.retire_damage_target(target);
    }
    fn dealer(&self, id: u64) -> Option<fire::Dealer> {
        dealer(&self.ships, &self.retired_sources, &self.experience, id)
    }
    fn live(&self, target: u64) -> bool {
        self.live(target)
    }
    fn receive(&mut self, target: u64, hit: fire::Hit) -> fire::DamageResult {
        self.receive(target, hit)
    }
    fn damage_guns(&self, launcher: Option<u64>) -> f32 {
        launcher
            .and_then(|id| dealer(&self.ships, &self.retired_sources, &self.experience, id))
            .and_then(|s| s.side)
            .and_then(|id| self.economy.side(id))
            .map_or(1.0, |s| s.ga[21])
    }
    fn victim_damaged(&mut self, attacker: u64, victim: u64, amount: f32) {
        self.effects.push(Effect::VictimDamaged {
            attacker,
            victim,
            amount,
        });
    }
    fn collision_radius(&self, id: u64, frozen: f32) -> f32 {
        self.ships.ship(id).map_or(frozen, |s| s.radius())
    }
    fn projectile_hit(
        &mut self,
        impact: fire::Impact,
        normal: Vector,
        radius: f32,
        absorbed: bool,
    ) {
        self.effects.push(Effect::HullHit {
            source: self.round_source,
            impact,
            normal,
            radius,
            absorbed,
        });
    }
    fn impact(&mut self, e: fire::Impact) {
        self.effects.push(Effect::Impact(e));
    }
    fn explosion(&mut self, e: fire::Explosion) {
        self.effects.push(Effect::Explosion(e));
        // Keep H41's recipient and pending buffers warm across explosions.
        // A nested invocation borrows independent scratch, as the owner requires.
        let mut blast = self.blast.take().unwrap_or_default();
        let previous = self.blast_source.replace(e.source_part);
        blast.resolve(e, self);
        self.blast_source = previous;
        self.blast = Some(blast);
    }
}
impl fire::ExplosionSite for State {
    fn current_launcher(&self, supplied: Option<fire::Dealer>) -> Option<fire::Dealer> {
        supplied.and_then(|d| {
            if d.kind == fire::DealerKind::Ship {
                dealer(&self.ships, &self.retired_sources, &self.experience, d.id).or(Some(d))
            } else {
                Some(d)
            }
        })
    }
    fn snapshot(
        &mut self,
        targets: &mut Vec<fire::ExplosionTarget>,
        mines: &mut Vec<fire::ExplosionTarget>,
    ) {
        for &id in self.ships.members(self.active_sector) {
            if let Some(s) = self
                .ships
                .ship(id)
                .filter(|s| s.flying() && s.parent.is_none())
            {
                targets.push(fire::ExplosionTarget {
                    id,
                    position: s.position,
                    velocity: s.equipment.kinematics.velocity,
                    radius: s.radius(),
                    state_time: s.equipment.last_update,
                });
            }
        }
        for mine in self
            .mines
            .iter()
            .filter(|m| m.value.live && m.value.sector == self.active_sector)
        {
            mines.push(fire::ExplosionTarget {
                id: mine.identity,
                position: mine.value.position,
                velocity: Vector::ZERO,
                radius: mine.value.kind.mine_radius,
                state_time: mine.value.last_update,
            });
        }
        // Sector.cs:4127-4141 appends stations before asteroids, including a
        // station built after the imported rocks. H41 owns the shared 500 cap.
        for kind in [StaticKind::Station, StaticKind::Rock] {
            for s in self
                .static_models
                .iter()
                .filter(|s| s.live && s.sector == self.active_sector && s.kind == kind)
            {
                targets.push(fire::ExplosionTarget {
                    id: s.identity,
                    position: s.position,
                    velocity: Vector::ZERO,
                    radius: s.radius,
                    state_time: self.ships.mission_time,
                });
            }
        }
    }
    fn live(&self, id: u64) -> bool {
        self.live(id)
    }
    fn damage(&mut self, id: u64, hit: fire::Hit, _: &mut VecDeque<fire::Explosion>) {
        self.pending_hit = self.blast_source.map(|part| (4, part, 1));
        self.receive(id, hit);
        self.retire_damage_target(id);
    }
    fn reduce_mine(&mut self, id: u64, amount: f32) {
        self.reduce_mine(id, amount);
    }
}
struct ContactSite<'a> {
    state: &'a mut State,
    rescue: &'a mut dock::Scratch,
}
impl contacts::Sink for ContactSite<'_> {
    fn before(&mut self, entry: contacts::Entry, _: f64, bodies: &mut [contacts::Body<'_>]) {
        for body in &mut *bodies {
            body.excluded = false;
            body.live = self.state.live(body.collider.object);
            if let Some(ship) = self.state.ships.ship(body.collider.object) {
                body.live &= ship.flying() && ship.parent.is_none();
                body.hp = collision_hp(
                    ship,
                    self.state
                        .actors
                        .iter()
                        .find(|a| a.identity == ship.id)
                        .unwrap()
                        .health
                        .max_hp,
                );
            }
        }
        let (a, b) = (
            bodies[entry.a].collider.object,
            bodies[entry.b].collider.object,
        );
        if self.state.ships.ship(a).is_some() && self.state.ships.ship(b).is_some() {
            if self.state.contact_rescue(a, b, self.rescue) {
                bodies[entry.a].excluded = true;
            }
        } else {
            let (ship, station) = if self.state.ships.ship(a).is_some() {
                (a, b)
            } else {
                (b, a)
            };
            // C# Sector.IsDockOrBoardCandidate, Sector.cs:3677-3693;
            // own-side and side-less ships reach their dock/rescue pass.
            if let (Some(s), Some(st)) = (
                self.state.ships.ship(ship),
                self.state.ships.station(station),
            ) && (s.side.is_none()
                || s.side == Some(st.side)
                || (s.has(dock::BOARD) && st.shield < self.state.ships.downed_shield))
            {
                bodies[entry.a].excluded = true;
            }
        }
    }
    fn separated(&mut self, event: contacts::Event, bodies: &mut [contacts::Body<'_>]) {
        // Legacy C# performs Separate (including its RNG) before the ordered
        // mining/building exclusions. Sector.cs:2951-3041; shipIGC.cpp:871-893.
        let pair = if self.state.ships.ship(event.a).is_some() {
            (event.a, event.b)
        } else {
            (event.b, event.a)
        };
        let (ship, rock) = pair;
        if !self.state.jobs.rocks.iter().any(|r| r.id == rock && r.live) {
            return;
        }
        let excluded = self.state.jobs.job(ship).is_some_and(|j| {
            j.mining == Some(rock)
                || j.mining_target == Some(rock)
                || j.builder_target == Some(rock)
                || (j.building
                    && self
                        .state
                        .jobs
                        .effects
                        .iter()
                        .any(|e| e.builder == ship && e.rock == rock && !e.terminated))
        });
        let mut site = super::economy::JobSite {
            core: &self.state.core,
            actors: &self.state.actors,
            models: &mut self.state.static_models,
            visibility: &mut self.state.visibility,
            economy: &mut self.state.economy,
            effects: &mut self.state.effects,
            next_station_wire: &mut self.state.next_station_wire,
            object_ids: &mut self.state.object_ids,
        };
        self.state
            .jobs
            .builder_contact(&mut self.state.ships, ship, rock, event.time, &mut site);
        if excluded {
            for body in bodies.iter_mut().filter(|b| b.collider.object == ship) {
                body.excluded = true;
            }
        }
    }
    fn event(&mut self, event: contacts::Event) {
        if event.kind == contacts::KindOfEvent::Resolved {
            for (id, p, v) in [
                (event.a, event.position_a, event.velocity_a),
                (event.b, event.position_b, event.velocity_b),
            ] {
                if let Some(ship) = self.state.ships.ship_mut(id) {
                    ship.position = p;
                    ship.equipment.kinematics.velocity = v;
                }
            }
        }
        self.state.effects.push(Effect::Contact(event));
    }
    fn damage(&mut self, event: contacts::Event, bodies: &mut [contacts::Body<'_>]) -> bool {
        let (id, source, amount, p1, p2) = if event.amount_a != 0.0 {
            (
                event.a,
                event.b,
                event.amount_a,
                event.position_a,
                event.position_b,
            )
        } else {
            (
                event.b,
                event.a,
                event.amount_b,
                event.position_b,
                event.position_a,
            )
        };
        let hit = fire::Hit {
            damage_type: fire::COLLISION_DAMAGE,
            amount,
            time: event.time,
            position1: p1,
            position2: p2,
            // C# Sector.cs:3365-3369 passes the other SHIP. Rocks/stations
            // have no dealer here and pass NULL (:3089,3597-3601).
            launcher: dealer(
                &self.state.ships,
                &self.state.retired_sources,
                &self.state.experience,
                source,
            ),
        };
        let result = self.state.receive(id, hit);
        if result == fire::DamageResult::Killed {
            self.state.retire_damage_target(id);
            for body in bodies.iter_mut().filter(|b| b.collider.object == id) {
                body.live = false;
            }
        }
        result == fire::DamageResult::Killed
    }
}
