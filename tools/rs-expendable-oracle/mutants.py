"""Compile real source mutants in disposable crates; never modify expected data."""
import json,os
import check as proof,corpus

def check(compare,run):
 rows=[];source=proof.CRATE/'src/sim/expendable'
 for name,filename,before,after,script in [
  ('extra-seeker-draw','missile.rs','if now > self.ready {','if now > self.ready {\n            let _extra_seeker_draw = site.random();',corpus.lock_spoof()),
  ('skipped-spoof-check','expendable.rs','if roll <= f {','if false && roll <= f {',corpus.lock_spoof())]:
  start=proof.clock();root=proof.SCRATCH/'mutants'/name;(root/'sim/expendable').mkdir(parents=True,exist_ok=True)
  changed=None
  for p in [proof.CRATE/'src/sim/expendable.rs',*source.glob('*.rs')]:
   s=p.read_text()
   if p.name==filename:
    assert s.count(before)==1,(name,before);s=s.replace(before,after);changed=s
   dest=root/'sim'/('expendable.rs' if p.name=='expendable.rs' else 'expendable/'+p.name);dest.write_text(s)
  (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,wire,collision,world};\npub mod sim{pub use allegiance_server::sim::{motion,fire,equipment,stages};pub mod expendable;}\n')
  for p in proof.HERE.glob('*.rs'):(root/p.name).write_text(p.read_text().replace('allegiance_server::','expendable_mutant::'))
  relative=os.path.relpath(proof.CRATE,root)
  (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="expendable-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="expendable-mutant"
path="main.rs"
[dependencies]
allegiance-server={{path="{relative}"}}
serde_json={{version="=1.0.157",default-features=false,features=["std","raw_value"]}}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
''')
  run('cargo','build','--manifest-path',root/'Cargo.toml','--offline','--release')
  path=proof.SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
  expected=run('dotnet',proof.CS,path);binary=root/'target/release/expendable-mutant';actual=run(binary,path)
  assert expected!=actual,'mutant survived: '+name
  row=dict(name=name,startedUtc=start,endedUtc=proof.clock(),sourceSha256=proof.sha(changed.encode()),binarySha256=proof.sha(binary.read_bytes()),**proof.difference(expected,actual));rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
 return rows
