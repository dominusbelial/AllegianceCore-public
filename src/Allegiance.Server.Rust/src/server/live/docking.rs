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
use crate::data::core_parts::PartTail;
use crate::sim::jobs_support::carrier as carrier_support;
pub(super) struct Site<'a> {
    skills: &'a mut crate::service::metrics::receipts::Skills,
    geometry: &'a weapons::Geometry,
    landing_rng: Option<NetRandom>,
    rescue_scores: &'a mut Option<death::Host>,
    jobs: &'a mut jobs_econ::Jobs,
    jobs_site: economy::JobSite<'a>,
    core: &'a StaticCore,
    research: &'a [research::Research],
    sides: &'a [SideInfo],
    civilizations: &'a [(i16, i16)],
    purchase: &'a purchases::Host,
    pairs: &'a [(i16, i16)],
    base_captures: &'a mut Vec<i32>,
}
/// `RefundableShipValue` (Server.Docking.cs:1789-1791) over the graph's hull
/// value and mounted/cargo hardware, excluding the host's FreeSpawn marks.
fn ship_value(world: &dock::World, core: &StaticCore, ship: u64, free: &[(i16, i16, u8)]) -> i64 {
    let Some(s) = world.ship(ship) else {
        return 0;
    };
    let mut total = i64::from(s.refundable_hull);
    for part in session::Session::inventory(&s.equipment) {
        if !free
            .iter()
            .any(|&(id, _, mount)| id == part.part_id && mount == part.mount_id)
        {
            total += purchases::value(core, part.part_id, part.amount);
        }
    }
    total
}
/// ShipFullValue on side departure includes free spawn hardware; native
/// fsmission.cpp:1042-1068 and Server.Lifecycle.cs:2750-2759.
pub(super) fn full_ship_value(world: &dock::World, core: &StaticCore, ship: u64) -> i64 {
    let Some(s) = world.ship(ship) else {
        return 0;
    };
    if s.parent.is_some() {
        return 0;
    }
    i64::from(s.equipment.hull.price)
        + session::Session::inventory(&s.equipment)
            .iter()
            .map(|p| purchases::value(core, p.part_id, p.amount))
            .sum::<i64>()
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
    /// PerformLeave restores the side civilization's lifepod, independent of
    /// the outgoing hull (Server.Docking.cs:263-270; FedSrv.CPP:2301-2302).
    fn lifepod(&self, side: Option<i16>) -> Option<&crate::data::core_parts::Hull> {
        let civ = self.civilizations.iter().find(|(s, _)| Some(*s) == side)?.1;
        self.core
            .base
            .hulls
            .get(self.core.civilizations.get(civ)?.lifepod)
    }
    /// Sector.cs:1902-1904 delegates InGarage to the cached H20 bay and H43
    /// swept-sphere law (native shipIGC.cpp:4386-4436). No asset means no bay.
    fn carrier_inside(&self, world: &dock::World, lander: u64, carrier: u64) -> bool {
        let (Some(lander), Some(carrier)) = (world.ship(lander), world.ship(carrier)) else {
            return false;
        };
        let Some(bay) = self.geometry.bay(&carrier.equipment.hull) else {
            return false;
        };
        dock::geometry::carrier_inside(
            bay,
            carrier.position,
            carrier.equipment.kinematics.velocity,
            carrier.equipment.kinematics.orientation,
            lander.position,
            lander.equipment.kinematics.velocity,
            lander.radius(),
            0.0,
        )
    }
    fn event(&mut self, world: &mut dock::World, event: dock::Event) {
        // SC1 observes committed transitions, including NPC launches.
        // Core/Sim/Station.cs:141; ServerHost.cs:1459 (port telemetry).
        match event {
            dock::Event::Launch { ship, .. } => self
                .skills
                .record(world.ship(ship).and_then(|s| s.side), 26),
            dock::Event::Dock { ship, .. } => self
                .skills
                .record(world.ship(ship).and_then(|s| s.side), 25),
            _ => {}
        }
        // Sector.cs:1914-1917 runs the host synchronously: a relaunch moves
        // this lander before the next pair tests its bay. Temporarily lending
        // the inline RNG prevents the kernel's own Landing event recursing.
        if let dock::Event::Landing { lander, carrier } = event
            && let Some(mut rng) = self.landing_rng.take()
        {
            let geometry = self.geometry;
            let bay = world
                .ship(carrier)
                .and_then(|s| geometry.bay(&s.equipment.hull));
            let speed = self.core.base.constants.float_constants[4].value();
            world.relaunch(lander, carrier, bay, speed, &mut rng, self);
            self.landing_rng = Some(rng);
        }
        if let dock::Event::Leave { ship, .. } = event
            && let (Some(wire), Some(side)) = (
                self.jobs_site
                    .actors
                    .iter()
                    .find(|a| a.identity == ship)
                    .map(|a| a.wire_id),
                world.ship(ship).and_then(|s| s.side),
            )
        {
            let mut bytes = [0; 6];
            crate::wire::messages_070_112::LeaveShip { sid_child: wire }
                .encode(&mut bytes)
                .unwrap();
            let recipients: Vec<_> = self
                .jobs_site
                .peers
                .bindings
                .iter()
                .filter_map(|&(id, p)| {
                    (!self.jobs_site.peers.parked.contains(&p)
                        && world.ship(id).is_some_and(|s| s.side == Some(side)))
                    .then_some(p)
                })
                .collect();
            for p in recipients {
                self.jobs_site.send(p, &bytes);
            }
        }
        self.jobs_site.effects.push(Effect::Dock(event));
    }
    /// H51 owns rescue scores and PLAYER_RESCUED; H43 owns placement after
    /// this callback. Server.Docking.cs:791-821; native FedSrv.CPP:13039-13075.
    fn rescued(&mut self, world: &mut dock::World, pod: u64, rescuer: Option<u64>) {
        use crate::rules::loss::{Loss, LossConfig};
        let Some(rescuer) = rescuer else {
            return;
        };
        let ids = [pod, rescuer];
        let mut cfg = LossConfig::empty();
        cfg.ship_count = 2;
        for (i, id) in ids.iter().enumerate() {
            let Some(actor) = self.jobs_site.actors.iter().find(|a| a.identity == *id) else {
                return;
            };
            cfg.ships[i].id = actor.wire_id;
            cfg.ships[i].side = world.ship(*id).and_then(|s| s.side).unwrap_or(-1);
        }
        for &(id, peer) in &self.jobs_site.peers.bindings {
            if let Some(i) = ids.iter().position(|&ship| ship == id)
                && !self.jobs_site.peers.parked.contains(&peer)
            {
                cfg.ships[i].owner = cfg.peer_count as i16;
                let out = &mut cfg.peers[cfg.peer_count];
                out.conn = peer;
                out.ship = i as i16;
                out.side = cfg.ships[i].side;
                cfg.peer_count += 1;
            }
        }
        if cfg.peer_count == 0 {
            return;
        }
        // Only score/packet facts are lent to H51. No station projection:
        // the already-running H43 transition performs the canonical placement.
        let mut owner = Loss::new(cfg);
        if let Some(host) = self.rescue_scores.as_ref() {
            for (i, peer) in owner.cfg.peers[..owner.cfg.peer_count].iter().enumerate() {
                owner.scores[i] = host.scores.get(&peer.conn).copied().unwrap_or_default();
            }
        }
        owner.perform_rescue(0, 1);
        if let Some(host) = self.rescue_scores.as_mut() {
            for (i, peer) in owner.cfg.peers[..owner.cfg.peer_count].iter().enumerate() {
                host.scores.insert(peer.conn, owner.scores[i]);
            }
        }
        for message in owner.messages()[..owner.msg_count()].iter().flatten() {
            self.jobs_site
                .peers
                .packets
                .push((message.conn, message.bytes[..message.len].to_vec()));
        }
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
    /// shipIGC.h:396-406). The kernel clears hardware after this callback; the
    /// host owns the value and the side-wide MONEY_CHANGE.
    fn refund(&mut self, world: &mut dock::World, ship: u64) {
        let Some(s) = world.ship(ship) else {
            return;
        };
        if !s.peer {
            return; // `LiveOf(ship) is null` → no wallet to credit
        }
        if self
            .jobs_site
            .peers
            .bindings
            .iter()
            .any(|&(id, p)| id == ship && self.jobs_site.peers.parked.contains(&p))
        {
            return;
        }
        let free = self
            .jobs_site
            .peers
            .free
            .get(&ship)
            .cloned()
            .unwrap_or_default();
        let value = ship_value(world, self.core, ship, &free);
        self.jobs_site.peers.free.remove(&ship);
        let money = *self.jobs_site.wallets.get(&ship).unwrap_or(&0);
        // The wire wallet is int32: discard only the unrepresentable excess.
        let room = (i64::from(i32::MAX) - i64::from(money)).max(0);
        let refund = value.clamp(0, i64::from(i32::MAX)).min(room) as i32;
        if refund == 0 {
            return;
        }
        self.jobs_site
            .wallets
            .insert(ship, money.checked_add(refund).expect("wallet overflow"));
        self.jobs_site.effects.push(Effect::Wallet {
            ship,
            delta: refund,
        });
        self.jobs_site.money(world, ship, refund);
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
        if self
            .jobs_site
            .peers
            .bindings
            .iter()
            .any(|&(id, p)| id == ship && self.jobs_site.peers.parked.contains(&p))
        {
            return;
        }
        let Some(side) = s.side else {
            return;
        };
        if !self.sides.iter().any(|x| x.id == side) {
            return;
        }
        let free = self
            .jobs_site
            .peers
            .free
            .get(&ship)
            .cloned()
            .unwrap_or_default();
        let old = ship_value(world, self.core, ship, &free);
        let mut techs = self
            .research
            .iter()
            .find(|r| r.side == side)
            .and_then(|r| r.engine.side_dev_techs(side))
            .copied()
            .unwrap_or([0u8; crate::rules::production::TECH_BYTES]);
        for station in self
            .jobs_site
            .models
            .iter()
            .filter(|m| m.live && m.kind == sight::StaticKind::Station && m.side == Some(side))
        {
            if let Some(ty) = station
                .station_type
                .and_then(|id| self.core.stations.get(id))
            {
                for (dst, src) in techs.iter_mut().zip(ty.ttbm_effects.0) {
                    *dst |= src;
                }
            }
        }
        let money = *self.jobs_site.wallets.get(&ship).unwrap_or(&0);
        refill(
            world,
            self.core,
            &self.purchase.selector,
            ship,
            &techs,
            self.jobs_site.peers,
            money,
        );
        let free = self
            .jobs_site
            .peers
            .free
            .get(&ship)
            .cloned()
            .unwrap_or_default();
        let cost = ship_value(world, self.core, ship, &free) - old;
        if cost > 0 {
            let money = *self.jobs_site.wallets.get(&ship).unwrap_or(&0);
            self.jobs_site
                .wallets
                .insert(ship, (i64::from(money) - cost) as i32);
            self.jobs_site.effects.push(Effect::Wallet {
                ship,
                delta: -(cost as i32),
            });
            self.jobs_site.money(world, ship, -(cost as i32));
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
        // Server.Combat.cs:3036-3051,3178-3186; native FedSrv.CPP:13107.
        // Tell every other flying observer in this sector before the dock ack.
        if let Some(s) = world.ship(ship)
            && let Some(wire) = self
                .jobs_site
                .actors
                .iter()
                .find(|a| a.identity == ship)
                .map(|a| a.wire_id)
        {
            let mut bytes = [0; 12];
            crate::wire::messages_001_035::ShipDelete {
                ship_id: wire,
                sdr: 3,
            }
            .encode(&mut bytes)
            .unwrap();
            let targets: Vec<_> = self
                .jobs_site
                .peers
                .bindings
                .iter()
                .filter_map(|&(id, peer)| {
                    (id != ship
                        && !self.jobs_site.peers.parked.contains(&peer)
                        && world.ship(id).is_some_and(|other| {
                            other.sector == s.sector && other.station.is_none()
                        }))
                    .then_some(peer)
                })
                .collect();
            for peer in targets {
                self.jobs_site.send(peer, &bytes);
            }
        }
        if let Some(s) = world.ship(ship).filter(|s| s.pilot_type < 10) {
            let techs = s
                .side
                .and_then(|side| self.jobs_site.economy.side(side))
                .map(|s| s.dev_techs)
                .unwrap_or([0; 50]);
            if let Some(ty) = self
                .jobs_site
                .models
                .iter()
                .find(|m| m.identity == station)
                .and_then(|m| m.station_type)
            {
                npc_upgrades::at_station(
                    world,
                    self.core,
                    &self.purchase.selector,
                    ship,
                    ty,
                    &techs,
                    world.mission_time,
                );
            }
        }
        self.jobs
            .dock_sale(world, ship, station, &mut self.jobs_site);
        if let Some(peer) = self
            .jobs_site
            .peers
            .bindings
            .iter()
            .find(|&&(id, _)| id == ship)
            .map(|&(_, p)| p)
            .filter(|p| !self.jobs_site.peers.parked.contains(p))
        {
            let wire = self
                .jobs_site
                .models
                .iter()
                .find(|m| m.identity == station)
                .unwrap()
                .wire_id;
            let mut notify = [0; 6];
            crate::wire::messages_036_069::DockedNotify { station_id: wire }
                .encode(&mut notify)
                .unwrap();
            self.jobs_site.send(peer, &notify);
            let s = world.ship(ship).unwrap();
            let parts: Vec<_> = session::Session::inventory(&s.equipment)
                .into_iter()
                .filter(|p| (p.mount_id as i8) >= 0)
                .collect();
            let ack = crate::wire::messages_001_035::BuyLoadoutAck::from_parts(
                s.equipment.hull.hull_id,
                &parts,
                true,
                false,
            );
            let mut bytes = vec![0; 11 + parts.len() * 6];
            let n = ack.encode(&mut bytes).unwrap();
            bytes.truncate(n);
            self.jobs_site.send(peer, &bytes);
        }
    }
}
/// The `RefillAndRestock` core (Server.Docking.cs:1922-2037; native
/// `RefillPart` walk + the pool resets, FedSrv.CPP:12589-12621,12855-12861).
/// Saved launcher types are the same host wallet state written by BUY_LOADOUT.
fn refill(
    world: &mut dock::World,
    core: &StaticCore,
    selector: &crate::rules::production::Production,
    ship: u64,
    techs: &[u8; 50],
    peers: &mut peer_economy::Peers,
    money: i32,
) {
    let Some(s) = world.ship(ship) else {
        return;
    };
    let targets: Vec<i16> = s
        .equipment
        .parts
        .iter()
        .map(|p| {
            selector
                .part_successor_view(p.part_id, &[0; 50], techs)
                .map_or(p.part_id, |p| p.id)
        })
        .collect();
    let mut free = peers.free.get(&ship).cloned().unwrap_or_default();
    let old_value = ship_value(world, core, ship, &free);
    let held: Vec<_> = session::Session::inventory(&s.equipment)
        .iter()
        .map(|p| p.part_id)
        .collect();
    let rebuys: Vec<_> = peers
        .desired
        .get(&ship)
        .into_iter()
        .flatten()
        .filter_map(|&(id, _, _)| {
            let mut cursor = id;
            for _ in 0..32768 {
                if held.contains(&cursor) {
                    return None;
                }
                let Some(row) = purchases::part_info(core, cursor) else {
                    break;
                };
                if row.successor < 0 || row.successor == cursor {
                    break;
                }
                cursor = row.successor;
            }
            Some(
                selector
                    .part_successor_view(id, &[0; 50], techs)
                    .map_or(id, |p| p.id),
            )
        })
        .collect();
    let amount_for = |id: i16, amount: i16| {
        if let Some(kind) = crate::sim::launcher::Type::resolve(core, id) {
            amount.clamp(0, kind.capacity(&s.equipment))
        } else if let Some(part) = core.base.parts.get(id) {
            s.equipment.clamp_part_amount(part, i32::from(amount))
        } else {
            amount
        }
    };
    let projected = i64::from(s.refundable_hull)
        + targets
            .iter()
            .zip(&s.equipment.parts)
            .map(|(&target, old)| {
                if target == old.part_id
                    && free
                        .iter()
                        .any(|&(id, _, m)| id == old.part_id && m == old.mount_id)
                {
                    return 0;
                }
                let amount =
                    if purchases::part_info(core, old.part_id).is_some_and(|p| p.price == 0) {
                        i16::MAX
                    } else {
                        old.amount
                    };
                purchases::value(core, target, amount_for(target, amount))
            })
            .sum::<i64>()
        + rebuys
            .iter()
            .map(|&id| purchases::value(core, id, amount_for(id, i16::MAX)))
            .sum::<i64>()
        + session::Session::inventory(&s.equipment)
            .iter()
            .filter(|p| (p.mount_id as i8) < 0)
            .filter(|p| {
                !free
                    .iter()
                    .any(|&(id, _, m)| id == p.part_id && m == p.mount_id)
            })
            .map(|p| purchases::value(core, p.part_id, p.amount))
            .sum::<i64>();
    let afford = projected - old_value <= i64::from(money);
    let last_update = s.equipment.last_update;
    for i in (0..targets.len()).rev() {
        let Some(part) = world.ship_mut(ship) else {
            return;
        };
        let old = &part.equipment.parts[i];
        // Free-amount parts (price 0) reset to the clamp ceiling; a paid part
        // keeps its mounted amount (FedSrv.CPP:12605-12607).
        let refill_free = purchases::part_info(core, old.part_id).is_some_and(|t| t.price == 0);
        let new_amount = if refill_free {
            if let Some(kind) = old.launcher_type {
                kind.capacity(&part.equipment)
            } else if let Some(t) = core.base.parts.get(old.part_id) {
                part.equipment.clamp_part_amount(t, i32::from(i16::MAX))
            } else {
                old.amount
            }
        } else {
            old.amount
        };
        if targets[i] == old.part_id {
            part.equipment.parts[i].amount = new_amount;
            continue;
        }
        let Some(target) = purchases::part_info(core, targets[i]) else {
            part.equipment.parts[i].amount = new_amount;
            continue;
        };
        let mount = old.mount_id;
        let signed = mount as i8 as i32;
        if !crate::sim::equipment::can_mount_part(
            &part.equipment.hull,
            target.part_mask,
            old.equipment,
            signed,
        ) {
            part.equipment.parts[i].amount = new_amount;
            continue; // successor cannot mount here → kept base, amount reset
        }
        let old = &part.equipment.parts[i];
        free.retain(|&(id, _, m)| id != old.part_id || m != old.mount_id);
        let state = if let Some(target) = core.base.parts.get(target.id) {
            let amount = part.equipment.clamp_part_amount(
                target,
                if refill_free {
                    i32::from(i16::MAX)
                } else {
                    i32::from(old.amount)
                },
            );
            replaced_state(target, old, amount, last_update)
        } else {
            // ReplacePartType constructs fresh runtime and keeps only mount
            // and fraction (Ship.cs:4431-4465). It clears FreeSpawn.
            let mut fresh = old.clone();
            let kind = crate::sim::launcher::Type::resolve(core, target.id).unwrap();
            fresh.part_id = target.id;
            fresh.amount = if refill_free {
                kind.capacity(&part.equipment)
            } else {
                new_amount.clamp(0, kind.capacity(&part.equipment))
            };
            fresh.launcher_type = Some(kind);
            fresh.time_loaded = 0.0;
            fresh
        };
        part.equipment.parts[i] = state;
    }
    peers.free.insert(ship, free);
    for id in rebuys {
        let Some(info) = purchases::part_info(core, id) else {
            continue;
        };
        if info.price > 0 && !afford {
            continue;
        }
        let equipment = world.ship_mut(ship).unwrap();
        let Some(kind) = crate::sim::launcher::Type::resolve(core, id) else {
            continue;
        };
        if equipment
            .equipment
            .parts
            .iter()
            .any(|p| p.equipment == kind.equipment() && p.mount_id == 0)
            || !crate::sim::equipment::can_mount_part(
                &equipment.equipment.hull,
                info.part_mask,
                kind.equipment(),
                0,
            )
        {
            continue;
        }
        equipment
            .equipment
            .mount_launcher(core, id, i32::from(i16::MAX), 0, 255);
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
        self.economy_peers();
        let mut site = Site {
            skills: &mut self.skills,
            rescue_scores: &mut self.host,
            geometry: &self.weapon_geometry,
            landing_rng: None,
            jobs: &mut self.jobs,
            jobs_site: economy::JobSite {
                core: &self.core,
                purchase: &self.purchase,
                wallets: &mut self.wallets,
                peers: &mut self.peer_economy,
                actors: &self.actors,
                models: &mut self.static_models,
                visibility: &mut self.visibility,
                economy: &mut self.economy,
                effects: &mut self.effects,
                next_station_wire: &mut self.next_station_wire,
                object_ids: &mut self.object_ids,
            },
            core: &self.core,
            research: &self.research,
            sides: &self.sides,
            civilizations: &self.civilizations,
            purchase: &self.purchase,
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
            let pilot = if self
                .host
                .as_ref()
                .is_some_and(|h| h.peers.iter().any(|p| p.entity == ship))
            {
                self.actors[index].name.clone()
            } else {
                format!("ship{}", self.actors[index].wire_id)
            };

            // Live pilot score credit shares the very same secure callback,
            // before H52 freezes results (Combat.cs:3123-3132;
            // native FedSrv.CPP:13118,13127).
            if let Some(host) = &mut self.host
                && let Some(peer) = host.peers.iter().find(|p| p.entity == ship)
            {
                let score = host.secured.entry(peer.id).or_default();
                if carried == Some(crate::sim::treasure::ARTIFACT_SENTINEL_FLAG) {
                    score.1 += 1;
                } else {
                    score.0 += 1;
                }
            }
            self.actors[index].treasure.flag = None;
            self.record_victory(super::victory::Trigger::Secure {
                flag: carried.unwrap(),
                pilot,
            });
        }
    }
    /// `PerformRelaunch`'s host body for one detected landing
    /// (Server.Docking.cs:1443-1566; FedSrv.CPP:12814-13031): the restock core,
    /// cached bay pose (or native fallback, :12971-12976) and autopilot re-task.
    pub(super) fn relaunch(&mut self, lander: u64, carrier: u64) -> bool {
        let speed = self.core.base.constants.float_constants[4].value();
        let first = self.effects.len();
        let launched = self.with_docking_rng(|world, rng, site| {
            let geometry = site.geometry;
            let bay = world
                .ship(carrier)
                .and_then(|s| geometry.bay(&s.equipment.hull));
            world.relaunch(lander, carrier, bay, speed, rng, site)
        });
        if !launched {
            return false;
        }
        let relaunched = self.effects[first..]
            .iter()
            .any(|e| matches!(e, Effect::Dock(dock::Event::Relaunch { .. })));
        if relaunched {
            self.relaunch_retask(lander, carrier);
        }
        relaunched
    }
    fn relaunch_retask(&mut self, lander: u64, carrier: u64) {
        if let Some(index) = self.actors.iter().position(|a| a.identity == lander) {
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
    }
    pub(super) fn with_docking_rng<R>(
        &mut self,
        action: impl FnOnce(&mut dock::World, &mut NetRandom, &mut Site<'_>) -> R,
    ) -> R {
        self.economy_peers();
        let mut site = Site {
            skills: &mut self.skills,
            rescue_scores: &mut self.host,
            geometry: &self.weapon_geometry,
            landing_rng: None,
            jobs: &mut self.jobs,
            jobs_site: economy::JobSite {
                core: &self.core,
                purchase: &self.purchase,
                wallets: &mut self.wallets,
                peers: &mut self.peer_economy,
                actors: &self.actors,
                models: &mut self.static_models,
                visibility: &mut self.visibility,
                economy: &mut self.economy,
                effects: &mut self.effects,
                next_station_wire: &mut self.next_station_wire,
                object_ids: &mut self.object_ids,
            },
            core: &self.core,
            research: &self.research,
            sides: &self.sides,
            civilizations: &self.civilizations,
            purchase: &self.purchase,
            pairs: &self.allied_pairs,
            base_captures: &mut self.base_captures,
        };
        action(&mut self.ships, &mut self.random, &mut site)
    }
    /// `Sector.ResolveCarrierLandings` (Model/Sector.cs:1847-1923): detection
    /// then the host body per landing, in the sector's own pair order.
    pub(super) fn carrier_landings(&mut self, sector: i16, scratch: &mut dock::Scratch) {
        let first = self.effects.len();
        let random = self.random.clone();
        self.random = self.with_docking(|world, site| {
            site.landing_rng = Some(random);
            scratch.carrier_landings(world, sector, site);
            site.landing_rng.take().expect("carrier RNG returned")
        });
        let landings: Vec<(u64, u64)> = self.effects[first..]
            .iter()
            .filter_map(|e| match e {
                Effect::Dock(dock::Event::Relaunch {
                    lander, carrier, ..
                }) => Some((*lander, *carrier)),
                _ => None,
            })
            .collect();
        for (lander, carrier) in landings {
            self.relaunch_retask(lander, carrier);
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
