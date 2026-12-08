#!/usr/bin/env python3
"""Strict raw-state/event differential plus independent pristine C# control."""
import argparse,fcntl,gzip,hashlib,json,os,subprocess,sys
from collections import Counter
from pathlib import Path
import corpus
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h43';CRATE=ROOT/'src/Allegiance.Server.Rust';FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/dock'
CS=HERE/'bin/Release/net10.0/rs-oracle-runner.dll';BASE=HERE/'baseline/bin/Release/net10.0/rs-oracle-runner.dll';RS=CRATE/'target/release/examples/dock_oracle'
def clock():return subprocess.check_output(['date','-u','+%Y-%m-%dT%H:%M:%SZ'],text=True).strip()
def sha(b):return hashlib.sha256(b).hexdigest()
def env():
 e=os.environ.copy();e.update(TMPDIR='/tmp',CARGO_HOME='/tmp/rs-h41-cargo',DOTNET_TieredCompilation='0',NuGetAudit='false');e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];e['NUGET_PACKAGES']=str(SCRATCH/'nuget');e['NUGET_FALLBACK_PACKAGES']=str(Path.home()/'.nuget/packages');return e
def run(*cmd):
 r=subprocess.run(list(map(str,cmd)),cwd=ROOT,env=env(),capture_output=True)
 if r.returncode:sys.stderr.write((r.stdout+r.stderr).decode(errors='replace'));raise RuntimeError('command failed: '+str(cmd[0]))
 return r.stdout
def difference(a,b):
 aa,bb=a.decode().splitlines(),b.decode().splitlines()
 for i,(x,y) in enumerate(zip(aa,bb)):
  if x==y:continue
  xx,yy=x.split('|'),y.split('|');j=next((j for j,(p,q)in enumerate(zip(xx,yy))if p!=q),min(len(xx),len(yy)))
  names={'ship':['tick','event','id','mission','sector','side','station','parent','turret','hull',*[f'position.{k}'for k in 'xyz'],*[f'velocity.{k}'for k in 'xyz'],*[f'orientation[{k}]'for k in range(9)],*[f'turn-rate[{k}]'for k in range(3)],'yaw','pitch','roll','throttle','fraction','shield','energy','ammo','fuel','state','last-dock','last-launch','last-warp','deadline','last-update','launch-slot'],'deny':['tick','event','id','target','reason'],'rescue-attempt':['tick','event','pod','rescuer'],'passenger':['tick','event','parent','child','added'],'membership':['tick','event','id','station'],'part':['tick','event','id','part','mount','amount','mounted','loaded'],'mounted-state':['tick','event','id','part','mount','amount','mounted','loaded'],'runtime':['tick','event','id','cloaking','cloak-active','cloak-level','afterburner-active','afterburner-power','reload-ammo','reload-fuel'],'result':['tick','event','command','accepted']}
  fields=names.get(xx[1],[])
  return dict(row=i,tick=xx[0],event=xx[1],field=['tick','event'][j]if j<2 else fields[j]if j<len(fields)else f'column[{j}]',expected=xx[j]if j<len(xx)else'<end>',actual=yy[j]if j<len(yy)else'<end>',expectedRow=x,actualRow=y)
 return dict(field='row-count',expected=len(aa),actual=len(bb))
def pristine(data):return b'\n'.join(x for x in data.splitlines()if x.split(b'|')[1]not in [b'membership',b'passenger',b'gunner',b'deny',b'blast'])+b'\n'
def compare(script,path,binary=RS):
 path.write_text(json.dumps(script,separators=(',',':'))+'\n');cs=run('dotnet',CS,path);baseline=run('dotnet',BASE,path);rs=run(binary,path)
 if pristine(cs)!=pristine(baseline):
  (SCRATCH/'instrumented.trace').write_bytes(cs);(SCRATCH/'baseline.trace').write_bytes(baseline);raise AssertionError('pristine: '+json.dumps(difference(pristine(cs),pristine(baseline))))
 if cs!=rs:
  (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs);raise AssertionError(json.dumps(difference(cs,rs)))
 return cs
def owned():
 paths=[p for p in HERE.rglob('*')if p.is_file()and not {'bin','obj','__pycache__'}&set(p.relative_to(HERE).parts)]
 paths+=[CRATE/'src/sim/dock.rs']+list((CRATE/'src/sim/dock').glob('*.rs'))+list((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('dock*.rs'))
 return {str(p.relative_to(ROOT)):sha(p.read_bytes())for p in sorted(paths)}
def main():
 p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--core',type=Path);p.add_argument('--suite');a=p.parse_args()
 SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True);receipt=dict(startedUtc=clock(),suites=[]);initial_sources=owned()
 sources=['src/Allegiance.Core/Sim/Ship.cs','src/Allegiance.Core/Sim/Weapon.cs','src/Allegiance.Core/Sim/DockApproach.cs','src/Allegiance.Core/Sim/Station.cs','src/Allegiance.Core/Model/Sector.cs','src/Allegiance.Server/Server.Docking.cs','src/Allegiance.Server/Server.Combat.cs','src/Allegiance.Server/ServerHost.cs','tools/rs-expendable-oracle/World.cs','tools/rs-expendable-oracle/driver.rs','tools/rs-expendable-oracle/corpus.py','tools/rs-fire-oracle/corpus.py','tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json']
 receipt['observedCsharpSources']={p:sha((ROOT/p).read_bytes())for p in sources}
 print(clock()+' dock oracle: waiting for managed lock',flush=True)
 with open('/tmp/allegiance-test-tiers.lock','a')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  if not a.no_build:
   for project in [HERE/'rs-dock-oracle.csproj',HERE/'baseline/baseline.csproj']:run('dotnet','build',project,'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
   run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','dock_oracle')
  assert owned()==initial_sources,'owned sources changed during build'
  receipt['binaries']={k:sha(p.read_bytes())for k,p in [('rust',RS),('instrumented',CS),('pristine',BASE)]}
  for name,script in corpus.suites():
   if a.suite and name!=a.suite:continue
   start=clock();data=compare(script,SCRATCH/(name+'.json'));golden=FIXTURES/(name+'.trace.gz')
   if a.write:
    golden.write_bytes(gzip.compress(data,mtime=0));(FIXTURES/(name+'.script.json.gz')).write_bytes(gzip.compress((json.dumps(script,separators=(',',':'))+'\n').encode(),mtime=0))
   assert golden.exists()and gzip.decompress(golden.read_bytes())==data,name+' golden drift'
   row=dict(name=name,startedUtc=start,endedUtc=clock(),steps=len(script['steps']),rows=len(data.splitlines()),sha256=sha(data),events=dict(Counter(x.split(b'|')[1].decode()for x in data.splitlines())))
   if name=='live':
    assert row['steps']==1200 and {int(x.split(b'|')[0])for x in data.splitlines()if x.split(b'|')[1]==b'rng'}==set(range(1200))
    for event in ['dock','eject','rescue']:assert row['events'][event]==12,(event,row['events'].get(event))
    for event in ['shot','missile','mine','probe','part','membership','children','draw']:assert row['events'][event]>0,event
   receipt['suites'].append(row);print(json.dumps(row),flush=True)
  assert receipt['suites'],'no matching suite'
  if a.core:
   import private
   receipt['private']=private.check(a.core,compare,run)
  if a.negative_controls:
   import mutants
   receipt['negativeControls']=mutants.check(compare,run)
  assert owned()==initial_sources,'owned sources changed during proof'
  if not a.suite:
   manifest=dict(schema='rs-h43-dock/1',ownedSources=owned(),goldens={p.name:sha(p.read_bytes())for p in sorted(FIXTURES.iterdir())if p.name!='manifest.json'})
   if a.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
   assert manifest==json.loads((FIXTURES/'manifest.json').read_text()),'owned manifest drift'
 receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n');print('dock oracle: all ordered events and raw bits equal; pristine Core control equal',flush=True)
if __name__=='__main__':main()
