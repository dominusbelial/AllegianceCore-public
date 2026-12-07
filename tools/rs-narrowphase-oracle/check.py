#!/usr/bin/env python3
"""Independent C#/Rust raw-bit differential, scratch instrumentation + pristine Core."""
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
import prepare
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
CRATE=ROOT/'src/Allegiance.Server.Rust'
SCRATCH=ROOT/'.scratch/rs-h38'
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/narrowphase'
CS=HERE/'bin/Release/net10.0/rs-narrowphase-oracle.dll'
BASELINE=HERE/'baseline/bin/Release/net10.0/baseline.dll'
RS=CRATE/'target/release/examples/narrowphase_oracle'
def env():
    e=os.environ.copy();e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];e['TMPDIR']='/tmp'
    e.setdefault('CARGO_HOME','/tmp/rs-h35-cargo');e.setdefault('NUGET_PACKAGES','/tmp/rs-h35-nuget');e.setdefault('NUGET_HTTP_CACHE_PATH','/tmp/rs-h35-nuget-http');e.setdefault('NUGET_FALLBACK_PACKAGES',str(Path.home()/'.nuget/packages'));e['DOTNET_TieredCompilation']='0';return e
def run(*args):
    r=subprocess.run(list(map(str,args)),cwd=ROOT,env=env(),capture_output=True)
    if r.returncode:
        sys.stderr.write(r.stdout.decode(errors='replace')+r.stderr.decode(errors='replace'));raise RuntimeError(f'{Path(args[0]).name} exited {r.returncode}')
    return r.stdout,r.stderr
def sha(x):return hashlib.sha256(x).hexdigest()
def clock():return run('date','-u','+%FT%TZ')[0].decode().strip()
def build():
    prepare.prepare()
    for p in [HERE/'rs-narrowphase-oracle.csproj',HERE/'baseline/baseline.csproj']:
        run('dotnet','build',p,'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
    run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','narrowphase_oracle')
def difference(expected,actual):
    aa=expected.decode().splitlines();bb=actual.decode().splitlines()
    for row,(x,y) in enumerate(zip(aa,bb)):
        if x==y:continue
        a=x.split('|');b=y.split('|');k=next((i for i,(v,w) in enumerate(zip(a,b)) if v!=w),min(len(a),len(b)))
        kind=a[2];field=f'column[{k}]';ulp=None
        if kind=='pair':
            field={3:'candidate',4:'I',5:'J',6:'found',7:'impactTime',8:'subShapeA',9:'subShapeB',**{10+i:f'{v}.{c}' for i,(v,c) in enumerate((v,c) for v in ['seedNormal','supportPointA','supportPointB'] for c in 'xyz')}}.get(k,field)
            if k==7 or k>=10:
                def ordered(v):
                    n=int(v,16);return (0x80000000-(n&0x7fffffff)) if n&0x80000000 else (0x80000000+n)
                if k<len(b):ulp=abs(ordered(a[k])-ordered(b[k]))
        return dict(step=int(a[0]),passName=a[1],kind=kind,pair=a[4:6] if kind=='pair' else None,field=field,ulp=ulp,row=row,expected=x,actual=y)
    return dict(field='rowCount',expected=len(aa),actual=len(bb))
def compare(script,name,binary=RS):
    path=SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs,stderr=run('dotnet',CS,path);rs,_=run(binary,path);base,_=run('dotnet',BASELINE,path)
    assert cs==base,('instrumentation changed decisions',name,difference(base,cs))
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError((name,difference(cs,rs)))
    return cs,stderr.decode().strip()
def owned_sources():
    paths=[p for p in HERE.rglob('*') if p.is_file() and not any(x in p.parts for x in ['bin','obj','__pycache__']) and p.suffix in ['.cs','.csproj','.rs','.py','.md','.c']]
    paths += [CRATE/'src/collision/narrowphase.rs',*sorted((CRATE/'src/collision/narrowphase').glob('*.rs')),ROOT/'tests/Allegiance.Server.Rust.Tests/narrowphase.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/narrowphase_alloc.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths) if p.exists()}
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--private',action='store_true');a=p.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True);receipt=dict(startedUtc=clock(),rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('narrowphase oracle: waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        if not a.no_build:build()
        receipt['observedCsharpSources']={str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in [ROOT/'src/Allegiance.Core/Collision/NarrowPhase.cs',ROOT/'src/Allegiance.Core/Collision/Collider.cs',ROOT/'src/Allegiance.Core/Collision/CollisionDetector.cs',ROOT/'src/Allegiance.Core/Collision/Vector3.cs']}
        scripts=corpus.scripts()
        livepath=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json'
        live=json.loads(livepath.read_text());live['mode']='live';live['expandedRadius']=corpus.bits(32);scripts['live']=live
        receipt['liveProvenance']=json.loads(livepath.with_name('live.provenance.json').read_text());receipt['observedLiveScriptSha256']=sha(livepath.read_bytes())
        for name,script in scripts.items():
            start=clock();blob,coverage=compare(script,name);rows=[r.split(b'|') for r in blob.splitlines()];pairs=[r for r in rows if r[2]==b'pair'];caches=[r for r in rows if r[2]==b'cache']
            packed=(json.dumps(script,separators=(',',':'))+'\n').encode()
            gold=FIXTURES/(name+'.trace.gz');sp=FIXTURES/(name+'.script.json.gz')
            if a.write:gold.write_bytes(gzip.compress(blob,mtime=0));sp.write_bytes(gzip.compress(packed,mtime=0))
            assert gzip.decompress(gold.read_bytes())==blob,name+' golden drift'
            assert gzip.decompress(sp.read_bytes())==packed,name+' script drift'
            row=dict(name=name,steps=len(script.get('steps',script.get('ticks',[]))),rows=len(rows),candidatePairs=len(pairs),hits=sum(r[6]==b'1' for r in pairs),sha256=sha(blob),pristineCoreSha256=sha(blob),coverage=coverage,geometricPairTests=sum(int(r[3]) for r in caches),startedUtc=start,endedUtc=clock())
            receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if a.private:
            from private import check_private
            receipt['private']=check_private()
        if a.negative_controls:
            from mutants import mutants
            receipt['negativeControls']=mutants()
        manifest=dict(schema='rs-h38-narrowphase/1',ownedSources=owned_sources(),goldens={p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'})
        if a.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((FIXTURES/'manifest.json').read_text())==manifest,'owned-source manifest drift'
    receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n');print('narrowphase oracle: exact raw bits; pristine Core decisions equal',flush=True)
if __name__=='__main__':main()
