//! Declarative checked-field schema engine (RS-H08).
//!
//! One [`schema!`] declaration describes a message's fixed region (header,
//! var-item slots, fixed fields, exact padding, fixed arrays) and its
//! variable-length tail. The macro generates an allocation-free borrowed-or-copy
//! decode and an encode into a caller buffer, with the placement algorithm of
//! native `PFedMsgCreate` (`_Utility/Messages.cpp:358-438`, ported by C#
//! `Wire/WireWire.cs`): the fixed region is written first in wire order, then
//! the variable blobs are appended after it, `ib` measured from message byte 0.
//!
//! Field offsets are declared explicitly. [`FieldDesc`] records each one, so a
//! byte-level diff can name the field at a differing offset — the negative
//! controls in `tests/Allegiance.Server.Rust.Tests/wire_schema.rs` use it.
//! [`layout_covers`] proves a declaration accounts for every byte of the fixed
//! region exactly once (no undeclared gap, no overlap).
//!
//! The engine models the shapes the C# codecs actually use for the three RS-H08
//! proofs (PING 35, AUTO_ACCEPT 52, SET_BRIEFING_TEXT 9). RS-H10+ extends the
//! field-kind set; no new crate (no proc macro) is introduced.

use std::{borrow::Cow, fmt};

use super::frame::{HEADER_SIZE, Header};

/// One declared field's wire slot, for byte-level diagnostics.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct FieldDesc {
    pub name: &'static str,
    /// Offset from message byte 0.
    pub offset: u16,
    /// Wire width in bytes.
    pub width: u16,
    pub kind: Kind,
}

/// What a declared slot holds.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Kind {
    /// `ushort cbmsg`.
    CbMsg,
    /// `ushort fmid`.
    Fmid,
    U8,
    I8,
    Bool,
    U16,
    I16,
    U32,
    I32,
    U64,
    I64,
    F32,
    F64,
    /// A fixed `[u8; N]` blob (borrowed on decode, copied on encode).
    Bytes,
    /// A fixed `[f32; N]` array (raw IEEE bits, bit-exact both ways).
    F32Array,
    /// Declared alignment padding: zero on encode, ignored on decode, exactly
    /// as the C# writers/readers treat it (`ChatData.cs:50,57,73`).
    Pad,
    /// One `IB`/`CB` var-item descriptor pair.
    VarSlot,
    /// `BytePercentage` — div-240 fraction byte (`_Utility/Utility.h:1307-1358`).
    Percent,
    /// One `CompactControlData` axis, `char/127` (`Igc/igc.h:2333-2346`).
    ControlAxis,
    /// One `CompactTurnRates` axis, `char·2π/127` (`Igc/igc.h:2314-2331`).
    TurnRate,
    /// `CompactVelocity`, 5 bytes (`Igc/igc.h:2275-2312`).
    CompactVelocity,
    /// `CompactOrientation`, 8 bytes (`Igc/igc.h:2137-2175`).
    CompactOrientation,
    /// `CompactPosition`, 6 bytes relative to a viewer reference
    /// (`Igc/igc.h:2198-2255`).
    CompactPosition,
    /// `CompactTime`, 2 bytes relative to a message time reference
    /// (`Igc/igc.h:2178-2196`).
    CompactTime,
    /// `CompactShipFractions`, 6 `BytePercentage` bytes (`Igc/igc.h:2352-2410`).
    CompactFractions,
}

impl Kind {
    /// Stable name used in diagnostics and in the oracle corpus comparison.
    pub fn name(self) -> &'static str {
        match self {
            Self::CbMsg => "CbMsg",
            Self::Fmid => "Fmid",
            Self::U8 => "U8",
            Self::I8 => "I8",
            Self::Bool => "Bool",
            Self::U16 => "U16",
            Self::I16 => "I16",
            Self::U32 => "U32",
            Self::I32 => "I32",
            Self::U64 => "U64",
            Self::I64 => "I64",
            Self::F32 => "F32",
            Self::F64 => "F64",
            Self::Bytes => "Bytes",
            Self::F32Array => "F32Array",
            Self::Pad => "Pad",
            Self::VarSlot => "VarSlot",
            Self::Percent => "Percent",
            Self::ControlAxis => "ControlAxis",
            Self::TurnRate => "TurnRate",
            Self::CompactVelocity => "CompactVelocity",
            Self::CompactOrientation => "CompactOrientation",
            Self::CompactPosition => "CompactPosition",
            Self::CompactTime => "CompactTime",
            Self::CompactFractions => "CompactFractions",
        }
    }
}

/// A decode or encode refusal. Decode refusals use the C# exception class and
/// invariant-culture message the oracle raises; encode refusals are port-only
/// (C# allocates the destination itself).
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum SchemaError {
    /// `System.ArgumentException` — per-codec length/id/cbmsg checks.
    Argument(String),
    /// `System.ArgumentOutOfRangeException` — a span read past the message.
    ArgumentOutOfRange,
    /// `System.ArgumentOutOfRangeException` with the C# message text (RS-H16:
    /// the `WireReader` slice refusals carry their own message, e.g.
    /// `reader past end: need {n}, have {m} (Parameter 'n')`,
    /// `WireWire.cs:158-163`). The stored string is the exact C#
    /// `Exception.Message`, parameter suffix included.
    ArgumentOutOfRangeMessage(String),
    /// Port-only: the caller's buffer is smaller than the message.
    BufferTooSmall { need: usize, have: usize },
}

impl SchemaError {
    pub fn class(&self) -> &'static str {
        match self {
            Self::Argument(_) => "System.ArgumentException",
            Self::ArgumentOutOfRange => "System.ArgumentOutOfRangeException",
            Self::ArgumentOutOfRangeMessage(_) => "System.ArgumentOutOfRangeException",
            Self::BufferTooSmall { .. } => {
                "port-only: caller buffer too small (C# allocates the message)"
            }
        }
    }

    pub fn message(&self) -> String {
        match self {
            Self::Argument(message) => message.clone(),
            Self::ArgumentOutOfRange => {
                "Specified argument was out of the range of valid values.".to_string()
            }
            Self::ArgumentOutOfRangeMessage(message) => message.clone(),
            Self::BufferTooSmall { need, have } => {
                format!("message buffer too small: need {need}, have {have}")
            }
        }
    }
}

impl fmt::Display for SchemaError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.message())
    }
}

impl std::error::Error for SchemaError {}

/// The envelope checks every C# codec performs in this order: minimum length,
/// header, `fmid`, `cbmsg == buffer length`.
pub fn check_envelope(
    name: &str,
    fixed_size: usize,
    fmid: u16,
    buf: &[u8],
) -> Result<Header, SchemaError> {
    if buf.len() < fixed_size {
        return Err(SchemaError::Argument(format!(
            "{name} needs >= {fixed_size} bytes, got {}",
            buf.len()
        )));
    }
    let header = Header::read(buf).ok_or_else(|| {
        SchemaError::Argument(format!("FedMessageHeader needs >= {HEADER_SIZE} bytes"))
    })?;
    if header.fmid != fmid {
        return Err(SchemaError::Argument(format!(
            "expected {name} fmid={fmid}, got {}",
            header.fmid
        )));
    }
    if usize::from(header.cbmsg) != buf.len() {
        return Err(SchemaError::Argument(format!(
            "cbmsg={} != buffer length {}",
            header.cbmsg,
            buf.len()
        )));
    }
    Ok(header)
}

/// `CB_ZTS` blob width (`ZtsBlob.BlobSize`): trailing spaces trimmed, plus the
/// trailing NUL. An absent item (decoded `cb == 0`) re-encodes as the empty C
/// string, which is what C# does: `SetBriefingText.Encode` always calls
/// `ZtsBlob.Write` over `Text` (`""` when the wire item was absent), yielding
/// `cb = 1` and one NUL. The C# *nullable* tail (`ChatMessage`'s
/// `MessageIsAbsent` path, which writes `cb = 0`) is a separate declaration and
/// belongs to RS-H10+.
pub fn zts_len(payload: Option<&[u8]>) -> usize {
    trim_trailing_spaces(payload.unwrap_or_default()) + 1
}

fn trim_trailing_spaces(payload: &[u8]) -> usize {
    let mut n = payload.len();
    while n > 0 && payload[n - 1] == b' ' {
        n -= 1;
    }
    n
}

/// Decode one var slot: `cb == 0` means the item is absent (`FM_VAR_REF`,
/// `messagecore.h:696`); otherwise the payload is `buf[ib..ib+cb]` with the
/// trailing NUL dropped (`ZtsBlob.Read`). Out-of-range reads are the C#
/// `ArgumentOutOfRangeException` that `Span.Slice` raises.
pub fn read_zts<'a>(buf: &'a [u8], slot: u16) -> Result<Option<Cow<'a, [u8]>>, SchemaError> {
    let slot = slot as usize;
    if slot + 4 > buf.len() {
        return Err(SchemaError::ArgumentOutOfRange);
    }
    let ib = usize::from(u16::from_le_bytes([buf[slot], buf[slot + 1]]));
    let cb = usize::from(u16::from_le_bytes([buf[slot + 2], buf[slot + 3]]));
    if cb == 0 {
        return Ok(None);
    }
    let end = ib.checked_add(cb).filter(|&end| end <= buf.len());
    let Some(end) = end else {
        return Err(SchemaError::ArgumentOutOfRange);
    };
    let mut payload = &buf[ib..end];
    if payload.last() == Some(&0) {
        payload = &payload[..payload.len() - 1];
    }
    Ok(Some(Cow::Borrowed(payload)))
}

/// Append one `CB_ZTS` blob at `cursor`, returning `(ib, cb)`. The blob is
/// always written (`ZtsBlob.Write`), so an absent item becomes the empty C
/// string (`cb = 1`, one NUL) — see [`zts_len`].
pub fn write_zts(
    out: &mut [u8],
    cursor: &mut usize,
    payload: Option<&[u8]>,
) -> Result<(u16, u16), SchemaError> {
    let ib = *cursor;
    let payload = payload.unwrap_or_default();
    let n = trim_trailing_spaces(payload);
    let need = *cursor + n + 1;
    if need > out.len() {
        return Err(SchemaError::BufferTooSmall {
            need,
            have: out.len(),
        });
    }
    out[*cursor..*cursor + n].copy_from_slice(&payload[..n]);
    out[*cursor + n] = 0;
    *cursor = need;
    // C# `(ushort)(n + 1)` is an unchecked cast; mirror it rather than refusing.
    Ok((ib as u16, (n + 1) as u16))
}

/// Decode one **raw** var item (`FM_VAR_ITEM` over length-supplied bytes, no NUL):
/// `cb == 0` is absent (`FM_VAR_REF`), otherwise `buf[ib..ib+cb]`. The C# codecs
/// that carry raw blobs (RANK_INFO's `ranks`, PLAYERINFO's persist list,
/// BUY_LOADOUT's `loadout`, STATIC_MAP_INFO's map array, NEW_SHIP_INSTANCE's
/// `exportData`) read the span with `Span.Slice`, so an out-of-range read is the
/// C# `ArgumentOutOfRangeException`.
pub fn read_blob<'a>(buf: &'a [u8], slot: u16) -> Result<Option<Cow<'a, [u8]>>, SchemaError> {
    let slot = slot as usize;
    if slot + 4 > buf.len() {
        return Err(SchemaError::ArgumentOutOfRange);
    }
    let ib = usize::from(u16::from_le_bytes([buf[slot], buf[slot + 1]]));
    let cb = usize::from(u16::from_le_bytes([buf[slot + 2], buf[slot + 3]]));
    if cb == 0 {
        return Ok(None);
    }
    let Some(end) = ib.checked_add(cb).filter(|&end| end <= buf.len()) else {
        return Err(SchemaError::ArgumentOutOfRange);
    };
    Ok(Some(Cow::Borrowed(&buf[ib..end])))
}

/// Encoded width of a raw var item: the payload length, no NUL.
pub fn blob_len(payload: Option<&[u8]>) -> usize {
    payload.map_or(0, <[u8]>::len)
}

/// Append one raw (`length-supplied`) blob at `cursor`, returning `(ib, cb)`.
/// `ib` is always the blob's address, including an empty payload — the C#
/// writers patch `ib` unconditionally (`BuyLoadoutAck.Encode`,
/// `StaticMapInfo.Encode`'s `FixedSize`, `RankInfo.Encode`'s `w.Position`).
pub fn write_blob(
    out: &mut [u8],
    cursor: &mut usize,
    payload: Option<&[u8]>,
) -> Result<(u16, u16), SchemaError> {
    let ib = *cursor;
    let payload = payload.unwrap_or_default();
    let need = *cursor + payload.len();
    if need > out.len() {
        return Err(SchemaError::BufferTooSmall {
            need,
            have: out.len(),
        });
    }
    out[*cursor..need].copy_from_slice(payload);
    *cursor = need;
    Ok((ib as u16, payload.len() as u16))
}

pub fn patch_u16(out: &mut [u8], offset: usize, value: u16) {
    out[offset..offset + 2].copy_from_slice(&value.to_le_bytes());
}

/// The declared field whose wire slot contains `offset`, for byte-level diffs.
pub fn field_name_at(fields: &[FieldDesc], offset: usize) -> Option<&'static str> {
    fields
        .iter()
        .find(|f| {
            let start = usize::from(f.offset);
            start <= offset && offset < start + usize::from(f.width)
        })
        .map(|f| f.name)
}

/// Prove a declaration covers `0..size` exactly once (header, var slots, fixed
/// fields, pads). Returns the offending byte or overlap on failure.
pub fn layout_covers(size: usize, fields: &[FieldDesc]) -> Result<(), String> {
    let mut owner = vec![None; size];
    for field in fields {
        let start = usize::from(field.offset);
        let width = usize::from(field.width);
        let end = start + width;
        if end > size {
            return Err(format!(
                "{} @{start}+{width} runs past the fixed size {size}",
                field.name
            ));
        }
        for (index, slot) in owner[start..end].iter_mut().enumerate() {
            let byte = start + index;
            if let Some(other) = *slot {
                return Err(format!(
                    "{} and {} overlap at byte {byte}",
                    other, field.name
                ));
            }
            *slot = Some(field.name);
        }
    }
    if let Some(byte) = owner.iter().position(Option::is_none) {
        return Err(format!("byte {byte} of the fixed region is unaccounted"));
    }
    Ok(())
}

/// First differing byte of two buffers: `(offset, expected, actual)`.
pub fn first_difference(expected: &[u8], actual: &[u8]) -> Option<(usize, u8, u8)> {
    let common = expected.len().min(actual.len());
    for offset in 0..common {
        if expected[offset] != actual[offset] {
            return Some((offset, expected[offset], actual[offset]));
        }
    }
    if expected.len() != actual.len() {
        return Some((
            common,
            *expected.get(common).unwrap_or(&0),
            *actual.get(common).unwrap_or(&0),
        ));
    }
    None
}

/// First differing **bit** of two buffers: `(byte_offset, bit, expected_bit, actual_bit)`
/// where `bit` is 0 for the least-significant bit. Used by the RS-H09 negative
/// controls so a one-bit flip is reported by field name, byte and bit rather
/// than only by byte.
pub fn first_bit_difference(expected: &[u8], actual: &[u8]) -> Option<(usize, u8, bool, bool)> {
    let common = expected.len().min(actual.len());
    for offset in 0..common {
        let diff = expected[offset] ^ actual[offset];
        if diff != 0 {
            let bit = diff.trailing_zeros() as u8;
            return Some((
                offset,
                bit,
                expected[offset] & (1 << bit) != 0,
                actual[offset] & (1 << bit) != 0,
            ));
        }
    }
    None
}

/// A named byte/bit difference: the declared field that owns the offset, the
/// offset itself and the bit inside that byte.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct BitDiff {
    pub field: Option<&'static str>,
    pub offset: usize,
    pub bit: u8,
}

/// Locate the first differing bit and name its declared field.
pub fn describe_difference(
    fields: &[FieldDesc],
    expected: &[u8],
    actual: &[u8],
) -> Option<BitDiff> {
    let (offset, bit, _, _) = first_bit_difference(expected, actual)?;
    Some(BitDiff {
        field: field_name_at(fields, offset),
        offset,
        bit,
    })
}

/// Declare one checked little-endian message.
///
/// ```ignore
/// schema! {
///     /// PING (id 35), Messages.h:280-284.
///     pub message Ping as "PING" {
///         fmid = 35;
///         size = 16;
///         fields {
///             u32 time_client @ 4,
///             u32 time_server @ 8,
///             i32 fmg @ 12,
///         }
///         pads {}
///     }
/// }
/// ```
///
/// `fields` holds typed scalars (`u8 u16 u32 u64 i8 i16 i32 i64 f32 f64 bool`),
/// fixed arrays (`bytes(N) name @ off`, `f32x(N) name @ off`) and the var slots
/// are declared in `var { zts name @ slot }`; `pads` declares alignment gaps
/// that must be zero on the wire.
#[macro_export]
macro_rules! schema {
    // ── message without a variable-length tail ────────────────────────────
    (
        $(#[$meta:meta])*
        pub message $name:ident as $wire:literal {
            fmid = $fmid:literal;
            size = $size:literal;
            fields { $( $kind:ident $( ( $n:literal ) )? $f:ident @ $off:literal , )* }
            pads { $( $pn:literal @ $poff:literal , )* }
        }
    ) => {
        $(#[$meta])*
        #[derive(Debug, Clone, Copy, PartialEq)]
        pub struct $name {
            $( pub $f: $crate::schema!(@ty $kind $( ( $n ) )?), )*
        }

        impl $name {
            pub const FMID: u16 = $fmid;
            pub const NAME: &'static str = $wire;
            pub const FIXED_SIZE: usize = $size;

            pub const FIELDS: &'static [$crate::wire::schema::FieldDesc] = &[
                $crate::wire::schema::FieldDesc {
                    name: "cbmsg", offset: 0, width: 2,
                    kind: $crate::wire::schema::Kind::CbMsg,
                },
                $crate::wire::schema::FieldDesc {
                    name: "fmid", offset: 2, width: 2,
                    kind: $crate::wire::schema::Kind::Fmid,
                },
                $( $crate::wire::schema::FieldDesc {
                    name: stringify!($f), offset: $off,
                    width: $crate::schema!(@width $kind $( ( $n ) )?),
                    kind: $crate::schema!(@kind $kind),
                }, )*
                $( $crate::wire::schema::FieldDesc {
                    name: "pad", offset: $poff, width: $pn,
                    kind: $crate::wire::schema::Kind::Pad,
                }, )*
            ];

            /// Checked decode into plain values; no allocation.
            pub fn decode(buf: &[u8]) -> Result<Self, $crate::wire::schema::SchemaError> {
                $crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
                Ok(Self {
                    $( $f: $crate::schema!(@dec $kind $( ( $n ) )?, buf, $off), )*
                })
            }

            /// Encode into the caller's buffer; returns the used length.
            pub fn encode(&self, out: &mut [u8]) -> Result<usize, $crate::wire::schema::SchemaError> {
                let total = Self::FIXED_SIZE;
                if out.len() < total {
                    return Err($crate::wire::schema::SchemaError::BufferTooSmall {
                        need: total, have: out.len(),
                    });
                }
                out[..total].fill(0);
                $crate::wire::schema::patch_u16(out, 2, Self::FMID);
                $( $crate::schema!(@enc $kind $( ( $n ) )?, self.$f, out, $off); )*
                $crate::wire::schema::patch_u16(out, 0, total as u16);
                Ok(total)
            }
        }
    };

    // ── message with a variable-length offset/length tail ─────────────────
    //
    // Var-item kinds (`var { <kind> <name> @ <slot>, ... }`, all decoded into
    // `Option<Cow<[u8]>>` and appended after the fixed region in declaration
    // order, `ib` measured from message byte 0):
    //
    //   `zts`    CB_ZTS. Always written: an absent item re-encodes as the empty
    //            C string (`cb = 1`, one NUL) — `SetBriefingText` semantics.
    //   `ztsn`   CB_ZTS. Absent (`None`) is written as `(0, 0)` — `LogonAck`'s
    //            null failure reason, `LogonRequest`'s four items.
    //   `zts0`   CB_ZTS. Absent is written as `(FIXED_SIZE, 0)`, the true blob
    //            boundary — `ChatMessage.MessageIsAbsent` (`Messages.cpp:403-413`).
    //   `blob`   Raw length-supplied bytes. Always written at the cursor, so an
    //            absent item is `(FIXED_SIZE, 0)` — `BuyLoadoutAck`, `RankInfo`,
    //            `PlayerInfo`, `StaticMapInfo`, `NewShipInstance`.
    //   `blobn`  Raw length-supplied bytes, absent as `(0, 0)` — `LogonRequest`'s
    //            `ZoneTicket` (`WriteLengthBlob` returns `(0, 0)` for null).
    (
        $(#[$meta:meta])*
        pub message $name:ident as $wire:literal {
            fmid = $fmid:literal;
            size = $size:literal;
            fields { $( $kind:ident $( ( $n:literal ) )? $f:ident @ $off:literal , )* }
            pads { $( $pn:literal @ $poff:literal , )* }
            var { $( $vkind:ident $vname:ident @ $voff:literal , )* }
        }
    ) => {
        $(#[$meta])*
        #[derive(Debug, Clone, PartialEq)]
        pub struct $name<'a> {
            $( pub $f: $crate::schema!(@ty $kind $( ( $n ) )?), )*
            $( pub $vname: Option<::std::borrow::Cow<'a, [u8]>>, )*
        }

        impl<'a> $name<'a> {
            pub const FMID: u16 = $fmid;
            pub const NAME: &'static str = $wire;
            pub const FIXED_SIZE: usize = $size;

            pub const FIELDS: &'static [$crate::wire::schema::FieldDesc] = &[
                $crate::wire::schema::FieldDesc {
                    name: "cbmsg", offset: 0, width: 2,
                    kind: $crate::wire::schema::Kind::CbMsg,
                },
                $crate::wire::schema::FieldDesc {
                    name: "fmid", offset: 2, width: 2,
                    kind: $crate::wire::schema::Kind::Fmid,
                },
                $( $crate::wire::schema::FieldDesc {
                    name: stringify!($f), offset: $off,
                    width: $crate::schema!(@width $kind $( ( $n ) )?),
                    kind: $crate::schema!(@kind $kind),
                }, )*
                $( $crate::wire::schema::FieldDesc {
                    name: "pad", offset: $poff, width: $pn,
                    kind: $crate::wire::schema::Kind::Pad,
                }, )*
                $( $crate::wire::schema::FieldDesc {
                    name: stringify!($vname), offset: $voff, width: 4,
                    kind: $crate::wire::schema::Kind::VarSlot,
                }, )*
            ];

            /// Checked decode into borrowed views; no allocation.
            pub fn decode(buf: &'a [u8]) -> Result<Self, $crate::wire::schema::SchemaError> {
                $crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
                Ok(Self {
                    $( $f: $crate::schema!(@dec $kind $( ( $n ) )?, buf, $off), )*
                    $( $vname: $crate::schema!(@decvar $vkind, buf, $voff), )*
                })
            }

            /// Encode into the caller's buffer; returns the used length. Blobs
            /// are appended after the fixed region in declaration order.
            pub fn encode(&self, out: &mut [u8]) -> Result<usize, $crate::wire::schema::SchemaError> {
                let mut total = Self::FIXED_SIZE;
                $( total += $crate::schema!(@varlen $vkind, self.$vname.as_deref()); )*
                if out.len() < total {
                    return Err($crate::wire::schema::SchemaError::BufferTooSmall {
                        need: total, have: out.len(),
                    });
                }
                out[..total].fill(0);
                $crate::wire::schema::patch_u16(out, 2, Self::FMID);
                $( $crate::schema!(@enc $kind $( ( $n ) )?, self.$f, out, $off); )*
                let mut cursor = Self::FIXED_SIZE;
                $(
                    let (ib, cb) = $crate::schema!(@encvar $vkind, out, cursor, self.$vname.as_deref())?;
                    $crate::wire::schema::patch_u16(out, $voff, ib);
                    $crate::wire::schema::patch_u16(out, $voff + 2, cb);
                )*
                debug_assert_eq!(cursor, total);
                $crate::wire::schema::patch_u16(out, 0, total as u16);
                Ok(total)
            }
        }
    };

    // ── field-kind helpers ────────────────────────────────────────────────
    (@ty u8) => { u8 };
    (@ty i8) => { i8 };
    (@ty bool) => { bool };
    (@ty u16) => { u16 };
    (@ty i16) => { i16 };
    (@ty u32) => { u32 };
    (@ty i32) => { i32 };
    (@ty u64) => { u64 };
    (@ty i64) => { i64 };
    (@ty f32) => { f32 };
    (@ty f64) => { f64 };
    (@ty bytes ( $n:literal )) => { [u8; $n] };
    (@ty f32x ( $n:literal )) => { [f32; $n] };
    (@ty percent) => { $crate::wire::compact::Percent };
    (@ty ctrl) => { $crate::wire::compact::ControlAxis };
    (@ty turn) => { $crate::wire::compact::TurnRate };
    (@ty vel) => { $crate::wire::compact::Velocity };
    (@ty orient) => { $crate::wire::compact::OrientationQ };
    (@ty posdelta) => { $crate::wire::compact::PositionDelta };
    (@ty time16) => { $crate::wire::compact::TimeDelta };
    (@ty fractions) => { $crate::wire::compact::Fractions };

    (@width u8) => { 1 };
    (@width i8) => { 1 };
    (@width bool) => { 1 };
    (@width u16) => { 2 };
    (@width i16) => { 2 };
    (@width u32) => { 4 };
    (@width i32) => { 4 };
    (@width u64) => { 8 };
    (@width i64) => { 8 };
    (@width f32) => { 4 };
    (@width f64) => { 8 };
    (@width bytes ( $n:literal )) => { $n };
    (@width f32x ( $n:literal )) => { 4 * $n };
    (@width percent) => { 1 };
    (@width ctrl) => { 1 };
    (@width turn) => { 1 };
    (@width vel) => { 5 };
    (@width orient) => { 8 };
    (@width posdelta) => { 6 };
    (@width time16) => { 2 };
    (@width fractions) => { 6 };

    (@kind u8) => { $crate::wire::schema::Kind::U8 };
    (@kind i8) => { $crate::wire::schema::Kind::I8 };
    (@kind bool) => { $crate::wire::schema::Kind::Bool };
    (@kind u16) => { $crate::wire::schema::Kind::U16 };
    (@kind i16) => { $crate::wire::schema::Kind::I16 };
    (@kind u32) => { $crate::wire::schema::Kind::U32 };
    (@kind i32) => { $crate::wire::schema::Kind::I32 };
    (@kind u64) => { $crate::wire::schema::Kind::U64 };
    (@kind i64) => { $crate::wire::schema::Kind::I64 };
    (@kind f32) => { $crate::wire::schema::Kind::F32 };
    (@kind f64) => { $crate::wire::schema::Kind::F64 };
    (@kind bytes) => { $crate::wire::schema::Kind::Bytes };
    (@kind f32x) => { $crate::wire::schema::Kind::F32Array };
    (@kind percent) => { $crate::wire::schema::Kind::Percent };
    (@kind ctrl) => { $crate::wire::schema::Kind::ControlAxis };
    (@kind turn) => { $crate::wire::schema::Kind::TurnRate };
    (@kind vel) => { $crate::wire::schema::Kind::CompactVelocity };
    (@kind orient) => { $crate::wire::schema::Kind::CompactOrientation };
    (@kind posdelta) => { $crate::wire::schema::Kind::CompactPosition };
    (@kind time16) => { $crate::wire::schema::Kind::CompactTime };
    (@kind fractions) => { $crate::wire::schema::Kind::CompactFractions };

    (@dec u8, $buf:ident, $off:literal) => { $buf[$off] };
    (@dec i8, $buf:ident, $off:literal) => { $buf[$off] as i8 };
    (@dec bool, $buf:ident, $off:literal) => { $buf[$off] != 0 };
    (@dec u16, $buf:ident, $off:literal) => {
        u16::from_le_bytes([$buf[$off], $buf[$off + 1]])
    };
    (@dec i16, $buf:ident, $off:literal) => {
        i16::from_le_bytes([$buf[$off], $buf[$off + 1]])
    };
    (@dec u32, $buf:ident, $off:literal) => {
        u32::from_le_bytes([$buf[$off], $buf[$off + 1], $buf[$off + 2], $buf[$off + 3]])
    };
    (@dec i32, $buf:ident, $off:literal) => {
        i32::from_le_bytes([$buf[$off], $buf[$off + 1], $buf[$off + 2], $buf[$off + 3]])
    };
    (@dec u64, $buf:ident, $off:literal) => {
        u64::from_le_bytes([
            $buf[$off], $buf[$off + 1], $buf[$off + 2], $buf[$off + 3],
            $buf[$off + 4], $buf[$off + 5], $buf[$off + 6], $buf[$off + 7],
        ])
    };
    (@dec i64, $buf:ident, $off:literal) => {
        i64::from_le_bytes([
            $buf[$off], $buf[$off + 1], $buf[$off + 2], $buf[$off + 3],
            $buf[$off + 4], $buf[$off + 5], $buf[$off + 6], $buf[$off + 7],
        ])
    };
    (@dec f32, $buf:ident, $off:literal) => {
        f32::from_bits(u32::from_le_bytes([
            $buf[$off], $buf[$off + 1], $buf[$off + 2], $buf[$off + 3],
        ]))
    };
    (@dec f64, $buf:ident, $off:literal) => {
        f64::from_bits(u64::from_le_bytes([
            $buf[$off], $buf[$off + 1], $buf[$off + 2], $buf[$off + 3],
            $buf[$off + 4], $buf[$off + 5], $buf[$off + 6], $buf[$off + 7],
        ]))
    };
    (@dec bytes ( $n:literal ), $buf:ident, $off:literal) => {{
        let mut value = [0u8; $n];
        value.copy_from_slice(&$buf[$off..$off + $n]);
        value
    }};
    (@dec f32x ( $n:literal ), $buf:ident, $off:literal) => {{
        let mut value = [0f32; $n];
        for (index, chunk) in $buf[$off..$off + 4 * $n].chunks_exact(4).enumerate() {
            value[index] = f32::from_bits(u32::from_le_bytes([
                chunk[0], chunk[1], chunk[2], chunk[3],
            ]));
        }
        value
    }};
    (@dec percent, $buf:ident, $off:literal) => {
        $crate::wire::compact::Percent::read($buf, $off)
    };
    (@dec ctrl, $buf:ident, $off:literal) => {
        $crate::wire::compact::ControlAxis::read($buf, $off)
    };
    (@dec turn, $buf:ident, $off:literal) => {
        $crate::wire::compact::TurnRate::read($buf, $off)
    };
    (@dec vel, $buf:ident, $off:literal) => {
        $crate::wire::compact::Velocity::read($buf, $off)
    };
    (@dec orient, $buf:ident, $off:literal) => {
        $crate::wire::compact::OrientationQ::read($buf, $off)
    };
    (@dec posdelta, $buf:ident, $off:literal) => {
        $crate::wire::compact::PositionDelta::read($buf, $off)
    };
    (@dec time16, $buf:ident, $off:literal) => {
        $crate::wire::compact::TimeDelta::read($buf, $off)
    };
    (@dec fractions, $buf:ident, $off:literal) => {
        $crate::wire::compact::Fractions::read($buf, $off)
    };

    // ── var-item kind helpers ─────────────────────────────────────────────
    (@decvar zts, $buf:ident, $off:literal) => {
        $crate::wire::schema::read_zts($buf, $off)?
    };
    (@decvar ztsn, $buf:ident, $off:literal) => {
        $crate::wire::schema::read_zts($buf, $off)?
    };
    (@decvar zts0, $buf:ident, $off:literal) => {
        $crate::wire::schema::read_zts($buf, $off)?
    };
    (@decvar blob, $buf:ident, $off:literal) => {
        $crate::wire::schema::read_blob($buf, $off)?
    };
    (@decvar blobn, $buf:ident, $off:literal) => {
        $crate::wire::schema::read_blob($buf, $off)?
    };

    (@varlen zts, $payload:expr) => {
        $crate::wire::schema::zts_len($payload)
    };
    (@varlen ztsn, $payload:expr) => {
        $payload.map_or(0, |p| $crate::wire::schema::zts_len(Some(p)))
    };
    (@varlen zts0, $payload:expr) => {
        $payload.map_or(0, |p| $crate::wire::schema::zts_len(Some(p)))
    };
    (@varlen blob, $payload:expr) => {
        $crate::wire::schema::blob_len($payload)
    };
    (@varlen blobn, $payload:expr) => {
        $payload.map_or(0, |p| $crate::wire::schema::blob_len(Some(p)))
    };

    (@encvar zts, $out:ident, $cursor:ident, $payload:expr) => {
        $crate::wire::schema::write_zts($out, &mut $cursor, $payload)
    };
    (@encvar ztsn, $out:ident, $cursor:ident, $payload:expr) => {
        match $payload {
            Some(_) => $crate::wire::schema::write_zts($out, &mut $cursor, $payload),
            None => Ok((0, 0)),
        }
    };
    (@encvar zts0, $out:ident, $cursor:ident, $payload:expr) => {
        match $payload {
            Some(_) => $crate::wire::schema::write_zts($out, &mut $cursor, $payload),
            None => Ok((Self::FIXED_SIZE as u16, 0)),
        }
    };
    (@encvar blob, $out:ident, $cursor:ident, $payload:expr) => {
        $crate::wire::schema::write_blob($out, &mut $cursor, $payload)
    };
    (@encvar blobn, $out:ident, $cursor:ident, $payload:expr) => {
        match $payload {
            Some(_) => $crate::wire::schema::write_blob($out, &mut $cursor, $payload),
            None => Ok((0, 0)),
        }
    };

    (@enc u8, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off] = $self_field;
    };
    (@enc i8, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off] = $self_field as u8;
    };
    (@enc bool, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off] = u8::from($self_field);
    };
    (@enc u16, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + 2].copy_from_slice(&($self_field as u16).to_le_bytes());
    };
    (@enc i16, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + 2].copy_from_slice(&($self_field as u16).to_le_bytes());
    };
    (@enc u32, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + 4].copy_from_slice(&($self_field as u32).to_le_bytes());
    };
    (@enc i32, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + 4].copy_from_slice(&($self_field as u32).to_le_bytes());
    };
    (@enc u64, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + 8].copy_from_slice(&($self_field as u64).to_le_bytes());
    };
    (@enc i64, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + 8].copy_from_slice(&($self_field as u64).to_le_bytes());
    };
    (@enc f32, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + 4].copy_from_slice(&($self_field as f32).to_bits().to_le_bytes());
    };
    (@enc f64, $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + 8].copy_from_slice(&($self_field as f64).to_bits().to_le_bytes());
    };
    (@enc bytes ( $n:literal ), $self_field:expr, $out:ident, $off:literal) => {
        $out[$off..$off + $n].copy_from_slice(&$self_field);
    };
    (@enc f32x ( $n:literal ), $self_field:expr, $out:ident, $off:literal) => {
        for (index, value) in $self_field.iter().enumerate() {
            $out[$off + 4 * index..$off + 4 * index + 4]
                .copy_from_slice(&value.to_bits().to_le_bytes());
        }
    };
    (@enc percent, $self_field:expr, $out:ident, $off:literal) => {
        ($self_field).write($out, $off);
    };
    (@enc ctrl, $self_field:expr, $out:ident, $off:literal) => {
        ($self_field).write($out, $off);
    };
    (@enc turn, $self_field:expr, $out:ident, $off:literal) => {
        ($self_field).write($out, $off);
    };
    (@enc vel, $self_field:expr, $out:ident, $off:literal) => {
        ($self_field).write($out, $off);
    };
    (@enc orient, $self_field:expr, $out:ident, $off:literal) => {
        ($self_field).write($out, $off);
    };
    (@enc posdelta, $self_field:expr, $out:ident, $off:literal) => {
        ($self_field).write($out, $off);
    };
    (@enc time16, $self_field:expr, $out:ident, $off:literal) => {
        ($self_field).write($out, $off);
    };
    (@enc fractions, $self_field:expr, $out:ident, $off:literal) => {
        ($self_field).write($out, $off);
    };
}

/// Declare one checked fixed-width **record** with no message header — the
/// embedded payload shape (`ServerHeavyShipUpdate` 39 B, `ServerActiveTurretUpdate`
/// 16 B) that `schema!` cannot express because these records carry no
/// `cbmsg`/`fmid` pair. An optional `pads { n @ off, ... }` block declares
/// C++ struct alignment padding, which `layout_covers` then proves and
/// `encode` zero-fills (the C# writers do the same).
///
/// ```ignore
/// schema_record! {
///     /// `ServerActiveTurretUpdate` (igc.h:2478-2485).
///     pub record TurretUpdateRecord as "ServerActiveTurretUpdate" {
///         size = 16;
///         fields {
///             i16 ship_id @ 0,
///             time16 time @ 2,
///             ...
///         }
///     }
/// }
/// ```
///
/// Decode refusals use the C# `DecodeBody` message (`<name> needs <size> bytes,
/// got <n>`); encode refusals are port-only, like `schema!`'s.
#[macro_export]
macro_rules! schema_record {
    // ── record with declared alignment padding (RS-H11 payload structs) ────
    (
        $(#[$meta:meta])*
        pub record $name:ident as $wire:literal {
            size = $size:literal;
            fields { $( $kind:ident $( ( $n:literal ) )? $f:ident @ $off:literal , )* }
            pads { $( $pn:literal @ $poff:literal , )* }
        }
    ) => {
        $(#[$meta])*
        #[derive(Debug, Clone, Copy, PartialEq)]
        pub struct $name {
            $( pub $f: $crate::schema!(@ty $kind $( ( $n ) )?), )*
        }

        impl $name {
            /// C# type name, used in refusal messages (`DecodeBody`).
            pub const NAME: &'static str = $wire;
            /// Wire width, bytes.
            pub const SIZE: usize = $size;

            pub const FIELDS: &'static [$crate::wire::schema::FieldDesc] = &[
                $( $crate::wire::schema::FieldDesc {
                    name: stringify!($f), offset: $off,
                    width: $crate::schema!(@width $kind $( ( $n ) )?),
                    kind: $crate::schema!(@kind $kind),
                }, )*
                $( $crate::wire::schema::FieldDesc {
                    name: "pad", offset: $poff, width: $pn,
                    kind: $crate::wire::schema::Kind::Pad,
                }, )*
            ];

            /// Checked read of exactly `SIZE` bytes; no allocation.
            pub fn decode(buf: &[u8]) -> Result<Self, $crate::wire::schema::SchemaError> {
                if buf.len() < Self::SIZE {
                    return Err($crate::wire::schema::SchemaError::Argument(format!(
                        "{} needs {} bytes, got {}",
                        Self::NAME, Self::SIZE, buf.len()
                    )));
                }
                Ok(Self::read(buf))
            }

            /// Read `SIZE` bytes without the length check: the caller has
            /// already validated the span (e.g. a blob whose length was checked
            /// to be a whole multiple of `SIZE`).
            pub fn read(buf: &[u8]) -> Self {
                Self {
                    $( $f: $crate::schema!(@dec $kind $( ( $n ) )?, buf, $off), )*
                }
            }

            /// Write the record at `out[0]`; returns `SIZE`. Declared pads are
            /// zero on the wire (the C# writers zero-fill them).
            pub fn encode(&self, out: &mut [u8]) -> Result<usize, $crate::wire::schema::SchemaError> {
                if out.len() < Self::SIZE {
                    return Err($crate::wire::schema::SchemaError::BufferTooSmall {
                        need: Self::SIZE, have: out.len(),
                    });
                }
                out[..Self::SIZE].fill(0);
                $( $crate::schema!(@enc $kind $( ( $n ) )?, self.$f, out, $off); )*
                Ok(Self::SIZE)
            }
        }
    };

    // ── record with no padding ────────────────────────────────────────────
    (
        $(#[$meta:meta])*
        pub record $name:ident as $wire:literal {
            size = $size:literal;
            fields { $( $kind:ident $( ( $n:literal ) )? $f:ident @ $off:literal , )* }
        }
    ) => {
        $(#[$meta])*
        #[derive(Debug, Clone, Copy, PartialEq)]
        pub struct $name {
            $( pub $f: $crate::schema!(@ty $kind $( ( $n ) )?), )*
        }

        impl $name {
            /// C# type name, used in refusal messages (`DecodeBody`).
            pub const NAME: &'static str = $wire;
            /// Wire width, bytes.
            pub const SIZE: usize = $size;

            pub const FIELDS: &'static [$crate::wire::schema::FieldDesc] = &[
                $( $crate::wire::schema::FieldDesc {
                    name: stringify!($f), offset: $off,
                    width: $crate::schema!(@width $kind $( ( $n ) )?),
                    kind: $crate::schema!(@kind $kind),
                }, )*
            ];

            /// Checked read of exactly `SIZE` bytes; no allocation.
            pub fn decode(buf: &[u8]) -> Result<Self, $crate::wire::schema::SchemaError> {
                if buf.len() < Self::SIZE {
                    return Err($crate::wire::schema::SchemaError::Argument(format!(
                        "{} needs {} bytes, got {}",
                        Self::NAME, Self::SIZE, buf.len()
                    )));
                }
                Ok(Self::read(buf))
            }

            /// Read `SIZE` bytes without the length check: the caller has
            /// already validated the span (e.g. a blob whose length was checked
            /// to be a whole multiple of `SIZE`).
            pub fn read(buf: &[u8]) -> Self {
                Self {
                    $( $f: $crate::schema!(@dec $kind $( ( $n ) )?, buf, $off), )*
                }
            }

            /// Write the record at `out[0]`; returns `SIZE`.
            pub fn encode(&self, out: &mut [u8]) -> Result<usize, $crate::wire::schema::SchemaError> {
                if out.len() < Self::SIZE {
                    return Err($crate::wire::schema::SchemaError::BufferTooSmall {
                        need: Self::SIZE, have: out.len(),
                    });
                }
                out[..Self::SIZE].fill(0);
                $( $crate::schema!(@enc $kind $( ( $n ) )?, self.$f, out, $off); )*
                Ok(Self::SIZE)
            }
        }
    };
}
