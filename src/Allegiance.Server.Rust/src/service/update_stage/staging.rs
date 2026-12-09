// The staging engine (RS-H67) — `UpdateClient.CheckAndStageAsync` in Rust.
//
// Source rules, in the order the C# client applies them
// (`src/Allegiance.Update/UpdateClient.cs`):
//   1. feed index (`latest.json`) fetched and parsed (`:41-46`),
//   2. version gate: only a strictly newer feed version is staged, otherwise
//      `UpToDate` and nothing on disk changes (`:51-54`),
//   3. manifest fetched, its exact bytes verified with the ECDSA P-256 feed key
//      (`:57-61`), parsed (`:62`), and its version must equal the index's
//      (`:64-66`),
//   3b. a version tombstoned after the apply retry cap is refused (`:71-76`),
//   4. the staging root is deleted and recreated, the local tree is hashed, and
//      only the entries whose SHA-256 differs (or that are missing) are
//      downloaded, size-checked, hash-checked, written and chmodded
//      (`:79-109`),
//   5. the verified manifest snapshot is written atomically, obsolete files
//      queued, and the pending marker written with the previous same-version
//      attempt count (`:110-135`).
//
// Native classification: the shape (fetch a file list, verify local files one
// by one, download only the differences, restart) is native
// `clintlib/AutoDownload.cpp:225-282` / `:993+`; SHA-256 + a signature replace
// the CRC-32 list and the plaintext FTP credentials (era constraint,
// `lobby/messageslc.h:45-49`). The version gate is the lobbied
// `AUTO_UPDATE_INFO` trigger modernised (`lobby/client.cpp:272-281`).
//
// No HTTP, TLS, clock or thread is used here: fetching is the `FeedSource`
// trait (`transport` below), so the crate keeps its dependency set.

use super::feed::{self, FeedIndex, Manifest};
use super::state;
use crate::service::identity::crypto;
use base64::Engine as _;
use std::io;
use std::path::Path;

/// `UpdateApplier.MaxApplyAttempts`, quoted in the tombstone message
/// (`UpdateClient.cs:74`). RS-H68 owns the applier itself.
pub const MAX_APPLY_ATTEMPTS: u32 = 3;

/// `UpdateCheckStatus`.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CheckStatus {
    /// Feed unreachable/invalid — nothing staged (details in `error`).
    Failed,
    /// The feed's version is not newer than the installed one.
    UpToDate,
    /// The newer release was downloaded, verified and staged.
    Pending,
}

impl CheckStatus {
    /// The C# enum name, for logs and the differential dump.
    pub fn as_str(self) -> &'static str {
        match self {
            CheckStatus::Failed => "Failed",
            CheckStatus::UpToDate => "UpToDate",
            CheckStatus::Pending => "Pending",
        }
    }
}

/// `UpdateCheckResult`: one check's conclusion.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct UpdateCheckResult {
    pub status: CheckStatus,
    /// Feed version for `UpToDate`/`Pending`; the feed for `Failed`.
    pub version_or_source: String,
    /// Files that differed (the delta) — 0 unless `Pending`.
    pub changed_files: usize,
    /// Total bytes downloaded — 0 unless `Pending`.
    pub bytes_downloaded: u64,
    pub error: Option<String>,
}

impl UpdateCheckResult {
    fn failed(source: &str, error: impl Into<String>) -> Self {
        Self {
            status: CheckStatus::Failed,
            version_or_source: source.to_owned(),
            changed_files: 0,
            bytes_downloaded: 0,
            error: Some(error.into()),
        }
    }
}

/// `UpdateClientOptions`.
#[derive(Clone, Debug)]
pub struct StageOptions<'a> {
    /// SubjectPublicKeyInfo PEM of the ECDSA P-256 feed signing key — the
    /// *update* trust root, distinct from the backend/identity trust root.
    pub public_key_pem: &'a str,
    /// The application tree to compare against and (after a restart) to update.
    pub app_root: &'a Path,
    /// The version this process reports as installed. `None` uses
    /// `autoupdate/installed.json`, falling back to `0.0.0`.
    pub installed_version: Option<&'a str>,
}

// ---------------------------------------------------------------------------
// Transport.
// ---------------------------------------------------------------------------

/// One fetch outcome. The C# client sees HTTP status/transport exceptions; the
/// Rust crate has no HTTP or TLS dependency (and may not gain one), so the
/// transport is an owned trait and this enum is its typed vocabulary.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Fetch {
    /// The complete document.
    Data(Vec<u8>),
    /// The feed does not carry that name (`HttpStatusCode` 404 /
    /// `HttpRequestException` with an error status).
    NotFound,
    /// The feed root is unreachable (`HttpRequestException` without a status:
    /// connection refused, DNS failure, no route).
    Offline,
    /// The transfer deadline elapsed (`TaskCanceledException` from the
    /// `HttpClient.Timeout`).
    Timeout,
    /// The connection ended before the document was complete. The bytes read so
    /// far are carried through because the C# client's next rule is the
    /// manifest size check on whatever it received.
    ShortRead { bytes: Vec<u8>, expected: u64 },
}

/// The fetch surface the stage engine needs: the index, a manifest by feed name
/// and an asset by feed name. Implementations own their transport; the tests and
/// the oracle use `DirectoryFeed`.
pub trait FeedSource {
    fn fetch_index(&mut self) -> Fetch;
    fn fetch_manifest(&mut self, name: &str) -> Fetch;
    fn fetch_asset(&mut self, name: &str) -> Fetch;
}

// ---------------------------------------------------------------------------
// The engine.
// ---------------------------------------------------------------------------

fn emit(log: &mut Vec<String>, line: String) {
    log.push(line);
}

/// One `UpdateClient.CheckAndStageAsync` run. Appends the C# log lines
/// (`UpdateClient.cs:137-138`, `:145`) to `log`.
pub fn check_and_stage<S: FeedSource>(
    feed: &mut S,
    options: &StageOptions<'_>,
    log: &mut Vec<String>,
) -> UpdateCheckResult {
    let app_root = options.app_root;
    let source = app_root.to_string_lossy().into_owned();
    let installed = match options.installed_version {
        Some(version) => version.to_owned(),
        None => state::resolve_installed_version(app_root),
    };
    match run(feed, options, &installed, log) {
        Ok(result) => result,
        Err(error) => {
            emit(
                log,
                format!("[update] check failed, keeping the current build: {error}"),
            );
            UpdateCheckResult::failed(&source, error)
        }
    }
}

/// The `InvalidDataException`/transport message the C# client would report.
type StageError = String;

fn run<S: FeedSource>(
    feed: &mut S,
    options: &StageOptions<'_>,
    installed: &str,
    log: &mut Vec<String>,
) -> Result<UpdateCheckResult, StageError> {
    let index = fetch_index(feed)?;
    if index.manifest.trim().is_empty() || index.signature.trim().is_empty() {
        return Err("feed index is missing the manifest reference or signature".to_owned());
    }

    // 2. Version gate.
    let feed_version = feed::parse_release_version(&index.version).ok_or_else(|| {
        format!(
            "unparsable version (feed '{}', local '{installed}')",
            index.version
        )
    })?;
    let local_version = feed::parse_release_version(installed).ok_or_else(|| {
        format!(
            "unparsable version (feed '{}', local '{installed}')",
            index.version
        )
    })?;
    if feed_version <= local_version {
        return Ok(UpdateCheckResult {
            status: CheckStatus::UpToDate,
            version_or_source: index.version.clone(),
            changed_files: 0,
            bytes_downloaded: 0,
            error: None,
        });
    }

    // 3. Manifest + the signature over its exact bytes.
    let manifest_name = index.manifest.trim_start_matches('/').to_owned();
    let manifest_bytes = match feed.fetch_manifest(&manifest_name) {
        Fetch::Data(bytes) => bytes,
        other => return Err(transport_error(&manifest_name, other)),
    };
    if !verify_signature(&manifest_bytes, &index.signature, options.public_key_pem) {
        return Err("feed manifest failed its signature verification".to_owned());
    }
    let manifest = feed::parse_manifest(&manifest_bytes)
        .ok_or_else(|| "feed manifest is not a valid manifest".to_owned())?;
    if manifest.version != index.version {
        return Err(format!(
            "feed manifest version '{}' does not match the index '{}'",
            manifest.version, index.version
        ));
    }

    // 3b. P976 tombstone.
    let discarded = state::read_discarded_version(options.app_root);
    if discarded.as_deref() == Some(manifest.version.as_str()) {
        return Err(format!(
            "version {} was discarded after {MAX_APPLY_ATTEMPTS} failed applies; keeping the current build (a newer release will be staged)",
            manifest.version
        ));
    }
    if discarded.is_some() {
        state::clear_discard(options.app_root);
    }

    // 4. Delta into the staging area.
    let staging_root = state::recreate_staging_root(options.app_root)
        .map_err(|error| io_message("the staging root", error))?;
    let local_hashes = state::hash_local_tree(options.app_root);
    let mut changed: Vec<String> = Vec::new();
    let mut bytes: u64 = 0;
    for entry in &manifest.files {
        let safe = feed::normalize_feed_path(&entry.path)
            .ok_or_else(|| format!("manifest names an unsafe path: {}", entry.path))?;
        if local_hashes
            .get(&safe)
            .is_some_and(|local| local.eq_ignore_ascii_case(&entry.sha256))
        {
            continue; // unchanged — the delta: never re-downloaded
        }

        let asset_name = entry.asset_name.clone().unwrap_or_else(|| safe.clone());
        let payload = match feed.fetch_asset(&asset_name) {
            Fetch::Data(bytes) => bytes,
            Fetch::ShortRead { bytes, .. } => bytes,
            other => return Err(transport_error(&asset_name, other)),
        };
        if payload.len() as u64 != entry.size {
            return Err(format!(
                "{safe}: downloaded {} bytes, manifest says {}",
                payload.len(),
                entry.size
            ));
        }
        if !feed::sha256_hex(&payload).eq_ignore_ascii_case(&entry.sha256) {
            return Err(format!(
                "{safe}: downloaded bytes failed their SHA-256 verification"
            ));
        }
        bytes += payload.len() as u64;
        state::write_staged_file(&staging_root, &safe, &payload, &entry.unix_mode)
            .map_err(|error| io_message(&safe, error))?;
        changed.push(safe);
    }

    // 5. Stage: the verified manifest snapshot + pending marker.
    state::write_staged_manifest(options.app_root, &manifest)
        .map_err(|error| io_message("staged-manifest.json", error))?;
    let previous = state::read_installed_manifest(options.app_root);
    let new_paths: Vec<&str> = manifest
        .files
        .iter()
        .map(|file| file.path.as_str())
        .collect();
    let mut obsolete: Vec<String> = match &previous {
        Some(previous) => previous
            .files
            .iter()
            .map(|file| file.path.clone())
            .filter(|path| {
                !new_paths.contains(&path.as_str())
                    && local_hashes.contains_key(path)
                    && !feed::is_excluded(path)
            })
            .collect(),
        None => Vec::new(),
    };
    obsolete.sort(); // `OrderBy(p => p, StringComparer.Ordinal)`
    let previous_marker = state::read_pending(options.app_root);
    let attempts = match &previous_marker {
        Some(marker) if marker.version == manifest.version => marker.attempts,
        _ => 0,
    };
    state::write_pending(
        options.app_root,
        &feed::PendingUpdate {
            version: manifest.version.clone(),
            files: changed.clone(),
            obsolete_files: obsolete.clone(),
            attempts,
        },
    )
    .map_err(|error| io_message("pending.json", error))?;

    emit(
        log,
        format!(
            "[update] staged {}: {} changed file(s), {} bytes; {} obsolete file(s) queued for removal",
            manifest.version,
            changed.len(),
            bytes,
            obsolete.len()
        ),
    );
    Ok(UpdateCheckResult {
        status: CheckStatus::Pending,
        version_or_source: manifest.version.clone(),
        changed_files: changed.len(),
        bytes_downloaded: bytes,
        error: None,
    })
}

fn fetch_index<S: FeedSource>(feed: &mut S) -> Result<FeedIndex, StageError> {
    match feed.fetch_index() {
        Fetch::Data(bytes) => feed::parse_index(&bytes)
            .ok_or_else(|| format!("{} is not a valid feed index", feed::INDEX_FILE)),
        other => Err(transport_error(feed::INDEX_FILE, other)),
    }
}

/// The typed transport outcomes as the canonical messages the differential
/// compares (see `tools/rs-update-oracle/README.md`).
fn transport_error(name: &str, outcome: Fetch) -> StageError {
    match outcome {
        Fetch::NotFound => format!("feed asset not found: {name}"),
        Fetch::Offline => "feed offline".to_owned(),
        Fetch::Timeout => "feed check timed out".to_owned(),
        Fetch::ShortRead { .. } => format!("feed asset truncated: {name}"),
        Fetch::Data(_) => format!("feed asset unreadable: {name}"),
    }
}

fn io_message(what: &str, error: io::Error) -> StageError {
    format!("{what}: {error}")
}

/// `UpdateSignature.Verify`: base64 IEEE-P1363 (r‖s) signature over the exact
/// manifest bytes, SHA-256, against a SubjectPublicKeyInfo PEM P-256 key. Every
/// malformed input is simply `false` — the reviewed crates never panic and the
/// two .NET exception classes it swallows are `FormatException`/
/// `CryptographicException`.
pub fn verify_signature(
    manifest_bytes: &[u8],
    signature_base64: &str,
    public_key_pem: &str,
) -> bool {
    // `Convert.FromBase64String`: whitespace is ignored, the length must be a
    // multiple of 4 and the padding must be correct.
    let compact: String = signature_base64
        .chars()
        .filter(|ch| !ch.is_ascii_whitespace())
        .collect();
    let Ok(signature) = base64::engine::general_purpose::STANDARD.decode(compact) else {
        return false;
    };
    // .NET's `ECDsa.VerifyData` with a non-field-length signature returns false
    // for P-256 (fixed-width IEEE P1363, 64 bytes).
    let Ok(signature) = <[u8; 64]>::try_from(signature.as_slice()) else {
        return false;
    };
    let Ok(point) = crypto::load_public_key(public_key_pem) else {
        return false;
    };
    // Only P-256 carries a verifying key; a P-384/P-521/secp256k1 key imports in
    // C# but can never verify a 64-byte SHA-256 signature.
    let Some(key) = point.key else {
        return false;
    };
    crypto::ecdsa_verify(&key, &crypto::sha256(manifest_bytes), &signature)
}

/// Read the pending marker for callers outside the engine (`RS-H68` consumes it).
pub fn pending_marker(app_root: &Path) -> Option<feed::PendingUpdate> {
    state::read_pending(app_root)
}

/// The version the updater last installed, or `None`.
pub fn installed_version(app_root: &Path) -> Option<String> {
    state::read_installed_version(app_root)
}

/// The staged manifest snapshot, as the applier will read it.
pub fn staged_manifest(app_root: &Path) -> Option<Manifest> {
    let bytes = std::fs::read(state::staged_manifest_path(app_root)).ok()?;
    feed::parse_manifest(&bytes)
}
