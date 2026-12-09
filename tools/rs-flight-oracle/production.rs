//! Synthetic fixture adapter for the real H49 owner; no purchase rules here.
use super::*;
use allegiance_server::{
    data::{
        core_parts::{Hull, Part, PartTail},
        records::StationType,
    },
    rules::production::{self as p, Production, ProductionConfig, Slot},
    sim::equipment,
};

pub struct State {
    pub owner: Box<Production>,
    pub buying: bool,
    pub moved: Option<(i16, i8, i8)>,
    pub hulls: Vec<Hull>,
    pub parts: Vec<Part>,
}
impl State {
    pub fn new(root: &Value, dock: &Driver) -> Self {
        let mut cfg = ProductionConfig::empty();
        let mut hulls: Vec<_> = root["ships"]
            .as_array()
            .unwrap()
            .iter()
            .map(|r| Hull::decode(&hex(r["hull"].as_str().unwrap())).unwrap())
            .collect();
        if let Some(rows) = root["productionHulls"].as_array() {
            hulls.extend(
                rows.iter()
                    .map(|r| Hull::decode(&hex(r.as_str().unwrap())).unwrap()),
            );
        }
        for (i, h) in hulls.iter().enumerate() {
            let d = &mut cfg.core.hulls[i];
            d.id = h.hull_id;
            d.price = h.price;
            d.group_id = h.group_id as i16;
            d.lifepod = h.habm_capabilities.0 & 4 != 0;
            d.ttbm_required = h.ttbm_required.0;
            d.successor = h.successor_hull_id;
            d.max_ammo = h.max_ammo as i32;
            d.max_fuel = h.max_fuel.value().min(i16::MAX as f32) as i32;
            d.capacity_magazine = h.capacity_magazine as i32;
            d.capacity_dispenser = h.capacity_dispenser as i32;
            d.capacity_chaff = h.capacity_chaff_launcher as i32;
            d.hardpoint_count = h.hardpoints.len();
            for (j, hp) in h.hardpoints.iter().enumerate() {
                d.hardpoint_mask[j] = hp.part_mask.0;
            }
            d.pm_equipment = h.pm_equipment.map(|m| m.0);
            cfg.core.hull_count = i + 1;
        }
        let mut parts: Vec<Part> = Vec::new();
        for r in root["ships"].as_array().unwrap() {
            for r in r["parts"].as_array().unwrap() {
                let part = Part::decode(&hex(r["part"].as_str().unwrap())).unwrap();
                if !parts.iter().any(|p| p.part_id == part.part_id) {
                    parts.push(part);
                }
            }
        }
        if let Some(rows) = root["productionParts"].as_array() {
            parts.extend(
                rows.iter()
                    .map(|r| Part::decode(&hex(r.as_str().unwrap())).unwrap()),
            );
        }
        for (i, t) in parts.iter().enumerate() {
            let d = &mut cfg.core.parts[i];
            d.id = t.part_id;
            d.et = t.equipment() as i16;
            d.price = t.price;
            d.ttbm_required = t.ttbm_required.0;
            d.successor = t.successor_part_id;
            d.part_mask = t.part_mask.0;
            d.is_pack = matches!(t.type_, PartTail::Pack(_));
            d.pack_ammo = matches!(&t.type_,PartTail::Pack(p) if p.pack_type==0);
            cfg.core.part_count = i + 1;
        }
        for (i, r) in root["stations"].as_array().unwrap().iter().enumerate() {
            let t = StationType::decode(&hex(r["type"].as_str().unwrap())).unwrap();
            let d = &mut cfg.core.stations[i];
            d.id = t.station_type_id;
            d.ttbm_required = t.ttbm_required.0;
            d.ttbm_local = t.ttbm_local.0;
            d.successor = t.successor_station_type_id;
            cfg.core.station_count = i + 1;
            cfg.owned_stations[i].station_id = r["id"].as_i64().unwrap() as i16;
            cfg.owned_stations[i].station_type_id = t.station_type_id;
            cfg.owned_stations[i].side = r["side"].as_i64().unwrap() as i16;
            cfg.owned_station_count = i + 1;
        }
        cfg.side_count = 2;
        for i in 0..2 {
            cfg.sides[i].id = i as i16;
            cfg.sides[i].ga = [1.0; p::GA_COUNT];
            cfg.sides[i].active = true;
        }
        for (i, s) in dock.world.ships.iter().filter(|s| s.peer).enumerate() {
            let row = root["ships"]
                .as_array()
                .unwrap()
                .iter()
                .find(|r| r["id"].as_u64() == Some(s.id))
                .unwrap();
            cfg.players[i].conn = s.id as u32;
            cfg.players[i].ship_id = s.id as i16;
            cfg.players[i].wallet = row["wallet"].as_i64().unwrap_or(10000) as i32;
            cfg.player_count = i + 1;
        }
        let mut state = Self {
            owner: Box::new(Production::new(cfg)),
            buying: false,
            moved: None,
            hulls,
            parts,
        };
        state.refresh(&dock.world);
        state
    }
    pub fn refresh(&mut self, w: &dock::World) {
        for i in 0..self.owner.cfg.player_count {
            let p = &mut self.owner.cfg.players[i];
            let Some(s) = w.ship(p.ship_id as u64) else {
                continue;
            };
            p.hull_id = s.equipment.hull.hull_id;
            p.side = s.side.unwrap_or(-1);
            p.refundable_hull_value = s.refundable_hull;
            p.dock_station_type = self.owner.cfg.owned_stations
                [..self.owner.cfg.owned_station_count]
                .iter()
                .find(|st| Some(st.station_id as u64) == s.station)
                .map_or(-1, |st| st.station_type_id);
            p.part_count = s.equipment.parts.len();
            assert!(p.part_count <= p.parts.len());
            for (dst, src) in p.parts.iter_mut().zip(&s.equipment.parts) {
                *dst = slot(src);
            }
            for (dst, src) in p.cargo.iter_mut().zip(&s.equipment.cargo) {
                *dst = src.as_ref().map(slot);
            }
        }
        self.owner.clear_messages();
    }
    pub fn project(&self, w: &mut dock::World, id: u64) {
        let p = self.owner.cfg.players[..self.owner.cfg.player_count]
            .iter()
            .find(|p| p.ship_id as u64 == id)
            .unwrap();
        let now = w.mission_time;
        let s = w.ship_mut(id).unwrap();
        if s.equipment.hull.hull_id != p.hull_id {
            s.change_hull(
                self.hulls.iter().find(|h| h.hull_id == p.hull_id).unwrap(),
                now,
            );
            s.fraction = 1.0;
            s.equipment.energy = s.equipment.effective_max_energy();
            s.equipment.ammo = s.equipment.hull.max_ammo;
        }
        s.refundable_hull = p.refundable_hull_value;
        // H49 stores wire mount fractions, while H40 owns sub-byte readiness
        // and loaded deadlines. Unchanged homes keep that live state verbatim.
        let old: [Option<equipment::PartState>; 8] =
            std::array::from_fn(|i| s.equipment.parts.get(i).cloned());
        let cargo: [Option<equipment::PartState>; 5] =
            std::array::from_fn(|i| s.equipment.cargo[i].clone());
        let shield = s.equipment.shield_fraction;
        let old_shield = old
            .iter()
            .flatten()
            .any(|p| p.equipment == allegiance_server::data::core_parts::Equipment::Shield);
        let new_shield = p.parts[..p.part_count].iter().any(|p| {
            self.owner
                .cfg
                .core
                .part(p.part_id)
                .is_some_and(|t| t.et == 4)
        });
        s.clear_loadout();
        if !self.buying && !old_shield && !new_shield {
            s.equipment.shield_fraction = shield;
        }
        for part in &p.parts[..p.part_count] {
            let moved = self.moved.is_some_and(|(et, a, b)| {
                self.owner
                    .cfg
                    .core
                    .part(part.part_id)
                    .is_some_and(|t| t.et == et)
                    && (part.mount as i8 == a || part.mount as i8 == b)
            });
            if !self.buying
                && !moved
                && let Some(previous) = old.iter().flatten().find(|v| {
                    v.part_id == part.part_id && v.mount_id == part.mount && v.amount == part.amount
                })
            {
                s.equipment.parts.push(previous.clone());
                if previous.equipment == allegiance_server::data::core_parts::Equipment::Shield {
                    s.equipment.shield_fraction = shield;
                }
            } else {
                let t = self
                    .parts
                    .iter()
                    .find(|t| t.part_id == part.part_id)
                    .unwrap();
                assert!(s.equipment.mount_part(
                    t,
                    part.amount as i32,
                    part.mount,
                    part.fraction as i32
                ));
            }
        }
        for (i, part) in p.cargo.iter().enumerate() {
            if let Some(part) = part {
                let moved = self
                    .moved
                    .is_some_and(|(_, a, b)| -(i as i8) - 1 == a || -(i as i8) - 1 == b);
                if !self.buying
                    && !moved
                    && let Some(previous) = cargo[i]
                        .as_ref()
                        .filter(|v| v.part_id == part.part_id && v.amount == part.amount)
                {
                    s.equipment.cargo[i] = Some(previous.clone());
                } else {
                    let t = self
                        .parts
                        .iter()
                        .find(|t| t.part_id == part.part_id)
                        .unwrap();
                    assert!(s.equipment.mount_part(
                        t,
                        part.amount as i32,
                        (-(i as i8) - 1) as u8,
                        part.fraction as i32
                    ));
                }
            }
        }
        if self.buying {
            s.fraction = 1.0;
            s.equipment.shield_fraction = 1.0;
        }
    }
    pub fn dump(&self, w: &dock::World, trace: &std::rc::Rc<std::cell::RefCell<driver::Trace>>) {
        for p in &self.owner.cfg.players[..self.owner.cfg.player_count] {
            trace.borrow_mut().add(format!(
                "route|{}|money|{}|{}|{}|{}",
                p.ship_id,
                p.wallet,
                p.refundable_hull_value,
                fb(w.ship(p.ship_id as u64).unwrap().fraction),
                fb(w.ship(p.ship_id as u64).unwrap().equipment.shield_fraction)
            ));
        }
    }
}
fn slot(p: &equipment::PartState) -> Slot {
    Slot {
        part_id: p.part_id,
        amount: p.amount,
        mount: p.mount_id,
        fraction: equipment::Ship::fraction_byte(p.mounted_fraction) as u8,
    }
}
