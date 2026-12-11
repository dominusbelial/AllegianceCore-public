//! The host's NPC upgrade callback borrows H49 selectors and H43 equipment.
//! ServerHost.cs:2007-2110; native FedSrv.CPP:11234-11257,11554-11639,13240.
use super::*;
use crate::rules::production as p;

pub(super) fn at_station(
    world: &mut dock::World,
    core: &StaticCore,
    selector: &p::Production,
    ship: u64,
    station_type: i16,
    techs: &[u8; 50],
    now: f64,
) {
    let Some(s) = world.ship(ship) else {
        return;
    };
    if s.pilot_type >= 10 {
        return;
    }
    let Some(station) = core.stations.get(station_type) else {
        return;
    };
    let local = &station.ttbm_local.0;
    let old = s.equipment.hull.hull_id;
    let Some(next) = selector.hull_successor_view(old, local, techs) else {
        return;
    };
    if next.id != old {
        let hull = core.base.hulls.get(next.id).unwrap();
        let s = world.ship_mut(ship).unwrap();
        s.clear_loadout();
        s.change_hull(hull, now);
        for &id in &hull.preferred_parts_types {
            if id == -1 {
                break;
            }
            let Some(info) = purchases::part_info(core, id) else {
                continue;
            };
            if !p::required_techs_buyable(&info.ttbm_required, local, techs) {
                continue;
            }
            let Some(part) = selector.part_successor_view(id, local, techs) else {
                continue;
            };
            let et = core
                .base
                .parts
                .get(part.id)
                .map(|r| r.equipment())
                .or_else(|| {
                    crate::sim::launcher::Type::resolve(core, part.id).map(|r| r.equipment())
                })
                .unwrap();
            let max = if et == crate::data::core_parts::Equipment::Weapon {
                hull.max_weapons
            } else {
                1
            };
            for mount in 0..max {
                if s.equipment
                    .parts
                    .iter()
                    .any(|r| r.equipment == et && r.mount_id == mount)
                    || !crate::sim::equipment::can_mount_part(
                        hull,
                        part.part_mask,
                        et,
                        i32::from(mount),
                    )
                {
                    continue;
                }
                if let Some(part) = core.base.parts.get(part.id) {
                    s.equipment
                        .mount_part(part, i32::from(i16::MAX), mount, 240);
                } else {
                    s.equipment
                        .mount_launcher(core, part.id, i32::from(i16::MAX), mount, 240);
                }
            }
        }
    } else {
        let parts = world.ship(ship).unwrap().equipment.parts.clone();
        for old in parts {
            let Some(next) = selector.part_successor_view(old.part_id, local, techs) else {
                continue;
            };
            let s = world.ship_mut(ship).unwrap();
            if next.id == old.part_id
                || !crate::sim::equipment::can_mount_part(
                    &s.equipment.hull,
                    next.part_mask,
                    old.equipment,
                    i32::from(old.mount_id),
                )
            {
                continue;
            }
            s.equipment.try_remove_part(old.equipment, old.mount_id);
            if let Some(part) = core.base.parts.get(next.id) {
                s.equipment
                    .mount_part(part, i32::from(old.amount), old.mount_id, 240);
            } else {
                s.equipment
                    .mount_launcher(core, next.id, i32::from(old.amount), old.mount_id, 240);
            }
        }
    }
}
impl State {
    pub(super) fn upgrade_docked_npcs(&mut self, side: i16, now: f64) {
        let techs = self.economy.side(side).unwrap().dev_techs;
        for station in self
            .static_models
            .iter()
            .filter(|m| m.live && m.kind == sight::StaticKind::Station && m.side == Some(side))
        {
            let ships: Vec<_> = self
                .ships
                .ships
                .iter()
                .filter(|s| s.station == Some(station.identity) && s.pilot_type < 10)
                .map(|s| s.id)
                .collect();
            for ship in ships {
                at_station(
                    &mut self.ships,
                    &self.core,
                    &self.purchase.selector,
                    ship,
                    station.station_type.unwrap(),
                    &techs,
                    now,
                );
            }
        }
    }
}
