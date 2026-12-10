//! Service plane: the process's non-simulation contracts (directory first).
//! No listener or production backend.
pub mod admin;
pub mod directory;
pub mod http_client;
pub mod identity;
pub mod metrics;
pub mod results;
pub mod update_apply;
pub mod update_stage;
