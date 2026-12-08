"""Compile two actual source changes in disposable crates; never mutate goldens."""
import json,os
import check as proof,corpus

def check(compare,run):
 rows=[]
 for name,file,before,after,script in [
  ('skipped-reentry-guard','transit.rs','if self.reentry_guard && !f.npc && f.arrival == w.id && f.intended != w.id {','if false && self.reentry_guard && !f.npc && f.arrival == w.id && f.intended != w.id {',corpus.guard()),
  ('swapped-exit-placement-draw-order','transit/exit.rs','let up_off = native_random(rng, 2.0, 5.0);\n    let right_off = native_random(rng, 2.0, 5.0);','let right_off = native_random(rng, 2.0, 5.0);\n    let up_off = native_random(rng, 2.0, 5.0);',corpus.transit())]:
  start=proof.clock();root=proof.SCRATCH/'mutants'/name;(root/'sim/transit').mkdir(parents=True,exist_ok=True)
  for p in [proof.CRATE/'src/sim/transit.rs',*(proof.CRATE/'src/sim/transit').glob('*.rs')]:
   rel=p.relative_to(proof.CRATE/'src');(root/rel).write_bytes(p.read_bytes())
  target=root/'sim'/file;source=target.read_text();assert source.count(before)==1,(name,before);changed=source.replace(before,after);target.write_text(changed)
  (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,collision};\npub mod sim{pub use allegiance_server::sim::{motion,fire,equipment,expendable,dock};pub mod transit;}\n')
  (root/'transit.rs').write_text((proof.HERE/'transit.rs').read_text().replace('allegiance_server::','transit_mutant::'))
  driver=os.path.relpath(proof.ROOT/'tools/rs-dock-oracle/driver.rs',root)
  (root/'main.rs').write_text(f'#[path="{driver}"] mod driver;\nmod transit;\nfn main(){{let a:Vec<_>=std::env::args().collect();let root=serde_json::from_slice(&std::fs::read(&a[1]).unwrap()).unwrap();print!("{{}}",transit::run(&root));}}\n')
  relative=os.path.relpath(proof.CRATE,root)
  (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="transit-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="transit-mutant"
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
  expected=run('dotnet',proof.CS,path);binary=root/'target/release/transit-mutant';actual=run(binary,path);assert expected!=actual,'mutant survived: '+name
  row=dict(name=name,startedUtc=start,endedUtc=proof.clock(),sourceSha256=proof.sha(changed.encode()),binarySha256=proof.sha(binary.read_bytes()),**proof.difference(expected,actual));rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
 return rows
