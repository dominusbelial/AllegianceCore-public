//! Carrier support jobs: the RELAUNCH_SHIP re-task (native
//! FedSrv/FedSrv.CPP:13020-13028; C# Ship.cs:8509-8527 ClearRelaunchPlan,
//! SIM-0663) and the land-on-carrier recovery capability gate. The relaunch
//! mechanics themselves — restock, three jitter draws, preincrement
//! round-robin slot, pose — are H43's dock::Scratch::relaunch
//! (FedSrv.CPP:12960-13000) and are not duplicated here. Boarded-ship
//! membership is H43's World board/leave. This slice owns the job decision:
//! what the carrier's re-task writes after a launch, and which hulls may
//! recover (land) on a carrier at all.
use super::{Support, wingman};
use crate::sim::orders::slots::{self, Command, Reference, Slots};
/// DataHullTypeIGC.HabmLandOnCarrier (DataHullTypeIGC.cs:179; igc.h:730).
pub const HABM_LAND_ON_CARRIER: i16 = 0x10;
/// DataHullTypeIGC.HabmCarrier (DataHullTypeIGC.cs:188; igc.h:736).
pub const HABM_CARRIER: i16 = 0x400;
/// DataHullTypeIGC.HabmThreatToStation (DataHullTypeIGC.cs:203).
pub const HABM_THREAT_TO_STATION: i16 = 0x200;
/// DataHullTypeIGC.HabmLifepod (DataHullTypeIGC.cs:82).
pub const HABM_LIFEPOD: i16 = 0x04;
/// DataHullTypeIGC.HabmRescue (DataHullTypeIGC.cs:172).
pub const HABM_RESCUE: i16 = 0x02;
/// DataStationTypeIGC.SabmReload (DataStationTypeIGC.cs:176).
pub const SABM_RELOAD: i16 = 0x100;
/// Ship.PilotTypePlayer (Ship.cs:1553).
pub const PILOT_PLAYER: u8 = 10;
/// The land-on-carrier capability pair (Sector.cs:1819-1820): the lander's
/// c_habmLandOnCarrier against the carrier's c_habmCarrier.
pub fn can_land_on(lander: i16, carrier: i16) -> bool {
    lander & HABM_LAND_ON_CARRIER != 0 && carrier & HABM_CARRIER != 0
}
/// The RELAUNCH_SHIP tail re-task. FedSrv.CPP:13020-13028: an autopiloted
/// lander whose ACCEPTED slot still names the carrier with c_cidGoto is
/// re-slotted to c_cidDefend on the carrier — the port's plan leg is the P166
/// DefendTarget for every autopiloted lander (Server.Docking.cs:1601-1604);
/// every other autopiloted lander gets the plan cleared to
/// (NULL, c_cidNone) — "drones will do c_cmdAccepted" — through
/// ClearRelaunchPlan. A non-autopiloted lander is untouched.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Retask {
    /// Accepted became defend-on-carrier (goto cleared, P166 DefendTarget set).
    Defend,
    /// Plan cleared; the accepted slot survives for the next decision tick
    /// (shipIGC.cpp:1936-1939).
    ClearPlan,
    /// No autopilot re-task.
    None,
}
#[allow(clippy::too_many_arguments)] // the native relaunch boundary's own fact set
pub fn relaunch_retask(
    s: &mut Support,
    slots: &mut Slots,
    carrier: Reference,
    accepted: Option<Reference>,
    accepted_id: i16,
    #[allow(unused_variables)] pilot: u8,
    autopilot: bool,
    site: &mut impl slots::Site,
) -> Retask {
    if !autopilot {
        return Retask::None;
    }
    if accepted.is_some_and(|t| t.handle == carrier.handle) && accepted_id == slots::GOTO {
        let defend = Command {
            target: Some(carrier),
            id: slots::DEFEND,
        };
        slots.set(slots::ACCEPTED, defend, site);
        // The C# port writes the plan leg as the P166 DefendTarget for BOTH
        // pilot classes (Server.Docking.cs:1601-1604: "the plan write is made
        // here for both — the net flight is native's"), clears the goto — the
        // single native plan slot now holds the defend — and the DefendTarget
        // setter forgets the accepted wingman memory (Ship.cs:2373-2385). The
        // GotoWaypoint setter's plan change runs when the goto actually
        // changes (Ship.cs:2200-2212).
        if slots.npc {
            wingman::forget_accepted(s, slots);
        }
        s.repair = None;
        s.repair_station = None;
        let goto_changed = s.goto.is_some();
        s.goto = None;
        if goto_changed {
            slots.plan_changed();
        }
        // The DefendTarget setter (Ship.cs:2373-2385) runs DronePlanChanged
        // whenever the defended charge actually changes.
        let defend_changed = s.defend != Some(carrier.handle);
        s.defend = Some(carrier.handle);
        if defend_changed {
            slots.plan_changed();
        }
        Retask::Defend
    } else {
        clear_relaunch_plan(s, slots, site);
        Retask::ClearPlan
    }
}
/// Ship.cs:8509-8527 ClearRelaunchPlan (SIM-0663): exactly the plan-slot
/// content this port keeps — the plan pair and the P403 goto — plus the
/// manual resets native's plan write performs: the running-away flags and the
/// P767 ammo latch end, so a lander that flew into the bay it just launched
/// from does not fly straight back in. The ACCEPTED slot is untouched.
pub fn clear_relaunch_plan(s: &mut Support, slots: &mut Slots, site: &mut impl slots::Site) {
    // The C# ClearRelaunchPlan (Ship.cs:8522-8532) clears the plan pair and
    // the P403 goto through the typed setters; each changed setter runs
    // DronePlanChanged (the new-plan resets), so the latches reset only when
    // something actually changed.
    let plan_changed = slots.commands[slots::PLAN].target.is_some()
        || slots.commands[slots::PLAN].id != slots::NONE
        || s.goto.is_some();
    slots.replace_target(slots::PLAN, None, site);
    slots.commands[slots::PLAN].id = slots::NONE;
    s.goto = None;
    slots.running_away = false;
    slots.getting_ammo = false;
    s.ammo_carrier = None;
    if plan_changed {
        slots.plan_changed();
    }
    // _orderBeforeRetreat / _retreatRepairShip are host-owned retreat slots;
    // the host clears them with this call (P652 fields, outside this model).
}
