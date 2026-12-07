//! Wire messages **167–200** (RS-H15), both directions, declared with
//! [`crate::schema!`] / [`crate::schema_record!`] and proven against the
//! independent C# oracle in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids167_200`).
//!
//! | id | message | codec | shape | C# | native |
//! | --- | --- | --- | --- | --- | --- |
//! | 175 | LIGHT_SHIPS_UPDATE | [`LightShipsUpdate`] | 12 B + two var blobs (inactive-turret `ShipID` shorts, then [`LightShipUpdateRecord`]×8 B) | `LightShipsUpdate.cs:143` | `Messages.h:890-893` |
//! | 176 | HEAVY_SHIPS_UPDATE | [`crate::wire::compact::HeavyShipsUpdate`] (RS-H09, reused — not re-declared) | 36 B + turret/heavy blobs, viewer time/position reference | `HeavyShipsUpdate.cs:407` | `Messages.h:895-905` |
//! | 177 | VIEW_CLUSTER | [`ViewCluster`] | 19 B (Vector, SectorID, bool) | `ViewClusterReply.cs:36` | `Messages.h:907` |
//! | 178 | BOARD_NACK | [`BoardNack`] | 6 B (`sidRequestedParent`) | `BoardNack.cs:25` | `Messages.h:913-915` |
//! | 179 | ASTEROIDS_UPDATE | [`AsteroidsUpdate`] | 8 B + [`AsteroidStateRecord`]×13 B blob | `AsteroidsUpdate.cs:184` | `Messages.h:926-928` |
//! | 180 | ASTEROID_DRAINED | [`AsteroidDrained`] | 8 B (`clusterID`, `asteroidID`), **inactive** (no C# codec — historical shape only) | — (no codec) | `Messages.h:930-933` |
//! | 181 | BUILDINGEFFECT_DESTROYED | [`BuildingEffectDestroyed`] | 6 B (`asteroidID`) | `BuildingEffectDestroyed.cs:36` | `Messages.h:936-938` |
//! | 182 | REQUEST_MONEY | [`RequestMoney`] | 12 B (`Money`, `ShipID`, `HullID`) | `RequestMoney.cs:48` | `Messages.h:940` |
//! | 183 | SHIP_RESET | [`ShipReset`] | 52 B = the 47 B [`ServerShipUpdateRecord`] + `Cookie` | `ShipReset.cs:24` | `Messages.h:946-949` |
//! | 184 | RIPCORD_REQUEST | [`RipcordRequest`] | 6 B (`sidRipcord`, `NA` = cancel) | `RipcordRequest.cs:23` | `Messages.h:951-953` |
//! | 185 | RIPCORD_ACTIVATE | [`RipcordActivate`] | 12 B (four shorts) | `RipcordActivate.cs:28` | `Messages.h:955-960` |
//! | 186 | RIPCORD_DENIED | [`RipcordDenied`] | 4 B, header only | `RipcordDenied.cs:14` | `Messages.h:962-963` |
//! | 187 | RIPCORD_ABORTED | [`RipcordAborted`] | 6 B (`shipidRipcord`) | `RipcordAborted.cs:24` | `Messages.h:965-967` |
//! | 188 | WARP_BOMB | [`WarpBomb`] | 12 B (`Time`, `WarpID`, `ExpendableTypeID`) | `WarpBomb.cs:39` | `Messages.h:969-973` |
//! | 189 | PROMOTE | [`Promote`] | 6 B (`shipidPromoted`) | `Promote.cs:24` | `Messages.h:975-977` |
//! | 190 | PROMOTE (request) | [`PromoteRequest`] | 6 B (`Mount` char + 1 pad) | `Promote.cs:85` | `Messages.h:979-981` |
//! | 191 | CREATE_BUCKETS | [`CreateBuckets`] | 104 B = two 50 B `TechTreeBitMask` arrays | `CreateBuckets.cs:42` | `Messages.h:983-986` |
//! | 192 | RELAUNCH_SHIP | [`RelaunchShip`] | 48 B + loadout blob (`ShipLoadout` + [`ExpandedPartData`]×6 B) | `RelaunchShip.cs:65` | `Messages.h:987-995` |
//! | 193 | BANDWIDTH | [`Bandwidth`] | 4 B framing, **inactive** (commented out in native — never compiled) | — (no codec) | `Messages.h:999-1003` |
//! | 194 | PINGDATA | [`PingData`] | 10 B (`ShipID`, `ping`, `loss`) | `PingData.cs:31` | `Messages.h:1006-1010` |
//! | 195 | REQPINGDATA | [`ReqPingData`] | 4 B, header only | `ReqPingData.cs:26` | `Messages.h:1012-1013` |
//! | 196 | CHANGE_ALLIANCE | [`ChangeAlliance`] | 8 B (two `SideID` shorts) | `ChangeAlliance.cs:30` | `Messages.h:1017-1020` |
//! | 197 | CHANGE_ALLIANCES | [`ChangeAlliances`] | 10 B = `char Allies[c_cSidesMax]` (6) | `ChangeAlliances.cs:29` | `Messages.h:1022-1024` |
//! | 198 | ASTEROID_MINED | [`AsteroidMined`] | 9 B (`SectorID`, `AsteroidID`, `BytePercentage`) | `AsteroidMined.cs:37` | `Messages.h:1027-1031` |
//! | 199 | HIGHLIGHT_CLUSTER | [`HighlightCluster`] | 7 B (`SectorID`, `bool`) | `HighlightCluster.cs:39` | `Messages.h:1033-1036` |
//! | 200 | CLUSTERINFO | [`ClusterInfo`] | 4204 B = `SectorID[32]` + `bool[32]` + `SectorID[1026]`×2 | `ClusterInfo.cs:55` | `Messages.h:1039` |
//!
//! Ids 167–174 do not exist in the native table (`Messages.h`,
//! `FedMessageDumper.cs`) — they are not FedMessage ids and carry no row in
//! `wire.csv`. Ids 113–166 are RS-H14. HEAVY_SHIPS_UPDATE (176) was declared
//! by RS-H09 in [`crate::wire::compact`] (`HeavyShipsUpdate`,
//! `HeavyShipUpdateRecord`, `TurretUpdateRecord`) and is **reused, not
//! re-declared**; the catalog row points at that declaration and the oracle
//! sheet exercises the shipped C# codec against the same Rust code.
//!
//! Every fixed region is declared explicitly (with its alignment padding), so
//! [`crate::wire::schema::layout_covers`] proves each declaration accounts for
//! every byte exactly once. Shapes the plain engine cannot express — the
//! two/three-blob ship-update and asteroid messages with their per-blob stride
//! refusals (`LightShipsUpdate`, `AsteroidsUpdate`), the loadout-tail refusal
//! of `RelaunchShip` and the `-1`-terminated fixed arrays of `ClusterInfo` —
//! are hand-written around the declarations, reusing [`super::schema`]'s
//! checked helpers and the RS-H09 compact primitives (`ctrl`, `orient`,
//! `vel`, `fractions`, `percent`, [`ExpandedPartData`]) so the envelope
//! refusals are the same code path.
//!
//! Inactive rows: 180 ASTEROID_DRAINED keeps the live native declaration
//! (`Messages.h:930-933`: `SectorID clusterID; AsteroidID asteroidID;`) — the
//! C# side retained the codec historically but no production
//! producer/consumer exists at the baseline; 193 BANDWIDTH is **commented out**
//! in native (`Messages.h:999-1003`, "pkk May 6th: Disabled bandwidth patch",
//! never compiled) and carries the minimal header framing only, exactly like
//! RS-H14's THREAT (131). Both are marked inactive; the accounting rows stay
//! `frame-only`.

use crate::schema;
use crate::schema_record;
use crate::wire::messages_001_035::{CatalogEntry, Direction, ExpandedPartData, SHIP_LOADOUT_SIZE};
use crate::wire::schema::{FieldDesc, Kind, SchemaError};

/// `wire.csv`'s `owning_rs_h = RS-H15` rows for ids 167–200, in id order.
/// Ids 167–174 are not FedMessage ids (no row exists for them).
pub const CATALOG: &[CatalogEntry] = &[
    CatalogEntry {
        id: 175,
        name: "LIGHT_SHIPS_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: LightShipsUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/LightShipsUpdate.cs",
        native: "src/Inc/Messages.h:890-893",
    },
    CatalogEntry {
        id: 176,
        name: "HEAVY_SHIPS_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: crate::wire::compact::HeavyShipsUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/HeavyShipsUpdate.cs",
        native: "src/Inc/Messages.h:895-905",
    },
    CatalogEntry {
        id: 177,
        name: "VIEW_CLUSTER",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ViewCluster::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ViewClusterReply.cs",
        native: "src/Inc/Messages.h:907",
    },
    CatalogEntry {
        id: 178,
        name: "BOARD_NACK",
        direction: Direction::Server,
        inactive: false,
        fixed_size: BoardNack::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/BoardNack.cs",
        native: "src/Inc/Messages.h:913-915",
    },
    CatalogEntry {
        id: 179,
        name: "ASTEROIDS_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: AsteroidsUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/AsteroidsUpdate.cs",
        native: "src/Inc/Messages.h:926-928",
    },
    CatalogEntry {
        id: 180,
        name: "ASTEROID_DRAINED",
        direction: Direction::Neither,
        inactive: true,
        fixed_size: AsteroidDrained::FIXED_SIZE,
        csharp: "(no codec — historical declaration only)",
        native: "src/Inc/Messages.h:930-933",
    },
    CatalogEntry {
        id: 181,
        name: "BUILDINGEFFECT_DESTROYED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: BuildingEffectDestroyed::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/BuildingEffectDestroyed.cs",
        native: "src/Inc/Messages.h:936-938",
    },
    CatalogEntry {
        id: 182,
        name: "REQUEST_MONEY",
        direction: Direction::Both,
        inactive: false,
        fixed_size: RequestMoney::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/RequestMoney.cs",
        native: "src/Inc/Messages.h:940",
    },
    CatalogEntry {
        id: 183,
        name: "SHIP_RESET",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ShipReset::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ShipReset.cs",
        native: "src/Inc/Messages.h:946-949",
    },
    CatalogEntry {
        id: 184,
        name: "RIPCORD_REQUEST",
        direction: Direction::Client,
        inactive: false,
        fixed_size: RipcordRequest::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/RipcordRequest.cs",
        native: "src/Inc/Messages.h:951-953",
    },
    CatalogEntry {
        id: 185,
        name: "RIPCORD_ACTIVATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: RipcordActivate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/RipcordActivate.cs",
        native: "src/Inc/Messages.h:955-960",
    },
    CatalogEntry {
        id: 186,
        name: "RIPCORD_DENIED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: RipcordDenied::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/RipcordDenied.cs",
        native: "src/Inc/Messages.h:962-963",
    },
    CatalogEntry {
        id: 187,
        name: "RIPCORD_ABORTED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: RipcordAborted::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/RipcordAborted.cs",
        native: "src/Inc/Messages.h:965-967",
    },
    CatalogEntry {
        id: 188,
        name: "WARP_BOMB",
        direction: Direction::Server,
        inactive: false,
        fixed_size: WarpBomb::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/WarpBomb.cs",
        native: "src/Inc/Messages.h:969-973",
    },
    CatalogEntry {
        id: 189,
        name: "PROMOTE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: Promote::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Promote.cs",
        native: "src/Inc/Messages.h:975-977",
    },
    CatalogEntry {
        id: 190,
        name: "PROMOTE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: PromoteRequest::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Promote.cs",
        native: "src/Inc/Messages.h:979-981",
    },
    CatalogEntry {
        id: 191,
        name: "CREATE_BUCKETS",
        direction: Direction::Server,
        inactive: false,
        fixed_size: CreateBuckets::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/CreateBuckets.cs",
        native: "src/Inc/Messages.h:983-986",
    },
    CatalogEntry {
        id: 192,
        name: "RELAUNCH_SHIP",
        direction: Direction::Server,
        inactive: false,
        fixed_size: RelaunchShip::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/RelaunchShip.cs",
        native: "src/Inc/Messages.h:987-995",
    },
    CatalogEntry {
        id: 193,
        name: "BANDWIDTH",
        direction: Direction::Neither,
        inactive: true,
        fixed_size: Bandwidth::FIXED_SIZE,
        csharp: "(no codec — historical declaration only)",
        native: "src/Inc/Messages.h:999-1003 (commented out)",
    },
    CatalogEntry {
        id: 194,
        name: "PINGDATA",
        direction: Direction::Server,
        inactive: false,
        fixed_size: PingData::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/PingData.cs",
        native: "src/Inc/Messages.h:1006-1010",
    },
    CatalogEntry {
        id: 195,
        name: "REQPINGDATA",
        direction: Direction::Client,
        inactive: false,
        fixed_size: ReqPingData::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ReqPingData.cs",
        native: "src/Inc/Messages.h:1012-1013",
    },
    CatalogEntry {
        id: 196,
        name: "CHANGE_ALLIANCE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: ChangeAlliance::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ChangeAlliance.cs",
        native: "src/Inc/Messages.h:1017-1020",
    },
    CatalogEntry {
        id: 197,
        name: "CHANGE_ALLIANCES",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ChangeAlliances::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ChangeAlliances.cs",
        native: "src/Inc/Messages.h:1022-1024",
    },
    CatalogEntry {
        id: 198,
        name: "ASTEROID_MINED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: AsteroidMined::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/AsteroidMined.cs",
        native: "src/Inc/Messages.h:1027-1031",
    },
    CatalogEntry {
        id: 199,
        name: "HIGHLIGHT_CLUSTER",
        direction: Direction::Both,
        inactive: false,
        fixed_size: HighlightCluster::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/HighlightCluster.cs",
        native: "src/Inc/Messages.h:1033-1036",
    },
    CatalogEntry {
        id: 200,
        name: "CLUSTERINFO",
        direction: Direction::Server,
        inactive: false,
        fixed_size: ClusterInfo::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ClusterInfo.cs",
        native: "src/Inc/Messages.h:1039",
    },
];

// ── fixed-schema messages (the plain engine covers every one) ────────────

schema! {
    /// `FM_S_VIEW_CLUSTER` (177, `Messages.h:907`): the acknowledged preview
    /// of a requested cluster — the centered object's real `Vector` position
    /// (4-aligned at 4), the `SectorID` short and the 1-byte `Bool`
    /// (`KillShip`'s live-verified native-`Bool`-is-one-byte convention).
    /// C# `ViewClusterReply.cs:36-89`; the C# refusal texts carry the
    /// `VIEW_CLUSTER_REPLY` envelope name.
    pub message ViewCluster as "VIEW_CLUSTER_REPLY" {
        fmid = 177;
        size = 19;
        fields {
            f32x(3) position @ 4,
            i16 cluster_id @ 16,
            bool b_use_position @ 18,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_BOARD_NACK` (178, `Messages.h:913-915`): the refusal of a
    /// [`BoardShip`] request — the `sidParent` from the request. C#
    /// `BoardNack.cs:25-57`.
    pub message BoardNack as "BOARD_NACK" {
        fmid = 178;
        size = 6;
        fields {
            i16 sid_requested_parent @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_BUILDINGEFFECT_DESTROYED` (181, `Messages.h:936-938`): an
    /// interrupted building effect's asteroid id. C#
    /// `BuildingEffectDestroyed.cs:36-73`.
    pub message BuildingEffectDestroyed as "BUILDINGEFFECT_DESTROYED" {
        fmid = 181;
        size = 6;
        fields {
            i16 asteroid_id @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_CS_REQUEST_MONEY` (182, `Messages.h:940`): the client's money
    /// request — `Money` (32-bit) first, then the requester's `ShipID` and
    /// the optional `HullID` (default MSVC packing; 12 is 4-aligned, no pad).
    /// C# `RequestMoney.cs:48-98`.
    pub message RequestMoney as "REQUEST_MONEY" {
        fmid = 182;
        size = 12;
        fields {
            i32 amount @ 4,
            i16 ship_id_request @ 8,
            i16 hid_for @ 10,
        }
        pads {}
    }
}

schema! {
    /// `FM_C_RIPCORD_REQUEST` (184, `Messages.h:951-953`): the client's
    /// ripcord countdown request — the target `SectorID`, or [`NA`] (-1) to
    /// **cancel** whatever ripcord the ship currently has active (the legacy
    /// cancel form the server's `RequestRipcord` state machine
    /// (`FedSrv.CPP:13319-13378`) turns into [`RipcordAborted`]). C#
    /// `RipcordRequest.cs:23-59`.
    pub message RipcordRequest as "RIPCORD_REQUEST" {
        fmid = 184;
        size = 6;
        fields {
            i16 sid_ripcord @ 4,
        }
        pads {}
    }
}

impl RipcordRequest {
    /// The special `SidRipcord` value meaning "cancel whatever ripcord I
    /// currently have active" (`NA` = -1, `igc.h:477`).
    pub const NA: i16 = -1;
}

schema! {
    /// `FM_S_RIPCORD_ACTIVATE` (185, `Messages.h:955-960`): the ripcord
    /// countdown acknowledgement — the ship, the anchor `(ObjectType,
    /// ObjectID)` and the REQUESTED target `SectorID`. C#
    /// `RipcordActivate.cs:28-75`.
    pub message RipcordActivate as "RIPCORD_ACTIVATE" {
        fmid = 185;
        size = 12;
        fields {
            i16 ship_id_ripcord @ 4,
            i16 ot_ripcord @ 6,
            i16 oid_ripcord @ 8,
            i16 sid_ripcord @ 10,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_RIPCORD_DENIED` (186, `Messages.h:962-963`): the ripcord refusal
    /// for a target cluster with no valid anchor — zero fields, `cbmsg = 4`.
    /// C# `RipcordDenied.cs:14-38`.
    pub message RipcordDenied as "RIPCORD_DENIED" {
        fmid = 186;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_S_RIPCORD_ABORTED` (187, `Messages.h:965-967`): a ripcord
    /// countdown was cancelled — the ship whose ripcord was aborted. C#
    /// `RipcordAborted.cs:24-56`.
    pub message RipcordAborted as "RIPCORD_ABORTED" {
        fmid = 187;
        size = 6;
        fields {
            i16 ship_id_ripcord @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_WARP_BOMB` (188, `Messages.h:969-973`): a warp/aleph has been
    /// bombed — the future tick at which the explosion resolves (`Time` =
    /// uint, the project's wire-time convention), the bombed `WarpID` and the
    /// missile's `ExpendableTypeID`. C# `WarpBomb.cs:39-85`.
    pub message WarpBomb as "WARP_BOMB" {
        fmid = 188;
        size = 12;
        fields {
            u32 time_explosion @ 4,
            i16 warp_id_bombed @ 8,
            i16 expendable_id_missile @ 10,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_PROMOTE` (189, `Messages.h:975-977`): a turret gunner was
    /// promoted into the command seat — the **promoted ship's** id. C#
    /// `Promote.cs:24-79`.
    pub message Promote as "PROMOTE" {
        fmid = 189;
        size = 6;
        fields {
            i16 ship_id_promoted @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_C_PROMOTE` (190, `Messages.h:979-981`): the commanding ship's
    /// request to promote one of its boarded turret gunners — the `Mount`
    /// (`char`, `igc.h:841`) at offset 4 and the C++ struct's one alignment
    /// pad byte (align 2 → sizeof 6). C# `Promote.cs:85-124` (the refusal
    /// texts carry the `PROMOTE request` envelope name; the decoder
    /// sign-extends the byte so `NA` (-1) widens to the short -1).
    pub message PromoteRequest as "PROMOTE request" {
        fmid = 190;
        size = 6;
        fields {
            i8 mount_id_promoted @ 4,
        }
        pads {
            1 @ 5,
        }
    }
}

schema! {
    /// `FM_S_CREATE_BUCKETS` (191, `Messages.h:983-986`): the team's
    /// development/initial tech-tree masks — two `TechTreeBitMask`
    /// (`TLargeBitMask<c_ttbMax>`, `c_ttbMax = 400` → `[(400-1)/8]+1 = 50`
    /// raw bytes each, `zlib/mask.h:351`). C# `CreateBuckets.cs:42-95`.
    pub message CreateBuckets as "CREATE_BUCKETS" {
        fmid = 191;
        size = 104;
        fields {
            bytes(50) ttbm_developments @ 4,
            bytes(50) ttbm_initial @ 54,
        }
        pads {}
    }
}

impl CreateBuckets {
    /// Wire width of one `TechTreeBitMask`.
    pub const MASK_BYTES: usize = 50;
    /// `c_ttbMax` (`igc.h:578`).
    pub const TTBM_MAX: usize = 400;
}

schema! {
    /// `FM_S_PINGDATA` (194, `Messages.h:1006-1010`): one per-player
    /// latency-roster entry (the w0dk4 player-pings feature) — the `ShipID`
    /// (the terminator marker uses [`TERMINATOR`] = -1), the round-trip
    /// latency `ping` (ushort ms; the terminator carries 1) and the `loss`
    /// (ushort; always 0 in this port). C# `PingData.cs:31-77`.
    pub message PingData as "PINGDATA" {
        fmid = 194;
        size = 10;
        fields {
            i16 ship_id @ 4,
            u16 ping @ 6,
            u16 loss @ 8,
        }
        pads {}
    }
}

impl PingData {
    /// The terminator/"open window" marker's sentinel ship id.
    pub const TERMINATOR: i16 = -1;
    /// The terminator marker's sentinel ping value.
    pub const TERMINATOR_PING: u16 = 1;
}

schema! {
    /// `FM_C_REQPINGDATA` (195, `Messages.h:1012-1013`): the client's request
    /// for every connected player's latency roster — zero fields, `cbmsg = 4`.
    /// C# `ReqPingData.cs:26-51`.
    pub message ReqPingData as "REQPINGDATA" {
        fmid = 195;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_C_CHANGE_ALLIANCE` (196, `Messages.h:1017-1020`): the mission
    /// owner asks the server to change `sideID`'s alliance group to include
    /// `sideAlly` (or `NA` = -1 clears the side's alliances). C#
    /// `ChangeAlliance.cs:30-71`.
    pub message ChangeAlliance as "CHANGE_ALLIANCE" {
        fmid = 196;
        size = 8;
        fields {
            i16 side_id @ 4,
            i16 side_ally @ 6,
        }
        pads {}
    }
}

impl ChangeAlliance {
    /// The `SideID` value meaning "no alliance" (`NA` = -1).
    pub const NA: i16 = -1;
}

schema! {
    /// `FM_S_CHANGE_ALLIANCES` (197, `Messages.h:1022-1024`): the whole
    /// mission's alliance groups — `char Allies[c_cSidesMax]` (`c_cSidesMax =
    /// 6`, `igc.h:507`); slot `i` holds side `i`'s group number (0..2) or
    /// `NA` (-1, wire byte `0xFF`). Use [`ChangeAlliances::allies_signed`]
    /// for the C# `sbyte[]` view. C# `ChangeAlliances.cs:29-74`.
    pub message ChangeAlliances as "CHANGE_ALLIANCES" {
        fmid = 197;
        size = 10;
        fields {
            bytes(6) allies @ 4,
        }
        pads {}
    }
}

impl ChangeAlliances {
    /// `c_cSidesMax` (`igc.h:507`).
    pub const SIDE_ALLIES_MAX: usize = 6;
    /// The `NA` (-1) wire value for "no alliance".
    pub const NA: u8 = 0xFF;

    /// The per-side alliance values as the C# `sbyte[]` view (-1 = NA).
    pub fn allies_signed(&self) -> [i8; Self::SIDE_ALLIES_MAX] {
        std::array::from_fn(|i| self.allies[i] as i8)
    }
}

schema! {
    /// `FM_S_ASTEROID_MINED` (198, `Messages.h:1027-1031`): a He3 rock was
    /// mined — the sector, the asteroid and its remaining ore as a div-240
    /// `BytePercentage`. C# `AsteroidMined.cs:37-93`.
    pub message AsteroidMined as "ASTEROID_MINED" {
        fmid = 198;
        size = 9;
        fields {
            i16 cluster_id @ 4,
            i16 asteroid_id @ 6,
            percent bp_ore_fraction @ 8,
        }
        pads {}
    }
}

schema! {
    /// `FM_CS_HIGHLIGHT_CLUSTER` (199, `Messages.h:1033-1036`): a commander
    /// marking a sector on the map — the `SectorID` short and the 1-byte
    /// `bool` (the `TELEPORT_ACK` (102) sibling shape). C#
    /// `HighlightCluster.cs:39-79`.
    pub message HighlightCluster as "HIGHLIGHT_CLUSTER" {
        fmid = 199;
        size = 7;
        fields {
            i16 cluster_id @ 4,
            bool highlight @ 6,
        }
        pads {}
    }
}

// ── inactive, historical declarations ────────────────────────────────────

schema! {
    /// `FM_S_ASTEROID_DRAINED` (180, `Messages.h:930-933`) — **inactive**:
    /// the C# side retained the codec historically but no production
    /// producer/consumer exists at the baseline. The live native declaration
    /// is `SectorID clusterID; AsteroidID asteroidID;` (both shorts): the
    /// declared shape is the header plus those two shorts (8 B). No C# codec
    /// exists to compare against — the accounting row stays `frame-only`.
    pub message AsteroidDrained as "ASTEROID_DRAINED" {
        fmid = 180;
        size = 8;
        fields {
            i16 cluster_id @ 4,
            i16 asteroid_id @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_C_BANDWIDTH` (193) — **inactive**: the native declaration is
    /// **commented out** (`Messages.h:999-1003`, "pkk May 6th: Disabled
    /// bandwidth patch" — never compiled), so only the minimal header framing
    /// is declared, exactly like RS-H14's THREAT (131). The commented
    /// declaration's `unsigned int value` is *not* recoverable as a compiled
    /// wire layout; no C# codec exists. The accounting row stays `frame-only`.
    pub message Bandwidth as "BANDWIDTH" {
        fmid = 193;
        size = 4;
        fields {}
        pads {}
    }
}

// ── FM_S_LIGHT_SHIPS_UPDATE (175) — two var blobs ────────────────────────

schema_record! {
    /// `ServerLightShipUpdate` (`igc.h:2423-2429`, 8 B under the enclosing
    /// `pack(1)`): the "cheap" per-ship payload — id + `stateM` bitmask +
    /// four commanded `char/127` control axes. The heavy record
    /// ([`crate::wire::compact::HeavyShipUpdateRecord`]) shares these first
    /// 8 bytes. C# oracle: `LightShipUpdateEntry`
    /// (`LightShipsUpdate.cs:50-105`).
    pub record LightShipUpdateRecord as "LightShipUpdateEntry" {
        size = 8;
        fields {
            i16 ship_id @ 0,
            u16 state_m @ 2,
            ctrl yaw @ 4,
            ctrl pitch @ 5,
            ctrl roll @ 6,
            ctrl throttle @ 7,
        }
    }
}

/// `FM_S_LIGHT_SHIPS_UPDATE` (175, `Messages.h:890-893`, C#
/// `LightShipsUpdate.cs:143-240`): the server's cheap half of the periodic
/// multi-ship visibility sync — two var items and no scalar region:
/// <code>
///   0  ushort cbmsg
///   2  ushort fmid = 175
///   4  ushort ib  (inactive-turret blob)  ; FM_VAR_ITEM(rgInactiveTurretUpdates)
///   6  ushort cb                          ; packed ShipIDs (short each)
///   8  ushort ib  (light-ship blob)       ; FM_VAR_ITEM(rgLightShipUpdates)
///  10  ushort cb                          ; n × LightShipUpdateEntry(8)
///  12  blobs
/// </code>
/// The decoded view borrows both blobs; [`LightShipsUpdate::inactive_turret_ship_ids`]
/// and [`LightShipsUpdate::entries`] are the C# `short[]` / `LightShipUpdateEntry[]`
/// views. [`encode_light_ships_update`] is the typed (allocating-caller)
/// encoder; [`LightShipsUpdate::encode`] re-encodes a decoded message
/// byte-identically into the caller's buffer.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct LightShipsUpdate<'a> {
    inactive_blob: &'a [u8],
    light_blob: &'a [u8],
}

impl<'a> LightShipsUpdate<'a> {
    pub const FMID: u16 = 175;
    pub const NAME: &'static str = "LIGHT_SHIPS_UPDATE";
    /// Header + two ib/cb var pairs; no scalar fields.
    pub const FIXED_SIZE: usize = 12;

    /// Declared slots of the fixed region (for byte-level diagnostics).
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
            name: "inactive_turret_updates",
            offset: 4,
            width: 4,
            kind: Kind::VarSlot,
        },
        FieldDesc {
            name: "light_ship_updates",
            offset: 8,
            width: 4,
            kind: Kind::VarSlot,
        },
    ];

    /// The inactive-turret relay list: the `ShipID` shorts of ships whose
    /// turrets recently went inactive (`CB_ITU_VARDATA` = n × sizeof(ShipID),
    /// `FedSrv.CPP:3984`), in wire order.
    pub fn inactive_turret_ship_ids(&self) -> impl Iterator<Item = i16> + '_ {
        self.inactive_blob
            .chunks_exact(2)
            .map(|c| i16::from_le_bytes([c[0], c[1]]))
    }

    /// The per-cluster light ship records, in wire order.
    pub fn entries(&self) -> impl Iterator<Item = LightShipUpdateRecord> + '_ {
        self.light_blob
            .chunks_exact(LightShipUpdateRecord::SIZE)
            .map(LightShipUpdateRecord::read)
    }

    /// Decode with the C# check order and exact refusal messages
    /// (`LightShipsUpdate.Decode`, `LightShipsUpdate.cs:196-238`): the
    /// envelope first, then the inactive-turret blob (range, then the
    /// sizeof(ShipID)=2 stride), then the light-ship blob (range, then the
    /// 8-byte stride).
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        super::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (in_ib, in_cb) = var_item(buf, 4);
        let (li_ib, li_cb) = var_item(buf, 8);
        let inactive_blob = checked_blob(
            buf,
            in_ib,
            in_cb,
            2,
            "LIGHT_SHIPS_UPDATE inactive-turret blob",
        )?;
        let light_blob = checked_blob(
            buf,
            li_ib,
            li_cb,
            LightShipUpdateRecord::SIZE,
            "LIGHT_SHIPS_UPDATE light-ship blob",
        )?;
        Ok(Self {
            inactive_blob,
            light_blob,
        })
    }

    /// Re-encode a decoded message into `out`, byte-identically (the borrowed
    /// blobs are copied back verbatim); allocation-free.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        encode_light_ships_update_raw(self.inactive_blob, self.light_blob, out)
    }
}

fn var_item(buf: &[u8], offset: usize) -> (usize, usize) {
    (
        usize::from(u16::from_le_bytes([buf[offset], buf[offset + 1]])),
        usize::from(u16::from_le_bytes([buf[offset + 2], buf[offset + 3]])),
    )
}

/// `cb == 0` is the absent item (native `FM_VAR_REF`); otherwise the blob
/// must be in range and a whole multiple of the record width — the C# order
/// (range check first, then stride). The inactive-turret stride message names
/// `sizeof(ShipID)=2` exactly as C# does.
fn checked_blob<'a>(
    buf: &'a [u8],
    ib: usize,
    cb: usize,
    record_size: usize,
    message_prefix: &str,
) -> Result<&'a [u8], SchemaError> {
    if cb == 0 {
        return Ok(&[]);
    }
    let Some(end) = ib.checked_add(cb).filter(|&end| end <= buf.len()) else {
        return Err(SchemaError::Argument(format!(
            "{message_prefix} [{ib},{}) out of range for length {}",
            ib + cb,
            buf.len()
        )));
    };
    if !cb.is_multiple_of(record_size) {
        let stride = if record_size == 2 {
            format!("sizeof(ShipID)={record_size}")
        } else {
            format!("{record_size}")
        };
        return Err(SchemaError::Argument(format!(
            "{message_prefix} length {cb} is not a multiple of {stride}"
        )));
    }
    Ok(&buf[ib..end])
}

/// Total encoded width of a light message with `inactive` ids + `entries`.
pub fn light_ships_update_len(inactive: usize, entries: usize) -> usize {
    LightShipsUpdate::FIXED_SIZE + inactive * 2 + entries * LightShipUpdateRecord::SIZE
}

/// Encode `FM_S_LIGHT_SHIPS_UPDATE` (175) from typed parts, allocation-free.
/// Same placement as C# `LightShipsUpdate.Encode`
/// (`LightShipsUpdate.cs:163-192`): both blobs at the fixed-region end in
/// declaration order (the inactive-turret ids first), then the `ib`/`cb` and
/// `cbmsg` patches. An empty list is the absent item (`cb = 0`, `ib` still
/// the blob boundary).
pub fn encode_light_ships_update(
    inactive_ids: &[i16],
    entries: &[LightShipUpdateRecord],
    out: &mut [u8],
) -> Result<usize, SchemaError> {
    let total = light_ships_update_len(inactive_ids.len(), entries.len());
    if out.len() < total {
        return Err(SchemaError::BufferTooSmall {
            need: total,
            have: out.len(),
        });
    }
    // Build the blobs into the tail of `out` directly (no scratch buffer).
    let inactive_len = inactive_ids.len() * 2;
    let light_len = entries.len() * LightShipUpdateRecord::SIZE;
    let total = LightShipsUpdate::FIXED_SIZE + inactive_len + light_len;
    if out.len() < total {
        return Err(SchemaError::BufferTooSmall {
            need: total,
            have: out.len(),
        });
    }
    out[..total].fill(0);
    super::schema::patch_u16(out, 2, LightShipsUpdate::FMID);
    let light_ib = LightShipsUpdate::FIXED_SIZE + inactive_len;
    super::schema::patch_u16(out, 4, LightShipsUpdate::FIXED_SIZE as u16);
    super::schema::patch_u16(out, 6, inactive_len as u16);
    super::schema::patch_u16(out, 8, light_ib as u16);
    super::schema::patch_u16(out, 10, light_len as u16);
    let mut cursor = LightShipsUpdate::FIXED_SIZE;
    for id in inactive_ids {
        out[cursor..cursor + 2].copy_from_slice(&id.to_le_bytes());
        cursor += 2;
    }
    for entry in entries {
        entry.encode(&mut out[cursor..])?;
        cursor += LightShipUpdateRecord::SIZE;
    }
    debug_assert_eq!(cursor, total);
    super::schema::patch_u16(out, 0, total as u16);
    Ok(total)
}

/// Encode the borrowed blobs of a decoded message verbatim (the replay path):
/// identical bytes to [`encode_light_ships_update`] over the same values.
fn encode_light_ships_update_raw(
    inactive_blob: &[u8],
    light_blob: &[u8],
    out: &mut [u8],
) -> Result<usize, SchemaError> {
    let total = LightShipsUpdate::FIXED_SIZE + inactive_blob.len() + light_blob.len();
    if out.len() < total {
        return Err(SchemaError::BufferTooSmall {
            need: total,
            have: out.len(),
        });
    }
    out[..total].fill(0);
    super::schema::patch_u16(out, 2, LightShipsUpdate::FMID);
    let light_ib = LightShipsUpdate::FIXED_SIZE + inactive_blob.len();
    super::schema::patch_u16(out, 4, LightShipsUpdate::FIXED_SIZE as u16);
    super::schema::patch_u16(out, 6, inactive_blob.len() as u16);
    super::schema::patch_u16(out, 8, light_ib as u16);
    super::schema::patch_u16(out, 10, light_blob.len() as u16);
    out[LightShipsUpdate::FIXED_SIZE..LightShipsUpdate::FIXED_SIZE + inactive_blob.len()]
        .copy_from_slice(inactive_blob);
    out[light_ib..light_ib + light_blob.len()].copy_from_slice(light_blob);
    super::schema::patch_u16(out, 0, total as u16);
    Ok(total)
}

// ── FM_S_ASTEROIDS_UPDATE (179) — one var blob of 13-byte records ────────

schema_record! {
    /// `AsteroidState` (`Messages.h:917-925`, 13 B under `#pragma pack(push,
    /// 1)` — the pack is what collapses the default-alignment 14 to 13, and
    /// the client reads `n * sizeof(AsteroidState)` = 13 per element,
    /// `appmsg.cpp:607-612`): the asteroid id, its `CompactOrientation`
    /// (raw quaternion components), the raw remaining `ore` and the div-240
    /// health `bpFraction` (the rock's damage pool, NOT the ore fraction —
    /// `asteroidigc.h:172-174` vs `igc.h:4162`). C# oracle:
    /// `AsteroidStateEntry` (`AsteroidsUpdate.cs:139-160`).
    pub record AsteroidStateRecord as "AsteroidStateEntry" {
        size = 13;
        fields {
            i16 asteroid_id @ 0,
            u16 orientation_qa @ 2,
            i16 orientation_qx @ 4,
            i16 orientation_qy @ 6,
            i16 orientation_qz @ 8,
            i16 ore @ 10,
            percent bp_fraction @ 12,
        }
    }
}

/// `FM_S_ASTEROIDS_UPDATE` (179, `Messages.h:926-928`, C#
/// `AsteroidsUpdate.cs:184-261`): the server's periodic per-side asteroid
/// visibility/ore/health sync — one `rgAsteroidStates` var item, no explicit
/// count (the count is `cb / 13`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct AsteroidsUpdate<'a> {
    blob: &'a [u8],
}

impl<'a> AsteroidsUpdate<'a> {
    pub const FMID: u16 = 179;
    pub const NAME: &'static str = "ASTEROIDS_UPDATE";
    /// Header + one ib/cb var pair; no scalar fields.
    pub const FIXED_SIZE: usize = 8;

    /// Declared slots of the fixed region (for byte-level diagnostics).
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
            name: "asteroid_states",
            offset: 4,
            width: 4,
            kind: Kind::VarSlot,
        },
    ];

    /// The asteroid records, in wire order.
    pub fn entries(&self) -> impl Iterator<Item = AsteroidStateRecord> + '_ {
        self.blob
            .chunks_exact(AsteroidStateRecord::SIZE)
            .map(AsteroidStateRecord::read)
    }

    /// Decode with the C# check order and exact refusal messages
    /// (`AsteroidsUpdate.Decode`, `AsteroidsUpdate.cs:227-259`).
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        super::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_item(buf, 4);
        let blob = checked_blob(
            buf,
            ib,
            cb,
            AsteroidStateRecord::SIZE,
            "ASTEROIDS_UPDATE blob",
        )?;
        Ok(Self { blob })
    }

    /// Re-encode a decoded message into `out`, byte-identically; allocation-free.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        encode_asteroids_update_raw(self.blob, out)
    }
}

/// Total encoded width of an asteroid message with `entries`.
pub fn asteroids_update_len(entries: usize) -> usize {
    AsteroidsUpdate::FIXED_SIZE + entries * AsteroidStateRecord::SIZE
}

/// Encode `FM_S_ASTEROIDS_UPDATE` (179) from typed parts, allocation-free —
/// the same placement as C# `AsteroidsUpdate.Encode`
/// (`AsteroidsUpdate.cs:190-222`).
pub fn encode_asteroids_update(
    entries: &[AsteroidStateRecord],
    out: &mut [u8],
) -> Result<usize, SchemaError> {
    let total = asteroids_update_len(entries.len());
    if out.len() < total {
        return Err(SchemaError::BufferTooSmall {
            need: total,
            have: out.len(),
        });
    }
    out[..total].fill(0);
    super::schema::patch_u16(out, 2, AsteroidsUpdate::FMID);
    super::schema::patch_u16(out, 4, AsteroidsUpdate::FIXED_SIZE as u16);
    super::schema::patch_u16(out, 6, (entries.len() * AsteroidStateRecord::SIZE) as u16);
    let mut cursor = AsteroidsUpdate::FIXED_SIZE;
    for entry in entries {
        entry.encode(&mut out[cursor..])?;
        cursor += AsteroidStateRecord::SIZE;
    }
    debug_assert_eq!(cursor, total);
    super::schema::patch_u16(out, 0, total as u16);
    Ok(total)
}

fn encode_asteroids_update_raw(blob: &[u8], out: &mut [u8]) -> Result<usize, SchemaError> {
    let total = AsteroidsUpdate::FIXED_SIZE + blob.len();
    if out.len() < total {
        return Err(SchemaError::BufferTooSmall {
            need: total,
            have: out.len(),
        });
    }
    out[..total].fill(0);
    super::schema::patch_u16(out, 2, AsteroidsUpdate::FMID);
    super::schema::patch_u16(out, 4, AsteroidsUpdate::FIXED_SIZE as u16);
    super::schema::patch_u16(out, 6, blob.len() as u16);
    out[AsteroidsUpdate::FIXED_SIZE..total].copy_from_slice(blob);
    super::schema::patch_u16(out, 0, total as u16);
    Ok(total)
}

// ── FM_S_SHIP_RESET (183) — the 47-byte absolute ship record + cookie ────

schema_record! {
    /// `ServerShipUpdate` (`ServerShipUpdate.cs:30-47`, 47 B — the *absolute*
    /// sibling of the heavy record: a 4-byte `Time` and a raw 3-float
    /// position instead of the viewer-relative `CompactTime`/`CompactPosition`
    /// deltas, with the same compact orientation/velocity/turn-rates/
    /// fractions/power tail; `igc.h:2444-2460`). SHIP_RESET (183) embeds it
    /// at its offset 4 with no alignment pad.
    pub record ServerShipUpdateRecord as "ServerShipUpdate" {
        size = 47;
        fields {
            i16 ship_id @ 0,
            u16 state_m @ 2,
            ctrl yaw @ 4,
            ctrl pitch @ 5,
            ctrl roll @ 6,
            ctrl throttle @ 7,
            u32 time @ 8,
            f32x(3) position @ 12,
            orient orientation @ 24,
            vel velocity @ 32,
            turn yaw_rate @ 37,
            turn pitch_rate @ 38,
            turn roll_rate @ 39,
            fractions fractions @ 40,
            percent power @ 46,
        }
    }
}

/// `FM_S_SHIP_RESET` (183, `Messages.h:946-949`, C# `ShipReset.cs:24-60`):
/// the server's reply when it rejects a client-claimed ship pose — the
/// server's own authoritative 47-byte `ServerSingleShipUpdate` pose (no
/// alignment pad) plus the NEW `Cookie` byte the client must echo.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ShipReset {
    pub ship: ServerShipUpdateRecord,
    pub cookie: u8,
}

impl ShipReset {
    pub const FMID: u16 = 183;
    pub const NAME: &'static str = "SHIP_RESET";
    /// Header + the 47-byte record + the cookie byte.
    pub const FIXED_SIZE: usize = 52;

    /// Declared slots of the fixed region (for byte-level diagnostics).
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
            name: "ship_update",
            offset: 4,
            width: 47,
            kind: Kind::Bytes,
        },
        FieldDesc {
            name: "cookie",
            offset: 51,
            width: 1,
            kind: Kind::U8,
        },
    ];

    /// Decode with the C# envelope refusals (`ShipReset.Decode`,
    /// `ShipReset.cs:42-59`); the embedded record's own length check never
    /// fires because the envelope already guarantees the 52 bytes.
    pub fn decode(buf: &[u8]) -> Result<Self, SchemaError> {
        super::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        Ok(Self {
            ship: ServerShipUpdateRecord::read(&buf[4..51]),
            cookie: buf[51],
        })
    }

    /// Encode into the caller's buffer, allocation-free.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        super::schema::patch_u16(out, 2, Self::FMID);
        self.ship.encode(&mut out[4..51])?;
        out[51] = self.cookie;
        super::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

// ── FM_S_RELAUNCH_SHIP (192) — the loadout-tail blob ─────────────────────

/// `FM_S_RELAUNCH_SHIP` (192, `Messages.h:987-995`, C# `RelaunchShip.cs:65-196`):
/// a ship just relaunched off a carrier landing-bay — the whole `ShipLoadout`
/// (hull + mounted parts) in the `loadout` var item, then `shipID`,
/// `carrierID`, the two `Vector`s, the `CompactOrientation` and the `Cookie`:
/// <code>
///   0  ushort cbmsg
///   2  ushort fmid = 192
///   4  ushort ib  (loadout blob)   ; FM_VAR_ITEM(loadout)
///   6  ushort cb                   ; 2 + 6·nParts
///   8  ShipID shipID
///  10  ShipID carrierID
///  12  Vector position   (12, 4-aligned)
///  24  Vector velocity   (12)
///  36  CompactOrientation (8)
///  44  Cookie cookie     (1)
///  45  3 pad bytes             (round the fixed region to 4 → 48)
///  48  loadout blob = ShipLoadout (hullID) + nParts × ExpandedPartData(6)
/// </code>
/// The fixed region is the 4-aligned 48 (`sizeof(FMD_S_RELAUNCH_SHIP)`); the
/// blob reuses the RS-H10 [`ExpandedPartData`] record and the
/// [`SHIP_LOADOUT_SIZE`] head. The C# decoder refuses a `cb` that is not a
/// `ShipLoadout(2)` + whole `ExpandedPartData(6)` tail **before** reading the
/// fixed fields, then reads the blob with `Span.Slice` (the range refusal is
/// the C# `ArgumentOutOfRangeException`; `RelaunchShip.cs:139-141,171-176`).
#[derive(Debug, Clone, PartialEq)]
pub struct RelaunchShip<'a> {
    pub ship_id: i16,
    pub carrier_id: i16,
    pub position: [f32; 3],
    pub velocity: [f32; 3],
    pub orientation: crate::wire::compact::OrientationQ,
    pub cookie: u8,
    loadout_blob: &'a [u8],
}

impl<'a> RelaunchShip<'a> {
    pub const FMID: u16 = 192;
    pub const NAME: &'static str = "RELAUNCH_SHIP";
    /// Header + var slot + the fixed fields + 3 pad bytes (the 4-aligned 48).
    pub const FIXED_SIZE: usize = 48;
    /// The offset the `loadout` blob always starts at (`sizeof(FMD_S_RELAUNCH_SHIP)`).
    pub const LOADOUT_OFFSET: usize = 48;
    /// Wire width of one `ExpandedPartData` (reused from RS-H10).
    pub const PART_SIZE: usize = ExpandedPartData::SIZE;

    /// Declared slots of the fixed region (for byte-level diagnostics).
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
            name: "loadout",
            offset: 4,
            width: 4,
            kind: Kind::VarSlot,
        },
        FieldDesc {
            name: "ship_id",
            offset: 8,
            width: 2,
            kind: Kind::I16,
        },
        FieldDesc {
            name: "carrier_id",
            offset: 10,
            width: 2,
            kind: Kind::I16,
        },
        FieldDesc {
            name: "position",
            offset: 12,
            width: 12,
            kind: Kind::F32Array,
        },
        FieldDesc {
            name: "velocity",
            offset: 24,
            width: 12,
            kind: Kind::F32Array,
        },
        FieldDesc {
            name: "orientation",
            offset: 36,
            width: 8,
            kind: Kind::CompactOrientation,
        },
        FieldDesc {
            name: "cookie",
            offset: 44,
            width: 1,
            kind: Kind::U8,
        },
        FieldDesc {
            name: "pad",
            offset: 45,
            width: 3,
            kind: Kind::Pad,
        },
    ];

    /// `ShipLoadout.hullID` — the first two bytes of the loadout blob.
    pub fn hull_id(&self) -> i16 {
        i16::from_le_bytes([self.loadout_blob[0], self.loadout_blob[1]])
    }

    /// The mounted parts, in mount order.
    pub fn parts(&self) -> impl Iterator<Item = ExpandedPartData> + '_ {
        self.loadout_blob[SHIP_LOADOUT_SIZE..]
            .chunks_exact(Self::PART_SIZE)
            .map(ExpandedPartData::read)
    }

    /// Decode with the C# check order (`RelaunchShip.Decode`,
    /// `RelaunchShip.cs:135-180`): the envelope, then the loadout stride,
    /// then the fixed fields, then the blob span (the `Span.Slice` range
    /// refusal).
    pub fn decode(buf: &'a [u8]) -> Result<Self, SchemaError> {
        super::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_item(buf, 4);
        if cb < SHIP_LOADOUT_SIZE || !(cb - SHIP_LOADOUT_SIZE).is_multiple_of(Self::PART_SIZE) {
            return Err(SchemaError::Argument(format!(
                "loadout cb={cb} is not a ShipLoadout({SHIP_LOADOUT_SIZE}) + whole ExpandedPartData({}) tail",
                Self::PART_SIZE
            )));
        }
        let position = std::array::from_fn(|i| {
            f32::from_bits(u32::from_le_bytes([
                buf[12 + 4 * i],
                buf[13 + 4 * i],
                buf[14 + 4 * i],
                buf[15 + 4 * i],
            ]))
        });
        let velocity = std::array::from_fn(|i| {
            f32::from_bits(u32::from_le_bytes([
                buf[24 + 4 * i],
                buf[25 + 4 * i],
                buf[26 + 4 * i],
                buf[27 + 4 * i],
            ]))
        });
        // The blob span: `buf.Slice(vi.Ib, vi.Cb)` — the C# range refusal.
        let Some(end) = ib.checked_add(cb).filter(|&end| end <= buf.len()) else {
            return Err(SchemaError::ArgumentOutOfRange);
        };
        Ok(Self {
            ship_id: i16::from_le_bytes([buf[8], buf[9]]),
            carrier_id: i16::from_le_bytes([buf[10], buf[11]]),
            position,
            velocity,
            orientation: crate::wire::compact::OrientationQ::read(buf, 36),
            cookie: buf[44],
            loadout_blob: &buf[ib..end],
        })
    }

    /// Re-encode a decoded message into `out`, byte-identically.
    ///
    /// The parts are collected into a `Vec` (the only allocating step on this
    /// path — the C# `Encode` likewise re-walks an owned `List`); the
    /// allocation-free replay path is [`RelaunchShip::encode_raw`].
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        encode_relaunch_ship(
            self.hull_id(),
            self.ship_id,
            self.carrier_id,
            &self.position,
            &self.velocity,
            &self.orientation,
            self.cookie,
            &self.parts().collect::<Vec<_>>(),
            out,
        )
    }

    /// Re-encode a decoded message into `out`, byte-identically and with **no
    /// allocation**: the loadout blob's bytes are copied back verbatim (the
    /// typed encoder above produces the same bytes from the same values).
    pub fn encode_raw(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE + self.loadout_blob.len();
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        super::schema::patch_u16(out, 2, Self::FMID);
        super::schema::patch_u16(out, 4, Self::LOADOUT_OFFSET as u16);
        super::schema::patch_u16(out, 6, self.loadout_blob.len() as u16);
        out[8..10].copy_from_slice(&self.ship_id.to_le_bytes());
        out[10..12].copy_from_slice(&self.carrier_id.to_le_bytes());
        for (slot, component) in out[12..24].chunks_exact_mut(4).zip(self.position) {
            slot.copy_from_slice(&component.to_bits().to_le_bytes());
        }
        for (slot, component) in out[24..36].chunks_exact_mut(4).zip(self.velocity) {
            slot.copy_from_slice(&component.to_bits().to_le_bytes());
        }
        self.orientation.write(&mut out[36..44], 0);
        out[44] = self.cookie;
        out[Self::LOADOUT_OFFSET..total].copy_from_slice(self.loadout_blob);
        super::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }
}

/// Total encoded width of a relaunch message with `parts`.
pub fn relaunch_ship_len(parts: usize) -> usize {
    RelaunchShip::FIXED_SIZE + SHIP_LOADOUT_SIZE + parts * RelaunchShip::PART_SIZE
}

/// Encode `FM_S_RELAUNCH_SHIP` (192) from typed parts, allocation-free — the
/// same placement as C# `RelaunchShip.Encode` (`RelaunchShip.cs:103-137`):
/// the fixed region first (the blob's `ib` is always [`RelaunchShip::LOADOUT_OFFSET`]),
/// then the `ShipLoadout` head + parts.
#[allow(clippy::too_many_arguments)]
pub fn encode_relaunch_ship(
    hull_id: i16,
    ship_id: i16,
    carrier_id: i16,
    position: &[f32; 3],
    velocity: &[f32; 3],
    orientation: &crate::wire::compact::OrientationQ,
    cookie: u8,
    parts: &[ExpandedPartData],
    out: &mut [u8],
) -> Result<usize, SchemaError> {
    let total = relaunch_ship_len(parts.len());
    if out.len() < total {
        return Err(SchemaError::BufferTooSmall {
            need: total,
            have: out.len(),
        });
    }
    out[..total].fill(0);
    super::schema::patch_u16(out, 2, RelaunchShip::FMID);
    super::schema::patch_u16(out, 4, RelaunchShip::LOADOUT_OFFSET as u16);
    super::schema::patch_u16(
        out,
        6,
        (SHIP_LOADOUT_SIZE + parts.len() * RelaunchShip::PART_SIZE) as u16,
    );
    out[8..10].copy_from_slice(&ship_id.to_le_bytes());
    out[10..12].copy_from_slice(&carrier_id.to_le_bytes());
    for (slot, component) in out[12..24].chunks_exact_mut(4).zip(*position) {
        slot.copy_from_slice(&component.to_bits().to_le_bytes());
    }
    for (slot, component) in out[24..36].chunks_exact_mut(4).zip(*velocity) {
        slot.copy_from_slice(&component.to_bits().to_le_bytes());
    }
    orientation.write(&mut out[36..44], 0);
    out[44] = cookie;
    // 45..48 stay zero (the declared pads).
    let mut cursor = RelaunchShip::LOADOUT_OFFSET;
    out[cursor..cursor + SHIP_LOADOUT_SIZE].copy_from_slice(&hull_id.to_le_bytes());
    cursor += SHIP_LOADOUT_SIZE;
    for part in parts {
        part.encode(&mut out[cursor..])?;
        cursor += RelaunchShip::PART_SIZE;
    }
    debug_assert_eq!(cursor, total);
    super::schema::patch_u16(out, 0, total as u16);
    Ok(total)
}

// ── FM_S_CLUSTERINFO (200) — the -1-terminated fixed arrays ──────────────

/// One decoded cluster entry: its id and whether it is a home sector.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ClusterEntry {
    pub id: i16,
    pub home_sector: bool,
}

/// One decoded warp edge: source cluster id → destination cluster id.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct WarpEdge {
    pub source_cluster_id: i16,
    pub dest_cluster_id: i16,
}

/// `FM_S_CLUSTERINFO` (200, `Messages.h:1039`, C# `ClusterInfo.cs:55-183`):
/// the compact cluster-connectivity graph the reference server sends to every
/// joining bot at game start — cluster ids and warp endpoints only, no
/// positions:
/// <code>
///   0    ushort cbmsg
///   2    ushort fmid = 200
///   4    SectorID[32]    clusterIDs          (-1-terminated)
///   68   bool[32]        homeSectors         (parallel by index, NOT terminated)
///   100  SectorID[1026]  warpFromClusterIDs  (-1-terminated)
///   2152 SectorID[1026]  warpToClusterIDs    (-1-terminated)
///   = 4204 B fixed
/// </code>
/// Every short array starts at an even offset and the bool array at a
/// 1-boundary, so the struct is naturally aligned and the wire is the
/// sequential byte copy of the C++ struct. A `-1` serves both as the array
/// terminator and the empty-slot filler (native
/// `FedSrv/fsmission.cpp:4127-4163`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct ClusterInfo {
    pub cluster_ids: [i16; Self::MAX_CLUSTERS],
    pub home_sectors: [u8; Self::MAX_CLUSTERS],
    pub warp_from: [i16; Self::MAX_WARPS],
    pub warp_to: [i16; Self::MAX_WARPS],
}

impl ClusterInfo {
    pub const FMID: u16 = 200;
    pub const NAME: &'static str = "CLUSTERINFO";
    /// Width of the `clusterIDs`/`homeSectors` arrays.
    pub const MAX_CLUSTERS: usize = 32;
    /// Width of the `warpFrom`/`warpTo` arrays.
    pub const MAX_WARPS: usize = 1026;
    /// Header + 64 + 32 + 2 × 2052.
    pub const FIXED_SIZE: usize = 4 + 64 + 32 + 2 * 2052; // 4204

    /// Declared slots of the fixed region (for byte-level diagnostics).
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
            name: "cluster_ids",
            offset: 4,
            width: 64,
            kind: Kind::Bytes,
        },
        FieldDesc {
            name: "home_sectors",
            offset: 68,
            width: 32,
            kind: Kind::Bytes,
        },
        FieldDesc {
            name: "warp_from_cluster_ids",
            offset: 100,
            width: 2052,
            kind: Kind::Bytes,
        },
        FieldDesc {
            name: "warp_to_cluster_ids",
            offset: 2152,
            width: 2052,
            kind: Kind::Bytes,
        },
    ];

    /// The clusters, in wire order — `clusterIDs` walked until the `-1`
    /// terminator (or the array end), each paired with `homeSectors[i]` by
    /// index (the managed client's parse loop, `AllMessages.h:10176`). The walk
    /// STOPS at the terminator (the C# `break`), so zero-filled slots after it
    /// are never reported.
    pub fn clusters(&self) -> impl Iterator<Item = ClusterEntry> + '_ {
        (0..Self::MAX_CLUSTERS)
            .take_while(|&i| self.cluster_ids[i] != -1)
            .map(|i| ClusterEntry {
                id: self.cluster_ids[i],
                home_sector: self.home_sectors[i] != 0,
            })
    }

    /// The warp edges, in wire order — `warpFromClusterIDs` walked until the
    /// `-1` terminator (the C# `break`), paired with `warpToClusterIDs[i]` by
    /// index.
    pub fn warps(&self) -> impl Iterator<Item = WarpEdge> + '_ {
        (0..Self::MAX_WARPS)
            .take_while(|&i| self.warp_from[i] != -1)
            .map(|i| WarpEdge {
                source_cluster_id: self.warp_from[i],
                dest_cluster_id: self.warp_to[i],
            })
    }

    /// Decode with the C# envelope refusals (`ClusterInfo.Decode`,
    /// `ClusterInfo.cs:139-183`).
    pub fn decode(buf: &[u8]) -> Result<Self, SchemaError> {
        super::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let mut cluster_ids = [0i16; Self::MAX_CLUSTERS];
        for (slot, chunk) in cluster_ids.iter_mut().zip(buf[4..68].chunks_exact(2)) {
            *slot = i16::from_le_bytes([chunk[0], chunk[1]]);
        }
        let mut warp_from = [0i16; Self::MAX_WARPS];
        for (slot, chunk) in warp_from.iter_mut().zip(buf[100..2152].chunks_exact(2)) {
            *slot = i16::from_le_bytes([chunk[0], chunk[1]]);
        }
        let mut warp_to = [0i16; Self::MAX_WARPS];
        for (slot, chunk) in warp_to.iter_mut().zip(buf[2152..4204].chunks_exact(2)) {
            *slot = i16::from_le_bytes([chunk[0], chunk[1]]);
        }
        Ok(Self {
            cluster_ids,
            home_sectors: buf[68..100].try_into().expect("32 home flags"),
            warp_from,
            warp_to,
        })
    }

    /// Encode into the caller's buffer, byte-identically for a decoded
    /// message; allocation-free.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        out[..total].fill(0);
        super::schema::patch_u16(out, 2, Self::FMID);
        for (i, id) in self.cluster_ids.iter().enumerate() {
            out[4 + 2 * i..6 + 2 * i].copy_from_slice(&id.to_le_bytes());
        }
        out[68..100].copy_from_slice(&self.home_sectors);
        for (i, id) in self.warp_from.iter().enumerate() {
            out[100 + 2 * i..102 + 2 * i].copy_from_slice(&id.to_le_bytes());
        }
        for (i, id) in self.warp_to.iter().enumerate() {
            out[2152 + 2 * i..2154 + 2 * i].copy_from_slice(&id.to_le_bytes());
        }
        super::schema::patch_u16(out, 0, total as u16);
        Ok(total)
    }

    /// Build the typed message from cluster/warp lists the way C# `Encode`
    /// does (`ClusterInfo.cs:96-137`): each id into its fixed slot, then the
    /// trailing `-1`, then the zeroed remainder. A list longer than the
    /// array's usable capacity (31 clusters / 1025 warps — one slot each is
    /// the terminator) is refused with the C# `InvalidOperationException`
    /// text; the error carries the message only (the class is a port-only
    /// encode-side refusal, like the C# encoder allocating its own buffer).
    pub fn from_lists(clusters: &[ClusterEntry], warps: &[WarpEdge]) -> Result<Self, SchemaError> {
        if clusters.len() > Self::MAX_CLUSTERS - 1 {
            return Err(SchemaError::Argument(format!(
                "too many clusters for CLUSTERINFO: {} > {}",
                clusters.len(),
                Self::MAX_CLUSTERS - 1
            )));
        }
        if warps.len() > Self::MAX_WARPS - 1 {
            return Err(SchemaError::Argument(format!(
                "too many warps for CLUSTERINFO: {} > {}",
                warps.len(),
                Self::MAX_WARPS - 1
            )));
        }
        let mut message = Self {
            cluster_ids: [0; Self::MAX_CLUSTERS],
            home_sectors: [0; Self::MAX_CLUSTERS],
            warp_from: [0; Self::MAX_WARPS],
            warp_to: [0; Self::MAX_WARPS],
        };
        for (i, cluster) in clusters.iter().enumerate() {
            message.cluster_ids[i] = cluster.id;
            message.home_sectors[i] = u8::from(cluster.home_sector);
        }
        message.cluster_ids[clusters.len()] = -1;
        for (i, warp) in warps.iter().enumerate() {
            message.warp_from[i] = warp.source_cluster_id;
            message.warp_to[i] = warp.dest_cluster_id;
        }
        message.warp_from[warps.len()] = -1;
        message.warp_to[warps.len()] = -1;
        Ok(message)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wire::schema::layout_covers;

    #[test]
    fn catalog_covers_the_wire_csv_rows_for_ids_167_to_200() {
        let ids: Vec<u16> = CATALOG.iter().map(|entry| entry.id).collect();
        assert_eq!(
            ids,
            vec![
                175, 176, 177, 178, 179, 180, 181, 182, 183, 184, 185, 186, 187, 188, 189, 190,
                191, 192, 193, 194, 195, 196, 197, 198, 199, 200
            ]
        );
        assert_eq!(CATALOG.iter().filter(|entry| entry.inactive).count(), 2);
        for id in [180u16, 193] {
            assert!(
                CATALOG
                    .iter()
                    .find(|entry| entry.id == id)
                    .unwrap()
                    .inactive,
                "id {id} stays marked inactive"
            );
        }
    }

    #[test]
    fn every_declared_fixed_region_covers_itself_exactly_once() {
        let real: Vec<(u16, usize, &'static [FieldDesc])> = vec![
            (175, LightShipsUpdate::FIXED_SIZE, LightShipsUpdate::FIELDS),
            (
                176,
                crate::wire::compact::HeavyShipsUpdate::FIXED_SIZE,
                crate::wire::compact::HeavyShipsUpdate::FIELDS,
            ),
            (177, ViewCluster::FIXED_SIZE, ViewCluster::FIELDS),
            (178, BoardNack::FIXED_SIZE, BoardNack::FIELDS),
            (179, AsteroidsUpdate::FIXED_SIZE, AsteroidsUpdate::FIELDS),
            (180, AsteroidDrained::FIXED_SIZE, AsteroidDrained::FIELDS),
            (
                181,
                BuildingEffectDestroyed::FIXED_SIZE,
                BuildingEffectDestroyed::FIELDS,
            ),
            (182, RequestMoney::FIXED_SIZE, RequestMoney::FIELDS),
            (183, ShipReset::FIXED_SIZE, ShipReset::FIELDS),
            (184, RipcordRequest::FIXED_SIZE, RipcordRequest::FIELDS),
            (185, RipcordActivate::FIXED_SIZE, RipcordActivate::FIELDS),
            (186, RipcordDenied::FIXED_SIZE, RipcordDenied::FIELDS),
            (187, RipcordAborted::FIXED_SIZE, RipcordAborted::FIELDS),
            (188, WarpBomb::FIXED_SIZE, WarpBomb::FIELDS),
            (189, Promote::FIXED_SIZE, Promote::FIELDS),
            (190, PromoteRequest::FIXED_SIZE, PromoteRequest::FIELDS),
            (191, CreateBuckets::FIXED_SIZE, CreateBuckets::FIELDS),
            (192, RelaunchShip::FIXED_SIZE, RelaunchShip::FIELDS),
            (193, Bandwidth::FIXED_SIZE, Bandwidth::FIELDS),
            (194, PingData::FIXED_SIZE, PingData::FIELDS),
            (195, ReqPingData::FIXED_SIZE, ReqPingData::FIELDS),
            (196, ChangeAlliance::FIXED_SIZE, ChangeAlliance::FIELDS),
            (197, ChangeAlliances::FIXED_SIZE, ChangeAlliances::FIELDS),
            (198, AsteroidMined::FIXED_SIZE, AsteroidMined::FIELDS),
            (199, HighlightCluster::FIXED_SIZE, HighlightCluster::FIELDS),
            (200, ClusterInfo::FIXED_SIZE, ClusterInfo::FIELDS),
        ];
        assert_eq!(real.len(), CATALOG.len());
        for (id, size, fields) in &real {
            layout_covers(*size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        }
    }

    #[test]
    fn record_strides_match_the_native_sizes() {
        assert_eq!(LightShipUpdateRecord::SIZE, 8); // igc.h:2423-2429
        assert_eq!(AsteroidStateRecord::SIZE, 13); // Messages.h:917-925, pack(1)
        assert_eq!(ServerShipUpdateRecord::SIZE, 47); // ServerShipUpdate.cs:33
        assert_eq!(ExpandedPartData::SIZE, 6); // igc.h:1687-1690
        assert_eq!(SHIP_LOADOUT_SIZE, 2);
        assert_eq!(ClusterInfo::FIXED_SIZE, 4204);
        assert_eq!(ClusterInfo::MAX_CLUSTERS * 2, 64);
        assert_eq!(ClusterInfo::MAX_CLUSTERS, 32);
        assert_eq!(ClusterInfo::MAX_WARPS * 2, 2052);
    }
}
