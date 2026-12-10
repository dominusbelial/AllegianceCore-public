//! RS-H59 — research completion attribution. C# `Server/Server.ResearchTelemetry.cs`
//! is the oracle: one `[research-done]` line per actual completion callback and
//! a per-side `[research]` summary scoped to the world. Log-only; no wire
//! message and no simulation state is touched.
use super::receipt::{WorldFacts, research_receipt};
use std::collections::HashMap;

/// C# `ResearchReceipts` (weak mission key): count, first and last completion.
#[derive(Debug, Default)]
pub struct ResearchReceipts {
    sides: HashMap<i16, (i64, f64, f64)>,
}

/// C# `RecordResearchCompletion`. Returns the console lines in production
/// order (the strategy receipt first, then the per-completion line).
#[allow(clippy::too_many_arguments)]
pub fn record(
    receipts: &mut ResearchReceipts,
    world: &WorldFacts,
    civ_strategy: bool,
    side: i16,
    civ: i16,
    civ_name: &str,
    tech: i16,
    tech_name: &str,
    now: f64,
) -> Vec<String> {
    let mut out = Vec::new();
    if civ_strategy {
        out.push(format!(
            "[civ-strategy] {}",
            research_receipt(world, side, civ, tech, now)
        ));
    }
    let prior = receipts.sides.get(&side).copied().unwrap_or((0, 0.0, 0.0));
    receipts.sides.insert(
        side,
        (prior.0 + 1, if prior.0 == 0 { now } else { prior.1 }, now),
    );
    out.push(format!(
        "[research-done] side {side} civ {civ} '{civ_name}' tech {tech} '{tech_name}' at sim-t {}",
        format_0_3(now)
    ));
    out
}

/// C# `WriteResearchSummary` — one line per side of the world, in side order.
pub fn summary(receipts: &ResearchReceipts, sides: &[(i16, i16)], match_no: i64) -> Vec<String> {
    sides
        .iter()
        .map(|(side, civ)| {
            let tally = receipts.sides.get(side).copied().unwrap_or((0, 0.0, 0.0));
            let first = if tally.0 == 0 {
                "none".to_string()
            } else {
                format_0_3(tally.1)
            };
            let last = if tally.0 == 0 {
                "none".to_string()
            } else {
                format_0_3(tally.2)
            };
            format!(
                "[research] match {match_no} side {side} civ {civ}: {} developments, first at {first}, last at {last}",
                tally.0
            )
        })
        .collect()
}

/// C# `ToString("0.###", InvariantCulture)` — up to three decimals, trailing
/// zeros trimmed, round half away from zero, never an exponent.
pub fn format_0_3(value: f64) -> String {
    if !value.is_finite() {
        return if value.is_nan() {
            "NaN".into()
        } else if value < 0.0 {
            "-Infinity".into()
        } else {
            "Infinity".into()
        };
    }
    let rounded = (value * 1000.0).round() / 1000.0;
    let mut text = format!("{rounded:.3}");
    if text.contains('.') {
        while text.ends_with('0') {
            text.pop();
        }
        if text.ends_with('.') {
            text.pop();
        }
    }
    if text == "-0" { "0".into() } else { text }
}
