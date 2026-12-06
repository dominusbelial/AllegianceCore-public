//! Wire messages **113–166** (RS-H14), both directions, declared with
//! [`crate::schema!`] / [`crate::schema_record!`] and proven against the
//! independent C# oracle in
//! `tools/rs-oracle/schema/corpus/schema-corpus.json` (§`ids113_166`).
//!
//! | id | message | codec | shape | C# | native |
//! | --- | --- | --- | --- | --- | --- |
//! | 113 | MISSIONPARAMS | [`MissionParams`] | 256 B = header + the 252 B `MissionParams` struct (every bitfield, sentinel/money value and per-side array declared) | `MissionParamsMsg.cs:70` | `Messages.h` `DEFINE_FEDMSG(CS, MISSIONPARAMS, 113)` |
//! | 114 | PAYDAY | [`Payday`] | 8 B (one `Money`) | `Payday.cs:28` | `Messages.h:747` |
//! | 115 | SET_MONEY | [`SetMoney`] | 12 B (money + ship id + 2 tail pad) | `SetMoney.cs:48` | `Messages.h:751-754` |
//! | 116 | AUTODONATE | [`AutoDonateUpdate`] | 12 B (two ship ids + money) | `AutoDonateUpdate.cs:36` | `Messages.h:756-759` |
//! | 117 | MUTE | [`Mute`] | 8 B (`shipID` + `bMute`), **inactive** (no C# codec — historical shape only) | — (no codec) | `Messages.h:762-765` |
//! | 121 | SET_TEAM_LEADER | [`SetTeamLeader`] | 8 B (side id, ship id) | `SetTeamLeader.cs:21` | `Messages.h:767-772` |
//! | 122 | SET_TEAM_INVESTOR | [`SetTeamInvestor`] | 4 B framing, **inactive** (field layout unrecoverable from the in-repo sources) | — (no codec) | `Messages.h:774` |
//! | 123 | SET_MISSION_OWNER | [`SetMissionOwner`] | 8 B (side id, ship id) | `SetMissionOwner.cs:20` | `Messages.h:781-785` |
//! | 124 | QUIT_MISSION | [`QuitMission`] | 16 B + CB_ZTS blob (var item, ship id, 2 pad, reason enum) | `QuitMission.cs:24` | `Messages.h:812-818` |
//! | 125 | JOIN_SIDE | [`JoinSide`] | 8 B (side id, ship id) | `JoinSide.cs:19` | `Messages.h:820-823` |
//! | 126 | QUIT_SIDE | [`QuitSide`] | 16 B + CB_ZTS blob (the [`QuitMission`] shape) | `QuitSide.cs:23` | `Messages.h:825-829` |
//! | 128 | ENTER_GAME | [`EnterGame`] | 4 B, header only | `EnterGame.cs:27` | `Messages.h:831-835` |
//! | 129 | RELOAD | [`Reload`] | 10 B + `ReloadData`[n] records (4 B each, negative cargo mounts) | `Reload.cs:82` | `Messages.h:843-846` |
//! | 131 | THREAT | [`Threat`] | 4 B framing, **inactive** (field layout unrecoverable from the in-repo sources) | — (no codec) | `Messages.h:848` |
//! | 155 | GAME_STATE | [`GameState`] | 28 B = four `c_cSidesMax`(6) byte arrays | `GameState.cs:46` | `Messages.h:854-860` |
//! | 156 | GAIN_FLAG | [`GainFlag`] | 12 B (two shorts, bool, pad, part id) | `GainFlag.cs:47` | `Messages.h:861-866` |
//! | 157 | START_GAME | [`StartGame`] | 4 B, header only | `StartGame.cs:22` | `Messages.h:868-869` |
//! | 162 | ACQUIRE_TREASURE | [`AcquireTreasure`] | 10 B (code + pad + id + amount) | `AcquireTreasure.cs:40` | `Messages.h:871-875` |
//! | 163 | TREASURE_ACK | [`TreasureAck`] | 6 B (mount + pad) | `TreasureAck.cs:38` | `Messages.h:877-879` |
//! | 164 | ADD_PART | [`AddPart`] | 12 B (ship id + the 5 B `PartData` + pad) | `AddPart.cs:44` | `Messages.h` `DEFINE_FEDMSG(S, ADD_PART, 164)` |
//! | 166 | ENTER_LIFEPOD | [`EnterLifepod`] | 6 B (ship id) | `EnterLifepod.cs:31` | `Messages.h:886-888` |
//!
//! Ids 118–120, 127, 130, 132–154 and 158–161, 165 do not exist in the native
//! table (`FedMessageDumper.cs:14-76`, `Messages.h`) — they are not FedMessage
//! ids and carry no row in `wire.csv`. Ids 70–112 are RS-H13; ids 167+ are
//! RS-H15+.
//!
//! Every fixed region is declared explicitly (with its alignment padding), so
//! [`crate::wire::schema::layout_covers`] proves each declaration accounts for
//! every byte exactly once. Shapes the plain engine cannot express — the
//! `MISSIONPARAMS` exact-length envelope, its `WriteFixedString` rewrite and
//! the bare-252-byte `MissionParams` block that MISSIONDEF (38) embeds at its
//! offset 4 — are hand-written around the declarations, reusing
//! [`super::schema`]'s checked helpers so the envelope refusals are the same
//! code path. The `RELOAD` stride/span refusals follow `Reload.cs`'s C# order.
//!
//! Inactive rows: 117 MUTE keeps the native shape verified by
//! `docs/LOBBY_SOCIAL_NA_FINDINGS_P129.md` (`Messages.h:762-765`: `shipID`,
//! `bMute`); 122 SET_TEAM_INVESTOR and 131 THREAT are **declaration-only** in
//! native (zero references outside the bare `Messages.h` declaration —
//! `NotSupportedFedMsgs.cs`, `docs/parity/p868-na-audit.csv` fedmsg::122/131),
//! and the native tree is not vendored in this repository, so their field
//! layout is not recoverable from the in-repo sources: they carry the minimal
//! header framing shape only, marked inactive, exactly like RS-H12's URLROOT
//! (36) — the accounting rows stay `frame-only`.

use crate::schema;
use crate::schema_record;
use crate::wire::messages_001_035::{CatalogEntry, Direction};
use crate::wire::schema::{FieldDesc, SchemaError};

/// `wire.csv`'s `owning_rs_h = RS-H14` rows for ids 113–166, in id order.
pub const CATALOG: &[CatalogEntry] = &[
    CatalogEntry {
        id: 113,
        name: "MISSIONPARAMS",
        direction: Direction::Client,
        inactive: false,
        fixed_size: MissionParams::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/MissionParamsMsg.cs",
        native: "src/Inc/Messages.h (DEFINE_FEDMSG(CS, MISSIONPARAMS, 113))",
    },
    CatalogEntry {
        id: 114,
        name: "PAYDAY",
        direction: Direction::Server,
        inactive: false,
        fixed_size: Payday::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Payday.cs",
        native: "src/Inc/Messages.h:747",
    },
    CatalogEntry {
        id: 115,
        name: "SET_MONEY",
        direction: Direction::Server,
        inactive: false,
        fixed_size: SetMoney::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SetMoney.cs",
        native: "src/Inc/Messages.h:751-754",
    },
    CatalogEntry {
        id: 116,
        name: "AUTODONATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: AutoDonateUpdate::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/AutoDonateUpdate.cs",
        native: "src/Inc/Messages.h:756-759",
    },
    CatalogEntry {
        id: 117,
        name: "MUTE",
        direction: Direction::Neither,
        inactive: true,
        fixed_size: Mute::FIXED_SIZE,
        csharp: "(no codec — historical declaration only)",
        native: "src/Inc/Messages.h:762-765",
    },
    CatalogEntry {
        id: 121,
        name: "SET_TEAM_LEADER",
        direction: Direction::Both,
        inactive: false,
        fixed_size: SetTeamLeader::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SetTeamLeader.cs",
        native: "src/Inc/Messages.h:767-772",
    },
    CatalogEntry {
        id: 122,
        name: "SET_TEAM_INVESTOR",
        direction: Direction::Neither,
        inactive: true,
        fixed_size: SetTeamInvestor::FIXED_SIZE,
        csharp: "(no codec — historical declaration only)",
        native: "src/Inc/Messages.h:774",
    },
    CatalogEntry {
        id: 123,
        name: "SET_MISSION_OWNER",
        direction: Direction::Both,
        inactive: false,
        fixed_size: SetMissionOwner::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/SetMissionOwner.cs",
        native: "src/Inc/Messages.h:781-785",
    },
    CatalogEntry {
        id: 124,
        name: "QUIT_MISSION",
        direction: Direction::Both,
        inactive: false,
        fixed_size: QuitMission::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/QuitMission.cs",
        native: "src/Inc/Messages.h:812-818",
    },
    CatalogEntry {
        id: 125,
        name: "JOIN_SIDE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: JoinSide::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/JoinSide.cs",
        native: "src/Inc/Messages.h:820-823",
    },
    CatalogEntry {
        id: 126,
        name: "QUIT_SIDE",
        direction: Direction::Both,
        inactive: false,
        fixed_size: QuitSide::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/QuitSide.cs",
        native: "src/Inc/Messages.h:825-829",
    },
    CatalogEntry {
        id: 128,
        name: "ENTER_GAME",
        direction: Direction::Server,
        inactive: false,
        fixed_size: EnterGame::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/EnterGame.cs",
        native: "src/Inc/Messages.h:831-835",
    },
    CatalogEntry {
        id: 129,
        name: "RELOAD",
        direction: Direction::Both,
        inactive: false,
        fixed_size: Reload::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/Reload.cs",
        native: "src/Inc/Messages.h:843-846",
    },
    CatalogEntry {
        id: 131,
        name: "THREAT",
        direction: Direction::Neither,
        inactive: true,
        fixed_size: Threat::FIXED_SIZE,
        csharp: "(no codec — historical declaration only)",
        native: "src/Inc/Messages.h:848",
    },
    CatalogEntry {
        id: 155,
        name: "GAME_STATE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: GameState::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/GameState.cs",
        native: "src/Inc/Messages.h:854-860",
    },
    CatalogEntry {
        id: 156,
        name: "GAIN_FLAG",
        direction: Direction::Server,
        inactive: false,
        fixed_size: GainFlag::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/GainFlag.cs",
        native: "src/Inc/Messages.h:861-866",
    },
    CatalogEntry {
        id: 157,
        name: "START_GAME",
        direction: Direction::Client,
        inactive: false,
        fixed_size: StartGame::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/StartGame.cs",
        native: "src/Inc/Messages.h:868-869",
    },
    CatalogEntry {
        id: 162,
        name: "ACQUIRE_TREASURE",
        direction: Direction::Server,
        inactive: false,
        fixed_size: AcquireTreasure::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/AcquireTreasure.cs",
        native: "src/Inc/Messages.h:871-875",
    },
    CatalogEntry {
        id: 163,
        name: "TREASURE_ACK",
        direction: Direction::Client,
        inactive: false,
        fixed_size: TreasureAck::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/TreasureAck.cs",
        native: "src/Inc/Messages.h:877-879",
    },
    CatalogEntry {
        id: 164,
        name: "ADD_PART",
        direction: Direction::Server,
        inactive: false,
        fixed_size: AddPart::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/AddPart.cs",
        native: "src/Inc/Messages.h (DEFINE_FEDMSG(S, ADD_PART, 164))",
    },
    CatalogEntry {
        id: 166,
        name: "ENTER_LIFEPOD",
        direction: Direction::Server,
        inactive: false,
        fixed_size: EnterLifepod::FIXED_SIZE,
        csharp: "src/Allegiance.Core/Wire/EnterLifepod.cs",
        native: "src/Inc/Messages.h:886-888",
    },
];

// ── 113 MISSIONPARAMS ─────────────────────────────────────────────────────

schema! {
    /// The whole 256-byte `FM_CS_MISSIONPARAMS` (`MissionParamsMsg.cs:70-256`:
    /// header + the native `MissionParams` struct, `Igc/igc.h:1109-1251`, 252
    /// bytes under MSVC default packing). Every cell is declared at its
    /// message-relative offset (params offset + 4): the four `char` arrays,
    /// the 36 `bool:1` bitfield bytes + 1 pad, `KBlevel`, the money multiplier
    /// and He3/treasure-rate/game-length floats, the kill/eject penalty and
    /// reward ints, `timeStart`, the two countdowns, `rgCivID[6]`, the six
    /// goal shorts, the four `tsi*` spawn/regenerate types, `fStartingMoney`,
    /// `iLives`, the map-maker block, `nTeams`, the rank bounds, the
    /// invitation list, the imbalance bound, the eight per-sector object
    /// counts, the four per-team byte/sbyte cells and `nTotalMaxPlayersPerGame`.
    /// The hand-written [`MissionParams`] wrapper carries the exact-length
    /// envelope, the `WriteFixedString` rewrite and the bare-block decode.
    pub message MissionParamsBody as "MISSIONPARAMS" {
        fmid = 113;
        size = 256;
        fields {
            bytes(65) str_game_name @ 4,
            bytes(13) sz_igc_static_file @ 69,
            bytes(13) sz_custom_map_file @ 82,
            bytes(17) str_game_password @ 95,
            bytes(5) bool_bitfields @ 112,
            i16 kb_level @ 118,
            f32 f_goal_team_money @ 120,
            i32 ver_igc_core @ 124,
            f32 n_player_sector_treasure_rate @ 128,
            f32 n_neutral_sector_treasure_rate @ 132,
            f32 dt_game_length @ 136,
            f32 f_he3_density @ 140,
            i32 m_kill_penalty @ 144,
            i32 m_kill_reward @ 148,
            i32 m_eject_penalty @ 152,
            i32 m_eject_reward @ 156,
            u32 time_start @ 160,
            f32 f_start_countdown @ 164,
            f32 f_restart_countdown @ 168,
            bytes(12) rg_civ_id @ 172,
            i16 conquest_percentage @ 184,
            i16 territory_percentage @ 186,
            i16 artifacts_percentage @ 188,
            i16 goal_flags_count @ 190,
            i16 goal_artifacts_count @ 192,
            i16 goal_team_kills @ 194,
            i16 tsi_player_start @ 196,
            i16 tsi_neutral_start @ 198,
            i16 tsi_player_regenerate @ 200,
            i16 tsi_neutral_regenerate @ 202,
            f32 f_starting_money @ 204,
            i16 i_lives @ 208,
            i16 mm_map_type @ 210,
            i16 i_map_size @ 212,
            i16 i_random_encounters @ 214,
            i16 b_neutral_sectors @ 216,
            i16 i_aleph_positioning @ 218,
            i16 i_alephs_per_sector @ 220,
            i16 n_teams @ 222,
            i16 i_min_rank @ 224,
            i16 i_max_rank @ 226,
            i32 n_invitation_list_id @ 228,
            i16 i_max_imbalance @ 232,
            i16 n_player_sector_asteroids @ 234,
            i16 n_neutral_sector_asteroids @ 236,
            i16 n_player_sector_treasures @ 238,
            i16 n_neutral_sector_treasures @ 240,
            i16 n_player_sector_mineable_asteroids @ 242,
            i16 n_neutral_sector_mineable_asteroids @ 244,
            i16 n_player_sector_special_asteroids @ 246,
            i16 n_neutral_sector_special_asteroids @ 248,
            u8 n_min_players_per_team @ 250,
            u8 n_max_players_per_team @ 251,
            i8 n_initial_miners_per_team @ 252,
            i8 n_max_drones_per_team @ 253,
            i16 n_total_max_players_per_game @ 254,
        }
        pads {
            1 @ 117,
        }
    }
}

/// `FM_CS_MISSIONPARAMS` (113). The C# decoder requires the buffer to be
/// *exactly* 256 bytes and compares `cbmsg` against the fixed size
/// (`MissionParamsMsg.cs:348-355`); the encoder rewrites the four `char`
/// arrays through `WriteFixedString` (content capped at capacity−1, one NUL,
/// zero fill — native `strncpy` semantics) and packs the 36 `bool:1` bits
/// MSVC LSB-first. [`MissionParams::decode_params`] decodes the bare 252-byte
/// block MISSIONDEF (38) embeds at its offset 4 — the RS-H12 deferral — by
/// synthesizing the 4-byte header, exactly like `MissionParamsMsg.DecodeParams`.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct MissionParams {
    pub body: MissionParamsBody,
}

impl MissionParams {
    pub const FMID: u16 = MissionParamsBody::FMID;
    pub const NAME: &'static str = MissionParamsBody::NAME;
    pub const FIXED_SIZE: usize = MissionParamsBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = MissionParamsBody::FIELDS;
    /// `sizeof(MissionParams)` — the embedded block width (P29 probe).
    pub const MISSION_PARAMS_SIZE: usize = 252;
    /// Native `c_cSidesMax` (`igc.h:507`) — the `rgCivID` width and the
    /// bitfield-block side count.
    pub const CSIDES_MAX: usize = 6;
    /// The 36 `bool:1` bitfield entries (`igc.h:1122-1157`).
    pub const BITFIELD_COUNT: u32 = 36;

    // ---- the 36 bool:1 bit indices, igc.h:1122-1157 declaration order
    // (MSVC packs bool:1 units LSB-first; `MissionParamsMsg.cs:113-148`).
    /// `bEjectPods` (igc.h:1122).
    pub const BIT_EJECT_PODS: u32 = 0;
    /// `bInvulnerableStations` (igc.h:1123).
    pub const BIT_INVULNERABLE_STATIONS: u32 = 1;
    /// `bShowMap` (igc.h:1124).
    pub const BIT_SHOW_MAP: u32 = 2;
    /// `bAllowPrivateTeams` (igc.h:1125).
    pub const BIT_ALLOW_PRIVATE_TEAMS: u32 = 3;
    /// `bAllowEmptyTeams` (igc.h:1126).
    pub const BIT_ALLOW_EMPTY_TEAMS: u32 = 4;
    /// `bAllowAlliedRip` (igc.h:1127 area).
    pub const BIT_ALLOW_ALLIED_RIP: u32 = 5;
    /// `bAllowAlliedViz` (igc.h:1127; the RS-H12 MISSIONDEF bit).
    pub const BIT_ALLOW_ALLIED_VIZ: u32 = 6;
    /// `bAllowDevelopments` (prosperity gate).
    pub const BIT_ALLOW_DEVELOPMENTS: u32 = 7;
    /// `bAllowShipyardPath`.
    pub const BIT_ALLOW_SHIPYARD_PATH: u32 = 8;
    /// `bAllowTacticalPath`.
    pub const BIT_ALLOW_TACTICAL_PATH: u32 = 9;
    /// `bAllowSupremacyPath`.
    pub const BIT_ALLOW_SUPREMACY_PATH: u32 = 10;
    /// `bAllowExpansionPath`.
    pub const BIT_ALLOW_EXPANSION_PATH: u32 = 11;
    /// `bPowerUps`.
    pub const BIT_POWER_UPS: u32 = 12;
    /// `bAllowDefections`.
    pub const BIT_ALLOW_DEFECTIONS: u32 = 13;
    /// `bAllowJoiners`.
    pub const BIT_ALLOW_JOINERS: u32 = 14;
    /// `bLockLobby`.
    pub const BIT_LOCK_LOBBY: u32 = 15;
    /// `bLockSides`.
    pub const BIT_LOCK_SIDES: u32 = 16;
    /// `bLockTeamSettings`.
    pub const BIT_LOCK_TEAM_SETTINGS: u32 = 17;
    /// `bLockGameOpen` (igc.h:1139; the RS-H12 MISSIONDEF bit).
    pub const BIT_LOCK_GAME_OPEN: u32 = 18;
    /// `bStations`.
    pub const BIT_STATIONS: u32 = 19;
    /// `bScoresCount`.
    pub const BIT_SCORES_COUNT: u32 = 20;
    /// `bSquadGame`.
    pub const BIT_SQUAD_GAME: u32 = 21;
    /// `bDrones`.
    pub const BIT_DRONES: u32 = 22;
    /// `bIResources`.
    pub const BIT_I_RESOURCES: u32 = 23;
    /// `bResourceAmountsVisible`.
    pub const BIT_RESOURCE_AMOUNTS_VISIBLE: u32 = 24;
    /// `bRandomWormholes`.
    pub const BIT_RANDOM_WORMHOLES: u32 = 25;
    /// `bNoTeams`.
    pub const BIT_NO_TEAMS: u32 = 26;
    /// `bShowHomeSector`.
    pub const BIT_SHOW_HOME_SECTOR: u32 = 27;
    /// `bAllowFriendlyFire` (the RS-H12 MISSIONDEF bit).
    pub const BIT_ALLOW_FRIENDLY_FIRE: u32 = 28;
    /// `bObjectModelCreated` (KGJV #62 admin flag).
    pub const BIT_OBJECT_MODEL_CREATED: u32 = 29;
    /// `bLobbiedGame`.
    pub const BIT_LOBBIED_GAME: u32 = 30;
    /// `bClubGame` (KGJV #62 admin flag).
    pub const BIT_CLUB_GAME: u32 = 31;
    /// `bAutoStart`.
    pub const BIT_AUTO_START: u32 = 32;
    /// `bAutoRestart` (admin flag the client leg refuses).
    pub const BIT_AUTO_RESTART: u32 = 33;
    /// `bAllowRestart`.
    pub const BIT_ALLOW_RESTART: u32 = 34;
    /// `bExperimental`.
    pub const BIT_EXPERIMENTAL: u32 = 35;

    // ---- the native `Reset`/codec sentinel and default values
    // (`MissionParamsMsg.cs:150-186` field initializers).
    /// `tsiPlayerStart` default (spawn type).
    pub const TSI_PLAYER_START_DEFAULT: i16 = 1;
    /// `tsiNeutralStart` default.
    pub const TSI_NEUTRAL_START_DEFAULT: i16 = 1;
    /// `tsiPlayerRegenerate` default.
    pub const TSI_PLAYER_REGENERATE_DEFAULT: i16 = 1;
    /// `tsiNeutralRegenerate` default.
    pub const TSI_NEUTRAL_REGENERATE_DEFAULT: i16 = 1;
    /// `fStartingMoney` default (the per-player starting wallet multiplier).
    pub const F_STARTING_MONEY_DEFAULT: f32 = 1.0;
    /// `c_cUnlimitedLives = 0x7fff` (`igc.h:1007`) — the `iLives` default.
    pub const UNLIMITED_LIVES: i16 = 0x7fff;
    /// `iMinRank` default (no minimum).
    pub const I_MIN_RANK_DEFAULT: i16 = -1;
    /// `iMaxRank` default.
    pub const I_MAX_RANK_DEFAULT: i16 = 1000;
    /// `iMaxImbalance` default.
    pub const I_MAX_IMBALANCE_DEFAULT: i16 = 1;
    /// `nPlayerSectorAsteroids` default.
    pub const N_PLAYER_SECTOR_ASTEROIDS_DEFAULT: i16 = 20;
    /// `nNeutralSectorAsteroids` default.
    pub const N_NEUTRAL_SECTOR_ASTEROIDS_DEFAULT: i16 = 20;
    /// `nNeutralSectorTreasures` default.
    pub const N_NEUTRAL_SECTOR_TREASURES_DEFAULT: i16 = 5;
    /// `nPlayerSectorMineableAsteroids` default.
    pub const N_PLAYER_SECTOR_MINEABLE_ASTEROIDS_DEFAULT: i16 = 2;
    /// `nNeutralSectorMineableAsteroids` default.
    pub const N_NEUTRAL_SECTOR_MINEABLE_ASTEROIDS_DEFAULT: i16 = 4;
    /// `nPlayerSectorSpecialAsteroids` default.
    pub const N_PLAYER_SECTOR_SPECIAL_ASTEROIDS_DEFAULT: i16 = 1;
    /// `nNeutralSectorSpecialAsteroids` default.
    pub const N_NEUTRAL_SECTOR_SPECIAL_ASTEROIDS_DEFAULT: i16 = 1;
    /// `nMinPlayersPerTeam` default.
    pub const N_MIN_PLAYERS_PER_TEAM_DEFAULT: u8 = 1;
    /// `nMaxPlayersPerTeam` default.
    pub const N_MAX_PLAYERS_PER_TEAM_DEFAULT: u8 = 100;
    /// `nInitialMinersPerTeam` default.
    pub const N_INITIAL_MINERS_PER_TEAM_DEFAULT: i8 = 1;
    /// `nMaxDronesPerTeam` default.
    pub const N_MAX_DRONES_PER_TEAM_DEFAULT: i8 = 4;
    /// `nTotalMaxPlayersPerGame` default (0x7FFF — the FM_CS_MISSIONPARAMS
    /// echo guard compares it, `MissionDef.cs` P853 note).
    pub const N_TOTAL_MAX_PLAYERS_PER_GAME_DEFAULT: i16 = 0x7fff;
    /// The money multiplier ceiling the validation accepts (`Invalid`:
    /// 0..9 on both money floats).
    pub const MONEY_MULTIPLIER_MAX: f32 = 9.0;

    /// One bit of the params `bool:1` block (message offset 112, MSVC
    /// LSB-first).
    pub fn bit(&self, bit: u32) -> bool {
        let at = (bit / 8) as usize;
        self.body.bool_bitfields[at] & (1 << (bit % 8)) != 0
    }

    /// The five raw bitfield bytes.
    pub fn bits(&self) -> [u8; 5] {
        self.body.bool_bitfields
    }

    /// `MissionParams.bAllowAlliedViz` (bit 6).
    pub fn allow_allied_viz(&self) -> bool {
        self.bit(Self::BIT_ALLOW_ALLIED_VIZ)
    }

    /// `MissionParams.bLockGameOpen` (bit 18).
    pub fn b_lock_game_open(&self) -> bool {
        self.bit(Self::BIT_LOCK_GAME_OPEN)
    }

    /// `MissionParams.bAllowFriendlyFire` (bit 28).
    pub fn allow_friendly_fire(&self) -> bool {
        self.bit(Self::BIT_ALLOW_FRIENDLY_FIRE)
    }

    /// `MissionParams.strGameName` without its NUL padding.
    pub fn str_game_name(&self) -> &[u8] {
        chomp_zeros(&self.body.str_game_name)
    }

    /// `MissionParams.szIGCStaticFile` without its NUL padding.
    pub fn sz_igc_static_file(&self) -> &[u8] {
        chomp_zeros(&self.body.sz_igc_static_file)
    }

    /// `MissionParams.szCustomMapFile` without its NUL padding.
    pub fn sz_custom_map_file(&self) -> &[u8] {
        chomp_zeros(&self.body.sz_custom_map_file)
    }

    /// `MissionParams.strGamePassword` without its NUL padding.
    pub fn str_game_password(&self) -> &[u8] {
        chomp_zeros(&self.body.str_game_password)
    }

    /// `MissionParams.fGoalTeamMoney` (raw IEEE bits).
    pub fn goal_team_money_bits(&self) -> u32 {
        self.body.f_goal_team_money.to_bits()
    }

    /// `MissionParams.fStartingMoney` (raw IEEE bits).
    pub fn starting_money_bits(&self) -> u32 {
        self.body.f_starting_money.to_bits()
    }

    /// `MissionParams.rgCivID[c_cSidesMax]`.
    pub fn rg_civ_id(&self) -> [i16; 6] {
        let mut out = [0i16; 6];
        for (slot, chunk) in self.body.rg_civ_id.chunks_exact(2).enumerate() {
            out[slot] = i16::from_le_bytes([chunk[0], chunk[1]]);
        }
        out
    }

    /// The six goal shorts (conquest, territory, artifacts, flags,
    /// artifacts count, team kills).
    pub fn goals(&self) -> [i16; 6] {
        [
            self.body.conquest_percentage,
            self.body.territory_percentage,
            self.body.artifacts_percentage,
            self.body.goal_flags_count,
            self.body.goal_artifacts_count,
            self.body.goal_team_kills,
        ]
    }

    /// Decode the whole 256-byte message (`MissionParamsMsg.cs:348-355`:
    /// exact length, then `fmid`, then `cbmsg`, in that order).
    pub fn decode(buf: &[u8]) -> Result<MissionParams, SchemaError> {
        if buf.len() != Self::FIXED_SIZE {
            return Err(SchemaError::Argument(format!(
                "MISSIONPARAMS needs exactly {} bytes, got {}",
                Self::FIXED_SIZE,
                buf.len()
            )));
        }
        let fmid = u16::from_le_bytes([buf[2], buf[3]]);
        if fmid != Self::FMID {
            return Err(SchemaError::Argument(format!(
                "expected MISSIONPARAMS fmid={}, got {}",
                Self::FMID,
                fmid
            )));
        }
        let cbmsg = u16::from_le_bytes([buf[0], buf[1]]);
        if cbmsg != Self::FIXED_SIZE as u16 {
            return Err(SchemaError::Argument(format!(
                "cbmsg={cbmsg} != fixed {}",
                Self::FIXED_SIZE
            )));
        }
        Ok(MissionParams {
            body: MissionParamsBody {
                str_game_name: copy_array(&buf[4..69]),
                sz_igc_static_file: copy_array(&buf[69..82]),
                sz_custom_map_file: copy_array(&buf[82..95]),
                str_game_password: copy_array(&buf[95..112]),
                bool_bitfields: [buf[112], buf[113], buf[114], buf[115], buf[116]],
                kb_level: i16::from_le_bytes([buf[118], buf[119]]),
                f_goal_team_money: f32::from_bits(u32::from_le_bytes([
                    buf[120], buf[121], buf[122], buf[123],
                ])),
                ver_igc_core: i32::from_le_bytes([buf[124], buf[125], buf[126], buf[127]]),
                n_player_sector_treasure_rate: f32::from_bits(u32::from_le_bytes([
                    buf[128], buf[129], buf[130], buf[131],
                ])),
                n_neutral_sector_treasure_rate: f32::from_bits(u32::from_le_bytes([
                    buf[132], buf[133], buf[134], buf[135],
                ])),
                dt_game_length: f32::from_bits(u32::from_le_bytes([
                    buf[136], buf[137], buf[138], buf[139],
                ])),
                f_he3_density: f32::from_bits(u32::from_le_bytes([
                    buf[140], buf[141], buf[142], buf[143],
                ])),
                m_kill_penalty: i32::from_le_bytes([buf[144], buf[145], buf[146], buf[147]]),
                m_kill_reward: i32::from_le_bytes([buf[148], buf[149], buf[150], buf[151]]),
                m_eject_penalty: i32::from_le_bytes([buf[152], buf[153], buf[154], buf[155]]),
                m_eject_reward: i32::from_le_bytes([buf[156], buf[157], buf[158], buf[159]]),
                time_start: u32::from_le_bytes([buf[160], buf[161], buf[162], buf[163]]),
                f_start_countdown: f32::from_bits(u32::from_le_bytes([
                    buf[164], buf[165], buf[166], buf[167],
                ])),
                f_restart_countdown: f32::from_bits(u32::from_le_bytes([
                    buf[168], buf[169], buf[170], buf[171],
                ])),
                rg_civ_id: copy_array(&buf[172..184]),
                conquest_percentage: i16::from_le_bytes([buf[184], buf[185]]),
                territory_percentage: i16::from_le_bytes([buf[186], buf[187]]),
                artifacts_percentage: i16::from_le_bytes([buf[188], buf[189]]),
                goal_flags_count: i16::from_le_bytes([buf[190], buf[191]]),
                goal_artifacts_count: i16::from_le_bytes([buf[192], buf[193]]),
                goal_team_kills: i16::from_le_bytes([buf[194], buf[195]]),
                tsi_player_start: i16::from_le_bytes([buf[196], buf[197]]),
                tsi_neutral_start: i16::from_le_bytes([buf[198], buf[199]]),
                tsi_player_regenerate: i16::from_le_bytes([buf[200], buf[201]]),
                tsi_neutral_regenerate: i16::from_le_bytes([buf[202], buf[203]]),
                f_starting_money: f32::from_bits(u32::from_le_bytes([
                    buf[204], buf[205], buf[206], buf[207],
                ])),
                i_lives: i16::from_le_bytes([buf[208], buf[209]]),
                mm_map_type: i16::from_le_bytes([buf[210], buf[211]]),
                i_map_size: i16::from_le_bytes([buf[212], buf[213]]),
                i_random_encounters: i16::from_le_bytes([buf[214], buf[215]]),
                b_neutral_sectors: i16::from_le_bytes([buf[216], buf[217]]),
                i_aleph_positioning: i16::from_le_bytes([buf[218], buf[219]]),
                i_alephs_per_sector: i16::from_le_bytes([buf[220], buf[221]]),
                n_teams: i16::from_le_bytes([buf[222], buf[223]]),
                i_min_rank: i16::from_le_bytes([buf[224], buf[225]]),
                i_max_rank: i16::from_le_bytes([buf[226], buf[227]]),
                n_invitation_list_id: i32::from_le_bytes([buf[228], buf[229], buf[230], buf[231]]),
                i_max_imbalance: i16::from_le_bytes([buf[232], buf[233]]),
                n_player_sector_asteroids: i16::from_le_bytes([buf[234], buf[235]]),
                n_neutral_sector_asteroids: i16::from_le_bytes([buf[236], buf[237]]),
                n_player_sector_treasures: i16::from_le_bytes([buf[238], buf[239]]),
                n_neutral_sector_treasures: i16::from_le_bytes([buf[240], buf[241]]),
                n_player_sector_mineable_asteroids: i16::from_le_bytes([buf[242], buf[243]]),
                n_neutral_sector_mineable_asteroids: i16::from_le_bytes([buf[244], buf[245]]),
                n_player_sector_special_asteroids: i16::from_le_bytes([buf[246], buf[247]]),
                n_neutral_sector_special_asteroids: i16::from_le_bytes([buf[248], buf[249]]),
                n_min_players_per_team: buf[250],
                n_max_players_per_team: buf[251],
                n_initial_miners_per_team: buf[252] as i8,
                n_max_drones_per_team: buf[253] as i8,
                n_total_max_players_per_game: i16::from_le_bytes([buf[254], buf[255]]),
            },
        })
    }

    /// Decode a bare 252-byte `MissionParams` block — one without the fedmsg
    /// header (`MissionParamsMsg.cs:335-346` `DecodeParams`). MISSIONDEF (38)
    /// embeds exactly that block at its own offset 4 (`offsetof(FMD_S_MISSIONDEF,
    /// misparms) = 4`, P29 probe); synthesizing the 4-byte header lets the one
    /// codec serve both placements.
    pub fn decode_params(block: &[u8]) -> Result<MissionParams, SchemaError> {
        if block.len() != Self::MISSION_PARAMS_SIZE {
            return Err(SchemaError::Argument(format!(
                "MISSIONPARAMS block needs exactly {} bytes, got {}",
                Self::MISSION_PARAMS_SIZE,
                block.len()
            )));
        }
        let mut framed = [0u8; Self::FIXED_SIZE];
        framed[0..2].copy_from_slice(&(Self::FIXED_SIZE as u16).to_le_bytes());
        framed[2..4].copy_from_slice(&Self::FMID.to_le_bytes());
        framed[4..].copy_from_slice(block);
        Self::decode(&framed)
    }

    /// Encode the whole 256-byte message (`MissionParamsMsg.cs:254-333`): the
    /// declared cells, then the C# encoder's `WriteFixedString` rewrite of the
    /// four `char` arrays (content capped at capacity−1, one NUL, zero fill)
    /// and the LSB-first bit packing.
    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        let total = Self::FIXED_SIZE;
        if out.len() < total {
            return Err(SchemaError::BufferTooSmall {
                need: total,
                have: out.len(),
            });
        }
        self.body.encode(out)?;
        // WriteFixedString over the four decoded arrays: the decoded content is
        // the zero-chomped cell, capped at capacity−1, then one NUL + zeros.
        write_fixed_string(out, 4, chomp_zeros(&self.body.str_game_name), 65);
        write_fixed_string(out, 69, chomp_zeros(&self.body.sz_igc_static_file), 13);
        write_fixed_string(out, 82, chomp_zeros(&self.body.sz_custom_map_file), 13);
        write_fixed_string(out, 95, chomp_zeros(&self.body.str_game_password), 17);
        Ok(total)
    }
}

/// The `WriteFixedString` convention (`MissionParamsMsg.cs:396-403`): clear the
/// field, write up to `capacity - 1` content bytes, one trailing NUL, zero fill.
fn write_fixed_string(out: &mut [u8], offset: usize, content: &[u8], capacity: usize) {
    out[offset..offset + capacity].fill(0);
    let n = content.len().min(capacity - 1);
    out[offset..offset + n].copy_from_slice(&content[..n]);
    out[offset + n] = 0;
}

fn chomp_zeros(field: &[u8]) -> &[u8] {
    let mut n = field.len();
    while n > 0 && field[n - 1] == 0 {
        n -= 1;
    }
    &field[..n]
}

fn copy_array<const N: usize>(bytes: &[u8]) -> [u8; N] {
    let mut out = [0u8; N];
    out.copy_from_slice(&bytes[..N]);
    out
}

// ── fixed-shape messages ──────────────────────────────────────────────────

schema! {
    /// `FM_S_PAYDAY` (114, `Messages.h:747`): the per-player payout
    /// `Money delta` — one native 32-bit `AGCMoney` int (`AGCIDL.idl:246`).
    /// C# `Payday.cs:28-60`.
    pub message Payday as "PAYDAY" {
        fmid = 114;
        size = 8;
        fields {
            i32 d_money @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_SET_MONEY` (115, `Messages.h:751-754`): `Money` (int32 at 4) and
    /// the `ShipID` short at 8, then two trailing pad bytes — the native
    /// `sizeof` rounds to the `Money` long's 4-alignment (12 B). C#
    /// `SetMoney.cs:48-95`.
    pub message SetMoney as "SET_MONEY" {
        fmid = 115;
        size = 12;
        fields {
            i32 money @ 4,
            i16 ship_id @ 8,
        }
        pads {
            2 @ 10,
        }
    }
}

schema! {
    /// `FM_S_AUTODONATE` (116, `Messages.h:756-759`): the donor `ShipID`, the
    /// recipient `ShipID` (`NA = -1` for "donates to no one") and the
    /// one-time gift `Money`. Both shorts fill the header-to-4 gap, so the
    /// 4-byte `Money` lands at offset 8 with no pad. The C# refusal texts
    /// carry the "(S)" direction marker, so the envelope name is
    /// `AUTODONATE(S)`. C# `AutoDonateUpdate.cs:36-85`.
    pub message AutoDonateUpdate as "AUTODONATE(S)" {
        fmid = 116;
        size = 12;
        fields {
            i16 sid_donate_by @ 4,
            i16 sid_donate_to @ 6,
            i32 amount @ 8,
        }
        pads {}
    }
}

schema! {
    /// `FM_C_MUTE` (117, `Messages.h:762-765`): the client's "please mute
    /// ship X in my UI" request — `ShipID` and `bool bMute`, one align-2 tail
    /// pad. **Inactive**: dead in native (zero send/receive sites outside the
    /// bare declaration — `NotSupportedFedMsgs.cs`, P129) and C# has no codec,
    /// so this is the declared historical shape only (the shape itself is the
    /// P129-verified `Messages.h:762-765` declaration).
    pub message Mute as "MUTE" {
        fmid = 117;
        size = 8;
        fields {
            i16 ship_id @ 4,
            bool b_mute @ 6,
        }
        pads {
            1 @ 7,
        }
    }
}

schema! {
    /// `FM_CS_SET_TEAM_LEADER` (121, `Messages.h:767-772`): the side whose
    /// leadership this announces and the ship now leading it — two shorts
    /// back-to-back. C# `SetTeamLeader.cs:21-60`.
    pub message SetTeamLeader as "SET_TEAM_LEADER" {
        fmid = 121;
        size = 8;
        fields {
            i16 side_id @ 4,
            i16 ship_id @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_CS_SET_TEAM_INVESTOR` (122, `Messages.h:774`): **inactive** —
    /// declaration-only in native (zero references outside the bare
    /// `Messages.h` declaration — `NotSupportedFedMsgs.cs`,
    /// `docs/parity/p868-na-audit.csv` fedmsg::122) and C# has no codec. The
    /// native tree is not vendored in this repository, so the field layout is
    /// not recoverable from the in-repo sources: this carries the minimal
    /// header framing shape only (no fields claimed), marked inactive, exactly
    /// like RS-H12's URLROOT (36). The accounting row stays `frame-only`.
    pub message SetTeamInvestor as "SET_TEAM_INVESTOR" {
        fmid = 122;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_CS_SET_MISSION_OWNER` (123, `Messages.h:781-785`): the side that
    /// owns the mission and its leader's ship — the [`SetTeamLeader`] shape.
    /// C# `SetMissionOwner.cs:20-58`.
    pub message SetMissionOwner as "SET_MISSION_OWNER" {
        fmid = 123;
        size = 8;
        fields {
            i16 side_id @ 4,
            i16 ship_id @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_JOIN_SIDE` (125, `Messages.h:820-823`): the side joined and the
    /// ship that joined it — the [`SetTeamLeader`] shape, server-only. C#
    /// `JoinSide.cs:19-57`.
    pub message JoinSide as "JOIN_SIDE" {
        fmid = 125;
        size = 8;
        fields {
            i16 side_id @ 4,
            i16 ship_id @ 6,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_ENTER_GAME` (128, `Messages.h:831-835`): the final "you're ready"
    /// signal — deliberately header-only (`FMD_S_ENTER_GAME` is the two-word
    /// base), `cbmsg = 4`. C# `EnterGame.cs:27-57`.
    pub message EnterGame as "ENTER_GAME" {
        fmid = 128;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_C_START_GAME` (157, `Messages.h:868-869`): the mission owner's
    /// manual countdown trigger — zero fields, `cbmsg = 4`. C#
    /// `StartGame.cs:22-52`.
    pub message StartGame as "START_GAME" {
        fmid = 157;
        size = 4;
        fields {}
        pads {}
    }
}

schema! {
    /// `FM_S_GAME_STATE` (155, `Messages.h:854-860`): four `c_cSidesMax`(6)
    /// byte arrays — per-side conquest %, territory count, flags and
    /// artifacts — back-to-back, no alignment gap (28 B). C# `GameState.cs:46-130`.
    pub message GameState as "GAME_STATE" {
        fmid = 155;
        size = 28;
        fields {
            bytes(6) conquest @ 4,
            bytes(6) territory @ 10,
            bytes(6) n_flags @ 16,
            bytes(6) n_artifacts @ 22,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_GAIN_FLAG` (156, `Messages.h:861-866`): the carried flag's
    /// ORIGINAL side (`NA = -1` on the secure announce), the carrier ship,
    /// the KGJV #118 tech-dock flag byte, one align pad and the docked part
    /// id (12 B). C# `GainFlag.cs:47-110`.
    pub message GainFlag as "GAIN_FLAG" {
        fmid = 156;
        size = 12;
        fields {
            i16 sideid_flag @ 4,
            i16 shipid_recipient @ 6,
            bool b_is_treasure_docked @ 8,
            i16 parttypeid_docked @ 10,
        }
        pads {
            1 @ 9,
        }
    }
}

/// Native `NA` sentinel (−1) — `GainFlag.SideidFlag` on the secure announce
/// (`GainFlag.cs:70`).
impl GainFlag {
    pub const NA: i16 = -1;
}

schema! {
    /// `FM_S_ACQUIRE_TREASURE` (162, `Messages.h:871-875`): the `TreasureCode`
    /// char, one align pad, the `ObjectID` treasure id and the amount (10 B —
    /// the char and shorts round the struct to an even width, no trailing pad).
    /// C# `AcquireTreasure.cs:40-80`.
    pub message AcquireTreasure as "ACQUIRE_TREASURE" {
        fmid = 162;
        size = 10;
        fields {
            u8 treasure_code @ 4,
            i16 treasure_id @ 6,
            i16 amount @ 8,
        }
        pads {
            1 @ 5,
        }
    }
}

schema! {
    /// `FM_C_TREASURE_ACK` (163, `Messages.h:877-879`): the client's mount
    /// choice — a real `Mount` when accepting, the `c_mountNA` sentinel when
    /// declining — with one align pad to the struct's 2-alignment (6 B). C#
    /// `TreasureAck.cs:38-80`.
    pub message TreasureAck as "TREASURE_ACK" {
        fmid = 163;
        size = 6;
        fields {
            u8 mount_id @ 4,
        }
        pads {
            1 @ 5,
        }
    }
}

/// `c_mountNA` (−c_maxCargo−1 = −6, `igc.h:845-846`) — the sentinel the
/// client sends in [`TreasureAck::mount_id`] when it **declines** the offered
/// part (`TreasureAck.cs:52`).
impl TreasureAck {
    pub const MOUNT_NA: u8 = 0xFA;
}

schema! {
    /// `FM_S_ADD_PART` (164, `Messages.h` `DEFINE_FEDMSG(S, ADD_PART, 164)`):
    /// the picking ship's `ShipID` and the observer-facing 5-byte `PartData`
    /// (`igc.h:1674-1679`: partID/amount shorts + mountID char), then one
    /// align-2 tail pad (12 B). C# `AddPart.cs:44-90`.
    pub message AddPart as "ADD_PART" {
        fmid = 164;
        size = 12;
        fields {
            i16 ship_id @ 4,
            i16 part_id @ 6,
            i16 amount @ 8,
            u8 mount_id @ 10,
        }
        pads {
            1 @ 11,
        }
    }
}

schema! {
    /// `FM_S_ENTER_LIFEPOD` (166, `Messages.h:886-888`): the dying player's
    /// ship id (the native sender leaves it unset; the port populates it —
    /// `EnterLifepod.cs:31-45`). 6 B, no padding. C# `EnterLifepod.cs:31-68`.
    pub message EnterLifepod as "ENTER_LIFEPOD" {
        fmid = 166;
        size = 6;
        fields {
            i16 ship_id @ 4,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_THREAT` (131, `Messages.h:848`): **inactive** — declaration-only
    /// in native (zero references outside the bare `Messages.h` declaration —
    /// `NotSupportedFedMsgs.cs`, `docs/parity/p868-na-audit.csv` fedmsg::131)
    /// and C# has no codec. As [`SetTeamInvestor`]: the native tree is not
    /// vendored here, so the field layout is not recoverable from the in-repo
    /// sources; this carries the minimal header framing shape only, marked
    /// inactive. The accounting row stays `frame-only`.
    pub message Threat as "THREAT" {
        fmid = 131;
        size = 4;
        fields {}
        pads {}
    }
}

// ── 124/126 QUIT_MISSION / QUIT_SIDE ──────────────────────────────────────

schema! {
    /// `FM_CS_QUIT_MISSION` (124, `Messages.h:812-818`): the optional
    /// `szMessageParam` CB_ZTS item (ib/cb at 4–7), the quitting `ShipID` at
    /// 8, two pad bytes aligning the `QuitSideReason` int to 4 (10–11) and the
    /// 4-byte reason enum at 12 (16 B fixed + the trailing blob). The C#
    /// encoder *always* writes the blob (`ZtsBlob.BlobSize` = trimmed length +
    /// one NUL), so an absent item (`cb = 0`) re-encodes as `cb = 1` — the
    /// engine's `zts` kind reproduces exactly that. C# `QuitMission.cs:24-85`.
    pub message QuitMission as "QUIT_MISSION" {
        fmid = 124;
        size = 16;
        fields {
            i16 ship_id @ 8,
            i32 reason @ 12,
        }
        pads {
            2 @ 10,
        }
        var {
            zts message @ 4,
        }
    }
}

schema! {
    /// `FM_CS_QUIT_SIDE` (126, `Messages.h:825-829`): byte-for-byte the
    /// [`QuitMission`] layout (the quit-half of a same-mission side switch
    /// carries `QuitSideReason.SwitchingSides = 13`). C# `QuitSide.cs:23-87`.
    pub message QuitSide as "QUIT_SIDE" {
        fmid = 126;
        size = 16;
        fields {
            i16 ship_id @ 8,
            i32 reason @ 12,
        }
        pads {
            2 @ 10,
        }
        var {
            zts message @ 4,
        }
    }
}

// ── 129 RELOAD ────────────────────────────────────────────────────────────

schema_record! {
    /// One native `ReloadData` (`Messages.h:837-841`, 4 bytes): the transferred
    /// `amount` short (`NA = -1` terminates the whole cargo item) and the
    /// negative cargo-bay `Mount` signed char (`[-5, -1]` — never an
    /// equipped-slot index), then one align pad. C# `Reload.cs:20-38`.
    pub record ReloadDataEntry as "ReloadData" {
        size = 4;
        fields {
            i16 amount_transfered @ 0,
            i8 mount @ 2,
        }
        pads {
            1 @ 3,
        }
    }
}

schema! {
    /// `FM_CS_RELOAD` (129, `Messages.h:843-846`): one raw `rgReloads` var
    /// item (ib/cb at 4–7), the `ShipID` at 8 (ignored on the client leg,
    /// filled by the server's sector-wide echo) and up to five 4-byte
    /// `ReloadData` entries at offset 10. The CS variant is used verbatim in
    /// both directions. C# `Reload.cs:82-145`.
    pub message ReloadBody as "RELOAD" {
        fmid = 129;
        size = 10;
        fields {
            i16 ship_id @ 8,
        }
        pads {}
        var {
            blob entries @ 4,
        }
    }
}

/// `FM_CS_RELOAD` (129). The C# decoder refuses a `cb` that is not a whole
/// `ReloadData` count first, then a span that runs past the buffer, in that
/// order (`Reload.cs:128-141`); the handler's `[1, 5]` entry gate
/// (`FedSrv.CPP:6523`) is not the codec's.
#[derive(Debug, Clone, PartialEq)]
pub struct Reload<'a> {
    pub body: ReloadBody<'a>,
}

impl<'a> Reload<'a> {
    pub const FMID: u16 = ReloadBody::FMID;
    pub const NAME: &'static str = ReloadBody::NAME;
    pub const FIXED_SIZE: usize = ReloadBody::FIXED_SIZE;
    pub const FIELDS: &'static [FieldDesc] = ReloadBody::FIELDS;
    /// Wire width of one `ReloadData` record.
    pub const ENTRY_SIZE: usize = ReloadDataEntry::SIZE;
    /// The handler's maximum entry count (`FedSrv.CPP:6523` gate); the codec
    /// itself accepts any whole entry count.
    pub const MAX_ENTRIES: usize = 5;

    /// The decoded entries, in blob order.
    pub fn entries(&self) -> impl Iterator<Item = ReloadDataEntry> + '_ {
        self.body
            .entries
            .as_deref()
            .unwrap_or_default()
            .chunks_exact(Self::ENTRY_SIZE)
            .map(ReloadDataEntry::read)
    }

    /// The requesting ship's id.
    pub fn ship_id(&self) -> i16 {
        self.body.ship_id
    }

    /// Decode with the C# checks in C# order (`Reload.cs:121-144`): the
    /// envelope first, then the stride refusal, then the span refusal.
    pub fn decode(buf: &'a [u8]) -> Result<Reload<'a>, SchemaError> {
        crate::wire::schema::check_envelope(Self::NAME, Self::FIXED_SIZE, Self::FMID, buf)?;
        let (ib, cb) = var_slot(buf, 4)?;
        if cb % Self::ENTRY_SIZE != 0 {
            return Err(SchemaError::Argument(format!(
                "RELOAD cbReloads={cb} is not a whole number of ReloadData({}-byte) entries",
                Self::ENTRY_SIZE
            )));
        }
        if cb != 0 && ib.checked_add(cb).is_none_or(|end| end > buf.len()) {
            return Err(SchemaError::Argument(format!(
                "RELOAD entries [ib={ib}, cb={cb}] exceed buffer {}",
                buf.len()
            )));
        }
        Ok(Reload {
            body: ReloadBody::decode(buf)?,
        })
    }

    pub fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        self.body.encode(out)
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

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wire::schema::layout_covers;

    #[test]
    fn every_declared_fixed_region_covers_itself_exactly_once() {
        for (id, size, fields) in [
            (113, MissionParams::FIXED_SIZE, MissionParams::FIELDS),
            (114, Payday::FIXED_SIZE, Payday::FIELDS),
            (115, SetMoney::FIXED_SIZE, SetMoney::FIELDS),
            (116, AutoDonateUpdate::FIXED_SIZE, AutoDonateUpdate::FIELDS),
            (117, Mute::FIXED_SIZE, Mute::FIELDS),
            (121, SetTeamLeader::FIXED_SIZE, SetTeamLeader::FIELDS),
            (122, SetTeamInvestor::FIXED_SIZE, SetTeamInvestor::FIELDS),
            (123, SetMissionOwner::FIXED_SIZE, SetMissionOwner::FIELDS),
            (124, QuitMission::FIXED_SIZE, QuitMission::FIELDS),
            (125, JoinSide::FIXED_SIZE, JoinSide::FIELDS),
            (126, QuitSide::FIXED_SIZE, QuitSide::FIELDS),
            (128, EnterGame::FIXED_SIZE, EnterGame::FIELDS),
            (129, Reload::FIXED_SIZE, Reload::FIELDS),
            (131, Threat::FIXED_SIZE, Threat::FIELDS),
            (155, GameState::FIXED_SIZE, GameState::FIELDS),
            (156, GainFlag::FIXED_SIZE, GainFlag::FIELDS),
            (157, StartGame::FIXED_SIZE, StartGame::FIELDS),
            (162, AcquireTreasure::FIXED_SIZE, AcquireTreasure::FIELDS),
            (163, TreasureAck::FIXED_SIZE, TreasureAck::FIELDS),
            (164, AddPart::FIXED_SIZE, AddPart::FIELDS),
            (166, EnterLifepod::FIXED_SIZE, EnterLifepod::FIELDS),
        ] {
            layout_covers(size, fields).unwrap_or_else(|error| panic!("id {id}: {error}"));
        }
        // The record shape covers its numeric cells (the pad is declared).
        assert_eq!(ReloadDataEntry::SIZE, 4);
        layout_covers(ReloadDataEntry::SIZE, ReloadDataEntry::FIELDS).unwrap();
    }

    #[test]
    fn catalog_covers_the_wire_csv_rows_for_ids_113_to_166() {
        let ids: Vec<u16> = CATALOG.iter().map(|entry| entry.id).collect();
        assert_eq!(
            ids,
            vec![
                113, 114, 115, 116, 117, 121, 122, 123, 124, 125, 126, 128, 129, 131, 155, 156,
                157, 162, 163, 164, 166
            ]
        );
        assert_eq!(CATALOG.iter().filter(|entry| entry.inactive).count(), 3);
        for id in [117u16, 122, 131] {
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
}
