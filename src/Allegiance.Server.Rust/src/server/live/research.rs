//! H49 cold facts and once-per-Mission.Update side adapter. C#
//! Server.Lifecycle.cs:953-964, Core/Model/Mission.cs:1087-1091,
//! Bucket.cs:429-522,683-727; native sideigc.cpp:119-255,
//! bucketigc.cpp:66-75. Mutable research bodies remain in H49 Production.
use super::*;
use crate::{
    data::core_parts::{PartTail, TechMask},
    rules::production::{self as p, Production, ProductionConfig},
};

pub struct Research {
    pub engine: Production,
    pub side: i16,
}
fn includes(have: &[u8; 50], need: &[u8; 50]) -> bool {
    have.iter().zip(need).all(|(h, n)| n & !h == 0)
}
fn union(have: &mut [u8; 50], extra: &[u8; 50]) {
    for (h, n) in have.iter_mut().zip(extra) {
        *h |= n;
    }
}
fn capacity(actual: usize, max: usize, name: &str) -> Result<(), StartupError> {
    if actual > max {
        Err(StartupError(format!(
            "live H49 {name} capacity is {max}; core requires {actual}"
        )))
    } else {
        Ok(())
    }
}
fn core(cfg: &mut ProductionConfig, core: &StaticCore) -> Result<(), StartupError> {
    capacity(core.base.hulls.rows().len(), p::MAX_HULLS, "hulls")?;
    capacity(core.base.parts.rows().len(), p::MAX_PART_TYPES, "parts")?;
    capacity(core.drones.rows().len(), p::MAX_DRONE_TYPES, "drones")?;
    capacity(
        core.stations.rows().len(),
        p::MAX_STATION_TYPES,
        "station types",
    )?;
    capacity(
        core.developments.rows().len(),
        p::MAX_DEV_TYPES,
        "developments",
    )?;
    for h in core.base.hulls.rows() {
        let index = cfg.core.hull_count;
        cfg.core.hulls[index] = p::HullInfo {
            id: h.hull_id,
            price: h.price,
            group_id: i16::from(h.group_id),
            lifepod: h.habm_capabilities.0 & 4 != 0,
            ttbm_required: h.ttbm_required.0,
            successor: h.successor_hull_id,
            max_ammo: i32::from(h.max_ammo),
            max_fuel: h.max_fuel.value() as i32,
            capacity_magazine: i32::from(h.capacity_magazine),
            capacity_dispenser: i32::from(h.capacity_dispenser),
            capacity_chaff: i32::from(h.capacity_chaff_launcher),
            hardpoint_mask: std::array::from_fn(|i| {
                h.hardpoints.get(i).map_or(0, |h| h.part_mask.0)
            }),
            hardpoint_count: h.hardpoints.len(),
            pm_equipment: h.pm_equipment.map(|m| m.0),
        };
        cfg.core.hull_count += 1;
    }
    // Launcher buy/swap/drop remains the H56/loadout adapter's responsibility;
    // this graph calls side ticks only and does not invent launcher metadata.
    for part in core.base.parts.rows() {
        let index = cfg.core.part_count;
        cfg.core.parts[index] = p::PartInfo {
            id: part.part_id,
            et: part.equipment_type as i16,
            price: part.price,
            ttbm_required: part.ttbm_required.0,
            successor: part.successor_part_id,
            part_mask: part.part_mask.0,
            is_pack: matches!(part.type_, PartTail::Pack(_)),
            pack_ammo: matches!(&part.type_,PartTail::Pack(t) if t.pack_type==0),
        };
        cfg.core.part_count += 1;
    }
    for d in core.drones.rows() {
        let index = cfg.core.drone_count;
        cfg.core.drones[index] = p::DroneTypeInfo {
            id: d.drone_type_id,
            pilot_type: i16::from(d.pilot_type),
            hull_id: d.hull_type_id,
            etid_laid: d.etid_laid,
            ttbm_required: d.ttbm_required.0,
            mine_layer: d.pilot_type == 5 && core.mines.get(d.etid_laid).is_some(),
        };
        cfg.core.drone_count += 1;
    }
    for s in core.stations.rows() {
        let index = cfg.core.station_count;
        cfg.core.stations[index] = p::StationTypeInfo {
            id: s.station_type_id,
            ttbm_required: s.ttbm_required.0,
            ttbm_local: s.ttbm_local.0,
            successor: s.successor_station_type_id,
            construction_drone_type_id: s.construction_drone_type_id,
            constructor_need_rock_sound: s.constructor_need_rock_sound,
        };
        cfg.core.station_count += 1;
    }
    for d in core.developments.rows() {
        let index = cfg.core.dev_count;
        cfg.core.devs[index] = p::DevInfo {
            id: d.development_id,
            gas: d.gas.map(|v| v.value()),
            ttbm_effects: d.ttbm_effects.0,
            ttbm_required: d.ttbm_required.0,
        };
        cfg.core.dev_count += 1;
    }
    Ok(())
}
fn reachable(core: &StaticCore, initial: &TechMask) -> [u8; 50] {
    let mut ultimate = initial.0;
    let mut local = [0; 50];
    for s in core.stations.rows() {
        union(&mut ultimate, &s.ttbm_effects.0);
        union(&mut local, &s.ttbm_local.0);
    }
    for part in core.base.parts.rows() {
        union(&mut ultimate, &part.ttbm_effects.0);
    }
    for launcher in core.base.launchers.rows() {
        macro_rules! effects {
            ($r:expr) => {
                union(&mut ultimate, &$r.launcher_ttbm_effects.0)
            };
        }
        match core.expendable(launcher.part_id) {
            Some(crate::data::catalog::Expendable::Missile(r)) => effects!(r),
            Some(crate::data::catalog::Expendable::Mine(r)) => effects!(r),
            Some(crate::data::catalog::Expendable::Chaff(r)) => effects!(r),
            Some(crate::data::catalog::Expendable::Probe(r)) => effects!(r),
            None => {}
        }
    }
    loop {
        let old = ultimate;
        for d in core.developments.rows() {
            if includes(&ultimate, &d.ttbm_required.0) {
                union(&mut ultimate, &d.ttbm_effects.0);
            }
        }
        if old == ultimate {
            break;
        }
    }
    union(&mut ultimate, &local);
    ultimate
}
fn bucket(
    cfg: &mut ProductionConfig,
    side: i16,
    kind: u8,
    item: i16,
    price: i32,
    seconds: u32,
) -> Result<(), StartupError> {
    capacity(cfg.bucket_count + 1, p::MAX_BUCKETS, "side buckets")?;
    let id = cfg.bucket_count as i16 + 1;
    cfg.buckets[cfg.bucket_count] = p::ProdBucket {
        side,
        id,
        item_type: kind,
        item_id: item,
        price,
        time_to_build: seconds,
        invested_money: 0,
        invested_ms: 0,
        last_update: 0.0,
        completed: false,
        completion_raised: false,
        last_percent: 0,
    };
    cfg.bucket_count += 1;
    Ok(())
}
pub(super) fn boot(boot: &BootWorld<'_>) -> Result<Vec<Research>, StartupError> {
    let mut result = Vec::with_capacity(boot.sides.len());
    for side in &boot.sides {
        let mut cfg = ProductionConfig::empty();
        core(&mut cfg, boot.core)?;
        cfg.side_count = 1;
        let mut building = [0; 50];
        for station in boot
            .stations
            .iter()
            .filter(|s| s.runtime && s.data.side_id == side.id)
        {
            let ty = boot
                .core
                .stations
                .get(station.data.station_type_id)
                .expect("resolved station type");
            union(&mut building, &ty.ttbm_local.0);
            capacity(
                cfg.owned_station_count + 1,
                p::MAX_OWNED_STATIONS,
                "owned stations per side",
            )?;
            cfg.owned_stations[cfg.owned_station_count] = p::OwnedStation {
                side: side.id,
                station_id: station.data.station_id,
                station_type_id: ty.station_type_id,
            };
            cfg.owned_station_count += 1;
        }
        cfg.sides[0] = p::SideState {
            id: side.id,
            money: 0,
            ga: side.civilization.gas_base_attributes.map(|v| v.value()),
            dev_techs: side.development_techs.0,
            building_techs: building,
            active: true,
            research_plan: false,
        };
        if boot.options.research.allow_developments && boot.core.base.hulls.get(504).is_some() {
            bucket(&mut cfg, side.id, 0, 504, 5800, 30)?;
            let mut developments: Vec<_> = boot.core.developments.rows().iter().collect();
            developments.sort_by_key(|d| d.development_id);
            for d in developments {
                if d.gas.iter().all(|v| v.value() == 1.0)
                    && includes(&side.initial_techs.0, &d.ttbm_effects.0)
                {
                    continue;
                }
                let team = d.development_id == 1;
                let price = if team {
                    boot.core.base.constants.float_constants[12].value() as i32
                } else {
                    (d.price as f32 * side.civilization.gas_base_attributes[23].value()) as i32
                };
                let seconds = if team {
                    d.time_to_build
                } else {
                    (d.time_to_build as f32 * side.civilization.gas_base_attributes[24].value())
                        as u32
                };
                bucket(&mut cfg, side.id, 3, d.development_id, price, seconds)?;
            }
            let reachable = reachable(boot.core, &side.initial_techs);
            let mut drones: Vec<_> = boot.core.drones.rows().iter().collect();
            drones.sort_by_key(|d| d.drone_type_id);
            for d in drones {
                if includes(&reachable, &d.ttbm_required.0) {
                    bucket(
                        &mut cfg,
                        side.id,
                        4,
                        d.drone_type_id,
                        d.price,
                        d.time_to_build,
                    )?;
                }
            }
            let mut stations: Vec<_> = boot.core.stations.rows().iter().collect();
            stations.sort_by_key(|s| s.station_type_id);
            for s in stations {
                if includes(&reachable, &s.ttbm_required.0) {
                    bucket(
                        &mut cfg,
                        side.id,
                        5,
                        s.station_type_id,
                        s.price,
                        s.time_to_build,
                    )?;
                }
            }
        }
        let mut engine = Production::new(cfg);
        engine.set_started(true);
        result.push(Research {
            engine,
            side: side.id,
        });
    }
    Ok(result)
}
impl State {
    pub(super) fn research_tick(&mut self, side: i16, now: f64) {
        let Some(research) = self.research.iter_mut().find(|s| s.side == side) else {
            return;
        };
        let Some(economy) = self.economy.side_mut(side) else {
            return;
        };
        research.engine.clear_messages();
        research.engine.set_side_money(0, economy.money);
        research.engine.tick_side(0, now);
        economy.money = research.engine.side_money(side).unwrap();
        economy.ga = *research.engine.side_ga(side).unwrap();
        economy.dev_techs = *research.engine.side_dev_techs(side).unwrap();
    }
}
