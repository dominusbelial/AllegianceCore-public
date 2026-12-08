//! RS-H50 — the per-tick cross-side visibility sweep (C# port
//! `Sector.ResolveCrossSideVisibility`, `src/Allegiance.Core/Model/Sector.cs:5313`;
//! native `Cluster::Update`'s throttled block, `Igc/clusterIGC.cpp:347-357`, driving
//! `ThingSiteImpl::UpdateSideVisibility`, `FedSrv/FedSrv.CPP:10876-10945`).
//!
//! Order is C#'s order, verbatim: participant enumeration (models in insertion
//! order → stations → warps → asteroids), per-side scanner buckets, own-side rule,
//! allied-instance branch, last-spotter short-circuit, scanner loop, allied
//! scan-sharing leg, flag write-back with the per-side spotter record, and the
//! aleph-pair reveal pass. The scan phase reads geometry only, so computing every
//! side's result before writing any flag is order-safe (C# P835 note).
//!
//! **Port policy, not native:** native runs this every `c_nPassesPerUpdate` (10)
//! cluster passes (`Igc/clusterIGC.h:22`); the C# port keeps that cadence and the
//! Rust port exposes it as [`Sweep::due`]. The discovery latch and the
//! "seen-before" latched-flag rule are C#-port policy; the latch itself is
//! [`super::latch`].
//!
//! Steady state (the same participants, no flag edges) allocates nothing: every
//! scratch container is a `Vec` retained across sweeps.
use crate::sim::motion::Vector;
use crate::visibility::math::{SightBody, in_scanner_range};
use crate::visibility::state::SideVisibility;

/// `c_nPassesPerUpdate` (`Igc/clusterIGC.h:22`), the C# `Sector.c_nPassesPerUpdate`.
pub const PASSES_PER_UPDATE: i32 = 10;

/// The cadence counter: the sweep runs on passes 0, 10, 20, …
#[derive(Clone, Copy, Debug, Default)]
pub struct Sweep {
    pub pass: i32,
}
impl Sweep {
    /// `(m_nPass++ % c_nPassesPerUpdate) == 0` — the post-increment form keeps pass
    /// 0 due. Returns whether this pass runs the sweep.
    pub fn due(&mut self) -> bool {
        let due = self.pass % PASSES_PER_UPDATE == 0;
        self.pass = self.pass.wrapping_add(1);
        due
    }
}

/// A mission side's visibility inputs (`MissionSides` / C# `Side`).
#[derive(Clone, Copy, Debug)]
pub struct SideInfo {
    pub id: i16,
    /// `Side.AllyGroup`; `None` = native `NA`.
    pub ally_group: Option<i8>,
    /// `GlobalAttributeSet.Signature` (`c_gaSignature`, `Igc/igc.h:602`).
    pub signature_resistance: f32,
}

/// One target/scanner participant, in the sector's enumeration order. `signature`
/// is the model's raw detection signature (`Ship.EffectiveSignature`,
/// `Probe.ProbeType.Signature`, `Station.Type.Signature`, the record's field); the
/// sweep folds in the target side's `c_gaSignature` divisor exactly as C#
/// `ResolveCrossSideVisibility::Add` does.
#[derive(Clone, Copy, Debug)]
pub struct Participant {
    /// Index into the caller's global visibility-state slice.
    pub body: usize,
    pub side: Option<i16>,
    pub position: Vector,
    pub radius: f32,
    pub scanner_range: f32,
    pub signature: f32,
    /// `(ObjectType, ObjectID)` — the pair recorded as the side's `pLastSpotter`
    /// (`FedSrv.CPP:10944`) and carried by `OBJECT_SPOTTED` (`:11055-11062`).
    pub ot: i16,
    pub oid: i16,
    pub is_scanner: bool,
    pub carries_flag: bool,
}

#[derive(Clone, Copy, Debug, Default)]
struct SideSlot {
    id: i16,
    resistance: f32,
}

#[derive(Clone, Copy, Debug, Default)]
struct ResultRow {
    seen: bool,
    allied: bool,
    spotter: Option<u32>,
    /// The identity written back as the side's last spotter. `default` in C#
    /// carries `(Ot, Oid) = (0, 0)` — the allied-instance leg records exactly that.
    spotter_ot: i16,
    spotter_oid: i16,
}

/// The reused sweep scratch. One instance per sector keeps capacity warm.
#[derive(Debug, Default)]
pub struct Resolution {
    sides: Vec<SideSlot>,
    buckets: Vec<Vec<u32>>,
    results: Vec<ResultRow>,
    index: Vec<(u64, u32)>,
    index_built: bool,
}

fn key(ot: i16, oid: i16) -> u64 {
    ((ot as u32 as u64) << 16) | (oid as u16 as u64)
}

/// C# `Mission.AreSidesFriendly` (`Igc/igc.h:4297-4305`): same side, the
/// host/test override pair, or both sides carrying the same non-`NA` group.
fn friendly(a: i16, b: i16, sides: &[SideInfo], pairs: &[(i16, i16)]) -> bool {
    if a == b {
        return true;
    }
    if pairs.contains(&(a, b)) || pairs.contains(&(b, a)) {
        return true;
    }
    let mut ga = None;
    let mut gb = None;
    let mut fa = false;
    let mut fb = false;
    for s in sides {
        if s.id == a {
            ga = s.ally_group;
            fa = true;
        }
        if s.id == b {
            gb = s.ally_group;
            fb = true;
        }
    }
    fa && fb && ga.is_some() && ga == gb
}

impl Resolution {
    pub fn new() -> Self {
        Self::default()
    }

    fn build_index(&mut self, participants: &[Participant]) {
        self.index.clear();
        for (i, p) in participants.iter().enumerate() {
            if p.ot >= 0 {
                self.index.push((key(p.ot, p.oid), i as u32));
            }
        }
        // Ascending (key, idx): duplicates resolve to the last participant, the
        // same "last assignment wins" the C# participants dictionary has.
        self.index.sort_unstable();
    }

    /// Build the participant index lazily (C# `BuildParticipantsIndex`, P835).
    fn ensure_index(&mut self, participants: &[Participant]) {
        if !self.index_built {
            self.build_index(participants);
            self.index_built = true;
        }
    }

    fn find(&self, ot: i16, oid: i16) -> Option<u32> {
        if ot < 0 {
            return None;
        }
        let k = key(ot, oid);
        match self.index.binary_search_by_key(&k, |&(kk, _)| kk) {
            Ok(mut i) => {
                while i + 1 < self.index.len() && self.index[i + 1].0 == k {
                    i += 1;
                }
                Some(self.index[i].1)
            }
            Err(_) => None,
        }
    }

    /// The sweep. `participants` must be in the sector's enumeration order;
    /// `states` is the caller's global per-model state slice indexed by
    /// `Participant::body`; `warp_pairs` gives `(warp body, partner body)` for the
    /// sector's aleph-pair reveal, in `_warps` order (`partner` `None` = dangle).
    #[allow(clippy::too_many_arguments)]
    pub fn resolve(
        &mut self,
        sector: i16,
        participants: &[Participant],
        sides: &[SideInfo],
        allied_pairs: &[(i16, i16)],
        allied_viz: bool,
        occluders: &[SightBody],
        states: &mut [SideVisibility],
        detached: &[(usize, i16)],
        warp_pairs: &[(usize, Option<usize>)],
    ) {
        // Side universe: the mission's full set when bound, else the sides present
        // among the scanners in first-seen order (C# `MissionSides` fallback).
        self.sides.clear();
        if sides.is_empty() {
            for p in participants {
                let fresh = p
                    .side
                    .filter(|&side| p.is_scanner && !self.sides.iter().any(|s| s.id == side));
                if let Some(side) = fresh {
                    self.sides.push(SideSlot {
                        id: side,
                        resistance: 1.0,
                    });
                }
            }
        } else {
            for s in sides {
                self.sides.push(SideSlot {
                    id: s.id,
                    resistance: s.signature_resistance,
                });
            }
        }
        let n = self.sides.len();
        self.buckets.truncate(n);
        while self.buckets.len() < n {
            self.buckets.push(Vec::new());
        }
        for b in &mut self.buckets {
            b.clear();
        }
        for (i, p) in participants.iter().enumerate() {
            if !p.is_scanner {
                continue;
            }
            let Some(side) = p.side else { continue };
            for (si, slot) in self.sides.iter().enumerate() {
                if slot.id == side {
                    self.buckets[si].push(i as u32);
                    break;
                }
            }
        }
        self.results.truncate(n);
        while self.results.len() < n {
            self.results.push(ResultRow::default());
        }
        self.index_built = false;

        // P851 — the hide half of `ThingSiteImpl::SetCluster`
        // (FedSrv.CPP:10711-10728): a docked/boarded ship has left the cluster, so
        // every side that is neither its own nor (with bAllowAlliedViz) an ally
        // drops its visible flag. Predictable models are exempt natively; ships are
        // the only non-predictable kind.
        for &(body, own_side) in detached {
            for si in 0..n {
                let side = self.sides[si].id;
                if side == own_side {
                    continue;
                }
                if allied_viz && friendly(own_side, side, sides, allied_pairs) {
                    continue;
                }
                states[body].set_side_visibility(side, false);
            }
        }

        for t in participants {
            // Own side is always visible to itself (FedSrv.CPP:10890-10892).
            if let Some(own) = t.side {
                states[t.body].set_side_visibility(own, true);
            }
            // Effective detection signature: raw / target side's c_gaSignature
            // (C# `Add`; identity for a sideless target or an unresolvable side).
            let target_sig = match t.side {
                Some(ts) => match self.sides.iter().find(|s| s.id == ts) {
                    Some(s) => t.signature / s.resistance,
                    None => t.signature,
                },
                None => t.signature,
            };
            let target = SightBody::new(t.position, t.radius);
            for si in 0..n {
                let side = self.sides[si].id;
                let mut row = ResultRow::default();
                // P856 allied instance branch (FedSrv.CPP:10893-10895), first as
                // native orders it.
                if allied_viz
                    && Some(side) != t.side
                    && t.side
                        .is_some_and(|ts| friendly(ts, side, sides, allied_pairs))
                {
                    row.seen = true;
                    row.allied = true;
                }
                if !row.seen && Some(side) != t.side && !self.buckets[si].is_empty() {
                    // Last-spotter short-circuit (FedSrv.CPP:10896-10903),
                    // unconditional as native runs it.
                    let (lot, loid) = states[t.body].last_spotter_for(side);
                    if lot >= 0 {
                        self.ensure_index(participants);
                        if let Some(idx) = self.find(lot, loid) {
                            let sc = participants[idx as usize];
                            if in_scanner_range(
                                SightBody::new(sc.position, sc.radius),
                                sc.scanner_range,
                                Some(sector),
                                target,
                                target_sig,
                                Some(sector),
                                occluders,
                                t.carries_flag,
                            ) {
                                row.seen = true;
                                row.spotter = Some(idx);
                                row.spotter_ot = sc.ot;
                                row.spotter_oid = sc.oid;
                            }
                        }
                    }
                    if !row.seen {
                        for &idx in &self.buckets[si] {
                            let sc = participants[idx as usize];
                            if in_scanner_range(
                                SightBody::new(sc.position, sc.radius),
                                sc.scanner_range,
                                Some(sector),
                                target,
                                target_sig,
                                Some(sector),
                                occluders,
                                t.carries_flag,
                            ) {
                                row.seen = true;
                                row.spotter = Some(idx);
                                row.spotter_ot = sc.ot;
                                row.spotter_oid = sc.oid;
                                break;
                            }
                        }
                    }
                }
                self.results[si] = row;
            }
            // P856 allied scan-sharing leg (FedSrv.CPP:10989-11000): a contact one
            // ally spotted is visible to its other allies with the same spotter.
            if allied_viz && self.results.len() > 1 {
                for si in 0..n {
                    if self.results[si].seen || Some(self.sides[si].id) == t.side {
                        continue;
                    }
                    for sj in 0..n {
                        if sj == si || !self.results[sj].seen {
                            continue;
                        }
                        if !friendly(self.sides[si].id, self.sides[sj].id, sides, allied_pairs) {
                            continue;
                        }
                        self.results[si] = ResultRow {
                            seen: true,
                            allied: true,
                            spotter: self.results[sj].spotter,
                            spotter_ot: self.results[sj].spotter_ot,
                            spotter_oid: self.results[sj].spotter_oid,
                        };
                        break;
                    }
                }
            }
            // Write phase (FedSrv.CPP:11153-11171): flip every non-own side. Writing
            // false is what clears a previous true when the last scanner leaves.
            for si in 0..n {
                let side = self.sides[si].id;
                if Some(side) == t.side {
                    continue;
                }
                let row = self.results[si];
                let sv = &mut states[t.body];
                sv.set_side_visibility(side, row.seen);
                if row.seen {
                    sv.set_last_spotter(side, row.spotter_ot, row.spotter_oid);
                } else {
                    sv.clear_last_spotter(side);
                }
            }
        }

        // P797 aleph-pair reveal: a visible aleph reveals its partner to the same
        // side (FedSrv.CPP:10786-10800). One pass after the scan suffices; the
        // partner's forced flag latches because warps are predictable.
        for &(warp, partner) in warp_pairs {
            let Some(partner) = partner else { continue };
            for slot in &self.sides {
                if !states[warp].seen_by_side(slot.id) {
                    continue;
                }
                if states[partner].seen_by_side(slot.id) {
                    continue;
                }
                states[partner].reveal_to_side(slot.id);
            }
        }
    }
}
