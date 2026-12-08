use super::{ProjectileType, normalize};
use crate::{
    data::{core_parts::Equipment, net_random::NetRandom},
    sim::{
        equipment,
        motion::{Orientation, Vector},
    },
};

/// Mission-owned RNG. Two NextDouble draws per dispersed shot, none otherwise.
/// C# seeded System.Random (port policy); native weaponIGC.cpp:259-264.
pub trait SpreadRandom {
    fn next_double(&mut self) -> f64;
}
impl SpreadRandom for NetRandom {
    fn next_double(&mut self) -> f64 {
        NetRandom::next_double(self)
    }
}

#[derive(Clone, Copy, Debug)]
pub struct AimTarget {
    pub position: Vector,
    pub velocity: Vector,
}
/// Immutable resolved mount metadata. Muzzle is hull-local, aim is gunner-local
/// world orientation when occupied; position always uses the carrier orientation.
#[derive(Clone, Copy, Debug)]
pub struct Mount {
    pub mount: u8,
    pub projectile: ProjectileType,
    pub dispersion: f32,
    pub muzzle: Vector,
    pub carrier_position: Vector,
    pub gunner: Option<Orientation>,
    pub gunner_firing: bool,
    /// Caller resolves the C# same-sector command-target gate, blast only.
    pub target: Option<AimTarget>,
    pub speed_ammo: f32,
    pub lifespan_energy: f32,
}
#[derive(Clone, Copy, Debug)]
pub struct Shot {
    pub part_id: i16,
    pub mount: u8,
    pub scheduled: f64,
    /// C# constructs at Update(now), native at nextFire (explicit port policy).
    pub born: f64,
    pub position: Vector,
    pub velocity: Vector,
    pub forward: Vector,
    pub lifespan: f32,
    pub projectile: ProjectileType,
}
pub trait ShotSink {
    /// A creation callback can change a gunner's orientation between shots.
    /// C# keeps a live Orientation reference; owners with mutable aim override
    /// this read while ordinary immutable burst contexts use the supplied pose.
    fn aim(&self, supplied: Orientation) -> Orientation {
        supplied
    }
    fn spawn(&mut self, shot: Shot);
}

fn selected(ship: &equipment::Ship, mount: &Mount) -> bool {
    if ship
        .hull
        .hardpoints
        .get(mount.mount as usize)
        .is_some_and(|h| !h.fixed)
    {
        mount.gunner.is_some() && mount.gunner_firing
    } else {
        ship.state_m & 32768 != 0
            || (ship.state_m & 16384 != 0 && i32::from(mount.mount) == ship.state_m & 3)
    }
}

/// Full Weapon.Update/FireWeapon using H40's actual mounted state and pools.
/// Igc/weaponIGC.h:30-63,103-128; weaponIGC.cpp:142-348. Kept here because
/// H40 deliberately has no shot callback; its fixed interface stays untouched.
/// Call this leg IN PLACE OF H40 update_mounted_weapons, never in addition.
pub fn update_weapon(
    ship: &mut equipment::Ship,
    index: usize,
    mount: Mount,
    now: f64,
    rng: &mut impl SpreadRandom,
    sink: &mut impl ShotSink,
) {
    let Some(wt) = ship.parts[index].weapon_type else {
        return;
    };
    let Some(mut state) = ship.parts[index].weapon else {
        return;
    };
    if ship.parts[index].mounted_fraction < 1.0 {
        state.firing_shot = false;
        state.firing_burst = false;
        ship.parts[index].weapon = Some(state);
        return;
    }
    let mut is_selected = selected(ship, &mount);
    if !state.active && is_selected {
        state.next_fire = ship.last_update + wt.dtime_burst as f64;
        state.active = true;
    }
    if !state.active {
        state.firing_shot = false;
        state.firing_burst = false;
        ship.parts[index].weapon = Some(state);
        return;
    }
    let mut fired = false;
    if state.next_fire < now {
        if state.next_fire < ship.last_update {
            state.next_fire = ship.last_update;
        }
        let mut energy = ship.energy;
        if energy >= wt.energy_per_shot {
            let rate = ship.hull.recharge_rate.value();
            let mut deficit = (state.next_fire - now) as f32 * rate;
            let mut ammo = ship.ammo;
            let ammo_start = ammo;
            if ammo > 0 || wt.c_ammo_per_shot == 0 {
                fired = true;
                let k = ship.kinematics;
                let aim = mount.gunner.unwrap_or(k.orientation);
                let muzzle = mount.carrier_position + k.orientation.times(mount.muzzle);
                let mut speed = mount.projectile.speed;
                if wt.c_ammo_per_shot != 0 {
                    speed *= mount.speed_ammo;
                }
                let mut lifespan = mount.projectile.lifespan;
                if wt.energy_per_shot != 0.0 {
                    lifespan *= mount.lifespan_energy;
                }
                let mut shots = if is_selected { 10 } else { 0 };
                loop {
                    if energy + deficit < wt.energy_per_shot {
                        state.next_fire +=
                            ((wt.energy_per_shot - (energy + deficit)) / rate) as f64;
                    }
                    let aim = sink.aim(aim);
                    let mut forward = aim.forward();
                    if mount.dispersion != 0.0 {
                        let r = 0.0 + (rng.next_double() * mount.dispersion as f64) as f32;
                        let a =
                            0.0 + (rng.next_double() * (2.0 * std::f32::consts::PI) as f64) as f32;
                        forward = normalize(
                            forward
                                + (Vector(aim.0[0]) * (r * a.cos())
                                    + Vector(aim.0[1]) * (r * a.sin())),
                        );
                    }
                    let mut velocity = forward * speed;
                    if !mount.projectile.absolute {
                        velocity = velocity + k.velocity;
                    }
                    let position =
                        muzzle + k.velocity * (state.next_fire - ship.last_update) as f32;
                    let mut shot_lifespan = lifespan;
                    if mount.projectile.blast_power != 0.0
                        && let Some(target) = mount.target
                    {
                        let dv = target.velocity - velocity;
                        let dv2 = dv.length_squared();
                        if dv2 != 0.0 {
                            let dp = position - target.position;
                            let t =
                                (dv.0[0] * dp.0[0] + dv.0[1] * dp.0[1] + dv.0[2] * dp.0[2]) / dv2;
                            shot_lifespan = if t > lifespan {
                                lifespan
                            } else if t < 0.1 {
                                0.1
                            } else {
                                t
                            };
                        }
                    }
                    sink.spawn(Shot {
                        part_id: ship.parts[index].part_id,
                        mount: mount.mount,
                        scheduled: state.next_fire,
                        born: now,
                        position,
                        velocity,
                        forward,
                        lifespan: shot_lifespan,
                        projectile: mount.projectile,
                    });
                    deficit += rate * wt.dtime_burst;
                    energy -= wt.energy_per_shot;
                    ammo = ammo.wrapping_sub(wt.c_ammo_per_shot);
                    state.next_fire += wt.dtime_burst as f64;
                    let more = shots > 0
                        && state.next_fire < now
                        && energy + deficit >= wt.energy_per_shot
                        && ammo > 0;
                    shots -= 1;
                    if !more {
                        break;
                    }
                }
                ship.ammo = if ammo > 0 { ammo } else { 0 };
                if ammo_start > 0 && ammo == 0 && wt.c_ammo_per_shot != 0 {
                    ship.try_auto_reload_ammo(now);
                }
                if ammo == 0 && wt.c_ammo_per_shot != 0 {
                    is_selected = false;
                }
                ship.energy = energy;
            }
        }
        if !is_selected {
            state.active = false;
            state.firing_burst = false;
            state.firing_shot = false;
        }
    }
    state.firing_shot = fired;
    state.firing_burst = ship.energy >= wt.energy_per_shot
        && ship.ammo as i32 >= wt.c_ammo_per_shot as i32
        && (state.firing_burst || (state.active && state.firing_shot));
    ship.parts[index].weapon = Some(state);
}

/// Ship.cs:917-968: selected fixed first, descending cyclic fixed mounts,
/// then stable ascending turrets; no per-tick allocation after warmup.
#[derive(Default)]
pub struct WeaponScratch {
    turrets: Vec<usize>,
}
impl WeaponScratch {
    pub fn new(capacity: usize) -> Self {
        Self {
            turrets: Vec::with_capacity(capacity),
        }
    }
    pub fn update(
        &mut self,
        ship: &mut equipment::Ship,
        mounts: &[Mount],
        now: f64,
        rng: &mut impl SpreadRandom,
        sink: &mut impl ShotSink,
    ) {
        let n = ship.hull.max_fixed_weapons as i32;
        for i in (1..=n).rev() {
            let mount = ((i + (ship.state_m & 3)) % n) as u8;
            if let Some(idx) = ship.parts.iter().position(|p| {
                p.equipment == Equipment::Weapon && p.mount_id == mount && p.weapon.is_some()
            }) && let Some(m) = mounts.iter().find(|m| m.mount == mount)
            {
                update_weapon(ship, idx, *m, now, rng, sink);
            }
        }
        self.turrets.clear();
        for (i, p) in ship.parts.iter().enumerate() {
            if p.equipment == Equipment::Weapon && p.weapon.is_some() && p.mount_id as i32 >= n {
                self.turrets.push(i);
            }
        }
        for at in 1..self.turrets.len() {
            let mut j = at;
            while j > 0
                && ship.parts[self.turrets[j - 1]].mount_id > ship.parts[self.turrets[j]].mount_id
            {
                self.turrets.swap(j - 1, j);
                j -= 1;
            }
        }
        for &idx in &self.turrets {
            if let Some(m) = mounts.iter().find(|m| m.mount == ship.parts[idx].mount_id) {
                update_weapon(ship, idx, *m, now, rng, sink);
            }
        }
    }
}
