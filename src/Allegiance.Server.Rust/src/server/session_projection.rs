//! H53/H57 retain one logical seat while H43 owns its live ship.
//! C# Server.ReconnectGrace.cs:225-228,350-449; Combat.cs:2140-2156.
use super::world::RuntimeWorld;
use crate::session::{join::engine::JoinSession, resume::ResumeSession};
/// H57 parking/expiry reads the same H54 ownership as the active mission.
/// C# ReconnectGrace.cs:46-50; native fsmission.cpp:895-913,1046-1057.
pub fn ownership(join: &JoinSession, resume: &mut ResumeSession, live: &super::live::LiveWorld) {
    let snapshot = join.snapshot();
    if let Some(mission) = resume.missions.get_mut(&snapshot.cookie) {
        mission.owner_side = live.state.owner_side;
    }
    for side in snapshot.sides {
        if let Some(view) = resume.sides.get_mut(&side.id) {
            view.leader = side.leader_ship_id;
        }
    }
}
pub fn npcs(join: &mut JoinSession, live: &mut super::live::LiveWorld) {
    let views = live.state.production_views();
    let known: Vec<_> = live
        .state
        .production
        .npcs
        .values()
        .map(|n| n.wire)
        .collect();
    let fresh = std::mem::take(&mut live.state.production.fresh);
    let (world, latch) = join.live_world_projection_mut();
    world.npcs.retain(|n| !known.contains(&n.id));
    world.npcs.extend(views);
    // A newly allocated incarnation drops stale per-wire latches before its
    // creation announcement is recorded for the active mission peers.
    latch.retain(|(_, id)| !fresh.contains(id));
    for &id in &fresh {
        for &(_, peer) in &live.state.peer_economy.bindings {
            if !live.state.peer_economy.parked.contains(&peer) {
                latch.insert((peer, id));
            }
        }
    }
}
pub fn refresh(join: &mut JoinSession, resume: &mut ResumeSession, world: &mut RuntimeWorld) {
    npcs(join, &mut world.live);
    ownership(join, resume, &world.live);
    for actor in &world.session.flight.actors {
        let Some(peer) = actor.peer else {
            continue;
        };
        let Some(ship) = world.live.state.ships.ship(actor.ship) else {
            continue;
        };
        let wire = actor.wire_id;
        let station = ship.station.and_then(|id| {
            world
                .live
                .state
                .static_views()
                .find(|s| s.identity == id)
                .map(|s| s.wire_id)
        });
        if let Some(view) = join.seat_view_mut(peer) {
            view.side_id = ship.side.unwrap_or(-1);
            view.sector_id = ship.sector.unwrap_or(-1);
            view.station_id = station.unwrap_or(-1);
            view.hull_id = ship.equipment.hull.hull_id;
            view.money = world
                .live
                .state
                .wallets
                .get(&actor.ship)
                .copied()
                .unwrap_or(0);
            view.position_bits = ship.position.0.map(f32::to_bits);
            if let Some(score) = world
                .live
                .state
                .host
                .as_ref()
                .and_then(|h| h.scores.get(&peer))
            {
                view.score.kills = score.kills.clamp(i16::MIN.into(), i16::MAX.into()) as i16;
                view.score.deaths = score.deaths.clamp(i16::MIN.into(), i16::MAX.into()) as i16;
                view.score.ejections =
                    score.ejections.clamp(i16::MIN.into(), i16::MAX.into()) as i16;
            }
        }
        if let Some(view) = resume.ships.get_mut(&wire) {
            view.wallet = i64::from(
                world
                    .live
                    .state
                    .wallets
                    .get(&actor.ship)
                    .copied()
                    .unwrap_or(0),
            );
            view.side = ship.side;
            view.sector = ship.sector;
            view.station = station;
            view.hull = ship.equipment.hull.hull_id;
            view.state_m = ship.equipment.state_m as u16;
            view.controls_neutral = ship.equipment.inputs.controls.axes == [0.; 3]
                && ship.equipment.inputs.controls.throttle == -1.;
        }
    }
}
