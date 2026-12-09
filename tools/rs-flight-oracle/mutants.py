"""Compiled controls at owned dispatch/owner-call boundaries; no shared source
is changed. H44's energy debit is deliberately undone at H56's proof boundary.
"""
import gzip,json,os
from pathlib import Path
import check as proof

def build(name,file,before,after,run):
 root=proof.SCRATCH/'mutants'/name;(root/'session/flight').mkdir(parents=True,exist_ok=True)
 for p in [proof.CRATE/'src/session/flight.rs',*(proof.CRATE/'src/session/flight').glob('*.rs')]:
  rel=p.relative_to(proof.CRATE/'src');(root/rel).write_bytes(p.read_bytes())
 (root/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{sim,wire,data,visibility,rules};\npub mod session{pub use allegiance_server::session::{join,team,social};pub mod flight;}\n')
 for p in ['flight.rs','bench.rs','production.rs']:(root/p).write_text((proof.HERE/p).read_text().replace('allegiance_server::','flight_mutant::'))
 target=root/file;s=target.read_text();assert s.count(before)==1,(file,before,s.count(before));s=s.replace(before,after,1);target.write_text(s)
 modules={'driver':'tools/rs-dock-oracle/driver.rs','transit':'tools/rs-transit-oracle/transit.rs','orders':'tools/rs-orders-oracle/orders.rs','pure':'tools/rs-orders-oracle/pure.rs','econ':'tools/rs-jobs-econ-oracle/econ.rs','chain':'tools/rs-flight-oracle/chain.rs'}
 code='#![forbid(unsafe_code)]\n#![allow(dead_code)]\n'
 for key,value in modules.items():code+=f'#[path="{os.path.relpath(proof.ROOT/value,root)}"]mod {key};\n'
 code+='mod bench;mod flight;\nfn main(){let a:Vec<_>=std::env::args().collect();let root:serde_json::Value=serde_json::from_slice(&std::fs::read(&a[1]).unwrap()).unwrap();print!("{}",flight::run(&root));}\n';(root/'main.rs').write_text(code)
 (root/'Cargo.toml').write_text(f'''[workspace]
[package]
name="flight-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="flight-mutant"
path="main.rs"
[dependencies]
allegiance-server={{path="{os.path.relpath(proof.CRATE,root)}"}}
serde_json={{version="=1.0.157",default-features=false,features=["std","raw_value"]}}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
''')
 run('cargo','build','--manifest-path',root/'Cargo.toml','--offline','--release')
 return root/'target/release/flight-mutant',proof.sha(s.encode())
def check(run):
 rows=[]
 controls=[('pose-without-timing-gate','session/flight/pose.rs','if dt < -1.5 || dt > 1.5 {','if false {','poses','outcome'),
 ('skipped-anchor-energy-debit','flight.rs','    transit.apply(dock, c);','''    let energies_before:Vec<_>=dock.world.ships.iter().map(|s|(s.id,s.equipment.energy)).collect();
    transit.apply(dock, c);
    if mode=="countdown"{for (id,energy)in energies_before{if let Some(s)=dock.world.ship_mut(id){s.equipment.energy=energy;}}}''','live-combat','energy'),
 ('buy-without-docked-gate','session/flight/production.rs',
  'let result = owner.buy_loadout(from, u.hull_id(), u.launch(), &parts[..count]);',
  '''if world.ship(ship).unwrap().station.is_none() { owner.cfg.players[from].dock_station_type = owner.cfg.core.stations[0].id; }
                    let result = owner.buy_loadout(from, u.hull_id(), u.launch(), &parts[..count]);''',
  'production-routes','bytes'),
 ('swap-echo-dropped','session/flight/production.rs',
  'if eligible {',
  'if eligible && !matches!(result, Result::Swap(SwapOutcome::Swapped)) {',
  'production-routes','packet.bytes')]
 for name,file,before,after,fixture,field in controls:
  start=proof.clock();binary,source=build(name,file,before,after,run)
  expected=gzip.decompress((proof.FIXTURES/(fixture+'.trace.gz')).read_bytes());actual=proof.canonical(run(binary,proof.SCRATCH/'scripts'/(fixture+'.json')))
  diff=proof.difference(expected,actual);assert diff,name+' survived'
  assert diff['field']==field,(name,diff)
  row=dict(name=name,start=start,end=proof.clock(),binarySha256=proof.sha(binary.read_bytes()),sourceSha256=source,**diff);rows.append(row);print('caught compiled control: '+json.dumps(row),flush=True)
 return rows
