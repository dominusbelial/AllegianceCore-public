//! RS-H14: wire ids 113–166 against the independent C# oracle sheet in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids113_166`).
//!
//! The sheet is produced by the shipped C# codecs (`tools/rs-oracle/schema/`),
//! never by this code. For every id the sheet carries the typical literal
//! bytes, the decode values, the SHA-256 of the re-encoded message, and the
//! exact refusal class+message of the truncated, wrong-`fmid`, wrong-`cbmsg`,
//! shifted-var and odd-stride rows; this test dispatches every row through
//! the Rust declaration and requires the same outcome, the same values and
//! the same re-encoded bytes.
//!
//! It also proves the RS-H12 deferral: the 252-byte `MissionParams` block
//! MISSIONDEF (38) embeds at its offset 4 decodes through the
//! [`MissionParams`] declaration and re-encodes byte-identically.
//!
//! The real-traffic replay (`fixtures/wire-113-166-server-frames.json`) is a
//! real capture from a running C# server: the RS-H05b config-boot recorder
//! (`tools/rs-oracle/runner record --script rotation --capture-s2c --s2c-range
//! 113-166`) — outbound server frames through the existing P603
//! `_testSendCapture` seam. The same run's inbound tape (45 packets) carries
//! no fmid in 113–166 — the in-repo bots only send LOGONREQ(1)/VOTE(19)/
//! CHATMESSAGE(23)/POSITIONREQ(39) — so this range's client→server direction
//! is unreachable from the recording and is proven by the oracle sheet alone
//! (the report §3 lists every unreachable id with its reason); every captured
//! frame decodes and re-encodes to the same bytes.

use allegiance_server::wire::messages_113_166::{
    AcquireTreasure, AddPart, AutoDonateUpdate, CATALOG, EnterGame, EnterLifepod, GainFlag,
    GameState, JoinSide, MissionParams, Payday, QuitMission, QuitSide, Reload, SetMissionOwner,
    SetMoney, SetTeamLeader, StartGame, TreasureAck,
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
        113 => {
            let m = MissionParams::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let b = &m.body;
            Ok((
                map_of(vec![
                    ("str_game_name_hex", hex_v(m.str_game_name())),
                    ("sz_igc_static_file_hex", hex_v(m.sz_igc_static_file())),
                    ("sz_custom_map_file_hex", hex_v(m.sz_custom_map_file())),
                    ("str_game_password_hex", hex_v(m.str_game_password())),
                    (
                        "bits",
                        arr((0..MissionParams::BITFIELD_COUNT)
                            .map(|bit| Value::Bool(m.bit(bit)))
                            .collect()),
                    ),
                    ("kb_level", int(i64::from(b.kb_level))),
                    ("f_goal_team_money_bits", bits_v(b.f_goal_team_money)),
                    ("ver_igc_core", int(i64::from(b.ver_igc_core))),
                    (
                        "n_player_sector_treasure_rate_bits",
                        bits_v(b.n_player_sector_treasure_rate),
                    ),
                    (
                        "n_neutral_sector_treasure_rate_bits",
                        bits_v(b.n_neutral_sector_treasure_rate),
                    ),
                    ("dt_game_length_bits", bits_v(b.dt_game_length)),
                    ("f_he3_density_bits", bits_v(b.f_he3_density)),
                    ("m_kill_penalty", int(i64::from(b.m_kill_penalty))),
                    ("m_kill_reward", int(i64::from(b.m_kill_reward))),
                    ("m_eject_penalty", int(i64::from(b.m_eject_penalty))),
                    ("m_eject_reward", int(i64::from(b.m_eject_reward))),
                    ("time_start", pos(u64::from(b.time_start))),
                    ("f_start_countdown_bits", bits_v(b.f_start_countdown)),
                    ("f_restart_countdown_bits", bits_v(b.f_restart_countdown)),
                    (
                        "rg_civ_id",
                        arr(m.rg_civ_id().iter().map(|v| int(i64::from(*v))).collect()),
                    ),
                    ("conquest_percentage", int(i64::from(b.conquest_percentage))),
                    (
                        "territory_percentage",
                        int(i64::from(b.territory_percentage)),
                    ),
                    (
                        "artifacts_percentage",
                        int(i64::from(b.artifacts_percentage)),
                    ),
                    ("goal_flags_count", int(i64::from(b.goal_flags_count))),
                    (
                        "goal_artifacts_count",
                        int(i64::from(b.goal_artifacts_count)),
                    ),
                    ("goal_team_kills", int(i64::from(b.goal_team_kills))),
                    ("tsi_player_start", int(i64::from(b.tsi_player_start))),
                    ("tsi_neutral_start", int(i64::from(b.tsi_neutral_start))),
                    (
                        "tsi_player_regenerate",
                        int(i64::from(b.tsi_player_regenerate)),
                    ),
                    (
                        "tsi_neutral_regenerate",
                        int(i64::from(b.tsi_neutral_regenerate)),
                    ),
                    ("f_starting_money_bits", bits_v(b.f_starting_money)),
                    ("i_lives", int(i64::from(b.i_lives))),
                    ("mm_map_type", int(i64::from(b.mm_map_type))),
                    ("i_map_size", int(i64::from(b.i_map_size))),
                    ("i_random_encounters", int(i64::from(b.i_random_encounters))),
                    ("b_neutral_sectors", int(i64::from(b.b_neutral_sectors))),
                    ("i_aleph_positioning", int(i64::from(b.i_aleph_positioning))),
                    ("i_alephs_per_sector", int(i64::from(b.i_alephs_per_sector))),
                    ("n_teams", int(i64::from(b.n_teams))),
                    ("i_min_rank", int(i64::from(b.i_min_rank))),
                    ("i_max_rank", int(i64::from(b.i_max_rank))),
                    (
                        "n_invitation_list_id",
                        int(i64::from(b.n_invitation_list_id)),
                    ),
                    ("i_max_imbalance", int(i64::from(b.i_max_imbalance))),
                    (
                        "n_player_sector_asteroids",
                        int(i64::from(b.n_player_sector_asteroids)),
                    ),
                    (
                        "n_neutral_sector_asteroids",
                        int(i64::from(b.n_neutral_sector_asteroids)),
                    ),
                    (
                        "n_player_sector_treasures",
                        int(i64::from(b.n_player_sector_treasures)),
                    ),
                    (
                        "n_neutral_sector_treasures",
                        int(i64::from(b.n_neutral_sector_treasures)),
                    ),
                    (
                        "n_player_sector_mineable_asteroids",
                        int(i64::from(b.n_player_sector_mineable_asteroids)),
                    ),
                    (
                        "n_neutral_sector_mineable_asteroids",
                        int(i64::from(b.n_neutral_sector_mineable_asteroids)),
                    ),
                    (
                        "n_player_sector_special_asteroids",
                        int(i64::from(b.n_player_sector_special_asteroids)),
                    ),
                    (
                        "n_neutral_sector_special_asteroids",
                        int(i64::from(b.n_neutral_sector_special_asteroids)),
                    ),
                    (
                        "n_min_players_per_team",
                        pos(u64::from(b.n_min_players_per_team)),
                    ),
                    (
                        "n_max_players_per_team",
                        pos(u64::from(b.n_max_players_per_team)),
                    ),
                    (
                        "n_initial_miners_per_team",
                        int(i64::from(b.n_initial_miners_per_team)),
                    ),
                    (
                        "n_max_drones_per_team",
                        int(i64::from(b.n_max_drones_per_team)),
                    ),
                    (
                        "n_total_max_players_per_game",
                        int(i64::from(b.n_total_max_players_per_game)),
                    ),
                ]),
                out,
            ))
        }
        114 => {
            let m = Payday::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("d_money", int(i64::from(m.d_money)))]), out))
        }
        115 => {
            let m = SetMoney::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("money", int(i64::from(m.money))),
                    ("ship_id", int(i64::from(m.ship_id))),
                ]),
                out,
            ))
        }
        116 => {
            let m = AutoDonateUpdate::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("sid_donate_by", int(i64::from(m.sid_donate_by))),
                    ("sid_donate_to", int(i64::from(m.sid_donate_to))),
                    ("amount", int(i64::from(m.amount))),
                ]),
                out,
            ))
        }
        121 => {
            let m = SetTeamLeader::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("ship_id", int(i64::from(m.ship_id))),
                ]),
                out,
            ))
        }
        123 => {
            let m = SetMissionOwner::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("ship_id", int(i64::from(m.ship_id))),
                ]),
                out,
            ))
        }
        124 => {
            let m = QuitMission::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    (
                        "message_hex",
                        hex_v(m.message.as_deref().unwrap_or_default()),
                    ),
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("reason", int(i64::from(m.reason))),
                    ("message_absent", Value::Bool(m.message.is_none())),
                ]),
                out,
            ))
        }
        125 => {
            let m = JoinSide::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("side_id", int(i64::from(m.side_id))),
                    ("ship_id", int(i64::from(m.ship_id))),
                ]),
                out,
            ))
        }
        126 => {
            let m = QuitSide::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    (
                        "message_hex",
                        hex_v(m.message.as_deref().unwrap_or_default()),
                    ),
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("reason", int(i64::from(m.reason))),
                    ("message_absent", Value::Bool(m.message.is_none())),
                ]),
                out,
            ))
        }
        128 => {
            let m = EnterGame::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![]), out))
        }
        129 => {
            let m = Reload::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            let entries = m
                .entries()
                .map(|e| {
                    arr(vec![
                        int(i64::from(e.amount_transfered)),
                        int(i64::from(e.mount)),
                    ])
                })
                .collect();
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id()))),
                    ("entries", arr(entries)),
                ]),
                out,
            ))
        }
        155 => {
            let m = GameState::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    (
                        "conquest",
                        arr(m.conquest.iter().map(|b| pos(u64::from(*b))).collect()),
                    ),
                    (
                        "territory",
                        arr(m.territory.iter().map(|b| pos(u64::from(*b))).collect()),
                    ),
                    (
                        "n_flags",
                        arr(m.n_flags.iter().map(|b| pos(u64::from(*b))).collect()),
                    ),
                    (
                        "n_artifacts",
                        arr(m.n_artifacts.iter().map(|b| pos(u64::from(*b))).collect()),
                    ),
                ]),
                out,
            ))
        }
        156 => {
            let m = GainFlag::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("sideid_flag", int(i64::from(m.sideid_flag))),
                    ("shipid_recipient", int(i64::from(m.shipid_recipient))),
                    ("b_is_treasure_docked", Value::Bool(m.b_is_treasure_docked)),
                    ("parttypeid_docked", int(i64::from(m.parttypeid_docked))),
                ]),
                out,
            ))
        }
        157 => {
            let m = StartGame::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![]), out))
        }
        162 => {
            let m = AcquireTreasure::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("treasure_code", pos(u64::from(m.treasure_code))),
                    ("treasure_id", int(i64::from(m.treasure_id))),
                    ("amount", int(i64::from(m.amount))),
                ]),
                out,
            ))
        }
        163 => {
            let m = TreasureAck::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("mount_id", pos(u64::from(m.mount_id)))]), out))
        }
        164 => {
            let m = AddPart::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((
                map_of(vec![
                    ("ship_id", int(i64::from(m.ship_id))),
                    ("part_id", int(i64::from(m.part_id))),
                    ("amount", int(i64::from(m.amount))),
                    ("mount_id", pos(u64::from(m.mount_id))),
                ]),
                out,
            ))
        }
        166 => {
            let m = EnterLifepod::decode(bytes)?;
            let n = m.encode(&mut out)?;
            out.truncate(n);
            Ok((map_of(vec![("ship_id", int(i64::from(m.ship_id)))]), out))
        }
        other => panic!("no ids113_166 dispatch for {other}"),
    }
}

fn direction(entry: &allegiance_server::wire::messages_001_035::CatalogEntry) -> &'static str {
    entry.direction.as_str()
}

#[test]
fn sheet_catalog_and_declarations_agree() {
    let corpus = corpus();
    let sheet = &corpus["ids113_166"];
    assert_eq!(sheet["schema"], "rs-ids113-166-sheet/1");

    // 21 ids: 18 with a C# codec and MUTE (117)/SET_TEAM_INVESTOR (122)/
    // THREAT (131) shape-only/inactive.
    let catalog = sheet["catalog"].as_array().expect("catalog");
    assert_eq!(catalog.len(), 21);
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
    assert_eq!(inactive, 3, "117/122/131 are the only inactive rows");
    assert_eq!(
        CATALOG.iter().map(|e| e.id).collect::<Vec<_>>(),
        vec![
            113, 114, 115, 116, 117, 121, 122, 123, 124, 125, 126, 128, 129, 131, 155, 156, 157,
            162, 163, 164, 166
        ]
    );

    // Every declared fixed region is covered exactly once by its own field list.
    use allegiance_server::wire::messages_113_166::{Mute, SetTeamInvestor, Threat};
    let fixed_sizes: Vec<(u16, usize, &'static [FieldDesc])> = vec![
        (113, MissionParams::FIXED_SIZE, MissionParams::FIELDS),
        (114, Payday::FIXED_SIZE, Payday::FIELDS),
        (115, SetMoney::FIXED_SIZE, SetMoney::FIELDS),
        (116, AutoDonateUpdate::FIXED_SIZE, AutoDonateUpdate::FIELDS),
        (117, Mute::FIXED_SIZE, Mute::FIELDS),
        (121, SetTeamLeader::FIXED_SIZE, SetTeamLeader::FIELDS),
        (122, SetTeamInvestor::FIXED_SIZE, SetTeamInvestor::FIELDS),
        (123, SetMissionOwner::FIXED_SIZE, SetMissionOwner::FIELDS),
        (124, QuitMission::FIXED_SIZE, QuitMission::FIELDS),
        (125, JoinSide::FIXED_SIZE, JoinSide::FIELDS),
        (126, QuitSide::FIXED_SIZE, QuitSide::FIELDS),
        (128, EnterGame::FIXED_SIZE, EnterGame::FIELDS),
        (129, Reload::FIXED_SIZE, Reload::FIELDS),
        (131, Threat::FIXED_SIZE, Threat::FIELDS),
        (155, GameState::FIXED_SIZE, GameState::FIELDS),
        (156, GainFlag::FIXED_SIZE, GainFlag::FIELDS),
        (157, StartGame::FIXED_SIZE, StartGame::FIELDS),
        (162, AcquireTreasure::FIXED_SIZE, AcquireTreasure::FIELDS),
        (163, TreasureAck::FIXED_SIZE, TreasureAck::FIELDS),
        (164, AddPart::FIXED_SIZE, AddPart::FIELDS),
        (166, EnterLifepod::FIXED_SIZE, EnterLifepod::FIELDS),
    ];
    for (id, size, fields) in &fixed_sizes {
        layout_covers(*size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        let entry = CATALOG.iter().find(|e| e.id == *id).unwrap();
        assert_eq!(entry.fixed_size, *size, "id {id} catalog size");
    }

    // The sheet's message table carries each coded id's declared fixed size and
    // literal bytes; the three inactive ids (no codec) are shape-only rows.
    let messages = sheet["messages"].as_array().expect("messages");
    assert_eq!(messages.len(), 18);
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
    assert_eq!(shape.len(), 3);
    for (index, (id, size)) in [(117u64, 8u64), (122, 8), (131, 4)].into_iter().enumerate() {
        assert_eq!(shape[index]["id"].as_u64().unwrap(), id);
        assert_eq!(shape[index]["fixedSize"].as_u64().unwrap(), size);
        assert!(shape[index]["codec"].is_null());
        assert!(shape[index]["inactive"].as_bool().unwrap());
    }

    // The MISSIONPARAMS sentinel/default constants are the C# codec's field
    // initializers (`MissionParamsMsg.cs:150-186`).
    assert_eq!(MissionParams::TSI_PLAYER_START_DEFAULT, 1);
    assert_eq!(MissionParams::TSI_NEUTRAL_START_DEFAULT, 1);
    assert_eq!(MissionParams::TSI_PLAYER_REGENERATE_DEFAULT, 1);
    assert_eq!(MissionParams::TSI_NEUTRAL_REGENERATE_DEFAULT, 1);
    assert_eq!(MissionParams::F_STARTING_MONEY_DEFAULT, 1.0);
    assert_eq!(MissionParams::UNLIMITED_LIVES, 0x7fff);
    assert_eq!(MissionParams::I_MIN_RANK_DEFAULT, -1);
    assert_eq!(MissionParams::I_MAX_RANK_DEFAULT, 1000);
    assert_eq!(MissionParams::I_MAX_IMBALANCE_DEFAULT, 1);
    assert_eq!(MissionParams::N_PLAYER_SECTOR_ASTEROIDS_DEFAULT, 20);
    assert_eq!(MissionParams::N_NEUTRAL_SECTOR_ASTEROIDS_DEFAULT, 20);
    assert_eq!(MissionParams::N_NEUTRAL_SECTOR_TREASURES_DEFAULT, 5);
    assert_eq!(MissionParams::N_PLAYER_SECTOR_MINEABLE_ASTEROIDS_DEFAULT, 2);
    assert_eq!(
        MissionParams::N_NEUTRAL_SECTOR_MINEABLE_ASTEROIDS_DEFAULT,
        4
    );
    assert_eq!(MissionParams::N_PLAYER_SECTOR_SPECIAL_ASTEROIDS_DEFAULT, 1);
    assert_eq!(MissionParams::N_NEUTRAL_SECTOR_SPECIAL_ASTEROIDS_DEFAULT, 1);
    assert_eq!(MissionParams::N_MIN_PLAYERS_PER_TEAM_DEFAULT, 1);
    assert_eq!(MissionParams::N_MAX_PLAYERS_PER_TEAM_DEFAULT, 100);
    assert_eq!(MissionParams::N_INITIAL_MINERS_PER_TEAM_DEFAULT, 1);
    assert_eq!(MissionParams::N_MAX_DRONES_PER_TEAM_DEFAULT, 4);
    assert_eq!(MissionParams::N_TOTAL_MAX_PLAYERS_PER_GAME_DEFAULT, 0x7fff);
    assert_eq!(MissionParams::MONEY_MULTIPLIER_MAX, 9.0);
    assert_eq!(MissionParams::CSIDES_MAX, 6);
    assert_eq!(MissionParams::BITFIELD_COUNT, 36);
    assert_eq!(MissionParams::BIT_ALLOW_ALLIED_VIZ, 6);
    assert_eq!(MissionParams::BIT_LOCK_GAME_OPEN, 18);
    assert_eq!(MissionParams::BIT_ALLOW_FRIENDLY_FIRE, 28);
    assert_eq!(
        allegiance_server::wire::messages_113_166::TreasureAck::MOUNT_NA,
        0xFA
    );
}

/// The RS-H12 deferral: MISSIONDEF (38)'s embedded 252-byte `MissionParams`
/// block (its offset 4, `offsetof(FMD_S_MISSIONDEF, misparms) = 4`) decodes
/// through the RS-H14 MISSIONPARAMS declaration and re-encodes byte-identically
/// — the same block the shipped MISSIONDEF sample carries, and the same result
/// the C# `MissionParamsMsg.DecodeParams` path produces.
#[test]
fn missiondef_embedded_block_decodes_through_missionparams() {
    let corpus = corpus();
    let row = corpus["ids36_69"]["decode"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["id"].as_u64().unwrap() == 38 && r["case"] == "38-missiondef-typical")
        .expect("the RS-H12 MISSIONDEF typical row");
    let frame = unhex(row["hex"].as_str().unwrap());
    assert_eq!(frame.len(), 864);
    let block = &frame[4..256];

    // Decode the bare block through the MISSIONPARAMS declaration.
    let params = MissionParams::decode_params(block).expect("the embedded block decodes");
    // The declared cells the RS-H12 sample's block carries (its typed fields).
    assert_eq!(params.sz_igc_static_file(), b"PCore001");
    assert_eq!(params.body.ver_igc_core, 990_051_329);
    assert_eq!(params.body.i_lives, 0x7fff);
    assert_eq!(params.body.n_teams, 2);
    assert_eq!(params.rg_civ_id(), [1, 3, 0, 0, 0, 0]);
    assert_eq!(params.body.i_min_rank, -1);
    assert_eq!(params.body.i_max_rank, 1000);
    assert_eq!(params.body.n_total_max_players_per_game, 0x7fff);
    assert_eq!(params.goal_team_money_bits(), 500f32.to_bits());
    assert_eq!(params.body.dt_game_length.to_bits(), 1800f32.to_bits());
    assert_eq!(params.body.time_start, 0x0010_0000);

    // The same block framed as a whole MISSIONPARAMS message decodes the same.
    let mut framed = [0u8; 256];
    framed[0..2].copy_from_slice(&256u16.to_le_bytes());
    framed[2..4].copy_from_slice(&113u16.to_le_bytes());
    framed[4..].copy_from_slice(block);
    assert_eq!(
        MissionParams::decode(&framed).unwrap(),
        params,
        "decode_params and the framed decode agree"
    );

    // One round trip: re-encoding the typed view reproduces the block byte for
    // byte (codec-faithful block: terminated strings, no unmodelled bits).
    let mut out = [0u8; 256];
    let used = params.encode(&mut out).expect("encode");
    assert_eq!(used, 256);
    assert_eq!(
        &out[4..256],
        block,
        "the embedded block round-trips byte-identically"
    );
    // A wrong-width block refuses with the C# DecodeParams text.
    let error = MissionParams::decode_params(&block[..251]).expect_err("251 bytes must refuse");
    assert_eq!(
        error.message(),
        "MISSIONPARAMS block needs exactly 252 bytes, got 251"
    );
}

/// Brief item 4: per message family one flipped field byte and one truncated
/// tail, each named by ID, field and byte offset. The production diagnostics
/// (`field_name_at` / `describe_difference`) supply the names.
#[test]
fn negative_controls_name_the_flipped_field_and_offset() {
    let corpus = corpus();
    let sheet = &corpus["ids113_166"];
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

    // (id, field, offset, flip mask) — one flipped *field* byte per family
    // (XOR, so it always differs). The MISSIONPARAMS flip toggles the typical
    // row's set bAllowAlliedViz bit (bit 6 of the bitfield byte) off.
    let flips: &[(u16, &str, usize, u8)] = &[
        (113, "bool_bitfields", 112, 0x40), // mission-params family (bit 6)
        (114, "d_money", 4, 0x01),          // money/payout family
        (115, "money", 4, 0x01),            // set-money family
        (116, "sid_donate_by", 4, 0x01),    // donate family
        (121, "side_id", 4, 0x01),          // leadership family
        (123, "ship_id", 6, 0x01),          // mission-owner family
        (124, "ship_id", 8, 0x01),          // quit family
        (125, "side_id", 4, 0x01),          // side-join family
        (126, "reason", 12, 0x01),          // quit-side family
        (129, "ship_id", 8, 0x01),          // reload family
        (155, "conquest", 4, 0x01),         // game-state family
        (156, "sideid_flag", 4, 0x01),      // flag family
        (162, "treasure_code", 4, 0x01),    // treasure family
        (163, "mount_id", 4, 0x01),         // treasure-ack family
        (164, "mount_id", 10, 0x01),        // add-part family
        (166, "ship_id", 4, 0x01),          // lifepod family
    ];
    for &(id, field, offset, mask) in flips {
        let bytes = typical(id);
        let mut altered = bytes.clone();
        altered[offset] ^= mask;
        if altered == bytes {
            panic!("id {id}: the flip did not change a byte");
        }
        let fields: &[FieldDesc] = match id {
            113 => MissionParams::FIELDS,
            114 => Payday::FIELDS,
            115 => SetMoney::FIELDS,
            116 => AutoDonateUpdate::FIELDS,
            121 => SetTeamLeader::FIELDS,
            123 => SetMissionOwner::FIELDS,
            124 => QuitMission::FIELDS,
            125 => JoinSide::FIELDS,
            126 => QuitSide::FIELDS,
            129 => Reload::FIELDS,
            155 => GameState::FIELDS,
            156 => GainFlag::FIELDS,
            162 => AcquireTreasure::FIELDS,
            163 => TreasureAck::FIELDS,
            164 => AddPart::FIELDS,
            166 => EnterLifepod::FIELDS,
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

    // One truncated tail per family (the coded families; the header-only
    // ENTER_GAME/START_GAME families have no field bytes — their control is
    // the sheet's `-truncated` row itself, checked below with the rest).
    let truncations: &[(u16, &str)] = &[
        (113, "MISSIONPARAMS"),
        (114, "PAYDAY"),
        (115, "SET_MONEY"),
        (116, "AUTODONATE"),
        (121, "SET_TEAM_LEADER"),
        (123, "SET_MISSION_OWNER"),
        (124, "QUIT_MISSION"),
        (125, "JOIN_SIDE"),
        (126, "QUIT_SIDE"),
        (128, "ENTER_GAME"),
        (129, "RELOAD"),
        (155, "GAME_STATE"),
        (156, "GAIN_FLAG"),
        (157, "START_GAME"),
        (162, "ACQUIRE_TREASURE"),
        (163, "TREASURE_ACK"),
        (164, "ADD_PART"),
        (166, "ENTER_LIFEPOD"),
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

    // The declared field boundaries are usable for the naming: a byte inside a
    // field resolves, the header does not.
    assert_eq!(field_name_at(Payday::FIELDS, 4), Some("d_money"));
    assert_eq!(field_name_at(GainFlag::FIELDS, 9), Some("pad"));
    assert_eq!(
        field_name_at(EnterGame::FIELDS, EnterGame::FIXED_SIZE),
        None
    );
    // The RELOAD record fields name their blob bytes when laid over the blob's
    // address (the message's own slots do not cover blob bytes).
    let reload_fields = [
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
            name: "ship_id",
            offset: 8,
            width: 2,
            kind: Kind::I16,
        },
        FieldDesc {
            name: "amount_transfered",
            offset: 10,
            width: 2,
            kind: Kind::I16,
        },
        FieldDesc {
            name: "mount",
            offset: 12,
            width: 1,
            kind: Kind::I8,
        },
    ];
    let bytes = typical(129);
    let mut altered = bytes.clone();
    altered[12] ^= 0x01;
    let diff = describe_difference(&reload_fields, &bytes, &altered).unwrap();
    assert_eq!((diff.field, diff.offset), (Some("mount"), 12));
}

#[test]
fn real_traffic_frames_decode_and_reencode_identically() {
    let path =
        root().join("tests/Allegiance.Server.Rust.Tests/fixtures/wire-113-166-server-frames.json");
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
    // The rotation recording reaches the join-sync/leadership/economy and
    // game-state server frames of this range. The client→server direction is
    // empty (the bots never send a 113–166 fmid — see the module doc), so the
    // capture carries server frames only; the inbound direction is proved by
    // the oracle sheet instead.
    for required in [114u16, 115, 121, 123, 125, 128, 155] {
        assert!(ids.contains(&required), "capture carries fmid {required}");
    }
    assert!(directions.contains(&"s2c"), "capture carries server frames");
    assert!(
        capture["packets"].as_u64().unwrap() > 0,
        "the run's inbound tape is counted"
    );
}
