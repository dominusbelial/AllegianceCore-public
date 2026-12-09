"""Compile real H63 source mutations in disposable crates; never edit baseline."""
import gzip,json,shutil
from check import CRATE,HERE,ROOT,SCRATCH,CS,run,difference

def mutant(name,patches):
 d=SCRATCH/'mutants'/name;home=d/'src/broadcast/events';home.mkdir(parents=True,exist_ok=True)
 for p in (CRATE/'src/broadcast/events').glob('*.rs'):shutil.copyfile(p,home/p.name)
 shutil.copyfile(CRATE/'src/broadcast/events.rs',home/'mod.rs')
 for file,old,new in patches:
  p=home/file;s=p.read_text();assert s.count(old)==1,(name,file,s.count(old));p.write_text(s.replace(old,new))
 (d/'src/lib.rs').write_text('pub use baseline::{wire,visibility,rules,world};\npub mod broadcast { pub use baseline::broadcast::{pose,export,publisher};pub mod events; }\n')
 (d/'Cargo.toml').write_text(f'''[package]\nname="events-mutant"\nversion="0.1.0"\nedition="2024"\n[workspace]\n[lib]\nname="allegiance_server"\n[dependencies]\nbaseline={{package="allegiance-server",path={json.dumps(str(CRATE))}}}\nserde_json="=1.0.157"\n[[example]]\nname="events_oracle"\npath={json.dumps(str(HERE/'main.rs'))}\n''')
 run('cargo','build','--offline','--release','--manifest-path',d/'Cargo.toml','--target-dir',SCRATCH/'mutants/target','--example','events_oracle')
 return SCRATCH/'mutants/target/release/examples/events_oracle'

def check():
 controls=[('culled-shot-still-sent',[('mod.rs','peer.ship != source\n','false && peer.ship != source\n')],'fire-2-batch1-cull1-pool1'),
 ('post-combat-mining-pre-combat',[('schedule.rs','Step::Exports,\n            Step::Statuses,','Step::Mining,\n            Step::Exports,\n            Step::Statuses,'),('schedule.rs','Step::Missiles,\n            Step::Mining,','Step::Missiles,')],'schedule-order1-stage2-pose1-gate1-pool1-parallel1')]
 for name,patches,tape in controls:
  binary=mutant(name,patches);expected=gzip.decompress((HERE/'goldens'/(tape+'.trace.gz')).read_bytes());actual=run(binary,HERE/'scripts'/(tape+'.json'));diff=difference(expected,actual);assert diff,name+' survived'
  (SCRATCH/(name+'.json')).write_text(json.dumps(diff,indent=2)+'\n')
  print(name+': caught '+json.dumps({k:v for k,v in diff.items()if k not in ['expected','actual']}),flush=True)
