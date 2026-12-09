// The updater's on-disk state (RS-H67) — the staging directory layout and the
// pending marker exactly as the C# port writes them.
//
// Sources: `src/Allegiance.Update/UpdateApplier.cs` (`UpdateState`: state
// directory, `ReadInstalledVersion`, `ReadInstalledManifest`, `ReadPending`,
// `WritePending`, `ReadDiscardedVersion`, `AtomicWrite`) and
// `src/Allegiance.Update/UpdateClient.cs:79-135` (the staging root, the
// verified manifest snapshot and the marker). Native analogue: the
// `AutoDownload` working directory and `m_bNeedToRestart`
// (`clintlib/AutoDownload.cpp:225-240`) — the port's reloader role is the
// pending marker consumed at the next start.
//
// Every write is `File.WriteAllBytes(tmp)` + `File.Move(tmp, path, overwrite)`,
// the C# `UpdateState.AtomicWrite` shape: a reader never sees a half marker.

use super::feed::{self, DiscardRecord, Manifest, PendingUpdate};
use std::collections::BTreeMap;
use std::fs;
use std::io;
use std::path::{Path, PathBuf};

/// `<appRoot>/autoupdate` (`UpdateState.StateDirectory`).
pub fn state_directory(app_root: &Path) -> PathBuf {
    app_root.join(feed::STATE_DIR)
}

/// `<appRoot>/autoupdate/pending.json`.
pub fn pending_path(app_root: &Path) -> PathBuf {
    state_directory(app_root).join(feed::PENDING_FILE)
}

/// `<appRoot>/autoupdate/installed.json`.
pub fn installed_path(app_root: &Path) -> PathBuf {
    state_directory(app_root).join(feed::INSTALLED_MANIFEST_FILE)
}

/// `<appRoot>/autoupdate/discarded.json`.
pub fn discard_path(app_root: &Path) -> PathBuf {
    state_directory(app_root).join(feed::DISCARD_FILE)
}

/// `<appRoot>/autoupdate/staging`.
pub fn staging_root(app_root: &Path) -> PathBuf {
    state_directory(app_root).join(feed::STAGING_DIR)
}

/// `<appRoot>/autoupdate/staged-manifest.json`.
pub fn staged_manifest_path(app_root: &Path) -> PathBuf {
    state_directory(app_root).join(feed::STAGED_MANIFEST_FILE)
}

/// `UpdateState.AtomicWrite`: a same-directory temp file then a rename.
pub fn atomic_write(path: &Path, bytes: &[u8]) -> io::Result<()> {
    let mut temp = path.as_os_str().to_owned();
    temp.push(".tmp");
    let temp = PathBuf::from(temp);
    fs::write(&temp, bytes)?;
    match fs::rename(&temp, path) {
        Ok(()) => Ok(()),
        Err(error) => {
            // Best effort: the C# `File.Move(overwrite: true)` leaves the temp
            // file behind when the move fails, so a retry overwrites it.
            let _ = error;
            Err(io::Error::other("could not move the temp file into place"))
        }
    }
}

/// `UpdateState.ReadInstalledVersion`: the applied release version, or `None`
/// when the tree was never updated (or the record is unreadable).
pub fn read_installed_version(app_root: &Path) -> Option<String> {
    let bytes = fs::read(installed_path(app_root)).ok()?;
    let manifest = feed::parse_manifest(&bytes)?;
    if manifest.version.trim().is_empty() {
        None
    } else {
        Some(manifest.version)
    }
}

/// `UpdateState.ReadInstalledManifest`: the release the updater last installed,
/// or `None` for a fresh hand-installed tree.
pub fn read_installed_manifest(app_root: &Path) -> Option<Manifest> {
    let bytes = fs::read(installed_path(app_root)).ok()?;
    feed::parse_manifest(&bytes)
}

/// `UpdateState.ResolveInstalledVersion`: `0.0.0` when unknown — any real feed
/// version outranks it (the fail-closed direction of the native unknown LOGON
/// CRC, `lobby/client.cpp:272`).
pub fn resolve_installed_version(app_root: &Path) -> String {
    read_installed_version(app_root).unwrap_or_else(|| "0.0.0".to_owned())
}

/// `UpdateState.ReadPending`.
pub fn read_pending(app_root: &Path) -> Option<PendingUpdate> {
    let bytes = fs::read(pending_path(app_root)).ok()?;
    feed::parse_pending(&bytes)
}

/// `UpdateState.WritePending`: creates the state directory first.
pub fn write_pending(app_root: &Path, pending: &PendingUpdate) -> io::Result<()> {
    fs::create_dir_all(state_directory(app_root))?;
    atomic_write(&pending_path(app_root), &feed::serialize_pending(pending))
}

/// `UpdateState.ReadDiscardedVersion` (P976).
pub fn read_discarded_version(app_root: &Path) -> Option<String> {
    let bytes = fs::read(discard_path(app_root)).ok()?;
    Some(feed::parse_discard(&bytes)?.version)
}

/// `UpdateState.ClearDiscard`: best effort, like the C# `File.Delete` guarded
/// by the two swallowed exception classes.
pub fn clear_discard(app_root: &Path) {
    let _ = fs::remove_file(discard_path(app_root));
}

/// Write the verified manifest snapshot (`UpdateClient.cs:112`).
pub fn write_staged_manifest(app_root: &Path, manifest: &Manifest) -> io::Result<()> {
    fs::create_dir_all(state_directory(app_root))?;
    atomic_write(
        &staged_manifest_path(app_root),
        &feed::serialize_manifest(manifest),
    )
}

/// Every file under `root`, keyed by its slash-separated relative path, with
/// the lowercase SHA-256 hex — `UpdateClient.HashLocalTree`. The updater's own
/// state subtree and the excluded feed subtrees never enter the delta.
pub fn hash_local_tree(app_root: &Path) -> BTreeMap<String, String> {
    let mut hashes = BTreeMap::new();
    if !app_root.is_dir() {
        return hashes;
    }
    let mut stack = vec![app_root.to_path_buf()];
    while let Some(directory) = stack.pop() {
        let entries = match fs::read_dir(&directory) {
            Ok(entries) => entries,
            Err(_) => continue,
        };
        for entry in entries.flatten() {
            let path = entry.path();
            let relative = match path.strip_prefix(app_root) {
                Ok(relative) => relative.to_string_lossy().replace('\\', "/"),
                Err(_) => continue,
            };
            let metadata = match entry.metadata() {
                Ok(metadata) => metadata,
                Err(_) => continue,
            };
            if metadata.is_dir() {
                stack.push(path);
                continue;
            }
            if feed::is_excluded(&relative)
                || relative.to_ascii_lowercase().starts_with("autoupdate/")
            {
                continue;
            }
            if let Ok(bytes) = fs::read(&path) {
                hashes.insert(relative, feed::sha256_hex(&bytes));
            }
        }
    }
    hashes
}

/// Remove a whole subtree, ignoring its absence (`Directory.Delete(recursive)`
/// on a missing directory is not what C# does — it checks first — but the
/// result is the same: the staging root exists and is empty afterwards).
pub fn recreate_staging_root(app_root: &Path) -> io::Result<PathBuf> {
    let root = staging_root(app_root);
    if root.exists() {
        fs::remove_dir_all(&root)?;
    }
    fs::create_dir_all(&root)?;
    Ok(root)
}

/// Write one staged file (`staging/<safe path>`), creating its parent
/// directories and applying the manifest's Unix mode
/// (`UpdateClient.cs:103-106`).
pub fn write_staged_file(
    staging_root: &Path,
    safe: &str,
    payload: &[u8],
    octal_mode: &str,
) -> io::Result<PathBuf> {
    let staged = staging_root.join(safe.replace('/', std::path::MAIN_SEPARATOR_STR));
    if let Some(parent) = staged.parent() {
        fs::create_dir_all(parent)?;
    }
    fs::write(&staged, payload)?;
    feed::apply_mode(&staged, octal_mode)?;
    Ok(staged)
}

/// A discard record, for tests and the oracle.
pub fn discard_record(version: &str) -> DiscardRecord {
    DiscardRecord {
        version: version.to_owned(),
    }
}
