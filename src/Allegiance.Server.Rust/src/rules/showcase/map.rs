//! P703/P953 research-map resource policy, `Server.Showcase.cs:67-129`.
//! This is a C# layout extension. Only asteroid defaults/type draws and builder
//! capability matching are native (`Igc/asteroidigc.cpp:126-137,231-255`,
//! `Igc/common.cpp:2786-2801`, `Igc/shipIGC.cpp:2814-2815`).
use crate::data::{
    catalog::{MissionMap, StaticCore},
    core_parts::{Ascii, F32},
    records::{Asteroid, AsteroidCapabilities, StationCapabilities},
    research::ResearchPlan,
    topology::MapRandom,
};
use std::collections::{BTreeMap, HashSet};
fn raw(v: f32) -> F32 {
    F32(v.to_bits())
}
fn ascii<const N: usize>(s: &str) -> Ascii<N> {
    let mut bytes = [0; N];
    for (b, c) in bytes.iter_mut().zip(s.bytes()) {
        *b = c;
    }
    Ascii(bytes)
}
/// Native table selector, including the C# unknown-mask fallback. Only the
/// huge/buildable/helium pairs consume one Next(0,2); special masks draw none.
pub fn asteroid_type(mask: i16, rng: &mut impl MapRandom) -> usize {
    match mask {
        0 => rng.next_range(0, 2) as usize,
        8 => 2 + rng.next_range(0, 2) as usize,
        1 => 4 + rng.next_range(0, 2) as usize,
        16 => 6,
        32 => 7,
        64 => 8,
        _ => 0,
    }
}
/// Cold map preparation; the owner passes the map's dedicated seeded stream,
/// or its ambient stream for an unseeded map, exactly as C#. Never the live
/// mission/combat stream. Plans are ordered by SIDE, then capability, before
/// any draw. Constructors still fund, fly and build through H49/H46A.
pub fn prepare_research_map(
    core: &StaticCore,
    map: &MissionMap,
    plans: &[(i16, &ResearchPlan)],
    rng: &mut impl MapRandom,
) -> Result<MissionMap, String> {
    let mut result = map.clone();
    // FromLists drops imported cross-type order in the C# result.
    result.imported_model_order.clear();
    let mut ordered = plans.to_vec();
    ordered.sort_by_key(|(side, _)| *side);
    for &(side, plan) in &ordered {
        let home = result.stations.iter_mut().find(|s| {
            s.side_id == side
                && core
                    .stations
                    .get(s.station_type_id)
                    .is_some_and(|t| t.sabm_capabilities.contains(StationCapabilities::RESTART))
        });
        if let Some(home) = home {
            home.station_type_id = core
                .civilizations
                .get(plan.civ_id)
                .ok_or("unknown research civilization")?
                .initial_station_type_id;
        }
    }
    let mut used: HashSet<_> = result.asteroids.iter().map(|a| a.asteroid_id).collect();
    let mut next = 0i32;
    for &(side, plan) in &ordered {
        let home=result.stations.iter().find(|s|s.side_id==side).ok_or_else(||format!("showcase.techMode=research: side {side} has no home station for research map resources"))?;
        let cluster = home.cluster_id;
        let position = home.position.map(|v| v.value());
        let mut requirements = BTreeMap::<i16, usize>::new();
        for step in plan
            .steps
            .iter()
            .flatten()
            .flatten()
            .filter(|s| s.action.as_deref() == Some("station"))
        {
            *requirements
                .entry(
                    step.asteroid_class
                        .expect("validated station step has a capability"),
                )
                .or_default() += 1;
        }
        let mut slot = 0i32;
        for (mask, planned) in requirements {
            let present = result
                .asteroids
                .iter()
                .filter(|a| a.cluster_id == cluster && (a.aabm_capabilities.0 & mask) != 0)
                .count();
            for _ in present..planned + 1 {
                while next <= i16::MAX.into() && used.contains(&(next as i16)) {
                    next += 1;
                }
                if next > i16::MAX.into() {
                    return Err("showcase.techMode=research: no free asteroid IDs for research map resources".into());
                }
                let id = next as i16;
                next += 1;
                used.insert(id);
                let angle = f64::from(slot) * 2.3999632297;
                let radius = (3500 + slot / 12 * 700) as f32;
                let z = position[2] + ((slot % 3 - 1) * 800) as f32;
                slot += 1;
                let kind = asteroid_type(mask, rng);
                let hp = if matches!(kind, 2 | 3) {
                    10000.
                } else {
                    25000.
                };
                let model = [
                    "bgrnd03", "bgrnd05", "bgrnd03", "bgrnd05", "bgrnd55", "bgrnd56", "bgrnd51",
                    "bgrnd52", "bgrnd53",
                ][kind];
                let icon = [
                    "meteoricon",
                    "meteoricon",
                    "meteoricon",
                    "meteoricon",
                    "heliumrock",
                    "heliumrock",
                    "hotrock",
                    "copperrock",
                    "carbonrock",
                ][kind];
                let prefix = ["", "", "", "", "He", "He", "U", "Si", "C"][kind];
                let name = format!("{prefix}{}", 1024 + ((i32::from(id) + 1093) * 5237) % 8713);
                result.asteroids.push(Asteroid {
                    signature: raw(1.),
                    position: [
                        raw(position[0] + radius * angle.cos() as f32),
                        raw(position[1] + radius * angle.sin() as f32),
                        raw(z),
                    ],
                    up: [raw(0.), raw(1.), raw(0.)],
                    forward: [raw(1.), raw(0.), raw(0.)],
                    rotation: [raw(0.), raw(0.), raw(0.), raw(1.)],
                    ore: raw(0.),
                    ore_max: raw(0.),
                    aabm_capabilities: AsteroidCapabilities(mask),
                    asteroid_id: id,
                    hit_points: raw(hp),
                    radius: if kind < 2 {
                        400
                    } else if !(4..6).contains(&kind) {
                        200
                    } else {
                        100
                    },
                    model_name: ascii(model),
                    texture_name: ascii(""),
                    icon_name: ascii(icon),
                    cluster_id: cluster,
                    name: ascii(&name),
                    fraction: 255,
                });
            }
        }
    }
    Ok(result)
}
