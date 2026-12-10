//! RS-H59 — the execution plan installed for unlocked showcases. C#
//! `Strategy/CivExecutionPlan.cs`: a runtime policy marker in the existing
//! selected-plan briefing; no authored plan or wire schema changes. The route
//! and its coverage tail replay the existing gates.
use super::json::f64_text;
use super::portfolio::Choice;
use super::profile::Profile;
use super::tree::{self, Kind, Tree};

pub const DEFAULT_COVERAGE_SHARE: f64 = 0.15;
pub const MAXIMUM_COVERAGE_SHARE: f64 = 0.25;

/// C# `CivExecutionPlan.ValidateCoverageShare`.
pub fn validate_coverage_share(share: f64) -> Result<(), String> {
    if !share.is_finite() || !(0.0..=MAXIMUM_COVERAGE_SHARE).contains(&share) {
        Err("bots.civStrategyCoverageShare must be between 0 and 0.25".into())
    } else {
        Ok(())
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct PlanStep {
    pub action: Kind,
    pub id: i16,
    pub name: String,
    pub asteroid_class: Option<i16>,
}
#[derive(Debug, Clone, PartialEq)]
pub struct ExecutionPlan {
    pub core: String,
    pub core_version: i32,
    pub civ_id: i16,
    pub name: String,
    pub steps: Vec<PlanStep>,
}

/// C# `CivExecutionPlan.Build` — the selected primary+counter routes first, then
/// a legal coverage tail (developments before the rest, by price/kind/id).
pub fn build(
    tree: &Tree<'_>,
    choice: &Choice,
    core_name: &str,
    coverage_share: f64,
) -> Result<ExecutionPlan, String> {
    validate_coverage_share(coverage_share)?;
    let mut state = tree::State::new(tree);
    let mut steps: Vec<PlanStep> = Vec::new();
    for candidate in [choice.primary.as_ref(), choice.counter.as_ref()]
        .into_iter()
        .flatten()
    {
        for key in &candidate.route.steps {
            let node = tree
                .find(key.0, key.1)
                .ok_or_else(|| format!("unknown {} id {}", key.0.name(), key.1))?;
            if state.can_apply(tree, node) {
                add(tree, &mut state, &mut steps, node)?;
            }
        }
    }
    // Remaining research/stations/drones are a legal coverage tail. Runtime
    // readiness is rechecked independently; a missing rock never blocks it.
    let opening = steps.len();
    loop {
        let next = tree
            .nodes
            .iter()
            .filter(|n| state.can_apply(tree, n))
            .min_by(|a, b| {
                let pa = if a.kind == Kind::Develop { 0 } else { 1 };
                let pb = if b.kind == Kind::Develop { 0 } else { 1 };
                pa.cmp(&pb)
                    .then(a.price.cmp(&b.price))
                    .then(a.kind.name().cmp(b.kind.name()))
                    .then(a.id.cmp(&b.id))
            });
        let Some(node) = next else { break };
        add(tree, &mut state, &mut steps, node)?;
    }
    let plan = ExecutionPlan {
        core: core_name.to_string(),
        core_version: tree.core.base.version,
        civ_id: tree.civ_id,
        name: format!(
            "civ-strategy/{}/{}/{}",
            f64_text(coverage_share),
            opening,
            choice.input_hash
        ),
        steps,
    };
    validate(tree, core_name, &plan)?;
    Ok(plan)
}

fn add(
    tree: &Tree<'_>,
    state: &mut tree::State,
    steps: &mut Vec<PlanStep>,
    node: &tree::Node,
) -> Result<(), String> {
    state.apply(tree, node)?;
    steps.push(PlanStep {
        action: node.kind,
        id: node.id,
        name: node.name.clone(),
        asteroid_class: if node.kind == Kind::Station {
            Some(node.asteroid_mask.wrapping_neg() & node.asteroid_mask)
        } else {
            None
        },
    });
    Ok(())
}

/// C# `ResearchPlanCatalog.Validate` for a generated plan.
pub fn validate(tree: &Tree<'_>, core_name: &str, plan: &ExecutionPlan) -> Result<(), String> {
    if plan.core != core_name
        || plan.core_version != tree.core.base.version
        || plan.civ_id != tree.civ_id
        || plan.name.trim().is_empty()
    {
        return Err(format!(
            "plan '{}': schema/core/version/civ mismatch (loaded {core_name}/{}/civ{})",
            plan.name, tree.core.base.version, tree.civ_id
        ));
    }
    let mut state = tree::State::new(tree);
    for (i, step) in plan.steps.iter().enumerate() {
        let node = tree.find(step.action, step.id).ok_or_else(|| {
            format!(
                "plan '{}' civ{} step {}: unknown {} id {}",
                plan.name,
                plan.civ_id,
                i + 1,
                step.action.name(),
                step.id
            )
        })?;
        if node.name != step.name {
            return Err(format!(
                "plan '{}' civ{} step {}: {} {} name changed: expected '{}', loaded '{}'",
                plan.name,
                plan.civ_id,
                i + 1,
                node.kind.name(),
                node.id,
                step.name,
                node.name
            ));
        }
        if !state.can_apply(tree, node) {
            return Err(format!(
                "plan '{}' civ{} step {}: {} {} '{}' prerequisites unsatisfied or obsolete",
                plan.name,
                plan.civ_id,
                i + 1,
                node.kind.name(),
                node.id,
                node.name
            ));
        }
        if node.kind == Kind::Station {
            let ok = step.asteroid_class.is_some_and(|rock| {
                rock > 0 && (rock & (rock.wrapping_sub(1))) == 0 && rock & node.asteroid_mask != 0
            });
            if !ok {
                return Err(format!(
                    "plan '{}' civ{} step {}: station {} requires a single asteroid class in mask {}",
                    plan.name,
                    plan.civ_id,
                    i + 1,
                    node.id,
                    node.asteroid_mask
                ));
            }
        }
        state.apply(tree, node)?;
    }
    Ok(())
}

/// C# `CivExecutionPlan.TryRead`: parse the marker name, rejecting malformed
/// shares, openings beyond the step count and non-hex input hashes.
pub fn try_read(plan: &ExecutionPlan, coverage_share: &mut f64, opening: &mut i32) -> bool {
    *coverage_share = 0.0;
    *opening = 0;
    let fields: Vec<&str> = plan.name.split('/').collect();
    if fields.len() != 4 || fields[0] != "civ-strategy" {
        return false;
    }
    let Ok(share) = fields[1].parse::<f64>() else {
        return false;
    };
    let Ok(open) = fields[2].parse::<i32>() else {
        return false;
    };
    if !share.is_finite()
        || !(0.0..=MAXIMUM_COVERAGE_SHARE).contains(&share)
        || open < 0
        || open as usize > plan.steps.len()
        || fields[3].len() != 64
        || !fields[3].bytes().all(|b| b.is_ascii_hexdigit())
    {
        return false;
    }
    *coverage_share = share;
    *opening = open;
    true
}

/// The `Profile` see also: execution plan derivation only needs the tree.
#[allow(dead_code)]
fn _profile_marker(_: &Profile) {}
