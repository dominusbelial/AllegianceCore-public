"""Compile actual altered kernel source in disposable crates, then compare C#."""
import json,os
import check as proof,corpus

def check(compare,run):
 rows=[];source=proof.CRATE/'src/sim/dock.rs'
 for name,before,after,script in [
  ('skipped-dock-side-check','if st.side != side && !allied {','if false && st.side != side && !allied {',corpus.dock_gates()),
  ('reversed-rescue-tie-order','if !pod || !rescuer {','self.candidates.reverse(); self.candidate_slots.reverse();\n        if !pod || !rescuer {',corpus.rescue_ties())]:
  start=proof.clock();root=proof.SCRATCH/'mutants'/name;(root/'sim/dock').mkdir(parents=True,exist_ok=True)
  s=source.read_text();assert s.count(before)==1,(name,before);changed=s.replace(before,after);(root/'sim/dock.rs').write_text(changed)
  for p in (proof.CRATE/'src/sim/dock').glob('*.rs'):(root/'sim/dock'/p.name).write_bytes(p.read_bytes())
  (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,collision};\npub mod sim{pub use allegiance_server::sim::{motion,fire,equipment,expendable};pub mod dock;}\n')
  (root/'driver.rs').write_text((proof.HERE/'driver.rs').read_text().replace('allegiance_server::','dock_mutant::'))
  (root/'main.rs').write_text('mod driver;\nfn main(){let a:Vec<_>=std::env::args().collect();let root=serde_json::from_slice(&std::fs::read(&a[1]).unwrap()).unwrap();print!("{}",driver::run(&root));}\n')
  relative=os.path.relpath(proof.CRATE,root)
  (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="dock-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="dock-mutant"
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
  expected=run('dotnet',proof.CS,path);binary=root/'target/release/dock-mutant';actual=run(binary,path);assert expected!=actual,'mutant survived: '+name
  row=dict(name=name,startedUtc=start,endedUtc=proof.clock(),sourceSha256=proof.sha(changed.encode()),binarySha256=proof.sha(binary.read_bytes()),**proof.difference(expected,actual));rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
 return rows
