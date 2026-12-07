//! Enrollment and trust service plane (RS-H33).
//!
//! The lobby-facing trust contracts of the game server, ported from
//! `Server.Identity.cs` (join-token binding and the replay cache),
//! `RegisteredCallsignCache.cs` (the fail-open reserved-callsign cache) and
//! the enrollment half of `LobbyHeartbeat.cs` (device grant/poll and the
//! credential file), with the token rules of
//! `Allegiance.Core/Identity/JoinTokens.cs`. The listing half of the heartbeat
//! is RS-H32 (`service::directory`) and is not repeated here.
//!
//! Native/policy classification: nearly all of this task is C#-port policy —
//! native Allegiance authenticated zone tickets through a different auth
//! service (`FedSrv/FedSrv.CPP:5824-5904` validates the opaque ticket and uses
//! its canonical name/ID; the modern lobby device grant, JWT join tokens,
//! reserved-callsign cache and enrollment file have no native counterpart).
//! Each rule cites its C# source in the module docs and in
//! `docs/parity/rs-h33-identity.csv`.
//!
//! All scheduling takes an injected clock; nothing sleeps.
pub mod bind;
pub mod callsign;
pub mod crypto;
pub mod enroll;
pub mod http;
pub mod token;
