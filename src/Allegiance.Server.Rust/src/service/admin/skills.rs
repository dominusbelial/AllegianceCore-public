//! The skills-telemetry request latch and its emission — port of
//! `Server.Skills.cs` (SC-1) and the row format of
//! `Model/SkillTelemetry.cs:98-116`. The console `skills` command calls
//! `RequestSkills` (thread-safe: an atomic exchange); the next simulation
//! pass calls `PrintRequestedSkills`, which clears the latch and writes every
//! mission's skill rows to the console. Nothing sleeps and nothing spawns.
//!
//! The counters themselves are recorded by the sim (RS-H66 telemetry); this
//! plane owns the latch, the side ordering, the catalogue and the exact row
//! format — the caller supplies the counts as facts (all zero in the oracle
//! scenarios; a live server feeds them from `Mission.Skills`).

/// `SkillTelemetry.Catalogue` (`Model/SkillTelemetry.cs:43-77`): the skill
/// ids and their coverage minimums, in wire order.
pub const CATALOGUE: [(&str, i64); 32] = [
    ("flight", 50),
    ("warp", 20),
    ("autopilot", 5),
    ("targeting", 50),
    ("guns", 1000),
    ("missiles", 100),
    ("chaff", 10),
    ("booster", 20),
    ("cloak", 5),
    ("probes", 10),
    ("scouting", 10),
    ("mines", 5),
    ("ship-damage", 100),
    ("station-damage", 20),
    ("station-kills", 1),
    ("nanite-ship", 10),
    ("nanite-station", 10),
    ("order-goto", 5),
    ("order-attack", 5),
    ("order-build", 2),
    ("order-repair", 2),
    ("drone-build", 2),
    ("drone-mine", 10),
    ("eject", 10),
    ("pod-rescue", 2),
    ("dock", 20),
    ("relaunch", 20),
    ("purchase", 20),
    ("research", 5),
    ("chat", 5),
    ("voice", 5),
    ("ship-kills", 20),
];

/// One mission's skill rows (`Mission.Skills`: the match number and the
/// per-side counters).
#[derive(Clone, Debug, Default)]
pub struct MissionSkills {
    /// `SkillTelemetry.Match` (`Server.Skills.cs:6` `_skillMatchNumber`).
    pub match_number: i64,
    /// The mission's sides, in id order (`_sides.OrderBy(s => s.Key)`).
    pub sides: Vec<SideSkills>,
}

/// One side's counters.
#[derive(Clone, Debug, Default)]
pub struct SideSkills {
    pub side: i16,
    /// The per-catalogue skill counts, in [`CATALUE`] order.
    pub counts: [i64; 32],
    /// The non-zero damage buckets, sparse: (target 0=ship/1=station, type,
    /// count) sorted by (target, type) — the emission order of
    /// `SkillTelemetry.Write`.
    pub damage: Vec<(u8, u8, i64)>,
}

impl MissionSkills {
    /// `SkillTelemetry.Write` (`Model/SkillTelemetry.cs:98-116`): the
    /// snapshot rows, in the side-key order the C# dictionary emits.
    pub fn write_lines(&self, out: &mut Vec<String>) {
        let mut sides: Vec<&SideSkills> = self.sides.iter().collect();
        sides.sort_by_key(|s| s.side);
        for side in sides {
            let prefix = format!("[skills] match {} side {}", self.match_number, side.side);
            out.push(format!("{prefix} snapshot"));
            let counts: Vec<String> = CATALOGUE
                .iter()
                .zip(side.counts.iter())
                .map(|((id, _), count)| format!("{id} {count}"))
                .collect();
            out.push(format!("{prefix}: {}", counts.join(" ")));
            let covered = CATALOGUE
                .iter()
                .zip(side.counts.iter())
                .filter(|((_, minimum), count)| **count >= *minimum)
                .count();
            out.push(format!("{prefix} coverage {covered}/{}", CATALOGUE.len()));
            let damage: Vec<String> = side
                .damage
                .iter()
                .map(|(target, kind, count)| {
                    format!(
                        "{}-{kind} {count}",
                        if *target == 1 { "station" } else { "ship" }
                    )
                })
                .collect();
            out.push(format!("{prefix} damage-types: {}", damage.join(" ")));
        }
    }
}

/// The `_skillsRequested` latch (`Interlocked.Exchange` semantics).
#[derive(Debug, Default)]
pub struct Skills {
    requested: bool,
}

impl Skills {
    /// `RequestSkills` (`Server.Skills.cs:10`).
    pub fn request(&mut self) {
        self.requested = true;
    }

    /// `PrintRequestedSkills` (`Server.Skills.cs:11-15`): true when this pass
    /// must emit the skill rows (the latch clears exactly once per request;
    /// concurrent/queued requests coalesce into one emission).
    pub fn take(&mut self) -> bool {
        std::mem::take(&mut self.requested)
    }
}
