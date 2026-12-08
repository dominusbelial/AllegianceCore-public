"""Compile actual mutated visibility source in disposable crates; never patch
the tree. Two controls per the brief: an occlusion check skipped and a
seen-before latch cleared one tick early; both must be caught and named
(tick, viewer side, object, field)."""
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
SCRATCH = ROOT / '.scratch/rs-h50'
MODULE = ROOT / 'src/Allegiance.Server.Rust/src/visibility'

DRIVER_IMPORT_OLD = '''use allegiance_server::visibility::{'''
DRIVER_IMPORT_NEW = '''use visibility_mutant::visibility::{'''

MOTION_IMPORT_OLD = 'use crate::sim::motion::Vector;'
MOTION_IMPORT_NEW = 'use allegiance_server::sim::motion::Vector;'


def check(env, script, compare, difference, run):
    import corpus
    driver = (HERE / 'driver.rs').read_text()
    assert DRIVER_IMPORT_OLD in driver, 'driver import anchor absent'
    driver = driver.replace(DRIVER_IMPORT_OLD, DRIVER_IMPORT_NEW)
    driver = driver.replace('allegiance_server::visibility::', 'visibility_mutant::visibility::')
    sources = {p.name: p.read_text() for p in MODULE.glob('*.rs')}
    cases = [
        # The occlusion predicate is skipped: in_scanner_range returns true
        # without LineOfSightExist, so the rock-hidden target becomes visible on
        # the first sweep (step 0, viewer side 0, object 1, field `seen`).
        ('skipped-occlusion', 'math.rs',
         '    line_of_sight_exist(scanner.position, target, asteroids) // stationIGC.h:322',
         '    true // stationIGC.h:322',
         corpus.scripted()),
        # The seen-before latch is cleared one tick early: the predictable flag
        # no longer keeps a static object known, so the station flips false the
        # moment the last scanner leaves (the leave step, viewer side 0, field
        # `seen`).
        ('early-latch-clear', 'state.rs',
         '        let keep = visible\n            || self.revealed_predictable.contains(&side)\n            || (self.predictable && seen_before);',
         '        let keep = visible;',
         corpus.latch_control()),
    ]
    receipts = []
    for name, target, old, new, case_script in cases:
        crate = SCRATCH / 'mutants' / name
        (crate / 'visibility').mkdir(parents=True, exist_ok=True)
        assert old in sources[target], f'mutation anchor absent: {name}'
        path = SCRATCH / ('mutant-' + name + '.json')
        expected = compare(case_script, path, env)
        mutated = dict(sources)
        mutated[target] = mutated[target].replace(old, new)
        for filename, text in mutated.items():
            text = text.replace(MOTION_IMPORT_OLD, MOTION_IMPORT_NEW)
            assert MOTION_IMPORT_NEW in text or 'motion::Vector' not in text, filename
            (crate / 'visibility' / filename).write_text(text)
        (crate / 'visibility.rs').write_text('#![forbid(unsafe_code)]\npub mod latch;\npub mod math;\npub mod state;\npub mod sweep;\n')
        (crate / 'lib.rs').write_text('#![forbid(unsafe_code)]\npub mod visibility;\n')
        (crate / 'main.rs').write_text((HERE / 'main.rs').read_text())
        (crate / 'driver.rs').write_text(driver)
        (crate / 'Cargo.toml').write_text('''[workspace]
[package]
name = "visibility-mutant"
version = "0.0.0"
edition = "2024"
[lib]
name = "visibility_mutant"
path = "lib.rs"
[[bin]]
name = "visibility-mutant"
path = "main.rs"
[dependencies]
allegiance-server = { path = "../../../../src/Allegiance.Server.Rust" }
serde_json = { version = "=1.0.157", default-features = false, features = ["std", "raw_value"] }
[profile.release]
opt-level = 3
lto = "thin"
codegen-units = 1
''')
        run('cargo', 'build', '--offline', '--manifest-path', crate / 'Cargo.toml', '--release', env=env)
        actual = run(crate / 'target/release/visibility-mutant', path, env=env)
        assert expected != actual, f'mutant survived: {name}'
        diff = difference(expected, actual)
        row = dict(name=name, **diff)
        receipts.append(row)
        print('caught compiled mutant: ' + json.dumps(row), flush=True)
    return receipts
