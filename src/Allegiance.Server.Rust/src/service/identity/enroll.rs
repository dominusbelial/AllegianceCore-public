// The enrollment half of `LobbyHeartbeat.cs` — the device grant/poll flow
// (`EnrollAsync` `:395-437`, `DelayEnrollmentRetry` `:441-448`) and the
// credential file (`:139-144` load, `:421-429` write).
//
// Native classification: none — native's lobby had no device grant; the
// operator approval flow, the five-minute grant, the doubling retry and the
// 0600 credential file are C#-port policy (P808a). The listing half is
// RS-H32. See `docs/parity/rs-h33-identity.csv`.
//
// Error-text parity: the .NET-generated messages (`EnsureSuccessStatusCode`'s
// `HttpRequestException`, `JsonException`) are .NET-specific; the oracle
// normalises them to `$detail` on both sides exactly like RS-H32's
// `ClientOracle` does for the heartbeat's own failures.

use super::http::{Response, Transport};
use std::io::Write;
use std::os::unix::fs::OpenOptionsExt;
use std::path::Path;

/// A parse/type failure — the `JsonException` class the C# catch swallows.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct JsonFailure;

/// `DeviceStartRequest` (`JoinTokens.cs:184`) serialized camelCase by
/// `IdentityJsonContext`.
fn device_start_body(display_name: &str) -> Vec<u8> {
    let mut out = Vec::with_capacity(64 + display_name.len());
    out.extend_from_slice(b"{\"purpose\":\"server\",\"name\":");
    super::super::directory::json::write_string(&mut out, display_name);
    out.extend_from_slice(b"}");
    out
}

/// `DevicePollRequest` (`JoinTokens.cs:187`); a null device code (a malformed
/// grant) serializes as JSON `null`, exactly like the C# record.
fn device_poll_body(device_code: Option<&str>) -> Vec<u8> {
    let mut out = Vec::with_capacity(64);
    out.extend_from_slice(b"{\"deviceCode\":");
    match device_code {
        Some(code) => super::super::directory::json::write_string(&mut out, code),
        None => out.extend_from_slice(b"null"),
    }
    out.extend_from_slice(b"}");
    out
}

/// `DeviceAuthorization` (`JoinTokens.cs:185`); a missing string member binds
/// null exactly like the C# record constructor.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct DeviceAuthorization {
    pub device_code: Option<String>,
    pub user_code: Option<String>,
    pub verification_uri: Option<String>,
    pub expires_in: i64,
    pub interval: i64,
}

/// `DeviceResult` (`JoinTokens.cs:189`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct DeviceResult {
    pub status: Option<String>,
    pub session: Option<String>,
    pub server_id: Option<String>,
    pub server_secret: Option<String>,
}

/// `ServerEnrollment` (`JoinTokens.cs:192`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ServerEnrollment {
    pub server_id: String,
    pub server_secret: String,
}

/// What the enrollment file load decided (`LobbyHeartbeat.cs:141-144`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum EnrollmentLoad {
    /// No file configured or none present — the C# leaves `_enrollment` null.
    Absent,
    /// The credential loaded.
    Loaded(ServerEnrollment),
    /// The JSON literal `null` — the C# `?? throw`
    /// `InvalidOperationException("Invalid server enrollment file")`.
    NullDocument,
    /// Unparseable JSON or a wrong shape — the `JsonException` the
    /// constructor does not catch.
    BadJson,
}

/// Load the enrollment file exactly as the `LobbyHeartbeat` constructor does.
pub fn load_enrollment(path: &str) -> Result<EnrollmentLoad, std::io::Error> {
    if path.is_empty() || !Path::new(path).exists() {
        return Ok(EnrollmentLoad::Absent);
    }
    let text = std::fs::read_to_string(path)?;
    let value: serde_json::Value = match serde_json::from_str(&text) {
        Ok(value) => value,
        Err(_) => return Ok(EnrollmentLoad::BadJson),
    };
    if value.is_null() {
        return Ok(EnrollmentLoad::NullDocument);
    }
    let Some(object) = value.as_object() else {
        return Ok(EnrollmentLoad::BadJson);
    };
    let member = |name: &str| -> Result<Option<String>, JsonFailure> {
        match find_ci(object, name) {
            None | Some(serde_json::Value::Null) => Ok(None),
            Some(serde_json::Value::String(text)) => Ok(Some(text.clone())),
            Some(_) => Err(JsonFailure),
        }
    };
    let server_id = member("serverId").map_err(|_| std::io::Error::other("json"))?;
    let server_secret = member("serverSecret").map_err(|_| std::io::Error::other("json"))?;
    match (server_id, server_secret) {
        (Some(server_id), Some(server_secret)) => Ok(EnrollmentLoad::Loaded(ServerEnrollment {
            server_id,
            server_secret,
        })),
        // C# binds the missing members to null and the record's non-nullable
        // strings stay null; the constructor accepts it (no throw) — the
        // heartbeat then carries null identity members on the register. For
        // the enrollment module that is a loadable-but-empty credential; the
        // dump distinguishes it from a clean load.
        _ => Ok(EnrollmentLoad::BadJson),
    }
}

/// What one enrollment pump decided.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Outcome {
    /// The poll deadline had not arrived — no request, no state change.
    Skipped,
    /// A fresh grant started; the operator must approve it.
    Started,
    /// The grant is still pending approval.
    Pending,
    /// The approval code expired; the grant was dropped and the retry delay
    /// armed.
    Expired,
    /// The grant was approved and the credential file written.
    Enrolled,
    /// A transport/IO/JSON failure armed the doubling retry.
    Unavailable,
    /// The approval came back without the credential pair — no state change
    /// (C# falls through the `is { Status: "approved", .. }` pattern).
    ApprovedIncomplete,
}

impl Outcome {
    pub fn as_str(self) -> &'static str {
        match self {
            Outcome::Skipped => "skipped",
            Outcome::Started => "started",
            Outcome::Pending => "pending",
            Outcome::Expired => "expired",
            Outcome::Enrolled => "enrolled",
            Outcome::Unavailable => "unavailable",
            Outcome::ApprovedIncomplete => "approved-incomplete",
        }
    }
}

/// The observable enrollment state the differential compares.
#[derive(Clone, Debug, PartialEq)]
pub struct State {
    pub authorization: Option<DeviceAuthorization>,
    pub enrollment: Option<ServerEnrollment>,
    pub next_poll_ms: Option<i64>,
    pub retry_delay_minutes: i64,
    /// C# clears `_lastAttempt` on enrollment so the listing publishes
    /// verified status immediately (`:426`); the signal travels in the dump.
    pub publish_immediately: bool,
}

/// The enrollment pump. All scheduling is `now_ms` input; nothing sleeps.
/// `next_poll_ms == None` models `default(DateTimeOffset)` — the first pump
/// always proceeds.
#[derive(Debug)]
pub struct Enroller<T: Transport> {
    display_name: String,
    enrollment_file: String,
    authorization: Option<DeviceAuthorization>,
    enrollment: Option<ServerEnrollment>,
    next_poll_ms: Option<i64>,
    retry_delay_minutes: i64,
    publish_immediately: bool,
    transport: T,
    pub log: Vec<String>,
}

impl<T: Transport> Enroller<T> {
    pub fn new(display_name: &str, enrollment_file: &str, transport: T) -> Self {
        Self::with_enrollment(display_name, enrollment_file, None, transport)
    }

    /// The constructor path (`LobbyHeartbeat.cs:139-144`): the heartbeat is
    /// built around an already-loaded credential when the file exists.
    pub fn with_enrollment(
        display_name: &str,
        enrollment_file: &str,
        enrollment: Option<ServerEnrollment>,
        transport: T,
    ) -> Self {
        Self {
            display_name: display_name.to_owned(),
            enrollment_file: enrollment_file.to_owned(),
            authorization: None,
            enrollment,
            next_poll_ms: None,
            // P808a: five minutes, doubling to at most one hour.
            retry_delay_minutes: 5,
            publish_immediately: false,
            transport,
            log: Vec::new(),
        }
    }

    pub fn transport_mut(&mut self) -> &mut T {
        &mut self.transport
    }

    pub fn transport(&self) -> &T {
        &self.transport
    }

    pub fn state(&self) -> State {
        State {
            authorization: self.authorization.clone(),
            enrollment: self.enrollment.clone(),
            next_poll_ms: self.next_poll_ms,
            retry_delay_minutes: self.retry_delay_minutes,
            publish_immediately: self.publish_immediately,
        }
    }

    /// One `EnrollAsync` cycle (`LobbyHeartbeat.cs:395-437`).
    pub fn pump(&mut self, now_ms: i64) -> Outcome {
        if let Some(next) = self.next_poll_ms
            && next > now_ms
        {
            return Outcome::Skipped;
        }
        self.next_poll_ms = Some(now_ms + 5_000);
        self.publish_immediately = false;
        match self.pump_inner(now_ms) {
            Ok(outcome) => outcome,
            // The catch class (`:435`): HttpRequestException, IOException,
            // JsonException, TaskCanceledException. The .NET-specific message
            // text is normalised to `$detail` by both drivers.
            Err(_) => {
                self.delay_enrollment_retry(now_ms, "enrollment unavailable: $detail");
                Outcome::Unavailable
            }
        }
    }

    fn pump_inner(&mut self, now_ms: i64) -> Result<Outcome, ()> {
        if self.authorization.is_none() {
            let response = self
                .transport
                .post_json(
                    "/api/identity/device",
                    &device_start_body(&self.display_name),
                )
                .map_err(|_| ())?;
            ensure_success(&response)?;
            let authorization = parse_authorization(&response.body).map_err(|_| ())?;
            if let Some(authorization) = authorization {
                self.log.push(format!(
                    "[lobby] Approve server at {}, code {}",
                    authorization.verification_uri.as_deref().unwrap_or(""),
                    authorization.user_code.as_deref().unwrap_or("")
                ));
                self.authorization = Some(authorization);
            }
            return Ok(Outcome::Started);
        }
        let device_code = self
            .authorization
            .as_ref()
            .and_then(|authorization| authorization.device_code.clone());
        let response = self
            .transport
            .post_json(
                "/api/identity/device/poll",
                &device_poll_body(device_code.as_deref()),
            )
            .map_err(|_| ())?;
        ensure_success(&response)?;
        let result = parse_device_result(&response.body).map_err(|_| ())?;
        if result.as_ref().and_then(|result| result.status.as_deref()) == Some("expired") {
            self.authorization = None;
            self.delay_enrollment_retry(
                now_ms,
                "approval code expired; server continues unverified",
            );
            return Ok(Outcome::Expired);
        }
        if let Some(ref result) = result
            && result.status.as_deref() == Some("approved")
            && result.server_id.is_some()
            && result.server_secret.is_some()
        {
            let enrollment = ServerEnrollment {
                server_id: result.server_id.clone().expect("checked"),
                server_secret: result.server_secret.clone().expect("checked"),
            };
            self.write_credential_file(&enrollment)?;
            self.log
                .push(format!("[lobby] Server enrolled: {}", enrollment.server_id));
            self.enrollment = Some(enrollment);
            self.publish_immediately = true;
            return Ok(Outcome::Enrolled);
        }
        if result.is_some_and(|result| result.status.as_deref() == Some("approved")) {
            return Ok(Outcome::ApprovedIncomplete);
        }
        Ok(Outcome::Pending)
    }

    /// Write the credential file (`:421-429`): `FileMode.CreateNew` (an
    /// existing file is an `IOException` the catch turns into the retry),
    /// owner-read/write-only on Unix, camelCase `ServerEnrollment` JSON.
    fn write_credential_file(&self, enrollment: &ServerEnrollment) -> Result<(), ()> {
        let path = Path::new(&self.enrollment_file);
        if let Some(parent) = path.parent()
            && !parent.as_os_str().is_empty()
        {
            std::fs::create_dir_all(parent).map_err(|_| ())?;
        }
        let mut file = std::fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .mode(0o600)
            .open(path)
            .map_err(|_| ())?;
        let mut body = Vec::with_capacity(128);
        body.push(b'{');
        super::super::directory::json::write_field(&mut body, "serverId", &enrollment.server_id);
        body.push(b',');
        super::super::directory::json::write_field(
            &mut body,
            "serverSecret",
            &enrollment.server_secret,
        );
        body.push(b'}');
        file.write_all(&body).map_err(|_| ())?;
        Ok(())
    }

    /// `DelayEnrollmentRetry` (`:441-448`): arm the next poll at the current
    /// delay, log, then double the delay up to one hour.
    fn delay_enrollment_retry(&mut self, now_ms: i64, reason: &str) {
        self.next_poll_ms = Some(now_ms + self.retry_delay_minutes * 60_000);
        self.log.push(format!(
            "[lobby] {reason}; enrollment retries in {} minutes.",
            self.retry_delay_minutes
        ));
        self.retry_delay_minutes = 60.min(self.retry_delay_minutes * 2);
    }
}

/// `EnsureSuccessStatusCode`: a non-2xx status is the `HttpRequestException`
/// the catch reports.
fn ensure_success(response: &Response) -> Result<(), ()> {
    if (200..300).contains(&response.status) {
        Ok(())
    } else {
        Err(())
    }
}

fn parse_authorization(body: &[u8]) -> Result<Option<DeviceAuthorization>, JsonFailure> {
    let value: serde_json::Value = serde_json::from_slice(body).map_err(|_| JsonFailure)?;
    if value.is_null() {
        return Ok(None);
    }
    let object = value.as_object().ok_or(JsonFailure)?;
    let text = |name: &str| -> Result<Option<String>, JsonFailure> {
        match find_ci(object, name) {
            None | Some(serde_json::Value::Null) => Ok(None),
            Some(serde_json::Value::String(text)) => Ok(Some(text.clone())),
            Some(_) => Err(JsonFailure),
        }
    };
    let number = |name: &str| -> Result<i64, JsonFailure> {
        match find_ci(object, name) {
            None => Ok(0),
            Some(serde_json::Value::Number(number)) if number.is_i64() => {
                Ok(number.as_i64().expect("i64"))
            }
            Some(serde_json::Value::Number(number)) if number.is_u64() => number
                .as_u64()
                .and_then(|v| i64::try_from(v).ok())
                .ok_or(JsonFailure),
            Some(_) => Err(JsonFailure),
        }
    };
    Ok(Some(DeviceAuthorization {
        device_code: text("deviceCode")?,
        user_code: text("userCode")?,
        verification_uri: text("verificationUri")?,
        expires_in: number("expiresIn")?,
        interval: number("interval")?,
    }))
}

fn parse_device_result(body: &[u8]) -> Result<Option<DeviceResult>, JsonFailure> {
    let value: serde_json::Value = serde_json::from_slice(body).map_err(|_| JsonFailure)?;
    if value.is_null() {
        return Ok(None);
    }
    let object = value.as_object().ok_or(JsonFailure)?;
    let text = |name: &str| -> Result<Option<String>, JsonFailure> {
        match find_ci(object, name) {
            None | Some(serde_json::Value::Null) => Ok(None),
            Some(serde_json::Value::String(text)) => Ok(Some(text.clone())),
            Some(_) => Err(JsonFailure),
        }
    };
    Ok(Some(DeviceResult {
        status: text("status")?,
        session: text("session")?,
        server_id: text("serverId")?,
        server_secret: text("serverSecret")?,
    }))
}

fn find_ci<'a>(
    object: &'a serde_json::Map<String, serde_json::Value>,
    name: &str,
) -> Option<&'a serde_json::Value> {
    object.get(name).or_else(|| {
        object
            .iter()
            .find(|(key, _)| key.eq_ignore_ascii_case(name))
            .map(|(_, value)| value)
    })
}
