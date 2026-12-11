//! Session wallets and H47 award delivery. Server.Docking.cs:1185-1250;
//! native FedSrv.CPP:13589-13641. References use mission identities, so a
//! departed donation target cannot silently become a recycled wire ship.
use super::*;
use crate::{rules::economy as e, sim::treasure as t, wire::frame};

#[derive(Default)]
pub struct Peers {
    pub bindings: Vec<(u64, u32)>,
    pub wires: BTreeMap<u64, i16>,
    pub parked: std::collections::BTreeSet<u32>,
    pub donate: BTreeMap<u64, (u64, i16)>,
    pub packets: Vec<(u32, Vec<u8>)>,
    pub desired: BTreeMap<u64, Vec<(i16, i16, u8)>>,
    pub free: BTreeMap<u64, Vec<(i16, i16, u8)>>,
    pub wide_players: Vec<e::Player>,
    active_slots: Vec<Option<u32>>,
    free_slots: Vec<usize>,
}
impl Peers {
    fn order(&mut self) {
        self.bindings.sort_by_key(|&(_, peer)| {
            self.active_slots
                .iter()
                .position(|&p| p == Some(peer))
                .unwrap_or(usize::MAX)
        });
    }
    pub(super) fn joined(&mut self, peer: u32) {
        if let Some(slot) = self.free_slots.pop() {
            self.active_slots[slot] = Some(peer);
        } else {
            self.active_slots.push(Some(peer));
        }
        self.order();
    }
    pub(super) fn departed(&mut self, peer: u32) {
        if let Some(slot) = self.active_slots.iter().position(|&p| p == Some(peer)) {
            self.active_slots[slot] = None;
            self.free_slots.push(slot);
        }
        self.parked.remove(&peer);
    }
    /// C# Dictionary reuses the last removed entry first. Wallet identity
    /// survives parking, while the active audience retains that slot order.
    pub fn connection(&mut self, peer: u32, active: bool) {
        if active {
            if self.parked.remove(&peer) {
                self.joined(peer);
            }
        } else if self.parked.insert(peer) {
            if let Some(slot) = self.active_slots.iter().position(|&p| p == Some(peer)) {
                self.active_slots[slot] = None;
                self.free_slots.push(slot);
            }
            self.order();
        }
    }
}
impl State {
    pub(super) fn peer_send(&mut self, peer: u32, message: &[u8]) {
        let mut packet = vec![0; message.len() + 4];
        frame::pack_into(&[message], &mut packet).expect("host economy message");
        self.peer_economy.packets.push((peer, packet));
    }
    pub(super) fn side_send(&mut self, side: i16, message: &[u8]) {
        let recipients: Vec<_> = self
            .peer_economy
            .bindings
            .iter()
            .filter_map(|&(id, p)| {
                if self.peer_economy.parked.contains(&p) {
                    return None;
                }
                (self
                    .ships
                    .ship(id)
                    .and_then(|s| s.side)
                    .or_else(|| self.retired_sources.get(&id).and_then(|s| s.dealer.side))
                    == Some(side))
                .then_some(p)
            })
            .collect();
        for peer in recipients {
            self.peer_send(peer, message);
        }
    }
    pub(super) fn mission_send(&mut self, message: &[u8]) {
        let recipients: Vec<_> = self
            .peer_economy
            .bindings
            .iter()
            .filter(|(_, p)| !self.peer_economy.parked.contains(p))
            .map(|&(_, p)| p)
            .collect();
        for peer in recipients {
            self.peer_send(peer, message);
        }
    }
    pub(super) fn money_notice(&mut self, side: i16, wire: i16, delta: i32) {
        let mut message = [0; 12];
        crate::wire::messages_036_069::MoneyChange {
            d_money: delta,
            sid_to: wire,
            sid_from: -1,
        }
        .encode(&mut message)
        .expect("MONEY_CHANGE");
        self.side_send(side, &message);
    }
    pub(super) fn acquire(&mut self, ship: u64, code: u8, id: i16, amount: i16) {
        let Some(peer) = self
            .peer_economy
            .bindings
            .iter()
            .find(|&&(s, _)| s == ship)
            .map(|&(_, p)| p)
            .filter(|p| !self.peer_economy.parked.contains(p))
        else {
            return;
        };
        let mut message = [0; 10];
        crate::wire::messages_113_166::AcquireTreasure {
            treasure_code: code,
            treasure_id: id,
            amount,
        }
        .encode(&mut message)
        .expect("ACQUIRE_TREASURE");
        self.peer_send(peer, &message);
    }
    /// Refresh H48 immediately before an economy callback. H48 owns the
    /// integer share, remainder, clamps and PAYDAY packet order.
    pub(super) fn economy_peers(&mut self) {
        self.economy.clear_messages();
        self.economy.cfg.player_count = 0;
        self.peer_economy.wide_players.clear();
        let missing = (i16::MIN..=i16::MAX)
            .find(|wire| *wire != -1 && !self.peer_economy.wires.values().any(|w| w == wire))
            .expect("bounded peer registry leaves a missing target sentinel");
        for &(id, peer) in &self.peer_economy.bindings {
            if self.peer_economy.parked.contains(&peer) {
                continue;
            }
            let side = self
                .ships
                .ship(id)
                .map(|s| s.side)
                .or_else(|| self.retired_sources.get(&id).map(|s| s.dealer.side));
            let Some(side) = side else {
                continue;
            };
            self.peer_economy.wide_players.push(e::Player {
                conn: peer,
                ship_id: self.peer_economy.wires[&id],
                side: side.unwrap_or(-1),
                wallet: self.wallets.get(&id).copied().unwrap_or(0),
                donate_to: self
                    .peer_economy
                    .donate
                    .get(&id)
                    .map_or(-1, |&(target, wire)| {
                        if self
                            .peer_economy
                            .bindings
                            .iter()
                            .any(|&(s, p)| s == target && !self.peer_economy.parked.contains(&p))
                        {
                            wire
                        } else {
                            missing
                        }
                    }),
            });
        }
        if self.peer_economy.wide_players.len() <= e::MAX_PLAYERS {
            let n = self.peer_economy.wide_players.len();
            self.economy.cfg.players[..n].copy_from_slice(&self.peer_economy.wide_players);
            self.economy.cfg.player_count = n;
        }
    }
    pub(super) fn economy_commit(&mut self) {
        for player in &self.economy.cfg.players[..self.economy.cfg.player_count] {
            if let Some(&(id, _)) = self
                .peer_economy
                .bindings
                .iter()
                .find(|&&(_, p)| p == player.conn)
            {
                self.wallets.insert(id, player.wallet);
            }
        }
        self.peer_economy.packets.extend(
            self.economy
                .messages()
                .iter()
                .map(|m| (m.conn, m.bytes[..m.len].to_vec())),
        );
        self.economy.clear_messages();
    }
    pub(super) fn award_cash(&mut self, ship: u64, amount: i16) {
        let Some(side) = self.ships.ship(ship).and_then(|s| s.side) else {
            return;
        };
        if self
            .peer_economy
            .bindings
            .iter()
            .any(|&(s, p)| s == ship && !self.peer_economy.parked.contains(&p))
        {
            let (target, wire) = self
                .peer_economy
                .donate
                .get(&ship)
                .copied()
                .unwrap_or((ship, self.wire_for_identity(ship).expect("picker wire")));
            let receiver = if self
                .peer_economy
                .bindings
                .iter()
                .any(|&(s, p)| s == target && !self.peer_economy.parked.contains(&p))
            {
                target
            } else {
                ship
            };
            let old = self.wallets.get(&receiver).copied().unwrap_or(0);
            self.wallets.insert(receiver, t::credit_wallet(old, amount));
            self.money_notice(side, wire, i32::from(amount));
        } else {
            self.economy_peers();
            self.economy.give_side_money(side, i64::from(amount));
            wide_payout(
                &mut self.economy,
                &mut self.peer_economy,
                &mut self.wallets,
                side,
            );
            self.economy_commit();
        }
    }
}
/// H48's tape admits 64 players; native DoPayday has no such bound. Supply
/// the live census/share (Server.Economy.cs:1269-1308; fsmission.cpp:2298-2309)
/// to one-source scratch views. H48's unchanged payout still owns the wire
/// cast, donation lookup, wallet clamps and PAYDAY. A donation target lives
/// on a non-source side in scratch so it does not change the census.
pub(super) fn wide_payout(
    economy: &mut e::Economy,
    peers: &mut Peers,
    wallets: &mut BTreeMap<u64, i32>,
    side: i16,
) {
    if peers.wide_players.len() <= e::MAX_PLAYERS {
        return;
    }
    let count = peers.wide_players.iter().filter(|p| p.side == side).count();
    if count == 0 {
        return;
    }
    let balance = economy.side(side).unwrap().money;
    let share = balance / count as i64;
    if share <= 0 {
        return;
    }
    let sources: Vec<_> = peers
        .wide_players
        .iter()
        .filter(|p| p.side == side)
        .copied()
        .collect();
    for mut source in sources {
        let identity = peers
            .bindings
            .iter()
            .find(|&&(_, p)| p == source.conn)
            .unwrap()
            .0;
        source.wallet = wallets.get(&identity).copied().unwrap_or(0);
        economy.cfg.players[0] = source;
        economy.cfg.player_count = 1;
        if source.donate_to != -1
            && source.donate_to != source.ship_id
            && let Some(mut receiver) = peers
                .wide_players
                .iter()
                .find(|p| p.ship_id == source.donate_to)
                .copied()
        {
            let id = peers
                .bindings
                .iter()
                .find(|&&(_, p)| p == receiver.conn)
                .unwrap()
                .0;
            receiver.wallet = wallets.get(&id).copied().unwrap_or(0);
            receiver.side = i16::MIN;
            economy.cfg.players[1] = receiver;
            economy.cfg.player_count = 2;
        }
        economy.side_mut(side).unwrap().money = share;
        economy.payout(side);
        for player in &economy.cfg.players[..economy.cfg.player_count] {
            let id = peers
                .bindings
                .iter()
                .find(|&&(_, p)| p == player.conn)
                .unwrap()
                .0;
            wallets.insert(id, player.wallet);
        }
    }
    economy.side_mut(side).unwrap().money = balance - share * count as i64;
    economy.cfg.player_count = 0;
}
impl LiveWorld {
    /// Fixture/host setup of the same reference PlayerWallet stores. Network
    /// AUTODONATE admission remains H48, rather than trusting a wire identity.
    pub fn set_auto_donate(&mut self, donor: i16, target: Option<i16>) -> bool {
        let Some(donor) = self.state.actor(donor).map(|a| a.identity) else {
            return false;
        };
        if let Some(wire) = target {
            let Some(target) = self.state.actor(wire).map(|a| a.identity) else {
                return false;
            };
            self.state.peer_economy.donate.insert(donor, (target, wire));
        } else {
            self.state.peer_economy.donate.remove(&donor);
        }
        true
    }
}
