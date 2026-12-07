//! Ordered, bounded IO-to-tick input. No listener or production backend.
pub mod ingress;
pub mod mux;
pub mod udp_frame;
pub mod writer;
pub mod ws_upgrade;
pub mod udp_schedule;
