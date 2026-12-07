// Join-token rules — the port of `Allegiance.Core/Identity/JoinTokens.cs`
// (payload layout, signature, audience, expiry and clock-skew rules, the
// seatable-callsign rule and the shared skeleton key). Native used a different
// auth service (the opaque zone ticket of `FedSrv/FedSrv.CPP:5824-5904`);
// every rule below is C#-port policy, cited per function.
//
// `tools/rs-identity-oracle/check.py` replays the same token scripts through
// the unchanged `JoinTokens.Verify` and this port and compares the canonical
// dumps byte for byte.

use super::crypto::{ecdsa_verify, from_base64url, sha256};
use p256::ecdsa::VerifyingKey;

/// `JoinTokens.LifetimeSeconds` (`JoinTokens.cs:26`).
pub const LIFETIME_SECONDS: i64 = 60;

/// `JoinTokens.MaxTokenLength` (`JoinTokens.cs:46`) — 5728 bytes.
pub const MAX_TOKEN_LENGTH: usize = 5728;

/// `JoinTokens.MaxCallsignLength` (`JoinTokens.cs:60`) — 24 characters.
pub const MAX_CALLSIGN_LENGTH: usize = 24;

/// `JoinTokens.MaxSquadsPerToken` (`JoinTokens.cs:37`) — 16 memberships.
pub const MAX_SQUADS_PER_TOKEN: usize = 16;

/// The fixed JWT header `JoinTokens.Header` (`JoinTokens.cs:25`):
/// base64url of `{"alg":"ES256","typ":"JWT"}`.
pub fn header() -> String {
    use super::crypto::base64url_encode;
    base64url_encode(b"{\"alg\":\"ES256\",\"typ\":\"JWT\"}")
}

/// A squad membership riding the join token (P820b, `SquadClaim`). `id`/`name`
/// bind `null` when the member is missing (the C# record's non-nullable
/// strings still receive null from the source-generated reader).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SquadClaim {
    pub id: Option<String>,
    pub name: Option<String>,
    pub can_lead: bool,
}

/// The verified claims (`JoinIdentity`, `JoinTokens.cs:16-17`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct JoinIdentity {
    pub iss: String,
    pub aud: String,
    pub sub: String,
    pub callsign: String,
    pub iat: i64,
    pub exp: i64,
    pub jti: String,
    pub squads: Option<Vec<SquadClaim>>,
}

/// The length `char.Length` reports: UTF-16 code units (`JoinTokens` counts
/// C# `char`s, so astral characters count twice).
pub fn utf16_len(value: &str) -> usize {
    value.chars().map(char::len_utf16).sum()
}

/// `JoinTokens.IsSeatableCallsign` (`JoinTokens.cs:104-107`): 1–24 UTF-16
/// units, printable Latin-1 (U+0020..U+00FF), no C0/C1 control, no leading or
/// trailing space. The C1 window inside the Latin-1 range is exactly
/// U+007F..U+009F (`char.IsControl`).
pub fn is_seatable_callsign(name: &str) -> bool {
    let length = utf16_len(name);
    if !(1..=MAX_CALLSIGN_LENGTH).contains(&length) {
        return false;
    }
    let first = name.chars().next().expect("length >= 1");
    let last = name.chars().next_back().expect("length >= 1");
    if first == ' ' || last == ' ' {
        return false;
    }
    name.chars()
        .all(|c| matches!(c as u32, 0x20..=0xff) && !(0x7f..=0x9f).contains(&(c as u32)))
}

/// `JoinTokens.ValidCallsign` (`JoinTokens.cs:86-91`) — the registration rule
/// (stricter than seatable: no `Format` characters such as the soft hyphen,
/// no whitespace other than the ordinary space). Inside the Latin-1 range the
/// extra refusals are exactly U+007F..U+009F (control), U+00AD (format) and
/// U+00A0 (no-break space).
pub fn valid_callsign(name: &str) -> bool {
    let length = utf16_len(name);
    if !(1..=MAX_CALLSIGN_LENGTH).contains(&length) {
        return false;
    }
    let first = name.chars().next().expect("length >= 1");
    let last = name.chars().next_back().expect("length >= 1");
    if first == ' ' || last == ' ' {
        return false;
    }
    name.chars().all(|c| {
        let code = c as u32;
        matches!(code, 0x20..=0xff)
            && !(0x7f..=0x9f).contains(&code)
            && code != 0xad
            && (c == ' ' || code != 0xa0)
    })
}

/// `char.IsWhiteSpace` over the Unicode whitespace set (.NET 10 / Unicode 15).
fn char_is_whitespace(c: char) -> bool {
    matches!(c as u32,
        0x09..=0x0d | 0x20 | 0x85 | 0xa0 | 0x1680 | 0x2000..=0x200a
        | 0x2028 | 0x2029 | 0x202f | 0x205f | 0x3000)
}

/// `char.IsControl` (categories Cc: U+0000..U+001F and U+007F..U+009F).
fn char_is_control(c: char) -> bool {
    matches!(c as u32, 0x00..=0x1f | 0x7f..=0x9f)
}

/// `UnicodeCategory.Format` (category Cf) over the ranges that exist in .NET
/// 10's Unicode data. The skeleton only ever sees lobby-registered names; the
/// set covers every Cf code point through U+FFFF plus the tag/sura blocks.
fn char_is_format(c: char) -> bool {
    matches!(c as u32,
        0xad | 0x600..=0x605 | 0x61c | 0x6dd | 0x70f | 0x890..=0x891 | 0x8e2
        | 0x200b..=0x200f | 0x202a..=0x202e | 0x2060..=0x2064 | 0x2066..=0x206f
        | 0xfeff | 0xfff9..=0xfffb | 0x110bd | 0x110cd | 0x1bca0..=0x1bca3
        | 0x1d173 | 0x1d174..=0x1d17a | 0xe0001 | 0xe0020..=0xe007f)
}

/// `JoinTokens.CallsignSkeleton` (`JoinTokens.cs:143-166`): the shared
/// uniqueness key — strip invisibles (controls and `Format`), collapse any
/// whitespace run to one ordinary space (only after the first kept character),
/// trim the ends and case-fold with `ToUpperInvariant`.
pub fn callsign_skeleton(name: &str) -> String {
    if name.is_empty() {
        return String::new();
    }
    let mut skeleton = String::with_capacity(name.len());
    let mut pending_space = false;
    for c in name.chars() {
        if char_is_whitespace(c) {
            // Any whitespace reads as a word break — but only between words.
            pending_space = !skeleton.is_empty();
            continue;
        }
        if char_is_control(c) || char_is_format(c) {
            continue;
        }
        if pending_space {
            skeleton.push(' ');
            pending_space = false;
        }
        skeleton.push(c);
    }
    skeleton
        .chars()
        .flat_map(|c| {
            // `ToUpperInvariant` applies the SpecialCasing expansions Rust's
            // char-level uppercasing does not: the sharp s folds to SS (the
            // ligatures and final sigma Rust already expands).
            if c == '\u{00df}' {
                "SS".chars().collect::<Vec<char>>().into_iter()
            } else {
                c.to_uppercase().collect::<Vec<char>>().into_iter()
            }
        })
        .collect()
}

/// `Encoding.ASCII.GetBytes`: every non-ASCII code unit becomes `?` (the C#
/// path signs and verifies the ASCII projection of the token text).
fn ascii_bytes(text: &str) -> Vec<u8> {
    text.chars()
        .map(|c| u8::try_from(c).unwrap_or(b'?'))
        .collect()
}

/// `Guid.TryParseExact(value, "N")` (`JoinTokens.cs:167-168`): exactly 32
/// hexadecimal characters, either case.
fn is_guid_n(value: &str) -> bool {
    value.len() == 32 && value.bytes().all(|b| b.is_ascii_hexdigit())
}

/// `JoinTokens.Verify` (`JoinTokens.cs:150-173`) exactly: length cap, the
/// fixed header, the 64-byte fixed-field signature over the ASCII
/// `header.payload`, then the claim rules — issuer, audience, `exp > now`,
/// the +5-second clock-skew allowance on `iat`, `exp > iat`, the 60-second
/// lifetime window, the seatable callsign and the two "N"-format GUIDs.
/// Every failure is the single `null` verdict the C# method returns (the
/// refusal *classes* the server observes come from `bind`, below).
///
/// `point` is the loaded P-256 verifying key (RS-H33b: the `p256` crate's
/// `VerifyingKey`); `now_seconds` is the injected clock's
/// `ToUnixTimeSeconds()`.
pub fn verify(
    token: &str,
    point: &VerifyingKey,
    issuer: &str,
    audience: &str,
    now_seconds: i64,
) -> Option<JoinIdentity> {
    if utf16_len(token) > MAX_TOKEN_LENGTH {
        return None;
    }
    let parts: Vec<&str> = token.split('.').collect();
    if parts.len() != 3 || parts[0] != header() {
        return None;
    }
    let signature = from_base64url(parts[2])?;
    if signature.len() != 64 {
        return None;
    }
    let mut input = String::with_capacity(parts[0].len() + 1 + parts[1].len());
    input.push_str(parts[0]);
    input.push('.');
    input.push_str(parts[1]);
    let digest = sha256(&ascii_bytes(&input));
    let signature64: &[u8; 64] = signature.as_slice().try_into().ok()?;
    if !ecdsa_verify(point, &digest, signature64) {
        return None;
    }
    let payload = from_base64url(parts[1])?;
    let claims = parse_claims(&payload)?;
    let seconds = now_seconds;
    if claims.iss.as_deref() != Some(issuer)
        || claims.aud.as_deref() != Some(audience)
        || claims.exp <= seconds
        || claims.iat > seconds.wrapping_add(5)
        || claims.exp <= claims.iat
        || claims.exp.wrapping_sub(claims.iat) > LIFETIME_SECONDS
        || claims
            .callsign
            .as_deref()
            .is_none_or(|c| !is_seatable_callsign(c))
        || claims.sub.as_deref().is_none_or(|s| !is_guid_n(s))
        || claims.jti.as_deref().is_none_or(|s| !is_guid_n(s))
    {
        return None;
    }
    Some(JoinIdentity {
        iss: claims.iss?,
        aud: claims.aud?,
        sub: claims.sub?,
        callsign: claims.callsign?,
        iat: claims.iat,
        exp: claims.exp,
        jti: claims.jti?,
        squads: claims.squads,
    })
}

/// The deserialized claims with the C# record-binding defaults: a missing
/// string member binds `null`, a missing `long` binds 0, a wrong-typed member
/// is the `JsonException` the whole verify catches.
struct RawClaims {
    iss: Option<String>,
    aud: Option<String>,
    sub: Option<String>,
    callsign: Option<String>,
    iat: i64,
    exp: i64,
    jti: Option<String>,
    squads: Option<Vec<SquadClaim>>,
}

/// Parse the payload exactly as the source-generated `IdentityJsonContext`
/// does: camelCase member names matched case-insensitively, unknown members
/// ignored, `null`/missing optional members at their defaults.
fn parse_claims(payload: &[u8]) -> Option<RawClaims> {
    let value: serde_json::Value = serde_json::from_slice(payload).ok()?;
    let object = value.as_object()?;
    let text = |name: &str| -> Option<Option<String>> {
        // A missing member binds null exactly like an explicit null (the C#
        // record's constructor parameters receive the default).
        match find_ci(object, name) {
            None | Some(serde_json::Value::Null) => Some(None),
            Some(serde_json::Value::String(text)) => Some(Some(text.clone())),
            _ => None, // JsonException: the whole Verify returns null
        }
    };
    let number = |name: &str| -> Option<i64> {
        match find_ci(object, name) {
            None => Some(0),
            Some(serde_json::Value::Number(number)) if number.is_i64() => number.as_i64(),
            Some(serde_json::Value::Number(number)) if number.is_u64() => {
                number.as_u64().and_then(|v| i64::try_from(v).ok())
            }
            // Floats, strings, bools, null and out-of-range values are all
            // JsonExceptions for a `long` member.
            Some(_) => None,
        }
    };
    let mut out = RawClaims {
        iss: text("iss")?,
        aud: text("aud")?,
        sub: text("sub")?,
        callsign: text("callsign")?,
        iat: number("iat")?,
        exp: number("exp")?,
        jti: text("jti")?,
        squads: None,
    };
    if let Some(serde_json::Value::Array(members)) = find_ci(object, "squads") {
        let mut squads = Vec::new();
        for member in members {
            let item = member.as_object()?;
            let id = match find_ci(item, "id") {
                None | Some(serde_json::Value::Null) => None,
                Some(serde_json::Value::String(id)) => Some(id.clone()),
                Some(_) => return None,
            };
            let name = match find_ci(item, "name") {
                None | Some(serde_json::Value::Null) => None,
                Some(serde_json::Value::String(name)) => Some(name.clone()),
                Some(_) => return None,
            };
            let can_lead = match find_ci(item, "canLead") {
                None => false,
                Some(serde_json::Value::Bool(flag)) => *flag,
                Some(_) => return None,
            };
            squads.push(SquadClaim { id, name, can_lead });
        }
        out.squads = Some(squads);
    } else if let Some(other) = find_ci(object, "squads")
        && !other.is_null()
    {
        return None;
    }
    Some(out)
}

/// Case-insensitive member lookup (the context's
/// `PropertyNameCaseInsensitive = true`).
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
