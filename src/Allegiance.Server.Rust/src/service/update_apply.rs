//! Apply and recover staged updates (RS-H68): the server half that runs at the
//! next start.
//!
//! Ports `src/Allegiance.Update/UpdateApplier.cs` and
//! `src/Allegiance.Update/UpdateApplyJournal.cs` (the P976 transaction: pre-
//! verification, journal, backups, atomic replace, commit, rollback, retry cap
//! and the discard tombstone) and the startup call site
//! `src/Allegiance.Server/Program.cs:32-37` (apply before the world loads).
//! Consumes exactly what `service::update_stage` (RS-H67) stages:
//! `autoupdate/pending.json`, `autoupdate/staged-manifest.json` and
//! `autoupdate/staging`, through that module's public state/feed types.
//!
//! Native vs port policy:
//! * **native** — the staged files are moved from the download folder into the
//!   install folder and the process restarts. `MoveFilesThenRestartOrRelogOn`
//!   (`clintlib/AutoDownload.cpp:964-980`) calls
//!   `CAutoDownloadUtil::MoveFiles` (`clintlib/AutoDownload.h:230-278`), which
//!   `MoveFile`s one file at a time; on the first failure only the single file
//!   it was registering is moved back (`AutoDownload.h:262-268`) and the caller
//!   can only report "Error while moving downloaded files (be sure dest file
//!   isn't already open)". The restart flag is `m_bNeedToRestart`, cleared in
//!   `BeginUpdate` (`AutoDownload.cpp:239-240`, set at `:523`, read at `:923`);
//!   the standalone server updater relaunches the post-update program as an EXE
//!   or a service after a successful move (`AutoUpdate/AutoUpdate.cpp:54-109`,
//!   the standalone `BeginUpdate` at `:325-356`).
//! * **C# port policy** — failure atomicity. The whole staged set is verified
//!   before the first mutation; the journal is written into
//!   `autoupdate/apply-journal.json` before the tree is touched; every replaced
//!   or deleted file (and `installed.json`) is backed up with its Unix mode; a
//!   target is replaced through a same-directory temp and an atomic rename;
//!   `installed.json` is written only at commit; any error restores every
//!   backup and deletes every created file; a crash is recovered on the next
//!   start (roll back `applying`, finish `committed`, abandon `backing-up`); a
//!   bad stage is discarded after three failed attempts and the version is
//!   tombstoned in `autoupdate/discarded.json` (P976). None of that existed in
//!   native; the journal is the missing half of the move-then-restart step.
//!
//! Boundaries:
//! * the on-disk contract (`pending.json`, `installed.json`,
//!   `apply-journal.json`, `discarded.json`) is byte-compatible with
//!   System.Text.Json, because either port may recover what the other wrote;
//! * the state root is a directory separate from the application tree
//!   (`<appRoot>/autoupdate`, the C# `UpdateState.StateDirectory`); nothing in
//!   the apply writes outside it except the journal's guarded targets, and a
//!   deployment may keep it on another filesystem;
//! * the Windows mapped-module lock is a documented no-op here (the port
//!   targets linux-x64, where a rename over a mapped file is safe); see
//!   `paths::is_locked_by_running_process`;
//! * the startup wiring into `main.rs` is RS-H69/H80; this module exposes
//!   [`apply_pending_at_startup`] only;
//! * fault injection is an owned, opt-in parameter (`ApplyOptions.fault`), never
//!   set in production: it drives the module tests and the differential, and
//!   the "process death" action stops the run with the journal on disk exactly
//!   like a kill.
pub mod applier;
pub mod journal;
pub mod paths;
pub mod recovery;
pub mod state;

pub use applier::{
    ApplyAbort, ApplyFault, ApplyOptions, ApplyOutcome, ApplyReport, ApplyStep, FaultAction,
    apply_pending, apply_pending_at_startup, apply_pending_if_any,
};
pub use journal::{
    FILE_NAME as JOURNAL_FILE_NAME, Journal, JournalEntry, PHASE_APPLYING, PHASE_BACKING_UP,
    PHASE_COMMITTED, TEMP_SUFFIX,
};
pub use recovery::{RecoveryAction, RecoveryResult, recover, rollback};
