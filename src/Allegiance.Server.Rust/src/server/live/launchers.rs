//! RS-H42B synchronous armament adapters. Ship.cs:9764-9781 and
//! Ship.Equipment.cs:84-204 place admission/creation; H42 owns the laws.
//! Native magazineigc.cpp:85-178, dispenserigc.cpp:84-123,
//! FedSrv/FedSrv.CPP:5416-5510,5646-5780. IDs use the shared H24 allocator.
use super::*;
use crate::{
    data::core_parts::Equipment,
    sim::{expendable as ex, launcher},
};

pub struct Model {
    pub wire: i16,
    pub identity: u64,
    pub order: u64,
    pub sector: i16,
    pub side: Option<i16>,
    pub launcher: Option<u64>,
    pub visibility: usize,
    pub value: ex::Body,
}
impl Model {
    pub fn position(&self) -> Vector {
        match self.value {
            ex::Body::Missile(m) => m.position,
            ex::Body::Probe(p) => p.position,
            ex::Body::Chaff(c) => c.position,
            ex::Body::Mine(m) => m.position,
        }
    }
    pub fn clock(&self) -> f64 {
        match self.value {
            ex::Body::Missile(m) => m.last_update,
            ex::Body::Probe(p) => p.last_update,
            ex::Body::Chaff(c) => c.last_update,
            ex::Body::Mine(m) => m.last_update,
        }
    }
    fn mark_dead(&mut self) {
        match &mut self.value {
            ex::Body::Missile(m) => m.live = false,
            ex::Body::Probe(p) => p.live = false,
            ex::Body::Chaff(c) => c.live = false,
            ex::Body::Mine(m) => m.live = false,
        }
    }
}
impl LiveWorld {
    /// Wire IDs resolve once into generation-safe identities; a later recycled
    /// wire ID never redirects an existing missile's target or launcher.
    pub fn set_launcher_target(&mut self, ship: i16, kind: u8, target: Option<i16>) -> bool {
        let Some(source) = self.state.actor(ship).map(|a| a.identity) else {
            return false;
        };
        let target = match target {
            None => None,
            Some(wire) => {
                let id = if kind == 0 {
                    self.state.actor(wire).map(|a| a.identity)
                } else {
                    self.state
                        .static_models
                        .iter()
                        .find(|s| {
                            s.wire_id == wire
                                && s.live
                                && match s.kind {
                                    sight::StaticKind::Station => kind == 1,
                                    sight::StaticKind::Rock => kind == 5,
                                    sight::StaticKind::Warp => kind == 7,
                                }
                        })
                        .map(|s| s.identity)
                }
                .or_else(|| {
                    self.state
                        .armament
                        .iter()
                        .find(|m| m.wire == wire && m.value.live())
                        .map(|m| m.identity)
                });
                let Some(id) = id else { return false };
                Some(id)
            }
        };
        if let Some(id) = target {
            self.state.weapon_targets.insert(source, id);
        } else {
            self.state.weapon_targets.remove(&source);
        }
        true
    }
    pub fn fire_missile(
        &mut self,
        ship: i16,
        now: f64,
        client: bool,
        requested: Option<f32>,
    ) -> bool {
        let Some(id) = self.state.actor(ship).map(|a| a.identity) else {
            return false;
        };
        self.state.launch_missile(
            id,
            now,
            client,
            requested,
            self.transit.flight(id).is_some_and(|f| f.ripcord.is_some()),
        )
    }
    pub fn fire_dispenser(&mut self, ship: i16, et: Equipment, now: f64) -> bool {
        let Some(id) = self.state.actor(ship).map(|a| a.identity) else {
            return false;
        };
        self.state.deploy(
            id,
            et,
            now,
            self.transit.flight(id).is_some_and(|f| f.ripcord.is_some()),
        )
    }
}
impl State {
    fn eligible_launcher(&self, id: u64) -> bool {
        self.ships.ship(id).is_some_and(|s| {
            s.flying() && !s.dead() && s.parent.is_none() && s.side.is_some_and(|s| s >= 0)
        })
    }
    pub(super) fn armament_phase(&mut self, e: stages::Event, ripcord: bool) {
        let Some(id) = self.actor(e.object).map(|a| a.identity) else {
            return;
        };
        if !self.eligible_launcher(id) {
            return;
        }
        match e.stage {
            "dispensers" => {
                for et in [Equipment::ChaffLauncher, Equipment::Dispenser] {
                    let eq = &self.ships.ship(id).unwrap().equipment;
                    if let Some(i) = eq
                        .parts
                        .iter()
                        .position(|p| p.equipment == et && p.mount_id == 0)
                        && eq.dispenser_ready(i, e.time, ripcord)
                    {
                        self.deploy(id, et, e.time, ripcord);
                    }
                }
            }
            "missileLock" => self.mounted_lock(id, e.delta as f32, ripcord),
            "missileFire" if self.ships.ship(id).unwrap().equipment.state_m & 0x10000 != 0 => {
                self.launch_missile(id, e.time, false, None, ripcord);
            }
            _ => {}
        }
    }
    fn missile_target(&self, id: u64, target: u64, kind: ex::MissileType) -> Option<ex::Target> {
        let ship = self.ships.ship(id)?;
        let target = self.armament_target(target, ship.side)?;
        (target.present
            && Some(target.sector) == ship.sector
            && target.visible
            && !target.docked
            && !ex::Site::allied(self, ship.side, target.side)
            && if kind.base.abilities & 6 != 0 {
                target.kind == ex::TargetKind::Warp
            } else {
                target.damageable && target.kind != ex::TargetKind::Missile
            })
        .then_some(target)
    }
    fn ensure_target_visibility(&mut self, id: u64) {
        let Some(s) = self.ships.ship(id) else { return };
        let Some(side) = s.side else { return };
        let Some(sector) = s.sector else { return };
        let Some(target) = self.weapon_targets.get(&id).copied() else {
            return;
        };
        let visibility = self
            .actors
            .iter()
            .find(|a| a.identity == target)
            .map(|a| a.visibility)
            .or_else(|| {
                self.static_models
                    .iter()
                    .find(|a| a.identity == target)
                    .map(|a| a.visibility)
            })
            .or_else(|| {
                self.armament
                    .iter()
                    .find(|a| a.identity == target)
                    .map(|a| a.visibility)
            });
        if visibility.is_some_and(|v| !self.visibility[v].has_state(side)) {
            let mut scratch = std::mem::take(&mut self.launcher_sight);
            self.resolve_visibility(sector, &mut scratch);
            self.launcher_sight = scratch;
        }
    }
    fn mounted_lock(&mut self, id: u64, dt: f32, ripcord: bool) {
        let ship = self.ships.ship(id).unwrap();
        let eq = &ship.equipment;
        let Some(p) = eq.parts.iter().find(|p| {
            p.equipment == Equipment::Magazine && p.mount_id == 0 && p.launcher_type.is_some()
        }) else {
            return;
        };
        let Some(row) = self.core.missiles.get(p.launcher_type.unwrap().expendable) else {
            return;
        };
        if p.amount <= 0
            || p.mounted_fraction < 1.0
            || p.time_loaded >= eq.last_update + f64::from(dt)
        {
            self.ships.ship_mut(id).unwrap().equipment.missile_lock = 0.0;
            return;
        }
        if eq.state_m & 0x10000 != 0 {
            return;
        }
        let kind = ex::MissileType::from(row);
        self.ensure_target_visibility(id);
        let ship = self.ships.ship(id).unwrap();
        let source = self.armament_target(id, ship.side).unwrap();
        let target = self
            .weapon_targets
            .get(&id)
            .and_then(|t| self.missile_target(id, *t, kind));
        let mut lock = ship.equipment.missile_lock;
        ex::update_lock(
            &mut lock,
            kind,
            source,
            ship.equipment.kinematics.orientation,
            target,
            ripcord,
            f64::from(dt),
            self,
        );
        self.ships.ship_mut(id).unwrap().equipment.missile_lock = lock;
    }
    fn launch_missile(
        &mut self,
        id: u64,
        now: f64,
        client: bool,
        requested: Option<f32>,
        ripcord: bool,
    ) -> bool {
        if !self.eligible_launcher(id) || ripcord {
            return false;
        }
        let ship = self.ships.ship(id).unwrap();
        let Some(index) = ship.equipment.parts.iter().position(|p| {
            p.equipment == Equipment::Magazine && p.mount_id == 0 && p.launcher_type.is_some()
        }) else {
            return false;
        };
        let p = &ship.equipment.parts[index];
        let Some(row) = self.core.missiles.get(p.launcher_type.unwrap().expendable) else {
            return false;
        };
        let kind = ex::MissileType::from(row);
        if p.amount <= 0 || (!client && (p.mounted_fraction < 1.0 || p.time_loaded >= now)) {
            return false;
        }
        self.ensure_target_visibility(id);
        let target = self.weapon_targets.get(&id).copied();
        let target = if target.is_some_and(|t| self.missile_target(id, t, kind).is_none()) {
            self.ships.ship_mut(id).unwrap().equipment.missile_lock = 0.0;
            if kind.max_lock != 0.0 {
                return false;
            }
            None
        } else {
            target
        };
        let ship = self.ships.ship_mut(id).unwrap();
        let eq = &mut ship.equipment;
        let p = &mut eq.parts[index];
        let part = p.part_id;
        let Some((lock, dud)) = ex::prepare_launch(
            kind,
            p.amount,
            p.mounted_fraction,
            &mut p.time_loaded,
            &mut eq.missile_lock,
            now,
            client,
            requested,
        ) else {
            return false;
        };
        let sector = ship.sector.unwrap();
        let side = ship.side;
        let forward = eq.kinematics.orientation.forward();
        let position = ship.position + eq.kinematics.velocity * (now - eq.last_update) as f32;
        let velocity = forward * kind.initial_speed + eq.kinematics.velocity;
        let identity = self.allocate_identity();
        let value = ex::Missile::new(
            kind,
            ex::Launch {
                id: identity,
                sector,
                launcher: Some(id),
                target,
                position,
                velocity,
                forward,
                now,
                lock_fraction: lock,
                dud,
            },
            self,
        );
        self.register_armament(identity, sector, side, Some(id), ex::Body::Missile(value));
        self.ships
            .ship_mut(id)
            .unwrap()
            .equipment
            .spend_launcher(part, Equipment::Magazine);
        true
    }
    fn register_armament(
        &mut self,
        identity: u64,
        sector: i16,
        side: Option<i16>,
        launcher: Option<u64>,
        value: ex::Body,
    ) -> i16 {
        let wire = self.object_ids.allocate();
        self.object_ids.retain(wire);
        let order = self.allocate_model_order();
        self.model_tails
            .iter_mut()
            .find(|s| s.0 == sector)
            .unwrap()
            .1 = order;
        let visibility = if let Some(slot) = self.armament_visibility_free.pop() {
            self.visibility[slot] = SideVisibility::new(matches!(value, ex::Body::Probe(_)));
            slot
        } else {
            let slot = self.visibility.len();
            self.visibility
                .push(SideVisibility::new(matches!(value, ex::Body::Probe(_))));
            slot
        };
        self.armament.push(Model {
            wire,
            identity,
            sector,
            side,
            launcher,
            order,
            visibility,
            value,
        });
        wire
    }
    fn deploy(&mut self, id: u64, et: Equipment, now: f64, ripcord: bool) -> bool {
        if !self.eligible_launcher(id) {
            return false;
        }
        let ship = self.ships.ship_mut(id).unwrap();
        let eq = &mut ship.equipment;
        let Some(index) = eq
            .parts
            .iter()
            .position(|p| p.equipment == et && p.mount_id == 0)
        else {
            return false;
        };
        let Some(kind) = eq.prepare_dispenser(index, now, ripcord) else {
            return false;
        };
        let part = eq.parts[index].part_id;
        let source = ex::Target::ship(
            id,
            ship.side,
            ship.sector.unwrap(),
            ship.position,
            eq.kinematics.velocity,
            ship.radius(),
        );
        let sector = source.sector;
        let side = source.side;
        let orientation = ship.equipment.kinematics.orientation;
        let clock = ship.equipment.last_update;
        let length = ship.equipment.hull.length.value();
        let hull_id = ship.equipment.hull.hull_id;
        let position = |radius: f32| {
            source.position
                + if source.velocity.length_squared() < 1.0 {
                    orientation.backward()
                } else {
                    crate::sim::fire::normalize(source.velocity) * -1.0
                } * (radius + 0.5 * length + 5.0)
        };
        let identity = self.allocate_identity();
        match kind.kind {
            launcher::Kind::Chaff => {
                let Some(row) = self.core.chaff.get(kind.expendable) else {
                    return false;
                };
                // CVH emission is resolved by H20; the fallback still gets +up*5.
                let chaff = ex::Chaff::from_ship(
                    identity,
                    ex::ChaffType::from(row),
                    source,
                    orientation,
                    now,
                    Some(
                        self.launcher_geometry
                            .chaff
                            .get(&hull_id)
                            .copied()
                            .unwrap_or(Vector::ZERO),
                    ),
                );
                self.register_armament(identity, sector, side, Some(id), ex::Body::Chaff(chaff));
                for i in 0..self.armament.len() {
                    if self.armament[i].sector != sector {
                        continue;
                    }
                    if let ex::Body::Missile(mut missile) = self.armament[i].value {
                        ex::spoof(&mut missile, id, chaff, self);
                        self.armament[i].value = ex::Body::Missile(missile);
                    }
                }
            }
            launcher::Kind::Mine => {
                let Some(row) = self.core.mines.get(kind.expendable) else {
                    return false;
                };
                let kind = ex::MineType::from(row);
                let mut mine = ex::Mine::new(
                    identity,
                    kind,
                    position(kind.mine_radius),
                    Some(id),
                    side,
                    sector,
                    clock + 3.0,
                );
                mine.last_update = now;
                let wire = self.object_ids.allocate();
                self.object_ids.retain(wire);
                let order = self.allocate_model_order();
                self.model_tails
                    .iter_mut()
                    .find(|s| s.0 == sector)
                    .unwrap()
                    .1 = order;
                let visibility = self.visibility.len();
                self.visibility.push(SideVisibility::new(true));
                self.mines.push(mines::Mine {
                    wire,
                    identity,
                    visibility,
                    value: mine,
                    order,
                });
            }
            launcher::Kind::Probe => {
                let Some(row) = self.core.probes.get(kind.expendable) else {
                    return false;
                };
                let mut kind = ex::ProbeType::from(row);
                kind.emission = self
                    .launcher_geometry
                    .probe
                    .get(&kind.base.id)
                    .copied()
                    .unwrap_or(Vector::ZERO);
                kind.projectile = self
                    .core
                    .projectiles
                    .get(row.projectile_type_id)
                    .filter(|_| row.projectile_type_id > 0)
                    .map(fire::ProjectileType::from);
                let mut pos = position(kind.base.radius);
                for category in [sight::StaticKind::Station, sight::StaticKind::Warp] {
                    let mut displaced = false;
                    for s in self
                        .static_models
                        .iter()
                        .filter(|s| s.live && s.sector == sector && s.kind == category)
                    {
                        let delta = pos - s.position;
                        let d2 = delta.length_squared();
                        let total = s.radius + kind.base.radius;
                        if d2 != 0.0 && d2 < total * total {
                            pos = s.position + delta * (total / d2.sqrt());
                            displaced = true;
                            break;
                        }
                    }
                    if displaced {
                        break;
                    }
                }
                let mut probe = ex::Probe::new(
                    identity,
                    kind,
                    pos,
                    Some(id),
                    side,
                    sector,
                    clock,
                    now,
                    self,
                );
                if kind.base.abilities & 0x1000 != 0 {
                    probe.target = self.weapon_targets.get(&id).copied();
                }
                self.register_armament(identity, sector, side, Some(id), ex::Body::Probe(probe));
            }
            launcher::Kind::Missile => return false,
        }
        self.ships
            .ship_mut(id)
            .unwrap()
            .equipment
            .spend_launcher(part, et);
        true
    }
    pub(super) fn launcher_models(&mut self, now: f64, before: u64) {
        let count = self.armament.len();
        for i in 0..count {
            if self.armament[i].sector != self.active_sector
                || self.armament[i].order >= before
                || !self.armament[i].value.live()
                || now <= self.armament[i].clock()
            {
                continue;
            }
            self.mine_models(now, self.armament[i].order);
            let mut value = self.armament[i].value;
            self.probe_viewer = matches!(value, ex::Body::Probe(_))
                .then_some(self.armament[i].side)
                .flatten();
            value.update(now, false, self);
            self.probe_viewer = None;
            self.armament[i].value = value;
        }
    }
}

impl State {
    /// H42 model view of the *current* canonical graph, including retired
    /// membership and current side visibility. Static warp views are visible.
    pub(super) fn armament_target(&self, id: u64, viewer: Option<i16>) -> Option<ex::Target> {
        if let Some(ship) = self.ships.ship(id) {
            let a = self.actors.iter().find(|a| a.identity == id)?;
            let mut t = ex::Target::ship(
                id,
                ship.side,
                ship.sector.unwrap_or(-1),
                ship.position,
                ship.equipment.kinematics.velocity,
                ship.radius(),
            );
            t.docked = ship.station.is_some();
            t.parent = ship.parent;
            t.dead = ship.dead();
            t.damageable = !ship.dead();
            t.lifepod = ship.has(dock::LIFE_POD);
            t.ecm = ship.equipment.hull.ecm.value();
            t.signature = sight::signature(&self.core, &ship.equipment);
            t.visible = viewer.is_none_or(|s| self.visibility[a.visibility].seen_by_side(s));
            t.known = viewer.is_some() && t.visible;
            t.carries_flag = a.treasure.flag.is_some();
            return Some(t);
        }
        if let Some(m) = self
            .armament
            .iter()
            .find(|m| m.identity == id && m.value.live())
        {
            let (kind, radius, velocity, signature, damageable) = match m.value {
                ex::Body::Missile(v) => (
                    ex::TargetKind::Missile,
                    v.kind.base.radius,
                    v.velocity,
                    v.kind.base.signature,
                    true,
                ),
                ex::Body::Probe(v) => (
                    ex::TargetKind::Probe,
                    v.kind.base.radius,
                    Vector::ZERO,
                    v.kind.base.signature,
                    true,
                ),
                ex::Body::Chaff(v) => (ex::TargetKind::Chaff, v.radius, v.velocity, 0.0, false),
                ex::Body::Mine(v) => (
                    ex::TargetKind::Mine,
                    v.kind.mine_radius,
                    Vector::ZERO,
                    v.kind.base.signature,
                    true,
                ),
            };
            let mut t = ex::Target::ship(id, m.side, m.sector, m.position(), velocity, radius);
            t.kind = kind;
            t.damageable = damageable;
            t.signature = signature;
            t.visible = viewer.is_none_or(|s| self.visibility[m.visibility].seen_by_side(s));
            t.known = viewer.is_some() && t.visible;
            return Some(t);
        }
        if let Some(m) = self.mines.iter().find(|m| m.identity == id && m.value.live) {
            let mut t = ex::Target::ship(
                id,
                m.value.side,
                m.value.sector,
                m.value.position,
                Vector::ZERO,
                m.value.kind.mine_radius,
            );
            t.kind = ex::TargetKind::Mine;
            t.signature = m.value.kind.base.signature;
            t.visible = viewer.is_none_or(|s| self.visibility[m.visibility].seen_by_side(s));
            t.known = viewer.is_some() && t.visible;
            return Some(t);
        }
        let s = self
            .static_models
            .iter()
            .find(|s| s.identity == id && s.live)?;
        let mut t = ex::Target::ship(id, s.side, s.sector, s.position, Vector::ZERO, s.radius);
        t.kind = match s.kind {
            sight::StaticKind::Station => ex::TargetKind::Station,
            sight::StaticKind::Rock => ex::TargetKind::Asteroid,
            sight::StaticKind::Warp => ex::TargetKind::Warp,
        };
        t.damageable = s.kind != sight::StaticKind::Warp;
        t.signature = s.signature;
        t.visible = s.kind == sight::StaticKind::Warp
            || viewer.is_none_or(|v| self.visibility[s.visibility].seen_by_side(v));
        t.known = viewer.is_some() && t.visible;
        Some(t)
    }
    pub(super) fn receive_armament(
        &mut self,
        target: u64,
        hit: fire::Hit,
    ) -> Option<fire::DamageResult> {
        let index = self
            .armament
            .iter()
            .position(|m| m.identity == target && m.value.live())?;
        let mut value = self.armament[index].value;
        let result = match &mut value {
            ex::Body::Missile(m) => m.receive(hit, self),
            ex::Body::Probe(p) => p.receive(hit, self),
            _ => return None,
        };
        self.armament[index].value = value;
        Some(result)
    }
}
impl ex::Site for State {
    fn random(&mut self) -> f64 {
        self.random.next_double()
    }
    fn target(&self, id: u64) -> Option<ex::Target> {
        self.armament_target(id, self.probe_viewer)
    }
    fn target_at(&self, index: usize) -> Option<ex::Target> {
        // H42 filters by category; registration order within each category is
        // the original C# order (ships, missiles, then station registries).
        let id = self
            .ships
            .members(self.active_sector)
            .iter()
            .copied()
            .chain(
                self.armament
                    .iter()
                    .filter(|m| m.sector == self.active_sector && m.value.live())
                    .map(|m| m.identity),
            )
            .chain(
                self.static_models
                    .iter()
                    .filter(|s| s.sector == self.active_sector && s.live)
                    .map(|s| s.identity),
            )
            .nth(index)?;
        self.armament_target(id, self.probe_viewer)
    }
    fn present(&self, id: u64) -> bool {
        self.live(id)
    }
    fn dealer(&self, id: u64) -> Option<fire::Dealer> {
        fire::CombatSite::dealer(self, id)
    }
    fn turn_factor(&self, launcher: Option<u64>) -> f32 {
        launcher
            .and_then(|id| ex::Site::dealer(self, id))
            .and_then(|d| d.side)
            .and_then(|s| self.economy.side(s))
            .map_or(1.0, |s| s.ga[16])
    }
    fn missile_damage(&self, launcher: Option<u64>) -> f32 {
        launcher
            .and_then(|id| ex::Site::dealer(self, id))
            .and_then(|d| d.side)
            .and_then(|s| self.economy.side(s))
            .map_or(1.0, |s| s.ga[22])
    }
    fn scan_factor(&self, side: Option<i16>) -> f32 {
        side.and_then(|s| self.economy.side(s))
            .map_or(1.0, |s| s.ga[11])
    }
    fn speed_ammo(&self, side: Option<i16>) -> f32 {
        side.and_then(|s| self.economy.side(s))
            .map_or(1.0, |s| s.ga[14])
    }
    fn lifespan_energy(&self, side: Option<i16>) -> f32 {
        side.and_then(|s| self.economy.side(s))
            .map_or(1.0, |s| s.ga[15])
    }
    fn friendly_fire(&self) -> bool {
        self.friendly_fire
    }
    fn damage_constant(&self, damage: u8, defense: u8) -> f32 {
        self.matrix
            .get(usize::from(damage & 0x1f))
            .and_then(|r| r.get(usize::from(defense)))
            .copied()
            .unwrap_or(1.0)
            .max(0.0)
    }
    fn rock(&self, index: usize) -> Option<ex::SightBody> {
        self.static_models
            .iter()
            .filter(|s| {
                s.live && s.sector == self.active_sector && s.kind == sight::StaticKind::Rock
            })
            .nth(index)
            .map(|s| ex::SightBody {
                position: s.position,
                radius: s.radius,
            })
    }
    fn event(&mut self, event: ex::Event) {
        if let ex::Event::Terminate(id) = event
            && let Some(m) = self.armament.iter_mut().find(|m| m.identity == id)
        {
            m.mark_dead();
            self.object_ids.release(m.wire);
        }
    }
    fn reveal_probe(&mut self, probe: u64, owner: Option<i16>) -> bool {
        let Some(m) = self.armament.iter().find(|m| m.identity == probe) else {
            return false;
        };
        let sector = m.sector;
        let visibility = m.visibility;
        let mut all = true;
        for s in &self.sides {
            let known = self.visibility[visibility].seen_by_side(s.id);
            let scanner = self.ships.members(sector).iter().any(|id| {
                self.ships.ship(*id).is_some_and(|ship| {
                    ship.side == Some(s.id) && ship.station.is_none() && ship.parent.is_none()
                })
            }) || self.static_models.iter().any(|st| {
                st.sector == sector
                    && st.live
                    && st.kind == sight::StaticKind::Station
                    && st.side == Some(s.id)
            }) || self.armament.iter().any(|m| {
                m.sector == sector
                    && m.value.live()
                    && m.side == Some(s.id)
                    && matches!(m.value, ex::Body::Probe(_))
            });
            let mut vision = [ex::ProbeVision {
                side: s.id,
                known,
                scanner,
                friendly: owner == Some(s.id),
                retained: false,
            }];
            all &= ex::reveal_on_firing(&mut vision, false);
            if vision[0].retained {
                self.visibility[visibility].reveal_predictable_to_side(s.id);
            }
        }
        all
    }
    fn shot(&mut self, probe: u64, launcher: Option<u64>, shot: fire::Shot) {
        self.probe_shots.push((probe, launcher, shot));
    }
    fn receive(&mut self, target: u64, hit: fire::Hit) -> fire::DamageResult {
        self.receive(target, hit)
    }
    fn victim_damaged(&mut self, attacker: u64, victim: u64, amount: f32) {
        fire::CombatSite::victim_damaged(self, attacker, victim, amount)
    }
    fn explosion(&mut self, e: fire::Explosion) {
        self.resolve_explosion(e, 2)
    }
    fn capture_station(&mut self, missile: u64, station: u64, _time: f64) {
        let Some(side) = self
            .armament
            .iter()
            .find(|m| m.identity == missile)
            .and_then(|m| m.launcher)
            .and_then(|id| ex::Site::dealer(self, id))
            .and_then(|d| d.side)
        else {
            return;
        };
        let Some(st) = self.static_models.iter_mut().find(|s| {
            s.identity == station
                && s.live
                && s.kind == sight::StaticKind::Station
                && s.side != Some(side)
        }) else {
            return;
        };
        let sight::Health::Station(health) = &mut st.health else {
            return;
        };
        let Some(ty) = st.station_type.and_then(|id| self.core.stations.get(id)) else {
            return;
        };
        if health.pedestal || health.shield >= self.core.base.constants.float_constants[5].value() {
            return;
        }
        // Station.Capture: damage fudge and old-owner heroic engineer boost
        // BEFORE SetSide (native FedSrv/fsship.cpp:582-634).
        let ga = st
            .side
            .and_then(|id| self.economy.side(id))
            .map_or([1.0; 25], |s| s.ga);
        health.armor *= 0.5;
        health.shield = if ty.max_shield_hit_points.value() != 0.0 {
            (ty.shield_regeneration.value() * ga[7]) / (ty.max_shield_hit_points.value() * ga[6])
                * 7.0
        } else {
            0.0
        };
        st.side = Some(side);
        // SetSide changes the effective pools immediately, before another
        // same-chunk missile can hit (Station.cs:680-689; stationIGC.cpp:607-622).
        let new_ga = self.economy.side(side).map_or([1.0; 25], |s| s.ga);
        health.max_armor = ty.max_armor_hit_points.value() * new_ga[4];
        health.max_shield = ty.max_shield_hit_points.value() * new_ga[6];
        if let Some(station) = self.ships.stations.iter_mut().find(|s| s.id == station) {
            station.side = side;
            station.shield = health.shield;
        }
    }
    fn prepare_warp_bomb(&mut self, missile: u64, warp: u64, time: f64) {
        let Some(m) = self.armament.iter().find(|m| m.identity == missile) else {
            return;
        };
        let ex::Body::Missile(value) = m.value else {
            return;
        };
        let when = time + f64::from(self.core.base.constants.float_constants[32].value());
        let bomb = WarpBomb {
            sector: m.sector,
            warp,
            when,
            kind: value.kind,
        };
        let index = self
            .warp_bombs
            .iter()
            .position(|b| b.when > when)
            .unwrap_or(self.warp_bombs.len());
        self.warp_bombs.insert(index, bomb);
    }
    fn retire_dead(&mut self, target: u64) {
        self.retire_damage_target(target)
    }
}

impl State {
    pub(super) fn missile_contact(
        &mut self,
        missile: &crate::collision::broadphase::Collider<'_>,
        target: &crate::collision::broadphase::Collider<'_>,
        offset: f32,
        now: f64,
    ) {
        let Some(index) = self
            .armament
            .iter()
            .position(|m| m.identity == missile.object && m.value.live())
        else {
            return;
        };
        let ex::Body::Missile(mut value) = self.armament[index].value else {
            return;
        };
        let Some(target) = self.armament_target(target.object, None) else {
            return;
        };
        let p1 = value.position + value.velocity * offset;
        let p2 = target.position + target.velocity * offset;
        self.pending_hit = Some((2, value.kind.base.id, 0));
        self.round_source = value.launcher;
        value.impact(target, now, offset, p1, p2, self);
        self.pending_hit = None;
        self.round_source = None;
        self.armament[index].value = ex::Body::Missile(value);
    }
}

/// Source-cluster queue; partner detonation is synchronous even when that
/// cluster has already ticked. Native warpIGC.h:58-89; C# Sector.cs:4658-4691.
#[derive(Clone, Copy)]
pub struct WarpBomb {
    pub sector: i16,
    pub warp: u64,
    pub when: f64,
    pub kind: ex::MissileType,
}
impl State {
    pub(super) fn armament_aleph(&mut self, e: stages::Event, warps: &[crate::sim::transit::Warp]) {
        for i in 0..self.armament.len() {
            if self.armament[i].sector != e.sector {
                continue;
            }
            let ex::Body::Missile(mut m) = self.armament[i].value else {
                continue;
            };
            if !m.live || m.dud || m.fraction <= 0.0 {
                continue;
            }
            let end = m.position;
            let age = (e.time - (m.expires - f64::from(m.kind.base.lifespan))) as f32;
            let start = end - m.velocity * (e.delta as f32).min(age.max(0.0));
            let mut hit = None;
            let mut first = f32::INFINITY;
            for &warp in warps.iter().filter(|w| w.sector == e.sector) {
                if let Some(t) =
                    crate::sim::transit::cone::Cone::new(warp).sweep(start, end, m.kind.base.radius)
                    && t < first
                {
                    first = t;
                    hit = Some(warp.id);
                }
            }
            let Some(wire) = hit else { continue };
            let Some(id) = self
                .static_models
                .iter()
                .find(|s| s.kind == sight::StaticKind::Warp && s.wire_id == wire)
                .map(|s| s.identity)
            else {
                continue;
            };
            let target = self.armament_target(id, None).unwrap();
            let contact = start + (end - start) * first;
            m.impact(target, e.time, first, contact, target.position, self);
            self.armament[i].value = ex::Body::Missile(m);
        }
    }
    pub(super) fn detonate_warp_bombs(
        &mut self,
        e: stages::Event,
        warps: &[crate::sim::transit::Warp],
    ) {
        // Queue ordering is stable for equal times, matching List.Insert.
        while let Some(index) = self
            .warp_bombs
            .iter()
            .position(|b| b.sector == e.sector && b.when <= e.time)
        {
            let bomb = self.warp_bombs.remove(index);
            let Some(source) = self.static_models.iter().find(|s| s.identity == bomb.warp) else {
                continue;
            };
            let source_wire = source.wire_id;
            let source_position = source.position;
            let partner = warps
                .iter()
                .find(|w| w.id == source_wire)
                .and_then(|w| warps.iter().find(|p| p.id == w.partner))
                .and_then(|w| w.position.map(|p| (w.sector, p)));
            for (sector, position) in [
                (bomb.kind.base.abilities & 2 != 0).then_some((e.sector, source_position)),
                partner,
            ]
            .into_iter()
            .flatten()
            {
                let active = self.active_sector;
                self.active_sector = sector;
                ex::Site::explosion(
                    self,
                    fire::Explosion {
                        damage_type: bomb.kind.damage_type,
                        amount: bomb.kind.power,
                        radius: bomb.kind.blast_radius,
                        time: bomb.when,
                        position,
                        launcher: None,
                        source_part: bomb.kind.base.id,
                    },
                );
                self.active_sector = active;
            }
        }
    }
}

#[derive(Default)]
pub(super) struct Geometry {
    chaff: BTreeMap<i16, Vector>,
    probe: BTreeMap<i16, Vector>,
}
impl Geometry {
    pub(super) fn load(core: &StaticCore, root: &std::path::Path) -> Result<Self, StartupError> {
        fn frame(
            root: &std::path::Path,
            name: &str,
            frame: &str,
            length: f32,
        ) -> Result<Vector, StartupError> {
            let text = match std::fs::read_to_string(root.join(format!("{name}.cvh"))) {
                Ok(text) => text,
                Err(e) if e.kind() == std::io::ErrorKind::NotFound => return Ok(Vector::ZERO),
                Err(_) => {
                    return Err(StartupError(
                        "launcher CVH unavailable under ServerConfig.ArtPath".into(),
                    ));
                }
            };
            let file = crate::data::cvh::File::parse(&text)
                .map_err(|e| StartupError(format!("invalid launcher CVH: {e}")))?;
            if file.radius <= 0.0 {
                return Ok(Vector::ZERO);
            }
            Ok(Vector(
                crate::data::cvh::muzzles(Some(&file), length, &[frame])[0],
            ))
        }
        let mut out = Self::default();
        for hull in core.base.hulls.rows() {
            out.chaff.insert(
                hull.hull_id,
                frame(root, &hull.model_name.text(), "chaff", hull.length.value())?,
            );
        }
        for probe in core.probes.rows() {
            out.probe.insert(
                probe.expendable_type_id,
                frame(
                    root,
                    &probe.model_name.text(),
                    "wepemt",
                    2.0 * probe.radius.value(),
                )?,
            );
        }
        Ok(out)
    }
}

impl State {
    pub fn armament_wire(&self, id: u64) -> Option<i16> {
        self.armament
            .iter()
            .find(|m| m.identity == id)
            .map(|m| m.wire)
            .or_else(|| self.retired_armament.get(&id).copied())
    }
    pub(super) fn compact_armament(&mut self) {
        fn targets(value: ex::Body, id: u64) -> bool {
            match value {
                ex::Body::Missile(m) => m.live && m.target == Some(id),
                ex::Body::Probe(p) => p.live && p.target == Some(id),
                _ => false,
            }
        }
        for m in self.armament.iter().filter(|m| !m.value.live()) {
            if self.weapon_targets.values().any(|id| *id == m.identity)
                || self
                    .armament
                    .iter()
                    .any(|other| targets(other.value, m.identity))
            {
                self.retired_armament.insert(m.identity, m.wire);
            }
            self.armament_visibility_free.push(m.visibility);
        }
        self.armament.retain(|m| m.value.live());
        self.retired_armament.retain(|id, _| {
            self.weapon_targets.values().any(|target| target == id)
                || self.armament.iter().any(|m| targets(m.value, *id))
        });
    }
}
