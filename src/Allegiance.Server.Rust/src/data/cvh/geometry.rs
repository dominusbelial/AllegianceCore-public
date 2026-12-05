use super::{File, Frame, ParseError, Vector};
use std::{collections::HashMap, ops::Range, path::Path};

pub const MAX_LAUNCH_SLOTS: usize = 6;
pub const MAX_SHIP_LAUNCH_SLOTS: usize = 2;
pub const MAX_LAND_SLOTS: usize = 4;
pub const MAX_LAND_PLANES: usize = 6;

// Native named-frame grammar is fixed (igc.h:29-34); static names avoid
// formatting/heap requests even for the common no-frame/first-gap case.
const LAUNCH_FRAMES: [&str; MAX_LAUNCH_SLOTS] = [
    "launch1", "launch2", "launch3", "launch4", "launch5", "launch6",
];
const LAND_FRAMES: [[&str; MAX_LAND_PLANES]; MAX_LAND_SLOTS] = [
    [
        "garage1A", "garage1B", "garage1C", "garage1D", "garage1E", "garage1F",
    ],
    [
        "garage2A", "garage2B", "garage2C", "garage2D", "garage2E", "garage2F",
    ],
    [
        "garage3A", "garage3B", "garage3C", "garage3D", "garage3E", "garage3F",
    ],
    [
        "garage4A", "garage4B", "garage4C", "garage4D", "garage4E", "garage4F",
    ],
];
const CAPITAL_FRAMES: [[&str; MAX_LAND_PLANES]; MAX_LAND_SLOTS] = [
    [
        "capgarage1A",
        "capgarage1B",
        "capgarage1C",
        "capgarage1D",
        "capgarage1E",
        "capgarage1F",
    ],
    [
        "capgarage2A",
        "capgarage2B",
        "capgarage2C",
        "capgarage2D",
        "capgarage2E",
        "capgarage2F",
    ],
    [
        "capgarage3A",
        "capgarage3B",
        "capgarage3C",
        "capgarage3D",
        "capgarage3E",
        "capgarage3F",
    ],
    [
        "capgarage4A",
        "capgarage4B",
        "capgarage4C",
        "capgarage4D",
        "capgarage4E",
        "capgarage4F",
    ],
];

#[derive(Clone, Copy, Debug)]
pub struct Plane {
    pub position: Vector,
    pub direction: Vector,
}
#[derive(Debug)]
pub struct Bay {
    pub scale: f32,
    pub launches: Vec<Plane>,
    pub lands: Vec<Range<usize>>,
    pub planes: Vec<Plane>,
    pub capital_land_slots: usize,
}
/// Native HitTest.cpp:790-797. Retain unnormalized direction, including zeros.
pub fn transform(frame: &Frame<'_>) -> Plane {
    let [x, y, z] = frame.position;
    let [fx, fy, fz] = frame.forward;
    Plane {
        position: [-x, y, z],
        direction: [fx, -fy, -fz],
    }
}
fn scaled(frame: &Frame<'_>, scale: f32) -> Plane {
    let mut plane = transform(frame);
    plane.position = plane.position.map(|v| v * scale);
    plane
}
impl Bay {
    /// hullTypeIGC.cpp:62,158-212. C# caps launches at two and land slots at four.
    pub fn hull(file: &File<'_>, length: f32) -> Self {
        Self::reconstruct(file, 0.5_f32 * length / file.radius, false)
    }
    /// stationtypeigc.cpp:46,71-144: ordinary slots continue the capital index.
    pub fn station(file: &File<'_>, radius: f32) -> Self {
        Self::reconstruct(file, radius / file.radius, true)
    }
    fn reconstruct(file: &File<'_>, scale: f32, station: bool) -> Self {
        let mut out = Self {
            scale,
            launches: Vec::new(),
            lands: Vec::new(),
            planes: Vec::new(),
            capital_land_slots: 0,
        };
        let launch_count = if station {
            MAX_LAUNCH_SLOTS
        } else {
            MAX_SHIP_LAUNCH_SLOTS
        };
        for name in LAUNCH_FRAMES.iter().take(launch_count) {
            let Some(frame) = file.frame(name) else {
                break;
            };
            out.launches.push(scaled(frame, scale));
        }
        if station {
            out.append(file, &CAPITAL_FRAMES);
        }
        out.capital_land_slots = out.lands.len();
        out.append(file, &LAND_FRAMES);
        if !station {
            out.capital_land_slots = out.lands.len();
        }
        out
    }
    fn append(&mut self, file: &File<'_>, names: &[[&str; MAX_LAND_PLANES]; MAX_LAND_SLOTS]) {
        for slot in names.iter().skip(self.lands.len()) {
            let start = self.planes.len();
            for name in slot {
                let Some(frame) = file.frame(name) else {
                    break;
                };
                self.planes.push(scaled(frame, self.scale));
            }
            if self.planes.len() == start {
                break;
            }
            self.lands.push(start..self.planes.len());
        }
    }
}
/// hullTypeIGC.cpp:89-136. C# exposes offsets only; forward remains on Frame.
/// Absent model/frame and invalid mount => positive-zero center fallback.
pub fn muzzles(file: Option<&File<'_>>, length: f32, frames: &[&str]) -> Vec<Vector> {
    let mut offsets = vec![[0.0; 3]; frames.len()];
    if let Some(file) = file {
        let scale = 0.5_f32 * length / file.radius;
        for (out, name) in offsets.iter_mut().zip(frames) {
            if let Some(frame) = file.frame(name) {
                *out = scaled(frame, scale).position;
            }
        }
    }
    offsets
}

#[derive(Clone, Copy, Debug)]
pub struct HullRequest<'a> {
    pub model: &'a str,
    pub length: f32,
    pub hardpoints: &'a [&'a str],
}
#[derive(Clone, Copy, Debug)]
pub struct StationRequest<'a> {
    pub id: i16,
    pub model: &'a str,
    pub radius: f32,
}
#[derive(Debug)]
struct HullGeometry {
    bay: Option<Bay>,
    muzzles: Vec<Vector>,
}
fn float_key(v: f32) -> u32 {
    // .NET Single.Equals in ValueTuple: +/-0 equal, all NaNs equal.
    if v == 0.0 {
        0
    } else if v.is_nan() {
        f32::NAN.to_bits()
    } else {
        v.to_bits()
    }
}
/// Immutable, once-built metadata. First ordered hull request wins by exact
/// model name, even if later types supply another length or hardpoint layout
/// (C# HullLandingBayCache / WeaponMuzzleCache). Stations include id+model+radius.
/// Missing models are recorded once; malformed existing models propagate errors.
/// No IO, mutation, allocation or process-global cache occurs during lookup.
pub struct GeometryTable<'a> {
    models: HashMap<&'a str, Option<File<'a>>>,
    hulls: HashMap<&'a str, HullGeometry>,
    stations: HashMap<&'a str, HashMap<(i16, u32), Option<Bay>>>,
}
impl<'a> GeometryTable<'a> {
    pub fn build(
        collision_models: &[&'a str],
        hulls: &[HullRequest<'a>],
        stations: &[StationRequest<'a>],
        mut loader: impl FnMut(&str) -> Result<Option<File<'a>>, ParseError>,
    ) -> Result<Self, ParseError> {
        let mut out = Self {
            models: HashMap::new(),
            hulls: HashMap::new(),
            stations: HashMap::new(),
        };
        for name in collision_models
            .iter()
            .copied()
            .chain(hulls.iter().map(|v| v.model))
            .chain(stations.iter().map(|v| v.model))
        {
            if let std::collections::hash_map::Entry::Vacant(entry) = out.models.entry(name) {
                entry.insert(loader(name)?);
            }
        }
        for hull in hulls {
            out.hulls.entry(hull.model).or_insert_with(|| {
                let file = out.models.get(hull.model).and_then(Option::as_ref);
                let bay = file
                    .map(|f| Bay::hull(f, hull.length))
                    .filter(|b| !b.lands.is_empty());
                HullGeometry {
                    bay,
                    muzzles: muzzles(file, hull.length, hull.hardpoints),
                }
            });
        }
        for &station in stations {
            out.stations
                .entry(station.model)
                .or_default()
                .entry((station.id, float_key(station.radius)))
                .or_insert_with(|| {
                    out.models
                        .get(station.model)
                        .and_then(Option::as_ref)
                        .map(|f| Bay::station(f, station.radius))
                });
        }
        Ok(out)
    }
    pub fn model_count(&self) -> usize {
        self.models.len()
    }
    /// None means the caller uses its existing sphere fallback (HitTest.cpp:844-860).
    pub fn collision(&self, model: &str) -> Option<&File<'a>> {
        self.models.get(model).and_then(Option::as_ref)
    }
    pub fn hull_bay(&self, model: &str) -> Option<&Bay> {
        self.hulls.get(model).and_then(|h| h.bay.as_ref())
    }
    pub fn muzzle(&self, model: &str, mount: i32) -> Vector {
        self.hulls
            .get(model)
            .and_then(|h| h.muzzles.get(mount as usize))
            .copied()
            .unwrap_or([0.0; 3])
    }
    pub fn station_launch(&self, request: StationRequest<'_>) -> Option<&Bay> {
        self.stations
            .get(request.model)
            .and_then(|types| types.get(&(request.id, float_key(request.radius))))
            .and_then(Option::as_ref)
    }
    pub fn station_bay(&self, request: StationRequest<'_>) -> Option<&Bay> {
        self.station_launch(request).filter(|b| !b.lands.is_empty())
    }
}
/// Server.Lifecycle.cs:1255-1295: append .cvh verbatim, host filesystem case
/// rules, missing => None; malformed text remains a parse error. No case folding.
pub fn read_model(root: &Path, model: &str) -> std::io::Result<Option<String>> {
    let path = root.join(format!("{model}.cvh"));
    if !path.is_file() {
        return Ok(None);
    }
    std::fs::read(path).map(|raw| Some(super::decode_text(&raw).into_owned()))
}
