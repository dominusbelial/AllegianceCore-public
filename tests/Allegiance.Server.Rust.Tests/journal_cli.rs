#![forbid(unsafe_code)]

use std::{path::Path, process::Command};

#[test]
fn cli_reports_counts_and_has_explicit_failure_codes() {
    let fixture = Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/synthetic.alj");
    let run = |args: &[&std::ffi::OsStr]| {
        Command::new(env!("CARGO_BIN_EXE_rs-journal"))
            .args(args)
            .output()
            .unwrap()
    };
    let output = run(&["journal-dump".as_ref(), fixture.as_os_str()]);
    assert!(output.status.success());
    let stdout = String::from_utf8(output.stdout).unwrap();
    for line in include_str!("fixtures/counts.txt").lines() {
        let (kind, count) = line.split_once(' ').unwrap();
        assert!(stdout.contains(&format!("kind=0x{kind} count={count}\n")));
    }
    assert_eq!(run(&[]).status.code(), Some(2));
    assert_eq!(
        run(&["dump".as_ref(), fixture.as_os_str()]).status.code(),
        Some(2)
    );
    let missing = fixture.join("missing-file");
    assert_eq!(
        run(&["journal-dump".as_ref(), missing.as_os_str()])
            .status
            .code(),
        Some(3)
    );
    let invalid = fixture.with_file_name("counts.txt");
    let output = run(&["journal-dump".as_ref(), invalid.as_os_str()]);
    assert_eq!(output.status.code(), Some(3));
    assert!(output.stdout.is_empty());
    assert!(
        String::from_utf8(output.stderr)
            .unwrap()
            .contains("format error at byte")
    );
}
