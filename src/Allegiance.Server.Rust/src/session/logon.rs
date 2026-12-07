//! Logon, ping and leave — the session admission plane (RS-H34).
//!
//! Ported from the inbound dispatcher's three connection-lifecycle handlers
//! (`src/Allegiance.Server/Server.Dispatch.cs:68-418`, `:1962-2015`) and the
//! release path (`Server.Lifecycle.cs:2331-2560`): the full LOGONREQ admission
//! matrix (version, file-set CRC, name policy, RS-H33 identity verdicts, the
//! credential-guess guard, duplicate logon and replacement, standalone ids,
//! ship-id reservation, cookie, the welcome burst), the PING echo with its
//! reply throttle, and graceful LOGOFF / abrupt-disconnect cleanup.
//!
//! The module is pure state plus an injected clock: no sockets, no threads, no
//! sleeps. The proof drivers (`tools/rs-logon-oracle`, the crate's `logon`
//! example) feed it decoded requests and compare its canonical dumps with the
//! unchanged C# server's.
//!
//! Native provenance (read-only reference `/srv/corpus/Allegiance/src`):
//! `FedSrv/FedSrv.CPP` logon (`:4830-4832`, `:6076-6082`), ping (`:4897-4911`),
//! logoff (`:5787-5802`), disconnect (`:4549-4566`) and `FedSrv/fsmission.cpp`
//! (`:482-488`, `:1248-1276`). Every rule is cited per row in
//! `docs/parity/rs-h34-logon.csv`.

pub mod admission;
pub mod guard;
pub mod ping;
pub mod policy;

pub use admission::{
    AckView, Action, Config, LogonOutcome, MapRecord, Mission, PingOutcome, Request, Seated,
    Session, Side,
};
pub use guard::{Failure as CredentialFailure, Guard, Limits};
pub use ping::PingThrottle;
pub use policy::VersionGate;
