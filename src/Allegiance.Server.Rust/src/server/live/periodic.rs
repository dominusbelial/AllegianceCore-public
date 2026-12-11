//! Canonical live armament and pickup inputs to H61/H62/H63.
//! C# Server.Broadcast.cs:1973-2293,3464-3723; native
//! FedSrv.CPP:4079-4124,11051-11062, Igc/probeigc.cpp:535-568.
use super::*;
use crate::{
    broadcast::{events, export},
    sim::expendable as ex,
    wire::{
        compact::Percent,
        export::{ProbeExport, ProbeRecord},
    },
};

fn object(live: &LiveWorld, id: u64) -> Option<(i16, i16)> {
    use super::registry::ObjectKind as K;
    live.entities().find(|e| e.key.identity == id).map(|e| {
        (
            match e.kind {
                K::Ship => 0,
                K::Station => 1,
                K::Missile => 2,
                K::Mine => 3,
                K::Probe => 4,
                K::Rock => 5,
                K::Chaff => 6,
                K::Warp => 7,
                K::Treasure => 8,
                K::Projectile => 9,
            },
            e.wire,
        )
    })
}
fn ship_index(output: &events::World, id: Option<u64>) -> Option<usize> {
    id.and_then(|id| output.ships.iter().position(|s| s.view.identity == id))
}
pub(super) fn refresh(
    live: &LiveWorld,
    output: &mut events::World,
    exports: &mut export::World,
    tick: u32,
) {
    for view in &mut output.ships {
        let id = view.view.identity;
        let Some(ship) = live.state.ships.ship(id) else {
            continue;
        };
        view.mining = live
            .state
            .jobs
            .job(id)
            .and_then(|j| j.mining)
            .and_then(|rock| live.state.static_models.iter().find(|m| m.identity == rock))
            .map(|r| (r.sector, r.wire_id));
        view.view.ripcord = live.transit.flight(id).is_some_and(|f| f.ripcord.is_some());
        view.view.alliance = ship
            .side
            .and_then(|s| live.state.sides.iter().find(|side| side.id == s))
            .and_then(|s| s.ally_group);
        view.lock = None;
        if let Some(part) = ship.equipment.parts.iter().find(|p| {
            p.equipment == crate::data::core_parts::Equipment::Magazine && p.mount_id == 0
        }) && let Some(kind) = part
            .launcher_type
            .and_then(|l| live.state.core.missiles.get(l.expendable))
        {
            let target = live.state.weapon_targets.get(&id).copied();
            let body = target.and_then(|id| live.state.armament_target(id, ship.side));
            let (ty, wire) = target.and_then(|id| object(live, id)).unwrap_or((0, -1));
            view.lock = Some(events::Lock {
                target_id: wire,
                target_type: ty as u8,
                target_position: body.map_or([0.; 3], |b| b.position.0),
                fraction: ship.equipment.missile_lock,
                name: kind.model_name.0,
                amount: part.amount,
                mounted: part.mounted_fraction,
                loaded: part.time_loaded,
            });
        }
        view.view.target_fractions = [255; 2];
        if let Some(target) = live.state.weapon_targets.get(&id).copied()
            && let Some(model) = live
                .state
                .static_models
                .iter()
                .find(|m| m.identity == target && Some(m.sector) == ship.sector)
        {
            match model.health {
                sight::Health::Station(h) => {
                    view.view.target_fractions = [
                        Percent::from_fraction(h.armor).raw(),
                        Percent::from_fraction(h.shield).raw(),
                    ]
                }
                sight::Health::Rock(h) => {
                    view.view.target_fractions[0] = Percent::from_fraction(h.fraction).raw()
                }
                sight::Health::None => {}
            }
        }
    }
    output.probes.clear();
    output.missiles.clear();
    exports.mines.clear();
    exports.probes.clear();
    exports.treasures.clear();
    // Sector.Models registration order, rather than grouping all ships before
    // all probes/pickups. H61 consumes this same order for discovery.
    let mut models: Vec<_> = output
        .ships
        .iter()
        .enumerate()
        .filter(|(_, s)| !s.view.dead)
        .map(|(i, s)| (s.view.sector, s.view.ordinal, export::ModelRef::Ship(i)))
        .collect();
    for mine in live.state.mines.iter().filter(|m| m.value.live) {
        let m = &mine.value;
        let index = exports.mines.len();
        exports.mines.push(export::Mine {
            id: mine.wire,
            side: m.side,
            sector: m.sector as usize,
            position: m.position.0,
            type_id: m.kind.base.id,
            fraction: m.fraction,
            launcher: m.launcher.and_then(|id| live.state.wire_for_identity(id)),
            vis: live.state.visibility[mine.visibility].clone(),
        });
        models.push((m.sector, mine.order, export::ModelRef::Mine(index)));
    }
    for model in live.state.armament.iter().filter(|m| m.value.live()) {
        match model.value {
            ex::Body::Probe(probe) => {
                let target = probe.target.and_then(|id| object(live, id));
                let index = exports.probes.len();
                let launcher = probe
                    .launcher
                    .and_then(|id| live.state.wire_for_identity(id));
                exports.probes.push(export::Probe {
                    id: model.wire,
                    side: model.side,
                    sector: model.sector as usize,
                    position: probe.position.0,
                    type_id: probe.kind.base.id,
                    launcher,
                    target,
                    vis: live.state.visibility[model.visibility].clone(),
                });
                models.push((model.sector, model.order, export::ModelRef::Probe(index)));
                let payload = ProbeRecord {
                    p0: probe.position.0,
                    time0: tick,
                    probe_id: model.wire,
                    export_f: true,
                    probe_type_id: probe.kind.base.id,
                    side_id: model.side.unwrap_or(-1),
                    cluster_id: model.sector,
                    ship_id: launcher.unwrap_or(-1),
                    ot_target: target.map_or(-1, |t| t.0),
                    oid_target: target.map_or(-1, |t| t.1),
                    create_now: true,
                };
                let mut bytes = vec![0; ProbeExport::FIXED_SIZE];
                ProbeExport { payload }
                    .encode(&mut bytes)
                    .expect("live probe export");
                // H63 consumes the same CRC-framed template as H61 exports.
                let mut template = vec![0; crate::wire::frame::packed_len(&[&bytes]).unwrap()];
                crate::wire::frame::pack_into(&[&bytes], &mut template).unwrap();
                output.probes.push(events::Probe {
                    identity: model.identity,
                    id: model.wire,
                    mission: live.state.key.cookie,
                    sector: model.sector,
                    side: model.side,
                    launcher: ship_index(output, probe.launcher),
                    seen: mask(&live.state.visibility[model.visibility]),
                    fraction: probe.fraction,
                    export: template,
                });
            }
            ex::Body::Missile(m) => {
                let (target_type, target_id) =
                    m.target.and_then(|id| object(live, id)).unwrap_or((-1, -1));
                output.missiles.push(events::Missile {
                    identity: model.identity,
                    id: model.wire,
                    mission: live.state.key.cookie,
                    sector: model.sector,
                    launcher: ship_index(output, m.launcher),
                    target: ship_index(output, m.target),
                    target_type: i32::from(target_type),
                    target_id,
                    type_id: m.kind.base.id,
                    lock: m.lock_fraction,
                    dud: m.dud,
                    position: m.position.0,
                    forward: m.forward().0,
                    velocity: m.velocity.0,
                    explosion_scale: m.kind.blast_radius,
                });
            }
            ex::Body::Chaff(_) | ex::Body::Mine(_) => {}
        }
    }
    for (si, sector) in live.state.treasures.mission.sectors.iter().enumerate() {
        for (ti, t) in sector.treasures.iter().enumerate().filter(|(_, t)| t.alive) {
            let data = &t.data;
            let index = exports.treasures.len();
            let vis = live.state.treasures.visibility[si][ti];
            exports.treasures.push(export::Treasure {
                id: data.object_id,
                sector: data.cluster_id as usize,
                p0: data.p0,
                v0: data.v0,
                lifespan: data.lifespan,
                time0: data.time0,
                amount: data.amount,
                treasure_code: data.code,
                vis: live.state.visibility[vis].clone(),
            });
            models.push((
                data.cluster_id,
                live.state.treasures.identities[si][ti],
                export::ModelRef::Treasure(index),
            ));
        }
    }
    models.sort_by_key(|(sector, order, _)| {
        (
            live.stages
                .sectors
                .iter()
                .position(|s| s.id == *sector)
                .unwrap_or(usize::MAX),
            *order,
        )
    });
    exports.models.clear();
    exports
        .models
        .extend(models.into_iter().map(|(_, _, model)| model));
}
fn mask(vis: &SideVisibility) -> u64 {
    (0..6).fold(0, |m, s| m | (u64::from(vis.seen_by_side(s)) << s))
}
