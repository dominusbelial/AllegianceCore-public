"""Compile actual mutated economy source in disposable crates; never patch
the tree. Two controls per the brief: an off-by-one payday interval and a
skipped insufficient-funds check; both must be caught and named (step,
side/player, field)."""
import json
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h48'

DRIVER_IMPORT_OLD='use allegiance_server::rules::economy::{';
DRIVER_IMPORT_NEW='use economy_mutant::economy::{';


def check(env,script,compare,difference,run):
    path=SCRATCH/'mutant-input.json'
    expected=compare(script,path,env)
    source=(ROOT/'src/Allegiance.Server.Rust/src/rules/economy.rs').read_text()
    driver=(HERE/'driver.rs').read_text()
    assert DRIVER_IMPORT_OLD in driver,'driver import anchor absent'
    driver=driver.replace(DRIVER_IMPORT_OLD,DRIVER_IMPORT_NEW)
    driver=driver.replace('economy::NA','economy_mutant::economy::NA')
    cases=[
        # Off-by-one payday interval: the fire gate becomes strict (>) so a
        # tick landing exactly ON the armed time is skipped — the payday runs
        # one interval late (fsmission.cpp:2514's `timeNow >= m_timeNextPayday`
        # becomes wrong at the boundary).
        ('off-by-one-payday-interval',
         '''        if now < self.next_payday {
            return;
        }''',
         '''        if now <= self.next_payday {
            return;
        }'''),
        # Skipped insufficient-funds check: the P198 per-player wallet gate
        # (FedSrv.CPP:7148, pfsPlayer->GetMoney() >= moneyGiven) is dropped,
        # so an unaffordable bucket donation spends instead of refusing.
        ('skipped-insufficient-funds-check',
         '''        if wallet < money_given {
            return BucketDonateOutcome::RefusedFunds;
        }''',
         '''        if false {
            return BucketDonateOutcome::RefusedFunds;
        }'''),
    ]
    receipts=[]
    for name,old,new in cases:
        crate=SCRATCH/'mutants'/name
        crate.mkdir(parents=True,exist_ok=True)
        assert old in source, f'mutation anchor absent: {name}'
        mutated=source.replace(old,new)
        mutated=mutated.replace('crate::wire::','allegiance_server::wire::')
        assert 'use allegiance_server::wire::' in mutated
        (crate/'economy.rs').write_text(mutated)
        (crate/'lib.rs').write_text('#![forbid(unsafe_code)]\npub mod economy;\n')
        (crate/'main.rs').write_text((HERE/'main.rs').read_text())
        (crate/'driver.rs').write_text(driver)
        (crate/'Cargo.toml').write_text('''[workspace]
[package]
name = "economy-mutant"
version = "0.0.0"
edition = "2024"
[lib]
path = "lib.rs"
[[bin]]
name = "economy-mutant"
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
        actual=run(crate/'target/release/economy-mutant',path,env=env)
        assert expected!=actual,f'mutant survived: {name}'
        diff=difference(expected,actual)
        if name=='off-by-one-payday-interval':
            # The first divergence must be the payday boundary: step 14 (the
            # t=160 tick) loses its PAYDAY(114) rows and treasury/wallet
            # deltas, so the traces desynchronize at the first payday line of
            # step 14 (msg or payday or side or wallet).
            assert diff['step']==14 and diff['kind'] in ('msg','payday','side','wallet'),diff
        else:
            # The first divergence must be the unaffordable donation at step
            # 8 (player 0): the refusal becomes a spend.
            assert diff['step']==8 and diff['kind'] in ('cmd','msg','wallet'),diff
        row=dict(name=name,**diff);receipts.append(row)
        print('caught compiled mutant: '+json.dumps(row),flush=True)
    return receipts