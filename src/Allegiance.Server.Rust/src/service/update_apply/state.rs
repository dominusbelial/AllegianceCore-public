// The applier's write side of the updater state (RS-H68).
//
// Source: `src/Allegiance.Update/UpdateApplier.cs` — `UpdateState.WriteInstalled`
// (`:110-114`), `ClearPending` (`:103-108`), `RecordApplyFailure` (`:123-146`),
// `RecordDiscard` (`:164-173`), `ClearDiscard` (`:175-180`) and `ClearStaging`
// (`:182-190`). RS-H67 already owns the read side and the atomic writer in
// `service::update_stage::state`; this module adds only what the transaction
// needs, so no existing module is edited.
//
// C# port policy throughout: the pending marker, `installed.json`, the retry
// cap and the P976 tombstone are the port's design — native kept a
// `m_bNeedToRestart` flag and relaunched the EXE
// (`clintlib/AutoDownload.cpp:239-240`, `:964-980`;
// `AutoUpdate/AutoUpdate.cpp:54-109`), with no version record and no retry
// bound.

use super::{journal, paths};
use crate::service::update_stage::feed::{self, DiscardRecord, Manifest, PendingUpdate};
use crate::service::update_stage::staging::MAX_APPLY_ATTEMPTS;
use crate::service::update_stage::state as stage_state;
use std::fs;
use std::io;
use std::path::Path;

/// `UpdateState.WriteInstalled`: the installed release record, serialized with
/// the manifest codec (camelCase, the signed-document shape).
pub fn write_installed(app_root: &Path, manifest: &Manifest) -> io::Result<()> {
    fs::create_dir_all(stage_state::state_directory(app_root))?;
    stage_state::atomic_write(
        &stage_state::installed_path(app_root),
        &feed::serialize_manifest(manifest),
    )
}

/// `UpdateState.ClearPending`: best effort — a missing marker is the goal.
pub fn clear_pending(app_root: &Path) {
    let _ = fs::remove_file(stage_state::pending_path(app_root));
}

/// `UpdateState.RecordDiscard` (P976): best effort, like the C# guard around
/// `Directory.CreateDirectory` / `AtomicWrite`.
pub fn record_discard(app_root: &Path, version: &str) {
    let result = fs::create_dir_all(stage_state::state_directory(app_root)).and_then(|()| {
        stage_state::atomic_write(
            &stage_state::discard_path(app_root),
            &feed::serialize_discard(&DiscardRecord {
                version: version.to_owned(),
            }),
        )
    });
    let _ = result;
}

/// `UpdateState.ClearStaging`: drop the staged download (verified bytes and the
/// manifest snapshot).
pub fn clear_staging(app_root: &Path) {
    paths::try_delete_directory(&stage_state::staging_root(app_root));
    let _ = fs::remove_file(stage_state::staged_manifest_path(app_root));
}

/// `UpdateState.RecordApplyFailure` (P976): either bump the marker's attempt
/// count, or — at [`MAX_APPLY_ATTEMPTS`] — discard the staged update with one
/// clear log line, keeping the installed build. The C# `WritePending` throws on
/// I/O failure, so the error is returned; the caller models the escape.
pub fn record_apply_failure(
    app_root: &Path,
    pending: &PendingUpdate,
    log: &mut Vec<String>,
) -> io::Result<()> {
    let attempts = pending.attempts + 1;
    if attempts >= MAX_APPLY_ATTEMPTS {
        clear_pending(app_root);
        record_discard(app_root, &pending.version);
        if !journal::exists(app_root) {
            clear_staging(app_root);
        }
        log.push(format!(
            "[update] discarding the staged {} update after {attempts} failed attempt(s); \
             staying on {}. This version is not staged again — a newer release (or a repaired \
             install) starts a fresh attempt",
            pending.version,
            stage_state::resolve_installed_version(app_root)
        ));
        return Ok(());
    }

    stage_state::write_pending(
        app_root,
        &PendingUpdate {
            version: pending.version.clone(),
            files: pending.files.clone(),
            obsolete_files: pending.obsolete_files.clone(),
            attempts,
        },
    )?;
    log.push(format!(
        "[update] apply attempt {attempts}/{MAX_APPLY_ATTEMPTS} failed; the staged update will \
         be retried on the next start"
    ));
    Ok(())
}
