//! Cold map records cross into H11 only through its existing field codecs.
//! C# DataClusterIGC.Encode:68-97, DataWarpIGC.Encode:71-99,
//! DataAsteroidIGC.Encode:107-141, ExportStation.FromStation:60-83.
//! Native Igc/igc.h:1733,1891,2506,2634; C# zeroes padding on export.
use crate::{
    data::{core_parts::Ascii, records},
    wire::export::*,
};
// DataClusterIGC.cs:58-64,144-149 (same WriteField in the other map codecs):
// C# ASCII replaces high bytes and zeroes the portion after the first NUL.
fn field<const N: usize>(value: &Ascii<N>) -> [u8; N] {
    let mut result = [0; N];
    for (out, &value) in result
        .iter_mut()
        .zip(value.0.iter().take_while(|&&b| b != 0))
    {
        *out = if value < 128 { value } else { b'?' };
    }
    result
}
pub(super) fn cluster(data: &records::Cluster) -> Vec<u8> {
    let record = ClusterRecord {
        star_seed: data.star_seed,
        light_direction: data.light_direction.map(|v| v.value()),
        light_color: data.light_color,
        screen_x: data.screen_x.value(),
        screen_y: data.screen_y.value(),
        cluster_id: data.cluster_id,
        debris: data.debris,
        stars: data.stars,
        name: field(&data.name),
        poster_name: field(&data.poster_name),
        planet_name: field(&data.planet_name),
        planet_sin_latitude: data.planet_sin_latitude,
        planet_longitude: data.planet_longitude,
        planet_radius: data.planet_radius,
        active: false,
        home_sector: data.home_sector,
    };
    let mut bytes = vec![0; ClusterRecord::SIZE];
    record.encode(&mut bytes).expect("cold record");
    bytes
}
pub(super) fn warp(data: &records::Warp) -> Vec<u8> {
    let record = WarpRecord {
        warp_id: data.warp_id,
        destination_id: data.destination_id,
        radius: data.radius,
        texture_name: field(&data.texture_name),
        icon_name: field(&data.icon_name),
        name: field(&data.name),
        position: data.position.map(|v| v.value()),
        forward: data.forward.map(|v| v.value()),
        rotation: data.rotation.map(|v| v.value()),
        signature: data.signature.value(),
        cluster_id: data.cluster_id,
    };
    let mut bytes = vec![0; WarpRecord::SIZE];
    record.encode(&mut bytes).expect("cold record");
    bytes
}
pub(super) fn asteroid(data: &records::Asteroid) -> Vec<u8> {
    let record = AsteroidRecord {
        signature: data.signature.value(),
        position: data.position.map(|v| v.value()),
        up: data.up.map(|v| v.value()),
        forward: data.forward.map(|v| v.value()),
        rotation: data.rotation.map(|v| v.value()),
        ore: data.ore.value(),
        ore_max: data.ore_max.value(),
        aabm_capabilities: data.aabm_capabilities.0,
        asteroid_id: data.asteroid_id,
        hit_points: data.hit_points.value(),
        radius: data.radius,
        model_name: field(&data.model_name),
        texture_name: field(&data.texture_name),
        icon_name: field(&data.icon_name),
        cluster_id: data.cluster_id,
        name: field(&data.name),
        fraction: data.fraction,
    };
    let mut bytes = vec![0; AsteroidRecord::SIZE];
    record.encode(&mut bytes).expect("cold record");
    bytes
}
pub(super) fn station(data: &records::Station) -> Vec<u8> {
    // ExportStation.cs:63-96,109-126, native zlib/orientation.cpp:307-311.
    // C# bug policy: protect the native client's exact zero-cross assertion.
    let f = data.forward.map(|v| v.value());
    let u = data.up.map(|v| v.value());
    let cross = [
        f[1] * u[2] - u[1] * f[2],
        f[2] * u[0] - u[2] * f[0],
        f[0] * u[1] - u[0] * f[1],
    ];
    let degenerate = cross.iter().all(|&v| v == 0.);
    let record = StationRecord {
        position: data.position.map(|v| v.value()),
        up: if degenerate { [0., 1., 0.] } else { u },
        forward: if degenerate { [0., 0., -1.] } else { f },
        rotation: data.rotation.map(|v| v.value()),
        cluster_id: data.cluster_id,
        side_id: data.side_id,
        station_id: data.station_id,
        station_type_id: data.station_type_id,
        bp_hull: data.bp_hull,
        bp_shield: data.bp_shield,
        name: field(&data.name),
    };
    let mut bytes = vec![0; StationRecord::SIZE];
    record.encode(&mut bytes).expect("cold record");
    bytes
}
