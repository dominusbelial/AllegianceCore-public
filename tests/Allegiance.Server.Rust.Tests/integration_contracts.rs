#![forbid(unsafe_code)]

use std::{path::Path, process::Command};

// Exercise the oracle's rejection boundaries without .NET, a tier lock,
// private assets, or an instrumented production build in cargo test.
#[test]
fn coverage_rejects_unowned_functions_and_settings() {
    run_python("tools/rs-oracle/coverage/test_coverage.py");
}

#[test]
fn differential_rejects_extra_draws_bad_crc_and_lost_order() {
    run_python("tools/rs-integration-oracle/test_contract.py");
}

fn run_python(script: &str) {
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).join("../..");
    let output = Command::new("python3")
        .arg(script)
        .current_dir(root)
        .output()
        .expect("run the stdlib-only oracle contract tests");
    assert!(
        output.status.success(),
        "{script}: {}{}",
        String::from_utf8_lossy(&output.stdout),
        String::from_utf8_lossy(&output.stderr)
    );
}
