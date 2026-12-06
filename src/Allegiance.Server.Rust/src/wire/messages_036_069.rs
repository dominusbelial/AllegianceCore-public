//! Wire messages **36–69** (RS-H12), both directions, declared with
//! [`crate::schema!`] / [`crate::schema_record!`] and proven against the
//! independent C# oracle in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids36_69`).
//!
//! | id | message | codec | shape | C# | native |
//! | --- | --- | --- | --- | --- | --- |
//! | 36 | URLROOT | [`UrlRoot`] | 8 B + raw blob, **inactive** (no C# codec — historical shape only) | — (no codec) | `Messages.h:286-288` |
//! | 37 | MISSION_STAGE | [`MissionStage`] | 8 B | `MissionStage.cs:33` | `Messages.h:290-292` |
//! | 38 | MISSIONDEF | [`MissionDef`] | 864 B = embedded 252 B `MissionParams` + description + cookie/owner/stage + server name/addr + per-side arrays | `MissionDef.cs:54` | `Messages.h:294-318` |
//! | 39 | POSITIONREQ | [`PositionReq`] | 6 B | `PositionReq.cs:27` | `Messages.h:320-323` |
//! | 40 | POSITIONREQ | [`PositionReqBroadcast`] | 8 B | `PositionReqBroadcast.cs:30` | `Messages.h:325-329` |
//! | 41 | POSITIONACK | [`PositionAck`] | 10 B (bool + tail pad) | `PositionAck.cs:33` | `Messages.h:331-336` |
//! | 42 | DELPOSITIONREQ | [`DelPositionReq`] | 12 B (4-byte reason enum) | `DelPositionReq.cs:30` | `Messages.h:366-370` |
//! | 43 | LOCK_LOBBY | [`LockLobby`] | 6 B (bool + tail pad) | `LockLobby.cs:25` | `Messages.h:372-374` |
//! | 44 | LOCK_SIDES | [`LockSides`] | 6 B (bool + tail pad) | `LockSides.cs:27` | `Messages.h:376-378` |
//! | 45 | PLAYER_READY | [`PlayerReady`] | 8 B (bool, pad, ship id) | `PlayerReady.cs:32` | `Messages.h:380-384` |
//! | 46 | TEAM_READY | [`TeamReady`] | 8 B (side id, bool, pad) | `TeamReady.cs:27` | `Messages.h:386-390` |
//! | 47 | FORCE_TEAM_READY | [`ForceTeamReady`] | 8 B (side id, bool, pad) | `ForceTeamReady.cs:31` | `Messages.h:392-397` |
//! | 48 | DOCKED | [`DockedClient`] | 6 B | `Docked.cs:31` | `Messages.h:399-405` |
//! | 51 | CHANGE_TEAM_CIV | [`ChangeTeamCiv`] | 10 B (two shorts + bool + pad) | `ChangeTeamCiv.cs:38` | `Messages.h:407-411` |
//! | 52 | AUTO_ACCEPT | [`AutoAccept`] | 8 B (side id, bool, pad) | `AutoAccept.cs:35` | `Messages.h:413-416` |
//! | 57 | STATIONS_UPDATE | [`StationsUpdate`] | 8 B + `StationState`[4] blob (count implicit) | `StationsUpdate.cs:105` | `Messages.h:418-426` |
//! | 58 | STATION_CAPTURE | [`StationCapture`] | 12 B (four shorts) | `StationCapture.cs:38` | `Messages.h:429-434` |
//! | 59 | STATION_DESTROYED | [`StationDestroyed`] | 8 B (two shorts) | `StationDestroyed.cs:32` | `Messages.h:436-439` |
//! | 60 | MONEY_CHANGE | [`MoneyChange`] | 12 B (money + two ship ids) | `MoneyChange.cs:43` | `Messages.h:441-445` |
//! | 61 | DOCKED | [`DockedNotify`] | 6 B | `DockedNotify.cs:30` | `Messages.h:448-450` |
//! | 62 | GAME_OVER | [`GameOver`] | 372 B = var item + 6 × 60 B `SideEndgameInfo` + winner/sides/pods | `GameOver.cs:188` | `Messages.h:453-472` |
//! | 63 | GAME_OVER_PLAYERS | [`GameOverPlayers`] | 8 B + 60 B per-player records (count implicit) | `GameOverPlayers.cs:183` | `Messages.h:475-489` |
//! | 64 | BUCKET_DONATE | [`BucketDonate`] | 12 B (money + bucket id + 2 tail pad) | `BucketDonate.cs:43` | `Messages.h:488-491` |
//! | 65 | BUCKET_STATUS | [`BucketStatus`] | 20 B (two interior/trailing pads) | `BucketStatus.cs:43` | `Messages.h:493-498` |
//! | 67 | PLAYER_DONATE | [`PlayerDonate`] | 12 B (money + ship id + 2 tail pad) | `PlayerDonate.cs:44` | `Messages.h:527-530` |
//! | 68 | SIDE_INACTIVE | [`SideInactive`] | 10 B (side id + three bools + pad) | `SideInactive.cs:45` | `Messages.h:532-536` |
//!
//! Ids 49, 50, 53–56 and 66 do not exist in the native table
//! (`FedMessageDumper.cs:14-56`, `Messages.h`) — they are not FedMessage ids
//! and carry no row in `wire.csv`. ID 26 EXPORT is RS-H11.
//!
//! Every fixed region is declared explicitly (with its alignment padding), so
//! [`crate::wire::schema::layout_covers`] proves each declaration accounts for
//! every byte exactly once. Shapes the plain engine cannot express — the
//! `MISSIONDEF` exact-length envelope and its `WriteFixedString` rewrite, the
//! `POSITIONREQ(39)`/`POSITIONREQ(40)` mismatched refusal texts, the stride
//! checks of `STATIONS_UPDATE`/`GAME_OVER_PLAYERS` and the NUL-terminated
//! `GAME_OVER` reason blob — are hand-written around the declarations, reusing
//! [`super::schema`]'s checked helpers so the envelope refusals are the same
//! code path.

use crate::schema;
use crate::schema_record;
use crate::wire::messages_001_035::{CatalogEntry, Direction};
use crate::wire::schema::{FieldDesc, Kind, SchemaError};
use std::borrow::Cow;

/// `wire.csv`'s `owning_rs_h = RS-H12` rows for ids 36–69, in id order.
pub const CATALOG: &[CatalogEntry] = &[
    CatalogEntry {
        id: 36,
        name: "URLROOT",
        direction: Direction::Neither,
        inactive: true,
        fixed_size: UrlRoot::FIXED_SIZE,
        csharp: "(no codec — historical declaration only)",
        native: "src/Inc/Messages.h:286-288",
    },
    CatalogEntry {
        id: 37,
        name: "MISSION_STAGE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: MissionStage::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/MissionStage.cs",
        native: "src/Inc/Messages.h:290-292",
    },
    CatalogEntry {
        id: 38,
        name: "MISSIONDEF",
        direction: Direction::Server,
        inactive: false,
        fixed_size: MissionDef::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/MissionDef.cs",
        native: "src/Inc/Messages.h:294-318",
    },
    CatalogEntry {
        id: 39,
        name: "POSITIONREQ",
        direction: Direction::Client,
        inactive: false,
        fixed_size: PositionReq::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/PositionReq.cs",
        native: "src/Inc/Messages.h:320-323",
    },
    CatalogEntry {
        id: 40,
        name: "POSITIONREQ",
        direction: Direction::Server,
        inactive: false,
        fixed_size: PositionReqBroadcast::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/PositionReqBroadcast.cs",
        native: "src/Inc/Messages.h:325-329",
    },
    CatalogEntry {
        id: 41,
        name: "POSITIONACK",
        direction: Direction::Client,
        inactive: false,
        fixed_size: PositionAck::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/PositionAck.cs",
        native: "src/Inc/Messages.h:331-336",
    },
    CatalogEntry {
        id: 42,
        name: "DELPOSITIONREQ",
        direction: Direction::Both,
        inactive: false,
        fixed_size: DelPositionReq::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/DelPositionReq.cs",
        native: "src/Inc/Messages.h:366-370",
    },
    CatalogEntry {
        id: 43,
        name: "LOCK_LOBBY",
        direction: Direction::Both,
        inactive: false,
        fixed_size: LockLobby::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/LockLobby.cs",
        native: "src/Inc/Messages.h:372-374",
    },
    CatalogEntry {
        id: 44,
        name: "LOCK_SIDES",
        direction: Direction::Both,
        inactive: false,
        fixed_size: LockSides::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/LockSides.cs",
        native: "src/Inc/Messages.h:376-378",
    },
    CatalogEntry {
        id: 45,
        name: "PLAYER_READY",
        direction: Direction::Both,
        inactive: false,
        fixed_size: PlayerReady::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/PlayerReady.cs",
        native: "src/Inc/Messages.h:380-384",
    },
    CatalogEntry {
        id: 46,
        name: "TEAM_READY",
        direction: Direction::Server,
        inactive: false,
        fixed_size: TeamReady::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/TeamReady.cs",
        native: "src/Inc/Messages.h:386-390",
    },
    CatalogEntry {
        id: 47,
        name: "FORCE_TEAM_READY",
        direction: Direction::Both,
        inactive: false,
        fixed_size: ForceTeamReady::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ForceTeamReady.cs",
        native: "src/Inc/Messages.h:392-397",
    },
    CatalogEntry {
        id: 48,
        name: "DOCKED",
        direction: Direction::Client,
        inactive: false,
        fixed_size: DockedClient::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Docked.cs",
        native: "src/Inc/Messages.h:399-405",
    },
    CatalogEntry {
        id: 51,
        name: "CHANGE_TEAM_CIV",
        direction: Direction::Both,
        inactive: false,
        fixed_size: ChangeTeamCiv::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/ChangeTeamCiv.cs",
        native: "src/Inc/Messages.h:407-411",
    },
    CatalogEntry {
        id: 52,
        name: "AUTO_ACCEPT",
        direction: Direction::Both,
        inactive: false,
        fixed_size: AutoAccept::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/AutoAccept.cs",
        native: "src/Inc/Messages.h:413-416",
    },
    CatalogEntry {
        id: 57,
        name: "STATIONS_UPDATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: StationsUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/StationsUpdate.cs",
        native: "src/Inc/Messages.h:418-426",
    },
    CatalogEntry {
        id: 58,
        name: "STATION_CAPTURE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: StationCapture::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/StationCapture.cs",
        native: "src/Inc/Messages.h:429-434",
    },
    CatalogEntry {
        id: 59,
        name: "STATION_DESTROYED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: StationDestroyed::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/StationDestroyed.cs",
        native: "src/Inc/Messages.h:436-439",
    },
    CatalogEntry {
        id: 60,
        name: "MONEY_CHANGE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: MoneyChange::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/MoneyChange.cs",
        native: "src/Inc/Messages.h:441-445",
    },
    CatalogEntry {
        id: 61,
        name: "DOCKED",
        direction: Direction::Server,
        inactive: false,
        fixed_size: DockedNotify::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/DockedNotify.cs",
        native: "src/Inc/Messages.h:448-450",
    },
    CatalogEntry {
        id: 62,
        name: "GAME_OVER",
        direction: Direction::Server,
        inactive: false,
        fixed_size: GameOver::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/GameOver.cs",
        native: "src/Inc/Messages.h:453-472",
    },
    CatalogEntry {
        id: 63,
        name: "GAME_OVER_PLAYERS",
        direction: Direction::Server,
        inactive: false,
        fixed_size: GameOverPlayers::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/GameOverPlayers.cs",
        native: "src/Inc/Messages.h:475-489",
    },
    CatalogEntry {
        id: 64,
        name: "BUCKET_DONATE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: BucketDonate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/BucketDonate.cs",
        native: "src/Inc/Messages.h:488-491",
    },
    CatalogEntry {
        id: 65,
        name: "BUCKET_STATUS",
        direction: Direction::Server,
        inactive: false,
        fixed_size: BucketStatus::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/BucketStatus.cs",
        native: "src/Inc/Messages.h:493-498",
    },
    CatalogEntry {
        id: 67,
        name: "PLAYER_DONATE",
        direction: Direction::Client,
        inactive: false,
        fixed_size: PlayerDonate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/PlayerDonate.cs",
        native: "src/Inc/Messages.h:527-530",
    },
    CatalogEntry {
        id: 68,
        name: "SIDE_INACTIVE",
        direction: Direction::Both,
        inactive: false,
        fixed_size: SideInactive::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SideInactive.cs",
        native: "src/Inc/Messages.h:532-536",
    },
];

// ── 36 URLROOT (inactive: historical shape only) ──────────────────────────

schema! {
    /// `FM_S_URLROOT` (36, `Messages.h:286-288`): one `FM_VAR_ITEM(UrlRoot)`
    /// — the download URL the client should fetch updates from. **Inactive**:
    /// dead in native (`NotSupportedFedMsgs.cs`: a real client receive-handler
    /// exists, zero senders anywhere) and C# has no codec, so this is the
    /// declared historical framing shape only (header + one raw var slot).
    pub message UrlRoot as "URLROOT" {
        fmid = 36;
        size = 8;
        fields {}
        pads {}
        var {
            blob url_root @ 4,
        }
    }
}

// ── fixed-shape messages ──────────────────────────────────────────────────

schema! {
    /// `FM_S_MISSION_STAGE` (37, `Messages.h:290-292`): one `STAGE` enum
    /// (4-byte int, `AGCIDL.idl:480`). C# `MissionStage.cs:33-79`.
    pub message MissionStage as "MISSION_STAGE" {
        fmid = 37;
        size = 8;
        fields {
            i32 stage @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_C_POSITIONACK` (41, `Messages.h:331-336`): `ShipID`, `SideID`,
    /// `bool fAccepted` and one align-2 tail pad. C# `PositionAck.cs:33-89`.
    pub message PositionAck as "POSITIONACK" {
        fmid = 41;
        size = 10;
        fields {
            i16 ship_id @ 4,
            i16 side_id @ 6,
            bool f_accepted @ 8,
        }
        pads {
            1 @ 9,
        }
    }
}

schema! {
    /// `FM_CS_DELPOSITIONREQ` (42, `Messages.h:366-370`): `ShipID`, `SideID`
    /// and the 4-byte `DelPositionReqReason` enum (`Messages.h:338-364`).
    /// C# `DelPositionReq.cs:30-77`.
    pub message DelPositionReq as "DELPOSITIONREQ" {
        fmid = 42;
        size = 12;
        fields {
            i16 ship_id @ 4,
            i16 side_id @ 6,
            i32 reason @ 8,
        }
        pads {}
    }
}

schema! {
    /// `FM_CS_LOCK_LOBBY` (43, `Messages.h:372-374`): one `bool fLock` with
    /// one align-2 tail pad. C# `LockLobby.cs:25-67`.
    pub message LockLobby as "LOCK_LOBBY" {
        fmid = 43;
        size = 6;
        fields {
            bool f_lock @ 4,
        }
        pads {
            1 @ 5,
        }
    }
}

schema! {
    /// `FM_CS_LOCK_SIDES` (44, `Messages.h:376-378`): one `bool fLock` with
    /// one align-2 tail pad — the sibling of [`LockLobby`]. C#
    /// `LockSides.cs:27-69`.
    pub message LockSides as "LOCK_SIDES" {
        fmid = 44;
        size = 6;
        fields {
            bool f_lock @ 4,
        }
        pads {
            1 @ 5,
        }
    }
}

schema! {
    /// `FM_CS_PLAYER_READY` (45, `Messages.h:380-384`): `bool fReady`, one
    /// align byte, then the ready player's `ShipID`. C# `PlayerReady.cs:32-88`.
    pub message PlayerReady as "PLAYER_READY" {
        fmid = 45;
        size = 8;
        fields {
            bool f_ready @ 4,
            i16 ship_id @ 6,
        }
        pads {
            1 @ 5,
        }
    }
}

schema! {
    /// `FM_S_TEAM_READY` (46, `Messages.h:386-390`): `SideID`, `bool fReady`
    /// and one align-2 tail pad. C# `TeamReady.cs:27-77`.
    pub message TeamReady as "TEAM_READY" {
        fmid = 46;
        size = 8;
        fields {
            i16 side_id @ 4,
            bool f_ready @ 6,
        }
        pads {
            1 @ 7,
        }
    }
}

schema! {
    /// `FM_CS_FORCE_TEAM_READY` (47, `Messages.h:392-397`): `SideID`,
    /// `bool fForceReady` and one align-2 tail pad. C#
    /// `ForceTeamReady.cs:31-85`.
    pub message ForceTeamReady as "FORCE_TEAM_READY" {
        fmid = 47;
        size = 8;
        fields {
            i16 side_id @ 4,
            bool f_force_ready @ 6,
        }
        pads {
            1 @ 7,
        }
    }
}

schema! {
    /// `FM_C_DOCKED` (48, `Messages.h:399-405`): one `StationID` short
    /// (`NA = -1` is the undock announce this port understands; the dock
    /// request half is obsolete and not ported). C# `Docked.cs:31-75`.
    pub message DockedClient as "DOCKED" {
        fmid = 48;
        size = 6;
        fields {
            i16 station_id @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_CS_CHANGE_TEAM_CIV` (51, `Messages.h:407-411`): `SideID`, `CivID`
    /// and the random-faction `bool random` with one align-2 tail pad. C#
    /// `ChangeTeamCiv.cs:38-100`.
    pub message ChangeTeamCiv as "CHANGE_TEAM_CIV" {
        fmid = 51;
        size = 10;
        fields {
            i16 side_id @ 4,
            i16 civ_id @ 6,
            bool random @ 8,
        }
        pads {
            1 @ 9,
        }
    }
}

schema! {
    /// `FM_CS_AUTO_ACCEPT` (52, `Messages.h:413-416`): `SideID` (may be `NA`
    /// for the mission-owner variant), `bool fAutoAccept` and one align-2 tail
    /// pad. C# `AutoAccept.cs:35-93`.
    pub message AutoAccept as "AUTO_ACCEPT" {
        fmid = 52;
        size = 8;
        fields {
            i16 side_id @ 4,
            bool f_auto_accept @ 6,
        }
        pads {
            1 @ 7,
        }
    }
}

schema! {
    /// `FM_S_STATION_CAPTURE` (58, `Messages.h:429-434`): `StationID`,
    /// `sidOld`, `sidNew` and the capturing `shipIDCredit` — four shorts
    /// back-to-back, no alignment gap. C# `StationCapture.cs:38-95`.
    pub message StationCapture as "STATION_CAPTURE" {
        fmid = 58;
        size = 12;
        fields {
            i16 station_id @ 4,
            i16 sid_old @ 6,
            i16 sid_new @ 8,
            i16 ship_id_credit @ 10,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_STATION_DESTROYED` (59, `Messages.h:436-439`): `StationID` and
    /// the credited `launcher` ship id (`NA = -1` when the launcher is not a
    /// ship). C# `StationDestroyed.cs:32-79`.
    pub message StationDestroyed as "STATION_DESTROYED" {
        fmid = 59;
        size = 8;
        fields {
            i16 station_id @ 4,
            i16 launcher @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_MONEY_CHANGE` (60, `Messages.h:441-445`): `Money` (int32),
    /// `sidTo` and `sidFrom` (both `ShipID`; `NA` marks a server-initiated
    /// change). C# `MoneyChange.cs:43-105`.
    pub message MoneyChange as "MONEY_CHANGE" {
        fmid = 60;
        size = 12;
        fields {
            i32 d_money @ 4,
            i16 sid_to @ 8,
            i16 sid_from @ 10,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_DOCKED` (61, `Messages.h:448-450`): the docking player's
    /// `StationID` — the wire trigger that resolves the client's
    /// `ship.GetStation()`. Both C# refusal texts carry the "(61)" marker, so
    /// the declaration's envelope name is `DOCKED(61)`. C#
    /// `DockedNotify.cs:30-72`.
    pub message DockedNotify as "DOCKED(61)" {
        fmid = 61;
        size = 6;
        fields {
            i16 station_id @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_C_BUCKET_DONATE` (64, `Messages.h:488-491`): `Money` and the team
    /// `BucketID` short, then two trailing pad bytes (native `sizeof` rounds to
    /// the `Money` long's 4-alignment). C# `BucketDonate.cs:43-90`.
    pub message BucketDonate as "BUCKET_DONATE" {
        fmid = 64;
        size = 12;
        fields {
            i32 money_given @ 4,
            i16 i_bucket @ 8,
        }
        pads {
            2 @ 10,
        }
    }
}

schema! {
    /// `FM_S_BUCKET_STATUS` (65, `Messages.h:493-498`): `DWORD timeTotal`,
    /// `SideID` (2-byte, then a 2-byte interior pad before the 4-aligned
    /// `Money`), `moneyTotal`, `BucketID` and a 2-byte trailing pad — 20 bytes
    /// under default MSVC packing. C# `BucketStatus.cs:43-100`.
    pub message BucketStatus as "BUCKET_STATUS" {
        fmid = 65;
        size = 20;
        fields {
            u32 time_total @ 4,
            i16 side_id @ 8,
            i32 money_total @ 12,
            i16 i_bucket @ 16,
        }
        pads {
            2 @ 10,
            2 @ 18,
        }
    }
}

schema! {
    /// `FM_C_PLAYER_DONATE` (67, `Messages.h:527-530`): `Money` and the
    /// recipient `ShipID`, then two trailing pad bytes (the `SetMoney` shape).
    /// C# `PlayerDonate.cs:44-88`.
    pub message PlayerDonate as "PLAYER_DONATE" {
        fmid = 67;
        size = 12;
        fields {
            i32 money_given @ 4,
            i16 ship_id @ 8,
        }
        pads {
            2 @ 10,
        }
    }
}

schema! {
    /// `FM_CS_SIDE_INACTIVE` (68, `Messages.h:532-536`): `SideID`, the
    /// `bActive` toggle and the server-reply `bChangeAET`/`bAET` AllowEmptyTeams
    /// flags, with one align-2 tail pad. C# `SideInactive.cs:45-100`.
    pub message SideInactive as "SIDE_INACTIVE" {
        fmid = 68;
        size = 10;
        fields {
            i16 side_id @ 4,
            bool b_active @ 6,
            bool b_change_aet @ 7,
            bool b_aet @ 8,
        }
        pads {
            1 @ 9,
        }
    }
}

// ── 39/40 POSITIONREQ: mismatched refusal texts ───────────────────────────

schema! {
    /// `FM_C_POSITIONREQ` (39, `Messages.h:320-323`): one `SideID` short.
    /// The C# length refusal carries the "(39)" marker while its `fmid`
    /// refusal does not, so the wrapper below reproduces both texts. C#
    /// `PositionReq.cs:27-70`.
    pub message PositionReqBody as "POSITIONREQ" {
        fmid = 39;
        size = 6;
        fields {
            i16 side_id @ 4,
        }
        pads {}
    }
}

/// `FM_C_POSITIONREQ` (39). The C# decoder's length refusal is
/// `POSITIONREQ(39) needs >= 6 bytes, got {n}` while its envelope refusals
/// name the message plainly (`PositionReq.cs:52-64`), so the length check is
/// hand-written and the rest goes through [`crate::wire::schema::check_envelope`].
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct PositionReq {
    pub body: PositionReqBody,
}

impl PositionReq {
    pub const FMID: u16 = PositionReqBody::FMID;
    pub const NAME: &'static str = PositionReqBody::NAME;
    pub const FIXED_SIZE: usize = PositionReqBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = PositionReqBody::FIELDS;

    /// The side the player requests (`SideID`).
    pub fn side_id(&self) -> i16 {
        self.body.side_id
    }

    pub fn decode(buf: &[u8]) -> Result<PositionReq, SchemaError> {
        if buf.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "POSITIONREQ(39) needs >= {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        Ok(PositionReq {
            body: PositionReqBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

schema! {
    /// `FM_S_POSITIONREQ` (40, `Messages.h:325-329`): the requesting
    /// `ShipID` and the side it wants — two shorts back-to-back. The C# length
    /// refusal carries the "(40)" marker. C# `PositionReqBroadcast.cs:30-75`.
    pub message PositionReqBroadcastBody as "POSITIONREQ" {
        fmid = 40;
        size = 8;
        fields {
            i16 ship_id @ 4,
            i16 side_id @ 6,
        }
        pads {}
    }
}

/// `FM_S_POSITIONREQ` (40) — the server's pending side-join broadcast. The
/// length refusal is `POSITIONREQ(40) needs >= 8 bytes, got {n}`
/// (`PositionReqBroadcast.cs:57-69`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct PositionReqBroadcast {
    pub body: PositionReqBroadcastBody,
}

impl PositionReqBroadcast {
    pub const FMID: u16 = PositionReqBroadcastBody::FMID;
    pub const NAME: &'static str = PositionReqBroadcastBody::NAME;
    pub const FIXED_SIZE: usize = PositionReqBroadcastBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = PositionReqBroadcastBody::FIELDS;

    /// The requesting ship's id.
    pub fn ship_id(&self) -> i16 {
        self.body.ship_id
    }

    /// The side the request is for.
    pub fn side_id(&self) -> i16 {
        self.body.side_id
    }

    pub fn decode(buf: &[u8]) -> Result<PositionReqBroadcast, SchemaError> {
        if buf.len() < Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "POSITIONREQ(40) needs >= {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        Ok(PositionReqBroadcast {
            body: PositionReqBroadcastBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 57 STATIONS_UPDATE ────────────────────────────────────────────────────

schema_record! {
    /// Native `StationState` (`Messages.h:418-423`, 4 bytes): `StationID`,
    /// two div-240 `BytePercentage` fractions.
    pub record StationState as "StationState" {
        size = 4;
        fields {
            i16 station_id @ 0,
            u8 bp_hull_fraction @ 2,
            u8 bp_shield_fraction @ 3,
        }
    }
}

schema! {
    /// `FM_S_STATIONS_UPDATE` (57, `Messages.h:425-427`): one raw
    /// `rgStationStates` var item — no explicit count field; the count is the
    /// blob length over the 4-byte record stride. C# `StationsUpdate.cs:105-175`.
    pub message StationsUpdateBody as "STATIONS_UPDATE" {
        fmid = 57;
        size = 8;
        fields {}
        pads {}
        var {
            blob entries @ 4,
        }
    }
}

/// `FM_S_STATIONS_UPDATE` (57). The C# decoder refuses a blob span outside the
/// message or a length that is not a whole `StationState` count, in that order
/// (`StationsUpdate.cs:150-168`).
#[derive(Debug, Clone, PartialEq)]
pub struct StationsUpdate<'a> {
    pub body: StationsUpdateBody<'a>,
}

impl<'a> StationsUpdate<'a> {
    pub const FMID: u16 = StationsUpdateBody::FMID;
    pub const NAME: &'static str = StationsUpdateBody::NAME;
    pub const FIXED_SIZE: usize = StationsUpdateBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = StationsUpdateBody::FIELDS;
    /// Wire width of one `StationState` record.
    pub const ENTRY_SIZE: usize = StationState::SIZE;

    /// The decoded entries, in blob order.
    pub fn entries(&self) -> impl Iterator<Item = StationState> + '_ {
        self.body
            .entries
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(Self::ENTRY_SIZE)
            .map(StationState::read)
    }

    /// Decode with the C# checks in C# order (`StationsUpdate.cs:143-172`):
    /// the envelope first, then the var-item span/stride checks.
    pub fn decode(buf: &'a [u8]) -> Result<StationsUpdate<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        if cb != 0 {
            if ib.checked_add(cb).is_none_or(|end| end > buf.len()) {
                return Err(SchemaError::Argument(format!(
                    "STATIONS_UPDATE blob [{ib},{}) out of range for length {}",
                    ib + cb,
                    buf.len()
                )));
            }
            if cb % Self::ENTRY_SIZE != 0 {
                return Err(SchemaError::Argument(format!(
                    "STATIONS_UPDATE blob length {cb} is not a multiple of {}",
                    Self::ENTRY_SIZE
                )));
            }
        }
        Ok(StationsUpdate {
            body: StationsUpdateBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 62 GAME_OVER ──────────────────────────────────────────────────────────

schema_record! {
    /// Native `SideEndgameInfo` (`Messages.h:453-464`, 60 bytes under MSVC
    /// default alignment): `char sideName[25]`, 1 align byte, `CivID`, the
    /// 16-byte RGBA float `Color`, seven `short` counters and a 2-byte tail
    /// pad. The pads (25 and 58..60) are part of the array stride.
    pub record SideEndgameInfo as "SideEndgameInfo" {
        size = 60;
        fields {
            bytes(25) side_name @ 0,
            i16 civ_id @ 26,
            f32 color_r @ 28,
            f32 color_g @ 32,
            f32 color_b @ 36,
            f32 color_a @ 40,
            i16 c_kills @ 44,
            i16 c_deaths @ 46,
            i16 c_ejections @ 48,
            i16 c_base_kills @ 50,
            i16 c_base_captures @ 52,
            i16 c_flags @ 54,
            i16 c_artifacts @ 56,
        }
    }
}

/// The declared field table of the [`GameOver`] fixed region (372 B): header,
/// the reason var slot, six 60-byte records (name, align pad, civ id, color,
/// seven counters, tail pad) and the winner/sides/pods trio. Built once by a
/// const fn so the six records stay in lock-step with [`SideEndgameInfo`].
const fn build_game_over_fields() -> [FieldDesc; 78] {
    let mut fields = [FieldDesc {
        name: "",
        offset: 0,
        width: 0,
        kind: Kind::U8,
    }; 78];
    fields[0] = FieldDesc {
        name: "cbmsg",
        offset: 0,
        width: 2,
        kind: Kind::CbMsg,
    };
    fields[1] = FieldDesc {
        name: "fmid",
        offset: 2,
        width: 2,
        kind: Kind::Fmid,
    };
    fields[2] = FieldDesc {
        name: "gameover_message",
        offset: 4,
        width: 4,
        kind: Kind::VarSlot,
    };
    const NAMES: [&str; 12] = [
        "side_name",
        "pad",
        "civ_id",
        "color",
        "c_kills",
        "c_deaths",
        "c_ejections",
        "c_base_kills",
        "c_base_captures",
        "c_flags",
        "c_artifacts",
        "pad",
    ];
    const WIDTHS: [u16; 12] = [25, 1, 2, 16, 2, 2, 2, 2, 2, 2, 2, 2];
    const OFFSETS: [u16; 12] = [0, 25, 26, 28, 44, 46, 48, 50, 52, 54, 56, 58];
    const KINDS: [Kind; 12] = [
        Kind::Bytes,
        Kind::Pad,
        Kind::I16,
        Kind::F32Array,
        Kind::I16,
        Kind::I16,
        Kind::I16,
        Kind::I16,
        Kind::I16,
        Kind::I16,
        Kind::I16,
        Kind::Pad,
    ];
    let mut i = 3;
    let mut record = 0usize;
    while record < 6 {
        let base = (8 + record * SideEndgameInfo::SIZE) as u16;
        let mut f = 0;
        while f < 12 {
            fields[i] = FieldDesc {
                name: NAMES[f],
                offset: base + OFFSETS[f],
                width: WIDTHS[f],
                kind: KINDS[f],
            };
            i += 1;
            f += 1;
        }
        record += 1;
    }
    fields[i] = FieldDesc {
        name: "side_winner",
        offset: 368,
        width: 2,
        kind: Kind::I16,
    };
    fields[i + 1] = FieldDesc {
        name: "num_sides",
        offset: 370,
        width: 1,
        kind: Kind::U8,
    };
    fields[i + 2] = FieldDesc {
        name: "eject_pods",
        offset: 371,
        width: 1,
        kind: Kind::Bool,
    };
    fields
}

/// `FM_S_GAME_OVER` (62): the end-of-mission announcement — a
/// NUL-terminated `szGameoverMessage` var item, the fixed `rgSides[6]` array
/// of 60-byte [`SideEndgameInfo`] records, the winning side, the side count and
/// the eject-pods flag. C# `GameOver.cs:188-325`.
///
/// The message is hand-written because the reason blob is not a raw item: the
/// C# decoder chomps *every* trailing NUL of the blob and the encoder writes
/// the (capped) string plus exactly one NUL, so an absent item (`cb = 0`)
/// re-encodes as `cb = 1` and a 25-char name without NUL re-encodes with the
/// NUL inserted — both byte behaviours are reproduced here.
#[derive(Debug, Clone, PartialEq)]
pub struct GameOver<'a> {
    /// The six side records in side-id order (names as decoded, zero-chomped
    /// on encode by the `WriteFixedName` rule).
    pub sides: [SideEndgameInfo; 6],
    /// `szGameoverMessage` without its trailing NULs; `None` = absent item.
    pub gameover_message: Option<Cow<'a, [u8]>>,
    /// `iSideWinner` (`NA = -1` on a draw).
    pub side_winner: i16,
    /// `nNumSides`.
    pub num_sides: u8,
    /// `bEjectPods`.
    pub eject_pods: bool,
}

impl<'a> GameOver<'a> {
    pub const FMID: u16 = 62;
    pub const NAME: &'static str = "GAME_OVER";
    /// Fixed region: header(4) + var slot(4) + 6×60 + winner(2) + sides(1) +
    /// pods(1) = 372.
    pub const FIXED_SIZE: usize = 372;
    /// Native `c_cSidesMax`.
    pub const MAX_SIDES: usize = 6;
    pub const FIELDS: &'static [FieldDesc] = &build_game_over_fields();
    /// Native `NA` sentinel (−1).
    pub const NA: i16 = -1;

    /// Build from six records (the sender's side-id order).
    pub fn new(
        sides: [SideEndgameInfo; 6],
        gameover_message: Option<Cow<'a, [u8]>>,
        side_winner: i16,
        num_sides: u8,
        eject_pods: bool,
    ) -> Self {
        Self {
            sides,
            gameover_message,
            side_winner,
            num_sides,
            eject_pods,
        }
    }

    /// The decoded reason without trailing NULs (`GameOver.cs:300-307`).
    pub fn gameover_message(&self) -> &[u8] {
        self.gameover_message.as_deref().unwrap_or_default()
    }

    /// Decode (`GameOver.cs:270-325`): the envelope, then the fixed records,
    /// then the blob span check — in C# order.
    pub fn decode(buf: &'a [u8]) -> Result<GameOver<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let mut sides = [SideEndgameInfo {
            side_name: [0u8; 25],
            civ_id: 0,
            color_r: 0.0,
            color_g: 0.0,
            color_b: 0.0,
            color_a: 0.0,
            c_kills: 0,
            c_deaths: 0,
            c_ejections: 0,
            c_base_kills: 0,
            c_base_captures: 0,
            c_flags: 0,
            c_artifacts: 0,
        }; 6];
        for (slot, side) in sides.iter_mut().enumerate() {
            *side = SideEndgameInfo::read(&buf[8 + slot * SideEndgameInfo::SIZE..]);
        }
        let side_winner = i16::from_le_bytes([buf[368], buf[369]]);
        let num_sides = buf[370];
        let eject_pods = buf[371] != 0;
        let (ib, cb) = var_slot(buf, 4)?;
        let gameover_message = if cb == 0 {
            None
        } else {
            let end = ib.checked_add(cb).filter(|&end| end <= buf.len());
            let Some(end) = end else {
                return Err(SchemaError::Argument(format!(
                    "GAME_OVER blob [{ib},{}) out of range for length {}",
                    ib + cb,
                    buf.len()
                )));
            };
            let mut payload = &buf[ib..end];
            while payload.last() == Some(&0) {
                payload = &payload[..payload.len() - 1];
            }
            Some(Cow::Borrowed(payload))
        };
        Ok(GameOver {
            sides,
            gameover_message,
            side_winner,
            num_sides,
            eject_pods,
        })
    }

    /// Encode (`GameOver.cs:227-268`): the fixed region, then the reason blob
    /// — the C# encoder *always* writes the blob (an absent item decodes to
    /// `""` and re-encodes as `cb = 1`, one NUL), so only a hand-crafted
    /// `cb = 0` frame carries a truly absent item, and it re-encodes as `cb = 1`.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let message = self.gameover_message.as_deref().unwrap_or_default();
        let blob_len = message.len() + 1;
        let total = Self::FIXED_SIZE + blob_len;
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
        out[6..8].copy_from_slice(&(blob_len as u16).to_le_bytes());
        out[Self::FIXED_SIZE..Self::FIXED_SIZE + message.len()].copy_from_slice(message);
        out[Self::FIXED_SIZE + message.len()] = 0;
        for (slot, side) in self.sides.iter().enumerate() {
            let mut record_slot = [0u8; SideEndgameInfo::SIZE];
            side.encode(&mut record_slot)?;
            // The name goes through the WriteFixedName rule (chomp, NUL, pad),
            // over the record's own raw copy.
            write_fixed_name(&mut record_slot, &side.side_name);
            out[8 + slot * SideEndgameInfo::SIZE..][..SideEndgameInfo::SIZE]
                .copy_from_slice(&record_slot);
        }
        out[368..370].copy_from_slice(&self.side_winner.to_le_bytes());
        out[370] = self.num_sides;
        out[371] = u8::from(self.eject_pods);
        Ok(total)
    }
}

/// The `WriteFixedName` convention (`GameOver.cs:120-127`): up to 24 bytes of
/// the zero-chomped name, a trailing NUL, then zero padding to the field width.
fn write_fixed_name(field: &mut [u8], name: &[u8; 25]) {
    let trimmed = chomp_zeros(name);
    let n = trimmed.len().min(field.len() - 1);
    field[..n].copy_from_slice(&trimmed[..n]);
    field[n] = 0;
}

fn chomp_zeros(field: &[u8]) -> &[u8] {
    let mut n = field.len();
    while n > 0 && field[n - 1] == 0 {
        n -= 1;
    }
    &field[..n]
}

// ── 63 GAME_OVER_PLAYERS ──────────────────────────────────────────────────

schema_record! {
    /// The port's `GameOverPlayerEntry` (60 bytes; a deliberate substitution
    /// for native's `PlayerEndgameInfo`, whose embedded score objects are
    /// undeclared): `char characterName[25]`, align pad, `sideId`, `rank`,
    /// align pad, `score`, then the P752 counters and `timePlayed`.
    pub record GameOverPlayerEntry as "GameOverPlayerEntry" {
        size = 60;
        fields {
            bytes(25) character_name @ 0,
            i16 side_id @ 26,
            i16 rank @ 28,
            f32 score @ 32,
            i16 kills @ 36,
            i16 deaths @ 38,
            i16 ejections @ 40,
            i16 rescues @ 42,
            i16 base_kills @ 44,
            i16 base_captures @ 46,
            i16 artifacts @ 48,
            i16 flags @ 50,
            i16 assists @ 52,
            f32 time_played @ 56,
        }
    }
}

schema! {
    /// `FM_S_GAME_OVER_PLAYERS` (63, `Messages.h:483-485`): one raw
    /// `rgPlayerInfo` var item — no explicit count field; the count is the blob
    /// length over the 60-byte record stride. C# `GameOverPlayers.cs:183-239`.
    pub message GameOverPlayersBody as "GAME_OVER_PLAYERS" {
        fmid = 63;
        size = 8;
        fields {}
        pads {}
        var {
            blob entries @ 4,
        }
    }
}

/// `FM_S_GAME_OVER_PLAYERS` (63). The C# decoder refuses a blob span outside
/// the message or a length that is not a whole record count, in that order
/// (`GameOverPlayers.cs:216-236`).
#[derive(Debug, Clone, PartialEq)]
pub struct GameOverPlayers<'a> {
    pub body: GameOverPlayersBody<'a>,
}

impl<'a> GameOverPlayers<'a> {
    pub const FMID: u16 = GameOverPlayersBody::FMID;
    pub const NAME: &'static str = GameOverPlayersBody::NAME;
    pub const FIXED_SIZE: usize = GameOverPlayersBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = GameOverPlayersBody::FIELDS;
    /// Wire width of one player record.
    pub const ENTRY_SIZE: usize = GameOverPlayerEntry::SIZE;

    /// The decoded entries, in blob order.
    pub fn entries(&self) -> impl Iterator<Item = GameOverPlayerEntry> + '_ {
        self.body
            .entries
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(Self::ENTRY_SIZE)
            .map(GameOverPlayerEntry::read)
    }

    /// Decode with the C# checks in C# order (`GameOverPlayers.cs:210-238`):
    /// the envelope first, then the var-item span/stride checks.
    pub fn decode(buf: &'a [u8]) -> Result<GameOverPlayers<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        if cb != 0 {
            if ib.checked_add(cb).is_none_or(|end| end > buf.len()) {
                return Err(SchemaError::Argument(format!(
                    "GAME_OVER_PLAYERS blob [{ib},{}) out of range for length {}",
                    ib + cb,
                    buf.len()
                )));
            }
            if cb % Self::ENTRY_SIZE != 0 {
                return Err(SchemaError::Argument(format!(
                    "GAME_OVER_PLAYERS blob length {cb} is not a multiple of {}",
                    Self::ENTRY_SIZE
                )));
            }
        }
        Ok(GameOverPlayers {
            body: GameOverPlayersBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
    }
}

// ── 38 MISSIONDEF ─────────────────────────────────────────────────────────

/// Absolute wire offsets of the named `MissionParams` cells (params offset +
/// 4) and of the MISSIONDEF fixed fields, from the P29 MSVC probe quoted in
/// `MissionDef.cs:29-40`.
pub mod missiondef_offsets {
    pub const MISPARMS: usize = 4;
    pub const SZ_IGC_STATIC_FILE: usize = 69;
    pub const BITFIELDS: usize = 112;
    pub const F_GOAL_TEAM_MONEY: usize = 120;
    pub const VER_IGC_CORE: usize = 124;
    pub const GAME_LENGTH: usize = 136;
    pub const TIME_START: usize = 160;
    pub const RG_CIV_ID: usize = 172;
    pub const LIVES: usize = 208;
    pub const N_TEAMS: usize = 222;
    pub const I_MIN_RANK: usize = 224;
    pub const N_MIN_PLAYERS_PER_TEAM: usize = 250;
    pub const N_TOTAL_MAX_PLAYERS_PER_GAME: usize = 254;
    pub const MISSION_PARAMS_SIZE: usize = 252;
    pub const SZ_DESCRIPTION: usize = 256;
    pub const DW_COOKIE: usize = 460;
    pub const I_SIDE_MISSION_OWNER: usize = 464;
    pub const STAGE: usize = 468;
    pub const LEADERS: usize = 814;
    pub const RGC_PLAYERS: usize = 826;
    pub const FIXED_SIZE: usize = 864;
    /// `c_cbFileName = 12 + 1` (`Utility.h:62-63`).
    pub const STATIC_FILE_BUF: usize = 13;
    /// `c_cSidesMax`.
    pub const C_SIDES_MAX: usize = 6;
    /// P856 — the promoted option bits of the params bitfield block.
    pub const ALLOW_ALLIED_VIZ_BIT: u32 = 6;
    /// P761 — the pre-existing game-open lock bit.
    pub const B_LOCK_GAME_OPEN_BIT: u32 = 18;
    /// P856 — the friendly-fire bit.
    pub const ALLOW_FRIENDLY_FIRE_BIT: u32 = 28;
    /// `c_cUnlimitedLives = 0x7fff` (`igc.h:1007`).
    pub const UNLIMITED_LIVES: i16 = 0x7fff;
}

schema! {
    /// The whole 864-byte `FMD_S_MISSIONDEF` (`Messages.h:294-318`): the
    /// embedded 252-byte `MissionParams` block at offset 4 (named cells for
    /// every field the join path or the echo guards read; the remaining cells
    /// are declared as their native `char` arrays), then `szDescription`,
    /// `dwCookie`, `iSideMissionOwner`, the two leader/in-progress bits,
    /// `stage`, `szServerName`, `szServerAddr`, `rgszName[6][40]`,
    /// `rgStationID[6]`, one align byte, `rgShipIDLeaders[6]` and the six
    /// per-side roster arrays. Offsets are the P29 probe's absolute values.
    /// C# `MissionDef.cs:54-451`.
    pub message MissionDefBody as "MISSIONDEF" {
        fmid = 38;
        size = 864;
        fields {
            bytes(65) str_game_name @ 4,
            bytes(13) sz_igc_static_file @ 69,
            bytes(13) sz_custom_map_file @ 82,
            bytes(17) str_game_password @ 95,
            bytes(5) bool_bitfields @ 112,
            u16 kb_level @ 118,
            f32 f_goal_team_money @ 120,
            i32 ver_igc_core @ 124,
            bytes(8) reserved_128 @ 128,
            f32 game_length @ 136,
            bytes(20) reserved_140 @ 140,
            u32 time_start @ 160,
            bytes(8) reserved_164 @ 164,
            bytes(12) rg_civ_id @ 172,
            i16 conquest_percentage @ 184,
            i16 territory_percentage @ 186,
            i16 artifacts_percentage @ 188,
            i16 goal_flags @ 190,
            i16 goal_artifacts @ 192,
            i16 team_kills @ 194,
            bytes(12) reserved_196 @ 196,
            i16 i_lives @ 208,
            bytes(12) reserved_210 @ 210,
            i16 n_teams @ 222,
            i16 i_min_rank @ 224,
            i16 i_max_rank @ 226,
            bytes(22) reserved_228 @ 228,
            u8 n_min_players_per_team @ 250,
            u8 n_max_players_per_team @ 251,
            bytes(2) reserved_252 @ 252,
            i16 n_total_max_players_per_game @ 254,
            bytes(201) sz_description @ 256,
            u32 dw_cookie @ 460,
            i16 i_side_mission_owner @ 464,
            i32 stage @ 468,
            bytes(25) sz_server_name @ 472,
            bytes(64) sz_server_addr @ 497,
            bytes(240) rgsz_name @ 561,
            bytes(12) rg_station_id @ 801,
            bytes(12) rg_ship_id_leaders @ 814,
            bytes(6) rgc_players @ 826,
            bytes(6) rgf_auto_accept @ 832,
            bytes(6) rgf_ready @ 838,
            bytes(6) rgf_force_ready @ 844,
            bytes(6) rgf_active @ 850,
            bytes(6) rgf_allies @ 856,
        }
        pads {
            1 @ 117,
            3 @ 457,
            2 @ 466,
            1 @ 813,
            2 @ 862,
        }
    }
}

fn rd_i16(buf: &[u8], at: usize) -> i16 {
    i16::from_le_bytes([buf[at], buf[at + 1]])
}

fn rd_u16(buf: &[u8], at: usize) -> u16 {
    u16::from_le_bytes([buf[at], buf[at + 1]])
}

fn rd_i32(buf: &[u8], at: usize) -> i32 {
    i32::from_le_bytes([buf[at], buf[at + 1], buf[at + 2], buf[at + 3]])
}

fn rd_u32(buf: &[u8], at: usize) -> u32 {
    u32::from_le_bytes([buf[at], buf[at + 1], buf[at + 2], buf[at + 3]])
}

fn rd_f32(buf: &[u8], at: usize) -> f32 {
    f32::from_bits(rd_u32(buf, at))
}

/// `FM_S_MISSIONDEF` (38). The C# decoder requires the buffer to be *exactly*
/// 864 bytes and compares `cbmsg` against the fixed size (`MissionDef.cs:392`).
/// The encoder rewrites `szIGCStaticFile` through `WriteFixedString` (chomp,
/// cap 12, NUL, zero pad) and always zeroes `szDescription`; the embedded
/// `MissionParams` block is carried through verbatim — its typed view is the
/// RS-H14 `MISSIONPARAMS` (113) declaration, and for a codec-faithful block
/// (terminated strings, no unmodeled bits) the C# stamp is byte-identical to
/// the carried region.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct MissionDef {
    pub body: MissionDefBody,
}

impl MissionDef {
    pub const FMID: u16 = MissionDefBody::FMID;
    pub const NAME: &'static str = MissionDefBody::NAME;
    pub const FIXED_SIZE: usize = MissionDefBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = MissionDefBody::FIELDS;
    /// `sizeof(MissionParams)` — the embedded params block width.
    pub const MISSION_PARAMS_SIZE: usize = missiondef_offsets::MISSION_PARAMS_SIZE;

    /// The static-core file name without its NUL padding (`MissionDef.cs:352`).
    pub fn sz_igc_static_file(&self) -> &[u8] {
        chomp_zeros(&self.body.sz_igc_static_file)
    }

    /// `MissionParams.verIGCcore`.
    pub fn ver_igc_core(&self) -> i32 {
        self.body.ver_igc_core
    }

    /// `MISSIONDEF.dwCookie`.
    pub fn dw_cookie(&self) -> u32 {
        self.body.dw_cookie
    }

    /// `MISSIONDEF.iSideMissionOwner` (−1 = no owner).
    pub fn i_side_mission_owner(&self) -> i16 {
        self.body.i_side_mission_owner
    }

    /// `MISSIONDEF.stage`.
    pub fn stage(&self) -> i32 {
        self.body.stage
    }

    /// One bit of the params `bool:1` block (params offset 108, MSVC LSB-first).
    pub fn bitfield(&self, bit: u32) -> bool {
        let at = missiondef_offsets::BITFIELDS + (bit / 8) as usize;
        self.body.bool_bitfields[at - missiondef_offsets::BITFIELDS] & (1 << (bit % 8)) != 0
    }

    /// `MissionParams.bAllowAlliedViz` (bit 6).
    pub fn allow_allied_viz(&self) -> bool {
        self.bitfield(missiondef_offsets::ALLOW_ALLIED_VIZ_BIT)
    }

    /// `MissionParams.bLockGameOpen` (bit 18).
    pub fn b_lock_game_open(&self) -> bool {
        self.bitfield(missiondef_offsets::B_LOCK_GAME_OPEN_BIT)
    }

    /// `MissionParams.bAllowFriendlyFire` (bit 28).
    pub fn allow_friendly_fire(&self) -> bool {
        self.bitfield(missiondef_offsets::ALLOW_FRIENDLY_FIRE_BIT)
    }

    /// `MissionParams.fGoalTeamMoney` (raw IEEE bits).
    pub fn team_money_bits(&self) -> u32 {
        self.body.f_goal_team_money.to_bits()
    }

    /// `MissionParams.dtGameLength` (raw IEEE bits).
    pub fn game_length_bits(&self) -> u32 {
        self.body.game_length.to_bits()
    }

    /// `MissionParams.timeStart` (server-clock milliseconds).
    pub fn time_start(&self) -> u32 {
        self.body.time_start
    }

    /// `MissionParams.rgCivID[c_cSidesMax]`.
    pub fn rg_civ_id(&self) -> [i16; 6] {
        let mut out = [0i16; 6];
        for (slot, chunk) in self.body.rg_civ_id.chunks_exact(2).enumerate() {
            out[slot] = rd_i16(chunk, 0);
        }
        out
    }

    /// Native `rgShipIDLeaders[6]` (`Messages.h:311`).
    pub fn rg_ship_id_leaders(&self) -> [i16; 6] {
        let mut out = [0i16; 6];
        for (slot, chunk) in self.body.rg_ship_id_leaders.chunks_exact(2).enumerate() {
            out[slot] = rd_i16(chunk, 0);
        }
        out
    }

    /// `MissionParams.iLives` (`c_cUnlimitedLives = 0x7fff` default).
    pub fn i_lives(&self) -> i16 {
        self.body.i_lives
    }

    /// `MissionParams.nTeams`.
    pub fn n_teams(&self) -> i16 {
        self.body.n_teams
    }

    /// The per-side roster arrays (`Messages.h:312-317`), in side order.
    pub fn rgc_players(&self) -> [u8; 6] {
        self.body.rgc_players
    }

    pub fn rgf_auto_accept(&self) -> [bool; 6] {
        map_bools(&self.body.rgf_auto_accept)
    }

    pub fn rgf_ready(&self) -> [bool; 6] {
        map_bools(&self.body.rgf_ready)
    }

    pub fn rgf_force_ready(&self) -> [bool; 6] {
        map_bools(&self.body.rgf_force_ready)
    }

    pub fn rgf_active(&self) -> [bool; 6] {
        map_bools(&self.body.rgf_active)
    }

    /// `rgfAllies` — signed ally group bytes (`NA` = no allies).
    pub fn rgf_allies(&self) -> [i8; 6] {
        let mut out = [0i8; 6];
        for (slot, byte) in self.body.rgf_allies.iter().enumerate() {
            out[slot] = *byte as i8;
        }
        out
    }

    /// P853 — the params tail the `FM_CS_MISSIONPARAMS` echo guards compare.
    pub fn i_min_rank(&self) -> i16 {
        self.body.i_min_rank
    }

    pub fn i_max_rank(&self) -> i16 {
        self.body.i_max_rank
    }

    pub fn n_min_players_per_team(&self) -> u8 {
        self.body.n_min_players_per_team
    }

    pub fn n_max_players_per_team(&self) -> u8 {
        self.body.n_max_players_per_team
    }

    pub fn n_total_max_players_per_game(&self) -> i16 {
        self.body.n_total_max_players_per_game
    }

    /// The goal shorts at params offsets 180..190 (conquest, territory,
    /// flags, artifacts, team kills).
    pub fn goals(&self) -> (i16, i16, i16, i16, i16) {
        (
            self.body.conquest_percentage,
            self.body.territory_percentage,
            self.body.goal_flags,
            self.body.goal_artifacts,
            self.body.team_kills,
        )
    }

    /// Decode (`MissionDef.cs:390-451`): the exact-length envelope with the
    /// C# texts, then every declared cell.
    pub fn decode(buf: &[u8]) -> Result<MissionDef, SchemaError> {
        if buf.len() != Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "MISSIONDEF needs exactly {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        let fmid = rd_u16(buf, 2);
        if fmid != Self::FMID {
            return Err(SchemaError::Argument(format!(
                "expected MISSIONDEF fmid={}, got {}",
                Self::FMID,
                fmid
            )));
        }
        let cbmsg = rd_u16(buf, 0);
        if cbmsg != Self::FIXED_SIZE as u16 {
            return Err(SchemaError::Argument(format!(
                "cbmsg={cbmsg} != fixed {}",
                Self::FIXED_SIZE
            )));
        }
        Ok(MissionDef {
            body: MissionDefBody {
                str_game_name: copy_65(buf),
                sz_igc_static_file: copy_13(buf, 69),
                sz_custom_map_file: copy_13(buf, 82),
                str_game_password: copy_17(buf, 95),
                bool_bitfields: [buf[112], buf[113], buf[114], buf[115], buf[116]],
                kb_level: rd_u16(buf, 118),
                f_goal_team_money: rd_f32(buf, 120),
                ver_igc_core: rd_i32(buf, 124),
                reserved_128: copy_8(buf, 128),
                game_length: rd_f32(buf, 136),
                reserved_140: copy_20(buf, 140),
                time_start: rd_u32(buf, 160),
                reserved_164: copy_8(buf, 164),
                rg_civ_id: copy_12(buf, 172),
                conquest_percentage: rd_i16(buf, 184),
                territory_percentage: rd_i16(buf, 186),
                artifacts_percentage: rd_i16(buf, 188),
                goal_flags: rd_i16(buf, 190),
                goal_artifacts: rd_i16(buf, 192),
                team_kills: rd_i16(buf, 194),
                reserved_196: copy_12(buf, 196),
                i_lives: rd_i16(buf, 208),
                reserved_210: copy_12(buf, 210),
                n_teams: rd_i16(buf, 222),
                i_min_rank: rd_i16(buf, 224),
                i_max_rank: rd_i16(buf, 226),
                reserved_228: copy_22(buf, 228),
                n_min_players_per_team: buf[250],
                n_max_players_per_team: buf[251],
                reserved_252: [buf[252], buf[253]],
                n_total_max_players_per_game: rd_i16(buf, 254),
                sz_description: copy_201(buf, 256),
                dw_cookie: rd_u32(buf, 460),
                i_side_mission_owner: rd_i16(buf, 464),
                stage: rd_i32(buf, 468),
                sz_server_name: copy_25(buf, 472),
                sz_server_addr: copy_64(buf, 497),
                rgsz_name: copy_240(buf, 561),
                rg_station_id: copy_12(buf, 801),
                rg_ship_id_leaders: copy_12(buf, 814),
                rgc_players: [buf[826], buf[827], buf[828], buf[829], buf[830], buf[831]],
                rgf_auto_accept: [buf[832], buf[833], buf[834], buf[835], buf[836], buf[837]],
                rgf_ready: [buf[838], buf[839], buf[840], buf[841], buf[842], buf[843]],
                rgf_force_ready: [buf[844], buf[845], buf[846], buf[847], buf[848], buf[849]],
                rgf_active: [buf[850], buf[851], buf[852], buf[853], buf[854], buf[855]],
                rgf_allies: [buf[856], buf[857], buf[858], buf[859], buf[860], buf[861]],
            },
        })
    }

    /// Encode (`MissionDef.cs:169-292`): the declared cells, then the C#
    /// encoder's two rewrites — `szDescription` is always zero and
    /// `szIGCStaticFile` goes through `WriteFixedString` (chomp, cap 12, NUL,
    /// zero pad). The params block is carried verbatim.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let used = self.body.encode(out)?;
        out[missiondef_offsets::SZ_DESCRIPTION..457].fill(0);
        let name = chomp_zeros(&self.body.sz_igc_static_file);
        let n = name.len().min(missiondef_offsets::STATIC_FILE_BUF - 1);
        let at = missiondef_offsets::SZ_IGC_STATIC_FILE;
        out[at..at + n].copy_from_slice(&name[..n]);
        out[at + n] = 0;
        out[at + n + 1..at + missiondef_offsets::STATIC_FILE_BUF].fill(0);
        Ok(used)
    }
}

fn map_bools(bytes: &[u8; 6]) -> [bool; 6] {
    let mut out = [false; 6];
    for (slot, byte) in bytes.iter().enumerate() {
        out[slot] = *byte != 0;
    }
    out
}

// Small copy helpers for the declared fixed arrays (all lengths are literal
// in the declaration; these keep `decode` readable).
fn copy_8(buf: &[u8], at: usize) -> [u8; 8] {
    let mut out = [0u8; 8];
    out.copy_from_slice(&buf[at..at + 8]);
    out
}

fn copy_12(buf: &[u8], at: usize) -> [u8; 12] {
    let mut out = [0u8; 12];
    out.copy_from_slice(&buf[at..at + 12]);
    out
}

fn copy_13(buf: &[u8], at: usize) -> [u8; 13] {
    let mut out = [0u8; 13];
    out.copy_from_slice(&buf[at..at + 13]);
    out
}

fn copy_17(buf: &[u8], at: usize) -> [u8; 17] {
    let mut out = [0u8; 17];
    out.copy_from_slice(&buf[at..at + 17]);
    out
}

fn copy_20(buf: &[u8], at: usize) -> [u8; 20] {
    let mut out = [0u8; 20];
    out.copy_from_slice(&buf[at..at + 20]);
    out
}

fn copy_22(buf: &[u8], at: usize) -> [u8; 22] {
    let mut out = [0u8; 22];
    out.copy_from_slice(&buf[at..at + 22]);
    out
}

fn copy_25(buf: &[u8], at: usize) -> [u8; 25] {
    let mut out = [0u8; 25];
    out.copy_from_slice(&buf[at..at + 25]);
    out
}

fn copy_64(buf: &[u8], at: usize) -> [u8; 64] {
    let mut out = [0u8; 64];
    out.copy_from_slice(&buf[at..at + 64]);
    out
}

fn copy_65(buf: &[u8]) -> [u8; 65] {
    let mut out = [0u8; 65];
    out.copy_from_slice(&buf[4..69]);
    out
}

fn copy_201(buf: &[u8], at: usize) -> [u8; 201] {
    let mut out = [0u8; 201];
    out.copy_from_slice(&buf[at..at + 201]);
    out
}

fn copy_240(buf: &[u8], at: usize) -> [u8; 240] {
    let mut out = [0u8; 240];
    out.copy_from_slice(&buf[at..at + 240]);
    out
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

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wire::schema::layout_covers;

    #[test]
    fn every_declared_fixed_region_covers_itself_exactly_once() {
        for (id, size, fields) in [
            (36, UrlRoot::FIXED_SIZE, UrlRoot::FIELDS),
            (37, MissionStage::FIXED_SIZE, MissionStage::FIELDS),
            (38, MissionDef::FIXED_SIZE, MissionDef::FIELDS),
            (39, PositionReq::FIXED_SIZE, PositionReq::FIELDS),
            (
                40,
                PositionReqBroadcast::FIXED_SIZE,
                PositionReqBroadcast::FIELDS,
            ),
            (41, PositionAck::FIXED_SIZE, PositionAck::FIELDS),
            (42, DelPositionReq::FIXED_SIZE, DelPositionReq::FIELDS),
            (43, LockLobby::FIXED_SIZE, LockLobby::FIELDS),
            (44, LockSides::FIXED_SIZE, LockSides::FIELDS),
            (45, PlayerReady::FIXED_SIZE, PlayerReady::FIELDS),
            (46, TeamReady::FIXED_SIZE, TeamReady::FIELDS),
            (47, ForceTeamReady::FIXED_SIZE, ForceTeamReady::FIELDS),
            (48, DockedClient::FIXED_SIZE, DockedClient::FIELDS),
            (51, ChangeTeamCiv::FIXED_SIZE, ChangeTeamCiv::FIELDS),
            (52, AutoAccept::FIXED_SIZE, AutoAccept::FIELDS),
            (57, StationsUpdate::FIXED_SIZE, StationsUpdate::FIELDS),
            (58, StationCapture::FIXED_SIZE, StationCapture::FIELDS),
            (59, StationDestroyed::FIXED_SIZE, StationDestroyed::FIELDS),
            (60, MoneyChange::FIXED_SIZE, MoneyChange::FIELDS),
            (61, DockedNotify::FIXED_SIZE, DockedNotify::FIELDS),
            (62, GameOver::FIXED_SIZE, GameOver::FIELDS),
            (63, GameOverPlayers::FIXED_SIZE, GameOverPlayers::FIELDS),
            (64, BucketDonate::FIXED_SIZE, BucketDonate::FIELDS),
            (65, BucketStatus::FIXED_SIZE, BucketStatus::FIELDS),
            (67, PlayerDonate::FIXED_SIZE, PlayerDonate::FIELDS),
            (68, SideInactive::FIXED_SIZE, SideInactive::FIELDS),
        ] {
            layout_covers(size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        }
        // The record shapes cover their numeric cells (pads documented in the
        // declarations, not field-declared, as in RS-H10's records).
        assert_eq!(SideEndgameInfo::SIZE, 60);
        assert_eq!(StationState::SIZE, 4);
        assert_eq!(GameOverPlayerEntry::SIZE, 60);
    }

    #[test]
    fn catalog_covers_the_wire_csv_rows_for_ids_36_to_69() {
        let ids: Vec<u16> = CATALOG.iter().map(|entry| entry.id).collect();
        assert_eq!(
            ids,
            vec![
                36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 51, 52, 57, 58, 59, 60, 61, 62,
                63, 64, 65, 67, 68
            ]
        );
        assert_eq!(CATALOG.iter().filter(|entry| entry.inactive).count(), 1);
        assert!(
            CATALOG
                .iter()
                .find(|entry| entry.id == 36)
                .unwrap()
                .inactive
        );
    }
}
