//! RS-H61 — the export encoder: reusable byte scratch and the byte-exact
//! message writers the export sweeps emit.
//!
//! Every writer below delegates to the RS-H11 wire declarations (the C# codec
//! oracle) instead of re-implementing a layout, so the bytes cannot drift from
//! the client's decoders. The only rules that live here are the C# server-side
//! *values* the writers force:
//!
//! * `ExportStation.FromStation`'s degenerate-orientation fallback
//!   (`src/Allegiance.Core/Wire/ExportStation.cs:62-107`): a station whose
//!   `CrossProduct(Forward, Up)` is the zero vector is written with the native
//!   `Orientation::Reset()` identity pair `Forward=(0,0,-1)`, `Up=(0,1,0)`
//!   (`src/zlib/orientation.cpp:307-311`).
//! * `SHIP_STATUS(90)`'s packed bitfield (`ShipState:6`, unknown:1, detected:1;
//!   `src/Allegiance.Core/Wire/ShipStatus.cs:90-111`).
//! * `ASTEROID_DESTROYED(86)` with `explodeF=false` (the "gone" form the
//!   stale-rock packet and the station-build path use,
//!   `src/Allegiance.Core/Wire/AsteroidDestroyed.cs:35-74`).
//!
//! Everything is written into the caller's slice; [`Scratch`] keeps the
//! message/stage/frame arenas across ticks so a steady export sweep grows no
//! buffer.

use std::borrow::Cow;

use crate::wire::export::{
    AsteroidExport, AsteroidRecord, BuildingEffectExport, BuildingEffectRecord, MineExport,
    MineRecord, ProbeExport, ProbeRecord, ShipExport, StationExport, StationRecord, WarpExport,
    WarpRecord,
};
use crate::wire::frame::{CRC_WIDTH, crc};
use crate::wire::messages_001_035::{
    ObjectSpotted, ObjectSpottedBody, PlayerInfo, PlayerInfoBody, TreasureSpawn,
};
use crate::wire::messages_070_112::{AsteroidDestroyed, ShipStatus};
use crate::wire::schema::SchemaError;

/// A part tail entry (`PartData`, `src/Igc/igc.h:1674-1679`), in mount order.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Part {
    pub part_id: i16,
    pub amount: i16,
    pub mount_id: u8,
}

impl Part {
    /// Write `n × 5` bytes into `out` (`ExportShip`'s tail). Returns the tail
    /// length; no allocation.
    pub fn write_tail(parts: &[Part], out: &mut [u8]) -> usize {
        for (i, part) in parts.iter().enumerate() {
            let at = i * 5;
            out[at..at + 2].copy_from_slice(&part.part_id.to_le_bytes());
            out[at + 2..at + 4].copy_from_slice(&part.amount.to_le_bytes());
            out[at + 4] = part.mount_id;
        }
        parts.len() * 5
    }
}

/// The reusable encode arenas. `msg` holds one message being built, `staged`
/// holds the messages of one packet back to back, `spans` records where each
/// staged message starts and ends (the `FedPacket.Pack` input), and `frame` is
/// the packed packet the caller offers.
#[derive(Debug, Default)]
pub struct Scratch {
    pub msg: Vec<u8>,
    pub staged: Vec<u8>,
    pub spans: Vec<(usize, usize)>,
    pub frame: Vec<u8>,
}

impl Scratch {
    pub fn new() -> Self {
        Self::default()
    }

    /// Start a fresh packet: no staged messages.
    pub fn begin_packet(&mut self) {
        self.staged.clear();
        self.spans.clear();
    }

    /// A zeroed `len`-byte message buffer, reusing the arena's capacity.
    pub fn message(&mut self, len: usize) -> &mut [u8] {
        self.msg.clear();
        self.msg.resize(len, 0);
        &mut self.msg[..]
    }

    /// Append the `len` bytes just written by [`Scratch::message`] to the
    /// current packet and record its span.
    pub fn stage(&mut self, len: usize) {
        let start = self.staged.len();
        self.staged.extend_from_slice(&self.msg[..len]);
        self.spans.push((start, start + len));
    }

    /// Pack the staged messages exactly as `FedPacket.Pack` does
    /// (`src/Allegiance.Server/Server.BroadcastSnapshot.cs:90-95`): the message
    /// bytes concatenated, then the CRC of that run appended.
    pub fn pack(&mut self) -> &[u8] {
        self.frame.clear();
        self.frame.extend_from_slice(&self.staged);
        let sum = crc(&self.frame);
        self.frame.extend_from_slice(&sum.to_le_bytes());
        &self.frame[..]
    }

    /// Byte width of a packed packet with messages of these lengths.
    pub fn packed_len(&self) -> usize {
        self.staged.len() + CRC_WIDTH
    }
}

/// `EXPORT`/`OT_ship` (`ExportShip.cs:100-144`): `name` is the zero-padded
/// `char[25]` the C# writer produces, `parts` the pre-built `PartData` tail.
pub fn ship_export(
    out: &mut [u8],
    hull_id: i16,
    ship_id: i16,
    side_id: i16,
    pilot_type: u8,
    name: &[u8; 25],
    parts: &[u8],
) -> Result<usize, SchemaError> {
    ShipExport {
        hull_id,
        ship_id,
        side_id,
        pilot_type,
        name: *name,
        parts: Cow::Borrowed(parts),
    }
    .encode(out)
}

/// `EXPORT`/`OT_mine` (`ExportMine.FromMine`): the record is built by the
/// caller from the mine's live state (position/time/id/type/launcher/side/
/// fraction/createNow), exactly the fields the C# factory assigns.
pub fn mine_export(out: &mut [u8], record: MineRecord) -> Result<usize, SchemaError> {
    MineExport { payload: record }.encode(out)
}

/// `EXPORT`/`OT_probe` (`ExportProbe.FromProbe`).
pub fn probe_export(out: &mut [u8], record: ProbeRecord) -> Result<usize, SchemaError> {
    ProbeExport { payload: record }.encode(out)
}

/// `EXPORT`/`OT_asteroid` (`ExportAsteroid.FromAsteroid`).
pub fn asteroid_export(out: &mut [u8], record: AsteroidRecord) -> Result<usize, SchemaError> {
    AsteroidExport { payload: record }.encode(out)
}

/// `EXPORT`/`OT_warp` (`ExportWarp.FromWarp`).
pub fn warp_export(out: &mut [u8], record: WarpRecord) -> Result<usize, SchemaError> {
    WarpExport { payload: record }.encode(out)
}

/// `EXPORT`/`OT_buildingEffect` (`ExportBuildingEffect.FromBuildingEffect`).
pub fn building_effect_export(
    out: &mut [u8],
    record: BuildingEffectRecord,
) -> Result<usize, SchemaError> {
    BuildingEffectExport { payload: record }.encode(out)
}

/// `EXPORT`/`OT_station` with the C# `FromStation` orientation fallback.
pub fn station_export(out: &mut [u8], record: StationRecord) -> Result<usize, SchemaError> {
    StationExport {
        payload: station_payload(record),
    }
    .encode(out)
}

/// `ExportStation.FromStation` (`ExportStation.cs:62-107`): a degenerate
/// `CrossProduct(Forward, Up)` (exact zero, no epsilon) is replaced with the
/// native identity pair. Pure, allocation-free.
pub fn station_payload(record: StationRecord) -> StationRecord {
    let f = record.forward;
    let u = record.up;
    let cx = f[1] * u[2] - u[1] * f[2];
    let cy = f[2] * u[0] - u[2] * f[0];
    let cz = f[0] * u[1] - u[0] * f[1];
    if cx == 0.0 && cy == 0.0 && cz == 0.0 {
        StationRecord {
            forward: [0.0, 0.0, -1.0],
            up: [0.0, 1.0, 0.0],
            ..record
        }
    } else {
        record
    }
}

/// `OBJECT_SPOTTED(6)` (`ObjectSpotted.cs:37-84`): the native
/// `ShowObject`-side feedback carrying the side's last spotter
/// (`FedSrv/FedSrv.CPP:11055-11062`).
pub fn object_spotted(
    out: &mut [u8],
    ot_object: i16,
    oid_object: i16,
    ot_spotter: i16,
    oid_spotter: i16,
) -> Result<usize, SchemaError> {
    ObjectSpotted {
        body: ObjectSpottedBody {
            ot_object,
            oid_object,
            ot_spotter,
            oid_spotter,
        },
    }
    .encode(out)
}

/// The packed `SHIP_STATUS(90)` bitfield (`ShipStatus.cs:104-106`).
pub fn status_bitfield(state: u8, unknown: bool, detected: bool) -> u8 {
    (state & 0x3F) | if unknown { 0x40 } else { 0 } | if detected { 0x80 } else { 0 }
}

/// `SHIP_STATUS(90)` (`ShipStatus.cs:90-111`). `state_time` is 0 in every
/// server builder (the established port convention).
pub fn ship_status(
    out: &mut [u8],
    ship_id: i16,
    hull_id: i16,
    sector_id: i16,
    station_id: i16,
    parent_id: i16,
    bitfield: u8,
) -> Result<usize, SchemaError> {
    ShipStatus {
        ship_id,
        hull_id,
        sector_id,
        station_id,
        parent_id,
        bitfield,
        state_time: 0,
    }
    .encode(out)
}

/// `ASTEROID_DESTROYED(86)` with `explodeF=false` — the "gone" form
/// (`AsteroidDestroyed.cs:35-74`; `Server.Research.cs:45-46`).
pub fn asteroid_destroyed_gone(
    out: &mut [u8],
    cluster_id: i16,
    asteroid_id: i16,
) -> Result<usize, SchemaError> {
    AsteroidDestroyed {
        cluster_id,
        asteroid_id,
        explode_f: false,
    }
    .encode(out)
}

/// `TREASURE(28)` from a treasure's `ExportData` (`Treasure.cs:47-51`:
/// `time0` from the creation clock, `createNow=false`).
#[allow(clippy::too_many_arguments)]
pub fn treasure_spawn(
    out: &mut [u8],
    p0: [f32; 3],
    v0: [f32; 3],
    lifespan: f32,
    time0: u32,
    object_id: i16,
    treasure_id: i16,
    cluster_id: i16,
    amount: i16,
    treasure_code: u8,
) -> Result<usize, SchemaError> {
    TreasureSpawn {
        p0,
        v0,
        lifespan,
        time0,
        object_id,
        treasure_id,
        cluster_id,
        amount,
        treasure_code,
        create_now: false,
    }
    .encode(out)
}

/// The PLAYERINFO fixed fields the server fills (`Server.Broadcast.cs`
/// `BuildPlayerInfo`, the port of `SendPlayerInfo`, `FedSrv.CPP:2079-2105`).
#[derive(Clone, Copy, Debug)]
pub struct PlayerInfoFields {
    pub name: [u8; 25],
    /// Always 0 — the native client asserts `GetMoney()==0` in
    /// `AddPlayerToSide` (`clintlib.cpp:4109`).
    pub money: i32,
    pub is_side: i16,
    pub ship_id: i16,
    pub pilot_type: u8,
    /// `NA` for a human, the drone type's id for a drone.
    pub dtid_drone: i16,
    pub experience: f32,
    pub kills: i16,
    pub ejections: i16,
    pub deaths: i16,
    /// The single NA persist entry's rank (`FedSrv.CPP:952`; a drone's is 0).
    pub rank: i16,
}

/// `PLAYERINFO(10)` (`PlayerInfo.cs:234-287`): the fixed body plus ONE
/// `PersistPlayerScoreObject` (`civID = NA`), the list the port sends.
pub fn player_info(out: &mut [u8], fields: &PlayerInfoFields) -> Result<usize, SchemaError> {
    let persist = [0u8; 12];
    let mut entry = persist;
    entry[8..10].copy_from_slice(&fields.rank.to_le_bytes());
    entry[10..12].copy_from_slice(&(-1i16).to_le_bytes());
    PlayerInfo {
        body: PlayerInfoBody {
            character_name: fields.name,
            money: fields.money,
            flags: 0,
            n_kills: fields.kills,
            n_ejections: fields.ejections,
            n_deaths: fields.deaths,
            f_experience: fields.experience,
            i_side: fields.is_side,
            ship_id: fields.ship_id,
            rank_id: 0,
            dtid_drone: fields.dtid_drone,
            pilot_type: fields.pilot_type,
            abm_orders: 0,
            base_object_id: -1,
            persist_scores: Some(Cow::Borrowed(&entry)),
        },
    }
    .encode(out)
}

/// Byte widths of the fixed messages, for the sweeper's scratch sizing.
pub mod size {
    pub const SHIP_EXPORT: usize = super::ShipExport::FIXED_SIZE;
    pub const MINE_EXPORT: usize = super::MineExport::FIXED_SIZE;
    pub const PROBE_EXPORT: usize = super::ProbeExport::FIXED_SIZE;
    pub const ASTEROID_EXPORT: usize = super::AsteroidExport::FIXED_SIZE;
    pub const WARP_EXPORT: usize = super::WarpExport::FIXED_SIZE;
    pub const STATION_EXPORT: usize = super::StationExport::FIXED_SIZE;
    pub const BUILDING_EFFECT: usize = super::BuildingEffectExport::FIXED_SIZE;
    pub const OBJECT_SPOTTED: usize = 12;
    pub const SHIP_STATUS: usize = 24;
    pub const ASTEROID_DESTROYED: usize = 10;
    pub const TREASURE: usize = 48;
    pub const PLAYER_INFO: usize = 80;
    pub const PART: usize = super::ShipExport::PART_SIZE;
}
