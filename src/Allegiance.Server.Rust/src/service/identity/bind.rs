// The logon identity binding — the port of `Server.Identity.cs` (`BindIdentity`
// `:88-117`, `ValidateIdentityConfiguration` `:78-86`, `IdentityWelcome`
// `:124`) and its replay cache `_consumedIdentityTokens`.
//
// Native classification: the USEAUTH branch native took trusts the issuer,
// validates current entitlement and binds the canonical name/account ID
// (`FedSrv/FedSrv.CPP:5834-5878`); the modern JWT path, the audience check,
// the +5 s clock skew, the replay cache and the anonymous/guest permission are
// C#-port policy (no native counterpart — native's ticket service predates
// all of it). See `docs/parity/rs-h33-identity.csv`.

use super::crypto::{Curve, KeyLoadError, PublicPoint, load_public_key};
use super::token::{JoinIdentity, MAX_TOKEN_LENGTH, verify};
use std::collections::BTreeMap;
use std::path::Path;

/// `ServerIdentityConfig` (`Server.Identity.cs:11-16`).
#[derive(Clone, Debug, Default)]
pub struct IdentityConfig {
    pub issuer: String,
    pub public_key_file: String,
    pub audience: String,
    pub allow_anonymous: bool,
}

/// The two config blocks `ValidateIdentityConfiguration` reads: the identity
/// block and the lobby block's enrollment file.
#[derive(Clone, Debug, Default)]
pub struct Config {
    pub identity: Option<IdentityConfig>,
    pub enrollment_file: String,
}

/// `string.IsNullOrWhiteSpace` (`Server.Identity.cs:81-84`).
fn is_blank(value: &str) -> bool {
    value.trim().is_empty()
}

/// The configuration refusals, by the exact exception the C# throws
/// (`InvalidDataException` with its message; the key import's
/// `CryptographicException` propagates uncaught).
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ConfigError {
    InvalidData(&'static str),
    KeyLoad(KeyLoadError),
    NotP256,
    /// `File.ReadAllText` on a missing file: .NET's `FileNotFoundException`
    /// (an `IOException`) — uncaught by `ValidateIdentityConfiguration`.
    KeyFileMissing,
}

/// `Server.ValidateIdentityConfiguration` (`Server.Identity.cs:78-86`):
/// enrollment requires pinned identity configuration; issuer, publicKeyFile
/// and audience (or enrollmentFile) are required; the pinned key must load
/// and report a 256-bit key size.
pub fn validate(config: &Config) -> Result<(), ConfigError> {
    if !config.enrollment_file.is_empty() && config.identity.is_none() {
        return Err(ConfigError::InvalidData(
            "Server enrollment requires pinned identity configuration",
        ));
    }
    let Some(identity) = &config.identity else {
        return Ok(());
    };
    if is_blank(&identity.issuer)
        || is_blank(&identity.public_key_file)
        || (is_blank(&identity.audience) && is_blank(&config.enrollment_file))
    {
        return Err(ConfigError::InvalidData(
            "Identity requires issuer, publicKeyFile and audience (or enrollmentFile)",
        ));
    }
    let key = match std::fs::read_to_string(&identity.public_key_file) {
        Ok(text) => text,
        Err(_) => return Err(ConfigError::KeyFileMissing),
    };
    match load_public_key(&key) {
        Ok(point) => {
            // `key.KeySize != 256` — secp256k1 also reports 256 and passes
            // this check in C# (it only ever fails at verification).
            match point.curve {
                Curve::P256 | Curve::Other(256) => Ok(()),
                Curve::Other(_) => Err(ConfigError::NotP256),
            }
        }
        Err(error) => Err(ConfigError::KeyLoad(error)),
    }
}

/// The replay cache `_consumedIdentityTokens` (`Server.Identity.cs:44`):
/// token `jti` -> its `exp` second, insertion-ordered. C# gives it no
/// capacity bound; the only eviction is the expiry prune every verified bind
/// performs (`:107-108`: entries with `exp <= now` are removed before the
/// `TryAdd`), and a repeated `jti` is refused without touching the stored
/// expiry.
#[derive(Clone, Debug, Default)]
pub struct ReplayCache {
    entries: BTreeMap<String, i64>,
}

impl ReplayCache {
    /// The observable cache state (sorted by jti for the canonical dump).
    pub fn state(&self) -> Vec<(String, i64)> {
        self.entries
            .iter()
            .map(|(key, value)| (key.clone(), *value))
            .collect()
    }

    fn prune(&mut self, now_seconds: i64) {
        self.entries.retain(|_, exp| *exp > now_seconds);
    }

    fn try_add(&mut self, jti: &str, exp: i64) -> bool {
        if self.entries.contains_key(jti) {
            return false;
        }
        self.entries.insert(jti.to_owned(), exp);
        true
    }
}

/// One peer's bookkeeping: the verified identity and the bound character name.
#[derive(Clone, Debug)]
pub struct PeerIdentity {
    pub claims: JoinIdentity,
    pub character_name: String,
}

/// The logon binder: config + replay cache + the per-peer identity store
/// (`_peerIdentities`). The key file is re-read on every bind exactly like
/// C# (`Server.Identity.cs:104`: `File.ReadAllText` inside the method), so an
/// operator key rotation takes effect on the next logon with no restart.
#[derive(Clone, Debug, Default)]
pub struct IdentityBinder {
    pub config: Config,
    pub replay: ReplayCache,
    pub peers: BTreeMap<u32, PeerIdentity>,
    /// The log lines the C# path writes (it writes none on this path; the
    /// refusals travel in the `failure` string).
    pub log: Vec<String>,
}

/// The refusal messages, verbatim from `Server.Identity.cs`.
pub const FAILURE_INVALID: &str = "invalid or expired lobby join token";
pub const FAILURE_SIGN_IN_REQUIRED: &str = "this server requires lobby sign-in";
pub const FAILURE_ALREADY_USED: &str = "lobby join token already used";

/// What one `BindIdentity` call decided.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Verdict {
    /// No identity config: standalone, the opaque legacy ticket is ignored
    /// (`Server.Identity.cs:92`).
    Standalone,
    /// No ticket presented; `allow_anonymous` decided (`:93-97`).
    Anonymous { accepted: bool },
    /// The token bound (`:110-113`).
    Verified,
    /// A refusal; the field carries the C# `failure` string.
    Denied {
        failure: String,
        reason: DenialReason,
    },
}

/// The named refusal classes the dump reports beside the C# failure text.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DenialReason {
    /// The token exceeded the length cap before any parsing (`:98`).
    TooLong,
    /// The audience could not be resolved (`:100-103`).
    AudienceUnresolved,
    /// The enrollment or key file could not be read/parsed (`:105`, `:116`).
    KeyOrFileError,
    /// `JoinTokens.Verify` returned null (`:106`).
    TokenInvalid,
    /// The jti was already consumed (`:109`).
    Replay,
}

impl IdentityBinder {
    /// `Server.BindIdentity` (`Server.Identity.cs:88-117`). `now_ms` is the
    /// injected clock's `DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()`;
    /// `ticket` is `LogonRequest.ZoneTicket` (absent or empty on a guest
    /// logon).
    pub fn bind(
        &mut self,
        peer: u32,
        ticket: Option<&[u8]>,
        now_ms: i64,
    ) -> (Verdict, String, Option<JoinIdentity>) {
        // C# seeds `failure` before any branch; the value survives into the
        // accepted cases where no caller reads it.
        let mut failure = FAILURE_INVALID.to_owned();
        let Some(identity) = self.config.identity.clone() else {
            return (Verdict::Standalone, failure, None);
        };
        let ticket = match ticket {
            Some(ticket) if !ticket.is_empty() => ticket,
            _ => {
                failure = FAILURE_SIGN_IN_REQUIRED.to_owned();
                return (
                    Verdict::Anonymous {
                        accepted: identity.allow_anonymous,
                    },
                    failure,
                    None,
                );
            }
        };
        if ticket.len() > MAX_TOKEN_LENGTH {
            return (
                Verdict::Denied {
                    failure: failure.clone(),
                    reason: DenialReason::TooLong,
                },
                failure,
                None,
            );
        }
        // The audience falls back to the enrollment file's serverId when the
        // config leaves it empty (`:100-103`).
        let mut audience = identity.audience.clone();
        if audience.is_empty()
            && !self.config.enrollment_file.is_empty()
            && Path::new(&self.config.enrollment_file).exists()
        {
            match read_enrollment(&self.config.enrollment_file) {
                Ok(enrollment) => audience = enrollment.unwrap_or_default(),
                Err(_) => {
                    return (
                        Verdict::Denied {
                            failure: failure.clone(),
                            reason: DenialReason::KeyOrFileError,
                        },
                        failure,
                        None,
                    );
                }
            }
        }
        if audience.is_empty() {
            return (
                Verdict::Denied {
                    failure: failure.clone(),
                    reason: DenialReason::AudienceUnresolved,
                },
                failure,
                None,
            );
        }
        // The key is re-read per bind (`:104`) — a changed file takes effect
        // immediately (the "reopen after change" behaviour the brief tracks).
        let key_text = match std::fs::read_to_string(&identity.public_key_file) {
            Ok(text) => text,
            Err(_) => {
                return (
                    Verdict::Denied {
                        failure: failure.clone(),
                        reason: DenialReason::KeyOrFileError,
                    },
                    failure,
                    None,
                );
            }
        };
        let point: PublicPoint = match load_public_key(&key_text) {
            Ok(point) => point,
            Err(_) => {
                return (
                    Verdict::Denied {
                        failure: failure.clone(),
                        reason: DenialReason::KeyOrFileError,
                    },
                    failure,
                    None,
                );
            }
        };
        // C# imports the key and the ES256 verification simply fails
        // (claims null) — a wrong-curve key is a token refusal, not a
        // key-load refusal (`Server.Identity.cs:104-106,116`). Only the
        // P-256 key carries a verifying key; every other curve is refused
        // here with the same verdict.
        let Some(key) = point.key.as_ref() else {
            return (
                Verdict::Denied {
                    failure: failure.clone(),
                    reason: DenialReason::TokenInvalid,
                },
                failure,
                None,
            );
        };
        let now_seconds = now_ms.div_euclid(1000);
        let token = String::from_utf8_lossy(ticket);
        let claims = match verify(
            token.as_ref(),
            key,
            &identity.issuer,
            &audience,
            now_seconds,
        ) {
            Some(claims) => claims,
            None => {
                return (
                    Verdict::Denied {
                        failure: failure.clone(),
                        reason: DenialReason::TokenInvalid,
                    },
                    failure,
                    None,
                );
            }
        };
        // Expired consumptions are pruned before the fresh add (`:107-109`).
        self.replay.prune(now_seconds);
        if !self.replay.try_add(&claims.jti, claims.exp) {
            failure = FAILURE_ALREADY_USED.to_owned();
            return (
                Verdict::Denied {
                    failure: failure.clone(),
                    reason: DenialReason::Replay,
                },
                failure,
                None,
            );
        }
        // LOGONACK carries the canonical callsign as the peer's name
        // (`:111-112`, `IdentityWelcome` `:124`).
        self.peers.insert(
            peer,
            PeerIdentity {
                character_name: claims.callsign.clone(),
                claims: claims.clone(),
            },
        );
        (Verdict::Verified, failure, Some(claims))
    }
}

/// `Server.IdentityWelcome` (`Server.Identity.cs:124`): the accepted name, or
/// the empty string.
pub fn identity_welcome(name: Option<&str>) -> String {
    name.unwrap_or("").to_owned()
}

/// Read the enrollment file's `ServerId` (`Server.Identity.cs:105-106` via
/// `IdentityJsonContext.Default.ServerEnrollment`). `Ok(None)` is the C#
/// `?? ""` when the JSON is the literal `null`; `Err` is the
/// `IOException`/`JsonException` the catch swallows into a refusal.
pub fn read_enrollment(path: &str) -> Result<Option<String>, EnrollmentReadError> {
    let text = std::fs::read_to_string(path).map_err(|_| EnrollmentReadError)?;
    let value: serde_json::Value = serde_json::from_str(&text).map_err(|_| EnrollmentReadError)?;
    // The literal `null` binds the C# `?? ""` (a null ServerEnrollment).
    if value.is_null() {
        return Ok(None);
    }
    let object = value.as_object().ok_or(EnrollmentReadError)?;
    let server_id = object.get("serverId").or_else(|| {
        object
            .iter()
            .find(|(key, _)| key.eq_ignore_ascii_case("serverid"))
            .map(|(_, value)| value)
    });
    match server_id {
        None | Some(serde_json::Value::Null) => Ok(None),
        Some(serde_json::Value::String(id)) => Ok(Some(id.clone())),
        Some(_) => Err(EnrollmentReadError),
    }
}

/// The swallowed `IOException`/`JsonException` class.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct EnrollmentReadError;
