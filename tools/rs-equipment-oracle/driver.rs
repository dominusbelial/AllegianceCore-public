//! Proof-only script/canonical IO for the RS-H40 equipment oracle, shared by
//! the offline Rust driver and the Rust tests. Mirrors Program.cs field for
//! field: same production call order (RS-H36 stage order for the tick legs,
//! H35's fixed motion interface), same raw-bit dump.
#![allow(dead_code)] // the sample binary uses every item; the test crate uses a subset.
use allegiance_server::{
    data::core_parts::{Equipment, F32, Hull, Part},
    sim::{
        equipment::{self, Ship as EquipmentShip},
        motion::{self, HullStats},
        stages::{self, Event, Mission, Model, ShipMotion},
    },
};
use serde_json::Value;
use std::fmt::Write;

pub fn float(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().expect("f32 bits") as u32)
}
fn floats<const N: usize>(v: &Value) -> [f32; N] {
    assert_eq!(v.as_array().unwrap().len(), N);
    std::array::from_fn(|k| float(&v[k]))
}
fn hex(s: &str) -> Vec<u8> {
    (0..s.len())
        .step_by(2)
        .map(|k| u8::from_str_radix(&s[k..k + 2], 16).unwrap())
        .collect()
}
fn f64bits(s: &str) -> f64 {
    f64::from_bits(u64::from_str_radix(s, 16).unwrap())
}
fn et(v: i32) -> Equipment {
    match v as i16 {
        0 => Equipment::ChaffLauncher,
        1 => Equipment::Weapon,
        2 => Equipment::Magazine,
        3 => Equipment::Dispenser,
        4 => Equipment::Shield,
        5 => Equipment::Cloak,
        6 => Equipment::Pack,
        7 => Equipment::Afterburner,
        other => panic!("equipment type {other}"),
    }
}

#[derive(Clone)]
pub struct Command {
    pub ship: usize,
    pub mode: Mode,
}
#[derive(Clone)]
pub enum Mode {
    Tick(f64),
    BenchTick,
    State(i32),
    Controls([f32; 4]),
    Mount {
        part: Vec<u8>,
        amount: i32,
        mount: i32,
        fraction: i32,
    },
    Unmount {
        et: Equipment,
        mount: u8,
    },
    Swap {
        et: Equipment,
        mount_old: u8,
        mount_new: u8,
    },
    Cargo {
        slot: usize,
        amount: i32,
    },
    ReloadEntry {
        mount: i8,
        transfer: i16,
    },
    AutoReload {
        ammo: bool,
        now: f64,
    },
    Reload {
        et: Equipment,
    },
    SetFuel(f32),
    SetEnergy(f32),
    SetAmmo(i32),
    SetShield(f32),
}
impl Command {
    pub fn parse(v: &Value) -> Self {
        let mode = v["mode"].as_str().unwrap();
        let ship = v["ship"].as_u64().unwrap() as usize;
        let g = |k: &str| v[k].as_i64().unwrap() as i32;
        let cmd = match mode {
            "tick" => Mode::Tick(f64bits(v["now"].as_str().unwrap())),
            "benchTick" => Mode::BenchTick,
            "state" => Mode::State(g("state")),
            "controls" => Mode::Controls(floats(&v["values"])),
            "mount" => Mode::Mount {
                part: hex(v["part"].as_str().unwrap()),
                amount: g("amount"),
                mount: g("mount"),
                // Absent fraction means a full mount, matching the C# driver.
                fraction: v
                    .get("fraction")
                    .map(|x| x.as_i64().unwrap() as i32)
                    .unwrap_or(240),
            },
            "unmount" => Mode::Unmount {
                et: et(g("et")),
                mount: g("mount") as u8,
            },
            "swap" => Mode::Swap {
                et: et(g("et")),
                mount_old: g("mountOld") as u8,
                mount_new: g("mountNew") as u8,
            },
            "cargo" => Mode::Cargo {
                slot: g("slot") as usize,
                amount: g("amount"),
            },
            "reloadEntry" => Mode::ReloadEntry {
                mount: g("mount") as i8,
                transfer: g("transfer") as i16,
            },
            "autoReloadAmmo" => Mode::AutoReload {
                ammo: true,
                now: f64bits(v["now"].as_str().unwrap()),
            },
            "autoReloadFuel" => Mode::AutoReload {
                ammo: false,
                now: f64bits(v["now"].as_str().unwrap()),
            },
            "reload" => Mode::Reload { et: et(g("et")) },
            "setFuel" => Mode::SetFuel(float(&v["values"][0])),
            "setEnergy" => Mode::SetEnergy(float(&v["values"][0])),
            "setAmmo" => Mode::SetAmmo(v["values"][0].as_i64().unwrap() as i32),
            "setShield" => Mode::SetShield(float(&v["values"][0])),
            other => panic!("mode {other}"),
        };
        Self { ship, mode: cmd }
    }
}

/// One ship: the equipment state plus the stage-kernel handles that drive its
/// motion legs (RS-H40 item 4 — mass and afterburner fuel ride the H35/H36
/// interfaces unchanged).
pub struct Actor {
    pub eq: EquipmentShip,
    pub stats: HullStats,
    /// One mission per ship: the C# oracle ticks only the addressed ship, so
    /// the stage walk must see exactly one model (no cross-talk).
    pub mission: Mission,
    pub handle: allegiance_server::world::arena::Handle,
}

pub struct World {
    pub ships: Vec<Actor>,
}

impl World {
    pub fn new(script: &Value) -> Self {
        let mount_rate = float(&script["core"]["mountRate"]);
        let ga: Option<[F32; 25]> = script["core"]["ga"]
            .as_array()
            .map(|a| std::array::from_fn(|k| F32(a[k].as_u64().unwrap() as u32)));
        let mut ships = Vec::new();
        for s in script["ships"].as_array().unwrap() {
            let hull = Hull::decode(&hex(s["hull"].as_str().unwrap())).unwrap();
            let ship_ga: Option<[F32; 25]> = s["ga"]
                .as_array()
                .map(|a| std::array::from_fn(|k| F32(a[k].as_u64().unwrap() as u32)));
            let eff_ga = ship_ga.as_ref().or(ga.as_ref());
            let stats = HullStats::from_side(&hull, eff_ga);
            let g = |i: usize| eff_ga.map_or(1.0, |a| a[i].value());
            let env = equipment::Env {
                mount_rate,
                reload_debounce: 0.5 / mount_rate as f64,
                ga: [
                    g(equipment::GA_THRUST),
                    g(equipment::GA_MAX_SHIELD),
                    g(equipment::GA_SHIELD_REGEN),
                    g(equipment::GA_MAX_ENERGY),
                ],
            };
            let pose = floats::<18>(&s["pose"]);
            let mut eq = EquipmentShip::new(hull, env, 1000.0);
            // C# ControlData.Neutral: throttle -1 (ControlData.cs:32).
            eq.inputs.controls = motion::Controls {
                axes: [0.0; 3],
                throttle: -1.0,
            };
            eq.kinematics.velocity = motion::Vector(pose[3..6].try_into().unwrap());
            eq.kinematics.turn_rates = pose[15..18].try_into().unwrap();
            for p in s["parts"].as_array().unwrap() {
                let part = Part::decode(&hex(p["part"].as_str().unwrap())).unwrap();
                eq.mount_part(
                    &part,
                    p["amount"].as_i64().unwrap() as i32,
                    p["mount"].as_u64().unwrap() as u8,
                    p["fraction"].as_i64().unwrap() as i32,
                );
            }
            for p in s["cargo"].as_array().unwrap() {
                let part = Part::decode(&hex(p["part"].as_str().unwrap())).unwrap();
                eq.mount_part(
                    &part,
                    p["amount"].as_i64().unwrap() as i32,
                    p["mount"].as_i64().unwrap() as u8,
                    240,
                );
            }
            let id = s["id"].as_i64().unwrap() as i16;
            let mut mission = Mission::new(1000.0, 1);
            mission.sectors.push(stages::Sector::new(0, 1000.0, 4));
            let mut model = Model::new(id, 1000.0);
            model.position = motion::Vector(pose[0..3].try_into().unwrap());
            model.ship = Some(ShipMotion {
                inputs: motion::Inputs {
                    // C# ControlData.Neutral: throttle -1 (ControlData.cs:32).
                    controls: motion::Controls {
                        axes: [0.0; 3],
                        throttle: -1.0,
                    },
                    state_m: 0,
                    hull: stats,
                    afterburner_max_thrust: 0.0,
                    afterburner_power: 0.0,
                    ripcording: false,
                },
                kinematics: eq.kinematics,
                afterburner: eq.afterburner,
                fuel: eq.fuel,
            });
            let handle = mission.insert(model, 0);
            ships.push(Actor {
                eq,
                stats,
                mission,
                handle,
            });
        }
        Self { ships }
    }

    pub fn tick(&mut self, index: usize, now: f64) {
        // Sync the stage model with the equipment state before the walk
        // (mass/thrust/fuel/afterburner/controls/state cross the boundary).
        {
            let a = &mut self.ships[index];
            let m = a.mission.model_mut(a.handle).unwrap();
            let sm = m.ship.as_mut().unwrap();
            sm.inputs.controls = a.eq.inputs.controls;
            sm.inputs.state_m = a.eq.state_m;
            sm.inputs.hull = a.stats;
            sm.inputs.afterburner_max_thrust = a.eq.afterburner.map_or(0.0, |x| x.max_thrust);
            sm.inputs.afterburner_power = a.eq.afterburner.map_or(0.0, |x| x.power);
            // The equipment side owns the runtime between ticks (a mid-script
            // mount replaces it); the hook resyncs adopt/publish inside the
            // walk around the prediction and fuel passes.
            sm.afterburner = a.eq.afterburner;
            sm.fuel = a.eq.fuel;
        }
        let a = &mut self.ships[index];
        let handle = a.handle;
        let mut hook = |mission: &mut Mission, event: Event| {
            // The C# OnUpdate legs at their exact stage points
            // (Ship.cs:9714-9784; stages.rs SHIP_PARTS).
            match event.stage {
                "energy" => {
                    // First leg after the motion execute: adopt the model's
                    // afterburner runtime (the prediction pass ramped it —
                    // C# has ONE _afterburnerPower/_afterburnerActive) and
                    // push the part's mount fraction into it.
                    if let Some(sm) = mission
                        .model_mut(handle)
                        .and_then(|m| m.ship.as_mut())
                        .and_then(|sm| sm.afterburner.as_mut())
                        && let Some(eq_ab) = a.eq.afterburner.as_mut()
                    {
                        sm.mounted_fraction = eq_ab.mounted_fraction;
                        eq_ab.power = sm.power;
                        eq_ab.active = sm.active;
                        eq_ab.max_thrust = sm.max_thrust;
                        eq_ab.on_rate = sm.on_rate;
                        eq_ab.off_rate = sm.off_rate;
                    }
                    a.eq.recharge_energy(event.delta as f32);
                }
                "mounts" => a.eq.advance_flight_mounts(event.delta as f32),
                "cloak" => a.eq.update_cloak(event.delta as f32),
                "weapons" => a.eq.update_mounted_weapons(event.time),
                "shield" => a.eq.update_shield(event.delta as f32),
                "afterburner" => {
                    a.eq.update_afterburner(event.delta as f32, true);
                    // Publish the fuel-pass result back into the model copy.
                    if let (Some(sm), Some(eq_ab)) = (
                        mission
                            .model_mut(handle)
                            .and_then(|m| m.ship.as_mut())
                            .and_then(|sm| sm.afterburner.as_mut()),
                        a.eq.afterburner.as_ref(),
                    ) {
                        *sm = *eq_ab;
                    }
                }
                _ => {}
            }
        };
        // update_sector, not Mission::update: the C# oracle calls Model.Update
        // directly (one tick body per ship), and Mission.Update's <=250ms
        // chunk splitting would diverge from that per-ship contract. The
        // stage order inside the sector walk is unchanged.
        a.mission.update_sector(0, now, &mut hook);
        // Write the afterburner runtime and kinematics back.
        let a = &mut self.ships[index];
        let m = a.mission.model(a.handle).unwrap();
        if let Some(sm) = &m.ship {
            a.eq.kinematics = sm.kinematics;
        }
        // Model.Update stamps LastUpdate AFTER the body (Model.cs:119-125);
        // the legs above read the pre-tick clock.
        a.eq.last_update = now;
    }
}

impl World {
    pub fn apply(&mut self, c: Command) -> &'static str {
        let a = &mut self.ships[c.ship];
        match c.mode {
            Mode::Tick(now) => {
                let index = c.ship;
                self.tick(index, now);
                "ok"
            }
            Mode::BenchTick => {
                let index = c.ship;
                let now = self.ships[index].eq.last_update + 0.05;
                self.tick(index, now);
                "ok"
            }
            Mode::State(v) => {
                a.eq.state_m = v;
                "ok"
            }
            Mode::Controls(v) => {
                a.eq.inputs.controls = motion::Controls {
                    axes: v[0..3].try_into().unwrap(),
                    throttle: v[3],
                };
                "ok"
            }
            Mode::Mount {
                part,
                amount,
                mount,
                fraction,
            } => {
                let part = Part::decode(&part).unwrap();
                if a.eq.mount_part(&part, amount, mount as u8, fraction) {
                    "mounted"
                } else {
                    "refused"
                }
            }
            Mode::Unmount { et, mount } => {
                if a.eq.try_remove_part(et, mount).is_some() {
                    "removed"
                } else {
                    "absent"
                }
            }
            Mode::Swap {
                et,
                mount_old,
                mount_new,
            } => {
                if a.eq.try_swap_part(et, mount_old, mount_new) {
                    "swapped"
                } else {
                    "absent"
                }
            }
            Mode::Cargo { slot, amount } => {
                if let Some(Some(p)) = a.eq.cargo.get_mut(slot) {
                    p.amount = amount.clamp(0, i32::from(i16::MAX)) as i16;
                }
                "ok"
            }
            Mode::ReloadEntry { mount, transfer } => {
                if a.eq.apply_reload_entry(mount, transfer) {
                    "applied"
                } else {
                    "boot"
                }
            }
            Mode::AutoReload { ammo, now } => match if ammo {
                a.eq.try_auto_reload_ammo(now)
            } else {
                a.eq.try_auto_reload_fuel(now)
            } {
                equipment::ReloadOutcome::Reloaded => "reloaded",
                equipment::ReloadOutcome::Depleted => "depleted",
                equipment::ReloadOutcome::NotAttempted => "debounced",
            },
            Mode::Reload { et } => {
                // SiteReload under the DEFAULT site: the direct attempt runs.
                let now = a.eq.last_update;
                match et {
                    Equipment::Weapon => match a.eq.try_auto_reload_ammo(now) {
                        equipment::ReloadOutcome::Reloaded => "true",
                        _ => "false",
                    },
                    Equipment::Afterburner => match a.eq.try_auto_reload_fuel(now) {
                        equipment::ReloadOutcome::Reloaded => "true",
                        _ => "false",
                    },
                    _ => "false",
                }
            }
            Mode::SetFuel(v) => {
                a.eq.set_fuel(v);
                "ok"
            }
            Mode::SetEnergy(v) => {
                a.eq.energy = v;
                "ok"
            }
            Mode::SetAmmo(v) => {
                a.eq.set_ammo(v);
                "ok"
            }
            Mode::SetShield(v) => {
                a.eq.shield_fraction = v;
                "ok"
            }
        }
    }

    pub fn dump(&self, step: usize, index: usize, outcome: &str) -> String {
        self.dump_row(step, index, index, outcome)
    }

    pub fn dump_row(&self, step: usize, label: usize, ship: usize, outcome: &str) -> String {
        let a = &self.ships[ship];
        let eq = &a.eq;
        let mut out = format!("{step}|{label}|{outcome}");
        macro_rules! f {
            ($v:expr) => {
                write!(out, "|{:08x}", ($v as f32).to_bits()).unwrap()
            };
        }
        macro_rules! d {
            ($v:expr) => {
                write!(out, "|{:016x}", ($v as f64).to_bits()).unwrap()
            };
        }
        f!(eq.mass());
        f!(eq.energy);
        write!(out, "|{:04x}", eq.ammo as u16).unwrap();
        f!(eq.fuel);
        f!(eq.shield_fraction);
        f!(eq.cloaking);
        write!(out, "|{}", u8::from(eq.cloak_active)).unwrap();
        f!(eq.cloak_level);
        f!(eq.afterburner.map_or(0.0, |x| x.power));
        write!(
            out,
            "|{}",
            u8::from(eq.afterburner.is_some_and(|x| x.active))
        )
        .unwrap();
        write!(out, "|{:08x}", eq.state_m as u32).unwrap();
        d!(eq.time_reload_ammo);
        d!(eq.time_reload_fuel);
        let pos = a.mission.model(a.handle).unwrap().position;
        for x in pos.0.into_iter().chain(eq.kinematics.velocity.0) {
            f!(x);
        }
        write!(out, "|{}", eq.parts.len()).unwrap();
        for p in &eq.parts {
            write!(
                out,
                "|{:04x}|{:02x}|{:04x}",
                p.equipment as u16, p.mount_id, p.amount as u16
            )
            .unwrap();
            f!(p.mounted_fraction);
            d!(p.time_loaded);
            write!(
                out,
                "|{:02x}",
                EquipmentShip::fraction_byte(p.mounted_fraction)
            )
            .unwrap();
        }
        let now = eq.last_update;
        for p in &eq.parts {
            let (Some(w), Some(wt)) = (p.weapon.as_ref(), p.weapon_type) else {
                continue;
            };
            let eligible = p.mounted_fraction >= 1.0
                && w.active
                && w.next_fire < now
                && eq.energy >= wt.energy_per_shot
                && (eq.ammo as i32 > 0 || wt.c_ammo_per_shot == 0);
            write!(out, "|{}", u8::from(w.active)).unwrap();
            d!(w.next_fire);
            write!(
                out,
                "|{}|{}|{}",
                u8::from(w.firing_shot),
                u8::from(w.firing_burst),
                u8::from(eligible)
            )
            .unwrap();
        }
        for slot in &eq.cargo {
            match slot {
                Some(p) => write!(out, "|{:04x}", p.amount as u16).unwrap(),
                None => out.push_str("|----"),
            }
        }
        out.push('\n');
        out
    }
}
pub fn trace(script: &Value) -> String {
    let mut world = World::new(script);
    let mut out = String::new();
    for (step, v) in script["steps"].as_array().unwrap().iter().enumerate() {
        let c = Command::parse(v);
        let ship = c.ship;
        let outcome = world.apply(c);
        out.push_str(&world.dump(step, ship, outcome));
    }
    out
}

/// Slot-layout mode: every hull's static tables + the CanMountPart grid
/// (mirrors Program.cs `slots`).
pub fn slots(core_path: &str) -> String {
    use allegiance_server::data::igc::File;
    let bytes = std::fs::read(core_path).unwrap();
    let file = File::parse(&bytes, false).unwrap();
    let core = allegiance_server::data::core_parts::CoreParts::load(&file).unwrap();
    let mut out = String::new();
    let mut rows: Vec<&Hull> = core.hulls.rows().iter().collect();
    rows.sort_by_key(|h| h.hull_id);
    for hull in rows {
        writeln!(
            out,
            "hull|{}|{}|{}",
            hull.hull_id, hull.max_weapons, hull.max_fixed_weapons
        )
        .unwrap();
        for hp in &hull.hardpoints {
            writeln!(
                out,
                "hardpoint|{}|{}|{}",
                hull.hull_id,
                hp.part_mask.0 as u16,
                u8::from(hp.fixed)
            )
            .unwrap();
        }
        for (i, pm) in hull.pm_equipment.iter().enumerate() {
            writeln!(out, "pm|{}|{}|{}", hull.hull_id, i, pm.0 as u16).unwrap();
        }
        for mask in [i16::MAX as u16 | 0x8000, 0] {
            let mask = mask as i16;
            for (name, e) in [
                ("Weapon", Equipment::Weapon),
                ("Shield", Equipment::Shield),
                ("Cloak", Equipment::Cloak),
                ("Afterburner", Equipment::Afterburner),
                ("Pack", Equipment::Pack),
            ] {
                for mount in -6..=9 {
                    writeln!(
                        out,
                        "canmount|{}|{mask:04x}|{}|{}|{}",
                        hull.hull_id,
                        e as u16,
                        mount,
                        u8::from(equipment::can_mount_part(hull, mask, e, mount))
                    )
                    .unwrap();
                    let _ = name;
                }
            }
        }
    }
    out
}
