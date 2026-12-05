#![forbid(unsafe_code)]

//! Dedicated-server architecture boundaries from RUST_SERVER_PLAN.md §5.
//! These modules deliberately contain no implementation or game rules.

pub mod broadcast;
pub mod collision;
pub mod config;
pub mod data;
pub mod sim;
pub mod tick;
pub mod transport;
pub mod visibility;
pub mod wire;
pub mod world;
