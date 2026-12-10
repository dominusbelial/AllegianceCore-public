//! RS-H48 — the rules boundary (RUST_SERVER_PLAN.md §5): economy and payday
//! rules live under `rules/`; simulation and transport boundaries are
//! untouched by this session. RS-H49 adds the production/loadout slice.

pub mod economy;
pub mod loss;
pub mod matchplay;
pub mod production;
pub mod rotation;
pub mod showcase;
pub mod strategy;
