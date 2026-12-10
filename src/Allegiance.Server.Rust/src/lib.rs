#![cfg_attr(not(feature = "perf-count-alloc"), forbid(unsafe_code))]

//! Dedicated-server architecture boundaries from RUST_SERVER_PLAN.md §5.
//! RS-H17 implements operator configuration; RS-H18–H23 implement cold data
//! and map boot. RS-H24 supplies empty-world ownership and ordered tick phases.
//! Simulation and transport modules remain boundaries; no runnable backend.

pub mod broadcast;
pub mod collision;
pub mod config;
pub mod data;
pub mod net;
pub mod perf;
pub mod rules;
pub mod server;
pub mod service;
pub mod session;
pub mod sim;
pub mod tick;
pub mod transport;
pub mod visibility;
pub mod wire;
pub mod world;
