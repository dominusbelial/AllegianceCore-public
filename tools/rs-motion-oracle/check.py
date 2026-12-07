#!/usr/bin/env python3
"""Strict independent C#/Rust raw-bit motion proof. Owns its .NET lock."""
import argparse
import fcntl
import gzip
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import corpus

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/motion'
SCRATCH=ROOT/'.scratch/rs-h35'
CARGO=ROOT/'src/Allegiance.Server.Rust/Cargo.toml'
CS=HERE/'bin/Release/net10.0/rs-motion-oracle.dll'
RS=ROOT/'src/Allegiance.Server.Rust/target/release/examples/motion_oracle'
FIELDS=['position.x','position.y','position.z','velocity.x','velocity.y','velocity.z']+[f'orientation.{r}{c}' for r in range(3) for c in range(3)]+['turn.yaw','turn.pitch','turn.roll','fuel','energy','afterburner.power','stateM','ripcord','afterburner.active']


def run(*args,**kwargs):
    result=subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,check=True,**kwargs)
    return result.stdout


def sha(data): return hashlib.sha256(data).hexdigest()


def env():
    e=os.environ.copy()
    e.setdefault('NUGET_PACKAGES',str(SCRATCH/'nuget'))
    e.setdefault('NUGET_HTTP_CACHE_PATH',str(SCRATCH/'nuget-http'))
    e.setdefault('NUGET_FALLBACK_PACKAGES',str(Path.home()/'.nuget/packages'))
    e['DOTNET_TieredCompilation']='0'
    e['TMPDIR']='/tmp'
    e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH']
    e.setdefault('CARGO_HOME','/tmp/rs-h35-cargo')
    return e


def build(e):
    run('dotnet','build',HERE/'rs-motion-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false',env=e)
    run('cargo','build','--manifest-path',CARGO,'--locked','--release','--example','motion_oracle',env=e)


def ulp(a,b):
    a,b=int(a,16),int(b,16)
    def ordered(x): return (~x&0xffffffff) if x&0x80000000 else (x|0x80000000)
    return abs(ordered(a)-ordered(b))


def difference(expected,actual):
    a,b=expected.splitlines(),actual.splitlines()
    for k in range(min(len(a),len(b))):
        if a[k]==b[k]: continue
        aa,bb=a[k].decode().split('|'),b[k].decode().split('|')
        for j in range(min(len(aa),len(bb))):
            if aa[j]!=bb[j]:
                field=FIELDS[j-3] if j>=3 else ['step','ship','outcome'][j]
                delta=ulp(aa[j],bb[j]) if 3<=j<24 else None
                return dict(step=k,ship=aa[1],field=field,expected=aa[j],actual=bb[j],ulp=delta)
        return dict(step=k,field='row-length')
    return dict(field='row-count',expected=len(a),actual=len(b))


def compare(script,path,e,binary=RS):
    path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs=run('dotnet',CS,path,env=e)
    rs=run(binary,path,env=e)
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError(json.dumps(difference(cs,rs)))
    return cs


def owned_sources():
    paths=[p for p in HERE.iterdir() if p.is_file() and p.suffix in ('.py','.cs','.rs','.csproj','.c','.md')]
    paths+=list((ROOT/'src/Allegiance.Server.Rust/src/sim/motion').glob('*.rs'))
    paths+=[ROOT/'src/Allegiance.Server.Rust/src/sim/motion.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/motion.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/motion_alloc.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths)}


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--no-build',action='store_true')
    parser.add_argument('--random-steps',type=int,default=0)
    parser.add_argument('--seed',type=int,default=350035)
    parser.add_argument('--core',type=Path)
    parser.add_argument('--negative-controls',action='store_true')
    args=parser.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True)
    e=env();receipt={'observedCsharpSources':{str(p):sha((ROOT/p).read_bytes()) for p in [Path('src/Allegiance.Core/Sim/ShipKinematics.cs'),Path('src/Allegiance.Core/Sim/Orientation.cs'),Path('src/Allegiance.Core/Sim/Ship.cs'),Path('src/Allegiance.Core/Sim/ShipControlState.cs'),Path('src/Allegiance.Core/Collision/Vector3.cs'),Path('src/Allegiance.Core/Model/GlobalAttributeSet.cs')]},'startedUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip(),'rows':[]}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build: build(e)
        for name,script in [('smoke',corpus.smoke()),('scripted',corpus.scripted())]:
            data=compare(script,SCRATCH/(name+'.json'),e)
            golden=FIXTURES/(name+'.trace.gz')
            if args.write:
                golden.write_bytes(gzip.compress(data,mtime=0))
                (FIXTURES/(name+'.trace')).write_bytes(data)
                (FIXTURES/(name+'.script.json')).write_text(json.dumps(script,separators=(',',':'))+'\n')
            assert golden.exists() and gzip.decompress(golden.read_bytes())==data, f'{name} golden drift; deliberate --write required'
            row=dict(name=name,steps=len(script['steps']),sha256=sha(data));receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if (FIXTURES/'live.script.json').exists():
            script=json.loads((FIXTURES/'live.script.json').read_text())
            data=compare(script,SCRATCH/'live.json',e)
            golden=FIXTURES/'live.trace.gz'
            if args.write:
                golden.write_bytes(gzip.compress(data,mtime=0))
                (FIXTURES/'live.trace').write_bytes(data)
            assert gzip.decompress(golden.read_bytes())==data,'live golden drift'
            row=dict(name='live-controls',steps=len(script['steps']),sha256=sha(data));receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if args.random_steps:
            started=time.monotonic();script=corpus.random_script(args.random_steps,args.seed)
            data=compare(script,SCRATCH/'random.json',e)
            row=dict(name='seeded',steps=args.random_steps,seed=args.seed,seconds=time.monotonic()-started,sha256=sha(data))
            receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if args.core:
            started=time.monotonic()
            hulls=json.loads(run('dotnet',CS,'hulls',args.core,env=e))
            script=dict(schema='rs-h35-motion-input/1',ships=[],steps=[])
            for k,h in enumerate(hulls):
                stats=[corpus.struct.unpack('<f',corpus.struct.pack('<I',v))[0] for v in h['stats']]
                script['ships'].append(corpus.actor('private-hull',stats=stats,ab=True,ga=[1.3,1.7,.8,1.2]))
                script['steps'] += [corpus.command(k,state=b) for b in [0,8,16,32,64,128,256,512,16|32,32|128|512,1024,0]*4]
            data=compare(script,SCRATCH/'private-hulls.json',e)
            row=dict(name='static-core-hulls',hulls=len(hulls),abilityClasses=len(set(h['capabilities'] for h in hulls)),steps=len(script['steps']),coreSha256=sha(args.core.read_bytes()),sha256=sha(data),seconds=time.monotonic()-started)
            receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if args.negative_controls:
            import mutants
            receipt['negativeControls']=mutants.check(e,corpus.random_script(4096,350036),compare,difference,run)
        manifest={'schema':'rs-h35-motion-goldens/1','ownedSources':owned_sources(),
                  'goldens':{p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'},
                  'canonicalFields':FIELDS}
        if args.write: (FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((FIXTURES/'manifest.json').read_text())==manifest,'owned source/input/golden manifest drift'
    receipt['endedUtc']=run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip()
    (SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('motion oracle: all C#/Rust canonical bytes and owned source/golden hashes match',flush=True)


if __name__=='__main__':
    try:main()
    except subprocess.CalledProcessError as ex:
        sys.stderr.write(ex.stdout.decode(errors='replace')+ex.stderr.decode(errors='replace'));raise
