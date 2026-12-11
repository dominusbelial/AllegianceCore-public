//! H54 membership/ownership decisions are projected into the live H43 graph.
//! C# Dispatch.cs:1063-1191, Lobby.cs:2407-2501; native
//! fsmission.cpp:4454-4524,4575-4774,584-613. H54 alone decides permissions.
use super::*;
use crate::session::{
    join::{
        Packet,
        engine::{JoinSession, SeatView},
    },
    team::{self, TeamSession},
};
#[derive(Default)]
pub struct Teams {
    owner: Option<TeamSession>,
}
fn seat(view: &SeatView) -> team::TeamSeat {
    team::TeamSeat {
        peer: view.peer,
        name: view.name.clone(),
        ship_id: view.ship_id,
        side_id: view.side_id,
        sector_id: view.sector_id,
        station_id: view.station_id,
        hull_id: view.hull_id,
        money: view.money,
        score: view.score,
        position_bits: view.position_bits,
        wing_id: view.wing_id,
        ready: false,
    }
}
impl Teams {
    pub fn synchronize(
        &mut self,
        join: &mut JoinSession,
        live: &mut LiveWorld,
        session: &super::session::Session,
    ) {
        let input = join.snapshot();
        let Some(owner) = &mut self.owner else {
            live.state.owner_side = input.mission_owner_side;
            return;
        };
        if let Some(stage) = owner.live_stage_mut() {
            *stage = input.stage;
        }
        let mut added = Vec::new();
        if let Some(slots) = owner.live_seat_slots_mut() {
            for view in &input.seats {
                if let Some(entry) = slots.iter_mut().flatten().find(|s| s.peer == view.peer) {
                    // The kernel owns side/ready, while H43/H51 own the physical
                    // entity, wallet and scores. Never replay admission here.
                    entry.sector_id = view.sector_id;
                    entry.station_id = view.station_id;
                    entry.hull_id = view.hull_id;
                    entry.money = view.money;
                    entry.score = view.score;
                    entry.position_bits = view.position_bits;
                    entry.wing_id = view.wing_id;
                } else {
                    let entry = Some(seat(view));
                    if let Some(slot) = slots.iter_mut().find(|s| s.is_none()) {
                        *slot = entry;
                    } else {
                        slots.push(entry);
                    }
                    added.push(view.side_id);
                }
            }
        }
        for (side, leader) in owner.live_side_leaders_mut() {
            if leader.is_none() && added.contains(&side) {
                *leader = input
                    .sides
                    .iter()
                    .find(|s| s.id == side)
                    .and_then(|s| s.leader_ship_id);
            }
        }
        Self::project(owner, join, live, session);
    }
    fn project(
        owner: &TeamSession,
        join: &mut JoinSession,
        live: &mut LiveWorld,
        session: &super::session::Session,
    ) {
        let snapshot = owner.snapshot();
        live.state.owner_side = snapshot.mission_owner_side;
        for row in snapshot.seats {
            if let Some(view) = join.seat_view_mut(row.peer) {
                view.side_id = row.side_id;
                if let Some(key) = session
                    .binding(row.peer)
                    .filter(|key| key.world == live.state.key)
                {
                    if let Some(ship) = live.state.ships.ship_mut(key.identity) {
                        ship.side = Some(row.side_id);
                    } else if let Some(source) = live.state.retired_sources.get_mut(&key.identity) {
                        source.dealer.side = Some(row.side_id);
                    }
                }
            }
        }
        let (leaders, owner_side) = join.ownership_projection_mut();
        leaders.clear();
        leaders.extend(
            snapshot
                .sides
                .into_iter()
                .filter_map(|s| s.leader_ship_id.map(|id| (s.id, id))),
        );
        *owner_side = snapshot.mission_owner_side;
    }
    #[allow(clippy::too_many_arguments)]
    pub fn message(
        &mut self,
        join: &mut JoinSession,
        live: &mut LiveWorld,
        peer: u32,
        bytes: &[u8],
        bot_authenticated: bool,
        session: &mut super::session::Session,
        tick: u32,
    ) -> Vec<Packet> {
        if self.owner.is_none() {
            let cfg = join.config();
            let mut owner = TeamSession::new(
                join.clone(),
                live.state
                    .core
                    .civilizations
                    .rows()
                    .iter()
                    .map(|c| c.civilization_id)
                    .collect(),
                cfg.missions.first().map_or(100, |m| m.max_players_per_team),
                cfg.missions.first().is_some_and(|m| m.allow_defections),
                false,
            );
            owner.ensure_adopted();
            self.owner = Some(owner);
        }
        self.synchronize(join, live, session);
        let owner = self.owner.as_mut().unwrap();
        if bot_authenticated {
            owner.authorize_bot(peer);
        }
        let before = owner.snapshot();
        let mut packets = match crate::wire::frame::Header::read(bytes).map(|h| h.fmid) {
            Some(39) => crate::wire::messages_036_069::PositionReq::decode(bytes)
                .map_or_else(|_| Vec::new(), |u| owner.position(peer, u.body.side_id)),
            Some(41) => crate::wire::messages_036_069::PositionAck::decode(bytes).map_or_else(
                |_| Vec::new(),
                |u| owner.position_ack(peer, u.ship_id, u.side_id, u.f_accepted),
            ),
            Some(52) => crate::wire::messages_036_069::AutoAccept::decode(bytes).map_or_else(
                |_| Vec::new(),
                |u| {
                    if owner
                        .snapshot()
                        .seats
                        .iter()
                        .any(|s| s.peer == peer && s.side_id == u.side_id)
                    {
                        owner.auto_accept(peer, u.f_auto_accept)
                    } else {
                        Vec::new()
                    }
                },
            ),
            Some(123) => crate::wire::messages_113_166::SetMissionOwner::decode(bytes)
                .map_or_else(|_| Vec::new(), |u| owner.set_mission_owner(peer, u.side_id)),
            _ => Vec::new(),
        };
        let after = owner.snapshot();
        if matches!(before.stage, 1 | 2) {
            for row in &after.seats {
                if let Some(old) = before.seats.iter().find(|s| s.peer == row.peer)
                    && old.side_id != row.side_id
                    && let Some(key) = session.binding(row.peer)
                    && key.world == live.state.key
                    && live.state.ships.ship(key.identity).is_some()
                {
                    live.side_change(
                        key.identity,
                        old.side_id,
                        row.side_id,
                        &after,
                        join,
                        session,
                        tick,
                        &mut packets,
                    );
                }
            }
        }
        Self::project(owner, join, live, session);
        packets
    }
    pub fn departed(&mut self, peer: u32, requested: bool) -> Option<Vec<Packet>> {
        self.owner.as_mut().map(|owner| {
            if requested {
                owner.leave(peer)
            } else {
                owner.disconnect(peer)
            }
        })
    }
}
