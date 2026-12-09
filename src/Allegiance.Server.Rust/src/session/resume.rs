//! Reconnect grace and voluntary side departure — the session resume plane
//! (RS-H57).
//!
//! Ported from the C# server's grace and departure halves:
//!
//! * `src/Allegiance.Server/Server.ReconnectGrace.cs` (P813c/P966/P883) — the
//!   parked-seat table, the park gate, the resume decision and the per-tick
//!   expiry sweep, `DropParkedShipsForMission`, `ReleaseParkedShipScopedCaches`
//!   and the `[reconnect-summary]` counters.
//! * `src/Allegiance.Server/Server.Lifecycle.cs:2331-2856` — `ReleasePeer`,
//!   `ReleasePeerOnRequest`, `ReleasePeerWithReason` and `RetireDepartedPeer`
//!   (the native removal: `CFSShip::~CFSShip` → `AnnounceExit(NULL,
//!   SDR_LOGGEDOFF)` + `Terminate()`, `FedSrv/fsship.cpp:58-68`, reached from
//!   `OnDestroyConnection`, `FedSrv/FedSrv.CPP:4549-4566`).
//! * `src/Allegiance.Server/Server.SideDeparture.cs` / `Server.Lobby.cs`
//!   `MoveToTeamLobby` → `LeaveSideForSwitch` — the voluntary side departure
//!   (`CFSMission::RemovePlayerFromSide`, `FedSrv/fsmission.cpp:848-1160`).
//! * `src/Allegiance.Server/Server.WorldRetirement.cs` (`RetirePerWorldShipState`)
//!   for the ship-keyed caches a retired world discards; the rotation itself is
//!   RS-H52B (`rules::rotation`, called, never duplicated).
//!
//! Native has **no reconnect grace**: a dropped connection's player is deleted
//! on the spot (`FedSrv/FedSrv.CPP:4549-4566`) and a voluntary quit is deleted
//! inside the LOGOFF handler (`:5801`). The grace window, its lease table, the
//! resume token (LOGONREQ port extension, P883) and the duplicate-name
//! refusal-as-flag (LOB-0033) are C#-port policy introduced by P813c, P966,
//! P883, P1026, P1051, P1106 and P884b; every rule cites them.
//!
//! The module is pure state plus an injected millisecond clock: no sockets, no
//! threads, no sleeps. The per-tick lease sweep allocates nothing in steady
//! state (no lease due, or no leases at all).
//!
//! * [`model`] — the seats, ships, leases, caches and the injected config.
//! * [`wire`] — the resume plane's message encoders (C# message classes).
//! * [`engine`] — the state machine: park, resume, expire, rotate, depart.
//!
//! Per-row native/C# classification: `docs/parity/rs-h57-resume.csv`.

pub mod engine;
pub mod model;
pub mod wire;

pub use engine::{Outcome, Receipt, ResumeSession};
pub use model::{
    Account, Caches, Config, Lease, Mission, NA, Peer, SIDE_TEAM_LOBBY, Seat, Ship, Side,
};
pub use wire::Packet;
