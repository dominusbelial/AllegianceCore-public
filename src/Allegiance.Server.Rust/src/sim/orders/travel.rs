//! Wingman accepted-attack pursuit and periodic goto acquisition, from
//! Ship.NpcUpdates.cs:115-183; native shipIGC.cpp:2707-2790. Job selection
//! remains H46. The host applies these decisions to its typed execution goals.
use super::slots::{Reference, Slots};
use crate::sim::{motion::Vector, transit::Warp};
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Chase {
    Keep,
    Release,
    Cluster(i16),
}
/// A lost ship is chased only through the nearest destination warp mouth that
/// points back to us, within strict 800 units and with scanner >100. No draw.
#[allow(clippy::too_many_arguments)] // independent live facts from the original plot boundary
pub fn warp_chase(
    from: Option<i16>,
    to: Option<i16>,
    position: Vector,
    dead: bool,
    accepted: bool,
    scanner: f32,
    getting_ammo: bool,
    warps: &[Warp],
) -> Chase {
    if getting_ammo || from == to {
        return Chase::Keep;
    }
    if !accepted || to.is_none() || dead || (scanner <= 100.0 || scanner.is_nan()) {
        return Chase::Release;
    }
    let mut best: Option<(&Warp, f32)> = None;
    for w in warps
        .iter()
        .filter(|w| Some(w.sector) == to && w.position.is_some())
    {
        let distance = (w.position.unwrap() - position).length_squared();
        let replace = best.is_none_or(|(_, b)| distance < b || distance.is_nan() && !b.is_nan());
        if replace {
            best = Some((w, distance));
        }
    }
    if best.is_some_and(|(w, d)| w.destination == from && d < 800.0 * 800.0) {
        Chase::Cluster(to.unwrap())
    } else {
        Chase::Release
    }
}
#[derive(Clone, Copy, Debug, Default)]
pub struct GotoDecision {
    pub reacquire: Option<Reference>,
    pub priority: Option<Reference>,
    pub interrupt: bool,
    pub accept_priority: bool,
}
/// Facts are gathered in registration order by the owner: accepted sight and
/// enemy status, then the first qualifying priority ship/probe. These quiet
/// goal writes do not fire CommandChangedEvent; their plan latches reset here.
pub fn goto_tick(
    slots: &mut Slots,
    behaviour: &mut i32,
    has_goto: bool,
    accepted_visible_enemy: Option<Reference>,
    priority: Option<Reference>,
    now: f64,
) -> GotoDecision {
    let mut out = GotoDecision::default();
    if slots.getting_ammo || !has_goto {
        return out;
    }
    if slots.check_cooldown > 0 {
        slots.check_cooldown -= 1;
        return out;
    }
    if let Some(target) = accepted_visible_enemy {
        out.reacquire = Some(target);
        slots.plan_changed();
    }
    if *behaviour & (0x40 | 0x80) != 0
        && slots.time_ran_away + 10.0 <= now
        && let Some(priority) = priority
    {
        out.priority = Some(priority);
        out.interrupt = out.reacquire.is_none();
        if *behaviour & 0x80 != 0 {
            out.accept_priority = true;
            out.interrupt = false;
            *behaviour &= !0x80;
        }
        slots.plan_changed();
    }
    slots.check_cooldown = 100;
    out
}
