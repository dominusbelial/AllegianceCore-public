//! Lobby side effects (RS-H64) — the game server's outbound contracts with
//! the lobby directory, ported from `LobbyHeartbeat.cs` (the claim/ready half
//! of P871b, `ReportResultsAsync` of P808b), `Server.Lobby.cs`
//! (`ReportMissionResultsToLobby`, P808b/P844/P855/P864/P872),
//! `Server.PlayLog.cs` + `PlayLog.cs` (the durable JSONL play log) and
//! `RegisteredCallsignCache.cs` (P808c, ported in RS-H33's `identity`
//! module and driven here through the owned client).
//!
//! The listing half of the heartbeat (register/refresh/409/delete, the
//! ten-second coalesce window) is RS-H32's `service::directory::client` and
//! is **called, not repeated**: [`effects::Effects`] composes it over the
//! owned [`crate::service::http_client`] transport.
//!
//! The HTTP/JSON lobby API, career results, squads/callsigns, pilot privacy
//! and the play log have **no native counterpart**: native Allegiance
//! persisted stats through the lobby's own native messages
//! (`FedSrv/FedSrv.CPP:1045-1140` SetCharStats, `FedSrv/fsmission.cpp:2757-2915`
//! RecordGameResults/RecordTeamResults, `FedSrv.CPP:1198-1300`
//! RecordSquadGame, `lobby/client.cpp:390-465` CREATE_MISSION_REQ). This port
//! replaces those native messages with the lobby's HTTP/JSON API; each rule
//! below cites the C# P-task that introduced it.
//!
//! All scheduling takes an injected millisecond clock; nothing sleeps.

pub mod effects;
pub mod playlog;
pub mod report;

pub use effects::{ClaimedGame, Effects, ReadyRequest};
pub use playlog::{Config as PlayLogConfig, Entry, MatchEntry, PlayCiv, SessionEntry, Writer};
pub use report::{
    GameRow, MatchReport, PlayerFact, ResultEntry, SquadGame, TeamRow, write_f32, write_i64,
    write_opt_string, write_string,
};
