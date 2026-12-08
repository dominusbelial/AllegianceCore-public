//! Serial simulation call graph and ordered side effects (§5).
//! Reserved boundary only; implementation belongs to later Rust port sessions.

pub mod motion;

/// RS-H40 ship parts and resources (mount slots, shield/energy/fuel/ammo,
/// cloak, cooldown, reload, first-fire eligibility).
pub mod equipment;

/// RS-H36 ordered sector phases and synchronous stage hooks.
pub mod stages;

pub mod fire;
