// The apply journal (RS-H68) — `UpdateApplyJournal` in Rust.
//
// Source: `src/Allegiance.Update/UpdateApplyJournal.cs` (`UpdateApplyJournal`,
// `UpdateApplyJournalEntry`, `Read`/`Write`/`Delete`). C# port policy, not
// native: native's move step had no transaction at all — `MoveFiles` moved the
// staged files one at a time and only the single file it was registering was
// moved back on a registration failure
// (`clintlib/AutoDownload.h:205-278`, the move-back at `:262-268`), the caller
// could only report "Error while moving downloaded files (be sure dest file
// isn't already open)" (`clintlib/AutoDownload.cpp:964-980`). The journal,
// its phases, the backup/restore lists and the atomic replace are the C# port's
// design (`UpdateApplyJournal.cs:16-29` lists the invariants).
//
// On-disk contract, byte-compatible with System.Text.Json (`UpdateJsonContext`):
//   {"version":"2.0.0","phase":"applying",
//    "restore":[{"path":"game.dll","backup":"apply-backup/0","unixMode":"644"}],
//    "created":["newdir/created.dll"],"createdDirectories":["newdir"],
//    "isCommitted":false}
// Property order is the record declaration order, camelCase names, no
// indentation and no trailing newline — the next start (either port) parses it.
// `isCommitted` is a computed C# property and the source-generated context
// writes it too (it is ignored on read; the phase is what recovery acts on).
// A missing `phase` keeps the record's `backing-up` default, a missing list is
// empty, and `null` lists become empty (`UpdateApplyJournal.Read` :89-97).
// Anything unparsable is `None`: an unreadable journal must never block the
// boot, the pending marker is the only thing the applier acts on then (:78-103).
//
// Nothing here mutates the application tree; the journal lives in
// `<appRoot>/autoupdate/apply-journal.json`.

use super::paths;
use crate::service::update_stage::state as stage_state;
use serde_json::Value;
use std::fs;
use std::io;
use std::path::{Path, PathBuf};

/// Journal written, backups in progress: the application tree is still
/// untouched, so recovery only abandons the attempt.
pub const PHASE_BACKING_UP: &str = "backing-up";
/// At least one target may be mutated: recovery must restore every backup.
pub const PHASE_APPLYING: &str = "applying";
/// The whole tree is new (and `installed.json` is written): recovery only cleans up.
pub const PHASE_COMMITTED: &str = "committed";

/// File name inside the state directory (`UpdateApplyJournal.FileName`).
pub const FILE_NAME: &str = "apply-journal.json";

/// Suffix of the same-directory temp file a replace (or a restore) writes
/// before renaming it over the target, so a target is never observed
/// half-written (`UpdateApplyJournal.TempSuffix`). On Linux the rename is what
/// makes replacing a mapped, loaded assembly safe: the running image keeps the
/// old inode.
pub const TEMP_SUFFIX: &str = ".update-new";

/// One restorable file: its path (relative to the application root), the backup
/// copy (relative to the state directory) and the Unix mode it had before the
/// apply (`UpdateApplyJournalEntry`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct JournalEntry {
    pub path: String,
    pub backup: String,
    pub unix_mode: String,
}

/// The transaction journal (`UpdateApplyJournal`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Journal {
    /// The release being applied (for the log and the outcome).
    pub version: String,
    /// `backing-up`, `applying` or `committed`.
    pub phase: String,
    /// Files that exist and must be put back on rollback (replaced files, files
    /// queued for deletion and `installed.json`), with the backup holding their
    /// pre-apply bytes and Unix mode.
    pub restore: Vec<JournalEntry>,
    /// Files the apply created (they did not exist before): deleted on rollback.
    pub created: Vec<String>,
    /// Directories the apply created (shallow first): removed on rollback when empty.
    pub created_directories: Vec<String>,
}

impl Journal {
    /// A fresh journal in the `backing-up` phase (the record defaults).
    pub fn new(version: &str) -> Self {
        Self {
            version: version.to_owned(),
            phase: PHASE_BACKING_UP.to_owned(),
            restore: Vec::new(),
            created: Vec::new(),
            created_directories: Vec::new(),
        }
    }

    /// `UpdateApplyJournal.IsCommitted`: true once every target is new.
    pub fn is_committed(&self) -> bool {
        self.phase == PHASE_COMMITTED
    }
}

/// `<appRoot>/autoupdate/apply-journal.json` (`UpdateApplyJournal.PathFor`).
pub fn path_for(app_root: &Path) -> PathBuf {
    stage_state::state_directory(app_root).join(FILE_NAME)
}

/// `UpdateApplyJournal.Exists`.
pub fn exists(app_root: &Path) -> bool {
    path_for(app_root).exists()
}

/// `UpdateApplyJournal.Read`: the journal, or `None` when there is none or it
/// is unreadable (a hand-edited journal must not block the boot).
pub fn read(app_root: &Path) -> Option<Journal> {
    let bytes = fs::read(path_for(app_root)).ok()?;
    parse(&bytes)
}

/// `UpdateApplyJournal.Write`: creates the state directory, then the atomic
/// write (temp + rename), so a reader never sees half a journal.
pub fn write(app_root: &Path, journal: &Journal) -> io::Result<()> {
    fs::create_dir_all(stage_state::state_directory(app_root))?;
    stage_state::atomic_write(&path_for(app_root), &serialize(journal))
}

/// `UpdateApplyJournal.Delete`: best effort (the next boot retries).
pub fn delete(app_root: &Path) {
    let _ = fs::remove_file(path_for(app_root));
}

// ---------------------------------------------------------------------------
// JSON codec (System.Text.Json byte shape).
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

/// `JsonSerializer.SerializeToUtf8Bytes(journal, UpdateJsonContext.Default.UpdateApplyJournal)`.
pub fn serialize(journal: &Journal) -> Vec<u8> {
    let mut out = String::new();
    out.push_str("{\"version\":");
    json_string(&mut out, &journal.version);
    out.push_str(",\"phase\":");
    json_string(&mut out, &journal.phase);
    out.push_str(",\"restore\":[");
    for (index, entry) in journal.restore.iter().enumerate() {
        if index > 0 {
            out.push(',');
        }
        out.push_str("{\"path\":");
        json_string(&mut out, &entry.path);
        out.push_str(",\"backup\":");
        json_string(&mut out, &entry.backup);
        out.push_str(",\"unixMode\":");
        json_string(&mut out, &entry.unix_mode);
        out.push('}');
    }
    out.push_str("],\"created\":");
    json_strings(&mut out, &journal.created);
    out.push_str(",\"createdDirectories\":");
    json_strings(&mut out, &journal.created_directories);
    // `UpdateApplyJournal.IsCommitted` is a computed public property, and the
    // source-generated context serializes it like any other property.
    out.push_str(",\"isCommitted\":");
    out.push_str(if journal.is_committed() {
        "true"
    } else {
        "false"
    });
    out.push('}');
    out.into_bytes()
}

fn string_field(map: &serde_json::Map<String, Value>, name: &str) -> Option<String> {
    map.get(name)?.as_str().map(str::to_owned)
}

fn string_list(map: &serde_json::Map<String, Value>, name: &str) -> Option<Vec<String>> {
    let mut values = Vec::new();
    match map.get(name) {
        None | Some(Value::Null) => {}
        Some(Value::Array(array)) => {
            for item in array {
                values.push(item.as_str()?.to_owned());
            }
        }
        Some(_) => return None,
    }
    Some(values)
}

/// `JsonSerializer.Deserialize(.., UpdateJsonContext.Default.UpdateApplyJournal)`:
/// `None` for an unparsable document, a JSON `null`, or a field of the wrong
/// type (the C# `JsonException` that `Read` swallows).
pub fn parse(bytes: &[u8]) -> Option<Journal> {
    let value: Value = serde_json::from_slice(bytes).ok()?;
    if value.is_null() {
        return None;
    }
    let map = value.as_object()?;
    let mut journal = Journal::new("");
    if let Some(version) = map.get("version") {
        journal.version = version.as_str()?.to_owned();
    }
    if let Some(phase) = map.get("phase") {
        journal.phase = phase.as_str()?.to_owned();
    }
    match map.get("restore") {
        None | Some(Value::Null) => {}
        Some(Value::Array(array)) => {
            journal.restore.reserve(array.len());
            for item in array {
                let entry = item.as_object()?;
                journal.restore.push(JournalEntry {
                    path: string_field(entry, "path")?,
                    backup: string_field(entry, "backup")?,
                    unix_mode: string_field(entry, "unixMode")?,
                });
            }
        }
        Some(_) => return None,
    }
    journal.created = string_list(map, "created")?;
    journal.created_directories = string_list(map, "createdDirectories")?;
    Some(journal)
}

/// The journal's exact on-disk text (for diagnostics and the differential dump).
pub fn text(app_root: &Path) -> Option<String> {
    fs::read(path_for(app_root))
        .ok()
        .map(|bytes| String::from_utf8_lossy(&bytes).into_owned())
}

/// Resolve the backup path of an entry relative to the state directory.
pub fn backup_path(app_root: &Path, entry: &JournalEntry) -> io::Result<PathBuf> {
    paths::resolve(&stage_state::state_directory(app_root), &entry.backup)
}
