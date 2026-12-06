//! RS-H11: `FM_S_EXPORT` (wire id 26) against the independent C# oracle sheet
//! in `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`export26`).
//!
//! The sheet is produced by the shipped C# codecs (`tools/rs-oracle/schema/`),
//! never by this code: per subtype a typical, a minimal and a maximal object,
//! the literal bytes, the decode values, the re-encoded bytes, and the exact
//! refusal class+message of the truncated, wrong-`fmid`, wrong-`cbmsg`, bad-var
//! and payload-shape rows, plus the C# consumers' dispatch on the 4-byte
//! `objecttype` at message offset 8.
//!
//! The eight positive fixtures (`fixtures/wire-26-export-frames.json`) are real
//! server→client EXPORT messages captured from a running C# server's outbound
//! stream (see `tools/rs-oracle/export-capture/`); each decodes and re-encodes
//! to identical bytes.

use allegiance_server::wire::export::{
    self, AsteroidExport, BuildingEffectExport, ClusterExport, Export, MineExport, ProbeExport,
    SUBTYPES, ShipExport, StationExport, SubtypeEntry, WarpExport,
};
use allegiance_server::wire::schema::{SchemaError, describe_difference};
use serde_json::{Map, Number, Value};
use std::fs;
use std::path::{Path, PathBuf};

fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../..")
}

fn corpus() -> Value {
    let path = root().join("tools/rs-oracle/schema/corpus/schema-corpus.json");
    serde_json::from_slice(&fs::read(path).expect("schema corpus")).expect("schema corpus json")
}

fn unhex(text: &str) -> Vec<u8> {
    assert_eq!(text.len() % 2, 0, "odd hex length");
    text.as_bytes()
        .chunks_exact(2)
        .map(|pair| u8::from_str_radix(std::str::from_utf8(pair).unwrap(), 16).unwrap())
        .collect()
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

// Test-only SHA-256 (FIPS 180-4), the same helper the RS-H10 sheet test uses.
fn sha256(bytes: &[u8]) -> String {
    const K: [u32; 64] = [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4,
        0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe,
        0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f,
        0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7,
        0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc,
        0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b,
        0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070, 0x19a4c116,
        0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7,
        0xc67178f2,
    ];
    let mut state: [u32; 8] = [
        0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab,
        0x5be0cd19,
    ];
    let mut padded = bytes.to_vec();
    padded.push(0x80);
    while padded.len() % 64 != 56 {
        padded.push(0);
    }
    padded.extend_from_slice(&((bytes.len() as u64) * 8).to_be_bytes());
    for block in padded.chunks_exact(64) {
        let mut w = [0u32; 64];
        for (i, chunk) in block.chunks_exact(4).enumerate() {
            w[i] = u32::from_be_bytes(chunk.try_into().unwrap());
        }
        for i in 16..64 {
            let s0 = w[i - 15].rotate_right(7) ^ w[i - 15].rotate_right(18) ^ (w[i - 15] >> 3);
            let s1 = w[i - 2].rotate_right(17) ^ w[i - 2].rotate_right(19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16]
                .wrapping_add(s0)
                .wrapping_add(w[i - 7])
                .wrapping_add(s1);
        }
        let [mut a, mut b, mut c, mut d, mut e, mut f, mut g, mut h] = state;
        for i in 0..64 {
            let s1 = e.rotate_right(6) ^ e.rotate_right(11) ^ e.rotate_right(25);
            let ch = (e & f) ^ (!e & g);
            let t1 = h
                .wrapping_add(s1)
                .wrapping_add(ch)
                .wrapping_add(K[i])
                .wrapping_add(w[i]);
            let s0 = a.rotate_right(2) ^ a.rotate_right(13) ^ a.rotate_right(22);
            let maj = (a & b) ^ (a & c) ^ (b & c);
            let t2 = s0.wrapping_add(maj);
            h = g;
            g = f;
            f = e;
            e = d.wrapping_add(t1);
            d = c;
            c = b;
            b = a;
            a = t1.wrapping_add(t2);
        }
        for (slot, value) in state.iter_mut().zip([a, b, c, d, e, f, g, h]) {
            *slot = slot.wrapping_add(value);
        }
    }
    state.iter().map(|s| format!("{s:08x}")).collect()
}

// ── value helpers (the C# sheet's JSON shapes) ────────────────────────────

fn pos(value: u64) -> Value {
    Value::Number(Number::from(value))
}

fn int(value: i64) -> Value {
    Value::Number(Number::from(value))
}

fn arr(values: Vec<Value>) -> Value {
    Value::Array(values)
}

fn hex_v(bytes: &[u8]) -> Value {
    Value::String(hex(bytes))
}

fn bits(f: f32) -> Value {
    pos(u64::from(f.to_bits()))
}

fn bits3(values: &[f32; 3]) -> Value {
    arr(values.iter().map(|f| bits(*f)).collect())
}

fn bits4(values: &[f32; 4]) -> Value {
    arr(values.iter().map(|f| bits(*f)).collect())
}

fn cut_at_null(bytes: &[u8]) -> &[u8] {
    match bytes.iter().position(|&b| b == 0) {
        Some(n) => &bytes[..n],
        None => bytes,
    }
}

fn trim_trailing_zeros(bytes: &[u8]) -> &[u8] {
    let mut n = bytes.len();
    while n > 0 && bytes[n - 1] == 0 {
        n -= 1;
    }
    &bytes[..n]
}

fn map_of(pairs: Vec<(&str, Value)>) -> Map<String, Value> {
    let mut map = Map::new();
    for (name, value) in pairs {
        map.insert(name.to_string(), value);
    }
    map
}

fn part_values(parts: &[u8]) -> Value {
    arr(parts
        .chunks_exact(5)
        .map(|part| {
            arr(vec![
                int(i64::from(i16::from_le_bytes([part[0], part[1]]))),
                int(i64::from(i16::from_le_bytes([part[2], part[3]]))),
                int(i64::from(part[4])),
            ])
        })
        .collect())
}

fn ship_values(message: &ShipExport<'_>) -> Map<String, Value> {
    map_of(vec![
        ("object_type", int(0)),
        ("name_hex", hex_v(trim_trailing_zeros(&message.name))),
        ("hull_id", int(i64::from(message.hull_id))),
        ("ship_id", int(i64::from(message.ship_id))),
        ("side_id", int(i64::from(message.side_id))),
        ("pilot_type", int(i64::from(message.pilot_type))),
        ("parts", part_values(message.parts.as_ref())),
    ])
}

fn station_values(message: &StationExport) -> Map<String, Value> {
    let payload = &message.payload;
    map_of(vec![
        ("position_bits", bits3(&payload.position)),
        ("up_bits", bits3(&payload.up)),
        ("forward_bits", bits3(&payload.forward)),
        ("rotation_bits", bits4(&payload.rotation)),
        ("cluster_id", int(i64::from(payload.cluster_id))),
        ("side_id", int(i64::from(payload.side_id))),
        ("station_id", int(i64::from(payload.station_id))),
        ("station_type_id", int(i64::from(payload.station_type_id))),
        ("bp_hull", int(i64::from(payload.bp_hull))),
        ("bp_shield", int(i64::from(payload.bp_shield))),
        ("name_hex", hex_v(cut_at_null(&payload.name))),
    ])
}

fn mine_values(message: &MineExport) -> Map<String, Value> {
    let payload = &message.payload;
    map_of(vec![
        ("p0_bits", bits3(&payload.p0)),
        ("time0", pos(u64::from(payload.time0))),
        ("mine_id", int(i64::from(payload.mine_id))),
        ("export_f", Value::Bool(payload.export_f)),
        ("cluster_id", int(i64::from(payload.cluster_id))),
        ("mine_type_id", int(i64::from(payload.mine_type_id))),
        ("launcher_id", int(i64::from(payload.launcher_id))),
        ("side_id", int(i64::from(payload.side_id))),
        ("fraction", int(i64::from(payload.fraction))),
        ("create_now", Value::Bool(payload.create_now)),
    ])
}

fn probe_values(message: &ProbeExport) -> Map<String, Value> {
    let payload = &message.payload;
    map_of(vec![
        ("p0_bits", bits3(&payload.p0)),
        ("time0", pos(u64::from(payload.time0))),
        ("probe_id", int(i64::from(payload.probe_id))),
        ("export_f", Value::Bool(payload.export_f)),
        ("probe_type_id", int(i64::from(payload.probe_type_id))),
        ("side_id", int(i64::from(payload.side_id))),
        ("cluster_id", int(i64::from(payload.cluster_id))),
        ("ship_id", int(i64::from(payload.ship_id))),
        ("ot_target", int(i64::from(payload.ot_target))),
        ("oid_target", int(i64::from(payload.oid_target))),
        ("create_now", Value::Bool(payload.create_now)),
    ])
}

fn asteroid_values(message: &AsteroidExport) -> Map<String, Value> {
    let payload = &message.payload;
    map_of(vec![
        ("signature_bits", bits(payload.signature)),
        ("position_bits", bits3(&payload.position)),
        ("up_bits", bits3(&payload.up)),
        ("forward_bits", bits3(&payload.forward)),
        ("rotation_bits", bits4(&payload.rotation)),
        ("ore_bits", bits(payload.ore)),
        ("ore_max_bits", bits(payload.ore_max)),
        (
            "aabm_capabilities",
            int(i64::from(payload.aabm_capabilities)),
        ),
        ("asteroid_id", int(i64::from(payload.asteroid_id))),
        ("hit_points_bits", bits(payload.hit_points)),
        ("radius", int(i64::from(payload.radius))),
        ("model_name_hex", hex_v(cut_at_null(&payload.model_name))),
        (
            "texture_name_hex",
            hex_v(cut_at_null(&payload.texture_name)),
        ),
        ("icon_name_hex", hex_v(cut_at_null(&payload.icon_name))),
        ("cluster_id", int(i64::from(payload.cluster_id))),
        ("name_hex", hex_v(cut_at_null(&payload.name))),
        ("fraction", int(i64::from(payload.fraction))),
    ])
}

fn warp_values(message: &WarpExport) -> Map<String, Value> {
    let payload = &message.payload;
    map_of(vec![
        ("warp_id", int(i64::from(payload.warp_id))),
        ("destination_id", int(i64::from(payload.destination_id))),
        ("radius", int(i64::from(payload.radius))),
        (
            "texture_name_hex",
            hex_v(cut_at_null(&payload.texture_name)),
        ),
        ("icon_name_hex", hex_v(cut_at_null(&payload.icon_name))),
        ("name_hex", hex_v(cut_at_null(&payload.name))),
        ("position_bits", bits3(&payload.position)),
        ("forward_bits", bits3(&payload.forward)),
        ("rotation_bits", bits4(&payload.rotation)),
        ("signature_bits", bits(payload.signature)),
        ("cluster_id", int(i64::from(payload.cluster_id))),
    ])
}

fn building_effect_values(message: &BuildingEffectExport) -> Map<String, Value> {
    let payload = &message.payload;
    map_of(vec![
        ("time_start", pos(u64::from(payload.time_start))),
        ("radius_asteroid_bits", bits(payload.radius_asteroid)),
        ("radius_station_bits", bits(payload.radius_station)),
        ("position_start_bits", bits3(&payload.position_start)),
        ("position_stop_bits", bits3(&payload.position_stop)),
        ("cluster_id", int(i64::from(payload.cluster_id))),
        ("asteroid_id", int(i64::from(payload.asteroid_id))),
        (
            "color_bits",
            arr(vec![
                bits(payload.color_r),
                bits(payload.color_g),
                bits(payload.color_b),
                bits(payload.color_a),
            ]),
        ),
    ])
}

fn cluster_values(message: &ClusterExport) -> Map<String, Value> {
    let payload = &message.payload;
    map_of(vec![
        ("star_seed", pos(u64::from(payload.star_seed))),
        ("light_direction_bits", bits3(&payload.light_direction)),
        ("light_color", pos(u64::from(payload.light_color))),
        ("screen_x_bits", bits(payload.screen_x)),
        ("screen_y_bits", bits(payload.screen_y)),
        ("cluster_id", int(i64::from(payload.cluster_id))),
        ("debris", int(i64::from(payload.debris))),
        ("stars", int(i64::from(payload.stars))),
        ("name_hex", hex_v(cut_at_null(&payload.name))),
        ("poster_name_hex", hex_v(cut_at_null(&payload.poster_name))),
        ("planet_name_hex", hex_v(cut_at_null(&payload.planet_name))),
        (
            "planet_sin_latitude",
            int(i64::from(payload.planet_sin_latitude)),
        ),
        ("planet_longitude", int(i64::from(payload.planet_longitude))),
        ("planet_radius", int(i64::from(payload.planet_radius))),
        ("active", Value::Bool(payload.active)),
        ("home_sector", Value::Bool(payload.home_sector)),
    ])
}

fn values_of(message: &Export<'_>) -> Map<String, Value> {
    match message {
        Export::Ship(message) => ship_values(message),
        Export::Station(message) => station_values(message),
        Export::Mine(message) => mine_values(message),
        Export::Probe(message) => probe_values(message),
        Export::Asteroid(message) => asteroid_values(message),
        Export::Warp(message) => warp_values(message),
        Export::BuildingEffect(message) => building_effect_values(message),
        Export::Cluster(message) => cluster_values(message),
        other => panic!("no values for {}", other.subtype_name()),
    }
}

/// Decode one sheet row through the consumers' dispatch (`dispatch = true`) or
/// the row's own subtype codec, then re-encode.
fn decode_row(
    object_type: i32,
    bytes: &[u8],
    dispatch: bool,
) -> Result<(Map<String, Value>, Vec<u8>), SchemaError> {
    let mut out = vec![0u8; 8_000];
    if dispatch {
        let message = export::decode(bytes)?;
        let values = values_of(&message);
        let n = message.encode(&mut out)?;
        out.truncate(n);
        return Ok((values, out));
    }
    let values = match object_type {
        export::OT_SHIP => ship_values(&ShipExport::decode(bytes)?),
        export::OT_STATION => station_values(&StationExport::decode(bytes)?),
        export::OT_MINE => mine_values(&MineExport::decode(bytes)?),
        export::OT_PROBE => probe_values(&ProbeExport::decode(bytes)?),
        export::OT_ASTEROID => asteroid_values(&AsteroidExport::decode(bytes)?),
        export::OT_WARP => warp_values(&WarpExport::decode(bytes)?),
        export::OT_BUILDING_EFFECT => building_effect_values(&BuildingEffectExport::decode(bytes)?),
        export::OT_CLUSTER => cluster_values(&ClusterExport::decode(bytes)?),
        other => panic!("no EXPORT subtype {other}"),
    };
    let n = match object_type {
        export::OT_SHIP => ShipExport::decode(bytes)?.encode(&mut out)?,
        export::OT_STATION => StationExport::decode(bytes)?.encode(&mut out)?,
        export::OT_MINE => MineExport::decode(bytes)?.encode(&mut out)?,
        export::OT_PROBE => ProbeExport::decode(bytes)?.encode(&mut out)?,
        export::OT_ASTEROID => AsteroidExport::decode(bytes)?.encode(&mut out)?,
        export::OT_WARP => WarpExport::decode(bytes)?.encode(&mut out)?,
        export::OT_BUILDING_EFFECT => BuildingEffectExport::decode(bytes)?.encode(&mut out)?,
        export::OT_CLUSTER => ClusterExport::decode(bytes)?.encode(&mut out)?,
        other => panic!("no EXPORT subtype {other}"),
    };
    out.truncate(n);
    Ok((values, out))
}

fn row<'a>(sheet: &'a Value, case: &str) -> &'a Value {
    sheet["decode"]
        .as_array()
        .unwrap()
        .iter()
        .find(|row| row["case"].as_str() == Some(case))
        .unwrap_or_else(|| panic!("no sheet row {case}"))
}

#[test]
fn sheet_catalog_and_declarations_agree() {
    let corpus = corpus();
    let sheet = &corpus["export26"];
    assert_eq!(sheet["schema"], "rs-export-26-sheet/1");
    assert_eq!(sheet["fmid"].as_u64().unwrap(), 26);

    let catalog = sheet["catalog"].as_array().expect("catalog");
    assert_eq!(catalog.len(), 8);
    assert_eq!(catalog.len(), SUBTYPES.len());
    for (entry, row) in SUBTYPES.iter().zip(catalog) {
        let declared: &SubtypeEntry = entry;
        assert_eq!(
            i64::from(declared.object_type),
            row["objectType"].as_i64().unwrap()
        );
        assert_eq!(declared.subtype, row["subtype"].as_str().unwrap());
        assert_eq!(
            declared.payload_size,
            row["payloadSize"].as_u64().unwrap() as usize
        );
        assert_eq!(
            declared.fixed_size,
            row["fixedSize"].as_u64().unwrap() as usize
        );
        assert_eq!(
            declared.fixed_size,
            export::ENVELOPE_SIZE + declared.payload_size
        );
        assert!(row["csharp"].as_str().unwrap().ends_with(".cs"));
        assert!(row["native"].as_str().unwrap().contains("igc.h:"));
    }

    // Every fixed region is covered exactly once by its own declaration: the
    // envelope and each payload record (pads included).
    let regions: Vec<(
        &str,
        usize,
        &'static [allegiance_server::wire::schema::FieldDesc],
    )> = vec![
        (
            "EXPORT envelope",
            export::ExportEnvelope::FIXED_SIZE,
            export::ExportEnvelope::FIELDS,
        ),
        (
            "DataShipIGC",
            allegiance_server::wire::messages_001_035::DataShipIgc::SIZE,
            allegiance_server::wire::messages_001_035::DataShipIgc::FIELDS,
        ),
        (
            "PartData",
            export::PartRecord::SIZE,
            export::PartRecord::FIELDS,
        ),
        (
            "DataStationIGC",
            export::StationRecord::SIZE,
            export::StationRecord::FIELDS,
        ),
        (
            "DataAsteroidIGC",
            export::AsteroidRecord::SIZE,
            export::AsteroidRecord::FIELDS,
        ),
        (
            "DataWarpIGC",
            export::WarpRecord::SIZE,
            export::WarpRecord::FIELDS,
        ),
        (
            "DataClusterIGC",
            export::ClusterRecord::SIZE,
            export::ClusterRecord::FIELDS,
        ),
        (
            "DataProbeExport",
            export::ProbeRecord::SIZE,
            export::ProbeRecord::FIELDS,
        ),
        (
            "DataMineExport",
            export::MineRecord::SIZE,
            export::MineRecord::FIELDS,
        ),
        (
            "DataBuildingEffectExport",
            export::BuildingEffectRecord::SIZE,
            export::BuildingEffectRecord::FIELDS,
        ),
    ];
    for (name, size, fields) in regions {
        allegiance_server::wire::schema::layout_covers(size, fields)
            .unwrap_or_else(|error| panic!("{name}: {error}"));
    }

    // The sheet's eight typical messages carry the declared payload size and a
    // header fmid of 26.
    let messages = sheet["messages"].as_array().expect("messages");
    assert_eq!(messages.len(), 8);
    for message in messages {
        let bytes = unhex(message["hex"].as_str().unwrap());
        assert_eq!(sha256(&bytes), message["sha256"].as_str().unwrap());
        assert_eq!(u16::from_le_bytes([bytes[2], bytes[3]]), 26);
        let object_type = i32::from_le_bytes([bytes[8], bytes[9], bytes[10], bytes[11]]);
        assert_eq!(
            i64::from(object_type),
            message["objectType"].as_i64().unwrap()
        );
        assert_eq!(
            message["payloadSize"].as_u64().unwrap() as usize,
            bytes.len() - export::ENVELOPE_SIZE
        );
    }
}

#[test]
fn every_sheet_row_matches_the_csharp_outcome() {
    let corpus = corpus();
    let sheet = &corpus["export26"];
    let rows = sheet["decode"].as_array().expect("decode rows");
    assert!(rows.len() >= 100, "sheet rows: {}", rows.len());
    let mut accepts = 0;
    let mut refusals = 0;
    let mut ignored = 0;
    for row in rows {
        let case = row["case"].as_str().unwrap();
        let bytes = unhex(row["hex"].as_str().unwrap());
        assert_eq!(
            bytes.len(),
            row["length"].as_u64().unwrap() as usize,
            "{case}"
        );
        let dispatch = row["dispatch"].as_bool().unwrap();
        let expected_class = row["outcome"].as_str().unwrap();
        if expected_class == "ignored" {
            ignored += 1;
            let message = export::decode(&bytes).unwrap();
            let expected = row["dispatched_object_type"].as_i64().unwrap() as i32;
            match &message {
                Export::Short { length } => assert_eq!(*length, bytes.len(), "{case}"),
                Export::Unhandled { object_type } => assert_eq!(*object_type, expected, "{case}"),
                other => panic!(
                    "{case}: Rust dispatched {}, C# skipped it",
                    other.subtype_name()
                ),
            }
            continue;
        }
        let object_type = row["objectType"].as_i64().unwrap() as i32;
        match decode_row(object_type, &bytes, dispatch) {
            Ok((values, reencoded)) => {
                assert_eq!(
                    expected_class, "accept",
                    "{case}: Rust accepted, C# refused"
                );
                accepts += 1;
                assert_eq!(
                    &values,
                    row["values"].as_object().unwrap(),
                    "{case}: decode values"
                );
                assert_eq!(
                    reencoded.len(),
                    row["reencoded_length"].as_u64().unwrap() as usize,
                    "{case}: re-encoded length"
                );
                assert_eq!(
                    sha256(&reencoded),
                    row["reencoded_sha256"].as_str().unwrap(),
                    "{case}: re-encoded bytes"
                );
                assert_eq!(
                    reencoded == bytes,
                    row["round_trip_equal"].as_bool().unwrap(),
                    "{case}: round-trip equality"
                );
            }
            Err(error) => {
                refusals += 1;
                assert_eq!(error.class(), expected_class, "{case}: refusal class");
                assert_eq!(
                    error.message(),
                    row["exception_message"].as_str().unwrap(),
                    "{case}: refusal message"
                );
            }
        }
    }
    assert_eq!(accepts, 32, "accept rows");
    assert_eq!(refusals, 69, "refusal rows");
    assert_eq!(ignored, 2, "ignored rows");
}

/// Brief item 4: for every subtype a wrong-object-type row, a truncated variant
/// and one flipped field byte, each named by subtype, field and offset. The
/// names come from the production diagnostics (`describe_difference`) and from
/// the shipped codecs' own refusal messages.
#[test]
fn negative_controls_name_the_flipped_field_and_offset() {
    let corpus = corpus();
    let sheet = &corpus["export26"];
    let typical: Vec<(i32, &str, Vec<u8>)> = SUBTYPES
        .iter()
        .map(|entry| {
            let tag = format!(
                "{:02}-{}",
                entry.object_type,
                entry.subtype.to_lowercase().replace("ot_", "")
            );
            let bytes = unhex(
                row(sheet, &format!("{tag}-typical"))["hex"]
                    .as_str()
                    .unwrap(),
            );
            (entry.object_type, entry.subtype, bytes)
        })
        .collect();

    // Flipped field bytes: still accepted, and the first differing bit names the
    // declared field at the exact offset.
    for (object_type, subtype, original) in &typical {
        let tag = format!(
            "{:02}-{}-flipped-",
            object_type,
            subtype.to_lowercase().replace("ot_", "")
        );
        let flipped = sheet["decode"]
            .as_array()
            .unwrap()
            .iter()
            .find(|row| row["case"].as_str().unwrap().starts_with(&tag))
            .unwrap_or_else(|| panic!("no flipped row for {subtype}"));
        let case = flipped["case"].as_str().unwrap();
        let field = case.rsplit('-').next().unwrap();
        let bytes = unhex(flipped["hex"].as_str().unwrap());
        assert!(
            decode_row(*object_type, &bytes, false).is_ok(),
            "{case} refused"
        );
        let fields = field_descs(*object_type);
        let difference = describe_difference(&fields, original, &bytes)
            .unwrap_or_else(|| panic!("{case}: no difference found"));
        assert_eq!(difference.field, Some(field), "{case}: field name");
        assert_eq!(difference.bit, 0, "{case}: flipped bit");
        let expected_offset = match *object_type {
            export::OT_SHIP => 12 + 6,
            export::OT_STATION => 12 + 52,
            export::OT_MINE => 12 + 12,
            export::OT_PROBE => 12 + 16,
            export::OT_ASTEROID => 12 + 66,
            export::OT_WARP => 12,
            export::OT_BUILDING_EFFECT => 12,
            export::OT_CLUSTER => 12,
            other => panic!("no offset for {other}"),
        };
        assert_eq!(difference.offset, expected_offset, "{case}: offset");
    }

    // Truncated variants: one byte short of the subtype's minimum length, the
    // codec's own minimum-length refusal (the subtype is named in the message).
    for (object_type, subtype, _) in &typical {
        let tag = format!(
            "{:02}-{}-truncated",
            object_type,
            subtype.to_lowercase().replace("ot_", "")
        );
        let truncated = unhex(row(sheet, &tag)["hex"].as_str().unwrap());
        let error = decode_row(*object_type, &truncated, false).unwrap_err();
        let entry = SUBTYPES
            .iter()
            .find(|entry| entry.object_type == *object_type)
            .unwrap();
        assert_eq!(error.class(), "System.ArgumentException", "{tag}");
        assert!(
            error.message().contains(&format!(
                "needs >= {} bytes, got {}",
                entry.fixed_size,
                truncated.len()
            )),
            "{tag}: {}",
            error.message()
        );
    }

    // Wrong object type: the consumers' dispatch picks the OTHER subtype's
    // codec and that codec's refusal names why it rejected the payload.
    let mut dispatch_refusals = 0;
    for (object_type, subtype, _) in &typical {
        let tag = format!(
            "{:02}-{}-dispatch-objecttype",
            object_type,
            subtype.to_lowercase().replace("ot_", "")
        );
        let bytes = unhex(row(sheet, &tag)["hex"].as_str().unwrap());
        let dispatched = i32::from_le_bytes([bytes[8], bytes[9], bytes[10], bytes[11]]);
        assert_ne!(dispatched, *object_type, "{tag}: objecttype not patched");
        let error = decode_row(dispatched, &bytes, true).unwrap_err();
        assert_eq!(error.class(), "System.ArgumentException", "{tag}");
        let row_message = row(sheet, &tag)["exception_message"].as_str().unwrap();
        assert_eq!(error.message(), row_message, "{tag}: C# message");
        dispatch_refusals += 1;
    }
    assert_eq!(dispatch_refusals, 8);

    // The codec's own `objecttype=` refusal, reached by calling the subtype's
    // Decode directly with a foreign objecttype (the defensive check C# keeps).
    for (object_type, subtype, _) in &typical {
        let tag = format!(
            "{:02}-{}-codec-objecttype",
            object_type,
            subtype.to_lowercase().replace("ot_", "")
        );
        let bytes = unhex(row(sheet, &tag)["hex"].as_str().unwrap());
        let error = decode_row(*object_type, &bytes, false).unwrap_err();
        let row_message = row(sheet, &tag)["exception_message"].as_str().unwrap();
        assert_eq!(error.class(), "System.ArgumentException", "{tag}");
        assert_eq!(error.message(), row_message, "{tag}: C# message");
        assert!(
            error.message().contains("this codec only emits"),
            "{tag}: {}",
            error.message()
        );
    }

    // Payload lengths that match no subtype, in the shipped codec's own words.
    for case in [
        "00-ship-payload-shape",
        "00-ship-parts-offset",
        "00-ship-nparts-disagree",
        "00-ship-pilot-type",
    ] {
        let bytes = unhex(row(sheet, case)["hex"].as_str().unwrap());
        let error = decode_row(export::OT_SHIP, &bytes, false).unwrap_err();
        let row_message = row(sheet, case)["exception_message"].as_str().unwrap();
        assert_eq!(error.class(), "System.ArgumentException", "{case}");
        assert_eq!(error.message(), row_message, "{case}");
    }

    // Bad var offset/length: the C# `Span.Slice` ArgumentOutOfRangeException.
    for case in ["00-ship-bad-var-ib", "00-ship-bad-var-length"] {
        let bytes = unhex(row(sheet, case)["hex"].as_str().unwrap());
        let error = decode_row(export::OT_SHIP, &bytes, false).unwrap_err();
        assert_eq!(
            error.class(),
            "System.ArgumentOutOfRangeException",
            "{case}"
        );
    }
}

/// The subtype payload's declared fields, shifted from payload-relative to
/// message-relative offsets (the blob starts at `ENVELOPE_SIZE` for every C#
/// encoder), so a byte diff can name the field at the message offset.
fn field_descs(object_type: i32) -> Vec<allegiance_server::wire::schema::FieldDesc> {
    use allegiance_server::wire::schema::FieldDesc;
    let fields: &'static [FieldDesc] = match object_type {
        export::OT_SHIP => allegiance_server::wire::messages_001_035::DataShipIgc::FIELDS,
        export::OT_STATION => export::StationRecord::FIELDS,
        export::OT_MINE => export::MineRecord::FIELDS,
        export::OT_PROBE => export::ProbeRecord::FIELDS,
        export::OT_ASTEROID => export::AsteroidRecord::FIELDS,
        export::OT_WARP => export::WarpRecord::FIELDS,
        export::OT_BUILDING_EFFECT => export::BuildingEffectRecord::FIELDS,
        export::OT_CLUSTER => export::ClusterRecord::FIELDS,
        other => panic!("no fields for {other}"),
    };
    fields
        .iter()
        .map(|field| FieldDesc {
            offset: field.offset + export::ENVELOPE_SIZE as u16,
            ..*field
        })
        .collect()
}

/// Brief item 3: one real EXPORT per subtype from a running C# server's
/// outbound stream. Every frame decodes and re-encodes to identical bytes.
#[test]
fn eight_positive_fixtures_decode_and_reencode_identically() {
    let path =
        root().join("tests/Allegiance.Server.Rust.Tests/fixtures/wire-26-export-frames.json");
    let fixture: Value =
        serde_json::from_slice(&fs::read(&path).expect("export fixture")).expect("fixture json");
    assert_eq!(fixture["schema"], "rs-export-26-frames/1");
    let frames = fixture["frames"].as_array().expect("frames");
    assert_eq!(frames.len(), 8, "one fixture per subtype");
    let mut seen = Vec::new();
    for frame in frames {
        let case = frame["subtype"].as_str().unwrap();
        let bytes = unhex(frame["hex"].as_str().unwrap());
        assert_eq!(bytes.len(), frame["length"].as_u64().unwrap() as usize);
        let object_type = i32::from_le_bytes([bytes[8], bytes[9], bytes[10], bytes[11]]);
        assert_eq!(
            i64::from(object_type),
            frame["objectType"].as_i64().unwrap()
        );
        let message = export::decode(&bytes).unwrap_or_else(|error| panic!("{case}: {error}"));
        assert_eq!(message.subtype_name(), case);
        seen.push(message.subtype_name().to_string());
        let mut out = vec![0u8; 8_000];
        let length = message.encode(&mut out).unwrap();
        assert_eq!(length, bytes.len(), "{case}: re-encoded length");
        assert_eq!(&out[..length], &bytes[..], "{case}: re-encoded bytes");
    }
    seen.sort_unstable();
    seen.dedup();
    assert_eq!(seen.len(), 8, "eight distinct subtypes: {seen:?}");
}
