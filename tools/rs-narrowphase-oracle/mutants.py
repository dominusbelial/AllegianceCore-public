"""Compile real source mutations in disposable crates; goldens stay unchanged."""
import json
import check
import corpus

def mutants():
    source=(check.CRATE/'src/collision/narrowphase.rs').read_text();rows=[]
    reassociated=source.replace('add(\n        add(mul(a.0[0], b.0[0]), mul(a.0[1], b.0[1])),\n        mul(a.0[2], b.0[2]),\n    )','add(mul(a.0[0], b.0[0]), add(mul(a.0[1], b.0[1]), mul(a.0[2], b.0[2])))')
    assert reassociated!=source,'reassociation mutation anchor'
    swapped=source.replace('let mut ia = if ha < 0 { ha } else { 0 };','let mut ia = if ha < 0 { ha } else { (ha-1).max(0) };').replace('ia += 1;\n        if ia >= ha {','ia -= 1;\n        if ia < 0 {')
    assert swapped!=source and 'ia -= 1' in swapped,'sub-shape mutation anchor'
    scripts=corpus.scripts()
    for name,changed,script in [('reassociated-dot-sum',reassociated,scripts['random']),('reversed-cvh-subshape-order',swapped,scripts['boundaries'])]:
        started=check.clock()
        root=check.SCRATCH/'mutants'/name;(root/'collision/narrowphase').mkdir(parents=True,exist_ok=True)
        (root/'collision/narrowphase.rs').write_text(changed)
        for p in (check.CRATE/'src/collision/narrowphase').glob('*.rs'):(root/'collision/narrowphase'/p.name).write_bytes(p.read_bytes())
        (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,sim};\npub mod collision { pub use allegiance_server::collision::broadphase; pub mod narrowphase; }\n')
        for p in check.HERE.glob('*.rs'):(root/p.name).write_text(p.read_text().replace('allegiance_server::','narrowphase_mutant::'))
        (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="narrowphase-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="narrowphase-mutant"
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
        actual,_=check.run(root/'target/release/narrowphase-mutant',path)
        assert actual!=expected,('compiled mutant survived',name)
        diff=check.difference(expected,actual)
        # Discrete fields have no ULP distance. Keep that explicit.
        row=dict(name=name,startedUtc=started,endedUtc=check.clock(),**diff)
        if name=='reversed-cvh-subshape-order':
            for expected_row,actual_row in zip(expected.decode().splitlines(),actual.decode().splitlines()):
                x=expected_row.split('|');y=actual_row.split('|')
                if x[2]=='pair' and y[2]=='pair' and x[8:10]!=y[8:10]:
                    field=8 if x[8]!=y[8] else 9
                    row['firstSubShapeDifference']=dict(step=int(x[0]),pair=list(map(int,x[4:6])),field='subShapeA' if field==8 else 'subShapeB',expected=int(x[field]),actual=int(y[field]),ulp=None)
                    break
            assert 'firstSubShapeDifference' in row,'order mutation must change actual sub-shape bits'
        row['ulpReason']='raw IEEE distance' if row.get('ulp') is not None else 'discrete field; ULP not applicable';rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
    return rows
