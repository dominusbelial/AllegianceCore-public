//! Local wingman host facts. C# Ship.cs:2894-2920,8007-8038 and
//! Ship.NpcUpdates.cs:225-301; native shipIGC.h:2436-2459,
//! shipIGC.cpp:2463-2678. H46 owns target lifetime; H45 owns aim/controls.
use super::*;
use crate::sim::{
    jobs_support::wingman,
    motion::Controls,
    orders::{combat, legacy, native, navigation, slots},
    transit,
};

impl LiveWorld {
    /// Ship.NpcUpdates.cs:26-42; native shipIGC.cpp:2463-2678.
    /// Resolve the command's incarnation once, then retain it across warp legs.
    pub fn set_wingman_attack(&mut self, wire: i16, target: i16) -> bool {
        let Some(index) = self.state.actors.iter().position(|a| a.wire_id == wire) else {
            return false;
        };
        let Some(ship) = self.state.ships.ship(self.state.actors[index].identity) else {
            return false;
        };
        if !matches!(ship.pilot_type, 2 | 7) {
            return false;
        }
        let Some(target) = self.state.actor(target) else {
            return false;
        };
        let reference = slots::Reference {
            handle: target.identity,
            kind: slots::Type::Ship,
            wire_id: target.wire_id,
        };
        let actor = &mut self.state.actors[index];
        actor.support.slots.npc = true;
        actor.support.slots.pilot = ship.pilot_type;
        actor.support.slots.fraction = ship.fraction;
        actor.support.slots.last_update = ship.equipment.last_update;
        wingman::set_attack_order(
            &mut actor.support.job,
            &mut actor.support.slots,
            reference,
            &mut (),
        );
        actor.navigation.reset();
        if let Some(job) = self.state.jobs.job_mut(actor.identity) {
            job.plan = None;
            job.plan_command = -1;
            job.accepted = None;
            job.accepted_command = -1;
            job.mining_target = None;
            job.layer_target = None;
            job.builder_target = None;
            job.lay = None;
            job.goto = false;
        }
        true
    }
}

/// Terminal facts held by a surviving command reference. Membership retirement
/// does not retarget the native object reference to a reused wire ID.
/// C# Sector.cs:605-611 / native shipIGC.h:766-787; the C# retained Sector
/// after a live Terminate is an explicit port policy, not a new update loop.
pub(super) struct RetiredTarget {
    seen: wingman::Seen,
    velocity: Vector,
    visibility: usize,
}

impl State {
    /// Ship.TickOrder.cs:96-97, Ship.NpcUpdates.cs:133-183; native
    /// shipIGC.cpp:2707-2790. H55 owns the chase/reacquisition decisions.
    pub(super) fn wingman_travel(&mut self, index: usize, now: f64, warps: &[transit::Warp]) {
        let actor = &self.actors[index];
        let Some(ship) = self.ships.ship(actor.identity) else {
            return;
        };
        if !matches!(ship.pilot_type, 2 | 7)
            || !ship.flying()
            || ship.parent.is_some()
            || actor.support.slots.running_away
        {
            return;
        }
        let Some(own) = self.wingman_own(index) else {
            return;
        };
        let active = actor
            .support
            .job
            .active_wingman_target()
            .and_then(|id| self.wingman_seen(&own, id));
        let accepted = actor
            .support
            .job
            .accepted_attack
            .and_then(|id| self.wingman_seen(&own, id));
        let reacquire = accepted.as_ref().is_some_and(|t| {
            self.wingman_visible(&own, t)
                && wingman::is_wingman_enemy(
                    &own,
                    t,
                    sides_friendly(&self.sides, &self.allied_pairs, own.side, t.side),
                )
        });
        let reference = accepted.map(|t| slots::Reference {
            handle: t.handle,
            kind: slots::Type::Ship,
            wire_id: self.wire_for_identity(t.handle).unwrap(),
        });
        // Ship.NpcUpdates.cs:119-124: native registration order, ships first.
        // Static-target travel/priority remains gated until its own host proof.
        let priority = if actor.support.behaviour & 0xc0 != 0
            && actor.support.slots.time_ran_away + 10.0 <= now
        {
            let ga = ship
                .side
                .and_then(|s| self.economy.side(s))
                .map_or([1.0; 25], |s| s.ga);
            let mover = navigation::mover(ship, [ga[1], ga[0], ga[2], ga[3]]);
            self.ships
                .members(ship.sector.unwrap())
                .iter()
                .filter(|&&id| id != ship.id)
                .find_map(|&id| {
                    let t = self.wingman_seen(&own, id)?;
                    let target = combat::Target {
                        id,
                        position: t.position,
                        velocity: self.wingman_velocity(id),
                        radius: t.radius,
                        local: t.present,
                        enemy: wingman::is_wingman_enemy(
                            &own,
                            &t,
                            sides_friendly(&self.sides, &self.allied_pairs, own.side, t.side),
                        ),
                        visible: self.wingman_visible(&own, &t),
                        accepted: false,
                        investigate: false,
                    };
                    combat::priority(&mover, target, actor.support.behaviour).then_some((
                        id,
                        slots::Reference {
                            handle: id,
                            kind: slots::Type::Ship,
                            wire_id: self.wire_for_identity(id).unwrap(),
                        },
                    ))
                })
        } else {
            None
        };
        let support = &mut self.actors[index].support;
        support.slots.last_update = ship.equipment.last_update;
        let previous = support.job.goto;
        let result = wingman::travel_tick(
            &mut support.job,
            &mut support.slots,
            &mut support.behaviour,
            &mut (),
            &own,
            active.as_ref(),
            reference,
            reacquire,
            warps,
            priority,
            now,
        );
        if previous != support.job.goto {
            self.actors[index].navigation.reset();
        }
        if let Some(id) = result.priority {
            let text = format!("Attacking {}", self.wire_for_identity(id).unwrap());
            let encoded =
                crate::session::social::wire::chat_message(-1, 5, 0, 1337, 0, false, 0, 0, &text);
            self.side_send(own.side.unwrap(), &encoded);
        }
    }
    pub(super) fn retain_ai_target(&mut self, index: usize) {
        let actor = &self.actors[index];
        if !self.actors.iter().any(|a| {
            a.support.job.active_wingman_target() == Some(actor.identity)
                || a.support.job.accepted_attack == Some(actor.identity)
        }) {
            return;
        }
        let own = wingman::Own {
            sector: None,
            side: None,
            position: Vector::ZERO,
            radius: 0.0,
            scanner: 0.0,
        };
        if let Some(seen) = self.wingman_seen(&own, actor.identity) {
            self.retired_ai.insert(
                actor.identity,
                RetiredTarget {
                    seen,
                    velocity: self
                        .ships
                        .ship(actor.identity)
                        .unwrap()
                        .equipment
                        .kinematics
                        .velocity,
                    visibility: actor.visibility,
                },
            );
        }
    }
    fn wingman_velocity(&self, id: u64) -> Vector {
        self.ships
            .ship(id)
            .map(|s| s.equipment.kinematics.velocity)
            .or_else(|| self.retired_ai.get(&id).map(|t| t.velocity))
            .unwrap_or(Vector::ZERO)
    }
    fn actor_name(&self, id: u64) -> String {
        let actor = self.actors.iter().find(|a| a.identity == id).unwrap();
        if !actor.name.is_empty() {
            return actor.name.clone();
        }
        if let Some(npc) = self.production.npcs.get(&id) {
            let name = npc
                .builder
                .and_then(|id| self.core.stations.get(id))
                .map(|s| s.builder_name.text())
                .or_else(|| self.core.drones.get(npc.drone).map(|d| d.name.text()))
                .unwrap_or_else(|| "Drone".into());
            return format!("{name}{}", actor.wire_id);
        }
        self.ships.ship(id).unwrap().equipment.hull.name.text()
    }
    fn wingman_own(&self, index: usize) -> Option<wingman::Own> {
        let ship = self.ships.ship(self.actors[index].identity)?;
        let ga = ship.side.and_then(|side| self.economy.side(side));
        Some(wingman::Own {
            sector: ship.sector,
            side: ship.side,
            position: ship.position,
            radius: ship.radius(),
            scanner: ship.equipment.hull.scanner_range.value() * ga.map_or(1.0, |s| s.ga[11]),
        })
    }
    fn wingman_seen(&self, own: &wingman::Own, id: u64) -> Option<wingman::Seen> {
        let Some(ship) = self.ships.ship(id) else {
            let retired = self.retired_ai.get(&id)?;
            let mut seen = retired.seen;
            seen.present = seen.sector == own.sector && !seen.docked;
            seen.side_known = own
                .side
                .is_some_and(|s| self.visibility[retired.visibility].seen_by_side(s));
            return Some(seen);
        };
        let actor = self.actors.iter().find(|a| a.identity == id)?;
        Some(wingman::Seen {
            handle: id,
            kind: wingman::Kind::Ship,
            present: ship.sector == own.sector && ship.station.is_none(),
            side: ship.side,
            side_known: own
                .side
                .is_some_and(|s| self.visibility[actor.visibility].seen_by_side(s)),
            flag: actor.treasure.flag.is_some(),
            signature: self.ship_signature(actor.wire_id)?,
            signature_scale: ship
                .side
                .and_then(|s| self.economy.side(s))
                .map_or(1.0, |s| s.ga[12]),
            radius: ship.radius(),
            position: ship.position,
            sector: ship.sector,
            dead: ship.dead(),
            docked: ship.station.is_some(),
            damageable: true,
        })
    }
    fn wingman_visible(&self, own: &wingman::Own, target: &wingman::Seen) -> bool {
        wingman::can_see(own, target, &[])
            && self
                .static_models
                .iter()
                .filter(|m| {
                    m.live && m.kind == sight::StaticKind::Rock && Some(m.sector) == own.sector
                })
                .all(|m| {
                    wingman::can_see(
                        own,
                        target,
                        &[crate::visibility::math::SightBody::new(
                            m.position, m.radius,
                        )],
                    )
                })
    }
    pub(super) fn wingman_default(&mut self, index: usize) {
        let actor = &self.actors[index];
        let Some(ship) = self.ships.ship(actor.identity) else {
            return;
        };
        let job = &actor.support.job;
        if ship.pilot_type != 2
            || !ship.flying()
            || ship.parent.is_some()
            || actor.support.slots.running_away
            || actor.support.slots.getting_ammo
            || job.goto.is_some()
            || job.has_repair_order()
            || job.defend.is_some()
            || job.attack.is_some()
            || job.attack_static.is_some()
            || self
                .jobs
                .job(ship.id)
                .is_some_and(|j| j.plan.is_some() || j.goto || j.running)
        {
            return;
        }
        let Some(own) = self.wingman_own(index) else {
            return;
        };
        let mut best = None;
        let mut distance = f32::MAX;
        for &id in self.ships.members(own.sector.unwrap_or(-1)) {
            if id == actor.identity {
                continue;
            }
            let Some(seen) = self.wingman_seen(&own, id) else {
                continue;
            };
            if seen.side.is_none()
                || sides_friendly(&self.sides, &self.allied_pairs, own.side, seen.side)
                || !self.wingman_visible(&own, &seen)
            {
                continue;
            }
            let d = (seen.position - own.position).length_squared();
            if d < distance {
                distance = d;
                best = Some(id);
            }
        }
        let Some(id) = best else {
            return;
        };
        let wire = self.wire_for_identity(id).unwrap();
        let support = &mut self.actors[index].support;
        support.slots.npc = true;
        support.slots.pilot = ship.pilot_type;
        support.slots.fraction = ship.fraction;
        support.slots.last_update = ship.equipment.last_update;
        wingman::set_attack_order(
            &mut support.job,
            &mut support.slots,
            slots::Reference {
                handle: id,
                kind: slots::Type::Ship,
                wire_id: wire,
            },
            &mut (),
        );
        if let Some(job) = self.jobs.job_mut(ship.id) {
            job.plan = None;
            job.plan_command = -1;
            job.accepted = None;
            job.accepted_command = -1;
            job.mining_target = None;
            job.layer_target = None;
            job.builder_target = None;
            job.lay = None;
        }
        // Native shipIGC.h:2441-2450; Server.Economy.cs:914-950.
        let text = format!("Attacking {}", self.actor_name(id));
        let encoded =
            crate::session::social::wire::chat_message(-1, 5, 0, 1337, 0, false, 0, 0, &text);
        self.side_send(own.side.unwrap(), &encoded);
    }
    pub(super) fn wingman_plot(
        &mut self,
        index: usize,
        event: stages::Event,
        obstacles: &[native::Obstacle],
        before: Controls,
    ) {
        let actor = &self.actors[index];
        let Some(ship) = self.ships.ship(actor.identity) else {
            return;
        };
        if !matches!(ship.pilot_type, 2 | 7)
            || actor.support.slots.running_away
            || actor.support.slots.getting_ammo
            || actor.support.job.has_repair_order()
        {
            return;
        }
        let Some(own) = self.wingman_own(index) else {
            return;
        };
        let remembered = actor.support.job.active_wingman_target();
        let target = actor
            .support
            .job
            .active_wingman_target()
            .and_then(|id| self.wingman_seen(&own, id));
        let target = target.map(|t| combat::Target {
            id: t.handle,
            position: t.position,
            velocity: self.wingman_velocity(t.handle),
            radius: t.radius,
            local: t.sector == own.sector,
            enemy: wingman::is_wingman_enemy(
                &own,
                &t,
                sides_friendly(&self.sides, &self.allied_pairs, own.side, t.side),
            ),
            visible: self.wingman_visible(&own, &t),
            accepted: actor.support.job.accepted_attack == Some(t.handle),
            investigate: false,
        });
        let ga = ship
            .side
            .and_then(|s| self.economy.side(s))
            .map_or([1.0; 25], |s| s.ga);
        let mover = navigation::mover(ship, [ga[1], ga[0], ga[2], ga[3]]);
        let weapon = ship
            .equipment
            .parts
            .iter()
            .find(|p| p.mount_id == 0 && p.weapon.is_some())
            .and_then(|p| self.core.base.parts.get(p.part_id))
            .and_then(|p| {
                let crate::data::core_parts::PartTail::Weapon(w) = &p.type_ else {
                    return None;
                };
                let projectile = self.core.projectiles.get(w.projectile_type_id)?;
                Some(combat::Weapon {
                    speed: projectile.speed.value(),
                    lifespan: projectile.lifespan.value()
                        * if w.c_ammo_per_shot == 0 { ga[15] } else { 1.0 },
                    ammo: w.c_ammo_per_shot != 0,
                    speed_ammo: ga[14],
                    absolute: projectile.absolute_f,
                })
            });
        let approach = target.filter(|t| t.local).map(|target| {
            legacy::attack(
                &mover,
                target,
                weapon,
                weapon.map_or(600.0, |w| w.speed * w.lifespan),
                obstacles,
                before,
            )
        });
        let input = combat::Input {
            target,
            weapon,
            missile: None,
            controls: approach
                .as_ref()
                .map_or(ship.equipment.inputs.controls, |a| a.controls),
            before_plot: before,
            state: ship.equipment.state_m,
            dt: (event.time - ship.equipment.last_update) as f32,
            dodged: approach.as_ref().is_some_and(|a| a.dodged),
            dodge_state: approach.as_ref().map_or(0, |a| a.dodge_state),
            defending: actor.support.job.defend.is_some(),
            priority: None,
        };
        let identity = actor.identity;
        let support = &mut self.actors[index].support;
        if target.is_none()
            && let Some(id) = remembered
        {
            wingman::release(&mut support.job, &mut support.slots, id);
        }
        support.slots.last_update = ship.equipment.last_update;
        support.combat.behaviour = support.behaviour;
        let output = support.combat.plot(&mover, &mut support.slots, input);
        if output.action == combat::Action::Release
            && let Some(target) = target
        {
            wingman::release(&mut support.job, &mut support.slots, target.id);
        }
        let ship = self.ships.ship_mut(identity).unwrap();
        ship.equipment.inputs.controls = output.controls;
        ship.equipment.state_m = output.state;
    }
}
