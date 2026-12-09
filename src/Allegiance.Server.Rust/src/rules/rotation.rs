//! RS-H52B — restart and rotation (RUST_SERVER_PLAN.md §5). The rules slice
//! that turns a plain game-over record into the next mission: the auto-restart
//! schedule, the next map / goal / civ / home selection for every rotation
//! mode, the deterministic successor-world seed, world retirement, the successor
//! world through the existing population path, and the migration of connected
//! peers into the rotated mission.
//!
//! C# sources of record (the oracle; read here, never modified):
//!
//! * `Allegiance.Server/Server.Lobby.cs` — `RotateMissionAfterGameOver`
//!   (P439, native pair `fsmission.cpp:3490-3527` + `Igc/missionigc.cpp:3804-3828`),
//!   `MigrateConnectedPeersIntoRotatedMission` / `DrainPendingRotation` /
//!   `FinishPendingRotation` (P480/P765/P807, native `Vacate()`+`Reset(true)`
//!   `fsmission.cpp:2604-2622`), `AdvanceAutoRestarts` (P598, native
//!   `bAutoRestart` timer `fsmission.cpp:3539-3546`, start gate `FedSrv.CPP:8212-8241`).
//! * `Allegiance.Server/MapRotationConfig.cs` — `Select` + `NextMap`
//!   (`showcase.mapRotation`: a port policy, P660/P811-era; no native rule).
//! * `Allegiance.Server/GoalRotationConfig.cs` — `Select` (`showcase.goalRotation`,
//!   port policy; the goal values are native `MissionParams` `Igc/igc.h:1158-1179`,
//!   result columns `fsmission.cpp:2777-2789`).
//! * `Allegiance.Server/MatchCivilizations.cs` — `Resolve`/`Rotate`
//!   (P825/P929 port policy; native creation-time NA fill `Igc/igc.h:1280-1281`
//!   and swap-remove `fsmission.cpp:175-198`).
//! * `Allegiance.Server/HomeAssignments.cs` — `Swapped` (P924 port policy).
//! * `Allegiance.Server/Server.WorldRetirement.cs` — `RetirePerWorldShipState`
//!   (P884b/P991/P983; native resets the same `CfsMission`).
//!
//! Classification (report carries the same table): the rotation of a mission at
//! game over, the peer migration, the auto-restart timer and world retirement
//! are C#-port designs of the native reset (`ResetMission` + regenerate); the
//! map/goal/civ/home rotations are port experiment policy (P660/P811/P924/P929),
//! not native rules. Every selection rule below cites the C# method it mirrors.
//!
//! The module is pure state plus an injected clock: no sockets, no threads, no
//! sleeps. The rotation streams are the exact `.NET` `System.Random` streams the
//! C# server owns (`data::net_random::NetRandom`, RS-H23's CompatImpl port), so
//! the draw count and order are the C# server's.
//!
//! * [`select`] — map/goal/civ/home selection and the receipt strings.
//! * [`restart`] — the P598 deadline and the per-tick `AdvanceAutoRestarts`.
//! * [`world`] — the successor world through `data::population::boot_with`.
//! * [`migrate`] — the P765/P807 migration phases and their rotation-plane packets.
//! * [`retire`] — the P884b/P991/P983 per-world retirement rule.

pub mod migrate;
pub mod restart;
pub mod retire;
pub mod select;
pub mod world;

pub use migrate::{MigratedPeer, Migration, MigrationInput, PeerSeat};
pub use restart::{AutoRestartConfig, RestartSchedule};
pub use retire::{Latches, Retirement};
pub use select::{
    AutoNextMatch, CivRotation, GoalEntry, GoalRotation, Goals, HomeSwap, MapEntry, MapGenFact,
    MapMode, MapRotation, Rotation, RotationConfig, Selection,
};
pub use world::{SuccessorWorld, WorldDigest};

/// Native briefing countdown (`Server.cs:556`,
/// `c_fMissionBriefingCountdown`, `Igc/igc.h:1262` default 15 s).
pub const BRIEFING_COUNTDOWN_SECONDS: f64 = 15.0;
/// The port's team-lobby pseudo side (`Igc/igc.h` SIDE_TEAMLOBBY).
pub const SIDE_TEAM_LOBBY: i16 = -2;
/// The NA sentinel used by a game-over record with no winner (a tie).
pub const NA: i16 = -1;
