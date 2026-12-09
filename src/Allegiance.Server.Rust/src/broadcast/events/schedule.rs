//! Native MoveShips sends/flushes before simulation (FedSrv.CPP:4237-4254).
//! P788c/P822 C# nativeBroadcastOrder snapshots Started mission membership;
//! later transitions/rotation cannot suppress or duplicate a mission's pass.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Phase {
    Before,
    After,
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Step {
    Exports,
    Statuses,
    Detection,
    OwnAndTeamPoses,
    RankedPoses,
    SealSnapshot,
    BeginSnapshot,
    SealGunfire,
    Objectives,
    StaticDiscovery,
    Stations,
    Asteroids,
    Probes,
    Threats,
    Warnings,
    MissileLock,
    Missiles,
    Mining,
    Cloak,
    Track,
}
#[derive(Default, Debug)]
pub struct Schedule {
    pub native: bool,
    before: Vec<u64>,
}
impl Schedule {
    /// `mission` values are generation-qualified instance tokens, not cookies.
    /// Callers route pose/export steps to H61/H62, seal/begin to H60, objectives
    /// to H58, and all remaining steps to Events. A stage callback failure is
    /// contained by the caller's existing Step barrier (P314).
    pub fn before(&mut self, missions: &[(u64, bool)], mut run: impl FnMut(Step, Phase, &[u64])) {
        self.before.clear();
        if !self.native {
            return;
        }
        self.before.extend(
            missions
                .iter()
                .filter_map(|(id, started)| started.then_some(*id)),
        );
        if self.before.is_empty() {
            return;
        }
        for step in [
            Step::Exports,
            Step::Statuses,
            Step::Detection,
            Step::OwnAndTeamPoses,
            Step::RankedPoses,
            Step::SealSnapshot,
            Step::BeginSnapshot,
        ] {
            run(step, Phase::Before, &self.before);
        }
    }
    pub fn includes(&self, mission: u64, phase: Phase) -> bool {
        !self.native
            || match phase {
                Phase::Before => self.before.contains(&mission),
                Phase::After => !self.before.contains(&mission),
            }
    }
    /// Combat seal always precedes objectives, exports and ordinary pose suffix;
    /// statics and owner feedback remain post-combat even in native mode.
    pub fn after(&self, mut run: impl FnMut(Step, Phase, &[u64])) {
        for step in [
            Step::SealGunfire,
            Step::Objectives,
            Step::Exports,
            Step::StaticDiscovery,
            Step::Statuses,
            Step::Detection,
            Step::OwnAndTeamPoses,
            Step::Stations,
            Step::Asteroids,
            Step::Probes,
            Step::RankedPoses,
            Step::Threats,
            Step::Warnings,
            Step::MissileLock,
            Step::Missiles,
            Step::Mining,
            Step::Cloak,
            Step::Track,
            Step::SealSnapshot,
        ] {
            run(step, Phase::After, &self.before);
        }
    }
}
