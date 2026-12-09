//! Native shipIGC.cpp:3139-3210,3244-3297,3349-3392 and fsship.cpp:1173-1223.
//! C# replay/same-instant/speed/travel limits are deliberate port policies.
use super::*;
use crate::wire::compact::{ControlAxis, Fractions, OrientationQ, Percent, TurnRate, Velocity};
impl FlightSession {
    #[allow(clippy::too_many_arguments)]
    pub(super) fn ship_pose(
        &mut self,
        i: usize,
        u: a::ShipUpdate,
        world: &mut dock::World,
        transit: &mut transit::Transit,
        site: &mut impl Site,
        scripted: &mut bool,
        saved: &mut (Controls, i32),
    ) -> Outcome {
        let id = self.actors[i].ship;
        let started = world.started;
        let ship = world.ship_mut(id).unwrap();
        if ship.mission.is_none() || !started {
            return Outcome::NotStarted;
        }
        if ship.parent.is_some() {
            return Outcome::Boarded;
        }
        if ship.sector.is_none() || ship.station.is_some() {
            return Outcome::NotFlying;
        }
        let c = controls(u.yaw, u.pitch, u.roll, u.throttle);
        if u.time == 0 {
            if !*scripted {
                *saved = (ship.equipment.inputs.controls, ship.equipment.state_m);
            }
            *scripted = true;
            ship.equipment.inputs.controls = c;
            ship.equipment.state_m = u.state_m as i32;
            return Outcome::Accepted;
        }
        let pu = &mut self.actors[i].pose;
        if pu.cookie != u.cookie {
            if *scripted && !pu.native_client {
                ship.equipment.inputs.controls = saved.0;
                ship.equipment.state_m = saved.1;
            }
            return Outcome::Cookie;
        }
        if !*scripted {
            pu.native_client = true;
        }
        let server_flown = *scripted && !pu.native_client;
        let result = self.process_pose(i, u, world, transit, site, server_flown);
        if server_flown {
            let eq = &mut world.ship_mut(id).unwrap().equipment;
            eq.inputs.controls = saved.0;
            eq.state_m = saved.1;
        }
        result
    }
    // Keep the C# comparisons (including NaN behavior) and named gate shape.
    #[allow(clippy::manual_range_contains, clippy::nonminimal_bool)]
    fn process_pose(
        &mut self,
        i: usize,
        u: a::ShipUpdate,
        w: &mut dock::World,
        transit: &mut transit::Transit,
        site: &mut impl Site,
        server_flown: bool,
    ) -> Outcome {
        let a = &mut self.actors[i];
        let pu = &mut a.pose;
        if u.time != u.payload_time || (pu.has_client_time && u.payload_time <= pu.last_client_time)
        {
            return Outcome::Replay;
        }
        if pu.last_pose_at == self.now {
            return Outcome::SameTick;
        }
        let ship = w.ship_mut(a.ship).unwrap();
        let eq = &mut ship.equipment;
        eq.inputs.ripcording = transit.flight(a.ship).is_some_and(|f| f.ripcord.is_some());
        eq.inputs.controls = controls(u.yaw, u.pitch, u.roll, u.throttle);
        eq.state_m = u.state_m as i32;
        let dt = (self.now - u.time as f64 / 1000.0) as f32;
        if dt < -1.5 || dt > 1.5 {
            return Outcome::OutOfDate;
        }
        let position = Vector(u.position);
        let l = position.length_squared();
        // NaN is invalid; inclusive time endpoints match C# pilot validation.
        if !(l > 0.0 && l < 90000.0 * 90000.0)
            && !(self.local_training && a.orders.training && position == Vector::ZERO)
        {
            return Outcome::Invalid;
        }
        let mut p = position;
        let mut k = motion::Kinematics {
            velocity: Vector(u.velocity.vector()),
            orientation: orientation(u.orientation),
            turn_rates: [u.yaw_rate.rate(), u.pitch_rate.rate(), u.roll_rate.rate()],
        };
        let max_speed = max(movement_limit(eq), eq.kinematics.velocity.length());
        replay(eq, dt, &mut p, &mut k, server_flown);
        if !server_flown {
            eq.kinematics.turn_rates = k.turn_rates;
        }
        let replayed = k.velocity.length();
        let rounding = 0.125 + max_speed * 3.0f32.sqrt() / 480.0;
        let legal_velocity = finite(k.velocity) && replayed <= max_speed + rounding;
        if legal_velocity && replayed > max_speed {
            k.velocity = k.velocity * ((max_speed * 0.999999) / replayed);
        }
        if !pu.has_anchor {
            pu.has_anchor = true;
            pu.anchor = ship.position;
            pu.budget_at = self.now;
            pu.credit = 20.0 + max_speed * dt.abs();
        }
        let elapsed = (self.now - pu.budget_at).max(0.0) as f32;
        let cap = max_speed * max(1.5, elapsed) + 20.0;
        pu.credit = min(cap, pu.credit + max_speed * elapsed);
        pu.budget_at = self.now;
        let travel = (p - pu.anchor).length();
        let envelope = 20.0 + max_speed * min(1.5, elapsed + dt.abs());
        if !server_flown {
            eq.kinematics.orientation = k.orientation;
        }
        let distance = (ship.position - p).length_squared();
        if legal_velocity
            && finite(p)
            && k.velocity.length() <= max_speed
            && distance < envelope * envelope
            && travel <= pu.credit
        {
            pu.accepted += 1;
            pu.has_client_time = true;
            pu.last_client_time = u.payload_time;
            pu.last_pose_at = self.now;
            pu.credit -= travel;
            pu.anchor = p;
            if !server_flown {
                ship.position = p;
                eq.kinematics.velocity = k.velocity;
            }
            if let Some(f) = transit.flight_mut(a.ship) {
                f.accepted_update(w.mission_time);
            }
            Outcome::Accepted
        } else {
            pu.rejected += 1;
            pu.last_pose_at = self.now;
            pu.anchor = ship.position;
            let cookie = pu.next_cookie(false);
            let reset = d::ShipReset {
                ship: server_record(a, ship, self.tick),
                cookie,
            };
            let mut msg = [0u8; 52];
            reset.encode(&mut msg).expect("fixed SHIP_RESET");
            let mut packet = [0u8; 56];
            frame::pack_into(&[&msg], &mut packet).expect("fixed reset packet");
            site.send(a.peer.unwrap(), &packet);
            Outcome::Corrected
        }
    }
    pub(super) fn turret_pose(
        &mut self,
        i: usize,
        u: b::ActiveTurretUpdate,
        w: &mut dock::World,
        _site: &mut impl Site,
    ) -> Outcome {
        let id = self.actors[i].ship;
        if !turret_gate(w, id) {
            return Outcome::NotFlying;
        }
        let pu = &mut self.actors[i].pose;
        if pu.has_client_time && u.atu_time <= pu.last_client_time {
            return Outcome::Replay;
        }
        let ship = w.ship_mut(id).unwrap();
        let eq = &mut ship.equipment;
        let time = u.atu_time as f64 / 1000.0;
        let dt = eq.last_update - time;
        if !(dt < 1.5 && dt > -1.5) {
            return Outcome::OutOfDate;
        }
        pu.has_client_time = true;
        pu.last_client_time = u.atu_time;
        eq.state_m = transit::WEAPONS;
        eq.inputs.controls = controls(u.yaw, u.pitch, u.roll, u.throttle);
        let mut k = eq.kinematics;
        k.orientation = orientation(u.orientation);
        let n = 1 + (dt as f32).abs().div_euclid(0.25) as i32;
        let mut this = time;
        for j in 1..=n {
            let next = time + dt * (j as f32 / n as f32) as f64;
            motion::turret_move(eq.inputs.controls, &mut k, this, next);
            this = next;
        }
        eq.kinematics.orientation = k.orientation;
        eq.kinematics.turn_rates = k.turn_rates;
        // C# atu.Orientation re-decodes its immutable bytes when the persistent
        // relay is captured. It retains the REPORTED attitude, while the live
        // gunner receives the caught-up attitude above (P803/P822).
        let relay = TurretRelay {
            time: u.atu_time,
            controls: eq.inputs.controls,
            orientation: orientation(u.orientation),
        };
        self.actors[i].last_turret = Some(relay);
        self.actors[i].turret_relay = Some(relay);
        Outcome::Accepted
    }
    pub(super) fn inactive_turret(&mut self, i: usize, w: &mut dock::World) -> Outcome {
        let id = self.actors[i].ship;
        if !turret_gate(w, id) {
            return Outcome::NotFlying;
        }
        w.ship_mut(id).unwrap().equipment.state_m = 0;
        self.actors[i].turret_relay = None;
        Outcome::Accepted
    }
}
fn turret_gate(w: &dock::World, id: u64) -> bool {
    w.started
        && w.ship(id).is_some_and(|s| {
            s.mission.is_some()
                && s.station.is_none()
                && s.sector.is_some()
                && s.turret.is_some()
                && s.parent
                    .and_then(|p| w.ship(p))
                    .is_some_and(|p| p.station.is_none())
        })
}
/// Ship.MovementSpeedLimit includes authorized afterburner momentum.
fn movement_limit(eq: &crate::sim::equipment::Ship) -> f32 {
    let h = eq.inputs.hull;
    let boost = eq
        .afterburner
        .filter(|a| {
            a.mounted_fraction >= 1.0
                && ((eq.state_m & motion::buttons::AFTERBURNER != 0 && eq.fuel > 0.0)
                    || a.power > 0.0)
        })
        .map_or(0.0, |a| a.max_thrust);
    let ratio = if h.thrust > 0.0 {
        boost / h.thrust
    } else {
        0.0
    };
    max(0.0, h.max_speed) * (1.0 + max(0.0, ratio)) * 1.1 + 1.0
}
fn replay(
    eq: &mut crate::sim::equipment::Ship,
    dt: f32,
    p: &mut Vector,
    k: &mut motion::Kinematics,
    preserve: bool,
) {
    if dt <= 0.0 {
        *p = *p + k.velocity * dt;
        k.orientation.roll(-k.turn_rates[2] * dt);
        k.orientation.pitch(k.turn_rates[1] * dt);
        k.orientation.yaw(-k.turn_rates[0] * dt);
        k.orientation.renormalize();
        return;
    }
    let before = eq.afterburner;
    let n = 1 + (dt / 0.25) as i32;
    let mut elapsed = 0.0;
    for j in 1..=n {
        let next = dt * (j as f32 / n as f32);
        let step = next - elapsed;
        eq.update_afterburner(step, false);
        let mut inputs = eq.inputs_with(eq.inputs.hull);
        inputs.ripcording = eq.inputs.ripcording;
        motion::step(&inputs, k, step);
        *p = *p + k.velocity * step;
        elapsed = next;
    }
    if preserve {
        eq.afterburner = before;
    }
}
fn server_record(a: &Actor, s: &dock::Ship, tick: u32) -> d::ServerShipUpdateRecord {
    let eq = &s.equipment;
    let c = eq.inputs.controls;
    let max_energy = eq.effective_max_energy();
    d::ServerShipUpdateRecord {
        ship_id: a.wire_id,
        state_m: eq.state_m as u16,
        yaw: ControlAxis::from_axis(c.axes[0]),
        pitch: ControlAxis::from_axis(c.axes[1]),
        roll: ControlAxis::from_axis(c.axes[2]),
        throttle: ControlAxis::from_axis(c.throttle),
        time: tick,
        position: s.position.0,
        orientation: OrientationQ::from_basis(std::array::from_fn(|i| {
            eq.kinematics.orientation.0[i / 3][i % 3]
        })),
        velocity: Velocity::from_vector(eq.kinematics.velocity.0),
        yaw_rate: TurnRate::from_rate(eq.kinematics.turn_rates[0]),
        pitch_rate: TurnRate::from_rate(eq.kinematics.turn_rates[1]),
        roll_rate: TurnRate::from_rate(eq.kinematics.turn_rates[2]),
        fractions: Fractions::from_fractions([
            s.fraction.clamp(0.0, 1.0),
            eq.shield_fraction.clamp(0.0, 1.0),
            if eq.hull.max_ammo > 0 {
                eq.ammo as f32 / eq.hull.max_ammo as f32
            } else {
                0.0
            },
            1.0,
            if max_energy > 0.0 {
                eq.energy / max_energy
            } else {
                0.0
            },
            a.ore_fraction,
        ]),
        power: Percent::from_raw(0),
    }
}
