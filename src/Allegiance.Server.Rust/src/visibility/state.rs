//! RS-H50 — per-model, per-side visibility flags (C# `Sim/SideVisibilityState.cs`;
//! native `ThingSiteImpl::SideVisibility m_rgSideVisibility[c_cSidesMax]`,
//! `FedSrv/FedSrv.CPP:11172`).
//!
//! The C# dictionary-per-side shape is kept. Iteration order of the maps is never
//! observable by the sweep (only point reads), so ordered maps are used purely for
//! deterministic host dumps; steady state (the same side set) inserts no entry.
//!
//! Two flags per side, exactly native's packed `SideVisibility`:
//! * `SeenBySide` — `ThingSiteImpl::GetSideVisibility` (`FedSrv.CPP:11133-11137`);
//! * `GetCurrentEye` — `ThingSiteImpl::GetCurrentEye` (`FedSrv.CPP:11139-11143`).
//!
//! The predictable latch (`m_bPredictable`, `FedSrv.CPP:11124-11126`) keeps the
//! first flag true once a static model was seen; only the eye decays. A ship is
//! the one non-predictable kind, so its flag still clears (`FedSrv.CPP:11126-11129`).
use std::collections::{BTreeMap, BTreeSet};

/// Native `NA` spotter (`(-1, -1)`): no scanner recorded for the side.
pub const NA_SPOTTER: (i16, i16) = (-1, -1);

#[derive(Clone, Debug, Default)]
pub struct SideVisibility {
    visible: BTreeMap<i16, bool>,
    current_eye: BTreeMap<i16, bool>,
    /// Native writes this directly instead of going through `SetSideVisibility`
    /// for the aleph-pair hack (`FedSrv.CPP:10795-10799`), and it latches the
    /// visible flag (`SideVisibilityState.RevealPredictableToSide`).
    revealed_predictable: BTreeSet<i16>,
    /// Per side, as native keeps one `sv` per side (P865b): `sv.pLastSpotter()`
    /// (`FedSrv.CPP:10944` sets it; `:11119-11120` clears it when the eye is lost).
    last_spotter: BTreeMap<i16, (i16, i16)>,
    /// `c_mtPredictable` (warp/asteroid/station/mine/probe/static treasure).
    pub predictable: bool,
    /// Whether this model carries the native per-model discovery callback
    /// (`SideVisibilityState._onDiscovery`, wired only by `ResolvedWarp`);
    /// counts the mission's `RecordWarpDiscovery` revisions for this model.
    pub discovery_hook: bool,
    /// Per side count of discovery edges (`WarpDiscoveryRevision` per side is the
    /// sum over a sector's warps).
    discovery: BTreeMap<i16, u32>,
}

impl SideVisibility {
    pub fn new(predictable: bool) -> Self {
        Self {
            predictable,
            ..Self::default()
        }
    }

    /// `ThingSiteImpl::GetSideVisibility` (`FedSrv.CPP:11133-11137`); an untouched
    /// side reads false, matching a zero-initialised native array entry.
    pub fn seen_by_side(&self, side: i16) -> bool {
        self.visible.get(&side).copied().unwrap_or(false)
    }

    /// `ThingSiteImpl::GetCurrentEye` (`FedSrv.CPP:11139-11143`).
    pub fn get_current_eye(&self, side: i16) -> bool {
        self.current_eye.get(&side).copied().unwrap_or(false)
    }

    /// C# SideVisibilityState.HasState: targeting initializes a side lazily.
    pub fn has_state(&self, side: i16) -> bool {
        self.visible.contains_key(&side)
    }

    pub fn last_spotter_for(&self, side: i16) -> (i16, i16) {
        self.last_spotter.get(&side).copied().unwrap_or(NA_SPOTTER)
    }

    pub fn set_last_spotter(&mut self, side: i16, ot: i16, oid: i16) {
        self.last_spotter.insert(side, (ot, oid));
    }

    pub fn clear_last_spotter(&mut self, side: i16) {
        self.last_spotter.remove(&side);
    }

    /// Number of discovery edges this model has raised for `side`.
    pub fn discovery_count(&self, side: i16) -> u32 {
        self.discovery.get(&side).copied().unwrap_or(0)
    }

    /// Native aleph-pair hack: force the visible flag without touching the eye
    /// (`FedSrv.CPP:10795-10799`). `Stress` is not a distinct concept here.
    pub fn reveal_to_side(&mut self, side: i16) {
        let discovered = self.discovery_hook && !self.seen_by_side(side);
        self.visible.insert(side, true);
        if discovered {
            *self.discovery.entry(side).or_insert(0) += 1;
        }
    }

    /// `SideVisibilityState.SetSideVisibility` (`FedSrv.CPP:11153-11171` flag
    /// transitions only; no `ShowObject`/`HideObject`, no territory refresh).
    /// Returns whether this call raised the native discovery callback
    /// (`visible && !SeenBySide(side) && hook`).
    pub fn set_side_visibility(&mut self, side: i16, visible: bool) -> bool {
        let seen_before = self.seen_by_side(side);
        let discovered = visible && self.discovery_hook && !seen_before;
        // The predictable latch: `if (m_bPredictable) sv.fVisible(true)`
        // (`FedSrv.CPP:11124-11126`). A ship keeps the plain assignment.
        let keep = visible
            || self.revealed_predictable.contains(&side)
            || (self.predictable && seen_before);
        self.visible.insert(side, keep);
        self.current_eye.insert(side, visible);
        if discovered {
            *self.discovery.entry(side).or_insert(0) += 1;
        }
        discovered
    }

    /// The C# `RevealPredictableToSide`: latch + explicit visible write (the
    /// probe-firing leg; `FedSrv.CPP:11120-11126`).
    pub fn reveal_predictable_to_side(&mut self, side: i16) {
        self.revealed_predictable.insert(side);
        self.set_side_visibility(side, true);
    }
}
