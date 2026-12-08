//! RS-H55 — byte-exact encoders for the lobby/social plane.
//!
//! Every helper feeds the crate's checked schemas
//! ([`crate::wire::messages_001_035`], [`crate::wire::messages_036_069`],
//! [`crate::wire::messages_113_166`]) so the bytes are the unchanged C#
//! encoders' bytes: `ChatMessage.cs`, `Ballot.cs`, `Vote.cs`,
//! `PlayerReady.cs`, `ForceTeamReady.cs`, `TeamReady.cs`, `QuitMission.cs`,
//! `OrderChange.cs`, `Ping.cs`, `SetStartTime.cs` and `MissionStage.cs`.
//! The shared `wire/` modules are called, never edited.

use crate::wire::messages::Ping;
use crate::wire::messages_001_035::{Ballot, ChatMessage, SetStartTime, ShipDelete, Vote};
use crate::wire::messages_036_069::{ForceTeamReady, MissionStage, PlayerReady, TeamReady};
use crate::wire::messages_070_112::OrderChange;
use crate::wire::messages_113_166::QuitMission;

/// `.NET Encoding.Latin1` as the writers see it (a codepoint above 255 becomes
/// `?`, the em dash folds to `-` — the same mapping RS-H54's team wire uses).
fn latin1(text: &str) -> Vec<u8> {
    text.chars()
        .map(|ch| match ch {
            '\u{2014}' => b'-',
            _ if (ch as u32) <= 0xFF => ch as u32 as u8,
            _ => b'?',
        })
        .collect()
}

/// The C# relay cap (`Server.Dispatch.cs` CHATMESSAGE: `Message.Length > 255`),
/// applied to the UTF-16 code-unit count exactly like the C# `Substring`.
fn cap(text: &str, limit: usize) -> String {
    if text.encode_utf16().count() <= limit {
        return text.to_owned();
    }
    let mut out = String::new();
    let mut used = 0usize;
    for ch in text.chars() {
        let width = ch.len_utf16();
        if used + width > limit {
            break;
        }
        out.push(ch);
        used += width;
    }
    out
}

/// `FM_CS_CHATMESSAGE` (23). C# `ChatMessage.Encode`: the nullable `CB_ZTS`
/// `Message` blob (trailing spaces trimmed, one NUL) at the fixed-region end,
/// the 16-byte `ChatData` block and the `oidTarget`/`otTarget` pair.
#[allow(clippy::too_many_arguments)]
pub fn chat_message(
    sid_sender: i16,
    chat_target: i32,
    oid_recipient: i16,
    voice_over: i16,
    command_id: i8,
    object_model: bool,
    oid_target: i16,
    ot_target: i16,
    text: &str,
) -> Vec<u8> {
    let capped = cap(text, 255);
    let bytes = latin1(&capped);
    let trimmed = bytes.iter().rev().skip_while(|b| **b == b' ').count();
    let total = ChatMessage::FIXED_SIZE + trimmed + 1;
    let mut out = vec![0u8; total];
    let message = ChatMessage {
        sid_sender,
        chat_target,
        oid_recipient,
        voice_over,
        command_id,
        b_object_model: object_model,
        oid_target,
        ot_target,
        message: Some(std::borrow::Cow::Borrowed(&bytes[..trimmed])),
    };
    let used = message.encode(&mut out).expect("chat message fits");
    debug_assert_eq!(used, total);
    out
}

/// `FM_C_VOTE` (19) — C# `Vote.Encode`.
pub fn vote(ballot_id: i16, agree: bool) -> Vec<u8> {
    let mut out = vec![0u8; Vote::FIXED_SIZE];
    Vote { ballot_id, agree }
        .encode(&mut out)
        .expect("vote fits");
    out
}

/// `FM_CS_PLAYER_READY` (45) — C# `PlayerReady.Encode`.
pub fn player_ready(f_ready: bool, ship_id: i16) -> Vec<u8> {
    let mut out = vec![0u8; PlayerReady::FIXED_SIZE];
    PlayerReady { f_ready, ship_id }
        .encode(&mut out)
        .expect("player ready fits");
    out
}

/// `FM_CS_FORCE_TEAM_READY` (47) — C# `ForceTeamReady.Encode`.
pub fn force_team_ready(side_id: i16, force_ready: bool) -> Vec<u8> {
    let mut out = vec![0u8; ForceTeamReady::FIXED_SIZE];
    ForceTeamReady {
        side_id,
        f_force_ready: force_ready,
    }
    .encode(&mut out)
    .expect("force ready fits");
    out
}

/// `FM_S_TEAM_READY` (46) — C# `TeamReady.Encode`.
pub fn team_ready(side_id: i16, ready: bool) -> Vec<u8> {
    let mut out = vec![0u8; TeamReady::FIXED_SIZE];
    TeamReady {
        side_id,
        f_ready: ready,
    }
    .encode(&mut out)
    .expect("team ready fits");
    out
}

/// `FM_S_MISSION_STAGE` (37) — C# `MissionStageMessage.Encode`.
pub fn mission_stage(stage: i32) -> Vec<u8> {
    let mut out = vec![0u8; MissionStage::FIXED_SIZE];
    MissionStage { stage }
        .encode(&mut out)
        .expect("mission stage fits");
    out
}

/// `FM_S_BALLOT` (17) — C# `Ballot.Encode`: the proposal text blob at the
/// fixed-region end, `TimeExpiration` the raw native millisecond `Time`.
pub fn ballot(
    text: &str,
    ot_initiator: i16,
    oid_initiator: i16,
    ballot_id: i16,
    time_expiration: u32,
    hide_to_leader: bool,
) -> Vec<u8> {
    let bytes = latin1(text);
    let trimmed = bytes.iter().rev().skip_while(|b| **b == b' ').count();
    let total = Ballot::FIXED_SIZE + trimmed + 1;
    let mut out = vec![0u8; total];
    let message = Ballot {
        ot_initiator,
        oid_initiator,
        ballot_id,
        time_expiration,
        hide_to_leader,
        ballot_text: Some(std::borrow::Cow::Borrowed(&bytes[..trimmed])),
    };
    let used = message.encode(&mut out).expect("ballot fits");
    debug_assert_eq!(used, total);
    out
}

/// `FM_CS_QUIT_MISSION` (124) — C# `QuitMission.Encode` (the `zts` kind always
/// writes the trimmed message plus one NUL).
pub fn quit_mission(ship_id: i16, reason: i32, message: &str) -> Vec<u8> {
    let bytes = latin1(message);
    let trimmed = bytes.iter().rev().skip_while(|b| **b == b' ').count();
    let total = QuitMission::FIXED_SIZE + trimmed + 1;
    let mut out = vec![0u8; total];
    let msg = QuitMission {
        ship_id,
        reason,
        message: Some(std::borrow::Cow::Borrowed(&bytes[..trimmed])),
    };
    let used = msg.encode(&mut out).expect("quit mission fits");
    debug_assert_eq!(used, total);
    out
}

/// `FM_CS_ORDER_CHANGE` (93) with the accepted slot — C# `OrderChange.Encode`.
pub fn order_change(ship_id: i16, object_id: i16, object_type: i16, command_id: i16) -> Vec<u8> {
    let mut out = vec![0u8; OrderChange::FIXED_SIZE];
    OrderChange {
        ship_id,
        object_id,
        object_type,
        command_id: command_id as i8,
        command: 1, // CmdAccepted
    }
    .encode(&mut out)
    .expect("order change fits");
    out
}

/// The countdown announcement pair: `PING` carrying the server clock sample
/// plus `SET_START_TIME` (`Server.Lobby.cs` `CountdownPacket`), in that order.
pub fn countdown_packet(server_ms: u32, target_ms: u32) -> Vec<Vec<u8>> {
    let mut ping = vec![0u8; Ping::FIXED_SIZE];
    Ping {
        time_client: 0,
        time_server: server_ms,
        fmg: 0,
    }
    .encode(&mut ping)
    .expect("ping fits");
    let mut set = vec![0u8; SetStartTime::FIXED_SIZE];
    SetStartTime {
        time_start: target_ms,
    }
    .encode(&mut set)
    .expect("set start time fits");
    vec![ping, set]
}

/// `FM_S_SHIP_DELETE` (20) — C# `ShipDelete.ForLoggedOffShip` (`SdrLoggedOff =
/// 4`), the release path's sector audience notice
/// (`Server.Lifecycle.cs:2844-2853`).
pub fn ship_delete(ship_id: i16, sdr: i32) -> Vec<u8> {
    let mut out = vec![0u8; ShipDelete::FIXED_SIZE];
    ShipDelete { ship_id, sdr }
        .encode(&mut out)
        .expect("ship delete fits");
    out
}
