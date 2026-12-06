//! RS-H25 TCP admission/read boundary. No server startup is wired here.
//!
//! Nonblocking sockets and caller-owned readiness/timer turns; no per-peer thread,
//! async runtime, tick-thread IO or write queue. H26 consumes borrowed packets and
//! must reserve/copy before returning. H27 owns egress. All TCP outer framing is
//! C# port policy (TcpTransport.cs), rather than native DirectPlay wire format.
pub mod tcp_read;
