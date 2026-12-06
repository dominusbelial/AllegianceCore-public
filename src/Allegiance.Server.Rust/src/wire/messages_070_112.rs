//! Wire messages **70–112** (RS-H13), both directions, declared with
//! [`crate::schema!`] / [`crate::schema_record!`] and proven against the
//! independent C# oracle in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids70_112`).
//!
//! | id | message | codec | shape | C# | native |
//! | --- | --- | --- | --- | --- | --- |
//! | 70 | FIRE_MISSILE | [`FireMissile`] | 32 B + `MissileLaunchData`[40] array | `FireMissile.cs:71` | `Messages.h:547-557` |
//! | 75 | SIDE_TECH_CHANGE | [`SideTechChange`] | 56 B = side id + 50-byte `TechTreeBitMask` | `SideTechChange.cs:43` | `Messages.h:560-564` |
//! | 76 | SIDE_ATTRIBUTE_CHANGE | [`crate::wire::messages::SideAttributeChange`] | 108 B (declared by RS-H08) | `SideAttributeChange.cs:58` | `Messages.h:566-570` |
//! | 77 | EJECT | [`Eject`] | 48 B (three `Vector`s + cookie; **exact** length) | `Eject.cs:32` | `Messages.h:572-578` |
//! | 78 | SINGLE_SHIP_UPDATE | [`crate::wire::messages::SingleShipUpdate`] | 56 B (declared by RS-H09) | `SingleShipUpdate.cs:18` | `Messages.h:583-588` |
//! | 80 | SUICIDE | [`Suicide`] | 4 B (header only) | `Suicide.cs:17` | `Messages.h:590-591` |
//! | 82 | FIRE_EXPENDABLE (C) | [`FireExpendableRequest`] | 6 B (dispenser `EquipmentType`) | `FireExpendableRequest.cs:36` | `Messages.h:593-596` |
//! | 83 | MISSILE_DESTROYED | [`MissileDestroyed`] | 20 B (position + cluster/missile ids) | `MissileDestroyed.cs:25` | `Messages.h:597-601` |
//! | 84 | MINE_DESTROYED | [`MineDestroyed`] | 8 B (two shorts) | `MineDestroyed.cs:33` | `Messages.h:603-606` |
//! | 85 | PROBE_DESTROYED | [`ProbeDestroyed`] | 8 B (two shorts) | `ProbeDestroyed.cs:33` | `Messages.h:608-611` |
//! | 86 | ASTEROID_DESTROYED | [`AsteroidDestroyed`] | 10 B (two shorts + bool + pad) | `AsteroidDestroyed.cs:35` | `Messages.h:613-617` |
//! | 87 | FIRE_EXPENDABLE (S) | [`FireExpendable`] | 8 B (launcher + equipment) | `FireExpendable.cs:31` | `Messages.h:619-623` |
//! | 89 | TREASURE_SETS | [`TreasureSets`] | 10 B + `cTreasureSets` + 32-byte records | `TreasureSets.cs:107` | `Messages.h:624-628` |
//! | 90 | SHIP_STATUS | [`ShipStatus`] | 24 B (16-byte native `ShipStatus`) | `ShipStatus.cs:68` | `Messages.h:630-633` |
//! | 92 | PROBES_UPDATE | [`ProbesUpdate`] | 8 B + packed 3-byte `ProbeState` records | `ProbesUpdate.cs:120` | `Messages.h:635-646` |
//! | 93 | ORDER_CHANGE | [`OrderChange`] | 12 B (three shorts + two signed bytes) | `OrderChange.cs:58` | `Messages.h:648-654` |
//! | 94 | LEAVE_SHIP | [`LeaveShip`] | 6 B (child ship id) | `LeaveShip.cs:24` | `Messages.h:656-658` |
//! | 95 | JOINED_MISSION | [`JoinedMission`] | 20 B (ship/time/cookies; **exact** length) | `JoinedMission.cs:57` | `Messages.h:660-665` |
//! | 96 | LOADOUT_CHANGE | [`LoadoutChange`] | 14 B + `ShipLoadout` + `PassengerData[]` | `LoadoutChange.cs:67` | `Messages.h:667-671` |
//! | 99 | ACTIVE_TURRET_UPDATE | [`ActiveTurretUpdate`] | 24 B (time + 16-byte `ClientActiveTurretUpdate`) | `ActiveTurretUpdate.cs:55` | `Messages.h:673-676` |
//! | 100 | INACTIVE_TURRET_UPDATE | [`InactiveTurretUpdate`] | 4 B (header only) | `InactiveTurretUpdate.cs:19` | `Messages.h:678-679` |
//! | 102 | TELEPORT_ACK | [`TeleportAck`] | 7 B (station id + bool) | `TeleportAck.cs:32` | `Messages.h:681-684` |
//! | 103 | BOARD_SHIP | [`BoardShip`] | 6 B (parent ship id) | `BoardShip.cs:29` | `Messages.h:686-688` |
//! | 104 | VIEW_CLUSTER | [`ViewClusterRequest`] | 10 B (cluster + target pair) | `ViewClusterRequest.cs:34` | `Messages.h:690-694` |
//! | 105 | KILL_SHIP | [`KillShip`] | 14 B (victim/killer quartet + two bools) | `KillShip.cs:24` | `Messages.h:696-703` |
//! | 106 | SET_WINGID | [`SetWingId`] | 10 B (ship + wing + commanded flag) | `SetWingId.cs:54` | `Messages.h:705-708` |
//! | 107 | ICQ_CHAT_ACK | [`IcqChatAck`] | 12 B + raw `Message` slot, **inactive** (no C# codec) | — (no codec) | `Messages.h:711-714` |
//! | 108 | CHATBUOY | [`ChatBuoy`] | 44 B (`ChatData` + `DataBuoyIGC`) + `CB_ZTS` message | `ChatBuoy.cs:51` | `Messages.h:716-722` |
//! | 109 | CREATE_CHAFF | [`CreateChaff`] | 36 B (two `Vector`s + time + type id) | `CreateChaff.cs:37` | `Messages.h:724-729` |
//! | 110 | MISSILE_SPOOFED | [`MissileSpoofed`] | 6 B (missile id) | `MissileSpoofed.cs:26` | `Messages.h:731-733` |
//! | 111 | END_SPOOFING | [`EndSpoofing`] | 4 B (header only) | `EndSpoofing.cs:31` | `Messages.h:735-736` |
//! | 112 | AUTODONATE | [`AutoDonate`] | 12 B (ship id, pad, money) | `AutoDonate.cs:44` | `Messages.h:738-741` |
//!
//! Ids 71–74, 79, 81, 88, 91, 97, 98 and 101 do not exist in the native table
//! (`FedMessageDumper.cs:14-56`, `Messages.h`) — they are not FedMessage ids and
//! carry no row in `wire.csv`.
//!
//! Fixed/variable armament (70, 82, 87, 89, 96, 109), the warning/position/
//! control records (83, 90, 92, 93, 99, 104, 105) and the unused 107 are all
//! declared here. [`FireMissile`] and [`LoadoutChange`] are the two shapes the
//! plain engine cannot express (a strided record array with the C# `ib`/`cb`
//! refusal texts, and two ordered var items with per-item stride checks), so
//! their envelopes are hand-written around the declarations, reusing
//! [`super::schema`]'s checked helpers exactly as RS-H12's `STATIONS_UPDATE`
//! yoke does. [`TreasureSets`] (a count field beside its array), [`ProbesUpdate`]
//! (a packed 3-byte stride) and [`ChatBuoy`] (a `CB_ZTS` tail that keeps an
//! absent item absent) carry hand-written checks for the same reason.
//!
//! Every fixed region is declared byte-explicitly (alignment padding included),
//! so [`crate::wire::schema::layout_covers`] proves it accounts for every byte
//! exactly once; every decode is allocation-free and every encode writes into
//! the caller's buffer (proved by `wire_alloc_70_112`).

use crate::schema;
use crate::schema_record;
use crate::wire::messages_001_035::{CatalogEntry, Direction};
use crate::wire::schema::{FieldDesc, SchemaError};

/// `wire.csv`'s `owning_rs_h = RS-H13` rows for ids 70–112, in id order.
pub const CATALOG: &[CatalogEntry] = &[
    CatalogEntry {
        id: 70,
        name: "FIRE_MISSILE",
        direction: Direction::Both,
        inactive: false,
        fixed_size: FireMissile::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/FireMissile.cs",
        native: "src/Inc/Messages.h:547-557",
    },
    CatalogEntry {
        id: 75,
        name: "SIDE_TECH_CHANGE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: SideTechChange::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SideTechChange.cs",
        native: "src/Inc/Messages.h:560-564",
    },
    CatalogEntry {
        id: 76,
        name: "SIDE_ATTRIBUTE_CHANGE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: crate::wire::messages::SideAttributeChange::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SideAttributeChange.cs",
        native: "src/Inc/Messages.h:566-570",
    },
    CatalogEntry {
        id: 77,
        name: "EJECT",
        direction: Direction::Server,
        inactive: false,
        fixed_size: Eject::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Eject.cs",
        native: "src/Inc/Messages.h:572-578",
    },
    CatalogEntry {
        id: 78,
        name: "SINGLE_SHIP_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: crate::wire::messages::SingleShipUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SingleShipUpdate.cs",
        native: "src/Inc/Messages.h:583-588",
    },
    CatalogEntry {
        id: 80,
        name: "SUICIDE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: Suicide::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Suicide.cs",
        native: "src/Inc/Messages.h:590-591",
    },
    CatalogEntry {
        id: 82,
        name: "FIRE_EXPENDABLE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: FireExpendableRequest::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/FireExpendableRequest.cs",
        native: "src/Inc/Messages.h:593-596",
    },
    CatalogEntry {
        id: 83,
        name: "MISSILE_DESTROYED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: MissileDestroyed::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/MissileDestroyed.cs",
        native: "src/Inc/Messages.h:597-601",
    },
    CatalogEntry {
        id: 84,
        name: "MINE_DESTROYED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: MineDestroyed::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/MineDestroyed.cs",
        native: "src/Inc/Messages.h:603-606",
    },
    CatalogEntry {
        id: 85,
        name: "PROBE_DESTROYED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ProbeDestroyed::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ProbeDestroyed.cs",
        native: "src/Inc/Messages.h:608-611",
    },
    CatalogEntry {
        id: 86,
        name: "ASTEROID_DESTROYED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: AsteroidDestroyed::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/AsteroidDestroyed.cs",
        native: "src/Inc/Messages.h:613-617",
    },
    CatalogEntry {
        id: 87,
        name: "FIRE_EXPENDABLE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: FireExpendable::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/FireExpendable.cs",
        native: "src/Inc/Messages.h:619-623",
    },
    CatalogEntry {
        id: 89,
        name: "TREASURE_SETS",
        direction: Direction::Server,
        inactive: false,
        fixed_size: TreasureSets::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/TreasureSets.cs",
        native: "src/Inc/Messages.h:624-628",
    },
    CatalogEntry {
        id: 90,
        name: "SHIP_STATUS",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ShipStatus::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ShipStatus.cs",
        native: "src/Inc/Messages.h:630-633",
    },
    CatalogEntry {
        id: 92,
        name: "PROBES_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ProbesUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ProbesUpdate.cs",
        native: "src/Inc/Messages.h:635-646",
    },
    CatalogEntry {
        id: 93,
        name: "ORDER_CHANGE",
        direction: Direction::Both,
        inactive: false,
        fixed_size: OrderChange::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/OrderChange.cs",
        native: "src/Inc/Messages.h:648-654",
    },
    CatalogEntry {
        id: 94,
        name: "LEAVE_SHIP",
        direction: Direction::Server,
        inactive: false,
        fixed_size: LeaveShip::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/LeaveShip.cs",
        native: "src/Inc/Messages.h:656-658",
    },
    CatalogEntry {
        id: 95,
        name: "JOINED_MISSION",
        direction: Direction::Server,
        inactive: false,
        fixed_size: JoinedMission::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/JoinedMission.cs",
        native: "src/Inc/Messages.h:660-665",
    },
    CatalogEntry {
        id: 96,
        name: "LOADOUT_CHANGE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: LoadoutChange::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/LoadoutChange.cs",
        native: "src/Inc/Messages.h:667-671",
    },
    CatalogEntry {
        id: 99,
        name: "ACTIVE_TURRET_UPDATE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: ActiveTurretUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ActiveTurretUpdate.cs",
        native: "src/Inc/Messages.h:673-676",
    },
    CatalogEntry {
        id: 100,
        name: "INACTIVE_TURRET_UPDATE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: InactiveTurretUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/InactiveTurretUpdate.cs",
        native: "src/Inc/Messages.h:678-679",
    },
    CatalogEntry {
        id: 102,
        name: "TELEPORT_ACK",
        direction: Direction::Server,
        inactive: false,
        fixed_size: TeleportAck::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/TeleportAck.cs",
        native: "src/Inc/Messages.h:681-684",
    },
    CatalogEntry {
        id: 103,
        name: "BOARD_SHIP",
        direction: Direction::Client,
        inactive: false,
        fixed_size: BoardShip::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/BoardShip.cs",
        native: "src/Inc/Messages.h:686-688",
    },
    CatalogEntry {
        id: 104,
        name: "VIEW_CLUSTER",
        direction: Direction::Client,
        inactive: false,
        fixed_size: ViewClusterRequest::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ViewClusterRequest.cs",
        native: "src/Inc/Messages.h:690-694",
    },
    CatalogEntry {
        id: 105,
        name: "KILL_SHIP",
        direction: Direction::Server,
        inactive: false,
        fixed_size: KillShip::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/KillShip.cs",
        native: "src/Inc/Messages.h:696-703",
    },
    CatalogEntry {
        id: 106,
        name: "SET_WINGID",
        direction: Direction::Both,
        inactive: false,
        fixed_size: SetWingId::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SetWingId.cs",
        native: "src/Inc/Messages.h:705-708",
    },
    CatalogEntry {
        id: 107,
        name: "ICQ_CHAT_ACK",
        direction: Direction::Neither,
        inactive: true,
        fixed_size: IcqChatAck::FIXED_SIZE,
        csharp: "(no codec — historical declaration only)",
        native: "src/Inc/Messages.h:711-714",
    },
    CatalogEntry {
        id: 108,
        name: "CHATBUOY",
        direction: Direction::Both,
        inactive: false,
        fixed_size: ChatBuoy::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ChatBuoy.cs",
        native: "src/Inc/Messages.h:716-722",
    },
    CatalogEntry {
        id: 109,
        name: "CREATE_CHAFF",
        direction: Direction::Server,
        inactive: false,
        fixed_size: CreateChaff::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/CreateChaff.cs",
        native: "src/Inc/Messages.h:724-729",
    },
    CatalogEntry {
        id: 110,
        name: "MISSILE_SPOOFED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: MissileSpoofed::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/MissileSpoofed.cs",
        native: "src/Inc/Messages.h:731-733",
    },
    CatalogEntry {
        id: 111,
        name: "END_SPOOFING",
        direction: Direction::Server,
        inactive: false,
        fixed_size: EndSpoofing::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/EndSpoofing.cs",
        native: "src/Inc/Messages.h:735-736",
    },
    CatalogEntry {
        id: 112,
        name: "AUTODONATE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: AutoDonate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/AutoDonate.cs",
        native: "src/Inc/Messages.h:738-741",
    },
];

// ── 75 SIDE_TECH_CHANGE ───────────────────────────────────────────────────

schema! {
    /// `FM_S_SIDE_TECH_CHANGE` (75, `Messages.h:560-564`): `SideID` followed by
    /// the 50-byte `TechTreeBitMask` (`c_ttbMax = 400` bits,
    /// `zlib/mask.h:351`). C# `SideTechChange.cs:43-85`.
    pub message SideTechChange as "SIDE_TECH_CHANGE" {
        fmid = 75;
        size = 56;
        fields {
            i16 side_id @ 4,
            bytes(50) ttbm_developments @ 6,
        }
        pads {}
    }
}

// ── 77 EJECT ──────────────────────────────────────────────────────────────

schema! {
    /// `FM_S_EJECT` (77, `Messages.h:572-578`): the ejecting ship, the
    /// lifepod's position/velocity/forward `Vector`s and the receiving
    /// client's cookie. Two pad bytes align the first `Vector` to 4 and three
    /// round the struct to 48. C# `Eject.cs:32-98` (the C# decoder requires
    /// the buffer to be *exactly* 48 bytes — the wrapper below reproduces
    /// that text).
    pub message EjectBody as "EJECT" {
        fmid = 77;
        size = 48;
        fields {
            i16 ship_id @ 4,
            f32x(3) position @ 8,
            f32x(3) velocity @ 20,
            f32x(3) forward @ 32,
            u8 cookie @ 44,
        }
        pads {
            2 @ 6,
            3 @ 45,
        }
    }
}

/// `FM_S_EJECT` (77). The C# decoder refuses a buffer that is not exactly 48
/// bytes ("EJECT needs exactly 48 bytes, got {n}") and compares `cbmsg`
/// against the fixed size ("cbmsg={x} != fixed 48"), so the envelope is
/// hand-written; the fields decode through [`EjectBody`].
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Eject {
    pub body: EjectBody,
}

impl Eject {
    pub const FMID: u16 = EjectBody::FMID;
    pub const NAME: &'static str = EjectBody::NAME;
    pub const FIXED_SIZE: usize = EjectBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = EjectBody::FIELDS;

    pub fn decode(buf: &[u8]) -> Result<Eject, SchemaError> {
        if buf.len() != Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "EJECT needs exactly {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        let header = crate::wire::frame::Header::read(buf).ok_or_else(|| {
            SchemaError::Argument("FedMessageHeader needs >= 4 bytes".to_string())
        })?;
        if header.fmid != Self::FMID {
            return Err(SchemaError::Argument(format!(
                "expected EJECT fmid={}, got {}",
                Self::FMID,
                header.fmid
            )));
        }
        if usize::from(header.cbmsg) != Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "cbmsg={} != fixed {}",
                header.cbmsg,
                Self::FIXED_SIZE
            )));
        }
        Ok(Eject {
            body: EjectBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 80 SUICIDE / 100 INACTIVE_TURRET_UPDATE / 111 END_SPOOFING ────────────

schema! {
    /// `FM_C_SUICIDE` (80, `Messages.h:590-591`): header only. C#
    /// `Suicide.cs:17-40`.
    pub message Suicide as "SUICIDE" {
        fmid = 80;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_C_INACTIVE_TURRET_UPDATE` (100, `Messages.h:678-679`): header only —
    /// the gunner announces it stopped controlling the turret. C#
    /// `InactiveTurretUpdate.cs:19-41`.
    pub message InactiveTurretUpdate as "INACTIVE_TURRET_UPDATE" {
        fmid = 100;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_S_END_SPOOFING` (111, `Messages.h:735-736`): the payload-free marker
    /// closing a chaff-deployment flow. C# `EndSpoofing.cs:31-54`.
    pub message EndSpoofing as "END_SPOOFING" {
        fmid = 111;
        size = 4;
        fields {}
        pads {}
    }
}

// ── 82/87 FIRE_EXPENDABLE (two distinct shapes, one native name) ──────────

schema! {
    /// `FM_C_FIRE_EXPENDABLE` (82, `Messages.h:593-596`): the `EquipmentType`
    /// of the mounted dispenser the client wants to fire. The C# length
    /// refusal carries the "(82)" marker while its `fmid`/`cbmsg` refusals
    /// name the message plainly, so the wrapper below reproduces both texts.
    /// C# `FireExpendableRequest.cs:36-70`.
    pub message FireExpendableRequestBody as "FIRE_EXPENDABLE" {
        fmid = 82;
        size = 6;
        fields {
            i16 et @ 4,
        }
        pads {}
    }
}

/// `FM_C_FIRE_EXPENDABLE` (82). The length refusal is
/// `FIRE_EXPENDABLE(82) needs >= 6 bytes, got {n}`; the envelope refusals name
/// the message plainly (`FireExpendableRequest.cs:60-63`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct FireExpendableRequest {
    pub body: FireExpendableRequestBody,
}

impl FireExpendableRequest {
    pub const FMID: u16 = FireExpendableRequestBody::FMID;
    pub const NAME: &'static str = FireExpendableRequestBody::NAME;
    pub const FIXED_SIZE: usize = FireExpendableRequestBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = FireExpendableRequestBody::FIELDS;

    pub fn et(&self) -> i16 {
        self.body.et
    }

    pub fn decode(buf: &[u8]) -> Result<FireExpendableRequest, SchemaError> {
        if buf.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "FIRE_EXPENDABLE(82) needs >= {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        Ok(FireExpendableRequest {
            body: FireExpendableRequestBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

schema! {
    /// `FM_S_FIRE_EXPENDABLE` (87, `Messages.h:619-623`): the firing ship and
    /// the dispenser type, two back-to-back shorts. The C# length refusal
    /// carries the "(87)" marker while its envelope refusals name the message
    /// plainly. C# `FireExpendable.cs:31-68`.
    pub message FireExpendableBody as "FIRE_EXPENDABLE" {
        fmid = 87;
        size = 8;
        fields {
            i16 launcher_id @ 4,
            i16 equipment_type @ 6,
        }
        pads {}
    }
}

/// `FM_S_FIRE_EXPENDABLE` (87). The length refusal is
/// `FIRE_EXPENDABLE(87) needs >= 8 bytes, got {n}` (`FireExpendable.cs:57-60`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct FireExpendable {
    pub body: FireExpendableBody,
}

impl FireExpendable {
    pub const FMID: u16 = FireExpendableBody::FMID;
    pub const NAME: &'static str = FireExpendableBody::NAME;
    pub const FIXED_SIZE: usize = FireExpendableBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = FireExpendableBody::FIELDS;

    pub fn launcher_id(&self) -> i16 {
        self.body.launcher_id
    }

    pub fn equipment_type(&self) -> i16 {
        self.body.equipment_type
    }

    pub fn decode(buf: &[u8]) -> Result<FireExpendable, SchemaError> {
        if buf.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "FIRE_EXPENDABLE(87) needs >= {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        Ok(FireExpendable {
            body: FireExpendableBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 83/84/85/86 destroy notices ───────────────────────────────────────────

schema! {
    /// `FM_S_MISSILE_DESTROYED` (83, `Messages.h:597-601`): the 12-byte
    /// position `Vector`, the sector and the missile id. C#
    /// `MissileDestroyed.cs:25-76`.
    pub message MissileDestroyed as "MISSILE_DESTROYED" {
        fmid = 83;
        size = 20;
        fields {
            f32x(3) position @ 4,
            i16 cluster_id @ 16,
            i16 missile_id @ 18,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_MINE_DESTROYED` (84, `Messages.h:603-606`): sector + mine id.
    /// C# `MineDestroyed.cs:33-68`.
    pub message MineDestroyed as "MINE_DESTROYED" {
        fmid = 84;
        size = 8;
        fields {
            i16 cluster_id @ 4,
            i16 mine_id @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_PROBE_DESTROYED` (85, `Messages.h:608-611`): sector + probe id.
    /// C# `ProbeDestroyed.cs:33-68`.
    pub message ProbeDestroyed as "PROBE_DESTROYED" {
        fmid = 85;
        size = 8;
        fields {
            i16 cluster_id @ 4,
            i16 probe_id @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_ASTEROID_DESTROYED` (86, `Messages.h:613-617`): sector + asteroid
    /// id + the `explodeF` flag and one align-2 tail byte. C#
    /// `AsteroidDestroyed.cs:35-74`.
    pub message AsteroidDestroyed as "ASTEROID_DESTROYED" {
        fmid = 86;
        size = 10;
        fields {
            i16 cluster_id @ 4,
            i16 asteroid_id @ 6,
            bool explode_f @ 8,
        }
        pads {
            1 @ 9,
        }
    }
}

// ── 90 SHIP_STATUS ────────────────────────────────────────────────────────

schema! {
    /// `FM_S_SHIP_STATUS` (90, `Messages.h:630-633`): the ship id, two pad
    /// bytes, the 16-byte native `ShipStatus` (`igc.h:4399-4509` under MSVC
    /// default packing): hull/sector/station/parent ids, the one-byte packed
    /// bitfield (`ShipState:6`, `unknown:1`, `detected:1`), three pad bytes
    /// and the DWORD state time. C# `ShipStatus.cs:68-145`.
    pub message ShipStatus as "SHIP_STATUS" {
        fmid = 90;
        size = 24;
        fields {
            i16 ship_id @ 4,
            i16 hull_id @ 8,
            i16 sector_id @ 10,
            i16 station_id @ 12,
            i16 parent_id @ 14,
            u8 bitfield @ 16,
            u32 state_time @ 20,
        }
        pads {
            2 @ 6,
            3 @ 17,
        }
    }
}

impl ShipStatus {
    /// `ShipState` mask (`igc.h:4389-4397`).
    pub const STATE_MASK: u8 = 0x3F;
    /// The `unknown:1` bit.
    pub const UNKNOWN_BIT: u8 = 0x40;
    /// The `detected:1` bit.
    pub const DETECTED_BIT: u8 = 0x80;

    /// The ordered `ShipState` value (bits 0-5).
    pub fn state(&self) -> u8 {
        self.bitfield & Self::STATE_MASK
    }

    /// The `m_unknown` bit (bit 6).
    pub fn unknown(&self) -> bool {
        self.bitfield & Self::UNKNOWN_BIT != 0
    }

    /// The `m_detected` bit (bit 7).
    pub fn detected(&self) -> bool {
        self.bitfield & Self::DETECTED_BIT != 0
    }
}

// ── 93 ORDER_CHANGE ───────────────────────────────────────────────────────

schema! {
    /// `FM_CS_ORDER_CHANGE` (93, `Messages.h:648-654`): `ShipID`,
    /// `ObjectID`, `ObjectType` (all shorts) then the one-byte `CommandID`
    /// action and the one-byte `Command` slot selector (`igc.h:842,897`).
    /// C# `OrderChange.cs:58-287`.
    pub message OrderChange as "ORDER_CHANGE" {
        fmid = 93;
        size = 12;
        fields {
            i16 ship_id @ 4,
            i16 object_id @ 6,
            i16 object_type @ 8,
            i8 command_id @ 10,
            i8 command @ 11,
        }
        pads {}
    }
}

// ── 94/103/110/102 single-id and station notices ──────────────────────────

schema! {
    /// `FM_S_LEAVE_SHIP` (94, `Messages.h:656-658`): the child ship that
    /// detached. C# `LeaveShip.cs:24-54`.
    pub message LeaveShip as "LEAVE_SHIP" {
        fmid = 94;
        size = 6;
        fields {
            i16 sid_child @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_C_BOARD_SHIP` (103, `Messages.h:686-688`): the parent ship to board
    /// (`NA` = leave). C# `BoardShip.cs:29-59`.
    pub message BoardShip as "BOARD_SHIP" {
        fmid = 103;
        size = 6;
        fields {
            i16 sid_parent @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_MISSILE_SPOOFED` (110, `Messages.h:731-733`): the missile whose
    /// lock was spoofed — 6 bytes, no tail pad. C# `MissileSpoofed.cs:26-59`.
    pub message MissileSpoofed as "MISSILE_SPOOFED" {
        fmid = 110;
        size = 6;
        fields {
            i16 missile_id @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_TELEPORT_ACK` (102, `Messages.h:681-684`): the target station
    /// (`NA` = rejected) and the force-Lifepod flag — 7 bytes, no tail pad.
    /// C# `TeleportAck.cs:32-72`.
    pub message TeleportAck as "TELEPORT_ACK" {
        fmid = 102;
        size = 7;
        fields {
            i16 station_id @ 4,
            bool b_new_hull @ 6,
        }
        pads {}
    }
}

// ── 104 VIEW_CLUSTER / 105 KILL_SHIP / 106 SET_WINGID ─────────────────────

schema! {
    /// `FM_C_VIEW_CLUSTER` (104, `Messages.h:690-694`): the cluster to preview
    /// and the optional `ObjectType`/`ObjectID` centre. C#
    /// `ViewClusterRequest.cs:34-76`.
    pub message ViewClusterRequest as "VIEW_CLUSTER_REQUEST" {
        fmid = 104;
        size = 10;
        fields {
            i16 cluster_id @ 4,
            i16 ot_target @ 6,
            i16 oid_target @ 8,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_KILL_SHIP` (105, `Messages.h:696-703`): victim, the
    /// `ObjectType`/`ObjectID` credit pair, the killer's side and the two
    /// credit flags — 14 bytes, no tail pad. C# `KillShip.cs:24-87`.
    pub message KillShip as "KILL_SHIP" {
        fmid = 105;
        size = 14;
        fields {
            i16 ship_id @ 4,
            i16 type_credit @ 6,
            i16 id_credit @ 8,
            i16 side_id_killer @ 10,
            bool b_kill_credit @ 12,
            bool b_death_credit @ 13,
        }
        pads {}
    }
}

schema! {
    /// `FM_CS_SET_WINGID` (106, `Messages.h:705-708`): the tagged ship, the
    /// wing id (`WingID = ObjectID = short`, `igc.h:504`) and the
    /// leader-issued flag with one align-2 tail byte. C# `SetWingId.cs:54-105`.
    pub message SetWingId as "SET_WINGID" {
        fmid = 106;
        size = 10;
        fields {
            i16 ship_id @ 4,
            i16 wing_id @ 6,
            bool b_commanded @ 8,
        }
        pads {
            1 @ 9,
        }
    }
}

// ── 109 CREATE_CHAFF / 112 AUTODONATE ─────────────────────────────────────

schema! {
    /// `FM_S_CREATE_CHAFF` (109, `Messages.h:724-729`): spawn position +
    /// coasting velocity (two `Vector`s), the birth time and the chaff type
    /// id, with two align-4 tail bytes. C# `CreateChaff.cs:37-100`.
    pub message CreateChaff as "CREATE_CHAFF" {
        fmid = 109;
        size = 36;
        fields {
            f32x(3) p0 @ 4,
            f32x(3) v0 @ 16,
            u32 time0 @ 28,
            i16 etid @ 32,
        }
        pads {
            2 @ 34,
        }
    }
}

schema! {
    /// `FM_C_AUTODONATE` (112, `Messages.h:738-741`): the recipient ship and
    /// the `Money` amount, with two pad bytes aligning the money to 4. The C#
    /// length refusal carries the "(C)" marker; the `fmid` refusal also carries
    /// it but the `cbmsg` refusal does not, so the length check is hand-written
    /// in the wrapper. C# `AutoDonate.cs:44-84`.
    pub message AutoDonateBody as "AUTODONATE(C)" {
        fmid = 112;
        size = 12;
        fields {
            i16 sid_donate_to @ 4,
            i32 amount @ 8,
        }
        pads {
            2 @ 6,
        }
    }
}

/// `FM_C_AUTODONATE` (112). The length refusal is
/// `AUTODONATE(C) needs >= 12 bytes, got {n}` (`AutoDonate.cs:70-72`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct AutoDonate {
    pub body: AutoDonateBody,
}

impl AutoDonate {
    pub const FMID: u16 = AutoDonateBody::FMID;
    pub const NAME: &'static str = AutoDonateBody::NAME;
    pub const FIXED_SIZE: usize = AutoDonateBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = AutoDonateBody::FIELDS;

    pub fn sid_donate_to(&self) -> i16 {
        self.body.sid_donate_to
    }

    pub fn amount(&self) -> i32 {
        self.body.amount
    }

    pub fn decode(buf: &[u8]) -> Result<AutoDonate, SchemaError> {
        if buf.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "AUTODONATE(C) needs >= {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        Ok(AutoDonate {
            body: AutoDonateBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 99 ACTIVE_TURRET_UPDATE ───────────────────────────────────────────────

schema! {
    /// `FM_C_ACTIVE_TURRET_UPDATE` (99, `Messages.h:673-676`): the outer
    /// `timeUpdate` and the 16-byte `ClientActiveTurretUpdate`
    /// (`igc.h:2470-2476`: time + four compact control axes + compact
    /// orientation). C# `ActiveTurretUpdate.cs:55-94`.
    pub message ActiveTurretUpdate as "ACTIVE_TURRET_UPDATE" {
        fmid = 99;
        size = 24;
        fields {
            u32 time_update @ 4,
            u32 atu_time @ 8,
            ctrl yaw @ 12,
            ctrl pitch @ 13,
            ctrl roll @ 14,
            ctrl throttle @ 15,
            orient orientation @ 16,
        }
        pads {}
    }
}

// ── 95 JOINED_MISSION ─────────────────────────────────────────────────────

schema! {
    /// `FM_S_JOINED_MISSION` (95, `Messages.h:660-665`): `ShipID`, the client
    /// clock delta `float`, the one-byte in-game cookie and the lobby
    /// `DWORD dwCookie`, with the MSVC default-packing pads (2 after the ship
    /// id, 3 after the cookie). C# `JoinedMission.cs:57-118` (the C# decoder
    /// requires *exactly* 20 bytes — the wrapper below reproduces that text).
    pub message JoinedMissionBody as "JOINED_MISSION" {
        fmid = 95;
        size = 20;
        fields {
            i16 ship_id @ 4,
            f32 dtime @ 8,
            u8 cookie @ 12,
            u32 dw_cookie @ 16,
        }
        pads {
            2 @ 6,
            3 @ 13,
        }
    }
}

/// `FM_S_JOINED_MISSION` (95). The C# decoder refuses any buffer that is not
/// exactly 20 bytes and compares `cbmsg` against the fixed size.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct JoinedMission {
    pub body: JoinedMissionBody,
}

impl JoinedMission {
    pub const FMID: u16 = JoinedMissionBody::FMID;
    pub const NAME: &'static str = JoinedMissionBody::NAME;
    pub const FIXED_SIZE: usize = JoinedMissionBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = JoinedMissionBody::FIELDS;

    pub fn decode(buf: &[u8]) -> Result<JoinedMission, SchemaError> {
        if buf.len() != Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "JOINED_MISSION needs exactly {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        let header = crate::wire::frame::Header::read(buf).ok_or_else(|| {
            SchemaError::Argument("FedMessageHeader needs >= 4 bytes".to_string())
        })?;
        if header.fmid != Self::FMID {
            return Err(SchemaError::Argument(format!(
                "expected JOINED_MISSION fmid={}, got {}",
                Self::FMID,
                header.fmid
            )));
        }
        if usize::from(header.cbmsg) != Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "cbmsg={} != fixed {}",
                header.cbmsg,
                Self::FIXED_SIZE
            )));
        }
        Ok(JoinedMission {
            body: JoinedMissionBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 107 ICQ_CHAT_ACK (inactive: historical shape only) ────────────────────

schema! {
    /// `FM_S_ICQ_CHAT_ACK` (107, `Messages.h:711-714`): one `CB_ZTS` `Message`
    /// item and the `icqid`. **Inactive**: native only mirrors it inside the
    /// external ICQ character-link integration (`FedSrv/FedSrv.CPP:5255-5282`),
    /// which this port does not implement and which has no producer at the
    /// baseline; C# has no codec (`NotSupportedFedMsgs.cs:32-33`). The declared
    /// shape is the historical framing only (header + one raw var slot + int).
    pub message IcqChatAck as "ICQ_CHAT_ACK" {
        fmid = 107;
        size = 12;
        fields {
            i32 icq_id @ 8,
        }
        pads {}
        var {
            zts message @ 4,
        }
    }
}

// ── 70 FIRE_MISSILE ───────────────────────────────────────────────────────

schema_record! {
    /// Native `MissileLaunchData` (`Messages.h:539-544`, 40 bytes under MSVC
    /// default alignment): three `Vector`s and the missile id, then a 2-byte
    /// tail pad giving every array element its 4-aligned stride — the divisor
    /// both the native server (`FedSrv.CPP:5447`) and the client
    /// (`appmsg.cpp:1611`) use to count entries.
    pub record MissileLaunchData as "MissileLaunchData" {
        size = 40;
        fields {
            f32x(3) position @ 0,
            f32x(3) forward @ 12,
            f32x(3) velocity @ 24,
            i16 missile_id @ 36,
        }
        pads {
            2 @ 38,
        }
    }
}

schema! {
    /// `FM_CS_FIRE_MISSILE` (70, `Messages.h:547-557`): the launch metadata and
    /// the `missileLaunchData` var-item array. The var descriptor sits at 4–7
    /// (var items precede fixed fields, `messagecore.h:779-781`), the blob is
    /// appended at the padded struct size 32. C# `FireMissile.cs:71-178`.
    pub message FireMissileBody as "FIRE_MISSILE" {
        fmid = 70;
        size = 32;
        fields {
            f32 lock @ 8,
            u32 time_fired @ 12,
            i16 missile_type_id @ 16,
            i16 launcher_id @ 18,
            i16 cluster_id @ 20,
            i32 target_type @ 24,
            i16 target_id @ 28,
            bool b_dud @ 30,
        }
        pads {
            2 @ 22,
            1 @ 31,
        }
        var {
            blob entries @ 4,
        }
    }
}

/// `FM_CS_FIRE_MISSILE` (70). The C# decoder checks the blob's stride, then its
/// span, with texts that quote `ib`/`cb` (`FireMissile.cs:136-144`); the
/// envelope checks are the standard ones.
#[derive(Debug, Clone, PartialEq)]
pub struct FireMissile<'a> {
    pub body: FireMissileBody<'a>,
}

impl<'a> FireMissile<'a> {
    pub const FMID: u16 = FireMissileBody::FMID;
    pub const NAME: &'static str = FireMissileBody::NAME;
    pub const FIXED_SIZE: usize = FireMissileBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = FireMissileBody::FIELDS;
    /// Wire width of one `MissileLaunchData` entry.
    pub const ENTRY_SIZE: usize = MissileLaunchData::SIZE;

    /// The decoded entries, in launch order.
    pub fn entries(&self) -> impl Iterator<Item = MissileLaunchData> + '_ {
        self.body
            .entries
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(Self::ENTRY_SIZE)
            .map(MissileLaunchData::read)
    }

    /// Decode with the C# checks in C# order (`FireMissile.cs:130-144`).
    pub fn decode(buf: &'a [u8]) -> Result<FireMissile<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        if cb % Self::ENTRY_SIZE != 0 {
            return Err(SchemaError::Argument(format!(
                "missileLaunchData cb={cb} is not a whole multiple of MissileLaunchData({})",
                Self::ENTRY_SIZE
            )));
        }
        if cb > 0 && ib.checked_add(cb).is_none_or(|end| end > buf.len()) {
            return Err(SchemaError::Argument(format!(
                "FIRE_MISSILE entries [ib={ib}, cb={cb}] exceed buffer {}",
                buf.len()
            )));
        }
        Ok(FireMissile {
            body: FireMissileBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 89 TREASURE_SETS ──────────────────────────────────────────────────────

schema_record! {
    /// One `TreasureSet` wire record of `TREASURE_SETS` (32 bytes): the
    /// 25-byte NUL-padded name, the set id, the entry count and the
    /// `bZoneOnly` flag with a 2-byte tail pad. The per-entry chance blob is
    /// deliberately omitted (`Messages.h:624-628`: "ignore pargChance").
    /// C# `TreasureSets.cs:41-72`.
    pub record TreasureSetRecord as "TreasureSet" {
        size = 32;
        fields {
            bytes(25) name @ 0,
            i16 treasure_set_id @ 25,
            i16 count @ 27,
            bool b_zone_only @ 29,
        }
        pads {
            2 @ 30,
        }
    }
}

schema! {
    /// `FM_S_TREASURE_SETS` (89, `Messages.h:624-628`): one `treasureSet` var
    /// item plus the explicit `cTreasureSets` count. C# `TreasureSets.cs:107-178`.
    pub message TreasureSetsBody as "TREASURE_SETS" {
        fmid = 89;
        size = 10;
        fields {
            i16 c_treasure_sets @ 8,
        }
        pads {}
        var {
            blob sets @ 4,
        }
    }
}

/// `FM_S_TREASURE_SETS` (89). The C# decoder refuses an out-of-range span, a
/// count that runs past the blob and a non-zero count beside an absent item
/// (`TreasureSets.cs:159-175`).
#[derive(Debug, Clone, PartialEq)]
pub struct TreasureSets<'a> {
    pub body: TreasureSetsBody<'a>,
}

impl<'a> TreasureSets<'a> {
    pub const FMID: u16 = TreasureSetsBody::FMID;
    pub const NAME: &'static str = TreasureSetsBody::NAME;
    pub const FIXED_SIZE: usize = TreasureSetsBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = TreasureSetsBody::FIELDS;
    /// Wire width of one `TreasureSet` record.
    pub const ENTRY_SIZE: usize = TreasureSetRecord::SIZE;

    /// The decoded sets, in catalog order.
    pub fn sets(&self) -> impl Iterator<Item = TreasureSetRecord> + '_ {
        let count = self.body.c_treasure_sets.max(0) as usize;
        self.body
            .sets
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(Self::ENTRY_SIZE)
            .take(count)
            .map(TreasureSetRecord::read)
    }

    /// Decode with the C# checks in C# order (`TreasureSets.cs:156-175`).
    pub fn decode(buf: &'a [u8]) -> Result<TreasureSets<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        let count = i16::from_le_bytes([buf[8], buf[9]]);
        let present = cb != 0;
        if present && count > 0 {
            let end = ib.checked_add(cb).filter(|&end| end <= buf.len());
            let Some(end) = end else {
                return Err(SchemaError::Argument(format!(
                    "TREASURE_SETS blob [{ib},{}) out of range for length {}",
                    ib + cb,
                    buf.len()
                )));
            };
            let _ = end;
            let needed = count as usize * Self::ENTRY_SIZE;
            if needed > cb {
                return Err(SchemaError::Argument(format!(
                    "TREASURE_SETS declares {count} sets but blob is only {cb} bytes"
                )));
            }
        } else if count != 0 {
            return Err(SchemaError::Argument(format!(
                "TREASURE_SETS declares {count} sets but the treasureSet var-item is absent"
            )));
        }
        Ok(TreasureSets {
            body: TreasureSetsBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 92 PROBES_UPDATE ──────────────────────────────────────────────────────

schema_record! {
    /// Native `ProbeState` (`Messages.h:635-642`) under its explicit
    /// `#pragma pack(push, 1)` — the comment says "force the probe update
    /// structure to be packed to 3 bytes": id + div-240 health fraction, no
    /// alignment gap. C# `ProbesUpdate.cs:50-65`.
    pub record ProbeState as "ProbeState" {
        size = 3;
        fields {
            i16 probe_id @ 0,
            u8 bp_fraction @ 2,
        }
    }
}

schema! {
    /// `FM_S_PROBES_UPDATE` (92, `Messages.h:644-646`): one `rgProbeStates` var
    /// item; the count is the blob length over the 3-byte stride. C#
    /// `ProbesUpdate.cs:120-189`.
    pub message ProbesUpdateBody as "PROBES_UPDATE" {
        fmid = 92;
        size = 8;
        fields {}
        pads {}
        var {
            blob entries @ 4,
        }
    }
}

/// `FM_S_PROBES_UPDATE` (92). The C# decoder checks the span first, then the
/// packed stride (`ProbesUpdate.cs:179-186`).
#[derive(Debug, Clone, PartialEq)]
pub struct ProbesUpdate<'a> {
    pub body: ProbesUpdateBody<'a>,
}

impl<'a> ProbesUpdate<'a> {
    pub const FMID: u16 = ProbesUpdateBody::FMID;
    pub const NAME: &'static str = ProbesUpdateBody::NAME;
    pub const FIXED_SIZE: usize = ProbesUpdateBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = ProbesUpdateBody::FIELDS;
    /// Wire width of one packed `ProbeState`.
    pub const ENTRY_SIZE: usize = ProbeState::SIZE;

    /// The decoded probe states, in sender order.
    pub fn entries(&self) -> impl Iterator<Item = ProbeState> + '_ {
        self.body
            .entries
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(Self::ENTRY_SIZE)
            .map(ProbeState::read)
    }

    pub fn decode(buf: &'a [u8]) -> Result<ProbesUpdate<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        if cb != 0 {
            if ib.checked_add(cb).is_none_or(|end| end > buf.len()) {
                return Err(SchemaError::Argument(format!(
                    "PROBES_UPDATE blob [{ib},{}) out of range for length {}",
                    ib + cb,
                    buf.len()
                )));
            }
            if cb % Self::ENTRY_SIZE != 0 {
                return Err(SchemaError::Argument(format!(
                    "PROBES_UPDATE blob length {cb} is not a multiple of {}",
                    Self::ENTRY_SIZE
                )));
            }
        }
        Ok(ProbesUpdate {
            body: ProbesUpdateBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 96 LOADOUT_CHANGE ─────────────────────────────────────────────────────

schema_record! {
    /// Native `ExpandedPartData` (`igc.h:1687-1690`, 6 bytes inside the
    /// `#pragma pack(push,1)` block at `igc.h:1673-1691`): part id, amount,
    /// mount and the mounted fraction. C# `ExpandedPartData.cs:27-57`.
    pub record ExpandedPartData as "ExpandedPartData" {
        size = 6;
        fields {
            i16 part_id @ 0,
            i16 amount @ 2,
            u8 mount_id @ 4,
            u8 fraction_mounted @ 5,
        }
    }
}

schema_record! {
    /// Native `PassengerData` (`Messages.h:30-34`, 4 bytes under default MSVC
    /// alignment — outside every pack region): the child ship id and its turret
    /// mount, then one deterministic pad byte. C# `PassengerData.cs:34-61`.
    pub record PassengerData as "PassengerData" {
        size = 4;
        fields {
            i16 ship_id @ 0,
            u8 turret_id @ 2,
        }
        pads {
            1 @ 3,
        }
    }
}

schema! {
    /// `FM_S_LOADOUT_CHANGE` (96, `Messages.h:667-671`): the `loadout` blob
    /// (a 2-byte `ShipLoadout.hullID` then `ExpandedPartData[]`) and the
    /// `rgPassengers` blob (`PassengerData[]`), then `sidShip`. C#
    /// `LoadoutChange.cs:67-171`.
    pub message LoadoutChangeBody as "LOADOUT_CHANGE" {
        fmid = 96;
        size = 14;
        fields {
            i16 sid_ship @ 12,
        }
        pads {}
        var {
            blob loadout @ 4,
            blob passengers @ 8,
        }
    }
}

/// `FM_S_LOADOUT_CHANGE` (96). The C# decoder refuses a loadout blob that is
/// not a hull id plus a whole `ExpandedPartData` tail, and a passenger blob
/// that is not a whole `PassengerData` count (`LoadoutChange.cs:145-148`);
/// an out-of-range blob address reaches the `Span.Slice` range refusal.
#[derive(Debug, Clone, PartialEq)]
pub struct LoadoutChange<'a> {
    pub body: LoadoutChangeBody<'a>,
}

impl<'a> LoadoutChange<'a> {
    pub const FMID: u16 = LoadoutChangeBody::FMID;
    pub const NAME: &'static str = LoadoutChangeBody::NAME;
    pub const FIXED_SIZE: usize = LoadoutChangeBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = LoadoutChangeBody::FIELDS;
    /// Wire width of the `ShipLoadout.hullID` head of the loadout blob.
    pub const SHIP_LOADOUT_SIZE: usize = 2;
    /// Wire width of one `ExpandedPartData`.
    pub const PART_SIZE: usize = ExpandedPartData::SIZE;
    /// Wire width of one `PassengerData`.
    pub const PASSENGER_SIZE: usize = PassengerData::SIZE;

    /// `ShipLoadout.hullID` — the first two bytes of the loadout blob.
    pub fn hull_id(&self) -> i16 {
        let blob = self.body.loadout.as_deref().unwrap_or_default();
        if blob.len() < Self::SHIP_LOADOUT_SIZE {
            return 0;
        }
        i16::from_le_bytes([blob[0], blob[1]])
    }

    /// The mounted parts, in mount order.
    pub fn parts(&self) -> impl Iterator<Item = ExpandedPartData> + '_ {
        self.body
            .loadout
            .as_deref()
            .unwrap_or_default()
            .get(Self::SHIP_LOADOUT_SIZE..)
            .unwrap_or_default()
            .chunks_exact(Self::PART_SIZE)
            .map(ExpandedPartData::read)
    }

    /// The boarded children, in `ChildShips` order.
    pub fn passengers(&self) -> impl Iterator<Item = PassengerData> + '_ {
        self.body
            .passengers
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(Self::PASSENGER_SIZE)
            .map(PassengerData::read)
    }

    pub fn decode(buf: &'a [u8]) -> Result<LoadoutChange<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (_, loadout_cb) = var_slot(buf, 4)?;
        let (_, passenger_cb) = var_slot(buf, 8)?;
        if loadout_cb < Self::SHIP_LOADOUT_SIZE
            || (loadout_cb - Self::SHIP_LOADOUT_SIZE) % Self::PART_SIZE != 0
        {
            return Err(SchemaError::Argument(format!(
                "loadout cb={loadout_cb} is not a ShipLoadout({}) + whole ExpandedPartData({}) tail",
                Self::SHIP_LOADOUT_SIZE,
                Self::PART_SIZE
            )));
        }
        if passenger_cb % Self::PASSENGER_SIZE != 0 {
            return Err(SchemaError::Argument(format!(
                "rgPassengers cb={passenger_cb} is not a whole number of PassengerData({})",
                Self::PASSENGER_SIZE
            )));
        }
        Ok(LoadoutChange {
            body: LoadoutChangeBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 108 CHATBUOY ──────────────────────────────────────────────────────────

schema! {
    /// `FM_CS_CHATBUOY` (108, `Messages.h:716-722`): one `CB_ZTS` `Message`
    /// item, the shared 16-byte `ChatData` block and the 20-byte
    /// `DataBuoyIGC` record. The `zts0` var kind keeps an absent item absent
    /// (`(44, 0)` — `ChatBuoy.cs:88`), unlike `SET_BRIEFING_TEXT`'s
    /// always-written `zts`. C# `ChatBuoy.cs:51-112`.
    pub message ChatBuoyBody as "CHATBUOY" {
        fmid = 108;
        size = 44;
        fields {
            bytes(16) cd @ 8,
            bytes(20) db @ 24,
        }
        pads {}
        var {
            zts0 message @ 4,
        }
    }
}

/// `FM_CS_CHATBUOY` (108), both directions (the server relays the original
/// bytes; this declaration serves the router's log and the replay proof).
#[derive(Debug, Clone, PartialEq)]
pub struct ChatBuoy<'a> {
    pub body: ChatBuoyBody<'a>,
}

impl<'a> ChatBuoy<'a> {
    pub const FMID: u16 = ChatBuoyBody::FMID;
    pub const NAME: &'static str = ChatBuoyBody::NAME;
    pub const FIXED_SIZE: usize = ChatBuoyBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = ChatBuoyBody::FIELDS;
    /// Wire width of the embedded `ChatData` block.
    pub const CHAT_DATA_SIZE: usize = 16;
    /// Wire width of the embedded `DataBuoyIGC` record.
    pub const BUOY_SIZE: usize = 20;

    /// The decoded chat text (payload without its trailing NUL), if present.
    pub fn message(&self) -> Option<&[u8]> {
        self.body.message.as_deref()
    }

    /// `MessageIsAbsent` — the `cb = 0` item (`ChatBuoy.cs:107`).
    pub fn message_absent(&self) -> bool {
        self.body.message.is_none()
    }

    /// `ChatData.sidSender`.
    pub fn sid_sender(&self) -> i16 {
        le_i16(&self.body.cd, 0)
    }

    /// `ChatData.chatTarget` (a 4-byte C++ enum).
    pub fn chat_target(&self) -> i32 {
        le_i32(&self.body.cd, 4)
    }

    /// `ChatData.oidRecipient`.
    pub fn oid_recipient(&self) -> i16 {
        le_i16(&self.body.cd, 8)
    }

    /// `ChatData.voiceOver` (`SoundID`).
    pub fn voice_over(&self) -> i16 {
        le_i16(&self.body.cd, 10)
    }

    /// `ChatData.commandID` (a signed `char`).
    pub fn command_id(&self) -> i8 {
        self.body.cd[12] as i8
    }

    /// `ChatData.bObjectModel`.
    pub fn b_object_model(&self) -> bool {
        self.body.cd[13] != 0
    }

    /// `DataBuoyIGC.position` raw float bits.
    pub fn buoy_position_bits(&self) -> [u32; 3] {
        [
            le_u32(&self.body.db, 0),
            le_u32(&self.body.db, 4),
            le_u32(&self.body.db, 8),
        ]
    }

    /// `DataBuoyIGC.clusterID`.
    pub fn buoy_cluster_id(&self) -> i16 {
        le_i16(&self.body.db, 12)
    }

    /// `DataBuoyIGC.type` (`BuoyType` char).
    pub fn buoy_type(&self) -> u8 {
        self.body.db[14]
    }

    /// `DataBuoyIGC.buoyID`.
    pub fn buoy_id(&self) -> i16 {
        le_i16(&self.body.db, 16)
    }

    /// `DataBuoyIGC.visible`.
    pub fn buoy_visible(&self) -> bool {
        self.body.db[18] != 0
    }

    pub fn decode(buf: &'a [u8]) -> Result<ChatBuoy<'a>, SchemaError> {
        Ok(ChatBuoy {
            body: ChatBuoyBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── shared little-endian read helpers ─────────────────────────────────────

fn le_i16(buf: &[u8], at: usize) -> i16 {
    i16::from_le_bytes([buf[at], buf[at + 1]])
}

fn le_u16(buf: &[u8], at: usize) -> u16 {
    u16::from_le_bytes([buf[at], buf[at + 1]])
}

fn le_i32(buf: &[u8], at: usize) -> i32 {
    i32::from_le_bytes([buf[at], buf[at + 1], buf[at + 2], buf[at + 3]])
}

fn le_u32(buf: &[u8], at: usize) -> u32 {
    u32::from_le_bytes([buf[at], buf[at + 1], buf[at + 2], buf[at + 3]])
}

/// Read a decoded var item's `(ib, cb)` from its slot.
fn var_slot(buf: &[u8], slot: usize) -> Result<(usize, usize), SchemaError> {
    if slot + 4 > buf.len() {
        return Err(SchemaError::ArgumentOutOfRange);
    }
    Ok((
        usize::from(le_u16(buf, slot)),
        usize::from(le_u16(buf, slot + 2)),
    ))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wire::schema::layout_covers;

    #[test]
    fn every_declared_fixed_region_covers_itself_exactly_once() {
        for (id, size, fields) in [
            (70, FireMissile::FIXED_SIZE, FireMissile::FIELDS),
            (75, SideTechChange::FIXED_SIZE, SideTechChange::FIELDS),
            (
                76,
                crate::wire::messages::SideAttributeChange::FIXED_SIZE,
                crate::wire::messages::SideAttributeChange::FIELDS,
            ),
            (77, Eject::FIXED_SIZE, Eject::FIELDS),
            (
                78,
                crate::wire::messages::SingleShipUpdate::FIXED_SIZE,
                crate::wire::messages::SingleShipUpdate::FIELDS,
            ),
            (80, Suicide::FIXED_SIZE, Suicide::FIELDS),
            (
                82,
                FireExpendableRequest::FIXED_SIZE,
                FireExpendableRequest::FIELDS,
            ),
            (83, MissileDestroyed::FIXED_SIZE, MissileDestroyed::FIELDS),
            (84, MineDestroyed::FIXED_SIZE, MineDestroyed::FIELDS),
            (85, ProbeDestroyed::FIXED_SIZE, ProbeDestroyed::FIELDS),
            (86, AsteroidDestroyed::FIXED_SIZE, AsteroidDestroyed::FIELDS),
            (87, FireExpendable::FIXED_SIZE, FireExpendable::FIELDS),
            (89, TreasureSets::FIXED_SIZE, TreasureSets::FIELDS),
            (90, ShipStatus::FIXED_SIZE, ShipStatus::FIELDS),
            (92, ProbesUpdate::FIXED_SIZE, ProbesUpdate::FIELDS),
            (93, OrderChange::FIXED_SIZE, OrderChange::FIELDS),
            (94, LeaveShip::FIXED_SIZE, LeaveShip::FIELDS),
            (95, JoinedMission::FIXED_SIZE, JoinedMission::FIELDS),
            (96, LoadoutChange::FIXED_SIZE, LoadoutChange::FIELDS),
            (
                99,
                ActiveTurretUpdate::FIXED_SIZE,
                ActiveTurretUpdate::FIELDS,
            ),
            (
                100,
                InactiveTurretUpdate::FIXED_SIZE,
                InactiveTurretUpdate::FIELDS,
            ),
            (102, TeleportAck::FIXED_SIZE, TeleportAck::FIELDS),
            (103, BoardShip::FIXED_SIZE, BoardShip::FIELDS),
            (
                104,
                ViewClusterRequest::FIXED_SIZE,
                ViewClusterRequest::FIELDS,
            ),
            (105, KillShip::FIXED_SIZE, KillShip::FIELDS),
            (106, SetWingId::FIXED_SIZE, SetWingId::FIELDS),
            (107, IcqChatAck::FIXED_SIZE, IcqChatAck::FIELDS),
            (108, ChatBuoy::FIXED_SIZE, ChatBuoy::FIELDS),
            (109, CreateChaff::FIXED_SIZE, CreateChaff::FIELDS),
            (110, MissileSpoofed::FIXED_SIZE, MissileSpoofed::FIELDS),
            (111, EndSpoofing::FIXED_SIZE, EndSpoofing::FIELDS),
            (112, AutoDonate::FIXED_SIZE, AutoDonate::FIELDS),
        ] {
            layout_covers(size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        }
        assert_eq!(MissileLaunchData::SIZE, 40);
        assert_eq!(TreasureSetRecord::SIZE, 32);
        assert_eq!(ProbeState::SIZE, 3);
        assert_eq!(ExpandedPartData::SIZE, 6);
        assert_eq!(PassengerData::SIZE, 4);
    }

    #[test]
    fn catalog_covers_the_wire_csv_rows_for_ids_70_to_112() {
        let ids: Vec<u16> = CATALOG.iter().map(|entry| entry.id).collect();
        assert_eq!(
            ids,
            vec![
                70, 75, 76, 77, 78, 80, 82, 83, 84, 85, 86, 87, 89, 90, 92, 93, 94, 95, 96, 99,
                100, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112
            ]
        );
        assert_eq!(CATALOG.iter().filter(|entry| entry.inactive).count(), 1);
        assert!(
            CATALOG
                .iter()
                .find(|entry| entry.id == 107)
                .unwrap()
                .inactive
        );
    }
}
