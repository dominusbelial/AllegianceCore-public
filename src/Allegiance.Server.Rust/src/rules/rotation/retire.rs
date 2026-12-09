//! P884b/P991/P983 — per-world retirement at the rotation boundary.
//!
//! `Server.WorldRetirement.cs` (`RetirePerWorldShipState`) drops every server
//! latch that holds a ship id of the retired world, keeping only ids that are
//! still live in another mission or on a seated peer's current ship (the
//! complement rule). Native has no such sweep because it resets the SAME
//! `CfsMission` and every ship object dies with it
//! (`FedSrv/fsmission.cpp:3490-3527`, `Igc/missionigc.cpp:3804-3828`); the port
//! assembles a fresh world, so the retired ids would otherwise survive.
//!
//! The rule is applied here to the rotation plane's own latch catalog, which is
//! plain data (recipient, subject) so the differential can compare the exact
//! surviving key sets — not just counts.

/// The rotation plane's synthetic latch catalog: the same key shapes the C#
/// rotation sweeps.
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Latches {
    /// `_teammateExportSent` / `_playerInfoSent`: (recipient, subject ship).
    pub teammate_export: Vec<(u32, i16)>,
    pub player_info: Vec<(u32, i16)>,
    /// `_shipDetected` / `_teammateLoadoutCache`: subject ship.
    pub detected: Vec<i16>,
    pub loadout: Vec<i16>,
    /// `_crossSideShipStatusSeen`: (side, subject ship).
    pub cross_status: Vec<(i16, i16)>,
}

/// The input the retirement rule reads from the game-over record.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct Retirement {
    /// Ids still reachable out of this world: ships of other missions plus the
    /// seated peers' current ships (`keep` in `RetirePerWorldShipState`).
    pub keep: Vec<i16>,
    /// The retired world's ship ids (every ship of the finished mission).
    pub retired: Vec<i16>,
    /// The recipients that are migrating (`MigrantConns`) — their per-recipient
    /// latches are retired world state too.
    pub migrant_conns: Vec<u32>,
    pub latches: Latches,
}

impl Retirement {
    /// Both sweeps in the C# order: the P884b ship-keyed caches at the rotation
    /// and the P807 migration sweep (recipient / retired subject) during the
    /// first migration batch.
    pub fn apply(&self) -> Latches {
        let mut out = self.apply_ship_caches();
        let swept = Retirement {
            keep: self.keep.clone(),
            retired: self.retired.clone(),
            migrant_conns: self.migrant_conns.clone(),
            latches: out,
        };
        out = swept.apply_migration_sweep();
        out
    }

    /// `RetirePerWorldShipState`'s ship-keyed caches (`_shipDetected`,
    /// `_teammateLoadoutCache`, `_crossSideShipStatusSeen`): every entry whose
    /// subject is not a ship still live elsewhere is retired world state.
    pub fn apply_ship_caches(&self) -> Latches {
        let not_kept = |ship: i16| !self.keep.contains(&ship);
        let mut out = self.latches.clone();
        out.detected.retain(|ship| !not_kept(*ship));
        out.loadout.retain(|ship| !not_kept(*ship));
        out.cross_status.retain(|(_, ship)| !not_kept(*ship));
        out
    }

    /// `RunMigrationLatchSweep`: the per-(recipient, subject) identity latches of
    /// a migrating peer or a retired subject ship.
    pub fn apply_migration_sweep(&self) -> Latches {
        let dropped_subject = |ship: i16| self.retired.contains(&ship);
        let dropped_recipient = |conn: u32| self.migrant_conns.contains(&conn);
        let mut out = self.latches.clone();
        out.teammate_export
            .retain(|(recipient, ship)| !dropped_recipient(*recipient) && !dropped_subject(*ship));
        out.player_info
            .retain(|(recipient, ship)| !dropped_recipient(*recipient) && !dropped_subject(*ship));
        out
    }
}
