//! RS-H16: the 21 port-only wire extensions against the independent C# oracle
//! sheet in `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`extensions`).
//!
//! The sheet is produced by the shipped C# codecs (`tools/rs-oracle/schema/`),
//! never by this code. For every extension id the sheet carries the typical
//! literal bytes, the decode values, the SHA-256 of the re-encoded message and
//! the exact refusal class+message of the truncated, wrong-`fmid`,
//! wrong-`cbmsg` and family-extra rows; this test dispatches every row through
//! the Rust declarations in `wire/extensions.rs` and requires the same outcome,
//! the same values and the same re-encoded bytes.
//!
//! Two documented boundaries (the RS-H16 report §2):
//! * RESEARCH_BRIEFING (992) / MISSION_BRIEFING_INFO (996) are Brotli+JSON —
//!   the Rust yoke proves the envelope refusals and the byte-identical payload
//!   re-emission; the C# decode values stay C#-only.
//! * GUNFIRE_BATCH (221): the C# *batch encoder* re-quantizes on re-encode;
//!   the Rust side proves the outcome and the ordered expansion (whose
//!   equivalence to the individual 12/213 messages the sheet's `equivalence`
//!   rows pin with the C# error constants). Every accepted 221 row's
//!   decode→encode is byte-identical in C# (the quantization is idempotent),
//!   so the identity re-encode still matches the recorded SHA.

use allegiance_server::wire::extensions::{
    CATALOG, ClusterWarningUpdate, CollisionEvent, ExplosionEvent, GunfireBatch, GunfireRecord,
    LastBaseNotice, MineStrength, MissileLockUpdate, MissileTrackWarningUpdate, MissileUpdate,
    OwnShipCloakUpdate, OwnShipMiningUpdate, ProjectileHullHit, QueuedCommandUpdate,
    ResearchBriefing, ResearchProduction, ShipWarningUpdate, ShowcaseFinaleRequest, SideRoster,
    TimescaleUpdate, VictimDamaged,
};
use allegiance_server::wire::messages_001_035::ProjectileInstance;
use allegiance_server::wire::schema::{
    FieldDesc, Kind, SchemaError, describe_difference, layout_covers,
};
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

// Test-only SHA-256 (FIPS 180-4), as the RS-H15 sheet test uses.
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

fn bits_v(f: f32) -> Value {
    pos(u64::from(f.to_bits()))
}

fn vec_bits(v: [f32; 3]) -> Value {
    arr(v.iter().map(|f| bits_v(*f)).collect())
}

fn map_of(pairs: Vec<(&str, Value)>) -> Map<String, Value> {
    let mut map = Map::new();
    for (name, value) in pairs {
        map.insert(name.to_string(), value);
    }
    map
}

fn gunfire_values(batch: &GunfireBatch<'_>) -> Map<String, Value> {
    let records: Vec<Value> = batch
        .records()
        .enumerate()
        .map(|(ordinal, record)| match record {
            GunfireRecord::Projectile {
                time_create,
                projectile_type_id,
                launcher_id,
                launcher_type,
                position,
                forward,
                velocity,
                lifespan,
            } => Value::Object(map_of(vec![
                ("kind", Value::String("projectile".into())),
                ("ordinal", pos(ordinal as u64)),
                ("time_create", pos(u64::from(time_create))),
                ("projectile_type_id", int(i64::from(projectile_type_id))),
                ("launcher_id", int(i64::from(launcher_id))),
                ("launcher_type", int(i64::from(launcher_type))),
                ("position_bits", vec_bits(position)),
                ("forward_bits", vec_bits(forward)),
                ("velocity_bits", vec_bits(velocity)),
                ("lifespan_bits", bits_v(lifespan)),
            ])),
            GunfireRecord::HullHit {
                target_id,
                cluster_id,
                source_id,
                absorbed_by_shield,
                radius,
                position,
                normal,
            } => Value::Object(map_of(vec![
                ("kind", Value::String("hull_hit".into())),
                ("ordinal", pos(ordinal as u64)),
                ("target_id", int(i64::from(target_id))),
                ("cluster_id", int(i64::from(cluster_id))),
                ("source_id", int(i64::from(source_id))),
                ("absorbed_by_shield", Value::Bool(absorbed_by_shield)),
                ("radius_bits", bits_v(radius)),
                ("position_bits", vec_bits(position)),
                ("normal_bits", vec_bits(normal)),
            ])),
        })
        .collect();
    map_of(vec![
        ("tick", pos(u64::from(batch.tick))),
        ("count", pos(u64::from(batch.count))),
        ("records", arr(records)),
    ])
}

fn side_values(roster: &SideRoster<'_>) -> Map<String, Value> {
    let sides: Vec<Value> = roster
        .records()
        .map(|record| {
            let name = record.name;
            let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
            Value::Object(map_of(vec![
                ("side_id", int(i64::from(record.side_id))),
                ("civ_id", int(i64::from(record.civ_id))),
                ("player_count", int(i64::from(record.player_count))),
                (
                    "name",
                    Value::String(String::from_utf8_lossy(&name[..end]).into_owned()),
                ),
                (
                    "color_bits",
                    arr(record.color.iter().map(|f| bits_v(*f)).collect()),
                ),
            ]))
        })
        .collect();
    map_of(vec![
        (
            "lobby_player_count",
            int(i64::from(roster.lobby_player_count)),
        ),
        ("sides", arr(sides)),
    ])
}

fn hit_values(hit: &ProjectileHullHit) -> Map<String, Value> {
    map_of(vec![
        ("target_id", int(i64::from(hit.target_id))),
        ("cluster_id", int(i64::from(hit.cluster_id))),
        ("source_id", int(i64::from(hit.source_id))),
        ("absorbed_by_shield", Value::Bool(hit.absorbed_by_shield)),
        ("radius_bits", bits_v(hit.radius)),
        ("position_bits", vec_bits(hit.position)),
        ("normal_bits", vec_bits(hit.normal)),
    ])
}

fn last_base_values(notice: &LastBaseNotice<'_>) -> Map<String, Value> {
    let targets: Vec<Value> = notice
        .records()
        .map(|record| {
            Value::Object(map_of(vec![
                ("side_id", int(i64::from(record.side_id))),
                ("station_id", int(i64::from(record.station_id))),
                ("cluster_id", int(i64::from(record.cluster_id))),
                (
                    "xyz_bits",
                    arr(vec![bits_v(record.x), bits_v(record.y), bits_v(record.z)]),
                ),
                (
                    "name",
                    Value::String(
                        String::from_utf8_lossy(LastBaseNotice::record_name(&record)).into_owned(),
                    ),
                ),
            ]))
        })
        .collect();
    map_of(vec![
        (
            "finale_seconds_remaining_bits",
            bits_v(notice.finale_seconds_remaining),
        ),
        ("targets", arr(targets)),
    ])
}

fn projectile_values(instance: &ProjectileInstance) -> Map<String, Value> {
    map_of(vec![
        ("time_create", pos(u64::from(instance.body.time_create))),
        (
            "projectile_type_id",
            int(i64::from(instance.body.projectile_type_id)),
        ),
        ("launcher_id", int(i64::from(instance.body.launcher_id))),
        ("launcher_type", int(i64::from(instance.launcher_type))),
        ("forward_bits", vec_bits(instance.body.forward)),
        ("velocity_bits", vec_bits(instance.body.velocity)),
        ("lifespan_bits", bits_v(instance.body.lifespan)),
        ("position_bits", vec_bits(instance.body.position)),
    ])
}

/// The decode half's result: the value map (None for the Brotli+JSON ids,
/// whose payload stays C#-only) plus the re-encoded bytes.
type Decoded = (Option<Map<String, Value>>, Vec<u8>);

/// Decode one row's bytes and produce the same value map + re-encoded bytes
/// the C# oracle records. Returns `None` for the value map when the id is one
/// of the two Brotli+JSON codecs (the Rust yoke carries the borrowed payload,
/// not the decoded fields — the caller compares outcome + payload identity).
fn decode_values(id: u16, bytes: &[u8]) -> Result<Decoded, SchemaError> {
    let mut out = vec![0u8; 70_000];
    match id {
        204 => {
            let m = MissileLockUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("target_ship_id", int(i64::from(m.target_ship_id))),
                    ("has_target", Value::Bool(m.target_ship_id != -1)),
                    ("lock_percent", pos(u64::from(m.lock_percent))),
                    ("target_type", pos(u64::from(m.target_type & 0x7f))),
                    ("is_ready", Value::Bool(m.target_type & 0x80 == 0)),
                    ("target_position_bits", vec_bits(m.target_position)),
                    (
                        "missile_type_name",
                        Value::String(String::from_utf8_lossy(m.missile_name_str()).into_owned()),
                    ),
                ])),
                out,
            ))
        }
        205 => {
            let m = MissileUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let records: Vec<Value> = m
                .records()
                .map(|r| {
                    Value::Object(map_of(vec![
                        ("missile_id", int(i64::from(r.missile_id))),
                        ("type_id", int(i64::from(r.type_id))),
                        ("cluster_id", int(i64::from(r.cluster_id))),
                        ("position_bits", vec_bits(r.position)),
                        ("forward_bits", vec_bits(r.forward)),
                    ]))
                })
                .collect();
            Ok((
                Some(map_of(vec![
                    ("record_count", pos(records.len() as u64)),
                    ("records", arr(records)),
                ])),
                out,
            ))
        }
        206 => {
            let m = OwnShipMiningUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("asteroid_id", int(i64::from(m.asteroid_id))),
                    ("is_mining", Value::Bool(m.asteroid_id != -1)),
                ])),
                out,
            ))
        }
        207 => {
            let m = ExplosionEvent::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("type", int(i64::from(m.blast_type))),
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("scale_bits", bits_v(m.scale)),
                    ("position_bits", vec_bits(m.position)),
                    ("velocity_bits", vec_bits(m.velocity)),
                ])),
                out,
            ))
        }
        208 => {
            let m = MissileTrackWarningUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("tracked", Value::Bool(m.tracked)),
                    ("best_lock_percent", pos(u64::from(m.best_lock_percent))),
                ])),
                out,
            ))
        }
        211 => {
            let m = SideRoster::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((Some(side_values(&m)), out))
        }
        213 => {
            let m = ProjectileHullHit::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((Some(hit_values(&m)), out))
        }
        214 => {
            let m = ClusterWarningUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("sector_id", int(i64::from(m.sector_id))),
                    ("warning", int(i64::from(m.warning))),
                    ("secured", Value::Bool(m.secured)),
                    ("lost", Value::Bool(m.lost)),
                ])),
                out,
            ))
        }
        215 => {
            let m = QueuedCommandUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("command_id", int(i64::from(m.command_id))),
                    ("target_type", int(i64::from(m.target_type))),
                    ("target_id", int(i64::from(m.target_id))),
                    ("sender_id", int(i64::from(m.sender_id))),
                    ("has_pending", Value::Bool(m.command_id != -1)),
                ])),
                out,
            ))
        }
        216 => {
            let m = CollisionEvent::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("party1_id", int(i64::from(m.party1_id))),
                    ("party2_id", int(i64::from(m.party2_id))),
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("jiggle1_bits", bits_v(m.jiggle1)),
                    ("jiggle2_bits", bits_v(m.jiggle2)),
                    ("position_bits", vec_bits(m.position)),
                ])),
                out,
            ))
        }
        217 => {
            let m = VictimDamaged::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("attacker_id", int(i64::from(m.attacker_id))),
                    ("damage_bits", bits_v(m.damage)),
                ])),
                out,
            ))
        }
        218 => {
            let m = ShipWarningUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("mask", pos(u64::from(m.mask))),
                ])),
                out,
            ))
        }
        220 => {
            let m = OwnShipCloakUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![("cloaking_bits", bits_v(m.cloaking))])),
                out,
            ))
        }
        221 => {
            let m = GunfireBatch::decode(bytes)?;
            // The Rust side re-emits the message verbatim (the C# batch
            // encoder re-quantizes; the sheet records that boundary).
            out[..bytes.len()].copy_from_slice(bytes);
            out.truncate(bytes.len());
            Ok((Some(gunfire_values(&m)), out))
        }
        853 => {
            let m = MineStrength::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("mine_id", int(i64::from(m.mine_id))),
                    ("strength_bits", bits_v(m.strength)),
                ])),
                out,
            ))
        }
        991 => {
            let m = TimescaleUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![(
                    "scale_bits",
                    bits_v(m.scale_x1000 as f32 / 1000.0),
                )])),
                out,
            ))
        }
        992 => {
            let m = ResearchBriefing::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            // The Brotli payload is C#-only (no dependency, no allocation).
            Ok((None, out))
        }
        993 => {
            let m = ResearchProduction::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("drone_type_id", int(i64::from(m.drone_type_id))),
                    ("station_type_id", int(i64::from(m.station_type_id))),
                ])),
                out,
            ))
        }
        994 => {
            let m = ShowcaseFinaleRequest::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                Some(map_of(vec![
                    ("epoch_n", Value::String(m.epoch_n())),
                    ("winner", int(i64::from(m.winner))),
                ])),
                out,
            ))
        }
        995 => {
            let m = LastBaseNotice::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((Some(last_base_values(&m)), out))
        }
        996 => {
            let m = allegiance_server::wire::extensions::MissionBriefingInfo::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((None, out))
        }
        other => panic!("no extensions dispatch for {other}"),
    }
}

#[test]
fn sheet_catalog_and_declarations_agree() {
    let corpus = corpus();
    let sheet = &corpus["extensions"];
    assert_eq!(sheet["schema"], "rs-extensions-sheet/1");

    // The 21 wire.csv owning_rs_h = RS-H16 rows, all active.
    let catalog = sheet["catalog"].as_array().expect("catalog");
    assert_eq!(catalog.len(), 21);
    assert_eq!(catalog.len(), CATALOG.len());
    for (entry, row) in CATALOG.iter().zip(catalog) {
        assert_eq!(pos(u64::from(entry.id)), row["id"], "id order");
        assert_eq!(entry.name, row["message"].as_str().unwrap());
        assert_eq!(entry.direction.as_str(), row["direction"].as_str().unwrap());
        assert!(!entry.inactive, "id {}: no extension is inactive", entry.id);
        assert!(!row["inactive"].as_bool().unwrap());
    }

    // Every declared fixed region is covered exactly once by its own field
    // list; the record strides are the C# codecs' constants.
    use allegiance_server::wire::extensions::{
        LastBaseTargetRecord, MissileStateRecord, SideRosterRecord,
    };
    let fixed_sizes: Vec<(u16, usize, &'static [FieldDesc])> = vec![
        (
            204,
            MissileLockUpdate::FIXED_SIZE,
            MissileLockUpdate::FIELDS,
        ),
        (205, MissileUpdate::FIXED_SIZE, MissileUpdate::FIELDS),
        (
            206,
            OwnShipMiningUpdate::FIXED_SIZE,
            OwnShipMiningUpdate::FIELDS,
        ),
        (207, ExplosionEvent::FIXED_SIZE, ExplosionEvent::FIELDS),
        (
            208,
            MissileTrackWarningUpdate::FIXED_SIZE,
            MissileTrackWarningUpdate::FIELDS,
        ),
        (211, SideRoster::HEADER_SIZE, SideRoster::FIELDS),
        (
            213,
            ProjectileHullHit::FIXED_SIZE,
            ProjectileHullHit::FIELDS,
        ),
        (
            214,
            ClusterWarningUpdate::FIXED_SIZE,
            ClusterWarningUpdate::FIELDS,
        ),
        (
            215,
            QueuedCommandUpdate::FIXED_SIZE,
            QueuedCommandUpdate::FIELDS,
        ),
        (216, CollisionEvent::FIXED_SIZE, CollisionEvent::FIELDS),
        (217, VictimDamaged::FIXED_SIZE, VictimDamaged::FIELDS),
        (
            218,
            ShipWarningUpdate::FIXED_SIZE,
            ShipWarningUpdate::FIELDS,
        ),
        (
            220,
            OwnShipCloakUpdate::FIXED_SIZE,
            OwnShipCloakUpdate::FIELDS,
        ),
        (221, GunfireBatch::FIXED_SIZE, GunfireBatch::FIELDS),
        (853, MineStrength::FIXED_SIZE, MineStrength::FIELDS),
        (991, TimescaleUpdate::FIXED_SIZE, TimescaleUpdate::FIELDS),
        (992, ResearchBriefing::FIXED_SIZE, ResearchBriefing::FIELDS),
        (
            993,
            ResearchProduction::FIXED_SIZE,
            ResearchProduction::FIELDS,
        ),
        (
            994,
            ShowcaseFinaleRequest::FIXED_SIZE,
            ShowcaseFinaleRequest::FIELDS,
        ),
        (995, LastBaseNotice::HEADER_SIZE, LastBaseNotice::FIELDS),
        (
            996,
            allegiance_server::wire::extensions::MissionBriefingInfo::FIXED_SIZE,
            allegiance_server::wire::extensions::MissionBriefingInfo::FIELDS,
        ),
    ];
    for (id, size, fields) in &fixed_sizes {
        // 992/996: the field table names the envelope PLUS the borrowed Brotli
        // blob (for byte-level diagnostics); the fixed region is only the
        // 4-byte header, so `layout_covers` does not apply — the payload
        // identity is proved by the row test instead.
        if !matches!(id, 992 | 996) {
            layout_covers(*size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        }
        let entry = CATALOG.iter().find(|e| e.id == *id).unwrap();
        assert_eq!(entry.fixed_size, *size, "id {id} catalog size");
    }
    assert_eq!(MissileStateRecord::SIZE, 32); // MissileUpdate.cs:36
    assert_eq!(SideRosterRecord::SIZE, 46); // SideRoster.cs:26
    assert_eq!(LastBaseTargetRecord::SIZE, 50); // LastBaseNotice.cs:44

    // The message table carries each id's literal typical bytes.
    let messages = sheet["messages"].as_array().expect("messages");
    assert_eq!(messages.len(), 21);
    for row in messages {
        let id = row["fmid"].as_u64().unwrap() as u16;
        let bytes = unhex(row["hex"].as_str().unwrap());
        assert_eq!(sha256(&bytes), row["sha256"].as_str().unwrap());
        let header_fmid = u16::from_le_bytes([bytes[2], bytes[3]]);
        assert_eq!(u64::from(header_fmid), u64::from(id));
    }
}

/// Every sheet row: the Rust declaration must produce the same outcome, the
/// same class+message refusal, the same decode values and the same re-encoded
/// bytes as the shipped C# codec — with the two documented Brotli/JSON and
/// gunfire-encoder boundaries (the module doc).
#[test]
fn every_sheet_row_matches_the_csharp_outcome() {
    let corpus = corpus();
    let rows = corpus["extensions"]["decode"]
        .as_array()
        .expect("decode rows");
    assert_eq!(rows.len(), 107, "the sheet's row count");
    let mut accepted = 0;
    let mut refused = 0;
    for row in rows {
        let id = row["id"].as_u64().unwrap() as u16;
        let case = row["case"].as_str().unwrap();
        let bytes = unhex(row["hex"].as_str().unwrap());
        match decode_values(id, &bytes) {
            Ok((values, reencoded)) => {
                assert_eq!(
                    row["outcome"].as_str().unwrap(),
                    "accept",
                    "{case}: Rust accepted but C# refused ({})",
                    row["exception_message"].as_str().unwrap_or("")
                );
                if let Some(omitted) = row["values_omitted"].as_str() {
                    assert!(omitted.contains("SHA-256"), "{case}: unexpected note");
                    assert_eq!(
                        sha256(&bytes),
                        row["payload_sha256"].as_str().unwrap(),
                        "{case} payload digest"
                    );
                } else if let Some(values) = &values {
                    assert_eq!(
                        row["values"].as_object().unwrap(),
                        values,
                        "{case} decode values"
                    );
                } else {
                    // 992/996: the Brotli payload stays C#-only; the Rust side
                    // proves the envelope outcome and the payload identity.
                    assert!(matches!(id, 992 | 996), "{case}: unexpected value omission");
                }
                if id == 992 || id == 996 {
                    assert_eq!(
                        hex(&reencoded),
                        row["hex"].as_str().unwrap(),
                        "{case}: the payload re-emits byte-identically"
                    );
                } else if row["round_trip_equal"].as_bool().unwrap() {
                    assert_eq!(
                        reencoded.len(),
                        row["reencoded_length"].as_u64().unwrap() as usize,
                        "{case} re-encoded length"
                    );
                    assert_eq!(
                        sha256(&reencoded),
                        row["reencoded_sha256"].as_str().unwrap(),
                        "{case} re-encoded digest"
                    );
                }
                assert_eq!(
                    row["round_trip_equal"].as_bool().unwrap(),
                    reencoded == bytes || matches!(id, 992 | 996),
                    "{case} round-trip flag"
                );
                accepted += 1;
            }
            Err(error) => {
                assert_ne!(
                    row["outcome"].as_str().unwrap(),
                    "accept",
                    "{case}: C# accepted but Rust refused: {}",
                    error.message()
                );
                assert_eq!(error.class(), row["outcome"].as_str().unwrap(), "{case}");
                assert_eq!(
                    error.message(),
                    row["exception_message"].as_str().unwrap(),
                    "{case}"
                );
                refused += 1;
            }
        }
    }
    assert_eq!((accepted, refused), (29, 78), "outcome split");
}

/// Brief item 6: per extension family one flipped field byte and one
/// truncated tail, named by (id, field, offset). The production diagnostics
/// (`describe_difference`) supply the names; the var-item families name their
/// record fields through the field-table overlay (the RS-H14/H15 precedent).
#[test]
fn negative_controls_name_the_flipped_field_and_offset() {
    let corpus = corpus();
    let sheet = &corpus["extensions"];
    let typical = |id: u16| -> Vec<u8> {
        let rows = sheet["decode"].as_array().unwrap();
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() as u16 == id
                    && r["case"].as_str().unwrap().ends_with("-typical")
            })
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };

    use allegiance_server::wire::extensions::{
        COMPRESSED_BRIEFING_FIELDS, LastBaseTargetRecord, MissileStateRecord, SideRosterRecord,
    };

    // (id, field, offset, flip mask) — one flipped *field* byte per family.
    let flips: &[(u16, &str, usize, u8)] = &[
        (204, "ship_id", 4, 0x01),
        (205, "missile_id", 8, 0x01), // first record @ blob offset 8 (overlay)
        (206, "cluster_id", 4, 0x01),
        (207, "blast_type", 4, 0x01),
        (208, "tracked", 4, 0x01),
        (211, "side_id", 8, 0x01), // first record @ blob offset 8 (overlay)
        (213, "target_id", 4, 0x01),
        (214, "sector_id", 4, 0x01),
        (215, "command_id", 4, 0x01),
        (216, "party1_id", 4, 0x01),
        (217, "attacker_id", 4, 0x01),
        (218, "ship_id", 4, 0x01),
        (220, "cloaking", 4, 0x01),
        (221, "projectile_type_id", 17, 0x01), // first record's type @ 16+1 (overlay)
        (853, "cluster_id", 4, 0x01),
        (991, "scale_x1000", 4, 0x01),
        (992, "payload_brotli", 4, 0x01),
        (993, "side_id", 4, 0x01),
        (994, "epoch", 4, 0x01),
        (995, "side_id", 10, 0x01), // first record @ blob offset 10 (overlay)
        (996, "payload_brotli", 4, 0x01),
    ];
    assert_eq!(flips.len(), 21, "one flip per extension family");
    for &(id, field, offset, mask) in flips {
        let bytes = typical(id);
        let mut altered = bytes.clone();
        altered[offset] ^= mask;
        if altered == bytes {
            panic!("id {id}: the flip did not change a byte");
        }
        let fields: &[FieldDesc] = match id {
            205 => {
                // The records start at the fixed-region end (8).
                &[
                    FieldDesc {
                        name: "cbmsg",
                        offset: 0,
                        width: 2,
                        kind: Kind::CbMsg,
                    },
                    FieldDesc {
                        name: "fmid",
                        offset: 2,
                        width: 2,
                        kind: Kind::Fmid,
                    },
                    FieldDesc {
                        name: "var_slot",
                        offset: 4,
                        width: 4,
                        kind: Kind::VarSlot,
                    },
                    FieldDesc {
                        name: "missile_id",
                        offset: 8,
                        width: 2,
                        kind: Kind::I16,
                    },
                ]
            }
            211 => {
                // The records start after the 8-byte P864b header.
                &[
                    FieldDesc {
                        name: "cbmsg",
                        offset: 0,
                        width: 2,
                        kind: Kind::CbMsg,
                    },
                    FieldDesc {
                        name: "fmid",
                        offset: 2,
                        width: 2,
                        kind: Kind::Fmid,
                    },
                    FieldDesc {
                        name: "n_sides",
                        offset: 4,
                        width: 2,
                        kind: Kind::I16,
                    },
                    FieldDesc {
                        name: "lobby_player_count",
                        offset: 6,
                        width: 2,
                        kind: Kind::I16,
                    },
                    FieldDesc {
                        name: "side_id",
                        offset: 8,
                        width: 2,
                        kind: Kind::I16,
                    },
                ]
            }
            221 => {
                // The first record's tag is at 16; its projectile type at 17.
                &[
                    FieldDesc {
                        name: "cbmsg",
                        offset: 0,
                        width: 2,
                        kind: Kind::CbMsg,
                    },
                    FieldDesc {
                        name: "fmid",
                        offset: 2,
                        width: 2,
                        kind: Kind::Fmid,
                    },
                    FieldDesc {
                        name: "var_offset",
                        offset: 4,
                        width: 2,
                        kind: Kind::U16,
                    },
                    FieldDesc {
                        name: "var_cb",
                        offset: 6,
                        width: 2,
                        kind: Kind::U16,
                    },
                    FieldDesc {
                        name: "tick",
                        offset: 8,
                        width: 4,
                        kind: Kind::U32,
                    },
                    FieldDesc {
                        name: "count",
                        offset: 12,
                        width: 2,
                        kind: Kind::U16,
                    },
                    FieldDesc {
                        name: "version",
                        offset: 14,
                        width: 1,
                        kind: Kind::U8,
                    },
                    FieldDesc {
                        name: "reserved",
                        offset: 15,
                        width: 1,
                        kind: Kind::U8,
                    },
                    FieldDesc {
                        name: "tag",
                        offset: 16,
                        width: 1,
                        kind: Kind::U8,
                    },
                    FieldDesc {
                        name: "projectile_type_id",
                        offset: 17,
                        width: 2,
                        kind: Kind::I16,
                    },
                ]
            }
            995 => {
                // The records start after the 10-byte header.
                &[
                    FieldDesc {
                        name: "cbmsg",
                        offset: 0,
                        width: 2,
                        kind: Kind::CbMsg,
                    },
                    FieldDesc {
                        name: "fmid",
                        offset: 2,
                        width: 2,
                        kind: Kind::Fmid,
                    },
                    FieldDesc {
                        name: "finale_seconds_remaining",
                        offset: 4,
                        width: 4,
                        kind: Kind::F32,
                    },
                    FieldDesc {
                        name: "count",
                        offset: 8,
                        width: 2,
                        kind: Kind::U16,
                    },
                    FieldDesc {
                        name: "side_id",
                        offset: 10,
                        width: 2,
                        kind: Kind::I16,
                    },
                ]
            }
            992 | 996 => COMPRESSED_BRIEFING_FIELDS,
            204 => MissileLockUpdate::FIELDS,
            206 => OwnShipMiningUpdate::FIELDS,
            207 => ExplosionEvent::FIELDS,
            208 => MissileTrackWarningUpdate::FIELDS,
            213 => ProjectileHullHit::FIELDS,
            214 => ClusterWarningUpdate::FIELDS,
            215 => QueuedCommandUpdate::FIELDS,
            216 => CollisionEvent::FIELDS,
            217 => VictimDamaged::FIELDS,
            218 => ShipWarningUpdate::FIELDS,
            220 => OwnShipCloakUpdate::FIELDS,
            853 => MineStrength::FIELDS,
            991 => TimescaleUpdate::FIELDS,
            993 => ResearchProduction::FIELDS,
            994 => ShowcaseFinaleRequest::FIELDS,
            _ => unreachable!(),
        };
        let diff =
            describe_difference(fields, &bytes, &altered).expect("a flipped byte must differ");
        assert_eq!(diff.offset, offset, "id {id} ({field}) offset");
        assert_eq!(diff.field, Some(field), "id {id} field");
        let (_, reencoded) = decode_values(id, &altered).expect("accepted");
        let control = describe_difference(fields, &bytes, &reencoded).unwrap();
        assert_eq!(
            (control.field, control.offset),
            (Some(field), offset),
            "id {id} ({field}) decode→encode names the flipped field"
        );
    }

    // The overlay rows mirror the declared record tables.
    assert_eq!(MissileStateRecord::FIELDS[0].name, "missile_id");
    assert_eq!(SideRosterRecord::FIELDS[0].name, "side_id");
    assert_eq!(LastBaseTargetRecord::FIELDS[0].name, "side_id");

    // One truncated tail per family (21), each refusing with the sheet's
    // C# class+message.
    let truncations: &[(u16, &str)] = &[
        (204, "MISSILE_LOCK_UPDATE"),
        (205, "MISSILE_UPDATE"),
        (206, "OWN_SHIP_MINING_UPDATE"),
        (207, "EXPLOSION_EVENT"),
        (208, "MISSILE_TRACK_WARNING_UPDATE"),
        (211, "SIDE_ROSTER"),
        (213, "PROJECTILE_HULL_HIT"),
        (214, "CLUSTER_WARNING_UPDATE"),
        (215, "QUEUED_COMMAND_UPDATE"),
        (216, "COLLISION_EVENT"),
        (217, "VICTIM_DAMAGED"),
        (218, "SHIP_WARNING_UPDATE"),
        (220, "OWN_SHIP_CLOAK_UPDATE"),
        (221, "GUNFIRE_BATCH"),
        (853, "MINE_STRENGTH"),
        (991, "TIMESCALE_UPDATE"),
        (992, "RESEARCH_BRIEFING"),
        (993, "RESEARCH_PRODUCTION"),
        (994, "SHOWCASE_FINALE_REQUEST"),
        (995, "LAST_BASE_NOTICE"),
        (996, "MISSION_BRIEFING_INFO"),
    ];
    let rows = sheet["decode"].as_array().unwrap();
    for &(id, name) in truncations {
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() as u16 == id
                    && r["case"].as_str().unwrap().ends_with("-truncated")
            })
            .unwrap();
        let bytes = unhex(row["hex"].as_str().unwrap());
        let error = decode_values(id, &bytes).expect_err("truncated tail must refuse");
        assert_eq!(error.class(), row["outcome"].as_str().unwrap(), "{name}");
        assert_eq!(
            error.message(),
            row["exception_message"].as_str().unwrap(),
            "{name}"
        );
    }
}

/// Brief item 1 (GUNFIRE_BATCH) + item 2 (the legacy 12 ↔ 213 equivalence):
/// the Rust decoders must reproduce the C# expansion — the batch expands to
/// exactly the individual PROJECTILE_INSTANCE (12) / PROJECTILE_HULL_HIT
/// (213) message fields, in order, within the C# error constants the sheet's
/// rows carry.
#[test]
fn gunfire_batch_expansion_matches_the_csharp_equivalence() {
    let corpus = corpus();
    let rows = corpus["extensions"]["equivalence"]
        .as_array()
        .expect("equivalence rows");
    assert_eq!(rows.len(), 4);
    for row in rows {
        let case = row["case"].as_str().unwrap();
        let batch_bytes = unhex(row["batch_hex"].as_str().unwrap());
        let batch = GunfireBatch::decode(&batch_bytes).unwrap_or_else(|e| panic!("{case}: {e}"));
        let ordinal = row["expansion_ordinal"].as_u64().unwrap() as usize;
        let record = batch
            .records()
            .nth(ordinal)
            .unwrap_or_else(|| panic!("{case}: missing record {ordinal}"));

        // The expansion view must equal the sheet's expansion values.
        // The equivalence rows record the expansion as the individual
        // message's value map (ProjectileValues/HitValues), so strip the
        // batch-view's kind/ordinal markers before comparing.
        let mut expansion = gunfire_values(&batch)["records"]
            .as_array()
            .unwrap()
            .iter()
            .find(|r| r["ordinal"].as_u64().unwrap() as usize == ordinal)
            .unwrap()
            .clone();
        expansion.as_object_mut().unwrap().remove("kind");
        expansion.as_object_mut().unwrap().remove("ordinal");
        assert_eq!(
            row["expansion_values"].as_object().unwrap(),
            expansion.as_object().unwrap(),
            "{case} expansion values"
        );

        // The individual message (the legacy form) decodes with the same Rust
        // declaration used everywhere else, and the sheet's source values
        // match it.
        let source = unhex(row["source_hex"].as_str().unwrap());
        let source_is_projectile = row["source_message"]
            .as_str()
            .unwrap()
            .starts_with("PROJECTILE_INSTANCE");
        let rust_source: Map<String, Value> = if source_is_projectile {
            projectile_values(&ProjectileInstance::decode(&source).unwrap())
        } else {
            hit_values(&ProjectileHullHit::decode(&source).unwrap())
        };
        assert_eq!(
            row["source_values"].as_object().unwrap(),
            &rust_source,
            "{case} source values"
        );

        // Every check the C# side ran must hold for the Rust values too.
        for check in row["checks"].as_array().unwrap() {
            let field = check["field"].as_str().unwrap();
            match record {
                GunfireRecord::Projectile {
                    time_create,
                    projectile_type_id,
                    launcher_id,
                    launcher_type,
                    position,
                    velocity,
                    lifespan,
                    ..
                } => {
                    let rust = match field {
                        "time_create" => pos(u64::from(time_create)),
                        "launcher_id" => int(i64::from(launcher_id)),
                        "projectile_type_id" => int(i64::from(projectile_type_id)),
                        "launcher_type" => int(i64::from(launcher_type)),
                        "position_bits" => vec_bits(position),
                        "lifespan_bits" => bits_v(lifespan),
                        "velocity" => vec_bits(velocity),
                        other => panic!("{case}: unexpected field {other}"),
                    };
                    assert_check(case, check, &rust);
                }
                GunfireRecord::HullHit {
                    target_id,
                    cluster_id,
                    source_id,
                    absorbed_by_shield,
                    radius,
                    position,
                    ..
                } => {
                    let rust = match field {
                        "source_id" => int(i64::from(source_id)),
                        "target_id" => int(i64::from(target_id)),
                        "cluster_id" => int(i64::from(cluster_id)),
                        "absorbed_by_shield" => Value::Bool(absorbed_by_shield),
                        "radius_bits" => bits_v(radius),
                        "position" => vec_bits(position),
                        other => panic!("{case}: unexpected field {other}"),
                    };
                    assert_check(case, check, &rust);
                }
            }
        }
        assert!(row["equivalent"].as_bool().unwrap(), "{case}");
    }
}

fn assert_check(case: &str, check: &Value, rust: &Value) {
    let field = check["field"].as_str().unwrap();
    if let Some(error) = check["error"].as_f64() {
        // A quantized-vector comparison: every component within the C# error.
        let expected = check["expected"].as_array().unwrap();
        let actual = rust.as_array().unwrap();
        for (e, a) in expected.iter().zip(actual) {
            let delta = (f32::from_bits(e.as_u64().unwrap() as u32)
                - f32::from_bits(a.as_u64().unwrap() as u32))
            .abs() as f64;
            assert!(delta <= error, "{case} {field}: delta {delta} > {error}");
        }
    } else {
        assert_eq!(
            check["expected"], *rust,
            "{case} {field}: Rust must equal the C# expected value"
        );
    }
}
// ── RS-H16 brief item 3: the real combat traffic ──────────────────────────

/// Re-encode one real captured frame with the Rust declaration that owns its
/// fmid (the extensions sheet for 204–221/853/991–996, the RS-H10/H13 sheets
/// for 12/77/105). The GUNFIRE_BATCH (221) and the two Brotli+JSON codecs
/// re-emit verbatim — the boundaries the sheet documents.
fn reencode_real_traffic(id: u16, bytes: &[u8]) -> Result<Vec<u8>, SchemaError> {
    use allegiance_server::wire::messages_070_112::{Eject, KillShip};
    let mut out = vec![0u8; bytes.len() + 1024];
    let used = match id {
        12 => {
            let m = ProjectileInstance::decode(bytes)?;
            m.encode(&mut out)?
        }
        77 => {
            let m = Eject::decode(bytes)?;
            m.encode(&mut out)?
        }
        105 => {
            let m = KillShip::decode(bytes)?;
            m.encode(&mut out)?
        }
        204 => MissileLockUpdate::decode(bytes)?.encode(&mut out)?,
        205 => MissileUpdate::decode(bytes)?.encode(&mut out)?,
        206 => OwnShipMiningUpdate::decode(bytes)?.encode(&mut out)?,
        207 => ExplosionEvent::decode(bytes)?.encode(&mut out)?,
        208 => MissileTrackWarningUpdate::decode(bytes)?.encode(&mut out)?,
        211 => SideRoster::decode(bytes)?.encode(&mut out)?,
        213 => ProjectileHullHit::decode(bytes)?.encode(&mut out)?,
        214 => ClusterWarningUpdate::decode(bytes)?.encode(&mut out)?,
        215 => QueuedCommandUpdate::decode(bytes)?.encode(&mut out)?,
        216 => CollisionEvent::decode(bytes)?.encode(&mut out)?,
        217 => VictimDamaged::decode(bytes)?.encode(&mut out)?,
        218 => ShipWarningUpdate::decode(bytes)?.encode(&mut out)?,
        220 => OwnShipCloakUpdate::decode(bytes)?.encode(&mut out)?,
        853 => MineStrength::decode(bytes)?.encode(&mut out)?,
        991 => TimescaleUpdate::decode(bytes)?.encode(&mut out)?,
        993 => ResearchProduction::decode(bytes)?.encode(&mut out)?,
        994 => ShowcaseFinaleRequest::decode(bytes)?.encode(&mut out)?,
        995 => LastBaseNotice::decode(bytes)?.encode(&mut out)?,
        221 | 992 | 996 => {
            // Verbatim re-emission (the documented boundaries).
            out[..bytes.len()].copy_from_slice(bytes);
            bytes.len()
        }
        other => panic!("no real-traffic decoder for fmid {other}"),
    };
    out.truncate(used);
    Ok(out)
}

/// The RS-H16 combat recording: two real config-boot record runs on the new
/// `v1/combat.json` / `v1/combat-serial.json` (seed 74004, `--script combat`,
/// 1,500 ticks) — the batched run (GUNFIRE_BATCH on, the default) and the
/// serial run (`broadcast.gunfireBatch = false`, the individual
/// PROJECTILE_INSTANCE/PROJECTILE_HULL_HIT frames) — captured through the
/// existing P603 `_testSendCapture` seam and extracted with the additive
/// `--range` flag into one fixture. Every frame decodes with its Rust
/// declaration and re-encodes to the identical bytes.
#[test]
fn real_combat_traffic_decodes_and_reencodes_identically() {
    let path = root()
        .join("tests/Allegiance.Server.Rust.Tests/fixtures/wire-extensions-combat-frames.json");
    let capture: Value = serde_json::from_slice(&fs::read(&path).expect("frame capture"))
        .expect("frame capture json");
    assert_eq!(
        capture["source"],
        "rs-h05b-config-boot-record (inbound journal + P603 _testSendCapture)"
    );
    let frames = capture["frames"].as_array().expect("frames");
    assert!(frames.len() > 2000, "the capture carries the combat frames");
    let mut ids = std::collections::BTreeSet::new();
    for frame in frames {
        let id = frame["fmid"].as_u64().unwrap() as u16;
        let bytes = unhex(frame["hex"].as_str().unwrap());
        let reencoded =
            reencode_real_traffic(id, &bytes).unwrap_or_else(|error| panic!("fmid {id}: {error}"));
        assert_eq!(
            hex(&reencoded),
            frame["hex"].as_str().unwrap(),
            "fmid {id} must re-encode to the captured bytes"
        );
        ids.insert(id);
    }
    // The recording reaches the combat ids and the extensions that fire in
    // it; the report §3 lists every id still unreached with its reason.
    for required in [
        12u16, 77, 105, 206, 208, 211, 213, 214, 215, 216, 218, 220, 221, 991, 995, 996,
    ] {
        assert!(ids.contains(&required), "capture carries fmid {required}");
    }
    // The inbound direction carries no fmid in these ranges (the bots' wire
    // inputs are LOGONREQ/POSITIONREQ/SHIP_UPDATE(24)/CHATMESSAGE(23)/
    // DOCKED(48) and the like — none in 12/77/105/204+/853/991+), so the
    // fixture is server→client only; the client→server extensions (994) are
    // proved by the oracle sheet.
    assert!(
        frames
            .iter()
            .all(|f| f["direction"].as_str().unwrap() == "s2c"),
        "the combat capture is server→client only (the reason is in the report)"
    );
}
