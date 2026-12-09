// The apply transaction (RS-H68) — `UpdateApplier` in Rust.
//
// Source: `src/Allegiance.Update/UpdateApplier.cs` (`ApplyPendingIfAny :245-263`,
// `ApplyPending :265-448`, `CollectMissingDirectories :450-465`,
// `UpdateApplyOutcome :468-469`), with `UpdateApplyJournal.cs` (journal,
// recovery, paths) and `src/Allegiance.Server/Program.cs:32-37` (the apply runs
// before the world loads, at the very top of `Main`).
//
// Rule classification:
// * **Native shape** — staged files are moved from the download folder into the
//   install folder and the process is restarted
//   (`clintlib/AutoDownload.cpp:964-980`; the moves in
//   `clintlib/AutoDownload.h:230-278`; the restart flag cleared at
//   `clintlib/AutoDownload.cpp:239-240`; the standalone server updater relaunch
//   `AutoUpdate/AutoUpdate.cpp:54-109`, `:325-356`).
// * **C# port policy** — failure atomicity is new: verify the whole staged set
//   first, write a journal before the first mutation, back every replaced or
//   deleted file up (content + Unix mode), replace through a same-directory temp
//   and an atomic rename, commit `installed.json` last, roll back on any error,
//   recover a crash on the next start, bound a bad stage at
//   `MAX_APPLY_ATTEMPTS` (three) attempts and tombstone the version (P976).
//   Native had no rollback: only the single file it was registering was moved
//   back (`clintlib/AutoDownload.h:262-268`), and the caller could only report
//   "Error while moving downloaded files (be sure dest file isn't already open)"
//   (`clintlib/AutoDownload.cpp:964-978`).
//
// The installed layout is the C# contract: `<appRoot>/autoupdate/{pending.json,
// staged-manifest.json, staging/, installed.json, apply-journal.json,
// apply-backup/, discarded.json}`. The state root is a separate directory from
// the application tree (nothing in the apply ever writes outside
// `autoupdate/`, except through the journal's guarded targets), and a deployment
// may keep that directory on another filesystem by mounting or symlinking it at
// `<appRoot>/autoupdate` — the C# `UpdateState.StateDirectory` layout has that
// property too (the differential's `separate-roots` case proves it).

use super::{journal, paths, recovery, state};
use crate::service::update_stage::feed::{
    self, Manifest, ManifestFile, PendingUpdate, STAGING_DIR,
};
use crate::service::update_stage::state as stage_state;
use sha2::Digest as _;
use std::collections::BTreeSet;
use std::fs;
use std::io::{self, Read};
use std::path::{Path, PathBuf};

/// The boundaries a fault can be injected at (the C# `UpdateApplyStep`,
/// `UpdateApplyJournal.cs:129-147`). Production never sets
/// [`ApplyOptions::fault`]; the module tests and the differential drive every
/// one of them.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub enum ApplyStep {
    /// A staged file finished its pre-verification (no mutation yet).
    Verify,
    /// A backup copy was written (inside the state directory only).
    Backup,
    /// The replacement temp file got its final Unix mode (target untouched).
    Mode,
    /// A target was atomically replaced.
    AfterCopy,
    /// An obsolete file was deleted.
    AfterDelete,
    /// Every target is new; the journal is still `applying`.
    BeforeCommit,
    /// `installed.json` is written but the journal is still `applying`.
    AfterInstalled,
    /// The journal says `committed` (recovery only cleans up).
    AfterCommit,
}

impl ApplyStep {
    /// The C# enum name (`UpdateApplyStep.ToString()`), for diagnostics.
    pub fn as_str(self) -> &'static str {
        match self {
            ApplyStep::Verify => "Verify",
            ApplyStep::Backup => "Backup",
            ApplyStep::Mode => "Mode",
            ApplyStep::AfterCopy => "AfterCopy",
            ApplyStep::AfterDelete => "AfterDelete",
            ApplyStep::BeforeCommit => "BeforeCommit",
            ApplyStep::AfterInstalled => "AfterInstalled",
            ApplyStep::AfterCommit => "AfterCommit",
        }
    }

    /// The step as the injected fault names it (`after-copy#1`).
    pub fn label(self) -> &'static str {
        match self {
            ApplyStep::Verify => "verify",
            ApplyStep::Backup => "backup",
            ApplyStep::Mode => "mode",
            ApplyStep::AfterCopy => "after-copy",
            ApplyStep::AfterDelete => "after-delete",
            ApplyStep::BeforeCommit => "before-commit",
            ApplyStep::AfterInstalled => "after-installed",
            ApplyStep::AfterCommit => "after-commit",
        }
    }

    fn index(self) -> usize {
        self as usize
    }

    /// The step named by its C# enum name (`"AfterCopy"`), for the differential
    /// and the tests.
    pub fn parse(name: &str) -> Option<Self> {
        Some(match name {
            "Verify" => ApplyStep::Verify,
            "Backup" => ApplyStep::Backup,
            "Mode" => ApplyStep::Mode,
            "AfterCopy" => ApplyStep::AfterCopy,
            "AfterDelete" => ApplyStep::AfterDelete,
            "BeforeCommit" => ApplyStep::BeforeCommit,
            "AfterInstalled" => ApplyStep::AfterInstalled,
            "AfterCommit" => ApplyStep::AfterCommit,
            _ => return None,
        })
    }
}

/// What an injected fault does (`UpdateApplyTestSeam.OnStep` in the C# tests:
/// throw an `IOException` to fail the transaction, throw a plain exception to
/// stand in for a power loss).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum FaultAction {
    /// An uncaught fault: the process stops with the journal (and any partial
    /// tree) on disk, exactly like a kill. No rollback, no attempt count.
    Die,
    /// A caught I/O failure: the transaction rolls back and counts the attempt.
    Fail,
}

/// One injected fault: the `ordinal`-th occurrence of `step` (1-based, counted
/// per step as the C# seam sees them).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ApplyFault {
    pub step: ApplyStep,
    pub ordinal: u32,
    pub action: FaultAction,
}

impl ApplyFault {
    /// Die at the `ordinal`-th occurrence of `step` (a simulated process death).
    pub fn die_at(step: ApplyStep, ordinal: u32) -> Self {
        Self {
            step,
            ordinal,
            action: FaultAction::Die,
        }
    }

    /// Fail (caught, then rolled back) at the `ordinal`-th occurrence of `step`.
    pub fn fail_at(step: ApplyStep, ordinal: u32) -> Self {
        Self {
            step,
            ordinal,
            action: FaultAction::Fail,
        }
    }
}

/// The applier's inputs (`UpdateApplier.ApplyPendingIfAny(appRoot, log)` plus the
/// owned fault seam). Production constructs it with [`ApplyOptions::new`]; the
/// tests and the differential set `fault`.
#[derive(Clone, Copy, Debug)]
pub struct ApplyOptions<'a> {
    /// The application tree. The state lives in `<app_root>/autoupdate`.
    pub app_root: &'a Path,
    /// Test-only fault injection; `None` in production.
    pub fault: Option<ApplyFault>,
}

impl<'a> ApplyOptions<'a> {
    pub fn new(app_root: &'a Path) -> Self {
        Self {
            app_root,
            fault: None,
        }
    }

    /// The same run with a fault injected (tests and the differential only).
    pub fn with_fault(app_root: &'a Path, fault: ApplyFault) -> Self {
        Self {
            app_root,
            fault: Some(fault),
        }
    }
}

/// The result of an apply run (`UpdateApplyOutcome`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ApplyOutcome {
    pub applied: bool,
    /// The release the run was about (the C# outcome is nullable).
    pub version: Option<String>,
    pub detail: String,
}

impl ApplyOutcome {
    fn new(applied: bool, version: Option<String>, detail: impl Into<String>) -> Self {
        Self {
            applied,
            version,
            detail: detail.into(),
        }
    }
}

/// A fault the applier deliberately does not catch: an injected process death,
/// or the retry counter that could not be written (the C# `WritePending`
/// throwing out of the catch block). The caller is expected to stop; the
/// journal and the partial tree stay on disk for the next start.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ApplyAbort {
    pub detail: String,
}

/// What one boot's apply did.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ApplyReport {
    Outcome(ApplyOutcome),
    Aborted(ApplyAbort),
}

#[derive(Debug)]
enum RunError {
    /// A C#-catchable failure (`IOException`/`InvalidDataException`/...): roll
    /// back and count the attempt.
    Caught(String),
    /// C# would not catch it: stop with the journal on disk.
    Abort(String),
}

impl RunError {
    fn caught(message: impl Into<String>) -> Self {
        RunError::Caught(message.into())
    }
}

fn caught_io(error: io::Error) -> RunError {
    RunError::Caught(error.to_string())
}

/// `UpdateApplier.ApplyPendingIfAny`: recovery first, then at most one apply
/// attempt in this boot.
pub fn apply_pending_if_any(options: &ApplyOptions<'_>, log: &mut Vec<String>) -> ApplyReport {
    let app_root = options.app_root;
    let recovery = match recovery::recover(app_root, log) {
        Ok(recovery) => recovery,
        Err(error) => {
            return ApplyReport::Aborted(ApplyAbort {
                detail: error.to_string(),
            });
        }
    };
    match recovery.action {
        recovery::RecoveryAction::Completed => {
            return ApplyReport::Outcome(ApplyOutcome::new(
                true,
                Some(recovery.version),
                recovery.detail,
            ));
        }
        recovery::RecoveryAction::RolledBack | recovery::RecoveryAction::RollbackIncomplete => {
            // Never write to the tree again in the same boot after a rollback.
            return ApplyReport::Outcome(ApplyOutcome::new(
                false,
                Some(recovery.version),
                recovery.detail,
            ));
        }
        recovery::RecoveryAction::None => {}
    }

    match stage_state::read_pending(app_root) {
        None => ApplyReport::Outcome(ApplyOutcome::new(false, None, "no pending update")),
        Some(pending) => apply_pending(options, &pending, log),
    }
}

/// `UpdateApplier.ApplyPending`: one atomic, journaled apply attempt.
pub fn apply_pending(
    options: &ApplyOptions<'_>,
    pending: &PendingUpdate,
    log: &mut Vec<String>,
) -> ApplyReport {
    let app_root = options.app_root;
    if journal::exists(app_root) {
        return ApplyReport::Outcome(ApplyOutcome::new(
            false,
            Some(pending.version.clone()),
            "an interrupted apply is still journaled; it must be recovered first",
        ));
    }

    let mut journal_slot: Option<journal::Journal> = None;
    let mut steps = StepCounter::new(options.fault);
    match run_apply(options, pending, &mut steps, &mut journal_slot, log) {
        Ok(outcome) => ApplyReport::Outcome(outcome),
        Err(RunError::Abort(detail)) => ApplyReport::Aborted(ApplyAbort { detail }),
        Err(RunError::Caught(detail)) => {
            // A failure after the journal says "committed" (cleanup, the log
            // line) must never roll a complete new tree back or re-count the
            // attempt: the next boot's recovery finishes the cleanup forward.
            if journal_slot
                .as_ref()
                .is_some_and(journal::Journal::is_committed)
            {
                log.push(format!(
                    "[update] applied {}; cleanup is finished on the next start ({detail})",
                    pending.version
                ));
                return ApplyReport::Outcome(ApplyOutcome::new(
                    true,
                    Some(pending.version.clone()),
                    format!("applied; cleanup deferred: {detail}"),
                ));
            }

            // "Keeping the current build" is only reported once the tree really
            // is the old build: no journal means nothing was mutated, and a
            // journal must roll back completely before the claim is made.
            let mut current_build_kept = journal_slot.is_none();
            let mut detail = detail;
            if let Some(open) = journal_slot.as_ref() {
                let (complete, rollback_detail) = recovery::rollback(app_root, open, log);
                current_build_kept = complete;
                detail = if complete {
                    format!("{detail} (rolled back: {rollback_detail})")
                } else {
                    format!("{detail} (rollback incomplete: {rollback_detail})")
                };
            }

            log.push(if current_build_kept {
                format!("[update] apply failed, keeping the current build: {detail}")
            } else {
                format!(
                    "[update] apply failed and its rollback could not finish ({detail}); it is \
                     retried before the app loads on the next start"
                )
            });
            if let Err(error) = state::record_apply_failure(app_root, pending, log) {
                return ApplyReport::Aborted(ApplyAbort {
                    detail: error.to_string(),
                });
            }
            ApplyReport::Outcome(ApplyOutcome::new(
                false,
                Some(pending.version.clone()),
                detail,
            ))
        }
    }
}

/// The startup entry point `main` will call (RS-H69/H80 wires it; RS-H68 does
/// not touch `main.rs`). Never injects a fault, so a process death cannot arise
/// from it; the abort branch only serves the retry-counter escape and reports
/// the failure as an outcome, exactly like the C# `Program.cs:32-37` call that
/// only logs and keeps the old build.
pub fn apply_pending_at_startup(app_root: &Path, log: &mut Vec<String>) -> ApplyOutcome {
    match apply_pending_if_any(&ApplyOptions::new(app_root), log) {
        ApplyReport::Outcome(outcome) => outcome,
        ApplyReport::Aborted(abort) => ApplyOutcome::new(false, None, abort.detail),
    }
}

/// The C# `UpdateApplyTestSeam`: counts every boundary hit and fires the
/// configured fault once.
struct StepCounter {
    fault: Option<ApplyFault>,
    counts: [u32; 8],
}

impl StepCounter {
    fn new(fault: Option<ApplyFault>) -> Self {
        Self {
            fault,
            counts: [0; 8],
        }
    }

    fn step(&mut self, step: ApplyStep, _path: &str) -> Result<(), RunError> {
        let count = &mut self.counts[step.index()];
        *count += 1;
        let Some(fault) = self.fault else {
            return Ok(());
        };
        if fault.step != step || fault.ordinal != *count {
            return Ok(());
        }
        match fault.action {
            FaultAction::Die => Err(RunError::Abort(format!(
                "injected death at {}#{count}",
                step.label()
            ))),
            FaultAction::Fail => Err(RunError::caught(format!(
                "injected: {}#{count}",
                step.label()
            ))),
        }
    }
}

struct Install {
    entry: ManifestFile,
    rel: String,
    staged: PathBuf,
    target: PathBuf,
}

fn run_apply(
    options: &ApplyOptions<'_>,
    pending: &PendingUpdate,
    steps: &mut StepCounter,
    journal_slot: &mut Option<journal::Journal>,
    log: &mut Vec<String>,
) -> Result<ApplyOutcome, RunError> {
    let app_root = options.app_root;
    let state_dir = stage_state::state_directory(app_root);

    // The staging manifest is the truth about what was verified at download
    // time; re-verify every staged file against it before touching the tree.
    let staged_manifest = match fs::read(state_dir.join(feed::STAGED_MANIFEST_FILE)) {
        Ok(bytes) => feed::parse_manifest(&bytes)
            .ok_or_else(|| RunError::caught("staged manifest missing or unreadable"))?,
        Err(_) => return Err(RunError::caught("staged manifest missing or unreadable")),
    };
    // `stagedManifest.Files.ToDictionary(f => f.Path, ...)` throws on a duplicate
    // key; the C# catch turns that `ArgumentException` into a failed attempt.
    let mut by_path: std::collections::BTreeMap<&str, &ManifestFile> =
        std::collections::BTreeMap::new();
    for file in &staged_manifest.files {
        if by_path.insert(file.path.as_str(), file).is_some() {
            return Err(RunError::caught(format!(
                "An item with the same key has already been added. Key: {}",
                file.path
            )));
        }
    }

    // ---- 1. Pre-verify the WHOLE staged set (no mutation). ----------------
    let mut installs: Vec<Install> = Vec::new();
    let mut restorations: Vec<(String, String)> = Vec::new();
    let mut creations: Vec<String> = Vec::new();
    let mut obsolete: Vec<String> = Vec::new();
    let mut planned: BTreeSet<String> = BTreeSet::new();

    for named in &pending.files {
        let Some(safe) = feed::normalize_feed_path(named) else {
            return Err(RunError::caught(format!(
                "pending update names an unsafe path: {named}"
            )));
        };
        if feed::is_state_path(&safe) {
            return Err(RunError::caught(format!(
                "pending update names the updater's own state: {named}"
            )));
        }
        if !planned.insert(safe.clone()) {
            continue;
        }
        let Some(entry) = by_path.get(safe.as_str()) else {
            return Err(RunError::caught(format!(
                "pending update names {safe}, which the staged manifest does not carry"
            )));
        };

        let staged = state_dir
            .join(STAGING_DIR)
            .join(safe.replace('/', std::path::MAIN_SEPARATOR_STR));
        if !staged.is_file() {
            return Err(RunError::caught(format!("staged file {safe} is missing")));
        }
        let length = fs::metadata(&staged).map_err(caught_io)?.len();
        if length != entry.size {
            return Err(RunError::caught(format!(
                "staged file {safe} is {length} bytes, the manifest says {}",
                entry.size
            )));
        }
        let digest = sha256_file(&staged).map_err(caught_io)?;
        if !digest.eq_ignore_ascii_case(&entry.sha256) {
            return Err(RunError::caught(format!(
                "staged file {safe} failed its SHA-256 re-verification"
            )));
        }

        let target = paths::resolve(app_root, &safe).map_err(caught_io)?;
        if paths::is_locked_by_running_process(&target) {
            return Err(RunError::caught(format!(
                "{safe} is loaded by the running process and cannot be replaced on Windows"
            )));
        }
        if target.exists() {
            restorations.push((
                safe.clone(),
                paths::current_mode(&target).map_err(caught_io)?,
            ));
        } else {
            creations.push(safe.clone());
        }
        installs.push(Install {
            entry: (*entry).clone(),
            rel: safe.clone(),
            staged,
            target,
        });
        steps.step(ApplyStep::Verify, &safe)?;
    }

    for named in &pending.obsolete_files {
        let Some(safe) = feed::normalize_feed_path(named) else {
            continue; // never outside the app root
        };
        if feed::is_state_path(&safe) {
            continue; // never our own state
        }
        if !planned.insert(safe.clone()) {
            continue; // replaced, not deleted
        }
        let target = paths::resolve(app_root, &safe).map_err(caught_io)?;
        if !target.exists() {
            continue; // already gone
        }
        restorations.push((
            safe.clone(),
            paths::current_mode(&target).map_err(caught_io)?,
        ));
        obsolete.push(safe);
    }

    // installed.json is only written at commit, but a rollback must be able to
    // restore the old one: back it up like any other replace.
    let installed_path = stage_state::installed_path(app_root);
    let installed_rel = paths::relative(app_root, &installed_path);
    if installed_path.exists() {
        restorations.push((
            installed_rel,
            paths::current_mode(&installed_path).map_err(caught_io)?,
        ));
    } else {
        creations.push(installed_rel);
    }

    // ---- 2. Journal + backups (nothing in the app tree touched yet). ------
    let backup_dir = state_dir.join("apply-backup");
    paths::try_delete_directory(&backup_dir); // no journal => stale leftovers
    fs::create_dir_all(&backup_dir).map_err(caught_io)?;

    let mut created_directories: Vec<String> = Vec::new();
    for install in &installs {
        collect_missing_directories(app_root, &install.target, &mut created_directories);
    }

    let mut journal = journal::Journal::new(&pending.version);
    journal.restore = restorations
        .iter()
        .enumerate()
        .map(|(index, (rel, mode))| journal::JournalEntry {
            path: rel.clone(),
            backup: format!("apply-backup/{index}"),
            unix_mode: mode.clone(),
        })
        .collect();
    journal.created = creations.clone();
    journal.created_directories = created_directories;
    write_journal(app_root, &journal, journal_slot)?;

    for (index, (rel, mode)) in restorations.iter().enumerate() {
        let backup = backup_dir.join(index.to_string());
        let source = paths::resolve(app_root, rel).map_err(caught_io)?;
        fs::copy(&source, &backup).map_err(caught_io)?;
        feed::apply_mode(&backup, mode).map_err(caught_io)?;
        steps.step(ApplyStep::Backup, rel)?;
    }

    // Every backup is on disk now: from here on the tree may be mutated, so the
    // journal must say so before the first target changes.
    journal.phase = journal::PHASE_APPLYING.to_owned();
    write_journal(app_root, &journal, journal_slot)?;

    // ---- 3. Apply: atomic replace per file, then the deletions. -----------
    let mut applied: u32 = 0;
    for install in &installs {
        let temp = paths::temp_path(&install.target);
        if let Some(parent) = install.target.parent() {
            fs::create_dir_all(parent).map_err(caught_io)?;
        }
        fs::copy(&install.staged, &temp).map_err(caught_io)?;
        feed::apply_mode(&temp, &install.entry.unix_mode).map_err(caught_io)?;
        steps.step(ApplyStep::Mode, &install.rel)?;
        fs::rename(&temp, &install.target).map_err(caught_io)?;
        applied += 1;
        steps.step(ApplyStep::AfterCopy, &install.rel)?;
    }

    let mut removed: u32 = 0;
    for rel in &obsolete {
        fs::remove_file(paths::resolve(app_root, rel).map_err(caught_io)?).map_err(caught_io)?;
        removed += 1;
        steps.step(ApplyStep::AfterDelete, rel)?;
    }

    // ---- 4. Commit: installed.json, journal phase, then cleanup. ----------
    steps.step(ApplyStep::BeforeCommit, &pending.version)?;
    let installed_manifest = Manifest {
        version: pending.version.clone(),
        generated_at_utc: staged_manifest.generated_at_utc.clone(),
        files: staged_manifest.files.clone(),
    };
    state::write_installed(app_root, &installed_manifest).map_err(caught_io)?;
    steps.step(ApplyStep::AfterInstalled, &pending.version)?;
    journal.phase = journal::PHASE_COMMITTED.to_owned();
    write_journal(app_root, &journal, journal_slot)?;
    steps.step(ApplyStep::AfterCommit, &pending.version)?;

    state::clear_pending(app_root);
    journal::delete(app_root);
    paths::try_delete_directory(&backup_dir);
    paths::try_delete_directory(&stage_state::staging_root(app_root));

    log.push(format!(
        "[update] applied {}: {applied} file(s) replaced, {removed} removed",
        pending.version
    ));
    Ok(ApplyOutcome::new(
        true,
        Some(pending.version.clone()),
        format!("applied {applied}, removed {removed}"),
    ))
}

/// Assign the journal *before* writing it, exactly as the C# local variable is
/// assigned before `UpdateApplyJournal.Write`: a failed write is recovered with
/// the journal the transaction believed it had.
fn write_journal(
    app_root: &Path,
    journal: &journal::Journal,
    slot: &mut Option<journal::Journal>,
) -> Result<(), RunError> {
    *slot = Some(journal.clone());
    journal::write(app_root, journal).map_err(caught_io)
}

/// Streamed SHA-256 of a file (lowercase hex), the C# `SHA256.HashData(fs)`.
fn sha256_file(path: &Path) -> io::Result<String> {
    let mut digest = sha2::Sha256::new();
    let mut file = fs::File::open(path)?;
    let mut buffer = vec![0u8; 64 * 1024];
    loop {
        let read = file.read(&mut buffer)?;
        if read == 0 {
            break;
        }
        digest.update(&buffer[..read]);
    }
    let digest = digest.finalize();
    let mut hex = String::with_capacity(64);
    for byte in digest {
        hex.push_str(&format!("{byte:02x}"));
    }
    Ok(hex)
}

/// The directories a target's path needs that do not exist yet, shallow first,
/// relative to the application root (rolled back when empty)
/// (`UpdateApplier.CollectMissingDirectories`).
fn collect_missing_directories(app_root: &Path, target: &Path, created: &mut Vec<String>) {
    let mut missing: Vec<String> = Vec::new();
    let mut directory = target.parent();
    while let Some(dir) = directory {
        if dir.exists() || !paths::is_under(app_root, dir) {
            break;
        }
        let rel = paths::relative(app_root, dir);
        if rel.is_empty() || rel == "." {
            break;
        }
        missing.push(rel);
        directory = dir.parent();
    }
    missing.reverse();
    for rel in missing {
        if !created.contains(&rel) {
            created.push(rel);
        }
    }
}
