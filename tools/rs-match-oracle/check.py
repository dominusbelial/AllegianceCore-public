#!/usr/bin/env python3
"""Strict production C#/Rust match proof; owns the .NET tiers lock.

--write deliberately refreshes OWNED, version-controlled-location goldens and
manifest. Strict mode reads them there, never from scratch. No shared module,
Cargo manifest/lock, ledger or glossary is pinned. The C# arm references the
unaltered production assemblies (also the pristine-Core control).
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
import struct
import corpus
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h52a'
CRATE=ROOT/'src/Allegiance.Server.Rust'
CS=HERE/'bin/Release/net10.0/rs-match-oracle.dll'
RS=CRATE/'target/release/examples/match_oracle'
GOLDENS=HERE/'goldens'
def env():
    e=os.environ.copy();e['TMPDIR']='/tmp'
    e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH']
    e.setdefault('CARGO_HOME','/tmp/rs-h52a-cargo')
    e.setdefault('NUGET_PACKAGES',str(SCRATCH/'nuget'))
    e.setdefault('NUGET_HTTP_CACHE_PATH',str(SCRATCH/'nuget-http'))
    e.setdefault('NUGET_FALLBACK_PACKAGES',str(Path.home()/'.nuget/packages'))
    e['DOTNET_TieredCompilation']='0';e.setdefault('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork')
    return e
def run(*args,e=None,**kw):
    p=subprocess.run(list(map(str,args)),cwd=ROOT,env=e or env(),capture_output=True,**kw)
    if p.returncode:
        sys.stderr.write(p.stderr.decode()[-5000:]+p.stdout.decode()[-3000:]);raise RuntimeError(f'{Path(str(args[0])).name} exit {p.returncode}')
    return p.stdout
def clock():return run('date','-Is').decode().strip()
def sha(data):return hashlib.sha256(data).hexdigest()
def build():
    run('dotnet','build',HERE/'rs-match-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false')
    run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','match_oracle')
def packet_difference(expected,actual):
    a,b=bytes.fromhex(expected),bytes.fromhex(actual)
    offset=next((i for i,(x,y)in enumerate(zip(a,b))if x!=y),min(len(a),len(b)))
    pos=0;field='frame-length/CRC';side='n/a'
    while pos+4<=len(a)-4:
        size,kind=struct.unpack_from('<HH',a,pos)
        if size<4:break
        if offset<pos+size:
            rel=offset-pos;field=f'FMID {kind} byte {rel}'
            if kind==63 and rel>=8:
                entry,cell=divmod(rel-8,60)
                fields=[(0,25,'name'),(26,28,'side'),(28,30,'rank'),(32,36,'score'),(36,38,'kills'),(38,40,'deaths'),(40,42,'ejections'),(42,44,'rescues'),(44,46,'baseKills'),(46,48,'baseCaptures'),(48,50,'artifacts'),(50,52,'flags'),(52,54,'assists'),(56,60,'timePlayed')]
                field='GAME_OVER_PLAYERS['+str(entry)+'].'+next((n for lo,hi,n in fields if lo<=cell<hi),'padding')
                side=struct.unpack_from('<h',a,pos+8+entry*60+26)[0]
            elif kind==62 and 8<=rel<368:
                side=(rel-8)//60;field=f'GAME_OVER.side[{side}] byte {(rel-8)%60}'
            elif kind==62 and rel>=372:field='GAME_OVER.reason'
            break
        pos+=size
    lo=max(0,offset-4);hi=offset+8
    return dict(side=side,field=field,byte=offset,expected=a[lo:hi].hex(),actual=b[lo:hi].hex())
def difference(a,b):
    aa=a.decode().splitlines();bb=b.decode().splitlines()
    names={'predicates':['stationWinner','stationChanged','prosperityWinner','flagsWinner','expired','countdownWinner','criterion','allianceWinner'],
           'result':['stage','winner','reason','scoresFinalized','countdownStart','startDeadline'],
           'score':['player','value','timePlayed','rankRatio','win','commandCredit','commandWin','commandLose','timeCommanded'],
           'side':['side','active','conquest','territory','kills','deaths','shouldDeactivate']}
    for row,(x,y) in enumerate(zip(aa,bb)):
        if x==y:continue
        xx=x.split('|');yy=y.split('|');field='row'
        if xx[2]=='packet' and len(xx)==5 and len(yy)==5:
            return dict(case=xx[0],tick=xx[1],recipient=xx[3],**packet_difference(xx[4],yy[4]))
        for j,(u,v) in enumerate(zip(xx,yy)):
            if u!=v:
                field=names.get(xx[2],[])[j-3] if xx[2] in names and 3<=j<3+len(names[xx[2]]) else xx[2]
                break
        return dict(case=xx[0],tick=xx[1],side=xx[3] if xx[2]=='side' else xx[4] if xx[2]=='result' else xx[j] if xx[2]=='predicates' and 'Winner' in field else 'n/a',field=field,expected=x[:500],actual=y[:500])
    return dict(field='row-count',expected=len(aa),actual=len(bb))
def compare(tape,path,binary=RS):
    path.write_text(json.dumps(tape,separators=(',',':'))+'\n')
    cs=run('dotnet',CS,path);rs=run(binary,path)
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError(json.dumps(difference(cs,rs)))
    # A second fresh pristine process catches harness-induced state leakage.
    assert run('dotnet',CS,path)==cs,'pristine production C# repeat drifted'
    return cs
def sources():
    paths=[p for p in HERE.rglob('*') if p.is_file() and 'bin' not in p.parts and 'obj' not in p.parts and '__pycache__' not in p.parts and p.suffix in ['.cs','.csproj','.rs','.py','.md']]
    paths += list((CRATE/'src/rules/matchplay').glob('*.rs'))+[CRATE/'src/rules/matchplay.rs',HERE/'facts.json',ROOT/'tests/Allegiance.Server.Rust.Tests/matchplay.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/matchplay_alloc.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes())for p in sorted(paths)}
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--live',action='store_true');p.add_argument('--bench',action='store_true');a=p.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);GOLDENS.mkdir(exist_ok=True)
    receipt={'start':clock(),'cases':[],'itemClocks':{}}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not a.no_build:build()
        assert run('dotnet',CS,'facts')==(HERE/'facts.json').read_bytes(),'live world fact drift'
        for name in ['scripted']+(['live'] if a.live else []):
            if name=='live':
                import live
                start=clock();tape=live.corpus();receipt['itemClocks']['live-upstream']=[start,clock()]
            else:tape=corpus.scripted()
            start=clock();data=compare(tape,SCRATCH/(name+'.json'));receipt['itemClocks'][name]=[start,clock()]
            path=GOLDENS/(name+'.trace.gz')
            if a.write:path.write_bytes(gzip.compress(data,mtime=0))
            assert path.exists() and gzip.decompress(path.read_bytes())==data,f'{name}: golden absent/drift'
            r=dict(name=name,cases=len(tape['cases']),steps=sum(len(c['steps'])for c in tape['cases']),rows=len(data.splitlines()),sha256=sha(data))
            receipt['cases'].append(r);print(json.dumps(r),flush=True)
        if a.negative_controls:
            import mutants
            start=clock();receipt['negativeControls']=mutants.check();receipt['itemClocks']['negative-controls']=[start,clock()]
        if a.bench:
            import bench
            start=clock();receipt['benchmark']=bench.check();receipt['itemClocks']['benchmark']=[start,clock()]
        manifest={'schema':'rs-h52a-match/1','ownedSources':sources(),'goldens':{p.name:sha(p.read_bytes()) for p in sorted(GOLDENS.glob('*.gz'))}}
        if a.write:(GOLDENS/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((GOLDENS/'manifest.json').read_text())==manifest,'owned source/golden manifest drift'
    receipt['end']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('match oracle: production C# == Rust, raw bits/packets/draws; pristine repeat equal; source/golden hashes match',flush=True)
if __name__=='__main__':main()
