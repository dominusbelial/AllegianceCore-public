//! Wire **extensions** (RS-H16): the 21 port-only ids above native's real
//! FMID range (204–208, 211, 213–218, 220, 221, 853, 991–996), declared with
//! [`crate::schema!`] / [`crate::schema_record!`] where the engine expresses
//! the shape and hand-written yokes where it cannot, and proven against the
//! independent C# oracle in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`extensions`).
//!
//! Every id is a `wire.csv` `origin = port-only` row (`owning_rs_h = RS-H16`);
//! none has a native `DEFINE_FEDMSG` counterpart, so the layouts are this
//! port's own and the C# codec in `src/Allegiance.Core/Wire/` is the only
//! spec. The C# refusal texts differ per codec (some say `needs >= N bytes`,
//! some `needs N bytes`, some combine fmid+cbmsg into one message), so each
//! declaration reproduces its own codec's exact class+message.
//!
//! GUNFIRE_BATCH (221, [`GunfireBatch`]) carries the **ordered batch
//! expansion**: the batch expands to exactly the individual
//! [`ProjectileInstance`][super::messages_001_035::ProjectileInstance] /
//! [`ProjectileHullHit`] messages, in the order C# expands it
//! (`GunfireBatch.cs:141-186`, the P994 live equivalence
//! `P994GunfireBatchLiveTests.Off_seeded_wire_is_pinned_and_serial_equals_parallel_and_batch_expansion`).
//! SHOWCASE_FINALE_REQUEST (994, [`ShowcaseFinaleRequest`]) carries the
//! client→server **finale epoch** (the 16-byte `Guid`) exactly as C# does
//! (`ShowcaseFinaleRequest.cs:9-28`, consumed by `ArmResearchFinale`,
//! `Server.Showcase.cs:24-37`, which compares `request.Epoch.ToString("N")`
//! against the mission's research epoch).
//!
//! RESEARCH_BRIEFING (992) and MISSION_BRIEFING_INFO (996) are Brotli-compressed
//! source-generated JSON in one variable blob after the 4-byte header. The
//! engine cannot express "decompress and parse JSON" allocation-free without a
//! new dependency, so those two are yokes over the **envelope + the borrowed
//! compressed payload**: decode validates the C# envelope refusals and hands
//! back `buf[4..]` borrowed; encode re-emits the identical bytes. The field-level
//! decode values stay C#-only (the sheet records them); the Rust side proves
//! outcome-for-outcome and byte-for-byte, documented in the RS-H16 report.

use crate::schema;
use crate::schema_record;
use crate::wire::messages_001_035::{CatalogEntry, Direction};
use crate::wire::schema::{FieldDesc, Kind, SchemaError, check_envelope};

/// `wire.csv`'s `owning_rs_h = RS-H16` rows (the 21 port-only extensions),
/// in id order.
pub const CATALOG: &[CatalogEntry] = &[
    CatalogEntry {
        id: 204,
        name: "MISSILE_LOCK_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 35,
        csharp: "src/Allegiance.Core/Wire/MissileLockUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 205,
        name: "MISSILE_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 8,
        csharp: "src/Allegiance.Core/Wire/MissileUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 206,
        name: "OWN_SHIP_MINING_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 8,
        csharp: "src/Allegiance.Core/Wire/OwnShipMiningUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 207,
        name: "EXPLOSION_EVENT",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 40,
        csharp: "src/Allegiance.Core/Wire/ExplosionEvent.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 208,
        name: "MISSILE_TRACK_WARNING_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 6,
        csharp: "src/Allegiance.Core/Wire/MissileTrackWarningUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 211,
        name: "SIDE_ROSTER",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 8,
        csharp: "src/Allegiance.Core/Wire/SideRoster.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 213,
        name: "PROJECTILE_HULL_HIT",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 44,
        csharp: "src/Allegiance.Core/Wire/ProjectileHullHit.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 214,
        name: "CLUSTER_WARNING_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 10,
        csharp: "src/Allegiance.Core/Wire/ClusterWarningUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 215,
        name: "QUEUED_COMMAND_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 12,
        csharp: "src/Allegiance.Core/Wire/QueuedCommandUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 216,
        name: "COLLISION_EVENT",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 32,
        csharp: "src/Allegiance.Core/Wire/CollisionEvent.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 217,
        name: "VICTIM_DAMAGED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 12,
        csharp: "src/Allegiance.Core/Wire/VictimDamaged.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 218,
        name: "SHIP_WARNING_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 8,
        csharp: "src/Allegiance.Core/Wire/ShipWarningUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 220,
        name: "OWN_SHIP_CLOAK_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 8,
        csharp: "src/Allegiance.Core/Wire/OwnShipCloakUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 221,
        name: "GUNFIRE_BATCH",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 16,
        csharp: "src/Allegiance.Core/Wire/GunfireBatch.cs",
        native: "port-only; array/compact-value inspiration Inc/Messages.h:890-900 and Igc/igc.h:2198-2255",
    },
    CatalogEntry {
        id: 853,
        name: "MINE_STRENGTH",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 12,
        csharp: "src/Allegiance.Core/Wire/MineStrength.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 991,
        name: "TIMESCALE_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 8,
        csharp: "src/Allegiance.Core/Wire/TimescaleUpdate.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 992,
        name: "RESEARCH_BRIEFING",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 4,
        csharp: "src/Allegiance.Core/Wire/ResearchBriefing.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 993,
        name: "RESEARCH_PRODUCTION",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 12,
        csharp: "src/Allegiance.Core/Wire/ResearchProduction.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 994,
        name: "SHOWCASE_FINALE_REQUEST",
        direction: Direction::Client,
        inactive: false,
        fixed_size: 22,
        csharp: "src/Allegiance.Core/Wire/ShowcaseFinaleRequest.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 995,
        name: "LAST_BASE_NOTICE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 10,
        csharp: "src/Allegiance.Core/Wire/LastBaseNotice.cs",
        native: "port-only: port extension (RS-H16)",
    },
    CatalogEntry {
        id: 996,
        name: "MISSION_BRIEFING_INFO",
        direction: Direction::Server,
        inactive: false,
        fixed_size: 4,
        csharp: "src/Allegiance.Core/Wire/MissionBriefingInfo.cs",
        native: "port-only: port extension (RS-H16)",
    },
];

// ── 204 MISSILE_LOCK_UPDATE ────────────────────────────────────────────────

/// The declared field table of [`MissileLockUpdate::decode`]'s fixed region,
/// for byte-level diagnostics (`describe_difference`).
pub const MISSILE_LOCK_FIELDS: &[FieldDesc] = &[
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
        name: "ship_id",
        offset: 4,
        width: 2,
        kind: Kind::I16,
    },
    FieldDesc {
        name: "target_ship_id",
        offset: 6,
        width: 2,
        kind: Kind::I16,
    },
    FieldDesc {
        name: "lock_percent",
        offset: 8,
        width: 1,
        kind: Kind::Percent,
    },
    FieldDesc {
        name: "target_type",
        offset: 9,
        width: 1,
        kind: Kind::U8,
    },
    FieldDesc {
        name: "target_position",
        offset: 10,
        width: 12,
        kind: Kind::F32Array,
    },
    FieldDesc {
        name: "missile_name",
        offset: 22,
        width: 13,
        kind: Kind::Bytes,
    },
];

/// MISSILE_LOCK_UPDATE (204): 35 B fixed — the lock owner, the target (`NA`
/// = -1 when absent), the div-240 lock percent, the packed target type/ready
/// byte, the target's world position (meaningful iff a target is resolved) and
/// the 13-byte NUL-padded missile type name. C# `MissileLockUpdate.cs:57-172`;
/// the codec's refusal texts are its own (`needs 35 bytes`, not `needs >=`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct MissileLockUpdate {
    pub ship_id: i16,
    pub target_ship_id: i16,
    /// Div-240 lock quality, 0..240.
    pub lock_percent: u8,
    /// Low 7 bits `IgcObjectType`, high bit = notReady (P651).
    pub target_type: u8,
    pub target_position: [f32; 3],
    /// Fixed 13-byte ASCII, NUL-padded; the string view ends at the first NUL.
    pub missile_name: [u8; 13],
}

impl MissileLockUpdate {
    pub const FMID: u16 = 204;
    pub const NAME: &'static str = "MissileLockUpdate";
    pub const FIXED_SIZE: usize = 35;
    pub const FIELDS: &'static [FieldDesc] = MISSILE_LOCK_FIELDS;

    /// The lock quality 0..1 (full lock == 1).
    pub fn lock_fraction(&self) -> f32 {
        self.lock_percent as f32 / 240.0
    }

    /// The NUL-terminated name view (empty when the field starts with NUL).
    pub fn missile_name_str(&self) -> &[u8] {
        let end = self.missile_name.iter().position(|&b| b == 0).unwrap_or(13);
        &self.missile_name[..end]
    }

    /// Checked decode; the C# `MissileLockUpdate.Decode` refusals verbatim
    /// (`MissileLockUpdate.cs:146-160`). No allocation.
    pub fn decode(buf: &[u8]) -> Result<Self, SchemaError> {
        if buf.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "MissileLockUpdate needs {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        Ok(Self {
            ship_id: i16::from_le_bytes([buf[4], buf[5]]),
            target_ship_id: i16::from_le_bytes([buf[6], buf[7]]),
            lock_percent: buf[8],
            target_type: buf[9],
            target_position: [
                f32::from_bits(u32::from_le_bytes([buf[10], buf[11], buf[12], buf[13]])),
                f32::from_bits(u32::from_le_bytes([buf[14], buf[15], buf[16], buf[17]])),
                f32::from_bits(u32::from_le_bytes([buf[18], buf[19], buf[20], buf[21]])),
            ],
            missile_name: buf[22..35].try_into().expect("35-byte envelope"),
        })
    }

    /// Encode into the caller's buffer; returns the used length.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        out[4..6].copy_from_slice(&self.ship_id.to_le_bytes());
        out[6..8].copy_from_slice(&self.target_ship_id.to_le_bytes());
        out[8] = self.lock_percent;
        out[9] = self.target_type;
        for (i, value) in self.target_position.iter().enumerate() {
            out[10 + 4 * i..14 + 4 * i].copy_from_slice(&value.to_bits().to_le_bytes());
        }
        out[22..35].copy_from_slice(&self.missile_name);
        crate::wire::schema::patch_u16(out, 2, Self::FMID);
        crate::wire::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

// ── 205 MISSILE_UPDATE ─────────────────────────────────────────────────────

schema_record! {
    /// One live-missile state record inside MISSILE_UPDATE (205): 32 B =
    /// 6 B of ids/pads + two 12-byte Vectors (`MissileUpdate.cs:36-77`).
    pub record MissileStateRecord as "MissileStateRecord" {
        size = 32;
        fields {
            i16 missile_id @ 0,
            i16 type_id @ 2,
            i16 cluster_id @ 4,
            f32x(3) position @ 8,
            f32x(3) forward @ 20,
        }
        pads {
            2 @ 6,
        }
    }
}

/// MISSILE_UPDATE (205): 8 B fixed + a var-item blob of
/// [`MissileStateRecord`]×32 B. The C# decoder reads `cb` at offset 6 and the
/// records from byte 8 — it **ignores `ib`** (`MissileUpdate.cs:159-171`) —
/// so a shifted `ib` still decodes; the record reads carry the `WireReader`
/// slice refusals verbatim. Empty (`cb = 0`) is a valid tick with no missiles.
#[derive(Debug, Clone, PartialEq)]
pub struct MissileUpdate<'a> {
    /// The whole message (the C# `WireReader` cursor spans it, so the record
    /// refusals report its full length).
    pub buf: &'a [u8],
    /// The var-item descriptor at offset 4 (`ib` — decoded but not consumed,
    /// exactly as C# does).
    pub ib: u16,
    /// The var-item descriptor at offset 6 (the blob byte count).
    pub cb: u16,
}

/// The record count (`cb / 32` after the stride check).
pub fn missile_update_record_count(cb: u16) -> usize {
    usize::from(cb) / MissileStateRecord::SIZE
}

/// Walk the `n` records at `start` with the C# `WireReader` refusals verbatim
/// (`WireWire.cs:136-163`): each `ReadI16`/`ReadU32` is a `Slice(n)` whose
/// out-of-range message is `reader past end: need {n}, have {m}
/// (Parameter 'n')`, and `Advance(2)` (the record pad) refuses with
/// `reader advanced past end: {p} + {n} > {m} (Parameter 'n')`. Allocation-
/// free: the walk validates without storing (the record view is an iterator).
fn walk_missile_records(buf: &[u8], start: usize, count: usize) -> Result<(), SchemaError> {
    let mut pos = start;
    for _ in 0..count {
        for width in [2usize, 2, 2] {
            if pos + width > buf.len() {
                return Err(SchemaError::ArgumentOutOfRangeMessage(format!(
                    "reader past end: need {}, have {} (Parameter 'n')",
                    pos + width,
                    buf.len()
                )));
            }
            pos += width;
        }
        if pos + 2 > buf.len() {
            return Err(SchemaError::ArgumentOutOfRangeMessage(format!(
                "reader advanced past end: {} + 2 > {} (Parameter 'n')",
                pos,
                buf.len()
            )));
        }
        pos += 2;
        for _ in 0..6 {
            if pos + 4 > buf.len() {
                return Err(SchemaError::ArgumentOutOfRangeMessage(format!(
                    "reader past end: need {}, have {} (Parameter 'n')",
                    pos + 4,
                    buf.len()
                )));
            }
            pos += 4;
        }
    }
    Ok(())
}

/// A lazy iterator over the stride-validated missile records (no allocation).
pub struct MissileRecordIter<'a> {
    buf: &'a [u8],
    pos: usize,
    remaining: usize,
}

impl<'a> Iterator for MissileRecordIter<'a> {
    type Item = MissileStateRecord;

    fn next(&mut self) -> Option<Self::Item> {
        if self.remaining == 0 || self.pos + MissileStateRecord::SIZE > self.buf.len() {
            return None;
        }
        let b = &self.buf[self.pos..self.pos + MissileStateRecord::SIZE];
        self.pos += MissileStateRecord::SIZE;
        self.remaining -= 1;
        Some(MissileStateRecord::read(b))
    }
}

impl<'a> MissileUpdate<'a> {
    pub const FMID: u16 = 205;
    pub const NAME: &'static str = "MISSILE_UPDATE";
    pub const FIXED_SIZE: usize = 8;
    pub const RECORD_SIZE: usize = MissileStateRecord::SIZE;

    /// The declared field table for byte-level diagnostics: the envelope, the
    /// var slot and the borrowed blob (named through the overlay).
    pub const FIELDS: &'static [FieldDesc] = &[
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
            name: "var_slot",
            offset: 4,
            width: 4,
            kind: Kind::VarSlot,
        },
    ];

    /// Checked decode; the C# `MissileUpdate.Decode` refusals verbatim
    /// (`MissileUpdate.cs:150-176`). The stride refusal fires before any
    /// record read; `ib` is decoded but ignored, as C# does.
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let ib = u16::from_le_bytes([buf[4], buf[5]]);
        let cb = u16::from_le_bytes([buf[6], buf[7]]);
        if usize::from(cb) % Self::RECORD_SIZE != 0 {
            return Err(SchemaError::Argument(format!(
                "missileState cb={} is not a whole multiple of MissileStateRecord({})",
                cb,
                Self::RECORD_SIZE
            )));
        }
        let count = missile_update_record_count(cb);
        // The C# decoder reads the records from byte 8 regardless of `ib`; the
        // WireReader cursor refuses inside `walk_missile_records` with its
        // exact text (reported against the whole buffer, as C# does).
        walk_missile_records(buf, Self::FIXED_SIZE, count)?;
        Ok(Self { buf, ib, cb })
    }

    /// The decoded records in wire order (already stride-validated), as a
    /// lazy allocation-free iterator.
    pub fn records(&self) -> MissileRecordIter<'_> {
        MissileRecordIter {
            buf: self.buf,
            pos: Self::FIXED_SIZE,
            remaining: missile_update_record_count(self.cb),
        }
    }

    /// Encode: 8 B fixed + the record blob (`ib = 8`, `cb = blob length`).
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let blob = &self.buf[Self::FIXED_SIZE..Self::FIXED_SIZE + usize::from(self.cb)];
        let total = Self::FIXED_SIZE + blob.len();
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        crate::wire::schema::patch_u16(out, 2, Self::FMID);
        crate::wire::schema::patch_u16(out, 4, Self::FIXED_SIZE as u16);
        crate::wire::schema::patch_u16(out, 6, self.cb);
        out[Self::FIXED_SIZE..total].copy_from_slice(blob);
        crate::wire::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

// ── plain fixed-size extensions (schema! declarations) ─────────────────────

schema! {
    /// OWN_SHIP_MINING_UPDATE (206, `OwnShipMiningUpdate.cs:40-100`): 8 B —
    /// the mining rock's sector and id, `NA`/`NA` when not mining.
    pub message OwnShipMiningUpdate as "OWN_SHIP_MINING_UPDATE" {
        fmid = 206;
        size = 8;
        fields {
            i16 cluster_id @ 4,
            i16 asteroid_id @ 6,
        }
        pads {}
    }
}

schema! {
    /// EXPLOSION_EVENT (207, `ExplosionEvent.cs:56-131`): 40 B — the blast
    /// category, sector, 2× model radius scale and the two world Vectors,
    /// under the natural-4-byte-alignment convention (sector+pad align the
    /// following float).
    pub message ExplosionEvent as "EXPLOSION_EVENT" {
        fmid = 207;
        size = 40;
        fields {
            i32 blast_type @ 4,
            i16 cluster_id @ 8,
            f32 scale @ 12,
            f32x(3) position @ 16,
            f32x(3) velocity @ 28,
        }
        pads {
            2 @ 10,
        }
    }
}

schema! {
    /// MISSILE_TRACK_WARNING_UPDATE (208, `MissileTrackWarningUpdate.cs:44-103`):
    /// 6 B — the armed byte plus the div-240 best lock percent.
    pub message MissileTrackWarningUpdate as "MISSILE_TRACK_WARNING" {
        fmid = 208;
        size = 6;
        fields {
            bool tracked @ 4,
            u8 best_lock_percent @ 5,
        }
        pads {}
    }
}

schema! {
    /// PROJECTILE_HULL_HIT (213, `ProjectileHullHit.cs:70-178`): 44 B — the
    /// struck target, sector, the P463 shield-absorbed flag (+2 pads), the
    /// target radius, the impact point, the hit normal and the P539b source
    /// ship id (+1 pad).
    pub message ProjectileHullHit as "PROJECTILE_HULL_HIT" {
        fmid = 213;
        size = 44;
        fields {
            i16 target_id @ 4,
            i16 cluster_id @ 6,
            bool absorbed_by_shield @ 8,
            f32 radius @ 12,
            f32x(3) position @ 16,
            f32x(3) normal @ 28,
            i16 source_id @ 40,
        }
        pads {
            1 @ 9,
            2 @ 10,
            2 @ 42,
        }
    }
}

schema! {
    /// QUEUED_COMMAND_UPDATE (215, `QueuedCommandUpdate.cs:47-109`): 12 B —
    /// the pending order's action, target type/id and the issuing ship.
    pub message QueuedCommandUpdate as "QUEUED_COMMAND_UPDATE" {
        fmid = 215;
        size = 12;
        fields {
            i16 command_id @ 4,
            i16 target_type @ 6,
            i16 target_id @ 8,
            i16 sender_id @ 10,
        }
        pads {}
    }
}

schema! {
    /// COLLISION_EVENT (216, `CollisionEvent.cs:64-151`): 32 B — the two party
    /// ids (`NA` for a rock/station), the sector, both camera-jiggle
    /// intensities and the shared impact point.
    pub message CollisionEvent as "COLLISION_EVENT" {
        fmid = 216;
        size = 32;
        fields {
            i16 party1_id @ 4,
            i16 party2_id @ 6,
            i16 cluster_id @ 8,
            f32 jiggle1 @ 12,
            f32 jiggle2 @ 16,
            f32x(3) position @ 20,
        }
        pads {
            2 @ 10,
        }
    }
}

schema! {
    /// VICTIM_DAMAGED (217, `VictimDamaged.cs:51-94`): 12 B — the attacker's
    /// ship id and the damage the round dealt (victim-only unicast).
    pub message VictimDamaged as "VICTIM_DAMAGED" {
        fmid = 217;
        size = 12;
        fields {
            i16 attacker_id @ 4,
            f32 damage @ 8,
        }
        pads {
            2 @ 6,
        }
    }
}

schema! {
    /// OWN_SHIP_CLOAK_UPDATE (220, `OwnShipCloakUpdate.cs:38-86`): 8 B — the
    /// native `GetCloaking()` visible fraction (1 = fully visible).
    pub message OwnShipCloakUpdate as "OWN_SHIP_CLOAK_UPDATE" {
        fmid = 220;
        size = 8;
        fields {
            f32 cloaking @ 4,
        }
        pads {}
    }
}

schema! {
    /// MINE_STRENGTH (853, `MineStrength.cs:31-71`): 12 B — the worn mine's
    /// sector, id and post-hit strength fraction.
    pub message MineStrength as "MINE_STRENGTH" {
        fmid = 853;
        size = 12;
        fields {
            i16 cluster_id @ 4,
            i16 mine_id @ 6,
            f32 strength @ 8,
        }
        pads {}
    }
}

schema! {
    /// TIMESCALE_UPDATE (991, `TimescaleUpdate.cs:26-57`): 8 B — the sim time
    /// scale × 1000 as a uint (1000 = 1.0), lossless on the wire.
    pub message TimescaleUpdate as "TIMESCALE_UPDATE" {
        fmid = 991;
        size = 8;
        fields {
            u32 scale_x1000 @ 4,
        }
        pads {}
    }
}

// ── 214 CLUSTER_WARNING_UPDATE (own refusal texts) ─────────────────────────

/// The declared field table of [`ClusterWarningUpdate::decode`]'s fixed region.
pub const CLUSTER_WARNING_FIELDS: &[FieldDesc] = &[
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
        name: "sector_id",
        offset: 4,
        width: 2,
        kind: Kind::I16,
    },
    FieldDesc {
        name: "warning",
        offset: 6,
        width: 2,
        kind: Kind::I16,
    },
    FieldDesc {
        name: "secured",
        offset: 8,
        width: 1,
        kind: Kind::Bool,
    },
    FieldDesc {
        name: "lost",
        offset: 9,
        width: 1,
        kind: Kind::Bool,
    },
];

/// CLUSTER_WARNING_UPDATE (214): 10 B fixed — the sector, the new
/// `ClusterWarnings` level and the secured/lost one-shot transition bytes.
/// C# `ClusterWarningUpdate.cs:45-121`; its refusal texts are its own
/// (`needs 10 bytes`, not `needs >=`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ClusterWarningUpdate {
    pub sector_id: i16,
    pub warning: i16,
    pub secured: bool,
    pub lost: bool,
}

impl ClusterWarningUpdate {
    pub const FMID: u16 = 214;
    pub const NAME: &'static str = "ClusterWarningUpdate";
    pub const FIXED_SIZE: usize = 10;
    pub const FIELDS: &'static [FieldDesc] = CLUSTER_WARNING_FIELDS;

    /// Checked decode; the C# `ClusterWarningUpdate.Decode` refusals verbatim
    /// (`ClusterWarningUpdate.cs:104-118`).
    pub fn decode(buf: &[u8]) -> Result<Self, SchemaError> {
        if buf.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "ClusterWarningUpdate needs {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        Ok(Self {
            sector_id: i16::from_le_bytes([buf[4], buf[5]]),
            warning: i16::from_le_bytes([buf[6], buf[7]]),
            secured: buf[8] != 0,
            lost: buf[9] != 0,
        })
    }

    /// Encode into the caller's buffer; returns the used length.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        out[4..6].copy_from_slice(&self.sector_id.to_le_bytes());
        out[6..8].copy_from_slice(&self.warning.to_le_bytes());
        out[8] = u8::from(self.secured);
        out[9] = u8::from(self.lost);
        crate::wire::schema::patch_u16(out, 2, Self::FMID);
        crate::wire::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

// ── 218 SHIP_WARNING_UPDATE (strict length, combined refusal) ──────────────

/// The declared field table of [`ShipWarningUpdate::decode`]'s fixed region.
pub const SHIP_WARNING_FIELDS: &[FieldDesc] = &[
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
        name: "ship_id",
        offset: 4,
        width: 2,
        kind: Kind::I16,
    },
    FieldDesc {
        name: "mask",
        offset: 6,
        width: 1,
        kind: Kind::U8,
    },
    FieldDesc {
        name: "reserved",
        offset: 7,
        width: 1,
        kind: Kind::U8,
    },
];

/// SHIP_WARNING_UPDATE (218): 8 B fixed — the owner's ship and its authoritative
/// `WarningMask` byte plus one reserved byte. C# `ShipWarningUpdate.cs:11-33`
/// refuses with its own texts: an exact-length check (`needs 8 bytes`, firing
/// for short **and** long buffers) and one combined header message.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ShipWarningUpdate {
    pub ship_id: i16,
    pub mask: u8,
    /// Always zero on the wire; the C# encoder writes 0 and the decoder
    /// ignores it, so encode re-zeros it (round-trip canonical).
    pub reserved: u8,
}

impl ShipWarningUpdate {
    pub const FMID: u16 = 218;
    pub const NAME: &'static str = "SHIP_WARNING_UPDATE";
    pub const FIXED_SIZE: usize = 8;
    pub const FIELDS: &'static [FieldDesc] = SHIP_WARNING_FIELDS;

    /// Checked decode; the C# `ShipWarningUpdate.Decode` refusals verbatim.
    pub fn decode(buf: &[u8]) -> Result<Self, SchemaError> {
        if buf.len() != Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "SHIP_WARNING_UPDATE needs {} bytes",
                Self::FIXED_SIZE
            )));
        }
        let cbmsg = u16::from_le_bytes([buf[0], buf[1]]);
        let fmid = u16::from_le_bytes([buf[2], buf[3]]);
        if fmid != Self::FMID || cbmsg != Self::FIXED_SIZE as u16 {
            return Err(SchemaError::Argument(
                "Invalid SHIP_WARNING_UPDATE header".to_string(),
            ));
        }
        Ok(Self {
            ship_id: i16::from_le_bytes([buf[4], buf[5]]),
            mask: buf[6],
            reserved: buf[7],
        })
    }

    /// Encode into the caller's buffer; returns the used length.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        out[4..6].copy_from_slice(&self.ship_id.to_le_bytes());
        out[6] = self.mask;
        crate::wire::schema::patch_u16(out, 2, Self::FMID);
        crate::wire::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

// ── 211 SIDE_ROSTER (old/new format sniff, 46 B records) ───────────────────

schema_record! {
    /// One joinable side in SIDE_ROSTER (211): 46 B = 3 shorts + `char[24]`
    /// ASCII name + the 16-byte RGBA colour (`SideRoster.cs:26-86`).
    pub record SideRosterRecord as "SideRecord" {
        size = 46;
        fields {
            i16 side_id @ 0,
            i16 civ_id @ 2,
            i16 player_count @ 4,
            bytes(24) name @ 6,
            f32x(4) color @ 30,
        }
    }
}

/// SIDE_ROSTER (211): 8 B header (`nSides`, P864b `lobbyPlayerCount`) +
/// [`SideRosterRecord`]×46 B. The decoder sniffs the pre-P864b 6-byte-header
/// format by exact length (`SideRoster.cs:96-131`); an old capture re-encodes
/// in the new format (the sheet records the round-trip flag).
#[derive(Debug, Clone, PartialEq)]
pub struct SideRoster<'a> {
    /// Whether the buffer used the pre-P864b 6-byte header (no lobby count).
    pub old_format: bool,
    pub lobby_player_count: i16,
    /// The borrowed record blob (`buf[header..]`).
    pub blob: &'a [u8],
}

impl<'a> SideRoster<'a> {
    pub const FMID: u16 = 211;
    pub const NAME: &'static str = "SIDE_ROSTER";
    pub const HEADER_SIZE: usize = 8;
    pub const RECORD_SIZE: usize = SideRosterRecord::SIZE;
    /// The maximum record count under the ushort `cbmsg` (8 + 46·1424 = 65512).
    pub const MAX_RECORDS: usize = 1424;

    pub const FIELDS: &'static [FieldDesc] = &[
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
            name: "n_sides",
            offset: 4,
            width: 2,
            kind: Kind::I16,
        },
        FieldDesc {
            name: "lobby_player_count",
            offset: 6,
            width: 2,
            kind: Kind::I16,
        },
    ];

    /// Checked decode; the C# `SideRoster.Decode` refusals verbatim
    /// (`SideRoster.cs:96-135`). `ib`-free: the records follow the header.
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        if buf.len() < 6 {
            return Err(SchemaError::Argument(format!(
                "SIDE_ROSTER(211) needs >= 6 bytes, got {}",
                buf.len()
            )));
        }
        let cbmsg = u16::from_le_bytes([buf[0], buf[1]]);
        let fmid = u16::from_le_bytes([buf[2], buf[3]]);
        if fmid != Self::FMID {
            return Err(SchemaError::Argument(format!(
                "expected SIDE_ROSTER fmid={}, got {}",
                Self::FMID,
                fmid
            )));
        }
        if usize::from(cbmsg) != buf.len() {
            return Err(SchemaError::Argument(format!(
                "cbmsg={} != buffer length {}",
                cbmsg,
                buf.len()
            )));
        }
        let count = i16::from_le_bytes([buf[4], buf[5]]);
        if count < 0 {
            return Err(SchemaError::Argument(format!(
                "SIDE_ROSTER(211) bad record count {count}"
            )));
        }
        let count = count as usize;
        let old_format = buf.len() == 6 + Self::RECORD_SIZE * count;
        let new_format = buf.len() == Self::HEADER_SIZE + Self::RECORD_SIZE * count;
        if !old_format && !new_format {
            return Err(SchemaError::Argument(format!(
                "SIDE_ROSTER(211) bad record count {count} for {}-byte buffer",
                buf.len()
            )));
        }
        let header = if old_format { 6 } else { Self::HEADER_SIZE };
        let lobby = if old_format {
            0
        } else {
            i16::from_le_bytes([buf[6], buf[7]])
        };
        Ok(Self {
            old_format,
            lobby_player_count: lobby,
            blob: &buf[header..],
        })
    }

    /// The record count the header declared.
    pub fn record_count(&self) -> usize {
        self.blob.len() / Self::RECORD_SIZE
    }

    /// The decoded records in wire order.
    pub fn records(&self) -> impl Iterator<Item = SideRosterRecord> + '_ {
        self.blob
            .chunks_exact(Self::RECORD_SIZE)
            .map(SideRosterRecord::read)
    }

    /// Encode: always the P864b 8-byte-header format (the C# `Encode` shape);
    /// an old-format decode re-encodes with `lobby = 0`.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::HEADER_SIZE + self.blob.len();
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        crate::wire::schema::patch_u16(out, 2, Self::FMID);
        let count = self.blob.len() / Self::RECORD_SIZE;
        if count > i16::MAX as usize {
            return Err(SchemaError::Argument(format!(
                "SIDE_ROSTER(211) bad record count {count}"
            )));
        }
        out[4..6].copy_from_slice(&(count as i16).to_le_bytes());
        out[6..8].copy_from_slice(&self.lobby_player_count.to_le_bytes());
        out[Self::HEADER_SIZE..total].copy_from_slice(self.blob);
        crate::wire::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

// ── 993 RESEARCH_PRODUCTION / 994 SHOWCASE_FINALE_REQUEST (combined refusals)

/// RESEARCH_PRODUCTION (993): 12 B fixed — side, ship, drone type and station
/// type ids. C# `ResearchProduction.cs:10-36` reads the header first (a
/// sub-4-byte buffer is the `FedMessageHeader` refusal) then refuses length,
/// cbmsg and fmid with ONE combined message.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ResearchProduction {
    pub side_id: i16,
    pub ship_id: i16,
    pub drone_type_id: i16,
    pub station_type_id: i16,
}

/// The declared field table of [`ResearchProduction::decode`]'s fixed region.
pub const RESEARCH_PRODUCTION_FIELDS: &[FieldDesc] = &[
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
        name: "side_id",
        offset: 4,
        width: 2,
        kind: Kind::I16,
    },
    FieldDesc {
        name: "ship_id",
        offset: 6,
        width: 2,
        kind: Kind::I16,
    },
    FieldDesc {
        name: "drone_type_id",
        offset: 8,
        width: 2,
        kind: Kind::I16,
    },
    FieldDesc {
        name: "station_type_id",
        offset: 10,
        width: 2,
        kind: Kind::I16,
    },
];

impl ResearchProduction {
    pub const FMID: u16 = 993;
    pub const NAME: &'static str = "RESEARCH_PRODUCTION";
    pub const FIXED_SIZE: usize = 12;
    pub const FIELDS: &'static [FieldDesc] = RESEARCH_PRODUCTION_FIELDS;

    /// Checked decode; the C# `ResearchProduction.Decode` refusals verbatim.
    pub fn decode(buf: &[u8]) -> Result<Self, SchemaError> {
        if buf.len() < 4 {
            return Err(SchemaError::Argument(
                "FedMessageHeader needs >= 4 bytes".to_string(),
            ));
        }
        let cbmsg = u16::from_le_bytes([buf[0], buf[1]]);
        let fmid = u16::from_le_bytes([buf[2], buf[3]]);
        if buf.len() != Self::FIXED_SIZE || cbmsg != Self::FIXED_SIZE as u16 || fmid != Self::FMID {
            return Err(SchemaError::Argument(
                "invalid research production message".to_string(),
            ));
        }
        Ok(Self {
            side_id: i16::from_le_bytes([buf[4], buf[5]]),
            ship_id: i16::from_le_bytes([buf[6], buf[7]]),
            drone_type_id: i16::from_le_bytes([buf[8], buf[9]]),
            station_type_id: i16::from_le_bytes([buf[10], buf[11]]),
        })
    }

    /// Encode into the caller's buffer; returns the used length.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        out[4..6].copy_from_slice(&self.side_id.to_le_bytes());
        out[6..8].copy_from_slice(&self.ship_id.to_le_bytes());
        out[8..10].copy_from_slice(&self.drone_type_id.to_le_bytes());
        out[10..12].copy_from_slice(&self.station_type_id.to_le_bytes());
        crate::wire::schema::patch_u16(out, 2, Self::FMID);
        crate::wire::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

/// SHOWCASE_FINALE_REQUEST (994): 22 B fixed — the client→server **finale
/// epoch** (the 16-byte `Guid`, compared as `Epoch.ToString("N")` against the
/// mission's research epoch by `ArmResearchFinale`, `Server.Showcase.cs:34`)
/// and the winner side. C# `ShowcaseFinaleRequest.cs:9-28` refuses length,
/// cbmsg and fmid with ONE combined message after the header read.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ShowcaseFinaleRequest {
    /// The finale epoch `Guid` in `Guid.TryWriteBytes` order (the .NET
    /// little-endian-mixed layout — carried byte-exact, never reinterpreted).
    pub epoch: [u8; 16],
    pub winner: i16,
}

/// The declared field table of [`ShowcaseFinaleRequest::decode`]'s fixed region.
pub const SHOWCASE_FINALE_FIELDS: &[FieldDesc] = &[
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
        name: "epoch",
        offset: 4,
        width: 16,
        kind: Kind::Bytes,
    },
    FieldDesc {
        name: "winner",
        offset: 20,
        width: 2,
        kind: Kind::I16,
    },
];

impl ShowcaseFinaleRequest {
    pub const FMID: u16 = 994;
    pub const NAME: &'static str = "SHOWCASE_FINALE_REQUEST";
    pub const FIXED_SIZE: usize = 22;
    pub const FIELDS: &'static [FieldDesc] = SHOWCASE_FINALE_FIELDS;

    /// The epoch in the C# `Guid.ToString("N")` spelling the server compares
    /// (`Server.Showcase.cs:34`): 32 lowercase hex digits. `Guid.TryWriteBytes`
    /// stores the first three groups little-endian; the "N" format prints each
    /// group in **value** order (so the first three byte groups appear
    /// reversed) and the last eight bytes in order.
    pub fn epoch_n(&self) -> String {
        let b = &self.epoch;
        let g0 = u32::from_le_bytes([b[0], b[1], b[2], b[3]]);
        let g1 = u16::from_le_bytes([b[4], b[5]]);
        let g2 = u16::from_le_bytes([b[6], b[7]]);
        let mut out = format!("{g0:08x}{g1:04x}{g2:04x}");
        for byte in &b[8..16] {
            out.push_str(&format!("{byte:02x}"));
        }
        out
    }

    /// Checked decode; the C# `ShowcaseFinaleRequest.Decode` refusals verbatim.
    pub fn decode(buf: &[u8]) -> Result<Self, SchemaError> {
        if buf.len() < 4 {
            return Err(SchemaError::Argument(
                "FedMessageHeader needs >= 4 bytes".to_string(),
            ));
        }
        let cbmsg = u16::from_le_bytes([buf[0], buf[1]]);
        let fmid = u16::from_le_bytes([buf[2], buf[3]]);
        if buf.len() != Self::FIXED_SIZE || cbmsg != Self::FIXED_SIZE as u16 || fmid != Self::FMID {
            return Err(SchemaError::Argument(
                "invalid showcase finale request".to_string(),
            ));
        }
        let mut epoch = [0u8; 16];
        epoch.copy_from_slice(&buf[4..20]);
        Ok(Self {
            epoch,
            winner: i16::from_le_bytes([buf[20], buf[21]]),
        })
    }

    /// Encode into the caller's buffer; returns the used length.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        out[4..20].copy_from_slice(&self.epoch);
        out[20..22].copy_from_slice(&self.winner.to_le_bytes());
        crate::wire::schema::patch_u16(out, 2, Self::FMID);
        crate::wire::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

// ── 992 RESEARCH_BRIEFING / 996 MISSION_BRIEFING_INFO (Brotli JSON yokes) ──

/// The shared envelope + borrowed-payload view of the two Brotli-JSON
/// extensions (992, 996). The C# decoders validate the header then Brotli-
/// decompress and JSON-deserialize; this yoke proves the envelope refusals and
/// re-emits the identical bytes, handing the compressed payload back borrowed
/// (no dependency, no allocation — the module doc explains the boundary).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct CompressedBriefing<'a> {
    /// The borrowed Brotli payload (`buf[4..]`).
    pub payload: &'a [u8],
}

/// Decode one of the two compressed-briefing envelopes: the `FedMessageHeader`
/// refusal for a sub-4-byte buffer, then the codec's single combined header
/// message.
fn decode_compressed<'a>(
    buf: &'a [u8],
    fmid: u16,
    header_message: &str,
) -> Result<CompressedBriefing<'a>, SchemaError> {
    if buf.len() < 4 {
        return Err(SchemaError::Argument(
            "FedMessageHeader needs >= 4 bytes".to_string(),
        ));
    }
    let cbmsg = u16::from_le_bytes([buf[0], buf[1]]);
    let actual = u16::from_le_bytes([buf[2], buf[3]]);
    if actual != fmid || cbmsg != buf.len() as u16 {
        return Err(SchemaError::Argument(header_message.to_string()));
    }
    Ok(CompressedBriefing { payload: &buf[4..] })
}

/// Encode the borrowed payload under the envelope (byte-identical to the
/// input message).
fn encode_compressed(payload: &[u8], fmid: u16, out: &mut [u8]) -> Result<usize, SchemaError> {
    let total = 4 + payload.len();
    if out.len() < total {
        return Err(SchemaError::BufferTooSmall {
            need: total,
            have: out.len(),
        });
    }
    out[..total].fill(0);
    crate::wire::schema::patch_u16(out, 2, fmid);
    out[4..total].copy_from_slice(payload);
    crate::wire::schema::patch_u16(out, 0, total as u16);
    Ok(total)
}

/// The declared field table for byte-level diagnostics: the envelope plus the
/// opaque Brotli blob at offset 4 (named through the overlay).
pub const COMPRESSED_BRIEFING_FIELDS: &[FieldDesc] = &[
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
        name: "payload_brotli",
        offset: 4,
        width: u16::MAX,
        kind: Kind::Bytes,
    },
];

/// RESEARCH_BRIEFING (992): 4 B header + one Brotli-compressed JSON blob.
/// C# `ResearchBriefing.cs:14-70`.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ResearchBriefing<'a> {
    pub inner: CompressedBriefing<'a>,
}

impl<'a> ResearchBriefing<'a> {
    pub const FMID: u16 = 992;
    pub const NAME: &'static str = "RESEARCH_BRIEFING";
    pub const FIXED_SIZE: usize = 4;
    pub const FIELDS: &'static [FieldDesc] = COMPRESSED_BRIEFING_FIELDS;

    /// Checked decode; the C# `ResearchBriefing.Decode` envelope refusals
    /// verbatim (`ResearchBriefing.cs:56-58`).
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        Ok(Self {
            inner: decode_compressed(buf, Self::FMID, "invalid research briefing header")?,
        })
    }

    /// Encode into the caller's buffer; returns the used length.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        encode_compressed(self.inner.payload, Self::FMID, out)
    }
}

/// MISSION_BRIEFING_INFO (996): 4 B header + one Brotli-compressed JSON blob.
/// C# `MissionBriefingInfo.cs:27-110`.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct MissionBriefingInfo<'a> {
    pub inner: CompressedBriefing<'a>,
}

impl<'a> MissionBriefingInfo<'a> {
    pub const FMID: u16 = 996;
    pub const NAME: &'static str = "MISSION_BRIEFING_INFO";
    pub const FIXED_SIZE: usize = 4;
    pub const FIELDS: &'static [FieldDesc] = COMPRESSED_BRIEFING_FIELDS;

    /// Checked decode; the C# `MissionBriefingInfo.Decode` envelope refusals
    /// verbatim (`MissionBriefingInfo.cs:88-90`).
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        Ok(Self {
            inner: decode_compressed(buf, Self::FMID, "invalid mission briefing info header")?,
        })
    }

    /// Encode into the caller's buffer; returns the used length.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        encode_compressed(self.inner.payload, Self::FMID, out)
    }
}

// ── 995 LAST_BASE_NOTICE (header + ≤6 50-byte target records) ──────────────

schema_record! {
    /// One authoritative last-base target inside LAST_BASE_NOTICE (995): 50 B
    /// — side/station/cluster ids, the world position and the 32-byte UTF-8
    /// name reservation (`LastBaseNotice.cs:44-52`; the C# encoder writes the
    /// name into `span[18..49]` — 31 bytes, keeping a UTF-8 boundary — and the
    /// trailing byte of the reservation stays NUL from the fresh buffer; the
    /// decoder reads the whole `span[18..]`).
    pub record LastBaseTargetRecord as "LastBaseTarget" {
        size = 50;
        fields {
            i16 side_id @ 0,
            i16 station_id @ 2,
            i16 cluster_id @ 4,
            f32 x @ 6,
            f32 y @ 10,
            f32 z @ 14,
            bytes(32) name @ 18,
        }
    }
}

/// LAST_BASE_NOTICE (995): 10 B header (the finale seconds remaining, `NA` =
/// -1 sentinel floor) + at most 6 [`LastBaseTargetRecord`]×50 B. C#
/// `LastBaseNotice.cs:10-62`: the header refusal, the payload refusal
/// (count ceiling, exact length, finite `remaining >= -1`) and the per-record
/// finite-coordinate refusal are three distinct messages.
#[derive(Debug, Clone, PartialEq)]
pub struct LastBaseNotice<'a> {
    pub finale_seconds_remaining: f32,
    /// The borrowed record blob (`buf[10..]`).
    pub blob: &'a [u8],
}

impl<'a> LastBaseNotice<'a> {
    pub const FMID: u16 = 995;
    pub const NAME: &'static str = "LAST_BASE_NOTICE";
    pub const HEADER_SIZE: usize = 10;
    pub const RECORD_SIZE: usize = LastBaseTargetRecord::SIZE;
    /// The C# encoder's side ceiling (`At most six sides`).
    pub const MAX_TARGETS: usize = 6;

    pub const FIELDS: &'static [FieldDesc] = &[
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
            name: "finale_seconds_remaining",
            offset: 4,
            width: 4,
            kind: Kind::F32,
        },
        FieldDesc {
            name: "count",
            offset: 8,
            width: 2,
            kind: Kind::U16,
        },
    ];

    /// Checked decode; the C# `LastBaseNotice.Decode` refusals verbatim.
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        if buf.len() < 4 {
            return Err(SchemaError::Argument(
                "FedMessageHeader needs >= 4 bytes".to_string(),
            ));
        }
        let cbmsg = u16::from_le_bytes([buf[0], buf[1]]);
        let fmid = u16::from_le_bytes([buf[2], buf[3]]);
        if buf.len() < Self::HEADER_SIZE || fmid != Self::FMID || cbmsg != buf.len() as u16 {
            return Err(SchemaError::Argument(
                "Invalid last base notice".to_string(),
            ));
        }
        let count = u16::from_le_bytes([buf[8], buf[9]]);
        let remaining = f32::from_bits(u32::from_le_bytes([buf[4], buf[5], buf[6], buf[7]]));
        if usize::from(count) > Self::MAX_TARGETS
            || buf.len() != Self::HEADER_SIZE + usize::from(count) * Self::RECORD_SIZE
            || !remaining.is_finite()
            || remaining < -1.0
        {
            return Err(SchemaError::Argument(
                "Invalid last base notice payload".to_string(),
            ));
        }
        for record in buf[Self::HEADER_SIZE..].chunks_exact(Self::RECORD_SIZE) {
            let x = f32::from_bits(u32::from_le_bytes([
                record[6], record[7], record[8], record[9],
            ]));
            let y = f32::from_bits(u32::from_le_bytes([
                record[10], record[11], record[12], record[13],
            ]));
            let z = f32::from_bits(u32::from_le_bytes([
                record[14], record[15], record[16], record[17],
            ]));
            if !x.is_finite() || !y.is_finite() || !z.is_finite() {
                return Err(SchemaError::Argument(
                    "Invalid last base coordinates".to_string(),
                ));
            }
        }
        Ok(Self {
            finale_seconds_remaining: remaining,
            blob: &buf[Self::HEADER_SIZE..],
        })
    }

    /// The decoded records in wire order.
    pub fn records(&self) -> impl Iterator<Item = LastBaseTargetRecord> + '_ {
        self.blob
            .chunks_exact(Self::RECORD_SIZE)
            .map(LastBaseTargetRecord::read)
    }

    /// The NUL-terminated UTF-8 name view of one record.
    pub fn record_name(record: &LastBaseTargetRecord) -> &[u8] {
        let end = record
            .name
            .iter()
            .position(|&b| b == 0)
            .unwrap_or(record.name.len());
        &record.name[..end]
    }

    /// Encode: header + the borrowed records, names re-NUL-terminated exactly
    /// as the C# UTF-8 encoder writes them (the reservation is zero-filled).
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::HEADER_SIZE + self.blob.len();
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        if self.blob.len() / Self::RECORD_SIZE > Self::MAX_TARGETS {
            return Err(SchemaError::Argument("At most six sides".to_string()));
        }
        out[..total].fill(0);
        crate::wire::schema::patch_u16(out, 2, Self::FMID);
        out[4..8].copy_from_slice(&self.finale_seconds_remaining.to_bits().to_le_bytes());
        let count = self.blob.len() / Self::RECORD_SIZE;
        out[8..10].copy_from_slice(&(count as u16).to_le_bytes());
        out[Self::HEADER_SIZE..total].copy_from_slice(self.blob);
        crate::wire::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

// ── 221 GUNFIRE_BATCH (tagged ordered records + the batch expansion) ───────

/// GUNFIRE_BATCH header size (`GunfireBatch.HeaderSize`).
pub const GUNFIRE_HEADER_SIZE: usize = 16;
/// The largest tagged record (`GunfireBatch.MaxRecordSize`, tag 2).
pub const GUNFIRE_MAX_RECORD_SIZE: usize = 47;

/// One decoded tagged record — the ordered batch expansion member. Tag 0/1/2
/// expand to the individual PROJECTILE_INSTANCE (12) message's fields, tag
/// 3/4 to the individual PROJECTILE_HULL_HIT (213) message's fields, in the
/// batch's own order (the C# expansion, `GunfireBatch.cs:141-186`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub enum GunfireRecord {
    /// Tag 0 (narrow fixed velocity), 1 (wide fixed) or 2 (full vectors).
    Projectile {
        /// The batch's creation tick (the record's `TimeCreate`).
        time_create: u32,
        projectile_type_id: i16,
        launcher_id: i16,
        /// `IgcObjectType` of the launcher.
        launcher_type: i16,
        position: [f32; 3],
        forward: [f32; 3],
        velocity: [f32; 3],
        lifespan: f32,
    },
    /// Tag 3 (compact position/normal) or 4 (full vectors).
    HullHit {
        target_id: i16,
        cluster_id: i16,
        source_id: i16,
        absorbed_by_shield: bool,
        radius: f32,
        position: [f32; 3],
        normal: [f32; 3],
    },
}

/// The tagged record's wire size by tag (`GunfireBatch.cs:158-159`).
pub fn gunfire_record_size(tag: u8) -> Option<usize> {
    match tag {
        0 => Some(33),
        1 => Some(36),
        2 => Some(47),
        3 => Some(25),
        4 => Some(36),
        _ => None,
    }
}

/// The C# `Vector3.Normalize` (`Vector3.cs:22-28`): length-squared 1 returns
/// the vector unchanged, 0 the zero vector, else divide by the length.
fn normalize3(v: [f32; 3]) -> [f32; 3] {
    let l = v[0] * v[0] + v[1] * v[1] + v[2] * v[2];
    if l == 1.0 {
        return v;
    }
    if l == 0.0 {
        return [0.0; 3];
    }
    let l = l.sqrt();
    [v[0] / l, v[1] / l, v[2] / l]
}

/// The C# `GunfireBatch.Sign` (`GunfireBatch.cs:167`): `f < 0 ? -1 : 1` —
/// note zero maps to **+1**.
fn gunfire_sign(f: f32) -> f32 {
    if f < 0.0 { -1.0 } else { 1.0 }
}

/// Read one fixed-point component: narrow = one `i16`, wide = three bytes
/// sign-extended from 24 bits (`GunfireBatch.cs:150-163`, `q << 8 >> 8`).
fn read_fixed(buf: &[u8], pos: &mut usize, scale: f32, narrow: bool) -> f32 {
    let q = if narrow {
        let value = i16::from_le_bytes([buf[*pos], buf[*pos + 1]]) as i32;
        *pos += 2;
        value
    } else {
        let q = (buf[*pos] as i32) | (buf[*pos + 1] as i32) << 8 | (buf[*pos + 2] as i32) << 16;
        *pos += 3;
        (q << 8) >> 8
    };
    q as f32 / scale
}

/// Read one octahedral unit direction (`GunfireBatch.cs:169-183`): fold the
/// lower hemisphere onto the same square, quantize to signed 16-bit, then
/// unfold and normalize.
fn read_direction(buf: &[u8], pos: &mut usize) -> [f32; 3] {
    let sx = i16::from_le_bytes([buf[*pos], buf[*pos + 1]]);
    let sy = i16::from_le_bytes([buf[*pos + 2], buf[*pos + 3]]);
    *pos += 4;
    let mut x = sx as f32 / 32767.0;
    let mut y = sy as f32 / 32767.0;
    let z = 1.0 - x.abs() - y.abs();
    if z < 0.0 {
        let nx = (1.0 - y.abs()) * gunfire_sign(x);
        let ny = (1.0 - x.abs()) * gunfire_sign(y);
        x = nx;
        y = ny;
    }
    normalize3([x, y, z])
}

fn read_vector(buf: &[u8], pos: &mut usize) -> [f32; 3] {
    let mut v = [0f32; 3];
    for slot in v.iter_mut() {
        *slot = f32::from_bits(u32::from_le_bytes([
            buf[*pos],
            buf[*pos + 1],
            buf[*pos + 2],
            buf[*pos + 3],
        ]));
        *pos += 4;
    }
    v
}

/// GUNFIRE_BATCH (221): 16 B header + tagged records (sizes 33/36/47/25/36 by
/// tag). The decode validates the header, version and array bounds, the count
/// ceiling and every record span exactly as C# does (`GunfireBatch.cs:141-186`);
/// the records expand **in order** to the individual projectile / hull-hit
/// message fields (the P994 batch-expansion equivalence). Allocation-free:
/// `records()` walks the borrowed message.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct GunfireBatch<'a> {
    /// The borrowed record region (`buf[16..]`).
    pub blob: &'a [u8],
    /// The batch's creation tick (every projectile record's `TimeCreate`).
    pub tick: u32,
    /// The declared record count (header offset 12).
    pub count: u16,
}

impl<'a> GunfireBatch<'a> {
    pub const FMID: u16 = 221;
    pub const NAME: &'static str = "GUNFIRE_BATCH";
    pub const FIXED_SIZE: usize = GUNFIRE_HEADER_SIZE;

    pub const FIELDS: &'static [FieldDesc] = &[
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
            name: "var_offset",
            offset: 4,
            width: 2,
            kind: Kind::U16,
        },
        FieldDesc {
            name: "var_cb",
            offset: 6,
            width: 2,
            kind: Kind::U16,
        },
        FieldDesc {
            name: "tick",
            offset: 8,
            width: 4,
            kind: Kind::U32,
        },
        FieldDesc {
            name: "count",
            offset: 12,
            width: 2,
            kind: Kind::U16,
        },
        FieldDesc {
            name: "version",
            offset: 14,
            width: 1,
            kind: Kind::U8,
        },
        FieldDesc {
            name: "reserved",
            offset: 15,
            width: 1,
            kind: Kind::U8,
        },
    ];

    /// Checked decode; the C# `GunfireBatch.Decode` refusals verbatim
    /// (`GunfireBatch.cs:141-186`).
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        if buf.len() < GUNFIRE_HEADER_SIZE {
            return Err(SchemaError::Argument(
                "Truncated gunfire header".to_string(),
            ));
        }
        let cbmsg = u16::from_le_bytes([buf[0], buf[1]]);
        let fmid = u16::from_le_bytes([buf[2], buf[3]]);
        let var_offset = u16::from_le_bytes([buf[4], buf[5]]);
        let var_cb = u16::from_le_bytes([buf[6], buf[7]]);
        let version = buf[14];
        let reserved = buf[15];
        if fmid != Self::FMID
            || usize::from(cbmsg) != buf.len()
            || var_offset != GUNFIRE_HEADER_SIZE as u16
            || usize::from(var_cb) != buf.len() - GUNFIRE_HEADER_SIZE
            || version != 1
            || reserved != 0
        {
            return Err(SchemaError::Argument(
                "Invalid gunfire header/version/array bounds".to_string(),
            ));
        }
        let count = u16::from_le_bytes([buf[12], buf[13]]);
        if count == 0 || usize::from(count) > (buf.len() - GUNFIRE_HEADER_SIZE) / 25 {
            return Err(SchemaError::Argument("Invalid gunfire count".to_string()));
        }
        let tick = u32::from_le_bytes([buf[8], buf[9], buf[10], buf[11]]);
        // Validate every record span up front (the C# loop refuses inside the
        // same walk; the messages are identical either way).
        let mut offset = GUNFIRE_HEADER_SIZE;
        for _ in 0..count {
            if offset >= buf.len() {
                return Err(SchemaError::Argument(
                    "Truncated gunfire record".to_string(),
                ));
            }
            let tag = buf[offset];
            let Some(size) = gunfire_record_size(tag) else {
                return Err(SchemaError::Argument(
                    "Unknown gunfire record tag".to_string(),
                ));
            };
            if buf.len() - offset < size {
                return Err(SchemaError::Argument(
                    "Truncated gunfire record".to_string(),
                ));
            }
            if tag >= 3 && buf[offset + 7] > 1 {
                return Err(SchemaError::Argument("Invalid shield flag".to_string()));
            }
            offset += size;
        }
        if offset != buf.len() {
            return Err(SchemaError::Argument("Trailing gunfire bytes".to_string()));
        }
        Ok(Self {
            blob: &buf[GUNFIRE_HEADER_SIZE..],
            tick,
            count,
        })
    }

    /// The **ordered batch expansion**: exactly the individual messages the
    /// batch carries, in wire order, with the fields the C# expansion hands
    /// back (`GunfireBatch.cs:157-186`). Every record span was validated by
    /// [`Self::decode`], so no refusal can arise here.
    pub fn records(&self) -> impl Iterator<Item = GunfireRecord> + '_ {
        (0..usize::from(self.count)).map(|index| self.record_at(index))
    }

    /// Decode the record at record ordinal `index` (already span-validated by
    /// [`Self::decode`]).
    fn record_at(&self, index: usize) -> GunfireRecord {
        let mut offset = 0usize;
        for ordinal in 0..usize::from(self.count) {
            let tag = self.blob[offset];
            let size = gunfire_record_size(tag).expect("decode validated every tag");
            if ordinal == index {
                return self.decode_record(tag, offset);
            }
            offset += size;
        }
        unreachable!("the count covers every record")
    }

    fn decode_record(&self, tag: u8, offset: usize) -> GunfireRecord {
        let mut pos = offset + 1;
        if tag <= 2 {
            let projectile_type_id = i16::from_le_bytes([self.blob[pos], self.blob[pos + 1]]);
            pos += 2;
            let launcher_id = i16::from_le_bytes([self.blob[pos], self.blob[pos + 1]]);
            pos += 2;
            let launcher_type = i16::from_le_bytes([self.blob[pos], self.blob[pos + 1]]);
            pos += 2;
            let position = read_vector(self.blob, &mut pos);
            let forward = if tag == 2 {
                read_vector(self.blob, &mut pos)
            } else {
                read_direction(self.blob, &mut pos)
            };
            let velocity = if tag == 2 {
                read_vector(self.blob, &mut pos)
            } else {
                [
                    read_fixed(self.blob, &mut pos, 256.0, tag == 0),
                    read_fixed(self.blob, &mut pos, 256.0, tag == 0),
                    read_fixed(self.blob, &mut pos, 256.0, tag == 0),
                ]
            };
            let lifespan = f32::from_bits(u32::from_le_bytes([
                self.blob[pos],
                self.blob[pos + 1],
                self.blob[pos + 2],
                self.blob[pos + 3],
            ]));
            GunfireRecord::Projectile {
                time_create: self.tick,
                projectile_type_id,
                launcher_id,
                launcher_type,
                position,
                forward,
                velocity,
                lifespan,
            }
        } else {
            let target_id = i16::from_le_bytes([self.blob[pos], self.blob[pos + 1]]);
            pos += 2;
            let cluster_id = i16::from_le_bytes([self.blob[pos], self.blob[pos + 1]]);
            pos += 2;
            let source_id = i16::from_le_bytes([self.blob[pos], self.blob[pos + 1]]);
            pos += 2;
            let shield = self.blob[pos];
            pos += 1;
            let radius = f32::from_bits(u32::from_le_bytes([
                self.blob[pos],
                self.blob[pos + 1],
                self.blob[pos + 2],
                self.blob[pos + 3],
            ]));
            pos += 4;
            let (position, normal) = if tag == 4 {
                (
                    read_vector(self.blob, &mut pos),
                    read_vector(self.blob, &mut pos),
                )
            } else {
                (
                    [
                        read_fixed(self.blob, &mut pos, 64.0, false),
                        read_fixed(self.blob, &mut pos, 64.0, false),
                        read_fixed(self.blob, &mut pos, 64.0, false),
                    ],
                    read_direction(self.blob, &mut pos),
                )
            };
            GunfireRecord::HullHit {
                target_id,
                cluster_id,
                source_id,
                absorbed_by_shield: shield == 1,
                radius,
                position,
                normal,
            }
        }
    }
}

/// The module's own layout proof: every `schema!` fixed region covers itself
/// exactly once (the yokes' field tables are checked by the integration test).
#[cfg(test)]
mod tests {
    use super::*;
    use crate::wire::schema::layout_covers;

    #[test]
    fn catalog_covers_the_wire_csv_rows_for_the_extensions() {
        // The 21 wire.csv owning_rs_h = RS-H16 rows, in id order.
        let expected: &[u16] = &[
            204, 205, 206, 207, 208, 211, 213, 214, 215, 216, 217, 218, 220, 221, 853, 991, 992,
            993, 994, 995, 996,
        ];
        let ids: Vec<u16> = CATALOG.iter().map(|entry| entry.id).collect();
        assert_eq!(ids, expected);
        assert!(CATALOG.iter().all(|entry| !entry.inactive));
        assert_eq!(
            CATALOG
                .iter()
                .filter(|e| e.direction == Direction::Client)
                .count(),
            1,
            "only 994 is client-initiated"
        );
    }

    #[test]
    fn every_declared_fixed_region_covers_itself_exactly_once() {
        layout_covers(OwnShipMiningUpdate::FIXED_SIZE, OwnShipMiningUpdate::FIELDS).unwrap();
        layout_covers(ExplosionEvent::FIXED_SIZE, ExplosionEvent::FIELDS).unwrap();
        layout_covers(
            MissileTrackWarningUpdate::FIXED_SIZE,
            MissileTrackWarningUpdate::FIELDS,
        )
        .unwrap();
        layout_covers(ProjectileHullHit::FIXED_SIZE, ProjectileHullHit::FIELDS).unwrap();
        layout_covers(QueuedCommandUpdate::FIXED_SIZE, QueuedCommandUpdate::FIELDS).unwrap();
        layout_covers(CollisionEvent::FIXED_SIZE, CollisionEvent::FIELDS).unwrap();
        layout_covers(VictimDamaged::FIXED_SIZE, VictimDamaged::FIELDS).unwrap();
        layout_covers(OwnShipCloakUpdate::FIXED_SIZE, OwnShipCloakUpdate::FIELDS).unwrap();
        layout_covers(MineStrength::FIXED_SIZE, MineStrength::FIELDS).unwrap();
        layout_covers(TimescaleUpdate::FIXED_SIZE, TimescaleUpdate::FIELDS).unwrap();
        layout_covers(MissileLockUpdate::FIXED_SIZE, MissileLockUpdate::FIELDS).unwrap();
        layout_covers(
            ClusterWarningUpdate::FIXED_SIZE,
            ClusterWarningUpdate::FIELDS,
        )
        .unwrap();
        layout_covers(ShipWarningUpdate::FIXED_SIZE, ShipWarningUpdate::FIELDS).unwrap();
        layout_covers(ResearchProduction::FIXED_SIZE, ResearchProduction::FIELDS).unwrap();
        layout_covers(
            ShowcaseFinaleRequest::FIXED_SIZE,
            ShowcaseFinaleRequest::FIELDS,
        )
        .unwrap();
        layout_covers(MissileStateRecord::SIZE, MissileStateRecord::FIELDS).unwrap();
        layout_covers(SideRosterRecord::SIZE, SideRosterRecord::FIELDS).unwrap();
        layout_covers(LastBaseTargetRecord::SIZE, LastBaseTargetRecord::FIELDS).unwrap();
    }
}
