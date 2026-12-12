//! H50 participant projection at H36's visibility boundary (passes 0,10,…).
//! C# Server.Lifecycle.cs:977-986 / Core/Model/Sector.cs:5313-5688;
//! native clusterIGC.cpp:347-357, FedSrv/FedSrv.CPP:10876-10945.
use super::*;
use crate::{
    sim::motion::Orientation,
    visibility::{
        math::SightBody,
        sweep::{Participant, Resolution},
    },
};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(super) enum StaticKind {
    Station,
    Warp,
    Rock,
}
#[derive(Clone, Copy, Debug)]
pub(super) enum Health {
    Station(fire::StationHealth),
    Rock(fire::AsteroidHealth),
    None,
}
pub(super) struct StaticModel {
    pub identity: u64,
    pub wire_id: i16,
    pub name: Option<String>,
    pub kind: StaticKind,
    pub sector: i16,
    pub side: Option<i16>,
    pub position: Vector,
    pub radius: f32,
    pub signature: f32,
    pub scanner_range: f32,
    pub visibility: usize,
    pub live: bool,
    pub partner: Option<i16>,
    pub health: Health,
    pub station_type: Option<i16>,
}
#[derive(Default)]
pub(super) struct Scratch {
    resolution: Resolution,
    participants: Vec<Participant>,
    occluders: Vec<SightBody>,
    detached: Vec<(usize, i16)>,
    pairs: Vec<(usize, Option<usize>)>,
    skill_eyes: Vec<(usize, i16, bool)>,
}
fn push(state: &mut State, mut body: StaticModel) {
    body.identity = state.allocate_identity();
    body.visibility = state.visibility.len();
    let mut vis = SideVisibility::new(true);
    vis.discovery_hook = body.kind == StaticKind::Warp;
    state.visibility.push(vis);
    state.object_ids.retain(body.wire_id);
    state.static_models.push(body);
}
pub(super) fn boot(state: &mut State, boot: &BootWorld<'_>) {
    for station in boot.stations.iter().filter(|s| s.runtime) {
        let data = &station.data;
        let ty = boot
            .core
            .stations
            .get(data.station_type_id)
            .expect("H23 resolved station");
        // C# Station.cs:186-191,421-429 starts runtime pools full; file bytes are export metadata.
        let fraction = 1.0;
        let shield = 1.0;
        let position = Vector(data.position.map(|v| v.value()));
        push(
            state,
            StaticModel {
                identity: 0,
                wire_id: data.station_id,
                name: Some(data.name.text()),
                kind: StaticKind::Station,
                sector: data.cluster_id,
                side: Some(data.side_id),
                position,
                radius: ty.radius.value(),
                signature: ty.signature.value(),
                scanner_range: ty.scanner_range.value(),
                visibility: 0,
                live: true,
                partner: None,
                station_type: Some(data.station_type_id),
                health: Health::Station(fire::StationHealth {
                    armor: fraction,
                    shield,
                    max_armor: ty.max_armor_hit_points.value(),
                    max_shield: ty.max_shield_hit_points.value(),
                    armor_defense: ty.defense_type_armor,
                    shield_defense: ty.defense_type_shield,
                    pedestal: ty.sabm_capabilities.0 & 0x400 != 0,
                    destruction_recorded: false,
                }),
            },
        );
        let identity = state.static_models.last().unwrap().identity;
        let mut orientation = Orientation::default();
        orientation.set(
            Vector(data.forward.map(|v| v.value())),
            Vector(data.up.map(|v| v.value())),
        );
        state.ships.stations.push(dock::Station {
            id: identity,
            mission: state.key.incarnation,
            sector: data.cluster_id,
            side: data.side_id,
            position,
            orientation,
            radius: ty.radius.value(),
            capabilities: ty.sabm_capabilities.0,
            shield,
            dead: fraction <= 0.0,
            resolved: true,
            launch_position: 0,
            last_launch: f64::NEG_INFINITY,
        });
    }
    for warp in boot.warps.iter().filter(|w| w.active) {
        let data = &warp.data;
        push(
            state,
            StaticModel {
                identity: 0,
                wire_id: data.warp_id,
                name: None,
                kind: StaticKind::Warp,
                sector: data.cluster_id,
                side: None,
                position: Vector(data.position.map(|v| v.value())),
                radius: f32::from(data.radius),
                signature: data.signature.value(),
                scanner_range: 0.0,
                visibility: 0,
                live: true,
                partner: boot
                    .warps
                    .iter()
                    .find(|w| w.data.warp_id == data.destination_id)
                    .map(|w| w.data.warp_id),
                health: Health::None,
                station_type: None,
            },
        );
    }
    // _mineable contains all loaded rocks, in sector registration order.
    // H23's runtime rock registries retain generated/file-map import semantics.
    for sector in &boot.sectors {
        for &index in &sector.rocks {
            let data = &boot.map.asteroids[index];
            // C# Asteroid.cs:167-175,277 starts runtime health at one.
            let fraction = 1.0;
            let position = Vector(data.position.map(|v| v.value()));
            push(
                state,
                StaticModel {
                    identity: 0,
                    wire_id: data.asteroid_id,
                    name: None,
                    kind: StaticKind::Rock,
                    sector: data.cluster_id,
                    side: None,
                    position,
                    radius: f32::from(data.radius),
                    signature: data.signature.value(),
                    scanner_range: 0.0,
                    visibility: 0,
                    live: true,
                    partner: None,
                    health: Health::Rock(fire::AsteroidHealth {
                        fraction,
                        max_hp: data.hit_points.value(),
                    }),
                    station_type: None,
                },
            );
            let identity = state.static_models.last().unwrap().identity;
            state.jobs.rocks.push(jobs_econ::Rock {
                id: identity,
                sector: data.cluster_id,
                position,
                axis: Vector(std::array::from_fn(|i| data.rotation[i].value())),
                radius: f32::from(data.radius),
                capabilities: data.aabm_capabilities.0,
                ore: data.ore.value(),
                ore_max: data.ore_max.value(),
                fraction,
                live: true,
                effect: None,
                last_reported: data.ore.value(),
                pending_report: None,
                replacement: None,
            });
        }
    }
}
impl State {
    fn export_body(&self, body: usize, kind: u8, id: i16) -> (usize, u8, i16) {
        (body, kind, id)
    }
    /// Enumerate every visibility body with its (kind, object id) export key:
    /// ships 0, stations 1, mines 3, rocks 5, warps 7, treasures 8 — the native
    /// object types `ShowObject` keys on (`FedSrv.CPP:10766-10775`).
    fn export_bodies_into(&self, bodies: &mut Vec<(usize, u8, i16)>) {
        bodies.clear();
        for actor in &self.actors {
            bodies.push(self.export_body(actor.visibility, 0, actor.wire_id));
        }
        for mine in self.mines.iter().filter(|m| m.value.live) {
            bodies.push(self.export_body(mine.visibility, 3, mine.wire));
        }
        for (si, sector) in self.treasures.mission.sectors.iter().enumerate() {
            for (ti, t) in sector.treasures.iter().enumerate() {
                if t.alive {
                    bodies.push(self.export_body(
                        self.treasures.visibility[si][ti],
                        8,
                        t.data.object_id,
                    ));
                }
            }
        }
        for model in self.static_models.iter().filter(|s| s.live) {
            let kind = match model.kind {
                StaticKind::Station => 1,
                StaticKind::Warp => 7,
                StaticKind::Rock => 5,
            };
            bodies.push(self.export_body(model.visibility, kind, model.wire_id));
        }
    }
    pub(super) fn capture_seen(&mut self) {
        let mut bodies = std::mem::take(&mut self.export_bodies);
        self.export_bodies_into(&mut bodies);
        self.seen_before.clear();
        self.export_index.clear();
        self.export_index.resize(self.visibility.len(), usize::MAX);
        for (i, &(body, _, _)) in bodies.iter().enumerate() {
            self.export_index[body] = i;
            for side in &self.sides {
                self.seen_before
                    .push(self.visibility[body].seen_by_side(side.id));
            }
        }
        self.export_bodies = bodies;
    }
    /// `Server.Broadcast.SweepCrossSideDiscoveryExports` (Server.cs:605): every
    /// rise of a side's `SeenBySide` this tick becomes one discovery export,
    /// latched once per (recipient, kind, object) — native's once-per-object
    /// `ShowObject` (`FedSrv.CPP:10766-10775`). A body created inside the tick
    /// (a constructed station) has no snapshot entry and starts unseen.
    pub(super) fn latch_rises(&mut self) {
        let count = self.sides.len();
        let mut current = std::mem::take(&mut self.export_current);
        self.export_bodies_into(&mut current);
        for &(body, kind, id) in &current {
            let previous = self.export_index.get(body).copied().unwrap_or(usize::MAX);
            for (slot, side) in self.sides.iter().enumerate() {
                let before = previous != usize::MAX && self.seen_before[previous * count + slot];
                if before || !self.visibility[body].seen_by_side(side.id) {
                    continue;
                }
                self.exports.add(slot as u32, kind, id);
            }
        }
        self.export_current = current;
    }
    pub(super) fn resolve_visibility(&mut self, sector: i16, scratch: &mut Scratch) {
        for side in &mut self.sides {
            side.signature_resistance = self.economy.side(side.id).map_or(1.0, |s| s.ga[12]);
        }
        scratch.participants.clear();
        scratch.detached.clear();
        scratch.occluders.clear();
        scratch.pairs.clear();
        for &identity in self.ships.members(sector) {
            let Some(ship) = self.ships.ship(identity) else {
                continue;
            };
            let Some(actor) = self.actors.iter().find(|a| a.identity == identity) else {
                continue;
            };
            if ship.station.is_some() || ship.parent.is_some() {
                scratch
                    .detached
                    .push((actor.visibility, ship.side.unwrap_or(-1)));
                continue;
            }
            // C# Sector.cs:5381-5395 enumerates registered ships, including
            // a dead body retained by a no-op host kill callback. Removal,
            // rather than a second health gate, controls sweep membership.
            scratch.participants.push(Participant {
                body: actor.visibility,
                side: ship.side,
                position: ship.position,
                radius: ship.radius(),
                scanner_range: ship.equipment.hull.scanner_range.value()
                    * ship
                        .side
                        .and_then(|id| self.economy.side(id))
                        .map_or(1.0, |s| s.ga[11]),
                signature: signature(&self.core, &ship.equipment),
                ot: 0,
                oid: actor.wire_id,
                is_scanner: true,
                carries_flag: actor.treasure.flag.is_some(),
            });
        }
        for mine in self
            .mines
            .iter()
            .filter(|m| m.value.live && m.value.sector == sector)
        {
            scratch.participants.push(Participant {
                body: mine.visibility,
                side: mine.value.side,
                position: mine.value.position,
                radius: mine.value.kind.mine_radius,
                scanner_range: 0.0,
                signature: mine.value.kind.base.signature,
                ot: 3,
                oid: mine.wire,
                is_scanner: false,
                carries_flag: false,
            });
        }
        for model in self
            .armament
            .iter()
            .filter(|m| m.value.live() && m.sector == sector)
        {
            if let crate::sim::expendable::Body::Probe(p) = model.value {
                scratch.participants.push(Participant {
                    body: model.visibility,
                    side: model.side,
                    position: p.position,
                    radius: p.kind.base.radius,
                    scanner_range: p.kind.scanner
                        * model
                            .side
                            .and_then(|s| self.economy.side(s))
                            .map_or(1.0, |s| s.ga[11]),
                    signature: p.kind.base.signature,
                    ot: 4,
                    oid: model.wire,
                    is_scanner: true,
                    carries_flag: false,
                });
            }
        }
        for (si, treasures) in self.treasures.mission.sectors.iter().enumerate() {
            for (ti, t) in treasures
                .treasures
                .iter()
                .enumerate()
                .filter(|(_, t)| t.alive && t.data.cluster_id == sector)
            {
                scratch.participants.push(Participant {
                    body: self.treasures.visibility[si][ti],
                    side: None,
                    position: t.position,
                    radius: crate::sim::treasure::PICKUP_RADIUS,
                    scanner_range: 0.0,
                    signature: 1.0,
                    ot: 8,
                    oid: t.data.object_id,
                    is_scanner: false,
                    carries_flag: false,
                });
            }
        }
        for body in self
            .static_models
            .iter()
            .filter(|s| s.sector == sector && s.live)
        {
            let ot = match body.kind {
                StaticKind::Station => 1,
                StaticKind::Warp => 7,
                StaticKind::Rock => 5,
            };
            scratch.participants.push(Participant {
                body: body.visibility,
                side: body.side,
                position: body.position,
                radius: body.radius,
                scanner_range: body.scanner_range
                    * body
                        .side
                        .and_then(|id| self.economy.side(id))
                        .map_or(1.0, |s| s.ga[11]),
                signature: body.signature,
                ot,
                oid: body.wire_id,
                is_scanner: body.kind == StaticKind::Station,
                carries_flag: false,
            });
            if body.kind == StaticKind::Rock {
                scratch
                    .occluders
                    .push(SightBody::new(body.position, body.radius));
            }
            if body.kind == StaticKind::Warp {
                let partner = body.partner.and_then(|wire| {
                    self.static_models
                        .iter()
                        .find(|p| p.kind == StaticKind::Warp && p.wire_id == wire && p.live)
                        .map(|p| p.visibility)
                });
                scratch.pairs.push((body.visibility, partner));
            }
        }
        // SC1 observes direct scanner eye rises, not the predictable discovery
        // latch or allied sharing (Core/Model/Sector.cs:5643,5223-5224).
        scratch.skill_eyes.clear();
        for p in &scratch.participants {
            for side in &self.sides {
                if p.side != Some(side.id) {
                    scratch.skill_eyes.push((
                        p.body,
                        side.id,
                        self.visibility[p.body].get_current_eye(side.id),
                    ));
                }
            }
        }
        scratch.resolution.resolve(
            sector,
            &scratch.participants,
            &self.sides,
            &self.allied_pairs,
            self.allied_viz,
            &scratch.occluders,
            &mut self.visibility,
            &scratch.detached,
            &scratch.pairs,
        );
        for &(body, side, before) in &scratch.skill_eyes {
            let vis = &self.visibility[body];
            let spotter = vis.last_spotter_for(side);
            if !before
                && vis.get_current_eye(side)
                && scratch
                    .participants
                    .iter()
                    .any(|p| p.ot == spotter.0 && p.oid == spotter.1 && p.side == Some(side))
            {
                self.skills.record(Some(side), 10);
            }
        }
    }
}

/// Frozen read view; the actor/object owners keep all mutable histories.
#[derive(Clone, Copy, Debug)]
pub struct StaticView {
    pub identity: u64,
    pub wire_id: i16,
    pub kind: i16,
    pub sector: i16,
    pub side: Option<i16>,
    pub live: bool,
    pub fraction: f32,
    pub shield: f32,
    pub ore: Option<f32>,
    pub station_type: Option<i16>,
    pub seen: [bool; 6],
    pub eye: [bool; 6],
}
impl State {
    pub fn static_views(&self) -> impl Iterator<Item = StaticView> + '_ {
        self.static_models.iter().map(|s| {
            let (fraction, shield) = match s.health {
                Health::Station(h) => (h.armor, h.shield),
                Health::Rock(h) => (h.fraction, 0.0),
                Health::None => (1.0, 0.0),
            };
            StaticView {
                identity: s.identity,
                wire_id: s.wire_id,
                kind: match s.kind {
                    StaticKind::Station => 1,
                    StaticKind::Warp => 7,
                    StaticKind::Rock => 5,
                },
                sector: s.sector,
                side: s.side,
                live: s.live,
                fraction,
                shield,
                ore: self.jobs.rock(s.identity).map(|r| r.ore),
                station_type: s.station_type,
                seen: std::array::from_fn(|i| self.visibility[s.visibility].seen_by_side(i as i16)),
                eye: std::array::from_fn(|i| {
                    self.visibility[s.visibility].get_current_eye(i as i16)
                }),
            }
        })
    }
}

// C# Ship.cs:618-649: Enumerable.Sum(float)'s two double accumulators,
// followed by ordered f32 additions and the visible cloak fraction. Native
// weaponIGC.h:109,122; afterburnerIGC.h:78,89; shieldIGC.h:72,76.
pub(super) fn signature(core: &StaticCore, ship: &crate::sim::equipment::Ship) -> f32 {
    use crate::data::core_parts::Equipment;
    let mut weapons = 0.0f64;
    let mut parts = 0.0f64;
    for part in &ship.parts {
        if part.weapon.is_some_and(|w| w.active) {
            weapons += f64::from(
                core.base
                    .parts
                    .get(part.part_id)
                    .map_or(0.0, |p| p.signature.value()),
            );
        }
    }
    for part in &ship.parts {
        if part.mount_id == 0
            && matches!(
                part.equipment,
                Equipment::Shield
                    | Equipment::Magazine
                    | Equipment::Dispenser
                    | Equipment::ChaffLauncher
            )
        {
            parts += f64::from(core.base.parts.get(part.part_id).map_or_else(
                || part.launcher_type.map_or(0.0, |p| p.signature),
                |p| p.signature.value(),
            ));
        }
    }
    let active_part = |equipment: Equipment, active: bool| {
        if active {
            ship.parts
                .iter()
                .find(|p| p.equipment == equipment && p.mount_id == 0)
                .and_then(|p| core.base.parts.get(p.part_id))
                .map_or(0.0, |p| p.signature.value())
        } else {
            0.0
        }
    };
    (ship.hull.signature.value()
        + weapons as f32
        + parts as f32
        + active_part(
            Equipment::Afterburner,
            ship.afterburner.is_some_and(|p| p.active),
        )
        + active_part(Equipment::Cloak, ship.cloak_active))
        * ship.cloaking
}
impl State {
    pub fn ship_signature(&self, wire: i16) -> Option<f32> {
        Some(signature(&self.core, &self.ship(wire)?.equipment))
    }
}
