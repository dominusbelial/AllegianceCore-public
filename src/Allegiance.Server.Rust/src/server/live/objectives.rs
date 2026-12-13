//! H58 notices at their real pre-update call site. Server.Broadcast.cs:211;
//! Server.LastBase.cs:20-53; native fsmission.cpp:3698-3713,5318-5378.
use super::*;
use crate::rules::{matchplay as m, showcase as o};

pub(super) struct Adapter {
    view: m::Match,
    owner: o::Objectives,
    admitted: Vec<u32>,
}
impl LiveWorld {
    /// Migration has already completed the full retained join before the
    /// later LastBaseObjectives step in this tick (Lobby.cs:1171-1234;
    /// Broadcast.cs:211). A new incarnation must admit those peers now.
    pub fn objectives_joined(&mut self) {
        self.objective_packets(self.stages.last_update);
        if let Some(adapter) = &mut self.state.objectives {
            adapter.admitted = self
                .state
                .peer_economy
                .bindings
                .iter()
                .map(|&(_, peer)| peer)
                .collect();
        }
    }
    pub fn objective_packets(&mut self, now: f64) {
        let mut adapter = self.state.objectives.take().unwrap_or_else(|| Adapter {
            view: m::Match::new(
                self.state
                    .sides
                    .iter()
                    .map(|s| m::Side::new(s.id, ""))
                    .collect(),
                Vec::new(),
                self.stages.sectors.len(),
                Vec::new(),
                Vec::new(),
            ),
            owner: o::Objectives::default(),
            admitted: Vec::new(),
        });
        adapter.view.stage = self.stages.stage;
        adapter.view.stations.clear();
        adapter.owner.geometry.clear();
        for model in &self.state.static_models {
            if model.kind != sight::StaticKind::Station || !model.live {
                continue;
            }
            let Some(station) = self.state.ships.station(model.identity) else {
                continue;
            };
            let name = model.name.clone().unwrap_or_default();
            adapter.view.stations.push(m::Station {
                instance: model.identity,
                id: model.wire_id,
                side: station.side,
                sector: model.sector as usize,
                name,
                sector_name: String::new(),
                flag: station.capabilities & 0x200 != 0,
                restart: station.capabilities & 8 != 0,
                dead: station.dead,
                registered: true,
            });
            adapter.owner.geometry.push(o::Geometry {
                instance: model.identity,
                cluster: model.sector,
                position: model.position.0,
            });
        }
        let connected = |peer| {
            !self.state.peer_economy.parked.contains(&peer)
                && self
                    .state
                    .peer_economy
                    .bindings
                    .iter()
                    .any(|&(_, p)| p == peer)
        };
        adapter.owner.peers.retain(|p| connected(p.connection));
        for &(_, peer) in &self.state.peer_economy.bindings {
            // C# runs LastBase at Broadcast.cs:211 before the pending join
            // commit at :429. The first notice follows the join's full pass.
            if connected(peer)
                && adapter.admitted.contains(&peer)
                && !adapter.owner.peers.iter().any(|p| p.connection == peer)
            {
                adapter.owner.peers.push(o::Peer::new(peer));
            }
        }
        adapter.admitted.clear();
        adapter
            .admitted
            .extend(self.state.peer_economy.bindings.iter().map(|&(_, p)| p));
        // Active research finales remain gated at admission. H58 still owns
        // ordinary peak tracking and the empty initial/clearing notice.
        adapter
            .owner
            .advance(&adapter.view, None, now, |peer, packet| {
                self.state
                    .peer_economy
                    .packets
                    .push((peer, packet.to_vec()));
            });
        self.state.objectives = Some(adapter);
    }
}
