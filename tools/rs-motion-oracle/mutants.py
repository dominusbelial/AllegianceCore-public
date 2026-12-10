"""Compile actual mutated motion source in disposable crates; never patch the tree."""
import json
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h35'


def check(env,script,compare,difference,run):
    path=SCRATCH/'mutant-input.json'
    expected=compare(script,path,env)
    source=(ROOT/'src/Allegiance.Server.Rust/src/sim/motion.rs').read_text()
    vector=(ROOT/'src/Allegiance.Server.Rust/src/sim/motion/vector.rs').read_text()
    cases=[
        ('reassociated-control-sum', 'let l = yaw * yaw + pitch * pitch + roll * roll;',
         'let l = yaw * yaw + (pitch * pitch + roll * roll);'),
        ('widened-desired-rate-f64', 'let desired = i.controls.axes[k] * l * h.max_turn_rates[k];',
         'let desired = (i.controls.axes[k] as f64 * l as f64 * h.max_turn_rates[k] as f64) as f32;'),
    ]
    receipts=[]
    for name,old,new in cases:
        crate=SCRATCH/'mutants'/name
        crate.mkdir(parents=True,exist_ok=True)
        (crate/'motion').mkdir(exist_ok=True)
        assert old in source, f'mutation anchor absent: {name}'
        (crate/'motion.rs').write_text(source.replace(old,new))
        (crate/'motion/vector.rs').write_text(vector)
        (crate/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::data;\npub mod motion;\n')
        main=(HERE/'main.rs').read_text()
        driver=(HERE/'driver.rs').read_text().replace('use allegiance_server::{data::core_parts::Hull, sim::motion::*};',
            'use allegiance_server::data::core_parts::Hull;\nuse motion_mutant::motion::*;')
        assert driver!=(HERE/'driver.rs').read_text()
        (crate/'main.rs').write_text(main)
        (crate/'driver.rs').write_text(driver)
        (crate/'Cargo.toml').write_text('''[workspace]
[package]
name = "motion-mutant"
version = "0.0.0"
edition = "2024"
[lib]
path = "lib.rs"
[[bin]]
name = "motion-mutant"
path = "main.rs"
[dependencies]
allegiance-server = { path = "../../../../src/Allegiance.Server.Rust" }
serde_json = { version = "=1.0.157", default-features = false, features = ["std", "raw_value"] }
[profile.release]
opt-level = 3
lto = "thin"
codegen-units = 1
''')
        run('cargo','build','--offline','--manifest-path',crate/'Cargo.toml','--release',env=env)
        actual=run(crate/'target/release/motion-mutant',path,env=env)
        assert expected!=actual,f'mutant survived: {name}'
        diff=difference(expected,actual)
        assert diff['field'].startswith(('turn.','orientation.','velocity.')),diff
        assert diff['ulp'] is not None and diff['ulp']>0,diff
        row=dict(name=name,**diff);receipts.append(row)
        print('caught compiled mutant: '+json.dumps(row),flush=True)
    return receipts
