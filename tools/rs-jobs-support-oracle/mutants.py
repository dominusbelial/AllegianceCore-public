"""Compile actual RS-H46B model mutations; retain the first named divergence.

Mutant 1 skips the CanSeeWingmanTarget fact on the goto reacquire leg (the
brief's "skipped visibility check on a wingman target"); mutant 2 drops the
P299 doubling rule from the nanite repair credit. Both must be caught and
named (tick, ship, field).
"""
import json,os
import check as proof,corpus,defend_retreat
def check(compare,run):
 rows=[]
 for name,file,script,replace in [
  ('defend-without-weapon','defend.rs',defend_retreat.defend_acquire(armed_guard=False),('if !damaging_primary {','if false && !damaging_primary {')),
  ('defend-cooldown-short','defend.rs',defend_retreat.defend_acquire(),('slots.check_cooldown = 200;','slots.check_cooldown = 199;')),
  ('defend-switch-without-margin','defend.rs',defend_retreat.defend_ranges(),('near < distance - 1000.0','near < distance')),
  ('retreat-delay-at-boundary','retreat.rs',defend_retreat.retreat_wingman(),('now < slots.time_ran_away','now <= slots.time_ran_away')),
  ('retreat-nanite-flees','retreat.rs',defend_retreat.retreat_exempt(gun=-20),('!f.nanite_primary','true')),
  ('retreat-build-distance-tie-flees','retreat.rs',defend_retreat.retreat_builder(),('> (f.position - repair).length_squared()','>= (f.position - repair).length_squared()')),
  ('retreat-miner-restores-remote','retreat.rs',defend_retreat.retreat_miner(remote=True),('slots.pilot == jobs_econ::MINER\n                && f.old_miner_sector','false\n                && f.old_miner_sector')),
  ('skipped-wingman-visibility','wingman.rs',corpus.wingman_attack(),('        && reacquire\n','')),
  ('repair-credit-without-doubling','repair.rs',corpus.repair(),('    let mut credit = restored;\n    if threat_to_station {\n        credit *= 2.0;\n    }\n','    let credit = restored;\n    let _ = threat_to_station;\n'))]:
  start=proof.clock();root=proof.SCRATCH/'mutants'/name;(root/'sim/jobs_support').mkdir(parents=True,exist_ok=True)
  for p in [proof.CRATE/'src/sim/jobs_support.rs',*(proof.CRATE/'src/sim/jobs_support').glob('*.rs')]:
   rel=p.relative_to(proof.CRATE/'src');(root/rel).write_bytes(p.read_bytes())
  target=root/'sim/jobs_support'/file;source=target.read_text()
  before,after=replace
  assert source.count(before)==1,(name,source.count(before));changed=source.replace(before,after)
  target.write_text(changed)
  (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::visibility;\npub mod sim{pub use allegiance_server::sim::{dock,motion,orders,transit,jobs_econ};pub mod jobs_support;}\n')
  (root/'support.rs').write_text((proof.HERE/'support.rs').read_text().replace('allegiance_server::','support_mutant::'))
  (root/'defend_retreat.rs').write_text((proof.HERE/'defend_retreat.rs').read_text().replace('allegiance_server::','support_mutant::'))
  (root/'main.rs').write_text('#![forbid(unsafe_code)]\nmod support;\nfn main(){let a:Vec<_>=std::env::args().collect();let root:serde_json::Value=serde_json::from_slice(&std::fs::read(&a[1]).unwrap()).unwrap();print!("{}",support::run(&root));}\n')
  relative=os.path.relpath(proof.CRATE,root)
  (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="support-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="support-mutant"
path="main.rs"
[dependencies]
allegiance-server={{path="{relative}"}}
serde_json={{version="=1.0.157",default-features=false,features=["std","raw_value"]}}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
incremental=false
debug="line-tables-only"
split-debuginfo="packed"
panic="unwind"
''')
  run('cargo','build','--manifest-path',root/'Cargo.toml','--offline','--release')
  path=proof.SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n');expected=run('dotnet',proof.CS,path);actual=run(root/'target/release/support-mutant',path)
  assert expected!=actual,'mutant survived: '+name
  row=dict(name=name,startedUtc=start,endedUtc=proof.clock(),sourceSha256=proof.sha(changed.encode()),binarySha256=proof.sha((root/'target/release/support-mutant').read_bytes()),**proof.difference(expected,actual))
  fields={'defend-without-weapon':{'event'},'defend-cooldown-short':{'check_cooldown'},'defend-switch-without-margin':{'event'},'retreat-delay-at-boundary':{'event'},'retreat-nanite-flees':{'event'},'retreat-build-distance-tie-flees':{'event'},'retreat-miner-restores-remote':{'planSlot.id'}}
  if name in fields:assert row['field'] in fields[name],f'{name}: unrelated divergence {row}'
  rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
 return rows
