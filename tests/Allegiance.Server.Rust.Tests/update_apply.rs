#![forbid(unsafe_code)]
//! RS-H68 apply and recover: the brief's cases at module level — a clean
//! transactional apply (atomic replace, obsolete removal, mode preservation,
//! `installed.json`), pre-verification refusals, the journal and its C# byte
//! shape, a crash at every persistent step followed by recovery on the next
//! boot, the retry cap with the P976 tombstone, and a state directory on a
//! separate physical directory.
//!
//! The C# oracle (`tools/rs-apply-oracle/`) is authoritative for the
//! cross-language differential and the real-child-process restart proof; these
//! tests pin the decisions in process.
use allegiance_server::service::update_apply::{
    self, ApplyFault, ApplyOptions, ApplyReport, ApplyStep,
};
use allegiance_server::service::update_stage::{
    feed::{self, DiscardRecord, Manifest, ManifestFile, PendingUpdate},
    state as stage_state,
};
use sha2::Digest as _;
use std::collections::BTreeMap;
use std::fs;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU32, Ordering};

const STAMP: &str = "2026-01-02T03:04:05+00:00";

static COUNTER: AtomicU32 = AtomicU32::new(0);

/// A disposable application tree under the process temp dir.
struct TempRoot(PathBuf);

impl TempRoot {
    fn new(name: &str) -> Self {
        let id = COUNTER.fetch_add(1, Ordering::Relaxed);
        let path = std::env::temp_dir().join(format!("rs-h68-{name}-{}-{id}", std::process::id()));
        let _ = fs::remove_dir_all(&path);
        fs::create_dir_all(&path).expect("temp root");
        Self(path)
    }

    fn path(&self) -> &Path {
        &self.0
    }
}

impl Drop for TempRoot {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

fn sha(bytes: &[u8]) -> String {
    let digest = sha2::Sha256::digest(bytes);
    let mut hex = String::with_capacity(64);
    for byte in digest {
        hex.push_str(&format!("{byte:02x}"));
    }
    hex
}

fn write(app: &Path, rel: &str, body: &str, mode: &str) {
    let path = app.join(rel.replace('/', std::path::MAIN_SEPARATOR_STR));
    fs::create_dir_all(path.parent().expect("parent")).expect("mkdir");
    fs::write(&path, body).expect("write");
    feed::apply_mode(&path, mode).expect("mode");
}

/// The v1 tree every test starts from.
fn initial_tree(app: &Path) {
    write(app, "bin/game.dll", "old-game", "644");
    write(app, "bin/second.dll", "old-second", "644");
    write(app, "old.txt", "old-only", "644");
    write(app, "player-notes.txt", "mine", "644");
    write(app, "launcher.sh", "#!/bin/sh\nrun old", "755");

    let files = fs::read_dir(app.join("bin"))
        .expect("bin")
        .flatten()
        .map(|entry| entry.path())
        .chain([
            app.join("old.txt"),
            app.join("player-notes.txt"),
            app.join("launcher.sh"),
        ])
        .map(|path| {
            let rel = path
                .strip_prefix(app)
                .expect("rel")
                .to_string_lossy()
                .replace('\\', "/");
            let bytes = fs::read(&path).expect("read");
            ManifestFile {
                path: rel,
                size: bytes.len() as u64,
                sha256: sha(&bytes),
                unix_mode: if bytes.starts_with(b"#!/bin/sh") {
                    "755".to_owned()
                } else {
                    "644".to_owned()
                },
                asset_name: None,
            }
        })
        .collect();
    update_apply::state::write_installed(
        app,
        &Manifest {
            version: "1.0.0".to_owned(),
            generated_at_utc: STAMP.to_owned(),
            files,
        },
    )
    .expect("installed");
}

/// Stage exactly what RS-H67 leaves behind: verified staging bytes, the
/// manifest snapshot and the marker.
fn stage(app: &Path, version: &str, files: &[(&str, &str, &str)], obsolete: &[&str]) {
    let staging = stage_state::staging_root(app);
    if staging.exists() {
        fs::remove_dir_all(&staging).expect("clean staging");
    }
    let mut entries = Vec::new();
    for (rel, body, mode) in files {
        let staged =
            stage_state::write_staged_file(&staging, rel, body.as_bytes(), mode).expect("staged");
        let _ = staged;
        entries.push(ManifestFile {
            path: (*rel).to_owned(),
            size: body.len() as u64,
            sha256: sha(body.as_bytes()),
            unix_mode: (*mode).to_owned(),
            asset_name: None,
        });
    }
    entries.sort_by(|left, right| left.path.cmp(&right.path));
    let manifest = Manifest {
        version: version.to_owned(),
        generated_at_utc: STAMP.to_owned(),
        files: entries,
    };
    fs::write(
        stage_state::staged_manifest_path(app),
        feed::serialize_manifest(&manifest),
    )
    .expect("staged manifest");
    stage_state::write_pending(
        app,
        &PendingUpdate {
            version: version.to_owned(),
            files: files.iter().map(|(rel, _, _)| (*rel).to_owned()).collect(),
            obsolete_files: obsolete.iter().map(|rel| (*rel).to_owned()).collect(),
            attempts: 0,
        },
    )
    .expect("pending");
}

/// The v2 release used by most tests.
fn stage_v2(app: &Path) {
    stage(
        app,
        "2.0.0",
        &[
            ("bin/game.dll", "new-game", "644"),
            ("bin/second.dll", "new-second", "644"),
            ("launcher.sh", "#!/bin/sh\nrun new", "755"),
            ("newdir/created.dll", "brand-new", "644"),
        ],
        &["old.txt"],
    );
}

/// Every application file (the state directory excluded) with its SHA-256 and
/// Unix mode: "byte-identical" in one comparison.
fn snapshot(app: &Path) -> BTreeMap<String, String> {
    let mut result = BTreeMap::new();
    if !app.is_dir() {
        return result;
    }
    let mut stack = vec![app.to_path_buf()];
    while let Some(directory) = stack.pop() {
        for entry in fs::read_dir(&directory).expect("read").flatten() {
            let path = entry.path();
            if path.is_dir() {
                stack.push(path);
                continue;
            }
            let rel = path
                .strip_prefix(app)
                .expect("rel")
                .to_string_lossy()
                .replace('\\', "/");
            if rel.starts_with("autoupdate/") {
                continue;
            }
            let bytes = fs::read(&path).expect("bytes");
            result.insert(rel, format!("{}:{}", sha(&bytes), mode(&path)));
        }
    }
    result
}

#[cfg(unix)]
fn mode(path: &Path) -> String {
    use std::os::unix::fs::PermissionsExt as _;
    format!(
        "{:o}",
        fs::metadata(path).expect("meta").permissions().mode() & 0o777
    )
}

#[cfg(not(unix))]
fn mode(_path: &Path) -> String {
    "644".to_owned()
}

fn run(app: &Path, fault: Option<ApplyFault>) -> (ApplyReport, Vec<String>) {
    let mut log = Vec::new();
    let options = ApplyOptions {
        app_root: app,
        fault,
    };
    let report = update_apply::apply_pending_if_any(&options, &mut log);
    (report, log)
}

fn outcome(report: ApplyReport) -> update_apply::ApplyOutcome {
    match report {
        ApplyReport::Outcome(outcome) => outcome,
        ApplyReport::Aborted(abort) => panic!("unexpected abort: {}", abort.detail),
    }
}

// ---------------------------------------------------------------------------
// The transaction
// ---------------------------------------------------------------------------

#[test]
fn the_success_path_applies_everything() {
    let temp = TempRoot::new("success");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);

    let (report, log) = run(app, None);
    let outcome = outcome(report);

    assert!(outcome.applied, "{}", outcome.detail);
    assert_eq!(outcome.version.as_deref(), Some("2.0.0"));
    assert_eq!(
        fs::read_to_string(app.join("bin/game.dll")).unwrap(),
        "new-game"
    );
    assert_eq!(
        fs::read_to_string(app.join("bin/second.dll")).unwrap(),
        "new-second"
    );
    assert_eq!(
        fs::read_to_string(app.join("launcher.sh")).unwrap(),
        "#!/bin/sh\nrun new"
    );
    assert_eq!(
        fs::read_to_string(app.join("newdir/created.dll")).unwrap(),
        "brand-new"
    );
    assert!(
        !app.join("old.txt").exists(),
        "the obsolete file is removed"
    );
    assert_eq!(
        fs::read_to_string(app.join("player-notes.txt")).unwrap(),
        "mine",
        "a player file no manifest named survives"
    );
    assert_eq!(stage_state::resolve_installed_version(app), "2.0.0");
    assert!(stage_state::read_pending(app).is_none());
    assert!(!update_apply::journal::exists(app));
    assert!(
        !stage_state::state_directory(app)
            .join("apply-backup")
            .exists()
    );
    assert!(!stage_state::staging_root(app).exists());
    assert!(!app.join("game.dll.update-new").exists());
    assert_eq!(
        log,
        vec!["[update] applied 2.0.0: 4 file(s) replaced, 1 removed".to_owned()]
    );
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt as _;
        let mode = fs::metadata(app.join("launcher.sh"))
            .unwrap()
            .permissions()
            .mode()
            & 0o777;
        assert_eq!(
            mode, 0o755,
            "the exec bit must survive the transactional replace"
        );
    }
}

#[test]
fn a_missing_staged_file_changes_nothing() {
    let temp = TempRoot::new("missing");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);
    fs::remove_file(stage_state::staging_root(app).join("bin/second.dll")).unwrap();

    let (report, log) = run(app, None);
    let outcome = outcome(report);

    assert!(!outcome.applied);
    assert_eq!(
        outcome.detail, "staged file bin/second.dll is missing",
        "the whole set is verified before the first mutation"
    );
    assert_eq!(snapshot(app), before);
    assert_eq!(stage_state::resolve_installed_version(app), "1.0.0");
    assert_eq!(stage_state::read_pending(app).unwrap().attempts, 1);
    assert!(
        log.iter()
            .any(|line| line.contains("keeping the current build"))
    );
    assert!(!update_apply::journal::exists(app));
}

#[test]
fn a_tampered_staged_file_changes_nothing() {
    let temp = TempRoot::new("tampered");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);
    // Same length, different bytes: only the SHA-256 re-verification catches it.
    fs::write(
        stage_state::staging_root(app).join("bin/second.dll"),
        "new-sec0nd",
    )
    .unwrap();

    let outcome = outcome(run(app, None).0);

    assert!(!outcome.applied);
    assert_eq!(
        outcome.detail,
        "staged file bin/second.dll failed its SHA-256 re-verification"
    );
    assert_eq!(snapshot(app), before);
    assert_eq!(stage_state::resolve_installed_version(app), "1.0.0");
}

#[test]
fn a_marker_naming_an_out_of_bounds_path_is_refused() {
    for rel in ["autoupdate/installed.json", "../escape.dll"] {
        let temp = TempRoot::new("bounds");
        let app = temp.path();
        initial_tree(app);
        stage_v2(app);
        let before = snapshot(app);
        stage_state::write_pending(
            app,
            &PendingUpdate {
                version: "2.0.0".to_owned(),
                files: vec![rel.to_owned()],
                obsolete_files: Vec::new(),
                attempts: 0,
            },
        )
        .unwrap();

        let outcome = outcome(run(app, None).0);

        assert!(!outcome.applied);
        assert_eq!(snapshot(app), before);
        assert_eq!(stage_state::resolve_installed_version(app), "1.0.0");
    }
}

#[test]
fn a_duplicate_staged_manifest_path_fails_before_any_mutation() {
    let temp = TempRoot::new("duplicate");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);
    let manifest =
        feed::parse_manifest(&fs::read(stage_state::staged_manifest_path(app)).unwrap()).unwrap();
    let mut duplicated = manifest.clone();
    duplicated.files.push(manifest.files[0].clone());
    fs::write(
        stage_state::staged_manifest_path(app),
        feed::serialize_manifest(&duplicated),
    )
    .unwrap();

    let outcome = outcome(run(app, None).0);

    assert!(!outcome.applied);
    assert_eq!(
        outcome.detail, "An item with the same key has already been added. Key: bin/game.dll",
        "the C# ToDictionary ArgumentException text"
    );
    assert_eq!(snapshot(app), before);
    assert_eq!(stage_state::read_pending(app).unwrap().attempts, 1);
    assert!(!update_apply::journal::exists(app));
}

// ---------------------------------------------------------------------------
// Crashes and recovery (the next boot)
// ---------------------------------------------------------------------------

#[test]
fn a_crash_during_the_backups_is_abandoned_without_touching_the_tree() {
    let temp = TempRoot::new("crash-backup");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);

    let (report, _) = run(app, Some(ApplyFault::die_at(ApplyStep::Backup, 1)));
    assert!(matches!(report, ApplyReport::Aborted(_)));
    let journal = update_apply::journal::read(app).expect("journal survives the death");
    assert_eq!(journal.phase, update_apply::PHASE_BACKING_UP);
    assert_eq!(snapshot(app), before);

    let boot = outcome(run(app, None).0);
    assert!(!boot.applied);
    assert_eq!(boot.version.as_deref(), Some("2.0.0"));
    assert_eq!(snapshot(app), before);
    assert!(!update_apply::journal::exists(app));
    assert_eq!(stage_state::read_pending(app).unwrap().attempts, 1);
    assert_eq!(stage_state::resolve_installed_version(app), "1.0.0");
}

#[test]
fn a_crash_mid_apply_is_rolled_back_by_the_next_boot() {
    let temp = TempRoot::new("crash-copy");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);

    let (report, _) = run(app, Some(ApplyFault::die_at(ApplyStep::AfterCopy, 2)));
    assert!(matches!(report, ApplyReport::Aborted(_)));
    assert_eq!(
        fs::read_to_string(app.join("bin/second.dll")).unwrap(),
        "new-second",
        "the crash leaves the half-applied tree"
    );

    let boot = outcome(run(app, None).0);
    assert!(
        !boot.applied,
        "a rolled-back boot must not re-apply in the same start"
    );
    assert_eq!(snapshot(app), before);
    assert!(!update_apply::journal::exists(app));
    assert!(!app.join("newdir").exists());
    assert_eq!(stage_state::read_pending(app).unwrap().attempts, 1);
    assert_eq!(stage_state::resolve_installed_version(app), "1.0.0");

    let applied = outcome(run(app, None).0);
    assert!(applied.applied, "{}", applied.detail);
    assert_eq!(stage_state::resolve_installed_version(app), "2.0.0");
    assert!(!app.join("old.txt").exists());
}

#[test]
fn a_crash_after_installed_json_restores_the_old_version() {
    let temp = TempRoot::new("crash-installed");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);

    let (report, _) = run(app, Some(ApplyFault::die_at(ApplyStep::AfterInstalled, 1)));
    assert!(matches!(report, ApplyReport::Aborted(_)));
    assert_eq!(
        stage_state::resolve_installed_version(app),
        "2.0.0",
        "half-committed before the commit marker"
    );

    let boot = outcome(run(app, None).0);
    assert!(!boot.applied);
    assert_eq!(snapshot(app), before);
    assert_eq!(stage_state::resolve_installed_version(app), "1.0.0");
    assert!(!update_apply::journal::exists(app));
}

#[test]
fn a_crash_after_the_commit_marker_keeps_the_new_build() {
    let temp = TempRoot::new("crash-commit");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);

    let (report, _) = run(app, Some(ApplyFault::die_at(ApplyStep::AfterCommit, 1)));
    assert!(matches!(report, ApplyReport::Aborted(_)));
    assert!(update_apply::journal::exists(app));

    let boot = outcome(run(app, None).0);
    assert!(boot.applied, "{}", boot.detail);
    assert_eq!(boot.detail, "completed an already-committed apply");
    assert_eq!(stage_state::resolve_installed_version(app), "2.0.0");
    assert!(!app.join("old.txt").exists());
    assert!(stage_state::read_pending(app).is_none());
    assert!(!update_apply::journal::exists(app));
    assert!(
        !stage_state::state_directory(app)
            .join("apply-backup")
            .exists()
    );

    let again = outcome(run(app, None).0);
    assert!(!again.applied);
    assert_eq!(again.detail, "no pending update");
}

#[test]
fn an_io_error_after_the_commit_marker_keeps_the_new_build() {
    let temp = TempRoot::new("io-commit");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);

    let deferred = outcome(run(app, Some(ApplyFault::fail_at(ApplyStep::AfterCommit, 1))).0);
    assert!(deferred.applied);
    assert_eq!(
        deferred.detail,
        "applied; cleanup deferred: injected: after-commit#1"
    );
    assert_eq!(stage_state::resolve_installed_version(app), "2.0.0");

    let boot = outcome(run(app, None).0);
    assert!(boot.applied);
    assert!(stage_state::read_pending(app).is_none());
    assert!(!update_apply::journal::exists(app));
}

#[test]
fn a_failure_during_the_deletes_restores_the_deleted_file() {
    let temp = TempRoot::new("delete");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);

    let (report, _) = run(app, Some(ApplyFault::fail_at(ApplyStep::AfterDelete, 1)));
    let outcome = outcome(report);

    assert!(!outcome.applied);
    assert!(
        outcome
            .detail
            .ends_with("(rolled back: restored 4, removed 1)"),
        "{}",
        outcome.detail
    );
    assert_eq!(snapshot(app), before);
    assert!(!update_apply::journal::exists(app));
}

#[test]
fn a_journal_left_by_a_crash_is_rolled_back_on_the_next_boot() {
    let temp = TempRoot::new("hand-journal");
    let app = temp.path();
    initial_tree(app);
    let before = snapshot(app);

    // The half-applied state a crash leaves, with the exact C# journal shape.
    let state = stage_state::state_directory(app);
    fs::create_dir_all(state.join("apply-backup")).unwrap();
    fs::write(state.join("apply-backup/0"), "old-game").unwrap();
    feed::apply_mode(&state.join("apply-backup/0"), "644").unwrap();
    fs::write(app.join("bin/game.dll"), "new-game").unwrap();
    fs::create_dir_all(app.join("newdir")).unwrap();
    fs::write(app.join("newdir/created.dll"), "brand-new").unwrap();
    fs::write(app.join("bin/game.dll.update-new"), "half-written").unwrap();
    fs::write(
        state.join(update_apply::JOURNAL_FILE_NAME),
        "{\"version\":\"2.0.0\",\"phase\":\"applying\",\
         \"restore\":[{\"path\":\"bin/game.dll\",\"backup\":\"apply-backup/0\",\"unixMode\":\"644\"}],\
         \"created\":[\"newdir/created.dll\"],\"createdDirectories\":[\"newdir\"],\
         \"isCommitted\":false}",
    )
    .unwrap();

    let boot = outcome(run(app, None).0);

    assert!(!boot.applied);
    assert_eq!(snapshot(app), before);
    assert!(!update_apply::journal::exists(app));
    assert!(!app.join("newdir").exists());
    assert!(!app.join("bin/game.dll.update-new").exists());
    assert!(!state.join("apply-backup").exists());
    assert_eq!(stage_state::resolve_installed_version(app), "1.0.0");
}

#[test]
fn a_corrupt_journal_blocks_the_apply_without_touching_anything() {
    let temp = TempRoot::new("corrupt-journal");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);
    let journal_path = stage_state::state_directory(app).join(update_apply::JOURNAL_FILE_NAME);
    fs::write(&journal_path, "{\"version\":").unwrap();

    let (report, log) = run(app, None);
    let outcome = outcome(report);

    assert!(!outcome.applied);
    assert_eq!(
        outcome.detail,
        "an interrupted apply is still journaled; it must be recovered first"
    );
    assert_eq!(snapshot(app), before);
    assert_eq!(fs::read_to_string(&journal_path).unwrap(), "{\"version\":");
    assert_eq!(
        stage_state::read_pending(app).unwrap().attempts,
        0,
        "a refused apply is not a failed attempt"
    );
    assert!(log.is_empty(), "the refusal is not logged");
}

// ---------------------------------------------------------------------------
// The retry cap and the tombstone
// ---------------------------------------------------------------------------

#[test]
fn a_pending_update_that_keeps_failing_is_discarded_after_the_cap() {
    let temp = TempRoot::new("cap");
    let app = temp.path();
    initial_tree(app);
    stage_v2(app);
    let before = snapshot(app);

    for attempt in 1..=3u32 {
        let outcome = outcome(run(app, Some(ApplyFault::fail_at(ApplyStep::AfterCopy, 1))).0);
        assert!(!outcome.applied);
        assert_eq!(snapshot(app), before, "attempt {attempt} rolled back");
        if attempt < 3 {
            assert_eq!(stage_state::read_pending(app).unwrap().attempts, attempt);
        }
    }

    assert!(stage_state::read_pending(app).is_none());
    assert!(!stage_state::staging_root(app).exists());
    assert!(!stage_state::staged_manifest_path(app).exists());
    assert_eq!(
        fs::read_to_string(stage_state::discard_path(app)).unwrap(),
        "{\"version\":\"2.0.0\"}"
    );
    assert_eq!(stage_state::resolve_installed_version(app), "1.0.0");

    let again = outcome(run(app, None).0);
    assert!(!again.applied);
    assert_eq!(again.detail, "no pending update");
    assert_eq!(snapshot(app), before);
}

#[test]
fn a_discard_record_round_trips_the_c_sharp_shape() {
    assert_eq!(
        feed::serialize_discard(&DiscardRecord {
            version: "2.0.0".to_owned()
        }),
        b"{\"version\":\"2.0.0\"}".to_vec()
    );
}

// ---------------------------------------------------------------------------
// The journal contract and the startup entry point
// ---------------------------------------------------------------------------

#[test]
fn the_journal_is_byte_compatible_with_the_c_sharp_shape() {
    let journal = update_apply::Journal {
        version: "2.0.0".to_owned(),
        phase: update_apply::PHASE_APPLYING.to_owned(),
        restore: vec![update_apply::JournalEntry {
            path: "game.dll".to_owned(),
            backup: "apply-backup/0".to_owned(),
            unix_mode: "644".to_owned(),
        }],
        created: vec!["newdir/created.dll".to_owned()],
        created_directories: vec!["newdir".to_owned()],
    };
    let expected = "{\"version\":\"2.0.0\",\"phase\":\"applying\",\
                    \"restore\":[{\"path\":\"game.dll\",\"backup\":\"apply-backup/0\",\"unixMode\":\"644\"}],\
                    \"created\":[\"newdir/created.dll\"],\"createdDirectories\":[\"newdir\"],\
                    \"isCommitted\":false}";
    assert_eq!(
        String::from_utf8(update_apply::journal::serialize(&journal)).unwrap(),
        expected
    );
    assert_eq!(
        update_apply::journal::parse(expected.as_bytes()),
        Some(journal)
    );
}

#[test]
fn a_journal_with_missing_fields_keeps_the_c_sharp_defaults() {
    let journal = update_apply::journal::parse(b"{}").expect("defaults");
    assert_eq!(journal.version, "");
    assert_eq!(journal.phase, update_apply::PHASE_BACKING_UP);
    assert!(journal.restore.is_empty());
    assert!(journal.created.is_empty());
    assert!(journal.created_directories.is_empty());
    // Null lists are empty (the C# `Read` null-guard).
    assert_eq!(
        update_apply::journal::parse(
            b"{\"restore\":null,\"created\":null,\"createdDirectories\":null}"
        ),
        Some(update_apply::Journal::new(""))
    );
    // Unparsable input is "no journal", never an error.
    assert_eq!(update_apply::journal::parse(b"{\"phase\":"), None);
    assert_eq!(update_apply::journal::parse(b"null"), None);
}

#[test]
fn the_startup_entry_point_applies_and_reports_an_absent_marker() {
    let temp = TempRoot::new("startup");
    let app = temp.path();
    initial_tree(app);

    let mut log = Vec::new();
    let idle = update_apply::apply_pending_at_startup(app, &mut log);
    assert!(!idle.applied);
    assert_eq!(idle.version, None);
    assert_eq!(idle.detail, "no pending update");

    stage_v2(app);
    let applied = update_apply::apply_pending_at_startup(app, &mut log);
    assert!(applied.applied, "{}", applied.detail);
    assert_eq!(applied.version.as_deref(), Some("2.0.0"));
    assert_eq!(stage_state::resolve_installed_version(app), "2.0.0");
}

// ---------------------------------------------------------------------------
// Separate state root and mode preservation
// ---------------------------------------------------------------------------

#[cfg(unix)]
#[test]
fn the_state_root_can_live_on_a_separate_directory() {
    let temp = TempRoot::new("separate");
    let app = temp.path().join("app");
    fs::create_dir_all(&app).unwrap();
    initial_tree(&app);
    stage_v2(&app);

    // Keep the bytes outside the application tree: the state root is a separate
    // physical directory reachable at <appRoot>/autoupdate, exactly the C#
    // `UpdateState.StateDirectory` layout a mount or symlink gives it.
    let real = temp.path().join("state");
    fs::rename(stage_state::state_directory(&app), &real).unwrap();
    std::os::unix::fs::symlink(&real, stage_state::state_directory(&app)).unwrap();

    let outcome = outcome(run(&app, None).0);

    assert!(outcome.applied, "{}", outcome.detail);
    assert_eq!(stage_state::resolve_installed_version(&app), "2.0.0");
    assert!(real.join("installed.json").exists());
    assert!(real.join("staged-manifest.json").exists());
    assert!(
        fs::symlink_metadata(stage_state::state_directory(&app))
            .expect("state link")
            .file_type()
            .is_symlink(),
        "the state root is a separate directory linked at autoupdate"
    );
    assert!(stage_state::read_pending(&app).is_none());
}
