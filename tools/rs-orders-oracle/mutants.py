"""Compile actual H45 kernel mutations; retain first planner divergence."""
import json,os
import check as proof,corpus
def check(compare,run):
 rows=[]
 tie=corpus.pure([corpus.step(obstacles=[corpus.obstacle((-1,0,0),3),corpus.obstacle((1,0,0),3,key=9)])])
 for name,file,script in [('skipped-target-validation','navigation.rs',corpus.target_changes('dead')),('swapped-dodge-order-zero-draw-equivalent','native.rs',tie)]:
  start=proof.clock();root=proof.SCRATCH/'mutants'/name;(root/'sim/orders').mkdir(parents=True,exist_ok=True)
  for p in [proof.CRATE/'src/sim/orders.rs',*(proof.CRATE/'src/sim/orders').glob('*.rs')]:
   rel=p.relative_to(proof.CRATE/'src');(root/rel).write_bytes(p.read_bytes())
  target=root/'sim/orders'/file;source=target.read_text()
  if file=='navigation.rs':
   before='!dead && !docked && visible';after='{let _=(dead,docked,visible);true}'
   assert source.count(before)==1;changed=source.replace(before,after)
  else:
   a=source.index('pub fn dodge(');b=source.index('pub fn direction(',a);body=source[a:b]
   assert body.count('for o in obstacles {')==1
   changed=source[:a]+body.replace('for o in obstacles {','for o in obstacles.iter().rev() {')+source[b:]
  target.write_text(changed)
  (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,collision,visibility};\npub mod sim{pub use allegiance_server::sim::{motion,fire,equipment,expendable,dock,transit};pub mod orders;}\n')
  for name_rs in ['orders.rs','pure.rs']:(root/name_rs).write_text((proof.HERE/name_rs).read_text().replace('allegiance_server::','orders_mutant::'))
  driver=os.path.relpath(proof.ROOT/'tools/rs-dock-oracle/driver.rs',root);transit=os.path.relpath(proof.ROOT/'tools/rs-transit-oracle/transit.rs',root)
  (root/'main.rs').write_text(f'#[path="{driver}"] mod driver;\n#[path="{transit}"]mod transit;\nmod pure;mod orders;\nfn main(){{let a:Vec<_>=std::env::args().collect();let root:serde_json::Value=serde_json::from_slice(&std::fs::read(&a[1]).unwrap()).unwrap();let out=if root["pure"].as_bool().unwrap_or(false){{pure::run(&root)}}else{{orders::run(&root)}};print!("{{out}}");}}\n')
  relative=os.path.relpath(proof.CRATE,root)
  (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="orders-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="orders-mutant"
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
  path=proof.SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n');expected=run('dotnet',proof.CS,path);binary=root/'target/release/orders-mutant';actual=run(binary,path);assert expected!=actual,'mutant survived: '+name
  row=dict(name=name,startedUtc=start,endedUtc=proof.clock(),sourceSha256=proof.sha(changed.encode()),binarySha256=proof.sha(binary.read_bytes()),**proof.difference(expected,actual))
  if file=='native.rs':row['drawContract']='C# Dodge consumes zero draws. The requested draw swap is inapplicable; reverse the competing dodge candidates instead, preserving zero draws.'
  rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
 return rows
