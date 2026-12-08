//! The join/launch burst's message encoders, byte-exact to the unchanged C#
//! server's `Server.Lobby.cs` construction (each function cites the C# message
//! class and the native `Messages.h` shape).
//!
//! These codecs are private to the join plane on purpose: the crate's shared
//! `wire/` modules are frozen (other sessions own them and their oracle pins
//! them), and the join burst needs the lobby-side messages — SET_MONEY,
//! BUCKET_STATUS, SET_CLUSTER, MISSION_STAGE, SHIP_STATUS … — that are not on
//! the port's per-tick wire yet. Payloads that belong to other sessions'
//! codecs (map records, catalogs, mission params) are wrapped verbatim; see
//! [`super::world`].

use super::world::{Bucket, Npc, Side, World};
use crate::wire::export::ShipExport;
use crate::wire::messages_001_035::PlayerInfoBody;
use crate::wire::messages_070_112::{JoinedMission, JoinedMissionBody};
use std::borrow::Cow;

/// One outbound packet: the recipient and its packed messages in send order.
#[derive(Clone, Debug, PartialEq)]
pub struct Packet {
    pub recipient: u32,
    pub messages: Vec<Vec<u8>>,
}

impl Packet {
    pub fn new(recipient: u32, messages: Vec<Vec<u8>>) -> Self {
        Self {
            recipient,
            messages,
        }
    }

    pub fn single(recipient: u32, message: Vec<u8>) -> Self {
        Self::new(recipient, vec![message])
    }
}

/// `MissionStage` wire values (`AGCIDL.idl:482-486`).
pub const STAGE_NOT_STARTED: i32 = 0;
pub const STAGE_STARTING: i32 = 1;
pub const STAGE_STARTED: i32 = 2;
pub const STAGE_OVER: i32 = 3;

/// The team-lobby side sentinel (`SIDE_TEAMLOBBY`, `igc.h:514`).
pub const SIDE_TEAM_LOBBY: i16 = -2;

/// `MissionDef.UnlimitedLives` (`c_cUnlimitedLives`).
fn header(fmid: u16, size: usize) -> Vec<u8> {
    let mut out = vec![0u8; size];
    out[0..2].copy_from_slice(&(size as u16).to_le_bytes());
    out[2..4].copy_from_slice(&fmid.to_le_bytes());
    out
}

fn put_i16(out: &mut [u8], at: usize, value: i16) {
    out[at..at + 2].copy_from_slice(&value.to_le_bytes());
}

fn put_u16(out: &mut [u8], at: usize, value: u16) {
    out[at..at + 2].copy_from_slice(&value.to_le_bytes());
}

fn put_i32(out: &mut [u8], at: usize, value: i32) {
    out[at..at + 4].copy_from_slice(&value.to_le_bytes());
}

fn put_u32(out: &mut [u8], at: usize, value: u32) {
    out[at..at + 4].copy_from_slice(&value.to_le_bytes());
}

fn put_f32(out: &mut [u8], at: usize, value: f32) {
    put_u32(out, at, value.to_bits());
}

/// `.NET Encoding.Latin1` as the wire writers see it (EM DASH folds to '-').
fn latin1(text: &str) -> Vec<u8> {
    text.chars()
        .map(|ch| match ch {
            '\u{2014}' => b'-',
            _ if (ch as u32) <= 0xFF => ch as u32 as u8,
            _ => b'?',
        })
        .collect()
}

fn write_latin1(slot: &mut [u8], text: &str) {
    for (target, ch) in slot.iter_mut().zip(text.chars()) {
        *target = match ch {
            '\u{2014}' => b'-',
            _ if (ch as u32) <= 0xFF => ch as u32 as u8,
            _ => b'?',
        };
    }
}

// ── 38 MISSIONDEF ─────────────────────────────────────────────────────────
//
// Absolute offsets of `FMD_S_MISSIONDEF` (`Messages.h:294-318`), the P29
// MSVC probe quoted by the crate's `missiondef_offsets`.
mod mdef {
    pub const PARAMS: usize = 4;
    pub const STATIC_FILE: usize = 69;
    pub const PASSWORD: usize = 95;
    pub const VER_IGC: usize = 124;
    pub const COOKIE: usize = 460;
    pub const OWNER_SIDE: usize = 464;
    pub const STAGE: usize = 468;
    pub const LEADERS: usize = 814;
    pub const SIZE: usize = 864;
    pub const FILE_BUF: usize = 13;
}

/// `FM_S_MISSIONDEF` (38) as `CompleteJoinAndLaunch` builds it twice: the
/// probe's 252-byte params block stamped with the static-core name/version,
/// the mission cookie, `iSideMissionOwner = -1`, all-NA `rgShipIDLeaders` and
/// `stage = 0`.
pub fn mission_def(world: &World, cookie: u32, password: &str) -> Vec<u8> {
    let mut out = header(38, mdef::SIZE);
    out[mdef::PARAMS..mdef::PARAMS + 252].copy_from_slice(&world.params[..252]);
    let mut file = [0u8; mdef::FILE_BUF];
    let name = latin1(&world.static_core);
    let mut length = name.len().min(12);
    while length > 0 && name[length - 1] == 0 {
        length -= 1;
    }
    file[..length].copy_from_slice(&name[..length]);
    out[mdef::STATIC_FILE..mdef::STATIC_FILE + mdef::FILE_BUF].copy_from_slice(&file);
    // `MissionParams.strGamePassword` (`igc.h`, params offset 91) — the
    // mission's real password, NUL-padded to its 17-byte slot.
    let password_bytes = latin1(password);
    let mut password_slot = [0u8; 17];
    let length = password_bytes.len().min(16);
    password_slot[..length].copy_from_slice(&password_bytes[..length]);
    out[mdef::PASSWORD..mdef::PASSWORD + 17].copy_from_slice(&password_slot);
    put_i32(&mut out, mdef::VER_IGC, world.core_version);
    put_u32(&mut out, mdef::COOKIE, cookie);
    put_i16(&mut out, mdef::OWNER_SIDE, -1);
    put_i32(&mut out, mdef::STAGE, 0);
    for index in 0..6 {
        put_i16(&mut out, mdef::LEADERS + index * 2, -1);
    }
    out
}

/// `FM_S_JOINED_MISSION` (95) — `JoinedMission` with `DTime = 0`, `Cookie = 0`
/// and the lobby cookie.
pub fn joined_mission(ship_id: i16, mission_cookie: u32) -> Vec<u8> {
    let message = JoinedMission {
        body: JoinedMissionBody {
            ship_id,
            dtime: 0.0,
            cookie: 0,
            dw_cookie: mission_cookie,
        },
    };
    let mut out = vec![0u8; JoinedMission::FIXED_SIZE];
    let used = message.encode(&mut out).expect("JOINED_MISSION fits");
    out.truncate(used);
    out
}

// ── 197 CHANGE_ALLIANCES ──────────────────────────────────────────────────

/// `FM_S_CHANGE_ALLIANCES` (197): 6 signed bytes of per-side alliance group;
/// `-1` (NA) for every side, the fresh mission's state.
pub fn change_alliances(sides: usize) -> Vec<u8> {
    let mut out = header(197, 10);
    let mut allies = [-1i8; 6];
    for (side, slot) in allies.iter_mut().enumerate() {
        if side >= sides {
            *slot = -1;
        }
    }
    for (index, value) in allies.iter().enumerate() {
        out[4 + index] = *value as u8;
    }
    out
}

// ── 26 EXPORT ─────────────────────────────────────────────────────────────

/// `FM_S_EXPORT` (26) with one fixed payload record: `objecttype` (int32 at
/// offset 8) plus the var-item blob, byte-exact to `ExportCluster`/`ExportWarp`/
/// `ExportStation`/`ExportAsteroid`.
pub fn export(object_type: i32, payload: &[u8]) -> Vec<u8> {
    let total = 12 + payload.len();
    let mut out = header(26, total);
    put_u16(&mut out, 4, 12); // ib
    put_u16(&mut out, 6, payload.len() as u16); // cb
    put_i32(&mut out, 8, object_type);
    out[12..].copy_from_slice(payload);
    out
}

/// `FM_S_EXPORT`/`OT_ship` — the joiner's own ship (NA ship id, real side and
/// hull, `nParts = 0`), `ExportShip.cs:100-144`.
pub fn ship_export(hull_id: i16, side_id: i16, character_name: &str) -> Vec<u8> {
    let mut name = [0u8; 25];
    let bytes = latin1(character_name);
    let length = bytes.len().min(24);
    name[..length].copy_from_slice(&bytes[..length]);
    let message = ShipExport {
        hull_id,
        ship_id: -1,
        side_id,
        pilot_type: 10, // c_ptPlayer
        name,
        parts: Cow::Borrowed(&[]),
    };
    let mut out = vec![0u8; ShipExport::FIXED_SIZE];
    let used = message.encode(&mut out).expect("ship EXPORT fits");
    out.truncate(used);
    out
}

// ── 10 PLAYERINFO ─────────────────────────────────────────────────────────

/// `FM_S_PLAYERINFO` (10) — `BuildPlayerInfo`'s fields (`Server.Broadcast.cs:1919`):
/// names are 25 latin-1 bytes, the NA persist entry carries the player's rank.
// One argument per `BuildPlayerInfo` field; the call sites read better flat.
#[allow(clippy::too_many_arguments)]
pub fn player_info(
    character_name: &str,
    side_id: i16,
    ship_id: i16,
    pilot_type: u8,
    drone_type_id: i16,
    experience: f32,
    kills: i16,
    deaths: i16,
    ejections: i16,
    rank: i16,
) -> Vec<u8> {
    let mut name = [0u8; 25];
    let bytes = latin1(character_name);
    let length = bytes.len().min(24);
    name[..length].copy_from_slice(&bytes[..length]);
    let mut persist = [0u8; 12];
    put_f32(&mut persist, 0, 0.0);
    put_f32(&mut persist, 4, 0.0);
    put_i16(&mut persist, 8, rank);
    put_i16(&mut persist, 10, -1); // civ NA
    let body = PlayerInfoBody {
        character_name: name,
        money: 0,
        flags: 0,
        n_kills: kills,
        n_ejections: ejections,
        n_deaths: deaths,
        f_experience: experience,
        i_side: side_id,
        ship_id,
        rank_id: 0,
        dtid_drone: drone_type_id,
        pilot_type,
        abm_orders: 0,
        base_object_id: -1,
        persist_scores: Some(Cow::Borrowed(&persist)),
    };
    let mut out = vec![0u8; 68 + 12];
    put_u16(&mut out, 0, 80);
    put_u16(&mut out, 2, 10);
    put_u16(&mut out, 4, 68); // ib
    put_u16(&mut out, 6, 12); // cb
    let info = crate::wire::messages_001_035::PlayerInfo { body };
    let used = info.encode(&mut out).expect("PLAYERINFO fits");
    out.truncate(used);
    out
}

// ── 115 SET_MONEY / 191 CREATE_BUCKETS / 65 BUCKET_STATUS ────────────────

pub fn set_money(money: i32, ship_id: i16) -> Vec<u8> {
    let mut out = header(115, 12);
    put_i32(&mut out, 4, money);
    put_i16(&mut out, 8, ship_id);
    out
}

pub fn create_buckets(side: &Side) -> Vec<u8> {
    let mut out = header(191, 4 + 100);
    let mut development = [0u8; 50];
    let mut initial = [0u8; 50];
    development.copy_from_slice(&side.development_techs[..50]);
    initial.copy_from_slice(&side.initial_techs[..50]);
    out[4..54].copy_from_slice(&development);
    out[54..104].copy_from_slice(&initial);
    out
}

pub fn bucket_status(side_id: i16, bucket: &Bucket) -> Vec<u8> {
    let mut out = header(65, 20);
    put_u32(&mut out, 4, bucket.time_ms);
    put_i16(&mut out, 8, side_id);
    put_i32(&mut out, 12, bucket.money);
    put_i16(&mut out, 16, bucket.id);
    out
}

// ── 9 SET_BRIEFING_TEXT ──────────────────────────────────────────────────

/// `FM_S_SET_BRIEFING_TEXT` (9): header, one CB_ZTS var item, the
/// `fGenerateCivBriefing` byte, then the NUL-terminated latin-1 text.
pub fn set_briefing_text(text: &str) -> Vec<u8> {
    let bytes = latin1(text);
    let blob = bytes.len() + 1;
    let total = 4 + 4 + 1 + blob;
    let mut out = header(9, total);
    put_u16(&mut out, 4, 9);
    put_u16(&mut out, 6, blob as u16);
    out[8] = 1; // fGenerateCivBriefing
    out[9..9 + bytes.len()].copy_from_slice(&bytes);
    out
}

// ── 7 SET_CLUSTER ─────────────────────────────────────────────────────────

/// `FM_S_SET_CLUSTER` (7): `sectorID`, the hull's canonical 47-byte
/// `ServerShipUpdate` (id, clock and world position patched in), then the
/// one-byte per-peer cookie. Body starts at offset 6 — the packed `FEDMESSAGE`
/// layout (`SetCluster.cs:29-69`).
pub fn set_cluster(
    body: &[u8],
    sector_id: i16,
    ship_id: i16,
    position: [f32; 3],
    tick: u32,
    cookie: u8,
) -> Vec<u8> {
    let mut out = header(7, 54);
    put_i16(&mut out, 4, sector_id);
    out[6..53].copy_from_slice(&body[..47]);
    put_i16(&mut out, 6, ship_id);
    put_u32(&mut out, 6 + 8, tick);
    put_f32(&mut out, 6 + 12, position[0]);
    put_f32(&mut out, 6 + 16, position[1]);
    put_f32(&mut out, 6 + 20, position[2]);
    out[53] = cookie;
    out
}

// ── 5 BUY_LOADOUT_ACK ─────────────────────────────────────────────────────

/// `FM_S_BUY_LOADOUT_ACK` (5) — the fixture's default-spawn loadout blob
/// (hull + mounted parts) for the hull the default spawner chose.
pub fn buy_loadout_ack(world: &World, hull_id: i16) -> Vec<u8> {
    match &world.fresh_loadout {
        Some((id, bytes)) if *id == hull_id => bytes.clone(),
        _ => {
            // No fixture blob for this hull: a hull-only acknowledgement.
            let mut out = header(5, 4 + 4 + 2);
            put_u16(&mut out, 4, 8);
            put_u16(&mut out, 6, 2);
            put_i16(&mut out, 8, hull_id);
            out
        }
    }
}

// ── 61 DOCKED_NOTIFY ─────────────────────────────────────────────────────

pub fn docked(station_id: i16) -> Vec<u8> {
    let mut out = header(61, 6);
    put_i16(&mut out, 4, station_id);
    out
}

// ── 125 JOIN_SIDE / 121 SET_TEAM_LEADER / 123 SET_MISSION_OWNER ──────────

pub fn join_side(side_id: i16, ship_id: i16) -> Vec<u8> {
    let mut out = header(125, 8);
    put_i16(&mut out, 4, side_id);
    put_i16(&mut out, 6, ship_id);
    out
}

pub fn set_team_leader(side_id: i16, ship_id: i16) -> Vec<u8> {
    let mut out = header(121, 8);
    put_i16(&mut out, 4, side_id);
    put_i16(&mut out, 6, ship_id);
    out
}

/// `FM_S_AUTO_ACCEPT` (52): header + `iSide` + `fAutoAccept` + pad.
pub fn auto_accept(side_id: i16, accept: bool) -> Vec<u8> {
    let mut out = header(52, 8);
    put_i16(&mut out, 4, side_id);
    out[6] = u8::from(accept);
    out
}

pub fn set_mission_owner(side_id: i16, ship_id: i16) -> Vec<u8> {
    let mut out = header(123, 8);
    put_i16(&mut out, 4, side_id);
    put_i16(&mut out, 6, ship_id);
    out
}

// ── 37 MISSION_STAGE / 128 ENTER_GAME / 991 TIMESCALE_UPDATE ─────────────

pub fn mission_stage(stage: i32) -> Vec<u8> {
    let mut out = header(37, 8);
    put_i32(&mut out, 4, stage);
    out
}

pub fn enter_game() -> Vec<u8> {
    header(128, 4)
}

pub fn timescale(scale: f32) -> Vec<u8> {
    let mut out = header(991, 8);
    put_u32(&mut out, 4, (scale * 1000.0) as u32);
    out
}

// ── 90 SHIP_STATUS ───────────────────────────────────────────────────────

/// One ship's status: `ShipStatus` (16 B at offset 8) with the ship state
/// enum (`c_ssDead..c_ssTurret`), `unknown`/`detected` bits and the sim clock.
#[allow(clippy::too_many_arguments)]
pub fn ship_status(
    ship_id: i16,
    hull_id: i16,
    sector_id: i16,
    station_id: i16,
    parent_id: i16,
    state: u8,
    detected: bool,
    state_time: u32,
) -> Vec<u8> {
    let mut out = header(90, 24);
    put_i16(&mut out, 4, ship_id);
    put_i16(&mut out, 8, hull_id);
    put_i16(&mut out, 10, sector_id);
    put_i16(&mut out, 12, station_id);
    put_i16(&mut out, 14, parent_id);
    out[16] = (state & 0x3F) | if detected { 0x80 } else { 0 };
    put_u32(&mut out, 20, state_time);
    out
}

/// `c_ssDocked` / `c_ssFlying` (`igc.h:4389-4397`).
pub const STATE_DOCKED: u8 = 2;
pub const STATE_FLYING: u8 = 3;

// ── 211 SIDE_ROSTER ──────────────────────────────────────────────────────

/// `FM_S_SIDE_ROSTER` (211) — the logon module's shape (8-byte header:
/// length, fmid, side count, team-lobby count; then one 46-byte record per
/// side: id, civ, occupancy, 24-byte latin-1 name, four raw float colour
/// words). Sent to a pending side-select peer when another peer seats.
pub fn side_roster(sides: &[Side], counts: &[(i16, i16)], lobby: i16) -> Vec<u8> {
    let mut out = vec![0u8; 8 + sides.len() * 46];
    put_u16(&mut out, 2, 211);
    put_i16(&mut out, 4, sides.len() as i16);
    put_i16(&mut out, 6, lobby);
    for (index, side) in sides.iter().enumerate() {
        let record = &mut out[8 + index * 46..8 + (index + 1) * 46];
        put_i16(record, 0, side.id);
        put_i16(record, 2, side.civ_id);
        let count = counts
            .iter()
            .find(|(id, _)| *id == side.id)
            .map(|(_, count)| *count)
            .unwrap_or(0);
        put_i16(record, 4, count);
        write_latin1(&mut record[6..30], &side.name);
        for (slot, bits) in side.color_bits.iter().enumerate() {
            put_u32(record, 30 + slot * 4, *bits);
        }
    }
    let length = out.len() as u16;
    put_u16(&mut out, 0, length);
    out
}

/// The NPC `SHIP_STATUS` a join dump sends: docked at its station or flying
/// free, never unknown, never enemy-detected (own-side copy), clock 0.
pub fn npc_status(npc: &Npc, tick: u32) -> Vec<u8> {
    let docked = npc.station_id >= 0;
    ship_status(
        npc.id,
        npc.hull_id,
        npc.sector_id,
        npc.station_id,
        -1,
        if docked { STATE_DOCKED } else { STATE_FLYING },
        false,
        tick,
    )
}
