"""Compile actual mutated production source in disposable crates; never patch
the tree. Two controls per the brief: a technology mask applied BEFORE its
bucket completes, and an incompatible part ACCEPTED by a buy; both must be
caught and named (step, side/player, field)."""
import json
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h49'

DRIVER_IMPORT_OLD='use allegiance_server::rules::production::{';
DRIVER_IMPORT_NEW='use economy_mutant::production::{';


def check(env,script,compare,difference,run):
    path=SCRATCH/'mutant-input.json'
    expected=compare(script,path,env)
    source=(ROOT/'src/Allegiance.Server.Rust/src/rules/production.rs').read_text()
    driver=(HERE/'driver.rs').read_text()
    assert DRIVER_IMPORT_OLD in driver,'driver import anchor absent'
    # Rewrite every `production::` path first, then repair the import line.
    driver=driver.replace('production::','economy_mutant::production::')
    driver=driver.replace('use allegiance_server::rules::economy_mutant::production::{',
                          DRIVER_IMPORT_NEW)
    cases=[
        # Tech mask bit set before the bucket completes: the donating player's
        # spend immediately OR-s the development's effect techs into the side's
        # mask (sideigc.h:194-210 says the OR happens at COMPLETION, and only
        # genuinely-new bits are announced with SIDE_TECH_CHANGE(75)). The
        # scripted tape's team-money donation (step 20, effect bit byte26 0x04)
        # flips the side's dev-tech row one step before the real completion.
        ('tech-mask-set-before-completion',
         '''            self.cfg.buckets[b].invested_money += amount;
            refund -= amount;''',
         '''            self.cfg.buckets[b].invested_money += amount;
            refund -= amount;
            if self.cfg.buckets[b].item_type == ITEM_DEVELOPMENT {
                if let Some(dev) = self.cfg.core.dev(self.cfg.buckets[b].item_id) {
                    for (d, e) in self.side_dev_techs[si].iter_mut().zip(dev.ttbm_effects) {
                        *d |= e;
                    }
                }
            }'''),
        # Incompatible part accepted by a buy: the hardpoint/PmEquipment gate
        # (DataHullTypeIGC.CanMountPart, hullTypeIGC.h:163-176,199-213) in the
        # buy projection is dropped, so part 87 (mask 8192) mounts on hull 20
        # (hardpoints mask 24) instead of being skipped with
        # FBoughtEverything=false (step 17 of the scripted tape).
        ('incompatible-part-accepted-by-buy',
         '''            if !can_mount(&granted_hull, &part, signed_mount as i32) || occupied {
                skipped += 1;
                continue;
            }''',
         '''            if occupied {
                skipped += 1;
                continue;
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
        (crate/'production.rs').write_text(mutated)
        (crate/'lib.rs').write_text('#![forbid(unsafe_code)]\npub mod production;\n')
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
        if name=='tech-mask-set-before-completion':
            # The first divergence must be the side-0 tech row right after the
            # team-money donation (step 20): the effect bit lands one step
            # before the real completion instead of at it.
            assert diff['step']==20 and diff['kind']=='devtechs',diff
            assert 'side[0]' in diff['field'],diff
        else:
            # The first divergence is the successor-hull buy at step 16: the
            # mutation lets weapon 50 (mask 32) mount on hull 20's hardpoints
            # (mask 24) instead of skipping it, so the refusal-tail ACK becomes
            # a granted-part ACK (step 17's part 87 diverges the same way).
            assert diff['step']==16 and diff['kind'] in ('msg','ship'),diff
        row=dict(name=name,**diff);receipts.append(row)
        print('caught compiled mutant: '+json.dumps(row),flush=True)
    return receipts