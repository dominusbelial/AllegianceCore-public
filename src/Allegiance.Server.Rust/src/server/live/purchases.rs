//! H49 host purchases. Production selects hull/parts, successors, salvage and
//! mount compatibility. Its synthetic tape lacks FreeSpawn: select at zero
//! prices, then value the resulting real hardware using the host's P1017 rule.
//! C# Server.ShipCommands.cs:2777-3190, Sim/FreeHardware.cs:32-47;
//! native FedSrv.CPP:6153-6256, Igc/shipIGC.h:901-1056.
use super::*;
use crate::{rules::production as p, wire::messages_001_035 as a};

pub(super) struct Host {
    pub(super) selector: Box<p::Production>,
}
/// The H19 catalog separates launcher headers from their expendable payload.
/// C# TryBuildExpendableLauncher (StaticCore.cs:137-171) exposes one part view.
pub(super) fn part_info(core: &StaticCore, id: i16) -> Option<p::PartInfo> {
    if let Some(r) = core.base.parts.get(id) {
        return Some(p::PartInfo {
            id,
            et: r.equipment_type as i16,
            price: r.price,
            ttbm_required: r.ttbm_required.0,
            successor: r.successor_part_id,
            part_mask: r.part_mask.0,
            is_pack: matches!(r.type_, crate::data::core_parts::PartTail::Pack(_)),
            pack_ammo: matches!(&r.type_, crate::data::core_parts::PartTail::Pack(p) if p.pack_type == 0),
        });
    }
    let r = core.base.launchers.get(id)?;
    let kind = crate::sim::launcher::Type::resolve(core, id)?;
    use crate::data::catalog::Expendable;
    let (required, price) = match core.expendable(id)? {
        Expendable::Missile(r) => (r.launcher_ttbm_required.0, r.price),
        Expendable::Mine(r) => (r.launcher_ttbm_required.0, r.price),
        Expendable::Probe(r) => (r.launcher_ttbm_required.0, r.price),
        Expendable::Chaff(r) => (r.launcher_ttbm_required.0, r.price),
    };
    Some(p::PartInfo {
        id,
        et: kind.equipment() as i16,
        price,
        ttbm_required: required,
        successor: r.successor_part_id,
        part_mask: kind.part_mask,
        is_pack: false,
        pack_ammo: false,
    })
}
pub(super) fn boot(core: &StaticCore) -> Result<Host, StartupError> {
    let mut cfg = p::ProductionConfig::empty();
    research::core(&mut cfg, core)?;
    for row in core.base.launchers.rows() {
        if core.base.parts.get(row.part_id).is_some() {
            continue;
        }
        if cfg.core.part_count == cfg.core.parts.len() {
            return Err(StartupError(
                "live H49 part/launcher catalog capacity exceeded".into(),
            ));
        }
        let Some(kind) = crate::sim::launcher::Type::resolve(core, row.part_id) else {
            continue;
        };
        use crate::data::catalog::Expendable;
        let (required, successor) = match core.expendable(row.part_id).unwrap() {
            Expendable::Missile(r) => (r.launcher_ttbm_required.0, row.successor_part_id),
            Expendable::Mine(r) => (r.launcher_ttbm_required.0, row.successor_part_id),
            Expendable::Probe(r) => (r.launcher_ttbm_required.0, row.successor_part_id),
            Expendable::Chaff(r) => (r.launcher_ttbm_required.0, row.successor_part_id),
        };
        cfg.core.parts[cfg.core.part_count] = p::PartInfo {
            id: row.part_id,
            et: kind.equipment() as i16,
            price: 0,
            ttbm_required: required,
            successor,
            part_mask: kind.part_mask,
            is_pack: false,
            pack_ammo: false,
        };
        cfg.core.part_count += 1;
    }
    for h in &mut cfg.core.hulls[..cfg.core.hull_count] {
        h.price = 0;
    }
    for part in &mut cfg.core.parts[..cfg.core.part_count] {
        part.price = 0;
    }
    Ok(Host {
        selector: Box::new(p::Production::new(cfg)),
    })
}
pub(super) fn value(core: &StaticCore, part: i16, amount: i16) -> i64 {
    if let Some(p) = core.base.parts.get(part) {
        return match p.equipment_type {
            crate::data::core_parts::Equipment::Pack => 0,
            crate::data::core_parts::Equipment::Magazine
            | crate::data::core_parts::Equipment::Dispenser
            | crate::data::core_parts::Equipment::ChaffLauncher => {
                i64::from(p.price) * i64::from(amount)
            }
            _ => i64::from(p.price),
        };
    }
    use crate::data::catalog::Expendable;
    let price = match core.expendable(part) {
        Some(Expendable::Missile(r)) => r.price,
        Some(Expendable::Mine(r)) => r.price,
        Some(Expendable::Probe(r)) => r.price,
        Some(Expendable::Chaff(r)) => r.price,
        None => 0,
    };
    i64::from(price) * i64::from(amount)
}
fn slots(ship: &dock::Ship) -> Vec<a::ExpandedPartData> {
    session::Session::inventory(&ship.equipment)
}
fn ack(hull: i16, parts: &[a::ExpandedPartData], bought: bool, launch: bool) -> Vec<u8> {
    let message = a::BuyLoadoutAck::from_parts(hull, parts, bought, launch);
    let mut bytes = vec![0; a::BuyLoadoutAck::FIXED_SIZE + 2 + parts.len() * 6];
    let n = message.encode(&mut bytes).expect("BUY_LOADOUT_ACK");
    bytes.truncate(n);
    bytes
}
impl LiveWorld {
    /// Returns whether the accepted request asks to launch. Refusals preserve
    /// every canonical field. Individual H49 selections are composed in request
    /// order, keeping the native 20-request / 255-held limits independently of
    /// H49's eight-equipped tape storage.
    pub(super) fn buy(
        &mut self,
        peer: u32,
        id: u64,
        request: a::BuyLoadoutRequest<'_>,
        ghost: bool,
    ) -> bool {
        let state = &mut self.state;
        if state.core.base.hulls.get(request.hull_id()).is_none() {
            return false;
        }
        let Some(ship) = state.ships.ship(id) else {
            return false;
        };
        let old = slots(ship);
        let old_hull = ship.equipment.hull.hull_id;
        let old_fixed = i16::from(ship.equipment.hull.max_fixed_weapons);
        let refuse = |state: &mut State| {
            let message = ack(old_hull, &old, false, false);
            state.peer_send(peer, &message);
        };
        let rows: Vec<_> = request.parts().collect();
        let wire = state.wire_for_identity(id).expect("purchase wire");
        let selector = &mut state.purchase.selector;
        let station = ship
            .station
            .and_then(|id| {
                state
                    .static_models
                    .iter()
                    .find(|s| s.identity == id && s.live && s.side == ship.side)
            })
            .and_then(|s| s.station_type);
        let side = ship.side.unwrap_or(-1);
        let valid = !ship.dead()
            && !ghost
            && ship.parent.is_none()
            && side >= 0
            && state.economy.side(side).is_some();
        selector.cfg.side_count = 1;
        selector.cfg.sides[0].id = side;
        selector.cfg.sides[0].dev_techs = state.economy.side(side).map_or([0; 50], |s| s.dev_techs);
        selector.cfg.sides[0].building_techs = [0; 50];
        for station in state
            .static_models
            .iter()
            .filter(|m| m.live && m.kind == sight::StaticKind::Station && m.side == Some(side))
        {
            if let Some(ty) = station
                .station_type
                .and_then(|t| state.core.stations.get(t))
            {
                for (dst, src) in selector.cfg.sides[0]
                    .building_techs
                    .iter_mut()
                    .zip(ty.ttbm_effects.0)
                {
                    *dst |= src;
                }
            }
        }
        selector.cfg.player_count = 1;
        let player = &mut selector.cfg.players[0];
        player.conn = peer;
        player.ship_id = wire;
        player.side = side;
        player.wallet = 0;
        player.refundable_hull_value = 0;
        player.hull_id = old_hull;
        player.dock_station_type = if valid { station.unwrap_or(-1) } else { -1 };
        player.part_count = 0;
        player.cargo.fill(None);
        selector.clear_messages();
        // Run the complete request once for its hull/shape/precondition gates.
        // Selection prices are zero; no canonical field or wallet is changed.
        let outcome = selector.buy_loadout(
            0,
            request.hull_id(),
            false,
            &rows
                .iter()
                .map(|p| (p.part_id, p.amount, p.mount_id))
                .collect::<Vec<_>>(),
        );
        if outcome != p::BuyOutcome::Ack {
            refuse(state);
            return false;
        }
        let hull_id = selector.cfg.players[0].hull_id;
        let capacity_ship = crate::sim::equipment::Ship::new(
            state.core.base.hulls.get(hull_id).unwrap().clone(),
            ship.equipment.env,
            self.stages.last_update,
        );
        let mut reusable: BTreeMap<i16, usize> = BTreeMap::new();
        for part in &old {
            *reusable.entry(part.part_id).or_default() += 1;
        }
        let mut techs = selector.cfg.sides[0].dev_techs;
        for (t, b) in techs.iter_mut().zip(selector.cfg.sides[0].building_techs) {
            *t |= b;
        }
        let local = selector
            .cfg
            .core
            .station(station.unwrap())
            .unwrap()
            .ttbm_local;
        let mut next: Vec<p::Slot> = Vec::with_capacity(rows.len());
        for row in &rows {
            let Some(ty) = selector.cfg.core.part(row.part_id).copied() else {
                continue;
            };
            let unsold = !p::required_techs_buyable(&ty.ttbm_required, &local, &techs);
            let player = &mut selector.cfg.players[0];
            player.hull_id = hull_id;
            player.refundable_hull_value = 0;
            player.wallet = 0;
            player.part_count = 0;
            player.cargo.fill(None);
            if unsold
                && let Some(count) = reusable.get_mut(&row.part_id).filter(|count| **count > 0)
            {
                *count -= 1;
                player.parts[0] = p::Slot {
                    part_id: row.part_id,
                    amount: row.amount,
                    mount: row.mount_id,
                    fraction: 240,
                };
                player.part_count = 1;
            }
            selector.clear_messages();
            assert_eq!(
                selector.buy_loadout(
                    0,
                    hull_id,
                    false,
                    &[(row.part_id, row.amount, row.mount_id)]
                ),
                p::BuyOutcome::Ack
            );
            let player = &selector.cfg.players[0];
            let projected = player.parts[..player.part_count]
                .first()
                .copied()
                .or_else(|| player.cargo.iter().flatten().next().copied());
            let Some(mut projected) = projected else {
                continue;
            };
            let et = selector.cfg.core.part(projected.part_id).unwrap().et;
            // Cross-selection occupancy is the host's ordered transaction seam:
            // cargo excludes every type, equipment excludes the same type only.
            if next.iter().any(|p| {
                p.mount == projected.mount
                    && ((p.mount as i8) < 0 || selector.cfg.core.part(p.part_id).unwrap().et == et)
            }) {
                continue;
            }
            if let Some(kind) = crate::sim::launcher::Type::resolve(&state.core, projected.part_id)
            {
                projected.amount = projected.amount.clamp(0, kind.capacity(&capacity_ship));
            }
            next.push(projected);
        }
        let bought = !rows.is_empty() && next.len() == rows.len();
        let free_flags = state
            .peer_economy
            .free
            .get(&id)
            .cloned()
            .unwrap_or_default();
        let held: Vec<_> = old
            .iter()
            .filter(|p| {
                free_flags
                    .iter()
                    .any(|&(part, _, mount)| part == p.part_id && mount == p.mount_id)
            })
            .map(|p| (p.part_id, p.amount, p.mount_id))
            .collect();
        let mut used = vec![false; held.len()];
        let kept: Vec<_> = next
            .iter()
            .map(|p| {
                if let Some(i) = held
                    .iter()
                    .enumerate()
                    .position(|(i, h)| !used[i] && h.0 == p.part_id && p.amount <= h.1)
                {
                    used[i] = true;
                    true
                } else {
                    false
                }
            })
            .collect();
        let mut old_value = i64::from(ship.refundable_hull);
        for part in &old {
            if !held
                .iter()
                .any(|&(p, a, m)| p == part.part_id && a == part.amount && m == part.mount_id)
            {
                old_value += value(&state.core, part.part_id, part.amount);
            }
        }
        let hull_changed = hull_id != old_hull;
        let hull_value = if hull_changed {
            state.core.base.hulls.get(hull_id).unwrap().price.max(0)
        } else {
            ship.refundable_hull
        };
        let new_value = i64::from(hull_value)
            + next
                .iter()
                .zip(&kept)
                .filter(|(_, free)| !**free)
                .map(|(p, _)| value(&state.core, p.part_id, p.amount))
                .sum::<i64>();
        let cost = new_value - old_value;
        let money = state.wallets.get(&id).copied().unwrap_or(0);
        if cost > i64::from(money) || money < 0 || i64::from(money) - cost > i64::from(i32::MAX) {
            refuse(state);
            return false;
        }
        let core = Arc::clone(&state.core);
        let ship = state.ships.ship_mut(id).unwrap();
        if hull_changed {
            ship.change_hull(
                core.base.hulls.get(hull_id).unwrap(),
                self.stages.last_update,
            );
            ship.refundable_hull = hull_value;
            ship.equipment.energy = ship.equipment.effective_max_energy();
            ship.equipment.ammo = ship.equipment.hull.max_ammo;
        }
        ship.clear_loadout();
        for p in &next {
            let ok = if let Some(part) = core.base.parts.get(p.part_id) {
                ship.equipment
                    .mount_part(part, i32::from(p.amount), p.mount, 240)
            } else {
                ship.equipment
                    .mount_launcher(&core, p.part_id, i32::from(p.amount), p.mount, 240)
            };
            assert!(ok, "H49 selected mount must fit H40");
        }
        ship.fraction = 1.0;
        ship.equipment.shield_fraction = 1.0;
        let actual = slots(ship);
        if hull_changed {
            state
                .actors
                .iter_mut()
                .find(|a| a.identity == id)
                .unwrap()
                .treasure
                .pending_offer = None;
        }
        state.wallets.insert(id, (i64::from(money) - cost) as i32);
        state.peer_economy.free.insert(
            id,
            next.iter()
                .zip(&kept)
                .filter(|(_, free)| **free)
                .map(|(p, _)| (p.part_id, p.amount, p.mount))
                .collect(),
        );
        state.peer_economy.desired.insert(
            id,
            actual
                .iter()
                .filter(|p| {
                    (p.mount_id as i8) >= 0
                        && crate::sim::launcher::Type::resolve(&state.core, p.part_id).is_some()
                        && value(&state.core, p.part_id, 1) == 0
                })
                .map(|p| (p.part_id, p.amount, p.mount_id))
                .collect(),
        );
        if cost != 0 {
            state.money_notice(side, state.wire_for_identity(id).unwrap(), (-cost) as i32);
        }
        self.boot_purchase_passengers(id, old_fixed, hull_changed);
        self.state
            .peer_send(peer, &ack(hull_id, &actual, bought, request.launch()));
        request.launch()
    }
    /// C# BootPassengersAfterPurchase (Server.ShipCommands.cs:3212-3253),
    /// native shipIGC.cpp:1379-1399 and FedSrv.CPP:6214-6245. H43 owns leave.
    fn boot_purchase_passengers(&mut self, id: u64, old_fixed: i16, changed: bool) {
        let parent = self.state.ships.ship(id).unwrap();
        let fixed = i16::from(parent.equipment.hull.max_fixed_weapons);
        let max = i16::from(parent.equipment.hull.max_weapons);
        if parent.children.is_empty() || (!changed && max == fixed) {
            return;
        }
        let children = parent.children.clone();
        for child in children {
            let seat = self.state.ships.ship(child).unwrap().turret;
            let boot = if changed {
                let next = seat
                    .and_then(|s| ((s - old_fixed) < max - fixed).then_some(s - old_fixed + fixed));
                self.state.ships.ship_mut(child).unwrap().turret = next;
                next.is_none()
            } else {
                let parent = self.state.ships.ship(id).unwrap();
                match seat {
                    Some(s) => !parent
                        .equipment
                        .parts
                        .iter()
                        .any(|p| i16::from(p.mount_id) == s),
                    None => parent.equipment.cargo[0].is_none(),
                }
            };
            if boot {
                self.state.with_docking(|world, site| {
                    world.leave(child, id, site);
                });
            }
        }
        let bindings: Vec<_> = self
            .state
            .ships
            .ship(id)
            .unwrap()
            .children
            .iter()
            .filter_map(|&child| {
                let seat = self.state.ships.ship(child)?.turret?;
                self.state
                    .ships
                    .ship(id)?
                    .equipment
                    .parts
                    .iter()
                    .any(|p| i16::from(p.mount_id) == seat && p.weapon.is_some())
                    .then_some((seat as u8, child))
            })
            .collect();
        self.state.ships.ship_mut(id).unwrap().gunners = bindings;
    }
}
