//! RS-H59 — coverage receipts and reachable-mechanism rows. C#
//! `Server/Server.CivCoverage.cs` is the oracle. Counters are per mission/side;
//! the two dictionaries are bounded by the receipt limits (skills/goals add at
//! most 14 rows per side), so no tick grows the state without bound.
use super::profile::{Profile, TechIdentity};
use super::receipt::{CoverageEventRow, DamageRow, GrantRow, ReachableRow};
use super::tree::{Kind, Tail, Tree};
use std::collections::HashMap;

/// C# `ShowcaseSkill` order quoted by the coverage writer.
pub const SKILLS: [&str; 10] = [
    "Guns",
    "Missiles",
    "Mines",
    "Probes",
    "Chaff",
    "NaniteShip",
    "NaniteStation",
    "PodRescue",
    "DroneBuild",
    "Research",
];
/// C# `ShowcaseSkill` values that count as `fired`; the rest as `completed`.
pub const FIRED: [&str; 5] = ["Guns", "Missiles", "Mines", "Probes", "Chaff"];

#[derive(Debug, Clone, Copy, Default)]
pub struct SideCoverage {
    pub side: i16,
    pub civ: i16,
    /// Per-`SKILLS` counts (`mission.Skills.Count(side, skill)`).
    pub skills: [i64; 10],
    pub flags: i64,
    pub artifacts: i64,
    pub kills: i64,
    pub conquest: i64,
    pub goal_flags: bool,
    pub goal_artifacts: bool,
    pub goal_conquest: bool,
    pub goal_kills: bool,
    pub goal_prosperity: bool,
}

/// C# `CoverageCursor` — the last published count per (side, mechanism).
#[derive(Debug, Default)]
pub struct CoverageCursor {
    counts: HashMap<(i16, String), i64>,
}

/// C# `WriteCivCoverage` rows before serialization.
pub fn rows(
    cursor: &mut CoverageCursor,
    grants: &[GrantRow],
    damage: &[DamageRow],
    sides: &[SideCoverage],
    profile_for: impl Fn(i16) -> Option<Profile>,
    trees: &[Tree<'_>],
) -> (Vec<CoverageEventRow>, Vec<ReachableRow>, Vec<ReachableRow>) {
    let mut events: Vec<CoverageEventRow> = Vec::new();
    for g in grants {
        let stage = if g.kind == "launched" {
            "launched"
        } else if g.kind.starts_with("completed:") {
            "completed"
        } else {
            "granted"
        };
        events.push(CoverageEventRow {
            side: g.side,
            stage: stage.into(),
            mechanism: g.kind.clone(),
            id: g.id,
            count: g.count,
        });
    }
    for d in damage {
        events.push(CoverageEventRow {
            side: d.side,
            stage: "hit".into(),
            mechanism: d.source_kind.clone(),
            id: d.source,
            count: d.hits,
        });
    }
    for side in sides {
        for (name, count) in SKILLS.iter().zip(side.skills.iter()) {
            let prior = cursor
                .counts
                .insert((side.side, (*name).to_string()), *count)
                .unwrap_or(0);
            if *count > prior {
                let stage = if FIRED.contains(name) {
                    "fired"
                } else {
                    "completed"
                };
                events.push(CoverageEventRow {
                    side: side.side,
                    stage: stage.into(),
                    mechanism: (*name).to_string(),
                    id: -1,
                    count: *count - prior,
                });
            }
        }
        for (name, count) in [
            ("goal-flags", side.flags),
            ("goal-artifacts", side.artifacts),
            ("goal-kills", side.kills),
            ("goal-conquest", side.conquest),
        ] {
            let prior = cursor
                .counts
                .insert((side.side, name.to_string()), count)
                .unwrap_or(0);
            if count > prior {
                events.push(CoverageEventRow {
                    side: side.side,
                    stage: "completed".into(),
                    mechanism: name.to_string(),
                    id: -1,
                    count: count - prior,
                });
            }
        }
    }
    let mut out = Vec::new();
    for side in sides {
        let Some(profile) = profile_for(side.side) else {
            continue;
        };
        let Some(tree) = trees.iter().find(|t| t.civ_id == profile.civ) else {
            continue;
        };
        out.push(reachable(&profile, tree, side));
    }
    let reachable = out;
    (events, reachable, Vec::new())
}

/// C# `StrategyCoverageReachable` — hulls/parts the profile can reach plus the
/// mechanisms the core itself offers, all derived from the same core rows.
pub fn reachable(profile: &Profile, tree: &Tree<'_>, side: &SideCoverage) -> ReachableRow {
    let mut available: Vec<TechIdentity> = profile.starting_purchases.clone();
    for route in &profile.routes {
        available.push(TechIdentity {
            kind: match route.target.0 {
                Kind::Develop => "develop",
                Kind::Station => "station",
                Kind::Drone => "drone",
            },
            id: route.target.1,
        });
    }
    let hulls: Vec<i16> = tree
        .core
        .hulls
        .rows()
        .iter()
        .filter(|h| {
            h.group_id >= 0
                && available.contains(&TechIdentity {
                    kind: "hull",
                    id: h.hull_id,
                })
        })
        .map(|h| h.hull_id)
        .collect();
    let part_rows: Vec<&super::tree::Part> = tree
        .parts
        .iter()
        .filter(|p| {
            available.contains(&TechIdentity {
                kind: "part",
                id: p.id,
            }) && p.group_id != u8::MAX
        })
        .collect();
    let mut mechanisms: Vec<String> = Vec::new();
    if !hulls.is_empty() {
        mechanisms.push("hulls".into());
    }
    if part_rows
        .iter()
        .any(|p| matches!(p.tail, Tail::Weapon { .. }))
    {
        mechanisms.push("weapons".into());
    }
    if part_rows
        .iter()
        .any(|p| launcher_kind(tree, p) == Some(LauncherKind::Missile))
    {
        mechanisms.push("missiles".into());
    }
    if part_rows
        .iter()
        .any(|p| launcher_kind(tree, p) == Some(LauncherKind::Mine))
    {
        mechanisms.push("mines".into());
    }
    if part_rows
        .iter()
        .any(|p| launcher_kind(tree, p) == Some(LauncherKind::Probe))
    {
        mechanisms.push("probes".into());
    }
    if part_rows
        .iter()
        .any(|p| launcher_kind(tree, p) == Some(LauncherKind::Chaff))
    {
        mechanisms.push("chaff".into());
    }
    if part_rows.iter().any(|p| {
        matches!(p.tail, Tail::Weapon { .. })
            && weapon_projectile(tree, p).is_some_and(|r| r.power.value() < 0.0)
    }) {
        mechanisms.push("repair".into());
    }
    let rescue_hull = hulls.iter().any(|id| {
        tree.core
            .hulls
            .get(*id)
            .is_some_and(|h| h.habm_capabilities.0 & 0x0002 != 0)
    });
    let rescue_probe = part_rows.iter().any(|p| {
        launcher_kind(tree, p) == Some(LauncherKind::Probe)
            && probe_of(tree, p).is_some_and(|probe| probe.eabm_capabilities.0 & 0x6000 != 0)
    });
    if rescue_hull || rescue_probe {
        mechanisms.push("rescue".into());
    }
    if hulls.iter().any(|id| {
        tree.core
            .hulls
            .get(*id)
            .is_some_and(|h| h.max_weapons > h.max_fixed_weapons)
    }) {
        mechanisms.push("turrets".into());
        mechanisms.push("gunners".into());
    }
    if hulls.iter().any(|id| {
        tree.core
            .hulls
            .get(*id)
            .is_some_and(|h| h.habm_capabilities.0 & 0x0001 != 0)
    }) {
        mechanisms.push("boarding".into());
    }
    if hulls.iter().any(|id| {
        tree.core
            .hulls
            .get(*id)
            .is_some_and(|h| h.habm_capabilities.0 & 0x0020 == 0)
    }) {
        mechanisms.push("ripcord".into());
    }
    if side.goal_flags {
        mechanisms.push("goal-flags".into());
    }
    if side.goal_artifacts {
        mechanisms.push("goal-artifacts".into());
    }
    if side.goal_conquest {
        mechanisms.push("goal-conquest".into());
    }
    if side.goal_kills {
        mechanisms.push("goal-kills".into());
    }
    if side.goal_prosperity {
        mechanisms.push("goal-prosperity".into());
    }
    ReachableRow {
        side: side.side,
        hulls,
        parts: part_rows.iter().map(|p| p.id).collect(),
        mechanisms,
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum LauncherKind {
    Missile,
    Mine,
    Probe,
    Chaff,
}
/// C# `StaticCore.TryBuildExpendableLauncher` dispatch order selects the
/// subtype from which expendable table the launcher's id resolves in.
fn launcher_kind(tree: &Tree<'_>, p: &super::tree::Part) -> Option<LauncherKind> {
    let Tail::Launcher {
        expendable_type_id, ..
    } = p.tail
    else {
        return None;
    };
    if tree.core.missiles.get(expendable_type_id).is_some() {
        Some(LauncherKind::Missile)
    } else if tree.core.mines.get(expendable_type_id).is_some() {
        Some(LauncherKind::Mine)
    } else if tree.core.chaff.get(expendable_type_id).is_some() {
        Some(LauncherKind::Chaff)
    } else if tree.core.probes.get(expendable_type_id).is_some() {
        Some(LauncherKind::Probe)
    } else {
        None
    }
}
fn probe_of<'a>(
    tree: &'a Tree<'_>,
    p: &super::tree::Part,
) -> Option<&'a super::super::super::data::records::Probe> {
    match p.tail {
        Tail::Launcher {
            expendable_type_id, ..
        } => tree.core.probes.get(expendable_type_id),
        _ => None,
    }
}
fn weapon_projectile<'a>(
    tree: &'a Tree<'_>,
    p: &super::tree::Part,
) -> Option<&'a super::super::super::data::records::Projectile> {
    match p.tail {
        Tail::Weapon {
            projectile_type_id, ..
        } => tree.core.projectiles.get(projectile_type_id),
        _ => None,
    }
}
