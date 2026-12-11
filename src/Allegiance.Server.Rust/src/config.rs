//! RS-H17: C# operator-config compatibility. The checked-in schema is exported
//! from real DTO initializers, not inferred from example files. Behavior sources:
//! ServerConfig.cs:1583-1800, Program.cs (ServerConfigArguments), PoolSizing.cs,
//! Server.Lifecycle.cs:1821-2120 and the boot flag resolvers beside it.
//! No assets, networking, game logic, or unsafe code.

mod cli;
mod effective;
mod validate;

use serde_json::{Map, Value, json};
use std::collections::BTreeMap;
use std::path::{Path, PathBuf};

pub const SCHEMA: &str = include_str!("../../../tools/rs-oracle/config/schema.v1.json");
pub const MANIFEST: &str = include_str!("../../../tools/rs-oracle/config/manifest.v1.json");
const BINDINGS: &str = include_str!("../../../tools/rs-oracle/config/bindings.json");

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ConfigError {
    pub message: String,
    pub exit_code: i32,
}
impl ConfigError {
    fn config(message: impl Into<String>) -> Self {
        Self {
            message: message.into(),
            exit_code: 1,
        }
    }
    fn arguments(message: impl Into<String>) -> Self {
        Self {
            message: message.into(),
            exit_code: 2,
        }
    }
    pub fn dump(&self) -> String {
        let message = if sensitive(&self.message) {
            "invalid sensitive configuration (details redacted)"
        } else {
            &self.message
        };
        canonical(&json!({"error": message, "exitCode": self.exit_code})) + "\n"
    }
}
impl std::fmt::Display for ConfigError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(&self.message)
    }
}
impl std::error::Error for ConfigError {}

type Result<T> = std::result::Result<T, ConfigError>;

/// Inputs are explicit so tests never consult inherited credentials or host CPU
/// counts. CLI callers supply the process environment and available_parallelism.
#[derive(Clone, Debug)]
pub struct Inputs {
    pub working_directory: PathBuf,
    pub args: Vec<String>,
    pub environment: BTreeMap<String, String>,
    pub cpus: usize,
}

#[derive(Debug)]
pub struct ResolvedConfig {
    pub values: Value,
    pub effective: BTreeMap<String, Value>,
    layers: BTreeMap<String, String>,
    environment: BTreeMap<String, String>,
    configured_layers: BTreeMap<String, String>,
}

impl ResolvedConfig {
    pub fn dump(&self) -> String {
        let mut settings = BTreeMap::new();
        flatten(&self.values, "", "", &self.configured_layers, &mut settings);
        for (path, value) in &self.effective {
            let mut layers = self.layers.clone();
            layers.insert(
                path.clone(),
                layer(&path.replace(".resolvedGoals", ".goals"), &layers),
            );
            flatten(value, path, "effective.", &layers, &mut settings);
        }
        let manifest: Value = serde_json::from_str(MANIFEST).expect("reviewed manifest");
        for row in manifest["settings"].as_array().expect("manifest settings") {
            if row["kind"] == "environment" {
                let path = row["id"].as_str().expect("env id");
                let name = path.strip_prefix("environment.").expect("env path");
                settings.insert(path.into(),json!({"layer":if self.environment.contains_key(name){"env"}else{"default"},"value":self.environment.get(name)}));
            }
        }
        canonical(&json!({"schemaVersion":1,"settings":settings})) + "\n"
    }

    /// Driven by every config ledger row. Config dumping is permitted without
    /// enabling a backend; starting a runtime fails closed until its owners
    /// implement each mode. Never use redacted values for this decision.
    pub fn refused_settings(&self) -> Vec<String> {
        let manifest: Value = serde_json::from_str(MANIFEST).expect("reviewed manifest");
        let mut refused = Vec::new();
        for row in manifest["settings"].as_array().expect("manifest settings") {
            if row["status"] != "refused-at-startup" {
                continue;
            }
            let path = row["path"].as_str().expect("manifest path");
            let enabled = if let Some(env) = path.strip_prefix("environment.") {
                self.environment.get(env).is_some_and(|s| {
                    if row["activation"] == "switch" {
                        !matches!(
                            s.trim().to_ascii_lowercase().as_str(),
                            "" | "0" | "false" | "off"
                        )
                    } else {
                        !s.trim().is_empty()
                    }
                })
            } else {
                let mut values = Vec::new();
                collect_path(&self.values, path, &mut values);
                let effective = self.effective.get(path).or_else(|| {
                    self.effective.iter().find_map(|(key, value)| {
                        path.strip_prefix(&format!("{key}."))
                            .map(|tail| get(value, tail))
                    })
                });
                effective.map_or_else(|| values.into_iter().any(active), active)
            };
            if enabled {
                refused.push(row["id"].as_str().expect("manifest id").to_string());
            }
        }
        refused.sort();
        refused.dedup();
        refused
    }
}
fn collect_path<'a>(value: &'a Value, path: &str, result: &mut Vec<&'a Value>) {
    if path.is_empty() {
        result.push(value);
        return;
    }
    let (head, tail) = path.split_once('.').unwrap_or((path, ""));
    if let Some(key) = head.strip_suffix("[]") {
        if let Some(items) = value[key].as_array() {
            for v in items {
                collect_path(v, tail, result);
            }
        }
    } else {
        collect_path(&value[head], tail, result);
    }
}

fn active(value: &Value) -> bool {
    match value {
        Value::Null => false,
        Value::Bool(b) => *b,
        Value::Number(n) => n.as_f64().is_some_and(|n| n != 0.0),
        Value::String(s) => !s.is_empty(),
        Value::Array(a) => !a.is_empty(),
        Value::Object(o) => !o.is_empty(),
    }
}

pub fn resolve(inputs: &Inputs) -> Result<ResolvedConfig> {
    let (path, overrides) = cli::arguments(&inputs.args)?;
    let file = inputs.working_directory.join(&path);
    let bytes = std::fs::read(&file).map_err(|_| {
        ConfigError::config(format!("failed to read config '{path}': file unavailable"))
    })?;
    let text = decode_file(&bytes);

    resolve_text(inputs, &text, &overrides)
}

// File.ReadAllText detects these BOMs. Keep encoding handling at the file
// boundary: CLI JSON strings are not allowed an encoding marker.
fn decode_file(bytes: &[u8]) -> String {
    for (bom, little) in [
        (&[0xff, 0xfe, 0, 0][..], true),
        (&[0, 0, 0xfe, 0xff][..], false),
    ] {
        if let Some(bytes) = bytes.strip_prefix(bom) {
            let mut result = String::new();
            for chunk in bytes.chunks(4) {
                let c = if let Ok(arr) = <[u8; 4]>::try_from(chunk) {
                    char::from_u32(if little {
                        u32::from_le_bytes(arr)
                    } else {
                        u32::from_be_bytes(arr)
                    })
                    .unwrap_or('\u{fffd}')
                } else {
                    '\u{fffd}'
                };
                result.push(c);
            }
            return result;
        }
    }
    for (bom, little) in [(&[0xff, 0xfe][..], true), (&[0xfe, 0xff][..], false)] {
        if let Some(bytes) = bytes.strip_prefix(bom) {
            let words = bytes
                .chunks(2)
                .map(|c| {
                    if let Ok(arr) = <[u8; 2]>::try_from(c) {
                        if little {
                            u16::from_le_bytes(arr)
                        } else {
                            u16::from_be_bytes(arr)
                        }
                    } else {
                        0xfffd
                    }
                })
                .collect::<Vec<_>>();
            return String::from_utf16_lossy(&words);
        }
    }
    String::from_utf8_lossy(bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(bytes)).into_owned()
}

/// In-memory seam used for fixture copies and sensitivity checks.
pub fn resolve_text(
    inputs: &Inputs,
    text: &str,
    overrides: &[(String, String)],
) -> Result<ResolvedConfig> {
    let schema: Value = serde_json::from_str(SCHEMA).expect("reviewed schema");
    let raw = parse_lenient(text)?;
    if raw.is_null() {
        return Err(ConfigError::config("config parsed to null"));
    }
    let mut layers = BTreeMap::new();
    let mut values = instantiate("ServerConfig", &schema);
    if let Some(art) =
        env(&inputs.environment, "ALLEGIANCE_ARTWORK_PATH").filter(|s| !s.trim().is_empty())
    {
        set(&mut values, "artPath", json!(art.trim()));
        layers.insert("artPath".into(), "env".into());
    } else if let Some(art) = local_art_path(&inputs.working_directory) {
        set(&mut values, "artPath", json!(art));
    }
    overlay(&mut values, &raw, "ServerConfig", "", &schema, &mut layers)?;
    for (name, key) in [
        ("ALLEGIANCE_GAME_GOALS", "goals"),
        ("ALLEGIANCE_GAME_ALLOW_FRIENDLY_FIRE", "friendly-fire"),
        ("ALLEGIANCE_GAME_ALLOW_ALLIED_VIZ", "allied-viz"),
    ] {
        if let Some(value) = env(&inputs.environment, name).filter(|s| !s.trim().is_empty()) {
            cli::apply(
                &mut values,
                &[(key.into(), value.into())],
                &schema,
                &mut layers,
                "env",
            )?;
        }
    }
    cli::apply(&mut values, overrides, &schema, &mut layers, "CLI")?;
    validate::loaded(&values)?;
    let effective = effective::resolve(&mut values, inputs, &schema, &layers)?;
    let bindings: Value = serde_json::from_str(BINDINGS).expect("reviewed env bindings");
    for name in [
        "ALLEGIANCE_BOTS_CIV_STRATEGY",
        "ALLEGIANCE_ALWAYS_REFUSE_DUPLICATE_LOGONS",
        "ALLEGIANCE_MINIMUM_CLIENT_VERSION",
    ] {
        if env(&inputs.environment, name).is_some_and(|s| binding_applies(name, s)) {
            for target in bindings[name].as_array().expect("targets") {
                layers.insert(target.as_str().expect("path").into(), "env".into());
            }
        }
    }
    let configured_layers = layers.clone();
    for (name, targets) in bindings.as_object().expect("bindings object") {
        if env(&inputs.environment, name).is_some_and(|s| binding_applies(name, s)) {
            for target in targets.as_array().expect("bindings array") {
                let target = target.as_str().expect("binding path");
                if name == "ALLEGIANCE_TICK_PROFILER"
                    && target == "profiler.csvPath"
                    && matches!(env(&inputs.environment, name), Some("0" | "false" | "off"))
                {
                    continue;
                }
                layers.insert(target.into(), "env".into());
            }
        }
    }
    Ok(ResolvedConfig {
        values,
        effective,
        layers,
        configured_layers,
        environment: inputs.environment.clone(),
    })
}

fn binding_applies(name: &str, value: &str) -> bool {
    if name == "ALLEGIANCE_BENCHMARK_METRICS" {
        return value == "1";
    }
    if matches!(
        name,
        "ALLEGIANCE_BROADCAST_MAX_PARALLELISM" | "ALLEGIANCE_TICK_PROFILER_INTERVAL"
    ) || name.starts_with("ALLEGIANCE_TRANSPORT_")
        && !matches!(
            name,
            "ALLEGIANCE_TRANSPORT_MODE"
                | "ALLEGIANCE_TRANSPORT_PROTOCOL"
                | "ALLEGIANCE_TRANSPORT_RELIABLE_ONESHOT"
                | "ALLEGIANCE_TRANSPORT_CHAT_BUDGET_PROFILE"
        )
    {
        return value.trim().parse::<i32>().ok().is_some_and(|n| {
            if name.ends_with("PRELOGON_TIMEOUT_SECONDS") || name == "ALLEGIANCE_TRANSPORT_UDP_PORT"
            {
                n >= 0
            } else {
                n > 0
            }
        });
    }
    if name == "ALLEGIANCE_SLOW_TICK_MS" {
        return value
            .replace(',', "")
            .trim()
            .parse::<f64>()
            .ok()
            .is_some_and(|n| n > 0.0);
    }
    if matches!(
        name,
        "ALLEGIANCE_BROADCAST_PARALLEL_BUILD"
            | "ALLEGIANCE_TRANSPORT_RELIABLE_ONESHOT"
            | "ALLEGIANCE_TICK_PROFILER"
            | "ALLEGIANCE_TRANSPORT_CHAT_BUDGET_PROFILE"
    ) {
        return !value.is_empty();
    }
    !value.trim().is_empty()
}

fn instantiate(name: &str, schema: &Value) -> Value {
    let fields = schema["types"][name].as_object().expect("schema type");
    Value::Object(
        fields
            .iter()
            .map(|(k, v)| (k.clone(), v["default"].clone()))
            .collect(),
    )
}
fn overlay(
    target: &mut Value,
    raw: &Value,
    name: &str,
    path: &str,
    schema: &Value,
    layers: &mut BTreeMap<String, String>,
) -> Result<()> {
    let Some(obj) = raw.as_object() else {
        return Err(ConfigError::config(format!("{path} must be an object")));
    };
    let fields = schema["types"][name].as_object().expect("schema type");
    for (key, input) in obj {
        let Some((key, descriptor)) = fields.iter().find(|(k, _)| k.eq_ignore_ascii_case(key))
        else {
            continue;
        };
        let p = if path.is_empty() {
            key.clone()
        } else {
            format!("{path}.{key}")
        };
        let t = descriptor["type"].as_str().expect("field type");
        let value = bind(input, t, &p, schema, layers)?;
        if p == "maxGames" && value.as_i64().is_some_and(|v| v < 1) {
            return Err(ConfigError::config("maxGames must be at least 1"));
        }
        target[key] = value;
    }
    Ok(())
}
fn bind(
    input: &Value,
    t: &str,
    path: &str,
    schema: &Value,
    layers: &mut BTreeMap<String, String>,
) -> Result<Value> {
    if sensitive(path) {
        layers.insert(path.into(), "file".into());
    }
    if input.is_null() {
        if t.ends_with('?')
            || t.ends_with("[]")
            || t == "string"
            || t.starts_with("dictionary:")
            || schema["types"].get(t).is_some()
        {
            layers.insert(path.into(), "file".into());
            return Ok(Value::Null);
        }
        return Err(ConfigError::config(format!("{path} cannot be null")));
    }
    let t = t.trim_end_matches('?');
    if let Some(element) = t
        .strip_suffix("[]")
        .filter(|_| !t.starts_with("dictionary:"))
    {
        let Some(items) = input.as_array() else {
            return Err(ConfigError::config(format!("{path} must be an array")));
        };
        if items.is_empty() {
            layers.insert(path.into(), "file".into());
        }
        return items
            .iter()
            .enumerate()
            .map(|(i, v)| {
                let v = if path.ends_with(".civIds") && v.is_null() {
                    json!(-1)
                } else {
                    v.clone()
                };
                bind(&v, element, &format!("{path}[{i}]"), schema, layers)
            })
            .collect::<Result<Vec<_>>>()
            .map(Value::Array);
    }
    if let Some(element) = t.strip_prefix("dictionary:") {
        let Some(obj) = input.as_object() else {
            return Err(ConfigError::config(format!("{path} must be an object")));
        };
        if obj.keys().any(|key| key.parse::<i16>().is_err()) {
            return Err(ConfigError::config(format!(
                "{path} requires Int16 dictionary keys"
            )));
        }
        if obj.is_empty() {
            layers.insert(path.into(), "file".into());
        }
        return obj
            .iter()
            .map(|(k, v)| {
                Ok((
                    k.clone(),
                    bind(v, element, &format!("{path}.{k}"), schema, layers)?,
                ))
            })
            .collect::<Result<Map<_, _>>>()
            .map(Value::Object);
    }
    if schema["types"].get(t).is_some() {
        let mut value = instantiate(t, schema);
        overlay(&mut value, input, t, path, schema, layers)?;
        return Ok(value);
    }
    let input = if t == "Single" {
        let f = input
            .as_f64()
            .map(|n| n as f32)
            .filter(|n| n.is_finite())
            .ok_or_else(|| ConfigError::config(format!("{path} has an invalid Single value")))?;
        serde_json::from_str(&f.to_string()).expect("finite float spelling")
    } else {
        input.clone()
    };
    let valid = match t {
        "string" => input.is_string(),
        "bool" => input.is_boolean(),
        "Int16" => input.as_i64().is_some_and(|v| i16::try_from(v).is_ok()),
        "UInt16" => input.as_u64().is_some_and(|v| u16::try_from(v).is_ok()),
        "Int32" => input.as_i64().is_some_and(|v| i32::try_from(v).is_ok()),
        "Int64" => input.as_i64().is_some(),
        "UInt32" => input.as_u64().is_some_and(|v| u32::try_from(v).is_ok()),
        "Single" | "Double" => input.as_f64().is_some_and(|v| v.is_finite()),
        _ => false,
    };
    if !valid {
        return Err(ConfigError::config(format!(
            "{path} has an invalid {t} value"
        )));
    }
    layers.insert(path.into(), "file".into());
    Ok(input.clone())
}

fn env<'a>(environment: &'a BTreeMap<String, String>, name: &str) -> Option<&'a str> {
    environment.get(name).map(String::as_str)
}
fn get<'a>(value: &'a Value, path: &str) -> &'a Value {
    if path.is_empty() {
        return value;
    }
    path.split('.').fold(value, |value, key| &value[key])
}
fn set(value: &mut Value, path: &str, new: Value) {
    let mut parts = path.split('.').peekable();
    let mut cursor = value;
    while let Some(key) = parts.next() {
        if cursor.is_null() {
            *cursor = json!({});
        }
        if parts.peek().is_none() {
            cursor[key] = new;
            return;
        }
        if cursor.get(key).is_none() {
            cursor[key] = json!({});
        }
        cursor = &mut cursor[key];
    }
}
fn bool_at(value: &Value, path: &str, default: bool) -> bool {
    get(value, path).as_bool().unwrap_or(default)
}
fn num(value: &Value, path: &str, default: f64) -> f64 {
    get(value, path).as_f64().unwrap_or(default)
}
fn string<'a>(value: &'a Value, path: &str, default: &'a str) -> &'a str {
    get(value, path).as_str().unwrap_or(default)
}
fn sensitive(path: &str) -> bool {
    let p = path.to_ascii_lowercase();
    [
        "secret",
        "password",
        "moderatoraccounts",
        "publickeypem",
        "enrollmentfile",
    ]
    .iter()
    .any(|s| p.contains(s))
}
fn layer(path: &str, layers: &BTreeMap<String, String>) -> String {
    // More specific keys win within a layer; precedence ranks handle a CLI parent
    // overriding a file child (e.g. --goals replacing every game goal).
    layers
        .iter()
        .filter(|(key, _)| {
            path == *key
                || path.starts_with(&format!("{key}."))
                || path.starts_with(&format!("{key}["))
        })
        .max_by_key(|(key, v)| {
            (
                match v.as_str() {
                    "env" => 3,
                    "CLI" => 2,
                    "file" => 1,
                    _ => 0,
                },
                key.len(),
            )
        })
        .map_or_else(|| "default".into(), |(_, v)| v.clone())
}
fn flatten(
    value: &Value,
    path: &str,
    prefix: &str,
    layers: &BTreeMap<String, String>,
    result: &mut BTreeMap<String, Value>,
) {
    if sensitive(path) {
        result.insert(
            format!("{prefix}{path}"),
            json!({"layer":layer(path,layers),"value":"<redacted>"}),
        );
        return;
    }
    match value {
        Value::Object(obj) if !obj.is_empty() => {
            for (key, v) in obj {
                flatten(
                    v,
                    &if path.is_empty() {
                        key.clone()
                    } else {
                        format!("{path}.{key}")
                    },
                    prefix,
                    layers,
                    result,
                );
            }
        }
        Value::Array(arr) if !arr.is_empty() => {
            for (i, v) in arr.iter().enumerate() {
                flatten(v, &format!("{path}[{i}]"), prefix, layers, result);
            }
        }
        _ => {
            result.insert(
                format!("{prefix}{path}"),
                json!({"layer":layer(path,layers),"value":value}),
            );
        }
    }
}

/// Two bounded linear passes replace comments with spaces and remove trailing
/// commas outside strings. Quoted comment markers, escapes and byte positions are
/// preserved. serde_json still owns token syntax, depth limits and UTF-8 checks.
pub fn parse_lenient(text: &str) -> Result<Value> {
    let bytes = text.as_bytes();
    let mut out = bytes.to_vec();
    let mut i = 0;
    let mut quoted = false;
    while i < bytes.len() {
        if quoted {
            if bytes[i] == b'\\' {
                i += 2;
                continue;
            }
            if bytes[i] == b'"' {
                quoted = false;
            }
        } else if bytes[i] == b'"' {
            quoted = true;
        } else if bytes[i] == b'/' && bytes.get(i + 1) == Some(&b'/') {
            while i < bytes.len() && bytes[i] != b'\n' {
                out[i] = b' ';
                i += 1;
            }
            continue;
        } else if bytes[i] == b'/' && bytes.get(i + 1) == Some(&b'*') {
            out[i] = b' ';
            out[i + 1] = b' ';
            i += 2;
            while i + 1 < bytes.len() && !(bytes[i] == b'*' && bytes[i + 1] == b'/') {
                if bytes[i] != b'\n' && bytes[i] != b'\r' {
                    out[i] = b' ';
                }
                i += 1;
            }
            if i + 1 >= bytes.len() {
                return Err(ConfigError::config("unterminated JSON comment"));
            }
            out[i] = b' ';
            out[i + 1] = b' ';
            i += 2;
            continue;
        }
        i += 1;
    }
    quoted = false;
    i = 0;
    while i < out.len() {
        if quoted {
            if out[i] == b'\\' {
                i += 2;
                continue;
            }
            if out[i] == b'"' {
                quoted = false;
            }
        } else if out[i] == b'"' {
            quoted = true;
        } else if out[i] == b',' {
            let next = out[i + 1..].iter().find(|b| !b.is_ascii_whitespace());
            let previous = out[..i].iter().rev().find(|b| !b.is_ascii_whitespace());
            if matches!(next, Some(b'}' | b']'))
                && !matches!(previous, None | Some(b'{' | b'[' | b','))
            {
                out[i] = b' ';
            }
        }
        i += 1;
    }
    let mut depth = 0usize;
    let mut in_string = false;
    let mut index = 0;
    while index < out.len() {
        let b = out[index];
        if in_string {
            if b == b'\\' {
                index += 2;
                continue;
            }
            if b == b'"' {
                in_string = false;
            }
        } else if b == b'"' {
            in_string = true;
        } else if matches!(b, b'{' | b'[') {
            depth += 1;
            if depth > 64 {
                return Err(ConfigError::config(
                    "server.json exceeds the C# JSON maximum depth of 64",
                ));
            }
        } else if matches!(b, b'}' | b']') {
            depth = depth.saturating_sub(1);
        }
        index += 1;
    }
    let out = normalize_member_spelling(&out)?;
    serde_json::from_slice(&out).map_err(|_| ConfigError::config("invalid server.json JSON"))
}

// All dictionary keys in the server DTO graph are Int16 keys. Known member
// spellings can therefore be normalized before Value's map is constructed,
// preserving C#'s source-order last-write-wins for mixed-case duplicate members.
fn normalize_member_spelling(bytes: &[u8]) -> Result<Vec<u8>> {
    let schema: Value = serde_json::from_str(SCHEMA).expect("reviewed schema");
    let names: BTreeMap<String, String> = schema["types"]
        .as_object()
        .expect("types")
        .values()
        .flat_map(|t| t.as_object().expect("fields").keys())
        .map(|s| (s.to_ascii_lowercase(), s.clone()))
        .collect();
    let mut out = Vec::with_capacity(bytes.len());
    let mut i = 0;
    while i < bytes.len() {
        if bytes[i] != b'"' {
            out.push(bytes[i]);
            i += 1;
            continue;
        }
        let start = i;
        i += 1;
        while i < bytes.len() {
            if bytes[i] == b'\\' {
                i += 2;
                continue;
            }
            if bytes[i] == b'"' {
                i += 1;
                break;
            }
            i += 1;
        }
        let token = bytes
            .get(start..i)
            .ok_or_else(|| ConfigError::config("invalid server.json JSON"))?;
        let next = bytes[i..].iter().find(|b| !b.is_ascii_whitespace());
        if next == Some(&b':') {
            let name: String = serde_json::from_slice(token)
                .map_err(|_| ConfigError::config("invalid server.json JSON"))?;
            if let Some(canonical) = names.get(&name.to_ascii_lowercase()) {
                out.extend(serde_json::to_vec(canonical).expect("member name"));
                continue;
            }
            if let Ok(number) = name.parse::<i16>() {
                out.extend(serde_json::to_vec(&number.to_string()).expect("dictionary key"));
                continue;
            }
        }
        out.extend_from_slice(token);
    }
    Ok(out)
}

pub fn canonical(value: &Value) -> String {
    match value {
        Value::Object(obj) => format!(
            "{{{}}}",
            obj.iter()
                .map(|(k, v)| format!(
                    "{}:{}",
                    serde_json::to_string(k).expect("key"),
                    canonical(v)
                ))
                .collect::<Vec<_>>()
                .join(",")
        ),
        Value::Array(arr) => format!(
            "[{}]",
            arr.iter().map(canonical).collect::<Vec<_>>().join(",")
        ),
        Value::Number(n) => {
            let number = n.as_f64().expect("JSON number");
            if number.abs() < 1e16 && number.fract() == 0.0 {
                format!("{number:.0}")
            } else {
                n.to_string().replace("e+", "e")
            }
        }
        _ => serde_json::to_string(value).expect("JSON value"),
    }
}
fn local_art_path(directory: &Path) -> Option<String> {
    // ExternalPaths.cs: ancestor repo marker, then local.env; mounted executable
    // artwork is a later asset-loading concern, not guessed from the shell cwd.
    for dir in directory.ancestors() {
        if !dir.join("AllegianceCore.slnx").is_file() {
            continue;
        }
        let text = std::fs::read_to_string(dir.join("local.env")).ok()?;
        for line in text.lines() {
            let line = line.trim().strip_prefix("export ").unwrap_or(line.trim());
            if let Some((key, val)) = line.split_once('=')
                && key.trim() == "ALLEGIANCE_ARTWORK_PATH"
            {
                let v = val.trim().trim_matches(['\'', '"']);
                if !v.is_empty() {
                    return Some(v.into());
                }
            }
        }
        return None;
    }
    None
}

#[cfg(test)]
mod manifest_tests {
    use super::*;
    fn insert(value: &mut Value, path: &str) {
        let (head, tail) = path.split_once('.').unwrap_or((path, ""));
        if let Some(key) = head.strip_suffix("[]") {
            if value.is_null() {
                *value = json!({});
            }
            value[key] = json!([null]);
            if tail.is_empty() {
                value[key][0] = json!(true);
            } else {
                insert(&mut value[key][0], tail);
            }
        } else if tail.is_empty() {
            set(value, head, json!(true));
        } else {
            if value.is_null() {
                *value = json!({});
            }
            insert(&mut value[head], tail);
        }
    }
    #[test]
    fn every_refused_row_is_checked_including_nested_arrays() {
        let manifest: Value = serde_json::from_str(MANIFEST).unwrap();
        for row in manifest["settings"].as_array().unwrap() {
            if row["status"] != "refused-at-startup" {
                continue;
            }
            let path = row["path"].as_str().unwrap();
            let mut config = ResolvedConfig {
                values: json!({}),
                effective: BTreeMap::new(),
                layers: BTreeMap::new(),
                configured_layers: BTreeMap::new(),
                environment: BTreeMap::new(),
            };
            if let Some(name) = path.strip_prefix("environment.") {
                config.environment.insert(name.into(), "1".into());
            } else {
                insert(&mut config.values, path);
            }
            assert!(
                config
                    .refused_settings()
                    .contains(&row["id"].as_str().unwrap().to_string()),
                "unchecked refusal: {}",
                row["id"]
            );
        }
    }
}
