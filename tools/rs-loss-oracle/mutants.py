"""Compile actual mutated loss source in disposable crates; never patch the
tree. Two controls per the brief: kill credit given to the ejected pilot's
pod instead of the killer, and a lives (death) decrement skipped; both must
be caught and named (step, ship/side, field)."""
import json
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h51'

DRIVER_IMPORT_OLD='use allegiance_server::rules::loss::{'
DRIVER_IMPORT_NEW='use loss_mutant::rules::loss::{'

# Control 1 — P746 says the kill credit lands BEFORE the pod conversion, on
# the credited killer (FedSrv.CPP:11790-11915). The mutant neuters the credit
# block and credits the ejected victim's own peer/side instead.
CREDIT_NEUTER=('''        if kill_credit {
            if let Launcher::Ship(attacker) = launcher {''','''        if false && kill_credit {
            if let Launcher::Ship(attacker) = launcher {''')
CREDIT_TO_VICTIM=('''            if self.eject_survivor(victim, launcher, p1, p2)? {
                return Ok(());
            }''','''            if self.eject_survivor(victim, launcher, p1, p2)? {
                if kill_credit {
                    if let Some(o) = owner {
                        self.scores[o].kills += 1;
                    }
                    if let Some(si) = self.side_index(self.ships[victim].side) {
                        self.sides[si].kills += 1;
                    }
                }
                return Ok(());
            }''')

# Control 2 — the true-death branch's death counters (FedSrv.CPP:12025-12032):
# the peer's AddDeath and the side's death increment; the ghost test and the
# game-over side table both read them.
DEATH_SKIP_PEER=('''        if let Some(o) = owner {
            self.scores[o].deaths += 1; // PlayerScore.AddDeath
        }''','''        if let Some(o) = owner {
            let _ = o; // MUTANT: the peer death decrement is skipped
        }''')

# The side death counter rides the same true-death branch (sideigc.h:466-473).
DEATH_SKIP_SIDE=('''        if self.ships[victim].side != NA
            && let Some(si) = self.side_index(self.ships[victim].side)
        {
            self.sides[si].deaths += 1;
        }''','''        if self.ships[victim].side != NA
            && let Some(si) = self.side_index(self.ships[victim].side)
        {
            let _ = si; // MUTANT: the side death decrement is skipped
        }''')

DEATH_SKIPS = [DEATH_SKIP_PEER, DEATH_SKIP_SIDE]

# Control 3 (RS-F10) — the mission-sized storage must keep the native iteration
# order. `DeactivateSide` walks `mission.Sectors.SelectMany(s => s.Models)`
# (Server.Lobby.cs:341-345, fsmission.cpp:5318-5427); reversing the sector walk
# reorders the elimination cascade's alerts, which the >16-sector tape sees.
SECTOR_ORDER_ANCHOR=('''        for sec in 0..self.cfg.sector_count {
            for &k in self.models.get(sec).map(|m| m.as_slice()).unwrap_or(&[]) {''','''        for sec in (0..self.cfg.sector_count).rev() {
            for &k in self.models.get(sec).map(|m| m.as_slice()).unwrap_or(&[]) {''')

# Control 4 (RS-F12) — the eject direction's normalise must be native
# `Vector::operator/(float)`, which divides by the reciprocal
# (zlib/vector.h:158-162; C# Allegiance.Core.Collision.Vector3.cs:44-48).
# A true division ships a forward/velocity one f32 ULP off the C# server for
# some draws, so the mutant must be caught on the eject-after-loot tape.
RECIPROCAL_TO_DIVISION=('''                    let inv_norm = 1.0f32 / l2.sqrt();
                    f = (nx * inv_norm, ny * inv_norm, nz * inv_norm);''','''                    let inv_norm = 1.0f32 / l2.sqrt();
                    let _ = inv_norm; // MUTANT: divide instead of the reciprocal
                    let sq = l2.sqrt();
                    f = (nx / sq, ny / sq, nz / sq);''')


def check(env,script,storage_script,compare,difference,run,eject_script=None):
    path=SCRATCH/'mutant-input.json'
    expected=compare(script,path,env)
    # RS-F12: the eject-after-loot tape is the reciprocal control's fixture.
    eject_path=SCRATCH/'mutant-eject-input.json'
    eject_expected=compare(eject_script,eject_path,env)
    # The storage control runs on the >16-sector tape: its elimination cascade
    # spans sectors, so the sector-order walk is observable.
    storage_path=SCRATCH/'mutant-storage-input.json'
    storage_expected=compare(storage_script,storage_path,env,map_name='m2xWE.igc')
    source=(ROOT/'src/Allegiance.Server.Rust/src/rules/loss.rs').read_text()
    driver=(HERE/'driver.rs').read_text()
    assert DRIVER_IMPORT_OLD in driver,'driver import anchor absent'
    driver=driver.replace('rules::loss::','rules::loss_mutant::loss::')
    driver=driver.replace('use allegiance_server::rules::loss_mutant::loss::{',DRIVER_IMPORT_NEW)
    mutants=[
        ('kill-credit-to-ejected-pod',[CREDIT_NEUTER,CREDIT_TO_VICTIM],script,path,expected),
        ('lives-decrement-skipped', DEATH_SKIPS,script,path,expected),
        ('sector-order-reversed',[SECTOR_ORDER_ANCHOR],storage_script,storage_path,storage_expected),
        ('eject-normalise-divided',[RECIPROCAL_TO_DIVISION],eject_script,eject_path,eject_expected),
    ]
    receipts=[]
    for name,edits,tape,tape_path,tape_expected in mutants:
        crate=SCRATCH/'mutants'/name
        crate.mkdir(parents=True,exist_ok=True)
        m=source
        for old,new in edits:
            assert old in m,f'mutation anchor absent: {name}'
            m=m.replace(old,new)
        # The module graph: rules::loss is the mutant; the crate-internal
        # paths point back at the real workspace crate.
        m=m.replace('crate::wire::','allegiance_server::wire::')
        m=m.replace('crate::data::','allegiance_server::data::')
        assert 'use allegiance_server::wire::' in m
        (crate/'loss.rs').write_text(m)
        # loss.rs carries top-of-file `//!` inner doc comments, which `include!`
        # cannot carry inside a module block (E0753). Declare it as a real
        # `#[path]` module so the docs are valid, then re-export it at the
        # `rules::loss` path the driver imports.
        (crate/'lib.rs').write_text(
            '#![forbid(unsafe_code)]\n'
            '#[path = "loss.rs"]\n'
            'pub mod loss;\n'
            'pub mod rules {\n'
            '    pub use crate::loss;\n'
            '}\n')
        (crate/'main.rs').write_text((HERE/'main.rs').read_text())
        (crate/'driver.rs').write_text(driver)
        (crate/'Cargo.toml').write_text('''[workspace]
[package]
name = "loss-mutant"
version = "0.0.0"
edition = "2024"
[lib]
path = "lib.rs"
[[bin]]
name = "loss-mutant"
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
        actual=run(crate/'target/release/loss-mutant',tape_path,env=env)
        assert tape_expected!=actual,f'mutant survived: {name}'
        diff=difference(tape_expected,actual)
        if name=='kill-credit-to-ejected-pod':
            # The first divergence is the lethal blow's step: the killer
            # peer's score row loses the kill (the ejected victim's row gains
            # one a row later).
            assert diff['step'] == 3 and diff['kind'] == 'score', diff
            assert 'kills' in diff['field'], diff
        elif name=='eject-normalise-divided':
            # The first eject-after-loot step: the EJECT packet's forward x.
            assert diff['step']==1 and diff['kind']=='msg', diff
            assert 'c9247fbf' in diff['actual'] and 'ca247fbf' in diff['expected'], diff
        elif name=='lives-decrement-skipped':
            # The first divergence is the clean bot death step: the side
            # death counter stops moving from that step on.
            assert diff['step'] == 4 and diff['kind'] in ('side', 'score'), diff
        elif name=='sector-order-reversed':
            # The storage control: the elimination cascade's alert order flips
            # in the >16-sector tape (the first differing row is a packet row).
            assert diff['kind'] == 'msg', diff
            assert diff['step'] == 5, diff
        row=dict(name=name,**diff);receipts.append(row)
        print('caught compiled mutant: '+json.dumps(row),flush=True)
    return receipts