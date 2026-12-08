//! Proof-only script/canonical IO for the RS-H47 treasure oracle. Mirrors
//! Program.cs field for field: the same production call order (generation,
//! the swept pickup pass, the award tree, death drops, flag secure), the same
//! draw recording, the same raw-bit dump. No C# logic is re-implemented in
//! Program.cs and none in the Rust module either — both sides drive their
//! own ported/production implementation of the same rules.
#![allow(dead_code)] // the sample binary uses every item; the test crate a subset.
use allegiance_server::{
    data::{core_parts, core_parts::Hull, net_random::NetRandom, topology::MapRandom},
    sim::{
        motion::{self, HullStats, Vector},
        stages::{self, Event, Mission as StageMission, Model as StageModel, ShipMotion},
        treasure::{self, *},
    },
};
use serde_json::Value;
use std::fmt::Write;

pub fn float(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().unwrap() as u32)
}
fn f64bits(s: &str) -> f64 {
    f64::from_bits(u64::from_str_radix(s, 16).unwrap())
}
fn fb(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().unwrap() as u32)
}
fn vec3(v: &Value) -> [f32; 3] {
    assert_eq!(v.as_array().unwrap().len(), 3);
    [fb(&v[0]), fb(&v[1]), fb(&v[2])]
}
fn hex_bytes(s: &str) -> Vec<u8> {
    (0..s.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
        .collect()
}

/// The draw recorder: every RNG draw both drivers consume, in order, with
/// its op, bounds and raw result bits (the TapeSites order made explicit).
pub struct Recorder {
    pub rng: NetRandom,
    pub log: Vec<String>,
}
impl Recorder {
    pub fn new(seed: i32) -> Self {
        Self {
            rng: NetRandom::new(seed),
            log: Vec::new(),
        }
    }
}
impl MapRandom for Recorder {
    fn next(&mut self) -> i32 {
        let v = self.rng.next_i32();
        self.log.push(format!("next||{v:x}"));
        v
    }
    fn next_range(&mut self, min: i32, max: i32) -> i32 {
        let v = NetRandom::next_range(&mut self.rng, min, max).unwrap();
        self.log.push(format!("nextRange|{min}|{max}|{v:x}"));
        v
    }
    fn next_double(&mut self) -> f64 {
        let v = NetRandom::next_double(&mut self.rng);
        self.log.push(format!("nextDouble|||{:016x}", v.to_bits()));
        v
    }
}
impl treasure::TreasureRandom for Recorder {
    // The C# RespawnArtifact draw is the one-argument Next(max) overload
    // (Mission.Treasure.cs:129); the recorded form matches it.
    fn next_max(&mut self, max: i32) -> i32 {
        let v = NetRandom::next_range(&mut self.rng, 0, max).unwrap();
        self.log.push(format!("next||{v:x}"));
        v
    }
}

pub struct ShipState {
    pub id: i16,
    pub sector: usize,
    pub position: [f32; 3],
    pub velocity: [f32; 3],
    pub side: Option<i16>,
    pub pilot_type: u8,
    pub habm_rescue: bool,
    pub hull: Hull,
    pub hull_length: f32,
    pub dead: bool,
    pub station_side: Option<i16>,
    pub award: ShipAward,
    pub money: i32,
    pub resources: PowerupResources,
    // Live-mode motion legs (RS-H35 through the RS-H36 stage kernel).
    pub turn_rates: [f32; 3],
    pub stage: Option<StageMotion>,
}

pub struct StageMotion {
    pub mission: StageMission,
    pub handle: allegiance_server::world::arena::Handle,
}

pub struct World {
    pub mission: Mission,
    pub ships: Vec<ShipState>,
    /// Per-sector `_models` order (ships first at setup, treasures as added).
    pub model_order: Vec<Vec<ModelRef>>,
    pub clock: f64,
    pub rec: Recorder,
    pub side_counters: Vec<SideCounters>,
    pub scan: ScanOut,
    /// Per-sector `built` observation of the last resolve (the C# driver
    /// recomputes it through the production grid).
    pub grid_built: Vec<bool>,
    current_step: usize,
    out: String,
}

impl World {
    pub fn new(script: &Value) -> Self {
        let core = &script["core"];
        let seed = core["seed"].as_i64().unwrap() as i32;
        let p = &core["params"];
        let params = Params {
            player_sector_rate: fb(&p["playerSectorRate"]),
            neutral_sector_rate: fb(&p["neutralSectorRate"]),
            player_regen_set: p["playerRegenSet"].as_i64().unwrap() as i16,
            neutral_regen_set: p["neutralRegenSet"].as_i64().unwrap() as i16,
            player_start_set: p["playerStartSet"].as_i64().unwrap() as i16,
            neutral_start_set: p["neutralStartSet"].as_i64().unwrap() as i16,
            allow_developments: p["allowDevelopments"].as_bool().unwrap(),
        };
        let mut mission = Mission::new(
            &core["sectors"]
                .as_array()
                .unwrap()
                .iter()
                .map(|s| s["home"].as_bool().unwrap())
                .collect::<Vec<bool>>(),
        );
        mission.params = params;
        mission.allow_developments = core["allowDevelopments"].as_bool().unwrap();

        let mut ships = Vec::new();
        let mut model_order: Vec<Vec<ModelRef>> =
            (0..mission.sectors.len()).map(|_| Vec::new()).collect();
        for (k, s) in script["ships"].as_array().unwrap().iter().enumerate() {
            let hull = Hull::decode(&hex_bytes(s["hull"].as_str().unwrap())).unwrap();
            let pose = s["pose"].as_array().unwrap();
            let f = |i: usize| fb(&pose[i]);
            let st = ShipState {
                id: s["id"].as_i64().unwrap() as i16,
                sector: s["sector"].as_u64().unwrap() as usize,
                side: Some(s["sideId"].as_i64().unwrap() as i16),
                pilot_type: s["pilotType"].as_u64().unwrap() as u8,
                habm_rescue: hull
                    .habm_capabilities
                    .contains(core_parts::HullCapabilities::RESCUE),
                position: [f(0), f(1), f(2)],
                velocity: [f(3), f(4), f(5)],
                hull_length: hull.length.value(),
                hull: hull.clone(),
                dead: s["dead"].as_bool().unwrap(),
                station_side: if s["stationSide"].is_null() {
                    None
                } else {
                    Some(s["stationSide"].as_i64().unwrap() as i16)
                },
                award: ShipAward {
                    flag: if s["flag"].is_null() {
                        None
                    } else {
                        Some(s["flag"].as_i64().unwrap() as i16)
                    },
                    pending_offer: None,
                },
                money: s["money"].as_i64().unwrap() as i32,
                resources: PowerupResources {
                    hull_fraction: 1.0,
                    shield_fraction: 0.0,
                    has_shield: false,
                    energy: hull.max_energy.value(),
                    max_energy: hull.max_energy.value(),
                    fuel: hull.max_fuel.value(),
                    max_fuel: hull.max_fuel.value(),
                    ammo: hull.max_ammo,
                    max_ammo: hull.max_ammo,
                },
                turn_rates: if pose.len() >= 18 {
                    [f(15), f(16), f(17)]
                } else {
                    [0.0; 3]
                },
                stage: None,
            };
            model_order[st.sector].push(ModelRef::Ship(k));
            ships.push(st);
        }
        let n_sectors = mission.sectors.len();
        let grid_built = vec![false; n_sectors];
        Self {
            mission,
            ships,
            model_order,
            clock: 1000.0,
            rec: Recorder::new(seed),
            side_counters: (0..n_sectors).map(|_| SideCounters::default()).collect(),
            scan: ScanOut::default(),
            grid_built,
            current_step: 0,
            out: String::new(),
        }
    }

    pub fn run(&mut self, script: &Value) -> String {
        // Frozen table rows for the whole run (event-time lookups only).
        let sets = core_sets(script);
        let launchers = core_pairs(script, "launchers");
        let packs = core_pairs(script, "packs");
        let set_refs: Vec<(i16, &[SetEntry])> =
            sets.iter().map(|(id, e)| (*id, e.as_slice())).collect();
        let tables = Tables {
            sets: &set_refs,
            launchers: &launchers,
            packs: &packs,
        };
        for (step, v) in script["steps"].as_array().unwrap().iter().enumerate() {
            self.current_step = step;
            self.step(v, &tables);
            self.dump(step);
        }
        std::mem::take(&mut self.out)
    }

    fn add_treasure(&mut self, sector: usize) {
        // The treasure is already pushed; the ref points at the last slot.
        let index = self.mission.sectors[sector].treasures.len() - 1;
        self.model_order[sector].push(ModelRef::Treasure(index));
    }

    fn step(&mut self, v: &Value, tables: &Tables) {
        let step = self.current_step;
        let mode = v["mode"].as_str().unwrap();
        let outcome;
        let mark = self.rec.log.len();
        match mode {
            "generate" => {
                let si = v["sector"].as_u64().unwrap() as usize;
                let out = self.mission.generate(
                    self.clock,
                    si,
                    v["set"].as_i64().unwrap() as i16,
                    &mut self.rec,
                    tables,
                );
                match out {
                    GenOutcome::Created => {
                        self.add_treasure(si);
                        outcome = "created".into();
                    }
                    // The C# null carries several reasons; the trace names
                    // only the binary outcome — the draw log localizes any
                    // divergence.
                    GenOutcome::NoNeutralSector => outcome = "null".into(),
                    _ => outcome = "null".into(),
                }
            }
            "respawnArtifact" => {
                let out = self
                    .mission
                    .respawn_artifact(self.clock, &mut self.rec, tables);
                match out {
                    GenOutcome::Created => {
                        let (si, _) = *self.mission.all.last().unwrap();
                        self.add_treasure(si);
                        outcome = "created".into();
                    }
                    GenOutcome::NoNeutralSector => outcome = "null".into(),
                    _ => outcome = "null".into(),
                }
            }
            "regenerate" => {
                let elapsed = f64bits(v["elapsed"].as_str().unwrap());
                self.mission
                    .regenerate(self.clock, elapsed, &mut self.rec, tables);
                self.sync_model_order();
                outcome = "ok".into();
            }
            "populate" => {
                self.mission.populate(
                    self.clock,
                    v["homeCount"].as_i64().unwrap() as i32,
                    v["neutralCount"].as_i64().unwrap() as i32,
                    v["artifacts"].as_bool().unwrap(),
                    &mut self.rec,
                    tables,
                );
                self.sync_model_order();
                outcome = "ok".into();
            }
            "placeTreasure" => {
                let si = v["sector"].as_u64().unwrap() as usize;
                let data = TreasureData {
                    p0: vec3(&v["p0"]),
                    v0: vec3(&v["v0"]),
                    lifespan: fb(&v["lifespan"]),
                    time0: v["time0"].as_u64().unwrap() as u32,
                    object_id: if v["objectId"].is_null() {
                        self.mission.alloc_object_id()
                    } else {
                        v["objectId"].as_i64().unwrap() as i16
                    },
                    treasure_id: v["treasureId"].as_i64().unwrap() as i16,
                    cluster_id: si as i16,
                    amount: v["amount"].as_i64().unwrap() as i16,
                    code: v["code"].as_u64().unwrap() as u8,
                    create_now: v["createNow"].as_bool().unwrap(),
                };
                let t = Treasure::new(data, si, self.clock);
                self.mission.sectors[si].treasures.push(t);
                self.mission
                    .all
                    .push((si, self.mission.sectors[si].treasures.len() - 1));
                self.add_treasure(si);
                outcome = "placed".into();
            }
            "move" => {
                let k = v["ship"].as_u64().unwrap() as usize;
                let pose = v["pose"].as_array().unwrap();
                let f = |i: usize| fb(&pose[i]);
                self.ships[k].position = [f(0), f(1), f(2)];
                self.ships[k].velocity = [f(3), f(4), f(5)];
                outcome = "ok".into();
            }
            "resolve" => {
                let dt = fb(&v["dt"]);
                self.resolve_sector_all(dt);
                outcome = "ok".into();
            }
            "drain" => outcome = self.drain(),
            "updateTreasures" => {
                let now = f64bits(v["now"].as_str().unwrap());
                let defers = v["defers"].as_bool().unwrap_or(false);
                self.clock = now;
                outcome = self.update_treasures(defers);
            }
            "killShip" => {
                let k = v["ship"].as_u64().unwrap() as usize;
                let (sector, position, velocity, hull_length) = {
                    let s = &self.ships[k];
                    (
                        s.sector,
                        Vector(s.position),
                        Vector(s.velocity),
                        s.hull_length,
                    )
                };
                let time0 = v["time0"].as_u64().unwrap() as u32;
                let mut count = 0;
                for d in v["drops"].as_array().unwrap() {
                    let kind = d["kind"].as_str().unwrap();
                    let amount = d["amount"].as_i64().unwrap() as i16;
                    let part_id = d["partId"].as_i64().unwrap() as i16;
                    let drop = match kind {
                        "magazine" => DropAmount::Magazine(amount),
                        "dispenser" => DropAmount::Dispenser(amount),
                        "pack" => DropAmount::Pack(amount),
                        _ => DropAmount::Other,
                    };
                    // Native KillShipEvent lifetimes: parts 60 s, ammo 30 s
                    // (FedSrv.CPP:11694,11724); dv = 100 throughout.
                    let lifespan = if kind == "ammo" { 30.0 } else { 60.0 };
                    if let Some(amount) = drop.resolve() {
                        let id = self.mission.alloc_object_id();
                        let t = drop_treasure(
                            part_id,
                            CODE_PART,
                            amount,
                            position,
                            velocity,
                            hull_length,
                            100.0,
                            lifespan,
                            sector,
                            sector as i16,
                            self.clock,
                            time0,
                            id,
                            &mut self.rec,
                        );
                        self.mission.sectors[sector].treasures.push(t);
                        self.mission
                            .all
                            .push((sector, self.mission.sectors[sector].treasures.len() - 1));
                        self.add_treasure(sector);
                        count += 1;
                    }
                }
                // The kill-ship flag leg (FedSrv.CPP:11744-11753).
                if let Some(sid) = self.ships[k].award.flag {
                    let id = self.mission.alloc_object_id();
                    let t = create_flag_treasure(
                        sid,
                        position,
                        velocity,
                        hull_length,
                        sector,
                        sector as i16,
                        self.clock,
                        time0,
                        id,
                        &mut self.rec,
                    );
                    self.mission.sectors[sector].treasures.push(t);
                    self.mission
                        .all
                        .push((sector, self.mission.sectors[sector].treasures.len() - 1));
                    self.add_treasure(sector);
                    count += 1;
                }
                self.ships[k].award.flag = None;
                // Ship.cs:728 — death clears the pending offer.
                self.ships[k].award.pending_offer = None;
                // SetFraction(0): Dead => _fraction <= 0 (Ship.cs:683,725).
                self.ships[k].resources.hull_fraction = 0.0;
                self.ships[k].dead = true;
                outcome = format!("dead|drops{count}");
            }
            "secureFlag" => {
                let k = v["ship"].as_u64().unwrap() as usize;
                let ship_side = self.ships[k].side;
                let station_side = Some(v["stationSide"].as_i64().unwrap() as i16);
                let carried = self.ships[k].award.flag;
                let counters = &mut self.side_counters[ship_side.unwrap() as usize];
                match secure_flag(carried, ship_side, station_side, counters) {
                    Some(kind) => {
                        // Native clears the hand on a secure (FedSrv.CPP:13139).
                        self.ships[k].award.flag = None;
                        outcome = format!("secured|{kind}");
                    }
                    None => outcome = "refused".into(),
                }
            }
            "setMoney" => {
                let k = v["ship"].as_u64().unwrap() as usize;
                self.ships[k].money = v["money"].as_i64().unwrap() as i32;
                outcome = "ok".into();
            }
            "liveTick" => {
                let now = f64bits(v["now"].as_str().unwrap());
                let dt = fb(&v["dt"]);
                self.clock = now;
                for (k, c) in v["controls"].as_array().unwrap().iter().enumerate() {
                    self.live_controls(k, c);
                }
                outcome = self.update_treasures(false);
                self.resolve_sector_all(dt);
            }
            other => panic!("mode {other}"),
        }
        for line in self.rec.log.drain(mark..) {
            writeln!(self.out, "draw|{step}|{line}").unwrap();
        }
        writeln!(self.out, "step|{step}|{mode}|{outcome}").unwrap();
    }

    /// regenerate/populate create treasures in bulk; append the new model
    /// refs (the C# `_models` order appends each Add).
    fn sync_model_order(&mut self) {
        for si in 0..self.mission.sectors.len() {
            let have = self.model_order[si]
                .iter()
                .filter(|m| matches!(m, ModelRef::Treasure(_)))
                .count();
            for idx in have..self.mission.sectors[si].treasures.len() {
                self.model_order[si].push(ModelRef::Treasure(idx));
            }
        }
    }

    fn update_treasures(&mut self, defers: bool) -> String {
        let now = self.clock;
        let mut expired = 0;
        for si in 0..self.mission.sectors.len() {
            for t in self.mission.sectors[si].treasures.iter_mut() {
                if !t.alive {
                    continue;
                }
                if !t.update(now, defers) {
                    expired += 1;
                    writeln!(
                        self.out,
                        "destroyed|{}|{}|{si}",
                        self.current_step, t.data.object_id
                    )
                    .unwrap();
                }
            }
        }
        format!("ok|expired{expired}")
    }

    fn resolve_sector_all(&mut self, dt: f32) {
        let step = self.current_step;
        for si in 0..self.mission.sectors.len() {
            let ships: Vec<ShipScan> = self
                .ships
                .iter()
                .map(|s| ShipScan {
                    index: 0,
                    position: Vector(s.position),
                    collision_velocity: Vector(s.velocity),
                    hull_length: s.hull_length,
                    pilot_type: s.pilot_type,
                    side_id: s.side,
                    dead: s.dead,
                    station_docked: s.station_side.is_some(),
                    habm_rescue: s.habm_rescue,
                    flag: s.award.flag,
                })
                .collect();
            self.grid_built[si] = false;
            treasure::scan_pickups(
                &mut self.mission.sectors[si],
                &self.model_order[si],
                &ships,
                self.clock,
                dt,
                &mut self.scan,
            );
            // The site-call log (HitTreasureEvent order) and the scan record
            // emission happen here, while the grid mapping is still live.
            for ship_idx in self.scan.ship_order.clone() {
                let r = &self.scan.records[ship_idx];
                if !r.active {
                    continue;
                }
                // touched are grid indices; the pick line carries the
                // treasure's object id (the stable identity both sides share).
                for g in &r.touched {
                    let entry = self.mission.sectors[si].grid.treasures[*g];
                    let object_id = self.mission.sectors[si].treasures[entry.index]
                        .data
                        .object_id;
                    let accepted = r.accepted.contains(g);
                    writeln!(
                        self.out,
                        "pick|{step}|{si}|{ship_idx}|{object_id}|{}",
                        u8::from(accepted)
                    )
                    .unwrap();
                }
                write!(
                    self.out,
                    "scan|{step}|{si}|{ship_idx}|{}",
                    u8::from(r.indexed)
                )
                .unwrap();
                for c in &r.candidates {
                    write!(self.out, "|c{}", c).unwrap();
                }
                for g in &r.accepted {
                    let entry = self.mission.sectors[si].grid.treasures[*g];
                    let object_id = self.mission.sectors[si].treasures[entry.index]
                        .data
                        .object_id;
                    write!(self.out, "|a{object_id}").unwrap();
                }
                self.out.push('\n');
            }
            // `built`: whether the pass indexed at all (Build returned true
            // for the first eligible ship).
            self.grid_built[si] = self.scan.built;
        }
    }

    /// The PerformTreasurePickup tree over this tick's queued pickups, in
    /// queue order (the host drain of Server.Broadcast.cs:354-359).
    fn drain(&mut self) -> String {
        let step = self.current_step;
        let mut n = 0;
        for si in 0..self.mission.sectors.len() {
            let pickups: Vec<(usize, usize)> = self.mission.sectors[si].pickups.clone();
            self.mission.sectors[si].pickups.clear();
            for (k, gi) in &pickups {
                // The queued pair carries the SECTOR treasure index (scan_pickups
                // pushes (si, ti) with ti the grid index); map through the grid.
                let sector = si;
                let ti = self.mission.sectors[sector].grid.treasures[*gi].index;
                let object_id = self.mission.sectors[sector].treasures[ti].data.object_id;
                {
                    let t = &self.mission.sectors[sector].treasures[ti];
                    let ship = &mut self.ships[*k];
                    let award = apply_award(&mut ship.award, Some(&mut ship.resources), t);
                    // The cash credit: the host wallet clamp (FedSrv.CPP:13609).
                    if let Award::Cash { amount } = award {
                        ship.money = credit_wallet(ship.money, amount);
                    }
                    writeln!(
                        self.out,
                        "award|{step}|ship{k}|obj{}|{}",
                        object_id,
                        match award {
                            Award::Cash { amount } => format!("cash|{amount}"),
                            Award::Part {
                                part_id,
                                amount,
                                offered,
                            } => {
                                format!("part|{part_id}|{amount}|{}", if offered { 1 } else { 0 })
                            }
                            Award::Powerup { bits } => format!("powerup|{bits}"),
                            Award::Flag { side } => format!("flag|{side}"),
                        }
                    )
                    .unwrap();
                }
                // KillTreasureEvent always fires on any successful hit
                // (FedSrv.CPP:13627-13628).
                self.mission.sectors[sector].treasures[ti].alive = false;
                n += 1;
            }
        }
        format!("drained{n}")
    }

    fn live_controls(&mut self, k: usize, c: &Value) {
        let values = c["values"].as_array().unwrap();
        let f = |i: usize| fb(&values[i]);
        let controls = motion::Controls {
            axes: [f(0), f(1), f(2)],
            throttle: f(3),
        };
        let state_m = c["state"].as_i64().unwrap() as i32;
        let ship = &self.ships[k];
        let hull = ship.hull.clone();
        let turn_rates = ship.turn_rates;
        let start = (ship.position, ship.velocity, ship.resources.fuel, ship.id);
        let stage = self.ships[k].stage.get_or_insert_with(|| {
            let stats = HullStats::from_side(&hull, None);
            // The C# ship's clock seeds at InitClock(1000.0) — the world
            // start — so the first tape tick (1000.05) is a real dt.
            let mut mission = StageMission::new(1000.0, 1);
            mission.sectors.push(stages::Sector::new(0, 1000.0, 4));
            let mut model = StageModel::new(start.3, 1000.0);
            model.position = Vector(start.0);
            model.ship = Some(ShipMotion {
                inputs: motion::Inputs {
                    controls: motion::Controls {
                        axes: [0.0; 3],
                        throttle: -1.0,
                    },
                    state_m: 0,
                    hull: stats,
                    afterburner_max_thrust: 0.0,
                    afterburner_power: 0.0,
                    ripcording: false,
                },
                kinematics: motion::Kinematics {
                    velocity: Vector(start.1),
                    orientation: Default::default(),
                    turn_rates,
                },
                afterburner: None,
                fuel: start.2,
            });
            let handle = mission.insert(model, 0);
            StageMotion { mission, handle }
        });
        {
            let m = stage.mission.model_mut(stage.handle).unwrap();
            let sm = m.ship.as_mut().unwrap();
            sm.inputs.controls = controls;
            sm.inputs.state_m = state_m;
        }
        let mut hook = |_mission: &mut StageMission, _event: Event| {};
        stage.mission.update_sector(0, self.clock, &mut hook);

        let m = stage.mission.model(stage.handle).unwrap();
        let pos = m.position;
        let vel = m
            .ship
            .as_ref()
            .map(|sm| sm.kinematics.velocity)
            .unwrap_or(Vector::ZERO);
        let fuel = m.ship.as_ref().map(|sm| sm.fuel).unwrap_or(0.0);
        let ship = &mut self.ships[k];
        ship.position = pos.0;
        ship.velocity = vel.0;
        ship.resources.fuel = fuel;
    }

    /// The bench loop body: the treasure drift/expiry leg plus the sector
    /// pickup resolve — the RS-H47 steady state (no generation, no events).
    pub fn bench_tick(&mut self, now: f64) -> String {
        self.clock = now;
        let outcome = self.update_treasures(false);
        self.resolve_sector_all(0.05);
        outcome
    }

    fn dump(&mut self, step: usize) {
        writeln!(self.out, "clock|{step}|{:016x}", self.clock.to_bits()).unwrap();
        for si in 0..self.mission.sectors.len() {
            writeln!(
                self.out,
                "sector|{step}|{si}|{:016x}",
                self.mission.sectors[si].pending.to_bits()
            )
            .unwrap();
        }
        for si in 0..self.mission.sectors.len() {
            for t in self.mission.sectors[si].treasures.iter() {
                if !t.alive {
                    continue;
                }
                write!(
                    self.out,
                    "treasure|{step}|{}|{si}|{}|{}|{}|{:016x}|{:016x}",
                    t.data.object_id,
                    t.code(),
                    t.data.amount,
                    t.data.treasure_id,
                    t.created_at.to_bits(),
                    t.expire_at.to_bits()
                )
                .unwrap();
                for v in t
                    .position
                    .0
                    .into_iter()
                    .chain(t.previous_position.0)
                    .chain(t.velocity.0)
                    .chain(t.sweep_velocity.0)
                {
                    write!(self.out, "|{:08x}", v.to_bits()).unwrap();
                }
                self.out.push('\n');
            }
        }
        for (k, s) in self.ships.iter().enumerate() {
            write!(self.out, "ship|{step}|{k}|{}", u8::from(s.dead)).unwrap();
            match s.award.flag {
                Some(fl) => write!(self.out, "|{:04x}", fl as u16).unwrap(),
                None => self.out.push_str("|----"),
            }
            match s.award.pending_offer {
                Some((p, a)) => {
                    write!(self.out, "|{:04x}|{:04x}", p as u16, a as u16).unwrap();
                }
                None => self.out.push_str("|----|----"),
            }
            write!(self.out, "|{:08x}|", s.money as u32).unwrap();
            for v in [
                s.resources.hull_fraction,
                s.resources.shield_fraction,
                s.resources.energy,
                s.resources.fuel,
            ] {
                write!(self.out, "{:08x}|", v.to_bits()).unwrap();
            }
            write!(self.out, "{:04x}", s.resources.ammo as u16).unwrap();
            for v in s.position.into_iter().chain(s.velocity) {
                write!(self.out, "|{:08x}", v.to_bits()).unwrap();
            }
            self.out.push('\n');
        }
        for (si, c) in self.side_counters.iter().enumerate() {
            writeln!(
                self.out,
                "side|{step}|{si}|{:04x}|{:04x}",
                c.flags as u16, c.artifacts as u16
            )
            .unwrap();
        }
        for si in 0..self.mission.sectors.len() {
            writeln!(
                self.out,
                "grid|{step}|{si}|{}",
                u8::from(self.grid_built[si])
            )
            .unwrap();
        }
    }
}

fn core_sets(script: &Value) -> Vec<(i16, Vec<SetEntry>)> {
    script["core"]["sets"]
        .as_array()
        .unwrap()
        .iter()
        .map(|s| {
            (
                s["id"].as_i64().unwrap() as i16,
                s["entries"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|e| {
                        (
                            e[0].as_u64().unwrap() as u16,
                            e[1].as_u64().unwrap() as u8,
                            e[2].as_u64().unwrap() as u8,
                        )
                    })
                    .collect(),
            )
        })
        .collect()
}

fn core_pairs(script: &Value, key: &str) -> Vec<(i16, i16)> {
    script["core"][key]
        .as_array()
        .unwrap()
        .iter()
        .map(|p| (p[0].as_i64().unwrap() as i16, p[1].as_i64().unwrap() as i16))
        .collect()
}

pub fn trace(script: &Value) -> String {
    let mut world = World::new(script);
    world.run(script)
}
