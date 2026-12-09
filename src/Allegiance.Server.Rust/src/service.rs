//! Service plane: the process's non-simulation contracts (directory first).
//! No listener or production backend.
pub mod directory;
pub mod identity;
pub mod update_apply;
pub mod update_stage;
