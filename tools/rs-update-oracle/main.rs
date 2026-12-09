// RS-H67 — the Rust driver of the signed-update differential.
//
// Reads the workspace the C# driver built (signed feeds, the initial app tree,
// the verification key, `case.json` with the per-run fault plan and
// `cases.json` with the case order), stages every case through
// `service::update_stage` on a local directory feed, and prints the same
// `field|value` blocks the C# driver prints, so `check.py` can compare them
// byte for byte.
//
// The C# side is the oracle: every feed here was produced by
// `UpdateManifestBuilder` + `UpdateSignature` (a per-run throwaway key), so each
// case is also a cross-language read of the C# feed contract.
use allegiance_server::service::update_stage::{
    dirfeed::{self, DirectoryFeed},
    feed, staging,
    staging::{CheckStatus, StageOptions},
    state,
};
use base64::Engine as _;
use serde_json::Value;
use std::collections::{BTreeMap, BTreeSet};
use std::fs;
use std::path::{Path, PathBuf};

fn main() {
    let workspace = std::env::args()
        .nth(1)
        .unwrap_or_else(|| ".scratch/rs-h67-workspace".to_owned());
    let workspace = PathBuf::from(workspace);
    let order = fs::read_to_string(workspace.join("cases.json")).expect("cases.json");
    let order: Vec<String> = serde_json::from_str(&order).expect("case order");
    let mut out = String::new();
    for name in &order {
        let directory = workspace.join(name);
        let script = fs::read_to_string(directory.join("case.json")).expect("case.json");
        let script: Value = serde_json::from_str(&script).expect("case script");
        let installed = script["installed"].as_str().expect("installed").to_owned();
        let public_key = fs::read_to_string(directory.join("public.pem")).expect("public key");
        let manifest_bytes =
            fs::read(directory.join("manifest-bytes.bin")).expect("manifest bytes");
        let runs = script["runs"].as_array().expect("runs").clone();
        for (index, run) in runs.iter().enumerate() {
            let app_root = directory.join("app-rs");
            if app_root.exists() {
                let _ = fs::remove_dir_all(&app_root);
            }
            copy_tree(&directory.join("app-initial"), &app_root);
            let (feed_root, faults) = faults_from(run);
            let mut feed = DirectoryFeed::with_faults(directory.join("feed"), faults);
            let mut log = Vec::new();
            let options = StageOptions {
                public_key_pem: &public_key,
                app_root: &app_root,
                installed_version: Some(&installed),
            };
            let result = staging::check_and_stage(&mut feed, &options, &mut log);
            let _ = feed_root;

            out.push_str(&format!("== case {name} run {}\n", index + 1));
            out.push_str(&format!("status|{}\n", result.status.as_str()));
            out.push_str(&format!(
                "version|{}\n",
                if result.status == CheckStatus::Failed {
                    String::new()
                } else {
                    result.version_or_source.clone()
                }
            ));
            out.push_str(&format!("changed|{}\n", result.changed_files));
            out.push_str(&format!("bytes|{}\n", result.bytes_downloaded));
            out.push_str(&format!(
                "error|{}\n",
                result.error.clone().unwrap_or_default()
            ));
            for line in &log {
                out.push_str(&format!("log|{line}\n"));
            }
            out.push_str(&format!("pending|{}\n", pending_text(&app_root)));
            out.push_str(&format!(
                "staged-manifest|{}\n",
                file_sha(&state::staged_manifest_path(&app_root))
            ));
            out.push_str(&format!(
                "reserialize|{}\n",
                reserialized_sha(&manifest_bytes)
            ));
            for row in tree_rows(&app_root) {
                out.push_str(&format!("file|{row}\n"));
            }
        }
    }
    print!("{out}");
}

fn faults_from(run: &Value) -> (PathBuf, dirfeed::FeedFaults) {
    let mut faults = dirfeed::FeedFaults {
        offline: run["offline"].as_bool().unwrap_or(false),
        timeout: run["timeout"].as_str().map(str::to_owned),
        ..dirfeed::FeedFaults::default()
    };
    if let Some(missing) = run["missing"].as_array() {
        faults.missing = missing
            .iter()
            .filter_map(|item| item.as_str().map(str::to_owned))
            .collect::<BTreeSet<String>>();
    }
    if let Some(corrupt) = run["corrupt"].as_object() {
        let mut map = BTreeMap::new();
        for (name, value) in corrupt {
            let text = value.as_str().unwrap_or_default();
            let bytes = base64::engine::general_purpose::STANDARD
                .decode(text)
                .unwrap_or_default();
            map.insert(name.clone(), bytes);
        }
        faults.corrupt = map;
    }
    if let Some(short) = run["shortRead"].as_array() {
        let name = short.first().and_then(Value::as_str).unwrap_or_default();
        let bytes = short.get(1).and_then(Value::as_u64).unwrap_or(0) as usize;
        faults.short_read = Some((name.to_owned(), bytes));
    }
    (PathBuf::new(), faults)
}

fn copy_tree(source: &Path, destination: &Path) {
    fs::create_dir_all(destination).expect("app root");
    if !source.is_dir() {
        return;
    }
    let mut stack = vec![source.to_path_buf()];
    while let Some(directory) = stack.pop() {
        for entry in fs::read_dir(&directory).expect("read dir").flatten() {
            let path = entry.path();
            if path.is_dir() {
                stack.push(path);
                continue;
            }
            let relative = path.strip_prefix(source).expect("relative");
            let target = destination.join(relative);
            if let Some(parent) = target.parent() {
                fs::create_dir_all(parent).expect("parent");
            }
            fs::copy(&path, &target).expect("copy");
        }
    }
}

fn pending_text(app_root: &Path) -> String {
    fs::read_to_string(state::pending_path(app_root)).unwrap_or_else(|_| "-".to_owned())
}

fn file_sha(path: &Path) -> String {
    match fs::read(path) {
        Ok(bytes) => feed::sha256_hex(&bytes),
        Err(_) => "-".to_owned(),
    }
}

fn reserialized_sha(manifest_bytes: &[u8]) -> String {
    match feed::parse_manifest(manifest_bytes) {
        Some(manifest) => feed::sha256_hex(&feed::serialize_manifest(&manifest)),
        None => "-".to_owned(),
    }
}

/// Every file under the app root, `<rel>|<sha256>|<mode>|<size>`, sorted.
fn tree_rows(app_root: &Path) -> Vec<String> {
    let mut rows: Vec<(String, String)> = Vec::new();
    if !app_root.is_dir() {
        return Vec::new();
    }
    let mut stack = vec![app_root.to_path_buf()];
    while let Some(directory) = stack.pop() {
        for entry in fs::read_dir(&directory).expect("read dir").flatten() {
            let path = entry.path();
            let metadata = match entry.metadata() {
                Ok(metadata) => metadata,
                Err(_) => continue,
            };
            if metadata.is_dir() {
                stack.push(path);
                continue;
            }
            let relative = path
                .strip_prefix(app_root)
                .expect("relative")
                .to_string_lossy()
                .replace('\\', "/");
            let bytes = fs::read(&path).unwrap_or_default();
            let mode = mode_of(&metadata);
            rows.push((
                relative.clone(),
                format!(
                    "{relative}|{}|{mode}|{}",
                    feed::sha256_hex(&bytes),
                    bytes.len()
                ),
            ));
        }
    }
    rows.sort_by(|a, b| a.0.cmp(&b.0));
    rows.into_iter().map(|row| row.1).collect()
}

#[cfg(unix)]
fn mode_of(metadata: &fs::Metadata) -> String {
    use std::os::unix::fs::PermissionsExt as _;
    format!("{:04o}", metadata.permissions().mode() & 0o777)
}

#[cfg(not(unix))]
fn mode_of(_metadata: &fs::Metadata) -> String {
    "0644".to_owned()
}
