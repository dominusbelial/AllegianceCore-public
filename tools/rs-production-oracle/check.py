#!/usr/bin/env python3
"""Strict independent C#/Rust raw-bit production proof. Owns its .NET lock.

Runs the same frozen scripts through the UNMODIFIED production C# (booted
Allegiance.Server completion/loadout handlers + the real Mission tick) and the
Rust `rules::production` port, and requires byte-identical canonical traces.
The C# driver re-asserts every frozen world fact against the live production
state before it runs (fail-closed), so a stale freeze fails loudly.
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
GOLDENS=HERE/'goldens'
SCRATCH=ROOT/'.scratch/rs-h49'
CARGO=ROOT/'src/Allegiance.Server.Rust/Cargo.toml'
CS=HERE/'bin/Release/net10.0/rs-production-oracle.dll'
RS=ROOT/'src/Allegiance.Server.Rust/target/release/examples/production_oracle'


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
    e.setdefault('CARGO_HOME','/tmp/rs-h49-cargo')
    e.setdefault('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork')
    return e


def build(e):
    run('dotnet','build',HERE/'rs-production-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false',env=e)
    run('cargo','build','--manifest-path',CARGO,'--locked','--release','--example','production_oracle',env=e)


SHIP_FIELDS=['hull','refundableHullValue','parts']
SPAWN_FIELDS=['shipId','side','droneType','hull','pilot','builderStation','waits']
STATION_FIELDS=['side','stationId','typeId']


def field_name(kind,cols,j):
    """Name the diverging field per row kind (step/side-or-player/field)."""
    if kind=='cmd': return 'outcome'
    if kind=='msg': return f'packet[conn {cols[3] if len(cols)>3 else "?"}]'
    if kind=='wallet': return f'wallet[player {cols[3]}]'
    if kind=='side': return f'side[{cols[3]}].money'
    if kind=='bucket': return f'bucket[side {cols[3]} id {cols[4]}].'+['invested','investedMs','completed','percent'][max(0,j-5)]
    if kind=='bucketagg': return f'bucketagg[side {cols[3]}] (full per-side bucket state digest)'
    if kind=='ga': return f'side[{cols[3]}].attributes[{j-4}]'
    if kind=='devtechs': return f'side[{cols[3]}].devTechs'
    if kind=='ship': return f'ship[player {cols[3]}].'+SHIP_FIELDS[max(0,j-5)]
    if kind=='spawn': return 'spawn.'+SPAWN_FIELDS[max(0,j-5)]
    if kind=='stationown': return 'stationown.'+STATION_FIELDS[max(0,j-5)]
    if kind=='draws': return 'drawCount'
    return kind


def difference(expected,actual):
    a,b=expected.splitlines(),actual.splitlines()
    for k in range(min(len(a),len(b))):
        if a[k]==b[k]: continue
        aa,bb=a[k].decode().split('|'),b[k].decode().split('|')
        kind=aa[2] if len(aa)>2 else '?'
        # The embedded step index (the row's own `step` field), not the line
        # number — a dropped row shifts every later line.
        step=int(aa[1]) if len(aa)>1 and aa[1].isdigit() else k
        for j in range(min(len(aa),len(bb))):
            if aa[j]!=bb[j]:
                return dict(step=step,kind=kind,field=field_name(kind,aa,j),
                    expected=a[k].decode(),actual=b[k].decode())
        return dict(step=step,kind=kind,field='row-length',
                    expected=len(aa),actual=len(bb))
    return dict(field='row-count',expected=len(a),actual=len(b))


def compare(script,path,e,binary=RS):
    path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs=run('dotnet',CS,path,env=e)
    rs=run(binary,path,env=e)
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError(json.dumps(difference(cs,rs)))
    return cs


def facts_drift(e):
    """Re-measure the production world and require the frozen facts.json to
    match byte-for-byte (the C# serializer is deterministic)."""
    live=run('dotnet',CS,'facts',env=e)
    frozen=(HERE/'facts.json').read_bytes()
    if live!=frozen:
        (SCRATCH/'facts-live.json').write_bytes(live)
        raise AssertionError('frozen facts.json drifted from the live production world; deliberate re-freeze required')


def owned_sources():
    paths=[p for p in HERE.iterdir() if p.is_file() and p.suffix in ('.py','.cs','.rs','.csproj','.json','.md')]
    # rules.rs is a shared module index: never pinned (RS-H58 merge).
    paths+=[ROOT/'src/Allegiance.Server.Rust/src/rules/production.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths) if p.exists()}


def bench(e,iterations):
    script=corpus.scripted()
    path=SCRATCH/'bench.json'
    path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs=json.loads(run('dotnet',CS,path,iterations,'bench',env=e))
    rs=json.loads(run(RS,path,iterations,'bench',env=e))
    out={'startedUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip(),
         'iterations':iterations,'csharp':cs,'rust':rs}
    return out


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--no-build',action='store_true')
    parser.add_argument('--negative-controls',action='store_true')
    parser.add_argument('--bench',type=int,nargs='?',const=200000,default=None)
    args=parser.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);GOLDENS.mkdir(parents=True,exist_ok=True)
    e=env()
    if args.bench is not None:
        out=bench(e,args.bench)
        (HERE/'performance.json').write_text(json.dumps(out,indent=2)+'\n')
        print(json.dumps(out),flush=True)
        return
    receipt={'startedUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip(),'rows':[]}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build: build(e)
        facts_drift(e)
        for name,script in [('smoke',corpus.smoke()),('scripted',corpus.scripted())]:
            data=compare(script,SCRATCH/(name+'.json'),e)
            golden=GOLDENS/(name+'.trace.gz')
            if args.write:
                golden.write_bytes(gzip.compress(data,mtime=0))
            assert golden.exists() and gzip.decompress(golden.read_bytes())==data, f'{name} golden drift; deliberate --write required'
            row=dict(name=name,steps=len(script['steps']),sha256=sha(data));receipt['rows'].append(row);print(json.dumps(row),flush=True)
        live_script=corpus.live()
        data=compare(live_script,SCRATCH/'live.json',e)
        # Only the gzip golden is committed for the live tape (evidence cap);
        # corpus.live() regenerates the script deterministically from the
        # public RS-H36 fixture.
        golden=GOLDENS/'live.trace.gz'
        if args.write:
            golden.write_bytes(gzip.compress(data,mtime=0))
        assert golden.exists() and gzip.decompress(golden.read_bytes())==data,'live golden drift'
        row=dict(name='live',steps=len(live_script['steps']),ticks=2400,sha256=sha(data))
        receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if args.negative_controls:
            import mutants
            receipt['negativeControls']=mutants.check(e,corpus.scripted(),compare,difference,run)
        manifest={'schema':'rs-h49-production-goldens/1','ownedSources':owned_sources(),
                  'goldens':{p.name:sha(p.read_bytes()) for p in sorted(GOLDENS.iterdir()) if p.name!='manifest.json'}}
        if args.write: (GOLDENS/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((GOLDENS/'manifest.json').read_text())==manifest,'owned source/input/golden manifest drift'
    receipt['endedUtc']=run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip()
    (SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('production oracle: all C#/Rust canonical bytes and owned source/golden hashes match',flush=True)


if __name__=='__main__':
    try:main()
    except subprocess.CalledProcessError as ex:
        sys.stderr.write((ex.stderr or b'').decode()[-4000:])
        raise