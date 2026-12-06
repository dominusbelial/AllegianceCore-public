//! Research-plan catalog and pure prerequisite replay. No money, simulation or
//! ships are changed. C# ResearchPlan.cs, ResearchTree.cs, ResearchSettings.cs.
//! Native availability: Igc/stationIGC.h:383-391; developmentigc.cpp:32-47;
//! developmentigc.h:110-113; stationtypeigc.h:185-195;
//! missionigc.cpp:3869-3883. Authored plans and selection are port-only policy.
use super::{
    canonical::{self, Canonical},
    catalog::{Expendable, StaticCore},
    catalog_files::read_text,
    core_parts::TechMask,
};
use serde_core::de::{self, Deserialize, Deserializer, MapAccess, SeqAccess, Visitor};
use serde_json::Value;
use std::{collections::HashSet, fmt, path::Path};

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PlanError {
    pub class: &'static str,
    pub message: String,
}
impl PlanError {
    fn invalid(message: impl Into<String>) -> Self {
        Self {
            class: "System.IO.InvalidDataException",
            message: message.into(),
        }
    }
    fn json(message: impl Into<String>) -> Self {
        Self {
            class: "System.Text.Json.JsonException",
            message: message.into(),
        }
    }
    fn null() -> Self {
        Self {
            class: "System.NullReferenceException",
            message: "Object reference not set to an instance of an object.".into(),
        }
    }
    fn missing(id: i16) -> Self {
        Self {
            class: "System.Collections.Generic.KeyNotFoundException",
            message: format!("The given key '{id}' was not present in the dictionary."),
        }
    }
    fn io(error: std::io::Error, path: &Path) -> Self {
        if error.kind() == std::io::ErrorKind::NotFound {
            let parent_missing = path
                .parent()
                .is_some_and(|p| !p.as_os_str().is_empty() && !p.is_dir());
            if parent_missing {
                return Self {
                    class: "System.IO.DirectoryNotFoundException",
                    message: format!("Could not find a part of the path '{}'.", path.display()),
                };
            }
            return Self {
                class: "System.IO.FileNotFoundException",
                message: format!("Could not find file '{}'.", path.display()),
            };
        }
        Self {
            class: if error.kind() == std::io::ErrorKind::PermissionDenied {
                "System.UnauthorizedAccessException"
            } else {
                "System.IO.IOException"
            },
            message: format!("{}: {error}", path.display()),
        }
    }
}
impl fmt::Display for PlanError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.message)
    }
}
impl std::error::Error for PlanError {}
type Result<T> = std::result::Result<T, PlanError>;

/// Ordered object pairs retain duplicate setters and their validation order.
#[derive(Debug)]
enum Json {
    Null,
    Bool,
    Number(String),
    String(String),
    Array(Vec<Json>),
    Object(Vec<(String, Json)>),
}
impl<'de> Deserialize<'de> for Json {
    fn deserialize<D: Deserializer<'de>>(d: D) -> std::result::Result<Self, D::Error> {
        // RawValue validates JSON syntax without prematurely converting every
        // number to f64. CLR accepts numeric double overflow as infinity, and
        // integral properties must reject lexical 1.0 / 1e0 even when exact.
        let raw = Box::<serde_json::value::RawValue>::deserialize(d)?;
        Self::from_raw(raw.get()).map_err(de::Error::custom)
    }
}
impl Json {
    fn from_raw(raw: &str) -> std::result::Result<Self, String> {
        struct V;
        impl<'de> Visitor<'de> for V {
            type Value = Json;
            fn expecting(&self, f: &mut fmt::Formatter) -> fmt::Result {
                f.write_str("JSON container")
            }
            fn visit_seq<A: SeqAccess<'de>>(self, mut a: A) -> std::result::Result<Json, A::Error> {
                let mut rows = Vec::new();
                while let Some(v) = a.next_element()? {
                    rows.push(v);
                }
                Ok(Json::Array(rows))
            }
            fn visit_map<A: MapAccess<'de>>(self, mut a: A) -> std::result::Result<Json, A::Error> {
                let mut rows = Vec::new();
                while let Some(v) = a.next_entry()? {
                    rows.push(v);
                }
                Ok(Json::Object(rows))
            }
        }
        match raw.as_bytes().first() {
            Some(b'{') => serde_json::Deserializer::from_str(raw)
                .deserialize_map(V)
                .map_err(|e| e.to_string()),
            Some(b'[') => serde_json::Deserializer::from_str(raw)
                .deserialize_seq(V)
                .map_err(|e| e.to_string()),
            Some(b'"') => serde_json::from_str(raw)
                .map(Json::String)
                .map_err(|e| e.to_string()),
            Some(b'n') => Ok(Json::Null),
            Some(b't' | b'f') => Ok(Json::Bool),
            Some(_) => Ok(Json::Number(raw.into())),
            None => Err("empty JSON".into()),
        }
    }
}

fn object(j: Json) -> Result<Vec<(String, Json)>> {
    if let Json::Object(v) = j {
        Ok(v)
    } else {
        Err(PlanError::json("expected object"))
    }
}
fn string_value(j: Json) -> Result<Option<String>> {
    match j {
        Json::Null => Ok(None),
        Json::String(v) => Ok(Some(v)),
        _ => Err(PlanError::json("expected string")),
    }
}
fn integer(j: Json, min: i64, max: i64) -> Result<i64> {
    match j {
        Json::Number(n) => n
            .parse::<i64>()
            .ok()
            .filter(|&i| (min..=max).contains(&i))
            .ok_or_else(|| PlanError::json("integer out of range")),
        _ => Err(PlanError::json("expected integer")),
    }
}
fn array<T>(j: Json, parse: impl Fn(Json) -> Result<T>) -> Result<Option<Vec<Option<T>>>> {
    match j {
        Json::Null => Ok(None),
        Json::Array(v) => v
            .into_iter()
            .map(|j| {
                if matches!(j, Json::Null) {
                    Ok(None)
                } else {
                    parse(j).map(Some)
                }
            })
            .collect::<Result<_>>()
            .map(Some),
        _ => Err(PlanError::json("expected array")),
    }
}
fn unknown(key: &str) -> PlanError {
    PlanError::json(format!("unmapped member '{key}'"))
}
fn string_canon(s: &Option<String>) -> Value {
    s.as_ref().map_or(Value::Null, |v| v.clone().into())
}
fn optional_rows<T: Canonical>(rows: &Option<Vec<Option<T>>>) -> Value {
    rows.as_ref().map_or(Value::Null, |v| {
        Value::Array(
            v.iter()
                .map(|v| v.as_ref().map_or(Value::Null, Canonical::canonical))
                .collect(),
        )
    })
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct TechIdentity {
    pub kind: Option<String>,
    pub id: i16,
    pub name: Option<String>,
    pub role: Option<String>,
}
impl TechIdentity {
    fn new(kind: &str, id: i16, name: String, role: String) -> Self {
        Self {
            kind: Some(kind.into()),
            id,
            name: Some(name),
            role: Some(role),
        }
    }
    fn parse(j: Json) -> Result<Self> {
        let mut s = Self {
            kind: None,
            id: 0,
            name: None,
            role: None,
        };
        for (key, v) in object(j)? {
            match key.as_str() {
                "kind" => s.kind = string_value(v)?,
                "id" => s.id = integer(v, i16::MIN.into(), i16::MAX.into())? as i16,
                "name" => s.name = string_value(v)?,
                "role" => s.role = string_value(v)?,
                _ => return Err(unknown(&key)),
            }
        }
        Ok(s)
    }
    fn display(&self) -> String {
        format!(
            "TechIdentity {{ Kind = {}, Id = {}, Name = {}, Role = {} }}",
            self.kind.as_deref().unwrap_or(""),
            self.id,
            self.name.as_deref().unwrap_or(""),
            self.role.as_deref().unwrap_or("")
        )
    }
}
impl Canonical for TechIdentity {
    fn canonical(&self) -> Value {
        canonical::object([
            ("Kind", string_canon(&self.kind)),
            ("Id", self.id.canonical()),
            ("Name", string_canon(&self.name)),
            ("Role", string_canon(&self.role)),
        ])
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct ResearchStep {
    pub action: Option<String>,
    pub id: i16,
    pub name: Option<String>,
    pub asteroid_class: Option<i16>,
    pub wait_seconds: f64,
    pub required_techs: Option<Vec<u8>>,
    pub expected_unlocks: Option<Vec<Option<TechIdentity>>>,
}
impl Default for ResearchStep {
    fn default() -> Self {
        Self {
            action: Some(String::new()),
            id: 0,
            name: Some(String::new()),
            asteroid_class: None,
            wait_seconds: 0.0,
            required_techs: Some(vec![0; 50]),
            expected_unlocks: Some(Vec::new()),
        }
    }
}
impl ResearchStep {
    fn parse(j: Json) -> Result<Self> {
        let mut s = Self::default();
        for (key, v) in object(j)? {
            match key.as_str() {
                "action" => s.action = string_value(v)?,
                "id" => s.id = integer(v, i16::MIN.into(), i16::MAX.into())? as i16,
                "name" => s.name = string_value(v)?,
                "asteroidClass" => {
                    s.asteroid_class = if matches!(v, Json::Null) {
                        None
                    } else {
                        Some(integer(v, i16::MIN.into(), i16::MAX.into())? as i16)
                    }
                }
                "waitSeconds" => {
                    s.wait_seconds = if let Json::Number(n) = v {
                        n.parse::<f64>()
                            .ok()
                            .ok_or_else(|| PlanError::json("expected double"))?
                    } else {
                        return Err(PlanError::json("expected double"));
                    }
                }
                "requiredTechs" => {
                    s.required_techs = string_value(v)?.map(|v| base64(&v)).transpose()?
                }
                "expectedUnlocks" => s.expected_unlocks = array(v, TechIdentity::parse)?,
                _ => return Err(unknown(&key)),
            }
        }
        Ok(s)
    }
}
impl Canonical for ResearchStep {
    fn canonical(&self) -> Value {
        canonical::object([
            ("Action", string_canon(&self.action)),
            ("Id", self.id.canonical()),
            ("Name", string_canon(&self.name)),
            (
                "AsteroidClass",
                self.asteroid_class.map_or(Value::Null, Value::from),
            ),
            (
                "WaitSeconds",
                canonical::object([(
                    "f64",
                    format!("{:016x}", self.wait_seconds.to_bits()).into(),
                )]),
            ),
            (
                "RequiredTechs",
                self.required_techs
                    .as_ref()
                    .map_or(Value::Null, Canonical::canonical),
            ),
            ("ExpectedUnlocks", optional_rows(&self.expected_unlocks)),
        ])
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct ResearchPlan {
    pub schema_version: i32,
    pub core: Option<String>,
    pub core_version: i32,
    pub civ_id: i16,
    pub name: Option<String>,
    pub steps: Option<Vec<Option<ResearchStep>>>,
}
impl Default for ResearchPlan {
    fn default() -> Self {
        Self {
            schema_version: 1,
            core: Some(String::new()),
            core_version: 0,
            civ_id: 0,
            name: Some(String::new()),
            steps: Some(Vec::new()),
        }
    }
}
impl ResearchPlan {
    pub fn parse(text: &str, file: &str) -> Result<Self> {
        let text = text.strip_prefix('\u{feff}').unwrap_or(text);
        let mut parser = serde_json::Deserializer::from_str(text);
        let j = Json::deserialize(&mut parser).map_err(|e| PlanError::json(e.to_string()))?;
        parser.end().map_err(|e| PlanError::json(e.to_string()))?;
        fn depth(j: &Json, n: usize) -> bool {
            match j {
                Json::Object(v) => n < 64 && v.iter().all(|(_, j)| depth(j, n + 1)),
                Json::Array(v) => n < 64 && v.iter().all(|j| depth(j, n + 1)),
                _ => true,
            }
        }
        if !depth(&j, 0) {
            return Err(PlanError::json("maximum JSON depth exceeded"));
        }
        if matches!(j, Json::Null) {
            return Err(PlanError::invalid(format!("empty research plan: {file}")));
        }
        let mut s = Self::default();
        for (key, v) in object(j)? {
            match key.as_str() {
                "schemaVersion" => {
                    s.schema_version = integer(v, i32::MIN.into(), i32::MAX.into())? as i32
                }
                "core" => s.core = string_value(v)?,
                "coreVersion" => {
                    s.core_version = integer(v, i32::MIN.into(), i32::MAX.into())? as i32
                }
                "civId" => s.civ_id = integer(v, i16::MIN.into(), i16::MAX.into())? as i16,
                "name" => s.name = string_value(v)?,
                "steps" => s.steps = array(v, ResearchStep::parse)?,
                _ => return Err(unknown(&key)),
            }
        }
        Ok(s)
    }
    pub fn read(path: &Path) -> Result<Self> {
        Self::parse(
            &read_text(path).map_err(|e| PlanError::io(e, path))?,
            &path.to_string_lossy(),
        )
    }
}
impl Canonical for ResearchPlan {
    fn canonical(&self) -> Value {
        canonical::object([
            ("SchemaVersion", self.schema_version.canonical()),
            ("Core", string_canon(&self.core)),
            ("CoreVersion", self.core_version.canonical()),
            ("CivId", self.civ_id.canonical()),
            ("Name", string_canon(&self.name)),
            ("Steps", optional_rows(&self.steps)),
        ])
    }
}

fn base64(s: &str) -> Result<Vec<u8>> {
    let b: Vec<_> = s
        .bytes()
        .filter(|b| !matches!(b, b' ' | b'\t' | b'\r' | b'\n'))
        .collect();
    if b.len() % 4 != 0 {
        return Err(PlanError::json("invalid base64"));
    }
    fn digit(b: u8) -> Option<u8> {
        Some(match b {
            b'A'..=b'Z' => b - b'A',
            b'a'..=b'z' => b - b'a' + 26,
            b'0'..=b'9' => b - b'0' + 52,
            b'+' => 62,
            b'/' => 63,
            _ => return None,
        })
    }
    let mut out = Vec::with_capacity(b.len() / 4 * 3);
    for (i, c) in b.chunks_exact(4).enumerate() {
        let a = digit(c[0]).ok_or_else(|| PlanError::json("invalid base64"))?;
        let d = digit(c[1]).ok_or_else(|| PlanError::json("invalid base64"))?;
        out.push(a << 2 | d >> 4);
        if c[2] == b'=' {
            if c[3] != b'=' || i + 1 != b.len() / 4 {
                return Err(PlanError::json("invalid base64"));
            }
            continue;
        }
        let e = digit(c[2]).ok_or_else(|| PlanError::json("invalid base64"))?;
        out.push(d << 4 | e >> 2);
        if c[3] == b'=' {
            if i + 1 != b.len() / 4 {
                return Err(PlanError::json("invalid base64"));
            }
            continue;
        }
        out.push(e << 6 | digit(c[3]).ok_or_else(|| PlanError::json("invalid base64"))?);
    }
    Ok(out)
}

#[derive(Debug, Clone)]
pub struct ResearchSettings {
    pub allow_developments: bool,
    pub allow_shipyard_path: bool,
    pub allow_expansion_path: bool,
    pub allow_tactical_path: bool,
    pub allow_supremacy_path: bool,
    pub initial_miners_per_team: i32,
}
impl Default for ResearchSettings {
    fn default() -> Self {
        Self {
            allow_developments: true,
            allow_shipyard_path: true,
            allow_expansion_path: true,
            allow_tactical_path: true,
            allow_supremacy_path: true,
            initial_miners_per_team: 1,
        }
    }
}
impl ResearchSettings {
    pub fn validate(&self) -> Result<()> {
        if !(0..=127).contains(&self.initial_miners_per_team) {
            Err(PlanError::invalid(
                "initialMinersPerTeam must be between 0 and 127 (native char)",
            ))
        } else {
            Ok(())
        }
    }
    pub fn starting_techs(&self, civ: &super::records::Civilization) -> TechMask {
        if !self.allow_developments {
            return civ.ttbm_no_dev_techs;
        }
        let mut t = civ.ttbm_base_techs;
        for (allow, bit) in [
            (self.allow_shipyard_path, 0x40),
            (self.allow_expansion_path, 0x20),
            (self.allow_tactical_path, 0x10),
            (self.allow_supremacy_path, 0x08),
        ] {
            if allow {
                t.0[0] |= bit;
            }
        }
        t
    }
}
fn union(a: &TechMask, b: &TechMask) -> TechMask {
    TechMask(std::array::from_fn(|i| a.0[i] | b.0[i]))
}
fn buy(need: &TechMask, local: &TechMask, dev: &TechMask) -> bool {
    need.0
        .iter()
        .enumerate()
        .all(|(i, &b)| b & !(local.0[i] | dev.0[i]) == 0)
}
fn obsolete(dev: &super::records::Development, tech: &TechMask) -> bool {
    dev.gas.iter().all(|g| g.value() == 1.0) && tech.contains_all(&dev.ttbm_effects)
}

#[derive(Debug, Clone)]
struct Node {
    kind: &'static str,
    id: i16,
    name: String,
    required: TechMask,
    effects: TechMask,
    price: i32,
    asteroid_mask: i16,
    constructor_id: i16,
    pilot_type: Option<u8>,
}
struct State<'a> {
    core: &'a StaticCore,
    settings: &'a ResearchSettings,
    dev: TechMask,
    stations: Vec<i16>,
    completed: HashSet<(&'static str, i16)>,
}
impl<'a> State<'a> {
    fn new(
        core: &'a StaticCore,
        civ: &super::records::Civilization,
        settings: &'a ResearchSettings,
    ) -> Self {
        Self {
            core,
            settings,
            dev: settings.starting_techs(civ),
            stations: vec![civ.initial_station_type_id],
            completed: HashSet::new(),
        }
    }
    fn techs(&self) -> Result<TechMask> {
        let mut t = self.dev;
        for &id in &self.stations {
            t = union(
                &t,
                &self
                    .core
                    .stations
                    .get(id)
                    .ok_or_else(|| PlanError::missing(id))?
                    .ttbm_effects,
            );
        }
        Ok(t)
    }
    fn can_apply(&self, n: &Node) -> Result<bool> {
        if !self.settings.allow_developments || self.completed.contains(&(n.kind, n.id)) {
            return Ok(false);
        }
        if n.kind == "develop" {
            return Ok(
                !obsolete(self.core.developments.get(n.id).expect("node"), &self.dev)
                    && self.techs()?.contains_all(&n.required),
            );
        }
        if n.kind == "drone" && n.pilot_type == Some(6) {
            return Ok(false);
        }
        if n.kind == "station"
            && (self.stations.contains(&n.id)
                || n.asteroid_mask == 0
                || self.core.drones.get(n.constructor_id).is_none()
                || station_successor(self.core, n.id, &self.dev)? != n.id)
        {
            return Ok(false);
        }
        for &id in &self.stations {
            if buy(
                &n.required,
                &self
                    .core
                    .stations
                    .get(id)
                    .ok_or_else(|| PlanError::missing(id))?
                    .ttbm_local,
                &self.techs()?,
            ) {
                return Ok(true);
            }
        }
        Ok(false)
    }
    fn apply(&mut self, step: &ResearchStep, nodes: &[Node]) -> Result<()> {
        let action = step.action.as_deref().unwrap_or("");
        if action == "wait" {
            if !step.wait_seconds.is_finite() || step.wait_seconds < 0.0 {
                return Err(PlanError::invalid("invalid wait duration"));
            }
            let b = step.required_techs.as_deref().unwrap_or(&[]);
            if b.len() != 50 {
                return Err(PlanError {
                    class: "System.ArgumentException",
                    message: format!("TechTreeBitMask needs exactly 50 bytes, got {}", b.len()),
                });
            }
            if !self
                .techs()?
                .contains_all(&TechMask(b.try_into().expect("50 bytes")))
            {
                return Err(PlanError::invalid("wait tech condition unsatisfied"));
            }
            return Ok(());
        }
        let n = nodes
            .iter()
            .find(|n| n.kind == action && n.id == step.id)
            .ok_or_else(|| PlanError::invalid(format!("unknown {action} id {}", step.id)))?;
        if step.name.as_deref() != Some(n.name.as_str()) {
            return Err(PlanError::invalid(format!(
                "{} {} name changed: expected '{}', loaded '{}'",
                n.kind,
                n.id,
                step.name.as_deref().unwrap_or(""),
                n.name
            )));
        }
        if !self.can_apply(n)? {
            return Err(PlanError::invalid(format!(
                "{} {} '{}' prerequisites unsatisfied or obsolete",
                n.kind, n.id, n.name
            )));
        }
        if n.kind == "station"
            && !step
                .asteroid_class
                .is_some_and(|r| r > 0 && (r & (r - 1)) == 0 && r & n.asteroid_mask != 0)
        {
            return Err(PlanError::invalid(format!(
                "station {} requires a single asteroid class in mask {}",
                n.id, n.asteroid_mask
            )));
        }
        if n.kind == "develop" {
            self.dev = union(&self.dev, &n.effects);
        }
        if n.kind == "station" {
            self.stations.push(n.id);
        }
        self.completed.insert((n.kind, n.id));
        let expected = step.expected_unlocks.as_ref().ok_or_else(PlanError::null)?;
        if !expected.is_empty() {
            let unlocks = self.unlocks()?;
            for e in expected {
                if e.as_ref().is_none_or(|e| !unlocks.contains(e)) {
                    return Err(PlanError::invalid(format!(
                        "expected unlock missing: {}",
                        e.as_ref().map_or(String::new(), TechIdentity::display)
                    )));
                }
            }
        }
        Ok(())
    }
    fn unlocks(&self) -> Result<Vec<TechIdentity>> {
        let tech = self.techs()?;
        let mut out = Vec::new();
        let locals: Vec<_> = self
            .stations
            .iter()
            .map(|&id| {
                self.core
                    .stations
                    .get(id)
                    .ok_or_else(|| PlanError::missing(id))
                    .map(|r| r.ttbm_local)
            })
            .collect::<Result<_>>()?;
        let can = |need: &TechMask| locals.iter().any(|l| buy(need, l, &tech));
        for h in self.core.hulls.rows() {
            if can(&h.ttbm_required) {
                out.push(TechIdentity::new(
                    "hull",
                    h.hull_id,
                    h.name.text(),
                    format!(
                        "capabilities=0x{:X}; group={}",
                        h.habm_capabilities.0 as u16, h.group_id
                    ),
                ));
            }
        }
        for p in self.core.parts.rows() {
            if can(&p.ttbm_required) {
                out.push(TechIdentity::new(
                    "part",
                    p.part_id,
                    p.name.text(),
                    p.equipment().name().into(),
                ));
            }
        }
        for l in self.core.launchers.rows() {
            let Some(e) = self.core.expendable(l.part_id) else {
                continue;
            };
            let (required, name, role) = match e {
                Expendable::Missile(r) => (&r.launcher_ttbm_required, &r.launcher_name, "Magazine"),
                Expendable::Mine(r) => (&r.launcher_ttbm_required, &r.launcher_name, "Dispenser"),
                Expendable::Chaff(r) => {
                    (&r.launcher_ttbm_required, &r.launcher_name, "ChaffLauncher")
                }
                Expendable::Probe(r) => (&r.launcher_ttbm_required, &r.launcher_name, "Dispenser"),
            };
            if can(required) {
                out.push(TechIdentity::new(
                    "part",
                    l.part_id,
                    name.text(),
                    role.into(),
                ));
            }
        }
        out.sort_by(|a, b| a.kind.cmp(&b.kind).then(a.id.cmp(&b.id)));
        Ok(out)
    }
}
fn station_successor(core: &StaticCore, id: i16, dev: &TechMask) -> Result<i16> {
    let mut id = id;
    let mut visited = HashSet::new();
    loop {
        let st = core
            .stations
            .get(id)
            .ok_or_else(|| PlanError::missing(id))?;
        let next = st.successor_station_type_id;
        if next < 0 || next == id {
            return Ok(id);
        }
        let Some(succ) = core.stations.get(next) else {
            return Ok(id);
        };
        if !buy(&succ.ttbm_required, &st.ttbm_required, dev) {
            return Ok(id);
        }
        // C# recursion never returns on a multi-station cycle. Return a
        // controlled error instead of overflowing the process stack.
        if !visited.insert(id) {
            return Err(PlanError::invalid("cyclic station successor chain"));
        }
        id = next;
    }
}
fn nodes(core: &StaticCore, civ: &super::records::Civilization) -> Vec<Node> {
    let mut out = Vec::with_capacity(
        core.developments.rows().len() + core.stations.rows().len() + core.drones.rows().len(),
    );
    for d in core.developments.rows() {
        if d.development_id != 1 {
            out.push(Node {
                kind: "develop",
                id: d.development_id,
                name: d.name.text(),
                required: d.ttbm_required,
                effects: d.ttbm_effects,
                price: clr_i32(d.price as f32 * civ.gas_base_attributes[23].value()),
                asteroid_mask: 0,
                constructor_id: -1,
                pilot_type: None,
            });
        }
    }
    for s in core.stations.rows() {
        out.push(Node {
            kind: "station",
            id: s.station_type_id,
            name: s.name.text(),
            required: s.ttbm_required,
            effects: s.ttbm_effects,
            price: s.price,
            asteroid_mask: s.aabm_build.0,
            constructor_id: s.construction_drone_type_id,
            pilot_type: None,
        });
    }
    for d in core.drones.rows() {
        out.push(Node {
            kind: "drone",
            id: d.drone_type_id,
            name: d.name.text(),
            required: d.ttbm_required,
            effects: d.ttbm_effects,
            price: d.price,
            asteroid_mask: 0,
            constructor_id: -1,
            pilot_type: Some(d.pilot_type),
        });
    }
    out.sort_by(|a, b| a.kind.cmp(b.kind).then(a.id.cmp(&b.id)));
    out
}
fn clr_i32(v: f32) -> i32 {
    // The pinned .NET 10 oracle saturates unchecked float-to-int casts,
    // including +overflow -> MAX (the independent generation fixture fixes it).
    v as i32
}

pub fn validate(
    core: &StaticCore,
    core_name: &str,
    plan: &ResearchPlan,
    settings: &ResearchSettings,
) -> Result<()> {
    let civ = core.civilizations.get(plan.civ_id).ok_or_else(|| {
        PlanError::invalid(format!("civilization {} absent from core", plan.civ_id))
    })?;
    let name = plan.name.as_deref().unwrap_or("");
    if plan.schema_version != 1
        || plan.core.as_deref() != Some(core_name)
        || plan.core_version != core.version
        || name.trim().is_empty()
    {
        return Err(PlanError::invalid(format!(
            "plan '{name}': schema/core/version/civ mismatch (loaded {core_name}/{}/civ{})",
            core.version, civ.civilization_id
        )));
    }
    let nodes = nodes(core, civ);
    let mut state = State::new(core, civ, settings);
    for (i, step) in plan
        .steps
        .as_ref()
        .ok_or_else(PlanError::null)?
        .iter()
        .enumerate()
    {
        if let Err(mut e) = state.apply(step.as_ref().ok_or_else(PlanError::null)?, &nodes) {
            if matches!(
                e.class,
                "System.IO.InvalidDataException"
                    | "System.ArgumentException"
                    | "System.Collections.Generic.KeyNotFoundException"
            ) {
                e.message = format!(
                    "plan '{name}' civ{} step {}: {}",
                    plan.civ_id,
                    i + 1,
                    e.message
                );
                e.class = "System.IO.InvalidDataException";
            }
            return Err(e);
        }
    }
    Ok(())
}
/// Directory is an operator override OR the bundled root, selected by caller;
/// the two roots are never merged. All civs are validated before filtering.
pub fn validate_directory(
    core: &StaticCore,
    core_name: &str,
    directory: &Path,
) -> Result<Vec<ResearchPlan>> {
    let folder = directory.join(core_name);
    if !folder.is_dir() {
        return Ok(Vec::new());
    }
    let mut files = std::fs::read_dir(&folder)
        .map_err(|e| PlanError::io(e, &folder))?
        .collect::<std::io::Result<Vec<_>>>()
        .map_err(|e| PlanError::io(e, &folder))?
        .into_iter()
        .map(|e| e.path())
        .filter(|p| !p.is_dir() && p.extension().is_some_and(|e| e == "json"))
        .collect::<Vec<_>>();
    let collator = icu_collator::Collator::try_new(Default::default(), Default::default())
        .expect("compiled root collation");
    files.sort_by(|a, b| collator.compare(&a.to_string_lossy(), &b.to_string_lossy()));
    let mut plans: Vec<ResearchPlan> = Vec::new();
    for file in files {
        let result = (|| {
            let p = ResearchPlan::read(&file)?;
            validate(core, core_name, &p, &ResearchSettings::default())?;
            if plans
                .iter()
                .any(|o| o.civ_id == p.civ_id && o.name == p.name)
            {
                return Err(PlanError::invalid(format!(
                    "duplicate plan civ{}/{}",
                    p.civ_id,
                    p.name.as_deref().unwrap_or("")
                )));
            }
            Ok(p)
        })();
        match result {
            Ok(p) => plans.push(p),
            Err(e) => {
                return Err(PlanError::invalid(format!(
                    "{}: {}",
                    file.display(),
                    e.message
                )));
            }
        }
    }
    Ok(plans)
}
pub fn generate(
    core: &StaticCore,
    core_name: &str,
    civ_id: i16,
    settings: &ResearchSettings,
) -> Result<ResearchPlan> {
    let civ = core
        .civilizations
        .get(civ_id)
        .ok_or_else(|| PlanError::invalid(format!("civilization {civ_id} absent from core")))?;
    let mut state = State::new(core, civ, settings);
    let nodes = nodes(core, civ);
    let mut steps = Vec::new();
    loop {
        let mut eligible = Vec::new();
        for n in &nodes {
            if state.can_apply(n)? {
                eligible.push(n);
            }
        }
        eligible.sort_by(|a, b| {
            a.price
                .cmp(&b.price)
                .then(a.kind.cmp(b.kind))
                .then(a.id.cmp(&b.id))
        });
        let Some(n) = eligible.first() else {
            break;
        };
        let before = state.unlocks()?;
        let mut step = ResearchStep {
            action: Some(n.kind.into()),
            id: n.id,
            name: Some(n.name.clone()),
            asteroid_class: if n.kind == "station" {
                Some(n.asteroid_mask & n.asteroid_mask.wrapping_neg())
            } else {
                None
            },
            ..ResearchStep::default()
        };
        state.apply(&step, &nodes)?;
        step.expected_unlocks = Some(
            state
                .unlocks()?
                .into_iter()
                .filter(|u| !before.contains(u))
                .map(Some)
                .collect(),
        );
        steps.push(Some(step));
    }
    Ok(ResearchPlan {
        core: Some(core_name.into()),
        core_version: core.version,
        civ_id,
        name: Some("generated".into()),
        steps: Some(steps),
        ..ResearchPlan::default()
    })
}
#[derive(Debug)]
pub struct Selection {
    pub plan: ResearchPlan,
    pub message: String,
}
pub fn select(
    core: &StaticCore,
    core_name: &str,
    civ_id: i16,
    directory: &Path,
    selection: &str,
    settings: &ResearchSettings,
) -> Result<Selection> {
    let civ = core
        .civilizations
        .get(civ_id)
        .ok_or_else(|| PlanError::invalid(format!("civilization {civ_id} absent from core")))?;
    let mut plans: Vec<_> = validate_directory(core, core_name, directory)?
        .into_iter()
        .filter(|p| p.civ_id == civ_id)
        .collect();
    let empty = plans.is_empty();
    let (plan, message) = if selection == "generated" || selection == "auto" && empty {
        let plan = generate(core, core_name, civ_id, settings)?;
        let message = format!(
            "civ {civ_id} '{}': {}using generated fallback ({} steps)",
            civ.name.text(),
            if empty { "no authored plan; " } else { "" },
            plan.steps.as_ref().map_or(0, Vec::len)
        );
        (plan, message)
    } else {
        let collator = icu_collator::Collator::try_new(Default::default(), Default::default())
            .expect("compiled root collation");
        plans.sort_by(|a, b| {
            collator.compare(
                a.name.as_deref().unwrap_or(""),
                b.name.as_deref().unwrap_or(""),
            )
        });
        let plan = if selection == "auto" {
            plans.into_iter().next()
        } else {
            plans
                .into_iter()
                .find(|p| p.name.as_deref() == Some(selection))
        }
        .ok_or_else(|| {
            PlanError::invalid(format!(
                "civ {civ_id} has no research plan '{selection}' in {}/{core_name}",
                directory.display()
            ))
        })?;
        let message = format!(
            "civ {civ_id} '{}': {} ({} steps)",
            civ.name.text(),
            plan.name.as_deref().unwrap_or(""),
            plan.steps.as_ref().map_or(0, Vec::len)
        );
        (plan, message)
    };
    validate(core, core_name, &plan, settings)?;
    Ok(Selection { plan, message })
}
/// Server.Lifecycle chooses the whole override directory when supplied.
pub fn plan_directory<'a>(
    base: &'a Path,
    override_directory: Option<&'a Path>,
) -> std::borrow::Cow<'a, Path> {
    override_directory.map_or_else(
        || std::borrow::Cow::Owned(base.join("showcase-plans")),
        std::borrow::Cow::Borrowed,
    )
}
