"""Compile actual mutated equipment source in disposable crates; never patch
the tree. Two controls per the brief: a swapped reload/cooldown order and a
wrong mass contribution; both must be caught and named."""
import json
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h40'

DRIVER_IMPORT_OLD='''use allegiance_server::{
    data::core_parts::{Equipment, F32, Hull, Part},
    sim::{
        equipment::{self, Ship as EquipmentShip},
        motion::{self, HullStats},
        stages::{self, Event, Mission, Model, ShipMotion},
    },
};'''
DRIVER_IMPORT_NEW='''use allegiance_server::{
    data::core_parts::{Equipment, F32, Hull, Part},
    sim::{
        motion::{self, HullStats},
        stages::{self, Event, Mission, Model, ShipMotion},
    },
};
use equipment_mutant::equipment::{self, Ship as EquipmentShip};'''


def check(env,script,compare,difference,run):
    path=SCRATCH/'mutant-input.json'
    expected=compare(script,path,env)
    source=(ROOT/'src/Allegiance.Server.Rust/src/sim/equipment.rs').read_text()
    driver=(HERE/'driver.rs').read_text()
    assert DRIVER_IMPORT_OLD in driver,'driver import anchor absent'
    driver=driver.replace(DRIVER_IMPORT_OLD,DRIVER_IMPORT_NEW)
    cases=[
        # Swapped reload/cooldown order: the ammo write lands AFTER the
        # zero-transition reload ask, so the auto-reload sees the pre-burst
        # pool (ship 2's depletion leg then diverges in ammo/fractions).
        ('swapped-reload-cooldown-order',
         '''                        self.ammo = if ammo > 0 { ammo } else { 0 };
                        // P361 (Weapon.cs:392-393): the >0 → 0 edge asks the
                        // site; the DEFAULT site runs the direct attempt.
                        if ammo_start > 0 && ammo == 0 && wt.c_ammo_per_shot != 0 {
                            self.site_reload(Equipment::Weapon, now);
                        }''',
         '''                        // P361 (Weapon.cs:392-393): the >0 → 0 edge asks the
                        // site; the DEFAULT site runs the direct attempt.
                        if ammo_start > 0 && ammo == 0 && wt.c_ammo_per_shot != 0 {
                            self.site_reload(Equipment::Weapon, now);
                        }
                        self.ammo = if ammo > 0 { ammo } else { 0 };'''),
        # Wrong mass contribution: native adds mounted-part mass
        # (Igc/shipIGC.cpp:1468,1496); the C# oracle uses hull mass alone
        # (Ship.cs:209-210). A mutant that adds a fabricated per-part mass
        # must diverge in the motion-fed fields.
        ('wrong-mass-contribution',
         '''    pub fn mass(&self) -> f32 {
        self.hull.mass.value()
    }''',
         '''    pub fn mass(&self) -> f32 {
        self.hull.mass.value() + self.parts.len() as f32 * 0.25
    }'''),
    ]
    receipts=[]
    for name,old,new in cases:
        crate=SCRATCH/'mutants'/name
        crate.mkdir(parents=True,exist_ok=True)
        assert old in source, f'mutation anchor absent: {name}'
        mutated=source.replace(old,new)
        mutated=mutated.replace('use crate::data::core_parts::','use allegiance_server::data::core_parts::')
        mutated=mutated.replace('use super::motion::','use allegiance_server::sim::motion::')
        assert 'use allegiance_server::data::core_parts::' in mutated and 'use allegiance_server::sim::motion::' in mutated
        (crate/'equipment.rs').write_text(mutated)
        # RS-H42B: equipment.rs uses `super::launcher::Type` and calls `apply_launcher_reload`, an inherent
        # `impl equipment::Ship` in sim/launcher.rs; the mutant crate compiles its own copy beside equipment.rs.
        launcher=(ROOT/'src/Allegiance.Server.Rust/src/sim/launcher.rs').read_text().replace('use crate::data::','use allegiance_server::data::')
        assert 'crate::' not in launcher.replace('allegiance_server::',''), 'launcher.rs gained a crate-internal path'
        (crate/'launcher.rs').write_text(launcher)
        (crate/'lib.rs').write_text('#![forbid(unsafe_code)]\npub mod equipment;\npub mod launcher;\n')
        (crate/'main.rs').write_text((HERE/'main.rs').read_text())
        (crate/'driver.rs').write_text(driver)
        (crate/'Cargo.toml').write_text('''[workspace]
[package]
name = "equipment-mutant"
version = "0.0.0"
edition = "2024"
[lib]
path = "lib.rs"
[[bin]]
name = "equipment-mutant"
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
        actual=run(crate/'target/release/equipment-mutant',path,env=env)
        assert expected!=actual,f'mutant survived: {name}'
        diff=difference(expected,actual)
        if name=='swapped-reload-cooldown-order':
            assert diff['field'].startswith(('ammo','part[','weapon[')),diff
        else:
            assert diff['field'].startswith(('mass','velocity.','position.')),diff
        row=dict(name=name,**diff);receipts.append(row)
        print('caught compiled mutant: '+json.dumps(row),flush=True)
    return receipts