//! Defend scan/return job: C# Sim/Ship.cs:8314-8425,2952-2983;
//! native Igc/shipIGC.cpp:2370-2407,2680-2705. The C# typed escort
//! goal and scanner/alliance policy are preserved; navigation stays H45.
use super::{
    Support, chatter,
    wingman::{self, Own, Seen},
};
use crate::{
    sim::{motion::Vector, orders::slots::Slots},
    visibility::math::SightBody,
};

#[derive(Clone, Copy, Debug)]
pub struct Charge {
    pub handle: u64,
    pub sector: Option<i16>,
    pub position: Vector,
}
/// In sector enumeration order. Visibility is evaluated by the shared H46B
/// scanner owner; friendly includes allies, unlike the current-target check.
#[derive(Clone, Copy, Debug)]
pub struct Candidate {
    pub seen: Seen,
    pub pilot: u8,
    pub friendly: bool,
}
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Chat {
    Acquire {
        threat: u64,
        charge: u64,
        distance: f32,
    },
    Switch {
        threat: u64,
        charge: u64,
        distance: f32,
    },
    Return {
        charge: u64,
    },
}
impl Chat {
    pub fn sound(self) -> i16 {
        chatter::IN_TRANSIT
    }
    /// ModelName belongs to the host; formatting is outside the job hot path.
    pub fn text(self, threat_name: &str, charge_name: &str) -> String {
        match self {
            Self::Acquire { distance, .. } => {
                format!("Attacking {threat_name} ({distance:.6}) to defend {charge_name}*")
            }
            Self::Switch { distance, .. } => {
                format!("Attacking {threat_name} ({distance:.6}m) to defend {charge_name}")
            }
            Self::Return { .. } => format!("Returning to defend {charge_name}"),
        }
    }
}
/// The AttackTarget property (Ship.cs:2340-2348), including the equality gate.
fn attack(s: &mut Support, slots: &mut Slots, next: Option<u64>) {
    if s.attack == next {
        return;
    }
    s.attack = next;
    if next.is_some() {
        s.attack_static = None;
    }
    if slots.npc && matches!(slots.pilot, 2 | 11) {
        if s.command_target != next {
            slots.missile_lock = 0.0;
        }
        s.command_target = next;
    }
    if next.is_some() {
        s.repair = None;
        s.repair_station = None;
    }
    slots.plan_changed();
    if slots.npc {
        s.ammo_carrier = None;
    }
}
fn nearest(
    own: &Own,
    charge: Charge,
    candidates: &[Candidate],
    rocks: &[SightBody],
    radius: f32,
) -> Option<(u64, f32)> {
    own.side?;
    own.sector?;
    let mut best = None;
    let mut distance = f32::MAX;
    for c in candidates {
        if c.seen.side.is_none()
            || c.friendly
            || (c.pilot != 2 && c.pilot < 10)
            || !wingman::can_see(own, &c.seen, rocks)
        {
            continue;
        }
        let d2 = (c.seen.position - charge.position).length_squared();
        if d2 < radius * radius && d2 < distance {
            best = Some(c.seen.handle);
            distance = d2;
        }
    }
    best.map(|id| (id, distance.sqrt()))
}
/// C# UpdateWingmanDefend. `current` is the live AttackTarget row and velocity;
/// `candidates` excludes self and uses live sector membership. No random draws.
#[allow(clippy::too_many_arguments)]
pub fn tick(
    s: &mut Support,
    slots: &mut Slots,
    own: &Own,
    charge: Option<Charge>,
    current: Option<(&Seen, Vector)>,
    damaging_primary: bool,
    candidates: &[Candidate],
    rocks: &[SightBody],
) -> Option<Chat> {
    let charge = charge.filter(|c| s.defend == Some(c.handle))?;
    if slots.check_cooldown > 0 {
        slots.check_cooldown -= 1;
        return None;
    }
    let chat = evaluate(
        s,
        slots,
        own,
        charge,
        current,
        damaging_primary,
        candidates,
        rocks,
    );
    // Setters reset this during the decision; native writes 200 AFTER them.
    slots.check_cooldown = 200;
    chat
}
#[allow(clippy::too_many_arguments)]
fn evaluate(
    s: &mut Support,
    slots: &mut Slots,
    own: &Own,
    charge: Charge,
    current: Option<(&Seen, Vector)>,
    damaging_primary: bool,
    candidates: &[Candidate],
    rocks: &[SightBody],
) -> Option<Chat> {
    if charge.sector != own.sector {
        attack(s, slots, None);
        return None;
    }
    let valid = current.filter(|(t, _)| {
        s.attack == Some(t.handle)
            && !t.dead
            && !t.docked
            && t.sector == own.sector
            && own.side.is_some()
            && t.side.is_some()
            && t.side != own.side
    });
    let Some((target, velocity)) = valid else {
        attack(s, slots, None);
        if !damaging_primary {
            return None;
        }
        let (threat, distance) = nearest(own, charge, candidates, rocks, 1500.0)?;
        attack(s, slots, Some(threat));
        return Some(Chat::Acquire {
            threat,
            charge: charge.handle,
            distance,
        });
    };
    let distance = (charge.position - target.position).length();
    let mut should_return = distance > 3500.0;
    if !should_return && distance > 2200.0 {
        if let Some((threat, near)) = nearest(own, charge, candidates, rocks, 2500.0)
            && near < distance - 1000.0
        {
            attack(s, slots, Some(threat));
            return Some(Chat::Switch {
                threat,
                charge: charge.handle,
                distance: near,
            });
        }
        let to_charge = charge.position - own.position;
        let len = to_charge.length();
        let direction = if len > 1e-6 {
            to_charge / len
        } else {
            Vector::ZERO
        };
        should_return = (direction.0[0] * velocity.0[0]
            + direction.0[1] * velocity.0[1]
            + direction.0[2] * velocity.0[2])
            < -30.0;
    }
    if should_return {
        attack(s, slots, None);
        return Some(Chat::Return {
            charge: charge.handle,
        });
    }
    None
}
