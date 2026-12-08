use super::{DamageEvent, DamageResult, DamageRules, DealerKind, Hit, Victim};

/// Static recipients have their own native damage rules. In particular a
/// station without shield eligibility is immune; it must not use ship leakage.
#[derive(Clone, Copy, Debug)]
pub struct StationHealth {
    pub armor: f32,
    pub shield: f32,
    pub max_armor: f32,
    pub max_shield: f32,
    pub armor_defense: u8,
    pub shield_defense: u8,
    pub pedestal: bool,
    pub destruction_recorded: bool,
}
pub trait StationDamageSite {
    fn allied(&self, _a: Option<i16>, _b: Option<i16>) -> bool {
        false
    }
    fn damaged(&mut self, _station: &mut StationHealth, _event: DamageEvent) {}
    fn record_destruction(&mut self, _event: DamageEvent) {}
}
impl StationHealth {
    /// Igc/stationIGC.cpp:116-208; C# Station.cs:488-610. The callback occurs
    /// only after shield eligibility and before absorption; max shield is read
    /// after that synchronous callback. No station kill notification here: its
    /// collision/blast owner removes it, then notifies the host.
    pub fn receive(
        &mut self,
        victim: Victim,
        mut hit: Hit,
        rules: DamageRules<'_>,
        site: &mut impl StationDamageSite,
    ) -> DamageResult {
        if self.pedestal {
            return DamageResult::None;
        }
        if let Some(d) = hit.launcher
            && hit.amount >= 0.0
            && !rules.friendly_fire
            && ((victim.side.is_some() && victim.side == d.side)
                || site.allied(victim.side, d.side))
        {
            return DamageResult::None;
        }
        let max_armor = self.max_armor;
        let armor = rules.constant(hit.damage_type, self.armor_defense);
        if let Some(d) = hit.launcher
            && d.kind == DealerKind::Ship
        {
            hit.amount *= d.experience;
        }
        let mut result;
        if hit.amount < 0.0 {
            self.armor -= hit.amount * armor / max_armor;
            if self.armor > 1.0 {
                self.armor = 1.0;
            }
            result = DamageResult::None;
        } else {
            let shield = rules.constant(hit.damage_type, self.shield_defense);
            if shield != 0.0 && self.max_shield != 0.0 {
                result = DamageResult::Shield;
                let event = DamageEvent {
                    victim,
                    hit,
                    leakage: 0.0,
                };
                site.damaged(self, event);
                let max_shield = self.max_shield;
                let mut absorbed = hit.amount * shield / max_shield;
                if self.shield >= absorbed {
                    self.shield -= absorbed;
                } else {
                    if armor != 0.0 {
                        result = DamageResult::Hull;
                        absorbed -= self.shield;
                        if self.armor > 0.0 {
                            let damage = (absorbed * max_shield * armor) / (max_armor * shield);
                            self.armor -= damage;
                            if self.armor <= 0.0 {
                                self.armor = 0.0;
                                result = DamageResult::Killed;
                            }
                        }
                    }
                    self.shield = 0.0;
                }
            } else {
                result = DamageResult::None;
            }
        }
        if result == DamageResult::Killed && !self.destruction_recorded {
            self.destruction_recorded = true;
            site.record_destruction(DamageEvent {
                victim,
                hit,
                leakage: 0.0,
            });
        }
        result
    }
}
#[derive(Clone, Copy, Debug)]
pub struct AsteroidHealth {
    pub fraction: f32,
    pub max_hp: f32,
}
impl AsteroidHealth {
    /// Igc/asteroidigc.h:133-164. Matrix THEN experience, repair returns Hull,
    /// zero amount is inert and zero-HP data dies on a hit (C# port policy).
    pub fn receive(&mut self, mut hit: Hit, rules: DamageRules<'_>) -> DamageResult {
        hit.amount *= rules.constant(hit.damage_type, 0);
        if let Some(d) = hit.launcher
            && d.kind == DealerKind::Ship
        {
            hit.amount *= d.experience;
        }
        if hit.amount < 0.0 {
            if self.max_hp > 0.0 {
                let f = self.fraction - hit.amount / self.max_hp;
                self.fraction = if f.is_nan() || f < 1.0 { f } else { 1.0 };
            }
            return DamageResult::Hull;
        }
        if hit.amount == 0.0 {
            return DamageResult::Hull;
        }
        let old = self.fraction;
        self.fraction = if self.max_hp > 0.0 {
            self.fraction - hit.amount / self.max_hp
        } else {
            0.0
        };
        if self.fraction <= 0.0 {
            self.fraction = 0.0;
            if old > 0.0 {
                return DamageResult::Killed;
            }
        }
        DamageResult::Hull
    }
}
