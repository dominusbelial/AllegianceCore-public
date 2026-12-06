//! **EXPORT** — `FM_S_EXPORT` wire id 26 (RS-H11): one message id carrying
//! eight object subtypes, discriminated exactly as the C# clients discriminate
//! them — the 4-byte `objecttype` at message offset 8, then the payload shape
//! the chosen codec requires.
//!
//! Native declaration: `DEFINE_FEDMSG(S, EXPORT, 26)` with `FM_VAR_ITEM(exportData)`
//! and `ObjectType objecttype` (`src/Inc/Messages.h:240-243`; `ObjectType` is
//! the native `short`, `src/Igc/igc.h:114`, widened to a 4-byte `[v1_enum]`
//! `int32` in the C# wire codecs). The native marker is `S` (server → client):
//! the C# server encodes it and the C# clients decode it, which is the only
//! pair of directions the baseline has — this module declares both halves
//! (encode for the producer, decode for the consumers) and no client→server
//! producer. Envelope (every subtype):
//!
//! ```text
//!   offset 0: ushort cbmsg
//!   offset 2: ushort fmid = 26
//!   offset 4: FM_VAR_ITEM exportData  (ib, cb) — `ib` from message byte 0
//!   offset 8: int32  objecttype
//!   offset 12+: the exportData blob (C# always writes it at 12)
//! ```
//!
//! Subtypes, the C# codec that owns each, and the native payload struct:
//!
//! | objecttype | subtype | payload | C# codec | native |
//! | --- | --- | --- | --- | --- |
//! | 0 `OT_ship` | [`ShipExport`] | 52 B `DataShipIGC` + 5·nParts `PartData[]` | `ExportShip.cs` | `igc.h:1965`, `igc.h:1674-1679` |
//! | 1 `OT_station` | [`StationExport`] | 88 B `DataStationIGC` | `ExportStation.cs` | `igc.h:2634` |
//! | 3 `OT_mine` | [`MineExport`] | 32 B `DataMineExport` | `ExportMine.cs` | `igc.h:2549-2572` |
//! | 4 `OT_probe` | [`ProbeExport`] | 36 B `DataProbeExport` | `ExportProbe.cs` | `igc.h:2598-2623` |
//! | 5 `OT_asteroid` | [`AsteroidExport`] | 144 B `DataAsteroidIGC` | `ExportAsteroid.cs` | `igc.h:1891` |
//! | 7 `OT_warp` | [`WarpExport`] | 108 B `DataWarpIGC` | `ExportWarp.cs` | `igc.h:2506` |
//! | 11 `OT_buildingEffect` | [`BuildingEffectExport`] | 56 B `DataBuildingEffectExport` | `ExportBuildingEffect.cs` | `igc.h:2574-2596` |
//! | 13 `OT_cluster` | [`ClusterExport`] | 92 B `DataClusterIGC` | `ExportCluster.cs` | `igc.h:1733` |
//!
//! 【C# discrimination】Both C# consumers read `BitConverter.ToInt32(m.AsSpan(8, 4))`
//! and branch on the constant, then call that subtype's `Decode`
//! (`src/Allegiance.ClientCore/Session/ConnectionSession.cs:1716-1744`,
//! `src/Allegiance.Bot/Bot.cs:2311-2336`). An `objecttype` outside the eight is
//! **skipped** — not refused — and a message shorter than 12 bytes has no
//! `objecttype` to read, so it is skipped too: [`decode`] returns
//! [`Export::Unhandled`] / [`Export::Short`] for those, exactly like C#. Once a
//! codec is chosen it applies its own `Decode` checks in C# order: minimum
//! length, `fmid`, `cbmsg == buffer length`, `objecttype == the codec's own`,
//! the payload-shape check (`cb`), then the body fields (for `OT_ship`:
//! `partsOffset`, `nParts` vs the tail implied by `cb`, `pilotType`).
//!
//! Every declaration is byte-explicit ([`layout_covers`] proves the envelope and
//! each payload record), decode borrows the input and encode writes into the
//! caller's buffer, so neither allocates. Payloads reuse the RS-H09 compact
//! kinds where a field is quantized; EXPORT's payloads are fixed structs, so
//! they are plain scalars, fixed arrays and fixed name buffers.

use crate::schema;
use crate::schema_record;
use crate::wire::frame::{HEADER_SIZE, Header};
use crate::wire::messages_001_035::DataShipIgc;
use crate::wire::schema::{FieldDesc, SchemaError, patch_u16};
use std::borrow::Cow;

/// `FM_S_EXPORT` (`Messages.h:240-243`).
pub const FMID: u16 = 26;

/// Header (4) + one var-item descriptor (4) + `objecttype` (4).
pub const ENVELOPE_SIZE: usize = 12;

/// `OT_ship` (`src/Igc/igc.h:119`).
pub const OT_SHIP: i32 = 0;
/// `OT_station` (`src/Igc/igc.h:120`).
pub const OT_STATION: i32 = 1;
/// `OT_mine` (`src/Igc/igc.h:122`).
pub const OT_MINE: i32 = 3;
/// `OT_probe` (`src/Igc/igc.h:123`).
pub const OT_PROBE: i32 = 4;
/// `OT_asteroid` (`src/Igc/igc.h:124`).
pub const OT_ASTEROID: i32 = 5;
/// `OT_warp` (`src/Igc/igc.h:127`).
pub const OT_WARP: i32 = 7;
/// `OT_buildingEffect` (`src/Igc/igc.h:131`).
pub const OT_BUILDING_EFFECT: i32 = 11;
/// `OT_cluster` (`src/Igc/igc.h:135`).
pub const OT_CLUSTER: i32 = 13;

/// `c_ptPlayer` (`src/Igc/igc.h:685`), the pilot type `ExportShip` emits.
pub const PILOT_TYPE_PLAYER: u8 = 10;

// ── the envelope ─────────────────────────────────────────────────────────

schema! {
    /// The EXPORT (26) fixed region: header, the `exportData` var slot and the
    /// 4-byte `objecttype`. `Export*::encode` reuses this declaration, so every
    /// subtype places its blob at `ib = 12` with `cb = payload length` and
    /// patches `cbmsg` exactly as the C# writers do.
    pub message ExportEnvelope as "EXPORT" {
        fmid = 26;
        size = 12;
        fields {
            i32 object_type @ 8,
        }
        pads {}
        var {
            blob export_data @ 4,
        }
    }
}

// ── payload records ──────────────────────────────────────────────────────

schema_record! {
    /// `PartData` (`src/Igc/igc.h:1674-1679`): the 5-byte observer-facing part
    /// entry of the ship export's tail.
    pub record PartRecord as "PartData" {
        size = 5;
        fields {
            i16 part_id @ 0,
            i16 amount @ 2,
            u8 mount_id @ 4,
        }
    }
}

schema_record! {
    /// `DataStationIGC` (`src/Igc/igc.h:2634`, 88 B; `DataStationIGC.cs`).
    pub record StationRecord as "DataStationIGC" {
        size = 88;
        fields {
            f32x(3) position @ 0,
            f32x(3) up @ 12,
            f32x(3) forward @ 24,
            f32x(4) rotation @ 36,
            i16 cluster_id @ 52,
            i16 side_id @ 54,
            i16 station_id @ 56,
            i16 station_type_id @ 58,
            u8 bp_hull @ 60,
            u8 bp_shield @ 61,
            bytes(25) name @ 62,
        }
        pads {
            1 @ 87,
        }
    }
}

schema_record! {
    /// `DataAsteroidIGC` (`src/Igc/igc.h:1891`, 144 B; `DataAsteroidIGC.cs`).
    /// The 113-115 bytes are the corpus-measured uninterpreted gap the shipped
    /// maps carry between `iconName` and `clusterID`; the C# encoder zero-fills
    /// them.
    pub record AsteroidRecord as "DataAsteroidIGC" {
        size = 144;
        fields {
            f32 signature @ 0,
            f32x(3) position @ 4,
            f32x(3) up @ 16,
            f32x(3) forward @ 28,
            f32x(4) rotation @ 40,
            f32 ore @ 56,
            f32 ore_max @ 60,
            i16 aabm_capabilities @ 64,
            i16 asteroid_id @ 66,
            f32 hit_points @ 68,
            i16 radius @ 72,
            bytes(13) model_name @ 74,
            bytes(13) texture_name @ 87,
            bytes(13) icon_name @ 100,
            i16 cluster_id @ 116,
            bytes(25) name @ 118,
            u8 fraction @ 143,
        }
        pads {
            3 @ 113,
        }
    }
}

schema_record! {
    /// `DataWarpIGC` (`src/Igc/igc.h:2506`, 108 B; `DataWarpIGC.cs`).
    pub record WarpRecord as "DataWarpIGC" {
        size = 108;
        fields {
            i16 warp_id @ 0,
            i16 destination_id @ 2,
            i16 radius @ 4,
            bytes(13) texture_name @ 6,
            bytes(13) icon_name @ 19,
            bytes(25) name @ 32,
            f32x(3) position @ 60,
            f32x(3) forward @ 72,
            f32x(4) rotation @ 84,
            f32 signature @ 100,
            i16 cluster_id @ 104,
        }
        pads {
            3 @ 57,
            2 @ 106,
        }
    }
}

schema_record! {
    /// `DataClusterIGC` (`src/Igc/igc.h:1733`, 92 B; `DataClusterIGC.cs`).
    /// `active` is always written false on export (`clusterIGC.cpp:494`).
    pub record ClusterRecord as "DataClusterIGC" {
        size = 92;
        fields {
            u32 star_seed @ 0,
            f32x(3) light_direction @ 4,
            u32 light_color @ 16,
            f32 screen_x @ 20,
            f32 screen_y @ 24,
            i16 cluster_id @ 28,
            i16 debris @ 30,
            i16 stars @ 32,
            bytes(25) name @ 34,
            bytes(13) poster_name @ 59,
            bytes(13) planet_name @ 72,
            u8 planet_sin_latitude @ 85,
            u8 planet_longitude @ 86,
            u8 planet_radius @ 87,
            bool active @ 88,
            bool home_sector @ 89,
        }
        pads {
            2 @ 90,
        }
    }
}

schema_record! {
    /// `DataProbeExport` (`src/Igc/igc.h:2598-2623`, 36 B; `DataProbeExport.cs`).
    pub record ProbeRecord as "DataProbeExport" {
        size = 36;
        fields {
            f32x(3) p0 @ 0,
            u32 time0 @ 12,
            i16 probe_id @ 16,
            bool export_f @ 18,
            i16 probe_type_id @ 20,
            i16 side_id @ 22,
            i16 cluster_id @ 24,
            i16 ship_id @ 26,
            i16 ot_target @ 28,
            i16 oid_target @ 30,
            bool create_now @ 32,
        }
        pads {
            1 @ 19,
            3 @ 33,
        }
    }
}

schema_record! {
    /// `DataMineExport` (`src/Igc/igc.h:2549-2572`, 32 B; `DataMineExport.cs`).
    pub record MineRecord as "DataMineExport" {
        size = 32;
        fields {
            f32x(3) p0 @ 0,
            u32 time0 @ 12,
            i16 mine_id @ 16,
            bool export_f @ 18,
            i16 cluster_id @ 20,
            i16 mine_type_id @ 22,
            i16 launcher_id @ 24,
            i16 side_id @ 26,
            u8 fraction @ 28,
            bool create_now @ 29,
        }
        pads {
            1 @ 19,
            2 @ 30,
        }
    }
}

schema_record! {
    /// `DataBuildingEffectExport` (`src/Igc/igc.h:2574-2596`, 56 B;
    /// `DataBuildingEffectExport.cs`): no padding (all members 4-aligned).
    pub record BuildingEffectRecord as "DataBuildingEffectExport" {
        size = 56;
        fields {
            u32 time_start @ 0,
            f32 radius_asteroid @ 4,
            f32 radius_station @ 8,
            f32x(3) position_start @ 12,
            f32x(3) position_stop @ 24,
            i16 cluster_id @ 36,
            i16 asteroid_id @ 38,
            f32 color_r @ 40,
            f32 color_g @ 44,
            f32 color_b @ 48,
            f32 color_a @ 52,
        }
    }
}

// ── byte-exact C# writers (`Encode`), including their forced fields ───────

/// Zero a fixed `char[N]` buffer from its first NUL — the C# encoders write the
/// `CutAtNull`-decoded string and leave the rest zero (`DataStationIGC.Encode`,
/// `DataAsteroidIGC.Encode`, `DataWarpIGC.Encode`, `DataClusterIGC.Encode`).
fn zero_after_nul(out: &mut [u8], offset: usize, width: usize) {
    let field = &mut out[offset..offset + width];
    if let Some(nul) = field.iter().position(|&byte| byte == 0) {
        field[nul..].fill(0);
    }
}

impl StationRecord {
    /// Byte-exact `DataStationIGC.Encode` (names zero-padded, pad byte zero).
    pub fn encode_wire(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let size = self.encode(out)?;
        zero_after_nul(out, 62, 25);
        Ok(size)
    }
}

impl AsteroidRecord {
    /// Byte-exact `DataAsteroidIGC.Encode` (three 13-char names + the 25-char
    /// name zero-padded, the 113-115 gap zero).
    pub fn encode_wire(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let size = self.encode(out)?;
        zero_after_nul(out, 74, 13);
        zero_after_nul(out, 87, 13);
        zero_after_nul(out, 100, 13);
        zero_after_nul(out, 118, 25);
        Ok(size)
    }
}

impl WarpRecord {
    /// Byte-exact `DataWarpIGC.Encode` (13/13/25 names zero-padded, pads zero).
    pub fn encode_wire(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let size = self.encode(out)?;
        zero_after_nul(out, 6, 13);
        zero_after_nul(out, 19, 13);
        zero_after_nul(out, 32, 25);
        Ok(size)
    }
}

impl ClusterRecord {
    /// Byte-exact `DataClusterIGC.Encode`: names zero-padded and `activeF`
    /// **forced false** on export (`src/Igc/clusterIGC.cpp:494`), so a payload
    /// whose byte 88 was set re-encodes 0 there — the same asymmetry the C#
    /// oracle records.
    pub fn encode_wire(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let size = self.encode(out)?;
        zero_after_nul(out, 34, 25);
        zero_after_nul(out, 59, 13);
        zero_after_nul(out, 72, 13);
        out[88] = 0;
        Ok(size)
    }
}

impl MineRecord {
    /// Byte-exact `DataMineExport.Encode` (no string fields; pads zero).
    pub fn encode_wire(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.encode(out)
    }
}

impl ProbeRecord {
    /// Byte-exact `DataProbeExport.Encode` (no string fields; pads zero).
    pub fn encode_wire(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.encode(out)
    }
}

impl BuildingEffectRecord {
    /// Byte-exact `DataBuildingEffectExport.Encode` (no padding at all).
    pub fn encode_wire(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.encode(out)
    }
}

// ── small wire helpers ───────────────────────────────────────────────────

fn read_i32(buf: &[u8], offset: usize) -> i32 {
    i32::from_le_bytes([
        buf[offset],
        buf[offset + 1],
        buf[offset + 2],
        buf[offset + 3],
    ])
}

fn write_i32(out: &mut [u8], offset: usize, value: i32) {
    out[offset..offset + 4].copy_from_slice(&value.to_le_bytes());
}

fn write_i16(out: &mut [u8], offset: usize, value: i16) {
    out[offset..offset + 2].copy_from_slice(&value.to_le_bytes());
}

/// One `IB`/`CB` var-item descriptor (`FM_VAR_ITEM`, `messagecore.h:696`).
/// A slot past the buffer is the C# `ArgumentOutOfRangeException` that the
/// C# `buf.Slice(4)` read would raise.
fn var_slot(buf: &[u8], slot: usize) -> Result<(usize, usize), SchemaError> {
    if slot + 4 > buf.len() {
        return Err(SchemaError::ArgumentOutOfRange);
    }
    Ok((
        usize::from(u16::from_le_bytes([buf[slot], buf[slot + 1]])),
        usize::from(u16::from_le_bytes([buf[slot + 2], buf[slot + 3]])),
    ))
}

/// The `exportData` blob `buf[ib..ib+cb]`; an out-of-range read is the C#
/// `ArgumentOutOfRangeException` from `buf.Slice(vi.Ib, vi.Cb)`.
fn payload(buf: &[u8], ib: usize, cb: usize) -> Result<&[u8], SchemaError> {
    let end = ib
        .checked_add(cb)
        .filter(|&end| end <= buf.len())
        .ok_or(SchemaError::ArgumentOutOfRange)?;
    Ok(&buf[ib..end])
}

/// The envelope checks every C# EXPORT codec performs, in C# order: minimum
/// length, header, `fmid`, `cbmsg == buffer length`. The minimum-length message
/// carries the codec's own name (`EXPORT station`, …) while the `fmid` message
/// is shared (`expected EXPORT fmid=26`), exactly as the C# strings read.
fn check_envelope(min_name: &str, fixed_size: usize, buf: &[u8]) -> Result<Header, SchemaError> {
    if buf.len() < fixed_size {
        return Err(SchemaError::Argument(format!(
            "{min_name} needs >= {fixed_size} bytes, got {}",
            buf.len()
        )));
    }
    let header = Header::read(buf).ok_or_else(|| {
        SchemaError::Argument(format!("FedMessageHeader needs >= {HEADER_SIZE} bytes"))
    })?;
    if header.fmid != FMID {
        return Err(SchemaError::Argument(format!(
            "expected EXPORT fmid={FMID}, got {}",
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

// ── OT_ship (0) ──────────────────────────────────────────────────────────

/// `FM_S_EXPORT`/`OT_ship` — the peer's own ship: a 52-byte `DataShipIGC`
/// fixed body plus `nParts × PartData` (5 B each) (`ExportShip.cs:100-196`;
/// `igc.h:1965`, `igc.h:1674-1679`). The C# encoder writes the body's
/// never-on-the-wire fields as constants (`dwPrivate = 0`, `partsOffset = 52`,
/// `abmOrders = 0`, `baseObjectID = -1`, the three counters 0) and the decoder
/// keeps only hull/ship/side/pilot/name/parts, so re-encoding a decoded message
/// reproduces those constants — this declaration does the same.
#[derive(Debug, Clone, PartialEq)]
pub struct ShipExport<'a> {
    pub hull_id: i16,
    pub ship_id: i16,
    pub side_id: i16,
    pub pilot_type: u8,
    /// The `char[25]` name exactly as decoded (the C# `ReadFixedName` keeps
    /// embedded NULs and chomps trailing ones; encoding re-applies that).
    pub name: [u8; 25],
    /// The `PartData[]` tail, `5 × nParts` bytes, borrowed (`exportData[(cb-52)..]`).
    pub parts: Cow<'a, [u8]>,
}

impl<'a> ShipExport<'a> {
    /// `sizeof(DataShipIGC)` with `nParts = 0`.
    pub const PAYLOAD_BASE: usize = 52;
    /// `sizeof(PartData)`.
    pub const PART_SIZE: usize = 5;
    /// `ExportShip.FixedSize` = header + var item + objecttype + 52.
    pub const FIXED_SIZE: usize = ENVELOPE_SIZE + Self::PAYLOAD_BASE;
    /// `ExportShip.FmaxParts` — the 1-byte `nParts` field.
    pub const MAX_PARTS: usize = u8::MAX as usize;

    /// `nParts` implied by the tail length.
    pub fn n_parts(&self) -> usize {
        self.parts.len() / Self::PART_SIZE
    }

    /// The C# `ExportShip.Decode` checks, in C# order (`ExportShip.cs:146-196`).
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        check_envelope("EXPORT", Self::FIXED_SIZE, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        let object_type = read_i32(buf, 8);
        if object_type != OT_SHIP {
            return Err(SchemaError::Argument(format!(
                "objecttype={object_type} != OT_ship {OT_SHIP} (this codec only emits ships)"
            )));
        }
        if cb < Self::PAYLOAD_BASE || (cb - Self::PAYLOAD_BASE) % Self::PART_SIZE != 0 {
            return Err(SchemaError::Argument(format!(
                "exportData cb={cb} is not DataShipIGC({}) + a whole PartData({}) tail",
                Self::PAYLOAD_BASE,
                Self::PART_SIZE
            )));
        }
        let blob = payload(buf, ib, cb)?;
        let ship = DataShipIgc::read(&blob[..Self::PAYLOAD_BASE]);
        let implied = (cb - Self::PAYLOAD_BASE) / Self::PART_SIZE;
        if ship.parts_offset != Self::PAYLOAD_BASE as i16 {
            return Err(SchemaError::Argument(format!(
                "partsOffset={} != DataShipSize {}",
                ship.parts_offset,
                Self::PAYLOAD_BASE
            )));
        }
        if usize::from(ship.n_parts) != implied {
            return Err(SchemaError::Argument(format!(
                "nParts field={} disagrees with tail length implied by cb ({implied})",
                ship.n_parts
            )));
        }
        if ship.pilot_type != PILOT_TYPE_PLAYER {
            return Err(SchemaError::Argument(format!(
                "pilotType={} != c_ptPlayer {PILOT_TYPE_PLAYER}",
                ship.pilot_type
            )));
        }
        Ok(Self {
            hull_id: ship.hull_id,
            ship_id: ship.ship_id,
            side_id: ship.side_id,
            pilot_type: ship.pilot_type,
            name: ship.name,
            parts: Cow::Borrowed(&blob[Self::PAYLOAD_BASE..]),
        })
    }

    /// Byte-exact `ExportShip.Encode` (`ExportShip.cs:100-144`).
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let n_parts = self.n_parts();
        if n_parts > Self::MAX_PARTS {
            return Err(SchemaError::Argument(format!(
                "EXPORT nParts={n_parts} exceeds the wire's 1-byte nParts field (max {})",
                Self::MAX_PARTS
            )));
        }
        let blob_len = Self::PAYLOAD_BASE + n_parts * Self::PART_SIZE;
        let total = ENVELOPE_SIZE + blob_len;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        patch_u16(out, 0, total as u16);
        patch_u16(out, 2, FMID);
        patch_u16(out, 4, ENVELOPE_SIZE as u16);
        patch_u16(out, 6, blob_len as u16);
        write_i32(out, 8, OT_SHIP);
        // DataShipIGC fixed body at 12 (`ExportShip.WriteFixedName` chomps
        // trailing NULs, writes up to 24 bytes + NUL, then zeros).
        out[12..16].copy_from_slice(&0u32.to_le_bytes()); // dwPrivate
        write_i16(out, 16, Self::PAYLOAD_BASE as i16); // partsOffset
        write_i16(out, 18, self.hull_id);
        write_i16(out, 20, self.ship_id);
        let mut name_len = self.name.len().min(24);
        while name_len > 0 && self.name[name_len - 1] == 0 {
            name_len -= 1;
        }
        out[22..22 + name_len].copy_from_slice(&self.name[..name_len]);
        // out[22+name_len] stays the NUL; the rest stays zero.
        out[47] = n_parts as u8;
        write_i16(out, 48, self.side_id);
        out[50] = self.pilot_type;
        write_i16(out, 52, 0); // abmOrders
        write_i16(out, 54, -1); // baseObjectID (NA)
        write_i16(out, 56, 0); // nDeaths
        write_i16(out, 58, 0); // nEjections
        write_i16(out, 60, 0); // nKills
        out[64..total].copy_from_slice(&self.parts);
        Ok(total)
    }
}

// ── fixed-payload subtypes ───────────────────────────────────────────────

/// One fixed-payload `EXPORT` subtype: envelope + exactly one payload record,
/// with the C# codec's own checks and byte-exact re-encode.
macro_rules! fixed_export {
    (
        $(#[$meta:meta])*
        $type:ident, $record:ident, $ot:expr, $ot_name:literal, $plural:literal, $min_name:literal
    ) => {
        $(#[$meta])*
        #[derive(Debug, Clone, Copy, PartialEq)]
        pub struct $type {
            pub payload: $record,
        }

        impl $type {
            /// The `objecttype` this codec emits and accepts.
            pub const OBJECT_TYPE: i32 = $ot;
            /// `sizeof` the payload struct.
            pub const PAYLOAD_SIZE: usize = $record::SIZE;
            /// Minimum message length (`Export*::FixedSize`).
            pub const FIXED_SIZE: usize = ENVELOPE_SIZE + $record::SIZE;
            /// The declared envelope fields (the payload lives in the var item).
            pub const FIELDS: &'static [FieldDesc] = ExportEnvelope::FIELDS;

            /// The subtype's C# `Decode`, checks in C# order.
            pub fn decode(buf: &[u8]) -> Result<Self, SchemaError> {
                check_envelope($min_name, Self::FIXED_SIZE, buf)?;
                let (ib, cb) = var_slot(buf, 4)?;
                let object_type = read_i32(buf, 8);
                if object_type != Self::OBJECT_TYPE {
                    return Err(SchemaError::Argument(format!(
                        "objecttype={object_type} != {} {} (this codec only emits {})",
                        $ot_name,
                        Self::OBJECT_TYPE,
                        $plural
                    )));
                }
                if cb != Self::PAYLOAD_SIZE {
                    return Err(SchemaError::Argument(format!(
                        "exportData cb={cb} != {} {}",
                        $record::NAME,
                        Self::PAYLOAD_SIZE
                    )));
                }
                Ok(Self {
                    payload: $record::read(payload(buf, ib, cb)?),
                })
            }

            /// Byte-exact C# `Encode` for a fixed payload.
            pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
                let mut blob = [0u8; $record::SIZE];
                self.payload.encode_wire(&mut blob)?;
                ExportEnvelope {
                    object_type: Self::OBJECT_TYPE,
                    export_data: Some(Cow::Borrowed(&blob)),
                }
                .encode(out)
            }
        }
    };
}

fixed_export! {
    /// `FM_S_EXPORT`/`OT_station` — 88-byte `DataStationIGC` (`ExportStation.cs`).
    StationExport, StationRecord, OT_STATION, "OT_station", "stations", "EXPORT station"
}

fixed_export! {
    /// `FM_S_EXPORT`/`OT_mine` — 32-byte `DataMineExport` (`ExportMine.cs`).
    MineExport, MineRecord, OT_MINE, "OT_mine", "mines", "EXPORT mine"
}

fixed_export! {
    /// `FM_S_EXPORT`/`OT_probe` — 36-byte `DataProbeExport` (`ExportProbe.cs`).
    ProbeExport, ProbeRecord, OT_PROBE, "OT_probe", "probes", "EXPORT probe"
}

fixed_export! {
    /// `FM_S_EXPORT`/`OT_asteroid` — 144-byte `DataAsteroidIGC` (`ExportAsteroid.cs`).
    AsteroidExport, AsteroidRecord, OT_ASTEROID, "OT_asteroid", "asteroids", "EXPORT asteroid"
}

fixed_export! {
    /// `FM_S_EXPORT`/`OT_warp` — 108-byte `DataWarpIGC` (`ExportWarp.cs`).
    WarpExport, WarpRecord, OT_WARP, "OT_warp", "warps", "EXPORT warp"
}

fixed_export! {
    /// `FM_S_EXPORT`/`OT_buildingEffect` — 56-byte `DataBuildingEffectExport`
    /// (`ExportBuildingEffect.cs`).
    BuildingEffectExport, BuildingEffectRecord, OT_BUILDING_EFFECT, "OT_buildingEffect",
    "building effects", "EXPORT buildingEffect"
}

fixed_export! {
    /// `FM_S_EXPORT`/`OT_cluster` — 92-byte `DataClusterIGC` (`ExportCluster.cs`).
    ClusterExport, ClusterRecord, OT_CLUSTER, "OT_cluster", "clusters", "EXPORT cluster"
}

// ── catalog ──────────────────────────────────────────────────────────────

/// One EXPORT subtype row: object type, wire name, payload width, C# and
/// native citations (`wire-accounting.csv` evidence for id 26).
#[derive(Debug, Clone, Copy)]
pub struct SubtypeEntry {
    pub object_type: i32,
    pub subtype: &'static str,
    pub payload_size: usize,
    pub fixed_size: usize,
    pub csharp: &'static str,
    pub native: &'static str,
}

/// The eight subtypes C# discriminates, in `objecttype` order.
pub const SUBTYPES: &[SubtypeEntry] = &[
    SubtypeEntry {
        object_type: OT_SHIP,
        subtype: "OT_ship",
        payload_size: ShipExport::PAYLOAD_BASE,
        fixed_size: ShipExport::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ExportShip.cs",
        native: "src/Igc/igc.h:1965 (DataShipIGC), src/Igc/igc.h:1674-1679 (PartData)",
    },
    SubtypeEntry {
        object_type: OT_STATION,
        subtype: "OT_station",
        payload_size: StationExport::PAYLOAD_SIZE,
        fixed_size: StationExport::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ExportStation.cs",
        native: "src/Igc/igc.h:2634 (DataStationIGC)",
    },
    SubtypeEntry {
        object_type: OT_MINE,
        subtype: "OT_mine",
        payload_size: MineExport::PAYLOAD_SIZE,
        fixed_size: MineExport::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ExportMine.cs",
        native: "src/Igc/igc.h:2549-2572 (DataMineExport)",
    },
    SubtypeEntry {
        object_type: OT_PROBE,
        subtype: "OT_probe",
        payload_size: ProbeExport::PAYLOAD_SIZE,
        fixed_size: ProbeExport::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ExportProbe.cs",
        native: "src/Igc/igc.h:2598-2623 (DataProbeExport)",
    },
    SubtypeEntry {
        object_type: OT_ASTEROID,
        subtype: "OT_asteroid",
        payload_size: AsteroidExport::PAYLOAD_SIZE,
        fixed_size: AsteroidExport::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ExportAsteroid.cs",
        native: "src/Igc/igc.h:1891 (DataAsteroidIGC)",
    },
    SubtypeEntry {
        object_type: OT_WARP,
        subtype: "OT_warp",
        payload_size: WarpExport::PAYLOAD_SIZE,
        fixed_size: WarpExport::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ExportWarp.cs",
        native: "src/Igc/igc.h:2506 (DataWarpIGC)",
    },
    SubtypeEntry {
        object_type: OT_BUILDING_EFFECT,
        subtype: "OT_buildingEffect",
        payload_size: BuildingEffectExport::PAYLOAD_SIZE,
        fixed_size: BuildingEffectExport::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ExportBuildingEffect.cs",
        native: "src/Igc/igc.h:2574-2596 (DataBuildingEffectExport)",
    },
    SubtypeEntry {
        object_type: OT_CLUSTER,
        subtype: "OT_cluster",
        payload_size: ClusterExport::PAYLOAD_SIZE,
        fixed_size: ClusterExport::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ExportCluster.cs",
        native: "src/Igc/igc.h:1733 (DataClusterIGC)",
    },
];

// ── dispatch (the C# consumers' branch on offset 8) ──────────────────────

/// A decoded EXPORT message: the subtype the C# clients would choose for this
/// `objecttype`, or one of the two shapes C# silently skips.
#[derive(Debug, Clone, PartialEq)]
pub enum Export<'a> {
    Ship(ShipExport<'a>),
    Station(StationExport),
    Mine(MineExport),
    Probe(ProbeExport),
    Asteroid(AsteroidExport),
    Warp(WarpExport),
    BuildingEffect(BuildingEffectExport),
    Cluster(ClusterExport),
    /// The `objecttype` names none of the eight subtypes; both C# consumers read
    /// it and skip the message (no refusal).
    Unhandled {
        object_type: i32,
    },
    /// Fewer than 12 bytes: there is no `objecttype` to read, so C# skips it.
    Short {
        length: usize,
    },
}

impl<'a> Export<'a> {
    /// The `objecttype` the message carried, when it had one.
    pub fn object_type(&self) -> Option<i32> {
        match self {
            Self::Ship(_) => Some(OT_SHIP),
            Self::Station(_) => Some(OT_STATION),
            Self::Mine(_) => Some(OT_MINE),
            Self::Probe(_) => Some(OT_PROBE),
            Self::Asteroid(_) => Some(OT_ASTEROID),
            Self::Warp(_) => Some(OT_WARP),
            Self::BuildingEffect(_) => Some(OT_BUILDING_EFFECT),
            Self::Cluster(_) => Some(OT_CLUSTER),
            Self::Unhandled { object_type } => Some(*object_type),
            Self::Short { .. } => None,
        }
    }

    /// The `objecttype` name the C# client switch uses (`OT_ship`, …).
    pub fn subtype_name(&self) -> &'static str {
        match self {
            Self::Ship(_) => "OT_ship",
            Self::Station(_) => "OT_station",
            Self::Mine(_) => "OT_mine",
            Self::Probe(_) => "OT_probe",
            Self::Asteroid(_) => "OT_asteroid",
            Self::Warp(_) => "OT_warp",
            Self::BuildingEffect(_) => "OT_buildingEffect",
            Self::Cluster(_) => "OT_cluster",
            Self::Unhandled { .. } => "unhandled",
            Self::Short { .. } => "short",
        }
    }

    /// Re-encode; the skipped shapes have no codec to re-encode with.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        match self {
            Self::Ship(message) => message.encode(out),
            Self::Station(message) => message.encode(out),
            Self::Mine(message) => message.encode(out),
            Self::Probe(message) => message.encode(out),
            Self::Asteroid(message) => message.encode(out),
            Self::Warp(message) => message.encode(out),
            Self::BuildingEffect(message) => message.encode(out),
            Self::Cluster(message) => message.encode(out),
            Self::Unhandled { object_type } => Err(SchemaError::Argument(format!(
                "EXPORT objecttype={object_type} has no C# codec to re-encode with"
            ))),
            Self::Short { length } => Err(SchemaError::Argument(format!(
                "EXPORT of {length} bytes has no objecttype to dispatch on"
            ))),
        }
    }
}

/// Dispatch exactly as the C# consumers do (`ConnectionSession.cs:1716-1744`,
/// `Bot.cs:2311-2336`): fewer than 12 bytes → skipped; read the 4-byte
/// `objecttype` at 8; branch to that subtype's codec (whose refusals propagate);
/// an unknown `objecttype` → skipped.
pub fn decode(buf: &[u8]) -> Result<Export<'_>, SchemaError> {
    if buf.len() < ENVELOPE_SIZE {
        return Ok(Export::Short { length: buf.len() });
    }
    let object_type = read_i32(buf, 8);
    Ok(match object_type {
        OT_SHIP => Export::Ship(ShipExport::decode(buf)?),
        OT_STATION => Export::Station(StationExport::decode(buf)?),
        OT_MINE => Export::Mine(MineExport::decode(buf)?),
        OT_PROBE => Export::Probe(ProbeExport::decode(buf)?),
        OT_ASTEROID => Export::Asteroid(AsteroidExport::decode(buf)?),
        OT_WARP => Export::Warp(WarpExport::decode(buf)?),
        OT_BUILDING_EFFECT => Export::BuildingEffect(BuildingEffectExport::decode(buf)?),
        OT_CLUSTER => Export::Cluster(ClusterExport::decode(buf)?),
        other => Export::Unhandled { object_type: other },
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_declared_region_covers_its_bytes_once() {
        crate::wire::schema::layout_covers(ExportEnvelope::FIXED_SIZE, ExportEnvelope::FIELDS)
            .unwrap();
        for (name, size, fields) in [
            ("DataShipIGC", DataShipIgc::SIZE, DataShipIgc::FIELDS),
            ("PartData", PartRecord::SIZE, PartRecord::FIELDS),
            ("DataStationIGC", StationRecord::SIZE, StationRecord::FIELDS),
            (
                "DataAsteroidIGC",
                AsteroidRecord::SIZE,
                AsteroidRecord::FIELDS,
            ),
            ("DataWarpIGC", WarpRecord::SIZE, WarpRecord::FIELDS),
            ("DataClusterIGC", ClusterRecord::SIZE, ClusterRecord::FIELDS),
            ("DataProbeExport", ProbeRecord::SIZE, ProbeRecord::FIELDS),
            ("DataMineExport", MineRecord::SIZE, MineRecord::FIELDS),
            (
                "DataBuildingEffectExport",
                BuildingEffectRecord::SIZE,
                BuildingEffectRecord::FIELDS,
            ),
        ] {
            crate::wire::schema::layout_covers(size, fields)
                .unwrap_or_else(|error| panic!("{name}: {error}"));
        }
    }

    #[test]
    fn payload_sizes_match_the_declared_subtypes() {
        for row in SUBTYPES {
            assert_eq!(row.fixed_size, ENVELOPE_SIZE + row.payload_size);
        }
        assert_eq!(ShipExport::PAYLOAD_BASE, DataShipIgc::SIZE);
    }
}
