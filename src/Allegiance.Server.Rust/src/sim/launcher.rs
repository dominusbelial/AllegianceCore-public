//! RS-H42B launcher inventory and admission. C# Ship.cs:447-480,3419-3463,
//! 3750-3797,4113-4235 and Ship.Equipment.cs:84-148 are the oracle.
//! Native: Igc/launchertypeigc.h:130-145, magazineigc.h:146-149,
//! dispenserigc.h:72-76,148-152; FedSrv/FedSrv.CPP:6593-6640;
//! clintlib/clintlib.cpp:3564-3695. Bodies/guidance remain in H42 expendable.
use super::equipment::{self, CARGO_CAPACITY, PartState, ReloadOutcome};
use crate::data::{
    catalog::{Expendable, StaticCore},
    core_parts::Equipment,
};

/// Synchronous owner receipt for C# Ship.cs:4206-4232 callbacks. Entries are
/// (signed cargo mount, amount), in application order; -1 amount swaps the
/// launcher before any top-ups. A depleted receipt identifies the removed
/// equipment/mount for Server.Combat.cs:626-684 (RELOAD / DROP_PART), without
/// retaining a borrow of the mutable inventory. Native clintlib.cpp:3602-3695.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ReloadReceipt {
    pub outcome: ReloadOutcome,
    pub equipment: Equipment,
    pub mount: u8,
    entries: [(i8, i16); CARGO_CAPACITY],
    count: usize,
}
impl ReloadReceipt {
    pub fn entries(&self) -> &[(i8, i16)] {
        &self.entries[..self.count]
    }
    fn empty(equipment: Equipment, outcome: ReloadOutcome) -> Self {
        Self {
            outcome,
            equipment,
            mount: 0,
            entries: [(0, 0); CARGO_CAPACITY],
            count: 0,
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Kind {
    Missile,
    Mine,
    Probe,
    Chaff,
}
#[derive(Clone, Copy, Debug)]
pub struct Type {
    pub kind: Kind,
    pub expendable: i16,
    pub load_time: f32,
    pub size: i16,
    pub part_mask: i16,
    pub signature: f32,
}
impl Type {
    /// StaticCore.TryBuildExpendableLauncher: missile/mine/chaff/probe priority
    /// (Model/StaticCore.cs:137-171; native launchertypeigc.cpp:38-75).
    pub fn resolve(core: &StaticCore, part: i16) -> Option<Self> {
        macro_rules! row {
            ($r:ident,$k:ident) => {
                Self {
                    kind: Kind::$k,
                    expendable: $r.expendable_type_id,
                    load_time: $r.load_time.value(),
                    size: $r.launcher_expendable_size,
                    part_mask: $r.launcher_part_mask.0,
                    signature: $r.launcher_signature.value(),
                }
            };
        }
        Some(match core.expendable(part)? {
            Expendable::Missile(r) => row!(r, Missile),
            Expendable::Mine(r) => row!(r, Mine),
            Expendable::Chaff(r) => row!(r, Chaff),
            Expendable::Probe(r) => row!(r, Probe),
        })
    }
    pub fn equipment(self) -> Equipment {
        match self.kind {
            Kind::Missile => Equipment::Magazine,
            Kind::Chaff => Equipment::ChaffLauncher,
            Kind::Mine | Kind::Probe => Equipment::Dispenser,
        }
    }
    pub fn capacity(self, ship: &equipment::Ship) -> i16 {
        let capacity = match self.equipment() {
            Equipment::Magazine => ship.hull.capacity_magazine,
            Equipment::Dispenser => ship.hull.capacity_dispenser,
            _ => ship.hull.capacity_chaff_launcher,
        };
        (i32::from(capacity) / i32::from(self.size.max(1))).clamp(1, i32::from(i16::MAX)) as i16
    }
    pub fn deadline(self, clock: f64, rate: f32) -> f64 {
        clock + 1.0 / f64::from(rate) + f64::from(self.load_time)
    }
}

impl equipment::Ship {
    /// The launcher row is a separate H19 table; mounting resolves its native
    /// equipment subtype without fabricating a decoded PartTail variant.
    pub fn mount_launcher(
        &mut self,
        core: &StaticCore,
        part: i16,
        amount: i32,
        mount: u8,
        fraction: i32,
    ) -> bool {
        let Some(kind) = Type::resolve(core, part) else {
            return false;
        };
        if amount < 0 || self.parts.len() + self.cargo.iter().filter(|p| p.is_some()).count() >= 255
        {
            return false;
        }
        let signed = mount as i8;
        if signed < 0
            && (signed < -(CARGO_CAPACITY as i8)
                || self.cargo[equipment::crate_slot(i32::from(signed))].is_some())
        {
            return false;
        }
        let mounted_fraction = Self::fraction_from_byte(fraction);
        let value = PartState {
            part_id: part,
            equipment: kind.equipment(),
            amount: amount.clamp(0, i32::from(kind.capacity(self))) as i16,
            mount_id: if signed < 0 { 0 } else { mount },
            mounted_fraction,
            time_loaded: if signed < 0 {
                0.0
            } else if mounted_fraction >= 1.0 {
                self.last_update
            } else {
                kind.deadline(self.last_update, self.env.mount_rate)
            },
            launcher_type: Some(kind),
            weapon: None,
            weapon_type: None,
            shield_type: None,
            cloak_type: None,
            afterburner_type: None,
            pack_type: None,
        };
        if signed < 0 {
            self.cargo[equipment::crate_slot(i32::from(signed))] = Some(value)
        } else {
            self.parts.push(value)
        }
        true
    }
    pub(super) fn apply_launcher_reload(&mut self, slot: usize, transfer: i16) -> bool {
        let part = self.cargo[slot].as_ref().expect("validated cargo").clone();
        let Some(kind) = part.launcher_type else {
            return false;
        };
        let mounted = self
            .parts
            .iter()
            .position(|p| p.equipment == part.equipment && p.mount_id == 0);
        if transfer == -1 {
            if !equipment::can_mount_part(&self.hull, kind.part_mask, part.equipment, 0)
                || mounted.is_some_and(|i| self.parts[i].amount != 0)
            {
                return false;
            }
            if let Some(i) = mounted {
                self.parts.remove(i);
            }
            let mut part = self.cargo[slot].take().unwrap();
            part.mount_id = 0;
            part.mounted_fraction = 0.0;
            part.time_loaded = kind.deadline(self.last_update, self.env.mount_rate);
            self.parts.push(part);
        } else {
            let Some(i) = mounted else { return false };
            if self.parts[i].part_id != part.part_id || transfer <= 0 || transfer > part.amount {
                return false;
            }
            if transfer == part.amount {
                self.cargo[slot] = None
            } else {
                self.cargo[slot].as_mut().unwrap().amount -= transfer
            }
            self.parts[i].amount = (i32::from(self.parts[i].amount) + i32::from(transfer))
                .clamp(0, i32::from(kind.capacity(self))) as i16;
            self.parts[i].mounted_fraction = 0.0;
            self.parts[i].time_loaded = kind.deadline(self.last_update, self.env.mount_rate);
        }
        true
    }
    /// Empty-edge reload: last same-type spare, then first alternative, with
    /// each chosen entry committed via the same manual reload applicator.
    /// No debounce; failure drops the empty launcher (clintlib.cpp:3685-3695).
    pub fn auto_reload_launcher(&mut self, et: Equipment) -> ReloadOutcome {
        self.auto_reload_launcher_with_receipt(et).outcome
    }
    /// Same reload transaction, retaining the exact callback entries and drop
    /// identity. Existing callers may continue using auto_reload_launcher.
    pub fn auto_reload_launcher_with_receipt(&mut self, et: Equipment) -> ReloadReceipt {
        if !matches!(
            et,
            Equipment::Magazine | Equipment::Dispenser | Equipment::ChaffLauncher
        ) {
            return ReloadReceipt::empty(et, ReloadOutcome::NotAttempted);
        }
        let Some(mounted) = self
            .parts
            .iter()
            .find(|p| p.equipment == et && p.mount_id == 0 && p.launcher_type.is_some())
        else {
            return ReloadReceipt::empty(et, ReloadOutcome::NotAttempted);
        };
        let mut part_id = Some(mounted.part_id);
        let mut ammo = i32::from(mounted.amount);
        let mut max = i32::from(mounted.launcher_type.unwrap().capacity(self));
        let mut consumed = [false; CARGO_CAPACITY];
        let mut entries = [(0i8, 0i16); CARGO_CAPACITY];
        let mut count = 0;
        while ammo < max {
            let mut topup = None;
            for (s, used) in consumed.iter_mut().enumerate() {
                if *used {
                    continue;
                }
                let Some(cp) = &self.cargo[s] else { continue };
                let Some(kind) = cp.launcher_type else {
                    continue;
                };
                if cp.equipment != et
                    || !equipment::can_mount_part(&self.hull, kind.part_mask, et, 0)
                {
                    continue;
                }
                if part_id.is_none() {
                    *used = true;
                    entries[count] = (-((s + 1) as i8), -1);
                    count += 1;
                    part_id = Some(cp.part_id);
                    ammo = i32::from(cp.amount);
                    max = i32::from(kind.capacity(self));
                    if ammo == max {
                        break;
                    }
                } else if part_id == Some(cp.part_id) {
                    topup = Some(s)
                }
            }
            if let Some(s) = topup {
                consumed[s] = true;
                let transfer = i32::from(self.cargo[s].as_ref().unwrap().amount).min(max - ammo);
                ammo += transfer;
                entries[count] = (-((s + 1) as i8), transfer as i16);
                count += 1;
            } else if part_id.is_some() && ammo == 0 {
                part_id = None;
                max = i32::MAX
            } else {
                break;
            }
        }
        if count > 0 {
            for &(mount, amount) in &entries[..count] {
                self.apply_reload_entry(mount, amount);
            }
            ReloadReceipt {
                outcome: ReloadOutcome::Reloaded,
                equipment: et,
                mount: 0,
                entries,
                count,
            }
        } else {
            self.try_remove_part(et, 0);
            ReloadReceipt::empty(et, ReloadOutcome::Depleted)
        }
    }
    /// Native dispenser held-bit gate (dispenserigc.cpp:92-119). Ship and
    /// placement eligibility belongs to the caller, shared by direct requests.
    pub fn dispenser_ready(&self, index: usize, now: f64, ripcord: bool) -> bool {
        let Some(p) = self.parts.get(index) else {
            return false;
        };
        let Some(kind) = p.launcher_type else {
            return false;
        };
        let chaff = kind.kind == Kind::Chaff;
        p.mount_id == 0
            && p.mounted_fraction >= 1.0
            && p.amount > 0
            && now > p.time_loaded
            && matches!(p.equipment, Equipment::Dispenser | Equipment::ChaffLauncher)
            && (chaff || !ripcord)
            && self.state_m & if chaff { 0x40000 } else { 0x20000 } != 0
    }
    /// Wire request tolerance never exceeds cooldown; arm before callbacks.
    pub fn prepare_dispenser(&mut self, index: usize, now: f64, ripcord: bool) -> Option<Type> {
        let p = self.parts.get_mut(index)?;
        let kind = p.launcher_type?;
        if !matches!(p.equipment, Equipment::ChaffLauncher | Equipment::Dispenser)
            || p.mount_id != 0
            || p.amount <= 0
            || p.mounted_fraction < 1.0
            || (kind.kind != Kind::Chaff && ripcord)
            || now + 0.5f64.min(f64::from(kind.load_time)) <= p.time_loaded
        {
            return None;
        }
        p.time_loaded = now.max(p.time_loaded) + f64::from(kind.load_time);
        Some(kind)
    }
    pub fn spend_launcher(&mut self, part: i16, et: Equipment) {
        self.spend_launcher_with_receipt(part, et);
    }
    /// Spend one round and return the empty-edge receipt, if a reload ran.
    /// The receipt belongs to this call; later inventory mutations cannot
    /// overwrite it. No callback runs before the reload has committed.
    pub fn spend_launcher_with_receipt(
        &mut self,
        part: i16,
        et: Equipment,
    ) -> Option<ReloadReceipt> {
        if let Some(p) = self
            .parts
            .iter_mut()
            .find(|p| p.part_id == part && p.equipment == et && p.mount_id == 0)
        {
            p.amount -= 1;
            if p.amount == 0 {
                return Some(self.auto_reload_launcher_with_receipt(et));
            }
        }
        None
    }
}
