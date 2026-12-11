//! H56 host facts over the canonical graph. Server.ShipCommands.cs:24-69 and
//! Server.Docking.cs:2297-2325; native FedSrv.CPP:6420-6457. The H56 owner
//! retains request validation, reply construction and docking/sector gates.
use super::*;
use crate::session::flight;

pub(super) struct ViewFacts<'a> {
    pub statics: &'a [sight::StaticModel],
    pub mines: &'a [mines::Mine],
    pub armament: &'a [launchers::Model],
    pub treasures: &'a treasure::Treasures,
    pub visibility: &'a [SideVisibility],
    pub sectors: &'a [stages::Sector],
}
impl ViewFacts<'_> {
    pub fn object(
        &self,
        actors: &[Actor],
        world: &dock::World,
        kind: i16,
        wire: i16,
    ) -> Option<(Vector, i16, usize)> {
        if kind == 0 {
            let actor = actors.iter().find(|a| a.wire_id == wire)?;
            let ship = world.ship(actor.identity)?;
            return Some((ship.position, ship.sector?, actor.visibility));
        }
        if matches!(kind, 1 | 5 | 7) {
            let model = self.statics.iter().find(|s| {
                s.live
                    && s.wire_id == wire
                    && match s.kind {
                        sight::StaticKind::Station => kind == 1,
                        sight::StaticKind::Rock => kind == 5,
                        sight::StaticKind::Warp => kind == 7,
                    }
            })?;
            return Some((model.position, model.sector, model.visibility));
        }
        if kind == 3
            && let Some(mine) = self.mines.iter().find(|m| m.wire == wire && m.value.live)
        {
            return Some((mine.value.position, mine.value.sector, mine.visibility));
        }
        if kind == 8 {
            for (si, sector) in self.treasures.mission.sectors.iter().enumerate() {
                if let Some((ti, treasure)) = sector
                    .treasures
                    .iter()
                    .enumerate()
                    .find(|(_, t)| t.alive && t.data.object_id == wire)
                {
                    return Some((
                        treasure.position,
                        treasure.data.cluster_id,
                        self.treasures.visibility[si][ti],
                    ));
                }
            }
            return None;
        }
        let model = self.armament.iter().find(|m| {
            m.wire == wire
                && m.value.live()
                && match m.value {
                    crate::sim::expendable::Body::Missile(_) => kind == 2,
                    crate::sim::expendable::Body::Probe(_) => kind == 4,
                    crate::sim::expendable::Body::Chaff(_) => kind == 10,
                    crate::sim::expendable::Body::Mine(_) => kind == 3,
                }
        })?;
        Some((model.position(), model.sector, model.visibility))
    }
    pub fn target(
        &self,
        actors: &[Actor],
        world: &dock::World,
        viewer: u64,
        kind: i16,
        wire: i16,
    ) -> Option<flight::ViewTarget> {
        let side = world.ship(viewer)?.side?;
        let (position, sector, visibility) = self.object(actors, world, kind, wire)?;
        Some(flight::ViewTarget {
            position,
            sector,
            seen: self.visibility[visibility].seen_by_side(side),
        })
    }
}
impl LiveWorld {
    /// The C# resolver initializes only the target sector's missing visibility
    /// state before testing SeenBySide, rather than fabricating a same-side fact.
    pub(super) fn prepare_view(
        &mut self,
        viewer: u64,
        request: crate::wire::messages_070_112::ViewClusterRequest,
    ) {
        let Some(ship) = self.state.ships.ship(viewer) else {
            return;
        };
        if ship.station.is_none()
            || ship.mission.is_none()
            || request.cluster_id == -1
            || !self
                .stages
                .sectors
                .iter()
                .any(|s| s.id == request.cluster_id)
        {
            return;
        }
        let Some(side) = ship.side else {
            return;
        };
        let facts = ViewFacts {
            statics: &self.state.static_models,
            mines: &self.state.mines,
            armament: &self.state.armament,
            treasures: &self.state.treasures,
            visibility: &self.state.visibility,
            sectors: &self.stages.sectors,
        };
        let Some((_, sector, visibility)) = facts.object(
            &self.state.actors,
            &self.state.ships,
            request.ot_target,
            request.oid_target,
        ) else {
            return;
        };
        if !self.state.visibility[visibility].has_state(side)
            && let Some(si) = self.stages.sectors.iter().position(|s| s.id == sector)
        {
            self.state.resolve_visibility(sector, &mut self.sight[si]);
            self.state.treasure_visibility();
        }
    }
}
