//! Live-to-H61/H62/H63 scalar boundary, after simulation and before encoding.
//! C# Server.Broadcast.cs:405-550, ServerShipUpdate.cs:114-178,
//! Server.Combat.cs:17-73; native FedSrv.CPP:3774-4196,4237-4254.
use super::*;
use crate::broadcast::{events, export};

pub fn refresh(
    live: &LiveWorld,
    output: &mut events::World,
    exports: &mut export::World,
    tick: u32,
    now: f64,
    session: Option<&super::session::Session>,
) {
    for (index, view) in output.ships.iter_mut().enumerate() {
        let binding = session.and_then(|session| {
            output
                .peers
                .iter()
                .find(|peer| peer.ship == index)
                .and_then(|peer| session.binding(peer.id))
        });
        let actor = if let Some(key) = binding {
            view.view.identity = key.identity;
            if key.world == live.state.key {
                live.state
                    .actors
                    .iter()
                    .find(|actor| actor.identity == key.identity)
            } else {
                None
            }
        } else {
            live.state.actor(view.view.pose.id)
        };
        let Some(actor) = actor else {
            view.view.dead = true;
            view.view.pose.hull = 0.0;
            continue;
        };
        let Some(ship) = live.state.ships.ship(actor.identity) else {
            view.view.dead = true;
            continue;
        };
        let eq = &ship.equipment;
        view.view.identity = actor.identity;
        view.view.ordinal = actor.model_order;
        view.view.mission = live.state.key.cookie;
        view.view.side = ship.side;
        view.view.sector = ship.sector.unwrap_or(-1);
        view.view.dead = ship.dead();
        view.station_id = ship.station.and_then(|id| {
            live.state
                .static_models
                .iter()
                .find(|s| s.identity == id)
                .map(|s| s.wire_id)
        });
        view.view.docked = view.station_id.is_some();
        view.view.cloaked = eq.cloaking < 1.0;
        view.view.npc = !ship.peer;
        view.view.has_shield = super::ships::ready_shield(&live.state.core, eq).is_some();
        view.view.seen_sides = (0..6).fold(0, |mask, side| {
            mask | (u64::from(live.state.visibility[actor.visibility].seen_by_side(side)) << side)
        });
        view.hull_id = eq.hull.hull_id;
        view.cloaking = eq.cloaking;
        view.warning = actor.warning;
        view.pilot_type = i16::from(ship.pilot_type);
        view.capabilities = eq.hull.habm_capabilities.0;
        view.speed_limit = actor.stats.max_speed;
        let p = &mut view.view.pose;
        p.state = eq.state_m as u16;
        p.time = tick;
        p.position = ship.position.0;
        p.velocity = eq.kinematics.velocity.0;
        p.orientation = std::array::from_fn(|i| eq.kinematics.orientation.0[i / 3][i % 3]);
        p.turn_rates = eq.kinematics.turn_rates;
        p.controls = [
            eq.inputs.controls.axes[0],
            eq.inputs.controls.axes[1],
            eq.inputs.controls.axes[2],
            eq.inputs.controls.throttle,
        ];
        p.hull = ship.fraction;
        p.shield = eq.shield_fraction;
        p.ammo = if eq.hull.max_ammo > 0 {
            f32::from(eq.ammo) / f32::from(eq.hull.max_ammo)
        } else {
            0.0
        };
        p.fuel = 1.0;
        p.energy = if eq.effective_max_energy() > 0.0 {
            eq.energy / eq.effective_max_energy()
        } else {
            0.0
        };
        p.ore = live
            .state
            .jobs
            .job(actor.identity)
            .map_or(0.0, |j| (j.ore / j.capacity).clamp(0.0, 1.0));
        p.power = eq.afterburner.map_or(0.0, |a| a.power);
        view.view.owner_fuel = ship.deadline.map_or(1.0, |deadline| {
            ((deadline - now) / ship.endurance).clamp(0.0, 1.0) as f32
        });
        view.parts.clear();
        for part in &eq.parts {
            view.parts.extend_from_slice(&part.part_id.to_le_bytes());
            view.parts.extend_from_slice(&part.amount.to_le_bytes());
            view.parts.push(part.mount_id);
        }
    }
    // H53 projected peers retain seat identity while flight supplies current
    // physical sector. Session side/owner projection is composed separately.
    for peer in &mut output.peers {
        peer.sector = output.ships[peer.ship].view.sector;
        peer.roster_sector = peer.sector;
    }
    for (index, view) in exports.ships.iter_mut().enumerate() {
        let Some(actor) = output.ships.get(index).and_then(|ship| {
            live.state
                .actors
                .iter()
                .find(|a| a.identity == ship.view.identity)
        }) else {
            view.alive = false;
            continue;
        };
        let Some(ship) = live.state.ships.ship(actor.identity) else {
            view.alive = false;
            continue;
        };
        view.side = ship.side;
        view.sector = ship.sector.unwrap_or(-1) as usize;
        view.hull_id = ship.equipment.hull.hull_id;
        view.kill_bonus = live
            .state
            .experience
            .get(&actor.identity)
            .copied()
            .unwrap_or(0.0);
        view.vis = live.state.visibility[actor.visibility].clone();
        view.cloaked = ship.equipment.cloaking < 1.0;
        view.npc = !ship.peer;
        view.parts = ship
            .equipment
            .parts
            .iter()
            .map(|p| export::encode::Part {
                part_id: p.part_id,
                amount: p.amount,
                mount_id: p.mount_id,
            })
            .collect();
    }
    for peer in &mut exports.peers {
        peer.sector = exports.ships[peer.ship].sector;
        peer.side = exports.ships[peer.ship].side;
    }
}

/// Canonical 47-byte server pose using only H09 field codecs. H53's launch
/// and H57 replay can use the same committed pose as periodic H62 output.
pub fn record(
    p: &crate::wire::compact::ShipWireSnapshot,
) -> crate::wire::messages_167_200::ServerShipUpdateRecord {
    use crate::wire::compact::{ControlAxis, Fractions, OrientationQ, Percent, TurnRate, Velocity};
    crate::wire::messages_167_200::ServerShipUpdateRecord {
        ship_id: p.id,
        state_m: p.state,
        yaw: ControlAxis::from_axis(p.controls[0]),
        pitch: ControlAxis::from_axis(p.controls[1]),
        roll: ControlAxis::from_axis(p.controls[2]),
        throttle: ControlAxis::from_axis(p.controls[3]),
        time: p.time,
        position: p.position,
        orientation: OrientationQ::from_basis(p.orientation),
        velocity: Velocity::from_vector(p.velocity),
        yaw_rate: TurnRate::from_rate(p.turn_rates[0]),
        pitch_rate: TurnRate::from_rate(p.turn_rates[1]),
        roll_rate: TurnRate::from_rate(p.turn_rates[2]),
        fractions: Fractions::from_fractions([p.hull, p.shield, p.ammo, p.fuel, p.energy, p.ore]),
        power: Percent::from_fraction(p.power),
    }
}
