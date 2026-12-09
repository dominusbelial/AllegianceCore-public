// Boot-time recovery of an apply the previous process did not finish (RS-H68).
//
// Source: `src/Allegiance.Update/UpdateApplyJournal.cs` —
// `UpdateRecoveryAction` / `UpdateRecoveryResult` (`:292-307`),
// `UpdateApplyRecovery.Recover` (`:317-367`) and `.Rollback` (`:369-458`).
// C# port policy: native's interrupted move left the already-moved files behind
// and only moved the single file it was registering back
// (`clintlib/AutoDownload.h:205-278`, `:262-268`), and the standalone updater
// could only report the failure (`clintlib/AutoDownload.cpp:964-980`); the
// journal and this recovery are the port's answer.
//
// Recovery runs before the pending marker is read (and therefore before
// anything of the application loads — the same point `src/Allegiance.Server/
// Program.cs:32-37` calls the applier): a `committed` journal is finished
// forward, an `applying` journal is rolled back from its backups, and a
// `backing-up` journal is abandoned because no application file was touched.
// A rolled-back attempt counts as a failed apply for the retry cap.
//
// Restoring is idempotent: restoring from a backup and deleting a created file
// can be repeated after a crash during the recovery itself.

use super::{journal, paths, state};
use crate::service::update_stage::feed::STAGING_DIR;
use crate::service::update_stage::state as stage_state;
use std::fs;
use std::io;
use std::path::Path;

/// What `recover` did at boot (`UpdateRecoveryAction`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum RecoveryAction {
    /// No journal at all: the normal path.
    None,
    /// An interrupted apply was rolled back; the tree is the old build.
    RolledBack,
    /// Rollback could not restore everything (a file stayed locked): the
    /// journal and backups are kept and the next start retries.
    RollbackIncomplete,
    /// The interrupted apply had already committed: the tree is the new build.
    Completed,
}

/// `UpdateRecoveryResult`: the action, the release and the C# detail text.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct RecoveryResult {
    pub action: RecoveryAction,
    pub version: String,
    pub detail: String,
}

/// `UpdateApplyRecovery.Recover`. Appends the C# log lines to `log`; an I/O
/// failure of the retry counter is returned (the C# `WritePending` throws out of
/// the catch block the same way).
pub fn recover(app_root: &Path, log: &mut Vec<String>) -> io::Result<RecoveryResult> {
    let Some(journal) = journal::read(app_root) else {
        return Ok(RecoveryResult {
            action: RecoveryAction::None,
            version: String::new(),
            detail: String::new(),
        });
    };
    let state_dir = stage_state::state_directory(app_root);
    let backup_dir = state_dir.join("apply-backup");

    if journal.is_committed() {
        // The whole tree and installed.json were new before the commit marker:
        // never undo a completed apply, just clear the state.
        state::clear_pending(app_root);
        journal::delete(app_root);
        paths::try_delete_directory(&backup_dir);
        paths::try_delete_directory(&state_dir.join(STAGING_DIR));
        log.push(format!(
            "[update] finished clearing an interrupted apply of {} (the new build was committed)",
            journal.version
        ));
        return Ok(RecoveryResult {
            action: RecoveryAction::Completed,
            version: journal.version,
            detail: "completed an already-committed apply".to_owned(),
        });
    }

    if journal.phase == journal::PHASE_BACKING_UP {
        // No application file was touched yet: abandon the attempt, keep the
        // staged bytes, count it like any other failed apply.
        journal::delete(app_root);
        paths::try_delete_directory(&backup_dir);
        if let Some(interrupted) = stage_state::read_pending(app_root) {
            state::record_apply_failure(app_root, &interrupted, log)?;
        }
        log.push(format!(
            "[update] abandoned the interrupted prepare of {} (no application file was touched)",
            journal.version
        ));
        return Ok(RecoveryResult {
            action: RecoveryAction::RolledBack,
            version: journal.version,
            detail: "abandoned an interrupted apply prepare; nothing was changed".to_owned(),
        });
    }

    let (complete, detail) = rollback(app_root, &journal, log);
    if let Some(pending) = stage_state::read_pending(app_root) {
        state::record_apply_failure(app_root, &pending, log)?;
    }

    if !complete {
        // Keep journal + backups: restoring is idempotent, the next start retries.
        log.push(format!(
            "[update] rollback of the interrupted apply of {} is incomplete ({}); it will be \
             retried on the next start",
            journal.version, detail
        ));
        return Ok(RecoveryResult {
            action: RecoveryAction::RollbackIncomplete,
            version: journal.version,
            detail: format!("rollback incomplete: {detail}"),
        });
    }

    log.push(format!(
        "[update] rolled back the interrupted apply of {}, keeping the current build",
        journal.version
    ));
    Ok(RecoveryResult {
        action: RecoveryAction::RolledBack,
        version: journal.version,
        detail: "rolled back an interrupted apply".to_owned(),
    })
}

/// `UpdateApplyRecovery.Rollback`: put every backed-up file (content and Unix
/// mode) back, delete every file the apply created, remove the directories it
/// created and — only when nothing failed — the journal and the backup copies.
/// Safe to run twice. Returns `(complete, detail)`; `detail` is
/// `restored {n}, removed {m}` on success and the first error otherwise.
pub fn rollback(
    app_root: &Path,
    journal: &journal::Journal,
    log: &mut Vec<String>,
) -> (bool, String) {
    let state_dir = stage_state::state_directory(app_root);
    let mut restored: u32 = 0;
    let mut removed: u32 = 0;
    let mut failures: u32 = 0;
    let mut first_error = String::new();
    // Before the phase is flipped to "applying" not one application file has
    // been touched, so its (possibly half-copied) backups must not be restored.
    let mutated = journal.phase != journal::PHASE_BACKING_UP;

    if mutated {
        for entry in &journal.restore {
            let result: io::Result<u32> = (|| {
                let target = paths::resolve(app_root, &entry.path)?;
                let backup = paths::resolve(&state_dir, &entry.backup)?;
                let mut restored_here = 0;
                if backup.exists() {
                    // A file that still holds its pre-apply bytes was never
                    // changed: re-applying the mode is enough.
                    if !paths::same_content(&backup, &target) {
                        paths::replace(&backup, &target, &entry.unix_mode)?;
                        restored_here += 1;
                    }
                    crate::service::update_stage::feed::apply_mode(&target, &entry.unix_mode)?;
                }
                // No backup (the crash hit the backup phase): the target was
                // never mutated, so there is nothing to undo for it.
                paths::delete_if_exists(&paths::temp_path(&target));
                Ok(restored_here)
            })();
            match result {
                Ok(count) => restored += count,
                Err(error) => {
                    failures += 1;
                    if first_error.is_empty() {
                        first_error = error.to_string();
                    }
                    log.push(format!(
                        "[update] could not restore {}: {error}",
                        entry.path
                    ));
                }
            }
        }
    }

    for rel in &journal.created {
        let result: io::Result<u32> = (|| {
            let target = paths::resolve(app_root, rel)?;
            let mut removed_here = 0;
            if target.exists() {
                fs::remove_file(&target)?;
                removed_here += 1;
            }
            paths::delete_if_exists(&paths::temp_path(&target));
            Ok(removed_here)
        })();
        match result {
            Ok(count) => removed += count,
            Err(error) => {
                failures += 1;
                if first_error.is_empty() {
                    first_error = error.to_string();
                }
                log.push(format!("[update] could not remove {rel}: {error}"));
            }
        }
    }

    // Deepest first, and only when empty: the player may have put files there.
    let mut directories: Vec<&String> = journal.created_directories.iter().collect();
    directories.sort_by(|left, right| {
        let depth = |value: &str| value.matches('/').count();
        depth(right).cmp(&depth(left)).then_with(|| right.cmp(left))
    });
    for rel in directories {
        let result: io::Result<()> = (|| {
            let dir = paths::resolve(app_root, rel)?;
            if dir.is_dir() {
                let empty = fs::read_dir(&dir)?.next().is_none();
                if empty {
                    fs::remove_dir(&dir)?;
                }
            }
            Ok(())
        })();
        if let Err(error) = result {
            // A directory left behind is cosmetic; the files are what matter.
            log.push(format!("[update] left directory {rel} in place: {error}"));
        }
    }

    if failures == 0 {
        // The atomic-write temp of installed.json, not a replace temp.
        let mut installed_temp = stage_state::installed_path(app_root).into_os_string();
        installed_temp.push(".tmp");
        paths::delete_if_exists(std::path::Path::new(&installed_temp));
        journal::delete(app_root);
        paths::try_delete_directory(&state_dir.join("apply-backup"));
        return (true, format!("restored {restored}, removed {removed}"));
    }
    (false, first_error)
}
