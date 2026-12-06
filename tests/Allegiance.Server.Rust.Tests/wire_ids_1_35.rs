//! RS-H10: wire ids 1–35 (except 26) against the independent C# oracle sheet
//! in `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids1_35`).
//!
//! The sheet is produced by the shipped C# codecs (`tools/rs-oracle/schema/`),
//! never by this code. For every id the sheet carries the typical literal bytes,
//! the decode values, the SHA-256 of the re-encoded message, and the exact
//! refusal class+message of the truncated, wrong-`fmid`, wrong-`cbmsg` and
//! shifted var-item rows; this test dispatches every row through the Rust
//! declaration and requires the same outcome, the same values and the same
//! re-encoded bytes.
//!
//! The unchanged-client replay (`fixtures/wire-1-35-client-frames.json`) is a
//! real client→server capture: frames recorded from the in-repo headless client
//! (`src/Allegiance.Bot`) over the real TCP transport by the RS-H05b recorder
//! (`tools/rs-oracle/runner record`, journal switch `ALLEGIANCE_INBOUND_JOURNAL`);
//! every frame decodes and re-encodes to the same bytes.

use allegiance_server::wire::messages::{Ping, SetBriefingText};
use allegiance_server::wire::messages_001_035::{
    Ballot, BuyLoadoutAck, BuyLoadoutRequest, CATALOG, CancelBallot, CatalogEntry, ChatMessage,
    DestroyTreasure, DevCompleted, DropPart, Logoff, LogonAck, LogonRequest, NewShipInstance,
    ObjectSpotted, PlayerInfo, PlayerRescued, ProjectileInstance, RandomizeTeams, RankInfo,
    SetCluster, SetStartTime, SetTeamInfo, ShipDelete, ShipUpdate, StaticMapInfo, SwapPart,
    TreasureSpawn, Vote,
};
use allegiance_server::wire::schema::{
    SchemaError, describe_difference, field_name_at, layout_covers,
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

fn bits3_v(values: &[f32; 3]) -> Value {
    arr(values.iter().map(|f| bits_v(*f)).collect())
}

fn trim_zeros(bytes: &[u8]) -> &[u8] {
    let mut n = bytes.len();
    while n > 0 && bytes[n - 1] == 0 {
        n -= 1;
    }
    &bytes[..n]
}

fn cut_at_null(bytes: &[u8]) -> &[u8] {
    match bytes.iter().position(|&b| b == 0) {
        Some(n) => &bytes[..n],
        None => bytes,
    }
}

fn map_of(pairs: Vec<(&str, Value)>) -> Map<String, Value> {
    let mut map = Map::new();
    for (name, value) in pairs {
        map.insert(name.to_string(), value);
    }
    map
}

/// The C# `(short)i` / `(byte)i` values the sheet records for iterated fields.
fn pair(a: i64, b: i64, c: i64, d: i64) -> Value {
    arr(vec![int(a), int(b), int(c), int(d)])
}

/// Decode one row's bytes and produce the same value map + re-encoded bytes the
/// C# oracle records. Every refusal is the [`SchemaError`] the Rust declaration
/// raises, compared to the C# class+message by the caller.
fn decode_values(id: u16, bytes: &[u8]) -> Result<(Map<String, Value>, Vec<u8>), SchemaError> {
    let mut out = vec![0u8; 70_000];
    match id {
        1 => {
            let m = LogonRequest::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let item = |value: &Option<std::borrow::Cow<'_, [u8]>>| match value {
                Some(payload) => hex_v(payload),
                None => Value::Null,
            };
            Ok((
                map_of(vec![
                    ("character_name_hex", item(&m.body.character_name)),
                    ("zone_ticket_hex", item(&m.body.zone_ticket)),
                    ("cd_key_hex", item(&m.body.cd_key)),
                    ("mission_password_hex", item(&m.body.mission_password)),
                    ("fedsrv_ver", pos(u64::from(m.body.fedsrv_ver))),
                    ("time", pos(u64::from(m.body.time))),
                    ("dw_cookie", pos(u64::from(m.body.dw_cookie))),
                    ("crc_file_list", int(i64::from(m.body.crc_file_list))),
                    ("steam_ticket_hex", hex_v(m.steam_ticket())),
                    (
                        "steam_ticket_length",
                        pos(u64::from(m.body.steam_auth_ticket_length)),
                    ),
                    ("steam_id", pos(m.body.steam_id)),
                    ("drm_hash_hex", hex_v(m.drm_hash())),
                    ("resume_token", pos(u64::from(m.resume_token))),
                    ("client_version_hex", item(&m.client_version)),
                ]),
                out,
            ))
        }
        2 => {
            let m = LogonAck::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    (
                        "char_name_hex",
                        match m.char_name_or_failure_reason.as_deref() {
                            Some(p) => hex_v(p),
                            None => Value::Null,
                        },
                    ),
                    ("time_server", pos(u64::from(m.time_server))),
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("f_validated", Value::Bool(m.f_validated)),
                    ("f_retry", Value::Bool(m.f_retry)),
                    ("cookie", pos(u64::from(m.cookie))),
                ]),
                out,
            ))
        }
        3 => {
            let m = Logoff::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![]), out))
        }
        4 => {
            let m = BuyLoadoutRequest::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let parts = m
                .parts()
                .map(|p| {
                    pair(
                        i64::from(p.part_id),
                        i64::from(p.amount),
                        i64::from(p.mount_id),
                        i64::from(p.fraction_mounted),
                    )
                })
                .collect();
            Ok((
                map_of(vec![
                    ("hull_id", int(i64::from(m.hull_id()))),
                    ("flags", pos(u64::from(m.flags()))),
                    ("launch", Value::Bool(m.launch())),
                    ("parts", arr(parts)),
                ]),
                out,
            ))
        }
        5 => {
            let m = BuyLoadoutAck::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let parts = m
                .parts()
                .map(|p| {
                    pair(
                        i64::from(p.part_id),
                        i64::from(p.amount),
                        i64::from(p.mount_id),
                        i64::from(p.fraction_mounted),
                    )
                })
                .collect();
            Ok((
                map_of(vec![
                    ("hull_id", int(i64::from(m.hull_id()))),
                    ("flags", pos(u64::from(m.flags()))),
                    ("bought", Value::Bool(m.bought_everything())),
                    ("launch", Value::Bool(m.launch())),
                    ("parts", arr(parts)),
                ]),
                out,
            ))
        }
        6 => {
            let m = ObjectSpotted::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ot_object", int(i64::from(m.body.ot_object))),
                    ("oid_object", int(i64::from(m.body.oid_object))),
                    ("ot_spotter", int(i64::from(m.body.ot_spotter))),
                    ("oid_spotter", int(i64::from(m.body.oid_spotter))),
                ]),
                out,
            ))
        }
        7 => {
            let m = SetCluster::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let mut slots = Vec::new();
            slots.extend_from_slice(&[
                m.yaw.raw() as u8,
                m.pitch.raw() as u8,
                m.roll.raw() as u8,
                m.throttle.raw() as u8,
            ]);
            slots.extend_from_slice(&m.orientation.raw());
            slots.extend_from_slice(&m.velocity.raw());
            slots.extend_from_slice(&[
                m.yaw_rate.raw() as u8,
                m.pitch_rate.raw() as u8,
                m.roll_rate.raw() as u8,
            ]);
            slots.extend_from_slice(&m.fractions.raw());
            slots.push(m.power.raw());
            Ok((
                map_of(vec![
                    ("sector_id", int(i64::from(m.sector_id))),
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("state_m", pos(u64::from(m.state_m))),
                    ("time", pos(u64::from(m.time))),
                    ("cookie", pos(u64::from(m.cookie))),
                    ("slots_hex", hex_v(&slots)),
                ]),
                out,
            ))
        }
        8 => {
            let m = DevCompleted::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("dev_id", int(i64::from(m.dev_id)))]), out))
        }
        9 => {
            let m = SetBriefingText::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    (
                        "f_generate_civ_briefing",
                        Value::Bool(m.f_generate_civ_briefing),
                    ),
                    ("text_hex", hex_v(m.text.as_deref().unwrap_or_default())),
                ]),
                out,
            ))
        }
        10 => {
            let m = PlayerInfo::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let persist = m
                .persist_scores()
                .map(|p| {
                    arr(vec![
                        bits_v(p.total_score),
                        bits_v(p.combat_rating),
                        int(i64::from(p.rank)),
                        int(i64::from(p.civ_id)),
                    ])
                })
                .collect();
            Ok((
                map_of(vec![
                    ("character_name_hex", hex_v(m.character_name())),
                    ("money", int(i64::from(m.body.money))),
                    ("n_kills", int(i64::from(m.body.n_kills))),
                    ("n_ejections", int(i64::from(m.body.n_ejections))),
                    ("n_deaths", int(i64::from(m.body.n_deaths))),
                    (
                        "f_experience_bits",
                        pos(u64::from(m.body.f_experience.to_bits())),
                    ),
                    ("i_side", int(i64::from(m.body.i_side))),
                    ("ship_id", int(i64::from(m.body.ship_id))),
                    ("rank_id", int(i64::from(m.body.rank_id))),
                    ("dtid_drone", int(i64::from(m.body.dtid_drone))),
                    ("pilot_type", pos(u64::from(m.body.pilot_type))),
                    ("abm_orders", int(i64::from(m.body.abm_orders))),
                    ("base_object_id", int(i64::from(m.body.base_object_id))),
                    ("persist", arr(persist)),
                ]),
                out,
            ))
        }
        11 => {
            let m = StaticMapInfo::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let maps = m
                .records()
                .map(|r| {
                    arr(vec![
                        hex_v(cut_at_null(&r.file_name)),
                        hex_v(cut_at_null(&r.friendly_name)),
                        int(i64::from(r.teams)),
                    ])
                })
                .collect();
            Ok((map_of(vec![("maps", arr(maps))]), out))
        }
        12 => {
            let m = ProjectileInstance::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("time_create", pos(u64::from(m.body.time_create))),
                    (
                        "projectile_type_id",
                        int(i64::from(m.body.projectile_type_id)),
                    ),
                    ("forward_bits", bits3_v(&m.body.forward)),
                    ("velocity_bits", bits3_v(&m.body.velocity)),
                    ("lifespan_bits", bits_v(m.body.lifespan)),
                    ("position_bits", bits3_v(&m.body.position)),
                    ("launcher_id", int(i64::from(m.body.launcher_id))),
                    ("launcher_type", int(i64::from(m.launcher_type))),
                ]),
                out,
            ))
        }
        13 => {
            let m = RankInfo::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let ranks = m
                .entries()
                .map(|r| {
                    arr(vec![
                        int(i64::from(r.required_ranking)),
                        int(i64::from(r.civ)),
                        int(i64::from(r.rank)),
                        hex_v(cut_at_null(&r.rank_name)),
                    ])
                })
                .collect();
            Ok((
                map_of(vec![
                    ("c_ranks", int(i64::from(m.count))),
                    ("ranks", arr(ranks)),
                ]),
                out,
            ))
        }
        14 => {
            let m = SetStartTime::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("time_start", pos(u64::from(m.time_start)))]),
                out,
            ))
        }
        15 => {
            let m = SetTeamInfo::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("squad_id", int(i64::from(m.squad_id))),
                    ("side_id", int(i64::from(m.side_id))),
                    ("side_name_hex", hex_v(trim_zeros(&m.side_name))),
                ]),
                out,
            ))
        }
        16 => {
            let m = PlayerRescued::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id_rescuer", int(i64::from(m.ship_id_rescuer))),
                    ("ship_id_rescuee", int(i64::from(m.ship_id_rescuee))),
                ]),
                out,
            ))
        }
        17 => {
            let m = Ballot::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    (
                        "ballot_text_hex",
                        hex_v(m.ballot_text.as_deref().unwrap_or_default()),
                    ),
                    ("ot_initiator", int(i64::from(m.ot_initiator))),
                    ("oid_initiator", int(i64::from(m.oid_initiator))),
                    ("ballot_id", int(i64::from(m.ballot_id))),
                    ("time_expiration", pos(u64::from(m.time_expiration))),
                    ("hide_to_leader", Value::Bool(m.hide_to_leader)),
                ]),
                out,
            ))
        }
        18 => {
            let m = CancelBallot::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("ballot_id", int(i64::from(m.ballot_id)))]),
                out,
            ))
        }
        19 => {
            let m = Vote::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ballot_id", int(i64::from(m.ballot_id))),
                    ("agree", Value::Bool(m.agree)),
                ]),
                out,
            ))
        }
        20 => {
            let m = ShipDelete::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("sdr", int(i64::from(m.sdr))),
                ]),
                out,
            ))
        }
        21 => {
            let m = RandomizeTeams::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![]), out))
        }
        23 => {
            let m = ChatMessage::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    (
                        "message_hex",
                        hex_v(m.message.as_deref().unwrap_or_default()),
                    ),
                    ("message_absent", Value::Bool(m.message.is_none())),
                    ("sid_sender", int(i64::from(m.sid_sender))),
                    ("chat_target", int(i64::from(m.chat_target))),
                    ("oid_recipient", int(i64::from(m.oid_recipient))),
                    ("voice_over", int(i64::from(m.voice_over))),
                    ("command_id", int(i64::from(m.command_id))),
                    ("b_object_model", Value::Bool(m.b_object_model)),
                    ("oid_target", int(i64::from(m.oid_target))),
                    ("ot_target", int(i64::from(m.ot_target))),
                ]),
                out,
            ))
        }
        24 => {
            let m = ShipUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let mut slots = Vec::new();
            slots.extend_from_slice(&m.orientation.raw());
            slots.extend_from_slice(&m.velocity.raw());
            slots.extend_from_slice(&[
                m.yaw_rate.raw() as u8,
                m.pitch_rate.raw() as u8,
                m.roll_rate.raw() as u8,
                m.power.raw(),
            ]);
            Ok((
                map_of(vec![
                    ("time", pos(u64::from(m.time))),
                    ("cookie", pos(u64::from(m.cookie))),
                    ("payload_time", pos(u64::from(m.payload_time))),
                    ("state_m", pos(u64::from(m.state_m))),
                    ("slots_hex", hex_v(&slots)),
                ]),
                out,
            ))
        }
        28 => {
            let m = TreasureSpawn::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("p0_bits", bits3_v(&m.p0)),
                    ("v0_bits", bits3_v(&m.v0)),
                    ("lifespan_bits", bits_v(m.lifespan)),
                    ("time0", pos(u64::from(m.time0))),
                    ("object_id", int(i64::from(m.object_id))),
                    ("treasure_id", int(i64::from(m.treasure_id))),
                    ("cluster_id", int(i64::from(m.cluster_id))),
                    ("amount", int(i64::from(m.amount))),
                    ("treasure_code", pos(u64::from(m.treasure_code))),
                    ("create_now", Value::Bool(m.create_now)),
                ]),
                out,
            ))
        }
        30 => {
            let m = DestroyTreasure::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("treasure_id", int(i64::from(m.treasure_id))),
                    ("sector_id", int(i64::from(m.sector_id))),
                ]),
                out,
            ))
        }
        31 => {
            let m = NewShipInstance::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let ship = m.ship();
            Ok((
                map_of(vec![
                    ("character_name_hex", hex_v(trim_zeros(&ship.name))),
                    ("hull_id", int(i64::from(ship.hull_id))),
                    ("ship_id", int(i64::from(ship.ship_id))),
                    ("side_id", int(i64::from(ship.side_id))),
                    ("pilot_type", pos(u64::from(ship.pilot_type))),
                ]),
                out,
            ))
        }
        33 => {
            let m = DropPart::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("et", int(i64::from(m.et))),
                    ("mount", pos(u64::from(m.mount))),
                ]),
                out,
            ))
        }
        34 => {
            let m = SwapPart::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("et_old", int(i64::from(m.et_old))),
                    ("mount_old", int(i64::from(m.mount_old))),
                    ("mount_new", int(i64::from(m.mount_new))),
                ]),
                out,
            ))
        }
        35 => {
            let m = Ping::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("time_client", pos(u64::from(m.time_client))),
                    ("time_server", pos(u64::from(m.time_server))),
                    ("fmg", int(i64::from(m.fmg))),
                ]),
                out,
            ))
        }
        other => panic!("no ids1_35 dispatch for {other}"),
    }
}

fn direction(entry: &CatalogEntry) -> &'static str {
    entry.direction.as_str()
}

#[test]
fn sheet_catalog_and_declarations_agree() {
    let corpus = corpus();
    let sheet = &corpus["ids1_35"];
    assert_eq!(sheet["schema"], "rs-ids1-35-sheet/1");

    // 30 ids, 29 with a C# codec (POSTER has none) and three inactive rows.
    let catalog = sheet["catalog"].as_array().expect("catalog");
    assert_eq!(catalog.len(), 30);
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
    assert_eq!(
        inactive, 3,
        "18 CANCEL_BALLOT, 27 POSTER, 31 NEW_SHIP_INSTANCE"
    );
    assert_eq!(
        CATALOG.iter().map(|e| e.id).collect::<Vec<_>>(),
        (1..=35)
            .filter(|id| *id != 26 && *id != 22 && *id != 25 && *id != 29 && *id != 32)
            .collect::<Vec<_>>()
    );

    // Every declared fixed region is covered exactly once by its own field list.
    let fixed_sizes: Vec<(
        u16,
        usize,
        &'static [allegiance_server::wire::schema::FieldDesc],
    )> = vec![
        (1, LogonRequest::FIXED_SIZE, LogonRequest::FIELDS),
        (2, LogonAck::FIXED_SIZE, LogonAck::FIELDS),
        (3, Logoff::FIXED_SIZE, Logoff::FIELDS),
        (4, BuyLoadoutRequest::FIXED_SIZE, BuyLoadoutRequest::FIELDS),
        (5, BuyLoadoutAck::FIXED_SIZE, BuyLoadoutAck::FIELDS),
        (6, ObjectSpotted::FIXED_SIZE, ObjectSpotted::FIELDS),
        (7, SetCluster::FIXED_SIZE, SetCluster::FIELDS),
        (8, DevCompleted::FIXED_SIZE, DevCompleted::FIELDS),
        (9, SetBriefingText::FIXED_SIZE, SetBriefingText::FIELDS),
        (10, PlayerInfo::FIXED_SIZE, PlayerInfo::FIELDS),
        (11, StaticMapInfo::FIXED_SIZE, StaticMapInfo::FIELDS),
        (
            12,
            ProjectileInstance::FIXED_SIZE,
            ProjectileInstance::FIELDS,
        ),
        (13, RankInfo::FIXED_SIZE, RankInfo::FIELDS),
        (14, SetStartTime::FIXED_SIZE, SetStartTime::FIELDS),
        (15, SetTeamInfo::FIXED_SIZE, SetTeamInfo::FIELDS),
        (16, PlayerRescued::FIXED_SIZE, PlayerRescued::FIELDS),
        (17, Ballot::FIXED_SIZE, Ballot::FIELDS),
        (18, CancelBallot::FIXED_SIZE, CancelBallot::FIELDS),
        (19, Vote::FIXED_SIZE, Vote::FIELDS),
        (20, ShipDelete::FIXED_SIZE, ShipDelete::FIELDS),
        (21, RandomizeTeams::FIXED_SIZE, RandomizeTeams::FIELDS),
        (23, ChatMessage::FIXED_SIZE, ChatMessage::FIELDS),
        (24, ShipUpdate::FIXED_SIZE, ShipUpdate::FIELDS),
        (
            27,
            allegiance_server::wire::messages_001_035::Poster::FIXED_SIZE,
            allegiance_server::wire::messages_001_035::Poster::FIELDS,
        ),
        (28, TreasureSpawn::FIXED_SIZE, TreasureSpawn::FIELDS),
        (30, DestroyTreasure::FIXED_SIZE, DestroyTreasure::FIELDS),
        (31, NewShipInstance::DECLARED_SIZE, NewShipInstance::FIELDS),
        (33, DropPart::FIXED_SIZE, DropPart::FIELDS),
        (34, SwapPart::FIXED_SIZE, SwapPart::FIELDS),
        (35, Ping::FIXED_SIZE, Ping::FIELDS),
    ];
    for (id, size, fields) in &fixed_sizes {
        layout_covers(*size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        let entry = CATALOG.iter().find(|e| e.id == *id).unwrap();
        // 31's var item is the ship body itself, so its catalogued minimum
        // length is the C# `FixedSize` (60) while the declared region is 8.
        let catalog_size = if *id == 31 { 60 } else { *size };
        assert_eq!(entry.fixed_size, catalog_size, "id {id} catalog size");
    }

    // The sheet's message table carries each coded id's declared fixed size and
    // literal bytes; POSTER (no codec) is a shape-only row.
    let messages = sheet["messages"].as_array().expect("messages");
    assert_eq!(messages.len(), 29);
    for row in messages {
        let id = row["id"].as_u64().unwrap() as u16;
        let expected = fixed_sizes
            .iter()
            .find(|(fixed, _, _)| *fixed == id)
            .unwrap();
        let expected_size = if id == 31 { 60 } else { expected.1 };
        assert_eq!(row["fixedSize"].as_u64().unwrap() as usize, expected_size);
        let bytes = unhex(row["hex"].as_str().unwrap());
        assert_eq!(sha256(&bytes), row["sha256"].as_str().unwrap());
        let header_fmid = u16::from_le_bytes([bytes[2], bytes[3]]);
        assert_eq!(u64::from(header_fmid), u64::from(id));
    }
    let shape = sheet["shape"].as_array().expect("shape");
    assert_eq!(shape.len(), 1);
    assert_eq!(shape[0]["id"].as_u64().unwrap(), 27);
    assert_eq!(shape[0]["fixedSize"].as_u64().unwrap(), 36);
    assert!(shape[0]["codec"].is_null());
}

#[test]
fn every_sheet_row_matches_the_csharp_outcome() {
    let corpus = corpus();
    let rows = corpus["ids1_35"]["decode"].as_array().expect("decode rows");
    assert!(rows.len() >= 150, "sheet rows: {}", rows.len());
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
    assert!(accepts >= 40, "accept rows: {accepts}");
}

/// Brief item 4: per message family one flipped field byte and one truncated
/// tail, each named by ID, field and byte offset. The production diagnostics
/// (`field_name_at` / `describe_difference`) supply the names.
#[test]
fn negative_controls_name_the_flipped_field_and_offset() {
    let corpus = corpus();
    let sheet = &corpus["ids1_35"];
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

    // (id, field, offset, flip mask) — one flipped *field* byte per family.
    let flips: &[(u16, &str, usize, u8)] = &[
        (2, "time_server", 8, 0x01),   // logon family
        (4, "flags", 8, 0x02),         // loadout family
        (7, "state_m", 8, 0x01),       // ship-record family
        (10, "money", 36, 0x01),       // player family
        (15, "side_id", 8, 0x01),      // team-info family
        (20, "sdr", 8, 0x01),          // delete family
        (23, "chat_target", 12, 0x01), // chat family
        (28, "amount", 42, 0x01),      // treasure family
        (33, "et", 6, 0x01),           // part family
        (35, "time_client", 4, 0x01),  // ping family
    ];
    for &(id, field, offset, mask) in flips {
        let bytes = typical(id);
        let mut altered = bytes.clone();
        altered[offset] ^= mask;
        // The decode must still accept (the byte is a value, not a length) and
        // the difference must be named at exactly that field/offset.
        let declared = CATALOG.iter().find(|e| e.id == id).unwrap();
        let fields = match id {
            2 => LogonAck::FIELDS,
            4 => BuyLoadoutRequest::FIELDS,
            7 => SetCluster::FIELDS,
            10 => PlayerInfo::FIELDS,
            15 => SetTeamInfo::FIELDS,
            20 => ShipDelete::FIELDS,
            23 => ChatMessage::FIELDS,
            28 => TreasureSpawn::FIELDS,
            33 => DropPart::FIELDS,
            35 => Ping::FIELDS,
            _ => unreachable!(),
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
        (1, "LOGONREQ"),
        (4, "BUY_LOADOUT"),
        (7, "SET_CLUSTER"),
        (10, "PLAYERINFO"),
        (15, "SET_TEAM_INFO"),
        (23, "CHATMESSAGE"),
        (28, "TREASURE"),
        (35, "PING"),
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
    assert_eq!(field_name_at(SetCluster::FIELDS, 8), Some("state_m"));
    assert_eq!(field_name_at(SetCluster::FIELDS, 0), Some("cbmsg"));
    assert_eq!(field_name_at(Ping::FIELDS, Ping::FIXED_SIZE), None);
}

#[test]
fn unchanged_client_frames_decode_and_reencode_identically() {
    let path =
        root().join("tests/Allegiance.Server.Rust.Tests/fixtures/wire-1-35-client-frames.json");
    let capture: Value = serde_json::from_slice(&fs::read(&path).expect("client frame capture"))
        .expect("client frame capture json");
    assert_eq!(capture["source"], "rs-h05b-config-boot-inbound-journal");
    let frames = capture["frames"].as_array().expect("frames");
    assert!(!frames.is_empty(), "the capture must carry frames");
    let mut ids = Vec::new();
    for frame in frames {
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
    }
    // The capture exercises the client direction of the logon, chat, ping,
    // ship-update and loadout families.
    for required in [1u16, 24, 35] {
        assert!(ids.contains(&required), "capture carries fmid {required}");
    }
}
