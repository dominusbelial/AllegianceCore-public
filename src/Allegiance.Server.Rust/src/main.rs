#![forbid(unsafe_code)]

use allegiance_server::{
    config::{Inputs, resolve},
    server::{Bootstrap, Signals},
};
use std::{collections::BTreeMap, path::Path};

fn main() {
    let mut args = std::env::args().skip(1).collect::<Vec<_>>();
    let print = args.iter().any(|a| a == "--print-config");
    args.retain(|a| a != "--print-config");
    let fixture = args.iter().position(|a| a == "--process-fixture").map(|i| {
        args.remove(i);
        if i >= args.len() {
            eprintln!("--process-fixture needs a path");
            std::process::exit(2);
        }
        args.remove(i)
    });
    let inputs = Inputs {
        working_directory: std::env::current_dir().expect("current working directory"),
        args,
        environment: std::env::vars().collect::<BTreeMap<_, _>>(),
        cpus: std::thread::available_parallelism().map_or(1, usize::from),
    };
    if !print && let Err(error) = allegiance_server::server::apply_at_startup() {
        eprintln!("server failed: {error}");
        std::process::exit(1);
    }
    if let Some(path) = fixture {
        if print || !inputs.args.is_empty() {
            eprintln!(
                "--process-fixture accepts no operator overrides; put its operator configuration in the fixture's server object"
            );
            std::process::exit(2);
        }
        start(Bootstrap::fixture(Path::new(&path), &inputs));
    } else {
        match resolve(&inputs) {
            Ok(config) if print => print!("{}", config.dump()),
            Ok(config) => start(Bootstrap::resolved(config)),
            Err(error) => {
                print!("{}", error.dump());
                std::process::exit(error.exit_code);
            }
        }
    }
}
fn start(boot: Result<Bootstrap, allegiance_server::server::StartupError>) {
    let result = boot.and_then(|boot| {
        let signals = Signals::install()?;
        allegiance_server::server::run(boot, &signals)
    });
    match result {
        Ok(code) => std::process::exit(code),
        Err(error) => {
            eprintln!("server failed: {error}");
            std::process::exit(1);
        }
    }
}
