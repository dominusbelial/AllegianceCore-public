use super::{DamageClock, DamageTrack};
use crate::sim::motion::Vector;

pub const DAMAGE_MASK: u8 = 0x1f;
pub const NO_WARN: u8 = 0x20;
pub const NO_DEBRIS: u8 = 0x40;
pub const NO_FLARE: u8 = 0x80;
pub const COLLISION_DAMAGE: u8 = NO_WARN | NO_DEBRIS | NO_FLARE;
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(u8)]
pub enum DamageResult {
    Killed = 1,
    Hull = 2,
    Shield = 3,
    None = 4,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DealerKind {
    Ship,
    Station,
    Probe,
    Mine,
    Other,
}
#[derive(Clone, Copy, Debug)]
pub struct Dealer {
    pub id: u64,
    pub mission: u64,
    pub side: Option<i16>,
    pub kind: DealerKind,
    pub player: bool,
    pub experience: f32,
}
#[derive(Clone, Copy, Debug)]
pub struct Victim {
    pub id: u64,
    pub mission: u64,
    pub side: Option<i16>,
}
#[derive(Clone, Copy, Debug)]
pub struct Shield {
    pub max_strength: f32,
    pub defense: u8,
}
#[derive(Debug)]
pub struct Health {
    pub fraction: f32,
    pub max_hp: f32,
    pub defense: u8,
    /// Resolved ready shield only (first mounted shield part, fraction >=1).
    pub shield: Option<Shield>,
    pub threat_to_station: bool,
    pub track: DamageTrack,
}
#[derive(Clone, Copy, Debug)]
pub struct Hit {
    pub damage_type: u8,
    pub amount: f32,
    pub time: f64,
    pub position1: Vector,
    pub position2: Vector,
    pub launcher: Option<Dealer>,
}
#[derive(Clone, Copy, Debug)]
pub struct DamageEvent {
    pub victim: Victim,
    pub hit: Hit,
    pub leakage: f32,
}
/// Synchronous owner seam. A kill callback may re-hull/revive the victim before
/// ReceiveDamage returns; its return remains Killed. Igc/shipIGC.cpp:1312-1334.
pub trait DamageSite {
    fn dealer(&self, id: u64) -> Option<Dealer>;
    fn allied(&self, _a: Option<i16>, _b: Option<i16>) -> bool {
        false
    }
    fn incoming(&mut self, _event: DamageEvent) {}
    fn damaged(&mut self, _event: DamageEvent, _health: &mut Health, _shield_fraction: &mut f32) {}
    fn killed(
        &mut self,
        _event: DamageEvent,
        _credit: Option<Dealer>,
        _health: &mut Health,
        _shield_fraction: &mut f32,
    ) {
    }
    fn repaired(&mut self, _launcher: Dealer, _fraction: f32) {}
}
#[derive(Clone, Copy)]
pub struct DamageRules<'a> {
    pub matrix: Option<&'a [[f32; 20]; 20]>,
    pub shield_down: f32,
    pub friendly_fire: bool,
    pub clock: Option<DamageClock>,
}
impl DamageRules<'_> {
    pub fn constant(self, damage: u8, defense: u8) -> f32 {
        if let Some(m) = self.matrix
            && (damage & DAMAGE_MASK) < 20
            && defense < 20
        {
            let value = m[(damage & DAMAGE_MASK) as usize][defense as usize];
            // MathF.Max(value,0): propagates NaN, chooses positive zero.
            if value.is_nan() || value > 0.0 {
                value
            } else {
                0.0
            }
        } else {
            1.0
        }
    }
}

/// Shield then hull, track before absorption, full experience-scaled amount.
/// Native Igc/shipIGC.cpp:1211-1334, shieldIGC.cpp:140-195.
impl Health {
    pub fn receive(
        &mut self,
        shield_fraction: &mut f32,
        victim: Victim,
        mut hit: Hit,
        rules: DamageRules<'_>,
        site: &mut impl DamageSite,
    ) -> DamageResult {
        if let Some(launcher) = hit.launcher
            && hit.amount >= 0.0
            && !rules.friendly_fire
            && ((victim.side.is_some() && victim.side == launcher.side)
                || site.allied(victim.side, launcher.side))
        {
            return DamageResult::None;
        }
        let armor = rules.constant(hit.damage_type, self.defense);
        if let Some(launcher) = hit.launcher
            && launcher.kind == DealerKind::Ship
        {
            hit.amount *= launcher.experience;
        }
        if hit.amount > 0.0 {
            site.incoming(DamageEvent {
                victim,
                hit,
                leakage: 0.0,
            });
        }
        if hit.amount < 0.0 {
            self.fraction -= hit.amount * armor / self.max_hp;
            let mut restored = -hit.amount * armor / self.max_hp;
            if self.fraction > 1.0 {
                restored -= self.fraction - 1.0;
                self.fraction = 1.0;
            }
            if let Some(launcher) = hit.launcher
                && launcher.kind == DealerKind::Ship
                && victim.side.is_some()
                && victim.side == launcher.side
            {
                if self.threat_to_station {
                    restored *= 2.0;
                }
                site.repaired(launcher, restored);
            }
            return DamageResult::None;
        }
        if let Some(launcher) = hit.launcher
            && launcher.kind == DealerKind::Ship
            && launcher.mission == victim.mission
        {
            if let Some(clock) = rules.clock {
                self.track.synchronize(clock);
            } else {
                self.track.update_standalone(hit.time);
            }
            self.track.apply(launcher.id, hit.amount);
        }
        let mut leakage = if let Some(shield) = self.shield {
            apply_shield(
                shield_fraction,
                hit.amount,
                shield.max_strength,
                rules.constant(hit.damage_type, shield.defense),
                rules.shield_down,
            )
        } else {
            hit.amount
        };
        let old = self.fraction;
        let mut result = DamageResult::Shield;
        if leakage > 0.0 {
            leakage *= armor;
            self.fraction -= leakage / self.max_hp;
            result = DamageResult::Hull;
        }
        let event = DamageEvent {
            victim,
            hit,
            leakage,
        };
        if self.fraction > 0.0 {
            site.damaged(event, self, shield_fraction);
        } else {
            self.fraction = 0.0;
            if old > 0.0 {
                if let Some(clock) = rules.clock {
                    self.track.synchronize(clock);
                }
                let credit = self
                    .track
                    .buckets()
                    .first()
                    .and_then(|b| site.dealer(b.dealer))
                    .filter(|d| d.kind == DealerKind::Ship && d.mission == victim.mission)
                    .or(hit.launcher);
                site.killed(event, credit, self, shield_fraction);
                result = DamageResult::Killed;
            }
        }
        result
    }
}
/// Igc/shieldIGC.cpp:145-192. Return leakage in PRE-armor units; hull constant
/// applies once in Health.receive. Down shields still subtract absorbed amount.
pub fn apply_shield(
    fraction: &mut f32,
    mut amount: f32,
    strength: f32,
    dtm: f32,
    down: f32,
) -> f32 {
    amount *= dtm;
    if amount > 0.0 {
        let absorbed = amount / strength;
        let leakage = if *fraction <= down {
            amount / dtm
        } else {
            let useful = *fraction - down;
            if absorbed <= useful {
                0.0
            } else {
                (absorbed - useful) * strength / dtm
            }
        };
        *fraction = (*fraction - absorbed).clamp(0.0, 1.0);
        leakage
    } else {
        0.0
    }
}

/// Server.Combat.cs:1898-1917,2208-2229 / native FedSrv.CPP:11637-11670,
/// 11826-11861. The denominator includes same-side-excluded ship buckets even
/// if they left the mission or are allied/NPC; eligibility is checked AFTER it.
pub trait CreditSite: DamageSite {
    fn assist(&mut self, dealer: Dealer);
    fn partial_kill(&mut self, dealer: Dealer, share: f32);
}
pub fn award_assist(track: &DamageTrack, victim: Victim, site: &mut impl CreditSite) {
    for b in track.buckets().iter().skip(1) {
        if let Some(d) = site.dealer(b.dealer)
            && d.kind == DealerKind::Ship
            && d.mission == victim.mission
            && d.side != victim.side
            && !site.allied(d.side, victim.side)
            && d.player
        {
            site.assist(d);
            break;
        }
    }
}
pub fn award_partial_kills(track: &DamageTrack, victim: Victim, site: &mut impl CreditSite) {
    if victim.side.is_none() {
        return;
    }
    let mut total = 0.0;
    for b in track.buckets() {
        if let Some(d) = site.dealer(b.dealer)
            && d.kind == DealerKind::Ship
            && d.side.is_some()
            && d.side != victim.side
        {
            total += b.total;
        }
    }
    if total <= 0.0 {
        return;
    }
    for b in track.buckets() {
        if let Some(d) = site.dealer(b.dealer)
            && d.kind == DealerKind::Ship
            && d.mission == victim.mission
            && d.side.is_some()
            && d.side != victim.side
            && !site.allied(d.side, victim.side)
            && d.player
        {
            site.partial_kill(d, b.total / total);
        }
    }
}

/// Server credit eligibility precedes ejection/re-hull (FedSrv.CPP:11790-11915;
/// Server.Combat.cs:1888-1891). A lifepod never awards a side kill; ejection
/// still can. Assist traversal is independent of this gate in the C# oracle.
pub fn kill_credit(
    amount: f32,
    lifepod: bool,
    victim_side: Option<i16>,
    killer: Option<Dealer>,
    killer_side_exists: bool,
) -> bool {
    amount != 0.0 && !lifepod && killer_side_exists && killer.is_some_and(|d| d.side != victim_side)
}

/// Direct fractional universe-boundary damage bypasses shield, matrix and
/// damage-track credit. Igc/shipIGC.cpp:366-399; Ship.cs:9603-9625. The bool
/// tells the owner to set OutOfBounds warning. Synthetic zero constants skip it.
#[allow(clippy::too_many_arguments)]
pub fn out_of_bounds(
    health: &mut Health,
    shield: &mut f32,
    victim: Victim,
    position: Vector,
    now: f64,
    dt: f32,
    lens: f32,
    radius: f32,
    universe_radius: f32,
    site: &mut impl DamageSite,
) -> bool {
    let bound = universe_radius * radius * radius;
    if lens <= 0.0 || bound <= 0.0 {
        return false;
    }
    let [x, y, z] = position.0;
    let r2 = x * x + y * y + z * z / (lens * lens);
    if r2 <= bound {
        return false;
    }
    let amount = dt * (r2 - bound) / (50.0 * bound);
    let old = health.fraction;
    let value = health.fraction - amount;
    health.fraction = if value.is_nan() || value > 0.0 {
        value
    } else {
        0.0
    };
    let e = DamageEvent {
        victim,
        hit: Hit {
            damage_type: COLLISION_DAMAGE,
            amount,
            time: now,
            position1: position,
            position2: position * 2.0,
            launcher: None,
        },
        leakage: amount,
    };
    if health.fraction > 0.0 {
        site.damaged(e, health, shield);
    } else if old > 0.0 {
        site.killed(e, None, health, shield);
    }
    true
}

/// Host-owned counters and notifications remain synchronous. The H41 owner
/// decides credit; persistence, network projection and loot belong elsewhere.
pub trait KillCreditSite: CreditSite {
    fn add_kill(&mut self, dealer: Dealer);
    fn add_experience(&mut self, dealer: Dealer);
    fn side_kill(&mut self, dealer: Dealer);
}
#[derive(Clone, Copy, Debug)]
pub struct KillContext {
    pub amount: f32,
    pub lifepod: bool,
    pub killer_side_exists: bool,
}
/// Original Server.Combat.cs:1888-1968 order: assist independently, eligible
/// player kill, partial shares, non-allied experience, exactly one side kill.
pub fn award_death(
    track: &DamageTrack,
    victim: Victim,
    credit: Option<Dealer>,
    context: KillContext,
    site: &mut impl KillCreditSite,
) {
    award_assist(track, victim, site);
    if !kill_credit(
        context.amount,
        context.lifepod,
        victim.side,
        credit,
        context.killer_side_exists,
    ) {
        return;
    }
    let dealer = credit.expect("eligible credit has a dealer");
    if dealer.kind == DealerKind::Ship {
        if dealer.player {
            site.add_kill(dealer);
        }
        award_partial_kills(track, victim, site);
        if !site.allied(dealer.side, victim.side) {
            site.add_experience(dealer);
        }
    }
    site.side_kill(dealer);
}
/// Igc/shipIGC.h:1812-1818. C# seeds experience at zero (port policy).
pub fn experience_multiplier(experience: f32) -> f32 {
    1.0 + 0.5 * experience / (experience + 4.0)
}

/// Igc/shipIGC.cpp:408-423; Ship.cs:9787-9799. Sector cost already contains
/// elapsed time. The installed shield contributes even when it is not ready to
/// absorb; the owner supplies that raw installed strength separately. Docked,
/// parented, dead and NPC eligibility are the sector/stage owner's live gates.
pub fn crowding_hit(
    cost: f32,
    max_hp: f32,
    installed_shield: Option<f32>,
    time: f64,
    position: Vector,
) -> Hit {
    let mut maximum = max_hp;
    if let Some(shield) = installed_shield {
        maximum += shield;
    }
    Hit {
        damage_type: COLLISION_DAMAGE,
        amount: cost * maximum,
        time,
        position1: position,
        position2: Vector::ZERO,
        launcher: None,
    }
}
