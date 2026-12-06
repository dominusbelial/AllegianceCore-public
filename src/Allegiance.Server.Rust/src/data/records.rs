//! RS-H19 remaining native records. Sources: C# Data*IGC.Decode;
//! native Igc/igc.h:1709-1751,1891-2118,2506-2529,2634-2708 (layouts below).
//! Reuses H18 checked field reads, fixed ASCII/raw float bits and dense tables.
use super::{
    canonical::{self, Canonical},
    core_parts::{Ascii, F32, Field, PartMask, TechMask, exact, read, record},
    igc::Error,
};
use serde_json::Value;

macro_rules! mask {
    ($name:ident) => {
        #[derive(Debug, Clone, Copy, PartialEq, Eq)]
        #[repr(transparent)]
        pub struct $name(pub i16);
        impl $name {
            pub fn contains(self, bits: Self) -> bool {
                self.0 & bits.0 == bits.0
            }
            pub fn intersects(self, bits: Self) -> bool {
                self.0 & bits.0 != 0
            }
        }
        impl Field for $name {
            const WIDTH: usize = 2;
            fn read(b: &[u8], o: usize) -> Self {
                Self(read(b, o))
            }
        }
        impl Canonical for $name {
            fn canonical(&self) -> Value {
                self.0.canonical()
            }
        }
    };
}
mask!(StationCapabilities);
mask!(AsteroidCapabilities);
mask!(ExpendableCapabilities);
/// Unknown treasure tags survive decoding, like C# enum casts (igc.h:2086-2091).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct TreasureCode(pub u8);
impl TreasureCode {
    pub const PART: Self = Self(1);
    pub const POWERUP: Self = Self(2);
    pub const DEVELOPMENT: Self = Self(3);
    pub const CASH: Self = Self(4);
    pub const FLAG: Self = Self(5);
}
impl Field for TreasureCode {
    const WIDTH: usize = 1;
    fn read(b: &[u8], o: usize) -> Self {
        Self(b[o])
    }
}
impl Canonical for TreasureCode {
    fn canonical(&self) -> Value {
        self.0.canonical()
    }
}

// Native Igc/igc.h:1904-1911,1924-1937; DataProjectileTypeIGC.Decode (C# widths/policy).
record!(Projectile, b, {
    color: [F32; 4] => "Color" = read(b,0);
    radius: F32 => "Radius" = read(b,16);
    rotation: F32 => "Rotation" = read(b,20);
    model_name: Ascii<13> => "ModelName" = read(b,24);
    texture_name: Ascii<13> => "TextureName" = read(b,37);
    power: F32 => "Power" = read(b,52);
    blast_power: F32 => "BlastPower" = read(b,56);
    blast_radius: F32 => "BlastRadius" = read(b,60);
    speed: F32 => "Speed" = read(b,64);
    lifespan: F32 => "Lifespan" = read(b,68);
    projectile_type_id: i16 => "ProjectileTypeId" = read(b,72);
    damage_type: u8 => "DamageType" = read(b,74);
    absolute_f: bool => "AbsoluteF" = b[75] != 0;
    directional: bool => "Directional" = b[76] != 0;
    width: F32 => "Width" = read(b,80);
    ambient_sound: i16 => "AmbientSound" = read(b,84);
});
impl Projectile {
    pub const SIZE: usize = 88;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataProjectileTypeIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:1947-1996; DataMissileTypeIGC.Decode (C# widths/policy).
record!(Missile, b, {
    color: [F32; 4] => "Color" = read(b,0);
    radius: F32 => "Radius" = read(b,16);
    rotation: F32 => "Rotation" = read(b,20);
    model_name: Ascii<13> => "ModelName" = read(b,24);
    texture_name: Ascii<13> => "TextureName" = read(b,37);
    load_time: F32 => "LoadTime" = read(b,52);
    lifespan: F32 => "Lifespan" = read(b,56);
    signature: F32 => "Signature" = read(b,60);
    price: i32 => "Price" = read(b,64);
    time_to_build: u32 => "TimeToBuild" = read(b,68);
    launcher_model_name: Ascii<14> => "LauncherModelName" = read(b,72);
    launcher_icon_name: Ascii<13> => "LauncherIconName" = read(b,86);
    launcher_name: Ascii<25> => "LauncherName" = read(b,99);
    launcher_description: Ascii<201> => "LauncherDescription" = read(b,124);
    launcher_group_id: u8 => "LauncherGroupId" = read(b,325);
    launcher_ttbm_required: TechMask => "LauncherTtbmRequired" = read(b,326);
    launcher_ttbm_effects: TechMask => "LauncherTtbmEffects" = read(b,376);
    launcher_signature: F32 => "LauncherSignature" = read(b,428);
    launcher_mass: F32 => "LauncherMass" = read(b,432);
    launcher_part_mask: PartMask => "LauncherPartMask" = read(b,436);
    launcher_expendable_size: i16 => "LauncherExpendableSize" = read(b,438);
    hit_points: F32 => "HitPoints" = read(b,440);
    defense_type: u8 => "DefenseType" = read(b,444);
    expendable_type_id: i16 => "ExpendableTypeId" = read(b,446);
    eabm_capabilities: ExpendableCapabilities => "EabmCapabilities" = read(b,448);
    icon_name: Ascii<13> => "IconName" = read(b,450);
    acceleration: F32 => "Acceleration" = read(b,464);
    turn_rate: F32 => "TurnRate" = read(b,468);
    initial_speed: F32 => "InitialSpeed" = read(b,472);
    lock_time: F32 => "LockTime" = read(b,476);
    ready_time: F32 => "ReadyTime" = read(b,480);
    max_lock: F32 => "MaxLock" = read(b,484);
    chaff_resistance: F32 => "ChaffResistance" = read(b,488);
    dispersion: F32 => "Dispersion" = read(b,492);
    lock_angle: F32 => "LockAngle" = read(b,496);
    power: F32 => "Power" = read(b,500);
    blast_power: F32 => "BlastPower" = read(b,504);
    blast_radius: F32 => "BlastRadius" = read(b,508);
    width: F32 => "Width" = read(b,512);
    damage_type: u8 => "DamageType" = read(b,516);
    directional: bool => "Directional" = b[517] != 0;
    launch_sound: i16 => "LaunchSound" = read(b,518);
    ambient_sound: i16 => "AmbientSound" = read(b,520);
    has_capture_capability: bool => "HasCaptureCapability" = read::<i16>(b,448) & 1 != 0;
    has_warp_bomb_capability: bool => "HasWarpBombCapability" = read::<i16>(b,448) & 0x06 != 0;
});
impl Missile {
    pub const SIZE: usize = 524;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataMissileTypeIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:1947-1958,1990-1996; DataMineTypeIGC.Decode (C# widths/policy).
record!(Mine, b, {
    color: [F32; 4] => "Color" = read(b,0);
    radius: F32 => "Radius" = read(b,16);
    rotation: F32 => "Rotation" = read(b,20);
    model_name: Ascii<13> => "ModelName" = read(b,24);
    texture_name: Ascii<13> => "TextureName" = read(b,37);
    load_time: F32 => "LoadTime" = read(b,52);
    lifespan: F32 => "Lifespan" = read(b,56);
    signature: F32 => "Signature" = read(b,60);
    price: i32 => "Price" = read(b,64);
    time_to_build: u32 => "TimeToBuild" = read(b,68);
    launcher_model_name: Ascii<14> => "LauncherModelName" = read(b,72);
    launcher_icon_name: Ascii<13> => "LauncherIconName" = read(b,86);
    launcher_name: Ascii<25> => "LauncherName" = read(b,99);
    launcher_description: Ascii<201> => "LauncherDescription" = read(b,124);
    launcher_group_id: u8 => "LauncherGroupId" = read(b,325);
    launcher_ttbm_required: TechMask => "LauncherTtbmRequired" = read(b,326);
    launcher_ttbm_effects: TechMask => "LauncherTtbmEffects" = read(b,376);
    launcher_signature: F32 => "LauncherSignature" = read(b,428);
    launcher_mass: F32 => "LauncherMass" = read(b,432);
    launcher_part_mask: PartMask => "LauncherPartMask" = read(b,436);
    launcher_expendable_size: i16 => "LauncherExpendableSize" = read(b,438);
    hit_points: F32 => "HitPoints" = read(b,440);
    defense_type: u8 => "DefenseType" = read(b,444);
    expendable_type_id: i16 => "ExpendableTypeId" = read(b,446);
    eabm_capabilities: ExpendableCapabilities => "EabmCapabilities" = read(b,448);
    icon_name: Ascii<13> => "IconName" = read(b,450);
    mine_radius: F32 => "MineRadius" = read(b,464);
    power: F32 => "Power" = read(b,468);
    endurance: F32 => "Endurance" = read(b,472);
    damage_type: u8 => "DamageType" = read(b,476);
});
impl Mine {
    pub const SIZE: usize = 480;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataMineTypeIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:1947-1958,2003-2017; DataProbeTypeIGC.Decode (C# widths/policy).
record!(Probe, b, {
    color: [F32; 4] => "Color" = read(b,0);
    radius: F32 => "Radius" = read(b,16);
    rotation: F32 => "Rotation" = read(b,20);
    model_name: Ascii<13> => "ModelName" = read(b,24);
    texture_name: Ascii<13> => "TextureName" = read(b,37);
    load_time: F32 => "LoadTime" = read(b,52);
    lifespan: F32 => "Lifespan" = read(b,56);
    signature: F32 => "Signature" = read(b,60);
    price: i32 => "Price" = read(b,64);
    time_to_build: u32 => "TimeToBuild" = read(b,68);
    launcher_model_name: Ascii<14> => "LauncherModelName" = read(b,72);
    launcher_icon_name: Ascii<13> => "LauncherIconName" = read(b,86);
    launcher_name: Ascii<25> => "LauncherName" = read(b,99);
    launcher_description: Ascii<201> => "LauncherDescription" = read(b,124);
    launcher_group_id: u8 => "LauncherGroupId" = read(b,325);
    launcher_ttbm_required: TechMask => "LauncherTtbmRequired" = read(b,326);
    launcher_ttbm_effects: TechMask => "LauncherTtbmEffects" = read(b,376);
    launcher_signature: F32 => "LauncherSignature" = read(b,428);
    launcher_mass: F32 => "LauncherMass" = read(b,432);
    launcher_part_mask: PartMask => "LauncherPartMask" = read(b,436);
    launcher_expendable_size: i16 => "LauncherExpendableSize" = read(b,438);
    hit_points: F32 => "HitPoints" = read(b,440);
    defense_type: u8 => "DefenseType" = read(b,444);
    expendable_type_id: i16 => "ExpendableTypeId" = read(b,446);
    eabm_capabilities: ExpendableCapabilities => "EabmCapabilities" = read(b,448);
    icon_name: Ascii<13> => "IconName" = read(b,450);
    scanner_range: F32 => "ScannerRange" = read(b,464);
    dtime_burst: F32 => "DtimeBurst" = read(b,468);
    dispersion: F32 => "Dispersion" = read(b,472);
    accuracy: F32 => "Accuracy" = read(b,476);
    ammo: i16 => "Ammo" = read(b,480);
    projectile_type_id: i16 => "ProjectileTypeId" = read(b,482);
    ambient_sound: i16 => "AmbientSound" = read(b,484);
    dt_ripcord: F32 => "DtRipcord" = read(b,488);
});
impl Probe {
    pub const SIZE: usize = 492;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataProbeTypeIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:1947-1958,1998-2002; DataChaffTypeIGC.Decode (C# widths/policy).
record!(Chaff, b, {
    color: [F32; 4] => "Color" = read(b,0);
    radius: F32 => "Radius" = read(b,16);
    rotation: F32 => "Rotation" = read(b,20);
    model_name: Ascii<13> => "ModelName" = read(b,24);
    texture_name: Ascii<13> => "TextureName" = read(b,37);
    load_time: F32 => "LoadTime" = read(b,52);
    lifespan: F32 => "Lifespan" = read(b,56);
    signature: F32 => "Signature" = read(b,60);
    price: i32 => "Price" = read(b,64);
    time_to_build: u32 => "TimeToBuild" = read(b,68);
    launcher_model_name: Ascii<14> => "LauncherModelName" = read(b,72);
    launcher_icon_name: Ascii<13> => "LauncherIconName" = read(b,86);
    launcher_name: Ascii<25> => "LauncherName" = read(b,99);
    launcher_description: Ascii<201> => "LauncherDescription" = read(b,124);
    launcher_group_id: u8 => "LauncherGroupId" = read(b,325);
    launcher_ttbm_required: TechMask => "LauncherTtbmRequired" = read(b,326);
    launcher_ttbm_effects: TechMask => "LauncherTtbmEffects" = read(b,376);
    launcher_signature: F32 => "LauncherSignature" = read(b,428);
    launcher_mass: F32 => "LauncherMass" = read(b,432);
    launcher_part_mask: PartMask => "LauncherPartMask" = read(b,436);
    launcher_expendable_size: i16 => "LauncherExpendableSize" = read(b,438);
    hit_points: F32 => "HitPoints" = read(b,440);
    defense_type: u8 => "DefenseType" = read(b,444);
    expendable_type_id: i16 => "ExpendableTypeId" = read(b,446);
    eabm_capabilities: ExpendableCapabilities => "EabmCapabilities" = read(b,448);
    icon_name: Ascii<13> => "IconName" = read(b,450);
    chaff_strength: F32 => "ChaffStrength" = read(b,464);
});
impl Chaff {
    pub const SIZE: usize = 468;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataChaffTypeIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:2071-2084; DataCivilizationIGC.Decode (C# widths/policy).
record!(Civilization, b, {
    income_money: F32 => "IncomeMoney" = read(b,0);
    bonus_money: F32 => "BonusMoney" = read(b,4);
    name: Ascii<25> => "Name" = read(b,8);
    icon_name: Ascii<13> => "IconName" = read(b,33);
    hud_name: Ascii<13> => "HudName" = read(b,46);
    ttbm_base_techs: TechMask => "TtbmBaseTechs" = read(b,59);
    ttbm_no_dev_techs: TechMask => "TtbmNoDevTechs" = read(b,109);
    gas_base_attributes: [F32; 25] => "GasBaseAttributes" = read(b,160);
    lifepod: i16 => "Lifepod" = read(b,260);
    civilization_id: i16 => "CivilizationId" = read(b,262);
    initial_station_type_id: i16 => "InitialStationTypeId" = read(b,264);
});
impl Civilization {
    pub const SIZE: usize = 268;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataCivilizationIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:2649-2689; DataStationTypeIGC.Decode (C# widths/policy).
record!(StationType, b, {
    price: i32 => "Price" = read(b,0);
    time_to_build: u32 => "TimeToBuild" = read(b,4);
    model_name: Ascii<14> => "ModelName" = read(b,8);
    icon_name: Ascii<13> => "IconName" = read(b,22);
    name: Ascii<25> => "Name" = read(b,35);
    description: Ascii<201> => "Description" = read(b,60);
    group_id: u8 => "GroupId" = read(b,261);
    ttbm_required: TechMask => "TtbmRequired" = read(b,262);
    ttbm_effects: TechMask => "TtbmEffects" = read(b,312);
    signature: F32 => "Signature" = read(b,364);
    max_armor_hit_points: F32 => "MaxArmorHitPoints" = read(b,368);
    max_shield_hit_points: F32 => "MaxShieldHitPoints" = read(b,372);
    armor_regeneration: F32 => "ArmorRegeneration" = read(b,376);
    shield_regeneration: F32 => "ShieldRegeneration" = read(b,380);
    scanner_range: F32 => "ScannerRange" = read(b,384);
    income: i32 => "Income" = read(b,388);
    radius: F32 => "Radius" = read(b,392);
    ttbm_local: TechMask => "TtbmLocal" = read(b,396);
    station_type_id: i16 => "StationTypeId" = read(b,446);
    successor_station_type_id: i16 => "SuccessorStationTypeId" = read(b,448);
    defense_type_armor: u8 => "DefenseTypeArmor" = read(b,450);
    defense_type_shield: u8 => "DefenseTypeShield" = read(b,451);
    sabm_capabilities: StationCapabilities => "SabmCapabilities" = read(b,452);
    aabm_build: AsteroidCapabilities => "AabmBuild" = read(b,454);
    class_id: u8 => "ClassId" = read(b,456);
    construction_drone_type_id: i16 => "ConstructionDroneTypeId" = read(b,458);
    constructor_need_rock_sound: i16 => "ConstructorNeedRockSound" = read(b,460);
    constructor_under_attack_sound: i16 => "ConstructorUnderAttackSound" = read(b,462);
    constructor_destroyed_sound: i16 => "ConstructorDestroyedSound" = read(b,464);
    completion_sound: i16 => "CompletionSound" = read(b,466);
    interior_sound: i16 => "InteriorSound" = read(b,468);
    exterior_sound: i16 => "ExteriorSound" = read(b,470);
    interior_alert_sound: i16 => "InteriorAlertSound" = read(b,472);
    under_attack_sound: i16 => "UnderAttackSound" = read(b,474);
    critical_sound: i16 => "CriticalSound" = read(b,476);
    destroyed_sound: i16 => "DestroyedSound" = read(b,478);
    captured_sound: i16 => "CapturedSound" = read(b,480);
    enemy_captured_sound: i16 => "EnemyCapturedSound" = read(b,482);
    enemy_destroyed_sound: i16 => "EnemyDestroyedSound" = read(b,484);
    texture_name: Ascii<13> => "TextureName" = read(b,486);
    builder_name: Ascii<25> => "BuilderName" = read(b,499);
});
impl StationType {
    pub const SIZE: usize = 524;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataStationTypeIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:2691-2696; DataDevelopmentIGC.Decode (C# widths/policy).
record!(Development, b, {
    price: i32 => "Price" = read(b,0);
    time_to_build: u32 => "TimeToBuild" = read(b,4);
    model_name: Ascii<14> => "ModelName" = read(b,8);
    icon_name: Ascii<13> => "IconName" = read(b,22);
    name: Ascii<25> => "Name" = read(b,35);
    description: Ascii<201> => "Description" = read(b,60);
    group_id: u8 => "GroupId" = read(b,261);
    ttbm_required: TechMask => "TtbmRequired" = read(b,262);
    ttbm_effects: TechMask => "TtbmEffects" = read(b,312);
    gas: [F32; 25] => "Gas" = read(b,364);
    development_id: i16 => "DevelopmentId" = read(b,464);
    completion_sound: i16 => "CompletionSound" = read(b,466);
});
impl Development {
    pub const SIZE: usize = 468;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataDevelopmentIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:2698-2709; DataDroneTypeIGC.Decode (C# widths/policy).
record!(Drone, b, {
    price: i32 => "Price" = read(b,0);
    time_to_build: u32 => "TimeToBuild" = read(b,4);
    model_name: Ascii<14> => "ModelName" = read(b,8);
    icon_name: Ascii<13> => "IconName" = read(b,22);
    name: Ascii<25> => "Name" = read(b,35);
    description: Ascii<201> => "Description" = read(b,60);
    group_id: u8 => "GroupId" = read(b,261);
    ttbm_required: TechMask => "TtbmRequired" = read(b,262);
    ttbm_effects: TechMask => "TtbmEffects" = read(b,312);
    shoot_skill: F32 => "ShootSkill" = read(b,364);
    move_skill: F32 => "MoveSkill" = read(b,368);
    bravery: F32 => "Bravery" = read(b,372);
    pilot_type: u8 => "PilotType" = read(b,376);
    hull_type_id: i16 => "HullTypeId" = read(b,378);
    drone_type_id: i16 => "DroneTypeId" = read(b,380);
    etid_laid: i16 => "EtidLaid" = read(b,382);
});
impl Drone {
    pub const SIZE: usize = 384;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataDroneTypeIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:1733-1751; DataClusterIGC.Decode (C# widths/policy).
record!(Cluster, b, {
    star_seed: u32 => "StarSeed" = read(b,0);
    light_direction: [F32; 3] => "LightDirection" = read(b,4);
    light_color: u32 => "LightColor" = read(b,16);
    screen_x: F32 => "ScreenX" = read(b,20);
    screen_y: F32 => "ScreenY" = read(b,24);
    cluster_id: i16 => "ClusterId" = read(b,28);
    debris: i16 => "Debris" = read(b,30);
    stars: i16 => "Stars" = read(b,32);
    name: Ascii<25> => "Name" = read(b,34);
    poster_name: Ascii<13> => "PosterName" = read(b,59);
    planet_name: Ascii<13> => "PlanetName" = read(b,72);
    planet_sin_latitude: u8 => "PlanetSinLatitude" = read(b,85);
    planet_longitude: u8 => "PlanetLongitude" = read(b,86);
    planet_radius: u8 => "PlanetRadius" = read(b,87);
    active: bool => "Active" = b[88] != 0;
    home_sector: bool => "HomeSector" = b[89] != 0;
});
impl Cluster {
    pub const SIZE: usize = 92;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataClusterIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:1722-1730,2506-2515; DataWarpIGC.Decode (C# widths/policy).
record!(Warp, b, {
    warp_id: i16 => "WarpId" = read(b,0);
    destination_id: i16 => "DestinationId" = read(b,2);
    radius: i16 => "Radius" = read(b,4);
    texture_name: Ascii<13> => "TextureName" = read(b,6);
    icon_name: Ascii<13> => "IconName" = read(b,19);
    name: Ascii<25> => "Name" = read(b,32);
    position: [F32; 3] => "Position" = read(b,60);
    forward: [F32; 3] => "Forward" = read(b,72);
    rotation: [F32; 4] => "Rotation" = read(b,84);
    signature: F32 => "Signature" = read(b,100);
    cluster_id: i16 => "ClusterId" = read(b,104);
    mass_limit: F32 => "MassLimit" = F32(0xbf800000);
});
impl Warp {
    pub const SIZE: usize = 108;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataWarpIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:2634-2647; DataStationIGC.Decode (C# widths/policy).
record!(Station, b, {
    position: [F32; 3] => "Position" = read(b,0);
    up: [F32; 3] => "Up" = read(b,12);
    forward: [F32; 3] => "Forward" = read(b,24);
    rotation: [F32; 4] => "Rotation" = read(b,36);
    cluster_id: i16 => "ClusterId" = read(b,52);
    side_id: i16 => "SideId" = read(b,54);
    station_id: i16 => "StationId" = read(b,56);
    station_type_id: i16 => "StationTypeId" = read(b,58);
    bp_hull: u8 => "BpHull" = read(b,60);
    bp_shield: u8 => "BpShield" = read(b,61);
    name: Ascii<25> => "Name" = read(b,62);
});
impl Station {
    pub const SIZE: usize = 88;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataStationIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:1709-1720,1891-1902; DataAsteroidIGC.Decode (C# widths/policy).
record!(Asteroid, b, {
    signature: F32 => "Signature" = read(b,0);
    position: [F32; 3] => "Position" = read(b,4);
    up: [F32; 3] => "Up" = read(b,16);
    forward: [F32; 3] => "Forward" = read(b,28);
    rotation: [F32; 4] => "Rotation" = read(b,40);
    ore: F32 => "Ore" = read(b,56);
    ore_max: F32 => "OreMax" = read(b,60);
    aabm_capabilities: AsteroidCapabilities => "AabmCapabilities" = read(b,64);
    asteroid_id: i16 => "AsteroidId" = read(b,66);
    hit_points: F32 => "HitPoints" = read(b,68);
    radius: i16 => "Radius" = read(b,72);
    model_name: Ascii<13> => "ModelName" = read(b,74);
    texture_name: Ascii<13> => "TextureName" = read(b,87);
    icon_name: Ascii<13> => "IconName" = read(b,100);
    cluster_id: i16 => "ClusterId" = read(b,116);
    name: Ascii<25> => "Name" = read(b,118);
    fraction: u8 => "Fraction" = read(b,143);
});
impl Asteroid {
    pub const SIZE: usize = 144;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataAsteroidIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:2517-2529; DataTreasureIGC.Decode (C# widths/policy).
record!(Treasure, b, {
    p0: [F32; 3] => "P0" = read(b,0);
    v0: [F32; 3] => "V0" = read(b,12);
    lifespan: F32 => "Lifespan" = read(b,24);
    time0: u32 => "Time0" = read(b,28);
    object_id: i16 => "ObjectId" = read(b,32);
    treasure_id: i16 => "TreasureId" = read(b,34);
    cluster_id: i16 => "ClusterId" = read(b,36);
    amount: i16 => "Amount" = read(b,38);
    treasure_code: TreasureCode => "TreasureCode" = read(b,40);
    create_now: bool => "CreateNow" = b[41] != 0;
});
impl Treasure {
    pub const SIZE: usize = 44;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        exact("DataTreasureIGC", Self::SIZE, b.len())?;
        Ok(Self::read(b))
    }
}

// Native Igc/igc.h:1913-1922; DataBuoyIGC.Decode (C# widths/policy).
record!(Buoy, b, {
    position: [F32; 3] => "Position" = read(b,0);
    cluster_id: i16 => "ClusterId" = read(b,12);
    type_: u8 => "Type" = read(b,14);
    buoy_id: i16 => "BuoyId" = read(b,16);
    visible: bool => "Visible" = b[18] != 0;
});
impl Buoy {
    pub const SIZE: usize = 20;
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        if b.len() < Self::SIZE {
            return Err(Error::Argument(format!(
                "DataBuoyIGC needs >= 20 bytes, got {}",
                b.len()
            )));
        }
        Ok(Self::read(b))
    }
}

// Native legacy on-disk TreasureData is 4 bytes (ushort ID); current native
// igc.h:2100 uses a wider ObjectID. Follow the C# reader, not native sizeof.
record!(TreasureData, b, {
    treasure_id: u16 => "TreasureId" = read(b,0);
    code: TreasureCode => "Code" = read(b,2);
    chance: u8 => "Chance" = read(b,3);
});
record!(TreasureSet, b, {
    name: Ascii<25> => "Name" = read(b,0);
    treasure_set_id: i16 => "TreasureSetId" = read(b,26);
    bzone_only: bool => "BZoneOnly" = b[30] != 0;
    entries: Vec<TreasureData> => "Entries" = b[32..].chunks_exact(4).map(TreasureData::read).collect();
});
impl TreasureSet {
    pub fn decode(b: &[u8]) -> Result<Self, Error> {
        if b.len() < 32 {
            return Err(Error::InvalidData(format!(
                "DataTreasureSetIGC needs at least 32 bytes, got {}",
                b.len()
            )));
        }
        if !(b.len() - 32).is_multiple_of(4) {
            return Err(Error::InvalidData(format!(
                "DataTreasureSetIGC: {} bytes is not HeadSize + 4·n",
                b.len()
            )));
        }
        // Header count @28 is ignored, including negative/inconsistent values.
        Ok(Self::read(b))
    }
}

// Native capability constants, Igc/igc.h:744-782. Unknown bits remain valid.
impl StationCapabilities {
    pub const UNLOAD: Self = Self(0x1);
    pub const START: Self = Self(0x2);
    pub const RESTART: Self = Self(0x4);
    pub const RIPCORD: Self = Self(0x8);
    pub const CAPTURE: Self = Self(0x10);
    pub const LAND: Self = Self(0x20);
    pub const REPAIR: Self = Self(0x40);
    pub const REMOTE_LEAD_INDICATOR: Self = Self(0x80);
    pub const RELOAD: Self = Self(0x100);
    pub const FLAG: Self = Self(0x200);
    pub const PEDESTAL: Self = Self(0x400);
    pub const TELEPORT_UNLOAD: Self = Self(0x800);
    pub const CAPITAL_LAND: Self = Self(0x1000);
    pub const RESCUE: Self = Self(0x2000);
    pub const RESCUE_ANY: Self = Self(0x4000);
}
impl AsteroidCapabilities {
    pub const MINE_HE3: Self = Self(1);
    pub const MINE_LOTS_HE3: Self = Self(2);
    pub const MINE_GOLD: Self = Self(4);
    pub const BUILDABLE: Self = Self(8);
    pub const SPECIAL: Self = Self(0x10);
}
impl ExpendableCapabilities {
    pub const CAPTURE: Self = Self(1);
    pub const WARP_BOMB_DUAL: Self = Self(2);
    pub const WARP_BOMB_SINGLE: Self = Self(4);
    pub const WARP_BOMB: Self = Self(6);
    pub const QUICK_READY: Self = Self(8);
    pub const RIPCORD: Self = Self(0x10);
    pub const SHOOT_STATIONS: Self = Self(0x20);
    pub const SHOOT_SHIPS: Self = Self(0x40);
    pub const SHOOT_MISSILES: Self = Self(0x80);
    pub const SHOOT_ONLY_TARGET: Self = Self(0x1000);
    pub const RESCUE: Self = Self(0x2000);
    pub const RESCUE_ANY: Self = Self(0x4000);
}
