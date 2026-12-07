//! The admission policy gates that are pure functions —
//! `Server.Dispatch.cs:138-152`, `:2751-2794`.
//!
//! * **Name policy** (`HasIllegalName`, `:2535-2542`): native's
//!   `c_cbName = c_cbNameDB + 1 = 25` (24 usable characters) and the boot when
//!   no NUL falls inside it (`FedSrv/FedSrv.CPP:5817-5818`,
//!   `_Utility/Utility.h:60,64`); the control/format-character rejection is
//!   port hardening (P654/H-28).
//! * **File-set CRC** (`FileListCrc.IsAccepted`, `src/Allegiance.Core/FileListCrc.cs:84-90`):
//!   native compares `LOGONREQ.crcFileList` with the lobby's list and answers
//!   `AUTO_UPDATE_INFO` on a mismatch (`lobby/client.cpp:272-281`); the
//!   server-side gate is the port's (P871).
//! * **Minimum client version** (`CheckClientVersion`, `:2778-2794`):
//!   `UpdateVersionGate.IsTooOld` = `IsNewer(minimum, installed)` =
//!   `Version.TryParse` both sides and compare strictly. Native's version gate
//!   lived at the lobby (`lobby/client.cpp:290-309` verLobby NACK); enforcing
//!   it at the game logon is port policy (P894 / LOB-0020/0026).

/// `HasIllegalName` (`Server.Dispatch.cs:2535-2542`): longer than 24 chars, or
/// any control/Unicode-`Format` character.
pub fn illegal_name(name: &str) -> bool {
    if name.chars().count() > 24 {
        return true;
    }
    // C# iterates UTF-16 code units; a supplementary-plane character is two
    // units there and one `char` here, but neither can be a control or Format
    // code point, so the predicate is identical.
    name.chars()
        .any(|c| c.is_control() || is_format_category(c))
}

/// `char.GetUnicodeCategory(c) == UnicodeCategory.Format` (`Cf`): the
/// zero-width/joiner/bidi-marks block. Enumerated explicitly (the crate carries
/// no Unicode-category crate; `char::is_control` covers `Cc`).
fn is_format_category(c: char) -> bool {
    matches!(c,
        '\u{00AD}' | '\u{0600}'..='\u{0605}' | '\u{061C}' | '\u{06DD}' | '\u{070F}'
        | '\u{0890}' | '\u{0891}' | '\u{08E2}' | '\u{180E}' | '\u{200B}'..='\u{200F}'
        | '\u{202A}'..='\u{202E}' | '\u{2060}'..='\u{2064}' | '\u{2066}'..='\u{206F}'
        | '\u{FEFF}' | '\u{FFF9}'..='\u{FFFB}' | '\u{110BD}' | '\u{110CD}'
        | '\u{13430}'..='\u{1343F}' | '\u{1BCA0}'..='\u{1BCA3}' | '\u{1D173}'..='\u{1D17A}'
        | '\u{E0001}' | '\u{E0020}'..='\u{E007F}')
}

/// `FileListCrc.IsAccepted` (`FileListCrc.cs:84-90`).
pub fn file_list_accepted(presented: i32, required: bool, expected: Option<i32>) -> bool {
    if !required {
        return true;
    }
    if presented == FILE_LIST_UNKNOWN {
        return false;
    }
    match expected {
        None => true,
        Some(wanted) => presented == wanted,
    }
}

/// Native's "checks disabled" value (`FileListCrc.Unknown`).
pub const FILE_LIST_UNKNOWN: i32 = 0;

/// The C# refusal text of `CheckFileList` (`:2754-2763`).
pub fn file_list_failure(presented: i32) -> &'static str {
    if presented == FILE_LIST_UNKNOWN {
        "your client did not report its game file set — update the client and reconnect"
    } else {
        "your game files do not match this server's release — update the client and reconnect"
    }
}

/// `UpdateVersionGate.IsTooOld(installed, minimum)`.
pub fn client_too_old(installed: Option<&str>, minimum: &str) -> bool {
    // IsNewer(minimum, installed)
    match (parse_version(minimum), installed.and_then(parse_version)) {
        (Some(candidate), Some(current)) => candidate > current,
        _ => false,
    }
}

/// `CheckClientVersion` (`:2778-2794`) — the two refusal texts, verbatim.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum VersionGate {
    Accepted,
    /// No version reported while a minimum is configured.
    Missing,
    /// Older than the minimum (or unparsable on either side).
    TooOld,
}

pub fn check_client_version(reported: Option<&str>, minimum: Option<&str>) -> VersionGate {
    let Some(minimum) = minimum else {
        return VersionGate::Accepted;
    };
    let Some(reported) = reported.filter(|value| !value.trim().is_empty()) else {
        return VersionGate::Missing;
    };
    if client_too_old(Some(reported), minimum) {
        VersionGate::TooOld
    } else {
        VersionGate::Accepted
    }
}

/// The C# failure string for a `Missing`/`TooOld` verdict.
pub fn version_failure(gate: VersionGate, reported: Option<&str>, minimum: &str) -> String {
    match gate {
        VersionGate::Missing => format!(
            "this server requires client {minimum} or newer and your client did not report a version — update the client and reconnect; the lobby's update feed installs it"
        ),
        VersionGate::TooOld => format!(
            "your client ({}) is older than this server's minimum ({minimum}) — update the client and reconnect; the lobby's update feed installs it",
            reported.unwrap_or("")
        ),
        VersionGate::Accepted => String::new(),
    }
}

/// `System.Version.TryParse(text?.TrimStart('v', 'V'))` — 2..4 numeric
/// components, each a non-negative `i32`, surrounding ASCII whitespace
/// tolerated. Missing build/revision compare as -1 (the .NET default).
fn parse_version(text: &str) -> Option<[i64; 4]> {
    let trimmed = text.trim_start_matches(['v', 'V']);
    let mut parts = trimmed.split('.');
    let mut values = [-1i64; 4];
    let mut count = 0;
    for part in &mut parts {
        let part = part.trim_matches(|c: char| c.is_ascii_whitespace());
        if part.is_empty() || count == 4 {
            return None;
        }
        let value: i64 = part.parse().ok()?;
        if value < 0 || value > i32::MAX as i64 {
            return None;
        }
        values[count] = value;
        count += 1;
    }
    if count < 2 {
        return None;
    }
    Some(values)
}
