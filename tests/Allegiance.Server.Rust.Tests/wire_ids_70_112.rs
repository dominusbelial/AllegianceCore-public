//! RS-H13: wire ids 70–112 against the independent C# oracle sheet in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids70_112`).
//!
//! The sheet is produced by the shipped C# codecs (`tools/rs-oracle/schema/`),
//! never by this code. For every id the sheet carries the typical literal
//! bytes, the decode values, the SHA-256 of the re-encoded message, and the
//! exact refusal class+message of the truncated, wrong-`fmid`, wrong-`cbmsg`,
//! shifted-var and odd-stride rows; this test dispatches every row through the
//! Rust declaration and requires the same outcome, the same values and the
//! same re-encoded bytes.
//!
//! The real-traffic replay (`fixtures/wire-70-112-server-frames.json`) is a
//! real both-direction capture from a running C# server: the RS-H05b
//! config-boot recorder (`tools/rs-oracle/runner record --script rotation
//! --capture-s2c`, journal switch `ALLEGIANCE_INBOUND_JOURNAL`) — inbound
//! client frames from the tape, outbound server frames through the existing
//! P603 `_testSendCapture` seam.

use allegiance_server::wire::messages::{SideAttributeChange, SingleShipUpdate};
use allegiance_server::wire::messages_001_035::CatalogEntry;
use allegiance_server::wire::messages_070_112::{
    ActiveTurretUpdate, AsteroidDestroyed, AutoDonate, BoardShip, CATALOG, ChatBuoy, CreateChaff,
    Eject, EndSpoofing, FireExpendable, FireExpendableRequest, FireMissile, IcqChatAck,
    InactiveTurretUpdate, JoinedMission, KillShip, LeaveShip, LoadoutChange, MineDestroyed,
    MissileDestroyed, MissileLaunchData, MissileSpoofed, OrderChange, ProbeDestroyed, ProbesUpdate,
    SetWingId, ShipStatus, SideTechChange, Suicide, TeleportAck, TreasureSets, ViewClusterRequest,
};
use allegiance_server::wire::schema::{
    FieldDesc, Kind, SchemaError, describe_difference, field_name_at, layout_covers,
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

// Test-only SHA-256 (FIPS 180-4), used for the slim (maximum-payload) rows.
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

fn bits_v(f: f32) -> Value {
    pos(u64::from(f.to_bits()))
}

fn bits3(values: &[f32; 3]) -> Value {
    arr(values.iter().map(|v| bits_v(*v)).collect())
}

fn chomp_zeros(bytes: &[u8]) -> &[u8] {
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

/// Decode one row's bytes and produce the same value map + re-encoded bytes
/// the C# oracle records. Every refusal is the [`SchemaError`] the Rust
/// declaration raises, compared to the C# class+message by the caller.
fn decode_values(id: u16, bytes: &[u8]) -> Result<(Map<String, Value>, Vec<u8>), SchemaError> {
    let mut out = vec![0u8; 70_000];
    match id {
        70 => {
            let m = FireMissile::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let entries = m
                .entries()
                .map(|e| {
                    arr(vec![
                        bits_v(e.position[0]),
                        bits_v(e.position[1]),
                        bits_v(e.position[2]),
                        bits_v(e.forward[0]),
                        bits_v(e.forward[1]),
                        bits_v(e.forward[2]),
                        bits_v(e.velocity[0]),
                        bits_v(e.velocity[1]),
                        bits_v(e.velocity[2]),
                        int(i64::from(e.missile_id)),
                    ])
                })
                .collect();
            Ok((
                map_of(vec![
                    ("lock_bits", bits_v(m.body.lock)),
                    ("time_fired", pos(u64::from(m.body.time_fired))),
                    ("missile_type_id", int(i64::from(m.body.missile_type_id))),
                    ("launcher_id", int(i64::from(m.body.launcher_id))),
                    ("cluster_id", int(i64::from(m.body.cluster_id))),
                    ("target_type", int(i64::from(m.body.target_type))),
                    ("target_id", int(i64::from(m.body.target_id))),
                    ("b_dud", Value::Bool(m.body.b_dud)),
                    ("entries", arr(entries)),
                ]),
                out,
            ))
        }
        75 => {
            let m = SideTechChange::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("mask_hex", hex_v(&m.ttbm_developments)),
                ]),
                out,
            ))
        }
        76 => {
            let m = SideAttributeChange::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    (
                        "gas_bits",
                        arr(m.gas_attributes.iter().map(|v| bits_v(*v)).collect()),
                    ),
                ]),
                out,
            ))
        }
        77 => {
            let m = Eject::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.body.ship_id))),
                    ("position_bits", bits3(&m.body.position)),
                    ("velocity_bits", bits3(&m.body.velocity)),
                    ("forward_bits", bits3(&m.body.forward)),
                    ("cookie", pos(u64::from(m.body.cookie))),
                ]),
                out,
            ))
        }
        78 => {
            let m = SingleShipUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ot_target", int(i64::from(m.ot_target))),
                    ("oid_target", int(i64::from(m.oid_target))),
                    ("ship_hex", hex_v(&out[8..55])),
                    ("is_ripcording", Value::Bool(m.is_ripcording)),
                ]),
                out,
            ))
        }
        80 => {
            let m = Suicide::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((Map::new(), out))
        }
        82 => {
            let m = FireExpendableRequest::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("et", int(i64::from(m.et())))]), out))
        }
        83 => {
            let m = MissileDestroyed::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("position_bits", bits3(&m.position)),
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("missile_id", int(i64::from(m.missile_id))),
                ]),
                out,
            ))
        }
        84 => {
            let m = MineDestroyed::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("mine_id", int(i64::from(m.mine_id))),
                ]),
                out,
            ))
        }
        85 => {
            let m = ProbeDestroyed::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("probe_id", int(i64::from(m.probe_id))),
                ]),
                out,
            ))
        }
        86 => {
            let m = AsteroidDestroyed::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("asteroid_id", int(i64::from(m.asteroid_id))),
                    ("explode_f", Value::Bool(m.explode_f)),
                ]),
                out,
            ))
        }
        87 => {
            let m = FireExpendable::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("launcher_id", int(i64::from(m.launcher_id()))),
                    ("equipment_type", int(i64::from(m.equipment_type()))),
                ]),
                out,
            ))
        }
        89 => {
            let m = TreasureSets::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let sets = m
                .sets()
                .map(|s| {
                    arr(vec![
                        hex_v(chomp_zeros(&s.name)),
                        int(i64::from(s.treasure_set_id)),
                        int(i64::from(s.count)),
                        Value::Bool(s.b_zone_only),
                    ])
                })
                .collect();
            Ok((
                map_of(vec![
                    ("c_treasure_sets", int(i64::from(m.body.c_treasure_sets))),
                    ("sets", arr(sets)),
                ]),
                out,
            ))
        }
        90 => {
            let m = ShipStatus::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("hull_id", int(i64::from(m.hull_id))),
                    ("sector_id", int(i64::from(m.sector_id))),
                    ("station_id", int(i64::from(m.station_id))),
                    ("parent_id", int(i64::from(m.parent_id))),
                    ("state", pos(u64::from(m.state()))),
                    ("unknown", Value::Bool(m.unknown())),
                    ("detected", Value::Bool(m.detected())),
                    ("state_time", pos(u64::from(m.state_time))),
                ]),
                out,
            ))
        }
        92 => {
            let m = ProbesUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let entries = m
                .entries()
                .map(|e| {
                    arr(vec![
                        int(i64::from(e.probe_id)),
                        pos(u64::from(e.bp_fraction)),
                    ])
                })
                .collect();
            Ok((map_of(vec![("entries", arr(entries))]), out))
        }
        93 => {
            let m = OrderChange::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("object_id", int(i64::from(m.object_id))),
                    ("object_type", int(i64::from(m.object_type))),
                    ("command_id", int(i64::from(m.command_id))),
                    ("command", int(i64::from(m.command))),
                ]),
                out,
            ))
        }
        94 => {
            let m = LeaveShip::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("sid_child", int(i64::from(m.sid_child)))]),
                out,
            ))
        }
        95 => {
            let m = JoinedMission::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.body.ship_id))),
                    ("dtime_bits", bits_v(m.body.dtime)),
                    ("cookie", pos(u64::from(m.body.cookie))),
                    ("dw_cookie", pos(u64::from(m.body.dw_cookie))),
                ]),
                out,
            ))
        }
        96 => {
            let m = LoadoutChange::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let parts = m
                .parts()
                .map(|p| {
                    arr(vec![
                        int(i64::from(p.part_id)),
                        int(i64::from(p.amount)),
                        pos(u64::from(p.mount_id)),
                        pos(u64::from(p.fraction_mounted)),
                    ])
                })
                .collect();
            let passengers = m
                .passengers()
                .map(|p| arr(vec![int(i64::from(p.ship_id)), pos(u64::from(p.turret_id))]))
                .collect();
            Ok((
                map_of(vec![
                    ("sid_ship", int(i64::from(m.body.sid_ship))),
                    ("hull_id", int(i64::from(m.hull_id()))),
                    ("parts", arr(parts)),
                    ("passengers", arr(passengers)),
                ]),
                out,
            ))
        }
        99 => {
            let m = ActiveTurretUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("time_update", pos(u64::from(m.time_update))),
                    ("atu_hex", hex_v(&out[8..24])),
                ]),
                out,
            ))
        }
        100 => {
            let m = InactiveTurretUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((Map::new(), out))
        }
        102 => {
            let m = TeleportAck::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("station_id", int(i64::from(m.station_id))),
                    ("b_new_hull", Value::Bool(m.b_new_hull)),
                ]),
                out,
            ))
        }
        103 => {
            let m = BoardShip::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("sid_parent", int(i64::from(m.sid_parent)))]),
                out,
            ))
        }
        104 => {
            let m = ViewClusterRequest::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("ot_target", int(i64::from(m.ot_target))),
                    ("oid_target", int(i64::from(m.oid_target))),
                ]),
                out,
            ))
        }
        105 => {
            let m = KillShip::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("type_credit", int(i64::from(m.type_credit))),
                    ("id_credit", int(i64::from(m.id_credit))),
                    ("side_id_killer", int(i64::from(m.side_id_killer))),
                    ("b_kill_credit", Value::Bool(m.b_kill_credit)),
                    ("b_death_credit", Value::Bool(m.b_death_credit)),
                ]),
                out,
            ))
        }
        106 => {
            let m = SetWingId::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("wing_id", int(i64::from(m.wing_id))),
                    ("b_commanded", Value::Bool(m.b_commanded)),
                ]),
                out,
            ))
        }
        108 => {
            let m = ChatBuoy::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let message = m.message().unwrap_or_default();
            let db = m.buoy_position_bits();
            Ok((
                map_of(vec![
                    ("message_hex", hex_v(message)),
                    ("message_absent", Value::Bool(m.message_absent())),
                    (
                        "cd",
                        arr(vec![
                            int(i64::from(m.sid_sender())),
                            int(i64::from(m.chat_target())),
                            int(i64::from(m.oid_recipient())),
                            int(i64::from(m.voice_over())),
                            int(i64::from(m.command_id())),
                            Value::Bool(m.b_object_model()),
                        ]),
                    ),
                    (
                        "db",
                        arr(vec![
                            pos(u64::from(db[0])),
                            pos(u64::from(db[1])),
                            pos(u64::from(db[2])),
                            int(i64::from(m.buoy_cluster_id())),
                            pos(u64::from(m.buoy_type())),
                            int(i64::from(m.buoy_id())),
                            Value::Bool(m.buoy_visible()),
                        ]),
                    ),
                ]),
                out,
            ))
        }
        109 => {
            let m = CreateChaff::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("p0_bits", bits3(&m.p0)),
                    ("v0_bits", bits3(&m.v0)),
                    ("time0", pos(u64::from(m.time0))),
                    ("etid", int(i64::from(m.etid))),
                ]),
                out,
            ))
        }
        110 => {
            let m = MissileSpoofed::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("missile_id", int(i64::from(m.missile_id)))]),
                out,
            ))
        }
        111 => {
            let m = EndSpoofing::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((Map::new(), out))
        }
        112 => {
            let m = AutoDonate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("sid_donate_to", int(i64::from(m.sid_donate_to()))),
                    ("amount", int(i64::from(m.amount()))),
                ]),
                out,
            ))
        }
        other => panic!("no ids70_112 dispatch for {other}"),
    }
}

fn direction(entry: &CatalogEntry) -> &'static str {
    entry.direction.as_str()
}

#[test]
fn sheet_catalog_and_declarations_agree() {
    let corpus = corpus();
    let sheet = &corpus["ids70_112"];
    assert_eq!(sheet["schema"], "rs-ids70-112-sheet/1");

    // 32 ids: 31 with a C# codec and ICQ_CHAT_ACK (107) shape-only/inactive.
    let catalog = sheet["catalog"].as_array().expect("catalog");
    assert_eq!(catalog.len(), 32);
    assert_eq!(catalog.len(), CATALOG.len());
    let mut inactive = 0;
    for (entry, row) in CATALOG.iter().zip(catalog) {
        assert_eq!(pos(u64::from(entry.id)), row["id"], "id order");
        assert_eq!(entry.name, row["message"].as_str().unwrap());
        assert_eq!(direction(entry), row["direction"].as_str().unwrap());
        assert_eq!(entry.inactive, row["inactive"].as_bool().unwrap());
        if entry.inactive {
            inactive += 1;
        }
    }
    assert_eq!(inactive, 1, "107 ICQ_CHAT_ACK is the only inactive row");
    assert_eq!(
        CATALOG.iter().map(|e| e.id).collect::<Vec<_>>(),
        vec![
            70, 75, 76, 77, 78, 80, 82, 83, 84, 85, 86, 87, 89, 90, 92, 93, 94, 95, 96, 99, 100,
            102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112
        ]
    );

    // Every declared fixed region is covered exactly once by its own field list.
    let fixed_sizes: Vec<(u16, usize, &'static [FieldDesc])> = vec![
        (70, FireMissile::FIXED_SIZE, FireMissile::FIELDS),
        (75, SideTechChange::FIXED_SIZE, SideTechChange::FIELDS),
        (
            76,
            SideAttributeChange::FIXED_SIZE,
            SideAttributeChange::FIELDS,
        ),
        (77, Eject::FIXED_SIZE, Eject::FIELDS),
        (78, SingleShipUpdate::FIXED_SIZE, SingleShipUpdate::FIELDS),
        (80, Suicide::FIXED_SIZE, Suicide::FIELDS),
        (
            82,
            FireExpendableRequest::FIXED_SIZE,
            FireExpendableRequest::FIELDS,
        ),
        (83, MissileDestroyed::FIXED_SIZE, MissileDestroyed::FIELDS),
        (84, MineDestroyed::FIXED_SIZE, MineDestroyed::FIELDS),
        (85, ProbeDestroyed::FIXED_SIZE, ProbeDestroyed::FIELDS),
        (86, AsteroidDestroyed::FIXED_SIZE, AsteroidDestroyed::FIELDS),
        (87, FireExpendable::FIXED_SIZE, FireExpendable::FIELDS),
        (89, TreasureSets::FIXED_SIZE, TreasureSets::FIELDS),
        (90, ShipStatus::FIXED_SIZE, ShipStatus::FIELDS),
        (92, ProbesUpdate::FIXED_SIZE, ProbesUpdate::FIELDS),
        (93, OrderChange::FIXED_SIZE, OrderChange::FIELDS),
        (94, LeaveShip::FIXED_SIZE, LeaveShip::FIELDS),
        (95, JoinedMission::FIXED_SIZE, JoinedMission::FIELDS),
        (96, LoadoutChange::FIXED_SIZE, LoadoutChange::FIELDS),
        (
            99,
            ActiveTurretUpdate::FIXED_SIZE,
            ActiveTurretUpdate::FIELDS,
        ),
        (
            100,
            InactiveTurretUpdate::FIXED_SIZE,
            InactiveTurretUpdate::FIELDS,
        ),
        (102, TeleportAck::FIXED_SIZE, TeleportAck::FIELDS),
        (103, BoardShip::FIXED_SIZE, BoardShip::FIELDS),
        (
            104,
            ViewClusterRequest::FIXED_SIZE,
            ViewClusterRequest::FIELDS,
        ),
        (105, KillShip::FIXED_SIZE, KillShip::FIELDS),
        (106, SetWingId::FIXED_SIZE, SetWingId::FIELDS),
        (107, IcqChatAck::FIXED_SIZE, IcqChatAck::FIELDS),
        (108, ChatBuoy::FIXED_SIZE, ChatBuoy::FIELDS),
        (109, CreateChaff::FIXED_SIZE, CreateChaff::FIELDS),
        (110, MissileSpoofed::FIXED_SIZE, MissileSpoofed::FIELDS),
        (111, EndSpoofing::FIXED_SIZE, EndSpoofing::FIELDS),
        (112, AutoDonate::FIXED_SIZE, AutoDonate::FIELDS),
    ];
    for (id, size, fields) in &fixed_sizes {
        layout_covers(*size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        let entry = CATALOG.iter().find(|e| e.id == *id).unwrap();
        assert_eq!(entry.fixed_size, *size, "id {id} catalog size");
    }

    // The sheet's message table carries each coded id's declared fixed size and
    // literal bytes; ICQ_CHAT_ACK (no codec) is a shape-only row.
    let messages = sheet["messages"].as_array().expect("messages");
    assert_eq!(messages.len(), 31);
    for row in messages {
        let id = row["id"].as_u64().unwrap() as u16;
        let expected = fixed_sizes
            .iter()
            .find(|(fixed, _, _)| *fixed == id)
            .unwrap();
        assert_eq!(row["fixedSize"].as_u64().unwrap() as usize, expected.1);
        let bytes = unhex(row["hex"].as_str().unwrap());
        assert_eq!(sha256(&bytes), row["sha256"].as_str().unwrap());
        let header_fmid = u16::from_le_bytes([bytes[2], bytes[3]]);
        assert_eq!(u64::from(header_fmid), u64::from(id));
    }
    let shape = sheet["shape"].as_array().expect("shape");
    assert_eq!(shape.len(), 1);
    assert_eq!(shape[0]["id"].as_u64().unwrap(), 107);
    assert_eq!(shape[0]["fixedSize"].as_u64().unwrap(), 12);
    assert!(shape[0]["codec"].is_null());

    // The record strides the C# side divides by.
    assert_eq!(MissileLaunchData::SIZE, 40);
    assert_eq!(TreasureSets::ENTRY_SIZE, 32);
    assert_eq!(ProbesUpdate::ENTRY_SIZE, 3);
    assert_eq!(LoadoutChange::PART_SIZE, 6);
    assert_eq!(LoadoutChange::PASSENGER_SIZE, 4);

    // Both byte forms of the 47-byte `ServerSingleShipUpdate`: the same record
    // is packed inside SET_CLUSTER (7, RS-H10's sheet) and inside
    // SINGLE_SHIP_UPDATE (78, this sheet). Take the record bytes out of the
    // SET_CLUSTER row and pack them into a SINGLE_SHIP_UPDATE frame: the
    // declaration must decode and re-encode that exact 47-byte region.
    let set_cluster_row = corpus["ids1_35"]["decode"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["case"].as_str().unwrap() == "07-set-cluster-typical")
        .expect("SET_CLUSTER typical row");
    let set_cluster = unhex(set_cluster_row["hex"].as_str().unwrap());
    assert_eq!(set_cluster.len(), 54);
    let record = &set_cluster[6..53];
    let mut frame = vec![0u8; SingleShipUpdate::FIXED_SIZE];
    frame[0..2].copy_from_slice(&(SingleShipUpdate::FIXED_SIZE as u16).to_le_bytes());
    frame[2..4].copy_from_slice(&SingleShipUpdate::FMID.to_le_bytes());
    frame[8..55].copy_from_slice(record);
    let packed = SingleShipUpdate::decode(&frame).expect("the packed record decodes in 78");
    let mut out = vec![0u8; 128];
    let n = packed.encode(&mut out).unwrap();
    assert_eq!(n, SingleShipUpdate::FIXED_SIZE);
    assert_eq!(
        &out[8..55],
        record,
        "78's 47-byte record equals SET_CLUSTER's"
    );
}

#[test]
fn every_sheet_row_matches_the_csharp_outcome() {
    let corpus = corpus();
    let rows = corpus["ids70_112"]["decode"]
        .as_array()
        .expect("decode rows");
    assert!(rows.len() >= 140, "sheet rows: {}", rows.len());
    let mut accepts = 0;
    for row in rows {
        let case = row["case"].as_str().unwrap();
        let id = row["id"].as_u64().unwrap() as u16;
        let bytes = unhex(row["hex"].as_str().unwrap());
        assert_eq!(
            bytes.len(),
            row["length"].as_u64().unwrap() as usize,
            "{case}"
        );
        let expected_class = row["outcome"].as_str().unwrap();
        match decode_values(id, &bytes) {
            Ok((values, reencoded)) => {
                assert_eq!(
                    expected_class, "accept",
                    "{case}: Rust accepted, C# refused"
                );
                accepts += 1;
                if row.get("values_omitted").is_none()
                    && let Some(expected) = row["values"].as_object()
                {
                    assert_eq!(&values, expected, "{case}: decode values");
                }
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
                if let Some(payload) = row["payload_sha256"].as_str() {
                    assert_eq!(sha256(&bytes), payload, "{case}: payload receipt");
                }
            }
            Err(error) => {
                assert_eq!(error.class(), expected_class, "{case}: refusal class");
                assert_eq!(
                    error.message(),
                    row["exception_message"].as_str().unwrap(),
                    "{case}: refusal message"
                );
            }
        }
    }
    assert!(accepts >= 43, "accept rows: {accepts}");
}

/// Brief item 4: per message family one flipped field byte and one truncated
/// tail, each named by ID, field and byte offset. The production diagnostics
/// (`field_name_at` / `describe_difference`) supply the names; the two flips
/// inside var blobs (TREASURE_SETS, LOADOUT_CHANGE) extend the message's
/// declared slots with the record fields laid over the blob's address.
#[test]
fn negative_controls_name_the_flipped_field_and_offset() {
    let corpus = corpus();
    let sheet = &corpus["ids70_112"];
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

    let header = |name: &'static str, offset: u16, width: u16, kind: Kind| FieldDesc {
        name,
        offset,
        width,
        kind,
    };
    // TREASURE_SETS: the record at the blob address (10), fields at +25/+27.
    let treasure_fields = [
        header("cbmsg", 0, 2, Kind::CbMsg),
        header("fmid", 2, 2, Kind::Fmid),
        header("sets", 4, 4, Kind::VarSlot),
        header("c_treasure_sets", 8, 2, Kind::I16),
        header("name", 10, 25, Kind::Bytes),
        header("treasure_set_id", 35, 2, Kind::I16),
    ];
    // LOADOUT_CHANGE: the loadout blob at 14 holds hullID (2) then the parts.
    let loadout_fields = [
        header("cbmsg", 0, 2, Kind::CbMsg),
        header("fmid", 2, 2, Kind::Fmid),
        header("loadout", 4, 4, Kind::VarSlot),
        header("passengers", 8, 4, Kind::VarSlot),
        header("sid_ship", 12, 2, Kind::I16),
        header("hull_id", 14, 2, Kind::I16),
        header("part_id", 16, 2, Kind::I16),
    ];

    // (id, field, offset, flip mask) — one flipped *field* byte per family.
    let flips: &[(u16, &str, usize, u8)] = &[
        (70, "lock", 8, 0x01),             // armament launch family
        (83, "position", 4, 0x01),         // destroy/position notice family
        (75, "side_id", 4, 0x01),          // tech/attribute family
        (77, "ship_id", 4, 0x01),          // eject family
        (84, "mine_id", 6, 0x01),          // object-destroyed family
        (89, "treasure_set_id", 35, 0x01), // catalog family (inside the blob)
        (90, "hull_id", 8, 0x01),          // ship-status family
        (93, "command_id", 10, 0x01),      // order/control family
        (95, "cookie", 12, 0x01),          // join family
        (96, "part_id", 16, 0x01),         // loadout family (inside the blob)
        (99, "yaw", 12, 0x01),             // turret control family
        (102, "station_id", 4, 0x01),      // dock/teleport family
        (104, "ot_target", 6, 0x01),       // view family
        (105, "b_kill_credit", 12, 0x01),  // kill-credit family
        (106, "wing_id", 6, 0x01),         // wing family
        (108, "cd", 12, 0x01),             // chat family (inside ChatData)
        (109, "time0", 28, 0x01),          // chaff family
        (110, "missile_id", 4, 0x01),      // spoof family
        (112, "amount", 8, 0x01),          // donate family
    ];
    for &(id, field, offset, mask) in flips {
        let bytes = typical(id);
        let mut altered = bytes.clone();
        altered[offset] ^= mask;
        let declared = CATALOG.iter().find(|e| e.id == id).unwrap();
        let fields: &[FieldDesc] = if id == 89 {
            &treasure_fields
        } else if id == 96 {
            &loadout_fields
        } else {
            match id {
                70 => FireMissile::FIELDS,
                75 => SideTechChange::FIELDS,
                77 => Eject::FIELDS,
                83 => MissileDestroyed::FIELDS,
                84 => MineDestroyed::FIELDS,
                90 => ShipStatus::FIELDS,
                93 => OrderChange::FIELDS,
                95 => JoinedMission::FIELDS,
                99 => ActiveTurretUpdate::FIELDS,
                102 => TeleportAck::FIELDS,
                104 => ViewClusterRequest::FIELDS,
                105 => KillShip::FIELDS,
                106 => SetWingId::FIELDS,
                108 => ChatBuoy::FIELDS,
                109 => CreateChaff::FIELDS,
                110 => MissileSpoofed::FIELDS,
                112 => AutoDonate::FIELDS,
                _ => unreachable!(),
            }
        };
        let diff =
            describe_difference(fields, &bytes, &altered).expect("a flipped byte must differ");
        assert_eq!(diff.offset, offset, "id {id} ({}) offset", declared.name);
        assert_eq!(diff.field, Some(field), "id {id} ({}) field", declared.name);
        let (_, reencoded) = decode_values(id, &altered).expect("accepted");
        let control = describe_difference(fields, &bytes, &reencoded).unwrap();
        assert_eq!(
            (control.field, control.offset),
            (Some(field), offset),
            "id {id} ({}) decode→encode names the flipped field",
            declared.name
        );
    }

    // One truncated tail per family: the last byte removed must refuse with the
    // C# class+message the sheet records for the `-truncated` row.
    let truncations: &[(u16, &str)] = &[
        (70, "FIRE_MISSILE"),
        (75, "SIDE_TECH_CHANGE"),
        (77, "EJECT"),
        (83, "MISSILE_DESTROYED"),
        (84, "MINE_DESTROYED"),
        (89, "TREASURE_SETS"),
        (90, "SHIP_STATUS"),
        (93, "ORDER_CHANGE"),
        (95, "JOINED_MISSION"),
        (96, "LOADOUT_CHANGE"),
        (99, "ACTIVE_TURRET_UPDATE"),
        (102, "TELEPORT_ACK"),
        (104, "VIEW_CLUSTER_REQUEST"),
        (105, "KILL_SHIP"),
        (106, "SET_WINGID"),
        (108, "CHATBUOY"),
        (109, "CREATE_CHAFF"),
        (110, "MISSILE_SPOOFED"),
        (112, "AUTODONATE(C)"),
    ];
    let rows = sheet["decode"].as_array().unwrap();
    for &(id, name) in truncations {
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() as u16 == id
                    && r["case"].as_str().unwrap().ends_with("-truncated")
                    && !r["case"].as_str().unwrap().contains("alt")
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

    // The declared field boundaries are usable for the naming: a byte inside a
    // field resolves, the header does not.
    assert_eq!(field_name_at(FireMissile::FIELDS, 8), Some("lock"));
    assert_eq!(field_name_at(FireMissile::FIELDS, 0), Some("cbmsg"));
    assert_eq!(
        field_name_at(FireMissile::FIELDS, FireMissile::FIXED_SIZE),
        None
    );
}

#[test]
fn real_traffic_frames_decode_and_reencode_identically() {
    let path =
        root().join("tests/Allegiance.Server.Rust.Tests/fixtures/wire-70-112-server-frames.json");
    let capture: Value = serde_json::from_slice(&fs::read(&path).expect("frame capture"))
        .expect("frame capture json");
    assert_eq!(
        capture["source"],
        "rs-h05b-config-boot-record (inbound journal + P603 _testSendCapture)"
    );
    let frames = capture["frames"].as_array().expect("frames");
    assert!(!frames.is_empty(), "the capture must carry frames");
    let mut ids = Vec::new();
    let mut directions = Vec::new();
    for frame in frames {
        let direction = frame["direction"].as_str().unwrap();
        let id = frame["fmid"].as_u64().unwrap() as u16;
        let bytes = unhex(frame["hex"].as_str().unwrap());
        let (_, reencoded) = decode_values(id, &bytes)
            .unwrap_or_else(|error| panic!("fmid {id} {}: {error}", frame["hex"]));
        assert_eq!(
            hex(&reencoded),
            frame["hex"].as_str().unwrap(),
            "fmid {id} must re-encode to the captured bytes"
        );
        ids.push(id);
        directions.push(direction);
    }
    // The five ids these recordings reach: SHIP_STATUS 90, SINGLE_SHIP_UPDATE
    // 78, JOINED_MISSION 95, TREASURE_SETS 89 and ORDER_CHANGE 93 (the tie run).
    for required in [78u16, 89, 90, 93, 95] {
        assert!(ids.contains(&required), "capture carries fmid {required}");
    }
    // Every frame these runs produce is server→client: the in-repo bots only
    // emit fmids 1/19/23/24/35/39 (the tape's inbound journal), so no client
    // message of 70–112 exists in any recording — reported as unreachable in
    // docs/reports/RS_H13_WIRE_IDS_70_112.md §3.
    assert!(directions.iter().all(|d| *d == "s2c"));
    assert!(!directions.is_empty());
}
