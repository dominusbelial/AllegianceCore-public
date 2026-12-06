//! Diagnostic RS-H22 envelope. Reuses H18/19 row bytes, raw IEEE fields and
//! ordinal JSON property order; transcripts count public IMapRandom calls,
//! not the extra internal subtractive sample used for large Next ranges.
use super::{Draw, Error, Topology};
use crate::data::canonical::{Canonical, object};
use serde_json::{Value, json};

pub fn draws(draws: &[Draw]) -> Value {
    Value::Array(
        draws
            .iter()
            .map(|d| match *d {
                Draw::Next(v) => json!({"Operation":"Next","Arg0":0,"Arg1":0,"Value":v as u32}),
                Draw::Range(min, max, v) => {
                    json!({"Operation":"NextRange","Arg0":min,"Arg1":max,"Value":v as u32})
                }
                Draw::Double(bits) => {
                    json!({"Operation":"NextDouble","Arg0":0,"Arg1":0,"Value":bits})
                }
            })
            .collect(),
    )
}
pub fn graph(graph: &Topology) -> Value {
    object([
        (
            "TeamClustersPerTeam",
            graph.team_clusters_per_team.canonical(),
        ),
        (
            "NeutralClustersPerTeam",
            graph.neutral_clusters_per_team.canonical(),
        ),
        ("OtherClusters", graph.other_clusters.canonical()),
        (
            "Clusters",
            Value::Array(
                graph
                    .clusters
                    .iter()
                    .zip(&graph.cluster_sides)
                    .map(|(c, side)| {
                        object([("Data", c.canonical()), ("SideId", side.canonical())])
                    })
                    .collect(),
            ),
        ),
        (
            "Warps",
            Value::Array(
                graph
                    .warps
                    .iter()
                    .enumerate()
                    .map(|(i, w)| {
                        object([
                            ("Data", w.canonical()),
                            (
                                "DestinationSectorId",
                                graph.destination_sector(i).canonical(),
                            ),
                        ])
                    })
                    .collect(),
            ),
        ),
    ])
}
pub fn outcome(result: &Result<Topology, Error>, transcript: &[Draw]) -> Value {
    let (value, error) = match result {
        Ok(g) => (graph(g), Value::Null),
        Err(e) => (Value::Null, json!({"Class":e.class,"Message":e.message})),
    };
    object([
        ("Schema", json!("rs-decoded-tables/1")),
        ("TopologyVersion", json!("rs-generated-topology/1")),
        ("Outcome", value),
        ("Error", error),
        ("Draws", draws(transcript)),
    ])
}

/// Compare ordinals before length so a skipped interior draw names the first
/// shifted operation/arguments rather than only reporting a shorter array.
pub fn first_draw_difference(expected: &[Draw], actual: &[Draw]) -> Option<String> {
    for (i, (a, b)) in expected.iter().zip(actual).enumerate() {
        if let Some(diff) = crate::data::canonical::first_difference(
            &draws(&[*a])[0],
            &draws(&[*b])[0],
            &format!("Draws[{i}]"),
        ) {
            return Some(diff);
        }
    }
    if expected.len() != actual.len() {
        Some(format!(
            "Draws[{}]: missing/extra draw ({} != {})",
            expected.len().min(actual.len()),
            expected.len(),
            actual.len()
        ))
    } else {
        None
    }
}
