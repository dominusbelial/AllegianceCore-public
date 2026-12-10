//! Dynamic P759/P703 briefing producers. These are C# port messages; native
//! WinTrek/teamscreen.cpp:636-639,732-793 reads the same mission/civ facts locally.
//! Field order/escaping: Wire/MissionBriefingInfo.cs:27-69 and
//! Wire/ResearchBriefing.cs:15-35. Fastest = quality 1, default window = 22
//! (dotnet/runtime System.IO.Compression.Brotli/BrotliUtils.cs:8-10,97-104).
use crate::{
    data::research::{ResearchPlan, ResearchSettings, ResearchStep, TechIdentity},
    rules::showcase::Briefing as ResearchView,
    service::results::report::{write_i64, write_opt_string, write_string},
};
use base64::Engine;
use std::io::{self, Read, Write};

pub const QUALITY: u32 = 1;
pub const WINDOW: u32 = 22;
pub const MAX_DECODED: usize = 4 * 1024 * 1024;

/// Server.Lobby.cs:5796-5831. Goals are already resolved by the world owner;
/// this producer does not choose defaults, presets, civilizations or winners.
#[derive(Clone, Debug, Default)]
pub struct Mission {
    pub side_name: String,
    pub civ_name: String,
    pub civ_icon_name: String,
    pub briefing_text: String,
    pub civ_list: Vec<String>,
    pub no_win: bool,
    pub conquest: bool,
    pub conquest_percent: i32,
    pub artifacts: bool,
    pub artifact_goal: i32,
    pub flags: bool,
    pub flags_goal: i32,
    pub deathmatch: bool,
    pub kill_limit: i32,
    pub countdown_seconds: f64,
    pub prosperity: bool,
    pub prosperity_money: i32,
}
impl Mission {
    pub fn json(&self) -> io::Result<Vec<u8>> {
        finite(self.countdown_seconds)?;
        let mut out = Object::new();
        out.string("sideName", &self.side_name);
        out.string("civName", &self.civ_name);
        out.string("civIconName", &self.civ_icon_name);
        out.string("briefingText", &self.briefing_text);
        out.field("civList", |o| {
            array(o, &self.civ_list, |o, s| write_string(o, s))
        });
        out.boolean("noWin", self.no_win);
        out.boolean("conquest", self.conquest);
        out.integer("conquestPercent", self.conquest_percent.into());
        out.boolean("artifacts", self.artifacts);
        out.integer("artifactGoal", self.artifact_goal.into());
        out.boolean("flags", self.flags);
        out.integer("flagsGoal", self.flags_goal.into());
        out.boolean("deathmatch", self.deathmatch);
        out.integer("killLimit", self.kill_limit.into());
        out.double("countdownSeconds", self.countdown_seconds);
        out.boolean("prosperity", self.prosperity);
        out.integer("prosperityMoney", self.prosperity_money.into());
        Ok(out.finish())
    }
    pub fn encode(&self) -> io::Result<Vec<u8>> {
        encode(996, &self.json()?)
    }
}

/// Accept H58's live selected-plan projection rather than a compressed fixture.
/// Server.TeamCiv.cs:264-276 preserves bucket traversal for completed IDs.
pub fn research_json(view: &ResearchView<'_>) -> io::Result<Vec<u8>> {
    for value in [view.income_multiplier, view.research_time_scale] {
        finite(value)?;
    }
    for step in view.plan.steps.iter().flatten().flatten() {
        finite(step.wait_seconds)?;
    }
    let mut out = Object::new();
    out.string("epoch", view.epoch);
    out.integer("sideId", view.side.into());
    out.field("plan", |o| o.extend(plan(view.plan)));
    out.field("settings", |o| o.extend(settings(view.settings)));
    out.double("incomeMultiplier", view.income_multiplier);
    out.string("techMode", view.tech_mode);
    out.double("researchTimeScale", view.research_time_scale);
    out.boolean("loop", view.loop_plans);
    let completed = view.completed_developments().collect::<Vec<_>>();
    out.field("completedDevelopments", |o| {
        array(o, &completed, |o, id| write_i64(o, (*id).into()));
    });
    Ok(out.finish())
}
pub fn research(view: &ResearchView<'_>) -> io::Result<Vec<u8>> {
    encode(992, &research_json(view)?)
}

/// The existing H16 extension codecs borrow the completed compressed payload.
/// Compress once at cold boot or a real briefing change; never in a tick sweep.
pub fn encode(fmid: u16, json: &[u8]) -> io::Result<Vec<u8>> {
    if !matches!(fmid, 992 | 996) {
        return Err(invalid("invalid briefing kind"));
    }
    let mut bytes = vec![0; 4];
    {
        let mut zip = brotli::CompressorWriter::new(&mut bytes, 4096, QUALITY, WINDOW);
        zip.write_all(json)?;
        // Drop finishes the stream, like C#'s leaveOpen BrotliStream.Dispose.
    }
    let length = u16::try_from(bytes.len()).map_err(|_| invalid("briefing exceeds wire limit"))?;
    bytes[..2].copy_from_slice(&length.to_le_bytes());
    bytes[2..4].copy_from_slice(&fmid.to_le_bytes());
    Ok(bytes)
}
/// Oracle/diagnostic boundary with the unchanged client's decoded size limit.
pub fn decode(message: &[u8]) -> io::Result<Vec<u8>> {
    if message.len() < 4
        || usize::from(u16::from_le_bytes([message[0], message[1]])) != message.len()
        || !matches!(u16::from_le_bytes([message[2], message[3]]), 992 | 996)
    {
        return Err(invalid("invalid briefing header"));
    }
    let mut out = Vec::new();
    brotli::Decompressor::new(&message[4..], 4096)
        .take((MAX_DECODED + 1) as u64)
        .read_to_end(&mut out)?;
    if out.len() > MAX_DECODED {
        return Err(invalid("decoded briefing exceeds client limit"));
    }
    Ok(out)
}
fn invalid(text: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, text)
}
fn finite(value: f64) -> io::Result<()> {
    if value.is_finite() {
        Ok(())
    } else {
        Err(invalid("nonfinite briefing number"))
    }
}

// System.Text.Json source-generated metadata preserves declaration order,
// writes null members, base64-encodes byte[] and escapes non-ASCII/HTML. Reuse
// H64's reviewed CLR string/number writer; serde_json's map sorts keys instead.
struct Object(Vec<u8>);
impl Object {
    fn new() -> Self {
        Self(vec![b'{'])
    }
    fn field(&mut self, name: &str, write: impl FnOnce(&mut Vec<u8>)) {
        if self.0.len() > 1 {
            self.0.push(b',');
        }
        write_string(&mut self.0, name);
        self.0.push(b':');
        write(&mut self.0);
    }
    fn string(&mut self, name: &str, value: &str) {
        self.field(name, |out| write_string(out, value));
    }
    fn optional(&mut self, name: &str, value: &Option<String>) {
        self.field(name, |out| write_opt_string(out, value.as_deref()));
    }
    fn integer(&mut self, name: &str, value: i64) {
        self.field(name, |out| write_i64(out, value));
    }
    fn double(&mut self, name: &str, value: f64) {
        self.field(name, |out| {
            out.extend_from_slice(crate::service::metrics::json::float(value).as_bytes())
        });
    }
    fn boolean(&mut self, name: &str, value: bool) {
        self.field(name, |out| {
            out.extend_from_slice(if value { b"true" } else { b"false" })
        });
    }
    fn finish(mut self) -> Vec<u8> {
        self.0.push(b'}');
        self.0
    }
}
fn array<T>(out: &mut Vec<u8>, values: &[T], mut write: impl FnMut(&mut Vec<u8>, &T)) {
    out.push(b'[');
    for (i, item) in values.iter().enumerate() {
        if i > 0 {
            out.push(b',');
        }
        write(out, item);
    }
    out.push(b']');
}
fn settings(value: &ResearchSettings) -> Vec<u8> {
    let mut out = Object::new();
    out.boolean("allowDevelopments", value.allow_developments);
    out.boolean("allowShipyardPath", value.allow_shipyard_path);
    out.boolean("allowExpansionPath", value.allow_expansion_path);
    out.boolean("allowTacticalPath", value.allow_tactical_path);
    out.boolean("allowSupremacyPath", value.allow_supremacy_path);
    out.integer("initialMinersPerTeam", value.initial_miners_per_team.into());
    out.finish()
}
fn plan(value: &ResearchPlan) -> Vec<u8> {
    let mut out = Object::new();
    out.integer("schemaVersion", value.schema_version.into());
    out.optional("core", &value.core);
    out.integer("coreVersion", value.core_version.into());
    out.integer("civId", value.civ_id.into());
    out.optional("name", &value.name);
    out.field("steps", |out| match &value.steps {
        Some(steps) => array(out, steps, |out, s| match s {
            Some(s) => out.extend(step(s)),
            None => out.extend_from_slice(b"null"),
        }),
        None => out.extend_from_slice(b"null"),
    });
    out.finish()
}
fn step(value: &ResearchStep) -> Vec<u8> {
    let mut out = Object::new();
    out.optional("action", &value.action);
    out.integer("id", value.id.into());
    out.optional("name", &value.name);
    out.field("asteroidClass", |out| match value.asteroid_class {
        Some(value) => write_i64(out, value.into()),
        None => out.extend_from_slice(b"null"),
    });
    out.double("waitSeconds", value.wait_seconds);
    out.field("requiredTechs", |out| match &value.required_techs {
        Some(value) => write_string(
            out,
            &base64::engine::general_purpose::STANDARD.encode(value),
        ),
        // STJ's source-generated byte[] writer treats null as an empty span.
        None => write_string(out, ""),
    });
    out.field("expectedUnlocks", |out| match &value.expected_unlocks {
        Some(unlocks) => array(out, unlocks, |out, u| match u {
            Some(u) => out.extend(identity(u)),
            None => out.extend_from_slice(b"null"),
        }),
        None => out.extend_from_slice(b"null"),
    });
    out.finish()
}
fn identity(value: &TechIdentity) -> Vec<u8> {
    let mut out = Object::new();
    out.optional("kind", &value.kind);
    out.integer("id", value.id.into());
    out.optional("name", &value.name);
    out.optional("role", &value.role);
    out.finish()
}

/// The runtime's immutable join projection gets freshly encoded briefings from
/// decoded core/civ/goal facts. No compressed payload is used as an input.
/// C# Server.Lobby.cs:5796-5831; MissionGoals.cs:19-26.
pub fn populate(
    world: &mut crate::session::join::world::World,
    core: &crate::data::catalog::StaticCore,
) -> io::Result<()> {
    use crate::{session::join::world::Briefing, wire::messages_113_166::MissionParams};
    let params = MissionParams::decode_params(&world.params)
        .map_err(|_| invalid("invalid mission parameters for briefing"))?;
    let p = &params.body;
    let civs = world
        .sides
        .iter()
        .map(|side| {
            core.civilizations
                .get(side.civ_id)
                .ok_or_else(|| invalid("missing side civilization for briefing"))
        })
        .collect::<io::Result<Vec<_>>>()?;
    let conquest = p.conquest_percentage != 0;
    let artifacts = p.goal_artifacts_count != 0;
    let flags = p.goal_flags_count != 0;
    let deathmatch = p.goal_team_kills != 0;
    let prosperity = p.f_goal_team_money != 0.;
    let countdown = p.dt_game_length != 0.;
    let mut result = Vec::new();
    for (side, civ) in world.sides.iter().zip(&civs) {
        for sector in &world.sectors {
            let view = Mission {
                side_name: side.name.clone(),
                civ_name: civ.name.text(),
                civ_icon_name: civ.icon_name.text(),
                briefing_text: sector.name.clone(),
                civ_list: civs.iter().map(|civ| civ.name.text()).collect(),
                no_win: !(conquest
                    || artifacts
                    || flags
                    || deathmatch
                    || prosperity
                    || countdown
                    || p.territory_percentage != 100),
                conquest,
                conquest_percent: p.conquest_percentage.into(),
                artifacts,
                artifact_goal: p.goal_artifacts_count.into(),
                flags,
                flags_goal: p.goal_flags_count.into(),
                deathmatch,
                kill_limit: p.goal_team_kills.into(),
                countdown_seconds: f64::from(p.dt_game_length),
                prosperity,
                prosperity_money: (p.f_goal_team_money * core.constants.float_constants[12].value())
                    as i32,
            };
            result.push(Briefing {
                side_id: side.id,
                cluster: sector.name.clone(),
                message: view.encode()?,
            });
        }
    }
    world.briefing = result;
    Ok(())
}
