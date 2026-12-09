//! P379/P402 debug test arena, C# `Server.Lifecycle.cs:504-681`.
//! C# port policy; no native debug topology or synthetic garrison layout.
//! The normal station type is the native core row; H43 owns actual docking.
use crate::data::{
    catalog::{MissionMap, StaticCore},
    core_parts::{Ascii, F32},
    records::Station,
};
fn ascii<const N: usize>(s: &str) -> Ascii<N> {
    let mut b = [0; N];
    for (a, c) in b.iter_mut().zip(s.bytes()) {
        *a = c;
    }
    Ascii(b)
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DebugTopology {
    Unchanged,
    Generated,
    ThreeSector,
}
/// Apply at assembly, once, before peer admission. Generated maps keep their
/// homes and every warp. Other authored maps skip the P379 layout gracefully.
pub fn prepare_debug_map(
    core: &StaticCore,
    map: &mut MissionMap,
    generated: bool,
) -> Result<DebugTopology, String> {
    if generated {
        return Ok(DebugTopology::Generated);
    }
    if ![(1053, "Omega"), (1060, "Plato"), (1052, "Alderan")]
        .iter()
        .all(|(id, name)| {
            map.clusters
                .iter()
                .any(|c| c.cluster_id == *id && c.name.text() == *name)
        })
    {
        return Ok(DebugTopology::Unchanged);
    }
    if core.stations.get(15).is_none() {
        return Err("P379 debug topology: core has no station type 15 (garrison)".into());
    }
    for (id, side, cluster, position, name) in [
        (
            90001i32 as i16,
            0,
            1053,
            [800., 990., 0.],
            "Omega Debug Garrison",
        ),
        (
            90002i32 as i16,
            1,
            1060,
            [-1060., -612., 0.],
            "Plato Debug Garrison",
        ),
    ] {
        map.stations.push(Station {
            position: position.map(|v: f32| F32(v.to_bits())),
            up: [F32(0), F32(1f32.to_bits()), F32(0)],
            forward: [F32(1f32.to_bits()), F32(0), F32(0)],
            rotation: [F32(0), F32(0), F32(0), F32(1f32.to_bits())],
            cluster_id: cluster,
            side_id: side,
            station_id: id,
            station_type_id: 15,
            bp_hull: 240,
            bp_shield: 240,
            name: ascii(name),
        });
    }
    for (sector, name, ids) in [
        (1053, "Omega", &[2154, 2156][..]),
        (1060, "Plato", &[2179, 2190][..]),
        (1052, "Alderan", &[2150, 2183, 2187, 2189][..]),
    ] {
        for id in ids {
            let index = map
                .warps
                .iter()
                .position(|w| w.cluster_id == sector && w.warp_id == *id)
                .ok_or_else(|| {
                    format!("P379 debug topology: sector '{name}' has no warp id {id} to remove")
                })?;
            map.warps.remove(index);
        }
    }
    Ok(DebugTopology::ThreeSector)
}
/// P379/P402 spawn mix: two sides even on an N-side generated map. Resolve
/// the home via H43's normal home resolver for generated maps, fixed homes
/// (Omega/Plato) for the three-sector map. No random draws occur here.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct DebugSpawn {
    pub side: i16,
    pub hull: i16,
    pub position: [f32; 3],
}
pub fn debug_spawn(
    core: &StaticCore,
    ordinal: i32,
    station_position: [f32; 3],
) -> Result<DebugSpawn, String> {
    let side = (ordinal % 2) as i16;
    let within = ordinal / 2;
    let word = if within % 2 == 1 { "Fighter" } else { "Scout" };
    let hull = core
        .hulls
        .rows()
        .iter()
        .find(|h| {
            h.name
                .text()
                .to_ascii_lowercase()
                .contains(&word.to_ascii_lowercase())
        })
        .ok_or_else(|| {
            format!("P379 debug topology: core has no hull whose name contains '{word}'")
        })?;
    Ok(DebugSpawn {
        side,
        hull: hull.hull_id,
        position: [
            station_position[0] + 420. + (within % 2) as f32 * 45. - 22.5,
            station_position[1],
            station_position[2] + (within / 2) as f32 * 45.,
        ],
    })
}
