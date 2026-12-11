//! H44/H45 views over the same H43 actor. C# Server.Lifecycle.cs:1008,
//! Core/Sim/Ship.TickOrder.cs:11-269, Ship.cs:7029-7131,7234-7302;
//! native common.cpp:1157-2333, shipIGC.cpp:3775-3930.
use super::*;
use crate::sim::{
    orders::{legacy, native, navigation},
    transit,
};

#[derive(Default)]
pub(super) struct Scratch {
    navigation: navigation::Scratch,
    transit: transit::Scratch,
    obstacles: Vec<native::Obstacle>,
    clusters: Vec<native::Cluster>,
    sight: Vec<crate::visibility::math::SightBody>,
}
pub(super) fn boot(state: &State, boot: &BootWorld<'_>) -> transit::Transit {
    let mut result = transit::Transit::default();
    result.exit_warp_speed = state.core.base.constants.float_constants[3].value();
    result.sectors = boot
        .sectors
        .iter()
        .map(|s| (s.data.cluster_id, 0.0))
        .collect();
    for w in boot.warps.iter().filter(|w| w.active) {
        result.warps.push(transit::Warp {
            id: w.data.warp_id,
            sector: w.data.cluster_id,
            destination: w.destination.map(|i| boot.sectors[i].data.cluster_id),
            partner: w.data.destination_id,
            position: Some(Vector(w.data.position.map(|v| v.value()))),
            forward: Vector(w.data.forward.map(|v| v.value())),
            radius: f32::from(w.data.radius),
            mass_limit: w.data.mass_limit.value(),
        });
    }
    for s in &state.static_models {
        if s.kind == sight::StaticKind::Station {
            result.bind_identity(transit::AnchorKind::Station, s.identity, s.wire_id);
        }
    }
    result
}
struct Site<'a> {
    models: &'a [sight::StaticModel],
    visibility: &'a [SideVisibility],
    economy: &'a crate::rules::economy::Economy,
    rocks: &'a [crate::visibility::math::SightBody],
    personal: bool,
}
impl transit::Site for Site<'_> {
    fn can_see_warp(&self, world: &dock::World, ship: u64, warp: transit::Warp) -> bool {
        let Some(ship) = world.ship(ship) else {
            return false;
        };
        let Some(body) = self
            .models
            .iter()
            .find(|s| s.kind == sight::StaticKind::Warp && s.wire_id == warp.id)
        else {
            return false;
        };
        let seen = ship
            .side
            .is_some_and(|side| self.visibility[body.visibility].seen_by_side(side));
        if !self.personal {
            return seen;
        }
        // Native route planning uses the personal scanner before the first
        // side sweep. C# Ship.NativeGotoPlan.cs:329-352,378-384;
        // native shipIGC.h:341-389. H45 owns cone/LOS arithmetic.
        let ga = ship
            .side
            .and_then(|id| self.economy.side(id))
            .map_or([1.0; 25], |s| s.ga);
        navigation::can_see(
            &navigation::mover(ship, [ga[1], ga[0], ga[2], ga[3]]),
            navigation::Visibility {
                side: ship.side,
                owner: None,
                side_seen: seen,
                parent: ship.parent.is_some(),
                sector: ship.sector,
                target_sector: body.sector,
                position: body.position,
                radius: body.radius,
                signature: body.signature,
                signature_scale: 1.0,
                scanner: ship.equipment.hull.scanner_range.value() * ga[11],
                flag: false,
            },
            self.rocks,
        )
    }
}
impl navigation::Site for Site<'_> {}
fn key(kind: native::Kind, wire: i16) -> i32 {
    (kind as i32 + 1) * 65536 + i32::from(wire as u16)
}
impl State {
    pub(super) fn plot(
        &mut self,
        mission: &mut stages::Mission,
        e: stages::Event,
        transit: &mut transit::Transit,
        scratch: &mut Scratch,
    ) {
        let Some(index) = self.actors.iter().position(|a| a.wire_id == e.object) else {
            return;
        };
        // Ship.TickOrder.cs:59-74 / Ship.cs:1713-1720: the pre-plot getting-ammo
        // clear runs before this tick's plot.
        self.resupply_preplot(index);
        let actor = &self.actors[index];
        let Some(ship) = self.ships.ship(actor.identity) else {
            return;
        };
        if ship.dead()
            || ship.station.is_some()
            || ship.parent.is_some()
            || ship.pilot_type >= 10 && !actor.autopilot
        {
            return;
        }
        let id = actor.identity;
        let before = ship.equipment.inputs.controls;
        let sector = ship.sector.unwrap_or(-1);
        let mut target = self.repair_goal(index).or_else(|| self.plan_goal(index));
        if target.is_none() {
            target = self.jobs.goal(&self.ships, id);
            if let Some(t) = &mut target
                && let Some(model) = self
                    .static_models
                    .iter()
                    .find(|s| s.identity as i32 == t.key)
            {
                t.key = key(t.kind, model.wire_id);
            }
        }
        scratch.sight.clear();
        scratch.sight.extend(
            self.static_models
                .iter()
                .filter(|s| s.live && s.sector == sector && s.kind == sight::StaticKind::Rock)
                .map(|s| crate::visibility::math::SightBody::new(s.position, s.radius)),
        );
        scratch.obstacles.clear();
        for &other in self.ships.members(sector) {
            if other == id {
                continue;
            }
            let Some(other) = self.ships.ship(other) else {
                continue;
            };
            if self.native_goto && (!other.flying() || other.parent.is_some()) {
                continue;
            }
            let Some(meta) = self.actors.iter().find(|a| a.identity == other.id) else {
                continue;
            };
            let friendly = other.side.is_some() && other.side == ship.side;
            let ignore = if self.native_goto {
                native::ignore_ship(
                    actor.wire_id,
                    ship.pilot_type,
                    ship.equipment.hull.habm_capabilities.0,
                    native::ShipObstacle {
                        id: meta.wire_id,
                        pilot: other.pilot_type,
                        capabilities: other.equipment.hull.habm_capabilities.0,
                        friendly,
                        mining: other.equipment.state_m & 0x2000 != 0,
                        ripcording: transit
                            .flight(other.id)
                            .is_some_and(|f| f.ripcord.is_some()),
                    },
                )
            } else {
                !friendly
            };
            scratch.obstacles.push(native::Obstacle {
                key: key(native::Kind::Ship, meta.wire_id),
                kind: native::Kind::Ship,
                position: other.position,
                velocity: other.equipment.kinematics.velocity,
                radius: other.radius(),
                ignore,
            });
        }
        for model in self.static_models.iter().filter(|s| {
            s.sector == sector && s.live && (self.native_goto || s.kind != sight::StaticKind::Warp)
        }) {
            let kind = match model.kind {
                sight::StaticKind::Station => native::Kind::Station,
                sight::StaticKind::Rock => native::Kind::Asteroid,
                sight::StaticKind::Warp => native::Kind::Warp,
            };
            scratch.obstacles.push(native::Obstacle {
                key: key(kind, model.wire_id),
                kind,
                position: model.position,
                velocity: Vector::ZERO,
                radius: model.radius,
                ignore: !self.native_goto
                    && target.is_some_and(|t| t.key == key(kind, model.wire_id)),
            });
        }
        if !self.native_goto {
            // C# Ship.cs:6338-6368: legacy dodge tests ships, rocks, stations.
            scratch.obstacles.sort_by_key(|o| match o.kind {
                native::Kind::Ship => 0,
                native::Kind::Asteroid => 1,
                native::Kind::Station => 2,
                _ => 3,
            });
        }
        scratch.clusters.clear();
        scratch
            .clusters
            .extend(self.ships.sectors.iter().map(|(id, _)| native::Cluster {
                id: *id,
                friendly: !self.ships.stations.iter().any(|s| {
                    s.sector == *id
                        && !s.dead
                        && !sides_friendly(&self.sides, &self.allied_pairs, ship.side, Some(s.side))
                }),
            }));
        let ga = self
            .economy
            .side(ship.side.unwrap_or(-1))
            .map_or([1.0; 4], |s| [s.ga[1], s.ga[0], s.ga[2], s.ga[3]]);
        let npc = ship.pilot_type < 10;
        let autopilot = actor.autopilot;
        let unparented = ship.parent.is_none();
        let ready = self.jobs.mining_controls(&mut self.ships, id, e.time, ga);
        if !ready {
            self.actors[index].navigation.plot(
                &mut self.ships,
                id,
                transit,
                navigation::Input {
                    native: self.native_goto,
                    npc,
                    autopilot,
                    ga,
                    now: e.time,
                    target,
                    completion: navigation::Completion::Other,
                    bays: &[],
                    legacy_dock: None,
                    obstacles: &scratch.obstacles,
                    ripcord_obstacles: &scratch.obstacles,
                    clusters: &scratch.clusters,
                    view: 0,
                    // Native PlotShipMove's automatic request leg
                    // (`shipIGC.cpp:2064-2078`): an autopiloted, unparented ship
                    // with a cross-cluster goal asks for a ripcord when its H45
                    // goal resolves a reachable, safe anchor. C# runs the same
                    // leg for every NPC plot (`Ship.cs:7415-7490`, called from
                    // ApplyNpcAutopilot's cross-cluster branches).
                    allow_ripcord: (npc || autopilot) && unparented,
                },
                &mut scratch.navigation,
                &mut Site {
                    models: &self.static_models,
                    visibility: &self.visibility,
                    economy: &self.economy,
                    rocks: &scratch.sight,
                    personal: self.native_goto,
                },
            );
            // Ship.cs:6582-6609 supplies the miner/constructor arrival envelope
            // to the shared H45 steer law; its generic waypoint defaults are 60/420.
            if !self.native_goto
                && let Some(target) =
                    target.filter(|t| t.kind == native::Kind::Asteroid && t.cluster == sector)
            {
                let ship = self.ships.ship(id).unwrap();
                let mover = navigation::mover(ship, ga);
                if legacy::dodge_goal(&mover, &scratch.obstacles).is_none()
                    && self
                        .jobs
                        .job(id)
                        .is_some_and(|j| j.mining_target.is_some() || j.builder_target.is_some())
                {
                    let arrival = target.radius + ship.radius() + 25.0;
                    let controls = legacy::steer(
                        &mover,
                        target.position,
                        arrival,
                        420.0f32.max(arrival + 100.0),
                        true,
                        ship.equipment.inputs.controls,
                    );
                    self.ships.ship_mut(id).unwrap().equipment.inputs.controls = controls;
                }
            }
        }
        self.wingman_plot(index, e, &scratch.obstacles, before);
        self.repair_plot(index, e);
        // shipIGC.cpp:2752-2754,2830-2833 — the resupply goto burns the
        // afterburner once the plotted throttle is full.
        self.resupply_afterburner(index);
        self.jobs.builder_controls(&mut self.ships, id);
        if let Some(ship) = self.ships.ship(id)
            && let Some(sm) = mission
                .model_mut(self.actors[index].handle)
                .and_then(|m| m.ship.as_mut())
        {
            sm.inputs = ship.equipment.inputs_with(self.actors[index].stats);
        }
    }
    pub(super) fn transit_phase(
        &mut self,
        mission: &mut stages::Mission,
        e: stages::Event,
        transit: &mut transit::Transit,
        scratch: &mut Scratch,
    ) {
        self.ships.mission_time = mission.last_update;
        for (id, clock) in &mut transit.sectors {
            if let Some(sector) = mission.sectors.iter().find(|s| s.id == *id) {
                *clock = sector.last_update;
            }
        }
        for a in &self.actors {
            if let Some(ship) = self.ships.ship(a.identity)
                && let Some(f) = transit.flight_mut(a.identity)
            {
                f.npc = ship.pilot_type < 10;
            }
        }
        let mut site = Site {
            models: &self.static_models,
            visibility: &self.visibility,
            economy: &self.economy,
            rocks: &scratch.sight,
            personal: self.native_goto,
        };
        if e.stage == "aleph" {
            transit.aleph_pass(
                &mut self.ships,
                e.sector,
                e.time,
                e.delta as f32,
                &mut scratch.transit,
                &mut self.random,
                &mut site,
            );
        } else {
            transit.countdown(
                &mut self.ships,
                e.sector,
                e.delta as f32,
                &mut scratch.transit,
                &mut self.random,
                &mut site,
            );
        }
        self.publish(mission, e.sector, transit);
    }
}
