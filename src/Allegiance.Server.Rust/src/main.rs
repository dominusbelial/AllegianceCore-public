#![forbid(unsafe_code)]

use allegiance_server::config::{Inputs, resolve};
use std::collections::BTreeMap;

fn main() {
    let mut args: Vec<String> = std::env::args().skip(1).collect();
    let print = args.iter().any(|a| a == "--print-config");
    args.retain(|a| a != "--print-config");
    let inputs = Inputs {
        working_directory: std::env::current_dir().expect("current working directory"),
        args,
        environment: std::env::vars().collect::<BTreeMap<_, _>>(),
        cpus: std::thread::available_parallelism().map_or(1, usize::from),
    };
    match resolve(&inputs) {
        Ok(config) if print => print!("{}", config.dump()),
        Ok(config) => {
            for setting in config.refused_settings() {
                eprintln!(
                    "unsupported setting {setting}: refused at startup (Rust backend consumer is not implemented)"
                );
            }
            eprintln!("Rust runtime is not implemented yet (RS-H17); use the C# backend");
            std::process::exit(1);
        }
        Err(error) => {
            print!("{}", error.dump());
            std::process::exit(error.exit_code);
        }
    }
}
