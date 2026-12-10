//! RS-H59 — the seeded portfolio policy. C# `Strategy/CivPortfolio.cs` is the
//! oracle: exact `ResearchState` replay for legality, explicit power/funding/
//! time utility as estimates (never native game rules). Selection draws are the
//! SHA-256 of the canonical portfolio input — two `u32` indices, no RNG.
use super::super::super::data::catalog::StaticCore;
use super::super::super::data::core_parts::TechMask;
use super::json;
use super::profile::{self, Profile, Route, TechIdentity};
use super::tree::{self, Equipment, Kind, Part, Tail, Tree};
use std::collections::HashSet;

/// C# `PortfolioSettings` — public planning assumptions, never inferred from
/// hidden mission state.
#[derive(Debug, Clone, PartialEq)]
pub struct PortfolioSettings {
    pub funding: f64,
    pub distance: f64,
    pub pilots: i32,
    pub crew_per_ship: i32,
    pub window: f64,
    pub research_time_scale: f64,
    pub goals: String,
    pub map: String,
    pub map_seed: Option<i32>,
}
impl Default for PortfolioSettings {
    fn default() -> Self {
        Self {
            funding: 30000.0,
            distance: 1000.0,
            pilots: 6,
            crew_per_ship: 3,
            window: 30.0,
            research_time_scale: 1.0,
            goals: "default".into(),
            map: String::new(),
            map_seed: None,
        }
    }
}
impl PortfolioSettings {
    pub fn validate(&self) -> Result<(), String> {
        let ok = self.funding.is_finite()
            && self.funding > 0.0
            && self.distance.is_finite()
            && self.distance >= 0.0
            && self.pilots > 0
            && self.crew_per_ship > 0
            && self.window.is_finite()
            && self.window > 0.0
            && self.research_time_scale.is_finite()
            && self.research_time_scale > 0.0;
        if ok {
            Ok(())
        } else {
            Err("invalid public portfolio assumptions".into())
        }
    }
    /// The exact `PortfolioInput` document serialized by C#
    /// `StrategyJsonContext.Default.PortfolioInput` (compact, declared order).
    fn input_json(
        &self,
        identity: &str,
        version: i32,
        civ: i16,
        settings: &profile::ProfileSettings,
        seed: i64,
        opponents: &[i16],
    ) -> String {
        let mut text = String::with_capacity(420);
        text.push_str("{\"CoreIdentity\":");
        text.push_str(&json::escape(identity));
        text.push_str(",\"CoreVersion\":");
        text.push_str(&version.to_string());
        text.push_str(",\"Civ\":");
        text.push_str(&civ.to_string());
        text.push_str(",\"Settings\":");
        text.push_str(&json::object(&[
            ("Developments", json::bool_text(settings.developments)),
            ("Shipyard", json::bool_text(settings.shipyard)),
            ("Expansion", json::bool_text(settings.expansion)),
            ("Tactical", json::bool_text(settings.tactical)),
            ("Supremacy", json::bool_text(settings.supremacy)),
            ("Miners", settings.miners.to_string()),
        ]));
        text.push_str(",\"Seed\":");
        text.push_str(&seed.to_string());
        text.push_str(",\"Options\":");
        text.push_str(&json::object(&[
            ("Funding", json::f64_text(self.funding)),
            ("Distance", json::f64_text(self.distance)),
            ("Pilots", self.pilots.to_string()),
            ("CrewPerShip", self.crew_per_ship.to_string()),
            ("Window", json::f64_text(self.window)),
            (
                "ResearchTimeScale",
                json::f64_text(self.research_time_scale),
            ),
            ("Goals", json::escape(&self.goals)),
            ("Map", json::escape(&self.map)),
            (
                "MapSeed",
                self.map_seed
                    .map_or_else(|| "null".into(), |v| v.to_string()),
            ),
        ]));
        text.push_str(",\"Opponents\":");
        text.push_str(&json::array(
            &opponents.iter().map(|c| c.to_string()).collect::<Vec<_>>(),
        ));
        text.push('}');
        text
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct FittedPart {
    pub id: i16,
    pub mount: i32,
    pub amount: i32,
}
#[derive(Debug, Clone)]
pub struct Spike {
    pub duty: &'static str,
    pub hull: i16,
    pub station: i16,
    pub parts: Vec<FittedPart>,
    pub ships: i32,
    pub crew: i32,
    pub price: f64,
    pub travel_seconds: f64,
    pub power: f64,
    pub ore_cycle_seconds: f64,
}
#[derive(Debug, Clone)]
pub struct Candidate {
    pub id: String,
    pub route: Route,
    pub score: f64,
    pub ship_gain: f64,
    pub base_gain: f64,
    pub economy_gain: f64,
    pub support_gain: f64,
    pub spikes: Vec<Spike>,
}
/// Two selection draws: the digest's leading `u32` picks the primary inside the
/// close set, bytes 4..8 pick the counter inside its close set.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Draws {
    pub primary: u32,
    pub counter: u32,
    pub primary_close: usize,
    pub counter_close: usize,
}
#[derive(Debug, Clone)]
pub struct Choice {
    pub input_hash: String,
    pub seed: i64,
    pub civ: i16,
    pub opponents: Vec<i16>,
    pub assumptions: PortfolioSettings,
    pub primary: Option<Candidate>,
    pub counter: Option<Candidate>,
    pub alternatives: Vec<Candidate>,
    pub counter_alternatives: Vec<Candidate>,
    pub rejections: Vec<String>,
    pub draws: Draws,
}

/// C# `CivPortfolio.Choose`. `profile` stands in for the cached profile C#
/// verifies with `ReferenceEquals`; its identity is compared instead.
pub fn choose(
    core: &StaticCore,
    profile: &Profile,
    opponents: &[Profile],
    seed: i64,
    options: &PortfolioSettings,
    identity: &str,
) -> Result<Choice, String> {
    options.validate()?;
    let mut enemies: Vec<&Profile> = opponents.iter().collect();
    enemies.sort_by(|a, b| {
        a.civ
            .cmp(&b.civ)
            .then(a.core_identity.cmp(&b.core_identity))
    });
    if enemies
        .iter()
        .any(|p| p.core_identity != profile.core_identity || p.settings != profile.settings)
    {
        return Err("opponent profiles must share core and research settings".into());
    }
    if profile.core_identity != identity {
        return Err("profile belongs to another core".into());
    }
    let enemy_civs: Vec<i16> = enemies.iter().map(|p| p.civ).collect();
    let input = options.input_json(
        &profile.core_identity,
        profile.core_version,
        profile.civ,
        &profile.settings,
        seed,
        &enemy_civs,
    );
    let hash = profile::sha256_hex(&input);
    let input_hash = hash.iter().map(|b| format!("{b:02X}")).collect::<String>();
    let tree = Tree::new(core, profile.civ, profile.settings.research())
        .ok_or_else(|| format!("civilization {} absent from core", profile.civ))?;
    let enemy_profiles: Vec<Profile> = enemies.iter().map(|p| (*p).clone()).collect();
    let initial = evaluate(&tree, &[], &enemy_profiles, options);
    let before = values(&initial);
    let evaluated: Vec<(&Route, Vec<Spike>)> = profile
        .routes
        .iter()
        .filter(|r| r.target.0 != Kind::Drone)
        .map(|route| {
            (
                route,
                evaluate(&tree, &route.steps, &enemy_profiles, options),
            )
        })
        .collect();
    // Each dimension is normalized against the attainable core power.
    let mut reference = [0.0f64; 4];
    for i in 0..4 {
        let attainable = evaluated
            .iter()
            .map(|(_, spikes)| values(spikes)[i])
            .fold(0.0f64, f64::max);
        reference[i] = f64::max(1.0, f64::max(before[i], 0.10 * attainable));
    }
    let mut candidates: Vec<Candidate> = Vec::new();
    let mut no_gain = 0usize;
    let mut no_fieldable = 0usize;
    for (route, spikes) in &evaluated {
        let after = values(spikes);
        let gain = [
            ((reference[0] + after[0]) / (reference[0] + before[0])).ln(),
            ((reference[1] + after[1]) / (reference[1] + before[1])).ln(),
            ((reference[2] + after[2]) / (reference[2] + before[2])).ln(),
            ((reference[3] + after[3]) / (reference[3] + before[3])).ln(),
        ];
        let benefit = 0.45 * gain[0] + 0.30 * gain[1] + 0.15 * gain[2] + 0.10 * gain[3];
        if spikes.iter().all(|s| s.ships == 0) {
            no_fieldable += 1;
            continue;
        }
        if benefit <= 0.0 {
            no_gain += 1;
            continue;
        }
        let time = critical_seconds(&tree, route, options);
        let score = benefit / (1.0 + route.funding as f64 / options.funding + time / 300.0);
        let id = route
            .steps
            .iter()
            .map(|(kind, id)| format!("{}:{id}", kind.name()))
            .collect::<Vec<_>>()
            .join("/");
        candidates.push(Candidate {
            id,
            route: Route {
                critical_seconds: time,
                ..(*route).clone()
            },
            score,
            ship_gain: gain[0],
            base_gain: gain[1],
            economy_gain: gain[2],
            support_gain: gain[3],
            spikes: spikes.clone(),
        });
    }
    let mut ranked = candidates;
    ranked.sort_by(|a, b| b.score.total_cmp(&a.score).then(a.id.cmp(&b.id)));
    // Only near-optimal variety, bounded to three complete useful portfolios.
    let close: Vec<Candidate> = if ranked.is_empty() {
        Vec::new()
    } else {
        ranked
            .iter()
            .filter(|c| c.score >= ranked[0].score * 0.8)
            .take(3)
            .cloned()
            .collect()
    };
    let primary_index = (u32::from_le_bytes([hash[0], hash[1], hash[2], hash[3]]) as usize)
        .wrapping_rem(close.len().max(1));
    let primary: Option<Candidate> = close.get(primary_index).cloned();
    // A second path earns value from opposing defense/mobility and
    // complementary duties; shared prerequisites are free in marginal cost.
    let mut incompatible = 0usize;
    let primary_power = primary
        .as_ref()
        .map_or_else(|| before, |p| values(&p.spikes));
    let mut counter_ranked: Vec<(Candidate, f64)> = Vec::new();
    for c in ranked.iter() {
        let same_target = primary
            .as_ref()
            .is_some_and(|p| p.route.target == c.route.target);
        let adds = c
            .route
            .steps
            .iter()
            .any(|k| primary.as_ref().is_none_or(|p| !p.route.steps.contains(k)));
        if same_target || !adds {
            continue;
        }
        let Some(combined) = combine(&tree, primary.as_ref(), c) else {
            incompatible += 1;
            continue;
        };
        let spikes = evaluate(&tree, &combined, &enemy_profiles, options);
        let power = values(&spikes);
        let gains =
            [0, 1, 2, 3].map(|i| ((reference[i] + power[i]) / (reference[i] + before[i])).ln());
        let weights = [0.45, 0.30, 0.15, 0.10];
        let marginal: f64 = (0..4)
            .map(|i| {
                weights[i]
                    * ((reference[i] + power[i]).ln() - (reference[i] + primary_power[i]).ln())
            })
            .sum();
        let benefit = 0.45 * gains[0] + 0.30 * gains[1] + 0.15 * gains[2] + 0.10 * gains[3];
        let cost: f64 = combined
            .iter()
            .map(|k| tree.find(k.0, k.1).expect("combined node").price as f64)
            .sum();
        let time = critical_seconds(
            &tree,
            &Route {
                steps: combined.clone(),
                ..c.route.clone()
            },
            options,
        );
        let score = if marginal > 0.0 {
            benefit / (1.0 + cost / options.funding + time / 300.0)
        } else {
            0.0
        };
        counter_ranked.push((
            Candidate {
                score,
                spikes,
                ship_gain: gains[0],
                base_gain: gains[1],
                economy_gain: gains[2],
                support_gain: gains[3],
                ..c.clone()
            },
            score,
        ));
    }
    counter_ranked.retain(|(_, score)| *score > 0.0);
    counter_ranked.sort_by(|a, b| b.1.total_cmp(&a.1).then(a.0.id.cmp(&b.0.id)));
    let counter_close: Vec<Candidate> = if counter_ranked.is_empty() {
        Vec::new()
    } else {
        counter_ranked
            .iter()
            .filter(|(_, score)| *score >= counter_ranked[0].1 * 0.8)
            .take(3)
            .map(|(c, _)| c.clone())
            .collect()
    };
    let counter_index = (u32::from_le_bytes([hash[4], hash[5], hash[6], hash[7]]) as usize)
        .wrapping_rem(counter_close.len().max(1));
    let counter: Option<Candidate> = counter_close.get(counter_index).cloned();
    let mut rejections = vec![
        format!("no-positive-gain={no_gain}"),
        format!("no-fieldable-spike={no_fieldable}"),
        format!(
            "outside-close-set={}",
            ranked.len().saturating_sub(close.len())
        ),
        format!("incompatible-counter-route={incompatible}"),
    ];
    rejections.extend(
        ranked
            .iter()
            .filter(|c| !close.iter().any(|x| x.id == c.id))
            .take(3)
            .map(|c| {
                format!(
                    "{}:{}:score-below-selection-or-close-cap",
                    c.route.target.0.name(),
                    c.route.target.1
                )
            }),
    );
    if ranked.is_empty() {
        rejections.push("no-legal-improving-route".into());
    }
    let draws = Draws {
        primary: u32::from_le_bytes([hash[0], hash[1], hash[2], hash[3]]),
        counter: u32::from_le_bytes([hash[4], hash[5], hash[6], hash[7]]),
        primary_close: close.len(),
        counter_close: counter_close.len(),
    };
    let counter_alternatives = counter_close.clone();
    Ok(Choice {
        input_hash,
        seed,
        civ: profile.civ,
        opponents: enemy_civs,
        assumptions: options.clone(),
        primary,
        counter,
        alternatives: close,
        counter_alternatives,
        rejections,
        draws,
    })
}

fn combine(
    tree: &Tree<'_>,
    primary: Option<&Candidate>,
    counter: &Candidate,
) -> Option<Vec<(Kind, i16)>> {
    let mut keys: Vec<(Kind, i16)> = primary.map_or_else(Vec::new, |p| p.route.steps.clone());
    let mut state = tree::State::from_steps(tree, &keys)?;
    for key in counter.route.steps.clone() {
        if keys.contains(&key) {
            continue;
        }
        let node = tree.find(key.0, key.1)?;
        if !state.can_apply(tree, node) {
            return None;
        }
        state.apply(tree, node).ok()?;
        keys.push(key);
    }
    Some(keys)
}

fn critical_seconds(tree: &Tree<'_>, route: &Route, options: &PortfolioSettings) -> f64 {
    let mut ends: Vec<((Kind, i16), f64)> = Vec::new();
    for key in &route.steps {
        let n = tree.find(key.0, key.1).expect("route node");
        let start = ends
            .iter()
            .filter(|(prev, _)| {
                let p = tree.find(prev.0, prev.1).expect("route node");
                (0..50).any(|b| n.required.0[b] & (p.effects.0[b] | p.local.0[b]) != 0)
            })
            .map(|(_, end)| *end)
            .fold(0.0f64, f64::max);
        let travel = if key.0 == Kind::Station {
            let drone = tree.core.drones.get(n.constructor);
            let hull = drone.and_then(|d| tree.core.hulls.get(d.hull_type_id));
            match (drone, hull) {
                (Some(_), Some(h)) => {
                    options.distance
                        / f64::from(f32::max(
                            1.0,
                            h.speed.value() * tree.civ().gas_base_attributes[0].value(),
                        ))
                }
                _ => 0.0,
            }
        } else {
            0.0
        };
        let build = if key.0 == Kind::Station {
            30.0 / options.research_time_scale
        } else {
            0.0
        };
        ends.push((
            *key,
            start + f64::from(n.seconds) / options.research_time_scale + travel + build,
        ));
    }
    ends.iter().map(|(_, e)| *e).fold(0.0f64, f64::max)
}

fn values(spikes: &[Spike]) -> [f64; 4] {
    ["anti-ship", "anti-base", "miner", "rescue-repair"].map(|duty| {
        spikes
            .iter()
            .filter(|s| s.duty == duty)
            .map(|s| s.power)
            .fold(0.0f64, f64::max)
    })
}

struct Target {
    armor: f32,
    armor_defense: usize,
    shield: f32,
    shield_defense: usize,
    speed: f32,
}

/// C# `CivPortfolio.Evaluate` — delivered power and funding/time utility as
/// explicit estimates; station local masks are tested per station.
pub fn evaluate(
    tree: &Tree<'_>,
    route: &[(Kind, i16)],
    opponents: &[Profile],
    options: &PortfolioSettings,
) -> Vec<Spike> {
    let _ = options.validate();
    let state = tree::State::from_steps(tree, route).expect("evaluated route replays");
    let mut ga = tree.civ().gas_base_attributes.map(|a| a.value());
    for key in route.iter().filter(|k| k.0 == Kind::Develop) {
        let n = tree.find(key.0, key.1).expect("route node");
        for (i, a) in ga.iter_mut().enumerate() {
            *a *= n.attributes[i];
        }
    }
    let mut ship_targets: Vec<Target> = Vec::new();
    for p in opponents {
        let purchased: HashSet<TechIdentity> = p.starting_purchases.iter().copied().collect();
        let mut hulls: Vec<&super::super::super::data::core_parts::Hull> = tree
            .core
            .hulls
            .rows()
            .iter()
            .filter(|h| {
                purchased.contains(&TechIdentity {
                    kind: "hull",
                    id: h.hull_id,
                }) && h.max_fixed_weapons > 0
            })
            .collect();
        hulls.sort_by_key(|h| h.hull_id);
        for h in hulls {
            let shields: Vec<&Part> = tree
                .parts
                .iter()
                .filter(|part| {
                    matches!(part.tail, Tail::Shield { .. })
                        && purchased.contains(&TechIdentity {
                            kind: "part",
                            id: part.id,
                        })
                        && tree
                            .core
                            .hulls
                            .get(h.hull_id)
                            .is_some_and(|hh| tree::can_mount(hh, part, 0))
                })
                .collect();
            let best = shields
                .iter()
                .max_by(|a, b| {
                    let sa = match a.tail {
                        Tail::Shield { max_strength, .. } => max_strength,
                        _ => 0.0,
                    };
                    let sb = match b.tail {
                        Tail::Shield { max_strength, .. } => max_strength,
                        _ => 0.0,
                    };
                    sa.total_cmp(&sb).then(b.id.cmp(&a.id))
                })
                .copied();
            let (shield, shield_defense) = best.map_or((0.0f32, 0usize), |s| match s.tail {
                Tail::Shield {
                    max_strength,
                    defense_type,
                } => (max_strength, usize::from(defense_type)),
                _ => (0.0, 0),
            });
            ship_targets.push(Target {
                armor: h.hit_points.value() * p.attributes[8],
                armor_defense: usize::from(h.defense_type),
                shield: shield * p.attributes[9],
                shield_defense,
                speed: h.speed.value() * p.attributes[0],
            });
        }
    }
    let enemy_speed: f64 = if ship_targets.is_empty() {
        150.0
    } else {
        ship_targets.iter().map(|t| f64::from(t.speed)).sum::<f64>() / ship_targets.len() as f64
    };
    let mut base_targets: Vec<Target> = Vec::new();
    for p in opponents {
        let station = tree
            .core
            .stations
            .get(p.starting_station)
            .expect("profile starting station");
        base_targets.push(Target {
            armor: station.max_armor_hit_points.value() * p.attributes[4],
            armor_defense: usize::from(station.defense_type_armor),
            shield: station.max_shield_hit_points.value() * p.attributes[6],
            shield_defense: usize::from(station.defense_type_shield),
            speed: 0.0,
        });
    }
    let ship_effects: Vec<f64> = (0..20).map(|d| effect(tree, d, &ship_targets)).collect();
    let base_effects: Vec<f64> = (0..20).map(|d| effect(tree, d, &base_targets)).collect();
    let mut effective_stations: Vec<i16> = state
        .stations()
        .iter()
        .map(|id| {
            tree::station_successor(
                tree.core,
                tree.core.stations.get(*id).expect("owned station"),
                &state.dev_techs(),
            )
            .station_type_id
        })
        .collect();
    effective_stations.sort_unstable();
    effective_stations.dedup();
    let mut techs = state.dev_techs();
    for id in &effective_stations {
        techs = tree::union(
            &techs,
            &tree
                .core
                .stations
                .get(*id)
                .expect("effective station")
                .ttbm_effects,
        );
    }
    let mut result: Vec<Spike> = Vec::new();
    for &station_id in &effective_stations {
        let station = tree
            .core
            .stations
            .get(station_id)
            .expect("effective station");
        let buy = |required: &TechMask| tree::buy(required, &station.ttbm_local, &techs);
        let parts: Vec<&Part> = tree
            .parts
            .iter()
            .filter(|p| {
                p.group_id != u8::MAX
                    && buy(&p.required)
                    && !tree::part_obsolete(tree.core, p, &station.ttbm_local, &techs)
            })
            .collect();
        let mut hulls: Vec<&super::super::super::data::core_parts::Hull> = tree
            .core
            .hulls
            .rows()
            .iter()
            .filter(|h| {
                h.group_id >= 0
                    && h.habm_capabilities.0
                        & (super::super::super::data::core_parts::HullCapabilities::LIFEPOD.0
                            | super::super::super::data::core_parts::HullCapabilities::MINER.0
                            | super::super::super::data::core_parts::HullCapabilities::BUILDER.0)
                        == 0
                    && buy(&h.ttbm_required)
                    && !tree::hull_obsolete(tree.core, h, &station.ttbm_local, &techs)
            })
            .collect();
        hulls.sort_by_key(|h| h.hull_id);
        for hull in hulls {
            for duty in ["anti-ship", "anti-base", "rescue-repair"] {
                let fighter_slots = (options.pilots + 1) / 2;
                let strike_slots =
                    std::cmp::min(options.pilots - fighter_slots, (options.pilots + 2) / 3);
                let slots = match duty {
                    "anti-ship" => fighter_slots,
                    "anti-base" => strike_slots,
                    _ => options.pilots - fighter_slots - strike_slots,
                };
                if slots == 0 {
                    continue;
                }
                let turret_slots = hull.hardpoints.iter().filter(|p| !p.fixed).count() as i32;
                let crew = 1 + std::cmp::min(
                    std::cmp::min(options.crew_per_ship, slots) - 1,
                    turret_slots,
                );
                let duty_funding =
                    0.8 * options.funding * f64::from(slots) / f64::from(options.pilots);
                let mut fitted: Vec<FittedPart> = Vec::new();
                let mut price = f64::max(0.0, f64::from(hull.price));
                let mut mass = f64::from(hull.mass.value());
                let mut energy = f64::from(hull.max_energy.value() * ga[13]) / options.window
                    + f64::from(hull.recharge_rate.value());
                let mut ammo =
                    f64::from(std::cmp::max(0, i32::from(hull.max_ammo))) / options.window;
                let mut dps = 0.0f64;
                let shield = parts
                    .iter()
                    .filter(|p| {
                        matches!(p.tail, Tail::Shield { .. })
                            && tree
                                .core
                                .hulls
                                .get(hull.hull_id)
                                .is_some_and(|hh| tree::can_mount(hh, p, 0))
                    })
                    .min_by(|a, b| {
                        let sa = shield_strength(a);
                        let sb = shield_strength(b);
                        sb.total_cmp(&sa).then(a.id.cmp(&b.id))
                    })
                    .copied();
                let shield_hp = shield.map_or(0.0f64, |s| f64::from(shield_strength(s) * ga[9]));
                if let Some(s) = shield {
                    fitted.push(FittedPart {
                        id: s.id,
                        mount: 0,
                        amount: 1,
                    });
                    price += f64::from(s.price);
                    mass += f64::from(s.mass);
                }
                let mut turrets = 0i32;
                for mount in 0..hull.hardpoints.len() {
                    if !hull.hardpoints[mount].fixed && {
                        turrets += 1;
                        turrets > crew - 1
                    } {
                        continue;
                    }
                    let gun = parts
                        .iter()
                        .filter(|p| {
                            matches!(p.tail, Tail::Weapon { .. })
                                && tree
                                    .core
                                    .hulls
                                    .get(hull.hull_id)
                                    .is_some_and(|hh| tree::can_mount(hh, p, mount as i16))
                        })
                        .map(|p| {
                            let (dtime_burst, energy_per_shot, c_ammo, projectile) = match p.tail {
                                Tail::Weapon {
                                    dtime_burst,
                                    energy_per_shot,
                                    c_ammo_per_shot,
                                    projectile_type_id,
                                } => (
                                    dtime_burst,
                                    energy_per_shot,
                                    c_ammo_per_shot,
                                    projectile_type_id,
                                ),
                                _ => (0.0, 0.0, 0, -1),
                            };
                            let Some(r) = tree.core.projectiles.get(projectile) else {
                                return (*p, 0.0f64, 0.0f64);
                            };
                            let rate = f64::min(
                                1.0 / f64::max(0.01, f64::from(dtime_burst)),
                                f64::min(
                                    if energy_per_shot > 0.0 {
                                        energy / f64::from(energy_per_shot)
                                    } else {
                                        f64::MAX
                                    },
                                    if c_ammo > 0 {
                                        ammo / f64::from(c_ammo)
                                    } else {
                                        f64::MAX
                                    },
                                ),
                            );
                            let dr = damage_rate(r.damage_type, duty, &ship_effects, &base_effects);
                            let m1 = f64::min(
                                1.0,
                                f64::from(r.speed.value() * if c_ammo > 0 { ga[14] } else { 1.0 })
                                    / f64::max(1.0, enemy_speed),
                            );
                            let m2 = f64::min(
                                1.0,
                                f64::from(
                                    r.speed.value()
                                        * if c_ammo > 0 { ga[14] } else { 1.0 }
                                        * r.lifespan.value()
                                        * if energy_per_shot > 0.0 { ga[15] } else { 1.0 },
                                ) / f64::max(1.0, options.distance),
                            );
                            let power = if duty == "rescue-repair" {
                                // C# float product first: `Max(0, -Power) * ga`.
                                f64::from(f32::max(0.0, -r.power.value()) * ga[21]) * rate
                            } else {
                                (f64::max(0.0, f64::from(r.power.value()))
                                    + 0.5 * f64::max(0.0, f64::from(r.blast_power.value())))
                                    * f64::from(ga[21])
                                    * rate
                                    * dr
                                    * m1
                                    * m2
                            };
                            (*p, rate, power)
                        })
                        .max_by(|a, b| a.2.total_cmp(&b.2).then(b.0.id.cmp(&a.0.id)));
                    let Some(gun) = gun else { continue };
                    if gun.2 <= 0.0 {
                        continue;
                    }
                    let (energy_per_shot, c_ammo) = match gun.0.tail {
                        Tail::Weapon {
                            energy_per_shot,
                            c_ammo_per_shot,
                            ..
                        } => (energy_per_shot, c_ammo_per_shot),
                        _ => continue,
                    };
                    fitted.push(FittedPart {
                        id: gun.0.id,
                        mount: mount as i32,
                        amount: 1,
                    });
                    mass += f64::from(gun.0.mass);
                    price += f64::from(gun.0.price);
                    dps += gun.2;
                    energy = f64::max(0.0, energy - gun.1 * f64::from(energy_per_shot));
                    ammo = f64::max(0.0, ammo - gun.1 * f64::from(c_ammo));
                }
                if duty != "rescue-repair" {
                    let magazine = parts
                        .iter()
                        .filter(|p| {
                            matches!(
                                p.tail,
                                Tail::Launcher {
                                    equipment: Equipment::Magazine,
                                    ..
                                }
                            ) && tree
                                .core
                                .hulls
                                .get(hull.hull_id)
                                .is_some_and(|hh| tree::can_mount(hh, p, 0))
                        })
                        .map(|p| {
                            let expendable = match p.tail {
                                Tail::Launcher {
                                    expendable_type_id, ..
                                } => expendable_type_id,
                                _ => -1,
                            };
                            let m = tree.core.missiles.get(expendable).expect("missile");
                            let capacity = (f64::from(hull.capacity_magazine)
                                / f64::max(1.0, f64::from(m.launcher_expendable_size)))
                            .floor() as i32;
                            let shots = f64::min(
                                f64::from(capacity),
                                options.window
                                    / f64::max(
                                        0.1,
                                        f64::from(m.ready_time.value() + m.lock_time.value()),
                                    ),
                            );
                            let power = (if duty == "anti-base" && m.has_capture_capability {
                                0.0
                            } else {
                                f64::max(0.0, f64::from(m.power.value()))
                                    + 0.5 * f64::max(0.0, f64::from(m.blast_power.value()))
                            }) * f64::from(ga[22])
                                * shots
                                / options.window
                                * damage_rate(m.damage_type, duty, &ship_effects, &base_effects);
                            (*p, capacity, power)
                        })
                        .max_by(|a, b| a.2.total_cmp(&b.2).then(b.0.id.cmp(&a.0.id)));
                    if let Some((part, capacity, power)) =
                        magazine.filter(|(_, _, power)| *power > 0.0)
                    {
                        fitted.push(FittedPart {
                            id: part.id,
                            mount: 0,
                            amount: capacity,
                        });
                        dps += power;
                        price += f64::from(part.price) * f64::from(capacity);
                        mass += f64::from(part.mass) * f64::from(capacity);
                    }
                }
                let speed = f64::max(1.0, f64::from(hull.speed.value() * ga[0]));
                let accel = f64::from(hull.thrust.value() * ga[1]) / f64::max(1.0, mass);
                let travel = options.distance / speed
                    + (2.0 * options.distance / f64::max(0.01, accel)).sqrt();
                let durability =
                    f64::max(1.0, f64::from(hull.hit_points.value() * ga[8]) + shield_hp);
                let ships = std::cmp::min(
                    slots / crew,
                    (duty_funding / f64::max(1.0, price)).floor() as i32,
                );
                let turn = f64::from(
                    (((f64::from(hull.max_turn_rates[0].value())
                        + f64::from(hull.max_turn_rates[1].value()))
                        / 2.0) as f32)
                        * ga[2],
                );
                let survival = (durability / 400.0).sqrt()
                    * (speed / 150.0).sqrt()
                    * f64::max(0.01, turn).powf(0.25)
                    / f64::max(0.1, f64::from(hull.signature.value() / ga[12])).powf(0.25);
                let mut power = f64::from(ships) * dps * survival / (1.0 + travel / options.window);
                let rescue = hull.habm_capabilities.0
                    & super::super::super::data::core_parts::HullCapabilities::RESCUE.0
                    != 0;
                if duty == "rescue-repair" && rescue {
                    power += f64::from(ships) * speed / (1.0 + travel) / 10.0;
                }
                if ships > 0 && power > 0.0 {
                    result.push(Spike {
                        duty,
                        hull: hull.hull_id,
                        station: station_id,
                        parts: fitted,
                        ships,
                        crew,
                        price,
                        travel_seconds: travel,
                        power,
                        ore_cycle_seconds: 0.0,
                    });
                }
            }
        }
        for drone in tree
            .core
            .drones
            .rows()
            .iter()
            .filter(|d| d.pilot_type == tree::PILOT_TYPE_MINER && buy(&d.ttbm_required))
        {
            let Some(h) = tree.core.hulls.get(drone.hull_type_id) else {
                continue;
            };
            let capacity = f64::from(tree.core.constants.float_constants[7].value() * ga[19]);
            let travel = 2.0 * options.distance / f64::max(1.0, f64::from(h.speed.value() * ga[0]));
            let cycle = capacity / f64::max(0.01, f64::from(ga[17])) + travel;
            let count = std::cmp::min(
                std::cmp::max(1, tree.settings.initial_miners_per_team),
                (0.2 * options.funding / f64::max(1.0, f64::from(drone.price))) as i32,
            );
            if count <= 0 {
                continue;
            }
            let proceeds = capacity
                * f64::from(tree.core.constants.float_constants[8].value())
                * f64::from(ga[18]);
            let income: f32 = effective_stations
                .iter()
                .map(|id| tree.core.stations.get(*id).expect("station").income as f32)
                .sum();
            let payday = f64::from(
                (tree.core.constants.float_constants[30].value()
                    * (1.0 + tree.civ().income_money.value())
                    + income)
                    / f32::max(1.0, tree.core.constants.float_constants[6].value()),
            );
            result.push(Spike {
                duty: "miner",
                hull: h.hull_id,
                station: station_id,
                parts: Vec::new(),
                ships: count,
                crew: 0,
                price: f64::from(drone.price),
                travel_seconds: travel,
                power: f64::from(count) * proceeds / f64::max(1.0, cycle) + payday,
                ore_cycle_seconds: cycle,
            });
        }
    }
    // One best spike per duty, in first-appearance order (C# GroupBy).
    let mut duties: Vec<&'static str> = Vec::new();
    for spike in &result {
        if !duties.contains(&spike.duty) {
            duties.push(spike.duty);
        }
    }
    let mut out: Vec<Spike> = Vec::new();
    for duty in duties {
        // C# `OrderByDescending(Power).ThenBy(Hull).First()`: the FIRST best,
        // so an equal-power/equal-hull later station never displaces it.
        let best = result
            .iter()
            .filter(|s| s.duty == duty)
            .min_by(|a, b| b.power.total_cmp(&a.power).then(a.hull.cmp(&b.hull)));
        if let Some(spike) = best {
            out.push(spike.clone());
        }
    }
    out
}

fn shield_strength(p: &Part) -> f32 {
    match p.tail {
        Tail::Shield { max_strength, .. } => max_strength,
        _ => 0.0,
    }
}
fn damage_rate(damage: u8, duty: &str, ship: &[f64], base: &[f64]) -> f64 {
    let row = usize::from(damage & 0x1f);
    if row < 20 {
        if duty == "anti-base" {
            base[row]
        } else {
            ship[row]
        }
    } else {
        1.0
    }
}
fn effect(tree: &Tree<'_>, damage: usize, targets: &[Target]) -> f64 {
    if targets.is_empty() {
        return 1.0;
    }
    let row = tree.core.constants.damage_constants[damage];
    targets
        .iter()
        .map(|t| {
            let armor = f64::from(row[t.armor_defense].value());
            let shield = f64::from(row[t.shield_defense].value());
            if (t.armor > 0.0 && armor <= 0.0) || (t.shield > 0.0 && shield <= 0.0) {
                return 0.0;
            }
            let time = if t.armor > 0.0 {
                f64::from(t.armor) / armor
            } else {
                0.0
            } + if t.shield > 0.0 {
                f64::from(t.shield) / shield
            } else {
                0.0
            };
            if time > 0.0 {
                f64::from(t.armor + t.shield) / time
            } else {
                0.0
            }
        })
        .sum::<f64>()
        / targets.len() as f64
}
