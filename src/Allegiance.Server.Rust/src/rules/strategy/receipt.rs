//! RS-H59 — bounded strategy receipts and their canonical JSON. C#
//! `Server/StrategyReceiptJsonContext.cs` is the oracle: `camelCase` property
//! names, compact documents, `.NET` shortest numbers. Every document is
//! diagnostic (`[civ-strategy]` / `[civ-coverage]` console lines); no wire
//! message carries it.
use super::json::{self, array, f32_text, f64_text, object};
use super::portfolio::{Candidate, Choice, FittedPart, PortfolioSettings, Spike};
use super::profile::ProfileSettings;
use super::tree::Kind;

fn node(kind: &str, id: i16) -> String {
    object(&[("kind", json::escape(kind)), ("id", id.to_string())])
}
fn node_kind(kind: Kind, id: i16) -> String {
    node(kind.name(), id)
}
fn fitted(parts: &[FittedPart]) -> String {
    array(
        &parts
            .iter()
            .map(|p| {
                object(&[
                    ("id", p.id.to_string()),
                    ("mount", p.mount.to_string()),
                    ("amount", p.amount.to_string()),
                ])
            })
            .collect::<Vec<_>>(),
    )
}
fn settings(settings: &ProfileSettings) -> String {
    object(&[
        ("developments", json::bool_text(settings.developments)),
        ("shipyard", json::bool_text(settings.shipyard)),
        ("expansion", json::bool_text(settings.expansion)),
        ("tactical", json::bool_text(settings.tactical)),
        ("supremacy", json::bool_text(settings.supremacy)),
        ("miners", settings.miners.to_string()),
    ])
}
fn assumptions(options: &PortfolioSettings) -> String {
    object(&[
        ("funding", f64_text(options.funding)),
        ("distance", f64_text(options.distance)),
        ("pilots", options.pilots.to_string()),
        ("crewPerShip", options.crew_per_ship.to_string()),
        ("window", f64_text(options.window)),
        ("researchTimeScale", f64_text(options.research_time_scale)),
        ("goals", json::escape(&options.goals)),
        ("map", json::escape(&options.map)),
        (
            "mapSeed",
            options
                .map_seed
                .map_or_else(|| "null".into(), |v| v.to_string()),
        ),
    ])
}
fn spikes(spikes: &[Spike]) -> String {
    array(
        &spikes
            .iter()
            .map(|s| {
                object(&[
                    ("duty", json::escape(s.duty)),
                    ("hull", s.hull.to_string()),
                    ("station", s.station.to_string()),
                    ("parts", fitted(&s.parts)),
                    ("ships", s.ships.to_string()),
                    ("crew", s.crew.to_string()),
                    ("price", f64_text(s.price)),
                    ("travelSeconds", f64_text(s.travel_seconds)),
                    ("power", f64_text(s.power)),
                    ("oreCycleSeconds", f64_text(s.ore_cycle_seconds)),
                ])
            })
            .collect::<Vec<_>>(),
    )
}
fn summary(c: &Candidate) -> String {
    object(&[
        ("target", node_kind(c.route.target.0, c.route.target.1)),
        ("score", f64_text(c.score)),
        ("funding", c.route.funding.to_string()),
        ("criticalSeconds", f64_text(c.route.critical_seconds)),
        ("serialSeconds", f64_text(c.route.serial_seconds)),
        ("routeCount", c.route.steps.len().to_string()),
        (
            "route",
            array(
                &c.route
                    .steps
                    .iter()
                    .take(40)
                    .map(|k| node_kind(k.0, k.1))
                    .collect::<Vec<_>>(),
            ),
        ),
        (
            "gains",
            array(&[
                f64_text(c.ship_gain),
                f64_text(c.base_gain),
                f64_text(c.economy_gain),
                f64_text(c.support_gain),
            ]),
        ),
        ("spikes", spikes(&c.spikes)),
    ])
}
fn summaries(candidates: &[Candidate]) -> String {
    array(&candidates.iter().map(summary).collect::<Vec<_>>())
}

/// One mission/world scope's public facts the receipts quote.
#[derive(Debug, Clone)]
pub struct WorldFacts {
    pub match_no: i64,
    pub cookie: u32,
    /// `(side id, civ id, home cluster ids)` in side order.
    pub sides: Vec<(i16, i16, Vec<i16>)>,
}

/// C# `StrategyChoiceReceipt` for one side (`Server.CivStrategy.cs:91-97`).
pub fn choice_receipt(
    world: &WorldFacts,
    seed: i32,
    map: &str,
    swapped: bool,
    side_index: usize,
    profile: &super::profile::Profile,
    choice: &Choice,
) -> String {
    let (side, civ, sectors) = &world.sides[side_index];
    let home_slot = if swapped {
        (world.sides.len() - 1 - side_index) as i16
    } else {
        *side
    };
    object(&[
        ("kind", json::escape("choice")),
        ("match", world.match_no.to_string()),
        ("cookie", world.cookie.to_string()),
        ("seed", seed.to_string()),
        ("side", side.to_string()),
        ("civ", civ.to_string()),
        ("core", json::escape(&profile.core_identity)),
        ("version", profile.core_version.to_string()),
        ("map", json::escape(map)),
        ("homeSlot", home_slot.to_string()),
        (
            "homeSectors",
            array(&sectors.iter().map(|s| s.to_string()).collect::<Vec<_>>()),
        ),
        ("settings", settings(&profile.settings)),
        ("inputHash", json::escape(&choice.input_hash)),
        (
            "opponents",
            array(
                &choice
                    .opponents
                    .iter()
                    .map(|s| s.to_string())
                    .collect::<Vec<_>>(),
            ),
        ),
        ("assumptions", assumptions(&choice.assumptions)),
        (
            "primary",
            choice
                .primary
                .as_ref()
                .map_or_else(|| "null".into(), summary),
        ),
        (
            "counter",
            choice
                .counter
                .as_ref()
                .map_or_else(|| "null".into(), summary),
        ),
        ("alternatives", summaries(&choice.alternatives)),
        (
            "counterAlternatives",
            summaries(&choice.counter_alternatives),
        ),
        (
            "rejections",
            array(
                &choice
                    .rejections
                    .iter()
                    .map(|r| json::escape(r))
                    .collect::<Vec<_>>(),
            ),
        ),
    ])
}

pub struct GrantRow {
    pub side: i16,
    pub kind: String,
    pub id: i16,
    pub hull: i16,
    pub count: i64,
    pub amount: f64,
    pub first: f64,
    pub last: f64,
}
pub struct DamageRow {
    pub side: i16,
    pub victim_side: i16,
    pub victim_hull: i16,
    pub source_kind: String,
    pub source: i16,
    pub damage_type: u8,
    pub hits: i64,
    pub raw: f64,
    pub removed: f64,
}
pub struct SideRow {
    pub side: i16,
    pub civ: i16,
    pub miners: i32,
    pub ore_aboard: f32,
    pub paydays: i64,
    pub income: f64,
    pub ore: f64,
    pub ore_credits: f64,
    pub station_kills: i64,
    pub station_losses: i64,
}
pub struct WindowFacts {
    pub world: WorldFacts,
    pub sim: f64,
    pub sequence: i32,
    pub final_: bool,
    pub grants: Vec<GrantRow>,
    pub damage: Vec<DamageRow>,
    pub sides: Vec<SideRow>,
    pub overflow_events: i64,
    pub overflow_amount: f64,
}
/// C# `StrategyWindowReceipt`.
pub fn window_receipt(facts: &WindowFacts) -> String {
    object(&[
        ("kind", json::escape("window")),
        ("match", facts.world.match_no.to_string()),
        ("cookie", facts.world.cookie.to_string()),
        ("sim", f64_text(facts.sim)),
        ("sequence", facts.sequence.to_string()),
        ("final", json::bool_text(facts.final_)),
        (
            "grants",
            array(
                &facts
                    .grants
                    .iter()
                    .map(|g| {
                        object(&[
                            ("side", g.side.to_string()),
                            ("kind", json::escape(&g.kind)),
                            ("id", g.id.to_string()),
                            ("hull", g.hull.to_string()),
                            ("count", g.count.to_string()),
                            ("amount", f64_text(g.amount)),
                            ("first", f64_text(g.first)),
                            ("last", f64_text(g.last)),
                        ])
                    })
                    .collect::<Vec<_>>(),
            ),
        ),
        (
            "damage",
            array(
                &facts
                    .damage
                    .iter()
                    .map(|d| {
                        object(&[
                            ("side", d.side.to_string()),
                            ("victimSide", d.victim_side.to_string()),
                            ("victimHull", d.victim_hull.to_string()),
                            ("sourceKind", json::escape(&d.source_kind)),
                            ("source", d.source.to_string()),
                            ("damageType", d.damage_type.to_string()),
                            ("hits", d.hits.to_string()),
                            ("raw", f64_text(d.raw)),
                            ("removed", f64_text(d.removed)),
                        ])
                    })
                    .collect::<Vec<_>>(),
            ),
        ),
        (
            "sides",
            array(
                &facts
                    .sides
                    .iter()
                    .map(|s| {
                        object(&[
                            ("side", s.side.to_string()),
                            ("civ", s.civ.to_string()),
                            ("miners", s.miners.to_string()),
                            ("oreAboard", f32_text(s.ore_aboard)),
                            ("paydays", s.paydays.to_string()),
                            ("income", f64_text(s.income)),
                            ("ore", f64_text(s.ore)),
                            ("oreCredits", f64_text(s.ore_credits)),
                            ("stationKills", s.station_kills.to_string()),
                            ("stationLosses", s.station_losses.to_string()),
                        ])
                    })
                    .collect::<Vec<_>>(),
            ),
        ),
        ("overflowEvents", facts.overflow_events.to_string()),
        ("overflowAmount", f64_text(facts.overflow_amount)),
    ])
}

pub struct CoverageEventRow {
    pub side: i16,
    pub stage: String,
    pub mechanism: String,
    pub id: i16,
    pub count: i64,
}
pub struct ReachableRow {
    pub side: i16,
    pub hulls: Vec<i16>,
    pub parts: Vec<i16>,
    pub mechanisms: Vec<String>,
}
pub struct CoverageFacts {
    pub world: WorldFacts,
    pub sim: f64,
    pub sequence: i32,
    pub final_: bool,
    pub share: f64,
    pub events: Vec<CoverageEventRow>,
    pub reachable: Vec<ReachableRow>,
    pub overflow_events: i64,
    pub overflow_amount: f64,
}
/// C# `StrategyCoverageWindow`.
pub fn coverage_receipt(facts: &CoverageFacts) -> String {
    object(&[
        ("kind", json::escape("window")),
        ("match", facts.world.match_no.to_string()),
        ("cookie", facts.world.cookie.to_string()),
        ("sim", f64_text(facts.sim)),
        ("sequence", facts.sequence.to_string()),
        ("final", json::bool_text(facts.final_)),
        ("share", f64_text(facts.share)),
        (
            "events",
            array(
                &facts
                    .events
                    .iter()
                    .map(|e| {
                        object(&[
                            ("side", e.side.to_string()),
                            ("stage", json::escape(&e.stage)),
                            ("mechanism", json::escape(&e.mechanism)),
                            ("id", e.id.to_string()),
                            ("count", e.count.to_string()),
                        ])
                    })
                    .collect::<Vec<_>>(),
            ),
        ),
        (
            "reachable",
            array(
                &facts
                    .reachable
                    .iter()
                    .map(|r| {
                        object(&[
                            ("side", r.side.to_string()),
                            (
                                "hulls",
                                array(&r.hulls.iter().map(|h| h.to_string()).collect::<Vec<_>>()),
                            ),
                            (
                                "parts",
                                array(&r.parts.iter().map(|p| p.to_string()).collect::<Vec<_>>()),
                            ),
                            (
                                "mechanisms",
                                array(
                                    &r.mechanisms
                                        .iter()
                                        .map(|m| json::escape(m))
                                        .collect::<Vec<_>>(),
                                ),
                            ),
                        ])
                    })
                    .collect::<Vec<_>>(),
            ),
        ),
        ("overflowEvents", facts.overflow_events.to_string()),
        ("overflowAmount", f64_text(facts.overflow_amount)),
    ])
}

/// C# `StrategyResearchReceipt`.
pub fn research_receipt(world: &WorldFacts, side: i16, civ: i16, tech: i16, sim: f64) -> String {
    object(&[
        ("kind", json::escape("research")),
        ("match", world.match_no.to_string()),
        ("cookie", world.cookie.to_string()),
        ("side", side.to_string()),
        ("civ", civ.to_string()),
        ("tech", tech.to_string()),
        ("sim", f64_text(sim)),
    ])
}
