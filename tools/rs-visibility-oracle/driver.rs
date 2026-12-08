//! RS-H50 Rust arm of the visibility differential. Mirrors Program.cs field for
//! field: the same script, the same object enumeration order (models → stations
//! → warps → asteroids), the same cadence byte, the same per-(recipient, kind,
//! id) discovery latch feed, and the same canonical trace.
//!
//! The host side here (participant construction from the world objects) is the
//! RS-H24/RS-H27 world bookkeeping; the rules under test are in
//! `allegiance_server::visibility`.
use allegiance_server::sim::motion::Vector;
use allegiance_server::visibility::{
    latch::DiscoveryLatch,
    math::SightBody,
    state::SideVisibility,
    sweep::{Participant, Resolution, SideInfo, Sweep},
};
use serde_json::{Value, json};
use std::fmt::Write as _;

pub const OT_SHIP: i16 = 0;
pub const OT_STATION: i16 = 1;
pub const OT_MINE: i16 = 3;
pub const OT_PROBE: i16 = 4;
pub const OT_ASTEROID: i16 = 5;
pub const OT_WARP: i16 = 7;
pub const OT_TREASURE: i16 = 8;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Kind {
    Ship,
    Station,
    Probe,
    Mine,
    Treasure,
    Warp,
    Asteroid,
}

impl Kind {
    fn code(self) -> u8 {
        match self {
            Kind::Ship => OT_SHIP as u8,
            Kind::Station => OT_STATION as u8,
            Kind::Probe => OT_PROBE as u8,
            Kind::Mine => OT_MINE as u8,
            Kind::Asteroid => OT_ASTEROID as u8,
            Kind::Warp => OT_WARP as u8,
            Kind::Treasure => OT_TREASURE as u8,
        }
    }
    fn name(self) -> &'static str {
        match self {
            Kind::Ship => "ship",
            Kind::Station => "station",
            Kind::Probe => "probe",
            Kind::Mine => "mine",
            Kind::Treasure => "treasure",
            Kind::Warp => "warp",
            Kind::Asteroid => "asteroid",
        }
    }
}

#[derive(Clone, Debug)]
pub struct Obj {
    pub kind: Kind,
    pub id: i16,
    pub sector: usize,
    pub side: Option<i16>,
    pub alive: bool,
    pub in_sector: bool,
    pub docked: bool,
    pub position: Vector,
    pub radius: f32,
    pub scanner_range: f32,
    pub signature: f32,
    pub predictable: bool,
    /// Ships only: the hull's base signature and scanner range, and the cloak
    /// factor the tape sets (effective signature = base * cloak).
    pub hull_signature: f32,
    pub hull_range: f32,
    pub cloak: f32,
    pub destination: i16,
}

pub struct World {
    pub sides: Vec<SideInfo>,
    pub sector_ids: Vec<i16>,
    /// `_models` insertion order per sector (ships/probes/mines/treasures).
    pub models: Vec<Vec<usize>>,
    pub stations: Vec<Vec<usize>>,
    pub warps: Vec<Vec<usize>>,
    pub rocks: Vec<Vec<usize>>,
    pub objects: Vec<Obj>,
    pub states: Vec<SideVisibility>,
    pub allied_viz: bool,
    pub allied_pairs: Vec<(i16, i16)>,
    pub resolution: Vec<Resolution>,
}

fn bits(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().unwrap() as u32)
}

fn vec3(v: &Value) -> Vector {
    let a = v.as_array().unwrap();
    Vector([bits(&a[0]), bits(&a[1]), bits(&a[2])])
}

fn hull_fields(hex: &str) -> (f32, f32, f32) {
    let b = hex_to_bytes(hex);
    let f = |o: usize| f32::from_le_bytes([b[o], b[o + 1], b[o + 2], b[o + 3]]);
    (f(368), f(412), f(424))
}

fn hex_to_bytes(hex: &str) -> Vec<u8> {
    (0..hex.len() / 2)
        .map(|i| u8::from_str_radix(&hex[2 * i..2 * i + 2], 16).unwrap())
        .collect()
}

impl World {
    pub fn new(script: &Value) -> Self {
        let sides: Vec<SideInfo> = script["sides"]
            .as_array()
            .unwrap()
            .iter()
            .map(|s| SideInfo {
                id: s["id"].as_i64().unwrap() as i16,
                ally_group: s["allyGroup"].as_i64().map(|g| g as i8),
                signature_resistance: bits(&s["signature"]),
            })
            .collect();
        let scan_factors: Vec<(i16, f32)> = script["sides"]
            .as_array()
            .unwrap()
            .iter()
            .map(|s| (s["id"].as_i64().unwrap() as i16, bits(&s["scanRange"])))
            .collect();
        let scan_of = |side: i16| -> f32 {
            scan_factors
                .iter()
                .find(|&&(id, _)| id == side)
                .map(|&(_, f)| f)
                .unwrap_or(1.0)
        };
        let sector_ids: Vec<i16> = script["sectors"]
            .as_array()
            .unwrap()
            .iter()
            .map(|s| s["id"].as_i64().unwrap() as i16)
            .collect();
        let n = sector_ids.len();
        let mut world = Self {
            sides,
            sector_ids,
            models: vec![Vec::new(); n],
            stations: vec![Vec::new(); n],
            warps: vec![Vec::new(); n],
            rocks: vec![Vec::new(); n],
            objects: Vec::new(),
            states: Vec::new(),
            allied_viz: false,
            allied_pairs: Vec::new(),
            resolution: (0..n).map(|_| Resolution::new()).collect(),
        };
        let push = |world: &mut World, o: Obj| -> usize {
            let index = world.objects.len();
            world.states.push(SideVisibility::new(o.predictable));
            world.objects.push(o);
            index
        };
        for s in script["ships"].as_array().unwrap() {
            let (sig, range, len) = hull_fields(s["hull"].as_str().unwrap());
            let side = s["side"].as_i64().unwrap() as i16;
            let sector = s["sector"].as_i64().unwrap() as usize;
            let cloak = bits(&s["cloak"]);
            let o = Obj {
                kind: Kind::Ship,
                id: s["id"].as_i64().unwrap() as i16,
                sector,
                side: Some(side),
                alive: true,
                in_sector: true,
                docked: false,
                position: vec3(&s["pose"]),
                radius: 0.5 * len,
                scanner_range: range * scan_of(side),
                signature: sig * cloak,
                predictable: false,
                hull_signature: sig,
                hull_range: range,
                cloak,
                destination: 0,
            };
            let i = push(&mut world, o);
            world.models[sector].push(i);
        }
        for s in script["stations"].as_array().unwrap() {
            let side = s["side"].as_i64().unwrap() as i16;
            let sector = s["sector"].as_i64().unwrap() as usize;
            let o = Obj {
                kind: Kind::Station,
                id: s["id"].as_i64().unwrap() as i16,
                sector,
                side: Some(side),
                alive: true,
                in_sector: true,
                docked: false,
                position: vec3(&s["position"]),
                radius: bits(&s["radius"]),
                scanner_range: bits(&s["scannerRange"]) * scan_of(side),
                signature: bits(&s["signature"]),
                predictable: true,
                hull_signature: 0.0,
                hull_range: 0.0,
                cloak: 1.0,
                destination: 0,
            };
            let i = push(&mut world, o);
            world.stations[sector].push(i);
        }
        for s in script["probes"].as_array().unwrap() {
            let side = s["side"].as_i64().unwrap() as i16;
            let sector = s["sector"].as_i64().unwrap() as usize;
            let o = Obj {
                kind: Kind::Probe,
                id: s["id"].as_i64().unwrap() as i16,
                sector,
                side: Some(side),
                alive: true,
                in_sector: true,
                docked: false,
                position: vec3(&s["position"]),
                radius: bits(&s["radius"]),
                scanner_range: bits(&s["scannerRange"]) * scan_of(side),
                signature: bits(&s["signature"]),
                predictable: true,
                hull_signature: 0.0,
                hull_range: 0.0,
                cloak: 1.0,
                destination: 0,
            };
            let i = push(&mut world, o);
            world.models[sector].push(i);
        }
        for s in script["mines"].as_array().unwrap() {
            let sector = s["sector"].as_i64().unwrap() as usize;
            let launcher_id = s["launcher"].as_i64().unwrap() as i16;
            let launcher = world
                .objects
                .iter()
                .position(|o| o.kind == Kind::Ship && o.id == launcher_id);
            let o = Obj {
                kind: Kind::Mine,
                id: s["id"].as_i64().unwrap() as i16,
                sector,
                side: launcher.and_then(|index| world.objects[index].side),
                alive: true,
                in_sector: true,
                docked: false,
                position: vec3(&s["position"]),
                radius: bits(&s["radius"]),
                scanner_range: 0.0,
                signature: bits(&s["signature"]),
                predictable: true,
                hull_signature: 0.0,
                hull_range: 0.0,
                cloak: 1.0,
                destination: 0,
            };
            let i = push(&mut world, o);
            world.models[sector].push(i);
        }
        for s in script["treasures"].as_array().unwrap() {
            let sector = s["sector"].as_i64().unwrap() as usize;
            let o = Obj {
                kind: Kind::Treasure,
                id: s["id"].as_i64().unwrap() as i16,
                sector,
                side: None,
                alive: true,
                in_sector: true,
                docked: false,
                position: vec3(&s["position"]),
                radius: 5.0,
                scanner_range: 0.0,
                signature: 1.0,
                predictable: true,
                hull_signature: 0.0,
                hull_range: 0.0,
                cloak: 1.0,
                destination: 0,
            };
            let i = push(&mut world, o);
            world.models[sector].push(i);
        }
        for s in script["warps"].as_array().unwrap() {
            let sector = s["sector"].as_i64().unwrap() as usize;
            let o = Obj {
                kind: Kind::Warp,
                id: s["id"].as_i64().unwrap() as i16,
                sector,
                side: None,
                alive: true,
                in_sector: true,
                docked: false,
                position: vec3(&s["position"]),
                radius: s["radius"].as_i64().unwrap() as f32,
                scanner_range: 0.0,
                signature: bits(&s["signature"]),
                predictable: true,
                hull_signature: 0.0,
                hull_range: 0.0,
                cloak: 1.0,
                destination: s["destination"].as_i64().unwrap() as i16,
            };
            let i = push(&mut world, o);
            // ResolvedWarp is the only model carrying the native discovery callback
            // (C# `new(side => ThingSiteMission?.RecordWarpDiscovery(side))`).
            world.states[i].discovery_hook = true;
            world.warps[sector].push(i);
        }
        for s in script["asteroids"].as_array().unwrap() {
            let sector = s["sector"].as_i64().unwrap() as usize;
            let o = Obj {
                kind: Kind::Asteroid,
                id: s["id"].as_i64().unwrap() as i16,
                sector,
                side: None,
                alive: true,
                in_sector: true,
                docked: false,
                position: vec3(&s["position"]),
                radius: bits(&s["radius"]) as i16 as f32,
                scanner_range: 0.0,
                signature: bits(&s["signature"]),
                predictable: true,
                hull_signature: 0.0,
                hull_range: 0.0,
                cloak: 1.0,
                destination: 0,
            };
            let i = push(&mut world, o);
            world.rocks[sector].push(i);
        }
        world
    }

    /// Build the sector's participants in the C# enumeration order: `_models`,
    /// then stations, then warps, then asteroids. Docked/boarded ships are
    /// collected as the detached (P851) set instead.
    fn participants(
        &self,
        sector: usize,
        parts: &mut Vec<Participant>,
        detached: &mut Vec<(usize, i16)>,
    ) {
        parts.clear();
        detached.clear();
        for &i in &self.models[sector] {
            let o = &self.objects[i];
            if o.kind == Kind::Ship && o.docked {
                if let Some(side) = o.side {
                    detached.push((i, side));
                }
                continue;
            }
            let identity = match o.kind {
                Kind::Ship => (OT_SHIP, o.id),
                Kind::Probe => (OT_PROBE, o.id),
                _ => (-1, -1),
            };
            parts.push(Participant {
                body: i,
                side: o.side,
                position: o.position,
                radius: o.radius,
                scanner_range: o.scanner_range,
                signature: o.signature,
                ot: identity.0,
                oid: identity.1,
                is_scanner: matches!(o.kind, Kind::Ship | Kind::Probe),
                carries_flag: false,
            });
        }
        for &i in &self.stations[sector] {
            let o = &self.objects[i];
            parts.push(Participant {
                body: i,
                side: o.side,
                position: o.position,
                radius: o.radius,
                scanner_range: o.scanner_range,
                signature: o.signature,
                ot: OT_STATION,
                oid: o.id,
                is_scanner: true,
                carries_flag: false,
            });
        }
        for &i in &self.warps[sector] {
            let o = &self.objects[i];
            parts.push(Participant {
                body: i,
                side: None,
                position: o.position,
                radius: o.radius,
                scanner_range: 0.0,
                signature: o.signature,
                ot: -1,
                oid: -1,
                is_scanner: false,
                carries_flag: false,
            });
        }
        for &i in &self.rocks[sector] {
            let o = &self.objects[i];
            parts.push(Participant {
                body: i,
                side: None,
                position: o.position,
                radius: o.radius,
                scanner_range: 0.0,
                signature: o.signature,
                ot: -1,
                oid: -1,
                is_scanner: false,
                carries_flag: false,
            });
        }
    }

    fn occluders(&self, sector: usize, out: &mut Vec<SightBody>) {
        out.clear();
        for &i in &self.rocks[sector] {
            let o = &self.objects[i];
            out.push(SightBody::new(o.position, o.radius));
        }
    }

    /// `_warps` order: `(warp, partner)` where the partner is the warp whose id
    /// equals the warp's destination (C# `ResolvedWarp.Partner`).
    fn warp_pairs(&self, sector: usize, out: &mut Vec<(usize, Option<usize>)>) {
        out.clear();
        for &i in &self.warps[sector] {
            let destination = self.objects[i].destination;
            let partner = self
                .objects
                .iter()
                .position(|o| o.kind == Kind::Warp && o.id == destination);
            out.push((i, partner));
        }
    }

    fn sweep(&mut self, sector: usize, sweep: &mut Sweep) -> bool {
        if !sweep.due() {
            return false;
        }
        self.pass(sector);
        true
    }

    /// One visibility pass, unthrottled (the cadence gate is `Sweep::due`).
    pub fn pass(&mut self, sector: usize) {
        let mut parts = Vec::new();
        let mut detached = Vec::new();
        self.participants(sector, &mut parts, &mut detached);
        let mut occ = Vec::new();
        self.occluders(sector, &mut occ);
        let mut pairs = Vec::new();
        self.warp_pairs(sector, &mut pairs);
        self.resolution[sector].resolve(
            self.sector_ids[sector],
            &parts,
            &self.sides,
            &self.allied_pairs,
            self.allied_viz,
            &occ,
            &mut self.states,
            &detached,
            &pairs,
        );
    }
}

/// `Sector.ResolveCrossSideVisibility` is `Sector.Update`'s every-10th pass in C#
/// (P324); the Rust port keeps the same counter per sector.
pub fn trace(script: &Value) -> String {
    let mut world = World::new(script);
    let mut latch = DiscoveryLatch::new();
    let mut sweeps: Vec<Sweep> = (0..world.sector_ids.len())
        .map(|_| Sweep::default())
        .collect();
    let mut out = String::new();
    for (step, c) in script["steps"].as_array().unwrap().iter().enumerate() {
        let mode = c["mode"].as_str().unwrap();
        let outcome: &str;
        match mode {
            "sweep" => {
                let mut due = false;
                for (sector, sweep) in sweeps.iter_mut().enumerate() {
                    due |= world.sweep(sector, sweep);
                }
                outcome = if due { "ran" } else { "skipped" };
            }
            "passes" => {
                let n = c["n"].as_u64().unwrap();
                for _ in 0..n {
                    for (sector, sweep) in sweeps.iter_mut().enumerate() {
                        world.sweep(sector, sweep);
                    }
                }
                outcome = "passed";
            }
            "allied" => {
                world.allied_viz = c["on"].as_bool().unwrap();
                outcome = if world.allied_viz { "on" } else { "off" };
            }
            "friendly" => {
                let a = c["a"].as_i64().unwrap() as i16;
                let b = c["b"].as_i64().unwrap() as i16;
                if c["on"].as_bool().unwrap() {
                    world.allied_pairs.push((a, b));
                } else {
                    world.allied_pairs.retain(|&p| p != (a, b));
                }
                outcome = "ok";
            }
            "move" => {
                let i = pick(
                    &world,
                    c["object"].as_str().unwrap(),
                    c["index"].as_u64().unwrap() as usize,
                );
                world.objects[i].position = vec3(&c["position"]);
                outcome = "moved";
            }
            "cloak" => {
                let i = ship(&world, c["index"].as_u64().unwrap() as usize);
                let cloak = bits(&c["value"]);
                let o = &mut world.objects[i];
                o.cloak = cloak;
                o.signature = o.hull_signature * cloak;
                outcome = "cloaked";
            }
            "leave" => {
                let i = ship(&world, c["index"].as_u64().unwrap() as usize);
                let sector = world.objects[i].sector;
                world.models[sector].retain(|&m| m != i);
                world.objects[i].in_sector = false;
                outcome = "left";
            }
            "enter" => {
                let i = ship(&world, c["index"].as_u64().unwrap() as usize);
                let sector = world.objects[i].sector;
                world.models[sector].push(i);
                world.objects[i].in_sector = true;
                outcome = "entered";
            }
            "dock" => {
                let i = ship(&world, c["index"].as_u64().unwrap() as usize);
                world.objects[i].docked = true;
                outcome = "docked";
            }
            "undock" => {
                let i = ship(&world, c["index"].as_u64().unwrap() as usize);
                world.objects[i].docked = false;
                outcome = "undocked";
            }
            "respawn" => {
                let i = ship(&world, c["index"].as_u64().unwrap() as usize);
                let sector = world.objects[i].sector;
                if world.objects[i].in_sector {
                    world.models[sector].retain(|&m| m != i);
                }
                // A new object with the same (kind, id): fresh visibility state.
                let (side, position, cloak, base, range) = {
                    let o = &world.objects[i];
                    (o.side, o.position, o.cloak, o.hull_signature, o.hull_range)
                };
                world.states[i] = SideVisibility::new(false);
                let scan = world
                    .sides
                    .iter()
                    .find(|s| Some(s.id) == side)
                    .map(|_| 1.0)
                    .unwrap_or(1.0);
                let o = &mut world.objects[i];
                o.alive = true;
                o.position = position;
                o.signature = base * cloak;
                o.scanner_range = range * scan;
                o.side = side;
                o.in_sector = true;
                world.models[sector].push(i);
                outcome = "respawned";
            }
            other => panic!("step mode {other}"),
        }
        let _ = writeln!(out, "step|{step}|{mode}|{outcome}");
        dump(&mut world, &mut latch, step, &mut out);
    }
    out
}

fn pick(world: &World, kind: &str, index: usize) -> usize {
    let k = match kind {
        "ship" => Kind::Ship,
        "station" => Kind::Station,
        "probe" => Kind::Probe,
        "mine" => Kind::Mine,
        "treasure" => Kind::Treasure,
        "warp" => Kind::Warp,
        "asteroid" => Kind::Asteroid,
        other => panic!("object kind {other}"),
    };
    // The script's per-kind index maps to the creation-order position of that kind.
    world
        .objects
        .iter()
        .enumerate()
        .filter(|(_, o)| o.kind == k)
        .nth(index)
        .map(|(i, _)| i)
        .expect("object index")
}

fn ship(world: &World, index: usize) -> usize {
    pick(world, "ship", index)
}

fn dump(world: &mut World, latch: &mut DiscoveryLatch, step: usize, out: &mut String) {
    for (index, o) in world.objects.iter().enumerate() {
        if !o.alive {
            continue;
        }
        let sv = &world.states[index];
        let _ = writeln!(
            out,
            "obj|{step}|{index}|{}|{}|{}|{}",
            o.kind.name(),
            o.id,
            o.side.map_or("-".to_string(), |s| s.to_string()),
            if sv.predictable { 1 } else { 0 }
        );
        for side in world.sides.iter() {
            let seen = sv.seen_by_side(side.id);
            let (ot, oid) = sv.last_spotter_for(side.id);
            let _ = writeln!(
                out,
                "vis|{step}|{index}|{}|{}|{}|{ot}|{oid}",
                side.id,
                if seen { 1 } else { 0 },
                if sv.get_current_eye(side.id) { 1 } else { 0 }
            );
            if seen {
                // C# `ConnectionId` is the viewer side id in this tape's recipient
                // space; one latch keeps one bit per (recipient, kind, id).
                let fresh = latch.add(side.id as u32, o.kind.code(), o.id);
                let _ = writeln!(
                    out,
                    "disc|{step}|{}|{}|{}|{}|{}",
                    side.id,
                    o.kind.code(),
                    o.id,
                    if fresh { 1 } else { 0 },
                    latch.count()
                );
            }
        }
    }
    for side in world.sides.iter() {
        let mut total = 0u32;
        for i in 0..world.objects.len() {
            if world.objects[i].kind == Kind::Warp {
                total += world.states[i].discovery_count(side.id);
            }
        }
        let _ = writeln!(out, "warpdisc|{step}|{}|{total}", side.id);
    }
}

/// Private-corpus class table -> the same rows through the port's VisibilityMath.
/// The table is scratch-only (private game data never enters the repo).
pub fn catalog(path: &str) -> String {
    let rows: Value = serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap();
    let mut out = String::new();
    const TARGET_RADIUS: f32 = 5.0;
    const TARGET_SIGNATURE: f32 = 1.0;
    const TARGET_DISTANCE: f32 = 1000.0;
    let target = SightBody::new(Vector([TARGET_DISTANCE, 0.0, 0.0]), TARGET_RADIUS);
    for row in rows.as_array().unwrap() {
        let radius = bits(&row["radius"]);
        let range = bits(&row["range"]);
        let signature = bits(&row["signature"]);
        let scanner = SightBody::new(Vector::ZERO, radius);
        let det = allegiance_server::visibility::math::detection_radius(
            radius,
            range,
            TARGET_RADIUS,
            TARGET_SIGNATURE,
        );
        let in_range = allegiance_server::visibility::math::in_detect_range(
            scanner,
            range,
            target,
            TARGET_SIGNATURE,
        );
        let kind = if row["kind"].as_str().unwrap() == "hull" {
            0
        } else {
            1
        };
        let _ = writeln!(
            out,
            "cls|{kind}|{}|{:08x}|{:08x}|{:08x}|{:08x}|{}",
            row["id"].as_i64().unwrap(),
            radius.to_bits(),
            range.to_bits(),
            signature.to_bits(),
            det.to_bits(),
            if in_range { 1 } else { 0 }
        );
    }
    out
}

/// Bench: the unthrottled visibility pass over one populated sector.
pub fn bench(script: &Value, iterations: usize) -> Value {
    let mut world = World::new(script);
    // Warmup outside the window: scratch reaches steady capacity.
    for _ in 0..64 {
        for sector in 0..world.sector_ids.len() {
            world.pass(sector);
        }
    }
    let start = std::time::Instant::now();
    for _ in 0..iterations {
        for sector in 0..world.sector_ids.len() {
            world.pass(sector);
        }
    }
    let elapsed = start.elapsed().as_nanos() as f64;
    json!({"iterations": iterations, "nsPerPass": elapsed / iterations as f64})
}
