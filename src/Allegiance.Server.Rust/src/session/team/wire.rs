//! RS-H54 — byte-exact encoders for the team/owner/mission-parameter plane.
//!
//! Every function cites the unchanged C# encoder it reproduces
//! (`Allegiance.Core/Wire/*.cs`); the crate's shared `wire/` modules stay
//! frozen, so the few messages the lobby plane needs are written here the same
//! way [`super::super::join::burst`] writes the join burst.

/// One `(side, occupancy)` pair of a roster snapshot.
pub type SideCount = (i16, i16);

fn header(fmid: u16, size: usize) -> Vec<u8> {
    let mut out = vec![0u8; size];
    out[0..2].copy_from_slice(&(size as u16).to_le_bytes());
    out[2..4].copy_from_slice(&fmid.to_le_bytes());
    out
}

fn put_i16(out: &mut [u8], at: usize, value: i16) {
    out[at..at + 2].copy_from_slice(&value.to_le_bytes());
}

fn put_i32(out: &mut [u8], at: usize, value: i32) {
    out[at..at + 4].copy_from_slice(&value.to_le_bytes());
}

fn put_u32(out: &mut [u8], at: usize, value: u32) {
    out[at..at + 4].copy_from_slice(&value.to_le_bytes());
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

/// `FM_CS_LOGOFF` (3) — the four-byte guaranteed echo the LOGOFF handler sends
/// back to the leaver (`Server.Dispatch.cs` LOGOFF case).
pub fn logoff_echo() -> Vec<u8> {
    header(3, 4)
}

/// `FM_S_JOIN_SIDE` (125): side id then ship id (`JoinSide.cs:19`).
pub fn join_side(side_id: i16, ship_id: i16) -> Vec<u8> {
    let mut out = header(125, 8);
    put_i16(&mut out, 4, side_id);
    put_i16(&mut out, 6, ship_id);
    out
}

/// `FM_CS_SET_TEAM_LEADER` (121): side id then leader ship id
/// (`SetTeamLeader.cs:21`).
pub fn set_team_leader(side_id: i16, ship_id: i16) -> Vec<u8> {
    let mut out = header(121, 8);
    put_i16(&mut out, 4, side_id);
    put_i16(&mut out, 6, ship_id);
    out
}

/// `FM_CS_SET_MISSION_OWNER` (123): owner side id then its leader ship id
/// (`SetMissionOwner.cs:20`).
pub fn set_mission_owner(side_id: i16, ship_id: i16) -> Vec<u8> {
    let mut out = header(123, 8);
    put_i16(&mut out, 4, side_id);
    put_i16(&mut out, 6, ship_id);
    out
}

/// `FM_CS_QUIT_SIDE` (126) with an empty message parameter:
/// header, `ib=16`, `cb=1` (the always-written trimmed zts blob + NUL), the ship
/// id at 8, the reason at 12, the blob's NUL at 16 (`QuitSide.cs:23`).
pub fn quit_side(ship_id: i16, reason: i32) -> Vec<u8> {
    quit_with_message(126, ship_id, reason)
}

/// `FM_CS_QUIT_MISSION` (124) — byte-for-byte the [`quit_side`] shape
/// (`QuitMission.cs:24`).
pub fn quit_mission(ship_id: i16, reason: i32) -> Vec<u8> {
    quit_with_message(124, ship_id, reason)
}

fn quit_with_message(fmid: u16, ship_id: i16, reason: i32) -> Vec<u8> {
    let mut out = header(fmid, 17);
    put_i16(&mut out, 4, 16); // ib
    put_i16(&mut out, 6, 1); // cb — trimmed empty message + NUL
    put_i16(&mut out, 8, ship_id);
    put_i32(&mut out, 12, reason);
    out
}

/// `FM_CS_SIDE_INACTIVE` (68): side id, `bActive`, `bChangeAET`, `bAET` and one
/// alignment pad (`SideInactive.cs:45`).
pub fn side_inactive(side_id: i16, active: bool, change_aet: bool, aet: bool) -> Vec<u8> {
    let mut out = header(68, 10);
    put_i16(&mut out, 4, side_id);
    out[6] = u8::from(active);
    out[7] = u8::from(change_aet);
    out[8] = u8::from(aet);
    out
}

/// `FM_CS_AUTO_ACCEPT` (52): side id, flag, pad (`AutoAccept.cs:35`).
pub fn auto_accept(side_id: i16, accept: bool) -> Vec<u8> {
    let mut out = header(52, 8);
    put_i16(&mut out, 4, side_id);
    out[6] = u8::from(accept);
    out
}

/// `FM_S_TEAM_READY` (46): side id, flag, pad (`TeamReady.cs:27`).
pub fn team_ready(side_id: i16, ready: bool) -> Vec<u8> {
    let mut out = header(46, 8);
    put_i16(&mut out, 4, side_id);
    out[6] = u8::from(ready);
    out
}

/// `FM_CS_LOCK_SIDES` (44): one flag, one pad (`LockSides.cs:27`).
pub fn lock_sides(lock: bool) -> Vec<u8> {
    let mut out = header(44, 6);
    out[4] = u8::from(lock);
    out
}

/// `FM_CS_LOCK_LOBBY` (43): one flag, one pad (`LockLobby.cs:25`).
pub fn lock_lobby(lock: bool) -> Vec<u8> {
    let mut out = header(43, 6);
    out[4] = u8::from(lock);
    out
}

/// `FM_CS_DELPOSITIONREQ` (42): ship id, side id, reason (`DelPositionReq.cs:30`).
pub fn del_position_req(ship_id: i16, side_id: i16, reason: i32) -> Vec<u8> {
    let mut out = header(42, 12);
    put_i16(&mut out, 4, ship_id);
    put_i16(&mut out, 6, side_id);
    put_i32(&mut out, 8, reason);
    out
}

/// `FM_S_POSITIONREQ` (40) — the pending-request broadcast
/// (`PositionReqBroadcast.cs:30`).
pub fn position_req_broadcast(ship_id: i16, side_id: i16) -> Vec<u8> {
    let mut out = header(40, 8);
    put_i16(&mut out, 4, ship_id);
    put_i16(&mut out, 6, side_id);
    out
}

/// `FM_CS_SET_TEAM_INFO` (15): squad id (int), side id (short), a 25-byte
/// latin-1 name (`WriteFixedString`, cap 24 + NUL) and one align pad
/// (`SetTeamInfo.cs:47-103`).
pub fn set_team_info(squad_id: i32, side_id: i16, name: &str) -> Vec<u8> {
    let mut out = header(15, 36);
    put_i32(&mut out, 4, squad_id);
    put_i16(&mut out, 8, side_id);
    let bytes = latin1(name);
    let length = bytes.len().min(24);
    out[10..10 + length].copy_from_slice(&bytes[..length]);
    out
}

/// `FM_S_CHANGE_ALLIANCES` (197): six signed group bytes, unused slots `NA`
/// (`ChangeAlliances.cs:29-74`).
pub fn change_alliances(allies: &[i8; 6]) -> Vec<u8> {
    let mut out = header(197, 10);
    for (index, value) in allies.iter().enumerate() {
        out[4 + index] = *value as u8;
    }
    out
}

/// `FM_S_SIDE_ROSTER` (211) — the join plane's encoder, fed with the live side
/// table (names/civs/colours and live occupancy) plus the team-lobby pool.
pub fn side_roster(
    sides: &[crate::session::join::world::Side],
    counts: &[SideCount],
    lobby: i16,
) -> Vec<u8> {
    crate::session::join::burst::side_roster(sides, counts, lobby)
}

/// `FM_S_MISSIONDEF` (38) built exactly like `MissionDef.Encode`
/// (`MissionDef.cs:231-346`): an all-zero 864-byte frame whose embedded
/// 252-byte params block is stamped from the mission's live `misparms`
/// stand-in, then the cookie, owner side, stage, leaders and per-side roster
/// arrays.
#[allow(clippy::too_many_arguments)]
pub fn mission_def(
    params_block: &[u8],
    cookie: u32,
    owner_side: Option<i16>,
    stage: i32,
    leaders: &[i16; 6],
    players: &[u8; 6],
    auto_accept: &[bool; 6],
    ready: &[bool; 6],
    force_ready: &[bool; 6],
    active: &[bool; 6],
    allies: &[i8; 6],
) -> Vec<u8> {
    const PARAMS_AT: usize = 4;
    const SIZE: usize = 864;
    let mut out = header(38, SIZE);
    out[PARAMS_AT..PARAMS_AT + 252].copy_from_slice(&params_block[..252]);
    put_u32(&mut out, 460, cookie);
    put_i16(&mut out, 464, owner_side.unwrap_or(-1));
    put_i32(&mut out, 468, stage);
    for (index, leader) in leaders.iter().enumerate() {
        put_i16(&mut out, 814 + index * 2, *leader);
    }
    for index in 0..6 {
        out[826 + index] = players[index];
        out[832 + index] = u8::from(auto_accept[index]);
        out[838 + index] = u8::from(ready[index]);
        out[844 + index] = u8::from(force_ready[index]);
        out[850 + index] = u8::from(active[index]);
        out[856 + index] = allies[index] as u8;
    }
    out
}

/// The FNV-1a 32-bit wire id the port maps a string squad guid to
/// (`Server.Squads.cs:301-310`). The value is opaque to the client (it only
/// tests it against `NA`), but it must be identical across arms.
pub fn squad_wire_id(squad_id: Option<&str>) -> i32 {
    match squad_id {
        None => -1,
        Some(id) => {
            let mut hash = 2_166_136_261u32; // FNV-1a 32-bit offset basis
            for unit in id.encode_utf16() {
                hash ^= unit as u32;
                hash = hash.wrapping_mul(16_777_619);
            }
            hash as i32
        }
    }
}

/// The `SetTeamInfo` name slot (25 bytes) as a string, latin-1.
pub fn team_info_name(name: &str) -> [u8; 25] {
    let mut out = [0u8; 25];
    write_latin1(&mut out, name);
    out
}
