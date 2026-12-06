//! Static tables I: C# DataConstantsIGC, DataHullTypeIGC, DataPartTypeIGC,
//! DataLauncherTypeIGC and StaticCore.Load. Native Igc/igc.h:1696-1889,
//! Igc/missionigc.h:21, missionigc.cpp:3344-3355.
//!
//! Cold metadata uses Vec<Record> (plan §5): fixed arrays/inline strings and
//! inline tagged part tails; one ID→dense-index HashMap per table. Input order
//! is preserved. Lookup borrows a row without allocation. Hull hardpoints are
//! a cold, per-hull Vec; no graphs, per-row boxes, runtime caches or ticks.
use super::{
    canonical::{self, Canonical},
    igc::{Error, File, ObjectType, Wrapper},
};
use serde_json::Value;
use std::collections::HashMap;

/// Raw IEEE bits: no float arithmetic or normalization during decoding.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
#[repr(transparent)]
pub struct F32(pub u32);
impl F32 {
    pub fn value(self) -> f32 {
        f32::from_bits(self.0)
    }
}
impl Canonical for F32 {
    fn canonical(&self) -> Value {
        canonical::object([("f32", Value::String(format!("{:08x}", self.0)))])
    }
}
/// Native fixed ASCII string. Bytes beyond NUL are retained; canonical text
/// matches Encoding.ASCII (each high byte becomes '?'), without trimming.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Ascii<const N: usize>(pub [u8; N]);
impl<const N: usize> Ascii<N> {
    pub fn text(&self) -> String {
        self.0
            .iter()
            .take_while(|&&b| b != 0)
            .map(|&b| if b < 128 { b as char } else { '?' })
            .collect()
    }
}
impl<const N: usize> Canonical for Ascii<N> {
    fn canonical(&self) -> Value {
        Value::String(self.text())
    }
}

// Typed bitsets preserve every bit, including unknown ones and the sign bit.
macro_rules! flags {
    ($name:ident, $t:ty) => {
        #[derive(Debug, Clone, Copy, PartialEq, Eq)]
        #[repr(transparent)]
        pub struct $name(pub $t);
        impl $name {
            pub fn contains(self, other: Self) -> bool {
                self.0 & other.0 == other.0
            }
        }
        impl Canonical for $name {
            fn canonical(&self) -> Value {
                self.0.canonical()
            }
        }
        impl Field for $name {
            const WIDTH: usize = <$t as Field>::WIDTH;
            fn read(b: &[u8], o: usize) -> Self {
                Self(read(b, o))
            }
        }
    };
}
flags!(PartMask, i16);
flags!(HullCapabilities, i16);
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct TechMask(pub [u8; 50]);
impl Canonical for TechMask {
    fn canonical(&self) -> Value {
        self.0.canonical()
    }
}
impl Field for TechMask {
    const WIDTH: usize = 50;
    fn read(b: &[u8], o: usize) -> Self {
        Self(read(b, o))
    }
}
// Tech masks use byte-wise operations (native TTBM has 400 bits).
impl TechMask {
    pub fn contains_all(&self, other: &Self) -> bool {
        self.0.iter().zip(other.0).all(|(a, b)| *a & b == b)
    }
}
/// Native HullAbilityBitMask (Igc/igc.h:726-741).
impl HullCapabilities {
    pub const BOARD: Self = Self(0x0001);
    pub const RESCUE: Self = Self(0x0002);
    pub const LIFEPOD: Self = Self(0x0004);
    pub const CAPTURE_THREAT: Self = Self(0x0008);
    pub const LAND_ON_CARRIER: Self = Self(0x0010);
    pub const NO_RIPCORD: Self = Self(0x0020);
    pub const RIPCORD_TARGET: Self = Self(0x0040);
    pub const FIGHTER: Self = Self(0x0080);
    pub const REMOTE_LEAD_INDICATOR: Self = Self(0x0100);
    pub const THREAT_TO_STATION: Self = Self(0x0200);
    pub const CARRIER: Self = Self(0x0400);
    pub const LEAD_INDICATOR: Self = Self(0x0800);
    pub const LIGHT_RIPCORD_TARGET: Self = Self(0x1000);
    pub const LIGHT_RIPCORD: Self = Self(0x2000);
    pub const MINER: Self = Self(0x4000);
    pub const BUILDER: Self = Self(i16::MIN);
}

// Field reads are private and only run after public Decode size validation.
pub(crate) trait Field: Sized {
    const WIDTH: usize;
    fn read(b: &[u8], o: usize) -> Self;
}
pub(crate) fn read<T: Field>(b: &[u8], o: usize) -> T {
    T::read(b, o)
}
macro_rules! scalar {
    ($($t:ty),*) => { $(impl Field for $t {
        const WIDTH: usize = size_of::<Self>();
        fn read(b: &[u8], o: usize) -> Self { Self::from_le_bytes(b[o..o+Self::WIDTH].try_into().expect("validated payload")) }
    })* };
}
scalar!(u8, i8, i16, u16, i32, u32);
impl Field for F32 {
    const WIDTH: usize = 4;
    fn read(b: &[u8], o: usize) -> Self {
        Self(read(b, o))
    }
}
impl<T: Field, const N: usize> Field for [T; N] {
    const WIDTH: usize = T::WIDTH * N;
    fn read(b: &[u8], o: usize) -> Self {
        std::array::from_fn(|i| read(b, o + i * T::WIDTH))
    }
}
impl<const N: usize> Field for Ascii<N> {
    const WIDTH: usize = N;
    fn read(b: &[u8], o: usize) -> Self {
        Self(read(b, o))
    }
}
macro_rules! record {
    ($name:ident, $b:ident, { $($field:ident: $ty:ty => $key:literal = $value:expr;)* }) => {
        #[derive(Debug, Clone, PartialEq, Eq)]
        pub struct $name { $(pub $field: $ty,)* }
        impl $name { fn read($b: &[u8]) -> Self { Self { $($field: $value,)* } } }
        impl Canonical for $name {
            fn canonical(&self) -> Value { canonical::object([$(($key,self.$field.canonical()),)*]) }
        }
    };
}
pub(crate) use record;

pub(crate) fn exact(name: &str, expected: usize, actual: usize) -> Result<(), Error> {
    if actual != expected {
        return Err(Error::InvalidData(format!(
            "{name} expects {expected} bytes, got {actual}"
        )));
    }
    Ok(())
}

record!(Constants, b, {
    float_constants: [F32; 40] => "FloatConstants" = read(b,0);
    damage_constants: [[F32; 20]; 20] => "DamageConstants" = read(b,160);
});

impl Constants {
    pub const SIZE: usize = 1760;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataConstantsIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

record!(Hardpoint, b, {
    interior_sound: i16 => "InteriorSound" = read(b,0);
    turn_sound: i16 => "TurnSound" = read(b,2);
    frame_name: Ascii<13> => "FrameName" = read(b,4);
    location_abreviation: Ascii<9> => "LocationAbreviation" = read(b,17);
    part_mask: PartMask => "PartMask" = read(b,26);
    fixed: bool => "Fixed" = b[28] != 0;
});

record!(Hull, b, {
    price: i32 => "Price" = read(b,0);
    time_to_build: u32 => "TimeToBuild" = read(b,4);
    model_name: Ascii<14> => "ModelName" = read(b,8);
    icon_name: Ascii<13> => "IconName" = read(b,22);
    name: Ascii<25> => "Name" = read(b,35);
    description: Ascii<201> => "Description" = read(b,60);
    group_id: i8 => "GroupId" = read(b,261);
    ttbm_required: TechMask => "TtbmRequired" = read(b,262);
    ttbm_effects: TechMask => "TtbmEffects" = read(b,312);
    mass: F32 => "Mass" = read(b,364);
    signature: F32 => "Signature" = read(b,368);
    speed: F32 => "Speed" = read(b,372);
    max_turn_rates: [F32; 3] => "MaxTurnRates" = read(b,376);
    turn_torques: [F32; 3] => "TurnTorques" = read(b,388);
    thrust: F32 => "Thrust" = read(b,400);
    side_multiplier: F32 => "SideMultiplier" = read(b,404);
    back_multiplier: F32 => "BackMultiplier" = read(b,408);
    scanner_range: F32 => "ScannerRange" = read(b,412);
    max_fuel: F32 => "MaxFuel" = read(b,416);
    ecm: F32 => "Ecm" = read(b,420);
    length: F32 => "Length" = read(b,424);
    max_energy: F32 => "MaxEnergy" = read(b,428);
    recharge_rate: F32 => "RechargeRate" = read(b,432);
    ripcord_speed: F32 => "RipcordSpeed" = read(b,436);
    ripcord_cost: F32 => "RipcordCost" = read(b,440);
    max_ammo: i16 => "MaxAmmo" = read(b,444);
    hull_id: i16 => "HullId" = read(b,446);
    successor_hull_id: i16 => "SuccessorHullId" = read(b,448);
    max_weapons: u8 => "MaxWeapons" = read(b,450);
    max_fixed_weapons: u8 => "MaxFixedWeapons" = read(b,451);
    hit_points: F32 => "HitPoints" = read(b,452);
    hardpoint_offset: i16 => "HardpointOffset" = read(b,456);
    defense_type: u8 => "DefenseType" = read(b,458);
    capacity_magazine: i16 => "CapacityMagazine" = read(b,460);
    capacity_dispenser: i16 => "CapacityDispenser" = read(b,462);
    capacity_chaff_launcher: i16 => "CapacityChaffLauncher" = read(b,464);
    preferred_parts_types: [i16; 14] => "PreferredPartsTypes" = read(b,466);
    habm_capabilities: HullCapabilities => "HabmCapabilities" = read(b,494);
    texture_name: Ascii<13> => "TextureName" = read(b,496);
    pm_equipment: [PartMask; 8] => "PmEquipment" = read(b,510);
    interior_sound: i16 => "InteriorSound" = read(b,526);
    exterior_sound: i16 => "ExteriorSound" = read(b,528);
    main_thruster_interior_sound: i16 => "MainThrusterInteriorSound" = read(b,530);
    main_thruster_exterior_sound: i16 => "MainThrusterExteriorSound" = read(b,532);
    manuvering_thruster_interior_sound: i16 => "ManuveringThrusterInteriorSound" = read(b,534);
    manuvering_thruster_exterior_sound: i16 => "ManuveringThrusterExteriorSound" = read(b,536);
    hardpoints: Vec<Hardpoint> => "Hardpoints" = b[540..].chunks_exact(30).map(Hardpoint::read).collect();
});

impl Hull {
    pub const SIZE: usize = 540;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        if b.len() < Self::SIZE {
            return Err(Error::InvalidData(format!(
                "DataHullTypeIGC needs at least 540 bytes, got {}",
                b.len()
            )));
        }
        let max = b[450];
        let expected = Self::SIZE + 30 * usize::from(max);
        if b.len() != expected {
            return Err(Error::InvalidData(format!(
                "DataHullTypeIGC: maxWeapons={max} implies {expected} bytes, got {}",
                b.len()
            )));
        }
        // C# uses base 540 even when the stored HardpointOffset differs.
        Ok(Self::read(b))
    }
}
/// Native EquipmentType signed short (Igc/igc.h:530-539).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(i16)]
pub enum Equipment {
    ChaffLauncher = 0,
    Weapon = 1,
    Magazine = 2,
    Dispenser = 3,
    Shield = 4,
    Cloak = 5,
    Pack = 6,
    Afterburner = 7,
}
impl Equipment {
    pub fn name(self) -> &'static str {
        match self {
            Self::ChaffLauncher => "ChaffLauncher",
            Self::Weapon => "Weapon",
            Self::Magazine => "Magazine",
            Self::Dispenser => "Dispenser",
            Self::Shield => "Shield",
            Self::Cloak => "Cloak",
            Self::Pack => "Pack",
            Self::Afterburner => "Afterburner",
        }
    }
}
impl Canonical for Equipment {
    fn canonical(&self) -> Value {
        (*self as i16).canonical()
    }
}

record!(Weapon, b, {
    dtime_ready: F32 => "DtimeReady" = read(b,396);
    dtime_burst: F32 => "DtimeBurst" = read(b,400);
    energy_per_shot: F32 => "EnergyPerShot" = read(b,404);
    dispersion: F32 => "Dispersion" = read(b,408);
    c_ammo_per_shot: i16 => "CAmmoPerShot" = read(b,412);
    projectile_type_id: i16 => "ProjectileTypeId" = read(b,414);
    activate_sound: i16 => "ActivateSound" = read(b,416);
    single_shot_sound: i16 => "SingleShotSound" = read(b,418);
    burst_sound: i16 => "BurstSound" = read(b,420);
    equipment_type: Equipment => "EquipmentType" = Equipment::Weapon;
});

record!(Shield, b, {
    rate_regen: F32 => "RateRegen" = read(b,396);
    max_strength: F32 => "MaxStrength" = read(b,400);
    defense_type: u8 => "DefenseType" = read(b,404);
    activate_sound: i16 => "ActivateSound" = read(b,406);
    deactivate_sound: i16 => "DeactivateSound" = read(b,408);
    equipment_type: Equipment => "EquipmentType" = Equipment::Shield;
});

record!(Cloak, b, {
    energy_consumption: F32 => "EnergyConsumption" = read(b,396);
    max_cloaking: F32 => "MaxCloaking" = read(b,400);
    on_rate: F32 => "OnRate" = read(b,404);
    off_rate: F32 => "OffRate" = read(b,408);
    engage_sound: i16 => "EngageSound" = read(b,412);
    disengage_sound: i16 => "DisengageSound" = read(b,414);
    equipment_type: Equipment => "EquipmentType" = Equipment::Cloak;
});

record!(Afterburner, b, {
    fuel_consumption: F32 => "FuelConsumption" = read(b,396);
    max_thrust: F32 => "MaxThrust" = read(b,400);
    on_rate: F32 => "OnRate" = read(b,404);
    off_rate: F32 => "OffRate" = read(b,408);
    interior_sound: i16 => "InteriorSound" = read(b,412);
    exterior_sound: i16 => "ExteriorSound" = read(b,414);
    equipment_type: Equipment => "EquipmentType" = Equipment::Afterburner;
});

record!(Pack, b, {
    pack_type: u8 => "PackType" = read(b,396);
    amount: i16 => "Amount" = read(b,398);
    equipment_type: Equipment => "EquipmentType" = Equipment::Pack;
});

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum PartTail {
    Weapon(Weapon),
    Shield(Shield),
    Cloak(Cloak),
    Afterburner(Afterburner),
    Pack(Pack),
}
impl PartTail {
    pub fn equipment(&self) -> Equipment {
        match self {
            Self::Weapon(_) => Equipment::Weapon,
            Self::Shield(_) => Equipment::Shield,
            Self::Cloak(_) => Equipment::Cloak,
            Self::Afterburner(_) => Equipment::Afterburner,
            Self::Pack(_) => Equipment::Pack,
        }
    }
}
impl Canonical for PartTail {
    fn canonical(&self) -> Value {
        match self {
            Self::Weapon(v) => v.canonical(),
            Self::Shield(v) => v.canonical(),
            Self::Cloak(v) => v.canonical(),
            Self::Afterburner(v) => v.canonical(),
            Self::Pack(v) => v.canonical(),
        }
    }
}

record!(Part, b, {
    price: i32 => "Price" = read(b,0);
    time_to_build: u32 => "TimeToBuild" = read(b,4);
    model_name: Ascii<14> => "ModelName" = read(b,8);
    icon_name: Ascii<13> => "IconName" = read(b,22);
    name: Ascii<25> => "Name" = read(b,35);
    description: Ascii<201> => "Description" = read(b,60);
    group_id: u8 => "GroupId" = read(b,261);
    ttbm_required: TechMask => "TtbmRequired" = read(b,262);
    ttbm_effects: TechMask => "TtbmEffects" = read(b,312);
    mass: F32 => "Mass" = read(b,364);
    signature: F32 => "Signature" = read(b,368);
    part_id: i16 => "PartId" = read(b,372);
    successor_part_id: i16 => "SuccessorPartId" = read(b,374);
    part_mask: PartMask => "PartMask" = read(b,378);
    inventory_line_mdl: Ascii<13> => "InventoryLineMdl" = read(b,380);
    equipment_type: Equipment => "EquipmentType" = match read::<i16>(b,376) { 1=>Equipment::Weapon, 4=>Equipment::Shield, 5=>Equipment::Cloak, 7=>Equipment::Afterburner, 6=>Equipment::Pack, _=>unreachable!("validated equipment") };
    type_: PartTail => "Type" = match read::<i16>(b,376) { 1=>PartTail::Weapon(Weapon::read(b)), 4=>PartTail::Shield(Shield::read(b)), 5=>PartTail::Cloak(Cloak::read(b)), 7=>PartTail::Afterburner(Afterburner::read(b)), 6=>PartTail::Pack(Pack::read(b)), _=>unreachable!("validated equipment") };
});

impl Part {
    pub fn equipment(&self) -> Equipment {
        self.type_.equipment()
    }
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        if b.len() < 396 {
            return Err(Error::InvalidData(format!(
                "DataPartTypeIGC needs at least 396 bytes, got {}",
                b.len()
            )));
        }
        let et = read::<i16>(b, 376);
        let (equipment, expected) = match et {
            1 => (Equipment::Weapon, 424),
            4 => (Equipment::Shield, 412),
            5 => (Equipment::Cloak, 416),
            7 => (Equipment::Afterburner, 416),
            6 => (Equipment::Pack, 400),
            _ => {
                return Err(Error::InvalidData(format!(
                    "DataPartTypeIGC: unsupported equipmentType {et}"
                )));
            }
        };
        if b.len() != expected {
            return Err(Error::InvalidData(format!(
                "DataPartTypeIGC: equipmentType {et} ({}) implies {expected} bytes, got {}",
                equipment.name(),
                b.len()
            )));
        }
        Ok(Self::read(b))
    }
}

record!(Launcher, b, {
    amount: i16 => "Amount" = read(b,0);
    part_id: i16 => "PartId" = read(b,2);
    successor_part_id: i16 => "SuccessorPartId" = read(b,4);
    launch_count: i16 => "LaunchCount" = read(b,6);
    expendabletype_id: i16 => "ExpendabletypeId" = read(b,8);
    inventory_line_mdl: Ascii<13> => "InventoryLineMdl" = read(b,10);
});

impl Launcher {
    pub const SIZE: usize = 24;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataLauncherTypeIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

/// Dense immutable rows with O(1) expected ID lookup, no allocation on get.
#[derive(Debug)]
pub struct Table<T> {
    rows: Vec<T>,
    indices: HashMap<i16, usize>,
}
impl<T> Default for Table<T> {
    fn default() -> Self {
        Self {
            rows: Vec::new(),
            indices: HashMap::new(),
        }
    }
}
impl<T> Table<T> {
    pub(crate) fn with_capacity(count: usize) -> Self {
        Self {
            rows: Vec::with_capacity(count),
            indices: HashMap::with_capacity(count),
        }
    }
    pub fn rows(&self) -> &[T] {
        &self.rows
    }
    pub fn get(&self, id: i16) -> Option<&T> {
        self.index(id).map(|i| &self.rows[i])
    }
    pub fn index(&self, id: i16) -> Option<usize> {
        self.indices.get(&id).copied()
    }
    pub(crate) fn push(&mut self, id: i16, value: T, kind: &str) -> Result<(), Error> {
        use std::collections::hash_map::Entry;
        match self.indices.entry(id) {
            Entry::Occupied(_) => Err(Error::InvalidData(format!(
                "duplicate {kind} ID {id} in one core"
            ))),
            Entry::Vacant(entry) => {
                entry.insert(self.rows.len());
                self.rows.push(value);
                Ok(())
            }
        }
    }
}

/// Explicit partial catalog. Known H19 tables remain in File for its consumer;
/// this type makes no claim to validate/decode those tables or references.
#[derive(Debug)]
pub struct CoreParts {
    pub version: i32,
    pub constants: Constants,
    pub hulls: Table<Hull>,
    pub parts: Table<Part>,
    pub launchers: Table<Launcher>,
}
impl CoreParts {
    pub fn load(file: &File<'_>) -> Result<Self, Error> {
        if file.wrapper != Wrapper::VersionAndDataSize {
            return Err(Error::InvalidData(format!(
                "StaticCore.Load expects a VersionAndDataSize core, got {}",
                file.wrapper.name()
            )));
        }
        let version = file
            .version
            .ok_or_else(|| Error::InvalidData("StaticCore: core has no version word".into()))?;
        // One allocation per row slab/index: framing already validated sizes.
        // Counting preserves insertion order and avoids growth/realloc copies.
        let mut counts = [0usize; 3];
        for r in file.records() {
            match r.kind {
                ObjectType::HULL_TYPE => counts[0] += 1,
                ObjectType::PART_TYPE if r.payload.len() == 24 => counts[2] += 1,
                ObjectType::PART_TYPE => counts[1] += 1,
                _ => (),
            }
        }
        let mut constants = None;
        let mut hulls = Table::with_capacity(counts[0]);
        let mut parts = Table::with_capacity(counts[1]);
        let mut launchers = Table::with_capacity(counts[2]);
        for record in file.records() {
            let b = record.payload;
            match record.kind {
                ObjectType::CONSTANTS => {
                    let value = Constants::decode(b)?;
                    if constants.replace(value).is_some() {
                        return Err(Error::InvalidData(format!(
                            "duplicate Constants record in core (version {version})"
                        )));
                    }
                }
                ObjectType::HULL_TYPE => {
                    let value = Hull::decode(b)?;
                    hulls.push(value.hull_id, value, "hull")?;
                }
                ObjectType::PART_TYPE if b.len() == 24 => {
                    let value = Launcher::decode(b)?;
                    launchers.push(value.part_id, value, "launcher")?;
                }
                ObjectType::PART_TYPE => {
                    let value = Part::decode(b)?;
                    parts.push(value.part_id, value, "part")?;
                }
                // RS-H19: deliberately retain framing, do not invent empty decoded rows.
                ObjectType(22..=28 | 31..=33) => (),
                kind => {
                    return Err(Error::InvalidData(format!(
                        "StaticCore: unexpected record type {kind} ({}) in a static core (version {version}); map/runtime objects do not belong here.",
                        object_name(kind)
                    )));
                }
            }
        }
        let constants = constants.ok_or_else(|| {
            Error::InvalidData(format!(
                "StaticCore: no Constants record in core (version {version})"
            ))
        })?;
        Ok(Self {
            version,
            constants,
            hulls,
            parts,
            launchers,
        })
    }
    /// Same table-name ordering and canonical rows as RS-H06, projected to H18.
    pub fn canonical_tables(&self) -> Value {
        canonical::object([
            ("Constants", Value::Array(vec![self.constants.canonical()])),
            ("HullTypes", self.hulls.rows.canonical()),
            ("Launchers", self.launchers.rows.canonical()),
            ("PartTypes", self.parts.rows.canonical()),
        ])
    }

    /// RS-H06 input manifest, projected to the four covered tables. Row hashes
    /// include the exact .NET escaping/indentation and final newline.
    pub fn dump_input(&self, file: &File<'_>, raw: &[u8], locator: &str, encrypted: bool) -> Value {
        let rows = self.canonical_tables();
        let mut tables = Vec::new();
        for name in ["Constants", "HullTypes", "Launchers", "PartTypes"] {
            let canonical = &rows[name];
            let id_field = if name == "HullTypes" {
                "HullId"
            } else {
                "PartId"
            };
            let ids: Vec<Value> = canonical
                .as_array()
                .expect("rows")
                .iter()
                .map(|r| r[id_field].clone())
                .collect();
            tables.push(serde_json::json!({
                "name": name, "rowCount": ids.len(), "ids": ids,
                "sha256": canonical::sha256(&canonical::bytes(canonical)), "canonical": canonical,
            }));
        }
        serde_json::json!({
            "locator": locator, "encrypted": encrypted, "inputSha256": canonical::sha256(raw),
            "wrapper": file.wrapper.name(), "version": file.version,
            "recordCount": file.records().count(), "tables": tables,
        })
    }
}
fn object_name(kind: ObjectType) -> String {
    kind.name()
        .map_or_else(|| kind.0.to_string(), str::to_owned)
}
