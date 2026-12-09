// RS-H68 — the Rust driver of the apply/recover differential.
//
// Reads the workspace the C# driver built (`install-initial` per case: the v1
// tree plus the staged state, and `case.json` with the boot sequence it also
// ran), then runs every boot as a REAL child process of this binary
// (`--apply <app-root> [--die step:ordinal | --fail step:ordinal]`). An
// injected death makes the child return from `service::update_apply` with the
// journal and the partial tree on disk and exit 3 — no unwinding, no rollback,
// exactly what a kill leaves — and the next two boots restart on that tree.
// The dump mirrors the C# driver's `field|value` blocks byte for byte.
//
// The C# side is the oracle: the initial tree and every staged byte were
// written by the production C# state writer, so each case is also a
// cross-language read of the on-disk contract.
use allegiance_server::service::update_apply::{self, ApplyOptions, ApplyReport, ApplyStep};
use serde_json::Value;
use sha2::Digest as _;
use std::fs;
use std::io::{self, Write};
use std::path::{Path, PathBuf};
use std::process::Command;

fn main() {
    let args: Vec<String> = std::env::args().collect();
    if args.get(1).map(String::as_str) == Some("--apply") {
        let app_root = PathBuf::from(args.get(2).expect("--apply <app-root>"));
        let mut fault = None;
        if let Some(mode) = args.get(3) {
            let (step, ordinal) = args
                .get(4)
                .expect("--die|--fail <step>:<ordinal>")
                .split_once(':')
                .expect("step:ordinal");
            let step = ApplyStep::parse(step).expect("step name");
            let ordinal: u32 = ordinal.parse().expect("ordinal");
            fault = Some(match mode.as_str() {
                "--die" => update_apply::ApplyFault::die_at(step, ordinal),
                "--fail" => update_apply::ApplyFault::fail_at(step, ordinal),
                other => panic!("unknown fault mode {other}"),
            });
        }
        child(&app_root, fault);
        return;
    }

    let workspace = PathBuf::from(
        args.get(1)
            .cloned()
            .unwrap_or_else(|| ".scratch/rs-h68-workspace".to_owned()),
    );
    driver(&workspace);
}

/// The child: one boot of the Rust applier, printing the block's prologue
/// (outcome or crash, then the log lines) for the parent to assemble.
fn child(app_root: &Path, fault: Option<update_apply::ApplyFault>) {
    let mut log = Vec::new();
    let options = ApplyOptions { app_root, fault };
    match update_apply::apply_pending_if_any(&options, &mut log) {
        ApplyReport::Outcome(outcome) => {
            println!(
                "outcome|{}|{}|{}",
                if outcome.applied { "applied" } else { "failed" },
                outcome.version.clone().unwrap_or_default(),
                outcome.detail
            );
        }
        ApplyReport::Aborted(abort) => {
            let line = match fault {
                Some(fault) => format!("crash|{}#{}", fault.step.label(), fault.ordinal),
                None => format!("crash|{}", abort.detail),
            };
            println!("{line}");
            for line in &log {
                println!("log|{line}");
            }
            // No cleanup, no flush of the applier state: the journal and the
            // partial tree stay exactly as the fault left them.
            let _ = io::stdout().flush();
            std::process::exit(3);
        }
    }
    for line in &log {
        println!("log|{line}");
    }
}

// ---------------------------------------------------------------------------
// Driver
// ---------------------------------------------------------------------------

#[derive(Clone, Debug)]
struct RunPlan {
    separate_roots: bool,
    step: Option<ApplyStep>,
    ordinal: u32,
    fail: bool,
}

fn driver(workspace: &Path) {
    let order: Vec<String> = serde_json::from_str(
        &fs::read_to_string(workspace.join("cases.json")).expect("cases.json"),
    )
    .expect("case order");
    let mut out = String::new();
    for name in &order {
        let case_dir = workspace.join(name);
        let script: Value = serde_json::from_str(
            &fs::read_to_string(case_dir.join("case.json")).expect("case.json"),
        )
        .expect("case script");
        let runs: Vec<RunPlan> = script["runs"]
            .as_array()
            .expect("runs")
            .iter()
            .map(|run| RunPlan {
                separate_roots: run["separateRoots"].as_bool().unwrap_or(false),
                step: run["step"].as_str().and_then(ApplyStep::parse),
                ordinal: run["ordinal"].as_u64().unwrap_or(0) as u32,
                fail: run["fail"].as_bool().unwrap_or(false),
            })
            .collect();

        let app_root = case_dir.join("app-rs");
        let state_root = app_root.join("autoupdate");
        let separate_state =
            std::path::absolute(case_dir.join("state-rs")).expect("absolute state");
        for stale in [&app_root, &separate_state] {
            if stale.exists() {
                remove_tree(stale);
            }
        }
        copy_tree(&case_dir.join("install-initial"), &app_root);
        let mut state_path = state_root.clone();
        if runs.iter().any(|run| run.separate_roots) {
            fs::rename(&state_root, &separate_state).expect("move state root");
            symlink(&separate_state, &state_root);
            state_path = separate_state;
        }

        for (index, plan) in runs.iter().enumerate() {
            out.push_str(&format!("== case {name} run {}\n", index + 1));
            let mut args: Vec<String> = vec![
                "--apply".to_owned(),
                app_root.to_string_lossy().into_owned(),
            ];
            if let Some(step) = plan.step {
                args.push(if plan.fail {
                    "--fail".into()
                } else {
                    "--die".into()
                });
                args.push(format!("{}:{}", step.as_str(), plan.ordinal));
            }
            let output = Command::new(std::env::current_exe().expect("current exe"))
                .args(&args)
                .output()
                .expect("child process");
            let text = String::from_utf8_lossy(&output.stdout);
            // A death exits 3 with the block prologue printed; 0 is a normal boot.
            assert!(
                output.status.code() == Some(0) || output.status.code() == Some(3),
                "child failed: {} {}",
                output.status,
                String::from_utf8_lossy(&output.stderr)
            );
            out.push_str(&text);

            let server = app_root.join("bin").join("server");
            out.push_str(&format!(
                "exec|bin/server|{}|{}|{}\n",
                file_sha(&server),
                if server.exists() {
                    mode(&server)
                } else {
                    "-".to_owned()
                },
                exit_code(&server)
            ));
            // The logical state paths (through <appRoot>/autoupdate), exactly
            // what the C# driver's UpdateState accessors read.
            let logical = app_root.join("autoupdate");
            out.push_str(&format!(
                "pending|{}\n",
                text_of(&logical.join("pending.json"))
            ));
            out.push_str(&format!(
                "installed|{}\n",
                text_of(&logical.join("installed.json"))
            ));
            out.push_str(&format!(
                "discarded|{}\n",
                text_of(&logical.join("discarded.json"))
            ));
            out.push_str(&format!(
                "journal|{}\n",
                text_of(&logical.join("apply-journal.json"))
            ));
            for row in tree_rows(&app_root, true) {
                out.push_str(&format!("file|{row}\n"));
            }
            for row in tree_rows(&state_path, false) {
                out.push_str(&format!("state|{row}\n"));
            }
        }
    }
    print!("{out}");
    let _ = io::stdout().flush();
}

fn text_of(path: &Path) -> String {
    fs::read_to_string(path).unwrap_or_else(|_| "-".to_owned())
}

fn file_sha(path: &Path) -> String {
    match fs::read(path) {
        Ok(bytes) => hex_sha256(&bytes),
        Err(_) => "-".to_owned(),
    }
}

fn hex_sha256(bytes: &[u8]) -> String {
    let digest = sha2::Sha256::digest(bytes);
    let mut hex = String::with_capacity(64);
    for byte in digest {
        hex.push_str(&format!("{byte:02x}"));
    }
    hex
}

/// `bin/server` exists and is executable: 0 when it runs.
fn exit_code(path: &Path) -> String {
    if !path.exists() {
        return "missing".to_owned();
    }
    match Command::new(path).status() {
        Ok(status) => status.code().unwrap_or(-1).to_string(),
        Err(_) => "spawn-error".to_owned(),
    }
}

/// Every file under `root` (`<rel>|<sha>|<mode>|<size>`, sorted); the state
/// subtree of the application root is skipped. Directory symlinks are not files.
fn tree_rows(root: &Path, skip_state: bool) -> Vec<String> {
    let mut rows: Vec<(String, String)> = Vec::new();
    if !root.is_dir() {
        return Vec::new();
    }
    let mut stack = vec![root.to_path_buf()];
    while let Some(directory) = stack.pop() {
        for entry in fs::read_dir(&directory).expect("read dir").flatten() {
            let path = entry.path();
            let Ok(file_type) = entry.file_type() else {
                continue;
            };
            if file_type.is_dir() {
                stack.push(path);
                continue;
            }
            if file_type.is_symlink() {
                continue;
            }
            let relative = path
                .strip_prefix(root)
                .expect("relative")
                .to_string_lossy()
                .replace('\\', "/");
            if skip_state && relative.starts_with("autoupdate/") {
                continue;
            }
            let bytes = fs::read(&path).unwrap_or_default();
            rows.push((
                relative.clone(),
                format!(
                    "{relative}|{}|{}|{}",
                    hex_sha256(&bytes),
                    mode(&path),
                    bytes.len()
                ),
            ));
        }
    }
    rows.sort_by(|left, right| left.0.cmp(&right.0));
    rows.into_iter().map(|row| row.1).collect()
}

#[cfg(unix)]
fn mode(path: &Path) -> String {
    use std::os::unix::fs::PermissionsExt as _;
    match fs::metadata(path) {
        Ok(metadata) => format!("{:04o}", metadata.permissions().mode() & 0o777),
        Err(_) => "-".to_owned(),
    }
}

#[cfg(not(unix))]
fn mode(_path: &Path) -> String {
    "0644".to_owned()
}

fn copy_tree(source: &Path, destination: &Path) {
    fs::create_dir_all(destination).expect("app root");
    let mut stack = vec![source.to_path_buf()];
    while let Some(directory) = stack.pop() {
        for entry in fs::read_dir(&directory).expect("read dir").flatten() {
            let path = entry.path();
            let Ok(file_type) = entry.file_type() else {
                continue;
            };
            if file_type.is_dir() {
                stack.push(path);
                continue;
            }
            let relative = path.strip_prefix(source).expect("relative");
            let target = destination.join(relative);
            if let Some(parent) = target.parent() {
                fs::create_dir_all(parent).expect("parent");
            }
            fs::copy(&path, &target).expect("copy");
            if let Ok(metadata) = fs::metadata(&path) {
                let _ = fs::set_permissions(&target, metadata.permissions());
            }
        }
    }
}

fn remove_tree(path: &Path) {
    if path.is_dir() {
        let _ = fs::remove_dir_all(path);
    } else {
        let _ = fs::remove_file(path);
    }
}

#[cfg(unix)]
fn symlink(target: &Path, link: &Path) {
    std::os::unix::fs::symlink(target, link).expect("state symlink");
}

#[cfg(not(unix))]
fn symlink(_target: &Path, _link: &Path) {
    panic!("the separate-roots case needs a Unix symlink");
}
