#!/usr/bin/env python3
"""Original C# / pristine C# / Rust raw-bit job differential. No shared pins."""
import argparse,fcntl,gzip,hashlib,json,os,subprocess,sys
from collections import Counter
from pathlib import Path
import corpus
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h46a';CRATE=ROOT/'src/Allegiance.Server.Rust';FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/jobs-econ';OUT=ROOT/'docs/reports/RS_H46A_assets'
CS=HERE/'bin/Release/net10.0/rs-oracle-runner.dll';BASE=HERE/'baseline/bin/Release/net10.0/rs-oracle-runner.dll';RS=CRATE/'target/release/examples/jobs_econ_oracle'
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
 names={'job':['tick','event','ship','ore','miningTarget','miningAsteroid','isMining','builderTarget','layerTarget','plan','planCommand','accepted','acceptedCommand','isBuilding','isDrilling','station','dead','member','rate','capacity','value','yaw','pitch','roll','throttle','ammo','fuel','parts','draws'], 'effect':['tick','event','ship','rock','ordinal','start','completion','position.x','position.y','position.z','radius','alpha','inner','outer','completed','terminated'], 'rock':['tick','event','rock','ore','building','replacement','member']}
 for i,(x,y)in enumerate(zip(aa,bb)):
  if x==y:continue
  xx,yy=x.split('|'),y.split('|');j=next((j for j,(p,q)in enumerate(zip(xx,yy))if p!=q),min(len(xx),len(yy)));fields=names.get(xx[1],[])
  return dict(row=i,tick=xx[0],event=xx[1],ship=xx[2]if len(xx)>2 else None,field=['tick','event'][j]if j<2 else fields[j]if j<len(fields)else f'column[{j}]',expected=xx[j]if j<len(xx)else'<end>',actual=yy[j]if j<len(yy)else'<end>',expectedRow=x,actualRow=y)
 return dict(field='row-count',expected=len(aa),actual=len(bb))
def golden_bytes(name,data):
 if name!='live':return data
 # Exact full transcripts are compared above. Retain the new job rows and a
 # full ordered transcript digest per tick instead of duplicating H35-H45's
 # large public trace. The complete actual transcript remains in scratch.
 (SCRATCH/'live.full.trace').write_bytes(data)
 kinds={b'job',b'lay-goal',b'rock',b'effect',b'treasury',b'replacement',b'build-start',b'build-stop',b'built',b'ore-report',b'payday',b'sale'}
 out=[];tick=None;digest=None
 for line in data.splitlines():
  cells=line.split(b'|',2)
  if cells[0]!=tick:
   if digest is not None:out.append(tick+b'|full-transcript-sha256|'+digest.hexdigest().encode())
   tick=cells[0];digest=hashlib.sha256()
  digest.update(line+b'\n')
  if cells[1]in kinds:out.append(line)
 if digest is not None:out.append(tick+b'|full-transcript-sha256|'+digest.hexdigest().encode())
 return b'\n'.join(out)+b'\n'
def pristine(data):
 data=b'\n'.join(x for x in data.splitlines()if not (b'|ripcord-abort|'in x and x.endswith(b'|Energy')))+b'\n'
 return b'\n'.join(x for x in data.splitlines()if x.split(b'|')[1]not in [b'membership',b'passenger',b'gunner',b'deny',b'blast',b'deny-transit',b'exit-placement',b'sector-enter',b'sector-leave',b'ripcord-start',b'ripcord-cancel',b'ripcord-teleport'])+b'\n'
def compare(script,path,binary=RS):
 path.write_text(json.dumps(script,separators=(',',':'))+'\n');cs=run('dotnet',CS,path);baseline=run('dotnet',BASE,path);rs=run(binary,path)
 if (pristine(cs) if script.get("chain") else cs)!=(pristine(baseline)if script.get("chain")else baseline):
  (SCRATCH/'instrumented.trace').write_bytes(cs);(SCRATCH/'baseline.trace').write_bytes(baseline);raise AssertionError('pristine: '+json.dumps(difference(cs,baseline)))
 if cs!=rs:
  (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs);raise AssertionError(json.dumps(difference(cs,rs)))
 return cs
def owned():
 paths=[p for p in HERE.rglob('*')if p.is_file()and not {'bin','obj','__pycache__'}&set(p.relative_to(HERE).parts)]
 paths+=[CRATE/'src/sim/jobs_econ.rs']+list((CRATE/'src/sim/jobs_econ').glob('*.rs'))+list((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('jobs_econ*.rs'))
 return {str(p.relative_to(ROOT)):sha(p.read_bytes())for p in sorted(paths)}
def main():
 p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--core',type=Path);p.add_argument('--suite');a=p.parse_args()
 SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True);OUT.mkdir(exist_ok=True);receipt=dict(startedUtc=clock(),suites=[])
 sources=['src/Allegiance.Core/Sim/'+s for s in ['Ship.cs','Ship.TickOrder.cs','Ship.NpcUpdates.cs','BuildingEffect.cs','ConstructionPhase.cs','Asteroid.cs']]+['src/Allegiance.Core/Model/Sector.cs','src/Allegiance.Server/ServerHost.cs','src/Allegiance.Server/Server.ShipCommands.cs']
 receipt['observedSources']={p:sha((ROOT/p).read_bytes())for p in sources}
 print(clock()+' jobs oracle: waiting for managed lock',flush=True)
 with open('/tmp/allegiance-test-tiers.lock','a')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  frozen_sources=owned()
  if not a.no_build:
   for project in [HERE/'rs-jobs-econ-oracle.csproj',HERE/'baseline/baseline.csproj']:run('dotnet','build',project,'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
   run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','jobs_econ_oracle')
  receipt['binaries']={k:sha(p.read_bytes())for k,p in [('rust',RS),('instrumented',CS),('pristine',BASE)]}
  for name,script in corpus.suites():
   if a.suite and name!=a.suite:continue
   start=clock();data=compare(script,SCRATCH/(name+'.json'));golden=FIXTURES/(name+'.trace.gz');script_bytes=(json.dumps(script,separators=(',',':'))+'\n').encode();script_file=FIXTURES/(name+'.script.json.gz')
   archived=golden_bytes(name,data)
   if a.write:golden.write_bytes(gzip.compress(archived,mtime=0));script_file.write_bytes(gzip.compress(script_bytes,mtime=0))
   assert golden.exists()and gzip.decompress(golden.read_bytes())==archived,name+' golden drift'
   assert script_file.exists()and gzip.decompress(script_file.read_bytes())==script_bytes,name+' input drift'
   row=dict(name=name,startedUtc=start,endedUtc=clock(),steps=len(script['steps']),rows=len(data.splitlines()),sha256=sha(data),events=dict(Counter(x.split(b'|')[1].decode()for x in data.splitlines())))
   if name=='build-interrupted-restarted':
    assert row['events'].get('build-start')==2 and row['events'].get('build-stop')==1 and row['events'].get('built')==1,'restart scenario did not complete'
   if name=='live':
    assert len(script['steps'])==1200
    original=corpus.orders.live()
    assert [{k:v for k,v in c.items()if k not in ['econBefore','econAfter']}for c in script['steps']]==original['steps'],'original combat input changed'
    assert row['events'].get('build-start')==2 and row['events'].get('build-stop')==1 and row['events'].get('built')==1
    assert row['events'].get('payday',0)>0
    row['originalCombatInputsSha256']=sha(json.dumps(original['steps'],sort_keys=True,separators=(',',':')).encode())
    row['finalTreasuries']=[line.decode()for line in data.splitlines()if line.startswith(b'1199|treasury|')]
    assert any(int(line.rsplit('|',1)[1])>0 for line in row['finalTreasuries'])
   receipt['suites'].append(row);print(json.dumps(row),flush=True)
  assert receipt['suites'],'no matching suite'
  if a.core:
   import private
   receipt['private']=private.check(a.core,compare,run)
  if a.negative_controls:
   import mutants
   receipt['negativeControls']=mutants.check(compare,run)
  assert owned()==frozen_sources,'owned sources changed during proof'
  if not a.suite:
   manifest=dict(schema='rs-h46a-jobs-econ/1',ownedSources=owned(),goldens={p.name:sha(p.read_bytes())for p in sorted(FIXTURES.iterdir())if p.name!='manifest.json'})
   if a.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
   assert manifest==json.loads((FIXTURES/'manifest.json').read_text()),'owned manifest drift'
 receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n');(OUT/'proof-write.json'if a.write else SCRATCH/'proof.json').write_text(json.dumps(receipt,indent=2)+'\n');print('jobs oracle: ordered events and raw bits equal; pristine Core equal',flush=True)
if __name__=='__main__':main()
