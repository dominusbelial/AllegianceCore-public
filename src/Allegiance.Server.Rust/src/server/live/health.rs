//! Static health phase glue. H41 exposes the station pool but no update method.
//! C# Server.Lifecycle.cs:994-1003 -> Core/Model/Sector.cs:3799-3805 ->
//! Core/Sim/Station.cs:709-725; native Igc/stationIGC.h:189-213.
//! Keep armor-first sequencing and each f32 multiplication/division intact.
use super::*;
impl State {
    pub(super) fn refresh_station_attributes(&mut self, sector: i16) {
        // Station.cs:234-269 reads side attributes at the damage call, before
        // this chunk's later regeneration pass. Research can change them first.
        for model in self
            .static_models
            .iter_mut()
            .filter(|s| s.kind == sight::StaticKind::Station && s.sector == sector)
        {
            let Some(ty) = model.station_type.and_then(|id| self.core.stations.get(id)) else {
                continue;
            };
            let sight::Health::Station(health) = &mut model.health else {
                continue;
            };
            let ga = model
                .side
                .and_then(|id| self.economy.side(id))
                .map_or([1.0; 25], |s| s.ga);
            health.max_armor = ty.max_armor_hit_points.value() * ga[4];
            health.max_shield = ty.max_shield_hit_points.value() * ga[6];
        }
    }
    pub(super) fn regenerate_stations(&mut self, sector: i16, dt: f32) {
        if dt <= 0.0 {
            return;
        }
        for model in self
            .static_models
            .iter_mut()
            .filter(|s| s.kind == sight::StaticKind::Station && s.sector == sector && s.live)
        {
            let Some(ty) = model.station_type.and_then(|id| self.core.stations.get(id)) else {
                continue;
            };
            let sight::Health::Station(h) = &mut model.health else {
                continue;
            };
            let ga = model
                .side
                .and_then(|id| self.economy.side(id))
                .map_or([1.0; 25], |s| s.ga);
            h.max_armor = ty.max_armor_hit_points.value() * ga[4];
            h.max_shield = ty.max_shield_hit_points.value() * ga[6];
            if h.armor != 1.0 {
                if ty.max_armor_hit_points.value() > 0.0 {
                    h.armor += dt * (ty.armor_regeneration.value() * ga[5]) / h.max_armor;
                    if h.armor > 1.0 {
                        h.armor = 1.0;
                    }
                }
            } else if h.shield != 1.0 && ty.max_shield_hit_points.value() != 0.0 {
                h.shield += dt * (ty.shield_regeneration.value() * ga[7]) / h.max_shield;
                if h.shield > 1.0 {
                    h.shield = 1.0;
                }
            }
            if let Some(station) = self
                .ships
                .stations
                .iter_mut()
                .find(|s| s.id == model.identity)
            {
                station.shield = h.shield;
            }
        }
    }
}

struct BoundsSite<'a> {
    offer: Option<(i16, i16)>,
    effects: &'a mut Vec<Effect>,
}
impl fire::DamageSite for BoundsSite<'_> {
    fn dealer(&self, _: u64) -> Option<fire::Dealer> {
        None
    }
    fn damaged(&mut self, e: fire::DamageEvent, _: &mut fire::Health, _: &mut f32) {
        self.effects.push(Effect::Damage {
            target: e.victim.id,
            result: fire::DamageResult::Hull,
            hit: e.hit,
        });
    }
    fn killed(
        &mut self,
        e: fire::DamageEvent,
        _: Option<fire::Dealer>,
        _: &mut fire::Health,
        _: &mut f32,
    ) {
        self.effects.push(Effect::Kill {
            victim: e.victim.id,
            credit: None,
            hit: e.hit,
            offer: self.offer,
        });
        self.effects.push(Effect::Damage {
            target: e.victim.id,
            result: fire::DamageResult::Killed,
            hit: e.hit,
        });
    }
}
impl State {
    // Sector.cs:1040-1055; clusterIGC.cpp:162-198,231. This is cold
    // participant projection; H41 retains both damage arithmetic bodies.
    pub(super) fn prepare_cost(&mut self, delta: f32) {
        self.crowding_cost = 0.0;
        if !self.crowding || !self.ships.started {
            return;
        }
        let fc = &self.core.base.constants.float_constants;
        let mut cost = fc[37].value();
        for &id in self.ships.members(self.active_sector) {
            let Some(ship) = self.ships.ship(id).filter(|s| s.station.is_none()) else {
                continue;
            };
            cost += fc[if ship.pilot_type < 10 {
                35
            } else if ship.parent.is_some() {
                34
            } else if ship.has(dock::LIFE_POD) {
                33
            } else {
                36
            }]
            .value();
        }
        if cost > 0.0 {
            cost *= delta / fc[38].value();
        }
        self.crowding_cost = cost;
    }
    pub(super) fn environmental_damage(&mut self, e: stages::Event) -> bool {
        let Some(index) = self.actors.iter().position(|a| a.wire_id == e.object) else {
            return false;
        };
        let id = self.actors[index].identity;
        let Some(ship) = self
            .ships
            .ship(id)
            .filter(|s| s.station.is_none() && s.parent.is_none())
        else {
            return false;
        };
        if e.stage == "bounds" {
            let actor = &mut self.actors[index];
            let before = actor.health.fraction;
            actor.health.fraction = ship.fraction;
            let mut shield = ship.equipment.shield_fraction;
            let fc = &self.core.base.constants.float_constants;
            let first_effect = self.effects.len();
            let warning = fire::out_of_bounds(
                &mut actor.health,
                &mut shield,
                fire::Victim {
                    id,
                    mission: self.key.incarnation,
                    side: ship.side,
                },
                ship.position,
                e.time,
                e.delta as f32,
                fc[0].value(),
                fc[1].value(),
                fc[2].value(),
                &mut BoundsSite {
                    offer: actor.treasure.pending_offer,
                    effects: &mut self.effects,
                },
            );
            if warning {
                actor.warning |= 1;
            }
            let ship = self.ships.ship_mut(id).unwrap();
            ship.fraction = actor.health.fraction;
            ship.equipment.shield_fraction = shield;
            // C# Ship.ReceiveDamage raises KillShipEvent for the out-of-bounds
            // death too (Sector.cs:1040-1055), so the host's root-ship loot
            // block runs before the bounds pass leaves this ship.
            if before > 0.0 && actor.health.fraction <= 0.0 {
                self.kill_drops(id, e.time);
            }
            let killed = self.effects[first_effect..]
                .iter()
                .any(|e| matches!(e,Effect::Kill{victim,..} if *victim==id));
            if killed {
                self.actors[index].killing_hit = super::death::HitSource {
                    kind: 6,
                    damage_type: fire::COLLISION_DAMAGE,
                    time: e.time,
                    source: -1,
                    weapon_kind: 0,
                };
                self.host_death(id);
                return self.host.is_some();
            }
        } else if self.crowding && self.crowding_cost > 0.0 && ship.pilot_type >= 10 && !ship.dead()
        {
            self.actors[index].warning |= 2;
            let shield = ship
                .equipment
                .parts
                .iter()
                .find(|p| {
                    p.equipment == crate::data::core_parts::Equipment::Shield && p.mount_id == 0
                })
                .and_then(|p| p.shield_type)
                .map(|p| p.max_strength * ship.equipment.env.ga[1]);
            let hit = fire::crowding_hit(
                self.crowding_cost,
                self.actors[index].health.max_hp,
                shield,
                e.time,
                ship.position,
            );
            self.pending_hit = Some((8, -1, 0));
            return self.receive(id, hit) == fire::DamageResult::Killed && self.host.is_some();
        }
        false
    }
}
