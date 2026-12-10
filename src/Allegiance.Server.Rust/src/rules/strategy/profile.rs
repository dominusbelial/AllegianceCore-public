//! RS-H59 — civ profile derivation and the seeded execution graph. C#
//! `Strategy/CivProfile.cs` (`CivProfile`, `ProfileSettings`, `ProfileRoute`)
//! is the oracle. These are **C#-port policies** (P999/P1000/P1001): native
//! has no server-side civ strategy; the native parameters read here are the
//! decoded `Igc/igc.h` civ/tech fields through `ResearchTree`.
use super::super::super::data::catalog::StaticCore;
use super::super::super::data::core_parts::TechMask;
use super::super::super::data::research::ResearchSettings;
use super::tree::{self, Kind, Tree};
use sha2::{Digest as _, Sha256};
use std::collections::HashSet;

/// C# `ProfileSettings` — the research path switches a profile was built for.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub struct ProfileSettings {
    pub developments: bool,
    pub shipyard: bool,
    pub expansion: bool,
    pub tactical: bool,
    pub supremacy: bool,
    pub miners: i32,
}
impl Default for ProfileSettings {
    fn default() -> Self {
        Self {
            developments: true,
            shipyard: true,
            expansion: true,
            tactical: true,
            supremacy: true,
            miners: 1,
        }
    }
}
impl ProfileSettings {
    pub fn from_research(s: &ResearchSettings) -> Self {
        Self {
            developments: s.allow_developments,
            shipyard: s.allow_shipyard_path,
            expansion: s.allow_expansion_path,
            tactical: s.allow_tactical_path,
            supremacy: s.allow_supremacy_path,
            miners: s.initial_miners_per_team,
        }
    }
    pub fn research(self) -> ResearchSettings {
        ResearchSettings {
            allow_developments: self.developments,
            allow_shipyard_path: self.shipyard,
            allow_expansion_path: self.expansion,
            allow_tactical_path: self.tactical,
            allow_supremacy_path: self.supremacy,
            initial_miners_per_team: self.miners,
        }
    }
}

/// C# `TechIdentity` reduced to what strategy policy reads ("hull"/"part" + id).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct TechIdentity {
    pub kind: &'static str,
    pub id: i16,
}

#[derive(Debug, Clone)]
pub struct Route {
    pub target: (Kind, i16),
    pub steps: Vec<(Kind, i16)>,
    pub funding: i64,
    pub critical_seconds: f64,
    pub serial_seconds: f64,
    pub attributes: [f32; 25],
}

#[derive(Debug, Clone)]
pub struct Economy {
    pub payday_factor: f64,
    pub starting_money_addition: f64,
    pub payday_interval: f64,
    pub base_payday: f64,
    pub ore_capacity: f64,
    pub ore_value: f64,
    pub mining_rate: f64,
    pub mining_yield: f64,
    pub mining_capacity: f64,
    pub development_cost: f64,
    pub development_time: f64,
    pub miners: Vec<i16>,
    pub constructors: Vec<i16>,
}

/// C# `CivProfile` — immutable, core-derived input shared by bot and commander
/// policy. Every route is an exact-replayed candidate witness; the graph keeps
/// all provider alternatives rather than enumerating permutations.
#[derive(Debug, Clone)]
pub struct Profile {
    pub core_identity: String,
    pub core_version: i32,
    pub civ: i16,
    pub name: String,
    pub settings: ProfileSettings,
    pub starting_station: i16,
    pub base_techs: TechMask,
    pub no_development_techs: TechMask,
    pub starting_techs: TechMask,
    pub attributes: [f32; 25],
    pub starting_purchases: Vec<TechIdentity>,
    pub routes: Vec<Route>,
    pub economy: Economy,
}

impl Profile {
    /// C# `CivProfile.Get` — one profile per (core, settings, civ). The caller
    /// owns the cache: `Strategy` keeps one per side per world.
    pub fn get(
        core: &StaticCore,
        identity: &str,
        civ: i16,
        settings: ProfileSettings,
    ) -> Result<Self, String> {
        // C# `CivProfile.Get` validates the research settings first.
        settings
            .research()
            .validate()
            .map_err(|e| e.message.to_string())?;
        let tree = Tree::new(core, civ, settings.research())
            .ok_or_else(|| format!("civilization {civ} absent from core"))?;
        let c = tree.civ();
        let state = tree::State::new(&tree);
        let starting_purchases = unlocks(&tree, &state.techs(&tree), state.stations());
        let mut reachable: HashSet<(Kind, i16)> = HashSet::new();
        for i in tree.reachable() {
            let n = &tree.nodes[i];
            reachable.insert((n.kind, n.id));
        }
        let routes = build_routes(&tree);
        let ga = c.gas_base_attributes;
        let attrs = ga.map(|a| a.value());
        let station_local = |id: i16| core.stations.get(id).map(|st| st.ttbm_local);
        let initial_local = station_local(c.initial_station_type_id).expect("initial station");
        let initial_buy = |required: &TechMask| {
            tree::buy(
                required,
                &initial_local,
                &tree::State::new(&tree).techs(&tree),
            )
        };
        let miners = core
            .drones
            .rows()
            .iter()
            .filter(|d| {
                d.pilot_type == tree::PILOT_TYPE_MINER
                    && (initial_buy(&d.ttbm_required)
                        || reachable.contains(&(Kind::Drone, d.drone_type_id)))
            })
            .map(|d| d.drone_type_id)
            .collect::<Vec<_>>();
        let mut miners = miners;
        miners.sort_unstable();
        let mut constructors = core
            .drones
            .rows()
            .iter()
            .filter(|d| {
                d.pilot_type == tree::PILOT_TYPE_BUILDER
                    && (initial_buy(&d.ttbm_required)
                        || tree.nodes.iter().any(|n| {
                            n.kind == Kind::Station
                                && n.constructor == d.drone_type_id
                                && reachable.contains(&(Kind::Station, n.id))
                        }))
            })
            .map(|d| d.drone_type_id)
            .collect::<Vec<_>>();
        constructors.sort_unstable();
        let economy = Economy {
            payday_factor: f64::from(1.0f32 + c.income_money.value()),
            starting_money_addition: f64::from(c.bonus_money.value()),
            payday_interval: f64::from(core.constants.float_constants[6].value()),
            base_payday: f64::from(core.constants.float_constants[30].value()),
            ore_capacity: f64::from(core.constants.float_constants[7].value()),
            ore_value: f64::from(core.constants.float_constants[8].value()),
            mining_rate: f64::from(attrs[17]),
            mining_yield: f64::from(attrs[18]),
            mining_capacity: f64::from(attrs[19]),
            development_cost: f64::from(attrs[23]),
            development_time: f64::from(attrs[24]),
            miners,
            constructors,
        };
        Ok(Self {
            core_identity: identity.to_string(),
            core_version: core.base.version,
            civ,
            name: c.name.text(),
            settings,
            starting_station: c.initial_station_type_id,
            base_techs: c.ttbm_base_techs,
            no_development_techs: c.ttbm_no_dev_techs,
            starting_techs: settings.research().starting_techs(c),
            attributes: attrs,
            starting_purchases,
            routes,
            economy,
        })
    }
}

/// C# `ResearchTree.Unlocks` (hulls then parts, ordinal kind then id).
pub fn unlocks(tree: &Tree<'_>, techs: &TechMask, stations: &[i16]) -> Vec<TechIdentity> {
    let local: Vec<&TechMask> = stations
        .iter()
        .filter_map(|id| tree.core.stations.get(*id))
        .map(|st| &st.ttbm_local)
        .collect();
    let buy = |need: &TechMask| local.iter().any(|l| tree::buy(need, l, techs));
    let mut out = Vec::new();
    for h in tree.core.hulls.rows() {
        if buy(&h.ttbm_required) {
            out.push(TechIdentity {
                kind: "hull",
                id: h.hull_id,
            });
        }
    }
    for p in &tree.parts {
        if buy(&p.required) {
            out.push(TechIdentity {
                kind: "part",
                id: p.id,
            });
        }
    }
    out.sort_by(|a, b| a.kind.cmp(b.kind).then(a.id.cmp(&b.id)));
    out
}

/// C# `CivProfile.BuildRoutes` — direct search of each reachable target and
/// each alternative provider of its missing bits, with exact replay pruning.
fn build_routes(tree: &Tree<'_>) -> Vec<Route> {
    let possible: Vec<(Kind, i16)> = tree
        .reachable()
        .into_iter()
        .map(|i| (tree.nodes[i].kind, tree.nodes[i].id))
        .filter(|(kind, id)| {
            !(*kind == Kind::Drone
                && tree.find(Kind::Drone, *id).and_then(|n| n.pilot_type)
                    == Some(tree::PILOT_TYPE_BUILDER))
        })
        .collect();
    let initial = {
        let start = tree.starting_techs();
        let st = tree
            .core
            .stations
            .get(tree.civ().initial_station_type_id)
            .expect("initial station");
        tree::union(&start, &st.ttbm_effects)
    };
    let mut result: Vec<Route> = Vec::new();
    let mut keys: HashSet<Vec<(Kind, i16)>> = HashSet::new();
    for &target in &possible {
        add(
            tree,
            &mut result,
            &mut keys,
            find_route(tree, &possible, target, None),
            target,
        );
        let target_node = tree.find(target.0, target.1).expect("reachable target");
        for &provider in &possible {
            if provider == target {
                continue;
            }
            let p = tree
                .find(provider.0, provider.1)
                .expect("reachable provider");
            let uses = (0..50).any(|b| {
                target_node.required.0[b] & !initial.0[b] & (p.effects.0[b] | p.local.0[b]) != 0
            });
            if uses {
                add(
                    tree,
                    &mut result,
                    &mut keys,
                    find_route(tree, &possible, target, Some(provider)),
                    target,
                );
            }
        }
    }
    result.sort_by(|a, b| {
        kind_id(a.target)
            .cmp(&kind_id(b.target))
            .then(a.funding.cmp(&b.funding))
            .then(a.critical_seconds.total_cmp(&b.critical_seconds))
    });
    result
}

fn kind_id(k: (Kind, i16)) -> (&'static str, i16) {
    (k.0.name(), k.1)
}

/// The recursive witness search. `steps`/`active`/`state` are the C# locals.
struct Search<'a, 'b> {
    tree: &'a Tree<'b>,
    possible: &'a [(Kind, i16)],
    steps: Vec<(Kind, i16)>,
    active: HashSet<(Kind, i16)>,
    state: tree::State,
}
impl<'a, 'b> Search<'a, 'b> {
    fn find_route(
        tree: &'a Tree<'b>,
        possible: &'a [(Kind, i16)],
        target: (Kind, i16),
        first: Option<(Kind, i16)>,
    ) -> Option<Vec<(Kind, i16)>> {
        let mut s = Search {
            tree,
            possible,
            steps: Vec::new(),
            active: HashSet::new(),
            state: tree::State::new(tree),
        };
        if let Some(first) = first
            && (!s.complete(first) || s.steps.contains(&target))
        {
            return None;
        }
        if !s.complete(target) {
            return None;
        }
        let mut i = s.steps.len() as isize - 2;
        while i >= 0 {
            let at = i as usize;
            let reduced: Vec<(Kind, i16)> = s
                .steps
                .iter()
                .enumerate()
                .filter(|(index, _)| *index != at)
                .map(|(_, k)| *k)
                .collect();
            if replay(tree, &reduced).is_some() {
                s.steps = reduced;
            }
            i -= 1;
        }
        Some(s.steps)
    }
    fn complete(&mut self, node: (Kind, i16)) -> bool {
        if self.steps.contains(&node) {
            return true;
        }
        if !self.active.insert(node) {
            return false;
        }
        let result = self.satisfy(node);
        self.active.remove(&node);
        result
    }
    fn satisfy(&mut self, node: (Kind, i16)) -> bool {
        let n = self.tree.find(node.0, node.1).expect("possible node");
        if self.state.can_apply(self.tree, n) {
            if self.state.apply(self.tree, n).is_ok() {
                self.steps.push(node);
                return true;
            }
            return false;
        }
        if !self.tree.settings.allow_developments
            || (node.0 == Kind::Station
                && (n.asteroid_mask == 0
                    || self.tree.core.drones.get(n.constructor).is_none()
                    || self.state.stations().contains(&n.id)))
        {
            return false;
        }
        let techs = self.state.techs(self.tree);
        let missing: Vec<usize> = if node.0 == Kind::Develop {
            missing_bits(n, &techs, &TechMask([0; 50]))
        } else {
            self.state
                .stations()
                .iter()
                .filter_map(|id| self.tree.core.stations.get(*id))
                .map(|st| missing_bits(n, &techs, &st.ttbm_local))
                .min_by_key(|m| m.len())
                .unwrap_or_default()
        };
        if missing.is_empty() {
            return false;
        }
        // The most constrained missing bit avoids exploring irrelevant providers.
        let choices: Vec<(Kind, i16)> = missing
            .iter()
            .map(|bit| {
                self.possible
                    .iter()
                    .copied()
                    .filter(|p| {
                        !self.active.contains(p) && !self.steps.contains(p) && {
                            let provider = self.tree.find(p.0, p.1).expect("possible");
                            let local = if p.0 == Kind::Station {
                                provider.local.0[bit / 8]
                            } else {
                                0
                            };
                            (provider.effects.0[bit / 8] | local) & (0x80 >> (bit % 8)) != 0
                        }
                    })
                    .collect::<Vec<_>>()
            })
            .min_by_key(|v| v.len())
            .unwrap_or_default();
        let mut ordered = choices;
        ordered.sort_by(|a, b| {
            let pa = self.tree.find(a.0, a.1).expect("possible");
            let pb = self.tree.find(b.0, b.1).expect("possible");
            (pa.price as f64 + f64::from(pa.seconds) * 20.0)
                .total_cmp(&(pb.price as f64 + f64::from(pb.seconds) * 20.0))
                .then(kind_id(*a).cmp(&kind_id(*b)))
        });
        for provider in ordered {
            let checkpoint = self.steps.len();
            if self.complete(provider) && self.satisfy(node) {
                return true;
            }
            self.steps.truncate(checkpoint);
            self.state =
                tree::State::from_steps(self.tree, &self.steps).expect("valid checkpoint replay");
        }
        false
    }
}

fn missing_bits(n: &tree::Node, techs: &TechMask, local: &TechMask) -> Vec<usize> {
    (0..400)
        .filter(|bit| {
            n.required.0[bit / 8] & !(techs.0[bit / 8] | local.0[bit / 8]) & (0x80 >> (bit % 8))
                != 0
        })
        .collect()
}

fn find_route(
    tree: &Tree<'_>,
    possible: &[(Kind, i16)],
    target: (Kind, i16),
    first: Option<(Kind, i16)>,
) -> Option<Vec<(Kind, i16)>> {
    Search::find_route(tree, possible, target, first)
}

pub fn replay(tree: &Tree<'_>, steps: &[(Kind, i16)]) -> Option<tree::State> {
    tree::State::from_steps(tree, steps)
}

fn add(
    tree: &Tree<'_>,
    result: &mut Vec<Route>,
    keys: &mut HashSet<Vec<(Kind, i16)>>,
    route: Option<Vec<(Kind, i16)>>,
    target: (Kind, i16),
) {
    let Some(route) = route else { return };
    if route.is_empty() || !keys.insert(route.clone()) {
        return;
    }
    let mut ga = tree.civ().gas_base_attributes.map(|a| a.value());
    let mut ends: Vec<((Kind, i16), f64)> = Vec::new();
    let mut cost: i64 = 0;
    let mut serial = 0.0f64;
    for key in &route {
        let n = tree.find(key.0, key.1).expect("route node");
        cost += i64::from(n.price);
        serial += f64::from(n.seconds);
        let start = ends
            .iter()
            .filter(|(prev, _)| {
                let p = tree.find(prev.0, prev.1).expect("route node");
                (0..50).any(|b| n.required.0[b] & (p.effects.0[b] | p.local.0[b]) != 0)
            })
            .map(|(_, end)| *end)
            .fold(0.0f64, f64::max);
        let travel = if key.0 == Kind::Station {
            match (
                tree.core.drones.get(n.constructor),
                tree.core
                    .drones
                    .get(n.constructor)
                    .and_then(|d| tree.core.hulls.get(d.hull_type_id)),
            ) {
                (Some(_), Some(h)) => f64::from(1000.0f32 / f32::max(1.0, h.speed.value() * ga[0])),
                _ => 0.0,
            }
        } else {
            0.0
        };
        ends.push((*key, start + f64::from(n.seconds) + travel));
        if key.0 == Kind::Develop {
            for (i, a) in ga.iter_mut().enumerate() {
                *a *= n.attributes[i];
            }
        }
    }
    let critical = ends.iter().map(|(_, e)| *e).fold(0.0f64, f64::max);
    result.push(Route {
        target,
        steps: route,
        funding: cost,
        critical_seconds: critical,
        serial_seconds: serial,
        attributes: ga,
    });
}

/// SHA-256 used by the choice input hash.
pub fn sha256_hex(text: &str) -> [u8; 32] {
    let digest = Sha256::digest(text.as_bytes());
    let mut out = [0u8; 32];
    out.copy_from_slice(digest.as_slice());
    out
}
