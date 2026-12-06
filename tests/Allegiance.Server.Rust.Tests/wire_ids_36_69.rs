//! RS-H12: wire ids 36–69 against the independent C# oracle sheet in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids36_69`).
//!
//! The sheet is produced by the shipped C# codecs (`tools/rs-oracle/schema/`),
//! never by this code. For every id the sheet carries the typical literal
//! bytes, the decode values, the SHA-256 of the re-encoded message, and the
//! exact refusal class+message of the truncated, wrong-`fmid`, wrong-`cbmsg`
//! and shifted/odd-stride var-item rows; this test dispatches every row
//! through the Rust declaration and requires the same outcome, the same values
//! and the same re-encoded bytes.
//!
//! The real-traffic replay (`fixtures/wire-36-69-server-frames.json`) is a
//! real both-direction capture from a running C# server: the RS-H05b
//! config-boot recorder (`tools/rs-oracle/runner record --script rotation
//! --capture-s2c`, journal switch `ALLEGIANCE_INBOUND_JOURNAL`) — inbound
//! client frames from the tape, outbound server frames through the existing
//! P603 `_testSendCapture` seam; every frame decodes and re-encodes to the
//! same bytes.

use allegiance_server::wire::messages_036_069::{
    AutoAccept, BucketDonate, BucketStatus, CATALOG, ChangeTeamCiv, DelPositionReq, DockedClient,
    DockedNotify, ForceTeamReady, GameOver, GameOverPlayers, LockLobby, LockSides, MissionDef,
    MissionStage, MoneyChange, PlayerDonate, PlayerReady, PositionAck, PositionReq,
    PositionReqBroadcast, SideInactive, StationCapture, StationDestroyed, StationsUpdate,
    TeamReady, UrlRoot, missiondef_offsets,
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
        37 => {
            let m = MissionStage::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("stage", int(i64::from(m.stage)))]), out))
        }
        38 => {
            let m = MissionDef::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let (conquest, territory, flags, artifacts, kills) = m.goals();
            Ok((
                map_of(vec![
                    ("sz_igc_static_file_hex", hex_v(m.sz_igc_static_file())),
                    ("ver_igc_core", int(i64::from(m.ver_igc_core()))),
                    ("dw_cookie", pos(u64::from(m.dw_cookie()))),
                    (
                        "i_side_mission_owner",
                        int(i64::from(m.i_side_mission_owner())),
                    ),
                    ("stage", int(i64::from(m.stage()))),
                    ("allow_friendly_fire", Value::Bool(m.allow_friendly_fire())),
                    ("allow_allied_viz", Value::Bool(m.allow_allied_viz())),
                    ("b_lock_game_open", Value::Bool(m.b_lock_game_open())),
                    ("team_money_bits", pos(u64::from(m.team_money_bits()))),
                    ("game_length_bits", pos(u64::from(m.game_length_bits()))),
                    ("conquest_percentage", int(i64::from(conquest))),
                    ("territory_percentage", int(i64::from(territory))),
                    ("goal_flags", int(i64::from(flags))),
                    ("goal_artifacts", int(i64::from(artifacts))),
                    ("team_kills", int(i64::from(kills))),
                    ("time_start", pos(u64::from(m.time_start()))),
                    ("i_lives", int(i64::from(m.i_lives()))),
                    ("n_teams", int(i64::from(m.n_teams()))),
                    (
                        "rg_civ_id",
                        arr(m.rg_civ_id().iter().map(|v| int(i64::from(*v))).collect()),
                    ),
                    (
                        "rg_ship_id_leaders",
                        arr(m
                            .rg_ship_id_leaders()
                            .iter()
                            .map(|v| int(i64::from(*v)))
                            .collect()),
                    ),
                    (
                        "rgc_players",
                        arr(m.rgc_players().iter().map(|v| pos(u64::from(*v))).collect()),
                    ),
                    (
                        "rgf_auto_accept",
                        arr(m
                            .rgf_auto_accept()
                            .iter()
                            .map(|b| Value::Bool(*b))
                            .collect()),
                    ),
                    (
                        "rgf_ready",
                        arr(m.rgf_ready().iter().map(|b| Value::Bool(*b)).collect()),
                    ),
                    (
                        "rgf_force_ready",
                        arr(m
                            .rgf_force_ready()
                            .iter()
                            .map(|b| Value::Bool(*b))
                            .collect()),
                    ),
                    (
                        "rgf_active",
                        arr(m.rgf_active().iter().map(|b| Value::Bool(*b)).collect()),
                    ),
                    (
                        "rgf_allies",
                        arr(m.rgf_allies().iter().map(|v| int(i64::from(*v))).collect()),
                    ),
                    ("i_min_rank", int(i64::from(m.i_min_rank()))),
                    ("i_max_rank", int(i64::from(m.i_max_rank()))),
                    (
                        "n_min_players_per_team",
                        pos(u64::from(m.n_min_players_per_team())),
                    ),
                    (
                        "n_max_players_per_team",
                        pos(u64::from(m.n_max_players_per_team())),
                    ),
                    (
                        "n_total_max_players_per_game",
                        int(i64::from(m.n_total_max_players_per_game())),
                    ),
                ]),
                out,
            ))
        }
        39 => {
            let m = PositionReq::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("side_id", int(i64::from(m.side_id())))]), out))
        }
        40 => {
            let m = PositionReqBroadcast::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id()))),
                    ("side_id", int(i64::from(m.side_id()))),
                ]),
                out,
            ))
        }
        41 => {
            let m = PositionAck::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("side_id", int(i64::from(m.side_id))),
                    ("f_accepted", Value::Bool(m.f_accepted)),
                ]),
                out,
            ))
        }
        42 => {
            let m = DelPositionReq::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("side_id", int(i64::from(m.side_id))),
                    ("reason", int(i64::from(m.reason))),
                ]),
                out,
            ))
        }
        43 => {
            let m = LockLobby::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("f_lock", Value::Bool(m.f_lock))]), out))
        }
        44 => {
            let m = LockSides::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("f_lock", Value::Bool(m.f_lock))]), out))
        }
        45 => {
            let m = PlayerReady::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("f_ready", Value::Bool(m.f_ready)),
                    ("ship_id", int(i64::from(m.ship_id))),
                ]),
                out,
            ))
        }
        46 => {
            let m = TeamReady::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("f_ready", Value::Bool(m.f_ready)),
                ]),
                out,
            ))
        }
        47 => {
            let m = ForceTeamReady::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("f_force_ready", Value::Bool(m.f_force_ready)),
                ]),
                out,
            ))
        }
        48 => {
            let m = DockedClient::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("station_id", int(i64::from(m.station_id)))]),
                out,
            ))
        }
        51 => {
            let m = ChangeTeamCiv::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("civ_id", int(i64::from(m.civ_id))),
                    ("random", Value::Bool(m.random)),
                ]),
                out,
            ))
        }
        52 => {
            let m = AutoAccept::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("f_auto_accept", Value::Bool(m.f_auto_accept)),
                ]),
                out,
            ))
        }
        57 => {
            let m = StationsUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let entries = m
                .entries()
                .map(|e| {
                    arr(vec![
                        int(i64::from(e.station_id)),
                        pos(u64::from(e.bp_hull_fraction)),
                        pos(u64::from(e.bp_shield_fraction)),
                    ])
                })
                .collect();
            Ok((map_of(vec![("entries", arr(entries))]), out))
        }
        58 => {
            let m = StationCapture::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("station_id", int(i64::from(m.station_id))),
                    ("sid_old", int(i64::from(m.sid_old))),
                    ("sid_new", int(i64::from(m.sid_new))),
                    ("ship_id_credit", int(i64::from(m.ship_id_credit))),
                ]),
                out,
            ))
        }
        59 => {
            let m = StationDestroyed::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("station_id", int(i64::from(m.station_id))),
                    ("launcher", int(i64::from(m.launcher))),
                ]),
                out,
            ))
        }
        60 => {
            let m = MoneyChange::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("d_money", int(i64::from(m.d_money))),
                    ("sid_to", int(i64::from(m.sid_to))),
                    ("sid_from", int(i64::from(m.sid_from))),
                ]),
                out,
            ))
        }
        61 => {
            let m = DockedNotify::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![("station_id", int(i64::from(m.station_id)))]),
                out,
            ))
        }
        62 => {
            let m = GameOver::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let sides = m
                .sides
                .iter()
                .map(|s| {
                    arr(vec![
                        hex_v(chomp_zeros(&s.side_name)),
                        int(i64::from(s.civ_id)),
                        bits_v(s.color_r),
                        bits_v(s.color_g),
                        bits_v(s.color_b),
                        bits_v(s.color_a),
                        int(i64::from(s.c_kills)),
                        int(i64::from(s.c_deaths)),
                        int(i64::from(s.c_ejections)),
                        int(i64::from(s.c_base_kills)),
                        int(i64::from(s.c_base_captures)),
                        int(i64::from(s.c_flags)),
                        int(i64::from(s.c_artifacts)),
                    ])
                })
                .collect();
            Ok((
                map_of(vec![
                    ("sides", arr(sides)),
                    ("side_winner", int(i64::from(m.side_winner))),
                    ("num_sides", pos(u64::from(m.num_sides))),
                    ("eject_pods", Value::Bool(m.eject_pods)),
                    ("gameover_message_hex", hex_v(m.gameover_message())),
                    ("message_absent", Value::Bool(m.gameover_message.is_none())),
                ]),
                out,
            ))
        }
        63 => {
            let m = GameOverPlayers::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let entries = m
                .entries()
                .map(|e| {
                    arr(vec![
                        hex_v(chomp_zeros(&e.character_name)),
                        int(i64::from(e.side_id)),
                        int(i64::from(e.rank)),
                        bits_v(e.score),
                        int(i64::from(e.kills)),
                        int(i64::from(e.deaths)),
                        int(i64::from(e.ejections)),
                        int(i64::from(e.rescues)),
                        int(i64::from(e.base_kills)),
                        int(i64::from(e.base_captures)),
                        int(i64::from(e.artifacts)),
                        int(i64::from(e.flags)),
                        int(i64::from(e.assists)),
                        bits_v(e.time_played),
                    ])
                })
                .collect();
            Ok((map_of(vec![("entries", arr(entries))]), out))
        }
        64 => {
            let m = BucketDonate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("money_given", int(i64::from(m.money_given))),
                    ("i_bucket", int(i64::from(m.i_bucket))),
                ]),
                out,
            ))
        }
        65 => {
            let m = BucketStatus::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("time_total", pos(u64::from(m.time_total))),
                    ("side_id", int(i64::from(m.side_id))),
                    ("money_total", int(i64::from(m.money_total))),
                    ("i_bucket", int(i64::from(m.i_bucket))),
                ]),
                out,
            ))
        }
        67 => {
            let m = PlayerDonate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("money_given", int(i64::from(m.money_given))),
                    ("ship_id", int(i64::from(m.ship_id))),
                ]),
                out,
            ))
        }
        68 => {
            let m = SideInactive::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("b_active", Value::Bool(m.b_active)),
                    ("b_change_aet", Value::Bool(m.b_change_aet)),
                    ("b_aet", Value::Bool(m.b_aet)),
                ]),
                out,
            ))
        }
        other => panic!("no ids36_69 dispatch for {other}"),
    }
}

fn direction(entry: &allegiance_server::wire::messages_001_035::CatalogEntry) -> &'static str {
    entry.direction.as_str()
}

#[test]
fn sheet_catalog_and_declarations_agree() {
    let corpus = corpus();
    let sheet = &corpus["ids36_69"];
    assert_eq!(sheet["schema"], "rs-ids36-69-sheet/1");

    // 26 ids: 25 with a C# codec and URLROOT (36) shape-only/inactive.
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
    assert_eq!(inactive, 1, "36 URLROOT is the only inactive row");
    assert_eq!(
        CATALOG.iter().map(|e| e.id).collect::<Vec<_>>(),
        vec![
            36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 51, 52, 57, 58, 59, 60, 61, 62, 63,
            64, 65, 67, 68
        ]
    );

    // Every declared fixed region is covered exactly once by its own field list.
    let fixed_sizes: Vec<(u16, usize, &'static [FieldDesc])> = vec![
        (36, UrlRoot::FIXED_SIZE, UrlRoot::FIELDS),
        (37, MissionStage::FIXED_SIZE, MissionStage::FIELDS),
        (38, MissionDef::FIXED_SIZE, MissionDef::FIELDS),
        (39, PositionReq::FIXED_SIZE, PositionReq::FIELDS),
        (
            40,
            PositionReqBroadcast::FIXED_SIZE,
            PositionReqBroadcast::FIELDS,
        ),
        (41, PositionAck::FIXED_SIZE, PositionAck::FIELDS),
        (42, DelPositionReq::FIXED_SIZE, DelPositionReq::FIELDS),
        (43, LockLobby::FIXED_SIZE, LockLobby::FIELDS),
        (44, LockSides::FIXED_SIZE, LockSides::FIELDS),
        (45, PlayerReady::FIXED_SIZE, PlayerReady::FIELDS),
        (46, TeamReady::FIXED_SIZE, TeamReady::FIELDS),
        (47, ForceTeamReady::FIXED_SIZE, ForceTeamReady::FIELDS),
        (48, DockedClient::FIXED_SIZE, DockedClient::FIELDS),
        (51, ChangeTeamCiv::FIXED_SIZE, ChangeTeamCiv::FIELDS),
        (52, AutoAccept::FIXED_SIZE, AutoAccept::FIELDS),
        (57, StationsUpdate::FIXED_SIZE, StationsUpdate::FIELDS),
        (58, StationCapture::FIXED_SIZE, StationCapture::FIELDS),
        (59, StationDestroyed::FIXED_SIZE, StationDestroyed::FIELDS),
        (60, MoneyChange::FIXED_SIZE, MoneyChange::FIELDS),
        (61, DockedNotify::FIXED_SIZE, DockedNotify::FIELDS),
        (62, GameOver::FIXED_SIZE, GameOver::FIELDS),
        (63, GameOverPlayers::FIXED_SIZE, GameOverPlayers::FIELDS),
        (64, BucketDonate::FIXED_SIZE, BucketDonate::FIELDS),
        (65, BucketStatus::FIXED_SIZE, BucketStatus::FIELDS),
        (67, PlayerDonate::FIXED_SIZE, PlayerDonate::FIELDS),
        (68, SideInactive::FIXED_SIZE, SideInactive::FIELDS),
    ];
    for (id, size, fields) in &fixed_sizes {
        layout_covers(*size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        let entry = CATALOG.iter().find(|e| e.id == *id).unwrap();
        assert_eq!(entry.fixed_size, *size, "id {id} catalog size");
    }

    // The sheet's message table carries each coded id's declared fixed size and
    // literal bytes; URLROOT (no codec) is a shape-only row.
    let messages = sheet["messages"].as_array().expect("messages");
    assert_eq!(messages.len(), 25);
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
    assert_eq!(shape[0]["id"].as_u64().unwrap(), 36);
    assert_eq!(shape[0]["fixedSize"].as_u64().unwrap(), 8);
    assert!(shape[0]["codec"].is_null());

    // The declared offsets the P29 probe pinned are the ones this module uses.
    assert_eq!(missiondef_offsets::SZ_IGC_STATIC_FILE, 69);
    assert_eq!(missiondef_offsets::BITFIELDS, 112);
    assert_eq!(missiondef_offsets::LEADERS, 814);
    assert_eq!(missiondef_offsets::RGC_PLAYERS, 826);
    assert_eq!(missiondef_offsets::FIXED_SIZE, 864);
}

#[test]
fn every_sheet_row_matches_the_csharp_outcome() {
    let corpus = corpus();
    let rows = corpus["ids36_69"]["decode"]
        .as_array()
        .expect("decode rows");
    assert!(rows.len() >= 120, "sheet rows: {}", rows.len());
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
    assert!(accepts >= 35, "accept rows: {accepts}");
}

/// Brief item 4: per message family one flipped field byte and one truncated
/// tail, each named by ID, field and byte offset. The production diagnostics
/// (`field_name_at` / `describe_difference`) supply the names; the STATIONS_UPDATE
/// flip lives inside the var blob, so its diagnostic table extends the message's
/// declared slots with the record fields at the blob's address.
#[test]
fn negative_controls_name_the_flipped_field_and_offset() {
    let corpus = corpus();
    let sheet = &corpus["ids36_69"];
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
        (37, "stage", 4, 0x01),             // mission family
        (39, "side_id", 4, 0x01),           // side-join family
        (43, "f_lock", 4, 0x01),            // lobby-control family
        (46, "side_id", 4, 0x01),           // ready family
        (51, "civ_id", 6, 0x01),            // team-civ family
        (52, "f_auto_accept", 6, 0x01),     // auto-accept family
        (57, "bp_hull_fraction", 10, 0x01), // stations family (inside the blob)
        (58, "sid_old", 6, 0x01),           // station-events family
        (60, "d_money", 4, 0x01),           // economy family
        (61, "station_id", 4, 0x01),        // dock family
        (62, "side_winner", 368, 0x01),     // game-over family
        (68, "side_id", 4, 0x01),           // roster family
    ];
    for &(id, field, offset, mask) in flips {
        let bytes = typical(id);
        let mut altered = bytes.clone();
        altered[offset] ^= mask;
        let declared = CATALOG.iter().find(|e| e.id == id).unwrap();
        // The STATIONS_UPDATE flip is inside the var blob: name it with the
        // record fields laid over the blob's address (the message's own slots
        // do not cover blob bytes).
        let stations_fields = [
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
                name: "entries",
                offset: 4,
                width: 4,
                kind: Kind::VarSlot,
            },
            FieldDesc {
                name: "bp_hull_fraction",
                offset: 10,
                width: 1,
                kind: Kind::U8,
            },
        ];
        let fields: &[FieldDesc] = if id == 57 {
            &stations_fields
        } else {
            match id {
                37 => MissionStage::FIELDS,
                39 => PositionReq::FIELDS,
                43 => LockLobby::FIELDS,
                46 => TeamReady::FIELDS,
                51 => ChangeTeamCiv::FIELDS,
                52 => AutoAccept::FIELDS,
                58 => StationCapture::FIELDS,
                60 => MoneyChange::FIELDS,
                61 => DockedNotify::FIELDS,
                62 => GameOver::FIELDS,
                68 => SideInactive::FIELDS,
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
        (37, "MISSION_STAGE"),
        (39, "POSITIONREQ"),
        (43, "LOCK_LOBBY"),
        (46, "TEAM_READY"),
        (51, "CHANGE_TEAM_CIV"),
        (52, "AUTO_ACCEPT"),
        (57, "STATIONS_UPDATE"),
        (58, "STATION_CAPTURE"),
        (60, "MONEY_CHANGE"),
        (61, "DOCKED"),
        (62, "GAME_OVER"),
        (68, "SIDE_INACTIVE"),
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
    assert_eq!(field_name_at(MoneyChange::FIELDS, 4), Some("d_money"));
    assert_eq!(field_name_at(MoneyChange::FIELDS, 0), Some("cbmsg"));
    assert_eq!(
        field_name_at(TeamReady::FIELDS, TeamReady::FIXED_SIZE),
        None
    );
}

#[test]
fn real_traffic_frames_decode_and_reencode_identically() {
    let path =
        root().join("tests/Allegiance.Server.Rust.Tests/fixtures/wire-36-69-server-frames.json");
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
    // The rotation recording reaches both directions of this range: the bots'
    // inbound POSITIONREQ(39) and the server's outbound mission/station/
    // economy/game-over frames.
    for required in [37u16, 38, 39, 46, 57, 61, 62, 63, 65] {
        assert!(ids.contains(&required), "capture carries fmid {required}");
    }
    assert!(directions.contains(&"c2s"), "capture carries client frames");
    assert!(directions.contains(&"s2c"), "capture carries server frames");
}
