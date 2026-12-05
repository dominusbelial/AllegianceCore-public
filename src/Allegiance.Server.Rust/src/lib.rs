#![forbid(unsafe_code)]

//! Dedicated-server architecture boundaries from RUST_SERVER_PLAN.md §5.
//! RS-H17 implements operator configuration; RS-H18 implements IGC framing and
//! static tables I. Other modules remain boundaries without game logic or a
//! runnable networking backend.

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
