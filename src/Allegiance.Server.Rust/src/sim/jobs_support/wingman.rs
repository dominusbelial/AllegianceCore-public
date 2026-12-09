//! Wingman support jobs — Ship.NpcUpdates.cs: the accepted attack order
//! lifecycle (SetWingmanAttackOrder / ForgetAcceptedWingmanAttack /
//! ReleaseWingmanTarget), CanSeeWingmanTarget target visibility and the
//! UpdateWingmanTravel leg (cluster chase, station recovery, periodic
//! reacquisition and priority interruption with chatter). Native anchors:
//! Igc/shipIGC.cpp:2463-2790, Igc/shipIGC.h:380-389,766-787. The combat aim
//! leg (PlotWingmanCombat) is H45's orders::combat; priority *scanning* stays
//! with the host via orders::combat::priority (ModelHasTargetPriority,
//! shipIGC.cpp:2000-2027) — ships before probes, first match, never nearest.
use super::{Goto, GotoKind, Support, chatter};
use crate::sim::{
    motion::Vector,
    orders::{
        slots::{self, Reference, Slots, Type},
        travel::{self, Chase},
    },
    transit::Warp,
};
use crate::visibility::math::{self, SightBody};
/// Ship.PilotTypeWingman (Ship.cs:1549).
pub const PILOT_WINGMAN: u8 = 2;
/// Ship.NpcUpdates.cs:26-30 — the order accepts a ship, probe or station
/// (training/mission8.cpp:525-530; shipIGC.cpp:2463-2678); anything else is
/// a caller error. The host validates before calling.
pub fn accepts_attack_target(kind: Type) -> bool {
    matches!(kind, Type::Ship | Type::Probe | Type::Station)
}
fn clear_slot(slots: &mut Slots, slot: usize, site: &mut impl slots::Site) {
    slots.replace_target(slot, None, site);
    slots.commands[slot].id = slots::NONE;
}
/// Ship.NpcUpdates.cs:32-42 SetWingmanAttackOrder. Ordering is the native
/// write order: goto, repair pair, plan pair, accepted pair, the H46a
/// mining/layer/builder slots (host-owned; the host clears them with this
/// call), pickup, defend, then the accepted memory and the plan attack.
pub fn set_attack_order(
    s: &mut Support,
    slots: &mut Slots,
    target: Reference,
    site: &mut impl slots::Site,
) {
    debug_assert!(accepts_attack_target(target.kind));
    s.goto = None; // SetGoto(null)
    s.repair = None;
    s.repair_station = None;
    clear_slot(slots, slots::PLAN, site); // PlanTarget / PlanCommandId
    clear_slot(slots, slots::ACCEPTED, site); // AcceptedTarget / AcceptedCommandId
    s.pickup = None;
    s.defend = None;
    s.accepted_attack = Some(target.handle);
    s.interrupted_goto = None;
    plan_attack(s, slots, Some(target));
}
/// Ship.NpcUpdates.cs:60-65 SetWingmanPlanAttack: ships ride AttackTarget,
/// probes/stations ride the static slot; CommandTarget mirrors the model and
/// DronePlanChanged resets the job latches.
pub fn plan_attack(s: &mut Support, slots: &mut Slots, target: Option<Reference>) {
    s.attack = target.filter(|t| t.kind == Type::Ship).map(|t| t.handle);
    s.attack_static = target.filter(|t| t.kind != Type::Ship).map(|t| t.handle);
    s.command_target = target.map(|t| t.handle);
    slots.plan_changed(); // DronePlanChanged
}
/// Ship.NpcUpdates.cs:46-52 ForgetAcceptedWingmanAttack — an accepted
/// replacement order supersedes the remembered attack; NPC only.
pub fn forget_accepted(s: &mut Support, slots: &mut Slots) {
    if !slots.npc {
        return;
    }
    s.attack = None;
    s.accepted_attack = None;
    s.interrupted_goto = None;
    s.attack_static = None;
}
/// Ship.NpcUpdates.cs:185-194 ReleaseWingmanTarget — drop the target (and the
/// accepted memory when it names it), then restore the displaced goto.
pub fn release(s: &mut Support, slots: &mut Slots, target: u64) {
    if s.accepted_attack == Some(target) {
        s.accepted_attack = None;
    }
    plan_attack(s, slots, None);
    if let Some(previous) = s.interrupted_goto {
        s.goto = Some(previous);
        s.interrupted_goto = None;
    }
}
/// Own-ship facts for CanSeeWingmanTarget (Ship.NpcUpdates.cs:54-58).
#[derive(Clone, Copy, Debug)]
pub struct Own {
    pub sector: Option<i16>,
    pub side: Option<i16>,
    pub position: Vector,
    /// 0.5 * HullType.Length (TargetRadius, Ship.NpcUpdates.cs:88).
    pub radius: f32,
    /// EffectiveScannerRange.
    pub scanner: f32,
}
/// Target kind for the visibility/port rules.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Kind {
    Ship,
    Probe,
    Station,
}
/// One candidate target's live facts, gathered by the host in the C# read
/// order. `side_known` folds EquipmentTarget.SideOf == own side OR
/// EquipmentTarget.CanSee / Ship.SeenBySide (shipIGC.h:380-389). `sector` is
/// the target ship's sector or the station's cluster.
#[derive(Clone, Copy, Debug)]
pub struct Seen {
    pub handle: u64,
    pub kind: Kind,
    /// Local presence: ship in-sector and undocked, else
    /// EquipmentTarget.IsPresent (Ship.NpcUpdates.cs:56-57).
    pub present: bool,
    /// EquipmentTarget.SideOf(target).
    pub side: Option<i16>,
    pub side_known: bool,
    /// Ship flag carrier (Ship.NpcUpdates.cs:66).
    pub flag: bool,
    /// EffectiveSignature / ProbeType.Signature / station Type.Signature.
    pub signature: f32,
    /// The target side's c_gaSignature divisor (1.0 when unset).
    pub signature_scale: f32,
    /// TargetRadius (Ship.NpcUpdates.cs:88).
    pub radius: f32,
    pub position: Vector,
    pub sector: Option<i16>,
    pub dead: bool,
    pub docked: bool,
    /// EquipmentTarget.IsDamageable.
    pub damageable: bool,
}
/// CshipIGC::CanSee via the wingman wrapper (Ship.NpcUpdates.cs:54-77):
/// side knowledge OR own scanner. Range check FIRST (most invisible targets
/// are outside the scanner), then line of sight through the sector's
/// mineable rocks (dead rocks are skipped by the host). No draw.
pub fn can_see(o: &Own, t: &Seen, rocks: &[SightBody]) -> bool {
    if o.sector.is_none() || o.side.is_none() {
        return false;
    }
    if !t.present {
        return false;
    }
    if t.side == o.side || t.side_known {
        return true;
    }
    if t.kind == Kind::Ship && t.flag {
        return true;
    }
    let signature = if t.signature_scale > 0.0 {
        t.signature / t.signature_scale
    } else {
        t.signature
    };
    let body = SightBody::new(o.position, o.radius);
    let target = SightBody::new(t.position, t.radius);
    if !math::in_detect_range(body, o.scanner, target, signature) {
        return false;
    }
    math::line_of_sight_exist(o.position, target, rocks)
}
/// Ship.NpcUpdates.cs:96-99 IsWingmanEnemy: known opposing side, damageable,
/// and a living undocked ship when the target is one.
pub fn is_wingman_enemy(o: &Own, t: &Seen, friendly: bool) -> bool {
    o.side.is_some()
        && t.side.is_some()
        && !friendly
        && t.damageable
        && (t.kind != Kind::Ship || (!t.dead && !t.docked))
}
/// The UpdateWingmanTravel outcome (Ship.NpcUpdates.cs:115-183). The host
/// applies the returned decisions and broadcasts `chat`.
#[derive(Clone, Copy, Debug, Default)]
pub struct Travel {
    /// The accepted target was reacquired: goto cleared, plan attack set.
    pub reacquired: bool,
    /// A priority target was attacked (interrupt or accept); None = no scan.
    pub priority: Option<u64>,
    /// The displaced goto was remembered (false when 0x80 accepted it).
    pub interrupted: bool,
    /// The 0x80 investigate bit was consumed by accepting the priority.
    pub accepted_priority: bool,
    /// Chat to broadcast, when the interruption attacks.
    pub chat: Option<chatter::Chat>,
}
/// UpdateWingmanTravel facts. `active` is ActiveWingmanTarget's live row;
/// `accepted_ref` re-states the accepted target as a full Reference for the
/// plan-attack write; `reacquire` is CanSeeWingmanTarget && IsWingmanEnemy
/// for the accepted target; `priority` is the host's first qualifying
/// ships-then-probes scan result as (handle, Reference).
#[allow(clippy::too_many_arguments)] // the native plot boundary's own fact set
pub fn travel_tick(
    s: &mut Support,
    slots: &mut Slots,
    behaviour: &mut i32,
    site: &mut impl slots::Site,
    own: &Own,
    active: Option<&Seen>,
    accepted_ref: Option<Reference>,
    reacquire: bool,
    warps: &[Warp],
    priority: Option<(u64, Reference)>,
    now: f64,
) -> Travel {
    let mut out = Travel::default();
    let _ = site;
    // P767 / SIM-0100 — a getting-ammo wingman keeps its resupply goto and
    // skips the scan / interrupted-goto restore (shipIGC.cpp:2752-2762).
    if slots.getting_ammo {
        return out;
    }
    // Ship-lost leg: chase only through the nearest destination warp mouth
    // pointing back at us, strict 800 units (shipIGC.cpp:2707-2730).
    if let Some(target) = active.filter(|t| t.kind == Kind::Ship)
        && target.sector != own.sector
    {
        match travel::warp_chase(
            own.sector,
            target.sector,
            target.position,
            target.dead,
            s.accepted_attack == Some(target.handle),
            own.scanner,
            slots.getting_ammo,
            warps,
        ) {
            Chase::Keep => {}
            Chase::Cluster(cluster) => {
                // C# writes the leg through SetGoto (Ship.cs:6311-6345), whose
                // mutual-exclusion clear drops every rival objective slot;
                // the accepted memory is held and restored around the write
                // (Ship.NpcUpdates.cs:135-140), so it survives the cluster leg.
                let accepted = s.accepted_attack;
                s.attack_static = None;
                // The C# clear writes AttackTarget through its property setter
                // (Ship.cs:2340-2348): the CommandTarget mirror resets only
                // when the attack slot actually changes.
                if s.attack.is_some() {
                    s.command_target = None;
                }
                s.attack = None;
                s.interrupted_goto = None;
                s.defend = None;
                s.repair = None;
                s.repair_station = None;
                clear_slot(slots, slots::PLAN, site);
                s.accepted_attack = accepted;
                let goto = Goto {
                    kind: GotoKind::Cluster,
                    cluster,
                    position: Vector::ZERO,
                };
                // SetGoto writes the goto through the GotoWaypoint setter
                // (Ship.cs:2190-2212): a changed goto runs DronePlanChanged.
                let changed = s.goto != Some(goto);
                s.goto = Some(goto);
                if changed {
                    slots.plan_changed();
                }
            }
            Chase::Release => {
                if s.accepted_attack == Some(target.handle) {
                    s.accepted_attack = None;
                }
                plan_attack(s, slots, None);
            }
        }
    }
    // Station leg: recover the accepted static attack after a native retreat
    // (PreplotShipMove c_cmdAccepted restore, shipIGC.cpp:1934-1943). The C#
    // write goes through the same mutually-exclusive SetGoto with the accepted
    // memory held around it (Ship.NpcUpdates.cs:144-153).
    if let Some(station) = active.filter(|t| t.kind == Kind::Station)
        && station.sector != own.sector
        && s.accepted_attack == Some(station.handle)
        && !station.dead
        && let Some(cluster) = station.sector
    {
        let accepted = s.accepted_attack;
        s.attack_static = None;
        if s.attack.is_some() {
            s.command_target = None;
        }
        s.attack = None;
        s.interrupted_goto = None;
        s.defend = None;
        s.repair = None;
        s.repair_station = None;
        clear_slot(slots, slots::PLAN, site);
        s.accepted_attack = accepted;
        let goto = Goto {
            kind: GotoKind::Cluster,
            cluster,
            position: Vector::ZERO,
        };
        let changed = s.goto != Some(goto);
        s.goto = Some(goto);
        if changed {
            slots.plan_changed();
        }
    }
    if s.goto.is_none() {
        return out;
    }
    if slots.check_cooldown > 0 {
        slots.check_cooldown -= 1;
        return out;
    }
    if let Some(accepted) = accepted_ref
        && reacquire
        && s.accepted_attack == Some(accepted.handle)
    {
        s.goto = None;
        plan_attack(s, slots, Some(accepted));
        out.reacquired = true;
    }
    if *behaviour & (0x40 | 0x80) != 0
        && slots.time_ran_away + 10.0 <= now
        && let Some((handle, reference)) = priority
    {
        s.interrupted_goto = s.goto;
        s.goto = None;
        if *behaviour & 0x80 != 0 {
            s.accepted_attack = Some(handle);
            s.interrupted_goto = None;
            *behaviour &= !0x80;
            out.accepted_priority = true;
        } else {
            out.interrupted = true;
        }
        plan_attack(s, slots, Some(reference));
        out.priority = Some(handle);
        out.chat = Some(chatter::Chat {
            sound: chatter::IN_TRANSIT,
            line: chatter::Line::Attacking,
            target: Some(handle),
        });
    }
    slots.check_cooldown = 100;
    out
}
/// Ship.NpcUpdates.cs:326 — the range-state target switch chat (the
/// orders::combat Retarget action's companion cue).
pub fn switching_chat(target: u64) -> chatter::Chat {
    chatter::Chat {
        sound: chatter::IN_TRANSIT,
        line: chatter::Line::SwitchingTarget,
        target: Some(target),
    }
}
