use crate::wire::{frame, messages_001_035::ChatMessage, schema::SchemaError};
use std::borrow::Cow;
#[derive(Clone, Copy, Debug)]
pub struct NoticePeer {
    pub ship: i16,
    pub same_mission: bool,
    pub side: Option<i16>,
    pub seen: bool,
    pub friendly: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct Notice<'a> {
    pub side: Option<i16>,
    pub owner_name: &'a str,
    pub name: &'a str,
    pub sector_name: &'a str,
    pub active: bool,
}
/// WinTrek/trekigc.cpp:3019-3067 informed-side routing and cue policy;
/// Server.ProbeNotifications.cs's exact C# text, CHATMESSAGE and packet CRC.
/// Reuse text and packet buffers; grow text only at new name-size peaks.
pub fn probe_notice(
    notice: Notice<'_>,
    peer: NoticePeer,
    text: &mut Vec<u8>,
    packet: &mut [u8],
) -> Result<Option<usize>, SchemaError> {
    if !peer.same_mission || peer.side != notice.side && (peer.side.is_none() || !peer.seen) {
        return Ok(None);
    }
    text.clear();
    fn ascii(out: &mut Vec<u8>, s: &str) {
        out.extend(s.chars().map(|c| if c.is_ascii() { c as u8 } else { b'?' }));
    }
    if !peer.friendly {
        ascii(text, notice.owner_name);
        text.push(b' ');
    }
    ascii(text, notice.name);
    text.extend_from_slice(if notice.active {
        b" active in "
    } else {
        b" in "
    });
    ascii(text, notice.sector_name);
    if !notice.active {
        text.extend_from_slice(b" was destroyed");
    }
    let message = ChatMessage {
        sid_sender: -1,
        chat_target: 6,
        oid_recipient: peer.ship,
        voice_over: if notice.active || peer.friendly {
            1035
        } else {
            1036
        },
        command_id: -1,
        b_object_model: false,
        oid_target: -1,
        ot_target: -1,
        message: Some(Cow::Borrowed(text)),
    };
    let n = message.encode(packet)?;
    if packet.len() < n + 4 {
        return Err(SchemaError::BufferTooSmall {
            need: n + 4,
            have: packet.len(),
        });
    }
    let crc = frame::crc(&packet[..n]);
    packet[n..n + 4].copy_from_slice(&crc.to_le_bytes());
    Ok(Some(n + 4))
}
