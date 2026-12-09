//! H56B authenticated routing, not purchase rules. Native FedSrv.CPP:6153-6172,
//! 6296-6330,6459-6501; C# Server.Dispatch.cs:963-985,2118-2143,2170-2195 and
//! Server.ShipCommands.cs:398-467,637-724,2777-2861 (buy has no stage gate).
use super::*;
use crate::rules::production::{self as rules, BuyOutcome, DropOutcome, SwapOutcome};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Result {
    Buy(BuyOutcome),
    Swap(SwapOutcome),
    Drop(DropOutcome),
    NoPlayer,
}
impl Result {
    pub fn name(self) -> &'static str {
        match self {
            Self::Buy(BuyOutcome::Ack) => "ack",
            Self::Buy(BuyOutcome::Refuse) => "refuse",
            Self::Buy(BuyOutcome::NoAck) => "noack",
            Self::Swap(SwapOutcome::Swapped) => "swapped",
            Self::Swap(SwapOutcome::Noop) | Self::Drop(DropOutcome::Noop) => "noop",
            Self::Swap(SwapOutcome::RefusedStage) | Self::Drop(DropOutcome::RefusedStage) => {
                "stage"
            }
            Self::Drop(DropOutcome::BadReq) => "badreq",
            Self::Drop(DropOutcome::Dropped) => "dropped",
            Self::NoPlayer => "no-player",
        }
    }
    fn changed(self) -> bool {
        matches!(
            self,
            Self::Buy(BuyOutcome::Ack)
                | Self::Swap(SwapOutcome::Swapped)
                | Self::Drop(DropOutcome::Dropped)
        )
    }
}

impl FlightSession {
    /// The sole production routing boundary. Decode precedes this call; identity
    /// comes from the peer, never the request's shipID. The Site exposes H49's
    /// existing state so this layer can consume typed outcomes and ordered bytes.
    pub fn route_to_rules_production(
        &mut self,
        peer: u32,
        ship: u64,
        request: ProductionRequest<'_>,
        world: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let Some(i) = self
            .peer_index(peer)
            .filter(|&i| self.actors[i].ship == ship)
        else {
            return Outcome::NoShip;
        };
        let Some(s) = world.ship(ship) else {
            return Outcome::NoShip;
        };
        let buy = matches!(request, ProductionRequest::Buy(_));
        if s.mission.is_none() {
            return Outcome::NotStarted;
        }
        if !buy {
            if !world.started {
                return Outcome::NotStarted;
            }
            if !s.flying() || s.side.is_none_or(|side| side < 0) {
                return Outcome::NotFlying;
            }
            if s.parent.is_some() {
                self.trap(
                    i,
                    Trap::boot(
                        "pfsPlayer->GetIGCShip()->GetParentShip() == NULL",
                        if matches!(request, ProductionRequest::Swap(_)) {
                            "FedSrv.CPP:6464"
                        } else {
                            "FedSrv.CPP:6301"
                        },
                    ),
                    site,
                );
                return Outcome::Boarded;
            }
            // C# P1022 charges even an empty-source or same-mount swap.
            if matches!(request, ProductionRequest::Swap(_)) && !site.charge_relay(peer) {
                return Outcome::Refused;
            }
        }
        // P441/P799 refusal is an ACK, not a silent dispatcher return. Resolve
        // unknown hull first inside H49, including when these preconditions fail.
        let refuse_buy = buy
            && (s.station.is_none()
                || s.dead()
                || self.actors[i].ghost
                || s.parent.is_some()
                || s.side.is_none_or(|side| side < 0)
                || !world.stations.iter().any(|st| {
                    Some(st.id) == s.station
                        && st.mission == s.mission.unwrap()
                        && Some(st.side) == s.side
                }));
        let sector = s.sector;
        let mission = s.mission;
        let wire_id = self.actors[i].wire_id;
        // H49 emits at most MONEY_CHANGE + ACK to its bounded player registry.
        // Copy into stack storage to release the Site borrow before callbacks.
        let mut packets = [None; rules::MAX_PLAYERS + 1];
        let mut dropped = None;
        let mut funds_refused = false;
        let result;
        {
            let owner = site.route_to_production(peer, ship, request.clone());
            let Some(from) = (0..owner.cfg.player_count).find(|&p| {
                owner.cfg.players[p].conn == peer && owner.cfg.players[p].ship_id == wire_id
            }) else {
                site.production_outcome(ship, Result::NoPlayer);
                return Outcome::Refused;
            };
            let first = owner.messages().len();
            owner.set_started(world.started);
            result = match request {
                ProductionRequest::Buy(u) => {
                    let mut parts = [(0i16, 0i16, 0u8); rules::MAX_LOADOUT_PARTS];
                    let mut count = 0;
                    let too_many = u.parts().count() > rules::MAX_LOADOUT_PARTS;
                    for p in u.parts().take(rules::MAX_LOADOUT_PARTS) {
                        parts[count] = (p.part_id, p.amount, p.mount_id);
                        count += 1;
                    }
                    let station = owner.cfg.players[from].dock_station_type;
                    if refuse_buy || too_many {
                        owner.cfg.players[from].dock_station_type = rules::NA;
                    }
                    let result = owner.buy_loadout(from, u.hull_id(), u.launch(), &parts[..count]);
                    owner.cfg.players[from].dock_station_type = station;
                    funds_refused = result == BuyOutcome::Refuse
                        && !refuse_buy
                        && buy_preconditions_passed(owner, from, &u);
                    Result::Buy(result)
                }
                ProductionRequest::Swap(u) => {
                    Result::Swap(owner.swap_part(from, u.et_old, u.mount_old, u.mount_new))
                }
                ProductionRequest::Drop(u) => {
                    let mount = u.mount as i8;
                    let player = &owner.cfg.players[from];
                    let slot = if (-5..0).contains(&mount) {
                        player.cargo[(-mount - 1) as usize]
                    } else {
                        player.parts[..player.part_count]
                            .iter()
                            .find(|p| {
                                p.mount == u.mount
                                    && owner.cfg.core.part(p.part_id).is_some_and(|t| t.et == u.et)
                            })
                            .copied()
                    };
                    let result = owner.drop_part(from, u.et, mount);
                    if result == DropOutcome::Dropped {
                        dropped = slot.and_then(|mut slot| {
                            // H47 owns native :4380-4396 amount normalization.
                            use crate::sim::treasure::DropAmount;
                            let kind = match owner.cfg.core.part(slot.part_id) {
                                Some(t) if t.is_pack => DropAmount::Pack(slot.amount),
                                Some(t) if t.et == 2 => DropAmount::Magazine(slot.amount),
                                Some(t) if t.et == 3 => DropAmount::Dispenser(slot.amount),
                                _ => DropAmount::Other,
                            };
                            slot.amount = kind.resolve()?;
                            Some(slot)
                        });
                    }
                    Result::Drop(result)
                }
            };
            let messages = &owner.messages()[first..];
            assert!(messages.len() <= packets.len(), "bounded H49 reply fanout");
            for (dst, msg) in packets.iter_mut().zip(messages) {
                *dst = Some(*msg);
            }
        }
        // H49 has mutated its owner before any send. Project the same accepted
        // inventory into H40/H43 before synchronous publication callbacks.
        if result.changed() {
            site.inventory_changed(world, ship);
        }
        for msg in packets.iter().flatten() {
            let recipient = self
                .peer_index(msg.conn)
                .and_then(|i| world.ship(self.actors[i].ship));
            let eligible =
                recipient.is_some_and(|r| r.mission == mission && (buy || (r.sector == sector)));
            if eligible {
                site.send(msg.conn, &msg.bytes[..msg.len]);
            }
        }
        // C# P441: refusal ACK precedes the log-only native funds trap. The
        // outcome plus the public preconditions identify it; pricing stays H49.
        if funds_refused {
            self.trap(
                i,
                Trap::boot("pfsPlayer->GetMoney() >= cost", "FedSrv.CPP:6198"),
                site,
            );
        }
        // Native :6311-6327: echo first, then hand treasure creation to H47.
        if let Some(slot) = dropped {
            site.decline_treasure(world, ship, slot.part_id, slot.amount, self.now);
        }
        site.production_outcome(ship, result);
        Outcome::RoutedToProduction
    }
}

/// Classify the H49 refusal for the C# diagnostic only. No prices, projections,
/// successor resolution or loadout mutations are duplicated. Once these public
/// preconditions and the requested-hull gate pass, H49's only refusal is funds
/// (Server.ShipCommands.cs:2846-2904,3026-3032).
fn buy_preconditions_passed(
    owner: &rules::Production,
    from: usize,
    u: &a::BuyLoadoutRequest<'_>,
) -> bool {
    let p = &owner.cfg.players[from];
    let Some(si) = owner.side_index(p.side) else {
        return false;
    };
    let Some(station) = owner.cfg.core.station(p.dock_station_type) else {
        return false;
    };
    let Some(hull) = owner.cfg.core.hull(u.hull_id()) else {
        return false;
    };
    if u.parts().any(|p| p.amount < 0) || u.parts().count() > rules::MAX_LOADOUT_PARTS {
        return false;
    }
    if hull.id == p.hull_id {
        return true;
    }
    let mut techs = owner.cfg.sides[si].building_techs;
    for (t, d) in techs.iter_mut().zip(owner.side_dev_techs(p.side).unwrap()) {
        *t |= d;
    }
    (hull.group_id >= 0 || hull.lifepod)
        && rules::required_techs_buyable(&hull.ttbm_required, &station.ttbm_local, &techs)
}
