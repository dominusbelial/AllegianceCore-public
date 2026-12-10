//! `CaptureStream.cs:49-108`: capture framing (unnumbered fd216f2b milestone), outside the packet CRC.
use std::fmt::Write as _;

pub const HEADER_SIZE: usize = 5;
pub const MAX_PACKET_BYTES: usize = 64 * 1024 * 1024;

/// No flush; raw packet bytes are never changed or resealed.
pub fn append(out: &mut Vec<u8>, sent: bool, packet: &[u8]) {
    out.push(if sent { b'S' } else { b'R' });
    out.extend_from_slice(&(packet.len() as u32).to_le_bytes());
    out.extend_from_slice(packet);
}

#[derive(Debug, PartialEq, Eq)]
pub struct Record<'a> {
    pub sent: bool,
    pub packet: &'a [u8],
}
#[derive(Debug, PartialEq, Eq)]
pub struct Parsed<'a> {
    pub records: Vec<Record<'a>>,
    pub truncated: bool,
    pub diagnostic: Option<String>,
    pub offset: i64,
}

/// Tolerant parser, including C#'s signed length diagnostics and absolute offset
/// within a requested window (`CaptureStream.Read`). Invalid windows are rejected.
pub fn read(buffer: &[u8], start: usize, count: usize) -> Parsed<'_> {
    let mut out = Parsed {
        records: Vec::new(),
        truncated: false,
        diagnostic: None,
        offset: -1,
    };
    let Some(end) = start.checked_add(count).filter(|end| *end <= buffer.len()) else {
        out.truncated = true;
        out.offset = start as i64;
        out.diagnostic = Some("invalid capture window".into());
        return out;
    };
    let mut off = start;
    while end - off >= HEADER_SIZE {
        let dir = buffer[off];
        let len = i32::from_le_bytes(buffer[off + 1..off + 5].try_into().expect("header"));
        let diagnostic = if dir != b'S' && dir != b'R' {
            Some(format!(
                "unknown direction marker 0x{dir:02X} at offset {off}"
            ))
        } else if len < 0 || len as usize > MAX_PACKET_BYTES {
            Some(format!("implausible packet length {len} at offset {off}"))
        } else if end - off - HEADER_SIZE < len as usize {
            Some(format!(
                "frame at offset {off} declares {len}-byte packet, only {} bytes remain (truncated capture)",
                end - off - HEADER_SIZE
            ))
        } else {
            None
        };
        if diagnostic.is_some() {
            out.truncated = true;
            out.offset = off as i64;
            out.diagnostic = diagnostic;
            return out;
        }
        let next = off + HEADER_SIZE + len as usize;
        out.records.push(Record {
            sent: dir == b'S',
            packet: &buffer[off + HEADER_SIZE..next],
        });
        off = next;
    }
    if off < end {
        out.truncated = true;
        out.offset = off as i64;
        out.diagnostic = Some(format!(
            "leftover {} trailing byte(s) after last frame",
            end - off
        ));
    }
    out
}

pub fn hex(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        write!(out, "{b:02x}").expect("string");
    }
    out
}
