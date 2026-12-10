//! The admin spectator override — port of `Server.Spectate.cs` (P612) and
//! its dispatch gate (`Server.Dispatch.cs:2021-2055`). For an ADMIN player
//! (the P602 `adminCheats` allow-list identity plus the P655 bearer/loopback
//! provenance), the client's free camera names the sector it is viewing via
//! `FM_C_VIEW_CLUSTER(104)`; the server records it and the ship broadcast then
//! serves that sector's ships (ignoring side visibility). Non-admins keep
//! native behaviour — a flying ship's request is ignored (native's
//! `GetStation()!=NULL` gate, `FedSrv.CPP:6421`), so there is no information
//! leak for a normal player. Every rule is classified in
//! `docs/parity/rs-h65-admin.csv`.

use std::collections::BTreeMap;

use super::{AdminCheatsConfig, World};
use crate::service::admin::cheats::admin_spectator_allowed;

/// What the dispatch gate decided for one `FM_C_VIEW_CLUSTER` from a flying
/// (or ship-less) peer.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ViewCluster {
    /// The admin spectator now views this sector (recorded).
    Recorded,
    /// The admin spectator cleared the override back to their own sector.
    Cleared,
    /// The peer has no seated ship — ignored.
    NoShip,
    /// A non-admin flying peer — ignored (native gate, no leak).
    NotDockedIgnored,
    /// A docked peer: the map-preview path (`HandleViewCluster`) owns it and
    /// the spectator override is not touched.
    DockedPreview,
}

/// Per-peer override sectors for admin spectators (`_spectateSector`,
/// `Server.Spectate.cs:28-31`).
#[derive(Debug, Default)]
pub struct Spectate {
    sectors: BTreeMap<u32, i16>,
}

impl Spectate {
    /// P655 — spectator eligibility: allow-listed name AND the configured
    /// bearer (or a verified loopback socket when no secret is configured).
    /// Name matching alone never grants visibility to a remote connection.
    pub fn is_spectator_admin(
        &self,
        cfg: Option<&AdminCheatsConfig>,
        peer: &super::Peer,
        authenticated: bool,
    ) -> bool {
        admin_spectator_allowed(cfg, Some(peer.name.as_str()))
            && match cfg
                .and_then(|c| c.secret.as_deref())
                .filter(|s| !s.is_empty())
            {
                Some(_) => authenticated,
                None => peer.loopback,
            }
    }

    /// `RecordSpectateSector` (`Server.Spectate.cs:57-68`): `NA = -1` clears
    /// the override; any other id must be a real sector of the CURRENT
    /// mission (a spoofed request can never target a non-existent cluster).
    pub fn record(
        &mut self,
        from: u32,
        sector_id: i16,
        world: &World<'_>,
        mission: Option<usize>,
    ) -> bool {
        if sector_id == -1 {
            self.sectors.remove(&from);
            return true;
        }
        let Some(mission) = mission else {
            return false;
        };
        if world.sector(mission, sector_id).is_none() {
            return false;
        }
        self.sectors.insert(from, sector_id);
        true
    }

    /// `BroadcastSectorFor` (`Server.Spectate.cs:74-83`): the sector whose
    /// ships this peer's broadcast should serve — the admin spectator's
    /// viewed sector when set and valid, else the peer's own sector. Pure
    /// decision used by the caller's broadcast.
    pub fn broadcast_sector_for(
        &self,
        from: u32,
        own_sector: Option<i16>,
        world: &World<'_>,
        station: Option<i16>,
        mission: Option<usize>,
    ) -> Option<i16> {
        let Some(&sid) = self.sectors.get(&from) else {
            return own_sector;
        };
        let mission = mission?;
        let _ = world;
        if world.local_training && station.is_none() {
            return own_sector;
        }
        if world.sector(mission, sid).is_none() {
            return own_sector;
        }
        Some(sid)
    }

    /// Whether the peer currently has an override (the fire-audience gate,
    /// `Server.FireAudience.cs:215`).
    pub fn has_override(&self, from: u32) -> bool {
        self.sectors.contains_key(&from)
    }

    /// The override map (driver observability; the C# `_spectateSector`).
    pub fn sectors(&self) -> &BTreeMap<u32, i16> {
        &self.sectors
    }

    /// The dispatch gate for one `FM_C_VIEW_CLUSTER` (`Server.Dispatch.cs:2029-2055`).
    pub fn view_cluster(
        &mut self,
        from: u32,
        sector_id: i16,
        world: &World<'_>,
        peer: Option<&super::Peer>,
        is_spectator: bool,
    ) -> ViewCluster {
        let Some(peer) = peer else {
            return ViewCluster::NoShip;
        };
        if peer.station_id.is_some() {
            return ViewCluster::DockedPreview;
        }
        // A FLYING peer: only an ADMIN spectator's free camera is recorded.
        if is_spectator {
            if self.record(from, sector_id, world, peer.mission) {
                if sector_id == -1 {
                    ViewCluster::Cleared
                } else {
                    ViewCluster::Recorded
                }
            } else if sector_id == -1 {
                ViewCluster::Cleared
            } else {
                ViewCluster::NotDockedIgnored
            }
        } else {
            ViewCluster::NotDockedIgnored
        }
    }
}
