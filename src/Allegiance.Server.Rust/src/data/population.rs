//! RS-H23 cold population. Native Igc/mapmakerigc.cpp:896-967,1737-1798,
//! 1901-1917,2541-2553; common.cpp:2786-3109; asteroidigc.cpp:126-255.
//! The C# oracle's evaluation/draw order is authoritative, including its
//! placement policy and Brawl/PinWheel/EastWest count and He3-budget quirks.
//! No simulation, global entropy, listener, per-model box or new dependency.
use super::{
    catalog::{MissionMap, StaticCore},
    core_parts::{Ascii, F32},
    file_map::{self, BootError, BootOptions, BootWorld, Result},
    records::{Asteroid, AsteroidCapabilities, Station},
    topology::{self, MapGenType, MapRandom},
};
use std::borrow::Cow;
pub mod dump;
mod options;
mod treasures;
pub use options::Params;
pub use treasures::BootTreasure;

pub(crate) fn raw(v: f32) -> F32 {
    F32(v.to_bits())
}
pub(crate) fn vec(v: [F32; 3]) -> [f32; 3] {
    v.map(|f| f32::from_bits(f.0))
}
pub(crate) fn ascii<const N: usize>(s: &str) -> Ascii<N> {
    let mut b = [0; N];
    for (a, c) in b.iter_mut().zip(s.bytes()) {
        *a = c;
    }
    Ascii(b)
}
fn fc(core: &StaticCore, i: usize) -> f32 {
    core.constants
        .float_constants
        .get(i)
        .map_or(0., |v| f32::from_bits(v.0))
}
fn direction(rng: &mut impl MapRandom) -> [f32; 3] {
    let u = rng.next_double() * 2. - 1.;
    let phi = rng.next_double() * 2. * std::f64::consts::PI;
    let s = (1. - u * u).sqrt();
    [(s * phi.cos()) as f32, (s * phi.sin()) as f32, u as f32]
}
fn dot(v: [f32; 3]) -> f32 {
    v[0] * v[0] + v[1] * v[1] + v[2] * v[2]
}
fn distance(a: [f32; 3], b: [f32; 3]) -> f32 {
    dot([a[0] - b[0], a[1] - b[1], a[2] - b[2]])
}
fn orthogonal(v: [f32; 3]) -> [f32; 3] {
    // Keep cross-product signed zeros: Cross(v,[1,0,0]), then [0,0,1].
    let mut c = [
        v[1] * 0. - v[2] * 0.,
        v[2] * 1. - v[0] * 0.,
        v[0] * 0. - v[1] * 1.,
    ];
    if dot(c) <= 0.1 {
        c = [
            v[1] * 1. - v[2] * 0.,
            v[2] * 0. - v[0] * 1.,
            v[0] * 0. - v[1] * 0.,
        ];
    }
    let len = dot(c).sqrt();
    if len < 1e-6 {
        [0., 0., 1.]
    } else {
        c.map(|x| x / len)
    }
}
/// asteroidigc.cpp:179-229; one offset draw even when nSpecial is zero.
pub fn special_count(paths: [bool; 3]) -> i32 {
    [3, 1, 1, 2, 1, 2, 2, 3][path_code(paths)]
}
fn path_code(p: [bool; 3]) -> usize {
    usize::from(p[0]) + 2 * usize::from(p[1]) + 4 * usize::from(p[2])
}
pub fn special_kind(paths: [bool; 3], index: i32) -> i32 {
    match path_code(paths) {
        0 | 7 => index % 3,
        1 => 0,
        2 => 1,
        3 => index % 2,
        4 => 2,
        5 => {
            if index % 2 == 0 {
                0
            } else {
                2
            }
        }
        6 => 1 + index % 2,
        _ => unreachable!(),
    }
}
// common.cpp:2786-2801; decimal C# remainder semantics, including wrapped
// negative IDs. Format directly into the inline ASCII record, without a heap
// string per rock. The C# port renders the huge/buildable prefix as empty.
fn asteroid_name(kind: usize, id: i16) -> Ascii<25> {
    let prefix = ["", "", "", "", "He", "He", "U", "Si", "C"][kind];
    let number = 1024 + ((i32::from(id) + 1093) * 5237) % 8713;
    let mut out = [0u8; 25];
    out[..prefix.len()].copy_from_slice(prefix.as_bytes());
    let mut at = prefix.len();
    if number < 0 {
        out[at] = b'-';
        at += 1;
    }
    let mut number = number.unsigned_abs();
    let mut digits = [0u8; 10];
    let mut n = 0;
    loop {
        digits[n] = b'0' + (number % 10) as u8;
        n += 1;
        number /= 10;
        if number == 0 {
            break;
        }
    }
    for &digit in digits[..n].iter().rev() {
        out[at] = digit;
        at += 1;
    }
    Ascii(out)
}
fn multipliers(
    p: &topology::Params,
    home: bool,
    sector: i16,
    per_team: i16,
    neutral_per_team: i16,
) -> [i32; 3] {
    match p.map_type {
        MapGenType::PIN_WHEEL => [if home || neutral_per_team != 0 { 1 } else { 2 }; 3],
        MapGenType::EAST_WEST => {
            let local = (sector % per_team) as usize;
            [
                [2, 0, 2, 2, 2, 2, 0, 0, 0, 0, 1, 1, 1][local],
                [0, 0, 0, 0, 0, 0, 2, 2, 2, 2, 0, 0, 0][local],
                1,
            ]
        }
        MapGenType::BRAWL => [1, -3 * (p.teams / 2), 1],
        _ => [1, 1, 1],
    }
}
struct RockBuilder<'a, 'r, R> {
    core: &'a StaticCore,
    map: &'r mut MissionMap,
    rng: &'r mut R,
    next: i32,
    // 65536 bits only for file-map IDs; no per-rock hash allocation.
    reserved: Option<Box<[u64; 1024]>>,
    used: usize,
    obstacles: &'r [(i16, [f32; 3], f32)],
    models: Vec<([f32; 3], f32)>,
    missing_station: Option<i16>,
}
impl<R: MapRandom> RockBuilder<'_, '_, R> {
    fn begin_sector(&mut self, sector: i16) -> Result<()> {
        self.models.clear();
        self.missing_station = None;
        for w in self.map.warps.iter().filter(|w| w.cluster_id == sector) {
            self.models.push((vec(w.position), w.radius as f32));
        }
        for s in self.map.stations.iter().filter(|s| s.cluster_id == sector) {
            let Some(kind) = self.core.stations.get(s.station_type_id) else {
                self.missing_station.get_or_insert(s.station_type_id);
                continue;
            };
            self.models
                .push((vec(s.position), f32::from_bits(kind.radius.0)));
        }
        for a in self.map.asteroids.iter().filter(|a| a.cluster_id == sector) {
            self.models.push((vec(a.position), a.radius as f32));
        }
        for &(s, p, r) in self.obstacles {
            if s == sector {
                self.models.push((p, r));
            }
        }
        Ok(())
    }
    fn add(&mut self, sector: i16, cap: i16, amount: f32) -> Result<()> {
        let t = match cap {
            0 => self.rng.next_range(0, 2),
            8 => 2 + self.rng.next_range(0, 2),
            1 => 4 + self.rng.next_range(0, 2),
            16 => 6,
            32 => 7,
            64 => 8,
            _ => 0,
        } as usize;
        let base_radius = [400, 400, 200, 200, 100, 100, 200, 200, 200][t];
        let radius = self.rng.next_range(base_radius, 2 * base_radius + 1) as i16;
        let ore = if matches!(t, 4 | 5) { amount } else { 0. };
        let fwd = direction(self.rng);
        let up = orthogonal(fwd);
        let signature = radius as f32 / 100.;
        let mut id = self.next;
        self.next = self.next.wrapping_add(1);
        if let Some(used) = &mut self.reserved {
            if self.used == 65536 {
                return Err(BootError::invalid("file map exhausted asteroid IDs"));
            }
            loop {
                let key = id as u16 as usize;
                let bit = 1u64 << (key % 64);
                if used[key / 64] & bit == 0 {
                    used[key / 64] |= bit;
                    self.used += 1;
                    break;
                }
                id = self.next;
                self.next = self.next.wrapping_add(1);
            }
        }
        let position = self.position(radius as f32)?;
        let name = asteroid_name(t, id as i16);
        self.models.push((position, radius as f32));
        self.map.asteroids.push(Asteroid {
            signature: raw(signature),
            position: position.map(raw),
            up: up.map(raw),
            forward: fwd.map(raw),
            rotation: [raw(fwd[0]), raw(fwd[1]), raw(fwd[2]), raw(0.2 / signature)],
            ore: raw(ore),
            ore_max: raw(ore),
            aabm_capabilities: AsteroidCapabilities(cap),
            asteroid_id: id as i16,
            hit_points: raw(if matches!(t, 2 | 3) { 10000. } else { 25000. }),
            radius,
            model_name: ascii(
                [
                    "bgrnd03", "bgrnd05", "bgrnd03", "bgrnd05", "bgrnd55", "bgrnd56", "bgrnd51",
                    "bgrnd52", "bgrnd53",
                ][t],
            ),
            texture_name: ascii(""),
            icon_name: ascii(
                [
                    "meteoricon",
                    "meteoricon",
                    "meteoricon",
                    "meteoricon",
                    "heliumrock",
                    "heliumrock",
                    "hotrock",
                    "copperrock",
                    "carbonrock",
                ][t],
            ),
            cluster_id: sector,
            name,
            fraction: 255,
        });
        Ok(())
    }
    fn position(&mut self, rock_radius: f32) -> Result<[f32; 3]> {
        let mut radius = fc(self.core, 1) * 0.75;
        let lens = fc(self.core, 0);
        if !radius.is_finite() || radius <= 0. || !lens.is_finite() {
            return Err(BootError::invalid(
                "asteroid placement requires a finite positive universe radius and finite lens",
            ));
        }
        if let Some(id) = self.missing_station {
            return Err(BootError::missing(id));
        }
        let thing = rock_radius.max(550.);
        loop {
            let d = direction(self.rng);
            let dist = radius * (self.rng.next_double() as f32).cbrt();
            let p = [d[0] * dist, d[1] * dist, d[2] * dist * lens];
            // Math.Max(550, NaN) in C# preserves NaN. Do not use Rust's
            // f32::max, which would turn an admitted NaN radius into 550.
            let blocked = self.models.iter().any(|&(other, r)| {
                let sum = (if r < 550. { 550. } else { r }) + thing;
                distance(other, p) < 2. * sum * sum
            });
            if !blocked {
                return Ok(p);
            }
            radius *= 1.02;
        }
    }
    fn sector(
        &mut self,
        id: i16,
        home: bool,
        p: &Params,
        amount: f32,
        mults: [i32; 3],
    ) -> Result<()> {
        let base = if home { p.home_rocks } else { p.neutral_rocks };
        let count = |i: usize| {
            if mults[i] >= 0 {
                i32::from(base[i]) * mults[i]
            } else {
                -mults[i]
            }
        };
        for _ in 0..count(0) {
            self.add(id, 1, amount)?;
        }
        let types = special_count(p.paths);
        let offset = if types == 1 {
            1
        } else {
            self.rng.next_range(1, types + 1)
        };
        for i in 0..count(1) {
            self.add(id, 16 << special_kind(p.paths, offset + i), 0.)?;
        }
        for _ in 0..count(2) {
            self.add(id, 8, 0.)?;
        }
        Ok(())
    }
}
fn station(
    core: &StaticCore,
    civs: &[i32],
    side: i16,
    sector: i16,
    id: i16,
    pos: [f32; 3],
) -> Result<Station> {
    let civ = core
        .civilizations
        .get(civs[side as usize] as i16)
        .ok_or_else(|| BootError::missing(civs[side as usize] as i16))?;
    let kind = core
        .stations
        .get(civ.initial_station_type_id)
        .ok_or_else(|| {
            BootError::invalid(format!(
                "side {side} civilization '{}' initial station type {} is absent from core {}",
                civ.name.text(),
                civ.initial_station_type_id,
                core.version
            ))
        })?;
    Ok(Station {
        position: pos.map(raw),
        up: [1., 0., 0.].map(raw),
        forward: [0., 0., 1.].map(raw),
        rotation: [0., 0., 1., 0.].map(raw),
        cluster_id: sector,
        side_id: side,
        station_id: id,
        station_type_id: kind.station_type_id,
        bp_hull: 1,
        bp_shield: 1,
        name: kind.name,
    })
}
/// Continue H22 on the SAME caller-owned RNG. All static generated rows are
/// owning cold records, suitable for a normal H21 assembly afterwards.
pub fn generate(
    core: &StaticCore,
    p: &topology::Params,
    params: &Params,
    rng: &mut impl MapRandom,
) -> Result<MissionMap> {
    let graph = topology::generate(p, fc(core, 1), rng).map_err(|e| BootError {
        class: e.class,
        message: e.message,
    })?;
    populate_generated(core, p, params, graph, rng)
}
/// The explicit H22/H23 boundary: consumes the already-generated graph and
/// continues the retained RNG without reseeding or repeating any decoration.
pub fn populate_generated(
    core: &StaticCore,
    p: &topology::Params,
    params: &Params,
    mut graph: topology::Topology,
    rng: &mut impl MapRandom,
) -> Result<MissionMap> {
    let home_count = i32::from(graph.team_clusters_per_team) * p.teams;
    let neutral_count =
        i32::from(graph.neutral_clusters_per_team) * p.teams + i32::from(graph.other_clusters);
    let minable = i32::from(params.home_rocks[0]) * home_count
        + i32::from(params.neutral_rocks[0]) * neutral_count;
    let amount = if minable == 0 {
        0.
    } else {
        fc(core, 9) * params.he3_density * p.teams as f32 / minable as f32
    };
    let per_team = graph.clusters_per_team();
    let neutral_per_team = graph.neutral_clusters_per_team;
    let sides = std::mem::take(&mut graph.cluster_sides);
    let mut map = graph.into_map();
    let max_rocks: usize = map
        .clusters
        .iter()
        .map(|c| {
            let base = if c.home_sector {
                params.home_rocks
            } else {
                params.neutral_rocks
            };
            let mult = multipliers(p, c.home_sector, c.cluster_id, per_team, neutral_per_team);
            (0..3)
                .map(|i| {
                    usize::try_from(if mult[i] >= 0 {
                        i32::from(base[i]) * mult[i]
                    } else {
                        -mult[i]
                    })
                    .unwrap_or(0)
                })
                .sum::<usize>()
                + if p.map_type == MapGenType::BRAWL {
                    5
                } else {
                    0
                }
        })
        .sum();
    map.asteroids.reserve(max_rocks);
    map.stations.reserve(home_count.max(p.teams) as usize);
    let mut next_station = 0;
    let mut builder = RockBuilder {
        core,
        map: &mut map,
        rng,
        next: 0,
        reserved: None,
        used: 0,
        obstacles: &[],
        models: Vec::with_capacity(64),
        missing_station: None,
    };
    for (i, &side) in sides.iter().enumerate() {
        let sector = builder.map.clusters[i].cluster_id;
        let home = builder.map.clusters[i].home_sector;
        if home {
            builder.map.stations.push(station(
                core,
                &p.civ_ids,
                side,
                sector,
                next_station,
                [0.; 3],
            )?);
            next_station += 1;
        }
        let mults = multipliers(p, home, sector, per_team, neutral_per_team);
        if p.map_type != MapGenType::BRAWL {
            builder.begin_sector(sector)?;
        }
        if p.map_type == MapGenType::BRAWL {
            for side in 0..p.teams {
                let a = 2. * std::f32::consts::PI * side as f32 / p.teams as f32;
                builder.map.stations.push(station(
                    core,
                    &p.civ_ids,
                    side as i16,
                    sector,
                    next_station,
                    [2500. * a.cos(), 2500. * a.sin(), 0.],
                )?);
                next_station += 1;
            }
            builder.begin_sector(sector)?;
            let n = builder.rng.next_range(3, 6);
            for _ in 0..n {
                builder.add(sector, 0, 0.)?;
            }
        }
        builder.sector(sector, home, params, amount, mults)?;
    }
    Ok(map)
}

/// Convenience deterministic boot. A running host can instead retain its
/// mission RNG and use `boot_with`, with H22's lazy seed selector.
pub fn boot<'a>(
    core: &'a StaticCore,
    map: &'a MissionMap,
    options: &'a BootOptions,
) -> Result<BootWorld<'a>> {
    let mut mission = super::net_random::NetRandom::new(options.population.mission_seed);
    let seed = topology::select_seed(
        options.population.rotation_seed,
        options.population.seed,
        Some(&mut mission),
        || unreachable!("mission stream supplied"),
    );
    let mut rng = super::net_random::NetRandom::new(seed);
    boot_with(core, map, options, &mut rng, &mut mission)
}

/// Complete generated or authored bootstrap. RNGs are distinct: `map_rng`
/// starts at the selected map seed, `mission_rng` retains the host stream.
/// Debug topology/unlock and initial miners run AFTER population, as C# boot.
pub fn boot_with<'a>(
    core: &'a StaticCore,
    map: &'a MissionMap,
    options: &'a BootOptions,
    map_rng: &mut impl MapRandom,
    mission_rng: &mut impl MapRandom,
) -> Result<BootWorld<'a>> {
    let swapped = file_map::home_swap(options)?;
    let civs = file_map::civilizations(core, options)?;
    let map = if options.generated {
        options.population.validate_type()?;
        let mut ids: Vec<_> = civs.iter().map(|&v| i32::from(v)).collect();
        if swapped {
            ids.reverse();
        }
        Cow::Owned(generate(
            core,
            &topology::Params {
                map_type: options.population.map_type,
                teams: options.teams,
                civ_ids: ids,
                map_size: options.population.map_size,
            },
            &options.population,
            map_rng,
        )?)
    } else {
        Cow::Borrowed(map)
    };
    let mut world = file_map::assemble(core, map, options, civs, swapped, false)?;
    populate_world(&mut world, map_rng, mission_rng)?;
    world.finish_boot()?;
    Ok(world)
}
/// Assemble a caller-owned static map at the population boundary. Useful for
/// immutable map caches and independent phase benchmarks; no population runs.
pub fn assemble_static<'a>(
    core: &'a StaticCore,
    map: &'a MissionMap,
    options: &'a BootOptions,
) -> Result<BootWorld<'a>> {
    let swapped = file_map::home_swap(options)?;
    let civs = file_map::civilizations(core, options)?;
    file_map::assemble(core, Cow::Borrowed(map), options, civs, swapped, false)
}
/// Runtime population phase shared by both boot sources. Called once, before
/// debug/unlock/miners. File compatibility replacement belongs to this phase.
pub fn populate_world(
    world: &mut BootWorld<'_>,
    map_rng: &mut impl MapRandom,
    mission_rng: &mut impl MapRandom,
) -> Result<()> {
    let generated = world.options.generated || world.options.from_map_gen;
    world.options.population.validate_treasures()?;
    if !generated {
        world.replace_unavailable_stations();
    }
    let mut population = Population::new(&world.options.population, world.sectors.len());
    population.rock_registry = world
        .sectors
        .iter()
        .flat_map(|s| s.rocks.iter().copied())
        .collect();
    population.goals(world, generated, mission_rng)?;
    if !generated {
        fill_rocks(world, &mut population, map_rng)?;
    }
    population.treasures(world, generated, mission_rng)?;
    world.population = Some(population);
    Ok(())
}
fn fill_rocks(
    world: &mut BootWorld<'_>,
    population: &mut Population,
    rng: &mut impl MapRandom,
) -> Result<()> {
    if world.sectors.iter().all(|s| !s.rocks.is_empty()) {
        return Ok(());
    }
    let p = &world.options.population;
    let count: i32 = world
        .sectors
        .iter()
        .map(|s| {
            if s.rocks.is_empty() {
                i32::from(if s.data.home_sector {
                    p.home_rocks[0]
                } else {
                    p.neutral_rocks[0]
                })
            } else {
                s.rocks
                    .iter()
                    .filter(|&&i| world.map.asteroids[i].aabm_capabilities.0 & 1 != 0)
                    .count() as i32
            }
        })
        .sum();
    let amount = if count == 0 {
        0.
    } else {
        fc(world.core, 9) * p.he3_density * world.sides.len() as f32 / count as f32
    };
    let mut map = MissionMap {
        clusters: Vec::new(),
        warps: world.warps.iter().map(|w| w.data.clone()).collect(),
        stations: world
            .sectors
            .iter()
            .flat_map(|s| s.stations.iter().map(|&i| world.stations[i].data.clone()))
            .collect(),
        asteroids: world
            .sectors
            .iter()
            .flat_map(|s| s.rocks.iter().map(|&i| world.map.asteroids[i].clone()))
            .collect(),
        imported_model_order: Vec::new(),
    };
    let existing = map.asteroids.len();
    let next = map
        .asteroids
        .iter()
        .map(|a| i32::from(a.asteroid_id))
        .max()
        .map_or(0, |i| i + 1);
    let mut bits = Box::new([0u64; 1024]);
    let mut used = 0;
    for a in &map.asteroids {
        let key = a.asteroid_id as u16 as usize;
        let bit = 1u64 << (key % 64);
        if bits[key / 64] & bit == 0 {
            bits[key / 64] |= bit;
            used += 1;
        }
    }
    let obstacles: Vec<_> = population
        .treasures
        .iter()
        .map(|t| (t.data.cluster_id, vec(t.data.p0), 5.))
        .collect();
    let mut builder = RockBuilder {
        core: world.core,
        map: &mut map,
        rng,
        next,
        reserved: Some(bits),
        used,
        obstacles: &obstacles,
        models: Vec::with_capacity(64),
        missing_station: None,
    };
    for s in &world.sectors {
        if s.rocks.is_empty() {
            builder.begin_sector(s.data.cluster_id)?;
            builder.sector(s.data.cluster_id, s.data.home_sector, p, amount, [1, 1, 1])?;
        }
    }
    let original = world.map.to_mut();
    for a in map.asteroids.into_iter().skip(existing) {
        let si = world
            .sectors
            .iter()
            .position(|s| s.data.cluster_id == a.cluster_id)
            .expect("known sector");
        let i = original.asteroids.len();
        original.asteroids.push(a);
        population.rock_registry.push(i);
        world.sectors[si].rocks.push(i);
        world.sectors[si]
            .pickables
            .push(file_map::Pickable::Rock(i));
    }
    Ok(())
}
#[derive(Debug)]
pub struct Population {
    pub treasures: Vec<BootTreasure>,
    pub rock_registry: Vec<usize>,
    pub sector_treasures: Vec<Vec<usize>>,
    pub conquest: Vec<u8>,
    pub territory: Vec<u8>,
    pub next_object_id: i32,
    pub next_station_id: i32,
}
impl Population {
    fn new(_: &Params, sectors: usize) -> Self {
        Self {
            treasures: Vec::new(),
            rock_registry: Vec::new(),
            sector_treasures: vec![Vec::new(); sectors],
            conquest: Vec::new(),
            territory: Vec::new(),
            next_object_id: 71000,
            next_station_id: 9187,
        }
    }
}
