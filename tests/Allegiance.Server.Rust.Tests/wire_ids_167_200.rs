//! RS-H15: wire ids 167–200 against the independent C# oracle sheet in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids167_200`).
//!
//! The sheet is produced by the shipped C# codecs (`tools/rs-oracle/schema/`),
//! never by this code. For every id the sheet carries the typical literal
//! bytes, the decode values, the SHA-256 of the re-encoded message, and the
//! exact refusal class+message of the truncated, wrong-`fmid`, wrong-`cbmsg`,
//! shifted-var and odd-stride rows; this test dispatches every row through
//! the Rust declaration and requires the same outcome, the same values and
//! the same re-encoded bytes.
//!
//! The real-traffic replay (`fixtures/wire-167-200-server-frames.json`) is a
//! real capture from a running C# server: the RS-H05b config-boot recorder
//! (`tools/rs-oracle/runner record --script rotation --capture-s2c --s2c-range
//! 167-200`) — outbound server frames through the existing P603
//! `_testSendCapture` seam. The same run's inbound tape (45 packets) carries
//! no fmid in 167–200 — the in-repo bots only send LOGONREQ(1)/VOTE(19)/
//! CHATMESSAGE(23)/POSITIONREQ(39) — so this range's client→server direction
//! is unreachable from the recording and is proven by the oracle sheet alone
//! (the report §3 lists every unreachable id with its reason); every captured
//! frame decodes and re-encodes to the same bytes.

use allegiance_server::wire::messages_167_200::{
    AsteroidMined, AsteroidsUpdate, BoardNack, BuildingEffectDestroyed, CATALOG, ChangeAlliance,
    ChangeAlliances, ClusterInfo, CreateBuckets, HighlightCluster, LightShipsUpdate, PingData,
    Promote, PromoteRequest, ReqPingData, RipcordAborted, RipcordActivate, RipcordDenied,
    RipcordRequest, ShipReset, ViewCluster, WarpBomb,
};
use allegiance_server::wire::schema::{FieldDesc, SchemaError, describe_difference, layout_covers};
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
        175 => {
            let m = LightShipsUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let in_ib = u16::from_le_bytes([bytes[4], bytes[5]]) as usize;
            let in_cb = u16::from_le_bytes([bytes[6], bytes[7]]) as usize;
            let li_ib = u16::from_le_bytes([bytes[8], bytes[9]]) as usize;
            let li_cb = u16::from_le_bytes([bytes[10], bytes[11]]) as usize;
            let entries = m
                .entries()
                .map(|e| {
                    Value::Object(map_of(vec![
                        ("ship_id", int(i64::from(e.ship_id))),
                        ("state_m", pos(u64::from(e.state_m))),
                        ("ctrl_yaw", pos(u64::from(e.yaw.raw() as u8))),
                        ("ctrl_pitch", pos(u64::from(e.pitch.raw() as u8))),
                        ("ctrl_roll", pos(u64::from(e.roll.raw() as u8))),
                        ("ctrl_throttle", pos(u64::from(e.throttle.raw() as u8))),
                    ]))
                })
                .collect();
            Ok((
                map_of(vec![
                    (
                        "inactive_turret_ship_ids",
                        arr(m
                            .inactive_turret_ship_ids()
                            .map(|v| int(i64::from(v)))
                            .collect()),
                    ),
                    ("inactive_blob_hex", hex_v(&bytes[in_ib..in_ib + in_cb])),
                    ("light_blob_hex", hex_v(&bytes[li_ib..li_ib + li_cb])),
                    ("light_ship_entries", arr(entries)),
                ]),
                out,
            ))
        }
        176 => {
            use allegiance_server::wire::compact::{
                HeavyShipUpdateRecord, HeavyShipsUpdate, HeavyShipsUpdateHeader,
                TurretUpdateRecord, encode_heavy_ships_update,
            };
            let m = HeavyShipsUpdate::decode(bytes)?;
            let header = HeavyShipsUpdateHeader::new(
                m.time_reference,
                m.position_reference,
                m.bp_target_hull,
                m.bp_target_shield,
                m.fractions,
            );
            let turrets: Vec<TurretUpdateRecord> = m.turrets().collect();
            let entries: Vec<HeavyShipUpdateRecord> = m.entries().collect();
            let n = encode_heavy_ships_update(&header, &turrets, &entries, &mut out)?;
            out.truncate(n);
            let ac_ib = u16::from_le_bytes([bytes[4], bytes[5]]) as usize;
            let ac_cb = u16::from_le_bytes([bytes[6], bytes[7]]) as usize;
            let h_ib = u16::from_le_bytes([bytes[8], bytes[9]]) as usize;
            let h_cb = u16::from_le_bytes([bytes[10], bytes[11]]) as usize;
            Ok((
                map_of(vec![
                    ("time_reference", pos(u64::from(m.time_reference))),
                    (
                        "position_reference_bits",
                        arr(m.position_reference.iter().map(|f| bits_v(*f)).collect()),
                    ),
                    ("bp_target_hull", pos(u64::from(m.bp_target_hull))),
                    ("bp_target_shield", pos(u64::from(m.bp_target_shield))),
                    (
                        "fractions",
                        arr(m
                            .fractions
                            .raw()
                            .iter()
                            .map(|b| pos(u64::from(*b)))
                            .collect()),
                    ),
                    ("turret_count", pos(m.turret_count() as u64)),
                    ("heavy_count", pos(m.entry_count() as u64)),
                    ("turret_blob_hex", hex_v(&bytes[ac_ib..ac_ib + ac_cb])),
                    ("heavy_blob_hex", hex_v(&bytes[h_ib..h_ib + h_cb])),
                ]),
                out,
            ))
        }
        177 => {
            let m = ViewCluster::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    (
                        "position_bits",
                        arr(m.position.iter().map(|f| bits_v(*f)).collect()),
                    ),
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("b_use_position", Value::Bool(m.b_use_position)),
                ]),
                out,
            ))
        }
        178 => {
            let m = BoardNack::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![(
                    "sid_requested_parent",
                    int(i64::from(m.sid_requested_parent)),
                )]),
                out,
            ))
        }
        179 => {
            let m = AsteroidsUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let entries = m
                .entries()
                .map(|e| {
                    Value::Object(map_of(vec![
                        ("asteroid_id", int(i64::from(e.asteroid_id))),
                        ("orientation_qa", pos(u64::from(e.orientation_qa))),
                        ("orientation_qx", int(i64::from(e.orientation_qx))),
                        ("orientation_qy", int(i64::from(e.orientation_qy))),
                        ("orientation_qz", int(i64::from(e.orientation_qz))),
                        ("ore", int(i64::from(e.ore))),
                        ("bp_fraction", pos(u64::from(e.bp_fraction.raw()))),
                    ]))
                })
                .collect();
            Ok((map_of(vec![("entries", arr(entries))]), out))
        }
        181 => {
            let m = BuildingEffectDestroyed::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("asteroid_id", int(i64::from(m.asteroid_id)))]),
                out,
            ))
        }
        182 => {
            let m = allegiance_server::wire::messages_167_200::RequestMoney::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("amount", int(i64::from(m.amount))),
                    ("ship_id_request", int(i64::from(m.ship_id_request))),
                    ("hid_for", int(i64::from(m.hid_for))),
                ]),
                out,
            ))
        }
        183 => {
            let m = ShipReset::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_hex", hex_v(&bytes[4..51])),
                    ("cookie", pos(u64::from(m.cookie))),
                ]),
                out,
            ))
        }
        184 => {
            let m = RipcordRequest::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("sid_ripcord", int(i64::from(m.sid_ripcord)))]),
                out,
            ))
        }
        185 => {
            let m = RipcordActivate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id_ripcord", int(i64::from(m.ship_id_ripcord))),
                    ("ot_ripcord", int(i64::from(m.ot_ripcord))),
                    ("oid_ripcord", int(i64::from(m.oid_ripcord))),
                    ("sid_ripcord", int(i64::from(m.sid_ripcord))),
                ]),
                out,
            ))
        }
        186 => {
            let m = RipcordDenied::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![]), out))
        }
        187 => {
            let m = RipcordAborted::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("ship_id_ripcord", int(i64::from(m.ship_id_ripcord)))]),
                out,
            ))
        }
        188 => {
            let m = WarpBomb::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("time_explosion", pos(u64::from(m.time_explosion))),
                    ("warp_id_bombed", int(i64::from(m.warp_id_bombed))),
                    (
                        "expendable_id_missile",
                        int(i64::from(m.expendable_id_missile)),
                    ),
                ]),
                out,
            ))
        }
        189 => {
            let m = Promote::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![(
                    "ship_id_promoted",
                    int(i64::from(m.ship_id_promoted)),
                )]),
                out,
            ))
        }
        190 => {
            let m = PromoteRequest::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![(
                    "mount_id_promoted",
                    int(i64::from(m.mount_id_promoted)),
                )]),
                out,
            ))
        }
        191 => {
            let m = CreateBuckets::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ttbm_developments_hex", hex_v(&m.ttbm_developments)),
                    ("ttbm_initial_hex", hex_v(&m.ttbm_initial)),
                ]),
                out,
            ))
        }
        192 => {
            let m = allegiance_server::wire::messages_167_200::RelaunchShip::decode(bytes)?;
            let n = m.encode_raw(&mut out)?;
            out.truncate(n);
            let mut oct = [0u8; 8];
            m.orientation.write(&mut oct, 0);
            let parts = m
                .parts()
                .map(|p| {
                    Value::Object(map_of(vec![
                        ("part_id", int(i64::from(p.part_id))),
                        ("amount", int(i64::from(p.amount))),
                        ("mount_id", pos(u64::from(p.mount_id))),
                        ("fraction_mounted", pos(u64::from(p.fraction_mounted))),
                    ]))
                })
                .collect();
            Ok((
                map_of(vec![
                    ("hull_id", int(i64::from(m.hull_id()))),
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("carrier_id", int(i64::from(m.carrier_id))),
                    (
                        "position_bits",
                        arr(m.position.iter().map(|f| bits_v(*f)).collect()),
                    ),
                    (
                        "velocity_bits",
                        arr(m.velocity.iter().map(|f| bits_v(*f)).collect()),
                    ),
                    ("orientation_hex", hex_v(&oct)),
                    ("cookie", pos(u64::from(m.cookie))),
                    ("parts", arr(parts)),
                ]),
                out,
            ))
        }
        194 => {
            let m = PingData::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("ping", pos(u64::from(m.ping))),
                    ("loss", pos(u64::from(m.loss))),
                ]),
                out,
            ))
        }
        195 => {
            let m = ReqPingData::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![]), out))
        }
        196 => {
            let m = ChangeAlliance::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("side_ally", int(i64::from(m.side_ally))),
                ]),
                out,
            ))
        }
        197 => {
            let m = ChangeAlliances::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![(
                    "allies",
                    arr(m
                        .allies_signed()
                        .iter()
                        .map(|a| int(i64::from(*a)))
                        .collect()),
                )]),
                out,
            ))
        }
        198 => {
            let m = AsteroidMined::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("asteroid_id", int(i64::from(m.asteroid_id))),
                    ("bp_ore_fraction", pos(u64::from(m.bp_ore_fraction.raw()))),
                ]),
                out,
            ))
        }
        199 => {
            let m = HighlightCluster::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("highlight", Value::Bool(m.highlight)),
                ]),
                out,
            ))
        }
        200 => {
            let m = ClusterInfo::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let clusters = m
                .clusters()
                .map(|c| {
                    Value::Object(map_of(vec![
                        ("id", int(i64::from(c.id))),
                        ("home_sector", Value::Bool(c.home_sector)),
                    ]))
                })
                .collect();
            let warps = m
                .warps()
                .map(|w| {
                    Value::Object(map_of(vec![
                        ("source_cluster_id", int(i64::from(w.source_cluster_id))),
                        ("dest_cluster_id", int(i64::from(w.dest_cluster_id))),
                    ]))
                })
                .collect();
            Ok((
                map_of(vec![("clusters", arr(clusters)), ("warps", arr(warps))]),
                out,
            ))
        }
        other => panic!("no ids167_200 dispatch for {other}"),
    }
}

fn direction(entry: &allegiance_server::wire::messages_001_035::CatalogEntry) -> &'static str {
    entry.direction.as_str()
}

#[test]
fn sheet_catalog_and_declarations_agree() {
    let corpus = corpus();
    let sheet = &corpus["ids167_200"];
    assert_eq!(sheet["schema"], "rs-ids167-200-sheet/1");

    // 26 ids: 24 with a C# codec and ASTEROID_DRAINED (180)/BANDWIDTH (193)
    // shape-only/inactive. Ids 167–174 are not FedMessage ids (no row).
    let catalog = sheet["catalog"].as_array().expect("catalog");
    assert_eq!(catalog.len(), 26);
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
    assert_eq!(inactive, 2, "180/193 are the only inactive rows");
    assert_eq!(
        CATALOG.iter().map(|e| e.id).collect::<Vec<_>>(),
        vec![
            175, 176, 177, 178, 179, 180, 181, 182, 183, 184, 185, 186, 187, 188, 189, 190, 191,
            192, 193, 194, 195, 196, 197, 198, 199, 200
        ]
    );

    // Every declared fixed region is covered exactly once by its own field list
    // (HEAVY_SHIPS_UPDATE (176) is the RS-H09 compact declaration).
    use allegiance_server::wire::messages_167_200::{
        AsteroidDrained, Bandwidth, LightShipUpdateRecord, ServerShipUpdateRecord,
    };
    let fixed_sizes: Vec<(u16, usize, &'static [FieldDesc])> = vec![
        (175, LightShipsUpdate::FIXED_SIZE, LightShipsUpdate::FIELDS),
        (
            176,
            allegiance_server::wire::compact::HeavyShipsUpdate::FIXED_SIZE,
            allegiance_server::wire::compact::HeavyShipsUpdate::FIELDS,
        ),
        (177, ViewCluster::FIXED_SIZE, ViewCluster::FIELDS),
        (178, BoardNack::FIXED_SIZE, BoardNack::FIELDS),
        (179, AsteroidsUpdate::FIXED_SIZE, AsteroidsUpdate::FIELDS),
        (180, AsteroidDrained::FIXED_SIZE, AsteroidDrained::FIELDS),
        (
            181,
            BuildingEffectDestroyed::FIXED_SIZE,
            BuildingEffectDestroyed::FIELDS,
        ),
        (
            182,
            allegiance_server::wire::messages_167_200::RequestMoney::FIXED_SIZE,
            allegiance_server::wire::messages_167_200::RequestMoney::FIELDS,
        ),
        (183, ShipReset::FIXED_SIZE, ShipReset::FIELDS),
        (184, RipcordRequest::FIXED_SIZE, RipcordRequest::FIELDS),
        (185, RipcordActivate::FIXED_SIZE, RipcordActivate::FIELDS),
        (186, RipcordDenied::FIXED_SIZE, RipcordDenied::FIELDS),
        (187, RipcordAborted::FIXED_SIZE, RipcordAborted::FIELDS),
        (188, WarpBomb::FIXED_SIZE, WarpBomb::FIELDS),
        (189, Promote::FIXED_SIZE, Promote::FIELDS),
        (190, PromoteRequest::FIXED_SIZE, PromoteRequest::FIELDS),
        (191, CreateBuckets::FIXED_SIZE, CreateBuckets::FIELDS),
        (
            192,
            allegiance_server::wire::messages_167_200::RelaunchShip::FIXED_SIZE,
            allegiance_server::wire::messages_167_200::RelaunchShip::FIELDS,
        ),
        (193, Bandwidth::FIXED_SIZE, Bandwidth::FIELDS),
        (194, PingData::FIXED_SIZE, PingData::FIELDS),
        (195, ReqPingData::FIXED_SIZE, ReqPingData::FIELDS),
        (196, ChangeAlliance::FIXED_SIZE, ChangeAlliance::FIELDS),
        (197, ChangeAlliances::FIXED_SIZE, ChangeAlliances::FIELDS),
        (198, AsteroidMined::FIXED_SIZE, AsteroidMined::FIELDS),
        (199, HighlightCluster::FIXED_SIZE, HighlightCluster::FIELDS),
        (200, ClusterInfo::FIXED_SIZE, ClusterInfo::FIELDS),
    ];
    for (id, size, fields) in &fixed_sizes {
        layout_covers(*size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        let entry = CATALOG.iter().find(|e| e.id == *id).unwrap();
        assert_eq!(entry.fixed_size, *size, "id {id} catalog size");
    }

    // The record strides the native declarations fix.
    assert_eq!(LightShipUpdateRecord::SIZE, 8); // igc.h:2423-2429
    assert_eq!(
        allegiance_server::wire::compact::HeavyShipUpdateRecord::SIZE,
        39
    ); // igc.h:2431-2442 (RS-H09)
    assert_eq!(ServerShipUpdateRecord::SIZE, 47); // ServerShipUpdate.cs:33

    // The sheet's message table carries each coded id's declared fixed size and
    // literal bytes; the two inactive ids (no codec) are shape-only rows.
    let messages = sheet["messages"].as_array().expect("messages");
    assert_eq!(messages.len(), 24);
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
    assert_eq!(shape.len(), 2);
    for (index, (id, size)) in [(180u64, 8u64), (193, 4)].into_iter().enumerate() {
        assert_eq!(shape[index]["id"].as_u64().unwrap(), id);
        assert_eq!(shape[index]["fixedSize"].as_u64().unwrap(), size);
        assert!(shape[index]["codec"].is_null());
        assert!(shape[index]["inactive"].as_bool().unwrap());
    }

    // The declared sentinel constants match the C# codecs.
    assert_eq!(RipcordRequest::NA, -1);
    assert_eq!(ChangeAlliance::NA, -1);
    assert_eq!(PingData::TERMINATOR, -1);
    assert_eq!(PingData::TERMINATOR_PING, 1);
    assert_eq!(CreateBuckets::MASK_BYTES, 50);
    assert_eq!(CreateBuckets::TTBM_MAX, 400);
    assert_eq!(ChangeAlliances::SIDE_ALLIES_MAX, 6);
    assert_eq!(ChangeAlliances::NA, 0xFF);
    assert_eq!(ClusterInfo::MAX_CLUSTERS, 32);
    assert_eq!(ClusterInfo::MAX_WARPS, 1026);
}

/// Every sheet row: the Rust declaration must produce the same outcome, the
/// same class+message refusal, the same decode values, the same re-encoded
/// length/SHA-256 and the same round-trip flag as the shipped C# codec.
#[test]
fn every_sheet_row_matches_the_csharp_outcome() {
    let corpus = corpus();
    let rows = corpus["ids167_200"]["decode"]
        .as_array()
        .expect("decode rows");
    assert_eq!(rows.len(), 121, "the sheet's row count");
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
                    "{case}: Rust accepted but C# refused ({} )",
                    row["exception_message"].as_str().unwrap_or("")
                );
                if let Some(omitted) = row["values_omitted"].as_str() {
                    // The slim (maximum-payload) rows compare by SHA-256.
                    assert!(
                        omitted.contains("SHA-256"),
                        "{case}: unexpected omission note"
                    );
                    assert_eq!(
                        sha256(&bytes),
                        row["payload_sha256"].as_str().unwrap(),
                        "{case} payload digest"
                    );
                } else {
                    assert_eq!(
                        row["values"].as_object().unwrap(),
                        &values,
                        "{case} decode values"
                    );
                }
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
                assert_eq!(
                    row["round_trip_equal"].as_bool().unwrap(),
                    reencoded == bytes,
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
    assert_eq!((accepted, refused), (37, 84), "outcome split");
}

/// Brief item 4: per message family one flipped field byte and one truncated
/// tail, each named by ID, field and byte offset. The production diagnostics
/// (`describe_difference`) supply the names; the blob-carrying families name
/// their record fields through the blob-address overlay (the RS-H14 RELOAD
/// precedent).
#[test]
fn negative_controls_name_the_flipped_field_and_offset() {
    let corpus = corpus();
    let sheet = &corpus["ids167_200"];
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

    use allegiance_server::wire::messages_167_200::{AsteroidStateRecord, LightShipUpdateRecord};

    // (id, field, offset, flip mask, field-table selector) — one flipped
    // *field* byte per family (XOR, so it always differs). The three
    // blob-carrying families name their record field through the
    // blob-address overlay built below.
    let flips: &[(u16, &str, usize, u8)] = &[
        (175, "ship_id", 18, 0x01), // light-ship record @ blob offset 18 (overlay)
        (176, "ship_id", 52, 0x01), // heavy-ship record @ blob offset 52 (overlay)
        (177, "cluster_id", 16, 0x01), // view-cluster family
        (178, "sid_requested_parent", 4, 0x01), // board family
        (179, "asteroid_id", 8, 0x01), // asteroid-state record @ blob offset 8 (overlay)
        (181, "asteroid_id", 4, 0x01), // building-effect family
        (182, "amount", 4, 0x01),   // request-money family
        (183, "ship_update", 4, 0x01), // ship-reset family (the record region)
        (184, "sid_ripcord", 4, 0x01), // ripcord-request family
        (185, "ot_ripcord", 6, 0x01), // ripcord-activate family
        (187, "ship_id_ripcord", 4, 0x01), // ripcord-aborted family
        (188, "time_explosion", 4, 0x01), // warp-bomb family
        (189, "ship_id_promoted", 4, 0x01), // promote (server) family
        (190, "mount_id_promoted", 4, 0x01), // promote (client) family
        (191, "ttbm_developments", 4, 0x01), // create-buckets family
        (192, "ship_id", 8, 0x01),  // relaunch family
        (194, "ping", 6, 0x01),     // pingdata family
        (196, "side_ally", 6, 0x01), // change-alliance family
        (197, "allies", 4, 0x01),   // change-alliances family
        (198, "bp_ore_fraction", 8, 0x01), // asteroid-mined family
        (199, "highlight", 6, 0x01), // highlight-cluster family
        (200, "cluster_ids", 4, 0x01), // clusterinfo family
    ];
    for &(id, field, offset, mask) in flips {
        let bytes = typical(id);
        let mut altered = bytes.clone();
        altered[offset] ^= mask;
        if altered == bytes {
            panic!("id {id}: the flip did not change a byte");
        }
        let fields: &[FieldDesc] = match id {
            175 => {
                // The light records start after the fixed region + the
                // inactive-turret blob (3 ids × 2 = 6 bytes): overlay the
                // record fields at their blob address (RS-H14's RELOAD
                // precedent — the message slots do not cover blob bytes).
                &[
                    FieldDesc {
                        name: "cbmsg",
                        offset: 0,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::CbMsg,
                    },
                    FieldDesc {
                        name: "fmid",
                        offset: 2,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::Fmid,
                    },
                    FieldDesc {
                        name: "inactive_turret_updates",
                        offset: 4,
                        width: 4,
                        kind: allegiance_server::wire::schema::Kind::VarSlot,
                    },
                    FieldDesc {
                        name: "light_ship_updates",
                        offset: 8,
                        width: 4,
                        kind: allegiance_server::wire::schema::Kind::VarSlot,
                    },
                    FieldDesc {
                        name: "ship_id",
                        offset: 18,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::I16,
                    },
                    FieldDesc {
                        name: "state_m",
                        offset: 20,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::U16,
                    },
                ]
            }
            176 => {
                // Turret blob (16 B) at 36..52, then the heavy records.
                &[
                    FieldDesc {
                        name: "cbmsg",
                        offset: 0,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::CbMsg,
                    },
                    FieldDesc {
                        name: "fmid",
                        offset: 2,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::Fmid,
                    },
                    FieldDesc {
                        name: "active_turret_updates",
                        offset: 4,
                        width: 4,
                        kind: allegiance_server::wire::schema::Kind::VarSlot,
                    },
                    FieldDesc {
                        name: "heavy_ship_updates",
                        offset: 8,
                        width: 4,
                        kind: allegiance_server::wire::schema::Kind::VarSlot,
                    },
                    FieldDesc {
                        name: "ship_id",
                        offset: 52,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::I16,
                    },
                ]
            }
            179 => {
                // The asteroid blob starts at the fixed-region end (8).
                &[
                    FieldDesc {
                        name: "cbmsg",
                        offset: 0,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::CbMsg,
                    },
                    FieldDesc {
                        name: "fmid",
                        offset: 2,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::Fmid,
                    },
                    FieldDesc {
                        name: "asteroid_states",
                        offset: 4,
                        width: 4,
                        kind: allegiance_server::wire::schema::Kind::VarSlot,
                    },
                    FieldDesc {
                        name: "asteroid_id",
                        offset: 8,
                        width: 2,
                        kind: allegiance_server::wire::schema::Kind::I16,
                    },
                ]
            }
            177 => ViewCluster::FIELDS,
            178 => BoardNack::FIELDS,
            181 => BuildingEffectDestroyed::FIELDS,
            182 => allegiance_server::wire::messages_167_200::RequestMoney::FIELDS,
            183 => ShipReset::FIELDS,
            184 => RipcordRequest::FIELDS,
            185 => RipcordActivate::FIELDS,
            187 => RipcordAborted::FIELDS,
            188 => WarpBomb::FIELDS,
            189 => Promote::FIELDS,
            190 => PromoteRequest::FIELDS,
            191 => CreateBuckets::FIELDS,
            192 => allegiance_server::wire::messages_167_200::RelaunchShip::FIELDS,
            194 => PingData::FIELDS,
            196 => ChangeAlliance::FIELDS,
            197 => ChangeAlliances::FIELDS,
            198 => AsteroidMined::FIELDS,
            199 => HighlightCluster::FIELDS,
            200 => ClusterInfo::FIELDS,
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

    // The blob-carrying families' record fields are the declared record tables
    // themselves (the overlay rows above mirror them at the blob address).
    assert_eq!(LightShipUpdateRecord::FIELDS[0].name, "ship_id");
    assert_eq!(AsteroidStateRecord::FIELDS[0].name, "asteroid_id");

    // One truncated tail per family (the coded families; the header-only
    // RIPCORD_DENIED/REQPINGDATA families have no field bytes — their control
    // is the sheet's `-truncated` row itself, checked with the rest).
    let truncations: &[(u16, &str)] = &[
        (175, "LIGHT_SHIPS_UPDATE"),
        (176, "HEAVY_SHIPS_UPDATE"),
        (177, "VIEW_CLUSTER"),
        (178, "BOARD_NACK"),
        (179, "ASTEROIDS_UPDATE"),
        (181, "BUILDINGEFFECT_DESTROYED"),
        (182, "REQUEST_MONEY"),
        (183, "SHIP_RESET"),
        (184, "RIPCORD_REQUEST"),
        (185, "RIPCORD_ACTIVATE"),
        (186, "RIPCORD_DENIED"),
        (187, "RIPCORD_ABORTED"),
        (188, "WARP_BOMB"),
        (189, "PROMOTE"),
        (190, "PROMOTE"),
        (191, "CREATE_BUCKETS"),
        (192, "RELAUNCH_SHIP"),
        (194, "PINGDATA"),
        (195, "REQPINGDATA"),
        (196, "CHANGE_ALLIANCE"),
        (197, "CHANGE_ALLIANCES"),
        (198, "ASTEROID_MINED"),
        (199, "HIGHLIGHT_CLUSTER"),
        (200, "CLUSTERINFO"),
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

#[test]
fn real_traffic_frames_decode_and_reencode_identically() {
    let path =
        root().join("tests/Allegiance.Server.Rust.Tests/fixtures/wire-167-200-server-frames.json");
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
    // The rotation recording reaches the ship-update/asteroid/join-sync frames
    // of this range. The client→server direction is empty (the bots never send
    // a 167–200 fmid — see the module doc), so the capture carries server
    // frames only; the inbound direction is proved by the oracle sheet instead.
    for required in [176u16, 179, 191, 197, 198, 200] {
        assert!(ids.contains(&required), "capture carries fmid {required}");
    }
    assert!(directions.contains(&"s2c"), "capture carries server frames");
    assert!(
        capture["packets"].as_u64().unwrap() > 0,
        "the run's inbound tape is counted"
    );
}
