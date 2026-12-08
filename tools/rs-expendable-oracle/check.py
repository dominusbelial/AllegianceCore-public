#!/usr/bin/env python3
"""Strict event/raw-bit C# differential with independent pristine Core control."""
import argparse,fcntl,gzip,hashlib,json,os,subprocess,sys
from collections import Counter
from pathlib import Path
import corpus
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h42';CRATE=ROOT/'src/Allegiance.Server.Rust'
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/expendable'
CS=HERE/'bin/Release/net10.0/rs-oracle-runner.dll';BASE=HERE/'baseline/bin/Release/net10.0/rs-oracle-runner.dll';RS=CRATE/'target/release/examples/expendable_oracle'
def clock():return subprocess.check_output(['date','-u','+%Y-%m-%dT%H:%M:%SZ'],text=True).strip()
def sha(b):return hashlib.sha256(b).hexdigest()
def env():
 e=os.environ.copy();e.update(TMPDIR='/tmp',CARGO_HOME='/tmp/rs-h41-cargo',DOTNET_TieredCompilation='0',NuGetAudit='false');e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];return e
def run(*cmd):
 r=subprocess.run(list(map(str,cmd)),cwd=ROOT,env=env(),capture_output=True)
 if r.returncode:sys.stderr.write((r.stdout+r.stderr).decode(errors='replace'));raise RuntimeError('command failed: '+str(cmd[0]))
 return r.stdout
def difference(a,b):
 aa,bb=a.decode().splitlines(),b.decode().splitlines()
 for i,(x,y) in enumerate(zip(aa,bb)):
  if x==y:continue
  xx,yy=x.split('|'),y.split('|');j=next((j for j,(p,q) in enumerate(zip(xx,yy)) if p!=q),min(len(xx),len(yy)))
  names={'draw':['tick','event','draw-count','value'],'spoof':['tick','event','missile','chaff'],'lock':['tick','event','ship','fraction'],'missile':['tick','event','id','live','position.x','position.y','position.z','velocity.x','velocity.y','velocity.z',*[f'orientation[{i}]' for i in range(9)],'last-update','expires','impact-estimate','fraction','target','reason'],'receive':['tick','event','id','result']}
  return dict(row=i,tick=xx[0],event=xx[1],field=['tick','event'][j] if j<2 else names.get(xx[1],[])[j] if j<len(names.get(xx[1],[])) else 'column['+str(j)+']',expected=xx[j] if j<len(xx) else '<end>',actual=yy[j] if j<len(yy) else '<end>')
 return dict(field='row-count',expected=len(aa),actual=len(bb))
def pristine(data):return b'\n'.join(x for x in data.splitlines() if x.split(b'|')[1]!=b'blast')+b'\n'
def compare(script,path,binary=RS):
 path.write_text(json.dumps(script,separators=(',',':'))+'\n');cs=run('dotnet',CS,path);baseline=run('dotnet',BASE,path);rs=run(binary,path)
 assert pristine(cs)==baseline,'pristine Core differs: '+json.dumps(difference(pristine(cs),baseline))
 if cs!=rs:
  (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs);raise AssertionError(json.dumps(difference(cs,rs)))
 return cs

def owned():
 paths=[p for p in HERE.rglob('*') if p.is_file() and not {'bin','obj','__pycache__'}&set(p.relative_to(HERE).parts)]
 paths += [ROOT/'src/Allegiance.Server.Rust/src/sim/expendable.rs']+list((ROOT/'src/Allegiance.Server.Rust/src/sim/expendable').glob('*.rs'))+list((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('expendable*.rs'))
 return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths)}
def main():
 p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--core',type=Path);a=p.parse_args()
 SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True);receipt=dict(startedUtc=clock(),suites=[],observedCsharpSources={p:sha((ROOT/p).read_bytes()) for p in ['src/Allegiance.Core/Sim/Missile.cs','src/Allegiance.Core/Sim/MissileIntercept.cs','src/Allegiance.Core/Sim/Mine.cs','src/Allegiance.Core/Sim/Chaff.cs','src/Allegiance.Core/Sim/Probe.cs','src/Allegiance.Core/Sim/Ship.cs','src/Allegiance.Core/Sim/VisibilityMath.cs','src/Allegiance.Core/Model/Sector.cs','src/Allegiance.Server/Server.ProbeNotifications.cs']})
 with open('/tmp/allegiance-test-tiers.lock','a') as lock:
  print('expendable oracle: waiting for managed test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
  if not a.no_build:
   for project in [HERE/'rs-expendable-oracle.csproj',HERE/'baseline/baseline.csproj']:run('dotnet','build',project,'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
   run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','expendable_oracle')
  receipt['binaries']={k:sha(p.read_bytes()) for k,p in [('rust',RS),('instrumented',CS),('pristine',BASE)]}
  for name,script in corpus.suites():
   start=clock();data=compare(script,SCRATCH/(name+'.json'));golden=FIXTURES/(name+'.trace.gz')
   if a.write:
    golden.write_bytes(gzip.compress(data,mtime=0));(FIXTURES/(name+'.script.json.gz')).write_bytes(gzip.compress((json.dumps(script,separators=(',',':'))+'\n').encode(),mtime=0))
   assert golden.exists() and gzip.decompress(golden.read_bytes())==data,name+' golden drift'
   row=dict(name=name,startedUtc=start,endedUtc=clock(),steps=len(script['steps']),rows=len(data.splitlines()),sha256=sha(data),events=dict(Counter(x.split(b'|')[1].decode() for x in data.splitlines())))
   if name=='live':assert row['steps']==1200 and all(row['events'].get(event,0)>0 for event in ['shot','spoof','scan','notify','mine-hit','missile-destroy','bodycontact','draw']),'live proof must exercise every leg'
   if name=='scanner-los':assert [x.split(b'|')[-1] for x in data.splitlines() if x.split(b'|')[1]==b'scan']==[b'0',b'1'],'LOS fixture must block then reveal'
   if name=='probe-fallback-credit':assert any(x.split(b'|')[1:4]==[b'killed',b'901',b'1000'] for x in data.splitlines()),'departed launcher must fall back to the probe'
   if name=='missile-top-dealer-credit':assert any(x.split(b'|')[1:4]==[b'killed',b'901',b'902'] for x in data.splitlines()),'top dealer must override the missile launcher'
   if name.endswith('credit'):assert row['events'].get('killed',0)>0,'credit fixture must kill a ship'
   if name=='probe-fire':assert row['events'].get('shot',0)>0 and row['events'].get('draw',0)>2,'probe fire fixture must actually fire'
   receipt['suites'].append(row);print(json.dumps(row),flush=True)
  if a.core:
   import private
   receipt['private']=private.check(a.core,compare,run)
  if a.negative_controls:
   import mutants
   receipt['negativeControls']=mutants.check(compare,run)
  manifest=dict(schema='rs-h42-expendables/1',ownedSources=owned(),goldens={p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'})
  if a.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
  assert manifest==json.loads((FIXTURES/'manifest.json').read_text()),'owned manifest drift'
 receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n');print('expendable oracle: all ordered events and raw bits equal; pristine Core control equal',flush=True)
if __name__=='__main__':main()
