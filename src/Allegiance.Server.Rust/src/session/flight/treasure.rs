//! FM_C_TREASURE_ACK: FedSrv.CPP:6094-6152. H47 owns the buffered
//! offer and declined-drop creation; H40 owns mount state and pool clamps.
use super::*;
use crate::data::core_parts::{Equipment, Hull, Part};
impl FlightSession {
    pub(super) fn treasure(
        &mut self,
        i: usize,
        mount: u8,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let id = self.actors[i].ship;
        let s = w.ship(id).unwrap();
        if s.mission.is_none() || !w.started {
            return Outcome::NotStarted;
        }
        let Some((part_id, amount)) = site.take_treasure_offer(id) else {
            return Outcome::Ignored;
        };
        let s = w.ship(id).unwrap();
        // Consuming the offer precedes every remaining refusal (FedSrv.CPP:6148).
        if s.side.is_none_or(|s| s < 0) || !s.flying() || s.parent.is_some() || amount < 0 {
            return Outcome::Refused;
        }
        let Some(part) = site.part_type(part_id) else {
            return if site.launcher_treasure_ack(w, id, part_id, amount, mount, self.now) {
                Outcome::Accepted
            } else {
                Outcome::Refused
            };
        };
        let s = w.ship_mut(id).unwrap();
        let eq = &mut s.equipment;
        let mut granted = eq.clamp_part_amount(part, amount as i32);
        if mount == c::TreasureAck::MOUNT_NA {
            // native NA mount, C# TreasureAck.MountNA
            return if site.decline_treasure(w, id, part_id, granted, self.now) {
                Outcome::Accepted
            } else {
                Outcome::Refused
            };
        }
        if !can_mount(&eq.hull, part, mount as i8) {
            self.trap(
                i,
                Trap::boot(
                    "pfsPlayer->GetIGCShip()->GetHullType()->CanMount(ppt, pfmTA->mountID)",
                    "FedSrv.CPP:6115",
                ),
                site,
            );
            return Outcome::Refused;
        }
        let cargo = (mount as i8) < 0;
        let existing = if cargo {
            eq.cargo[(-(mount as i8 as i16) - 1) as usize].as_ref()
        } else {
            eq.parts
                .iter()
                .find(|p| p.equipment == part.equipment() && p.mount_id == mount)
        };
        if let Some(existing) = existing {
            if existing.part_id != part_id {
                return Outcome::Refused;
            }
            let total = eq.clamp_part_amount(part, existing.amount as i32 + granted as i32);
            granted = (total as i32 - existing.amount as i32).max(0) as i16;
            if cargo {
                eq.cargo[(-(mount as i8 as i16) - 1) as usize]
                    .as_mut()
                    .unwrap()
                    .amount = total;
            } else {
                eq.parts
                    .iter_mut()
                    .find(|p| p.equipment == part.equipment() && p.mount_id == mount)
                    .unwrap()
                    .amount = total;
            }
        } else if !eq.mount_part(part, granted as i32, mount, 0) {
            return Outcome::Refused;
        }
        site.inventory_changed(w, id);
        let sector = w.ship(id).and_then(|s| s.sector);
        let mut msg = [0u8; 12];
        c::AddPart {
            ship_id: self.actors[i].wire_id,
            part_id,
            amount: granted,
            mount_id: mount,
        }
        .encode(&mut msg)
        .unwrap();
        self.sector_send(w, sector, &msg, site);
        Outcome::Accepted
    }
}
/// DataHullTypeIGC.CanMountPart; native hullTypeIGC.h:163-176,199-213.
fn can_mount(hull: &Hull, part: &Part, mount: i8) -> bool {
    if mount < 0 {
        return mount >= -5;
    }
    if part.equipment() == Equipment::Weapon {
        let mount = mount as usize;
        mount < 8
            && hull
                .hardpoints
                .get(mount)
                .is_some_and(|p| part.part_mask.0 & !p.part_mask.0 == 0)
    } else {
        mount == 0 && part.part_mask.0 & !hull.pm_equipment[part.equipment() as usize].0 == 0
    }
}
