//! C# factory-to-codec glue. Native layouts: Inc/Messages.h:131-135,418-426,
//! 547-557,597-601,630-642,917-928; Igc/igc.h:2423-2485.
use super::{Missile, Ship, Shot, Source, World};
use crate::wire::{
    compact::{ControlAxis, Fractions, OrientationQ, Percent, TurnRate, Velocity},
    export::ShipExport,
    messages::SingleShipUpdate,
    messages_001_035::{ProjectileInstance, ProjectileInstanceBody},
    messages_070_112::{MissileDestroyed, ShipStatus},
};
use std::borrow::Cow;

pub(super) fn identity(out: &mut Vec<u8>, ship: &Ship, seeing: Option<i16>) {
    out.resize(64 + ship.parts.len(), 0);
    ShipExport {
        hull_id: ship.hull_id,
        ship_id: ship.view.pose.id,
        side_id: ship.view.side.or(seeing).unwrap_or(-1),
        pilot_type: 10,
        name: ship.name,
        parts: Cow::Borrowed(&ship.parts),
    }
    .encode(out)
    .expect("H61 ship identity");
}
pub(super) fn status(out: &mut Vec<u8>, ship: &Ship) {
    out.resize(24, 0);
    ShipStatus {
        ship_id: ship.view.pose.id,
        hull_id: ship.hull_id,
        sector_id: ship.view.sector,
        station_id: -1,
        parent_id: -1,
        bitfield: 3,
        state_time: 0,
    }
    .encode(out)
    .expect("spotted status");
}
pub(super) fn single(out: &mut Vec<u8>, ship: &Ship, tick: u32) {
    let p = ship.view.pose;
    out.resize(56, 0);
    SingleShipUpdate {
        ot_target: 0,
        oid_target: p.id,
        ship_id: p.id,
        state_m: p.state,
        yaw: ControlAxis::from_axis(p.controls[0]),
        pitch: ControlAxis::from_axis(p.controls[1]),
        roll: ControlAxis::from_axis(p.controls[2]),
        throttle: ControlAxis::from_axis(p.controls[3]),
        time: tick,
        position: p.position,
        orientation: OrientationQ::from_basis(p.orientation),
        velocity: Velocity::from_vector(p.velocity),
        yaw_rate: TurnRate::from_rate(p.turn_rates[0]),
        pitch_rate: TurnRate::from_rate(p.turn_rates[1]),
        roll_rate: TurnRate::from_rate(p.turn_rates[2]),
        fractions: Fractions::from_fractions([p.hull, p.shield, p.ammo, p.fuel, p.energy, p.ore]),
        power: Percent::from_fraction(p.power),
        is_ripcording: ship.view.ripcord,
    }
    .encode(out)
    .expect("emission pose");
}
pub(super) fn launcher(world: &World, source: Source) -> (i16, i16) {
    match source {
        Source::Ship(s) => (world.ships[s].view.pose.id, 0),
        Source::Probe(p) => (world.probes[p].id, 4),
        Source::Static { .. } => (-1, -1),
    }
}
pub(super) fn shot(out: &mut Vec<u8>, world: &World, shot: &Shot, tick: u32) {
    let (id, kind) = launcher(world, shot.source);
    out.resize(if kind == 0 { 54 } else { 56 }, 0);
    ProjectileInstance {
        body: ProjectileInstanceBody {
            time_create: tick,
            projectile_type_id: shot.type_id,
            forward: shot.forward,
            velocity: shot.velocity,
            lifespan: shot.lifespan,
            position: shot.position,
            launcher_id: id,
        },
        launcher_type: kind,
    }
    .encode(out)
    .expect("shot");
}
pub(super) fn array(out: &mut Vec<u8>, fmid: u16, count: usize, stride: usize) {
    let len = 8 + count * stride;
    assert!(len <= 65535, "periodic message exceeds C# wire limit");
    out.clear();
    out.resize(len, 0);
    u16_at(out, 0, len as u16);
    u16_at(out, 2, fmid);
    u16_at(out, 4, 8);
    u16_at(out, 6, (count * stride) as u16);
}
pub(super) fn u16_at(out: &mut [u8], at: usize, v: u16) {
    out[at..at + 2].copy_from_slice(&v.to_le_bytes());
}
pub(super) fn i16_at(out: &mut [u8], at: usize, v: i16) {
    u16_at(out, at, v as u16);
}
pub(super) fn f32_at(out: &mut [u8], at: usize, v: f32) {
    out[at..at + 4].copy_from_slice(&v.to_bits().to_le_bytes());
}
pub(super) fn vector(out: &mut [u8], at: usize, v: [f32; 3]) {
    for (j, x) in v.iter().enumerate() {
        f32_at(out, at + 4 * j, *x);
    }
}
pub(super) fn missile_launch(out: &mut Vec<u8>, world: &World, m: &Missile, tick: u32) {
    // FIRE_MISSILE's one 40-byte MissileLaunchData, existing H11 layout.
    out.clear();
    out.resize(72, 0);
    u16_at(out, 0, 72);
    u16_at(out, 2, 70);
    u16_at(out, 4, 32);
    u16_at(out, 6, 40);
    f32_at(out, 8, m.lock);
    out[12..16].copy_from_slice(&tick.to_le_bytes());
    i16_at(out, 16, m.type_id);
    i16_at(
        out,
        18,
        world.ships[m.launcher.expect("launcher")].view.pose.id,
    );
    i16_at(out, 20, m.sector);
    out[24..28].copy_from_slice(&m.target_type.to_le_bytes());
    i16_at(out, 28, m.target_id);
    out[30] = u8::from(m.dud);
    vector(out, 32, m.position);
    vector(out, 44, m.forward);
    vector(out, 56, m.velocity);
    i16_at(out, 68, m.id);
}
pub(super) fn missile_destroyed(out: &mut Vec<u8>, m: &Missile) {
    out.resize(20, 0);
    MissileDestroyed {
        position: m.position,
        cluster_id: m.sector,
        missile_id: m.id,
    }
    .encode(out)
    .expect("missile destroyed");
}
