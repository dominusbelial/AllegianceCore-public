#!/usr/bin/env python3
"""Fresh C#/Rust exact broadphase proof; takes its own shared .NET lock."""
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
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/broadphase'
SCRATCH=ROOT/'.scratch/rs-h37'
CS=HERE/'bin/Release/net10.0/rs-broadphase-oracle.dll'
BASELINE=HERE/'baseline/bin/Release/net10.0/baseline.dll'
RS=CRATE/'target/release/examples/broadphase_oracle'

def env():
    e=os.environ.copy();e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH']
    e.setdefault('CARGO_HOME','/tmp/rs-h35-cargo');e.setdefault('NUGET_PACKAGES','/tmp/rs-h35-nuget')
    e.setdefault('NUGET_HTTP_CACHE_PATH','/tmp/rs-h35-nuget-http');e.setdefault('NUGET_FALLBACK_PACKAGES',str(Path.home()/'.nuget/packages'))
    e['DOTNET_TieredCompilation']='0';e['TMPDIR']='/tmp';return e

def run(*args,**kw):
    r=subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,env=env(),**kw)
    if r.returncode:
        sys.stderr.write(r.stdout.decode(errors='replace')+r.stderr.decode(errors='replace'))
        raise RuntimeError(f'{args[0]} exited {r.returncode}')
    return r.stdout

def sha(v):return hashlib.sha256(v).hexdigest()
def clock():return run('date','-u','+%FT%TZ').decode().strip()
def build():
    prepare.prepare()
    for project in [HERE/'rs-broadphase-oracle.csproj',HERE/'baseline/baseline.csproj']:
        run('dotnet','build',project,'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
    run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--release','--locked','--example','broadphase_oracle')

def difference(a,b):
    aa,bb=a.splitlines(),b.splitlines()
    for row,(x,y) in enumerate(zip(aa,bb)):
        if x==y:continue
        f=x.decode().split('|');g=y.decode().split('|');field=next((k for k,(a,b) in enumerate(zip(f,g)) if a!=b),min(len(f),len(g)))
        kind=f[2];name=f'column[{field}]'
        if kind in ['pair','brute']:name={4:'I',5:'J'}.get(field,name)
        elif kind=='summary':name={3:'colliderCount',4:'candidateCount',5:'unfilteredCount',6:'algorithm',7:'axis',8:'covering',9:'enabled',10:'bruteCount'}.get(field,name)
        elif kind=='collider':
            names=['ordinal','identity','kind','category','mask','static','originalRadius','desiredRadius','scale','effectiveRadius']+[f'ellipse.{k}' for k in 'xyz']+[f'{label}.{k}' for label in ['position','velocity','start','stop','min','max'] for k in 'xyz']+['trueShape','shape']+[f'orientation.{r}{c}' for r in range(3) for c in range(3)]+['hulls']
            if field>=3 and field-3<len(names):name=names[field-3]
        return dict(step=int(f[0]),passName=f[1],rowKind=kind,pairIndex=int(f[3]) if kind in ['pair','brute'] else None,field=name,row=row,expected=x.decode(),actual=y.decode())
    return dict(row=min(len(aa),len(bb)),field='rowCount',expected=len(aa),actual=len(bb))

def compare(script,name,binary=RS,pristine=False):
    path=SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs=run('dotnet',CS,path);rs=run(binary,path)
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError(json.dumps(difference(cs,rs)))
    control=None
    if pristine:
        if script['mode']=='formation':
            a=run('dotnet',CS,path,'control');b=run('dotnet',BASELINE,path,'control')
        else:a=cs;b=run('dotnet',BASELINE,path)
        assert a==b,('pristine Core divergence',name,difference(a,b))
        control=dict(rows=len(a.splitlines()),sha256=sha(a))
    return cs,control

def brute_differences(blob):
    pairs={};brute={}
    for row in blob.decode().splitlines():
        f=row.split('|');key=(int(f[0]),f[1]);pairs.setdefault(key,[]);brute.setdefault(key,[])
        if f[2]=='pair':pairs[key].append(tuple(map(int,f[4:6])))
        if f[2]=='brute':brute[key].append(tuple(map(int,f[4:6])))
    return [dict(step=k[0],passName=k[1],missing=sorted(set(brute[k])-set(pairs[k])),extra=sorted(set(pairs[k])-set(brute[k]))) for k in pairs if pairs[k]!=brute[k]]

def owned_sources():
    paths=[p for p in HERE.rglob('*') if p.is_file() and not any(x in p.parts for x in ['bin','obj','__pycache__']) and p.suffix in ['.py','.cs','.rs','.csproj','.md','.c']]
    paths += [CRATE/'src/collision/broadphase.rs',*sorted((CRATE/'src/collision/broadphase').glob('*.rs')),ROOT/'tests/Allegiance.Server.Rust.Tests/broadphase.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/broadphase_alloc.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths)}

def mutants():
    source=(CRATE/'src/collision/broadphase.rs').read_text()
    script=dict(mode='colliders',hulls=[],steps=[corpus.direct([corpus.collider(1,'ship'),corpus.collider(2,'projectile'),corpus.collider(3,'probe'),corpus.collider(4,'mine'),corpus.collider(5,position=(50,0,0)),corpus.collider(6,position=(100,0,0))],'combat')])
    expected,_=compare(script,'negative-input');rows=[]
    cases=[('swapped-pair-order','self.pairs.sort_unstable();','self.pairs.sort_unstable_by(|a, b| b.cmp(a));'),
           ('dropped-category-filter','filter.accepts(a, b)','{ let _ = (a, b, filter); true }')]
    for name,old,new in cases:
        assert source.count(old)==1,(name,'mutation anchor')
        crate=SCRATCH/'mutants'/name;(crate/'collision/broadphase').mkdir(parents=True,exist_ok=True)
        (crate/'collision/broadphase.rs').write_text(source.replace(old,new))
        for path in (CRATE/'src/collision/broadphase').glob('*.rs'):(crate/'collision/broadphase'/path.name).write_bytes(path.read_bytes())
        (crate/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,sim};\npub mod collision { pub mod broadphase; }\n')
        for path in HERE.glob('*.rs'):(crate/path.name).write_text(path.read_text().replace('allegiance_server::','broadphase_mutant::'))
        (crate/'Cargo.toml').write_text(f'''[workspace]
[package]
name="broadphase-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="broadphase-mutant"
path="main.rs"
[dependencies]
allegiance-server={{path="{CRATE}"}}
serde_json={{version="=1.0.157",default-features=false,features=["std","raw_value"]}}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
''')
        run('cargo','build','--offline','--manifest-path',crate/'Cargo.toml','--release')
        actual=run(crate/'target/release/broadphase-mutant',SCRATCH/'negative-input.json')
        assert actual!=expected,('mutant survived',name)
        # Report the first actual pair divergence even if the summary count
        # detects a dropped filter earlier. Both diagnostics are retained.
        pair_rows=lambda b:b'\n'.join(r for r in b.splitlines() if b'|pair|' in r)
        row=dict(name=name,firstDifference=difference(expected,actual),pairDifference=difference(pair_rows(expected),pair_rows(actual)))
        rows.append(row);print('caught compiled mutant: '+json.dumps(row),flush=True)
    return rows

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--random-scenes',type=int,default=256);p.add_argument('--seed',type=int,default=370037);args=p.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True)
    receipt=dict(startedUtc=clock(),rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('broadphase oracle: waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build:build()
        receipt['observedCsharpSources']={str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in [ROOT/'src/Allegiance.Core/Model/Sector.cs',ROOT/'src/Allegiance.Core/Model/Sector.TickOrder.cs',ROOT/'src/Allegiance.Core/Collision/Collider.cs',ROOT/'src/Allegiance.Core/Collision/BroadPhase.cs',ROOT/'src/Allegiance.Core/Collision/CollisionDetector.cs']}
        scripts=corpus.scripts();scripts['random']=corpus.random_scene(args.seed,args.random_scenes)
        live_path=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json'
        receipt['liveProvenance']=json.loads((live_path.parent/'live.provenance.json').read_text())
        receipt['observedLiveScriptSha256']=sha(live_path.read_bytes())
        live=json.loads(live_path.read_text());live['mode']='live';live['expandedRadius']=corpus.bits(32.0);scripts['live']=live
        for name,script in scripts.items():
            started=clock();blob,control=compare(script,name,pristine=True);misses=brute_differences(blob)
            # Pathological C# behavior is recorded, never silently tolerated on
            # finite nonnegative-radius random/normal scenes.
            expected_pathologies={
                'formation':[(12,'asteroid',[(0,2)]),(12,'ship',[(0,1)]),(12,'station',[(0,2)]),(12,'native',[(0,1),(0,2),(0,3),(0,4)])],
                'nonfinite-policy':[(0,'all',[(0,1),(0,2),(0,3),(0,4)]),(1,'all',[(0,1),(0,2),(0,3),(0,4)]),(16,'all',[(0,1)])]+[(step,'all',[(0,1),(0,2)]) for step in [19,20,22,23,25,26,28,29]],
            }
            observed=[(r['step'],r['passName'],[tuple(p) for p in r['extra']]) for r in misses]
            assert not any(r['missing'] for r in misses),(name,'C# missing pair',misses)
            assert observed==expected_pathologies.get(name,[]),(name,'new C# pathology',misses)
            gold=FIXTURES/(name+'.trace.gz');sp=FIXTURES/(name+'.script.json.gz');packed=(json.dumps(script,separators=(',',':'))+'\n').encode()
            if args.write:
                if name!='random':gold.write_bytes(gzip.compress(blob,mtime=0))
                else:gold.unlink(missing_ok=True) # random retains its canonical digest, not a redundant 1.4 MB trace
                sp.write_bytes(gzip.compress(packed,mtime=0))
                (FIXTURES/(name+'.script.json')).unlink(missing_ok=True)
            if name!='random':assert gzip.decompress(gold.read_bytes())==blob,name+' golden drift; deliberate --write required'
            assert gzip.decompress(sp.read_bytes())==packed,name+' script drift'
            summaries=[r.split(b'|') for r in blob.splitlines() if b'|summary|' in r]
            row=dict(name=name,steps=len(script.get('steps',script.get('ticks',[]))),detectionCalls=len(summaries),rows=len(blob.splitlines()),sha256=sha(blob),
                candidatePairs=sum(int(r[4]) for r in summaries),algorithms={mode:sum(r[6].decode()==mode for r in summaries) for mode in ['empty','sparse','dense']},bruteDifferences=misses,pristineCoreControl=control,startedUtc=started,endedUtc=clock())
            if name=='live':
                row['streams']={}
                for prefix in ['native.','radius32.']:
                    selected=[r for r in blob.splitlines() if r.split(b'|')[1].decode().startswith(prefix)]
                    summaries_stream=[r.split(b'|') for r in selected if b'|summary|' in r]
                    row['streams'][prefix]=dict(rows=len(selected),sha256=sha(b'\n'.join(selected)+b'\n'),detectionCalls=len(summaries_stream),candidatePairs=sum(int(r[4]) for r in summaries_stream))
            receipt['rows'].append(row);print(json.dumps(row),flush=True)
        digests={r['name']:{k:r[k] for k in ['sha256','rows','steps','detectionCalls']} for r in receipt['rows']}
        dp=FIXTURES/'digests.json'
        if args.write:dp.write_text(json.dumps(digests,indent=2)+'\n')
        assert json.loads(dp.read_text())==digests,'digest drift'
        if args.negative_controls:receipt['negativeControls']=mutants()
        manifest=dict(schema='rs-h37-broadphase-goldens/1',ownedSources=owned_sources(),goldens={p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'})
        if args.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((FIXTURES/'manifest.json').read_text())==manifest,'owned source/input/golden manifest drift'
    receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('broadphase oracle: exact C#/Rust pairs, counts and collider raw bits; pristine Core controls match',flush=True)
if __name__=='__main__':main()
