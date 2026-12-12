//! Host command adapters. C# Dispatch.cs:916-958, Docking.cs:2425-2640,
//! Economy.cs:312-407; native FedSrv.CPP:7031-7135,7213-7262.
use super::*;
use crate::{
    rules::{economy as e, production as p},
    wire::{messages_036_069 as a, messages_070_112 as b},
};

impl session::Session {
    pub(super) fn dock_request(
        &mut self,
        world: &mut LiveWorld,
        peer: u32,
        target: i16,
        now: f64,
        tick: u32,
    ) {
        let Some(key) = self.binding(peer) else {
            return;
        };
        let id = key.identity;
        let Some(ship) = world.state.ships.ship(id).filter(|s| s.station.is_some()) else {
            return;
        };
        let ghost = self.flight.actor(peer).is_some_and(|a| a.ghost);
        if target == -1 && !ghost {
            let speed = world.state.core.base.constants.float_constants[4].value();
            world
                .state
                .with_docking_rng(|ships, rng, site| ships.undock(id, None, now, speed, rng, site));
            let cookie = self
                .flight
                .authorized_reposition(id)
                .expect("undock receipt");
            if let Some(host) = &mut world.state.host {
                host.bind(peer, id, cookie);
            }
            let wire = world.state.wire_for_identity(id).unwrap();
            let message = Self::cluster(world, wire, tick, cookie);
            // C# Docking.cs:2489-2495: the same launch packet reaches children.
            let mut recipients = vec![peer];
            recipients.extend(world.state.peer_economy.bindings.iter().filter_map(
                |&(child, p)| {
                    (world
                        .state
                        .ships
                        .ship(child)
                        .is_some_and(|s| s.parent == Some(id))
                        && !world.state.peer_economy.parked.contains(&p))
                    .then_some(p)
                },
            ));
            for recipient in recipients {
                world.state.peer_send(recipient, &message);
            }
            return;
        }
        // Native's relocation branch is restricted to a live, unparented,
        // docked ship. Invalid destinations answer NA without moving it.
        if ship.parent.is_some() || ship.dead() || ship.side.is_none_or(|s| s < 0) {
            return;
        }
        let side = ship.side.unwrap();
        let hull = ship.equipment.hull.hull_id;
        let destination = world.state.static_models.iter().find(|m| {
            m.live
                && m.kind == sight::StaticKind::Station
                && m.wire_id == target
                && sides_friendly(
                    &world.state.sides,
                    &world.state.allied_pairs,
                    Some(side),
                    m.side,
                )
                && m.station_type
                    .and_then(|t| world.state.core.stations.get(t))
                    .is_some_and(|t| t.sabm_capabilities.0 & 8 != 0)
        });
        let Some(destination) = destination else {
            let mut bytes = [0; 7];
            b::TeleportAck {
                station_id: -1,
                b_new_hull: false,
            }
            .encode(&mut bytes)
            .unwrap();
            world.state.peer_send(peer, &bytes);
            return;
        };
        let dest = destination.identity;
        let station = world
            .state
            .core
            .stations
            .get(destination.station_type.unwrap())
            .unwrap();
        let mut techs = world
            .state
            .economy
            .side(side)
            .map_or([0; 50], |s| s.dev_techs);
        for model in world
            .state
            .static_models
            .iter()
            .filter(|s| s.live && s.side == Some(side))
        {
            if let Some(station) = model
                .station_type
                .and_then(|t| world.state.core.stations.get(t))
            {
                for (t, b) in techs.iter_mut().zip(station.ttbm_effects.0) {
                    *t |= b;
                }
            }
        }
        let new_hull = !p::required_techs_buyable(
            &world
                .state
                .core
                .base
                .hulls
                .get(hull)
                .unwrap()
                .ttbm_required
                .0,
            &station.ttbm_local.0,
            &techs,
        );
        let mut bytes = [0; 7];
        b::TeleportAck {
            station_id: target,
            b_new_hull: new_hull,
        }
        .encode(&mut bytes)
        .unwrap();
        world.state.peer_send(peer, &bytes);
        let lifepod = world
            .state
            .civilizations
            .iter()
            .find(|(s, _)| *s == side)
            .and_then(|(_, c)| world.state.core.civilizations.get(*c))
            .and_then(|c| world.state.core.base.hulls.get(c.lifepod))
            .cloned();
        world.state.with_docking_rng(|ships, _, site| {
            if new_hull {
                let children = ships.ship(id).unwrap().children.clone();
                for child in children {
                    ships.leave(child, id, site);
                }
                dock::Site::refund(site, ships, id);
                let ship = ships.ship_mut(id).unwrap();
                ship.clear_loadout();
                if let Some(hull) = &lifepod {
                    ship.change_hull(hull, now);
                }
            }
            ships.place_at_station(id, dest, now, site);
        });
    }
}

impl LiveWorld {
    /// H48 operates on a two-actor transaction projection. Commit wallets and
    /// fan out through the full live registry only after H55 permits the relay.
    /// This also covers NPC recipients and censuses larger than H48's tape.
    pub(super) fn donate_player(
        &mut self,
        peer: u32,
        id: u64,
        request: a::PlayerDonate,
        charge: &mut impl FnMut(u32) -> bool,
    ) {
        let Some(ship) = self.state.ships.ship(id) else {
            return;
        };
        let Some(side) = ship.side else { return };
        let wire = self.state.wire_for_identity(id).unwrap();
        let target = self.state.actor(request.ship_id).and_then(|a| {
            self.state
                .ships
                .ship(a.identity)
                .map(|s| (a.identity, s.side.unwrap_or(-1)))
        });
        // LiveOf resolves active peers only (Server.Lobby.cs:3037-3042;
        // Server.Economy.cs:363,385). NPC/link-dead ships have no active
        // recipient wallet even though FindShipAnySide still resolves them.
        let active_recipient = target.is_some_and(|(id, _)| {
            self.state
                .peer_economy
                .bindings
                .iter()
                .any(|&(ship, peer)| ship == id && !self.state.peer_economy.parked.contains(&peer))
        });
        let engine = &mut self.state.economy;
        engine.clear_messages();
        engine.set_started(self.stages.stage == Stage::Started);
        engine.cfg.player_count = 1;
        engine.cfg.players[0] = e::Player {
            conn: peer,
            ship_id: wire,
            side,
            wallet: self.state.wallets.get(&id).copied().unwrap_or(0),
            donate_to: -1,
        };
        if let Some((target_id, recipient_side)) = target.filter(|(target, _)| *target != id) {
            engine.cfg.players[1] = e::Player {
                conn: u32::MAX,
                ship_id: request.ship_id,
                // This handler uses AllyGroup, exactly H48's native predicate
                // (Server.Economy.cs:426-434), rather than visibility pairs.
                side: recipient_side,
                wallet: if active_recipient {
                    self.state.wallets.get(&target_id).copied().unwrap_or(0)
                } else {
                    0
                },
                donate_to: -1,
            };
            engine.cfg.player_count = 2;
        }
        let outcome = engine.player_donate(0, request.ship_id, request.money_given);
        if outcome == e::PlayerDonateOutcome::OkTransfer && !charge(peer) {
            engine.clear_messages();
            return;
        }
        if outcome == e::PlayerDonateOutcome::OkTransfer {
            self.state.wallets.insert(id, engine.cfg.players[0].wallet);
            if let Some((target, _)) = target.filter(|(t, _)| *t != id)
                && active_recipient
            {
                self.state
                    .wallets
                    .insert(target, engine.cfg.players[1].wallet);
            }
        }
        let message = engine
            .messages()
            .first()
            .map(|m| m.bytes[..m.len - 4].to_vec());
        engine.clear_messages();
        if let Some(message) = message {
            if outcome == e::PlayerDonateOutcome::Echo {
                self.state.peer_send(peer, &message);
            } else {
                if let Some((_, recipient_side)) = target.filter(|(_, s)| *s != side) {
                    self.state.side_send(recipient_side, &message);
                }
                self.state.side_send(side, &message);
            }
        }
    }
}
