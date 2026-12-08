#!/usr/bin/env python3
"""Strict independent C#/Rust raw-bit treasure proof. Owns its .NET lock.

Pins only RS-H47-owned files (the brief's no-shared-pin rule): the oracle's
own sources, the treasure module, and this lane's test/example targets.
"""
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
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/treasure'
SCRATCH=ROOT/'.scratch/rs-h47'
CARGO=ROOT/'src/Allegiance.Server.Rust/Cargo.toml'
CS=HERE/'bin/Release/net10.0/rs-treasure-oracle.dll'
RS=ROOT/'src/Allegiance.Server.Rust/target/release/examples/treasure_oracle'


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
    e.setdefault('CARGO_HOME',str(SCRATCH/'cargo'))
    return e


def build(e):
    run('dotnet','build',HERE/'rs-treasure-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false',env=e)
    run('cargo','build','--manifest-path',CARGO,'--locked','--release','--example','treasure_oracle',env=e)


def difference(expected,actual):
    a,b=expected.splitlines(),actual.splitlines()
    for k in range(min(len(a),len(b))):
        if a[k]==b[k]: continue
        aa,bb=a[k].decode().split('|'),b[k].decode().split('|')
        for j in range(min(len(aa),len(bb))):
            if aa[j]!=bb[j]:
                return dict(step=k,line=k,field=aa[0],expected=a[k].decode(),actual=b[k].decode())
        return dict(step=k,line=k,field='row-length',expected=len(aa),actual=len(bb))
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
    paths=[p for p in HERE.iterdir() if p.is_file() and p.suffix in ('.py','.cs','.rs','.csproj','.md')]
    paths+=[ROOT/'src/Allegiance.Server.Rust/src/sim/treasure.rs',
            ROOT/'tests/Allegiance.Server.Rust.Tests/treasure.rs',
            ROOT/'tests/Allegiance.Server.Rust.Tests/treasure_alloc.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths) if p.exists()}


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--no-build',action='store_true')
    parser.add_argument('--negative-controls',action='store_true')
    args=parser.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True)
    e=env();receipt={'observedCsharpSources':{str(p):sha((ROOT/p).read_bytes()) for p in [
        Path('src/Allegiance.Core/Model/Mission.Treasure.cs'),
        Path('src/Allegiance.Core/Model/Sector.Pickables.cs'),
        Path('src/Allegiance.Core/Model/TreasurePickupGrid.cs'),
        Path('src/Allegiance.Core/Sim/Treasure.cs'),
        Path('src/Allegiance.Core/Sim/TreasureMotion.cs'),
        Path('src/Allegiance.Core/Model/TreasureParameters.cs'),
        Path('src/Allegiance.Core/Model/Sector.cs'),
        Path('src/Allegiance.Core/Sim/Ship.cs')]},
        'startedUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip(),'rows':[]}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build: build(e)
        for name,script in [('smoke',corpus.smoke()),('scripted',corpus.scripted())]:
            data=compare(script,SCRATCH/(name+'.json'),e)
            golden=FIXTURES/(name+'.trace.gz')
            if args.write:
                golden.write_bytes(gzip.compress(data,mtime=0))
                (FIXTURES/(name+'.script.json')).write_text(json.dumps(script,separators=(',',':'))+'\n')
            assert golden.exists() and gzip.decompress(golden.read_bytes())==data, f'{name} golden drift; deliberate --write required'
            row=dict(name=name,steps=len(script['steps']),sha256=sha(data));receipt['rows'].append(row);print(json.dumps(row),flush=True)
        live_script=corpus.live()
        data=compare(live_script,SCRATCH/'live.json',e)
        # Only the gzip golden is committed for the 2,418-step live tape.
        golden=FIXTURES/'live.trace.gz'
        if args.write:
            golden.write_bytes(gzip.compress(data,mtime=0))
        assert golden.exists() and gzip.decompress(golden.read_bytes())==data,'live golden drift'
        picks=data.decode().count('\npick|')+data.decode().startswith('pick|')
        awards=data.decode().count('\naward|')
        row=dict(name='live',steps=len(live_script['steps']),ticks=1200,pickupEvents=picks,awardEvents=awards,sha256=sha(data))
        receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if args.negative_controls:
            import mutants
            receipt['negativeControls']=mutants.check(e,corpus.scripted(),compare,difference,run)
        manifest={'schema':'rs-h47-treasure-goldens/1','ownedSources':owned_sources(),
                  'goldens':{p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'}}
        if args.write: (FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((FIXTURES/'manifest.json').read_text())==manifest,'owned source/input/golden manifest drift'
    receipt['endedUtc']=run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip()
    (SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('treasure oracle: all C#/Rust canonical bytes and owned source/golden hashes match',flush=True)


if __name__=='__main__':
    try:main()
    except subprocess.CalledProcessError as ex:
        sys.stderr.write(ex.stdout.decode(errors='replace')+ex.stderr.decode(errors='replace'));raise