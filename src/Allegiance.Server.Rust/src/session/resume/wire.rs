//! The resume plane's message encoders.
//!
//! Every message is built by the crate's shared wire codecs (`crate::wire`, the
//! RS-H14/H15 schema), i.e. the same bytes the C# message classes write. This
//! module only chooses the values and the order, mirroring the C# constructions:
//!
//! * `LOGONACK` — `Server.ReconnectGrace.cs:327-336` (`LogonAck.cs`).
//! * `SHIP_DELETE(20, SDR_LOGGEDOFF)` — `Server.Lifecycle.cs:2820-2845`
//!   (`ShipDelete.ForLoggedOffShip`, `ShipDelete.cs:93-94`).
//! * `PROMOTE(189)` — `Server.SideDeparture.cs:20` /
//!   `Server.Lifecycle.cs:2372` (`Promote.cs`).
//! * `SET_TEAM_LEADER(121)` / `SET_MISSION_OWNER(123)` — `Server.Lobby.cs:2357-2373`.
//! * `QUIT_MISSION(124)` / `QUIT_SIDE(126)` — `Server.Lobby.cs:2379-2397`.
//! * `GAIN_FLAG(156)` — `Server.Docking.cs:1294` (`GainFlag.cs`).
//! * `AUTO_ACCEPT(52)` — `Server.Lobby.cs:3890` (`AutoAccept.cs`).
//! * `DELPOSITIONREQ(42, DPR_Rejected)` — `Server.Lobby.cs:3235`.

use crate::wire::messages_001_035::{LogonAck, ShipDelete};
use crate::wire::messages_036_069::{AutoAccept, DelPositionReq};
use crate::wire::messages_113_166::{
    GainFlag, QuitMission, QuitSide, SetMissionOwner, SetTeamLeader,
};
use crate::wire::messages_167_200::Promote;
use std::borrow::Cow;

/// One outbound packet: the recipient and its packed messages in send order.
#[derive(Clone, Debug, PartialEq)]
pub struct Packet {
    pub recipient: u32,
    pub messages: Vec<Vec<u8>>,
}

impl Packet {
    pub fn single(recipient: u32, message: Vec<u8>) -> Self {
        Self {
            recipient,
            messages: vec![message],
        }
    }
}

/// `SDR_LOGGEDOFF` (`Messages.h:191`, `ShipDelete.SdrLoggedOff = 4`).
pub const SDR_LOGGEDOFF: i32 = 4;
/// `DPR_Rejected` (`DelPositionReqReason.Rejected = 0`).
pub const DPR_REJECTED: i32 = 0;
/// `QSR_Quit` (`QuitSideReason.Quit = 8`).
pub const QSR_QUIT: i32 = 8;
/// `QSR_LinkDead` (`QuitSideReason.LinkDead = 9`).
pub const QSR_LINKDEAD: i32 = 9;
/// `QSR_SwitchingSides` (`QuitSideReason.SwitchingSides = 13`).
pub const QSR_SWITCHING_SIDES: i32 = 13;

/// `.NET Encoding.Latin1` as the C# wire writers see it (EM DASH folds to '-').
pub fn latin1(text: &str) -> Vec<u8> {
    text.chars()
        .map(|ch| match ch {
            '\u{2014}' => b'-',
            other => {
                let scalar = other as u32;
                if scalar < 0x100 { scalar as u8 } else { b'?' }
            }
        })
        .collect()
}

fn encode<F>(fixed: usize, extra: usize, build: F) -> Vec<u8>
where
    F: FnOnce(&mut [u8]) -> usize,
{
    let mut buf = vec![0u8; fixed + extra];
    let used = build(&mut buf);
    buf.truncate(used);
    buf
}

/// `LogonAck` for a resumed seat (`Server.ReconnectGrace.cs:327-336`):
/// `"Welcome back {name}"`, `timeServer = req.Time + 1`, the SAME ship id,
/// `fValidated`, `fRetry = false`, gameplay `cookie = 0`.
pub fn logon_ack(name: &str, time: u32, ship_id: i16) -> Vec<u8> {
    let text = format!("Welcome back {name}");
    let bytes = latin1(&text);
    let ack = LogonAck {
        char_name_or_failure_reason: Some(Cow::Owned(bytes.clone())),
        time_server: time.wrapping_add(1),
        ship_id,
        f_validated: true,
        f_retry: false,
        cookie: 0,
    };
    encode(LogonAck::FIXED_SIZE, bytes.len() + 8, |out| {
        ack.encode(out).unwrap_or(0)
    })
}

/// `SHIP_DELETE(20, SDR_LOGGEDOFF)` (`ShipDelete.ForLoggedOffShip`).
pub fn ship_delete(ship_id: i16) -> Vec<u8> {
    let message = ShipDelete {
        ship_id,
        sdr: SDR_LOGGEDOFF,
    };
    encode(ShipDelete::FIXED_SIZE, 0, |out| {
        message.encode(out).unwrap_or(0)
    })
}

/// `PROMOTE(189)` — the promoted ship id.
pub fn promote(ship_id: i16) -> Vec<u8> {
    let message = Promote {
        ship_id_promoted: ship_id,
    };
    encode(Promote::FIXED_SIZE, 0, |out| {
        message.encode(out).unwrap_or(0)
    })
}

/// `SET_TEAM_LEADER(121)`.
pub fn set_team_leader(side_id: i16, ship_id: i16) -> Vec<u8> {
    let message = SetTeamLeader { side_id, ship_id };
    encode(SetTeamLeader::FIXED_SIZE, 0, |out| {
        message.encode(out).unwrap_or(0)
    })
}

/// `SET_MISSION_OWNER(123)`.
pub fn set_mission_owner(side_id: i16, ship_id: i16) -> Vec<u8> {
    let message = SetMissionOwner { side_id, ship_id };
    encode(SetMissionOwner::FIXED_SIZE, 0, |out| {
        message.encode(out).unwrap_or(0)
    })
}

/// `QUIT_MISSION(124)` with the departure message (empty for the disconnect
/// path, `""` in `RetireDepartedPeer`).
pub fn quit_mission(ship_id: i16, reason: i32, message: &str) -> Vec<u8> {
    let text = latin1(message);
    let body = QuitMission {
        ship_id,
        reason,
        message: if text.is_empty() {
            None
        } else {
            Some(Cow::Owned(text.clone()))
        },
    };
    encode(
        QuitMission::FIXED_SIZE,
        if text.is_empty() { 1 } else { text.len() + 1 },
        |out| body.encode(out).unwrap_or(0),
    )
}

/// `QUIT_SIDE(126)` — the voluntary side departure (`BroadcastQuitSide`).
pub fn quit_side(ship_id: i16, reason: i32) -> Vec<u8> {
    let body = QuitSide {
        ship_id,
        reason,
        message: None,
    };
    encode(QuitSide::FIXED_SIZE, 1, |out| body.encode(out).unwrap_or(0))
}

/// `GAIN_FLAG(156)` with the native `NA` secure announce: the flag owner is
/// `NA`, the recipient is the departing ship, not docked, no part.
pub fn gain_flag(ship_id: i16) -> Vec<u8> {
    let message = GainFlag {
        sideid_flag: GainFlag::NA,
        shipid_recipient: ship_id,
        b_is_treasure_docked: false,
        parttypeid_docked: 0,
    };
    encode(GainFlag::FIXED_SIZE, 0, |out| {
        message.encode(out).unwrap_or(0)
    })
}

/// `AUTO_ACCEPT(52)` — a side emptied before the start turns auto-accept on.
pub fn auto_accept(side_id: i16, accept: bool) -> Vec<u8> {
    let message = AutoAccept {
        side_id,
        f_auto_accept: accept,
    };
    encode(AutoAccept::FIXED_SIZE, 0, |out| {
        message.encode(out).unwrap_or(0)
    })
}

/// `DELPOSITIONREQ(42, DPR_Rejected)` for a departed player's pending request.
pub fn del_position_req(ship_id: i16, side_id: i16, reason: i32) -> Vec<u8> {
    let message = DelPositionReq {
        ship_id,
        side_id,
        reason,
    };
    encode(DelPositionReq::FIXED_SIZE, 0, |out| {
        message.encode(out).unwrap_or(0)
    })
}

/// The message id of an encoded message (offset 2, little endian).
pub fn fmid(message: &[u8]) -> u16 {
    u16::from_le_bytes([message[2], message[3]])
}
