//! RS-H22 cold generated graph. Oracle: Core/MapGen/MissionMapGenerator.cs:124-1085.
//! Native dispatch/counts: Igc/mapmakerigc.cpp:129-203,647-678,879-893;
//! names:21-41,119-128; decoration:550-644; alephs:705-855.
//! C# decoration RNG and deterministic screen/warp circles are port policy;
//! native cosmetic randomization/pruning is absent in the oracle as well.
//! No population, home placement, asset IO, listener, simulation or global RNG.
use super::{
    core_parts::{Ascii, F32},
    net_random::NetRandom,
    records::{Cluster, Warp},
};
use std::{f64::consts::PI, fmt};
pub mod dump;
mod links;

/// Native enum values (Igc/igc.h:977-991), retaining unknown config values.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct MapGenType(pub i32);
impl MapGenType {
    pub const SINGLE_RING: Self = Self(0);
    pub const DOUBLE_RING: Self = Self(1);
    pub const PIN_WHEEL: Self = Self(2);
    pub const DIAMOND_RING: Self = Self(3);
    pub const SNOW_FLAKE: Self = Self(4);
    pub const SPLIT_BASE: Self = Self(5);
    pub const BRAWL: Self = Self(6);
    pub const BIG_RING: Self = Self(7);
    pub const HI_LO: Self = Self(8);
    pub const HI_HIGHER: Self = Self(9);
    pub const STAR: Self = Self(10);
    pub const INSIDE_OUT: Self = Self(11);
    pub const GRID: Self = Self(12);
    pub const EAST_WEST: Self = Self(13);
    pub const LARGE_SPLIT: Self = Self(14);
    pub const ALL: [Self; 15] = [
        Self(0),
        Self(1),
        Self(2),
        Self(3),
        Self(4),
        Self(5),
        Self(6),
        Self(7),
        Self(8),
        Self(9),
        Self(10),
        Self(11),
        Self(12),
        Self(13),
        Self(14),
    ];
    pub fn name(self) -> String {
        const NAMES: [&str; 15] = [
            "SingleRing",
            "DoubleRing",
            "PinWheel",
            "DiamondRing",
            "SnowFlake",
            "SplitBase",
            "Brawl",
            "BigRing",
            "HiLo",
            "HiHigher",
            "Star",
            "InsideOut",
            "Grid",
            "EastWest",
            "LargeSplit",
        ];
        usize::try_from(self.0)
            .ok()
            .and_then(|i| NAMES.get(i))
            .map_or_else(|| self.0.to_string(), |s| (*s).to_owned())
    }
}

/// Topology projection of MapGenParams. Defaults match C# (Teams=0 and empty
/// civ IDs must be supplied before generation); any nonzero MapSize means 2.
#[derive(Debug, Clone)]
pub struct Params {
    pub map_type: MapGenType,
    pub teams: i32,
    pub civ_ids: Vec<i32>,
    pub map_size: i32,
}
impl Default for Params {
    fn default() -> Self {
        Self {
            map_type: MapGenType::SINGLE_RING,
            teams: 0,
            civ_ids: Vec::new(),
            map_size: 0,
        }
    }
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Error {
    pub class: &'static str,
    pub message: String,
}
impl Error {
    fn invalid(message: String) -> Self {
        Self {
            class: "System.IO.InvalidDataException",
            message,
        }
    }
}
impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.message)
    }
}
impl std::error::Error for Error {}
impl Params {
    /// Same ordered gates as Generate:131-140,187-195; MapGenParams itself
    /// performs no additional range/civilization validation.
    pub fn validate(&self) -> Result<(), Error> {
        if self.teams < 2 {
            return Err(Error::invalid(format!(
                "map generation requires >= 2 teams, got {}",
                self.teams
            )));
        }
        if self.teams > 6 {
            return Err(Error::invalid(format!(
                "map generation supports at most 6 teams (c_cSidesMax), got {}",
                self.teams
            )));
        }
        if self.civ_ids.len() < self.teams as usize {
            return Err(Error::invalid(format!(
                "map generation needs {} civ ids (rgCivID), got {}",
                self.teams,
                self.civ_ids.len()
            )));
        }
        if self.map_type == MapGenType::DIAMOND_RING && self.teams < 3 {
            return Err(Error::invalid(format!(
                "map type 'DiamondRing' requires more than 2 teams (native IsValid), got {}",
                self.teams
            )));
        }
        if self.map_type == MapGenType::EAST_WEST && self.teams != 2 {
            return Err(Error::invalid(format!(
                "map type 'EastWest' requires exactly 2 teams (native IsValid), got {}",
                self.teams
            )));
        }
        if !(0..=14).contains(&self.map_type.0) {
            return Err(Error::invalid(format!(
                "map type '{}' is not implemented yet",
                self.map_type.name()
            )));
        }
        Ok(())
    }
}

/// IMapRandom surface. All generator bounds are valid; callers that need
/// checked arbitrary bounds use NetRandom directly. Injection supports the
/// existing journal/ambient stream without inventing a second seed policy.
pub trait MapRandom {
    fn next(&mut self) -> i32;
    fn next_range(&mut self, min: i32, max: i32) -> i32;
    fn next_double(&mut self) -> f64;
}
impl MapRandom for NetRandom {
    fn next(&mut self) -> i32 {
        self.next_i32()
    }
    fn next_range(&mut self, min: i32, max: i32) -> i32 {
        NetRandom::next_range(self, min, max).expect("valid map draw bounds")
    }
    fn next_double(&mut self) -> f64 {
        NetRandom::next_double(self)
    }
}
/// Lifecycle.cs:1516-1519 + ToCoreParams:1211-1214: rotation seed >
/// configured seed > one mission-stream Next() > ambient Next(Int32.MaxValue).
/// The host supplies the last draw lazily, including its tape operation/site;
/// this module never seeds or draws a second process-global entropy stream.
pub fn select_seed(
    rotation: Option<i32>,
    configured: Option<i32>,
    mission: Option<&mut dyn MapRandom>,
    ambient_seed: impl FnOnce() -> i32,
) -> i32 {
    rotation
        .or(configured)
        .or_else(|| mission.map(MapRandom::next))
        .unwrap_or_else(ambient_seed)
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Draw {
    Next(i32),
    Range(i32, i32, i32),
    Double(u64),
}
/// Optional diagnostic transcript; the ordinary generator allocates no tape.
pub struct RecordingRandom<R> {
    pub inner: R,
    pub draws: Vec<Draw>,
}
impl<R> RecordingRandom<R> {
    pub fn new(inner: R) -> Self {
        Self {
            inner,
            draws: Vec::new(),
        }
    }
}
impl<R: MapRandom> MapRandom for RecordingRandom<R> {
    fn next(&mut self) -> i32 {
        let v = self.inner.next();
        self.draws.push(Draw::Next(v));
        v
    }
    fn next_range(&mut self, min: i32, max: i32) -> i32 {
        let v = self.inner.next_range(min, max);
        self.draws.push(Draw::Range(min, max, v));
        v
    }
    fn next_double(&mut self) -> f64 {
        let v = self.inner.next_double();
        self.draws.push(Draw::Double(v.to_bits()));
        v
    }
}
#[derive(Debug)]
pub struct Topology {
    pub team_clusters_per_team: i16,
    pub neutral_clusters_per_team: i16,
    pub other_clusters: i16,
    pub clusters: Vec<Cluster>,
    pub cluster_sides: Vec<i16>,
    pub warps: Vec<Warp>,
}
impl Topology {
    pub fn clusters_per_team(&self) -> i16 {
        self.team_clusters_per_team + self.neutral_clusters_per_team
    }
    /// Partner IDs are consecutive; duplicate links are deliberately retained.
    pub fn destination_sector(&self, warp: usize) -> i16 {
        self.warps[self.warps[warp].destination_id as usize].cluster_id
    }
    pub fn into_map(self) -> super::catalog::MissionMap {
        super::catalog::MissionMap {
            clusters: self.clusters,
            warps: self.warps,
            stations: Vec::new(),
            asteroids: Vec::new(),
            imported_model_order: Vec::new(),
        }
    }
}

const CLUSTER_NAMES: [&str; 72] = [
    "Aegis",
    "Aeroflex",
    "Ahto",
    "Aredne",
    "Blenhem",
    "Borsonis",
    "Bragi",
    "Caladonia",
    "Cirt",
    "Claytow",
    "Denom",
    "Dunatis",
    "Eleesh",
    "Enlil",
    "Fejfar",
    "Fenris",
    "Fierro",
    "Freya",
    "Gala",
    "Gery",
    "Gobo",
    "Goron",
    "Holokine",
    "Jol",
    "Karlo",
    "Kassano",
    "Kassimier",
    "Kik",
    "Kilvero",
    "Kishoten",
    "Kuat",
    "L'Sau",
    "Larchis",
    "Lemminakean",
    "Leighton",
    "Louhi",
    "Loviatar",
    "Luerentia",
    "Meesh",
    "Mercor",
    "Miekko",
    "Mielikki",
    "Monmar",
    "MrChaos",
    "Nadir",
    "Night",
    "Oblivion",
    "Okanagon",
    "Oxyl",
    "Pohjola",
    "Raiko",
    "Resnik",
    "Rib'zki",
    "Rimin",
    "Sleipener",
    "Solitaire",
    "Soron",
    "Sri Metsa",
    "Surma",
    "Tathlum",
    "Tierankeen",
    "Tjeerd",
    "Torc",
    "Touni",
    "Tauceti",
    "Tj Butler",
    "Titty Baby",
    "Turakeen",
    "Udar",
    "Virkinow",
    "Wasp",
    "Xuping",
];
const PLANET_NAMES: [&str; 25] = [
    "nebplnt36bmp",
    "nebplnt35bmp",
    "nebplnt02bmp",
    "nebplnt23bmp",
    "nebplnt19bmp",
    "nebplnt01bmp",
    "nebplnt03bmp",
    "nebplnt04bmp",
    "nebplnt05bmp",
    "nebplnt06bmp",
    "nebplnt07bmp",
    "nebplnt08bmp",
    "nebplnt09bmp",
    "nebplnt10bmp",
    "nebplnt11bmp",
    "nebplnt12bmp",
    "nebplnt16bmp",
    "nebplnt19bmp",
    "nebplnt24bmp",
    "nebplnt25bmp",
    "nebplnt29bmp",
    "nebplnt30bmp",
    "nebplnt31bmp",
    "nebplnt33bmp",
    "nebplnt37bmp",
];
fn ascii<const N: usize>(s: &str) -> Ascii<N> {
    let mut b = [0; N];
    for (a, c) in b.iter_mut().zip(s.bytes()) {
        *a = c;
    }
    Ascii(b)
}
fn raw(v: f32) -> F32 {
    F32(v.to_bits())
}
fn normalize(v: [f32; 3]) -> [F32; 3] {
    let len = (v[0] * v[0] + v[1] * v[1] + v[2] * v[2]).sqrt();
    if len < 1e-6 {
        [raw(0.0), raw(0.0), raw(1.0)]
    } else {
        v.map(|x| raw(x / len))
    }
}

/// Generates through PlaceWarps, immediately before PopulateClusters. Radius
/// is core.Constants.FloatConstants[1] (0 if absent), never a hardcoded asset.
/// Leaves rng at the population boundary for RS-H23; all outputs own cold rows.
pub fn generate(
    p: &Params,
    major_radius: f32,
    rng: &mut impl MapRandom,
) -> Result<Topology, Error> {
    p.validate()?;
    use MapGenType as T;
    let mut home = if p.map_size == 0 { 1 } else { 2 };
    let (neutral, other) = match p.map_type {
        T::SINGLE_RING | T::DOUBLE_RING => (1, 0),
        T::BIG_RING | T::DIAMOND_RING => (2, 0),
        T::HI_LO => (3, 1),
        T::HI_HIGHER | T::LARGE_SPLIT | T::INSIDE_OUT => (5, 1),
        T::STAR => (5, 0),
        T::SNOW_FLAKE => (3, 0),
        T::GRID => (4, 0),
        T::EAST_WEST => (11, 0),
        T::SPLIT_BASE => (2, 0),
        T::BRAWL => {
            home = 0;
            (0, 1)
        }
        T::PIN_WHEEL => {
            home = 1;
            if p.map_size == 0 { (0, 1) } else { (1, 0) }
        }
        _ => unreachable!("validated type"),
    };
    if matches!(p.map_type, T::LARGE_SPLIT | T::EAST_WEST | T::SPLIT_BASE) {
        home = 2;
    }
    if p.map_type == T::INSIDE_OUT {
        home = 1;
    }
    let total = ((home + neutral) * p.teams + other) as usize;
    // Six-team HiHigher/LargeSplit reach 43 slots, below native's cap of 50.
    let mut graph = Topology {
        team_clusters_per_team: home as i16,
        neutral_clusters_per_team: neutral as i16,
        other_clusters: other as i16,
        clusters: Vec::with_capacity(total),
        cluster_sides: Vec::with_capacity(total),
        warps: Vec::with_capacity(if p.map_type == T::BRAWL { 0 } else { total * 5 }),
    };
    let mut names = CLUSTER_NAMES;
    let mut left = names.len();
    for id in 0..total {
        let side =
            if id < total - other as usize && id % ((home + neutral) as usize) < home as usize {
                (id / (home + neutral) as usize) as i16
            } else {
                -1
            };
        let theta = (2.0 * PI * id as f64 / total as f64) as f32;
        let star_seed = rng.next() as u32;
        // Exactly two draws before decoration integers (Generate*Cluster).
        let u = rng.next_double() * 2.0 - 1.0;
        let phi = rng.next_double() * 2.0 * PI;
        let s = (1.0 - u * u).sqrt();
        let light_direction = [
            raw((s * phi.cos()) as f32),
            raw((s * phi.sin()) as f32),
            raw(u as f32),
        ];
        let radius = if side >= 0 { 0.8f32 } else { 0.4f32 };
        let screen_x = raw(theta.cos() * radius);
        let screen_y = raw(theta.sin() * radius);
        let debris = rng.next_range(250, 751) as i16;
        let stars = rng.next_range(250, 751) as i16;
        let n = rng.next_range(0, left as i32) as usize;
        let name = ascii(names[n]);
        left -= 1;
        names[n] = names[left];
        let poster = rng.next_range(1, 9);
        let poster_name = ascii(
            [
                "globe1", "globe2", "globe3", "globe4", "globe5", "globe6", "globe7", "globe8",
            ][(poster - 1) as usize],
        );
        let planet_name = if side >= 0 {
            ascii(PLANET_NAMES[rng.next_range(0, 25) as usize])
        } else {
            ascii("")
        };
        let planet_radius = rng.next_range(50, 101) as u8;
        graph.clusters.push(Cluster {
            star_seed,
            light_direction,
            light_color: u32::MAX,
            screen_x,
            screen_y,
            cluster_id: id as i16,
            debris,
            stars,
            name,
            poster_name,
            planet_name,
            planet_sin_latitude: 0,
            planet_longitude: 0,
            planet_radius,
            active: true,
            home_sector: side >= 0,
        });
        graph.cluster_sides.push(side);
    }
    graph.link_all(p.map_type, p.teams as i16);
    graph.place_warps(major_radius);
    Ok(graph)
}
impl Topology {
    fn place_warps(&mut self, major_radius: f32) {
        // Same per-sector insertion order as C# dictionary/list grouping, but
        // stack counters avoid a dictionary and one allocation per cluster.
        let mut counts = [0usize; 50];
        let mut ordinal = [0usize; 50];
        for w in &self.warps {
            counts[w.cluster_id as usize] += 1;
        }
        let r = 0.6f32 * major_radius;
        for w in &mut self.warps {
            let id = w.cluster_id as usize;
            let angle = (2.0 * PI * ordinal[id] as f64 / counts[id] as f64) as f32;
            ordinal[id] += 1;
            let cx = angle.cos() * r;
            let cy = angle.sin() * r;
            w.position = [raw(cx), raw(cy), raw(0.0)];
            w.forward = normalize([-cx, -cy, 0.0]);
        }
    }
    fn link(&mut self, a: i16, b: i16) {
        self.link_kind(a, b, -1);
    }
    fn link_kind(&mut self, a: i16, b: i16, kind: i32) {
        let sa = self.cluster_sides[a as usize];
        let sb = self.cluster_sides[b as usize];
        let kind = if kind == -1 {
            if sa == -1 {
                if sb == -1 { 4 } else { 3 }
            } else if sa == sb {
                0
            } else if sb != -1 {
                1
            } else {
                2
            }
        } else {
            kind
        };
        let (icons, sig) = match kind {
            0 => ([true, true], [1.0, 1.0]),
            1 => ([true, true], [0.33, 0.33]),
            2 => ([false, true], [1.0, 0.67]),
            3 => ([true, false], [0.67, 1.0]),
            4 => ([false, false], [1.0, 1.0]),
            5 => ([false, true], [1.0, 0.33]),
            _ => unreachable!("internal aleph kind"),
        };
        let first = self.warps.len() as i16;
        for (i, (from, to)) in [(a, b), (b, a)].into_iter().enumerate() {
            self.warps.push(Warp {
                warp_id: first + i as i16,
                destination_id: first + (1 - i) as i16,
                radius: 100,
                texture_name: ascii(if icons[i] { "plnt42" } else { "plnt19" }),
                icon_name: ascii(if icons[i] {
                    "homealeph"
                } else {
                    "neutralaleph"
                }),
                name: self.clusters[to as usize].name,
                position: [raw(0.0); 3],
                forward: [raw(0.0), raw(0.0), raw(1.0)],
                rotation: [raw(0.0), raw(0.0), raw(1.0), raw(0.0)],
                signature: raw(sig[i]),
                cluster_id: from,
                mass_limit: raw(-1.0),
            });
        }
    }
    fn cross_link(&mut self, first: i16, teams: i16) {
        let total = self.clusters.len() as i16;
        let limit = if teams < 4 {
            0
        } else if teams == 4 {
            total / 2
        } else {
            total
        };
        let mut a = first;
        while a < limit {
            self.link(a, (a + 2 * self.clusters_per_team()) % total);
            a += self.clusters_per_team();
        }
    }
}
