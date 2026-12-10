//! RS-H59 — the canonical core fingerprint `CivProfile.Fingerprint`
//! (`CoreProfileIdentity` + `StrategyJsonContext`). The document is the C#
//! `System.Text.Json` default: compact, declared order, shortest round-trip
//! numbers, base64 `byte[]`, default JavaScriptEncoder escaping. The digest is
//! SHA-256 over those UTF-8 bytes, uppercase hex. Cold path (profile creation
//! only); no tick allocates it.
use super::super::super::data::catalog::StaticCore;
use super::json::{self, array, f32_text, object};
use sha2::{Digest as _, Sha256};

fn f(v: super::super::super::data::core_parts::F32) -> String {
    f32_text(v.value())
}
fn fs(v: &[super::super::super::data::core_parts::F32]) -> String {
    array(&v.iter().map(|x| f(*x)).collect::<Vec<_>>())
}
fn i(v: impl std::fmt::Display) -> String {
    v.to_string()
}
fn s(v: &str) -> String {
    json::escape(v)
}
fn bytes(v: &[u8]) -> String {
    json::bytes_text(v)
}

pub fn core_identity(core: &StaticCore) -> String {
    let mut text = String::with_capacity(1_300_000);
    text.push('{');
    text.push_str("\"Version\":");
    text.push_str(&i(core.base.version));
    text.push_str(",\"Constants\":");
    text.push_str(&object(&[
        ("FloatConstants", fs(&core.constants.float_constants)),
        (
            "DamageConstants",
            array(
                &core
                    .constants
                    .damage_constants
                    .iter()
                    .map(|row| fs(row))
                    .collect::<Vec<_>>(),
            ),
        ),
    ]));
    text.push_str(",\"Civs\":");
    {
        let mut rows: Vec<_> = core.civilizations.rows().iter().collect();
        rows.sort_by_key(|c| c.civilization_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|c| {
                    object(&[
                        ("IncomeMoney", f(c.income_money)),
                        ("BonusMoney", f(c.bonus_money)),
                        ("Name", s(&c.name.text())),
                        ("IconName", s(&c.icon_name.text())),
                        ("HudName", s(&c.hud_name.text())),
                        ("TtbmBaseTechs", bytes(&c.ttbm_base_techs.0)),
                        ("TtbmNoDevTechs", bytes(&c.ttbm_no_dev_techs.0)),
                        ("GasBaseAttributes", fs(&c.gas_base_attributes)),
                        ("Lifepod", i(c.lifepod)),
                        ("CivilizationId", i(c.civilization_id)),
                        ("InitialStationTypeId", i(c.initial_station_type_id)),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Hulls\":");
    {
        let mut rows: Vec<_> = core.hulls.rows().iter().collect();
        rows.sort_by_key(|h| h.hull_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|h| {
                    object(&[
                        ("Price", i(h.price)),
                        ("TimeToBuild", i(h.time_to_build)),
                        ("ModelName", s(&h.model_name.text())),
                        ("IconName", s(&h.icon_name.text())),
                        ("Name", s(&h.name.text())),
                        ("Description", s(&h.description.text())),
                        ("GroupId", i(h.group_id)),
                        ("TtbmRequired", bytes(&h.ttbm_required.0)),
                        ("TtbmEffects", bytes(&h.ttbm_effects.0)),
                        ("Mass", f(h.mass)),
                        ("Signature", f(h.signature)),
                        ("Speed", f(h.speed)),
                        ("MaxTurnRates", fs(&h.max_turn_rates)),
                        ("TurnTorques", fs(&h.turn_torques)),
                        ("Thrust", f(h.thrust)),
                        ("SideMultiplier", f(h.side_multiplier)),
                        ("BackMultiplier", f(h.back_multiplier)),
                        ("ScannerRange", f(h.scanner_range)),
                        ("MaxFuel", f(h.max_fuel)),
                        ("Ecm", f(h.ecm)),
                        ("Length", f(h.length)),
                        ("MaxEnergy", f(h.max_energy)),
                        ("RechargeRate", f(h.recharge_rate)),
                        ("RipcordSpeed", f(h.ripcord_speed)),
                        ("RipcordCost", f(h.ripcord_cost)),
                        ("MaxAmmo", i(h.max_ammo)),
                        ("HullId", i(h.hull_id)),
                        ("SuccessorHullId", i(h.successor_hull_id)),
                        ("MaxWeapons", i(h.max_weapons)),
                        ("MaxFixedWeapons", i(h.max_fixed_weapons)),
                        ("HitPoints", f(h.hit_points)),
                        ("HardpointOffset", i(h.hardpoint_offset)),
                        ("DefenseType", i(h.defense_type)),
                        ("CapacityMagazine", i(h.capacity_magazine)),
                        ("CapacityDispenser", i(h.capacity_dispenser)),
                        ("CapacityChaffLauncher", i(h.capacity_chaff_launcher)),
                        (
                            "PreferredPartsTypes",
                            array(
                                &h.preferred_parts_types
                                    .iter()
                                    .map(|v| i(*v))
                                    .collect::<Vec<_>>(),
                            ),
                        ),
                        ("HabmCapabilities", i(h.habm_capabilities.0)),
                        ("TextureName", s(&h.texture_name.text())),
                        (
                            "PmEquipment",
                            array(&h.pm_equipment.iter().map(|v| i(v.0)).collect::<Vec<_>>()),
                        ),
                        ("InteriorSound", i(h.interior_sound)),
                        ("ExteriorSound", i(h.exterior_sound)),
                        (
                            "MainThrusterInteriorSound",
                            i(h.main_thruster_interior_sound),
                        ),
                        (
                            "MainThrusterExteriorSound",
                            i(h.main_thruster_exterior_sound),
                        ),
                        (
                            "ManuveringThrusterInteriorSound",
                            i(h.manuvering_thruster_interior_sound),
                        ),
                        (
                            "ManuveringThrusterExteriorSound",
                            i(h.manuvering_thruster_exterior_sound),
                        ),
                        (
                            "Hardpoints",
                            array(
                                &h.hardpoints
                                    .iter()
                                    .map(|hp| {
                                        object(&[
                                            ("InteriorSound", i(hp.interior_sound)),
                                            ("TurnSound", i(hp.turn_sound)),
                                            ("FrameName", s(&hp.frame_name.text())),
                                            (
                                                "LocationAbreviation",
                                                s(&hp.location_abreviation.text()),
                                            ),
                                            ("PartMask", i(hp.part_mask.0)),
                                            ("Fixed", json::bool_text(hp.fixed)),
                                        ])
                                    })
                                    .collect::<Vec<_>>(),
                            ),
                        ),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Parts\":");
    {
        let mut rows: Vec<_> = core.parts.rows().iter().collect();
        rows.sort_by_key(|p| p.part_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|p| {
                    let equipment = p.equipment();
                    let part = object(&[
                        ("Price", i(p.price)),
                        ("TimeToBuild", i(p.time_to_build)),
                        ("ModelName", s(&p.model_name.text())),
                        ("IconName", s(&p.icon_name.text())),
                        ("Name", s(&p.name.text())),
                        ("Description", s(&p.description.text())),
                        ("GroupId", i(p.group_id)),
                        ("TtbmRequired", bytes(&p.ttbm_required.0)),
                        ("TtbmEffects", bytes(&p.ttbm_effects.0)),
                        ("Mass", f(p.mass)),
                        ("Signature", f(p.signature)),
                        ("PartId", i(p.part_id)),
                        ("SuccessorPartId", i(p.successor_part_id)),
                        ("PartMask", i(p.part_mask.0)),
                        ("InventoryLineMdl", s(&p.inventory_line_mdl.text())),
                        (
                            "Type",
                            object(&[("EquipmentType", i(equipment_i16(equipment)))]),
                        ),
                        ("EquipmentType", i(equipment_i16(equipment))),
                    ]);
                    let tail = match &p.type_ {
                        super::super::super::data::core_parts::PartTail::Weapon(w) => object(&[
                            ("DtimeReady", f(w.dtime_ready)),
                            ("DtimeBurst", f(w.dtime_burst)),
                            ("EnergyPerShot", f(w.energy_per_shot)),
                            ("Dispersion", f(w.dispersion)),
                            ("CAmmoPerShot", i(w.c_ammo_per_shot)),
                            ("ProjectileTypeId", i(w.projectile_type_id)),
                            ("ActivateSound", i(w.activate_sound)),
                            ("SingleShotSound", i(w.single_shot_sound)),
                            ("BurstSound", i(w.burst_sound)),
                            ("EquipmentType", "1".into()),
                        ]),
                        super::super::super::data::core_parts::PartTail::Shield(sh) => object(&[
                            ("RateRegen", f(sh.rate_regen)),
                            ("MaxStrength", f(sh.max_strength)),
                            ("DefenseType", i(sh.defense_type)),
                            ("ActivateSound", i(sh.activate_sound)),
                            ("DeactivateSound", i(sh.deactivate_sound)),
                            ("EquipmentType", "4".into()),
                        ]),
                        super::super::super::data::core_parts::PartTail::Cloak(c) => object(&[
                            ("EnergyConsumption", f(c.energy_consumption)),
                            ("MaxCloaking", f(c.max_cloaking)),
                            ("OnRate", f(c.on_rate)),
                            ("OffRate", f(c.off_rate)),
                            ("EngageSound", i(c.engage_sound)),
                            ("DisengageSound", i(c.disengage_sound)),
                            ("EquipmentType", "5".into()),
                        ]),
                        super::super::super::data::core_parts::PartTail::Afterburner(a) => {
                            object(&[
                                ("FuelConsumption", f(a.fuel_consumption)),
                                ("MaxThrust", f(a.max_thrust)),
                                ("OnRate", f(a.on_rate)),
                                ("OffRate", f(a.off_rate)),
                                ("InteriorSound", i(a.interior_sound)),
                                ("ExteriorSound", i(a.exterior_sound)),
                                ("EquipmentType", "7".into()),
                            ])
                        }
                        super::super::super::data::core_parts::PartTail::Pack(pk) => object(&[
                            ("PackType", i(pk.pack_type)),
                            ("Amount", i(pk.amount)),
                            ("EquipmentType", "6".into()),
                        ]),
                    };
                    object(&[("Part", part), ("Tail", tail)])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Launchers\":");
    {
        let mut rows: Vec<_> = core.launchers.rows().iter().collect();
        rows.sort_by_key(|l| l.part_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|l| {
                    object(&[
                        ("Amount", i(l.amount)),
                        ("PartId", i(l.part_id)),
                        ("SuccessorPartId", i(l.successor_part_id)),
                        ("LaunchCount", i(l.launch_count)),
                        ("ExpendabletypeId", i(l.expendabletype_id)),
                        ("InventoryLineMdl", s(&l.inventory_line_mdl.text())),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Stations\":");
    {
        let mut rows: Vec<_> = core.stations.rows().iter().collect();
        rows.sort_by_key(|st| st.station_type_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|st| {
                    object(&[
                        ("Price", i(st.price)),
                        ("TimeToBuild", i(st.time_to_build)),
                        ("ModelName", s(&st.model_name.text())),
                        ("IconName", s(&st.icon_name.text())),
                        ("Name", s(&st.name.text())),
                        ("Description", s(&st.description.text())),
                        ("GroupId", i(st.group_id)),
                        ("TtbmRequired", bytes(&st.ttbm_required.0)),
                        ("TtbmEffects", bytes(&st.ttbm_effects.0)),
                        ("Signature", f(st.signature)),
                        ("MaxArmorHitPoints", f(st.max_armor_hit_points)),
                        ("MaxShieldHitPoints", f(st.max_shield_hit_points)),
                        ("ArmorRegeneration", f(st.armor_regeneration)),
                        ("ShieldRegeneration", f(st.shield_regeneration)),
                        ("ScannerRange", f(st.scanner_range)),
                        ("Income", i(st.income)),
                        ("Radius", f(st.radius)),
                        ("TtbmLocal", bytes(&st.ttbm_local.0)),
                        ("StationTypeId", i(st.station_type_id)),
                        ("SuccessorStationTypeId", i(st.successor_station_type_id)),
                        ("DefenseTypeArmor", i(st.defense_type_armor)),
                        ("DefenseTypeShield", i(st.defense_type_shield)),
                        ("SabmCapabilities", i(st.sabm_capabilities.0)),
                        ("AabmBuild", i(st.aabm_build.0)),
                        ("ClassId", i(st.class_id)),
                        ("ConstructionDroneTypeId", i(st.construction_drone_type_id)),
                        (
                            "ConstructorNeedRockSound",
                            i(st.constructor_need_rock_sound),
                        ),
                        (
                            "ConstructorUnderAttackSound",
                            i(st.constructor_under_attack_sound),
                        ),
                        (
                            "ConstructorDestroyedSound",
                            i(st.constructor_destroyed_sound),
                        ),
                        ("CompletionSound", i(st.completion_sound)),
                        ("InteriorSound", i(st.interior_sound)),
                        ("ExteriorSound", i(st.exterior_sound)),
                        ("InteriorAlertSound", i(st.interior_alert_sound)),
                        ("UnderAttackSound", i(st.under_attack_sound)),
                        ("CriticalSound", i(st.critical_sound)),
                        ("DestroyedSound", i(st.destroyed_sound)),
                        ("CapturedSound", i(st.captured_sound)),
                        ("EnemyCapturedSound", i(st.enemy_captured_sound)),
                        ("EnemyDestroyedSound", i(st.enemy_destroyed_sound)),
                        ("TextureName", s(&st.texture_name.text())),
                        ("BuilderName", s(&st.builder_name.text())),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Developments\":");
    {
        let mut rows: Vec<_> = core.developments.rows().iter().collect();
        rows.sort_by_key(|d| d.development_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|d| {
                    object(&[
                        ("Price", i(d.price)),
                        ("TimeToBuild", i(d.time_to_build)),
                        ("ModelName", s(&d.model_name.text())),
                        ("IconName", s(&d.icon_name.text())),
                        ("Name", s(&d.name.text())),
                        ("Description", s(&d.description.text())),
                        ("GroupId", i(d.group_id)),
                        ("TtbmRequired", bytes(&d.ttbm_required.0)),
                        ("TtbmEffects", bytes(&d.ttbm_effects.0)),
                        ("Gas", fs(&d.gas)),
                        ("DevelopmentId", i(d.development_id)),
                        ("CompletionSound", i(d.completion_sound)),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Drones\":");
    {
        let mut rows: Vec<_> = core.drones.rows().iter().collect();
        rows.sort_by_key(|d| d.drone_type_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|d| {
                    object(&[
                        ("Price", i(d.price)),
                        ("TimeToBuild", i(d.time_to_build)),
                        ("ModelName", s(&d.model_name.text())),
                        ("IconName", s(&d.icon_name.text())),
                        ("Name", s(&d.name.text())),
                        ("Description", s(&d.description.text())),
                        ("GroupId", i(d.group_id)),
                        ("TtbmRequired", bytes(&d.ttbm_required.0)),
                        ("TtbmEffects", bytes(&d.ttbm_effects.0)),
                        ("ShootSkill", f(d.shoot_skill)),
                        ("MoveSkill", f(d.move_skill)),
                        ("Bravery", f(d.bravery)),
                        ("PilotType", i(d.pilot_type)),
                        ("HullTypeId", i(d.hull_type_id)),
                        ("DroneTypeId", i(d.drone_type_id)),
                        ("EtidLaid", i(d.etid_laid)),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Projectiles\":");
    {
        let mut rows: Vec<_> = core.projectiles.rows().iter().collect();
        rows.sort_by_key(|p| p.projectile_type_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|p| {
                    object(&[
                        ("Color", fs(&p.color)),
                        ("Radius", f(p.radius)),
                        ("Rotation", f(p.rotation)),
                        ("ModelName", s(&p.model_name.text())),
                        ("TextureName", s(&p.texture_name.text())),
                        ("Power", f(p.power)),
                        ("BlastPower", f(p.blast_power)),
                        ("BlastRadius", f(p.blast_radius)),
                        ("Speed", f(p.speed)),
                        ("Lifespan", f(p.lifespan)),
                        ("ProjectileTypeId", i(p.projectile_type_id)),
                        ("DamageType", i(p.damage_type)),
                        ("AbsoluteF", json::bool_text(p.absolute_f)),
                        ("Directional", json::bool_text(p.directional)),
                        ("Width", f(p.width)),
                        ("AmbientSound", i(p.ambient_sound)),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Missiles\":");
    {
        let mut rows: Vec<_> = core.missiles.rows().iter().collect();
        rows.sort_by_key(|m| m.expendable_type_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|m| {
                    object(&[
                        ("Color", fs(&m.color)),
                        ("Radius", f(m.radius)),
                        ("Rotation", f(m.rotation)),
                        ("ModelName", s(&m.model_name.text())),
                        ("TextureName", s(&m.texture_name.text())),
                        ("LoadTime", f(m.load_time)),
                        ("Lifespan", f(m.lifespan)),
                        ("Signature", f(m.signature)),
                        ("Price", i(m.price)),
                        ("TimeToBuild", i(m.time_to_build)),
                        ("LauncherModelName", s(&m.launcher_model_name.text())),
                        ("LauncherIconName", s(&m.launcher_icon_name.text())),
                        ("LauncherName", s(&m.launcher_name.text())),
                        ("LauncherDescription", s(&m.launcher_description.text())),
                        ("LauncherGroupId", i(m.launcher_group_id)),
                        ("LauncherTtbmRequired", bytes(&m.launcher_ttbm_required.0)),
                        ("LauncherTtbmEffects", bytes(&m.launcher_ttbm_effects.0)),
                        ("LauncherSignature", f(m.launcher_signature)),
                        ("LauncherMass", f(m.launcher_mass)),
                        ("LauncherPartMask", i(m.launcher_part_mask.0)),
                        ("LauncherExpendableSize", i(m.launcher_expendable_size)),
                        ("HitPoints", f(m.hit_points)),
                        ("DefenseType", i(m.defense_type)),
                        ("ExpendableTypeId", i(m.expendable_type_id)),
                        ("EabmCapabilities", i(m.eabm_capabilities.0)),
                        ("IconName", s(&m.icon_name.text())),
                        ("Acceleration", f(m.acceleration)),
                        ("TurnRate", f(m.turn_rate)),
                        ("InitialSpeed", f(m.initial_speed)),
                        ("LockTime", f(m.lock_time)),
                        ("ReadyTime", f(m.ready_time)),
                        ("MaxLock", f(m.max_lock)),
                        ("ChaffResistance", f(m.chaff_resistance)),
                        ("Dispersion", f(m.dispersion)),
                        ("LockAngle", f(m.lock_angle)),
                        ("Power", f(m.power)),
                        ("BlastPower", f(m.blast_power)),
                        ("BlastRadius", f(m.blast_radius)),
                        ("Width", f(m.width)),
                        ("DamageType", i(m.damage_type)),
                        ("Directional", json::bool_text(m.directional)),
                        ("LaunchSound", i(m.launch_sound)),
                        ("AmbientSound", i(m.ambient_sound)),
                        (
                            "HasCaptureCapability",
                            json::bool_text(m.has_capture_capability),
                        ),
                        (
                            "HasWarpBombCapability",
                            json::bool_text(m.has_warp_bomb_capability),
                        ),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Mines\":");
    {
        let mut rows: Vec<_> = core.mines.rows().iter().collect();
        rows.sort_by_key(|m| m.expendable_type_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|m| {
                    object(&[
                        ("Color", fs(&m.color)),
                        ("Radius", f(m.radius)),
                        ("Rotation", f(m.rotation)),
                        ("ModelName", s(&m.model_name.text())),
                        ("TextureName", s(&m.texture_name.text())),
                        ("LoadTime", f(m.load_time)),
                        ("Lifespan", f(m.lifespan)),
                        ("Signature", f(m.signature)),
                        ("Price", i(m.price)),
                        ("TimeToBuild", i(m.time_to_build)),
                        ("LauncherModelName", s(&m.launcher_model_name.text())),
                        ("LauncherIconName", s(&m.launcher_icon_name.text())),
                        ("LauncherName", s(&m.launcher_name.text())),
                        ("LauncherDescription", s(&m.launcher_description.text())),
                        ("LauncherGroupId", i(m.launcher_group_id)),
                        ("LauncherTtbmRequired", bytes(&m.launcher_ttbm_required.0)),
                        ("LauncherTtbmEffects", bytes(&m.launcher_ttbm_effects.0)),
                        ("LauncherSignature", f(m.launcher_signature)),
                        ("LauncherMass", f(m.launcher_mass)),
                        ("LauncherPartMask", i(m.launcher_part_mask.0)),
                        ("LauncherExpendableSize", i(m.launcher_expendable_size)),
                        ("HitPoints", f(m.hit_points)),
                        ("DefenseType", i(m.defense_type)),
                        ("ExpendableTypeId", i(m.expendable_type_id)),
                        ("EabmCapabilities", i(m.eabm_capabilities.0)),
                        ("IconName", s(&m.icon_name.text())),
                        ("MineRadius", f(m.mine_radius)),
                        ("Power", f(m.power)),
                        ("Endurance", f(m.endurance)),
                        ("DamageType", i(m.damage_type)),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Probes\":");
    {
        let mut rows: Vec<_> = core.probes.rows().iter().collect();
        rows.sort_by_key(|p| p.expendable_type_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|p| {
                    object(&[
                        ("Color", fs(&p.color)),
                        ("Radius", f(p.radius)),
                        ("Rotation", f(p.rotation)),
                        ("ModelName", s(&p.model_name.text())),
                        ("TextureName", s(&p.texture_name.text())),
                        ("LoadTime", f(p.load_time)),
                        ("Lifespan", f(p.lifespan)),
                        ("Signature", f(p.signature)),
                        ("Price", i(p.price)),
                        ("TimeToBuild", i(p.time_to_build)),
                        ("LauncherModelName", s(&p.launcher_model_name.text())),
                        ("LauncherIconName", s(&p.launcher_icon_name.text())),
                        ("LauncherName", s(&p.launcher_name.text())),
                        ("LauncherDescription", s(&p.launcher_description.text())),
                        ("LauncherGroupId", i(p.launcher_group_id)),
                        ("LauncherTtbmRequired", bytes(&p.launcher_ttbm_required.0)),
                        ("LauncherTtbmEffects", bytes(&p.launcher_ttbm_effects.0)),
                        ("LauncherSignature", f(p.launcher_signature)),
                        ("LauncherMass", f(p.launcher_mass)),
                        ("LauncherPartMask", i(p.launcher_part_mask.0)),
                        ("LauncherExpendableSize", i(p.launcher_expendable_size)),
                        ("HitPoints", f(p.hit_points)),
                        ("DefenseType", i(p.defense_type)),
                        ("ExpendableTypeId", i(p.expendable_type_id)),
                        ("EabmCapabilities", i(p.eabm_capabilities.0)),
                        ("IconName", s(&p.icon_name.text())),
                        ("ScannerRange", f(p.scanner_range)),
                        ("DtimeBurst", f(p.dtime_burst)),
                        ("Dispersion", f(p.dispersion)),
                        ("Accuracy", f(p.accuracy)),
                        ("Ammo", i(p.ammo)),
                        ("ProjectileTypeId", i(p.projectile_type_id)),
                        ("AmbientSound", i(p.ambient_sound)),
                        ("DtRipcord", f(p.dt_ripcord)),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Chaff\":");
    {
        let mut rows: Vec<_> = core.chaff.rows().iter().collect();
        rows.sort_by_key(|c| c.expendable_type_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|c| {
                    object(&[
                        ("Color", fs(&c.color)),
                        ("Radius", f(c.radius)),
                        ("Rotation", f(c.rotation)),
                        ("ModelName", s(&c.model_name.text())),
                        ("TextureName", s(&c.texture_name.text())),
                        ("LoadTime", f(c.load_time)),
                        ("Lifespan", f(c.lifespan)),
                        ("Signature", f(c.signature)),
                        ("Price", i(c.price)),
                        ("TimeToBuild", i(c.time_to_build)),
                        ("LauncherModelName", s(&c.launcher_model_name.text())),
                        ("LauncherIconName", s(&c.launcher_icon_name.text())),
                        ("LauncherName", s(&c.launcher_name.text())),
                        ("LauncherDescription", s(&c.launcher_description.text())),
                        ("LauncherGroupId", i(c.launcher_group_id)),
                        ("LauncherTtbmRequired", bytes(&c.launcher_ttbm_required.0)),
                        ("LauncherTtbmEffects", bytes(&c.launcher_ttbm_effects.0)),
                        ("LauncherSignature", f(c.launcher_signature)),
                        ("LauncherMass", f(c.launcher_mass)),
                        ("LauncherPartMask", i(c.launcher_part_mask.0)),
                        ("LauncherExpendableSize", i(c.launcher_expendable_size)),
                        ("HitPoints", f(c.hit_points)),
                        ("DefenseType", i(c.defense_type)),
                        ("ExpendableTypeId", i(c.expendable_type_id)),
                        ("EabmCapabilities", i(c.eabm_capabilities.0)),
                        ("IconName", s(&c.icon_name.text())),
                        ("ChaffStrength", f(c.chaff_strength)),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push_str(",\"Treasures\":");
    {
        let mut rows: Vec<_> = core.treasure_sets.rows().iter().collect();
        rows.sort_by_key(|t| t.treasure_set_id);
        text.push_str(&array(
            &rows
                .iter()
                .map(|t| {
                    object(&[
                        ("Name", s(&t.name.text())),
                        ("TreasureSetId", i(t.treasure_set_id)),
                        ("BZoneOnly", json::bool_text(t.bzone_only)),
                        (
                            "Entries",
                            array(
                                &t.entries
                                    .iter()
                                    .map(|e| {
                                        object(&[
                                            ("TreasureId", i(e.treasure_id)),
                                            ("Code", i(e.code.0)),
                                            ("Chance", i(e.chance)),
                                        ])
                                    })
                                    .collect::<Vec<_>>(),
                            ),
                        ),
                    ])
                })
                .collect::<Vec<_>>(),
        ));
    }
    text.push('}');
    hex(Sha256::digest(text.as_bytes()).as_slice())
}

fn equipment_i16(e: super::super::super::data::core_parts::Equipment) -> i16 {
    e as i16
}
fn hex(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        use std::fmt::Write as _;
        write!(out, "{b:02X}").expect("String write");
    }
    out
}
