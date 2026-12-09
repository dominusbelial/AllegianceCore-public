//! RS-H46B NPC support jobs: the wingman accepted-attack lifecycle, carrier
//! relaunch re-task and recovery gate, resupply/pickup trips, nanite repair
//! and drone chatter cues. The C# oracle (Ship.NpcUpdates.cs, Ship.cs repair /
//! resupply / pickup sections, DroneChatterCue.cs) is authoritative; native
//! anchors and explicit port policies live in docs/parity/rs-h46b-support.csv.
//! Mining, building and layers belong to RS-H46a; job *selection* (the default
//! order cycle) and packet dispatch (H56) stay outside this slice. No world,
//! equipment, transit or random stream is duplicated here: hosts supply live
//! facts in the C# read order and apply returned decisions synchronously.
//! Steady state is allocation-free — decisions are Copy structs and chat lines
//! carry a static template plus an optional target handle, never a String.
pub mod carrier;
pub mod chatter;
pub mod repair;
pub mod resupply;
pub mod wingman;
use crate::sim::motion::Vector;
/// The P403 player "goto" waypoint (Ship.GotoWaypoint / GotoOrder,
/// Ship.cs:9817-9830; native c_buoyCluster / point gotos). Owned here because
/// the support jobs write, clear and restore it (SetGoto, interrupted-goto
/// restore, accepted-attack cluster legs).
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Goto {
    pub kind: GotoKind,
    pub cluster: i16,
    pub position: Vector,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum GotoKind {
    Cluster,
    Waypoint,
}
/// Per-drone support-job state: the typed model goals C# keeps on Ship beside
/// the canonical command slots (orders::Slots). Handles are host-qualified
/// identities; equality is by handle, mirroring C# ReferenceEquals on the
/// accepted/interrupted slots.
#[derive(Clone, Copy, Debug, Default)]
pub struct Support {
    /// GotoWaypoint (P403). Highest-priority objective while set.
    pub goto: Option<Goto>,
    /// AttackTarget — a Ship only (Ship.NpcUpdates.cs:61).
    pub attack: Option<u64>,
    /// _attackStaticTarget — probe/station attack targets (Ship.NpcUpdates.cs:62).
    pub attack_static: Option<u64>,
    /// CommandTarget (c_cmdCurrent model slot), set by SetWingmanPlanAttack.
    pub command_target: Option<u64>,
    /// _acceptedWingmanAttackTarget — the accepted attack remembered across a
    /// temporary goto (Ship.NpcUpdates.cs:24-27).
    pub accepted_attack: Option<u64>,
    /// _wingmanInterruptedGoto — the goto a priority interruption displaced.
    pub interrupted_goto: Option<Goto>,
    /// DefendTarget — cleared by every support order write; the defend job
    /// itself is not this slice's.
    pub defend: Option<u64>,
    /// PickupTarget (Ship.cs:2405-2415) — the rescue pod being approached.
    pub pickup: Option<u64>,
    /// RepairTarget (Ship.cs:8206) — friendly ship under repair.
    pub repair: Option<u64>,
    /// RepairStationTarget (Ship.cs:8207) — friendly station under repair.
    pub repair_station: Option<u64>,
    /// _gettingAmmoCarrier (Ship.cs:8458) — the carrier leg of a resupply
    /// trip; the station leg leaves it null.
    pub ammo_carrier: Option<u64>,
}
impl Support {
    /// Ship.cs:8208 HasRepairOrder.
    pub fn has_repair_order(&self) -> bool {
        self.repair.is_some() || self.repair_station.is_some()
    }
    /// Ship.NpcUpdates.cs:22 ActiveWingmanTarget — AttackTarget ?? static.
    pub fn active_wingman_target(&self) -> Option<u64> {
        self.attack.or(self.attack_static)
    }
}
