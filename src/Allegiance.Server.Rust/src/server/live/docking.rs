//! H43 station arrival and H46 own-station ore sale. C# Sector.cs:4941-4942,
//! ServerHost.cs:1282-1452; native shipIGC.h:441-451,
//! FedSrv.CPP:13089-13178. Rescue recognition runs at H39 contact / H36
//! proximity phases; placement drains at Server.Broadcast.cs:315-337.
//!
//! RS-H69G2 — the host methods the dock kernel calls back into:
//! `RefundHardware` (Server.Docking.cs:1793-1805), `RestockOnDock`
//! (:1889-1911 through the :1922-2037 `RefillAndRestock` core),
//! `BroadcastStationCapture`'s side counter (Server.Combat.cs:1516-1560,
//! native `CFSShip::CaptureStation`, fsship.cpp:600-629) and the allied-dock
//! gate (`Sector.IsAlliedSide`, Model/Sector.cs:980-998).
use super::*;
use crate::data::core_parts::{Equipment, PartTail};
use crate::sim::jobs_support::carrier as carrier_support;
pub(super) struct Site<'a> {
    jobs: &'a mut jobs_econ::Jobs,
    jobs_site: economy::JobSite<'a>,
    wallets: &'a mut std::collections::BTreeMap<u64, i32>,
    core: &'a StaticCore,
    research: &'a [research::Research],
    sides: &'a [SideInfo],
    pairs: &'a [(i16, i16)],
    base_captures: &'a mut Vec<i32>,
}
/// `PartValue` (Server.Docking.cs:1782-1784): packs are free, an expendable
/// launcher is quantity × unit price, everything else the flat price.
fn part_value(part: &crate::data::core_parts::Part, amount: i32) -> i64 {
    match part.equipment_type {
        Equipment::Pack => 0,
        Equipment::Magazine | Equipment::Dispenser | Equipment::ChaffLauncher => {
            part.price as i64 * i64::from(amount)
        }
        _ => i64::from(part.price),
    }
}
/// `RefundableShipValue` (Server.Docking.cs:1789-1791) over the graph's hull
/// value and mounted/cargo hardware. The graph carries no `FreeSpawn` bit
/// (that mark is written by the H49 purchase path), so every part counts.
fn ship_value(world: &dock::World, core: &StaticCore, ship: u64) -> i64 {
    let Some(s) = world.ship(ship) else {
        return 0;
    };
    let mut total = i64::from(s.refundable_hull);
    for part in &s.equipment.parts {
        if let Some(t) = core.base.parts.get(part.part_id) {
            total += part_value(t, i32::from(part.amount));
        }
    }
    for cargo in s.equipment.cargo.iter().flatten() {
        if let Some(t) = core.base.parts.get(cargo.part_id) {
            total += part_value(t, i32::from(cargo.amount));
        }
    }
    total
}
/// `SuccessorUpgrade.PartSuccessor` (Model/SuccessorUpgrade.cs:67-88; native
/// `Station::GetSuccessor`, stationIGC.h:398-433): advance the whole chain,
/// keeping the furthest buyable successor; the base not buyable → unchanged.
fn part_successor(
    core: &StaticCore,
    part: &crate::data::core_parts::Part,
    side_techs: &[u8; crate::rules::production::TECH_BYTES],
) -> i16 {
    use crate::rules::production::{TECH_BYTES, required_techs_buyable};
    let none = [0u8; TECH_BYTES];
    if !required_techs_buyable(&part.ttbm_required.0, &none, side_techs) {
        return part.part_id;
    }
    let mut result = part.part_id;
    let mut next = part.successor_part_id;
    let mut guard = 0;
    while next >= 0 && next != part.part_id {
        guard += 1;
        if guard > 32768 {
            break;
        }
        let Some(cand) = core.base.parts.get(next) else {
            break;
        };
        if required_techs_buyable(&cand.ttbm_required.0, &none, side_techs) {
            result = cand.part_id;
        }
        next = cand.successor_part_id;
    }
    result
}
/// One `PartState` of a target part, keeping the original mount/fraction —
/// the observable of `Ship.ReplacePartType` (Ship.cs:4610-4650).
fn replaced_state(
    part: &crate::data::core_parts::Part,
    old: &crate::sim::equipment::PartState,
    amount: i16,
    next_fire: f64,
) -> crate::sim::equipment::PartState {
    use crate::sim::equipment::{PartState, WeaponState};
    let mut state = PartState {
        part_id: part.part_id,
        equipment: part.equipment(),
        amount,
        mount_id: old.mount_id,
        mounted_fraction: old.mounted_fraction,
        time_loaded: 0.0,
        // `part` is a core part-table row; launcher rows are the separate H19
        // table that RS-H42B's `mount_launcher` resolves, never a `Part` here.
        launcher_type: None,
        weapon: None,
        weapon_type: None,
        shield_type: None,
        cloak_type: None,
        afterburner_type: None,
        pack_type: None,
    };
    match &part.type_ {
        PartTail::Weapon(w) => {
            state.weapon_type = Some(crate::sim::equipment::WeaponType {
                dtime_burst: w.dtime_burst.value(),
                energy_per_shot: w.energy_per_shot.value(),
                c_ammo_per_shot: w.c_ammo_per_shot,
            });
            state.weapon = Some(WeaponState {
                next_fire,
                active: true,
                firing_shot: false,
                firing_burst: false,
            });
        }
        PartTail::Shield(s) => {
            state.shield_type = Some(crate::sim::equipment::ShieldType {
                rate_regen: s.rate_regen.value(),
                max_strength: s.max_strength.value(),
            });
        }
        PartTail::Cloak(c) => {
            state.cloak_type = Some(crate::sim::equipment::CloakType {
                energy_consumption: c.energy_consumption.value(),
                max_cloaking: c.max_cloaking.value(),
                on_rate: c.on_rate.value(),
                off_rate: c.off_rate.value(),
            });
        }
        PartTail::Afterburner(a) => {
            state.afterburner_type = Some(crate::sim::equipment::AfterburnerType {
                fuel_consumption: a.fuel_consumption.value(),
                max_thrust: a.max_thrust.value(),
                on_rate: a.on_rate.value(),
                off_rate: a.off_rate.value(),
            });
        }
        PartTail::Pack(_) => {}
    }
    state
}
impl dock::Site for Site<'_> {
    fn event(&mut self, _: &mut dock::World, event: dock::Event) {
        self.jobs_site.effects.push(Effect::Dock(event));
    }
    /// `Sector.IsAlliedSide` (Model/Sector.cs:980-998): the live `Side.AllyGroup`
    /// plus the explicit override pair — never a second rule of its own.
    fn friendly(&self, a: i16, b: i16) -> bool {
        sides_friendly(self.sides, self.pairs, Some(a), Some(b))
    }
    fn probe_allied(&self, a: i16, b: i16) -> bool {
        sides_friendly(self.sides, self.pairs, Some(a), Some(b))
    }
    /// `RefundHardware` (Server.Docking.cs:1793-1805; native GetValue,
    /// shipIGC.h:396-406). The kernel already cleared the peer's hardware; the
    /// host owns the value and the side-wide MONEY_CHANGE.
    fn refund(&mut self, world: &mut dock::World, ship: u64) {
        let Some(s) = world.ship(ship) else {
            return;
        };
        if !s.peer {
            return; // `LiveOf(ship) is null` → no wallet to credit
        }
        let value = ship_value(world, self.core, ship);
        let money = *self.wallets.get(&ship).unwrap_or(&0);
        // The wire wallet is int32: discard only the unrepresentable excess.
        let room = (i64::from(i32::MAX) - i64::from(money)).max(0);
        let refund = value.clamp(0, i64::from(i32::MAX)).min(room) as i32;
        if refund == 0 {
            return;
        }
        self.wallets
            .insert(ship, money.checked_add(refund).expect("wallet overflow"));
        self.jobs_site.effects.push(Effect::Wallet {
            ship,
            delta: refund,
        });
    }
    /// `RestockOnDock` (Server.Docking.cs:1889-1911): peer-piloted only (the
    /// host walks `_peerShips`), an own/allied station dock, the P441-style
    /// ship-value differential charged to the wallet.
    fn restock(&mut self, world: &mut dock::World, ship: u64) {
        let Some(s) = world.ship(ship) else {
            return;
        };
        // C# `RestockOnDock` gates on the docked latch at its own call site; the
        // shared `RefillAndRestock` core also serves carrier landings
        // (FedSrv.CPP:12818-12861), where the lander is flying.
        if !s.peer {
            return;
        }
        let Some(side) = s.side else {
            return;
        };
        if !self.sides.iter().any(|x| x.id == side) {
            return;
        }
        let old = ship_value(world, self.core, ship);
        let techs = self
            .research
            .iter()
            .find(|r| r.side == side)
            .and_then(|r| r.engine.side_dev_techs(side))
            .copied()
            .unwrap_or([0u8; crate::rules::production::TECH_BYTES]);
        refill(world, self.core, ship, &techs);
        let cost = ship_value(world, self.core, ship) - old;
        if cost > 0 {
            let money = *self.wallets.get(&ship).unwrap_or(&0);
            self.wallets.insert(ship, (i64::from(money) - cost) as i32);
            self.jobs_site.effects.push(Effect::Wallet {
                ship,
                delta: -(cost as i32),
            });
        }
    }
    /// `CaptureStationEvent` → `CFSShip::CaptureStation`'s side counter
    /// (`pside->AddBaseCapture()`, fsship.cpp:617; Server.Combat.cs:1544-1548).
    fn capture(&mut self, world: &mut dock::World, ship: u64, station: u64) {
        let Some(side) = world.ship(ship).and_then(|s| s.side) else {
            return;
        };
        if let Some(index) = self.sides.iter().position(|s| s.id == side) {
            self.base_captures[index] += 1;
        }
        self.jobs_site.effects.push(Effect::Capture {
            ship,
            station,
            side,
        });
    }
    fn dock_complete(&mut self, world: &mut dock::World, ship: u64, station: u64, _: Option<bool>) {
        self.jobs
            .dock_sale(world, ship, station, &mut self.jobs_site);
    }
}
/// The `RefillAndRestock` core (Server.Docking.cs:1922-2037; native
/// `RefillPart` walk + the pool resets, FedSrv.CPP:12589-12621,12855-12861).
/// The desired-loadout re-buy leg is driven by `Wallet.DesiredLoadout`, which
/// only `BUY_LOADOUT` writes (H49's purchase dispatch, not this lane): the
/// graph wallet carries no desired list, exactly C#'s empty-wallet case.
fn refill(world: &mut dock::World, core: &StaticCore, ship: u64, techs: &[u8; 50]) {
    let Some(s) = world.ship(ship) else {
        return;
    };
    let targets: Vec<i16> = s
        .equipment
        .parts
        .iter()
        .map(|p| match core.base.parts.get(p.part_id) {
            Some(t) => part_successor(core, t, techs),
            None => p.part_id,
        })
        .collect();
    let last_update = s.equipment.last_update;
    for i in (0..targets.len()).rev() {
        let Some(part) = world.ship_mut(ship) else {
            return;
        };
        let old = &part.equipment.parts[i];
        // Free-amount parts (price 0) reset to the clamp ceiling; a paid part
        // keeps its mounted amount (FedSrv.CPP:12605-12607).
        let current = core.base.parts.get(old.part_id).cloned();
        let new_amount = match current {
            Some(t) if t.price == 0 => part.equipment.clamp_part_amount(&t, i32::from(i16::MAX)),
            _ => old.amount,
        };
        if targets[i] == old.part_id {
            part.equipment.parts[i].amount = new_amount;
            continue;
        }
        let Some(target) = core.base.parts.get(targets[i]).cloned() else {
            part.equipment.parts[i].amount = new_amount;
            continue;
        };
        let mount = old.mount_id;
        let signed = mount as i8 as i32;
        if !crate::sim::equipment::can_mount_part(
            &part.equipment.hull,
            target.part_mask.0,
            target.equipment(),
            signed,
        ) {
            part.equipment.parts[i].amount = new_amount;
            continue; // successor cannot mount here → kept base, amount reset
        }
        let state = replaced_state(&target, &part.equipment.parts[i], new_amount, last_update);
        part.equipment.parts[i] = state;
    }
    let Some(s) = world.ship_mut(ship) else {
        return;
    };
    let max_ammo = i32::from(s.equipment.hull.max_ammo);
    s.equipment.set_ammo(max_ammo);
    let max_fuel = s.equipment.hull.max_fuel.value() as i32;
    s.equipment.set_fuel(max_fuel as f32);
    s.equipment.energy = s.equipment.effective_max_energy();
    s.fraction = 1.0;
    s.equipment.shield_fraction = 1.0;
}
impl Site<'_> {}
impl State {
    pub(super) fn with_docking<R>(
        &mut self,
        action: impl FnOnce(&mut dock::World, &mut Site<'_>) -> R,
    ) -> R {
        let mut site = Site {
            jobs: &mut self.jobs,
            jobs_site: economy::JobSite {
                core: &self.core,
                actors: &self.actors,
                models: &mut self.static_models,
                visibility: &mut self.visibility,
                economy: &mut self.economy,
                effects: &mut self.effects,
                next_station_wire: &mut self.next_station_wire,
                object_ids: &mut self.object_ids,
            },
            wallets: &mut self.wallets,
            core: &self.core,
            research: &self.research,
            sides: &self.sides,
            pairs: &self.allied_pairs,
            base_captures: &mut self.base_captures,
        };
        action(&mut self.ships, &mut site)
    }
    pub(super) fn station_identity(&self, wire: i16) -> Option<u64> {
        self.static_models
            .iter()
            .find(|s| s.live && s.kind == sight::StaticKind::Station && s.wire_id == wire)
            .map(|s| s.identity)
    }
    pub(super) fn dock(&mut self, event: stages::Event, scratch: &mut dock::Scratch) {
        self.ships.mission_time = event.time;
        let first = self.effects.len();
        self.with_docking(|world, site| world.docks(event.sector, event.time, scratch, site));
        // Server.Combat.cs:3087-3121: `OnShipDocked`'s flag leg, raised by the
        // host's dock callback right after the latch. Flag secure touches only
        // the carrier and the side counters, so it runs once per successful
        // dock of this pass in the sector's own order.
        let docks = self.effects[first..].to_vec();
        for effect in docks {
            if let Effect::Dock(dock::Event::Dock { ship, station }) = effect {
                self.secure_flag_at(ship, station);
            }
        }
    }
    /// Native `pside == psideOld` gate plus the artifact-sentinel branch
    /// (`FedSrv.CPP:13111-13137`); H47's `secure_flag` owns both counters.
    fn secure_flag_at(&mut self, ship: u64, station: u64) {
        let Some(ship_side) = self.ships.ship(ship).and_then(|s| s.side) else {
            return;
        };
        let Some(station_side) = self.ships.station(station).map(|s| s.side) else {
            return;
        };
        let Some(index) = self.actors.iter().position(|a| a.identity == ship) else {
            return;
        };
        let carried = self.actors[index].treasure.flag;
        let Some(side) = self.sides.iter().position(|s| s.id == ship_side) else {
            return;
        };
        if crate::sim::treasure::secure_flag(
            carried,
            Some(ship_side),
            Some(station_side),
            &mut self.counters[side],
        )
        .is_some()
        {
            self.actors[index].treasure.flag = None;
        }
    }
    /// `PerformRelaunch`'s host body for one detected landing
    /// (Server.Docking.cs:1443-1566; FedSrv.CPP:12814-13031): the restock core,
    /// the bay pose (no bay resolver is attached on the graph, so the native
    /// fallback branch runs, :12971-12976) and the autopilot re-task.
    pub(super) fn relaunch(&mut self, lander: u64, carrier: u64) -> bool {
        let speed = self.core.base.constants.float_constants[4].value();
        let first = self.effects.len();
        let launched = self.with_docking_rng(|world, rng, site| {
            world.relaunch(lander, carrier, None, speed, rng, site)
        });
        if !launched {
            return false;
        }
        let relaunched = self.effects[first..]
            .iter()
            .any(|e| matches!(e, Effect::Dock(dock::Event::Relaunch { .. })));
        if relaunched && let Some(index) = self.actors.iter().position(|a| a.identity == lander) {
            let carrier_ref = self.actors.iter().find(|a| a.identity == carrier).map(|a| {
                crate::sim::orders::slots::Reference {
                    handle: a.identity,
                    kind: crate::sim::orders::slots::Type::Ship,
                    wire_id: a.wire_id,
                }
            });
            let actor = &mut self.actors[index];
            let accepted = actor.support.slots.commands[crate::sim::orders::slots::ACCEPTED].target;
            let accepted_id = actor.support.slots.commands[crate::sim::orders::slots::ACCEPTED].id;
            let pilot = actor.support.slots.pilot;
            let autopilot = actor.autopilot;
            if let Some(carrier_ref) = carrier_ref {
                carrier_support::relaunch_retask(
                    &mut actor.support.job,
                    &mut actor.support.slots,
                    carrier_ref,
                    accepted,
                    accepted_id,
                    pilot,
                    autopilot,
                    &mut (),
                );
            }
        }
        relaunched
    }
    fn with_docking_rng<R>(
        &mut self,
        action: impl FnOnce(&mut dock::World, &mut NetRandom, &mut Site<'_>) -> R,
    ) -> R {
        let mut site = Site {
            jobs: &mut self.jobs,
            jobs_site: economy::JobSite {
                core: &self.core,
                actors: &self.actors,
                models: &mut self.static_models,
                visibility: &mut self.visibility,
                economy: &mut self.economy,
                effects: &mut self.effects,
                next_station_wire: &mut self.next_station_wire,
                object_ids: &mut self.object_ids,
            },
            wallets: &mut self.wallets,
            core: &self.core,
            research: &self.research,
            sides: &self.sides,
            pairs: &self.allied_pairs,
            base_captures: &mut self.base_captures,
        };
        action(&mut self.ships, &mut self.random, &mut site)
    }
    /// `Sector.ResolveCarrierLandings` (Model/Sector.cs:1847-1923): detection
    /// then the host body per landing, in the sector's own pair order.
    pub(super) fn carrier_landings(&mut self, sector: i16, scratch: &mut dock::Scratch) {
        let first = self.effects.len();
        self.with_docking(|world, site| scratch.carrier_landings(world, sector, site));
        let landings: Vec<(u64, u64)> = self.effects[first..]
            .iter()
            .filter_map(|e| match e {
                Effect::Dock(dock::Event::Landing { lander, carrier }) => Some((*lander, *carrier)),
                _ => None,
            })
            .collect();
        for (lander, carrier) in landings {
            self.relaunch(lander, carrier);
        }
    }
    pub(super) fn contact_rescue(&mut self, a: u64, b: u64, scratch: &mut dock::Scratch) -> bool {
        self.with_docking(|world, site| scratch.contact_rescue(world, a, b, site))
    }
    pub(super) fn rescue_pass(&mut self, event: stages::Event, scratch: &mut dock::Scratch) {
        self.with_docking(|world, site| {
            if event.stage == "rescue" {
                scratch.rescue_pairs(world, event.sector, site);
            } else {
                scratch.station_rescue_pairs(world, event.sector, site);
            }
        });
    }
    pub(super) fn rescue_drain(&mut self, stage: &str, now: f64, scratch: &mut dock::Scratch) {
        self.ships.mission_time = now;
        self.with_docking(|world, site| {
            if stage == "rescues" {
                for &(pod, rescuer) in &scratch.rescues {
                    world.rescue(pod, Some(rescuer), None, now, site);
                }
                scratch.rescues.clear();
            } else {
                for &(pod, station) in &scratch.station_rescues {
                    world.rescue(pod, None, station, now, site);
                }
                scratch.station_rescues.clear();
            }
        });
    }
}
impl LiveWorld {
    /// H24's actual post-Mission.Update host phase. Recognition may span several
    /// chunks; queues and their per-sector done bits remain with H43 Scratch.
    /// Native FedSrv.CPP:13033-13076; C# Server.Broadcast.cs:315-337.
    pub fn host_phase(&mut self, stage: &str, now: f64) {
        if stage == "treasurePickups" {
            self.state.treasure_drain();
            return;
        }
        if !matches!(stage, "rescues" | "stationRescues") {
            return;
        }
        if !self.docking.iter().any(|scratch| {
            if stage == "rescues" {
                !scratch.rescues.is_empty()
            } else {
                !scratch.station_rescues.is_empty()
            }
        }) {
            return;
        }
        for scratch in &mut self.docking {
            self.state.rescue_drain(stage, now, scratch);
        }
        for index in 0..self.stages.sectors.len() {
            let sector = self.stages.sectors[index].id;
            self.state
                .publish(&mut self.stages, sector, &mut self.transit);
        }
    }
}
