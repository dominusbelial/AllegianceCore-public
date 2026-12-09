//! Wire packing delegates to H09 codecs. Native Igc/igc.h:2423-2485,
//! Inc/Messages.h:583-588,890-905; FedSrv/fsship.cpp:542,807 (ripcord).
use super::Ship;
use crate::wire::compact::{
    ControlAxis, Fractions, OrientationQ, Percent, PositionDelta, TurnRate, TurretUpdateRecord,
    Velocity,
};
use crate::wire::messages::SingleShipUpdate;

pub(super) fn heavy(s: &Ship, tick: u32, out: &mut [u8; 39]) {
    let mut p = s.pose;
    p.time = tick;
    p.ammo = 1.;
    p.fuel = 1.;
    p.energy = 1.;
    p.heavy_record(tick, p.position)
        .encode(out)
        .expect("fixed heavy record");
}
// C# MiningMask = 2048 * CoastButton(8) = 0x4000 (P255). Native
// igc.h:822 uses CoastButton=4 / 0x2000; preserve the shipped C# policy.
pub(super) fn single(s: &Ship, tick: u32, owner: bool, out: &mut [u8; 56]) {
    let p = s.pose;
    SingleShipUpdate {
        ot_target: 0,
        oid_target: p.id,
        ship_id: p.id,
        state_m: p.state | if owner && s.mining { 0x4000 } else { 0 },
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
        fractions: Fractions::from_fractions([
            p.hull,
            p.shield,
            p.ammo,
            if owner { s.owner_fuel } else { 1. },
            p.energy,
            p.ore,
        ]),
        power: Percent::from_fraction(p.power),
        is_ripcording: s.ripcord,
    }
    .encode(out)
    .expect("fixed single record");
}
fn u16_at(out: &mut [u8], at: usize, n: usize) {
    out[at..at + 2].copy_from_slice(&(n as u16).to_le_bytes());
}
#[allow(clippy::too_many_arguments)]
pub(super) fn ranked(
    out: &mut Vec<u8>,
    ships: &[Ship],
    selected: &[usize],
    light: &[usize],
    active: &[usize],
    inactive: &[usize],
    cache: &[[u8; 39]],
    source: &Ship,
    target: Option<usize>,
    tick: u32,
    tick_hz: i32,
    target_fractions: [u8; 2],
) -> Result<(), &'static str> {
    let length = 36 + active.len() * 16 + selected.len() * 39;
    let has_light = !light.is_empty() || !inactive.is_empty();
    let light_length = if has_light {
        12 + inactive.len() * 2 + light.len() * 8
    } else {
        0
    };
    if length > 65535 || light_length > 65535 {
        return Err("Heavy pose message exceeds wire length");
    }
    out.clear();
    out.resize(length + light_length, 0);
    u16_at(out, 0, length);
    u16_at(out, 2, 176);
    u16_at(out, 4, 36);
    u16_at(out, 6, active.len() * 16);
    u16_at(out, 8, 36 + active.len() * 16);
    u16_at(out, 10, selected.len() * 39);
    out[12..16].copy_from_slice(&tick.to_le_bytes());
    for (i, x) in source.pose.position.iter().enumerate() {
        out[16 + 4 * i..20 + 4 * i].copy_from_slice(&x.to_le_bytes());
    }
    let f = target.map_or(target_fractions, |i| {
        let t = &ships[ships[i].parent.unwrap_or(i)];
        [
            Percent::from_fraction(t.pose.hull).raw(),
            if t.has_shield {
                Percent::from_fraction(t.pose.shield).raw()
            } else {
                255
            },
        ]
    });
    out[28..30].copy_from_slice(&f);
    Fractions::from_fractions([
        source.pose.hull,
        source.pose.shield,
        1.,
        1.,
        1.,
        source.pose.ore,
    ])
    .write(out, 30);
    let mut at = 36;
    for &i in active {
        let r = ships[i].relay.expect("active relay");
        let time = (r.time as f64 * (tick_hz.max(1) as f64 / 1000.)).round_ties_even() as u32;
        let c = r.controls;
        let axes = [c.axes[0], c.axes[1], c.axes[2], c.throttle];
        TurretUpdateRecord::from(
            ships[i].pose.id,
            tick,
            time,
            axes,
            std::array::from_fn(|i| r.orientation.0[i / 3][i % 3]),
        )
        .encode(&mut out[at..])
        .expect("turret record");
        at += 16;
    }
    for &i in selected {
        out[at..at + 39].copy_from_slice(&cache[i]);
        PositionDelta::from_position(source.pose.position, ships[i].pose.position)
            .write(out, at + 10);
        at += 39;
    }
    if has_light {
        let b = &mut out[length..];
        u16_at(b, 0, light_length);
        u16_at(b, 2, 175);
        u16_at(b, 4, 12);
        u16_at(b, 6, inactive.len() * 2);
        u16_at(b, 8, 12 + inactive.len() * 2);
        u16_at(b, 10, light.len() * 8);
        let mut at = 12;
        for &i in inactive {
            b[at..at + 2].copy_from_slice(&ships[i].pose.id.to_le_bytes());
            at += 2;
        }
        for &i in light {
            b[at..at + 8].copy_from_slice(&cache[i][..8]);
            at += 8;
        }
    }
    Ok(())
}
