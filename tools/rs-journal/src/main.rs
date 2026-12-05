#![forbid(unsafe_code)]

use std::{collections::BTreeMap, env, fs, process::ExitCode};

fn run() -> Result<(), (u8, String)> {
    let args: Vec<_> = env::args_os().skip(1).collect();
    if args.len() != 2 || args[0] != "journal-dump" {
        return Err((2, "usage: rs-journal journal-dump <tape>".into()));
    }
    let bytes = fs::read(&args[1]).map_err(|e| (3, format!("cannot read tape: {e}")))?;
    let journal = rs_journal::Journal::parse(&bytes).map_err(|e| (3, e.to_string()))?;
    let version = journal.header.version;
    let flags = journal.header.flags;
    let mut counts = BTreeMap::<u16, u64>::new();
    for record in journal {
        let record = record.map_err(|e| (3, e.to_string()))?;
        *counts.entry(record.kind).or_default() += 1;
    }
    println!(
        "format={version} flags={flags} records={}",
        counts.values().sum::<u64>()
    );
    for (kind, count) in counts {
        println!("kind=0x{kind:04x} count={count}");
    }
    Ok(())
}

fn main() -> ExitCode {
    match run() {
        Ok(()) => ExitCode::SUCCESS,
        Err((code, message)) => {
            eprintln!("rs-journal: {message}");
            ExitCode::from(code)
        }
    }
}
