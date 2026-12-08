//! Mission join and roster — the lobby/seat plane (RS-H53).
//!
//! The mission create/join/export/seat paths of `src/Allegiance.Server/`
//! (`Server.Lobby.cs` mission create / join / export / seat, the join gate of
//! `Server.MissionCookies.cs`, `HomeAssignments.cs`'s home assignment) and the
//! pending side-selection drain of `Server.cs` (`PendingSideSelect`,
//! `CompleteSideSelection`, P281/P368), layered on the RS-H34 admission plane
//! (`crate::session::logon`, called and never modified).
//!
//! * [`world`] — the pinned world fixture (map payloads and catalogs).
//! * [`burst`] — the join/launch burst's byte-exact message encoders.
//! * [`engine`] — the state machine: logon → pending → drain → seat → burst.
//!
//! Native authority: mission lookup/over/password (`FedSrv/FedSrv.CPP:489-515`,
//! `:648-661`), side request/auto-pick and the full/balance gates
//! (`FedSrv/fsmission.cpp:4454-4524`, `:4575-4649`, `:4729-4774`), leader and
//! owner election (`:584-613`), home base (`:1433-1447`) and the join-sync
//! burst (`:4108-4341`). Per-row classification: `docs/parity/rs-h53-join.csv`.
//!
//! The module is pure state plus an injected millisecond clock: no sockets, no
//! threads, no sleeps. `#![forbid(unsafe_code)]` applies crate-wide.

pub mod burst;
pub mod engine;
pub mod world;

pub use burst::Packet;
pub use engine::{
    Config, JoinSession, LogonResult, Mission, PendingView, Score, SeatView, SideView, Snapshot,
};
