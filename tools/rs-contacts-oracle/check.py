#!/usr/bin/env python3
"""Original C# contact resolvers versus Rust; bit-exact ordered transcripts."""
import argparse, fcntl, gzip, hashlib, json, os, subprocess, sys
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
CRATE=ROOT/'src/Allegiance.Server.Rust'
SCRATCH=ROOT/'.scratch/rs-h39'
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/contacts'
CS=HERE/'bin/Release/net10.0/rs-oracle-runner.dll'
BASELINE=HERE/'baseline/bin/Release/net10.0/rs-oracle-runner.dll'
RS=CRATE/'target/release/examples/contacts_oracle'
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
    import prepare
    prepare.prepare()
    for project in [HERE/'rs-contacts-oracle.csproj',HERE/'baseline/baseline.csproj']:
        run('dotnet','build',project,'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
    run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','contacts_oracle')
def difference(expected,actual):
    aa=expected.decode().splitlines();bb=actual.decode().splitlines()
    for row,(x,y) in enumerate(zip(aa,bb)):
        if x==y:continue
        a=x.split('|');b=y.split('|');k=next((i for i,(v,w) in enumerate(zip(a,b)) if v!=w),min(len(a),len(b)))
        field={2:'kind',3:'pair.A',4:'pair.B',5:'time',6:'relativeTime',**{7+i:f'{v}.{c}' for i,(v,c) in enumerate((v,c) for v in ['normal','positionA','positionB','velocityA','velocityB'] for c in 'xyz')},22:'amountA',23:'amountB'}.get(k,f'column[{k}]')
        if a[2]=='separate':field={**{3+i:f'{v}.{c}' for i,(v,c) in enumerate((v,c) for v in ['positionA','positionB','normal'] for c in 'xyz')},12:'randomDraws'}.get(k,field)
        if a[2]=='state':field='position.'+'xyz'[k-4] if 4<=k<=6 else ('velocity.'+'xyz'[k-7] if 7<=k<=9 else field)
        return dict(tick=int(a[0]),scene=a[1],pair=a[3:5] if a[2]!='state' else [a[3]],field=field,row=row,expected=x,actual=y)
    row=aa[min(len(aa),len(bb))].split('|') if len(aa)>len(bb) else bb[len(aa)].split('|')
    return dict(tick=int(row[0]),scene=row[1],pair=row[3:5],field='rowCount',expected=len(aa),actual=len(bb))
def control(blob):return b''.join(row+b'\n' for row in blob.splitlines() if b'|control|' in row or b'|state|' in row or b'|separate|' in row)
def compare(script,name,binary=RS):
    path=SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs,stderr=run('dotnet',CS,path);rs,_=run(binary,path);base,_=run('dotnet',BASELINE,path)
    assert control(cs)==base,('instrumentation changed decisions',name,difference(base,control(cs)))
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError((name,difference(cs,rs)))
    return cs,stderr.decode().strip()
def owned_sources():
    paths=[p for p in HERE.rglob('*') if p.is_file() and not any(x in p.parts for x in ['bin','obj','__pycache__']) and p.suffix in ['.cs','.csproj','.rs','.py','.md','.c']]
    paths += [CRATE/'src/collision/contacts.rs',*sorted((CRATE/'src/collision/contacts').glob('*.rs')),ROOT/'tests/Allegiance.Server.Rust.Tests/contacts.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/contacts_alloc.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths) if p.exists()}
def main():
    import corpus
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');p.add_argument('--no-live',action='store_true');a=p.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True);receipt=dict(startedUtc=clock(),rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('contacts oracle: waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        if not a.no_build:build()
        receipt['observedCsharpSources']={str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in [ROOT/'src/Allegiance.Core/Collision/Separate.cs',ROOT/'src/Allegiance.Core/Collision/CollisionQueue.cs',ROOT/'src/Allegiance.Core/Model/Sector.cs',ROOT/'src/Allegiance.Core/Model/Sector.TickOrder.cs']}
        scripts=corpus.scripts()
        if not a.no_live:
            livepath=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json'
            for radius in [None,32]:
                live=json.loads(livepath.read_text());live['mode']='live'
                if radius:live['expandedRadius']=corpus.bits(radius)
                scripts['live' if radius is None else 'live-radius32']=live
            import copy
            active=copy.deepcopy(scripts['live-radius32'])
            active['contactHp']=corpus.bits(1000);active['contactSide']=0
            active['walls']=[dict(corpus.body(900,p=(120,-40,330),r=16,kind='asteroid'),sector=0),dict(corpus.body(901,p=(120,-40,330),r=16,kind='station'),sector=1)]
            scripts['live-contacts']=active
            receipt['liveProvenance']=json.loads(livepath.with_name('live.provenance.json').read_text());receipt['observedLiveScriptSha256']=sha(livepath.read_bytes())
        for name,script in scripts.items():
            start=clock();blob,coverage=compare(script,name);rows=[r.split(b'|') for r in blob.splitlines()]
            packed=(json.dumps(script,separators=(',',':'))+'\n').encode()
            gold=FIXTURES/(name+'.trace.gz');sp=FIXTURES/(name+'.script.json.gz')
            if a.write:gold.write_bytes(gzip.compress(blob,mtime=0));sp.write_bytes(gzip.compress(packed,mtime=0))
            assert gzip.decompress(gold.read_bytes())==blob,name+' golden drift'
            assert gzip.decompress(sp.read_bytes())==packed,name+' script drift'
            row=dict(name=name,steps=len(script.get('steps',script.get('ticks',[]))),rows=len(rows),contacts=sum(r[2]==b'contact' for r in rows),resolved=sum(r[2]==b'resolved' for r in rows),sha256=sha(blob),pristineCoreControlSha256=sha(control(blob)),startedUtc=start,endedUtc=clock())
            if name=='live-contacts':assert row['resolved']>0,'controlled live proof must resolve body contacts'
            receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if a.negative_controls:
            from mutants import mutants
            receipt['negativeControls']=mutants()
        manifest=dict(schema='rs-h39-contacts/1',ownedSources=owned_sources(),goldens={p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'})
        if a.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((FIXTURES/'manifest.json').read_text())==manifest,'owned-source manifest drift'
    receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n');print('contacts oracle: exact raw bits; pristine Core controls equal',flush=True)
if __name__=='__main__':main()
