//! RS-H33 proof driver for `service::identity`.
//!
//! `verify|bind|enroll|callsign <script.json>` replay authored action scripts
//! against the Rust module and print the canonical observation dump the
//! independent C# oracle produces from the unchanged production components
//! (`JoinTokens`, `Server.BindIdentity`, the `LobbyHeartbeat` enrollment half,
//! `RegisteredCallsignCache`). `bench` measures the token-verification cost
//! with a counting allocator (item 6, report only). Test/IO proof only: no
//! production backend, no listener.
//!
//! ```sh
//! cargo run --locked --example identity -- verify script.json
//! cargo run --locked --example identity -- bind script.json
//! cargo run --locked --example identity -- enroll script.json
//! cargo run --locked --example identity -- callsign script.json
//! cargo run --locked --example identity -- bench 2000
//! ```

use allegiance_server::service::identity::bind::{
    Config, IdentityBinder, IdentityConfig, Verdict, identity_welcome, validate,
};
use allegiance_server::service::identity::callsign::{CallsignCache, Outcome as CacheOutcome};
use allegiance_server::service::identity::crypto::{self, base64url_encode, sha256};
use allegiance_server::service::identity::enroll::{Enroller, EnrollmentLoad, load_enrollment};
use allegiance_server::service::identity::http::{Response, Transport, TransportError};
use allegiance_server::service::identity::token::{self, JoinIdentity};
use serde_json::{Map, Value, json};
use std::alloc::{GlobalAlloc, Layout, System};
use std::collections::VecDeque;
use std::path::Path;
use std::sync::atomic::{AtomicUsize, Ordering};
use std::time::Instant;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let result = match args.first().map(String::as_str) {
        Some("verify") => verify(&args[1]),
        Some("bind") => bind(&args[1]),
        Some("enroll") => enroll(&args[1]),
        Some("callsign") => callsign(&args[1]),
        Some("bench") => bench(args.get(1).and_then(|v| v.parse().ok()).unwrap_or(2000)),
        Some("live-enroll") => live_enroll(&args),
        _ => {
            eprintln!(
                "usage: verify|bind|enroll|callsign <script> | bench <n> | \
                 live-enroll <url> <displayName> <enrollFile> <timeoutSeconds>"
            );
            std::process::exit(2);
        }
    };
    if let Err(error) = result {
        eprintln!("driver error: {error}");
        std::process::exit(1);
    }
}

fn read_script(path: &str) -> Result<Value, String> {
    let text = std::fs::read_to_string(path).map_err(|error| error.to_string())?;
    serde_json::from_str(&text).map_err(|error| error.to_string())
}

fn dir_of(script: &str) -> String {
    Path::new(script)
        .parent()
        .map(|parent| parent.to_path_buf())
        .unwrap_or_default()
        .to_string_lossy()
        .into_owned()
}

fn resolve(script: &str, relative: &str) -> String {
    format!("{}/{}", dir_of(script), relative)
}

fn hex_encode(bytes: &[u8]) -> String {
    const HEX: &[u8; 16] = b"0123456789abcdef";
    let mut out = String::with_capacity(bytes.len() * 2);
    for &byte in bytes {
        out.push(HEX[(byte >> 4) as usize] as char);
        out.push(HEX[(byte & 0xF) as usize] as char);
    }
    out
}

fn hex_decode(text: &str) -> Result<Vec<u8>, String> {
    if !text.len().is_multiple_of(2) {
        return Err("odd hex length".into());
    }
    let bytes = text.as_bytes();
    bytes
        .chunks(2)
        .map(|pair| {
            let high = (pair[0] as char).to_digit(16).ok_or("bad hex")?;
            let low = (pair[1] as char).to_digit(16).ok_or("bad hex")?;
            Ok(((high << 4) | low) as u8)
        })
        .collect()
}

fn dump(value: &Value) {
    println!(
        "{}",
        serde_json::to_string_pretty(value).unwrap_or_default()
    );
}

fn opt_str(value: Option<&String>) -> Value {
    match value {
        Some(text) => json!(text),
        None => Value::Null,
    }
}

fn opt_i64(value: Option<i64>) -> Value {
    match value {
        Some(value) => json!(value),
        None => Value::Null,
    }
}

fn claim_row(claims: &JoinIdentity) -> Value {
    let mut row = Map::new();
    row.insert("iss".into(), json!(claims.iss));
    row.insert("aud".into(), json!(claims.aud));
    row.insert("sub".into(), json!(claims.sub));
    row.insert("callsign".into(), json!(claims.callsign));
    row.insert("iat".into(), json!(claims.iat));
    row.insert("exp".into(), json!(claims.exp));
    row.insert("jti".into(), json!(claims.jti));
    row.insert(
        "squads".into(),
        match &claims.squads {
            None => Value::Null,
            Some(squads) => Value::Array(
                squads
                    .iter()
                    .map(|squad| {
                        json!({
                            "id": opt_str(squad.id.as_ref()),
                            "name": opt_str(squad.name.as_ref()),
                            "canLead": squad.can_lead,
                        })
                    })
                    .collect(),
            ),
        },
    );
    Value::Object(row)
}

// ---------------------------------------------------------------------------
// verify
// ---------------------------------------------------------------------------

fn verify(script: &str) -> Result<(), String> {
    let root = read_script(script)?;
    let rows = Value::Array(
        root["steps"]
            .as_array()
            .ok_or("steps missing")?
            .iter()
            .enumerate()
            .map(|(step, action)| {
                let token = action["token"].as_str().ok_or("token missing")?;
                let issuer = action["issuer"].as_str().ok_or("issuer missing")?;
                let audience = action["audience"].as_str().ok_or("audience missing")?;
                let now_ms = action["nowMs"].as_i64().ok_or("nowMs missing")?;
                let key_file = resolve(script, action["publicKeyFile"].as_str().ok_or("key")?);
                // The key load mirrors Server.Identity.cs:104 (per-bind
                // File.ReadAllText + ImportFromPem); the refusal classes are
                // the .NET ones the C# oracle reports.
                let mut row = Map::new();
                row.insert("step".into(), json!(step));
                row.insert("op".into(), json!("verify"));
                match std::fs::read_to_string(&key_file) {
                    Err(_) => {
                        row.insert("verdict".into(), json!("key-error"));
                        row.insert("keyError".into(), json!("FileNotFoundException"));
                        row.insert("claims".into(), Value::Null);
                    }
                    Ok(text) => match crypto::load_public_key(&text) {
                        Err(error) => {
                            row.insert("verdict".into(), json!("key-error"));
                            row.insert(
                                "keyError".into(),
                                json!(match error {
                                    crypto::KeyLoadError::Format => "ArgumentException",
                                    crypto::KeyLoadError::Point => "OpenSslCryptographicException",
                                }),
                            );
                            row.insert("claims".into(), Value::Null);
                        }
                        Ok(point) => {
                            // C# imports a wrong-curve key and the ES256
                            // verification simply fails (claims null);
                            // only the P-256 key carries a verifying key.
                            let claims = point.key.as_ref().and_then(|key| {
                                token::verify(token, key, issuer, audience, now_ms.div_euclid(1000))
                            });
                            row.insert(
                                "verdict".into(),
                                json!(if claims.is_some() {
                                    "accepted"
                                } else {
                                    "rejected"
                                }),
                            );
                            row.insert("keyError".into(), Value::Null);
                            row.insert(
                                "claims".into(),
                                claims.as_ref().map(claim_row).unwrap_or(Value::Null),
                            );
                        }
                    },
                }
                Ok::<Value, String>(Value::Object(row))
            })
            .collect::<Result<Vec<_>, String>>()?,
    );
    dump(&rows);
    Ok(())
}

// ---------------------------------------------------------------------------
// bind
// ---------------------------------------------------------------------------

fn bind(script: &str) -> Result<(), String> {
    let root = read_script(script)?;
    let config_node = &root["config"];
    let mut binder = IdentityBinder {
        config: Config {
            identity: config_node
                .get("identity")
                .filter(|v| !v.is_null())
                .map(|identity| IdentityConfig {
                    issuer: identity["issuer"].as_str().unwrap_or("").to_owned(),
                    public_key_file: resolve(
                        script,
                        identity["publicKeyFile"].as_str().unwrap_or(""),
                    ),
                    audience: identity["audience"].as_str().unwrap_or("").to_owned(),
                    allow_anonymous: identity["allowAnonymous"].as_bool().unwrap_or(true),
                }),
            enrollment_file: config_node["enrollmentFile"]
                .as_str()
                .filter(|file| !file.is_empty())
                .map(|file| resolve(script, file))
                .unwrap_or_default(),
        },
        ..IdentityBinder::default()
    };
    let mut rows = Vec::new();
    for (step, action) in root["steps"]
        .as_array()
        .ok_or("steps missing")?
        .iter()
        .enumerate()
    {
        let op = action["op"].as_str().ok_or("op missing")?;
        let mut row = Map::new();
        row.insert("step".into(), json!(step));
        row.insert("op".into(), json!(op));
        match op {
            "writeFile" | "removeFile" => {
                let path = resolve(script, action["path"].as_str().ok_or("path")?);
                let outcome = match op {
                    "writeFile" => {
                        std::fs::write(&path, action["content"].as_str().ok_or("content")?)
                            .map_err(|error| error.to_string())?;
                        "written"
                    }
                    _ => {
                        if Path::new(&path).exists() {
                            std::fs::remove_file(&path).map_err(|error| error.to_string())?;
                            "removed"
                        } else {
                            "missing"
                        }
                    }
                };
                row.insert("path".into(), json!(file_name(&path)));
                row.insert("outcome".into(), json!(outcome));
            }
            "bind" => {
                let ticket = match action["ticket"].as_str() {
                    None | Some("null") => None,
                    Some(text) => Some(hex_decode(text)?),
                };
                let now_ms = action["nowMs"].as_i64().ok_or("nowMs")?;
                let peer = action["peer"].as_u64().ok_or("peer")? as u32;
                let (verdict, failure, claims) = binder.bind(peer, ticket.as_deref(), now_ms);
                let (verdict_text, reason) = match &verdict {
                    Verdict::Standalone => ("standalone", None),
                    Verdict::Anonymous { accepted: true } => ("anonymous-accepted", None),
                    Verdict::Anonymous { accepted: false } => ("anonymous-denied", None),
                    Verdict::Verified => ("verified", None),
                    Verdict::Denied { reason, .. } => (
                        "denied",
                        Some(match reason {
                            allegiance_server::service::identity::bind::DenialReason::TooLong => "too-long",
                            allegiance_server::service::identity::bind::DenialReason::AudienceUnresolved => "audience",
                            allegiance_server::service::identity::bind::DenialReason::KeyOrFileError => "key-or-file",
                            allegiance_server::service::identity::bind::DenialReason::TokenInvalid => "token-invalid",
                            allegiance_server::service::identity::bind::DenialReason::Replay => "replay",
                        }),
                    ),
                };
                row.insert("peer".into(), json!(peer));
                row.insert("verdict".into(), json!(verdict_text));
                row.insert("failure".into(), json!(failure));
                row.insert(
                    "reason".into(),
                    reason.map_or(Value::Null, |reason| json!(reason)),
                );
                row.insert(
                    "characterName".into(),
                    match &verdict {
                        Verdict::Verified => claims
                            .as_ref()
                            .map(|claims| json!(claims.callsign))
                            .unwrap_or(Value::Null),
                        _ => Value::Null,
                    },
                );
                row.insert(
                    "claims".into(),
                    claims.as_ref().map(claim_row).unwrap_or(Value::Null),
                );
                row.insert("replay".into(), replay_rows(&binder));
            }
            "validate" => {
                let (outcome, error_class, message) = match validate(&binder.config) {
                    Ok(()) => ("ok", None, None),
                    Err(error) => match error {
                        allegiance_server::service::identity::bind::ConfigError::InvalidData(
                            message,
                        ) => (
                            "error",
                            Some("InvalidDataException"),
                            Some(message.to_owned()),
                        ),
                        allegiance_server::service::identity::bind::ConfigError::NotP256 => (
                            "error",
                            Some("InvalidDataException"),
                            Some("Identity requires a P-256 public key".to_owned()),
                        ),
                        allegiance_server::service::identity::bind::ConfigError::KeyLoad(
                            crypto::KeyLoadError::Format,
                        ) => (
                            "error",
                            Some("ArgumentException"),
                            Some("$detail".to_owned()),
                        ),
                        allegiance_server::service::identity::bind::ConfigError::KeyLoad(
                            crypto::KeyLoadError::Point,
                        ) => (
                            "error",
                            Some("OpenSslCryptographicException"),
                            Some("$detail".to_owned()),
                        ),
                        allegiance_server::service::identity::bind::ConfigError::KeyFileMissing => {
                            (
                                "error",
                                Some("FileNotFoundException"),
                                Some("$detail".to_owned()),
                            )
                        }
                    },
                };
                row.insert("outcome".into(), json!(outcome));
                row.insert(
                    "errorClass".into(),
                    error_class.map_or(Value::Null, |class| json!(class)),
                );
                row.insert(
                    "errorMessage".into(),
                    message.map_or(Value::Null, |message| json!(message)),
                );
            }
            "welcome" => {
                let name = match action["name"].as_str() {
                    None | Some("null") => None,
                    Some(name) => Some(name),
                };
                row.insert("name".into(), name.map_or(Value::Null, |name| json!(name)));
                row.insert("result".into(), json!(identity_welcome(name)));
            }
            "sleepMs" => {
                let ms = action["ms"].as_i64().ok_or("ms")?;
                std::thread::sleep(std::time::Duration::from_millis(ms as u64));
                // The Rust port's clock tracks the real one exactly like the
                // C# production clock during a scripted sleep.
                row.insert("ms".into(), json!(ms));
            }
            "snapshot" => {
                row.insert("replay".into(), replay_rows(&binder));
                let mut peers = Map::new();
                for (peer, identity) in &binder.peers {
                    peers.insert(peer.to_string(), claim_row(&identity.claims));
                }
                row.insert("peers".into(), Value::Object(peers));
            }
            other => return Err(format!("unknown op {other}")),
        }
        rows.push(Value::Object(row));
    }
    dump(&Value::Array(rows));
    Ok(())
}

fn file_name(path: &str) -> String {
    Path::new(path)
        .file_name()
        .map(|name| name.to_string_lossy().into_owned())
        .unwrap_or_else(|| path.to_owned())
}

fn replay_rows(binder: &IdentityBinder) -> Value {
    Value::Array(
        binder
            .replay
            .state()
            .into_iter()
            .map(|(jti, exp)| json!([jti, exp]))
            .collect(),
    )
}

// ---------------------------------------------------------------------------
// enroll / callsign: the scripted transport
// ---------------------------------------------------------------------------

#[derive(Clone, Debug)]
struct Canned {
    status: Option<i32>,
    body: Option<String>,
    throw: Option<String>,
    detail: String,
}

#[derive(Default)]
struct Scripted {
    queue: VecDeque<Canned>,
    sent: Vec<Value>,
}

impl Scripted {
    fn record(
        &mut self,
        method: &str,
        path: &str,
        content_type: &str,
        body: &[u8],
    ) -> Result<Response, TransportError> {
        let mut entry = Map::new();
        entry.insert("method".into(), json!(method));
        entry.insert("path".into(), json!(path));
        entry.insert("contentType".into(), json!(content_type));
        entry.insert("bodyHex".into(), json!(hex_encode(body)));
        self.sent.push(Value::Object(entry));
        let canned = self
            .queue
            .pop_front()
            .ok_or_else(|| TransportError::Network("no scripted reply".into()))?;
        if let Some(class) = &canned.throw {
            return Err(match class.as_str() {
                "timeout" => TransportError::Timeout(canned.detail.clone()),
                _ => TransportError::Network(canned.detail.clone()),
            });
        }
        Ok(Response {
            status: canned.status.unwrap_or(200),
            body: canned
                .body
                .as_deref()
                .map(str::as_bytes)
                .unwrap_or(&[])
                .to_vec(),
        })
    }
}

impl Transport for Scripted {
    fn post_json(&mut self, path: &str, body: &[u8]) -> Result<Response, TransportError> {
        self.record("POST", path, "application/json; charset=utf-8", body)
    }

    fn get(&mut self, path: &str) -> Result<Response, TransportError> {
        self.record("GET", path, "", &[])
    }
}

fn canned_from(action: &Value) -> Canned {
    Canned {
        status: action["status"].as_i64().map(|value| value as i32),
        body: action["body"].as_str().map(str::to_owned),
        throw: action["throw"].as_str().map(str::to_owned),
        detail: action["detail"].as_str().unwrap_or("").to_owned(),
    }
}

fn state_json(state: &allegiance_server::service::identity::enroll::State) -> Value {
    json!({
        "authorization": state.authorization.as_ref().map(|authorization| json!({
            "deviceCode": opt_str(authorization.device_code.as_ref()),
            "userCode": opt_str(authorization.user_code.as_ref()),
            "verificationUri": opt_str(authorization.verification_uri.as_ref()),
            "expiresIn": authorization.expires_in,
            "interval": authorization.interval,
        })),
        "enrollment": state.enrollment.as_ref().map(|enrollment| json!({
            "serverId": enrollment.server_id,
            "serverSecret": enrollment.server_secret,
        })),
        "nextPollMs": opt_i64(state.next_poll_ms),
        "retryDelayMinutes": state.retry_delay_minutes,
        "publishImmediately": state.publish_immediately,
    })
}

fn file_state(path: &str) -> Value {
    use std::os::unix::fs::MetadataExt;
    match std::fs::metadata(path) {
        Err(_) => json!({ "exists": false, "content": Value::Null, "mode": Value::Null }),
        Ok(metadata) => json!({
            "exists": true,
            "content": std::fs::read_to_string(path).unwrap_or_default(),
            "mode": format!("0{:03o}", metadata.mode() & 0o777),
        }),
    }
}

/// The scripted transport survives heartbeat reconstruction (the C# handler
/// queue outlives any one heartbeat instance).
#[derive(Clone, Default)]
struct SharedTransport(std::rc::Rc<std::cell::RefCell<Scripted>>);

impl Transport for SharedTransport {
    fn post_json(&mut self, path: &str, body: &[u8]) -> Result<Response, TransportError> {
        self.0.borrow_mut().post_json(path, body)
    }

    fn get(&mut self, path: &str) -> Result<Response, TransportError> {
        self.0.borrow_mut().get(path)
    }
}

fn build_enroller(
    display_name: &str,
    enrollment_file: &str,
    shared: SharedTransport,
) -> Result<Enroller<SharedTransport>, String> {
    let enrollment = match load_enrollment(enrollment_file) {
        Ok(EnrollmentLoad::Loaded(enrollment)) => Some(enrollment),
        Ok(_) => None,
        Err(error) => return Err(format!("credential file unreadable: {error}")),
    };
    Ok(Enroller::with_enrollment(
        display_name,
        enrollment_file,
        enrollment,
        shared,
    ))
}

fn enroll(script: &str) -> Result<(), String> {
    let root = read_script(script)?;
    let config = &root["config"];
    let display_name = config["displayName"].as_str().ok_or("displayName")?;
    let enrollment_file = resolve(
        script,
        config["enrollmentFile"].as_str().ok_or("enrollmentFile")?,
    );
    // The heartbeat (and its credential-file load) is built on first use,
    // exactly like the C# constructor at the first pump. The scripted
    // handler queue outlives any one heartbeat, like the C# handler.
    let shared = SharedTransport(std::rc::Rc::new(std::cell::RefCell::new(
        Scripted::default(),
    )));
    let mut enroller: Option<Enroller<SharedTransport>> = None;
    let mut rows = Vec::new();
    let mut now_ms = root["startMs"].as_i64().ok_or("startMs")?;
    for (step, action) in root["actions"]
        .as_array()
        .ok_or("actions missing")?
        .iter()
        .enumerate()
    {
        let op = action["op"].as_str().ok_or("op missing")?;
        shared.0.borrow_mut().sent.clear();
        let mut row = Map::new();
        row.insert("step".into(), json!(step));
        row.insert("op".into(), json!(op));
        match op {
            "respond" => {
                let canned = canned_from(action);
                shared.0.borrow_mut().queue.push_back(canned);
                row.insert("outcome".into(), json!("queued"));
            }
            "construct" => {
                enroller = Some(build_enroller(
                    display_name,
                    &enrollment_file,
                    shared.clone(),
                )?);
                row.insert("outcome".into(), json!("constructed"));
            }
            "writeFile" => {
                std::fs::write(
                    &enrollment_file,
                    action["content"].as_str().ok_or("content")?,
                )
                .map_err(|error| error.to_string())?;
                row.insert("outcome".into(), json!("written"));
            }
            "readFile" => {
                row.insert("file".into(), file_state(&enrollment_file));
            }
            "reconstruct" => {
                // The constructor load (LobbyHeartbeat.cs:139-144).
                let (outcome, enrollment_json, class, message) = match load_enrollment(
                    &enrollment_file,
                ) {
                    Ok(EnrollmentLoad::Absent) => ("absent", Value::Null, Value::Null, Value::Null),
                    Ok(EnrollmentLoad::Loaded(enrollment)) => (
                        "loaded",
                        json!({ "serverId": enrollment.server_id, "serverSecret": enrollment.server_secret }),
                        Value::Null,
                        Value::Null,
                    ),
                    Ok(EnrollmentLoad::NullDocument) => (
                        "invalid-null",
                        Value::Null,
                        json!("InvalidOperationException"),
                        json!("Invalid server enrollment file"),
                    ),
                    Ok(EnrollmentLoad::BadJson) => (
                        "bad-json",
                        Value::Null,
                        json!("JsonException"),
                        json!("$detail"),
                    ),
                    Err(_) => ("error", Value::Null, json!("IOException"), json!("$detail")),
                };
                row.insert("outcome".into(), json!(outcome));
                row.insert("enrollment".into(), enrollment_json);
                row.insert("errorClass".into(), class);
                row.insert("errorMessage".into(), message);
            }
            "tick" => {
                now_ms += action["advanceMs"].as_i64().ok_or("advanceMs")?;
                let enroller = enroller.get_or_insert_with(|| {
                    build_enroller(display_name, &enrollment_file, shared.clone())
                        .expect("enrollment load")
                });
                shared.0.borrow_mut().sent.clear();
                enroller.log.clear();
                enroller.pump(now_ms);
                let sent_count = shared.0.borrow().sent.len();
                let outcome = enroll_outcome(&enroller.log, sent_count);
                row.insert("outcome".into(), json!(outcome));
                row.insert(
                    "requests".into(),
                    Value::Array(shared.0.borrow().sent.clone()),
                );
                row.insert(
                    "log".into(),
                    Value::Array(enroller.log.iter().map(|line| json!(line)).collect()),
                );
                row.insert("state".into(), state_json(&enroller.state()));
                row.insert("file".into(), file_state(&enrollment_file));
            }
            other => return Err(format!("unknown op {other}")),
        }
        rows.push(Value::Object(row));
    }
    dump(&Value::Array(rows));
    Ok(())
}

/// The same observable derivation the C# oracle uses (log lines + request
/// count), so a state the log cannot name lands in the same bucket.
fn enroll_outcome(log: &[String], requests: usize) -> &'static str {
    for line in log {
        if line.contains("Approve server at") {
            return "started";
        }
        if line.contains("Server enrolled") {
            return "enrolled";
        }
        if line.contains("approval code expired") {
            return "expired";
        }
        if line.contains("enrollment unavailable") {
            return "unavailable";
        }
    }
    if requests == 0 { "skipped" } else { "pending" }
}

fn callsign(script: &str) -> Result<(), String> {
    let root = read_script(script)?;
    let transport = Scripted::default();
    let mut cache = CallsignCache::new(transport);
    let mut now_ms = root["startMs"].as_i64().ok_or("startMs")?;
    let mut rows = Vec::new();
    for (step, action) in root["actions"]
        .as_array()
        .ok_or("actions missing")?
        .iter()
        .enumerate()
    {
        let op = action["op"].as_str().ok_or("op missing")?;
        cache.transport_mut().sent.clear();
        let mut row = Map::new();
        row.insert("step".into(), json!(step));
        row.insert("op".into(), json!(op));
        match op {
            "respond" => {
                let canned = canned_from(action);
                cache.transport_mut().queue.push_back(canned);
                row.insert("outcome".into(), json!("queued"));
            }
            "tick" => {
                now_ms += action["advanceMs"].as_i64().ok_or("advanceMs")?;
                cache.log.clear();
                let outcome = cache.pump(now_ms);
                row.insert("outcome".into(), json!(cache_outcome(outcome)));
                row.insert(
                    "requests".into(),
                    Value::Array(cache.transport_mut().sent.clone()),
                );
                row.insert(
                    "log".into(),
                    Value::Array(cache.log.iter().map(|line| json!(line)).collect()),
                );
                let state = cache.state();
                row.insert(
                    "snapshot".into(),
                    Value::Array(state.snapshot.into_iter().map(|name| json!(name)).collect()),
                );
                row.insert("lastAttemptMs".into(), opt_i64(state.last_attempt_ms));
            }
            "contains" => {
                let name = action["name"].as_str().ok_or("name")?;
                row.insert("name".into(), json!(name));
                row.insert("contains".into(), json!(cache.contains(name)));
            }
            other => return Err(format!("unknown op {other}")),
        }
        rows.push(Value::Object(row));
    }
    dump(&Value::Array(rows));
    Ok(())
}

fn cache_outcome(outcome: CacheOutcome) -> &'static str {
    match outcome {
        CacheOutcome::Skipped => "skipped",
        CacheOutcome::Refreshed => "refreshed",
        CacheOutcome::StatusKept => "status-kept",
        CacheOutcome::FetchFailed => "fetch-failed",
        CacheOutcome::NullBody => "null-body",
    }
}

// ---------------------------------------------------------------------------
// bench (item 6 — report only)
// ---------------------------------------------------------------------------

/// Counting allocator (the established RS pattern: test/example binaries only,
/// the production crate keeps `#![forbid(unsafe_code)]`).
struct Counting;
static ALLOCS: AtomicUsize = AtomicUsize::new(0);
static BYTES: AtomicUsize = AtomicUsize::new(0);
// SAFETY: allocation/deallocation are forwarded with their original arguments.
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        BYTES.fetch_add(layout.size(), Ordering::Relaxed);
        // SAFETY: forwarded to the system allocator.
        unsafe { System.alloc(layout) }
    }
    unsafe fn alloc_zeroed(&self, layout: Layout) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        BYTES.fetch_add(layout.size(), Ordering::Relaxed);
        // SAFETY: forwarded to the system allocator.
        unsafe { System.alloc_zeroed(layout) }
    }
    unsafe fn realloc(&self, ptr: *mut u8, layout: Layout, size: usize) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        BYTES.fetch_add(size, Ordering::Relaxed);
        // SAFETY: forwarded to the system allocator.
        unsafe { System.realloc(ptr, layout, size) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        // SAFETY: forwarded to the system allocator.
        unsafe { System.dealloc(ptr, layout) }
    }
}
#[global_allocator]
static ALLOCATOR: Counting = Counting;

fn bench(iterations: usize) -> Result<(), String> {
    // A throwaway key generated in-process (xorshift64, top byte masked so
    // the scalar is below the group order) and never leaving the process —
    // no key material is committed anywhere.
    use p256::ecdsa::{SigningKey, signature::hazmat::PrehashSigner as _};
    let mut state = 0x2545_f491_4f6c_dd1d_u64;
    let signing = loop {
        let mut scalar = [0u8; 32];
        for byte in scalar.iter_mut() {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            *byte = state as u8;
        }
        scalar[0] &= 0x7f;
        if let Ok(key) = SigningKey::from_slice(&scalar) {
            break key;
        }
    };
    let public = *signing.verifying_key();
    let now_seconds: i64 = 1_780_000_000;
    let payload = json!({
        "iss": "https://lobby.invalid",
        "aud": "server-bench",
        "sub": "0123456789abcdef0123456789abcdef",
        "callsign": "Bench Pilot",
        "iat": now_seconds,
        "exp": now_seconds + 60,
        "jti": "abcdefabcdefabcdefabcdefabcdefab",
    });
    let payload_text = serde_json::to_string(&payload).map_err(|error| error.to_string())?;
    let payload_b64 = base64url_encode(payload_text.as_bytes());
    let signing_input = format!("{}.{}", token::header(), payload_b64);
    let digest = sha256(signing_input.as_bytes());
    let signature: p256::ecdsa::Signature = signing
        .sign_prehash(&digest)
        .map_err(|error| error.to_string())?;
    let token = format!(
        "{signing_input}.{}",
        base64url_encode(&signature.to_bytes())
    );
    // Warm up.
    for _ in 0..50 {
        let _ = token::verify(
            &token,
            &public,
            "https://lobby.invalid",
            "server-bench",
            now_seconds,
        );
    }
    let allocs_before = ALLOCS.load(Ordering::Relaxed);
    let bytes_before = BYTES.load(Ordering::Relaxed);
    let start = Instant::now();
    let mut accepted = 0;
    for _ in 0..iterations {
        if token::verify(
            &token,
            &public,
            "https://lobby.invalid",
            "server-bench",
            now_seconds,
        )
        .is_some()
        {
            accepted += 1;
        }
    }
    let elapsed = start.elapsed();
    let allocs = ALLOCS.load(Ordering::Relaxed) - allocs_before;
    let bytes = BYTES.load(Ordering::Relaxed) - bytes_before;
    println!(
        "{}",
        json!({
            "accepted": accepted,
            "iterations": iterations,
            "avgNs": elapsed.as_nanos() as f64 / iterations as f64,
            "allocsPerOp": allocs as f64 / iterations as f64,
            "allocatedBytesPerOp": bytes as f64 / iterations as f64,
        })
    );
    Ok(())
}
/// The genuine-lobby proof driver (items 3-4): run the enrollment client
/// against the unchanged `Allegiance.Lobby` on loopback. Prints one JSON line
/// per phase; the harness approves the device grant with a seeded operator
/// session while this process polls.
fn live_enroll(args: &[String]) -> Result<(), String> {
    let url = args.get(1).ok_or("url")?;
    let display_name = args.get(2).ok_or("displayName")?;
    let enroll_file = args.get(3).ok_or("enrollFile")?;
    let timeout_s: u64 = args.get(4).and_then(|v| v.parse().ok()).unwrap_or(60);
    use allegiance_server::service::identity::http::HttpTransport;
    use std::time::{Duration, SystemTime, UNIX_EPOCH};
    let transport =
        HttpTransport::new(url, Duration::from_secs(5)).map_err(|error| format!("{error:?}"))?;
    let mut enroller = Enroller::new(display_name, enroll_file, transport);
    let mut started = false;
    let start = Instant::now();
    loop {
        let now_ms = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_err(|error| error.to_string())?
            .as_millis() as i64;
        let outcome = enroller.pump(now_ms);
        match outcome {
            allegiance_server::service::identity::enroll::Outcome::Enrolled => {
                let state = enroller.state();
                println!(
                    "{}",
                    json!({
                        "phase": "enrolled",
                        "serverId": state.enrollment.as_ref().map(|e| e.server_id.clone()),
                    })
                );
                return Ok(());
            }
            allegiance_server::service::identity::enroll::Outcome::Started if !started => {
                started = true;
                let state = enroller.state();
                println!(
                    "{}",
                    json!({
                        "phase": "started",
                        "userCode": state.authorization.as_ref().map(|a| a.user_code.clone()),
                    })
                );
            }
            allegiance_server::service::identity::enroll::Outcome::Expired => {
                println!("{}", json!({ "phase": "expired" }));
                return Err("the grant expired before approval".into());
            }
            _ => {}
        }
        if start.elapsed().as_secs() > timeout_s {
            return Err("live enrollment timed out".into());
        }
        std::thread::sleep(Duration::from_millis(500));
    }
}
