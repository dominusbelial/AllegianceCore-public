//! RS-H59 — the research graph the civ strategy policy reads, plus the pure
//! prerequisite replay it walks. C# `Model/ResearchTree.cs` (`ResearchTree`,
//! `ResearchState`) is the oracle; purchase math is native
//! `Igc/stationIGC.h:383-391`, `Igc/sideigc.h:237-280`. No money, ships or
//! random generator is touched here.
use super::super::super::data::core_parts::{Hull, Part as CorePart, PartTail, TechMask};
use super::super::super::data::{
    catalog::{Expendable, StaticCore},
    records::{Civilization, Development, StationType},
};

/// One reachable research node. C# `ResearchNode`; the kind is the plan step's
/// `action` string ("develop" / "station" / "drone").
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum Kind {
    Develop,
    Station,
    Drone,
}
impl Kind {
    pub fn name(self) -> &'static str {
        match self {
            Kind::Develop => "develop",
            Kind::Station => "station",
            Kind::Drone => "drone",
        }
    }
    pub fn parse(name: &str) -> Option<Self> {
        match name {
            "develop" => Some(Kind::Develop),
            "station" => Some(Kind::Station),
            "drone" => Some(Kind::Drone),
            _ => None,
        }
    }
}

#[derive(Debug, Clone)]
pub struct Node {
    pub kind: Kind,
    pub id: i16,
    pub name: String,
    pub required: TechMask,
    pub effects: TechMask,
    pub local: TechMask,
    pub price: i32,
    pub seconds: u32,
    pub attributes: [f32; 25],
    pub successor: i16,
    pub asteroid_mask: i16,
    pub constructor: i16,
    pub pilot_type: Option<u8>,
}

/// Equipment role of a mountable part, including the four launcher bridges C#
/// `TryBuildExpendableLauncher` synthesizes (no such part row exists on disk).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Equipment {
    ChaffLauncher,
    Weapon,
    Magazine,
    Dispenser,
    Shield,
    Cloak,
    Pack,
    Afterburner,
}
impl Equipment {
    pub fn index(self) -> usize {
        match self {
            Equipment::ChaffLauncher => 0,
            Equipment::Weapon => 1,
            Equipment::Magazine => 2,
            Equipment::Dispenser => 3,
            Equipment::Shield => 4,
            Equipment::Cloak => 5,
            Equipment::Pack => 6,
            Equipment::Afterburner => 7,
        }
    }
    pub fn name(self) -> &'static str {
        match self {
            Equipment::ChaffLauncher => "ChaffLauncher",
            Equipment::Weapon => "Weapon",
            Equipment::Magazine => "Magazine",
            Equipment::Dispenser => "Dispenser",
            Equipment::Shield => "Shield",
            Equipment::Cloak => "Cloak",
            Equipment::Pack => "Pack",
            Equipment::Afterburner => "Afterburner",
        }
    }
}

/// The subtype tail fields the strategy policy reads. `Launcher` variants carry
/// the expendable type id the server bridge resolves (missile/mine/chaff/probe).
#[derive(Debug, Clone)]
pub enum Tail {
    Weapon {
        dtime_burst: f32,
        energy_per_shot: f32,
        c_ammo_per_shot: i16,
        projectile_type_id: i16,
    },
    Shield {
        max_strength: f32,
        defense_type: u8,
    },
    Launcher {
        equipment: Equipment,
        expendable_type_id: i16,
    },
    Other,
}

/// A mountable part, either a decoded part row or a launcher bridge.
#[derive(Debug, Clone)]
pub struct Part {
    pub id: i16,
    pub name: String,
    pub equipment: Equipment,
    pub required: TechMask,
    pub successor: i16,
    pub price: i32,
    pub mass: f32,
    pub part_mask: i16,
    pub group_id: u8,
    pub tail: Tail,
}
impl Part {
    fn from_row(p: &CorePart) -> Self {
        let equipment = match p.equipment() {
            super::super::super::data::core_parts::Equipment::ChaffLauncher => {
                Equipment::ChaffLauncher
            }
            super::super::super::data::core_parts::Equipment::Weapon => Equipment::Weapon,
            super::super::super::data::core_parts::Equipment::Magazine => Equipment::Magazine,
            super::super::super::data::core_parts::Equipment::Dispenser => Equipment::Dispenser,
            super::super::super::data::core_parts::Equipment::Shield => Equipment::Shield,
            super::super::super::data::core_parts::Equipment::Cloak => Equipment::Cloak,
            super::super::super::data::core_parts::Equipment::Pack => Equipment::Pack,
            super::super::super::data::core_parts::Equipment::Afterburner => Equipment::Afterburner,
        };
        let tail = match &p.type_ {
            PartTail::Weapon(w) => Tail::Weapon {
                dtime_burst: w.dtime_burst.value(),
                energy_per_shot: w.energy_per_shot.value(),
                c_ammo_per_shot: w.c_ammo_per_shot,
                projectile_type_id: w.projectile_type_id,
            },
            PartTail::Shield(s) => Tail::Shield {
                max_strength: s.max_strength.value(),
                defense_type: s.defense_type,
            },
            _ => Tail::Other,
        };
        Self {
            id: p.part_id,
            name: p.name.text().to_string(),
            equipment,
            required: p.ttbm_required,
            successor: p.successor_part_id,
            price: p.price,
            mass: p.mass.value(),
            part_mask: p.part_mask.0,
            group_id: p.group_id,
            tail,
        }
    }
    /// C# `StaticCore.TryBuildExpendableLauncher` / `FromLauncherDef`.
    fn bridge(core: &StaticCore, launcher_id: i16) -> Option<Self> {
        let launcher = core.launchers.get(launcher_id)?;
        let (equipment, name, price, required, mass, signature_unused, part_mask, expendable) =
            match core.expendable(launcher_id)? {
                Expendable::Missile(m) => (
                    Equipment::Magazine,
                    m.launcher_name.text(),
                    m.price,
                    m.launcher_ttbm_required,
                    m.launcher_mass.value(),
                    m.launcher_signature.value(),
                    m.launcher_part_mask.0,
                    m.expendable_type_id,
                ),
                Expendable::Mine(m) => (
                    Equipment::Dispenser,
                    m.launcher_name.text(),
                    m.price,
                    m.launcher_ttbm_required,
                    m.launcher_mass.value(),
                    m.launcher_signature.value(),
                    m.launcher_part_mask.0,
                    m.expendable_type_id,
                ),
                Expendable::Chaff(c) => (
                    Equipment::ChaffLauncher,
                    c.launcher_name.text(),
                    c.price,
                    c.launcher_ttbm_required,
                    c.launcher_mass.value(),
                    c.launcher_signature.value(),
                    c.launcher_part_mask.0,
                    c.expendable_type_id,
                ),
                Expendable::Probe(p) => (
                    Equipment::Dispenser,
                    p.launcher_name.text(),
                    p.price,
                    p.launcher_ttbm_required,
                    p.launcher_mass.value(),
                    p.launcher_signature.value(),
                    p.launcher_part_mask.0,
                    p.expendable_type_id,
                ),
            };
        let _ = signature_unused;
        Some(Self {
            id: launcher_id,
            name: name.to_string(),
            equipment,
            required,
            successor: launcher.successor_part_id,
            price,
            mass,
            part_mask,
            group_id: match core.expendable(launcher_id)? {
                Expendable::Missile(m) => m.launcher_group_id,
                Expendable::Mine(m) => m.launcher_group_id,
                Expendable::Chaff(c) => c.launcher_group_id,
                Expendable::Probe(p) => p.launcher_group_id,
            },
            tail: Tail::Launcher {
                equipment,
                expendable_type_id: expendable,
            },
        })
    }
}

/// C# `ResearchTree` — loaded-core queries at one civ and research settings.
#[derive(Debug)]
pub struct Tree<'a> {
    pub core: &'a StaticCore,
    pub civ_id: i16,
    pub settings: super::super::super::data::research::ResearchSettings,
    pub nodes: Vec<Node>,
    pub parts: Vec<Part>,
}
impl<'a> Tree<'a> {
    pub fn new(
        core: &'a StaticCore,
        civ_id: i16,
        settings: super::super::super::data::research::ResearchSettings,
    ) -> Option<Self> {
        let civ = core.civilizations.get(civ_id)?;
        let ga = civ.gas_base_attributes;
        let mut nodes = Vec::with_capacity(
            core.developments.rows().len() + core.stations.rows().len() + core.drones.rows().len(),
        );
        for d in core.developments.rows() {
            if d.development_id == TEAM_MONEY_DEVELOPMENT_ID {
                continue;
            }
            nodes.push(Node {
                kind: Kind::Develop,
                id: d.development_id,
                name: d.name.text().to_string(),
                required: d.ttbm_required,
                effects: d.ttbm_effects,
                local: TechMask([0; 50]),
                price: (d.price as f32 * ga[23].value()) as i32,
                seconds: (d.time_to_build as f32 * ga[24].value()) as u32,
                attributes: d.gas.map(|g| g.value()),
                successor: -1,
                asteroid_mask: 0,
                constructor: -1,
                pilot_type: None,
            });
        }
        for s in core.stations.rows() {
            nodes.push(Node {
                kind: Kind::Station,
                id: s.station_type_id,
                name: s.name.text().to_string(),
                required: s.ttbm_required,
                effects: s.ttbm_effects,
                local: s.ttbm_local,
                price: s.price,
                seconds: s.time_to_build,
                attributes: [0.0; 25],
                successor: s.successor_station_type_id,
                asteroid_mask: s.aabm_build.0,
                constructor: s.construction_drone_type_id,
                pilot_type: None,
            });
        }
        for d in core.drones.rows() {
            nodes.push(Node {
                kind: Kind::Drone,
                id: d.drone_type_id,
                name: d.name.text().to_string(),
                required: d.ttbm_required,
                effects: d.ttbm_effects,
                local: TechMask([0; 50]),
                price: d.price,
                seconds: d.time_to_build,
                attributes: [0.0; 25],
                successor: -1,
                asteroid_mask: 0,
                constructor: -1,
                pilot_type: Some(d.pilot_type),
            });
        }
        nodes.sort_by(|a, b| a.kind.name().cmp(b.kind.name()).then(a.id.cmp(&b.id)));
        let mut parts: Vec<Part> = core.parts.rows().iter().map(Part::from_row).collect();
        for l in core.launchers.rows() {
            if let Some(p) = Part::bridge(core, l.part_id) {
                parts.push(p);
            }
        }
        parts.sort_by_key(|p| p.id);
        Some(Self {
            core,
            civ_id,
            settings,
            nodes,
            parts,
        })
    }
    pub fn civ(&self) -> &Civilization {
        // The constructor resolved this id.
        self.core
            .civilizations
            .get(self.civ_id)
            .expect("loaded civ")
    }
    pub fn find(&self, kind: Kind, id: i16) -> Option<&Node> {
        self.nodes.iter().find(|n| n.kind == kind && n.id == id)
    }
    pub fn node(
        &self,
        kind: Kind,
        id: i16,
    ) -> Result<&Node, super::super::super::data::research::PlanError> {
        self.find(kind, id)
            .ok_or_else(|| super::super::super::data::research::PlanError {
                class: "System.IO.InvalidDataException",
                message: format!("unknown {} id {}", kind.name(), id),
            })
    }
    pub fn starting_techs(&self) -> TechMask {
        self.settings.starting_techs(self.civ())
    }
    /// C# `ResearchTree.ReachableNodes` — own-economy closure with redundant
    /// alternatives retained and per-station local masks.
    pub fn reachable(&self) -> Vec<usize> {
        let starting = self.starting_techs();
        let mut dev = starting;
        let mut stations: Vec<i16> = vec![self.civ().initial_station_type_id];
        let mut reached = vec![false; self.nodes.len()];
        if !self.settings.allow_developments {
            let out = self
                .nodes
                .iter()
                .enumerate()
                .filter(|(_, n)| n.kind == Kind::Station && stations.contains(&n.id))
                .map(|(i, _)| i)
                .collect();
            return out;
        }
        loop {
            let mut techs = dev;
            for id in &stations {
                if let Some(s) = self.core.stations.get(*id) {
                    techs = union(&techs, &s.ttbm_effects);
                }
            }
            let mut available = Vec::new();
            for (i, n) in self.nodes.iter().enumerate() {
                if reached[i] || n.pilot_type == Some(PILOT_TYPE_BUILDER) {
                    continue;
                }
                let ok = match n.kind {
                    Kind::Develop => {
                        let dev_row = self.core.developments.get(n.id).expect("development node");
                        !obsolete_dev(dev_row, &starting)
                            && contains_all_subset(&n.required, &techs)
                    }
                    _ => stations.iter().any(|id| {
                        let local = &self.core.stations.get(*id).expect("station").ttbm_local;
                        buy(&n.required, local, &techs)
                    }),
                };
                if ok {
                    available.push(i);
                }
            }
            if available.is_empty() {
                break;
            }
            for i in available {
                reached[i] = true;
                let n = &self.nodes[i];
                if n.kind == Kind::Develop {
                    dev = union(&dev, &n.effects);
                }
                if n.kind == Kind::Station
                    && n.asteroid_mask != 0
                    && self.core.drones.get(n.constructor).is_some()
                {
                    stations.push(n.id);
                }
            }
        }
        self.nodes
            .iter()
            .enumerate()
            .filter(|(i, _)| reached[*i])
            .map(|(i, _)| i)
            .collect()
    }
}

pub const TEAM_MONEY_DEVELOPMENT_ID: i16 = 1;
pub const PILOT_TYPE_BUILDER: u8 = 6;
pub const PILOT_TYPE_MINER: u8 = 0;

pub fn union(a: &TechMask, b: &TechMask) -> TechMask {
    TechMask(std::array::from_fn(|i| a.0[i] | b.0[i]))
}
/// C# `TechTreeBitMask.RequiredTechsBuyable`.
pub fn buy(need: &TechMask, local: &TechMask, dev: &TechMask) -> bool {
    need.0
        .iter()
        .zip(local.0.iter().zip(dev.0.iter()))
        .all(|(n, (l, d))| n & !(l | d) == 0)
}
/// C# `DevelopmentLogic.IsObsolete` (`developmentigc.cpp:32-47`).
pub fn obsolete_dev(dev: &Development, tech: &TechMask) -> bool {
    dev.gas.iter().all(|g| g.value() == 1.0) && tech.contains_all(&dev.ttbm_effects)
}
/// C# `SuccessorUpgrade.HullSuccessor(...) != hull`: walk the whole chain and
/// keep the furthest buyable row.
pub fn hull_obsolete(core: &StaticCore, hull: &Hull, local: &TechMask, techs: &TechMask) -> bool {
    if !buy(&hull.ttbm_required, local, techs) {
        return false;
    }
    let mut result = hull.hull_id;
    let mut next = hull.successor_hull_id;
    let mut guard = 0;
    while next >= 0 && next != hull.hull_id {
        guard += 1;
        if guard > 32768 {
            break;
        }
        let Some(cand) = core.hulls.get(next) else {
            break;
        };
        if buy(&cand.ttbm_required, local, techs) {
            result = cand.hull_id;
        }
        next = cand.successor_hull_id;
    }
    result != hull.hull_id
}
pub fn part_obsolete(core: &StaticCore, part: &Part, local: &TechMask, techs: &TechMask) -> bool {
    if !buy(&part.required, local, techs) {
        return false;
    }
    let mut result = part.id;
    let mut next = part.successor;
    let mut guard = 0;
    while next >= 0 && next != part.id {
        guard += 1;
        if guard > 32768 {
            break;
        }
        let Some(cand) = find_part(core, next) else {
            break;
        };
        if buy(&cand.required, local, techs) {
            result = cand.id;
        }
        next = cand.successor;
    }
    result != part.id
}
fn find_part(core: &StaticCore, id: i16) -> Option<Part> {
    core.parts
        .get(id)
        .map(Part::from_row)
        .or_else(|| Part::bridge(core, id))
}
/// C# `SuccessorUpgrade.StationSuccessor` — advance only through the immediate
/// successor whose required bits ⊆ (this station's required | side dev techs).
pub fn station_successor<'a>(
    core: &'a StaticCore,
    mut st: &'a StationType,
    dev: &TechMask,
) -> &'a StationType {
    for _ in 0..32768 {
        let succ_id = st.successor_station_type_id;
        if succ_id >= 0
            && succ_id != st.station_type_id
            && let Some(succ) = core.stations.get(succ_id)
            && buy(&succ.ttbm_required, &st.ttbm_required, dev)
        {
            st = succ;
            continue;
        }
        break;
    }
    st
}
/// C# `DataHullTypeIGC.CanMountPart(part, mount)`
/// (`Igc/hullTypeIGC.h:163-176,199-213`).
pub fn can_mount(hull: &Hull, part: &Part, mount: i16) -> bool {
    if mount < 0 {
        return mount >= -5;
    }
    if part.equipment == Equipment::Weapon {
        let m = mount as usize;
        return m < hull.hardpoints.len()
            && m < 8
            && part.part_mask & !hull.hardpoints[m].part_mask.0 == 0;
    }
    let et = part.equipment.index();
    mount == 0 && et < hull.pm_equipment.len() && part.part_mask & !hull.pm_equipment[et].0 == 0
}

/// Pure prerequisite state. C# `ResearchState`: no money is spent and no ship
/// is spawned.
#[derive(Debug, Clone)]
pub struct State {
    dev: TechMask,
    stations: Vec<i16>,
    completed: Vec<(Kind, i16)>,
}
impl State {
    pub fn new(tree: &Tree<'_>) -> Self {
        Self {
            dev: tree.starting_techs(),
            stations: vec![tree.civ().initial_station_type_id],
            completed: Vec::new(),
        }
    }
    pub fn dev_techs(&self) -> TechMask {
        self.dev
    }
    pub fn stations(&self) -> &[i16] {
        &self.stations
    }
    pub fn techs(&self, tree: &Tree<'_>) -> TechMask {
        let mut t = self.dev;
        for id in &self.stations {
            if let Some(s) = tree.core.stations.get(*id) {
                t = union(&t, &s.ttbm_effects);
            }
        }
        t
    }
    pub fn completed(&self, kind: Kind, id: i16) -> bool {
        self.completed.contains(&(kind, id))
    }
    /// C# `ResearchState.CanApply`.
    pub fn can_apply(&self, tree: &Tree<'_>, n: &Node) -> bool {
        if !tree.settings.allow_developments || self.completed(n.kind, n.id) {
            return false;
        }
        if n.kind == Kind::Develop {
            let dev = tree.core.developments.get(n.id).expect("development node");
            return !obsolete_dev(dev, &self.dev)
                && contains_all_subset(&n.required, &self.techs(tree));
        }
        if n.kind == Kind::Drone && n.pilot_type == Some(PILOT_TYPE_BUILDER) {
            return false;
        }
        if n.kind == Kind::Station {
            let st = tree.core.stations.get(n.id).expect("station node");
            if self.stations.contains(&n.id)
                || n.asteroid_mask == 0
                || tree.core.drones.get(n.constructor).is_none()
                || station_successor(tree.core, st, &self.dev).station_type_id != n.id
            {
                return false;
            }
        }
        let techs = self.techs(tree);
        self.stations.iter().any(|id| {
            let local = &tree.core.stations.get(*id).expect("station").ttbm_local;
            buy(&n.required, local, &techs)
        })
    }
    /// C# `CivProfile.Replay` — exact replay of a witness route.
    pub fn from_steps(tree: &Tree<'_>, steps: &[(Kind, i16)]) -> Option<Self> {
        let mut state = Self::new(tree);
        for key in steps {
            let node = tree.find(key.0, key.1)?;
            if state.apply(tree, node).is_err() {
                return None;
            }
        }
        Some(state)
    }
    /// C# `ResearchState.Apply` for a non-wait step; the asteroid class is
    /// validated by the caller (`ast(&node)`), name checks are plan-level.
    pub fn apply(&mut self, tree: &Tree<'_>, n: &Node) -> Result<(), String> {
        if !self.can_apply(tree, n) {
            return Err(format!(
                "{} {} '{}' prerequisites unsatisfied or obsolete",
                n.kind.name(),
                n.id,
                n.name
            ));
        }
        if n.kind == Kind::Develop {
            self.dev = union(&self.dev, &n.effects);
        }
        if n.kind == Kind::Station {
            self.stations.push(n.id);
        }
        self.completed.push((n.kind, n.id));
        Ok(())
    }
}

/// C# `TechTreeBitMask.IsSubsetOf` (every bit of `a` is present in `b`).
pub fn contains_all_subset(a: &TechMask, b: &TechMask) -> bool {
    a.0.iter().zip(b.0.iter()).all(|(x, y)| x & !y == 0)
}
