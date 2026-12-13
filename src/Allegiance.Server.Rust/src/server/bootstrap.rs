//! H17 configuration and cold fixture loading. C# Program.cs:24-37;
//! Server.Lifecycle.cs:65-96,818-875,918-1088,1093-1142.
use crate::{
    config::{self, Inputs, ResolvedConfig},
    net::{writer, ws_peer, ws_upgrade},
    session::{
        join::{engine, world::World},
        logon::{admission, guard},
    },
    transport::tcp_read,
};
use serde_json::{Value, json};
use std::{
    fmt, fs,
    net::{IpAddr, SocketAddr},
    path::{Path, PathBuf},
};

#[derive(Debug)]
pub struct StartupError(pub String);
impl fmt::Display for StartupError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}
impl std::error::Error for StartupError {}
impl From<std::io::Error> for StartupError {
    fn from(e: std::io::Error) -> Self {
        Self(e.to_string())
    }
}

pub fn at<'a>(value: &'a Value, path: &str) -> &'a Value {
    path.split('.').fold(value, |v, key| &v[key])
}
pub fn number(value: &Value, path: &str, fallback: f64) -> f64 {
    at(value, path).as_f64().unwrap_or(fallback)
}
pub fn text(value: &Value, path: &str, fallback: &str) -> String {
    at(value, path).as_str().unwrap_or(fallback).to_owned()
}
pub fn flag(value: &Value, path: &str, fallback: bool) -> bool {
    at(value, path).as_bool().unwrap_or(fallback)
}
fn error(message: impl Into<String>) -> StartupError {
    StartupError(message.into())
}

#[derive(Clone)]
pub struct Settings {
    pub tcp_address: SocketAddr,
    pub tcp: tcp_read::Settings,
    pub writer: writer::Settings,
    pub ws_address: Option<SocketAddr>,
    pub ws_upgrade: ws_upgrade::Settings,
    pub ws_peer: ws_peer::Settings,
    pub udp_address: Option<SocketAddr>,
    pub discovery_port: Option<u16>,
    pub discovery_rate: usize,
    pub discovery_group: String,
    pub updates_per_second: u32,
    pub limits: guard::Limits,
    pub values: Value,
    pub effective: std::collections::BTreeMap<String, Value>,
    pub fixture: bool,
    pub app_root: PathBuf,
}

pub struct Bootstrap {
    pub settings: Settings,
    pub join: engine::Config,
    pub cold: Vec<super::world::ColdWorld>,
    pub core: Option<std::sync::Arc<crate::data::catalog::StaticCore>>,
    pub periodic_output: bool,
    pub session_flight: bool,
    pub normal_game: bool,
    pub freeze_after_rotation: bool,
    /// Opt-in public proof setup: after admission, insert two ordinary combat
    /// ships. Only their initial state is authored; simulation owns the win.
    pub live_victory_after: Option<f64>,
    /// Test-only replay clock: start simulation at the first inbound data frame.
    pub sync_to_client: bool,
    /// Selected-plan facts for the explicit process proof. The ordinary live
    /// plan selector remains part of the world adapter, not this fixture seam.
    pub research_briefings: Vec<(i16, Vec<u8>)>,
}
impl Bootstrap {
    /// Explicit proof input. World paths resolve relative to the fixture file;
    /// neither private world payloads nor their locators are emitted to logs.
    pub fn fixture(path: &Path, inputs: &Inputs) -> Result<Self, StartupError> {
        let root: Value = serde_json::from_slice(&fs::read(path)?)
            .map_err(|_| error("invalid process fixture JSON"))?;
        for script in ["broadcast_script", "export_script", "pose_script"] {
            if root.get(script).is_some() {
                return Err(error(format!(
                    "unsupported process fixture {script}: scripted outbound feeds are not a game simulation"
                )));
            }
        }
        let server = root.get("server").cloned().unwrap_or_else(|| {
            json!({
                "port":0,"bindAddress":"127.0.0.1","discovery":{"enabled":false},
                "transport":{"mode":"thread-per-peer"},"reconnect":{"enabled":true,"graceSeconds":5}
            })
        });
        let resolved =
            config::resolve_text(inputs, &server.to_string(), &[]).map_err(|e| error(e.message))?;
        let cold = if root["coldBoot"].as_bool().unwrap_or(false) {
            super::world::ColdWorld::load(
                &resolved,
                path.parent().unwrap_or_else(|| Path::new(".")),
            )?
        } else {
            Vec::new()
        };
        let core = if let Some(cold) = cold.first() {
            Some(std::sync::Arc::clone(&cold.core))
        } else if !root["config"]["mission"].is_null() && root["server"].get("artPath").is_some() {
            Some(super::world::ColdWorld::core(
                &resolved,
                path.parent().unwrap_or_else(|| Path::new(".")),
            )?)
        } else {
            None
        };
        let settings = Settings::from_resolved(resolved, true)?;
        let world_path = root["world"]
            .as_str()
            .ok_or_else(|| error("process fixture requires a world path"))?;
        let world_raw = fs::read(
            path.parent()
                .unwrap_or_else(|| Path::new("."))
                .join(world_path),
        )?;
        let world_json: Value =
            serde_json::from_slice(&world_raw).map_err(|_| error("invalid process world JSON"))?;
        let mut world = World::from_json(&world_json).map_err(error)?;
        if let Some(core) = &core {
            super::briefing::populate(&mut world, core)?;
        }
        let c = &root["config"];
        let mut join = engine::Config {
            world,
            ..Default::default()
        };
        for m in c["maps"].as_array().into_iter().flatten() {
            join.maps.push(admission::MapRecord {
                file_name: text(m, "file", ""),
                friendly_name: text(m, "friendly", ""),
                teams: number(m, "teams", 0.) as i32,
            });
        }
        if let Some(m) = c.get("mission").filter(|v| !v.is_null()) {
            if join.world.params.len() != 252 {
                return Err(error(
                    "process join world requires the 252-byte MissionParams record",
                ));
            }
            join.missions.push(engine::Mission {
                cookie: number(m, "cookie", 1.) as u32,
                over: flag(m, "over", false),
                password: text(m, "password", ""),
                stage: number(m, "stage", 2.) as i32,
                sides: join.world.sides.clone(),
                squad_game: flag(m, "squadGame", false),
                max_players_per_team: number(m, "maxPlayersPerTeam", 100.) as i32,
                max_team_imbalance: number(m, "maxTeamImbalance", 32766.) as i32,
                lock_sides: flag(m, "lockSides", false),
                require_invitation: flag(m, "requireInvitation", false),
                allow_defections: flag(m, "allowDefections", false),
                invited: Vec::new(),
            });
        }
        join.side_select_auto_seat_seconds = number(c, "sideSelectAutoSeatSeconds", 0.);
        join.quick_play_balance = flag(
            c,
            "quickPlayBalance",
            flag(&settings.values, "quickPlayBalance", false),
        );
        join.logon.reserved_ship_ids = c["reservedShipIds"]
            .as_array()
            .into_iter()
            .flatten()
            .filter_map(|v| v.as_i64().map(|v| v as i16))
            .collect();
        configure_admission(&settings, &mut join);
        let research_briefings = research_briefings(&root, &join)?;
        Ok(Self {
            settings,
            join,
            cold,
            core,
            periodic_output: flag(&root, "periodicOutput", true)
                || flag(&root, "sessionFlight", false),
            session_flight: flag(&root, "sessionFlight", false),
            normal_game: flag(&root, "normalGameScenario", false),
            freeze_after_rotation: flag(&root, "freezeAfterRotation", false),
            live_victory_after: root["liveVictoryAfterSeconds"].as_f64(),
            sync_to_client: flag(&root, "syncToClient", false),
            research_briefings,
        })
    }
    pub fn resolved(config: ResolvedConfig) -> Result<Self, StartupError> {
        Self::resolved_with_claim(config, false, false)
    }
    /// A decoded lobby request is not an operator setting migration. H69K
    /// qualifies countdown claims; configured optional-goal gates stay intact.
    pub(crate) fn claimed(
        config: ResolvedConfig,
        inherited_fixture_lobby: bool,
    ) -> Result<Self, StartupError> {
        Self::resolved_with_claim(config, true, inherited_fixture_lobby)
    }
    fn resolved_with_claim(
        config: ResolvedConfig,
        claimed: bool,
        inherited_fixture_lobby: bool,
    ) -> Result<Self, StartupError> {
        super::configured::gate::validate(&config)?;
        let refused: Vec<_> = super::configured::gate::refused(&config)
            .into_iter()
            .filter(|id| {
                // The explicit process fixture already activated this H69C
                // worker. Creating a mission does not reactivate its settings;
                // ordinary operator Lobby settings retain their startup gate.
                !(inherited_fixture_lobby
                    && (id == "ServerConfig.Lobby" || id.starts_with("LobbyConfig.")))
                    && (!claimed
                        || ![
                            "GameConfig.GameLengthSeconds",
                            "MissionGoals.GameLengthSeconds",
                        ]
                        .contains(&id.as_str()))
            })
            .collect();
        if !refused.is_empty() {
            return Err(error(format!(
                "unsupported setting {}: refused at startup (runtime consumer is not composed)",
                refused.join("; ")
            )));
        }
        // Server.Lifecycle.cs:87-91,1317-1340: cold assembly and immutable
        // admission projection complete before any listener starts.
        let cold = if config.values["games"].as_array().is_none_or(Vec::is_empty) {
            Vec::new()
        } else {
            super::world::ColdWorld::load_configured(&config, &std::env::current_dir()?)?
        };
        let core = cold.first().map(|w| std::sync::Arc::clone(&w.core));
        let mut join = super::configured::join(&config, &cold)?;
        join.quick_play_balance = flag(&config.values, "quickPlayBalance", false);
        let settings = Settings::from_resolved(config, false)?;
        configure_admission(&settings, &mut join);
        Ok(Self {
            settings,
            join,
            cold,
            core,
            periodic_output: true,
            session_flight: false,
            normal_game: false,
            freeze_after_rotation: false,
            live_victory_after: None,
            sync_to_client: false,
            research_briefings: Vec::new(),
        })
    }
}

/// Uncompressed H58 selected-plan facts, never an outbound packet script.
/// C# Server.TeamCiv.cs:264-276; research scripts are a port-only extension.
fn research_briefings(
    root: &Value,
    join: &engine::Config,
) -> Result<Vec<(i16, Vec<u8>)>, StartupError> {
    use crate::{
        data::research::{ResearchPlan, ResearchSettings},
        rules::showcase::{Config, Development},
    };
    let mut result = Vec::new();
    let facts = match root.get("researchBriefings") {
        None | Some(Value::Null) => return Ok(result),
        Some(Value::Array(facts)) => facts,
        Some(_) => {
            return Err(error(
                "process researchBriefings must be an array of selected-plan facts",
            ));
        }
    };
    for value in facts {
        let side = value["sideId"]
            .as_i64()
            .and_then(|id| i16::try_from(id).ok())
            .ok_or_else(|| error("research briefing sideId must be a signed 16-bit ID"))?;
        if join.missions.is_empty()
            || !join.world.sides.iter().any(|s| s.id == side)
            || result.iter().any(|(id, _)| *id == side)
        {
            return Err(error(
                "research briefing requires one selected plan per existing side",
            ));
        }
        if join.world.npcs.iter().any(|n| n.side_id == side) {
            return Err(error(
                "ServerConfig.Games.ResearchPlans: process NPC production-identity adapter is not composed",
            ));
        }
        let plan = ResearchPlan::parse(&value["plan"].to_string(), "process selected plan")
            .map_err(|e| error(e.to_string()))?;
        let s = &value["settings"];
        let settings = ResearchSettings {
            allow_developments: flag(s, "allowDevelopments", true),
            allow_shipyard_path: flag(s, "allowShipyardPath", true),
            allow_expansion_path: flag(s, "allowExpansionPath", true),
            allow_tactical_path: flag(s, "allowTacticalPath", true),
            allow_supremacy_path: flag(s, "allowSupremacyPath", true),
            initial_miners_per_team: number(s, "initialMinersPerTeam", 1.) as i32,
        };
        settings.validate().map_err(|e| error(e.to_string()))?;
        let policy = Config {
            income_multiplier: number(value, "incomeMultiplier", 1.),
            tech_mode: text(value, "techMode", "unlocked"),
            research_time_scale: number(value, "researchTimeScale", 1.),
            loop_plans: flag(value, "loop", false),
            ..Default::default()
        };
        let developments = value["completedDevelopments"]
            .as_array()
            .into_iter()
            .flatten()
            .map(|id| {
                let id = id
                    .as_i64()
                    .and_then(|id| i16::try_from(id).ok())
                    .ok_or_else(|| {
                        error("research completedDevelopments requires signed 16-bit IDs")
                    })?;
                Ok(Development {
                    id: Some(id),
                    completed: true,
                })
            })
            .collect::<Result<Vec<_>, StartupError>>()?;
        let epoch = text(value, "epoch", "");
        let view = policy
            .briefing(&epoch, side, Some(&plan), &settings, &developments)
            .expect("selected plan");
        result.push((side, super::briefing::research(&view)?));
    }
    Ok(result)
}
fn configure_admission(settings: &Settings, join: &mut engine::Config) {
    join.logon.identity = identity_config(&settings.values);
    join.logon.limits = settings.limits;
    join.logon.minimum_client_version = settings
        .effective
        .get("minimumClientVersion")
        .and_then(Value::as_str)
        .map(str::to_owned);
    join.logon.always_refuse_duplicate_logons =
        flag(&settings.values, "alwaysRefuseDuplicateLogons", false);
    join.logon.pre_logon_timeout_ms = settings
        .effective
        .get("transport.preLogonTimeoutSeconds")
        .and_then(Value::as_i64)
        .unwrap_or(60)
        * 1000;
}
impl Settings {
    fn from_resolved(mut config: ResolvedConfig, fixture: bool) -> Result<Self, StartupError> {
        let v = &config.values;
        let ip: IpAddr = text(v, "bindAddress", "0.0.0.0")
            .parse()
            .map_err(|_| error("bindAddress must be an IP address"))?;
        let port = number(v, "port", 6073.) as u16;
        let ups = number(v, "updatesPerSecond", 20.);
        if ups <= 0. || ups > 1000. || ups.fract() != 0. {
            return Err(error("updatesPerSecond must be an integer in 1..1000"));
        }
        // H30/H31 accept a flattened projection. H17's operator values remain
        // unchanged; the adapter never substitutes defaults for a configured WS
        // limit/origin/deadline (arrays use the existing indexed key contract).
        flatten(
            &config.values["webSocket"],
            "webSocket",
            &mut config.effective,
        );
        let ws_upgrade = ws_upgrade::Settings::from_config(&config);
        let ws_peer = ws_peer::Settings::from_config(&config);
        let ws_address = if flag(v, "webSocket.enabled", false) {
            Some(SocketAddr::new(
                text(v, "webSocket.bindAddress", "127.0.0.1")
                    .parse()
                    .map_err(|_| error("invalid webSocket.bindAddress"))?,
                number(v, "webSocket.port", 6080.) as u16,
            ))
        } else {
            None
        };
        let protocol = config.effective["transport.protocol"]
            .as_str()
            .unwrap_or("tcp");
        let udp_port = config.effective["transport.udpPort"].as_u64().unwrap_or(0) as u16;
        let udp_address = (protocol == "udp").then_some(SocketAddr::new(
            ip,
            if udp_port == 0 { port } else { udp_port },
        ));
        let discovery_port =
            flag(v, "discovery.enabled", true).then_some(number(v, "discovery.port", 6074.) as u16);
        crate::service::identity::bind::validate(&identity_config(v))
            .map_err(|e| error(format!("ServerConfig.Identity: {e:?}")))?;
        if !v["identity"].is_null() {
            for (path, unsupported) in [
                (
                    "ServerConfig.Reconnect.Enabled",
                    flag(v, "reconnect.enabled", false),
                ),
                (
                    "ServerConfig.Identity.AllowAnonymous",
                    flag(v, "identity.allowAnonymous", true),
                ),
            ] {
                if unsupported {
                    return Err(error(format!(
                        "unsupported setting {path}: refused at startup (authenticated reconnect/reserved-callsign admission adapter is not composed)"
                    )));
                }
            }
        }
        // Identity/enrollment and the journal are not silently bypassed in proof
        // mode; operators receive a concrete refusal before any listener binds.
        for (path, enabled) in [
            (
                "journal.enabled",
                config.effective["journal.enabled"]
                    .as_bool()
                    .unwrap_or(false),
            ),
            ("bots.civStrategy", flag(v, "bots.civStrategy", false)),
            (
                "liveSettings.adminCheats.enabled",
                flag(v, "liveSettings.adminCheats.enabled", false),
            ),
            (
                "liveSettings.debugMode",
                flag(v, "liveSettings.debugMode", false),
            ),
            (
                "liveSettings.testHarness.enabled",
                flag(v, "liveSettings.testHarness.enabled", false),
            ),
            (
                "liveSettings.testUnlock.enabled",
                flag(v, "liveSettings.testUnlock.enabled", false),
            ),
            (
                "capturePath",
                at(v, "capturePath").as_str().is_some_and(|s| !s.is_empty()),
            ),
            (
                "lobby.publishPlayerNames",
                flag(v, "lobby.publishPlayerNames", false),
            ),
            ("playLog.enabled", flag(v, "playLog.enabled", false)),
            (
                "updates.enabled",
                flag(v, "updates.enabled", false) && !cfg!(feature = "update-https"),
            ),
            (
                "receive.decouple",
                config.effective["receive.decouple"]
                    .as_bool()
                    .unwrap_or(false),
            ),
            (
                "profiler.enabled",
                config.effective["profiler.enabled"]
                    .as_bool()
                    .unwrap_or(false),
            ),
            (
                "profiler.broadcastBudget",
                config.effective["profiler.broadcastBudget"]
                    .as_bool()
                    .unwrap_or(false),
            ),
        ] {
            if enabled {
                return Err(error(format!(
                    "unsupported setting {path}: refused at startup (process adapter is not composed)"
                )));
            }
        }
        let g = &config.effective["credentialGuessLimits"];
        let limits = guard::Limits {
            enabled: flag(g, "enabled", true),
            max_failures_per_connection: number(g, "maxFailuresPerConnection", 3.) as u32,
            failures_per_window: number(g, "failuresPerWindow", 5.) as u32,
            window_seconds: number(g, "windowSeconds", 60.),
            base_lockout_seconds: number(g, "baseLockoutSeconds", 15.),
            max_lockout_seconds: number(g, "maxLockoutSeconds", 300.),
            max_tracked_addresses: number(g, "maxTrackedAddresses", 4096.) as usize,
        };
        if limits.enabled {
            limits.validate().map_err(error)?;
        }
        let writer = writer::Settings {
            mode: if config.effective["transport.mode"] == "pool" {
                writer::Mode::Pool
            } else {
                writer::Mode::Legacy
            },
            reliable_park: config.effective["transport.reliableOneShot"]
                .as_bool()
                .unwrap_or(false),
            human_grace_ms: config.effective["transport.humanGraceSeconds"]
                .as_i64()
                .unwrap_or(60)
                * 1000,
            batch_writes: flag(v, "transport.tcpBatchWrites", false),
            ..Default::default()
        };
        let app_root = std::env::current_exe()?
            .parent()
            .ok_or_else(|| error("executable has no parent directory"))?
            .to_owned();
        Ok(Self {
            tcp_address: SocketAddr::new(ip, port),
            tcp: tcp_read::Settings::from_config(&config),
            writer,
            ws_address,
            ws_upgrade,
            ws_peer,
            udp_address,
            discovery_port,
            discovery_rate: number(v, "discovery.rateLimitPerSecond", 20.) as usize,
            discovery_group: text(v, "discovery.multicastGroup", "239.255.7.31"),
            updates_per_second: ups as u32,
            limits,
            values: config.values,
            effective: config.effective,
            fixture,
            app_root,
        })
    }
}
fn flatten(v: &Value, prefix: &str, out: &mut std::collections::BTreeMap<String, Value>) {
    match v {
        Value::Object(o) => {
            for (key, value) in o {
                flatten(value, &format!("{prefix}.{key}"), out);
            }
        }
        Value::Array(a) => {
            for (i, value) in a.iter().enumerate() {
                flatten(value, &format!("{prefix}[{i}]"), out);
            }
        }
        _ => {
            out.insert(prefix.to_owned(), v.clone());
        }
    }
}

/// Server.Identity.cs:78-86 validates the pinned backend trust independently
/// from the update-feed trust; H34 owns fresh-logon binding and replay checks.
fn identity_config(v: &Value) -> crate::service::identity::bind::Config {
    use crate::service::identity::bind::{Config, IdentityConfig};
    Config {
        identity: (!v["identity"].is_null()).then(|| IdentityConfig {
            issuer: text(v, "identity.issuer", ""),
            public_key_file: text(v, "identity.publicKeyFile", ""),
            audience: text(v, "identity.audience", ""),
            allow_anonymous: flag(v, "identity.allowAnonymous", true),
        }),
        enrollment_file: text(v, "lobby.enrollmentFile", ""),
    }
}
