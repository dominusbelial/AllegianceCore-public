"""Compile actual fire source mutations in disposable crates, never patch goldens."""
import json
from pathlib import Path
import check as proof,corpus

def check_mutants(compare,run):
    rows=[]
    root_source=proof.CRATE/'src/sim/fire'
    damage=(root_source/'damage.rs').read_text()
    first=damage.index('        let mut leakage = if let Some(shield) = self.shield {')
    middle=damage.index('        let old = self.fraction;',first)
    last=damage.index('        let event = DamageEvent {',middle)
    order_before=damage[first:last]
    order_after='        let mut leakage = hit.amount;\n'+damage[middle:last]+damage[first:middle].replace('let mut leakage =','let _post_hull_leakage =')
    for name,filename,before,after,script in [
        ('extra-rng-draw','weapon.rs','let r = 0.0 +','let _extra = rng.next_double();\n                        let r = 0.0 +',corpus.smoke()),
        ('shield-hull-order-swap','damage.rs',order_before,order_after,corpus.smoke()),
    ]:
        started=proof.clock();root=proof.SCRATCH/'mutants'/name;(root/'sim/fire').mkdir(parents=True,exist_ok=True)
        (root/'sim/fire.rs').write_bytes((proof.CRATE/'src/sim/fire.rs').read_bytes())
        changed=None
        for p in root_source.glob('*.rs'):
            s=p.read_text()
            if p.name==filename:
                assert s.count(before)==1,(name,before)
                s=s.replace(before,after);changed=s
            (root/'sim/fire'/p.name).write_text(s)
        (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,world,collision};\npub mod sim {pub use allegiance_server::sim::{motion,equipment,stages};pub mod fire;}\n')
        for p in proof.HERE.glob('*.rs'):(root/p.name).write_text(p.read_text().replace('allegiance_server::','fire_mutant::'))
        # Relative paths only, even in ignored scratch manifests.
        import os
        relative=os.path.relpath(proof.CRATE,root)
        (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="fire-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="fire-mutant"
path="main.rs"
[dependencies]
allegiance-server={{path="{relative}"}}
serde_json={{version="=1.0.157",default-features=false,features=["std","raw_value"]}}
sha2={{version="=0.11.3",default-features=false}}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
''')
        run('cargo','build','--manifest-path',root/'Cargo.toml','--offline','--release')
        path=proof.SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
        expected=run('dotnet',proof.CS,path);binary=root/'target/release/fire-mutant';actual=run(binary,path)
        assert expected!=actual,'compiled mutant survived: '+name
        row=dict(name=name,startedUtc=started,endedUtc=proof.clock(),sourceSha256=proof.sha(changed.encode()),binarySha256=proof.sha(binary.read_bytes()),**proof.difference(expected,actual));rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
    return rows

def check(compare,run):return check_mutants(compare,run)
