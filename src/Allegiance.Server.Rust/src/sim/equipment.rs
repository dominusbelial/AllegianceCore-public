//! RS-H40 — ship parts and resources: mount slots, per-part state, shield,
//! energy, fuel, ammo, cloak, cooldown and reload timers, first-fire
//! eligibility. Exact port of the C# oracle (`src/Allegiance.Core/Sim/
//! MountedPart.cs`, `Ship.Equipment.cs` and the equipment parts of `Ship.cs`)
//! at the same float widths and expression order. No FMA, no reassociation,
//! zero steady-state allocation: every entry point mutates inline state and
//! allocates nothing once the loadout vectors are sized at mount time (the
//! turret ordering buffer is the one deliberate per-tick allocation, kept
//! small and cold; see the report).
//!
//! Native anchors are cited per rule and classified in
//! `docs/parity/rs-h40-equipment.csv`; where the C# port deliberately differs
//! from native (ship mass ignores mounted-part mass — native accumulates part
//! mass at `Igc/shipIGC.cpp:1468,1496`) the C# behaviour is the oracle and
//! the CSV says so.
//!
//! Launcher rows resolve through `sim::launcher` (RS-H42B).
//! The RS-H35 motion boundary owns the afterburner prediction ramp;
//! this module owns the fuel-consuming pass (`Ship.cs:9782`).

use super::motion::{self, Afterburner, Controls, Inputs, Kinematics};
use crate::data::core_parts::{Equipment, F32, Hardpoint, Hull, Part, PartTail};

/// `ExpandedPartData.FullyMounted` — the div-240 wire byte (Wire
/// `ExpandedPartData`; `_Utility/Utility.h:1311-1327`).
pub const FULLY_MOUNTED: i32 = 240;
/// `Ship.CargoCapacity = 5` (c_maxCargo, `Igc/igc.h:845`).
pub const CARGO_CAPACITY: usize = 5;
/// P314 — the wire's 1-byte `nParts` caps the ship at 255 parts
/// (`Ship.MountPart` / `ExportShip.Encode`).
const PART_CEILING: usize = 255;
/// `ShipControlState.CloakActive` (`Igc/igc.h:820`).
pub const CLOAK_ACTIVE: i32 = 0x800;
/// `ShipControlState.SelectedWeaponMask` (Two*2-1 = 3), shift 0
/// (`ShipControlState.cs:51-57`).
const SELECTED_WEAPON_MASK: i32 = 3;
const ALL_WEAPONS: i32 = 32768; // OneWeapon*2 = 2*selectedWeaponTwoIGC
const ONE_WEAPON: i32 = 16384;
/// Native `c_packAmmo`/`c_packFuel` (`Igc/igc.h:549-550`).
const PACK_AMMO: u8 = 0;
const PACK_FUEL: u8 = 1;
/// `Ship.MountRateConstantIndex` reads `FloatConstants[c_fcidMountRate = 10]`
/// (`Igc/igc.h:69`; `Ship.cs:3879-3882,9480-9494`).
pub const MOUNT_RATE_INDEX: usize = 10;

/// Side-GA factor indexes used by this slice (`Model/GlobalAttributeSet.cs`:
/// Thrust = 1, MaxShieldShip = 9, ShieldRegenerationShip = 10, MaxEnergy = 13;
/// `Igc/igc.h:586,594-595,600`). Identity when the side is unresolved.
pub const GA_THRUST: usize = 1;
pub const GA_MAX_SHIELD: usize = 9;
pub const GA_SHIELD_REGEN: usize = 10;
pub const GA_MAX_ENERGY: usize = 13;

/// Cold, caller-resolved constants the C# `Ship` reads from its mission core.
#[derive(Clone, Copy, Debug)]
pub struct Env {
    /// `Ship.MountRate()` — `FloatConstants[10]`, 1.0 fallback.
    pub mount_rate: f32,
    /// `Ship.ReloadDebounceInterval()` — `0.5 / rate` in f64 (`Ship.cs:3897`).
    pub reload_debounce: f64,
    /// Side GA factors `[thrust, maxShield, shieldRegen, maxEnergy]`; all
    /// 1.0 for an identity/sideless ship (P467b, `Ship.cs:1249-1290`).
    pub ga: [f32; 4],
}
impl Env {
    pub fn new(constants: &[F32; 40], ga: Option<&[F32; 25]>) -> Self {
        let rate = if constants.len() > MOUNT_RATE_INDEX {
            constants[MOUNT_RATE_INDEX].value()
        } else {
            1.0
        };
        let g = |i: usize| ga.map_or(1.0, |a| a[i].value());
        Self {
            mount_rate: rate,
            reload_debounce: 0.5 / rate as f64,
            ga: [
                g(GA_THRUST),
                g(GA_MAX_SHIELD),
                g(GA_SHIELD_REGEN),
                g(GA_MAX_ENERGY),
            ],
        }
    }
    /// Explicit sideless/identity environment (C# `SideGlobalAttributes`
    /// identity baseline, `Igc/igc.h:923-927`).
    pub fn identity(mount_rate: f32) -> Self {
        Self {
            mount_rate,
            reload_debounce: 0.5 / mount_rate as f64,
            ga: [1.0; 4],
        }
    }
}

/// Realized weapon state — the port of `Weapon`'s fire state machine
/// (`Sim/Weapon.cs`), minus projectile creation (RS-H41).
#[derive(Clone, Copy, Debug, Default)]
pub struct WeaponState {
    /// `_nextFire` (`Weapon.cs:70`, `weaponIGC.cpp:267`).
    pub next_fire: f64,
    /// `_active` (`m_fActive`, `weaponIGC.cpp:26`).
    pub active: bool,
    /// `_firingShot`.
    pub firing_shot: bool,
    /// `_firingBurst`.
    pub firing_burst: bool,
}

/// One mounted part — `MountedPart` (`Sim/MountedPart.cs`) plus the copied
/// subtype fields the tick needs. Cargo entries reuse the same struct with
/// `mount_id` forced to the placeholder 0 (`Ship.AsCargoPart`, `Ship.cs:3687`).
#[derive(Clone, Debug)]
pub struct PartState {
    pub part_id: i16,
    pub equipment: Equipment,
    pub amount: i16,
    pub mount_id: u8,
    /// `MountedPart._mountedFraction` — the sub-byte float accumulator.
    pub mounted_fraction: f32,
    /// `MountedPart.TimeLoaded` (launcher deadline).
    pub time_loaded: f64,
    pub launcher_type: Option<super::launcher::Type>,
    /// Realized weapon, present exactly for the Weapon subtype (C#
    /// `MountedPart.FunctionalWeapon`; the corpus always resolves the
    /// projectile, so realization never fails here).
    pub weapon: Option<WeaponState>,
    /// Copied subtype fields (decoded at mount; immutable afterwards).
    pub weapon_type: Option<WeaponType>,
    pub shield_type: Option<ShieldType>,
    pub cloak_type: Option<CloakType>,
    pub afterburner_type: Option<AfterburnerType>,
    pub pack_type: Option<u8>,
}

/// `DataPartTypeIGC.Weapon` fields this slice reads (`Igc/weaponIGC.h`).
#[derive(Clone, Copy, Debug)]
pub struct WeaponType {
    pub dtime_burst: f32,
    pub energy_per_shot: f32,
    pub c_ammo_per_shot: i16,
}
/// `DataPartTypeIGC.Shield` (`Igc/shieldIGC.h:106-117`).
#[derive(Clone, Copy, Debug)]
pub struct ShieldType {
    pub rate_regen: f32,
    pub max_strength: f32,
}
/// `DataPartTypeIGC.Cloak` (`Igc/cloakigc.h`).
#[derive(Clone, Copy, Debug)]
pub struct CloakType {
    pub energy_consumption: f32,
    pub max_cloaking: f32,
    pub on_rate: f32,
    pub off_rate: f32,
}
/// `DataPartTypeIGC.Afterburner` (`Igc/afterburnerIGC.h`).
#[derive(Clone, Copy, Debug)]
pub struct AfterburnerType {
    pub fuel_consumption: f32,
    pub max_thrust: f32,
    pub on_rate: f32,
    pub off_rate: f32,
}

/// The copied subtype fields of one part row (see [`PartState`]).
#[derive(Clone, Copy, Debug, Default)]
pub struct Subtypes {
    pub weapon_type: Option<WeaponType>,
    pub shield_type: Option<ShieldType>,
    pub cloak_type: Option<CloakType>,
    pub afterburner_type: Option<AfterburnerType>,
    pub pack_type: Option<u8>,
}

/// Outcome of the P361/P412 auto-reload attempts (`Ship.AutoReloadOutcome`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ReloadOutcome {
    NotAttempted,
    Reloaded,
    Depleted,
}

/// The ship's equipment/resource state. Construction seeds the pools exactly
/// like the C# `Ship` constructor (`Ship.cs:246-253`): energy and ammo full,
/// fuel full, shield empty (a flight mount starts discharged,
/// `Igc/shieldIGC.cpp:134`; `MountedPart` readiness arms it only at fraction
/// 1, `Ship.cs:3466-3468`).
#[derive(Debug)]
pub struct Ship {
    pub hull: Hull,
    pub env: Env,
    /// `_parts`, in mount order.
    pub parts: Vec<PartState>,
    /// `_cargo` — `MountedPart?[]` indexed by `CargoSlotForMount`.
    pub cargo: Vec<Option<PartState>>,
    /// `Ship.Energy`.
    pub energy: f32,
    /// `_ammo` (clamped to the hull maximum, `Igc/shipIGC.h:597-601`).
    pub ammo: i16,
    /// `_fuel` (P412, `Igc/shipIGC.h:623-651`).
    pub fuel: f32,
    /// `_shieldFraction` (`Ship.cs:90`).
    pub shield_fraction: f32,
    /// `Ship.Cloaking` — the visible fraction (P269, `Igc/shipIGC.h:269`).
    pub cloaking: f32,
    /// `_cloakEmitterActive` / `_cloakLevel` (P269, `Ship.cs:587-588`).
    pub cloak_active: bool,
    pub cloak_level: f32,
    /// The mounted ET_Afterburner@0 runtime (P412; the same struct the
    /// RS-H35 motion boundary consumes, `Ship.cs:9455-9461`).
    pub afterburner: Option<Afterburner>,
    /// `_timeReloadAmmo` / `_timeReloadFuel` (P361/P412 debounces,
    /// `Ship.cs:3874,5550`).
    pub time_reload_ammo: f64,
    pub time_reload_fuel: f64,
    /// `Ship.StateM` — the control word the legs read.
    pub state_m: i32,
    /// Normalized magazine lock (Igc/magazineigc.cpp:104-178).
    pub missile_lock: f32,
    /// `Model.LastUpdate` — holds the PREVIOUS tick's clock during a tick;
    /// C# `Model.Update` stamps it only after `OnUpdate` returns
    /// (`Model.cs:119-125`), and `Weapon` reads it mid-tick.
    pub last_update: f64,
    /// Kinematics owned by the RS-H35 boundary; the stage kernel drives it.
    pub kinematics: Kinematics,
    /// Motion inputs; hull stats resolved by the caller (`HullStats`).
    pub inputs: Inputs,
    /// Turret ordering scratch (the C# `_turretWeaponScratch` pool,
    /// `Ship.cs:914-915`): reused across ticks, no steady-state allocation.
    turret_scratch: Vec<usize>,
}

impl Ship {
    pub fn new(hull: Hull, env: Env, time: f64) -> Self {
        let energy = hull.max_energy.value();
        let ammo = hull.max_ammo;
        let fuel = hull.max_fuel.value();
        let stats = motion::HullStats::from_hull(&hull, [1.0; 4]);
        Self {
            hull,
            env,
            parts: Vec::new(),
            cargo: vec![None; CARGO_CAPACITY],
            energy,
            ammo,
            fuel,
            shield_fraction: 0.0,
            cloaking: 1.0,
            cloak_active: false,
            cloak_level: 0.0,
            afterburner: None,
            time_reload_ammo: 0.0,
            time_reload_fuel: 0.0,
            state_m: 0,
            missile_lock: 0.0,
            last_update: time,
            kinematics: Kinematics::default(),
            inputs: Inputs {
                controls: Controls::default(),
                state_m: 0,
                hull: stats,
                afterburner_max_thrust: 0.0,
                afterburner_power: 0.0,
                ripcording: false,
            },
            turret_scratch: Vec::new(),
        }
    }

    /// `Ship.Mass` — the hull's wet mass (`Ship.cs:209-210`). C# port policy:
    /// native accumulates mounted-part mass (`Igc/shipIGC.cpp:1468,1496`) but
    /// the C# oracle uses the hull mass alone.
    pub fn mass(&self) -> f32 {
        self.hull.mass.value()
    }

    /// `Ship.EffectiveMaxEnergy()` (`Ship.cs:1249`; `Igc/shipIGC.cpp:4561`).
    pub fn effective_max_energy(&self) -> f32 {
        self.hull.max_energy.value() * self.env.ga[3]
    }

    /// `Ship.ClampPartAmount` (`Ship.cs:447-483`) for ordinary part rows;
    /// the separate decoded launcher table uses `launcher::Type::capacity`.
    /// Native `packigc.h:102-123`, `launchertypeigc.h:130-145`.
    pub fn clamp_part_amount(&self, part: &Part, amount: i32) -> i16 {
        let max = match &part.type_ {
            PartTail::Pack(p) if p.pack_type == PACK_AMMO => self.hull.max_ammo as i32,
            PartTail::Pack(_) => {
                // C#: (int)Math.Min(short.MaxValue, hull.MaxFuel) — float
                // min, truncate toward zero.
                (32767.0f32.min(self.hull.max_fuel.value())) as i32
            }
            _ => i32::from(i16::MAX),
        };
        amount.clamp(0, max.clamp(0, i32::from(i16::MAX))) as i16
    }

    /// The wire `FractionMounted` byte of a float accumulator
    /// (`MountedPart.FractionMounted` getter:
    /// `clamp((int)(fraction*240 + 0.5), 0, 240)`).
    pub fn fraction_byte(mounted_fraction: f32) -> i32 {
        (((mounted_fraction * FULLY_MOUNTED as f32) + 0.5f32) as i32).clamp(0, FULLY_MOUNTED)
    }

    /// `MountedPart.FractionMounted` init — `min(1, byte/240)`.
    pub fn fraction_from_byte(byte: i32) -> f32 {
        1.0f32.min(byte as f32 / FULLY_MOUNTED as f32)
    }

    fn subtype(part: &Part) -> Subtypes {
        match &part.type_ {
            PartTail::Weapon(w) => Subtypes {
                weapon_type: Some(WeaponType {
                    dtime_burst: w.dtime_burst.value(),
                    energy_per_shot: w.energy_per_shot.value(),
                    c_ammo_per_shot: w.c_ammo_per_shot,
                }),
                ..Subtypes::default()
            },
            PartTail::Shield(s) => Subtypes {
                shield_type: Some(ShieldType {
                    rate_regen: s.rate_regen.value(),
                    max_strength: s.max_strength.value(),
                }),
                ..Subtypes::default()
            },
            PartTail::Cloak(c) => Subtypes {
                cloak_type: Some(CloakType {
                    energy_consumption: c.energy_consumption.value(),
                    max_cloaking: c.max_cloaking.value(),
                    on_rate: c.on_rate.value(),
                    off_rate: c.off_rate.value(),
                }),
                ..Subtypes::default()
            },
            PartTail::Afterburner(a) => Subtypes {
                afterburner_type: Some(AfterburnerType {
                    fuel_consumption: a.fuel_consumption.value(),
                    max_thrust: a.max_thrust.value(),
                    on_rate: a.on_rate.value(),
                    off_rate: a.off_rate.value(),
                }),
                ..Subtypes::default()
            },
            PartTail::Pack(p) => Subtypes {
                pack_type: Some(p.pack_type),
                ..Subtypes::default()
            },
        }
    }

    /// `Ship.MountPart` (`Ship.cs:3419-3478`). Returns `false` exactly where
    /// C# returns `null`: negative amount, the 255-part ceiling, or an
    /// occupied/out-of-range cargo slot.
    pub fn mount_part(
        &mut self,
        part: &Part,
        amount: i32,
        mount_id: u8,
        fraction_byte: i32,
    ) -> bool {
        if amount < 0
            || self.parts.len() + self.cargo.iter().filter(|p| p.is_some()).count() >= PART_CEILING
        {
            return false;
        }
        let amount = self.clamp_part_amount(part, amount);
        let signed = mount_id as i8;
        if signed < 0 {
            let mount = signed as i32;
            if mount < -(CARGO_CAPACITY as i32) {
                return false;
            }
            let slot = crate_slot(mount);
            if self.cargo[slot].is_some() {
                return false;
            }
            // AsCargoPart: placeholder mount 0, no realized weapon
            // (`Ship.cs:3687-3701`).
            let sub = Self::subtype(part);
            self.cargo[slot] = Some(PartState {
                part_id: part.part_id,
                equipment: part.equipment(),
                amount,
                mount_id: 0,
                mounted_fraction: Self::fraction_from_byte(fraction_byte),
                time_loaded: 0.0,
                launcher_type: None,
                weapon: None,
                weapon_type: sub.weapon_type,
                shield_type: sub.shield_type,
                cloak_type: sub.cloak_type,
                afterburner_type: sub.afterburner_type,
                pack_type: sub.pack_type,
            });
            return true;
        }

        let sub = Self::subtype(part);
        let mounted_fraction = Self::fraction_from_byte(fraction_byte);
        // Realized weapon: armed at the ship's current clock
        // (`Weapon.cs:90`, `_nextFire = ship.LastUpdate`).
        let weapon = sub.weapon_type.map(|_| WeaponState {
            next_fire: self.last_update,
            ..WeaponState::default()
        });
        // Afterburner runtime (P412): the singular ET_Afterburner@0 slot folds
        // onto the ship (`Ship.cs:9455-9461`). The motion boundary consumes
        // the GA-scaled thrust (`Ship.BuildKinematicsInputs`,
        // `afterburnerIGC.h:113-116`); the fuel burn uses the raw field.
        if let (true, PartTail::Afterburner(a)) = (
            part.equipment() == Equipment::Afterburner && mount_id == 0,
            &part.type_,
        ) {
            self.afterburner = Some(Afterburner {
                mounted_fraction,
                max_thrust: a.max_thrust.value() * self.env.ga[0],
                on_rate: a.on_rate.value(),
                off_rate: a.off_rate.value(),
                ..Afterburner::default()
            });
        }
        self.parts.push(PartState {
            part_id: part.part_id,
            equipment: part.equipment(),
            amount,
            mount_id,
            mounted_fraction,
            time_loaded: 0.0,
            launcher_type: None,
            weapon,
            weapon_type: sub.weapon_type,
            shield_type: sub.shield_type,
            cloak_type: sub.cloak_type,
            afterburner_type: sub.afterburner_type,
            pack_type: sub.pack_type,
        });
        // Ready spawn/dock parts arm the shield; a flight mount starts
        // discharged (`Ship.cs:3466-3468`; `Igc/shieldIGC.cpp:134`).
        if part.equipment() == Equipment::Shield {
            self.shield_fraction = if mounted_fraction >= 1.0 { 1.0 } else { 0.0 };
        }
        true
    }

    /// `Ship.TryRemovePart` (`Ship.cs:4499-4521`) — the realized weapon leaves
    /// with its part (`ppart->Terminate()`, `Igc/shipIGC.cpp:1510`).
    pub fn try_remove_part(&mut self, et: Equipment, mount: u8) -> Option<PartState> {
        let idx = self
            .parts
            .iter()
            .position(|p| p.equipment == et && p.mount_id == mount)?;
        let part = self.parts.remove(idx);
        if part.equipment == Equipment::Afterburner && mount == 0 {
            self.afterburner = None;
        }
        Some(part)
    }

    /// `Ship.RepointMount` (`Ship.cs:4368-4393`): deactivate the realized
    /// weapon (`Weapon.Deactivate`, `weaponIGC.cpp:110`) and reset readiness
    /// (`WithFraction(p, 0)`; `Igc/shipIGC.cpp:1567`).
    fn repoint_mount(&mut self, idx: usize, mount_id: u8) {
        if self.parts[idx].mount_id == mount_id {
            return;
        }
        if let Some(w) = self.parts[idx].weapon.as_mut() {
            w.active = false;
            w.firing_burst = false;
            w.firing_shot = false;
        }
        self.parts[idx].mounted_fraction = 0.0;
        self.parts[idx].mount_id = mount_id;
        if let Some(kind) = self.parts[idx].launcher_type {
            self.parts[idx].time_loaded = kind.deadline(self.last_update, self.env.mount_rate);
        }
        if self.parts[idx].equipment == Equipment::Afterburner
            && mount_id == 0
            && let Some(ab) = self.afterburner.as_mut()
        {
            ab.mounted_fraction = 0.0;
        }
    }

    /// `Ship.TrySwapPart` (P143, `Ship.cs:3524-3556`): move the part at
    /// `(et, mount_old)` to `mount_new`; a different part of the SAME
    /// equipment type trades slots (`FedSrv.CPP:6485-6495`). Returns true
    /// when the source held a part (the native broadcast condition).
    pub fn try_swap_part(&mut self, et: Equipment, mount_old: u8, mount_new: u8) -> bool {
        let src = match self
            .parts
            .iter()
            .position(|p| p.equipment == et && p.mount_id == mount_old)
        {
            Some(i) => i,
            None => return false,
        };
        let dst = self
            .parts
            .iter()
            .position(|p| p.equipment == et && p.mount_id == mount_new);
        if let Some(dst) = dst.filter(|d| *d != src) {
            self.repoint_mount(src, mount_new);
            self.repoint_mount(dst, mount_old);
        } else {
            self.repoint_mount(src, mount_new);
        }
        true
    }

    /// `Ship.SetFuel` (P412, `Igc/shipIGC.h:627-651`): clamp, assign, and on
    /// the >0 → 0 edge fire the fuel auto-reload at `LastUpdate`.
    pub fn set_fuel(&mut self, new_val: f32) {
        let max_fuel = self.hull.max_fuel.value();
        let mut new_val = new_val;
        if new_val > max_fuel {
            new_val = max_fuel;
        }
        let old = self.fuel;
        self.fuel = new_val;
        if new_val == 0.0 && old > 0.0 {
            self.site_reload(Equipment::Afterburner, self.last_update);
        }
    }

    /// `Ship.Ammo` setter (`Ship.cs:380-383`): clamp to `[0, max(0, MaxAmmo)]`.
    /// The C# property has no zero-transition hook — the ammo auto-reload is
    /// triggered explicitly by `Weapon.FireWeapon` (`Weapon.cs:392-393`),
    /// matching this port.
    pub fn set_ammo(&mut self, value: i32) {
        self.ammo = value.clamp(0, self.hull.max_ammo.max(0) as i32) as i16;
    }

    /// `Ship.SiteReload` (P764/P764b, `Ship.cs:3837-3865`) under the DEFAULT
    /// site (`IIgcSite.cs:590` — `Reload` returns false and never moves a
    /// deadline): the direct attempt always runs.
    fn site_reload(&mut self, et: Equipment, now: f64) {
        match et {
            Equipment::Weapon => {
                self.try_auto_reload_ammo(now);
            }
            Equipment::Afterburner => {
                self.try_auto_reload_fuel(now);
            }
            _ => {}
        }
    }

    /// `Ship.TryAutoReloadAmmo` (P361, `Ship.cs:3942-4017`) — drain the LAST
    /// ammo pack (highest cargo slot, `clintlib.cpp:3485-3504`) until the
    /// pool is full or the hold is out; the debounce deadline is armed BEFORE
    /// the attempt (`Igc/shipIGC.h:604-608`).
    pub fn try_auto_reload_ammo(&mut self, now: f64) -> ReloadOutcome {
        if now < self.time_reload_ammo {
            return ReloadOutcome::NotAttempted;
        }
        self.time_reload_ammo = now + self.env.reload_debounce;

        let max_ammo = self.hull.max_ammo;
        let mut ammo = self.ammo;
        let mut any_applied = false;
        while ammo < max_ammo {
            // Last match wins: the highest cargo slot holding an ammo pack.
            let mut found = None;
            for (s, cp) in self.cargo.iter().enumerate() {
                if cp.as_ref().is_some_and(|p| p.pack_type == Some(PACK_AMMO)) {
                    found = Some(s);
                }
            }
            let Some(slot) = found else { break };
            let amount = self.cargo[slot].as_ref().unwrap().amount;
            let transfer;
            if (ammo as i32 + amount as i32) > max_ammo as i32 {
                // Partial: top the pool to max, leave the rest in the pack.
                transfer = max_ammo - ammo;
                ammo = max_ammo;
            } else {
                // Whole pack: NA (-1) terminates the cargo item.
                transfer = -1;
                ammo = ammo.wrapping_add(amount);
            }
            if !self.apply_reload_entry((-(slot as i32 + 1)) as i8, transfer) {
                break;
            }
            any_applied = true;
        }
        self.ammo = ammo;
        if any_applied {
            ReloadOutcome::Reloaded
        } else {
            ReloadOutcome::Depleted
        }
    }

    /// `Ship.TryAutoReloadFuel` (P412, `Ship.cs:4035-4094`) — the structural
    /// fuel mirror; the pool itself moves only through `SetFuel` inside
    /// `apply_reload_entry` (FedSrv.CPP:6587), exactly as C#.
    pub fn try_auto_reload_fuel(&mut self, now: f64) -> ReloadOutcome {
        if now < self.time_reload_fuel {
            return ReloadOutcome::NotAttempted;
        }
        self.time_reload_fuel = now + self.env.reload_debounce;

        let max_fuel = self.hull.max_fuel.value();
        let mut fuel = self.fuel;
        let mut any_applied = false;
        while fuel < max_fuel {
            let mut found = None;
            for (s, cp) in self.cargo.iter().enumerate() {
                if cp.as_ref().is_some_and(|p| p.pack_type == Some(PACK_FUEL)) {
                    found = Some(s);
                }
            }
            let Some(slot) = found else { break };
            let amount = self.cargo[slot].as_ref().unwrap().amount;
            if fuel + amount as f32 > max_fuel {
                let transfer = (max_fuel - fuel) as i16;
                if !self.apply_reload_entry((-(slot as i32 + 1)) as i8, transfer) {
                    break;
                }
                fuel = max_fuel;
            } else {
                if !self.apply_reload_entry((-(slot as i32 + 1)) as i8, -1) {
                    break;
                }
                fuel += amount as f32;
            }
            any_applied = true;
        }
        if any_applied {
            ReloadOutcome::Reloaded
        } else {
            ReloadOutcome::Depleted
        }
    }

    /// `Ship.TryApplyReloadEntry` (P192, `Ship.cs:3728-3802`) — one
    /// `RELOAD(129)`-style cargo transfer (FedSrv.CPP:6529-6643). The
    /// launcher branch delegates to `launcher::apply_launcher_reload`; cargo
    /// that is neither pack nor launcher is the native `bBoot` refusal.
    pub fn apply_reload_entry(&mut self, mount: i8, transfer: i16) -> bool {
        let mount = mount as i32;
        if mount >= 0 || mount < -(CARGO_CAPACITY as i32) {
            return false;
        }
        let slot = crate_slot(mount);
        let Some(part) = self.cargo[slot].clone() else {
            return false; // GetMountedPart(NA, mount) null → boot
        };
        if part.launcher_type.is_some() {
            return self.apply_launcher_reload(slot, transfer);
        }
        let Some(pack_type) = part.pack_type else {
            return false; // neither pack nor launcher → boot
        };
        let mut amount = part.amount;
        if transfer == -1 {
            self.cargo[slot] = None; // ppack->Terminate()
        } else {
            if transfer < 0 || transfer as i32 >= amount as i32 {
                return false; // boot
            }
            // SetCargoPartAmount re-clamps (Ship.cs:4335-4356); the remainder
            // is provably within the pack ceiling (amount ≤ ceiling, transfer
            // < amount), so the clamp is the identity and the subtraction is
            // exact.
            if let Some(p) = self.cargo[slot].as_mut() {
                p.amount = amount - transfer;
            }
            amount = transfer;
        }
        if pack_type == PACK_AMMO {
            // Ship.cs:3766-3769: SetAmmo(ammo + amount) then reset every
            // ammo-consuming weapon's mounted fraction (FedSrv.CPP:6574-6581).
            let summed = self.ammo as i32 + amount as i32;
            self.ammo = summed.clamp(0, self.hull.max_ammo.max(0) as i32) as i16;
            self.reset_ammo_weapon_fractions();
        } else {
            // Ship.cs:3771-3775: SetFuel(fuel + amount), FedSrv.CPP:6587-6590.
            self.set_fuel(self.fuel + amount as f32);
            self.reset_equipped_fraction(Equipment::Afterburner);
        }
        true
    }

    /// `Ship.ResetAmmoWeaponFractions` (`Ship.cs:4284-4296`): every mounted
    /// ammo weapon drops to fraction 0 (re-mount ramp before firing again).
    fn reset_ammo_weapon_fractions(&mut self) {
        for p in self.parts.iter_mut() {
            if p.equipment == Equipment::Weapon
                && p.weapon_type.is_some_and(|w| w.c_ammo_per_shot != 0)
            {
                p.mounted_fraction = 0.0;
            }
        }
    }

    /// `Ship.ResetEquippedFraction` (`Ship.cs:3798-3809`): the equipped
    /// `(et, mount 0)` part drops to fraction 0.
    fn reset_equipped_fraction(&mut self, et: Equipment) {
        for p in self.parts.iter_mut() {
            if p.equipment == et && p.mount_id == 0 {
                p.mounted_fraction = 0.0;
                if let Some(kind) = p.launcher_type {
                    p.time_loaded = kind.deadline(self.last_update, self.env.mount_rate);
                }
                if et == Equipment::Afterburner
                    && let Some(ab) = self.afterburner.as_mut()
                {
                    ab.mounted_fraction = 0.0;
                }
            }
        }
    }

    /// `Ship.AdvanceFlightMounts` (`Ship.cs:3659-3684`): ramp every equipped
    /// part toward 1 at `dt * MountRate()`; the cloak forces readiness on its
    /// first update even at a zero rate (`Igc/cloakigc.cpp:68-77`); the
    /// afterburner is advanced only by its own fuel pass
    /// (`Igc/afterburnerIGC.cpp:111-125`).
    pub fn advance_flight_mounts(&mut self, dt: f32) {
        for p in self.parts.iter_mut() {
            if p.equipment == Equipment::Afterburner || p.mounted_fraction >= 1.0 {
                continue;
            }
            p.mounted_fraction = if p.equipment == Equipment::Cloak {
                1.0
            } else {
                1.0f32.min(p.mounted_fraction + dt * self.env.mount_rate)
            };
        }
    }

    /// The P461 energy recharge leg (`Ship.cs:9714-9727`;
    /// `Igc/shipIGC.cpp:295-303`): `RechargeRate·dt` into the pool, clamped
    /// to the GA-scaled ceiling, gated on `(rate > 0) || (energy != 0)`.
    pub fn recharge_energy(&mut self, dt: f32) {
        if self.hull.recharge_rate.value() > 0.0 || self.energy != 0.0 {
            self.energy += self.hull.recharge_rate.value() * dt;
            let e_max = self.effective_max_energy();
            if self.energy > e_max {
                self.energy = e_max;
            } else if self.energy < 0.0 {
                self.energy = 0.0;
            }
        }
    }

    /// `Ship.UpdateShield` (P389, `Ship.cs:5792-5806`;
    /// `Igc/shieldIGC.cpp:67-88`): unconditional per-tick regen
    /// `regen·dt/max` clamped to `[0,1]`; a partially mounted ET_Shield@0
    /// holds the server's fraction without overwriting it.
    pub fn update_shield(&mut self, dt: f32) {
        if self.parts.iter().any(|p| {
            p.equipment == Equipment::Shield && p.mount_id == 0 && p.mounted_fraction < 1.0
        }) {
            return;
        }
        // MountedShieldType: the FIRST shield part at fraction ≥ 1
        // (Ship.cs:5757-5761; native single-slot m_mountedOthers lookup).
        let Some(st) = self
            .parts
            .iter()
            .find(|p| p.equipment == Equipment::Shield && p.mounted_fraction >= 1.0)
            .and_then(|p| p.shield_type)
        else {
            return;
        };
        let regen = st.rate_regen * self.env.ga[2];
        let max = st.max_strength * self.env.ga[1];
        // shieldIGC.cpp:88 exact order: (regen * dt) / max.
        self.shield_fraction = (self.shield_fraction + regen * dt / max).clamp(0.0, 1.0);
    }

    /// `Ship.UpdateCloak` (P269, `Ship.cs:9347-9415`;
    /// `Igc/cloakigc.cpp:59-121`): the drain/ramp/state machine. The
    /// docked/parent/ripcord conjuncts of the C# `bActive` are identically
    /// false in this slice (no docking, no boarding, no ripcord model).
    pub fn update_cloak(&mut self, dt: f32) {
        // _mountedCloak: the ET_Cloak@0 part (Ship.cs:9331-9332).
        let cloak = self
            .parts
            .iter()
            .find(|p| p.equipment == Equipment::Cloak && p.mount_id == 0);
        let Some(cloak) = cloak else {
            // No usable cloak — restore fully visible (shipIGC.h:1839-1840).
            if self.cloak_active {
                self.cloak_active = false;
                self.cloak_level = 0.0;
                self.cloaking = 1.0;
            }
            return;
        };
        let Some(type_) = cloak.cloak_type else {
            return;
        };
        // cloakigc.cpp:80-81: active bit AND fit-to-cloak.
        let b_active = cloak.mounted_fraction >= 1.0 && (self.state_m & CLOAK_ACTIVE) != 0;
        if b_active && !self.cloak_active {
            // ActivateCloak (Ship.cs:9426-9435): arm and reset the ramp.
            self.cloak_active = true;
            self.cloak_level = 0.0;
            self.cloaking = 1.0;
        }
        if self.cloak_active {
            let mut max_cloaking = if b_active { type_.max_cloaking } else { 0.0 };
            // cloakigc.cpp:89-103: EnergyConsumption·dt, r² throttle.
            let energy_needed = type_.energy_consumption * dt;
            let mut energy = self.energy;
            if energy >= energy_needed {
                energy -= energy_needed;
            } else {
                let r = energy / energy_needed;
                max_cloaking *= r * r;
                energy = 0.0;
            }
            self.energy = energy;
            // cloakigc.cpp:105-116: ramp toward the target strength.
            if max_cloaking > self.cloak_level {
                self.cloak_level += dt * type_.on_rate;
                if self.cloak_level > max_cloaking {
                    self.cloak_level = max_cloaking;
                }
            } else {
                self.cloak_level -= dt * type_.off_rate;
                if self.cloak_level < max_cloaking {
                    self.cloak_level = max_cloaking;
                }
            }
            // cloakigc.cpp:118-121: release or publish.
            if !b_active && self.cloak_level == 0.0 {
                self.cloak_active = false;
                self.cloak_level = 0.0;
                self.cloaking = 1.0;
            } else {
                self.cloaking = 1.0 - self.cloak_level;
            }
        }
    }

    /// `Weapon.IsWeaponSelected` (`Weapon.cs:357-366`): fixed mounts read the
    /// state word; an out-of-range mount is treated as fixed (documented C#
    /// simplification). This slice has no turret gunners, so a non-fixed
    /// mount is never selected (`weaponIGC.h:250`).
    fn weapon_selected(&self, mount: u8) -> bool {
        let fixed = match self.hull.hardpoints.get(mount as usize) {
            Some(h) => h.fixed,
            None => true,
        };
        if !fixed {
            return false;
        }
        (self.state_m & ALL_WEAPONS) != 0
            || ((self.state_m & ONE_WEAPON) != 0
                && mount as i32 == (self.state_m & SELECTED_WEAPON_MASK))
    }

    /// One weapon's `Weapon.Update` step (`Weapon.cs:172-196`): the
    /// readiness gate, select-then-activate (`weaponIGC.h:103-115`, from the
    /// PREVIOUS tick's clock) and the fire call.
    fn weapon_step(&mut self, idx: usize, now: f64) {
        let mount = self.parts[idx].mount_id;
        let Some(wt) = self.parts[idx].weapon_type else {
            return;
        };
        if self.parts[idx].mounted_fraction < 1.0 {
            // weaponIGC.h:33-48: an unmounted/swapped/reloading gun is inert.
            let w = self.parts[idx].weapon.as_mut().unwrap();
            w.firing_shot = false;
            w.firing_burst = false;
            return;
        }
        let active = self.parts[idx].weapon.as_ref().unwrap().active;
        if !active && self.weapon_selected(mount) {
            let w = self.parts[idx].weapon.as_mut().unwrap();
            if !w.active {
                w.next_fire = self.last_update + wt.dtime_burst as f64;
                w.active = true;
            }
        }
        if self.parts[idx].weapon.as_ref().unwrap().active {
            self.fire_weapon(idx, wt, mount, now);
        } else {
            let w = self.parts[idx].weapon.as_mut().unwrap();
            w.firing_shot = false;
            w.firing_burst = false;
        }
    }

    /// `Weapon.FireWeapon` (`Weapon.cs:218-405`; `weaponIGC.cpp:142-348`) —
    /// the cooldown/energy/ammo state machine minus projectile creation (RS-H41
    /// owns the round, its dispersion draws and its sector insert). The burst
    /// loop condition order `(nShots-- > 0) && (nextFire < now) &&
    /// (energy+deficit ≥ epp) && (ammo > 0)` is exact — note C#'s post-
    /// decrement runs even when the burst stops early, and a fully selected
    /// burst fires 11 bodies (native `weaponIGC.cpp:245,312` agrees).
    fn fire_weapon(&mut self, idx: usize, wt: WeaponType, mount: u8, now: f64) {
        let mut fired_shot = false;
        {
            let w = self.parts[idx].weapon.as_ref().unwrap();
            if w.active && w.next_fire < now {
                // Never fire retroactively (weaponIGC.cpp:154-155).
                let mut next_fire = w.next_fire;
                if next_fire < self.last_update {
                    next_fire = self.last_update;
                }
                let mut f_selected = self.weapon_selected(mount);
                let mut energy = self.energy;
                let recharge_rate = self.hull.recharge_rate.value();
                // weaponIGC.cpp:222-223: f64 gap cast to f32, then ·rate.
                let mut energy_deficit = ((next_fire - now) as f32) * recharge_rate;
                let mut ammo = self.ammo;
                let ammo_start = ammo;
                if energy >= wt.energy_per_shot && (ammo > 0 || wt.c_ammo_per_shot == 0) {
                    {
                        fired_shot = true;
                        let dtime_burst = wt.dtime_burst;
                        let mut n_shots = if f_selected { 10 } else { 0 };
                        loop {
                            if energy + energy_deficit < wt.energy_per_shot {
                                // weaponIGC.cpp:292-293: f64 += f32 quotient.
                                next_fire += ((wt.energy_per_shot - (energy + energy_deficit))
                                    / recharge_rate)
                                    as f64;
                            }
                            // Dispersion draws (weaponIGC.cpp:259-264) touch
                            // no ship state; RS-H41 owns them.
                            energy_deficit += recharge_rate * dtime_burst;
                            energy -= wt.energy_per_shot;
                            ammo = ammo.wrapping_sub(wt.c_ammo_per_shot);
                            next_fire += dtime_burst as f64;
                            // (nShots-- > 0) && ... — the decrement always runs.
                            let more = n_shots > 0
                                && next_fire < now
                                && energy + energy_deficit >= wt.energy_per_shot
                                && ammo > 0;
                            n_shots -= 1;
                            if !more {
                                break;
                            }
                        }
                        self.ammo = if ammo > 0 { ammo } else { 0 };
                        // P361 (Weapon.cs:392-393): the >0 → 0 edge asks the
                        // site; the DEFAULT site runs the direct attempt.
                        if ammo_start > 0 && ammo == 0 && wt.c_ammo_per_shot != 0 {
                            self.site_reload(Equipment::Weapon, now);
                        }
                        if ammo == 0 && wt.c_ammo_per_shot != 0 {
                            f_selected = false;
                        }
                        self.energy = energy;
                    }
                }
                let w = self.parts[idx].weapon.as_mut().unwrap();
                w.next_fire = next_fire;
                if !f_selected {
                    // weaponIGC.h:116-128.
                    w.active = false;
                    w.firing_burst = false;
                    w.firing_shot = false;
                }
            }
        }
        let w = self.parts[idx].weapon.as_mut().unwrap();
        w.firing_shot = fired_shot;
        // weaponIGC.cpp:344-347: the burst flag tail.
        w.firing_burst = self.energy >= wt.energy_per_shot
            && self.ammo as i32 >= wt.c_ammo_per_shot as i32
            && (w.firing_burst || (w.active && w.firing_shot));
    }

    /// `Ship.UpdateMountedWeapons` (`Ship.cs:917-968`): the selected fixed
    /// gun first, then descending cyclic fixed mounts, then turret mounts
    /// ascending by mount (stable insertion, `Ship.cs:940-953`). One update
    /// per weapon at most. The gunner turret-aim leg is absent (no gunners).
    pub fn update_mounted_weapons(&mut self, now: f64) {
        let max_fixed = self.hull.max_fixed_weapons as i32;
        if max_fixed > 0 {
            let selected = self.state_m & SELECTED_WEAPON_MASK;
            let mut i = max_fixed;
            while i > 0 {
                let mount = ((i + selected) % max_fixed) as u8;
                // FirstOrDefault in mount order, including duplicate mounts.
                if let Some(idx) = self.parts.iter().position(|p| {
                    p.equipment == Equipment::Weapon && p.mount_id == mount && p.weapon.is_some()
                }) {
                    self.weapon_step(idx, now);
                }
                i -= 1;
            }
        }
        // Turret order: reuse the scratch pool (zero steady-state allocation).
        self.turret_scratch.clear();
        for (i, p) in self.parts.iter().enumerate() {
            if p.equipment == Equipment::Weapon
                && p.weapon.is_some()
                && p.mount_id as i32 >= self.hull.max_fixed_weapons as i32
            {
                self.turret_scratch.push(i);
            }
        }
        // Stable insertion by mount, exactly the C# scratch-loop semantics.
        let n = self.turret_scratch.len();
        for at in 1..n {
            let mut j = at;
            while j > 0
                && self.parts[self.turret_scratch[j - 1]].mount_id
                    > self.parts[self.turret_scratch[j]].mount_id
            {
                self.turret_scratch.swap(j - 1, j);
                j -= 1;
            }
        }
        for k in 0..n {
            let idx = self.turret_scratch[k];
            self.weapon_step(idx, now);
        }
    }

    /// `Ship.UpdateAfterburner` (`Ship.cs:9538-9600`;
    /// `Igc/afterburnerIGC.cpp:103-164`): the mount gate, activation, power
    /// ramp and — in the fuel pass — the burn `power·consumption·maxThrust·dt`
    /// with the RAW part thrust (the GA-scaled thrust feeds only the motion
    /// boundary, `Ship.BuildKinematicsInputs`). `use_fuel = false` is the
    /// RS-H35 prediction pass already run inside `motion::execute_move`;
    /// this is the consuming pass (`Ship.cs:9782`).
    pub fn update_afterburner(&mut self, dt: f32, use_fuel: bool) {
        let Some(type_) = self
            .parts
            .iter()
            .find(|p| p.equipment == Equipment::Afterburner && p.mount_id == 0)
            .and_then(|p| p.afterburner_type)
        else {
            // No usable afterburner — clear runtime state
            // (afterburnerIGC.h:160-165).
            if let Some(ab) = self.afterburner.as_mut().filter(|a| a.active) {
                ab.active = false;
                ab.power = 0.0;
            }
            return;
        };
        // afterburnerIGC.cpp:111-125: only the fuel pass advances the mount.
        // The part's float is the source of truth (C# advances
        // MountedPart.MountedFraction); the motion runtime mirrors it.
        if let Some(idx) = self
            .parts
            .iter()
            .position(|p| p.equipment == Equipment::Afterburner && p.mount_id == 0)
            && self.parts[idx].mounted_fraction < 1.0
        {
            if let Some(ab) = self.afterburner.as_mut().filter(|a| a.active) {
                ab.active = false;
                ab.power = 0.0;
            }
            if use_fuel {
                self.parts[idx].mounted_fraction =
                    1.0f32.min(self.parts[idx].mounted_fraction + dt * self.env.mount_rate);
                if let Some(ab) = self.afterburner.as_mut() {
                    ab.mounted_fraction = self.parts[idx].mounted_fraction;
                }
            }
            if self.parts[idx].mounted_fraction < 1.0 {
                return;
            }
        }
        // afterburnerIGC.cpp:127-161: activation + ramp + burn.
        let b_activated = (self.state_m & motion::buttons::AFTERBURNER) != 0 && self.fuel != 0.0;
        if b_activated {
            let ab = self.afterburner.as_mut().unwrap();
            if !ab.active {
                ab.active = true;
                ab.power = 0.0;
            }
        }
        let ab = self.afterburner.as_mut().unwrap();
        if ab.active {
            if b_activated {
                ab.power += dt * type_.on_rate;
                if ab.power > 1.0 {
                    ab.power = 1.0;
                }
            } else {
                ab.power -= dt * type_.off_rate;
                if ab.power <= 0.0 {
                    ab.active = false;
                    ab.power = 0.0;
                }
            }
            // afterburnerIGC.cpp:148-158: the burn, out-of-gas zeroing.
            if ab.power != 0.0 && use_fuel {
                let fuel_used = ab.power * type_.fuel_consumption * type_.max_thrust * dt;
                let fuel = self.fuel;
                if fuel_used < fuel {
                    self.set_fuel(fuel - fuel_used);
                } else if fuel != 0.0 {
                    self.set_fuel(0.0); // out of gas
                    let ab = self.afterburner.as_mut().unwrap();
                    ab.active = false;
                    ab.power = 0.0;
                }
            }
        }
    }

    /// First-fire eligibility of one weapon: the full `FireWeapon` gate
    /// (`Weapon.cs:220`: fully mounted, active, off-cooldown, energy and ammo
    /// sufficient). Compared raw per step (RS-H40 item 2).
    pub fn first_fire_eligible(&self, mount: u8, now: f64) -> bool {
        let Some(p) = self
            .parts
            .iter()
            .find(|p| p.equipment == Equipment::Weapon && p.mount_id == mount)
        else {
            return false;
        };
        let (Some(w), Some(wt)) = (p.weapon.as_ref(), p.weapon_type) else {
            return false;
        };
        p.mounted_fraction >= 1.0
            && w.active
            && w.next_fire < now
            && self.energy >= wt.energy_per_shot
            && (self.ammo as i32 > 0 || wt.c_ammo_per_shot == 0)
    }

    /// The full per-tick equipment sequence in the C# `OnUpdate` order
    /// (`Ship.cs:9700-9784`): energy recharge, mount ramp, cloak, weapons,
    /// shield, afterburner fuel pass. The movement step and position
    /// integration belong to the RS-H35/RS-H36 boundary (item 4); the stage
    /// hook driver calls the legs at their named stage events instead.
    pub fn tick(&mut self, now: f64) {
        debug_assert!(now > self.last_update);
        let dt = (now - self.last_update) as f32;
        self.recharge_energy(dt);
        self.advance_flight_mounts(dt);
        self.update_cloak(dt);
        self.update_mounted_weapons(now);
        self.update_shield(dt);
        self.update_afterburner(dt, true);
        self.last_update = now;
    }
}

/// `Ship.CargoSlotForMount` (`Ship.cs:1092`): slot = -mount - 1.
pub fn crate_slot(mount: i32) -> usize {
    (-mount - 1) as usize
}

/// Convenience for the stage-hook driver: motion inputs resolved from the
/// ship's hull row and the caller's side factors (`Ship.BuildKinematicsInputs`,
/// `Ship.cs:5905-5927`).
impl Ship {
    pub fn inputs_with(&self, stats: motion::HullStats) -> Inputs {
        Inputs {
            controls: self.inputs.controls,
            state_m: self.state_m,
            hull: stats,
            afterburner_max_thrust: self.afterburner.as_ref().map_or(0.0, |a| a.max_thrust),
            afterburner_power: self.afterburner.as_ref().map_or(0.0, |a| a.power),
            ripcording: false,
        }
    }
}

/// The hull's slot layout from the static tables (RS-H40 item 2: every hull
/// class's slot layout). `(MaxWeapons, MaxFixedWeapons, fixed-flags[])`.
pub fn slot_layout(hull: &Hull) -> (u8, u8, Vec<bool>) {
    (
        hull.max_weapons,
        hull.max_fixed_weapons,
        hull.hardpoints
            .iter()
            .map(|h: &Hardpoint| h.fixed)
            .collect(),
    )
}

/// `DataHullTypeIGC.CanMountPart(part, mount)` (native
/// `Igc/hullTypeIGC.h:163-176,199-213`; C# `Data/DataHullTypeIGC.cs:273-282`):
/// cargo accepts any in-range mount; weapons use hardpoint part masks;
/// every other equipment type mounts only at 0 through `PmEquipment[et]`.
/// Mask arithmetic is 16-bit exactly as C# short/int promotion preserves it.
pub fn can_mount_part(hull: &Hull, part_mask: i16, et: Equipment, mount: i32) -> bool {
    if mount < 0 {
        return mount >= -5;
    }
    if et == Equipment::Weapon {
        return (mount as usize) < hull.hardpoints.len()
            && mount < 8
            && (part_mask & !hull.hardpoints[mount as usize].part_mask.0) == 0;
    }
    let idx = et as i32;
    mount == 0
        && idx >= 0
        && (idx as usize) < hull.pm_equipment.len()
        && (part_mask & !hull.pm_equipment[idx as usize].0) == 0
}
