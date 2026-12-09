"""Compile two real job-kernel mutations and name the first raw-state failure."""
import json,os
import check as proof,corpus

def check(compare,run):
 results=[]
 cap=corpus.base();cap['econ']['jobs'][0].update(ore=corpus.bits(89.75),mining=700);cap['steps']=[corpus.cmd('mine',1001,dt=corpus.bits(1))]
 for name,file,before,after,script in [
  ('skipped-ore-capacity-check','mining.rs','if j.ore + requested >= j.capacity {','if false && j.ore + requested >= j.capacity {',cap),
  ('build-progress-applied-twice','building.rs','(now - self.start) * self.scale,','((now - self.start) + (now - self.start)) * self.scale,',corpus.build()),
 ]:
  start=proof.clock();root=proof.SCRATCH/'mutants'/name;(root/'sim/jobs_econ').mkdir(parents=True,exist_ok=True)
  for p in [proof.CRATE/'src/sim/jobs_econ.rs',*(proof.CRATE/'src/sim/jobs_econ').glob('*.rs')]:
   rel=p.relative_to(proof.CRATE/'src');(root/rel).write_bytes(p.read_bytes())
  target=root/'sim/jobs_econ'/file;source=target.read_text();assert source.count(before)==1;changed=source.replace(before,after);target.write_text(changed)
  helpers=(proof.CRATE/'src/sim/orders.rs').read_text().split('pub(crate) fn dot',1)[1]
  helpers='pub(crate) fn dot'+helpers
  (root/'lib.rs').write_text('#![forbid(unsafe_code)]\n#![allow(dead_code)]\npub use allegiance_server::{data,collision,visibility,wire};\npub mod sim{pub use allegiance_server::sim::{motion,fire,equipment,expendable,dock,transit};pub mod orders{pub use allegiance_server::sim::orders::*;use crate::sim::motion::{Controls,Vector};'+helpers+'}pub mod jobs_econ;}\n')
  (root/'econ.rs').write_text((proof.HERE/'econ.rs').read_text().replace('allegiance_server::','jobs_mutant::'))
  paths={k:os.path.relpath(proof.ROOT/p,root)for k,p in [('driver','tools/rs-dock-oracle/driver.rs'),('transit','tools/rs-transit-oracle/transit.rs'),('orders','tools/rs-orders-oracle/orders.rs'),('pure','tools/rs-orders-oracle/pure.rs')]}
  (root/'main.rs').write_text(''.join(f'#[path="{v}"]mod {k};\n'for k,v in paths.items())+'mod econ;fn main(){let a:Vec<_>=std::env::args().collect();let root:serde_json::Value=serde_json::from_slice(&std::fs::read(&a[1]).unwrap()).unwrap();print!("{}",econ::run(&root));}\n')
  relative=os.path.relpath(proof.CRATE,root)
  (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="jobs-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="jobs-mutant"
path="main.rs"
[dependencies]
allegiance-server={{path="{relative}"}}
serde_json={{version="=1.0.157",default-features=false,features=["std","raw_value"]}}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
''')
  (root/"Cargo.lock").write_bytes((proof.CRATE/"Cargo.lock").read_bytes())
  target_dir=proof.SCRATCH/'mutant-target';run('cargo','build','--manifest-path',root/'Cargo.toml','--offline','--release','--target-dir',target_dir)
  path=proof.SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n');expected=run('dotnet',proof.CS,path);binary=target_dir/'release/jobs-mutant';actual=run(binary,path);assert expected!=actual,'mutant survived: '+name
  row=dict(name=name,startedUtc=start,endedUtc=proof.clock(),sourceSha256=proof.sha(changed.encode()),binarySha256=proof.sha(binary.read_bytes()),**proof.difference(expected,actual))
  assert row['ship']=='900' and row['field']==('ore'if file=='mining.rs'else'position.z'),row
  if file=='building.rs':row['clockContract']='C# Update(now) is absolute and idempotent. Doubling its elapsed step (rather than invoking an identical Update(now) twice) is the non-idempotent duplicate-progress control.'
  results.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
 return results
