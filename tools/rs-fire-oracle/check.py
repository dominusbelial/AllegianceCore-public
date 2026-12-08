#!/usr/bin/env python3
"""Strict C#/Rust event and raw-state proof; owns the managed test lock."""
import argparse
from collections import Counter
import fcntl
import gzip
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import corpus
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h41'
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/fire'
CRATE=ROOT/'src/Allegiance.Server.Rust'
CS=HERE/'bin/Release/net10.0/rs-oracle-runner.dll'
BASE=HERE/'baseline/bin/Release/net10.0/rs-oracle-runner.dll'
RS=CRATE/'target/release/examples/fire_oracle'
def clock():return subprocess.check_output(['date','-u','+%Y-%m-%dT%H:%M:%SZ'],text=True).strip()
def sha(b):return hashlib.sha256(b).hexdigest()
def env():
    e=os.environ.copy();e['TMPDIR']='/tmp';e['DOTNET_TieredCompilation']='0';e['CARGO_HOME']='/tmp/rs-h41-cargo';e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];return e
def run(*args,**kw):
    r=subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,env=env(),**kw)
    if r.returncode:sys.stderr.write((r.stdout+r.stderr).decode(errors='replace'));raise RuntimeError(f'command failed ({r.returncode}): {args[0]}')
    return r.stdout

def difference(a,b):
    aa,bb=a.decode().splitlines(),b.decode().splitlines()
    for k,(x,y) in enumerate(zip(aa,bb)):
        if x==y:continue
        x,y=x.split('|'),y.split('|');j=next((j for j,(u,v) in enumerate(zip(x,y)) if u!=v),min(len(x),len(y)))
        return dict(row=k,tick=x[0],event=x[1],field=field(x[1],j),expected=x[j] if j<len(x) else '<end>',actual=y[j] if j<len(y) else '<end>')
    return dict(field='row-count',expected=len(aa),actual=len(bb))
def field(kind,j):
    names={
      'draw':['tick','kind','drawCount','value'],
      'damaged':['tick','kind','victim','launcher','damageType','amount','leakage','time','position1.x','position1.y','position1.z','position2.x','position2.y','position2.z'],
      'shot':['tick','kind','id','launcher','part','mount','scheduled','born','position.x','position.y','position.z','velocity.x','velocity.y','velocity.z','forward.x','forward.y','forward.z','lifespan','expires'],
      'receive':['tick','kind','victim','damageType','amount','time','launcher','result','hull','shield'],
      'ship':['tick','kind','id','hull','shield','energy','ammo','fuel','cloaking','experience','repair','position.x','position.y','position.z','velocity.x','velocity.y','velocity.z'],
      'impact':['tick','kind','projectile','target','offset','time','position1.x','position1.y','position1.z','position2.x','position2.y','position2.z','result']}
    return names[kind][j] if kind in names and j<len(names[kind]) else f'column[{j}]'
def pristine(data):return b'\n'.join(line for line in data.splitlines() if line.split(b'|')[1] not in [b'receive',b'blast',b'impact'])+b'\n'
def compare(script,path,binary=RS):
    path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs=run('dotnet',CS,path);baseline=run('dotnet',BASE,path);rs=run(binary,path)
    assert pristine(cs)==baseline,'instrumentation changed pristine Core output: '+json.dumps(difference(pristine(cs),baseline))
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError(json.dumps(difference(cs,rs)))
    return cs

def owned():
    paths=[p for p in HERE.rglob('*') if p.is_file() and not {'bin','obj','__pycache__'}&set(p.relative_to(HERE).parts)]
    paths += [ROOT/'src/Allegiance.Server.Rust/src/sim/fire.rs']+list((ROOT/'src/Allegiance.Server.Rust/src/sim/fire').glob('*.rs'))
    paths += list((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('fire*.rs'))
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths)}
def main():
    p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--core',type=Path);a=p.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True)
    receipt={'startedUtc':clock(),'suites':[], 'observedCsharpSources':{p:sha((ROOT/p).read_bytes()) for p in [
        'src/Allegiance.Core/Sim/Weapon.cs','src/Allegiance.Core/Sim/Projectile.cs','src/Allegiance.Core/Sim/Ship.cs',
        'src/Allegiance.Core/Sim/BlastDamage.cs','src/Allegiance.Core/Sim/DamageTrack.cs','src/Allegiance.Core/Sim/DamageTrackClock.cs',
        'src/Allegiance.Core/Sim/Station.cs','src/Allegiance.Core/Sim/Asteroid.cs','src/Allegiance.Core/Model/Sector.cs','src/Allegiance.Server/Server.Combat.cs']},
        'liveProvenance':json.loads((ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.provenance.json').read_text())}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('fire oracle: waiting for managed test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        if not a.no_build:
            for project in [HERE/'rs-fire-oracle.csproj',HERE/'baseline/baseline.csproj']:
                run('dotnet','build',project,'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
            run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','fire_oracle')
        receipt['binaries']={name:sha(path.read_bytes()) for name,path in [('rust',RS),('instrumentedCsharp',CS),('pristineCsharp',BASE)]}
        for name,script in corpus.suites():
            started=clock()
            data=compare(script,SCRATCH/(name+'.json'));golden=FIXTURES/(name+'.trace.gz')
            if a.write:
                golden.write_bytes(gzip.compress(data,mtime=0))
                (FIXTURES/(name+'.script.json.gz')).write_bytes(gzip.compress((json.dumps(script,separators=(',',':'))+'\n').encode(),mtime=0))
            assert golden.exists() and gzip.decompress(golden.read_bytes())==data,name+' golden drift'
            row={'name':name,'startedUtc':started,'endedUtc':clock(),'pristineCoreControlSha256':sha(pristine(data)),'steps':len(script['steps']),'rows':len(data.splitlines()),'sha256':sha(data),'events':dict(Counter(line.split(b'|')[1].decode() for line in data.splitlines()))}
            
            if name=='live':assert row['steps']==1200 and row['events'].get('shot',0)>0 and row['events'].get('impact',0)>0,'non-vacuous live proof required'
            receipt['suites'].append(row);print(json.dumps(row),flush=True)
        if a.core:
            import private
            receipt['private']=private.check(a.core,compare,run)
        if a.negative_controls:
            import mutants
            receipt['negativeControls']=mutants.check(compare,run)
        manifest={'schema':'rs-h41-fire/1','ownedSources':owned(),'goldens':{p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'}}
        if a.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert manifest==json.loads((FIXTURES/'manifest.json').read_text()),'owned source/input/golden manifest drift'
    receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('fire oracle: exact raw bits and ordered events; pristine Core controls equal',flush=True)
if __name__=='__main__':main()
