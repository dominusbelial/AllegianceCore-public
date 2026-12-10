#!/usr/bin/env python3
"""Two compiled production-source mutants, each requiring a named divergence."""
import re,shutil,subprocess
from pathlib import Path
from check import CRATE,HERE,ROOT,WORK,driver,difference,run,env

def check(mode='debug'):
 base=ROOT/'.scratch/rs-h66/mutants';home=base/'tree/src/Allegiance.Server.Rust';home.mkdir(parents=True,exist_ok=True)
 tools=home.parents[1]/'tools'
 if not tools.exists():tools.symlink_to(ROOT/'tools',target_is_directory=True)
 source=home/'src'
 if source.exists():shutil.rmtree(source)
 shutil.copytree(CRATE/'src',source)
 drivers=home/'driver';drivers.mkdir(exist_ok=True)
 for p in HERE.glob('*.rs'):shutil.copy2(p,drivers/p.name)
 original=(CRATE/'Cargo.toml').read_text();dependencies=original.split('[dependencies]',1)[1].split('[dev-dependencies]',1)[0]
 manifest='[package]\nname="allegiance-server"\nversion="0.1.0"\nedition="2024"\nrust-version="1.95"\nautotests=false\nautobins=false\n[workspace]\n[dependencies]'+dependencies+'\n[[example]]\nname="metrics_oracle"\npath="driver/main.rs"\n'
 (home/'Cargo.toml').write_text(manifest);shutil.copy2(CRATE/'Cargo.lock',home/'Cargo.lock')
 run('cargo','generate-lockfile','--manifest-path',home/'Cargo.toml','--offline')
 cases=[('csv-column-order','broadcast.rs','broadcast','profile.csv'),('suppressed-count-plus-one','console.rs','suppression','stdout.log')]
 for name,file,tape,artifact in cases:
  path=source/'service/metrics'/file;text=path.read_text()
  if name=='csv-column-order':
   assert ',heavy={},light={}' in text;mutated=text.replace(',heavy={},light={}',',light={},heavy={}',1)
  else:
   mutated,count=re.subn(r't\.suppressed(?=\s*\))','t.suppressed + 1',text);assert count==1
  path.write_text(mutated)
  # Debug source controls are sufficient; the ordinary strict run uses Release.
  run('cargo','build','--manifest-path',home/'Cargo.toml','--offline','--locked','--target-dir',base/'target','--example','metrics_oracle')
  out=driver([base/'target/debug/examples/metrics_oracle'],HERE/'scripts'/(tape+'.json'),home/name)
  expected=(HERE/'goldens'/tape/artifact).read_bytes();diff=difference(artifact,expected,out[artifact])
  path.write_text(text)
  if not diff:raise AssertionError(name+': control survived')
  if name=='csv-column-order':assert diff['field']=='column[6] heavy',diff
  else:assert diff['field']=='suppressed',diff
  print(f'caught {name}: {diff["file"]}:{diff["line"]} field={diff["field"]}',flush=True)
 print('PASS 2 compiled negative controls')
if __name__=='__main__':check()
