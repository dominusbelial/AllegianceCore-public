//! RS-H46A NPC economy jobs. C# is authoritative; per-rule native anchors and
//! explicit C# policies are in docs/parity/rs-h46a-jobs-econ.csv.
//!
//! H43 owns ships/equipment and ordered membership, H45 owns navigation, H41
//! owns damage. This owner stores only jobs, rocks and construction envelopes.
//! Call preplot before H45, mining after docking, effects at H36's economy phase.
//! Host callbacks run synchronously; callbacks may retire later participants.
//! Handles are host generation-qualified identities, never bare wire IDs.
pub mod building;
pub mod layer;
pub mod mining;
pub mod selection;
use crate::sim::{dock, motion::Vector};
use building::{Building, StationType};

pub const MINER: u8 = 0;
pub const BUILDER: u8 = 6;
pub const LAYER: u8 = 5;
pub const UNLOAD: i16 = 1;
pub const LAND: i16 = 0x20;
pub const TELEPORT_UNLOAD: i16 = 0x800;

#[derive(Clone, Debug)]
pub struct Rock {
    pub id: u64,
    pub sector: i16,
    pub position: Vector,
    pub axis: Vector,
    pub radius: f32,
    pub capabilities: i16,
    pub ore: f32,
    pub ore_max: f32,
    pub fraction: f32,
    pub live: bool,
    pub effect: Option<u64>,
    pub last_reported: f32,
    pub pending_report: Option<f32>,
    pub replacement: Option<u64>,
}
impl Rock {
    pub fn mineable(&self) -> bool {
        self.capabilities & 1 != 0
    }
    /// Igc/asteroidigc.h:221-253; report only at strictly >3 ore movement.
    pub fn mine(&mut self, requested: f32) -> f32 {
        let granted;
        if self.ore < requested {
            granted = self.ore;
            self.ore = 0.0;
        } else {
            granted = requested;
            self.ore -= requested;
        }
        if (self.ore - self.last_reported).abs() > 3.0 {
            self.last_reported = self.ore;
            self.pending_report = Some(if self.ore_max <= 0.0 {
                0.0
            } else {
                crate::sim::orders::clamp(self.ore / self.ore_max, 0.0, 1.0)
            });
        }
        granted
    }
    /// Igc/asteroidigc.h:47-56; C# additionally clamps the regenerated pool.
    pub fn regenerate(&mut self, dt: f32, rate: f32) {
        if !self.mineable() || self.ore >= self.ore_max {
            return;
        }
        let gained = dt * rate * (self.ore_max - self.ore);
        self.ore = crate::sim::orders::min(self.ore_max, self.ore + gained);
    }
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct LayGoal {
    pub sector: i16,
    pub position: Vector,
    pub reach: f32,
}

#[derive(Clone, Debug)]
pub struct Job {
    pub ship: u64,
    pub ore: f32,
    pub mining_target: Option<u64>,
    pub mining: Option<u64>,
    pub is_mining: bool,
    pub departing: Option<u64>,
    pub builder_target: Option<u64>,
    pub layer_target: Option<u64>,
    pub lay: Option<LayGoal>,
    pub laid_type: Option<layer::Expendable>,
    pub build_type: Option<StationType>,
    pub plan: Option<u64>,
    pub plan_command: i16,
    pub accepted: Option<u64>,
    pub accepted_command: i16,
    pub goto: bool,
    pub running: bool,
    pub ripcording: bool,
    pub building: bool,
    pub drilling: bool,
    pub waits_for_build: bool,
    pub rate: f32,
    pub capacity: f32,
    pub value: f32,
    pub native: bool,
    pub layer_finished: bool,
}
impl Job {
    pub fn new(ship: u64) -> Self {
        Self {
            ship,
            ore: 0.0,
            mining_target: None,
            mining: None,
            is_mining: false,
            departing: None,
            builder_target: None,
            layer_target: None,
            lay: None,
            laid_type: None,
            build_type: None,
            plan: None,
            plan_command: -1,
            accepted: None,
            accepted_command: -1,
            goto: false,
            running: false,
            ripcording: false,
            building: false,
            drilling: false,
            waits_for_build: false,
            rate: 1.0,
            capacity: 90.0,
            value: 80.0,
            native: false,
            layer_finished: false,
        }
    }
}

#[derive(Clone, Copy, Debug)]
pub struct Edge {
    pub from: i16,
    pub to: i16,
}
#[derive(Clone, Copy, Debug)]
pub struct Side {
    pub id: i16,
    pub ally: Option<i16>,
}
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Event {
    LoadoutCleared {
        ship: u64,
    },
    Mine {
        ship: u64,
        rock: u64,
        amount: f32,
    },
    OreReport {
        rock: u64,
        fraction: f32,
    },
    Sale {
        ship: u64,
        side: i16,
        ore: f32,
        proceeds: f32,
    },
    BuildStarted {
        ship: u64,
        rock: u64,
        effect: u64,
    },
    BuildInterrupted {
        ship: u64,
        rock: u64,
        effect: u64,
    },
    BuildCompleted {
        ship: u64,
        rock: u64,
        station: u64,
    },
    Lay {
        ship: u64,
        expendable: layer::Expendable,
        now: f64,
    },
}

/// Owner seams avoid a second economy, weapon or navigation world. H48 treasury
/// credit and Payday callbacks, H42 object creation, and H49 station successor /
/// registration are supplied by the host, at their original synchronous sites.
pub trait Site {
    fn event(&mut self, _jobs: &mut Jobs, _world: &mut dock::World, _event: Event) {}
    fn friendly_cluster(&self, _world: &dock::World, _sector: i16, _side: i16) -> bool {
        true
    }
    fn take_cover(&mut self, _jobs: &mut Jobs, _world: &mut dock::World, _ship: u64) -> bool {
        false
    }
    /// H46b owns complaint clocks, text and their RNG draws. The economy owner
    /// preserves the call boundary without implementing that separate system.
    fn idle(&mut self, _jobs: &mut Jobs, _world: &mut dock::World, _ship: u64, _now: f64) {}
    fn crowded(&mut self, _jobs: &mut Jobs, _world: &mut dock::World, _ship: u64, _now: f64) {}
    fn credit(&mut self, _side: i16, _money: i64) {}
    fn payday(&mut self, _jobs: &mut Jobs, _world: &mut dock::World, _side: i16, _money: f32) {}
    /// H49 chooses the successor and registers the replacement in H43/H50.
    /// The default registers the requested type with the consumed rock's health.
    fn station_type(&mut self, requested: StationType, _side: i16) -> StationType {
        requested
    }
    fn station_created(
        &mut self,
        _jobs: &mut Jobs,
        _world: &mut dock::World,
        _station: u64,
        _rock: u64,
        _now: f64,
    ) {
    }
    /// H42 performs actual mine/probe creation, including its factory refusal.
    fn deploy(
        &mut self,
        _jobs: &mut Jobs,
        _world: &mut dock::World,
        _ship: u64,
        _kind: layer::Expendable,
        _now: f64,
    ) {
    }
    /// H41 owns kill effects (zero damage/no launcher after clearing parts).
    fn kill_layer(&mut self, _jobs: &mut Jobs, _world: &mut dock::World, _ship: u64, _now: f64) {}
}
impl Site for () {}

#[derive(Debug)]
pub struct Jobs {
    pub jobs: Vec<Job>,
    pub rocks: Vec<Rock>,
    pub effects: Vec<Building>,
    pub edges: Vec<Edge>,
    pub sides: Vec<Side>,
    pub next_effect: u64,
    pub next_station: u64,
    pub time_scale: f64,
}
impl Default for Jobs {
    fn default() -> Self {
        Self {
            jobs: Vec::new(),
            rocks: Vec::new(),
            effects: Vec::new(),
            edges: Vec::new(),
            sides: Vec::new(),
            next_effect: 1,
            next_station: 0,
            time_scale: 1.0,
        }
    }
}
impl Jobs {
    pub fn new() -> Self {
        Self::default()
    }
    /// The H41/H43 lifetime owner may remove the job after synchronous effect
    /// cancellation. Ordered removal keeps surviving job registration order.
    pub fn retire_job(&mut self, ship: u64) -> Option<Job> {
        self.jobs
            .iter()
            .position(|j| j.ship == ship)
            .map(|i| self.jobs.remove(i))
    }
    pub fn job(&self, ship: u64) -> Option<&Job> {
        self.jobs.iter().find(|j| j.ship == ship)
    }
    pub fn job_mut(&mut self, ship: u64) -> Option<&mut Job> {
        self.jobs.iter_mut().find(|j| j.ship == ship)
    }
    pub fn rock(&self, id: u64) -> Option<&Rock> {
        self.rocks.iter().find(|r| r.id == id)
    }
    pub fn rock_mut(&mut self, id: u64) -> Option<&mut Rock> {
        self.rocks.iter_mut().find(|r| r.id == id)
    }
    pub fn friendly(&self, a: Option<i16>, b: Option<i16>) -> bool {
        if a == b {
            return true;
        }
        let group = |id| {
            self.sides
                .iter()
                .find(|s| Some(s.id) == id)
                .and_then(|s| s.ally)
        };
        matches!((group(a), group(b)), (Some(x), Some(y)) if x == y)
    }
    pub fn register(&mut self, job: Job) {
        if let Some(j) = self.job_mut(job.ship) {
            *j = job;
        } else {
            self.jobs.push(job);
        }
    }
    /// Native single-commitment and C# parked-reservation paths distinguish an
    /// actual registered effect from the IsBuilding reservation flag.
    pub fn set_build(&mut self, ship: u64, rock: u64) -> bool {
        if self
            .effects
            .iter()
            .any(|e| e.builder == ship && !e.completed && !e.terminated)
        {
            return false;
        }
        let Some(j) = self.job_mut(ship) else {
            return false;
        };
        j.building = false;
        j.drilling = false;
        j.running = false;
        j.plan = None;
        j.plan_command = -1;
        j.goto = false;
        j.mining_target = None;
        j.layer_target = None;
        j.lay = None;
        j.builder_target = Some(rock);
        true
    }
    fn legal_station(&self, world: &dock::World, ship: u64, cid: i16, target: Option<u64>) -> bool {
        use crate::sim::orders::slots::{self, LegalTarget, Pilot, Shape, Type};
        let (Some(s), Some(j)) = (world.ship(ship), self.job(ship)) else {
            return false;
        };
        let p = Pilot {
            id: ship,
            mission: s.mission.unwrap_or(0),
            pilot: s.pilot_type,
            parent: s.parent.is_some(),
            building: j.building,
            drilling: j.drilling,
            capabilities: s.equipment.hull.habm_capabilities.0,
            builder_mask: j.build_type.map(|t| t.build_mask),
        };
        let t = target
            .and_then(|id| world.station(id))
            .map(|st| LegalTarget {
                id: st.id,
                mission: st.mission,
                kind: Type::Station,
                shape: Shape::StationData,
                friendly: self.friendly(s.side, Some(st.side)),
                pilot: 0,
                in_space: true,
                capabilities: st.capabilities,
                asteroid_mask: 0,
                can_mine: false,
            });
        slots::legal(p, cid, t)
    }
    pub fn preplot(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        now: f64,
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) {
        let Some(s) = world.ship(ship) else {
            return;
        };
        if !s.flying() || s.parent.is_some() || s.pilot_type >= 10 {
            return;
        }
        let Some(j) = self.job(ship) else {
            return;
        };
        if j.running || j.goto {
            return;
        }
        if j.plan.is_some() && !self.legal_station(world, ship, j.plan_command, j.plan) {
            let j = self.job_mut(ship).unwrap();
            j.plan = None;
            j.plan_command = -1;
        }
        let s = world.ship(ship).unwrap();
        let j = self.job(ship).unwrap();
        if j.plan.is_none() {
            if j.accepted.is_some()
                && self.legal_station(world, ship, j.accepted_command, j.accepted)
            {
                let j = self.job_mut(ship).unwrap();
                j.plan = j.accepted;
                j.plan_command = j.accepted_command;
            } else {
                match s.pilot_type {
                    MINER => {
                        let j = self.job_mut(ship).unwrap();
                        if j.ore >= j.capacity && j.mining_target.is_some() {
                            j.departing = j.mining_target;
                            j.mining_target = None;
                        }
                        if j.mining_target.is_none() {
                            self.decide_miner(world, ship, false, scratch, site);
                        }
                    }
                    BUILDER => {
                        let j = self.job(ship).unwrap();
                        if !j.building
                            && !j.waits_for_build
                            && j.builder_target.is_none()
                            && let Some(t) = j.build_type
                            && let Some(rock) =
                                self.least_targeted(world, ship, Some(t.build_mask), scratch, site)
                            && !self
                                .effects
                                .iter()
                                .any(|e| e.rock == rock && !e.completed && !e.terminated)
                        {
                            self.job_mut(ship).unwrap().builder_target = Some(rock);
                            self.try_start_parked(world, ship, now, site);
                        }
                    }
                    LAYER => {
                        let j = self.job(ship).unwrap();
                        if j.layer_target.is_none() && j.lay.is_none() {
                            let rock = self.least_targeted(world, ship, None, scratch, site);
                            self.job_mut(ship).unwrap().layer_target = rock;
                        }
                    }
                    _ => {}
                }
            }
        }
        if self.job(ship).is_some_and(|j| {
            j.plan.is_none()
                && j.mining_target.is_none()
                && j.layer_target.is_none()
                && j.builder_target.is_none()
                && j.lay.is_none()
                && !j.building
        }) {
            if world.ship(ship).is_some_and(|s| s.pilot_type == MINER) {
                site.take_cover(self, world, ship);
            }
            if self.job(ship).is_some_and(|j| j.plan.is_none() && !j.goto) {
                site.idle(self, world, ship, now);
            }
        }
    }
}

/// Per-invocation reusable scratch. Snapshot IDs retain registration order;
/// callbacks must use independent scratch for a nested invocation. Capacity
/// growth at a new population/graph peak is allowed and never drops a model.
#[derive(Default, Debug)]
pub struct Scratch {
    pub(crate) sectors: Vec<i16>,
    pub(crate) ships: Vec<u64>,
    pub(crate) rocks: Vec<u64>,
    pub(crate) contenders: Vec<(u64, u64)>,
    pub(crate) previous: Vec<u64>,
    pub(crate) effects: Vec<u64>,
}

impl Jobs {
    /// Resolve this purpose-specific job into the existing H45 planner. The
    /// caller supplies normal H44 route/visibility and H43 bay/obstacle inputs.
    /// No alternate flight solver or random stream belongs to this owner.
    pub fn goal(&self, world: &dock::World, ship: u64) -> Option<crate::sim::orders::Target> {
        use crate::sim::orders::{Kind, Objective, Target, navigation};
        let (s, j) = (world.ship(ship)?, self.job(ship)?);
        if let Some(st) = j.plan.and_then(|id| world.station(id)) {
            return Some(Target {
                key: st.id as i32,
                cluster: st.sector,
                kind: Kind::Station,
                objective: navigation::goto_objective(
                    Kind::Station,
                    s.equipment.hull.habm_capabilities.0,
                    st.capabilities,
                    self.friendly(s.side, Some(st.side)),
                ),
                position: st.position,
                radius: st.radius,
                present: !st.dead,
                ..Target::default()
            });
        }
        if let Some(goal) = j.lay {
            return Some(Target {
                key: -1,
                cluster: goal.sector,
                position: goal.position,
                ..Target::default()
            });
        }
        let id = j.mining_target.or(j.builder_target).or(j.layer_target)?;
        let r = self.rock(id)?;
        Some(Target {
            key: r.id as i32,
            cluster: r.sector,
            kind: Kind::Asteroid,
            objective: if j.builder_target == Some(id) {
                navigation::builder_objective(s.pilot_type, r.axis)
            } else {
                Objective::Goto
            },
            position: r.position,
            radius: r.radius,
            axis: r.axis,
            present: r.live,
            ..Target::default()
        })
    }
}
