//! Directory and discovery service plane (RS-H32).
//!
//! Two contracts live here: the UDP "Find Server" responder a client probes on
//! the LAN/VPN (`discovery`), and the lobby listing client the server drives to
//! publish itself (`client`), plus the sim-thread discovered-object membership
//! latch (`latch`) the responder's facts come from. Every JSON byte is written
//! by the small C#-compatible writer in `json`; the payload contracts are
//! byte-compared against the unchanged C# components by
//! `tools/rs-directory-oracle/check.py`.
pub mod client;
pub mod discovery;
pub mod json;
pub mod latch;

pub use client::{
    Client, GameParams, HttpTransport, MissionListing, Outcome, Payload, Response, Settings, State,
    Transport, TransportError,
};
pub use discovery::{Engine, HostLink, Request, Server, Snapshot};
pub use latch::Latch;
