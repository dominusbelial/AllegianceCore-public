#!/usr/bin/env python3
"""Strict production C#/Rust flight differential and pristine observation check.
Only H56-owned files enter the owned-source manifest; other lanes are read-only.
"""
import argparse,fcntl,gzip,hashlib,json,os,subprocess,sys
from pathlib import Path
import corpus
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent;CRATE=ROOT/'src/Allegiance.Server.Rust'
SCRATCH=ROOT/'.scratch/rs-h56';FIXTURES=HERE/'fixtures'
CS=HERE/'bin/Release/net10.0/rs-oracle-runner.dll';BASE=HERE/'baseline/bin/Release/net10.0/rs-oracle-runner.dll';RS=CRATE/'target/release/examples/flight_oracle'
def clock():return subprocess.check_output(['date','-u','+%FT%TZ'],text=True).strip()
def sha(b):return hashlib.sha256(b).hexdigest()
def env():
 e=os.environ.copy();e.update(TMPDIR='/tmp',CARGO_HOME='/tmp/rs-h41-cargo',DOTNET_TieredCompilation='0',NuGetAudit='false');e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];return e
def run(*cmd):
 p=subprocess.run(list(map(str,cmd)),cwd=ROOT,env=env(),capture_output=True)
 if p.returncode:sys.stderr.write((p.stdout+p.stderr).decode(errors='replace'));raise RuntimeError(f'{cmd[0]} exited {p.returncode}')
 return p.stdout
NAMES={
 'receipt':['tick','event','ship','outcome'],
 'authority':['tick','event','ship','cookie','native','has-time','client-time','last-pose','has-anchor','budget-at','credit','anchor.x','anchor.y','anchor.z','accepted','rejected','warp-state','next-warp'],
 'state':['tick','event','ship',*[f'position.{k}'for k in 'xyz'],*[f'velocity.{k}'for k in 'xyz'],*[f'orientation[{k}]'for k in range(9)],*[f'turn-rate[{k}]'for k in range(3)],'yaw','pitch','roll','throttle','energy','fuel','ammo','state','hull','parent','turret','station','sector','mission','wing'],
 'packet':['tick','event','peer','bytes'],
}
def difference(a,b):
 aa=a.decode().splitlines();bb=b.decode().splitlines()
 for index,(x,y)in enumerate(zip(aa,bb)):
  if x==y:continue
  xx=x.split('|');yy=y.split('|');col=next((j for j,(p,q)in enumerate(zip(xx,yy))if p!=q),min(len(xx),len(yy)))
  if xx[1]!=yy[1] and 'packet' in (xx[1],yy[1]):
   return dict(row=index,tick=xx[0],ship=xx[2],event='packet',field='packet.bytes',expected=x if xx[1]=='packet' else '<missing>',actual=y if yy[1]=='packet' else '<missing>')
  fields=NAMES.get(xx[1],[])
  return dict(row=index,tick=xx[0],ship=xx[2]if len(xx)>2 else None,event=xx[1],field=fields[col]if col<len(fields)else f'column[{col}]',expected=xx[col]if col<len(xx)else'<end>',actual=yy[col]if col<len(yy)else'<end>')
 if len(aa)!=len(bb):return dict(field='row-count',expected=len(aa),actual=len(bb))
 return None
def canonical(data):
 # Diagnostic callbacks are observations, not sends. Compare receipt order
 # separately from packet order; state snapshots follow both in each tick.
 keep={'receipt','packet','rng','state','authority','orders','part','cargo','draw','single','trap','input','route','offer','npc','owner','relay','routing-result','treasure','pod-expire'}
 ticks={}
 for line in data.splitlines():
  cols=line.split(b'|');kind=cols[1].decode()
  if kind not in keep:continue
  group=ticks.setdefault(cols[0],([],[]));group[0 if kind=='receipt'else 1].append(line)
 return b'\n'.join(line for receipts,other in ticks.values()for line in receipts+other)+b'\n'
def prune(data):return b'\n'.join(line for line in data.splitlines()if b'|receipt|'not in line and b'|owner|'not in line)+b'\n'
def owned():
 paths=[p for p in HERE.rglob('*')if p.is_file()and not {'bin','obj','__pycache__','fixtures'}&set(p.relative_to(HERE).parts)]
 paths+=[CRATE/'src/session/flight.rs']+list((CRATE/'src/session/flight').glob('*.rs'))+[ROOT/'tests/Allegiance.Server.Rust.Tests/flight.rs']
 return {str(p.relative_to(ROOT)):sha(p.read_bytes())for p in sorted(paths)}
def main():
 p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--debug',action='store_true');p.add_argument('--suite');p.add_argument('--negative-controls',action='store_true');args=p.parse_args()
 SCRATCH.mkdir(exist_ok=True,parents=True);FIXTURES.mkdir(exist_ok=True)
 receipt=dict(startedUtc=clock(),suites=[]);errors=[]
 with open('/tmp/allegiance-test-tiers.lock','a')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  if not args.no_build:
   for project in [HERE/'rs-flight-oracle.csproj',HERE/'baseline/baseline.csproj']:run('dotnet','build',project,'-c','Release','-p:NuGetAudit=false','-v:q')
   run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','flight_oracle')
  binary=CRATE/'target/debug/examples/flight_oracle'if args.debug else RS
  for name,script in corpus.suites():
   if args.suite and args.suite!=name:continue
   start=clock();path=SCRATCH/'scripts'/(name+'.json');path.parent.mkdir(exist_ok=True)
   source=(json.dumps(script,separators=(',',':'))+'\n').encode();path.write_bytes(source)
   recorded=canonical(run('dotnet',CS,path))
   if any(x.get('mode')=='echo' for step in script['steps']for x in step.get('flight',[step])):
    by_tick={}
    for line in recorded.decode().splitlines():
     cols=line.split('|')
     if cols[1]=='input':by_tick.setdefault(int(cols[0]),[]).append((int(cols[2]),cols[3]))
    for tick,step in enumerate(script['steps']):
     commands=step.get('flight',[step]);inputs=iter(by_tick.get(tick,[]))
     for command in commands:
      if command.get('mode')not in ['echo','wire']:continue
      peer,raw=next(inputs);assert peer==command['peer']
      command['mode']='wire';command['hex']=raw
    source=(json.dumps(script,separators=(',',':'))+'\n').encode();path.write_bytes(source)
   cs=canonical(run('dotnet',CS,path));assert cs==recorded,'recorded literal replay drift'
   rs=canonical(run(binary,path))
   diff=difference(cs,rs)
   if diff:
    (SCRATCH/(name+'.cs.trace')).write_bytes(cs);(SCRATCH/(name+'.rs.trace')).write_bytes(rs);print(name+': '+json.dumps(diff),flush=True);errors.append(name);continue
   if BASE.exists():
    baseline=canonical(run('dotnet',BASE,path))
    if prune(cs)!=prune(baseline):raise AssertionError('pristine drift: '+json.dumps(difference(prune(cs),prune(baseline))))
   if name=='production-routes':
    import production_cases
    receipt['productionCases']=production_cases.validate(script,cs)
   tracefile=FIXTURES/(name+'.trace.gz');scriptfile=FIXTURES/(name+'.script.json.gz')
   if args.write:
    tracefile.write_bytes(gzip.compress(cs,mtime=0));scriptfile.write_bytes(gzip.compress(source,mtime=0))
    plain=FIXTURES/(name+'.script.json');digest=FIXTURES/(name+'.sha256')
    if plain.exists():plain.write_bytes(source)
    if digest.exists():digest.write_text(sha(cs)+'\n')
   plain=FIXTURES/(name+'.script.json');digest=FIXTURES/(name+'.sha256')
   if plain.exists():assert plain.read_bytes()==source,name+' plain tape drift'
   if digest.exists():assert digest.read_text().strip()==sha(cs),name+' plain digest drift'
   if not args.debug:
    assert tracefile.exists()and gzip.decompress(tracefile.read_bytes())==cs,name+' golden drift'
    assert scriptfile.exists()and gzip.decompress(scriptfile.read_bytes())==source,name+' tape drift'
   row=dict(name=name,start=start,end=clock(),steps=len(script['steps']),rows=len(cs.splitlines()),packets=cs.count(b'|packet|'),sha256=sha(cs));receipt['suites'].append(row);print(json.dumps(row),flush=True)
  if errors:raise SystemExit('flight differential failed: '+', '.join(errors))
  if args.negative_controls:
   import mutants
   receipt['negativeControls']=mutants.check(run)
  if not args.suite and not args.debug:
   manifest=dict(schema='rs-h56-flight/1',ownedSources=owned(),goldens={p.name:sha(p.read_bytes())for p in sorted(FIXTURES.iterdir())if p.name!='manifest.json'})
   if args.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
   assert manifest==json.loads((FIXTURES/'manifest.json').read_text()),'owned source manifest drift'
 receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n');print('flight oracle clean',flush=True)
if __name__=='__main__':main()
