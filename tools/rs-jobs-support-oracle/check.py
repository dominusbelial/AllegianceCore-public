#!/usr/bin/env python3
"""RS-H46B strict raw-bit differential: the pristine C# driver (pristine
production sources via ProjectReference — nothing is instrumented, so the
runner IS its own pristine control) against the Rust jobs_support driver.
Goldens follow the RS-H45 check.py --write / strict pattern."""
import argparse,fcntl,gzip,hashlib,json,os,subprocess,sys
from collections import Counter
from pathlib import Path
import corpus
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h46b';CRATE=ROOT/'src/Allegiance.Server.Rust'
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/jobs-support'
CS=HERE/'bin/Release/net10.0/rs-h46b-support-runner.dll';RS=CRATE/'target/release/examples/jobs_support_oracle'
def clock():return subprocess.check_output(['date','-u','+%Y-%m-%dT%H:%M:%SZ'],text=True).strip()
def sha(b):return hashlib.sha256(b).hexdigest()
def env():
 e=os.environ.copy();e.update(TMPDIR='/tmp',CARGO_HOME='/tmp/rs-h41-cargo',DOTNET_TieredCompilation='0',NuGetAudit='false');e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];e['NUGET_PACKAGES']=str(SCRATCH/'nuget');e['NUGET_FALLBACK_PACKAGES']=str(Path.home()/'.nuget/packages');return e
def run(*cmd):
 r=subprocess.run(list(map(str,cmd)),cwd=ROOT,env=env(),capture_output=True)
 if r.returncode:sys.stderr.write((r.stdout+r.stderr).decode(errors='replace'));raise RuntimeError('command failed: '+str(cmd[0]))
 return r.stdout
def support_fields(cells):
 names=['tick','event','ship','attack','attack_static','command','accepted','acceptedSlot.id','acceptedSlot.type','acceptedSlot.target','planSlot.id','planSlot.type','planSlot.target']
 for prefix in ('goto','interrupted'):
  at=len(names);names += [prefix+'.kind',prefix+'.cluster']
  names += [prefix+'.position'] if cells[at+2]=='none' else [prefix+'.x',prefix+'.y',prefix+'.z']
 return names+['repair','repair_station','pickup','defend','ammo_carrier','getting_ammo','check_cooldown','behaviour','time_ran_away','fraction_last_order','running_away','target_first_not_seen','controls.yaw','controls.pitch','controls.roll','controls.throttle','stateM']
def difference(a,b):
 aa,bb=a.decode().splitlines(),b.decode().splitlines()
 for i,(x,y) in enumerate(zip(aa,bb)):
  if x==y:continue
  xx,yy=x.split('|'),y.split('|');j=next((j for j,(p,q) in enumerate(zip(xx,yy))if p!=q),min(len(xx),len(yy)))
  names={'support':['tick','event','ship','attack','attack_static','command','accepted','acceptedSlot.id','acceptedSlot.type','acceptedSlot.target','planSlot.id','planSlot.type','planSlot.target','goto.kind','goto.cluster','goto.x','goto.y','goto.z','interrupted.kind','interrupted.cluster','interrupted.x','interrupted.y','interrupted.z','repair','repair_station','pickup','defend','ammo_carrier','getting_ammo','check_cooldown','behaviour','time_ran_away','fraction_last_order','running_away','target_first_not_seen','controls.yaw','controls.pitch','controls.roll','controls.throttle','stateM'],'chat':['tick','event','ship','side','sound','text'],'credit':['tick','event','target','restored','total'],'cue':['tick','event','sound','stem'],'canland':['tick','event','result'],'rng':['tick','event','draws']}
  fields=support_fields(xx) if xx[1]=='support' else ['tick','event','ship','planStation','mine','mining','is_mining','departing','build','layer','lay','repair_ship','runaway_interval','has_previous','previous.station','previous.command','previous.mine','previous.build','previous.layer','previous.goto','previous.lay','previous.attack','previous.defend','previous.pickup','acceptedStation','acceptedCid','missile_lock'] if xx[1]=='jobs' else names.get(xx[1],[])
  return dict(row=i,tick=xx[0],event=xx[1],ship=xx[2] if len(xx)>2 else None,field=['tick','event'][j] if j<2 else fields[j] if j<len(fields) else f'column[{j}]',expected=xx[j] if j<len(xx) else '<end>',actual=yy[j] if j<len(yy) else '<end>',expectedRow=x,actualRow=y)
 return dict(field='row-count',expected=len(aa),actual=len(bb))
def compare(script,path,binary=RS):
 path.write_text(json.dumps(script,separators=(',',':'))+'\n');cs=run('dotnet',CS,path);rs=run(binary,path)
 if cs!=rs:
  (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
  raise AssertionError(json.dumps(difference(cs,rs)))
 return cs
def owned():
 paths=[p for p in HERE.rglob('*')if p.is_file()and not {'bin','obj','__pycache__','fixtures'}&set(p.relative_to(HERE).parts)]
 paths+=[CRATE/'src/sim/jobs_support.rs']+list((CRATE/'src/sim/jobs_support').glob('*.rs'))+[ROOT/'tests/Allegiance.Server.Rust.Tests/jobs_support.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/process_defend_retreat.rs']
 return {str(p.relative_to(ROOT)):sha(p.read_bytes())for p in sorted(paths)}
def main():
 p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--suite');a=p.parse_args()
 SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True)
 receipt=dict(startedUtc=clock(),suites=[]);initial_sources=None
 print(clock()+' jobs-support oracle: waiting for managed lock',flush=True)
 with open('/tmp/allegiance-test-tiers.lock','a')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  initial_sources=owned()
  if not a.no_build:
   run('dotnet','build',HERE/'rs-jobs-support-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
   run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','jobs_support_oracle')
  assert owned()==initial_sources,'owned sources changed during build'
  for name,script in corpus.suites():
   if a.suite and name!=a.suite:continue
   start=clock();data=compare(script,SCRATCH/(name+'.json'));golden=FIXTURES/(name+'.trace.gz')
   script_bytes=(json.dumps(script,separators=(',',':'))+'\n').encode()
   if a.write:golden.write_bytes(gzip.compress(data,mtime=0))
   assert golden.exists()and gzip.decompress(golden.read_bytes())==data,name+' golden drift'
   script_file=FIXTURES/(name+'.script.json.gz')
   if a.write:script_file.write_bytes(gzip.compress(script_bytes,mtime=0))
   assert script_file.exists()and gzip.decompress(script_file.read_bytes())==script_bytes,name+' input drift'
   if script.get('defendRetreat'):
    import defend_retreat
    defend_retreat.qualify(name,data)
   # The support slice draws no randomness: no single/draw row may appear.
   assert b'|single|' not in data and b'|draw|' not in data,name+' unexpected draw'
   if name=='live-chain':
    # The RS-H36..H45 live cadence: one rng row per step, the periodic
    # interruption chat, the repair credits and the resupply chat all present.
    # Every step dumps rng + 8 watched ships; the chat/credit rows add on top.
    assert len(data.splitlines())==9*len(script['steps'])+24,name+' dump rows'
    assert data.count(b'|credit|')==11 and data.count(b'|chat|')==13,name+' live events'
    assert b'Out of ammo' in data and b'Attacking 951' in data,name+' live chat'
   row=dict(name=name,startedUtc=start,endedUtc=clock(),steps=len(script['steps']),rows=len(data.splitlines()),sha256=sha(data),events=dict(Counter(x.split(b'|')[1].decode()for x in data.splitlines())))
   receipt['suites'].append(row);print(json.dumps(row),flush=True)
  assert receipt['suites'],'no matching suite'
  if a.negative_controls:
   import mutants
   receipt['negativeControls']=mutants.check(compare,run)
  assert owned()==initial_sources,'owned sources changed during proof'
  if not a.suite:
   manifest=dict(schema='rs-h46b-support/1',ownedSources=owned(),goldens={p.name:sha(p.read_bytes())for p in sorted(FIXTURES.iterdir())if p.name!='manifest.json'})
   if a.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
   assert manifest==json.loads((FIXTURES/'manifest.json').read_text()),'owned manifest drift'
 receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n');print('jobs-support oracle: all support-job events and raw bits equal; zero draws',flush=True)
if __name__=='__main__':main()
