//! Ship.NativeGotoPlan adapter, Ship.ApplyNpcAutopilot travel and P172 ripcord
//! intent. H43 owns the actual ship/equipment; H44 owns routing/transfers/RNG.
//! H46 supplies job goals; H56 supplies admitted orders. No hidden world copies.
use super::{
    legacy,
    native::{self, Cluster, Edge, Mover, Obstacle, Options, PathScratch, Target, Waypoints},
    neutral,
};
use crate::{
    sim::{
        dock::{
            Ship, World,
            approach::{Bay, Turn},
        },
        motion::{HullStats, Vector, buttons},
        transit::{self, Transit},
    },
    visibility::math::{self, SightBody},
};

pub fn mover(ship: &Ship, ga: [f32; 4]) -> Mover {
    let h = HullStats::from_hull(&ship.equipment.hull, ga);
    let k = &ship.equipment.kinematics;
    Mover {
        position: ship.position,
        velocity: k.velocity,
        orientation: k.orientation,
        radius: 0.5 * ship.equipment.hull.length.value(),
        turn: Turn {
            mass: h.mass,
            max_speed: h.max_speed,
            max_yaw: h.max_turn_rates[0],
            max_pitch: h.max_turn_rates[1],
            torque_yaw: h.turn_torques[0],
            torque_pitch: h.turn_torques[1],
            rate_yaw: k.turn_rates[0],
            rate_pitch: k.turn_rates[1],
            thrust: h.thrust,
        },
        max_roll: h.max_turn_rates[2],
        torque_roll: h.turn_torques[2],
        rate_roll: k.turn_rates[2],
        experimental: false,
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Visibility {
    pub side: Option<i16>,
    pub owner: Option<i16>,
    pub side_seen: bool,
    pub parent: bool,
    pub sector: Option<i16>,
    pub target_sector: i16,
    pub position: Vector,
    pub radius: f32,
    pub signature: f32,
    pub signature_scale: f32,
    pub scanner: f32,
    pub flag: bool,
}
/// Ship.NativeCanSee: own/side-seen precedes personal range and LOS. Target
/// death/dock checks are independent; wrap with target_present for ship targets.
pub fn can_see(mover: &Mover, v: Visibility, rocks: &[SightBody]) -> bool {
    if v.side.is_none() || v.owner == v.side || v.side_seen {
        return true;
    }
    if v.parent || v.sector != Some(v.target_sector) {
        return false;
    }
    if v.flag {
        return true;
    }
    let signature = if v.owner.is_some() && v.signature_scale > 0.0 {
        v.signature / v.signature_scale
    } else {
        v.signature
    };
    let r = math::detection_radius(mover.radius, v.scanner, v.radius, signature);
    let mut d = mover.orientation.times_inverse(mover.position - v.position);
    if d.0[2] < 0.0 {
        d.0[2] *= 4.0;
    }
    d.length_squared() <= r * r
        && math::line_of_sight_exist(mover.position, SightBody::new(v.position, v.radius), rocks)
}
pub fn target_present(dead: bool, docked: bool, visible: bool) -> bool {
    !dead && !docked && visible
}
/// ResetWaypoint / TryNativeTarget, shipIGC.cpp:3990-4151. Repair goals use
/// Goto; Pickup uses Enter. A typed Goto ship can enter a carrier regardless
/// of friendliness, whereas a station additionally requires the friendly gate.
pub fn goto_objective(
    kind: native::Kind,
    our_capabilities: i16,
    target_capabilities: i16,
    friendly: bool,
) -> native::Objective {
    let enter = match kind {
        native::Kind::Warp => true,
        native::Kind::Ship => our_capabilities & 0x10 != 0 && target_capabilities & 0x400 != 0,
        native::Kind::Station => {
            friendly
                && target_capabilities
                    & (if our_capabilities & 0x80 != 0 {
                        0x20
                    } else {
                        0x1000
                    })
                    != 0
        }
        _ => false,
    };
    if enter {
        native::Objective::Enter
    } else {
        native::Objective::Goto
    }
}
pub fn builder_objective(pilot: u8, axis: Vector) -> native::Objective {
    if pilot == 6 && axis.length_squared() > 0.25 {
        native::Objective::Enter
    } else {
        native::Objective::Goto
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Completion {
    #[default]
    Other,
    Waypoint,
    Cluster,
}
#[derive(Clone, Copy, Debug)]
pub struct Input<'a> {
    pub native: bool,
    pub npc: bool,
    pub autopilot: bool,
    pub ga: [f32; 4],
    pub now: f64,
    /// Already resolved live target, including native objective and Present.
    /// Legacy Goto orders retain their issued point; native uses live geometry.
    pub target: Option<Target>,
    pub completion: Completion,
    pub bays: &'a [Bay],
    /// Some(bay preference) means original TryDockApproach succeeded, including
    /// a class with zero selected bays; None means legacy centre-flight fallback.
    pub legacy_dock: Option<i32>,
    pub obstacles: &'a [Obstacle],
    pub ripcord_obstacles: &'a [Obstacle],
    /// Native IsFriendlyCluster includes recursively friendly territory. H50
    /// supplies warp visibility/view; H46 owns territory construction.
    pub clusters: &'a [Cluster],
    pub view: u64,
    pub allow_ripcord: bool,
}
pub trait Site: transit::Site {
    fn completed(&mut self, _world: &mut World, _ship: u64) {}
    fn planned(&mut self, _ship: u64, _result: native::Result, _navigation: &Navigation) {}
}
pub struct Noop;
impl Site for Noop {}
impl transit::Site for Noop {}
#[derive(Default)]
pub struct Scratch {
    pub path: PathScratch,
    pub transit: transit::Scratch,
    edges: Vec<Edge>,
    queue: Vec<(i16, i32)>,
    visited: Vec<i16>,
}
impl Scratch {
    pub fn with_capacity(edges: usize, clusters: usize) -> Self {
        Self {
            path: PathScratch::with_capacity(edges, clusters),
            transit: transit::Scratch::default(),
            edges: Vec::with_capacity(edges),
            queue: Vec::with_capacity(clusters),
            visited: Vec::with_capacity(clusters),
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Navigation {
    pub waypoints: Waypoints,
    pub want_boost: bool,
    pub view: u64,
    pub intended: i16,
    rip_key: Option<(i16, i16)>,
    pub rip_anchor: Option<i16>,
    pub retry_at: f64,
    pub pending_ripcord: Option<i16>,
    rearm_legacy: bool,
}
impl Default for Navigation {
    fn default() -> Self {
        Self {
            waypoints: Waypoints::default(),
            want_boost: false,
            view: 0,
            intended: -1,
            rip_key: None,
            rip_anchor: None,
            retry_at: f64::NEG_INFINITY,
            pending_ripcord: None,
            rearm_legacy: false,
        }
    }
}
impl Navigation {
    /// Legacy SetGoto rearms navigation/ripcord caches but does not reset the
    /// independent native Waypoints value. Training plan translation does.
    pub fn new_order(&mut self) {
        self.rip_key = None;
        self.rearm_legacy = true;
    }
    pub fn reset(&mut self) {
        self.waypoints.reset();
        self.new_order();
    }
    /// Called at the existing H36 plot boundary, before H35 ExecuteMove. The
    /// returned native result is an observation; controls write the actual H40
    /// equipment that H35 consumes. Combat-target plotting is a separate leg.
    pub fn plot(
        &mut self,
        world: &mut World,
        id: u64,
        transit: &mut Transit,
        input: Input<'_>,
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) -> Option<native::Result> {
        let ship = world.ship(id)?;
        if ship.station.is_some()
            || ship.sector.is_none()
            || !input.npc && input.target.is_none() && !input.autopilot
        {
            return None;
        }
        let sector = ship.sector.unwrap();
        let mover = mover(ship, input.ga);
        let elapsed = input.now - ship.equipment.last_update;
        let dt = if elapsed < 0.001 { 0.001 } else { elapsed } as f32;
        let previous = ship.equipment.inputs.controls;
        let back = ship.equipment.hull.back_multiplier.value();
        let pilot = ship.pilot_type;
        world.ship_mut(id).unwrap().equipment.state_m &= !buttons::MOVE;
        let mut active = input.target.is_some();
        let mut target = input.target.unwrap_or_default();
        if input.completion == Completion::Cluster && active && target.cluster == sector {
            site.completed(world, id);
            if input.native {
                active = false;
                target = Target::default();
            } else {
                return None;
            }
        }
        let refresh = input.native && active && self.waypoints.refresh(sector, &target);
        if input.native && !active {
            self.waypoints.reset();
        }
        if input.native && active && self.waypoints.mask == 0 && target.kind == native::Kind::Warp {
            let s = world.ship_mut(id).unwrap();
            s.equipment.inputs.controls = neutral();
            s.equipment.state_m &=
                !(buttons::MOVE | buttons::AFTERBURNER | buttons::COAST | 0xc000);
            if self.want_boost {
                s.equipment.state_m |= buttons::AFTERBURNER;
            }
            site.completed(world, id);
            return None;
        }
        // Native resets intended before resolving a target. Legacy Dodge owns
        // the tick before intended is reset, preserving its previous value.
        if input.native {
            self.intended = -1;
        } else if let Some(goal) = legacy::dodge_goal(&mover, input.obstacles) {
            world.ship_mut(id).unwrap().equipment.inputs.controls =
                legacy::steer(&mover, goal, 60.0, 420.0, true, previous);
            return None;
        } else {
            self.intended = -1;
        }
        let boost_target = target.position;
        let mut reachable = active && (!input.native || target.present);
        let mut warp_goal = false;
        if reachable && target.cluster != sector {
            if input.allow_ripcord
                && self.try_ripcord(
                    world,
                    id,
                    transit,
                    target.cluster,
                    input.now,
                    &mover,
                    input.ripcord_obstacles,
                    scratch,
                    site,
                )
            {
                return None;
            }
            if input.native {
                if refresh
                    || if transit.seen_routing {
                        self.view != input.view
                    } else {
                        self.waypoints.warp_id < 0
                    }
                {
                    scratch.edges.clear();
                    for &w in &transit.warps {
                        if let Some(to) = w.destination {
                            scratch.edges.push(Edge {
                                from: w.sector,
                                to,
                                warp_id: w.id,
                                position: w.position.unwrap_or_default(),
                                visible: site.can_see_warp(world, id, w),
                            });
                        }
                    }
                    let coward = pilot < 9;
                    let mut first = native::find_path(
                        sector,
                        target.cluster,
                        mover.position,
                        coward,
                        &scratch.edges,
                        input.clusters,
                        &mut scratch.path,
                    );
                    if coward && first < 0 {
                        first = native::find_path(
                            sector,
                            target.cluster,
                            mover.position,
                            false,
                            &scratch.edges,
                            input.clusters,
                            &mut scratch.path,
                        );
                    }
                    self.waypoints.set_warp(first);
                    self.view = input.view;
                }
                if let Some(w) = transit
                    .warp(self.waypoints.warp_id)
                    .filter(|w| w.sector == sector)
                {
                    self.intended = w.id;
                    target = Target {
                        key: 5 * 65536 + w.id as u16 as i32,
                        cluster: sector,
                        kind: native::Kind::Warp,
                        objective: native::Objective::Enter,
                        position: w.position.unwrap_or_default(),
                        radius: w.radius,
                        warp_destination: w.destination.unwrap_or(-1),
                        ..Target::default()
                    };
                } else {
                    reachable = false;
                }
            } else {
                if self.rearm_legacy {
                    rearm_route(transit, id);
                    self.rearm_legacy = false;
                }
                if let Some(goal) = transit.approach(
                    world,
                    id,
                    target.cluster,
                    input.view,
                    &mut scratch.transit,
                    site,
                ) {
                    self.intended = transit.flight(id).unwrap().intended;
                    target.position = goal;
                    warp_goal = true;
                } else {
                    reachable = false;
                }
            }
        }
        if let Some(f) = transit.flight_mut(id) {
            f.intended = self.intended;
        }
        if input.native {
            let r = native::execute(
                &mover,
                &target,
                if reachable && target.kind != native::Kind::Warp {
                    &input.bays[..input.bays.len().min(64)]
                } else {
                    &[]
                },
                input.obstacles,
                Options {
                    dt,
                    back,
                    want_boost: self.want_boost && active,
                    dodge: true,
                    active: reachable,
                    pending: active,
                    boost_target: Some(boost_target),
                },
            );
            site.planned(id, r, self);
            let ship = world.ship_mut(id).unwrap();
            ship.equipment.inputs.controls = r.controls;
            ship.equipment.state_m = (ship.equipment.state_m
                & !(buttons::MOVE | buttons::AFTERBURNER | buttons::COAST | 0xc000))
                | r.buttons;
            if active {
                self.want_boost = r.want_boost;
            }
            if r.done && reachable {
                self.waypoints.reset();
                site.completed(world, id);
            }
            Some(r)
        } else {
            if !reachable {
                return None;
            }
            if !warp_goal && let Some(preference) = input.legacy_dock {
                let (controls, buttons) = legacy::dock(
                    &mover,
                    target.position,
                    target.radius,
                    input.bays,
                    preference,
                    super::max(
                        (input.now - world.ship(id).unwrap().equipment.last_update) as f32,
                        0.001,
                    ),
                    back,
                );
                let ship = world.ship_mut(id).unwrap();
                ship.equipment.inputs.controls = controls;
                ship.equipment.state_m = (ship.equipment.state_m & !buttons::MOVE) | buttons;
                return None;
            }
            if input.completion == Completion::Waypoint
                && !warp_goal
                && (target.position - mover.position).length() <= 60.0
            {
                site.completed(world, id);
                return None;
            }
            world.ship_mut(id).unwrap().equipment.inputs.controls =
                legacy::steer(&mover, target.position, 60.0, 420.0, !warp_goal, previous);
            None
        }
    }
    #[allow(clippy::too_many_arguments)] // original planner/owner boundary facts
    fn try_ripcord(
        &mut self,
        world: &mut World,
        id: u64,
        transit: &mut Transit,
        to: i16,
        now: f64,
        mover: &Mover,
        obstacles: &[Obstacle],
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) -> bool {
        let Some(ship) = world.ship(id) else {
            return false;
        };
        let Some(from) = ship.sector else {
            return false;
        };
        if !transit.sectors.iter().any(|s| s.0 == to) {
            return false;
        }
        if transit
            .flight(id)
            .and_then(|f| f.ripcord)
            .is_some_and(|a| a.sector == to)
        {
            self.pending_ripcord = None;
            return true;
        }
        if self.rip_key != Some((from, to)) {
            self.rip_key = Some((from, to));
            self.retry_at = f64::NEG_INFINITY;
            self.rip_anchor = if ship.equipment.hull.habm_capabilities.0 & 0x20 != 0 || from == to {
                None
            } else {
                find_ripcord_station(world, transit, from, to, ship.side, scratch)
            };
        }
        if self.rip_anchor.is_none() {
            self.pending_ripcord = None;
            return false;
        }
        if now < self.retry_at {
            self.pending_ripcord = Some(to);
            return true;
        }
        if safe_to_ripcord(
            mover,
            transit.ripcord_speed(world, id).unwrap_or(0.0),
            obstacles,
        ) {
            self.pending_ripcord = None;
            self.retry_at = f64::NEG_INFINITY;
            transit.request_core(world, id, Some(to), site);
            world.ship_mut(id).unwrap().equipment.state_m =
                (world.ship(id).unwrap().equipment.state_m | transit::DRONE_RIP) & !0x2000;
        } else {
            self.pending_ripcord = Some(to);
            self.retry_at = now + 5.0;
        }
        true
    }
}
/// shipIGC.cpp:4204-4228. The original scan includes probes, fast enemy mines
/// and Ignore-filtered ships, supplied separately from travel's target skips.
pub fn safe_to_ripcord(mover: &Mover, time: f32, obstacles: &[Obstacle]) -> bool {
    let speed2 = mover.velocity.length_squared();
    if speed2 < 1.0 {
        return true;
    }
    let speed = speed2.sqrt();
    let k = mover.turn.thrust / (mover.turn.max_speed * mover.turn.mass);
    let distance = if k > 0.0 {
        speed * (1.0 - (-k * time).exp()) / k
    } else {
        speed * time
    };
    let horizon = 1.0 + distance / speed;
    !obstacles.iter().any(|o| {
        if o.ignore
            || matches!(o.kind, native::Kind::Warp | native::Kind::Point)
            || o.kind == native::Kind::Mine && speed2 <= 2500.0
        {
            return false;
        }
        let r = o.radius + (mover.radius + 1.0);
        let dp = o.position - mover.position;
        let t = if dp.length_squared() > r * r {
            native::solve_for_impact(dp, o.velocity - mover.velocity, 0.0, r).0
        } else {
            0.0
        };
        t <= horizon
    })
}
fn find_ripcord_station(
    world: &World,
    transit: &Transit,
    from: i16,
    to: i16,
    side: Option<i16>,
    s: &mut Scratch,
) -> Option<i16> {
    let distance = hop_distance(transit, from, to, s);
    s.queue.clear();
    s.visited.clear();
    s.queue.push((to, 0));
    s.visited.push(to);
    let mut head = 0;
    while head < s.queue.len() {
        let (cluster, depth) = s.queue[head];
        head += 1;
        if depth > 0 && distance.saturating_sub(depth) <= 1 {
            return None;
        }
        if world.stations.iter().any(|st| {
            !st.dead && st.sector == cluster && Some(st.side) == side && st.capabilities & 8 != 0
        }) {
            return Some(cluster);
        }
        for w in transit.warps.iter().filter(|w| w.sector == cluster) {
            if let Some(dest) = w.destination
                && !s.visited.contains(&dest)
            {
                s.visited.push(dest);
                s.queue.push((dest, depth + 1));
            }
        }
    }
    None
}
fn hop_distance(transit: &Transit, from: i16, to: i16, s: &mut Scratch) -> i32 {
    if from == to {
        return 0;
    }
    s.queue.clear();
    s.visited.clear();
    s.queue.push((from, 0));
    s.visited.push(from);
    let mut head = 0;
    while head < s.queue.len() {
        let (sector, depth) = s.queue[head];
        head += 1;
        for w in transit.warps.iter().filter(|w| w.sector == sector) {
            if let Some(dest) = w.destination
                && !s.visited.contains(&dest)
            {
                if dest == to {
                    return depth + 1;
                }
                s.visited.push(dest);
                s.queue.push((dest, depth + 1));
            }
        }
    }
    i32::MAX
}
/// SetGoto invalidates the legacy route even when its sector key is identical.
/// H44 keeps its approach cache private. Re-register the same identity through
/// its public API, preserving EVERY public transit field and clearing only the
/// private navigation cache initialized by Flight::new. No membership, peer,
/// resource, handshake or ripcord state changes; no foreign accessor is needed.
fn rearm_route(transit: &mut Transit, id: u64) {
    let Some(old) = transit.flight(id).copied() else {
        return;
    };
    let mut fresh = transit::Flight::new(old.id);
    fresh.npc = old.npc;
    fresh.warp_state = old.warp_state;
    fresh.next_warp = old.next_warp;
    fresh.arrival = old.arrival;
    fresh.intended = old.intended;
    fresh.guard_blocks = old.guard_blocks;
    fresh.ripcord = old.ripcord;
    fresh.time_left = old.time_left;
    fresh.ripcord_factor = old.ripcord_factor;
    fresh.flag = old.flag;
    fresh.command_probe = old.command_probe;
    fresh.goal = old.goal;
    fresh.layer_sector = old.layer_sector;
    transit.register(fresh);
}
