#!/usr/bin/env python3
"""Strict independent C#/Rust raw-bit combat-aftermath proof. Owns its .NET lock.

Runs the same frozen scripts through the UNMODIFIED production C# (the booted
Allegiance.Server's real kill/eject/rescue/capture/destruction handlers) and
the Rust `rules::loss` port, and requires byte-identical canonical traces.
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
import corpus

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
GOLDENS=HERE/'goldens'
SCRATCH=ROOT/'.scratch/rs-h51'
CARGO=ROOT/'src/Allegiance.Server.Rust/Cargo.toml'
CS=HERE/'bin/Release/net10.0/rs-loss-oracle.dll'
RS=ROOT/'src/Allegiance.Server.Rust/target/release/examples/loss_oracle'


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
    e.setdefault('CARGO_HOME','/tmp/rs-h51-cargo')
    e.setdefault('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork')
    return e


def build(e):
    run('dotnet','build',HERE/'rs-loss-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false',env=e)
    run('cargo','build','--manifest-path',CARGO,'--locked','--release','--example','loss_oracle',env=e)


SCORE_FIELDS=['kills','deaths','ejections','rescues','assists','playerKills','minerKills','builderKills','layerKills','carrierKills','baseKills','baseCaptures','combatRating']
SHIP_FIELDS=['hull','side','sector','station','state','fraction']
STATION_FIELDS=['side','type','alive','armor','shield']
SIDE_FIELDS=['kills','deaths','ejections','baseKills','baseCaptures','active']
SIDEOUT_FIELDS=['active','hasRestartBase']


def field_name(kind,cols,j):
    """Name the diverging field per row kind (step/side-or-player/field)."""
    if kind=='cmd': return 'outcome'
    if kind=='msg': return f'packet[conn {cols[3] if len(cols)>3 else "?"}]'
    if kind=='score': return 'score[conn '+cols[3]+'].'+SCORE_FIELDS[max(0,j-5)]
    if kind=='side': return f'side[{cols[3]}].'+SIDE_FIELDS[max(0,j-4)]
    if kind=='ship': return 'ship['+cols[3]+'].'+SHIP_FIELDS[max(0,j-5)]
    if kind=='station': return 'station['+cols[3]+'].'+STATION_FIELDS[max(0,j-5)]
    if kind=='sideout': return 'sideout['+cols[3]+'].'+SIDEOUT_FIELDS[max(0,j-4)]
    if kind=='draws': return 'drawCounts'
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


def compare(script,path,e,binary=RS,map_name=None):
    env = dict(e)
    if map_name is not None:
        env['RS_H51_MAP'] = map_name
    path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs=run('dotnet',CS,path,env=env)
    rs=run(binary,path,env=env)
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError(json.dumps(difference(cs,rs)))
    return cs


def facts_drift(e, facts_name='facts.json', map_name=None):
    """Re-measure the production world and require the frozen facts file to
    match byte-for-byte (the C# serializer is deterministic). RS-F10: each
    fixture names the world it froze (the big-map fixture boots m2xWE.igc)."""
    env = dict(e)
    if map_name is not None:
        env['RS_H51_MAP'] = map_name
    live=run('dotnet',CS,'facts',env=env)
    frozen=(HERE/facts_name).read_bytes()
    if live!=frozen:
        (SCRATCH/('facts-live-'+facts_name)).write_bytes(live)
        raise AssertionError(f'frozen {facts_name} drifted from the live production world; deliberate re-freeze required')


def owned_sources():
    # ONLY the tool's own files and the owned rules module — no shared file
    # (rules.rs, Cargo.toml, ledgers, glossary) is ever pinned by a manifest.
    paths=[p for p in HERE.iterdir() if p.is_file() and p.suffix in ('.py','.cs','.rs','.csproj','.json','.md')]
    paths+=[ROOT/'src/Allegiance.Server.Rust/src/rules/loss.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths) if p.exists()}


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--no-build',action='store_true')
    parser.add_argument('--negative-controls',action='store_true')
    args=parser.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);GOLDENS.mkdir(parents=True,exist_ok=True)
    e=env()
    receipt={'startedUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip(),'rows':[]}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build: build(e)
        # name, tape, frozen facts file, boot map (none = XXV_simple.igc)
        fixtures=[('smoke',corpus.smoke,'facts.json',None),
                  ('scripted',corpus.scripted,'facts.json',None),
                  ('live',corpus.live,'facts.json',None),
                  ('scale50',corpus.scale50,'facts.json',None),
                  ('scale100',corpus.scale100,'facts.json',None),
                  ('bigmap',corpus.bigmap,'facts-bigmap.json','m2xWE.igc'),
                  ('parts',corpus.parts,'facts.json',None),
                  # RS-F12 — ejects that follow loot rolls at the probe-found
                  # edge draw positions.
                  ('ejectloot',corpus.ejectloot,'facts.json',None)]
        drifted=set()
        for name,tape,facts_file,map_name in fixtures:
            if (facts_file,map_name) not in drifted:
                facts_drift(e,facts_file,map_name)
                drifted.add((facts_file,map_name))
            script=tape()
            data=compare(script,SCRATCH/(name+'.json'),e,map_name=map_name)
            golden=GOLDENS/(name+'.trace.gz')
            if args.write:
                golden.write_bytes(gzip.compress(data,mtime=0))
            assert golden.exists() and gzip.decompress(golden.read_bytes())==data, f'{name} golden drift; deliberate --write required'
            row=dict(name=name,steps=len(script['steps']),sha256=sha(data));receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if args.negative_controls:
            import mutants
            receipt['negativeControls']=mutants.check(e,corpus.scripted(),corpus.bigmap(),compare,difference,run,corpus.ejectloot())
        manifest={'schema':'rs-h51-loss-goldens/1','ownedSources':owned_sources(),
                  'goldens':{p.name:sha(p.read_bytes()) for p in sorted(GOLDENS.iterdir()) if p.name!='manifest.json'}}
        if args.write: (GOLDENS/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((GOLDENS/'manifest.json').read_text())==manifest,'owned source/input/golden manifest drift'
    receipt['endedUtc']=run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip()
    (SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('loss oracle: all C#/Rust canonical bytes and owned source/golden hashes match',flush=True)


if __name__=='__main__':
    try:main()
    except subprocess.CalledProcessError as ex:
        sys.stderr.write((ex.stderr or b'').decode()[-4000:])
        raise