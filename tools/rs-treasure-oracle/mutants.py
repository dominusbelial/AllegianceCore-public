"""Compile actual mutated treasure source in disposable crates; never patch
the tree. Two controls per the brief: a swapped candidate order and a skipped
domain (boundary) check; both must be caught and named (step, ship, field).
"""
import json
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h47'

DRIVER_IMPORT_OLD='''        treasure::{self, *},
    },
};'''
DRIVER_IMPORT_NEW='''    },
};
use treasure_mutant::treasure::{self, *};'''

MODULE_IMPORT_OLD='''use crate::data::topology::MapRandom;
use crate::sim::motion::Vector;'''
MODULE_IMPORT_NEW='''use allegiance_server::data::topology::MapRandom;
use allegiance_server::sim::motion::Vector;'''


def check(env,script,compare,difference,run):
    path=SCRATCH/'mutant-input.json'
    expected=compare(script,path,env)
    source=(ROOT/'src/Allegiance.Server.Rust/src/sim/treasure.rs').read_text()
    driver=(HERE/'driver.rs').read_text()
    assert DRIVER_IMPORT_OLD in driver,'driver import anchor absent'
    driver=driver.replace(DRIVER_IMPORT_OLD,DRIVER_IMPORT_NEW)
    assert MODULE_IMPORT_OLD in source,'module import anchor absent'
    cases=[
        # Swapped candidate order: the grid's sorted index walk reverses, so
        # the corridor ship's first touch is the LAST treasure — the pick/
        # award order at the indexed step diverges (step 90, ship 0).
        ('swapped-candidate-order',
         '''        self.candidates.sort_unstable();
        true
    }
}''',
         '''        self.candidates.sort_unstable_by(|a, b| b.cmp(a));
        true
    }
}'''),
        # Skipped boundary check: the domain guard vanishes, so the
        # out-of-domain boundary sweep indexes instead of falling back —
        # the grid's `built` observation flips at the boundary step.
        ('skipped-boundary-check',
         '''fn in_domain(p: Vector) -> bool {
    p.0.iter().all(|v| v.abs() <= 1_048_576.0)
}''',
         '''fn in_domain(_p: Vector) -> bool {
    true
}'''),
    ]
    receipts=[]
    for name,old,new in cases:
        crate=SCRATCH/'mutants'/name
        crate.mkdir(parents=True,exist_ok=True)
        assert old in source, f'mutation anchor absent: {name}'
        mutated=source.replace(old,new)
        mutated=mutated.replace(MODULE_IMPORT_OLD,MODULE_IMPORT_NEW)
        assert 'use allegiance_server::data::topology::MapRandom;' in mutated
        (crate/'treasure.rs').write_text(mutated)
        (crate/'lib.rs').write_text('#![forbid(unsafe_code)]\npub mod treasure;\n')
        (crate/'main.rs').write_text((HERE/'main.rs').read_text())
        (crate/'driver.rs').write_text(driver)
        (crate/'Cargo.toml').write_text('''[workspace]
[package]
name = "treasure-mutant"
version = "0.0.0"
edition = "2024"
[lib]
path = "lib.rs"
[[bin]]
name = "treasure-mutant"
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
        actual=run(crate/'target/release/treasure-mutant',path,env=env)
        assert expected!=actual,f'mutant survived: {name}'
        diff=difference(expected,actual)
        if name=='swapped-candidate-order':
            assert 'pick|' in diff['expected'] or 'award|' in diff['expected'],diff
        else:
            # The skipped domain guard flips the pass's indexed observations
            # (scan queried/candidates first, then the grid `built` line).
            assert diff['expected'].startswith(('scan|', 'grid|')),diff
        row=dict(name=name,**diff);receipts.append(row)
        print('caught compiled mutant: '+json.dumps(row),flush=True)
    return receipts