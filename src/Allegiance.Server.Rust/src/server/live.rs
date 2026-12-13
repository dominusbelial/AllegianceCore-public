//! RS-H69D synchronous world composition. The H36 mission owns phase clocks;
//! H43 owns ships/equipment and ordered sector membership. Other owners borrow
//! that state at their C# call sites, never a second simulated ship collection.
//!
//! Server.Broadcast.cs:161-192 calls Mission.Update before host rule phases;
//! Server.Lifecycle.cs:953-1007 wires synchronous economy/combat callbacks.
//! Native: Igc/missionigc.cpp:3127-3185, clusterIGC.cpp:97-357.
//! This graph is exercised by explicit process fixtures. Ordinary configured
//! games remain refused until the remaining adapter families are composed.
mod combat;
mod commands;
pub mod death;
mod docking;
mod economy;
mod health;
mod ingress;
mod navigation;
mod npc_upgrades;
mod objectives;
pub mod peer_economy;
mod periodic;
pub mod production;
pub mod projection;
mod purchases;
pub mod registry;
pub mod research;
pub mod session;
mod sight;
pub use sight::StaticView;
mod ai;
pub mod launchers;
mod loot;
mod mines;
mod ships;
mod side_change;
mod support;
pub mod teams;
mod treasure;
pub mod victory;
pub mod weapons;

use super::bootstrap::StartupError;
use crate::{
    data::{catalog::StaticCore, file_map::BootWorld, net_random::NetRandom},
    sim::{dock, fire, jobs_econ, motion::Vector, stages},
    visibility::{state::SideVisibility, sweep::SideInfo},
    world::{Stage, WorldKey, arena::Handle},
};
use std::{collections::BTreeMap, sync::Arc};

/// Events are produced by real owner callbacks, in order, for the future output
/// adapter. They are observations of committed state, never scripted inputs.
#[derive(Clone, Copy, Debug)]
pub enum Effect {
    Shot {
        ship: u64,
        projectile: u64,
        wire: i16,
        shot: fire::Shot,
    },
    Damage {
        target: u64,
        result: fire::DamageResult,
        hit: fire::Hit,
    },
    Kill {
        victim: u64,
        credit: Option<fire::Dealer>,
        hit: fire::Hit,
        offer: Option<(i16, i16)>,
    },
    KillingSource {
        victim: u64,
        source: death::HitSource,
    },
    MineDestroyed {
        mine: u64,
        fraction: f32,
    },
    MineHit {
        mine: u64,
        ship: u64,
        p1: Vector,
        p2: Vector,
    },
    HostPacket {
        index: usize,
    },
    VictimDamaged {
        attacker: u64,
        victim: u64,
        amount: f32,
    },
    HullHit {
        source: Option<u64>,
        impact: fire::Impact,
        normal: Vector,
        radius: f32,
        absorbed: bool,
    },
    Impact(fire::Impact),
    Explosion(fire::Explosion),
    Contact(crate::collision::contacts::Event),
    Job(jobs_econ::Event),
    Dock(dock::Event),
    /// A wallet credit/charge (`PlayerWallet.Money`, `PlayerWallet.cs:50`);
    /// positive `delta` = refund/credit, negative = restock cost.
    Wallet {
        ship: u64,
        delta: i32,
    },
    /// `CFSShip::CaptureStation`'s side counter (`fsship.cpp:617`).
    Capture {
        ship: u64,
        station: u64,
        side: i16,
    },
}

#[derive(Clone, Copy)]
struct RetiredSource {
    wire: i16,
    dealer: fire::Dealer,
    repair: crate::sim::jobs_support::repair::Credit,
    host: death::Retired,
}
impl RetiredSource {
    fn from_ship(
        wire: i16,
        ship: &dock::Ship,
        repair: crate::sim::jobs_support::repair::Credit,
    ) -> Self {
        Self {
            wire,
            repair,
            host: death::Retired::from_ship(ship),
            dealer: fire::Dealer {
                id: ship.id,
                mission: ship.mission.expect("world ship"),
                side: ship.side,
                kind: fire::DealerKind::Ship,
                player: ship.peer,
                experience: 1.0,
            },
        }
    }
}

pub struct Actor {
    pub wire_id: i16,
    pub name: String,
    pub identity: u64,
    pub handle: Handle,
    model_order: u64,
    pub health: fire::Health,
    pub visibility: usize,
    stats: crate::sim::motion::HullStats,
    weapon_scratch: fire::WeaponScratch,
    mounts: Vec<fire::Mount>,
    pub navigation: crate::sim::orders::navigation::Navigation,
    pub autopilot: bool,
    pub warning: u8,
    pub treasure: crate::sim::treasure::ShipAward,
    pub support: support::SupportState,
    pub last_mine_explosion: f64,
    pub killing_hit: death::HitSource,
}

/// One identity namespace per incarnation, shared by every object kind. Wire
/// IDs may collide across kinds and be recycled without aliasing old callbacks.
pub struct State {
    pub victory_facts: Vec<victory::Fact>,
    pub victory_epoch: u64,
    objectives: Option<objectives::Adapter>,
    pub key: WorldKey,
    pub skills: crate::service::metrics::receipts::Skills,
    pub host: Option<death::Host>,
    pub owner_side: Option<i16>,
    pub ship_status_change_gate: bool,
    pub civilizations: Vec<(i16, i16)>,
    pending_hit: Option<(u8, i16, u8)>,
    round_source: Option<u64>,
    blast_source: Option<(i16, u8)>,
    weapon_geometry: weapons::Geometry,
    weapon_targets: BTreeMap<u64, u64>,
    pub core: Arc<StaticCore>,
    active_sector: i16,
    pub ships: dock::World,
    pub actors: Vec<Actor>,
    retired_ai: BTreeMap<u64, ai::RetiredTarget>,
    retired_sources: BTreeMap<u64, RetiredSource>,
    pub jobs: jobs_econ::Jobs,
    pub visibility: Vec<SideVisibility>,
    pub sides: Vec<SideInfo>,
    pub effects: Vec<Effect>,
    pub experience: BTreeMap<u64, f32>,
    blast: Option<fire::BlastQueue>,
    pub damage_clock: fire::DamageClock,
    pub economy: crate::rules::economy::Economy,
    pub research: Vec<research::Research>,
    /// Per-side flag/artifact counters (C# `Side.Flags`/`Side.Artifacts`,
    /// sideigc.h:542-557), aligned with `sides`.
    pub counters: Vec<crate::sim::treasure::SideCounters>,
    pub random: NetRandom,
    object_ids: crate::world::ids::WireIds,
    server_ship_ids: crate::world::ids::WireIds,
    server_reservations: Vec<i16>,
    pub treasures: treasure::Treasures,
    pub mines: Vec<mines::Mine>,
    /// Per-side base-capture counters (`Side.BaseCaptures`, the P752 port of
    /// native `pside->AddBaseCapture()`, `fsship.cpp:617`), aligned with `sides`.
    pub base_captures: Vec<i32>,
    /// Explicit allied side pairs — C# `Mission.AlliedSidePairs`
    /// (`Model/Mission.cs:533`) combined with the live groups; the same public
    /// override C# `AreSidesFriendly` reads (`Igc/igc.h:4297-4305`).
    pub allied_pairs: Vec<(i16, i16)>,
    /// `Mission.AllowAlliedViz` (`Model/Mission.cs:260`), the native
    /// `bAllowAlliedViz` gate of the sweep's allied legs (`FedSrv.CPP:10893-10895`).
    pub allied_viz: bool,
    /// The graph-side peer wallets (`PlayerWallet.Money`, `PlayerWallet.cs:50`,
    /// the wire `int`). Session peers are RS-H69F's; this lane publishes the
    /// value the host rules charge and credit (`Server.Docking.cs:1793-1911`),
    /// keyed by the ship's mission identity so wire reuse cannot leak a balance.
    pub wallets: BTreeMap<u64, i32>,
    pub peer_economy: peer_economy::Peers,
    purchase: purchases::Host,
    pub production: production::Host,
    /// `Mission.NpcWingmanAmmoResupply` (`Ship.cs:8594`; native
    /// `clintlib.cpp:3697` gate of the wingman resupply latch).
    pub npc_resupply: bool,
    /// The host's discovery/export latch (`Server/DiscoveryLatch.cs`, the
    /// once-per-(side, object) `ShowObject` export, `FedSrv.CPP:10766-10775`).
    pub exports: crate::visibility::latch::DiscoveryLatch,
    /// Reused per-tick scan of the previous `SeenBySide` bits of every
    /// visibility body, with the (kind, object id) each body exports under.
    export_bodies: Vec<(usize, u8, i16)>,
    export_current: Vec<(usize, u8, i16)>,
    export_index: Vec<usize>,
    seen_before: Vec<bool>,
    pub armament: Vec<launchers::Model>,
    pub warp_bombs: Vec<launchers::WarpBomb>,
    probe_shots: Vec<(u64, Option<u64>, fire::Shot)>,
    probe_viewer: Option<i16>,
    launcher_geometry: launchers::Geometry,
    launcher_sight: sight::Scratch,
    retired_armament: BTreeMap<u64, i16>,
    armament_visibility_free: Vec<usize>,
    resolving_blast: bool,
    blast_snapshot_ready: bool,
    blast_targets: Vec<fire::ExplosionTarget>,
    blast_mines: Vec<fire::ExplosionTarget>,
    secondary_blasts: std::collections::VecDeque<(fire::Explosion, u8)>,
    static_models: Vec<sight::StaticModel>,
    next_identity: u64,
    next_model_order: u64,
    model_tails: Vec<(i16, u64)>,
    next_station_wire: i32,
    matrix: [[f32; 20]; 20],
    friendly_fire: bool,
    pub native_goto: bool,
    pub crowding: bool,
    crowding_cost: f32,
}
impl State {
    fn allocate_identity(&mut self) -> u64 {
        let id = self.next_identity;
        self.next_identity = id.checked_add(1).expect("world identity exhausted");
        id
    }
    fn allocate_model_order(&mut self) -> u64 {
        let order = self.next_model_order;
        self.next_model_order = order
            .checked_add(1)
            .expect("model registration order exhausted");
        order
    }
    pub fn actor(&self, wire: i16) -> Option<&Actor> {
        self.actors.iter().find(|a| a.wire_id == wire)
    }
    pub fn wire_for_identity(&self, id: u64) -> Option<i16> {
        self.actors
            .iter()
            .find(|a| a.identity == id)
            .map(|a| a.wire_id)
            .or_else(|| self.retired_sources.get(&id).map(|s| s.wire))
    }
    pub fn ship(&self, wire: i16) -> Option<&dock::Ship> {
        self.ships.ship(self.actor(wire)?.identity)
    }
    pub fn ship_mut(&mut self, wire: i16) -> Option<&mut dock::Ship> {
        let id = self.actor(wire)?.identity;
        self.ships.ship_mut(id)
    }
    fn live(&self, id: u64) -> bool {
        self.armament
            .iter()
            .any(|m| m.identity == id && m.value.live())
            || self.mines.iter().any(|m| m.identity == id && m.value.live)
            || self.ships.ship(id).is_some_and(|s| s.live && !s.dead())
            || self
                .static_models
                .iter()
                .any(|s| s.identity == id && s.live)
    }
}

/// C# `Mission.AreSidesFriendly` (`Igc/igc.h:4297-4305`, `Model/Mission.cs:545-557`):
/// same side, the explicit host/test pair override, or both sides carrying the
/// same non-`NA` `Side.AllyGroup`.
pub(super) fn sides_friendly(
    sides: &[SideInfo],
    pairs: &[(i16, i16)],
    a: Option<i16>,
    b: Option<i16>,
) -> bool {
    let (Some(a), Some(b)) = (a, b) else {
        return false;
    };
    if a == b || pairs.contains(&(a, b)) || pairs.contains(&(b, a)) {
        return true;
    }
    let mut ga = None;
    let mut gb = None;
    for s in sides {
        if s.id == a {
            ga = s.ally_group;
        }
        if s.id == b {
            gb = s.ally_group;
        }
    }
    ga.is_some() && ga == gb
}

pub struct LiveWorld {
    pub stages: stages::Mission,
    pub state: State,
    sectors: Vec<combat::Sector>,
    sight: Vec<sight::Scratch>,
    job_scratch: jobs_econ::Scratch,
    pub transit: crate::sim::transit::Transit,
    navigation: navigation::Scratch,
    docking: Vec<dock::Scratch>,
    mine_scratch: Vec<mines::Scratch>,
}
impl LiveWorld {
    /// Cold values come exclusively from the configured H19/H23 boot. Native
    /// import order is retained; dynamic actor IDs are assigned after H24 boot.
    /// The caller transfers its post-population mission RNG; never reseed it.
    pub fn from_boot(
        key: WorldKey,
        boot: &BootWorld<'_>,
        core: Arc<StaticCore>,
        now: f64,
        random: NetRandom,
    ) -> Result<Self, StartupError> {
        let mut stages = stages::Mission::new(now, boot.initial_spawns.len() + 16);
        stages.sides = boot.sides.iter().map(|s| s.id).collect();
        stages.sectors = boot
            .sectors
            .iter()
            .map(|s| {
                // Server sectors start active, including imported maps whose
                // exported flag is false. C# Sector.cs:215-226,369-380;
                // native missionigc.cpp:4053; clusterIGC.cpp:492-496.
                stages::Sector::new(s.data.cluster_id, now, 128)
            })
            .collect();
        stages.stage = Stage::Started;
        let matrix = core
            .base
            .constants
            .damage_constants
            .map(|r| r.map(|v| v.value()));
        let mut ships = dock::World::default();
        ships.mission_time = now;
        let mut state = State {
            victory_facts: Vec::new(),
            victory_epoch: 0,
            objectives: None,
            key,
            // SC1 starts one mission counter set at assembly, before players
            // or the first simulation pass (Server.Lifecycle.cs:1591).
            skills: crate::service::metrics::receipts::Skills::new(
                1,
                &boot.sides.iter().map(|s| s.id).collect::<Vec<_>>(),
            ),
            host: None,
            owner_side: None,
            ship_status_change_gate: false,
            pending_hit: None,
            round_source: None,
            blast_source: None,
            weapon_geometry: Default::default(),
            weapon_targets: BTreeMap::new(),
            civilizations: boot
                .sides
                .iter()
                .map(|s| (s.id, s.civilization.civilization_id))
                .collect(),
            core,
            active_sector: -1,
            ships,
            actors: Vec::with_capacity(boot.initial_spawns.len() + 16),
            retired_ai: BTreeMap::new(),
            retired_sources: BTreeMap::new(),
            jobs: jobs_econ::Jobs::new(),
            visibility: Vec::new(),
            sides: boot
                .sides
                .iter()
                .map(|s| SideInfo {
                    id: s.id,
                    ally_group: None,
                    signature_resistance: s.civilization.gas_base_attributes[12].value(),
                })
                .collect(),
            effects: Vec::with_capacity(128),
            experience: BTreeMap::new(),
            blast: Some(fire::BlastQueue::new(32)),
            damage_clock: fire::DamageClock::new(now),
            economy: economy::boot(boot),
            research: research::boot(boot)?,
            counters: vec![crate::sim::treasure::SideCounters::default(); boot.sides.len()],
            random,
            object_ids: crate::world::ids::WireIds::new(
                boot.population.as_ref().map_or(71000, |p| p.next_object_id),
            ),
            server_ship_ids: crate::world::ids::WireIds::new(1),
            server_reservations: Vec::new(),
            treasures: treasure::boot(boot, now),
            mines: Vec::new(),
            base_captures: vec![0; boot.sides.len()],
            allied_pairs: Vec::new(),
            allied_viz: false,
            wallets: BTreeMap::new(),
            peer_economy: Default::default(),
            purchase: purchases::boot(boot.core)?,
            production: Default::default(),
            npc_resupply: false,
            exports: crate::visibility::latch::DiscoveryLatch::new(),
            export_bodies: Vec::new(),
            export_current: Vec::new(),
            export_index: Vec::new(),
            seen_before: Vec::new(),
            armament: Vec::new(),
            warp_bombs: Vec::new(),
            probe_shots: Vec::new(),
            probe_viewer: None,
            launcher_geometry: Default::default(),
            launcher_sight: Default::default(),
            retired_armament: BTreeMap::new(),
            armament_visibility_free: Vec::new(),
            resolving_blast: false,
            blast_snapshot_ready: false,
            blast_targets: Vec::new(),
            blast_mines: Vec::new(),
            secondary_blasts: std::collections::VecDeque::new(),
            static_models: Vec::new(),
            next_identity: 1,
            next_model_order: 1,
            model_tails: boot
                .sectors
                .iter()
                .map(|s| (s.data.cluster_id, 0))
                .collect(),
            next_station_wire: boot.population.as_ref().map_or(9187, |p| p.next_station_id),
            matrix,
            friendly_fire: false,
            native_goto: false,
            crowding: true,
            crowding_cost: 0.0,
        };
        state.ships.sectors = boot
            .sectors
            .iter()
            .map(|s| (s.data.cluster_id, Vec::new()))
            .collect();
        sight::boot(&mut state, boot);
        for sector in &state.treasures.mission.sectors {
            for treasure in &sector.treasures {
                state.object_ids.retain(treasure.data.object_id);
            }
        }
        state.jobs.sides = boot
            .sides
            .iter()
            .map(|s| jobs_econ::Side {
                id: s.id,
                ally: None,
            })
            .collect();
        // Ship.cs:2743-2751 / native common.cpp:474-741: H46's search
        // traverses the actual directed warp graph, in mission order.
        state.jobs.edges = boot
            .warps
            .iter()
            .filter(|w| w.active)
            .filter_map(|w| {
                Some(jobs_econ::Edge {
                    from: w.data.cluster_id,
                    to: boot.sectors[w.destination?].data.cluster_id,
                })
            })
            .collect();
        state.economy.initial_payday(now);
        stages.payday_interval = state.economy.cfg.payday_interval;
        stages.next_payday = state.economy.next_payday();
        let transit = navigation::boot(&state, boot);
        let sectors = (0..stages.sectors.len())
            .map(|_| combat::Sector::new())
            .collect();
        let sight = (0..stages.sectors.len())
            .map(|_| Default::default())
            .collect();
        let docking = (0..stages.sectors.len())
            .map(|_| dock::Scratch::default())
            .collect();
        let mut live = Self {
            stages,
            state,
            sectors,
            sight,
            job_scratch: Default::default(),
            transit,
            navigation: Default::default(),
            docking,
            mine_scratch: (0..boot.sectors.len())
                .map(|_| Default::default())
                .collect(),
        };
        for spawn in &boot.initial_spawns {
            let side = boot.sides.iter().find(|s| s.id == spawn.side_id);
            let ga = side.map(|s| &s.civilization.gas_base_attributes);
            let id = live.insert_ship(
                spawn.id,
                spawn.hull_id,
                Some(spawn.side_id),
                boot.sectors[spawn.sector].data.cluster_id,
                Vector(spawn.position.map(|v| v.value())),
                now,
                ga,
            )?;
            let station = spawn.station_id.and_then(|wire| {
                live.state
                    .static_models
                    .iter()
                    .find(|s| s.wire_id == wire && s.kind == sight::StaticKind::Station)
                    .map(|s| s.identity)
            });
            let ship = live.state.ships.ship_mut(id).unwrap();
            ship.station = station;
            ship.pilot_type = spawn.pilot_type;
            ship.last_dock = now;
            production::preferred(ship, boot.core);
            live.state.production.npcs.insert(
                id,
                production::Npc {
                    wire: spawn.id,
                    drone: spawn.drone_type_id,
                    builder: None,
                    waits: false,
                    laid: None,
                },
            );
            live.state.actors.last_mut().unwrap().autopilot = spawn.autopilot;
            live.transit.flight_mut(id).unwrap().npc = spawn.pilot_type < 10;
        }
        live.state.treasure_visibility();
        Ok(live)
    }

    /// C# Mission.SeedStartingVisibility:415-460 runs one real scanner pass
    /// before a fresh join, even while NotStarted. Native clusterIGC.cpp:347-357.
    pub fn seed_starting_visibility(&mut self) {
        for (index, sector) in self.stages.sectors.iter().enumerate() {
            self.state
                .resolve_visibility(sector.id, &mut self.sight[index]);
        }
        self.state.treasure_visibility();
    }

    /// H36 is the sole clock/chunk owner. All hooks run synchronously; effects
    /// are appended only after each owner has applied its mutation.
    pub fn update(&mut self, now: f64) -> Result<(), stages::ClockError> {
        let Self {
            stages,
            state,
            sectors,
            sight,
            job_scratch,
            transit,
            navigation,
            docking,
            mine_scratch,
        } = self;
        state.economy_peers();
        state.effects.clear();
        state.victory_facts.clear();
        state.victory_epoch = state.victory_epoch.wrapping_add(1);
        if let Some(host) = &mut state.host {
            host.packets.clear();
            host.loot.clear();
        }
        state.ships.started = stages.stage == Stage::Started;
        state.capture_seen();
        let result = stages.update(
            now,
            &mut |mission: &mut stages::Mission, event: stages::Event| {
                let sector = mission.sectors.iter().position(|s| s.id == event.sector);
                state.active_sector = event.sector;
                match event.stage {
                    "side" => state.advance_research(mission, transit, event.object, event.time),
                    "model" => {
                        if let Some(si) = sector {
                            sectors[si].before_model(state, mission, event);
                        }
                        if let Some(a) = state.actors.iter_mut().find(|a| a.wire_id == event.object)
                            && mission
                                .model(a.handle)
                                .is_some_and(|m| event.time > m.last_update)
                        {
                            a.warning = 0;
                        }
                    }
                    "bounds" | "crowding" if state.environmental_damage(event) => {
                        state.publish(mission, event.sector, transit);
                    }
                    "damageClock" => state.damage_clock.update(event.time),
                    "prepare" => {
                        if let Some(si) = sector {
                            sectors[si].begin_models();
                        }
                        state.prepare(mission, event.sector);
                        state.prepare_cost(event.delta as f32);
                        state.refresh_station_attributes(event.sector);
                        for (id, clock) in &mut transit.sectors {
                            if let Some(sector) = mission.sectors.iter().find(|s| s.id == *id) {
                                *clock = sector.last_update;
                            }
                        }
                    }
                    "preplot" if mission.native_ship_phases => state.preplot(event, job_scratch),
                    "validatePlan" if !mission.native_ship_phases => {
                        state.preplot(event, job_scratch)
                    }
                    "plot" => {
                        state.plot(mission, event, transit, navigation);
                    }
                    "aleph" | "ripcord" => {
                        state.transit_phase(mission, event, transit, navigation);
                        if event.stage == "aleph" {
                            state.armament_aleph(event, &transit.warps);
                        }
                    }
                    "warpBombs" => state.detonate_warp_bombs(event, &transit.warps),
                    "oxygen" => {
                        state.oxygen_death(event);
                        state.publish(mission, event.sector, transit);
                    }
                    "energy" | "mounts" | "cloak" | "weapons" | "shield" | "afterburner" => {
                        if let Some(si) = sector {
                            state.ship_phase(mission, event, &mut sectors[si]);
                        }
                    }
                    "dispensers" | "missileLock" | "missileFire" => {
                        let ripcord = state
                            .actor(event.object)
                            .and_then(|a| transit.flight(a.identity))
                            .is_some_and(|f| f.ripcord.is_some());
                        state.armament_phase(event, ripcord);
                    }
                    "modelBoundary" => {
                        if let Some(si) = sector {
                            sectors[si].after_models(state, mission, event);
                            state.treasure_models(si, event.time);
                        }
                    }
                    "combat" => {
                        if let Some(si) = sector {
                            sectors[si].combat(state, event.time, event.delta as f32);
                            state.publish(mission, event.sector, transit);
                        }
                    }
                    "asteroidCollisions" => {
                        if let Some(si) = sector {
                            docking[si].begin_tick();
                            sectors[si].contacts(
                                state,
                                event.time - event.delta,
                                event.time,
                                &mut docking[si],
                            );
                            state.publish(mission, event.sector, transit);
                        }
                    }
                    "dock" => {
                        if let Some(si) = sector {
                            state.dock(event, &mut docking[si]);
                        }
                        state.publish(mission, event.sector, transit);
                    }
                    "rescue" | "stationRescue" => {
                        if let Some(si) = sector {
                            state.rescue_pass(event, &mut docking[si]);
                        }
                    }
                    "carrierLanding" => {
                        // C# Sector.Update's ResolveCarrierLandings pass
                        // (Model/Sector.cs:1242-1244) → the host's PerformRelaunch.
                        if let Some(si) = sector {
                            state.carrier_landings(event.sector, &mut docking[si]);
                        }
                    }
                    "mining" => {
                        state.mining(event, job_scratch);
                        state.publish(mission, event.sector, transit);
                    }
                    "building" => {
                        state.building(event, job_scratch);
                        state.publish(mission, event.sector, transit);
                    }
                    "mines" => {
                        if let Some(si) = sector.filter(|&si| mission.sectors[si].active) {
                            state.mine_contacts(event, &mut mine_scratch[si]);
                        }
                    }
                    "treasure" => {
                        if let Some(si) = sector {
                            state.treasure_scan(si, event);
                        }
                    }
                    "stationRegen" => state.regenerate_stations(event.sector, event.delta as f32),
                    "visibility" => {
                        if let Some(si) = sector {
                            state.resolve_visibility(event.sector, &mut sight[si]);
                        }
                    }
                    "payday" => {
                        state.payday(event.time);
                        state.treasure_regenerate(
                            event.time,
                            mission.payday_interval + event.time - mission.next_payday,
                            &mission.sectors,
                            sectors,
                        );
                        state.treasure_visibility();
                    }
                    _ => {}
                }
            },
        );
        // `Server.Broadcast.SweepCrossSideDiscoveryExports` (Server.cs:605):
        // every rise of a side's `SeenBySide` in this tick's sweeps becomes one
        // discovery export, latched once per (recipient, kind, object) —
        // native's once-per-object `ShowObject` (FedSrv.CPP:10766-10775).
        // Latched before armament compaction so a body retired this tick still exports.
        if result.is_ok() {
            state.latch_rises();
        }
        state.compact_armament();
        result
    }

    pub fn projectile_count(&self) -> usize {
        self.sectors
            .iter()
            .map(combat::Sector::projectile_count)
            .sum()
    }

    pub fn set_friendly_fire(&mut self, enabled: bool) {
        self.state.friendly_fire = enabled;
    }
    pub fn controls(
        &mut self,
        wire: i16,
        controls: crate::sim::motion::Controls,
        buttons: i32,
    ) -> bool {
        let Some(ship) = self.state.ship_mut(wire) else {
            return false;
        };
        ship.equipment.inputs.controls = controls;
        ship.equipment.state_m = buttons;
        true
    }
    pub fn mount(&mut self, wire: i16, part: i16, mount: u8, amount: i32) -> bool {
        let core = Arc::clone(&self.state.core);
        self.state.ship_mut(wire).is_some_and(|s| {
            if let Some(data) = core.base.parts.get(part) {
                s.equipment.mount_part(data, amount, mount, 240)
            } else {
                s.equipment.mount_launcher(&core, part, amount, mount, 240)
            }
        })
    }
    /// The graph-side peer wallet (`LiveShip.Wallet`, `PlayerWallet.cs:50`).
    /// Session admission is RS-H69F's; fixtures hand the ship its wallet and
    /// the host rules (`RefundHardware`, `RestockOnDock`) charge it.
    pub fn set_wallet(&mut self, wire: i16, money: i32) -> bool {
        let Some(index) = self.state.actors.iter().position(|a| a.wire_id == wire) else {
            return false;
        };
        let identity = self.state.actors[index].identity;
        self.state.wallets.insert(identity, money);
        true
    }
    /// `PerformBoard`'s carrier gate (`FedSrv.CPP:2340`): a peer-owned carrier.
    /// `_peerShips` membership is the port's player/bot distinction.
    pub fn set_peer(&mut self, wire: i16, peer: bool) -> bool {
        self.state.ship_mut(wire).is_some_and(|s| {
            s.peer = peer;
            true
        })
    }
    /// `CHANGE_ALLIANCE`'s group write (`FedSrv/fsmission.cpp:5638-5811`, P190)
    /// as the graph-side pair the C# `AlliedSidePairs` override also carries.
    pub fn set_alliance(&mut self, a: i16, b: i16) {
        if a == b || self.state.allied_pairs.contains(&(a, b)) {
            return;
        }
        self.state.allied_pairs.push((a, b));
        // The native group itself: both sides join one fresh group, so every
        // `AreSidesFriendly` reader (dock, repair, ripcord, sweep) sees it.
        let group = self
            .state
            .sides
            .iter()
            .filter_map(|s| s.ally_group)
            .max()
            .map_or(0, |g| g.wrapping_add(1));
        for side in &mut self.state.sides {
            if side.id == a || side.id == b {
                side.ally_group = Some(group);
            }
        }
        for side in &mut self.state.jobs.sides {
            if side.id == a || side.id == b {
                side.ally = Some(i16::from(group));
            }
        }
    }
    /// `Mission.AllowAlliedViz` (`Model/Mission.cs:260`).
    pub fn set_allied_viz(&mut self, enabled: bool) {
        self.state.allied_viz = enabled;
    }
    /// `Mission.NpcWingmanAmmoResupply` (`Ship.cs:8594` gate).
    pub fn set_npc_resupply(&mut self, enabled: bool) {
        self.state.npc_resupply = enabled;
    }
    /// `PerformBoard` (`Server.Docking.cs:92-231`) through H43's kernel.
    pub fn board(&mut self, boarder: i16, carrier: i16, now: f64) -> bool {
        let (Some(boarder), Some(carrier)) = (
            self.state.actor(boarder).map(|a| a.identity),
            self.state.actor(carrier).map(|a| a.identity),
        ) else {
            return false;
        };
        self.state.ships.mission_time = now;
        self.state
            .with_docking(|world, site| world.board(boarder, carrier, now, site))
    }
    /// `DockWithStationEvent` arrival (`Server.Docking.cs:4245`, Sector.cs:4941).
    pub fn dock_at(&mut self, ship: i16, station: i16, now: f64) -> bool {
        let Some(ship) = self.state.actor(ship).map(|a| a.identity) else {
            return false;
        };
        let Some(station) = self.state.station_identity(station) else {
            return false;
        };
        self.state.ships.mission_time = now;
        self.state
            .with_docking(|world, site| world.dock_at(ship, station, now, site))
    }
    /// `CaptureStationEvent`'s host half (`Server.Combat.cs:1516-1560`,
    /// fsship.cpp:600-629): the capturing side's base-capture counter. The
    /// sim-side re-side and the damage fudge are H43's kernel (Model/Sector.cs:
    /// 4898-4917), not this lane's home.
    pub fn capture(&mut self, ship: i16, station: i16, now: f64) -> bool {
        let (Some(ship), Some(station)) = (
            self.state.actor(ship).map(|a| a.identity),
            self.state.station_identity(station),
        ) else {
            return false;
        };
        self.state.ships.mission_time = now;
        self.state.with_docking(|world, site| {
            dock::Site::capture(site, world, ship, station);
            true
        })
    }
    /// `Ricord`-free graph entry for the host's resupply trigger.
    pub fn resupply(&mut self, wire: i16, now: f64) -> bool {
        self.state.resupply_start(wire, now)
    }
    /// `PerformRelaunch` (`Server.Docking.cs:1443-1566`): the carrier-landing
    /// host body — restock, launch pose and the autopilot re-task.
    pub fn relaunch(&mut self, lander: i16, carrier: i16, now: f64) -> bool {
        let (Some(lander), Some(carrier)) = (
            self.state.actor(lander).map(|a| a.identity),
            self.state.actor(carrier).map(|a| a.identity),
        ) else {
            return false;
        };
        self.state.ships.mission_time = now;
        self.state.relaunch(lander, carrier)
    }
}
