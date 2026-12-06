//! Wire messages **1–35 except 26** (RS-H10), both directions, declared with
//! [`crate::schema!`] and proven against the independent C# oracle in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids1_35`).
//!
//! | id | message | codec | shape | C# | native |
//! | --- | --- | --- | --- | --- | --- |
//! | 1 | LOGONREQ | [`LogonRequest`] | 1128 B fixed (4 var items, STEAM fields) + optional `P883`/`P894` tails | `LogonRequest.cs:36-…` | `Messages.h:36-51` |
//! | 2 | LOGONACK | [`LogonAck`] | 20 B + `CB_ZTS` (nullable) | `LogonAck.cs:25` | `Messages.h:53-60` |
//! | 3 | LOGOFF | [`Logoff`] | header only (4 B) | `Logoff.cs:18` | `Messages.h:62` |
//! | 4 | BUY_LOADOUT | [`BuyLoadoutRequest`] | 9 B + `ShipLoadout`/`ExpandedPartData[]` blob | `BuyLoadoutRequest.cs:34` | `Messages.h:65-68` |
//! | 5 | BUY_LOADOUT_ACK | [`BuyLoadoutAck`] | 9 B + same blob, 2 packed bools | `BuyLoadoutAck.cs:52` | `Messages.h:70-74` |
//! | 6 | OBJECT_SPOTTED | [`ObjectSpotted`] | 12 B fixed (exactly) | `ObjectSpotted.cs:37` | `Messages.h:76-81` |
//! | 7 | SET_CLUSTER | [`SetCluster`] | 54 B = sector + 47 B ship record + cookie | `SetCluster.cs:30` | `Messages.h:83-87` |
//! | 8 | DEV_COMPLETED | [`DevCompleted`] | 6 B | `DevCompleted.cs:25` | `Messages.h:89-91` |
//! | 9 | SET_BRIEFING_TEXT | [`crate::wire::messages::SetBriefingText`] | RS-H08 proof (9 B + `CB_ZTS`) | `SetBriefingText.cs:48` | `Messages.h:93-96` |
//! | 10 | PLAYERINFO | [`PlayerInfo`] | 68 B + persist-score blob | `PlayerInfo.cs:107` | `Messages.h:98-121` |
//! | 11 | STATIC_MAP_INFO | [`StaticMapInfo`] | 8 B + 44 B map records | `StaticMapInfo.cs:12` | `Messages.h:123-130` |
//! | 12 | PROJECTILE_INSTANCE | [`ProjectileInstance`] | 54 B (+ optional 2 B launcher type) | `ProjectileInstance.cs:50` | `Messages.h:131-135` |
//! | 13 | RANK_INFO | [`RankInfo`] | 10 B + 36 B rank records | `RankInfo.cs:107` | `Messages.h:137-150` |
//! | 14 | SET_START_TIME | [`SetStartTime`] | 8 B | `SetStartTime.cs:28` | `Messages.h:153-155` |
//! | 15 | SET_TEAM_INFO | [`SetTeamInfo`] | 36 B (25 B name + tail pad) | `SetTeamInfo.cs:47` | `Messages.h:157-161` |
//! | 16 | PLAYER_RESCUED | [`PlayerRescued`] | 8 B | `PlayerRescued.cs:29` | `Messages.h:163-166` |
//! | 17 | BALLOT | [`Ballot`] | 24 B + `CB_ZTS` | `Ballot.cs:45` | `Messages.h:170-176` |
//! | 18 | CANCEL_BALLOT | [`CancelBallot`] | 6 B (codec-only at the baseline) | `CancelBallot.cs:27` | `Messages.h:179-182` |
//! | 19 | VOTE | [`Vote`] | 8 B (bool + tail pad) | `Vote.cs:21` | `Messages.h:185-188` |
//! | 20 | SHIP_DELETE | [`ShipDelete`] | 12 B (4-byte reason enum) | `ShipDelete.cs:40` | `Messages.h:188-199` |
//! | 21 | RANDOMIZE_TEAMS | [`RandomizeTeams`] | header only (4 B) | `RandomizeTeams.cs:25` | `Messages.h:201` |
//! | 23 | CHATMESSAGE | [`ChatMessage`] | 28 B + nullable `CB_ZTS` (`cb = 0`) | `ChatMessage.cs:40` | `Messages.h:216-223` |
//! | 24 | SHIP_UPDATE | [`ShipUpdate`] | 48 B = time + cookie + 39 B client ship record | `ShipUpdate.cs:28` | `Messages.h:225-231` |
//! | 27 | POSTER | [`Poster`] | 36 B, **inactive** (historical declaration only) | — (no codec) | `Messages.h:244-250` |
//! | 28 | TREASURE | [`TreasureSpawn`] | 48 B (embedded 44 B `DataTreasureIGC`) | `TreasureSpawn.cs:51` | `Messages.h:253-255` |
//! | 30 | DESTROY_TREASURE | [`DestroyTreasure`] | 8 B | `DestroyTreasure.cs:31` | `Messages.h:257-261` |
//! | 31 | NEW_SHIP_INSTANCE | [`NewShipInstance`] | 60 B = var item + 52 B `DataShipIGC`, **inactive** (legacy codec) | `NewShipInstance.cs:50` | `Messages.h:262-264` |
//! | 33 | DROP_PART | [`DropPart`] | 10 B (1 tail pad) | `DropPart.cs:48` | `Messages.h:266-270` |
//! | 34 | SWAP_PART | [`SwapPart`] | 10 B (two signed mounts) | `SwapPart.cs:54` | `Messages.h:273-278` |
//! | 35 | PING | [`crate::wire::messages::Ping`] | RS-H08 proof (16 B) | `Ping.cs:34` | `Messages.h:280-284` |
//!
//! ID 26 (EXPORT) is RS-H11 and is not declared here; ids 22, 25, 29 and 32 do
//! not exist in the native table (`FedMessageDumper.cs:34-56`, `Messages.h`).
//!
//! Every fixed region is declared explicitly (with its alignment padding), so
//! [`crate::wire::schema::layout_covers`] proves each declaration accounts for
//! every byte exactly once; the C# oracle records the literal bytes, the decode
//! values and the exact refusal class+message for each row.
//!
//! Shapes the plain `schema!` engine cannot express — a raw-blob variable item
//! that is *absent* as `(0, 0)` or `(FIXED_SIZE, 0)`, a nullable `CB_ZTS`, the
//! port's optional `P883`/`P894` logon tails and the optional 2-byte
//! `PROJECTILE_INSTANCE` launcher trailer — are hand-written here around a
//! `schema!`/`schema_record!` fixed body, reusing [`super::schema`]'s checked
//! helpers so the envelope refusals are the same code path.

use crate::schema;
use crate::schema_record;
use crate::wire::schema::{FieldDesc, SchemaError};
use std::borrow::Cow;

/// Declared direction of a message (`wire.csv`'s `declared_direction`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Direction {
    /// `C` — client → server.
    Client,
    /// `S` — server → client.
    Server,
    /// `CS` — both directions share the codec (native `CS` marker).
    Both,
    /// No production producer or consumer at the baseline (inactive rows).
    Neither,
}

impl Direction {
    /// The `wire.csv` spelling (`C`, `S`, `CS`, `neither`).
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Client => "C",
            Self::Server => "S",
            Self::Both => "CS",
            Self::Neither => "neither",
        }
    }
}

/// One accounting/catalog row for an id in 1–35 (except 26).
#[derive(Debug, Clone, Copy)]
pub struct CatalogEntry {
    pub id: u16,
    pub name: &'static str,
    pub direction: Direction,
    /// No production producer/consumer at the baseline (codec retained).
    pub inactive: bool,
    /// Fixed region width, bytes.
    pub fixed_size: usize,
    pub csharp: &'static str,
    pub native: &'static str,
}

/// `wire.csv`'s `owning_rs_h = RS-H10` rows for ids 1–35 except 26, in id order.
pub const CATALOG: &[CatalogEntry] = &[
    CatalogEntry {
        id: 1,
        name: "LOGONREQ",
        direction: Direction::Client,
        inactive: false,
        fixed_size: LogonRequest::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/LogonRequest.cs",
        native: "src/Inc/Messages.h:36-51",
    },
    CatalogEntry {
        id: 2,
        name: "LOGONACK",
        direction: Direction::Server,
        inactive: false,
        fixed_size: LogonAck::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/LogonAck.cs",
        native: "src/Inc/Messages.h:53-60",
    },
    CatalogEntry {
        id: 3,
        name: "LOGOFF",
        direction: Direction::Both,
        inactive: false,
        fixed_size: Logoff::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Logoff.cs",
        native: "src/Inc/Messages.h:62",
    },
    CatalogEntry {
        id: 4,
        name: "BUY_LOADOUT",
        direction: Direction::Client,
        inactive: false,
        fixed_size: BuyLoadoutRequest::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/BuyLoadoutRequest.cs",
        native: "src/Inc/Messages.h:65-68",
    },
    CatalogEntry {
        id: 5,
        name: "BUY_LOADOUT_ACK",
        direction: Direction::Server,
        inactive: false,
        fixed_size: BuyLoadoutAck::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/BuyLoadoutAck.cs",
        native: "src/Inc/Messages.h:70-74",
    },
    CatalogEntry {
        id: 6,
        name: "OBJECT_SPOTTED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ObjectSpotted::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ObjectSpotted.cs",
        native: "src/Inc/Messages.h:76-81",
    },
    CatalogEntry {
        id: 7,
        name: "SET_CLUSTER",
        direction: Direction::Server,
        inactive: false,
        fixed_size: SetCluster::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SetCluster.cs",
        native: "src/Inc/Messages.h:83-87",
    },
    CatalogEntry {
        id: 8,
        name: "DEV_COMPLETED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: DevCompleted::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/DevCompleted.cs",
        native: "src/Inc/Messages.h:89-91",
    },
    CatalogEntry {
        id: 9,
        name: "SET_BRIEFING_TEXT",
        direction: Direction::Server,
        inactive: false,
        fixed_size: crate::wire::messages::SetBriefingText::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SetBriefingText.cs",
        native: "src/Inc/Messages.h:93-96",
    },
    CatalogEntry {
        id: 10,
        name: "PLAYERINFO",
        direction: Direction::Server,
        inactive: false,
        fixed_size: PlayerInfo::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/PlayerInfo.cs",
        native: "src/Inc/Messages.h:98-121",
    },
    CatalogEntry {
        id: 11,
        name: "STATIC_MAP_INFO",
        direction: Direction::Server,
        inactive: false,
        fixed_size: StaticMapInfo::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/StaticMapInfo.cs",
        native: "src/Inc/Messages.h:123-130",
    },
    CatalogEntry {
        id: 12,
        name: "PROJECTILE_INSTANCE",
        direction: Direction::Both,
        inactive: false,
        fixed_size: ProjectileInstance::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ProjectileInstance.cs",
        native: "src/Inc/Messages.h:131-135",
    },
    CatalogEntry {
        id: 13,
        name: "RANK_INFO",
        direction: Direction::Server,
        inactive: false,
        fixed_size: RankInfo::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/RankInfo.cs",
        native: "src/Inc/Messages.h:137-150",
    },
    CatalogEntry {
        id: 14,
        name: "SET_START_TIME",
        direction: Direction::Server,
        inactive: false,
        fixed_size: SetStartTime::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SetStartTime.cs",
        native: "src/Inc/Messages.h:153-155",
    },
    CatalogEntry {
        id: 15,
        name: "SET_TEAM_INFO",
        direction: Direction::Both,
        inactive: false,
        fixed_size: SetTeamInfo::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SetTeamInfo.cs",
        native: "src/Inc/Messages.h:157-161",
    },
    CatalogEntry {
        id: 16,
        name: "PLAYER_RESCUED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: PlayerRescued::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/PlayerRescued.cs",
        native: "src/Inc/Messages.h:163-166",
    },
    CatalogEntry {
        id: 17,
        name: "BALLOT",
        direction: Direction::Server,
        inactive: false,
        fixed_size: Ballot::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Ballot.cs",
        native: "src/Inc/Messages.h:170-176",
    },
    CatalogEntry {
        id: 18,
        name: "CANCEL_BALLOT",
        direction: Direction::Server,
        inactive: true,
        fixed_size: CancelBallot::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/CancelBallot.cs",
        native: "src/Inc/Messages.h:179-182",
    },
    CatalogEntry {
        id: 19,
        name: "VOTE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: Vote::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Vote.cs",
        native: "src/Inc/Messages.h:185-188",
    },
    CatalogEntry {
        id: 20,
        name: "SHIP_DELETE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ShipDelete::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ShipDelete.cs",
        native: "src/Inc/Messages.h:188-199",
    },
    CatalogEntry {
        id: 21,
        name: "RANDOMIZE_TEAMS",
        direction: Direction::Client,
        inactive: false,
        fixed_size: RandomizeTeams::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/RandomizeTeams.cs",
        native: "src/Inc/Messages.h:201",
    },
    CatalogEntry {
        id: 23,
        name: "CHATMESSAGE",
        direction: Direction::Both,
        inactive: false,
        fixed_size: ChatMessage::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ChatMessage.cs",
        native: "src/Inc/Messages.h:216-223",
    },
    CatalogEntry {
        id: 24,
        name: "SHIP_UPDATE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: ShipUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ShipUpdate.cs",
        native: "src/Inc/Messages.h:225-231",
    },
    CatalogEntry {
        id: 27,
        name: "POSTER",
        direction: Direction::Server,
        inactive: true,
        fixed_size: Poster::FIXED_SIZE,
        csharp: "(no codec — historical declaration only)",
        native: "src/Inc/Messages.h:244-250",
    },
    CatalogEntry {
        id: 28,
        name: "TREASURE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: TreasureSpawn::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/TreasureSpawn.cs",
        native: "src/Inc/Messages.h:253-255",
    },
    CatalogEntry {
        id: 30,
        name: "DESTROY_TREASURE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: DestroyTreasure::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/DestroyTreasure.cs",
        native: "src/Inc/Messages.h:257-261",
    },
    CatalogEntry {
        id: 31,
        name: "NEW_SHIP_INSTANCE",
        direction: Direction::Both,
        inactive: true,
        fixed_size: NewShipInstance::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/NewShipInstance.cs",
        native: "src/Inc/Messages.h:262-264",
    },
    CatalogEntry {
        id: 33,
        name: "DROP_PART",
        direction: Direction::Both,
        inactive: false,
        fixed_size: DropPart::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/DropPart.cs",
        native: "src/Inc/Messages.h:266-270",
    },
    CatalogEntry {
        id: 34,
        name: "SWAP_PART",
        direction: Direction::Both,
        inactive: false,
        fixed_size: SwapPart::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SwapPart.cs",
        native: "src/Inc/Messages.h:273-278",
    },
    CatalogEntry {
        id: 35,
        name: "PING",
        direction: Direction::Both,
        inactive: false,
        fixed_size: crate::wire::messages::Ping::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Ping.cs",
        native: "src/Inc/Messages.h:280-284",
    },
];

// ── fixed-shape messages ──────────────────────────────────────────────────

schema! {
    /// `FM_CS_LOGOFF` (3, `Messages.h:62`): header only — `cbmsg = 4`.
    /// C# `Logoff.cs:18-43`.
    pub message Logoff as "LOGOFF" {
        fmid = 3;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_C_BUY_LOADOUT` (4, `Messages.h:65-68`): one raw `loadout` var item
    /// (`ShipLoadout` = 2 B hullID followed by 0..20 six-byte
    /// `ExpandedPartData`, `igc.h:1687-1690`) and the single fixed `fLaunch`
    /// bit. C# `BuyLoadoutRequest.cs:34-113`.
    pub message BuyLoadoutRequestBody as "BUY_LOADOUT" {
        fmid = 4;
        size = 9;
        fields {
            u8 flags @ 8,
        }
        pads {}
        var {
            blob loadout @ 4,
        }
    }
}

schema! {
    /// `FM_S_BUY_LOADOUT_ACK` (5, `Messages.h:70-74`): the same raw `loadout`
    /// blob plus two `bool:1` members packed into one flags byte
    /// (`fBoughtEverything` bit0, `fLaunch` bit1). C# `BuyLoadoutAck.cs:52-140`.
    pub message BuyLoadoutAckBody as "BUY_LOADOUT_ACK" {
        fmid = 5;
        size = 9;
        fields {
            u8 flags @ 8,
        }
        pads {}
        var {
            blob loadout @ 4,
        }
    }
}

schema! {
    /// `FM_S_DEV_COMPLETED` (8, `Messages.h:89-91`): one `DevelopmentID`
    /// (`typedef ObjectID`, `igc.h:486,477`). C# `DevCompleted.cs:25-57`.
    pub message DevCompleted as "DEV_COMPLETED" {
        fmid = 8;
        size = 6;
        fields {
            i16 dev_id @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_SET_CLUSTER` (7, `Messages.h:83-87`): `SectorID`, the embedded
    /// 47-byte `ServerSingleShipUpdate` (`igc.h:2444-2460`, packed — no
    /// alignment pad; P36) and the ship `Cookie`. C# `SetCluster.cs:30-69`.
    pub message SetCluster as "SET_CLUSTER" {
        fmid = 7;
        size = 54;
        fields {
            i16 sector_id @ 4,
            i16 ship_id @ 6,
            u16 state_m @ 8,
            ctrl yaw @ 10,
            ctrl pitch @ 11,
            ctrl roll @ 12,
            ctrl throttle @ 13,
            u32 time @ 14,
            f32x(3) position @ 18,
            orient orientation @ 30,
            vel velocity @ 38,
            turn yaw_rate @ 43,
            turn pitch_rate @ 44,
            turn roll_rate @ 45,
            fractions fractions @ 46,
            percent power @ 52,
            u8 cookie @ 53,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_SET_START_TIME` (14, `Messages.h:153-155`): one `Time`.
    /// C# `SetStartTime.cs:28-62`.
    pub message SetStartTime as "SET_START_TIME" {
        fmid = 14;
        size = 8;
        fields {
            u32 time_start @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_CS_SET_TEAM_INFO` (15, `Messages.h:157-161`): `SquadID` (int),
    /// `SideID` (short) and `SideName[c_cbName = 25]`, with one trailing
    /// alignment pad to 36 (`Utility.h:60,64`). C# `SetTeamInfo.cs:47-103`.
    pub message SetTeamInfo as "SET_TEAM_INFO" {
        fmid = 15;
        size = 36;
        fields {
            i32 squad_id @ 4,
            i16 side_id @ 8,
            bytes(25) side_name @ 10,
        }
        pads {
            1 @ 35,
        }
    }
}

schema! {
    /// `FM_S_PLAYER_RESCUED` (16, `Messages.h:163-166`): two `ShipID`s.
    /// C# `PlayerRescued.cs:29-70`.
    pub message PlayerRescued as "PLAYER_RESCUED" {
        fmid = 16;
        size = 8;
        fields {
            i16 ship_id_rescuer @ 4,
            i16 ship_id_rescuee @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_CANCEL_BALLOT` (18, `Messages.h:179-182`): one `BallotID`.
    /// Codec-only at the baseline (no production producer). C#
    /// `CancelBallot.cs:27-62`.
    pub message CancelBallot as "CANCEL_BALLOT" {
        fmid = 18;
        size = 6;
        fields {
            i16 ballot_id @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_C_VOTE` (19, `Messages.h:185-188`): `BallotID` + `bool bAgree` and
    /// one tail pad (struct align 2). C# `Vote.cs:21-61`.
    pub message Vote as "VOTE" {
        fmid = 19;
        size = 8;
        fields {
            i16 ballot_id @ 4,
            bool agree @ 6,
        }
        pads {
            1 @ 7,
        }
    }
}

schema! {
    /// `FM_S_SHIP_DELETE` (20, `Messages.h:188-199`): `ShipID` then a 4-byte
    /// `ShipDeleteReason` enum (2 pad bytes after the short). C#
    /// `ShipDelete.cs:40-127`.
    pub message ShipDelete as "SHIP_DELETE" {
        fmid = 20;
        size = 12;
        fields {
            i16 ship_id @ 4,
            i32 sdr @ 8,
        }
        pads {
            2 @ 6,
        }
    }
}

schema! {
    /// `FM_C_RANDOMIZE_TEAMS` (21, `Messages.h:201`): header only —
    /// `cbmsg = 4`. C# `RandomizeTeams.cs:25-50`.
    pub message RandomizeTeams as "RANDOMIZE_TEAMS" {
        fmid = 21;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_S_POSTER` (27, `Messages.h:244-250`): `textureName[c_cbFileName =
    /// 13]`, three floats and a `SectorID`, naturally aligned to 32 bytes.
    /// **Inactive**: the baseline has no producer or consumer and C# has no
    /// codec — this is the declared historical shape only.
    pub message Poster as "POSTER" {
        fmid = 27;
        size = 36;
        fields {
            bytes(13) texture_name @ 4,
            f32 latitude @ 20,
            f32 longitude @ 24,
            f32 radius @ 28,
            i16 sector_id @ 32,
        }
        pads {
            3 @ 17,
            2 @ 34,
        }
    }
}

schema! {
    /// `FM_S_TREASURE` (28, `Messages.h:253-255`): the whole 44-byte
    /// `DataTreasureIGC` (`igc.h:2517-2529`) in declaration order. C#
    /// `TreasureSpawn.cs:51-119`.
    pub message TreasureSpawn as "TREASURE" {
        fmid = 28;
        size = 48;
        fields {
            f32x(3) p0 @ 4,
            f32x(3) v0 @ 16,
            f32 lifespan @ 28,
            u32 time0 @ 32,
            i16 object_id @ 36,
            i16 treasure_id @ 38,
            i16 cluster_id @ 40,
            i16 amount @ 42,
            u8 treasure_code @ 44,
            bool create_now @ 45,
        }
        pads {
            2 @ 46,
        }
    }
}

schema! {
    /// `FM_S_DESTROY_TREASURE` (30, `Messages.h:257-261`): `TreasureID` and
    /// `SectorID`. C# `DestroyTreasure.cs:31-71`.
    pub message DestroyTreasure as "DESTROY_TREASURE" {
        fmid = 30;
        size = 8;
        fields {
            i16 treasure_id @ 4,
            i16 sector_id @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_CS_DROP_PART` (33, `Messages.h:266-270`): `ShipID`,
    /// `EquipmentType` (short) and `Mount` (char) with one align-2 tail pad.
    /// C# `DropPart.cs:48-94`.
    pub message DropPart as "DROP_PART" {
        fmid = 33;
        size = 10;
        fields {
            i16 ship_id @ 4,
            i16 et @ 6,
            u8 mount @ 8,
        }
        pads {
            1 @ 9,
        }
    }
}

schema! {
    /// `FM_CS_SWAP_PART` (34, `Messages.h:273-278`): `ShipID`,
    /// `EquipmentType` and two signed `Mount` chars (negative = cargo slot,
    /// `shipIGC.h:2567`). C# `SwapPart.cs:54-110`.
    pub message SwapPart as "SWAP_PART" {
        fmid = 34;
        size = 10;
        fields {
            i16 ship_id @ 4,
            i16 et_old @ 6,
            i8 mount_old @ 8,
            i8 mount_new @ 9,
        }
        pads {}
    }
}

// ── messages with a `CB_ZTS` tail ──────────────────────────────────────────

schema! {
    /// `FM_S_LOGONACK` (2, `Messages.h:53-60`): nullable `CB_ZTS`
    /// `CharName_OR_FailureReason`, `Time timeServer`, `ShipID`, two bools and
    /// the ship `Cookie` (`typedef BYTE`, `igc.h:516`). A null string is
    /// `(0, 0)` (`LogonAck.cs:47-53`). C# `LogonAck.cs:25-113`.
    pub message LogonAck as "LOGONACK" {
        fmid = 2;
        size = 20;
        fields {
            u32 time_server @ 8,
            i16 ship_id @ 12,
            bool f_validated @ 14,
            bool f_retry @ 15,
            u8 cookie @ 16,
        }
        pads {
            3 @ 17,
        }
        var {
            ztsn char_name_or_failure_reason @ 4,
        }
    }
}

schema! {
    /// `FM_S_BALLOT` (17, `Messages.h:170-176`): `CB_ZTS` `BallotText`,
    /// initiator type/id, `BallotID`, 2 pad bytes before the 4-aligned
    /// `Time timeExpiration`, `bHideToLeader` and a 3-byte tail pad.
    /// C# `Ballot.cs:45-131`.
    pub message Ballot as "BALLOT" {
        fmid = 17;
        size = 24;
        fields {
            i16 ot_initiator @ 8,
            i16 oid_initiator @ 10,
            i16 ballot_id @ 12,
            u32 time_expiration @ 16,
            bool hide_to_leader @ 20,
        }
        pads {
            2 @ 14,
            3 @ 21,
        }
        var {
            zts ballot_text @ 4,
        }
    }
}

schema! {
    /// `FM_CS_CHATMESSAGE` (23, `Messages.h:216-223`): nullable `CB_ZTS`
    /// `Message` (native null text carries `cbMessage = 0` and selects a
    /// sonic-chat index, `trekigc.cpp:4507-4536`), the 16-byte `ChatData`
    /// block (`Messages.h:204-214`) and the `oidTarget`/`otTarget` pair.
    /// C# `ChatMessage.cs:40-129`.
    pub message ChatMessage as "CHATMESSAGE" {
        fmid = 23;
        size = 28;
        fields {
            i16 sid_sender @ 8,
            i32 chat_target @ 12,
            i16 oid_recipient @ 16,
            i16 voice_over @ 18,
            i8 command_id @ 20,
            bool b_object_model @ 21,
            i16 oid_target @ 24,
            i16 ot_target @ 26,
        }
        pads {
            2 @ 10,
            2 @ 22,
        }
        var {
            zts0 message @ 4,
        }
    }
}

// ── messages embedding a client/server ship record ─────────────────────────

schema! {
    /// `FM_C_SHIP_UPDATE` (24, `Messages.h:225-231`): `Time timeUpdate`, the
    /// ship `Cookie` and the packed 39-byte `ClientShipUpdate`
    /// (`igc.h:2457`) starting immediately at offset 9 (no alignment pad —
    /// the live-capture layout recorded by P33, `ShipUpdate.cs:1-33`).
    pub message ShipUpdate as "SHIP_UPDATE" {
        fmid = 24;
        size = 48;
        fields {
            u32 time @ 4,
            u8 cookie @ 8,
            u32 payload_time @ 9,
            f32x(3) position @ 13,
            orient orientation @ 25,
            u16 state_m @ 33,
            ctrl yaw @ 35,
            ctrl pitch @ 36,
            ctrl roll @ 37,
            ctrl throttle @ 38,
            vel velocity @ 39,
            turn yaw_rate @ 44,
            turn pitch_rate @ 45,
            turn roll_rate @ 46,
            percent power @ 47,
        }
        pads {}
    }
}

// ── LOGONREQ (1): fixed body + the port's optional trailing extensions ────

schema! {
    /// The native 1128-byte `FMD_C_LOGONREQ` (`Messages.h:36-51`): four var
    /// items, `USHORT fedsrvVer`, 2 alignment pad bytes, `Time time`, `DWORD
    /// dwCookie`, `int crcFileList`, the NO_STEAM block (`int8_t
    /// steamAuthTicket[1024]`, `uint32_t steamAuthTicketLength`, 4 pad bytes,
    /// `uint64_t steamID`, `char drmHash[50]`) and the 2-byte struct tail pad.
    pub message LogonRequestBody as "LOGONREQ" {
        fmid = 1;
        size = 1128;
        fields {
            u16 fedsrv_ver @ 20,
            u32 time @ 24,
            u32 dw_cookie @ 28,
            i32 crc_file_list @ 32,
            bytes(1024) steam_auth_ticket @ 36,
            u32 steam_auth_ticket_length @ 1060,
            u64 steam_id @ 1068,
            bytes(50) drm_hash @ 1076,
        }
        pads {
            2 @ 22,
            4 @ 1064,
            2 @ 1126,
        }
        var {
            ztsn character_name @ 4,
            blobn zone_ticket @ 8,
            ztsn cd_key @ 12,
            ztsn mission_password @ 16,
        }
    }
}

/// `FM_C_LOGONREQ` (1). Fixed region = [`LogonRequestBody`] (1128 B); the port
/// appends two tagged trailing blobs *after* the native blobs, leaving every
/// native offset unchanged (`LogonRequest.cs:20-33`):
///
/// * `"P883"` + `u32` resume token — the P813c reconnect seat.
/// * `"P894"` + `u32` byte length + bytes — the advertised client version.
///
/// A message with neither is byte-identical to the native shape.
#[derive(Debug, Clone, PartialEq)]
pub struct LogonRequest<'a> {
    pub body: LogonRequestBody<'a>,
    /// Port-only P883 reconnect token; `0` = not sent.
    pub resume_token: u32,
    /// Port-only P894 client build string; `None` = not sent.
    pub client_version: Option<Cow<'a, [u8]>>,
}

impl<'a> LogonRequest<'a> {
    pub const FMID: u16 = LogonRequestBody::FMID;
    pub const NAME: &'static str = LogonRequestBody::NAME;
    pub const FIXED_SIZE: usize = LogonRequestBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = LogonRequestBody::FIELDS;

    /// `"P883"` as a little-endian `u32` (`LogonRequest.cs:200`).
    pub const RESUME_TOKEN_TAG: u32 = 0x3338_3850;
    /// `"P894"` as a little-endian `u32` (`LogonRequest.cs:203`).
    pub const CLIENT_VERSION_TAG: u32 = 0x3439_3850;

    /// The version gate value (`MessageVersion.h:21`, must equal `fedsrvVer`).
    pub const MSG_VER: u16 = 216;

    /// `VersionMatches` — `fedsrvVer == MSG_VER` (`LogonRequest.cs:274`).
    pub fn version_matches(&self) -> bool {
        self.body.fedsrv_ver == Self::MSG_VER
    }

    /// Trailing zero bytes chomped (`ChompZeros`, `LogonRequest.cs:333`): the
    /// decoded Steam ticket without its fixed-array padding.
    pub fn steam_ticket(&self) -> &[u8] {
        chomp_zeros(&self.body.steam_auth_ticket)
    }

    /// The decoded `drmHash` without its trailing NULs.
    pub fn drm_hash(&self) -> &[u8] {
        chomp_zeros(&self.body.drm_hash)
    }

    /// Decode: body, then the tagged port extensions after the last native
    /// blob (`ReadPortExtension`, `LogonRequest.cs:224-269`).
    pub fn decode(buf: &'a [u8]) -> Result<LogonRequest<'a>, SchemaError> {
        let body = LogonRequestBody::decode(buf)?;
        let mut end = Self::FIXED_SIZE;
        for (slot, item) in [
            (4usize, &body.character_name),
            (8, &body.zone_ticket),
            (12, &body.cd_key),
            (16, &body.mission_password),
        ] {
            if item.is_some() {
                let (ib, cb) = var_slot(buf, slot)?;
                end = end.max(ib + cb);
            }
        }
        let (resume_token, end) = match scan_extension(buf, end, Self::RESUME_TOKEN_TAG) {
            Some((value_offset, payload_offset)) => (read_u32(buf, value_offset), payload_offset),
            None => (0, end),
        };
        let client_version = match scan_extension(buf, end, Self::CLIENT_VERSION_TAG) {
            Some((length_offset, payload_offset)) => {
                let length = read_u32(buf, length_offset) as usize;
                if length == 0 || payload_offset + length > buf.len() {
                    None
                } else {
                    Some(Cow::Borrowed(&buf[payload_offset..payload_offset + length]))
                }
            }
            None => None,
        };
        Ok(LogonRequest {
            body,
            resume_token,
            client_version,
        })
    }

    /// Encode: the native body (its four blobs and `cbmsg`), then the optional
    /// `P883`/`P894` tails in that order (`LogonRequest.cs:134-153`).
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let mut used = self.body.encode(out)?;
        let version = self.client_version.as_deref().filter(|v| !is_blank(v));
        let extra =
            (if self.resume_token == 0 { 0 } else { 8 }) + version.map_or(0, |v| 8 + v.len());
        if out.len() < used + extra {
            return Err(SchemaError::BufferTooSmall {
                need: used + extra,
                have: out.len(),
            });
        }
        if self.resume_token != 0 {
            out[used..used + 4].copy_from_slice(&Self::RESUME_TOKEN_TAG.to_le_bytes());
            out[used + 4..used + 8].copy_from_slice(&self.resume_token.to_le_bytes());
            used += 8;
        }
        if let Some(version) = version {
            out[used..used + 4].copy_from_slice(&Self::CLIENT_VERSION_TAG.to_le_bytes());
            out[used + 4..used + 8].copy_from_slice(&(version.len() as u32).to_le_bytes());
            out[used + 8..used + 8 + version.len()].copy_from_slice(version);
            used += 8 + version.len();
        }
        out[0..2].copy_from_slice(&(used as u16).to_le_bytes());
        Ok(used)
    }
}

fn chomp_zeros(field: &[u8]) -> &[u8] {
    let mut n = field.len();
    while n > 0 && field[n - 1] == 0 {
        n -= 1;
    }
    &field[..n]
}

fn is_blank(payload: &[u8]) -> bool {
    payload.iter().all(|b| b.is_ascii_whitespace())
}

fn read_u32(buf: &[u8], at: usize) -> u32 {
    u32::from_le_bytes([buf[at], buf[at + 1], buf[at + 2], buf[at + 3]])
}

/// C# `ReadPortExtension` (`LogonRequest.cs:224-269`): walk the tagged
/// extensions after `start`, returning `(payload_word_offset, payload_offset)`
/// for `tag`. The P883 token is a fixed 8-byte block; the P894 version is
/// length-prefixed, so the walk uses that word to skip.
fn scan_extension(buf: &[u8], start: usize, tag: u32) -> Option<(usize, usize)> {
    let mut at = start;
    while at + 8 <= buf.len() {
        let found = read_u32(buf, at);
        let word = read_u32(buf, at + 4);
        if found == tag {
            return Some((at + 4, at + 8));
        }
        if found == LogonRequest::RESUME_TOKEN_TAG {
            at += 8;
            continue;
        }
        let next = at.checked_add(8)?.checked_add(word as usize)?;
        if next > buf.len() {
            return None;
        }
        at = next;
    }
    None
}

// ── BUY_LOADOUT (4) / BUY_LOADOUT_ACK (5) ─────────────────────────────────

schema_record! {
    /// `ExpandedPartData` (`igc.h:1687-1690`): 6 bytes —
    /// `PartID partID; short amount; Mount mountID; BytePercentage
    /// fractionMounted`.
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

/// A fully-mounted part's `fractionMounted` byte (`ExpandedPartData.cs:76`).
pub const FULLY_MOUNTED: u8 = 240;

/// The wire width of `ShipLoadout` with `nParts = 0` (the 2-byte hullID).
pub const SHIP_LOADOUT_SIZE: usize = 2;
/// Native `c_cbLoadout` (`FedSrv/fsship.h:32`, `FedSrv.CPP:6180`).
pub const MAX_LOADOUT_PARTS: usize = 20;

/// `FM_C_BUY_LOADOUT` (4) — the client's requested loadout.
#[derive(Debug, Clone, PartialEq)]
pub struct BuyLoadoutRequest<'a> {
    body: BuyLoadoutRequestBody<'a>,
}

/// `FM_S_BUY_LOADOUT_ACK` (5) — the loadout the server granted.
#[derive(Debug, Clone, PartialEq)]
pub struct BuyLoadoutAck<'a> {
    body: BuyLoadoutAckBody<'a>,
}

macro_rules! loadout_message {
    ($name:ident, $body:ident, $wire:literal, $envelope:literal, $launch_bit:literal, $bought:literal, $limit:literal) => {
        impl<'a> $name<'a> {
            pub const FMID: u16 = $body::FMID;
            pub const NAME: &'static str = $wire;
            pub const FIXED_SIZE: usize = $body::FIXED_SIZE;
            pub const FIELDS: &'static [FieldDesc] = $body::FIELDS;
            pub const MAX_PARTS: usize = MAX_LOADOUT_PARTS;

            /// Build a request/ack from a hull and the ordered part list, the
            /// way the C# callers build one (allocates the blob, like C#
            /// `Encode` allocates the message).
            pub fn from_parts(hull_id: i16, parts: &[ExpandedPartData], bought: bool, launch: bool) -> Self {
                let mut blob = Vec::with_capacity(SHIP_LOADOUT_SIZE + parts.len() * 6);
                blob.extend_from_slice(&hull_id.to_le_bytes());
                for part in parts {
                    let mut slot = [0u8; 6];
                    part.encode(&mut slot).expect("6-byte part slot");
                    blob.extend_from_slice(&slot);
                }
                let mut flags = 0u8;
                if bought {
                    flags |= $bought;
                }
                if launch {
                    flags |= $launch_bit;
                }
                Self {
                    body: $body {
                        flags,
                        loadout: Some(Cow::Owned(blob)),
                    },
                }
            }

            /// The requested/granted hull id (the blob's leading `short`).
            pub fn hull_id(&self) -> i16 {
                match self.loadout() {
                    Some(blob) if blob.len() >= SHIP_LOADOUT_SIZE => {
                        i16::from_le_bytes([blob[0], blob[1]])
                    }
                    _ => 0,
                }
            }

            /// The raw `loadout` blob (`None` when the item was absent).
            pub fn loadout(&self) -> Option<&[u8]> {
                self.body.loadout.as_deref()
            }

            /// The `ExpandedPartData` tail in mount order.
            pub fn parts(&self) -> impl Iterator<Item = ExpandedPartData> + '_ {
                let blob = self.loadout().unwrap_or_default();
                blob.get(SHIP_LOADOUT_SIZE..)
                    .unwrap_or_default()
                    .chunks_exact(6)
                    .map(ExpandedPartData::read)
            }

            /// The raw flags byte.
            pub fn flags(&self) -> u8 {
                self.body.flags
            }

            /// `fLaunch` (bit 0 of the request, bit 1 of the ack).
            pub fn launch(&self) -> bool {
                self.body.flags & $launch_bit != 0
            }

            /// Decode with the C# checks in C# order: the envelope (named the
            /// way the C# codec names it — the request's is "BUY_LOADOUT
            /// request", `BuyLoadoutRequest.cs:88-90`), then the var-item shape,
            /// then the request's native part-limit/span guard, and only then
            /// the fields. The guard runs before the blob is read, so a shifted
            /// `ib` refuses with the C# `ArgumentException` rather than a span
            /// `ArgumentOutOfRangeException`.
            pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
                crate::wire::schema::check_envelope(
                    $envelope,
                    Self::FIXED_SIZE,
                    Self::FMID,
                    buf,
                )?;
                let (ib, cb) = var_slot(buf, 4)?;
                if cb < SHIP_LOADOUT_SIZE
                    || (cb - SHIP_LOADOUT_SIZE) % ExpandedPartData::SIZE != 0
                {
                    return Err(SchemaError::Argument(format!(
                        "loadout cb={cb} is not a ShipLoadout({SHIP_LOADOUT_SIZE}) + whole ExpandedPartData({}) tail",
                        ExpandedPartData::SIZE
                    )));
                }
                let parts = (cb - SHIP_LOADOUT_SIZE) / ExpandedPartData::SIZE;
                if $limit
                    && (parts > MAX_LOADOUT_PARTS
                        || ib < $body::FIXED_SIZE - SHIP_LOADOUT_SIZE
                        || ib + cb > buf.len())
                {
                    return Err(SchemaError::Argument(
                        "BUY_LOADOUT exceeds the native part limit or has an invalid loadout span"
                            .to_string(),
                    ));
                }
                Ok(Self {
                    body: $body::decode(buf)?,
                })
            }

            /// Encode into the caller's buffer.
            pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
                self.body.encode(out)
            }
        }
    };
}

// BUY_LOADOUT (4): one `bool fLaunch` (bit0) and the native `c_cbLoadout`
// bound (`BuyLoadoutRequest.cs:57-95`).
loadout_message!(
    BuyLoadoutRequest,
    BuyLoadoutRequestBody,
    "BUY_LOADOUT",
    "BUY_LOADOUT request",
    1,
    0,
    true
);

// BUY_LOADOUT_ACK (5): `fBoughtEverything` bit0, `fLaunch` bit1, and the ACK's
// laxer decode (no part-count/span check, `BuyLoadoutAck.cs:118-135`).
loadout_message!(
    BuyLoadoutAck,
    BuyLoadoutAckBody,
    "BUY_LOADOUT_ACK",
    "BUY_LOADOUT_ACK",
    2,
    1,
    false
);

impl BuyLoadoutAck<'_> {
    /// `fBoughtEverything` — bit 0 of the flags byte.
    pub fn bought_everything(&self) -> bool {
        self.body.flags & 1 != 0
    }
}

/// Read a decoded var item's `(ib, cb)` from its slot.
fn var_slot(buf: &[u8], slot: usize) -> Result<(usize, usize), SchemaError> {
    if slot + 4 > buf.len() {
        return Err(SchemaError::ArgumentOutOfRange);
    }
    Ok((
        usize::from(u16::from_le_bytes([buf[slot], buf[slot + 1]])),
        usize::from(u16::from_le_bytes([buf[slot + 2], buf[slot + 3]])),
    ))
}

// ── PLAYERINFO (10) ───────────────────────────────────────────────────────

schema_record! {
    /// `PersistPlayerScoreObject` (`igc.h:5421-5497`, 12 bytes): two floats,
    /// `short rank`, `short civID`, all naturally aligned.
    pub record PersistPlayerScore as "PersistPlayerScoreObject" {
        size = 12;
        fields {
            f32 total_score @ 0,
            f32 combat_rating @ 4,
            i16 rank @ 8,
            i16 civ_id @ 10,
        }
    }
}

schema! {
    /// The 68-byte fixed region of `FM_S_PLAYERINFO` (10, `Messages.h:98-121`):
    /// `char CharacterName[25]`, 3 pad bytes, `Money`, the three `bool:1`
    /// flags, kills/ejections/deaths, `fExperience`, `iSide`, `shipID`,
    /// `rankID`, `dtidDrone`, `pilotType`, `abmOrders`, `baseObjectID` and the
    /// 2-byte struct tail pad. C# `PlayerInfo.cs:107-363`.
    pub message PlayerInfoBody as "PLAYERINFO" {
        fmid = 10;
        size = 68;
        fields {
            bytes(25) character_name @ 8,
            i32 money @ 36,
            u8 flags @ 40,
            i16 n_kills @ 42,
            i16 n_ejections @ 44,
            i16 n_deaths @ 46,
            f32 f_experience @ 48,
            i16 i_side @ 52,
            i16 ship_id @ 54,
            i16 rank_id @ 56,
            i16 dtid_drone @ 58,
            u8 pilot_type @ 60,
            i16 abm_orders @ 62,
            i16 base_object_id @ 64,
        }
        pads {
            3 @ 33,
            1 @ 41,
            1 @ 61,
            2 @ 66,
        }
        var {
            blob persist_scores @ 4,
        }
    }
}

/// `FM_S_PLAYERINFO` (10): the fixed body plus the `rgPersistPlayerScores`
/// blob (`cCivsMax = 20` entries of 12 bytes, `FedSrv.CPP:2058`).
#[derive(Debug, Clone, PartialEq)]
pub struct PlayerInfo<'a> {
    pub body: PlayerInfoBody<'a>,
}

impl<'a> PlayerInfo<'a> {
    pub const FMID: u16 = PlayerInfoBody::FMID;
    pub const NAME: &'static str = PlayerInfoBody::NAME;
    pub const FIXED_SIZE: usize = PlayerInfoBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = PlayerInfoBody::FIELDS;
    pub const MAX_PERSIST: usize = 20;
    /// `c_ptPlayer` (`igc.h:685`).
    pub const PILOT_TYPE_PLAYER: u8 = 10;
    /// Native `NA` sentinel (−1).
    pub const NA: i16 = -1;

    /// The decoded character name without its trailing NUL padding.
    pub fn character_name(&self) -> &[u8] {
        chomp_zeros(&self.body.character_name)
    }

    /// `fReady`, `fTeamLeader`, `fMissionOwner` (the three packed bits).
    pub fn flags(&self) -> u8 {
        self.body.flags
    }

    /// The persist entries (`rgPersistPlayerScores`), in wire order.
    pub fn persist_scores(&self) -> impl Iterator<Item = PersistPlayerScore> + '_ {
        self.body
            .persist_scores
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(PersistPlayerScore::SIZE)
            .map(PersistPlayerScore::read)
    }

    /// Decode with the C# persist-list contract (`PlayerInfo.cs:307-316`): the
    /// envelope, then the var-item shape (before the blob is read, so a shifted
    /// `ib` refuses with the C# `ArgumentException`), then the fields.
    pub fn decode(buf: &'a [u8]) -> Result<PlayerInfo<'a>, SchemaError> {
        if buf.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "PLAYERINFO needs at least {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        if ib != Self::FIXED_SIZE
            || cb % PersistPlayerScore::SIZE != 0
            || Self::FIXED_SIZE + cb != buf.len()
            || cb / PersistPlayerScore::SIZE > Self::MAX_PERSIST
        {
            return Err(SchemaError::Argument(format!(
                "rgPersistPlayerScores invalid: ib={ib} cb={cb} len={}",
                buf.len()
            )));
        }
        Ok(PlayerInfo {
            body: PlayerInfoBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── STATIC_MAP_INFO (11) ──────────────────────────────────────────────────

schema_record! {
    /// Native `StaticMapInfo` (`Messages.h:123-129`, 44 bytes): `char
    /// cbIGCFile[c_cbFileName = 13]`, `char cbFriendlyName[c_cbName = 25]`, an
    /// int `nNumTeams` at offset 40 (2 alignment bytes before it).
    pub record StaticMapRecord as "StaticMapInfo" {
        size = 44;
        fields {
            bytes(13) file_name @ 0,
            bytes(25) friendly_name @ 13,
            i32 teams @ 40,
        }
    }
}

/// `FM_S_STATIC_MAP_INFO` (11): a var item of whole 44-byte records. C#
/// `StaticMapInfo.cs:12-67`.
#[derive(Debug, Clone, PartialEq)]
pub struct StaticMapInfo<'a> {
    pub maps: Option<Cow<'a, [u8]>>,
}

impl<'a> StaticMapInfo<'a> {
    pub const FMID: u16 = 11;
    pub const NAME: &'static str = "STATIC_MAP_INFO";
    pub const FIXED_SIZE: usize = 8;
    pub const FIELDS: &'static [FieldDesc] = &[
        FieldDesc {
            name: "cbmsg",
            offset: 0,
            width: 2,
            kind: crate::wire::schema::Kind::CbMsg,
        },
        FieldDesc {
            name: "fmid",
            offset: 2,
            width: 2,
            kind: crate::wire::schema::Kind::Fmid,
        },
        FieldDesc {
            name: "maps",
            offset: 4,
            width: 4,
            kind: crate::wire::schema::Kind::VarSlot,
        },
    ];

    /// The whole records, in table order.
    pub fn records(&self) -> impl Iterator<Item = StaticMapRecord> + '_ {
        self.maps
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(StaticMapRecord::SIZE)
            .map(StaticMapRecord::read)
    }

    /// C# decode (`StaticMapInfo.cs:47-66`): the header refusals are the C#
    /// texts, and a `cbmaps` that is not a whole record count is floored —
    /// exactly what native `appmsg.cpp:3360` copies.
    pub fn decode(bytes: &'a [u8]) -> Result<StaticMapInfo<'a>, SchemaError> {
        if bytes.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(
                "STATIC_MAP_INFO fixed header truncated".to_string(),
            ));
        }
        let fmid = u16::from_le_bytes([bytes[2], bytes[3]]);
        let cbmsg = usize::from(u16::from_le_bytes([bytes[0], bytes[1]]));
        if fmid != Self::FMID || cbmsg != bytes.len() {
            return Err(SchemaError::Argument(
                "Invalid STATIC_MAP_INFO header".to_string(),
            ));
        }
        let offset = usize::from(u16::from_le_bytes([bytes[4], bytes[5]]));
        let count = usize::from(u16::from_le_bytes([bytes[6], bytes[7]]));
        let records = count / StaticMapRecord::SIZE;
        if records == 0 {
            return Ok(StaticMapInfo { maps: None });
        }
        if offset < Self::FIXED_SIZE
            || offset > bytes.len()
            || records * StaticMapRecord::SIZE > bytes.len() - offset
        {
            return Err(SchemaError::Argument(
                "Invalid STATIC_MAP_INFO array".to_string(),
            ));
        }
        Ok(StaticMapInfo {
            maps: Some(Cow::Borrowed(
                &bytes[offset..offset + records * StaticMapRecord::SIZE],
            )),
        })
    }

    /// Encode (`StaticMapInfo.cs:19-44`): `cbmsg`, `fmid`, `ib = 8`,
    /// `cb = 44·n` and the records.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let maps = self.maps.as_deref().unwrap_or_default();
        let total = Self::FIXED_SIZE + maps.len();
        if total > u16::MAX as usize {
            return Err(SchemaError::Argument(format!(
                "STATIC_MAP_INFO total {total} exceeds the ushort cbmsg bound"
            )));
        }
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        out[0..2].copy_from_slice(&(total as u16).to_le_bytes());
        out[2..4].copy_from_slice(&Self::FMID.to_le_bytes());
        out[4..6].copy_from_slice(&(Self::FIXED_SIZE as u16).to_le_bytes());
        out[6..8].copy_from_slice(&(maps.len() as u16).to_le_bytes());
        out[Self::FIXED_SIZE..total].copy_from_slice(maps);
        Ok(total)
    }
}

// ── RANK_INFO (13) ────────────────────────────────────────────────────────

schema_record! {
    /// Native `RankInfo` (`Messages.h:140-146`, 36 bytes): `int
    /// requiredRanking`, `short civ`, `short rank`, `char RankName[25]`, plus
    /// the 3-byte struct tail pad.
    pub record RankInfoEntry as "RankInfo" {
        size = 36;
        fields {
            i32 required_ranking @ 0,
            i16 civ @ 4,
            i16 rank @ 6,
            bytes(25) rank_name @ 8,
        }
    }
}

/// `FM_S_RANK_INFO` (13): `cRanks` and the rank table blob. C#
/// `RankInfo.cs:107-210`.
#[derive(Debug, Clone, PartialEq)]
pub struct RankInfo<'a> {
    /// The declared count (`short cRanks` at offset 8).
    pub count: i16,
    pub ranks: Option<Cow<'a, [u8]>>,
}

impl<'a> RankInfo<'a> {
    pub const FMID: u16 = 13;
    pub const NAME: &'static str = "RANK_INFO";
    pub const FIXED_SIZE: usize = 10;
    pub const FIELDS: &'static [FieldDesc] = &[
        FieldDesc {
            name: "cbmsg",
            offset: 0,
            width: 2,
            kind: crate::wire::schema::Kind::CbMsg,
        },
        FieldDesc {
            name: "fmid",
            offset: 2,
            width: 2,
            kind: crate::wire::schema::Kind::Fmid,
        },
        FieldDesc {
            name: "ranks",
            offset: 4,
            width: 4,
            kind: crate::wire::schema::Kind::VarSlot,
        },
        FieldDesc {
            name: "c_ranks",
            offset: 8,
            width: 2,
            kind: crate::wire::schema::Kind::I16,
        },
    ];

    /// The decoded entries, in blob order.
    pub fn entries(&self) -> impl Iterator<Item = RankInfoEntry> + '_ {
        self.ranks
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(RankInfoEntry::SIZE)
            .map(RankInfoEntry::read)
    }

    /// Decode (`RankInfo.cs:181-210`).
    pub fn decode(buf: &'a [u8]) -> Result<RankInfo<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        let count = i16::from_le_bytes([buf[8], buf[9]]);
        if cb != 0 && count > 0 {
            let end = ib.checked_add(cb).filter(|&end| end <= buf.len());
            let Some(end) = end else {
                return Err(SchemaError::Argument(format!(
                    "RANK_INFO blob [{ib},{}) out of range for length {}",
                    ib + cb,
                    buf.len()
                )));
            };
            let blob = &buf[ib..end];
            if count as usize * RankInfoEntry::SIZE > blob.len() {
                return Err(SchemaError::Argument(format!(
                    "RANK_INFO declares {count} ranks but blob is only {} bytes",
                    blob.len()
                )));
            }
            Ok(RankInfo {
                count,
                ranks: Some(Cow::Borrowed(blob)),
            })
        } else if count != 0 {
            Err(SchemaError::Argument(format!(
                "RANK_INFO declares {count} ranks but the ranks var-item is absent"
            )))
        } else {
            Ok(RankInfo { count, ranks: None })
        }
    }

    /// Encode (`RankInfo.cs:153-177`): `ib = 10` always, `cb = 36·n`,
    /// `cRanks = n` from the record list the object holds.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let ranks = self.ranks.as_deref().unwrap_or_default();
        let total = Self::FIXED_SIZE + ranks.len();
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        out[0..2].copy_from_slice(&(total as u16).to_le_bytes());
        out[2..4].copy_from_slice(&Self::FMID.to_le_bytes());
        out[4..6].copy_from_slice(&(Self::FIXED_SIZE as u16).to_le_bytes());
        out[6..8].copy_from_slice(&(ranks.len() as u16).to_le_bytes());
        out[8..10].copy_from_slice(&((ranks.len() / RankInfoEntry::SIZE) as i16).to_le_bytes());
        out[Self::FIXED_SIZE..total].copy_from_slice(ranks);
        Ok(total)
    }
}

// ── PROJECTILE_INSTANCE (12) ──────────────────────────────────────────────

schema! {
    /// `FM_CS_PROJECTILE_INSTANCE` (12, `Messages.h:131-135`): `Time
    /// timeCreate`, the inlined `DataProjectileIGC` (`short projectileTypeID`,
    /// 2 alignment pad bytes, `Vector forward`, `Vector velocity`, `float
    /// lifespan`) and the muzzle `Vector position`, plus the launcher id.
    /// C# `ProjectileInstance.cs:50-166`.
    pub message ProjectileInstanceBody as "PROJECTILE_INSTANCE" {
        fmid = 12;
        size = 54;
        fields {
            u32 time_create @ 4,
            i16 projectile_type_id @ 8,
            f32x(3) forward @ 12,
            f32x(3) velocity @ 24,
            f32 lifespan @ 36,
            f32x(3) position @ 40,
            i16 launcher_id @ 52,
        }
        pads {
            2 @ 10,
        }
    }
}

/// `FM_CS_PROJECTILE_INSTANCE` (12). The port appends a 2-byte object-type
/// trailer for non-ship launchers (P697, `ProjectileInstance.cs:66-72`), so the
/// message is 54 bytes for a ship round and 56 otherwise.
#[derive(Debug, Clone, PartialEq)]
pub struct ProjectileInstance {
    pub body: ProjectileInstanceBody,
    /// `IgcObjectType` of the launcher (`Ship = 0`, `IgcObjectType.cs:10`).
    pub launcher_type: i16,
}

impl ProjectileInstance {
    pub const FMID: u16 = ProjectileInstanceBody::FMID;
    pub const NAME: &'static str = ProjectileInstanceBody::NAME;
    pub const FIXED_SIZE: usize = ProjectileInstanceBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = ProjectileInstanceBody::FIELDS;
    /// `IgcObjectType.Ship`.
    pub const SHIP: i16 = 0;

    /// Decode: the fixed body, then the optional launcher-type trailer.
    pub fn decode(buf: &[u8]) -> Result<ProjectileInstance, SchemaError> {
        let body = ProjectileInstanceBody::decode(buf)?;
        let launcher_type = if buf.len() >= Self::FIXED_SIZE + 2 {
            i16::from_le_bytes([buf[Self::FIXED_SIZE], buf[Self::FIXED_SIZE + 1]])
        } else {
            Self::SHIP
        };
        Ok(ProjectileInstance {
            body,
            launcher_type,
        })
    }

    /// Encode: the fixed body plus the trailer when the launcher is not a ship.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let mut used = self.body.encode(out)?;
        if self.launcher_type != Self::SHIP {
            if out.len() < used + 2 {
                return Err(SchemaError::BufferTooSmall {
                    need: used + 2,
                    have: out.len(),
                });
            }
            out[used..used + 2].copy_from_slice(&self.launcher_type.to_le_bytes());
            used += 2;
            out[0..2].copy_from_slice(&(used as u16).to_le_bytes());
        }
        Ok(used)
    }
}

// ── OBJECT_SPOTTED (6) ────────────────────────────────────────────────────

schema! {
    /// `FM_S_OBJECT_SPOTTED` (6, `Messages.h:76-81`): four shorts. C#
    /// `ObjectSpotted.cs:37-84`.
    pub message ObjectSpottedBody as "OBJECT_SPOTTED" {
        fmid = 6;
        size = 12;
        fields {
            i16 ot_object @ 4,
            i16 oid_object @ 6,
            i16 ot_spotter @ 8,
            i16 oid_spotter @ 10,
        }
        pads {}
    }
}

/// `FM_S_OBJECT_SPOTTED` (6). The C# decoder requires the buffer to be
/// *exactly* `FixedSize` (`ObjectSpotted.cs:66`), unlike every other codec's
/// `>=`, so the wrapper reproduces that one refusal text.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ObjectSpotted {
    pub body: ObjectSpottedBody,
}

impl ObjectSpotted {
    pub const FMID: u16 = ObjectSpottedBody::FMID;
    pub const NAME: &'static str = ObjectSpottedBody::NAME;
    pub const FIXED_SIZE: usize = ObjectSpottedBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = ObjectSpottedBody::FIELDS;

    pub fn decode(buf: &[u8]) -> Result<ObjectSpotted, SchemaError> {
        if buf.len() != Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "OBJECT_SPOTTED needs exactly {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        Ok(ObjectSpotted {
            body: ObjectSpottedBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── NEW_SHIP_INSTANCE (31, inactive) ──────────────────────────────────────

schema_record! {
    /// `DataShipIGC` (`igc.h:1965`, 52 bytes at `nParts = 0`): the ship's whole
    /// export body carried as the `exportData` var item (`NewShipInstance.cs:63`).
    /// Offsets: `dwPrivate` 0, `partsOffset` 4, `hullID` 6, `shipID` 8,
    /// `name[25]` 10, `nParts` 35, `sideID` 36, `pilotType` 38, pad 39,
    /// `abmOrders` 40, `baseObjectID` 42, `nDeaths` 44, `nEjections` 46,
    /// `nKills` 48, pad 50.
    pub record DataShipIgc as "DataShipIGC" {
        size = 52;
        fields {
            u32 dw_private @ 0,
            i16 parts_offset @ 4,
            i16 hull_id @ 6,
            i16 ship_id @ 8,
            bytes(25) name @ 10,
            u8 n_parts @ 35,
            i16 side_id @ 36,
            u8 pilot_type @ 38,
            i16 abm_orders @ 40,
            i16 base_object_id @ 42,
            i16 n_deaths @ 44,
            i16 n_ejections @ 46,
            i16 n_kills @ 48,
        }
        pads {
            1 @ 39,
            2 @ 50,
        }
    }
}

schema! {
    /// `FM_CS_NEW_SHIP_INSTANCE` (31, `Messages.h:262-264`): header + one raw
    /// `exportData` var item at offset 4; the `DataShipIGC` body is that item
    /// (it starts immediately after the slot, so the message's minimum length
    /// is 8 + 52 = 60). **Inactive**: legacy codec, no production producer or
    /// consumer at the baseline. C# `NewShipInstance.cs:50-170`.
    pub message NewShipInstanceBody as "NEW_SHIP_INSTANCE" {
        fmid = 31;
        size = 8;
        fields {}
        pads {}
        var {
            blob export_data @ 4,
        }
    }
}

/// `FM_CS_NEW_SHIP_INSTANCE` (31) — the legacy ship-creation codec, kept for
/// wire completeness and marked inactive in the accounting sheet.
#[derive(Debug, Clone, PartialEq)]
pub struct NewShipInstance<'a> {
    pub body: NewShipInstanceBody<'a>,
}

impl<'a> NewShipInstance<'a> {
    pub const FMID: u16 = NewShipInstanceBody::FMID;
    pub const NAME: &'static str = NewShipInstanceBody::NAME;
    /// The declared fixed region (header + the raw var slot).
    pub const DECLARED_SIZE: usize = NewShipInstanceBody::FIXED_SIZE;
    /// The C# `FixedSize` (8 + `DataShipIGC`) — the message's minimum length.
    pub const FIXED_SIZE: usize = 8 + Self::DATA_SHIP_SIZE;
    pub const FIELDS: &'static [FieldDesc] = NewShipInstanceBody::FIELDS;
    /// `sizeof(DataShipIGC)` with `nParts = 0` (`NewShipInstance.cs:63`).
    pub const DATA_SHIP_SIZE: usize = 52;
    /// `c_ptPlayer` (`igc.h:685`).
    pub const PILOT_TYPE_PLAYER: u8 = 10;

    /// The decoded `DataShipIGC` body.
    pub fn ship(&self) -> DataShipIgc {
        Self::parse_ship(self.body.export_data.as_deref())
    }

    /// Parse the `DataShipIGC` record out of the raw var item (zero-padded to
    /// the record width when the item is shorter, which the C# check rejects).
    fn parse_ship(blob: Option<&[u8]>) -> DataShipIgc {
        let blob = blob.unwrap_or_default();
        let mut padded = [0u8; Self::DATA_SHIP_SIZE];
        let n = blob.len().min(Self::DATA_SHIP_SIZE);
        padded[..n].copy_from_slice(&blob[..n]);
        DataShipIgc::read(&padded)
    }

    /// The decoded `char[25]` name without trailing NULs.
    pub fn ship_name(&self) -> [u8; 25] {
        self.ship().name
    }

    /// Decode with the C# checks in C# order (`NewShipInstance.cs:128-151`).
    pub fn decode(buf: &'a [u8]) -> Result<NewShipInstance<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (_, cb) = var_slot(buf, 4)?;
        if cb != Self::DATA_SHIP_SIZE {
            return Err(SchemaError::Argument(format!(
                "exportData cb={cb} != DataShipIGC {} (nParts=0)",
                Self::DATA_SHIP_SIZE
            )));
        }
        let body = NewShipInstanceBody::decode(buf)?;
        let ship = Self::parse_ship(body.export_data.as_deref());
        if ship.parts_offset != Self::DATA_SHIP_SIZE as i16 {
            return Err(SchemaError::Argument(format!(
                "partsOffset={} != DataShipSize {}",
                ship.parts_offset,
                Self::DATA_SHIP_SIZE
            )));
        }
        if ship.n_parts != 0 {
            return Err(SchemaError::Argument(format!(
                "nParts={} != 0 (PartData[] not implemented; re-encode a single ship)",
                ship.n_parts
            )));
        }
        if ship.pilot_type != Self::PILOT_TYPE_PLAYER {
            return Err(SchemaError::Argument(format!(
                "pilotType={} != c_ptPlayer {}",
                ship.pilot_type,
                Self::PILOT_TYPE_PLAYER
            )));
        }
        Ok(NewShipInstance { body })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}
