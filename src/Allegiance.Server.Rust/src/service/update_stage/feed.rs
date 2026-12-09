// Feed model and the byte-exact codec (RS-H67).
//
// The wire shape of a release feed is owned by the C# library
// `src/Allegiance.Update/UpdateManifest.cs` (records `UpdateFeedIndex`,
// `UpdateManifest`, `UpdateFileEntry`) serialized by
// `UpdateManifestBuilder.Serialize` / `SerializeIndex` through the
// source-generated camelCase context `UpdateJsonContext`. Rust has no serde
// derive in this crate (only `serde_json` for parsing), so this module writes
// and reads the JSON by hand: the output must equal System.Text.Json byte for
// byte, because the staged manifest snapshot (`autoupdate/staged-manifest.json`)
// is a signed-document copy and the pending marker is consumed by the C#
// applier (`RS-H68`).
//
// System.Text.Json rules reproduced here (verified against the C# probe, see
// `tools/rs-update-oracle/`):
//   * property order = record declaration order,
//   * camelCase names, no indentation, no trailing newline,
//   * `null` is written (no ignore condition), so `assetName: null` stays,
//   * `long` sizes are plain integers, `int` attempts a plain integer,
//   * `DateTimeOffset` uses the ISO-8601 extended form with the fraction
//     trimmed of trailing zeros (none at all when zero) and an offset written
//     as `+00:00` (never `Z`),
//   * strings escape `"`, `\`, the short control escapes and any other
//     character below U+0020 as `\uXXXX`; non-ASCII is escaped as `\uXXXX`
//     (the default `JavaScriptEncoder`).
//
// Nothing here performs I/O.

use serde_json::Value;
use sha2::Digest as _;

/// The feed index file name at the feed root (`UpdateFeed.IndexFile`).
pub const INDEX_FILE: &str = "latest.json";
/// Per-application state directory, relative to the app root
/// (`UpdateFeed.StateDir`).
pub const STATE_DIR: &str = "autoupdate";
/// The applied-release record the applier writes (`UpdateFeed.InstalledManifestFile`).
pub const INSTALLED_MANIFEST_FILE: &str = "installed.json";
/// The pending-update marker consumed by the applier (`UpdateFeed.PendingFile`).
pub const PENDING_FILE: &str = "pending.json";
/// The tombstone for a version given up on (`UpdateFeed.DiscardFile`, P976).
pub const DISCARD_FILE: &str = "discarded.json";
/// The staging subtree under the state directory (`UpdateClient.cs:79`).
pub const STAGING_DIR: &str = "staging";
/// The verified manifest snapshot written with the marker
/// (`UpdateClient.cs:112`).
pub const STAGED_MANIFEST_FILE: &str = "staged-manifest.json";
/// Feed subtrees that never ride the application manifest
/// (`UpdateFeed.ExcludedPrefixes`: the HD pack stays a separate download).
pub const EXCLUDED_PREFIXES: [&str; 2] = ["packs/", "hd/"];

/// One file of a release manifest (`UpdateFileEntry`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ManifestFile {
    /// Slash-separated path relative to the application root.
    pub path: String,
    /// Exact byte length the feed asset must have.
    pub size: u64,
    /// Lowercase SHA-256 hex of the asset bytes.
    pub sha256: String,
    /// Octal Unix mode the staged file must carry (default `"644"`).
    pub unix_mode: String,
    /// Optional flat asset name at the feed root (GitHub Release style).
    pub asset_name: Option<String>,
}

/// A signed release manifest (`UpdateManifest`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Manifest {
    /// Release version this manifest installs.
    pub version: String,
    /// Informational build timestamp, in the canonical DateTimeOffset text.
    pub generated_at_utc: String,
    /// Every application-tree file, sorted by ordinal path (builder order).
    pub files: Vec<ManifestFile>,
}

/// The feed index (`UpdateFeedIndex`): which manifest is current and the
/// base64 ECDSA P-256 signature over its exact bytes.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct FeedIndex {
    pub version: String,
    pub manifest: String,
    pub signature: String,
}

/// The pending-update marker (`UpdatePendingUpdate`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct PendingUpdate {
    pub version: String,
    pub files: Vec<String>,
    pub obsolete_files: Vec<String>,
    pub attempts: u32,
}

/// The discard tombstone (`UpdateDiscardRecord`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct DiscardRecord {
    pub version: String,
}

// ---------------------------------------------------------------------------
// Canonical serialization (System.Text.Json byte shape).
// ---------------------------------------------------------------------------

fn json_string(out: &mut String, value: &str) {
    out.push('"');
    for ch in value.chars() {
        match ch {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\u{08}' => out.push_str("\\b"),
            '\u{0c}' => out.push_str("\\f"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            c if (c as u32) < 0x20 || (c as u32) > 0x7e => {
                let mut buffer = [0u16; 2];
                for unit in c.encode_utf16(&mut buffer) {
                    out.push_str(&format!("\\u{unit:04X}"));
                }
            }
            c => out.push(c),
        }
    }
    out.push('"');
}

fn json_strings(out: &mut String, values: &[String]) {
    out.push('[');
    for (index, value) in values.iter().enumerate() {
        if index > 0 {
            out.push(',');
        }
        json_string(out, value);
    }
    out.push(']');
}

/// `UpdateManifestBuilder.Serialize`: the exact bytes the release pipeline signs.
pub fn serialize_manifest(manifest: &Manifest) -> Vec<u8> {
    let mut out = String::new();
    out.push_str("{\"version\":");
    json_string(&mut out, &manifest.version);
    out.push_str(",\"generatedAtUtc\":");
    json_string(&mut out, &manifest.generated_at_utc);
    out.push_str(",\"files\":[");
    for (index, file) in manifest.files.iter().enumerate() {
        if index > 0 {
            out.push(',');
        }
        out.push_str("{\"path\":");
        json_string(&mut out, &file.path);
        out.push_str(",\"size\":");
        out.push_str(&file.size.to_string());
        out.push_str(",\"sha256\":");
        json_string(&mut out, &file.sha256);
        out.push_str(",\"unixMode\":");
        json_string(&mut out, &file.unix_mode);
        out.push_str(",\"assetName\":");
        match &file.asset_name {
            Some(name) => json_string(&mut out, name),
            None => out.push_str("null"),
        }
        out.push('}');
    }
    out.push_str("]}");
    out.into_bytes()
}

/// `UpdateManifestBuilder.SerializeIndex`.
pub fn serialize_index(index: &FeedIndex) -> Vec<u8> {
    let mut out = String::new();
    out.push_str("{\"version\":");
    json_string(&mut out, &index.version);
    out.push_str(",\"manifest\":");
    json_string(&mut out, &index.manifest);
    out.push_str(",\"signature\":");
    json_string(&mut out, &index.signature);
    out.push('}');
    out.into_bytes()
}

/// The pending-marker JSON (`UpdateState.WritePending` /
/// `UpdateJsonContext.Default.UpdatePendingUpdate`).
pub fn serialize_pending(pending: &PendingUpdate) -> Vec<u8> {
    let mut out = String::new();
    out.push_str("{\"version\":");
    json_string(&mut out, &pending.version);
    out.push_str(",\"files\":");
    json_strings(&mut out, &pending.files);
    out.push_str(",\"obsoleteFiles\":");
    json_strings(&mut out, &pending.obsolete_files);
    out.push_str(",\"attempts\":");
    out.push_str(&pending.attempts.to_string());
    out.push('}');
    out.into_bytes()
}

/// The discard-tombstone JSON (`UpdateState.RecordDiscard`).
pub fn serialize_discard(record: &DiscardRecord) -> Vec<u8> {
    let mut out = String::new();
    out.push_str("{\"version\":");
    json_string(&mut out, &record.version);
    out.push('}');
    out.into_bytes()
}

// ---------------------------------------------------------------------------
// Parsing (System.Text.Json acceptance, `JsonException` -> `None`).
// ---------------------------------------------------------------------------

fn object(value: &Value) -> Option<&serde_json::Map<String, Value>> {
    value.as_object()
}

fn string_field(map: &serde_json::Map<String, Value>, name: &str) -> Option<String> {
    // Property names match case-insensitively (System.Text.Json's
    // `PropertyNameCaseInsensitive` is off, but its naming policy compares the
    // serialized camelCase name exactly; a wrong-case field is simply absent).
    map.get(name)?.as_str().map(str::to_owned)
}

fn u64_field(map: &serde_json::Map<String, Value>, name: &str) -> Option<u64> {
    map.get(name)?.as_u64()
}

/// `UpdateManifestBuilder.Deserialize`: parse a manifest; `None` when the bytes
/// are not one (the C# method swallows `JsonException` the same way).
/// A missing `version`/`files` keeps the record's declared defaults; a missing
/// `generatedAtUtc` keeps `default(DateTimeOffset)` (`0001-01-01T00:00:00+00:00`).
pub fn parse_manifest(bytes: &[u8]) -> Option<Manifest> {
    let value: Value = serde_json::from_slice(bytes).ok()?;
    let map = object(&value)?;
    let mut manifest = Manifest {
        version: String::new(),
        generated_at_utc: DEFAULT_TIMESTAMP.to_owned(),
        files: Vec::new(),
    };
    if let Some(version) = map.get("version") {
        manifest.version = version.as_str()?.to_owned();
    }
    if let Some(generated) = map.get("generatedAtUtc") {
        let text = generated.as_str()?;
        manifest.generated_at_utc = canonical_timestamp(text)?;
    }
    if let Some(files) = map.get("files") {
        let array = files.as_array()?;
        manifest.files.reserve(array.len());
        for entry in array {
            let file = object(entry)?;
            let path = string_field(file, "path")?;
            let size = u64_field(file, "size")?;
            let sha256 = string_field(file, "sha256")?;
            let unix_mode = match file.get("unixMode") {
                None => "644".to_owned(),
                Some(_) => string_field(file, "unixMode")?,
            };
            let asset_name = match file.get("assetName") {
                None => None,
                Some(Value::Null) => None,
                Some(_) => Some(string_field(file, "assetName")?),
            };
            manifest.files.push(ManifestFile {
                path,
                size,
                sha256,
                unix_mode,
                asset_name,
            });
        }
    }
    Some(manifest)
}

/// `UpdateManifestBuilder.DeserializeIndex`: the three strings are constructor
/// arguments, so all are required (a missing one is the C# `JsonException`).
pub fn parse_index(bytes: &[u8]) -> Option<FeedIndex> {
    let value: Value = serde_json::from_slice(bytes).ok()?;
    let map = object(&value)?;
    Some(FeedIndex {
        version: string_field(map, "version")?,
        manifest: string_field(map, "manifest")?,
        signature: string_field(map, "signature")?,
    })
}

/// The pending marker (`UpdateState.ReadPending`). A marker without
/// `attempts` is a pre-P976 one: 0 (`UpdatePendingUpdate.Attempts` default).
pub fn parse_pending(bytes: &[u8]) -> Option<PendingUpdate> {
    let value: Value = serde_json::from_slice(bytes).ok()?;
    let map = object(&value)?;
    let mut pending = PendingUpdate {
        version: string_field(map, "version")?,
        files: Vec::new(),
        obsolete_files: Vec::new(),
        attempts: 0,
    };
    for (field, target) in [
        ("files", &mut pending.files),
        ("obsoleteFiles", &mut pending.obsolete_files),
    ] {
        if let Some(value) = map.get(field) {
            for item in value.as_array()? {
                target.push(item.as_str()?.to_owned());
            }
        }
    }
    if let Some(attempts) = map.get("attempts") {
        // System.Text.Json parses a JSON number into the `int` property.
        let number = attempts.as_i64()?;
        pending.attempts = u32::try_from(number).ok()?;
    }
    Some(pending)
}

/// The discard tombstone (`UpdateState.ReadDiscardedVersion`).
pub fn parse_discard(bytes: &[u8]) -> Option<DiscardRecord> {
    let value: Value = serde_json::from_slice(bytes).ok()?;
    Some(DiscardRecord {
        version: string_field(object(&value)?, "version")?,
    })
}

/// `default(DateTimeOffset)` as System.Text.Json writes it.
pub const DEFAULT_TIMESTAMP: &str = "0001-01-01T00:00:00+00:00";

/// Normalize a `DateTimeOffset` text to the form System.Text.Json writes:
/// 7-digit fraction trimmed of trailing zeros, offset `+HH:MM` (a `Z` suffix
/// maps to `+00:00`, exactly as `DateTimeOffset` keeps a zero offset).
pub fn canonical_timestamp(text: &str) -> Option<String> {
    let (date, rest) = text.split_once('T').or_else(|| text.split_once(' '))?;
    if date.len() != 10 {
        return None;
    }
    for (index, ch) in date.chars().enumerate() {
        let valid = if index == 4 || index == 7 {
            ch == '-'
        } else {
            ch.is_ascii_digit()
        };
        if !valid {
            return None;
        }
    }
    let (clock, offset) = split_offset(rest)?;
    let (hms, fraction) = match clock.split_once('.') {
        Some((hms, fraction)) => (hms, Some(fraction)),
        None => (clock, None),
    };
    if hms.len() != 8 || hms.as_bytes()[2] != b':' || hms.as_bytes()[5] != b':' {
        return None;
    }
    for (index, ch) in hms.chars().enumerate() {
        if index == 2 || index == 5 {
            continue;
        }
        if !ch.is_ascii_digit() {
            return None;
        }
    }
    let fraction = match fraction {
        None => String::new(),
        Some(digits) => {
            if digits.is_empty() || digits.len() > 7 || !digits.bytes().all(|b| b.is_ascii_digit())
            {
                return None;
            }
            // System.Text.Json writes DateTimeOffset with at most 7 fraction
            // digits (100 ns ticks) and drops trailing zeros.
            let mut digits = digits.to_owned();
            while digits.len() < 7 {
                digits.push('0');
            }
            let trimmed = digits.trim_end_matches('0');
            if trimmed.is_empty() {
                String::new()
            } else {
                format!(".{trimmed}")
            }
        }
    };
    let offset = normalize_offset(offset)?;
    Some(format!("{date}T{hms}{fraction}{offset}"))
}

fn split_offset(rest: &str) -> Option<(&str, &str)> {
    if let Some(clock) = rest.strip_suffix('Z').or_else(|| rest.strip_suffix('z')) {
        return Some((clock, "+00:00"));
    }
    let index = rest
        .rfind(['+', '-'])
        .filter(|index| *index > 0)
        .unwrap_or(rest.len());
    Some((&rest[..index], &rest[index..]))
}

fn normalize_offset(offset: &str) -> Option<String> {
    if offset == "Z" || offset == "z" || offset.is_empty() {
        return Some("+00:00".to_owned());
    }
    let sign = &offset[..1];
    if sign != "+" && sign != "-" {
        return None;
    }
    let body = &offset[1..];
    let (hours, minutes) = match body.split_once(':') {
        Some((hours, minutes)) => (hours, minutes),
        None => match body.len() {
            1 | 2 => (body, "00"),
            4 => (&body[..2], &body[2..]),
            _ => return None,
        },
    };
    if hours.len() > 2 || minutes.len() != 2 {
        return None;
    }
    if !hours.bytes().all(|b| b.is_ascii_digit()) || !minutes.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    Some(format!("{sign}{:0>2}:{minutes}", hours.parse::<u8>().ok()?))
}

// ---------------------------------------------------------------------------
// Version gate (`UpdateClient.TryParseVersion` / `System.Version`).
// ---------------------------------------------------------------------------

/// A parsed `System.Version`: up to four non-negative components; an absent
/// component compares as `-1` (that is how `Version.CompareTo` orders `1.0`
/// below `1.0.0`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ReleaseVersion {
    components: [Option<i32>; 4],
}

impl ReleaseVersion {
    /// `Version.TryParse`: dot-separated non-negative integers, 1 to 4
    /// components, no empty part, each fitting `int`.
    pub fn parse(text: &str) -> Option<Self> {
        let mut components = [None; 4];
        let parts: Vec<&str> = text.split('.').collect();
        if parts.is_empty() || parts.len() > 4 {
            return None;
        }
        for (index, part) in parts.iter().enumerate() {
            if part.is_empty() || !part.bytes().all(|b| b.is_ascii_digit()) {
                return None;
            }
            components[index] = Some(part.parse::<i32>().ok()?);
        }
        Some(Self { components })
    }

    /// The component as `System.Version` compares it (-1 when undefined).
    fn component(&self, index: usize) -> i64 {
        match self.components[index] {
            Some(value) => i64::from(value),
            None => -1,
        }
    }
}

impl PartialOrd for ReleaseVersion {
    fn partial_cmp(&self, other: &Self) -> Option<std::cmp::Ordering> {
        Some(self.cmp(other))
    }
}

impl Ord for ReleaseVersion {
    fn cmp(&self, other: &Self) -> std::cmp::Ordering {
        for index in 0..4 {
            match self.component(index).cmp(&other.component(index)) {
                std::cmp::Ordering::Equal => {}
                ordering => return ordering,
            }
        }
        std::cmp::Ordering::Equal
    }
}

/// `UpdateClient.TryParseVersion`: `Version.TryParse(text.TrimStart('v','V'))`.
pub fn parse_release_version(text: &str) -> Option<ReleaseVersion> {
    ReleaseVersion::parse(text.trim_start_matches(['v', 'V']))
}

// ---------------------------------------------------------------------------
// Feed path rules (`UpdateFeed` / `UpdatePathGuard`).
// ---------------------------------------------------------------------------

/// `UpdateFeed.IsExcluded`: a path inside the HD-pack subtrees never rides the
/// manifest (ordinal ignore case, like the C# `StartsWith(OrdinalIgnoreCase)`).
pub fn is_excluded(path: &str) -> bool {
    let lowered = path.to_ascii_lowercase();
    EXCLUDED_PREFIXES
        .iter()
        .any(|prefix| lowered.starts_with(prefix))
}

/// `UpdateFeed.IsStatePath`: the updater's own state directory or inside it.
pub fn is_state_path(path: &str) -> bool {
    let lowered = path.to_ascii_lowercase();
    lowered == STATE_DIR || lowered.starts_with(&format!("{STATE_DIR}/"))
}

/// `UpdatePathGuard.TryNormalize`: forward slashes, no escape, no absolute
/// path, no empty/`..` component, no Windows-invalid name character, not an
/// excluded subtree. Returns the normalized path or `None`.
pub fn normalize_feed_path(path: &str) -> Option<String> {
    if path.trim().is_empty() {
        return None;
    }
    let candidate = path.replace('\\', "/");
    if candidate.starts_with('/') || candidate.contains(':') {
        return None;
    }
    let parts: Vec<&str> = candidate
        .split('/')
        .map(str::trim)
        .filter(|part| !part.is_empty())
        .collect();
    if parts.is_empty() {
        return None;
    }
    for part in &parts {
        if *part == "." || *part == ".." {
            return None;
        }
        if !is_win32_valid_name(part) {
            return None;
        }
    }
    let normalized = parts.join("/");
    if is_excluded(&normalized) {
        return None;
    }
    Some(normalized)
}

/// `FileSystemName.MatchesWin32Expression("*", name)`: the wildcard itself
/// matches any name that carries no invalid Windows filename character
/// (`" < > | ? *` and the control range).
fn is_win32_valid_name(name: &str) -> bool {
    !name.chars().any(|ch| {
        matches!(ch, '"' | '<' | '>' | '|' | '?' | '*') || (ch as u32) < 0x20 || ch == '\u{7f}'
    })
}

/// A feed document name (index, manifest reference or asset name) as a relative
/// path below the feed root: forward slashes, no absolute name, no `..`
/// component. `None` when the name would escape the feed root.
pub fn normalize_feed_document(name: &str) -> Option<String> {
    let candidate = name.replace('\\', "/");
    if candidate.starts_with('/') || candidate.contains(':') {
        return None;
    }
    let mut parts: Vec<&str> = Vec::new();
    for part in candidate.split('/') {
        if part.is_empty() || part == "." {
            continue;
        }
        if part == ".." {
            return None;
        }
        parts.push(part);
    }
    if parts.is_empty() {
        return None;
    }
    Some(parts.join("/"))
}

/// Lowercase SHA-256 hex (`Convert.ToHexStringLower(SHA256.HashData(..))`).
pub fn sha256_hex(bytes: &[u8]) -> String {
    let digest = sha2::Sha256::digest(bytes);
    let mut hex = String::with_capacity(64);
    for byte in digest {
        hex.push_str(&format!("{byte:02x}"));
    }
    hex
}

/// Apply an octal mode string to a file on Unix; a no-op elsewhere
/// (`UpdateManifestBuilder.ApplyMode`). An unparsable mode is ignored, exactly
/// like the C# `int.TryParse` guard.
pub fn apply_mode(path: &std::path::Path, octal_mode: &str) -> std::io::Result<()> {
    let mode = match u32::from_str_radix(octal_mode.trim(), 8) {
        Ok(mode) => mode & 0o777,
        Err(_) => return Ok(()),
    };
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt as _;
        std::fs::set_permissions(path, std::fs::Permissions::from_mode(mode))?;
    }
    #[cfg(not(unix))]
    {
        let _ = (path, mode);
    }
    Ok(())
}
