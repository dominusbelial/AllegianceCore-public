"""Actual compiled comparator and re-detection mutations; unchanged goldens."""
import json
import check,corpus

def mutants():
    source=(check.CRATE/'src/collision/contacts.rs').read_text();rows=[]
    swapped=source.replace('c[a.a].ordinal.cmp(&c[b.a].ordinal)','c[b.a].ordinal.cmp(&c[a.a].ordinal)').replace('c[a.b].ordinal.cmp(&c[b.b].ordinal)','c[b.b].ordinal.cmp(&c[a.b].ordinal)')
    skipped=source.replace('recalculate = true;','recalculate = false;')
    assert source!=swapped and source!=skipped,'compiled mutation anchors'
    script=corpus.scripts()['boundaries']
    for name,changed in [('swapped-pair-order',swapped),('skipped-redetection',skipped)]:
        started=check.clock();root=check.SCRATCH/'mutants'/name;(root/'collision/contacts').mkdir(parents=True,exist_ok=True)
        (root/'collision/contacts.rs').write_text(changed)
        for p in (check.CRATE/'src/collision/contacts').glob('*.rs'):(root/'collision/contacts'/p.name).write_bytes(p.read_bytes())
        (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,sim,world};\npub mod collision {pub use allegiance_server::collision::{broadphase,narrowphase};pub mod contacts;}\n')
        for p in check.HERE.glob('*.rs'):(root/p.name).write_text(p.read_text().replace('allegiance_server::','contacts_mutant::'))
        (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="contacts-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="contacts-mutant"
path="main.rs"
[dependencies]
allegiance-server={{path="{check.CRATE}"}}
serde_json={{version="=1.0.157",default-features=false,features=["std","raw_value"]}}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
''')
        path=check.SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
        expected,_=check.run('dotnet',check.CS,path)
        check.run('cargo','build','--manifest-path',root/'Cargo.toml','--offline','--release')
        binary=root/'target/release/contacts-mutant';actual,_=check.run(binary,path);assert actual!=expected,('compiled mutant survived',name)
        row=dict(name=name,startedUtc=started,endedUtc=check.clock(),sourceSha256=check.sha(changed.encode()),binarySha256=check.sha(binary.read_bytes()),**check.difference(expected,actual));rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
    return rows
