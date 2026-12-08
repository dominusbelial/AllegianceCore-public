#!/usr/bin/env python3
"""Strict raw-state/event differential plus independent pristine C# control."""
import argparse,fcntl,gzip,hashlib,json,os,subprocess,sys
from collections import Counter
from pathlib import Path
import corpus
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h45';CRATE=ROOT/'src/Allegiance.Server.Rust';FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/orders'
CS=HERE/'bin/Release/net10.0/rs-oracle-runner.dll';BASE=HERE/'baseline/bin/Release/net10.0/rs-oracle-runner.dll';RS=CRATE/'target/release/examples/orders_oracle'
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
  names={'ship':['tick','event','id','mission','sector','side','station','parent','turret','hull',*[f'position.{k}'for k in 'xyz'],*[f'velocity.{k}'for k in 'xyz'],*[f'orientation[{k}]'for k in range(9)],*[f'turn-rate[{k}]'for k in range(3)],'yaw','pitch','roll','throttle','fraction','shield','energy','ammo','fuel','state','last-dock','last-launch','last-warp','deadline','last-update','launch-slot'],'deny':['tick','event','id','target','reason'],'rescue-attempt':['tick','event','pod','rescuer'],'passenger':['tick','event','parent','child','added'],'membership':['tick','event','id','station'],'part':['tick','event','id','part','mount','amount','mounted','loaded'],'mounted-state':['tick','event','id','part','mount','amount','mounted','loaded'],'runtime':['tick','event','id','cloaking','cloak-active','cloak-level','afterburner-active','afterburner-power','reload-ammo','reload-fuel'],'transit':['tick','event','id','npc','warp-state','next-warp','arrival','intended','guard-blocks','anchor.kind','anchor.id','anchor.sector','countdown','flag'],'exit-placement':['tick','event','id','warp','error','roll-delta'],'deny-transit':['tick','event','id','reason'],'single':['tick','event','ordinal','f32-bits'],'draw':['tick','event','ordinal','f64-bits'],'result':['tick','event','command','accepted']}
  names.update(planner=['tick','event','ship','waypoints.mask','waypoints.warp','control.yaw','control.pitch','control.roll','control.throttle','buttons','done','wantBoost','step.mask','step.bay',*[f'step.goal.{k}'for k in 'xyz'],*[f'step.facing.{k}'for k in 'xyz'],'drawCount'],waypoints=['tick','event','ship','refresh','mask','warp'],legacy=['tick','event','ship','control.yaw','control.pitch','control.roll','control.throttle','dodge',*[f'dodge.goal.{k}'for k in 'xyz'],'drawCount'],path=['tick','event','ship','firstWarp'])
  names.update(slots=['tick','event','ship','queued.id','queued.type','queued.target','accepted.id','accepted.type','accepted.target','current.id','current.type','current.target','plan.id','plan.type','plan.target','missileLock','fractionLastOrder','timeRanAway','runningAway','gettingAmmo','checkCooldown','targetFirstNotSeen','drilling','queuedAt','queuedWire.type','queuedWire.id','acceptedWire.type','acceptedWire.id'],flight=['tick','event','ship','waypoints.mask','waypoints.warp','wantBoost','intendedWarp','control.yaw','control.pitch','control.roll','control.throttle','state','goto.kind','goto.cluster',*(['goto.position','attack','drawCount']if len(xx)>14 and xx[14]=='none'else[f'goto.position.{k}'for k in 'xyz']+['attack','drawCount'])],command=['tick','event','ship','slot','command.id','command.type','command.target'],legal=['tick','event','ship','command.id','simLegal','dispatchLegal','defaultOrder'],buoy=['tick','event','ship','consumers'])
  names['legacy-dock']=['tick','event','ship','control.yaw','control.pitch','control.roll','control.throttle','buttons']
  fields=names.get(xx[1],[])
  if xx[1]=='ship'and len(xx)<30:fields=['tick','event','id','position.x','position.y','position.z','velocity.x','velocity.y','velocity.z','missile-lock','fraction','present']
  return dict(row=i,tick=xx[0],event=xx[1],ship=xx[2]if len(xx)>2 else None,field=['tick','event'][j]if j<2 else fields[j]if j<len(fields)else f'column[{j}]',expected=xx[j]if j<len(xx)else'<end>',actual=yy[j]if j<len(yy)else'<end>',expectedRow=x,actualRow=y)
 return dict(field='row-count',expected=len(aa),actual=len(bb))
def pristine(data,orders=False):
 if orders:data=b"\n".join(x for x in data.splitlines()if x.split(b"|")[1]!=b"planner")+b"\n"
 data=b'\n'.join(x for x in data.splitlines()if not (b'|ripcord-abort|'in x and x.endswith(b'|Energy')))+b'\n'
 return b'\n'.join(x for x in data.splitlines()if x.split(b'|')[1]not in [b'membership',b'passenger',b'gunner',b'deny',b'blast',b'deny-transit',b'exit-placement',b'sector-enter',b'sector-leave',b'ripcord-start',b'ripcord-cancel',b'ripcord-teleport'])+b'\n'
def compare(script,path,binary=RS):
 path.write_text(json.dumps(script,separators=(',',':'))+'\n');cs=run('dotnet',CS,path);baseline=run('dotnet',BASE,path);rs=run(binary,path)
 if pristine(cs,script.get("orders",False))!=pristine(baseline,script.get("orders",False)):
  (SCRATCH/'instrumented.trace').write_bytes(cs);(SCRATCH/'baseline.trace').write_bytes(baseline);raise AssertionError('pristine: '+json.dumps(difference(pristine(cs,script.get("orders",False)),pristine(baseline,script.get("orders",False)))))
 if cs!=rs:
  (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs);raise AssertionError(json.dumps(difference(cs,rs)))
 return cs
def owned():
 paths=[p for p in HERE.rglob('*')if p.is_file()and not {'bin','obj','__pycache__'}&set(p.relative_to(HERE).parts)]
 paths+=[CRATE/'src/sim/orders.rs']+list((CRATE/'src/sim/orders').glob('*.rs'))+list((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('orders*.rs'))
 return {str(p.relative_to(ROOT)):sha(p.read_bytes())for p in sorted(paths)}
def main():
 p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--core',type=Path);p.add_argument('--suite');a=p.parse_args()

 SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True);receipt=dict(startedUtc=clock(),suites=[]);initial_sources=None
 sources=['src/Allegiance.Core/Sim/Ship.cs','src/Allegiance.Core/Sim/Weapon.cs','src/Allegiance.Core/Model/AlephExit.cs','src/Allegiance.Core/Sim/RipcordRules.cs','src/Allegiance.Core/Sim/Ship.WarpNavigation.cs','src/Allegiance.Core/Sim/Station.cs','src/Allegiance.Core/Model/Sector.cs','src/Allegiance.Server/Server.Docking.cs','src/Allegiance.Server/Server.Combat.cs','src/Allegiance.Server/ServerHost.cs','tools/rs-expendable-oracle/World.cs','tools/rs-expendable-oracle/driver.rs','tools/rs-expendable-oracle/corpus.py','tools/rs-fire-oracle/corpus.py','tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json']
 sources+=['src/Allegiance.Core/Sim/'+p for p in ['Ship.CommandSlots.cs','Ship.CommandPlan.cs','Ship.NativeGotoPlan.cs','NativeGotoPlan.cs','Ship.NpcUpdates.cs','Ship.TickOrder.cs','ShipDodgeLaw.cs']]+['src/Allegiance.Server/Server.ShipCommands.cs']
 receipt['observedCsharpSources']={p:sha((ROOT/p).read_bytes())for p in sources}
 receipt['observedReadOnlyInputs']={p:sha((ROOT/p).read_bytes())for p in ['tools/rs-transit-oracle/corpus.py','tools/rs-transit-oracle/chain.rs','tools/rs-transit-oracle/transit.rs','tools/rs-transit-oracle/combat_driver.rs','tools/rs-transit-oracle/combat_live.rs','tools/rs-dock-oracle/driver.rs','tools/rs-dock-oracle/World.cs']}
 expected=(ROOT/'tools/rs-transit-oracle/chain.rs').read_text().split('pub fn run(root:')[0].replace('include!("combat_driver.rs")','include!("../rs-transit-oracle/combat_driver.rs")')
 assert (HERE/'chain.rs').read_text().split('pub fn run(root:')[0]==expected,'read-only H44 bridge snapshot drift'
 print(clock()+' orders oracle: waiting for managed lock',flush=True)
 with open('/tmp/allegiance-test-tiers.lock','a')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  initial_sources=owned()
  if not a.no_build:
   for project in [HERE/'rs-orders-oracle.csproj',HERE/'baseline/baseline.csproj']:run('dotnet','build',project,'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
   run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','orders_oracle')
  assert owned()==initial_sources,'owned sources changed during build'
  receipt['binaries']={k:sha(p.read_bytes())for k,p in [('rust',RS),('instrumented',CS),('pristine',BASE)]}
  for name,script in corpus.suites():
   if a.suite and name!=a.suite:continue
   start=clock();data=compare(script,SCRATCH/(name+'.json'));golden=FIXTURES/(name+'.trace.gz')
   script_bytes=(json.dumps(script,separators=(',',':'))+'\n').encode()
   if a.write:golden.write_bytes(gzip.compress(data,mtime=0))
   assert golden.exists()and gzip.decompress(golden.read_bytes())==data,name+' golden drift'
   script_file=FIXTURES/(name+'.script.json.gz')
   if name=='seeded-planner-grid':
    recipe_file=FIXTURES/(name+'.recipe.json');recipe=dict(generator='tools/rs-orders-oracle/corpus.py:random_cases',seed=45001,steps=len(script['steps']),inputSha256=sha(script_bytes))
    if a.write:
     recipe_file.write_text(json.dumps(recipe,indent=2)+'\n')
     if script_file.exists():script_file.unlink()
    assert json.loads(recipe_file.read_text())==recipe,name+' recipe drift'
   else:
    if a.write:script_file.write_bytes(gzip.compress(script_bytes,mtime=0))
    assert script_file.exists()and gzip.decompress(script_file.read_bytes())==script_bytes,name+' input drift'
   row=dict(name=name,startedUtc=start,endedUtc=clock(),steps=len(script['steps']),rows=len(data.splitlines()),sha256=sha(data),events=dict(Counter(x.split(b'|')[1].decode()for x in data.splitlines())))
   if name=='live':
    assert len(script['steps'])==1200
    assert {int(line.split(b'|')[0])for line in data.splitlines()if b'|flight|908|'in line}==set(range(1200))
    assert {int(line.split(b'|')[0])for line in data.splitlines()if b'|flight|909|'in line}==set(range(1200))
    assert row['events']['rng']>=1200 and row['events']['draw']>0 and row['events']['single']>0
    assert row['events']['warped']>0 and row['events']['ripcord-teleport']>0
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
   manifest=dict(schema='rs-h45-orders/1',ownedSources=owned(),goldens={p.name:sha(p.read_bytes())for p in sorted(FIXTURES.iterdir())if p.name!='manifest.json'})
   if a.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
   assert manifest==json.loads((FIXTURES/'manifest.json').read_text()),'owned manifest drift'
 receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n');print('orders oracle: all ordered events and raw bits equal; pristine Core control equal',flush=True)
if __name__=='__main__':main()
