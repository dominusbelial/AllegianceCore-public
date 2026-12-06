//! Packet framing and the FedMsg CRC, ported from the C# oracle
//! `src/Allegiance.Core/Wire/FedPacket.cs`, `FedMsgCrc.cs` and
//! `FedMessageHeader.cs`, which in turn port native
//! `_Utility/Messages.cpp:529-537, 940-1000` and `_Utility/CRC.cpp:162-176`.
//!
//! A packet is a flat concatenation of messages followed by one 4-byte
//! little-endian CRC over the message bytes only (`Messages.cpp:529-537`,
//! `1015-1018`, `PfmGetNext` at `451-471`). Nothing here touches a socket.
//!
//! Refusal shapes are the C# ones: every one of them raises
//! `Allegiance.Core.Wire.FedCrcException` with the exact invariant-culture
//! message, because the C# framing layer has a single exception class. The
//! walk order of the checks (count cap, partial header, cbmsg sanity) is the
//! C# order, so a malformed packet that trips two checks reports the same one.

use core::fmt::Write as _;

/// Wire width of the trailing CRC, in bytes (`FedPacket.CrcWidth`).
pub const CRC_WIDTH: usize = 4;

/// Wire width of `FEDMESSAGE` (`messagecore.h:35-46`): `cbmsg` then `fmid`.
pub const HEADER_SIZE: usize = 4;

/// P315 (H3) hard cap on messages decoded from one packet
/// (`FedPacket.MaxMessagesPerPacket`). Native has no cap (`PfmGetNext` walks on
/// `cbmsg` only); 256 is far beyond a legitimate frame, so exceeding it rejects
/// the whole packet instead of decoding millions of 4-byte messages in one tick.
pub const MAX_MESSAGES_PER_PACKET: usize = 256;

/// Initial CRC register, also the per-packet seed (`FedMsgCrc.Seed`).
pub const CRC_SEED: u32 = 0xFFFF_FFFF;

/// Reflected IEEE-802.3 (PKZIP) polynomial, `CRC.cpp:11-92`.
const CRC_POLYNOMIAL: u32 = 0xEDB88320;

const CRC_TABLE: [u32; 256] = build_crc_table();

const fn build_crc_table() -> [u32; 256] {
    let mut table = [0u32; 256];
    let mut i = 0;
    while i < 256 {
        let mut c = i as u32;
        let mut k = 0;
        while k < 8 {
            c = if c & 1 != 0 {
                CRC_POLYNOMIAL ^ (c >> 1)
            } else {
                c >> 1
            };
            k += 1;
        }
        table[i] = c;
        i += 1;
    }
    table
}

/// One `update_crc` step (`CRC.cpp:98-102`, `FedMsgCrc.Step`): fold a byte into
/// the running register. Seed with [`CRC_SEED`].
#[inline]
pub fn crc_step(state: u32, byte: u8) -> u32 {
    CRC_TABLE[(state ^ u32::from(byte)) as u8 as usize] ^ (state >> 8)
}

/// The wire CRC of `data`: reflected IEEE table, all-ones seed, **no** final
/// XOR, and a zero result mapped to one (`CRC.cpp:162-176`, `FedMsgCrc.Compute`).
pub fn crc(data: &[u8]) -> u32 {
    let mut state = CRC_SEED;
    for &byte in data {
        state = crc_step(state, byte);
    }
    if state == 0 { 1 } else { state }
}

/// A framing refusal. Each variant is `FedCrcException` in C#; the class and
/// message strings are the oracle's.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum FrameError {
    /// `packet shorter than the CRC slot`.
    ShortPacket,
    /// `CRC mismatch: got 0x{actual:X8}, packet 0x{expected:X8}`.
    CrcMismatch { actual: u32, expected: u32 },
    /// `packet carries more than {MAX_MESSAGES_PER_PACKET} messages ({msgBytes} message-bytes) — implausible, rejected`.
    TooManyMessages { msg_bytes: usize },
    /// `partial message header in packet`.
    PartialHeader,
    /// `invalid cbmsg {cbmsg} at offset {offset}`.
    InvalidCbmsg { cbmsg: u16, offset: usize },
}

impl FrameError {
    /// The C# exception class the oracle raises for this shape.
    pub fn class(&self) -> &'static str {
        "Allegiance.Core.Wire.FedCrcException"
    }

    /// The oracle's invariant-culture exception message, byte for byte.
    pub fn message(&self) -> String {
        let mut out = String::new();
        match *self {
            Self::ShortPacket => out.push_str("packet shorter than the CRC slot"),
            Self::CrcMismatch { actual, expected } => {
                let _ = write!(
                    out,
                    "CRC mismatch: got 0x{actual:08X}, packet 0x{expected:08X}"
                );
            }
            Self::TooManyMessages { msg_bytes } => {
                let _ = write!(
                    out,
                    "packet carries more than {MAX_MESSAGES_PER_PACKET} messages ({msg_bytes} message-bytes) — implausible, rejected"
                );
            }
            Self::PartialHeader => out.push_str("partial message header in packet"),
            Self::InvalidCbmsg { cbmsg, offset } => {
                let _ = write!(out, "invalid cbmsg {cbmsg} at offset {offset}");
            }
        }
        out
    }
}

impl core::fmt::Display for FrameError {
    fn fmt(&self, f: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        f.write_str(&self.message())
    }
}

impl std::error::Error for FrameError {}

/// A buffer shortfall while packing. C# allocates `total + 4` itself, so this
/// has no C# counterpart; it is a port-only refusal for a caller-supplied
/// buffer (`PackError::class` says so).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PackError {
    /// The destination buffer is smaller than `total + CRC_WIDTH`.
    BufferTooSmall { need: usize, have: usize },
    /// `total + CRC_WIDTH` does not fit in the C# `int` packet length.
    LengthOverflow { total: usize },
}

impl PackError {
    pub fn class(&self) -> &'static str {
        match self {
            Self::BufferTooSmall { .. } => {
                "port-only: caller buffer too small (C# allocates the packet)"
            }
            Self::LengthOverflow { .. } => "System.OverflowException",
        }
    }

    pub fn message(&self) -> String {
        match *self {
            Self::BufferTooSmall { need, have } => {
                format!("packet buffer too small: need {need}, have {have}")
            }
            Self::LengthOverflow { total } => {
                format!("packet length {total} overflows the C# int packet size")
            }
        }
    }
}

impl core::fmt::Display for PackError {
    fn fmt(&self, f: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        f.write_str(&self.message())
    }
}

impl std::error::Error for PackError {}

/// The header of one message: `ushort cbmsg` at 0, `ushort fmid` at 2, both
/// little-endian (`messagecore.h:21,27,28`; `FedMessageHeader.Read`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Header {
    pub cbmsg: u16,
    pub fmid: u16,
}

impl Header {
    /// Read the base header, or `None` when `buf` is shorter than
    /// [`HEADER_SIZE`] (the C# helper raises `ArgumentException` there; the
    /// schema envelope turns the `None` into the same exception class).
    pub fn read(buf: &[u8]) -> Option<Self> {
        if buf.len() < HEADER_SIZE {
            return None;
        }
        Some(Self {
            cbmsg: u16::from_le_bytes([buf[0], buf[1]]),
            fmid: u16::from_le_bytes([buf[2], buf[3]]),
        })
    }

    /// Total wire width of a packed packet with no messages: [`CRC_WIDTH`].
    pub const EMPTY_PACKET_LEN: usize = CRC_WIDTH;
}

/// A verified packet. Borrows the received bytes; walking it allocates nothing.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Frame<'a> {
    message_bytes: &'a [u8],
    count: usize,
}

impl<'a> Frame<'a> {
    /// Compute the CRC over `packet[..len-4]`, compare it with the trailing
    /// CRC, then validate the message walk (`FedPacket.Unpack`).
    pub fn unpack(packet: &'a [u8]) -> Result<Self, FrameError> {
        if packet.len() < CRC_WIDTH {
            return Err(FrameError::ShortPacket);
        }
        let msg_bytes = packet.len() - CRC_WIDTH;
        let expected = u32::from_le_bytes([
            packet[msg_bytes],
            packet[msg_bytes + 1],
            packet[msg_bytes + 2],
            packet[msg_bytes + 3],
        ]);
        let actual = crc(&packet[..msg_bytes]);
        if actual != expected {
            return Err(FrameError::CrcMismatch { actual, expected });
        }
        let message_bytes = &packet[..msg_bytes];
        let count = walk(message_bytes)?;
        Ok(Self {
            message_bytes,
            count,
        })
    }

    /// Number of messages the packet carries.
    pub fn len(&self) -> usize {
        self.count
    }

    pub fn is_empty(&self) -> bool {
        self.count == 0
    }

    /// The message region (packet bytes without the trailing CRC).
    pub fn message_bytes(&self) -> &'a [u8] {
        self.message_bytes
    }

    /// Borrowed message slices in wire order. Infallible because the walk was
    /// validated by [`Frame::unpack`].
    pub fn messages(&self) -> Messages<'a> {
        Messages {
            rest: self.message_bytes,
        }
    }

    /// The header of message `index` (0-based), if present.
    pub fn header(&self, index: usize) -> Option<Header> {
        self.messages().nth(index).and_then(Header::read)
    }
}

/// Iterator over a verified packet's borrowed message slices.
#[derive(Debug, Clone)]
pub struct Messages<'a> {
    rest: &'a [u8],
}

impl<'a> Iterator for Messages<'a> {
    type Item = &'a [u8];

    fn next(&mut self) -> Option<Self::Item> {
        if self.rest.len() < HEADER_SIZE {
            return None;
        }
        let cbmsg = usize::from(u16::from_le_bytes([self.rest[0], self.rest[1]]));
        if cbmsg == 0 || cbmsg > self.rest.len() {
            return None;
        }
        let (message, rest) = self.rest.split_at(cbmsg);
        self.rest = rest;
        Some(message)
    }
}

/// The C# `PfmGetNext` / `FedPacket.Unpack` walk, in the oracle's check order.
fn walk(message_bytes: &[u8]) -> Result<usize, FrameError> {
    let mut pos = 0usize;
    let mut count = 0usize;
    while pos < message_bytes.len() {
        if count >= MAX_MESSAGES_PER_PACKET {
            return Err(FrameError::TooManyMessages {
                msg_bytes: message_bytes.len(),
            });
        }
        let remaining = message_bytes.len() - pos;
        if remaining < HEADER_SIZE {
            return Err(FrameError::PartialHeader);
        }
        let cbmsg = u16::from_le_bytes([message_bytes[pos], message_bytes[pos + 1]]);
        if cbmsg == 0 || pos + usize::from(cbmsg) > message_bytes.len() {
            return Err(FrameError::InvalidCbmsg { cbmsg, offset: pos });
        }
        pos += usize::from(cbmsg);
        count += 1;
    }
    Ok(count)
}

/// Packet length for `messages`: the flattened message bytes plus the CRC slot
/// (`FedPacket.Pack`).
pub fn packed_len(messages: &[&[u8]]) -> Result<usize, PackError> {
    let mut total = 0usize;
    for message in messages {
        total = total
            .checked_add(message.len())
            .ok_or(PackError::LengthOverflow { total: usize::MAX })?;
    }
    let need = total
        .checked_add(CRC_WIDTH)
        .ok_or(PackError::LengthOverflow { total })?;
    if need > i32::MAX as usize {
        return Err(PackError::LengthOverflow { total });
    }
    Ok(need)
}

/// Pack `messages` into `out` exactly as the C# send path does: concatenate,
/// then append the little-endian CRC of the message bytes. Returns the used
/// length. Zero allocation.
pub fn pack_into(messages: &[&[u8]], out: &mut [u8]) -> Result<usize, PackError> {
    let need = packed_len(messages)?;
    if out.len() < need {
        return Err(PackError::BufferTooSmall {
            need,
            have: out.len(),
        });
    }
    let mut pos = 0usize;
    for message in messages {
        out[pos..pos + message.len()].copy_from_slice(message);
        pos += message.len();
    }
    let sum = crc(&out[..pos]);
    out[pos..pos + CRC_WIDTH].copy_from_slice(&sum.to_le_bytes());
    Ok(need)
}

/// Clock the empty packet's exact bytes: a bare CRC of the empty byte run,
/// which the zero guard does not trip (`0xFFFFFFFF`).
pub fn empty_packet() -> [u8; CRC_WIDTH] {
    crc(&[]).to_le_bytes()
}

/// C# `FedMessageCatalog.Name`: the proven ids are named; every other id,
/// including the zero id, is `"(unknown)"`. Native refuses `fmid == 0`
/// outright (`Messages.cpp:947`), C# framing accepts it and the dispatcher
/// refuses it as an unsupported id — see the corpus `packet` rows.
pub fn message_name(fmid: u16) -> &'static str {
    match fmid {
        9 => "SET_BRIEFING_TEXT",
        23 => "CHATMESSAGE",
        35 => "PING",
        76 => "SIDE_ATTRIBUTE_CHANGE",
        _ => "(unknown)",
    }
}

/// Native's receive guard `pfm->fmid > 0` (`Messages.cpp:947`): the zero id is
/// never a message. C# framing does not reject it (`FedPacket.Unpack` has no id
/// check) — the difference is recorded, not smoothed over.
pub fn native_accepts_id(fmid: u16) -> bool {
    fmid > 0
}
