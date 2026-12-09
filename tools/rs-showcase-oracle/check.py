#!/usr/bin/env python3
"""RS-H58 strict independent policy proof. Owns the .NET lock; no shared pins."""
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
SCRATCH=ROOT/'.scratch/rs-h58'
CRATE=ROOT/'src/Allegiance.Server.Rust'
CS=HERE/'bin/Release/net10.0/rs-showcase-oracle.dll'
RS=CRATE/'target/debug/examples/showcase_oracle'
GOLDENS=HERE/'goldens'
def env():
    e=os.environ.copy();e['TMPDIR']='/tmp';e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH']
    e.setdefault('CARGO_HOME','/tmp/rs-h52a-cargo')
    e.setdefault('NUGET_PACKAGES',str(SCRATCH/'nuget'))
    e.setdefault('NUGET_HTTP_CACHE_PATH',str(SCRATCH/'nuget-http'))
    e.setdefault('NUGET_FALLBACK_PACKAGES',str(Path.home()/'.nuget/packages'))
    e.setdefault('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork')
    return e
def run(*args, e=None, **kw):
    p=subprocess.run(list(map(str,args)),cwd=ROOT,env=e or env(),capture_output=True,**kw)
    if p.returncode:
        sys.stderr.write(p.stderr.decode()[-5000:]+p.stdout.decode()[-2500:]);raise RuntimeError(f'{Path(str(args[0])).name}: exit {p.returncode}')
    return p.stdout
def clock():return run('date','-u','+%FT%TZ').decode().strip()
def sha(b):return hashlib.sha256(b).hexdigest()
def build():
    run('dotnet','build',HERE/'rs-showcase-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false')
    run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','showcase_oracle')
def save(path,value):path.write_text(json.dumps(value,separators=(',',':'))+'\n')
def difference(a,b,path=''):
    numeric=lambda x:isinstance(x,(int,float)) and not isinstance(x,bool)
    if type(a) is not type(b) and not (numeric(a) and numeric(b)):
        return path,a,b
    if isinstance(a,dict):
        if a.keys()!=b.keys():return path+'.keys',sorted(a),sorted(b)
        for k in a:
            d=difference(a[k],b[k],path+'.'+k)
            if d:return d
    elif isinstance(a,list):
        if len(a)!=len(b):return path+'.length',len(a),len(b)
        for i,(x,y) in enumerate(zip(a,b)):
            d=difference(x,y,f'{path}[{i}]')
            if d:return d
    elif a!=b:return path,a,b
    return None
def fill_codec(rows):
    markers=[p for row in rows for p in row['packets'] if 'briefing' in p]
    if markers:
        path=SCRATCH/'codec-input.json';save(path,[p['briefing'] for p in markers])
        result=json.loads(run('dotnet',CS,'codec',path))
        assert len(result)==len(markers)
        for p,b in zip(markers,result):del p['briefing'];p['hex']=b
    return rows
def compare(tape,name,binary=RS):
    path=SCRATCH/(name+'.json');save(path,tape)
    cs=json.loads(run('dotnet',CS,'run',path));rs=fill_codec(json.loads(run(binary,path)))
    d=difference(cs,rs)
    if d:
        save(SCRATCH/'expected.json',cs);save(SCRATCH/'actual.json',rs)
        raise AssertionError(f'{name}: first difference {d}')
    assert json.loads(run('dotnet',CS,'run',path))==cs,'fresh pristine C# repeat drift'
    return cs
def sources():
    paths=[p for p in HERE.iterdir() if p.is_file() and p.suffix in ('.py','.rs','.cs','.csproj','.md')]
    paths+=list((CRATE/'src/rules/showcase').glob('*.rs'))+[CRATE/'src/rules/showcase.rs']
    paths+=[ROOT/'tests/Allegiance.Server.Rust.Tests'/n for n in ('showcase.rs','showcase_alloc.rs')]
    return {str(p.relative_to(ROOT)):sha(p.read_bytes())for p in sorted(paths)}
def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--write',action='store_true');parser.add_argument('--no-build',action='store_true');parser.add_argument('--live',action='store_true');parser.add_argument('--negative-controls',action='store_true');args=parser.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);GOLDENS.mkdir(exist_ok=True)
    receipt={'start':clock(),'runs':[]}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build:build()
        ap=SCRATCH/'auxiliary.json';save(ap,corpus.auxiliary())
        ac=json.loads(run('dotnet',CS,'aux',ap));ar=json.loads(run(RS,'aux',ap))
        assert ac==ar,f'auxiliary first difference {difference(ac,ar)}'
        ag=GOLDENS/'auxiliary.json'
        if args.write:save(ag,ac)
        assert ag.exists() and json.loads(ag.read_text())==ac,'auxiliary golden absent/drift'
        print(f"auxiliary: {len(ac['validations'])} validations / {len(ac['presets'])} skirmish profiles / {len(ac['maps'])} research maps / {ac['typeDraws']} exact type draws",flush=True)
        for name,tape in [('scripted',corpus.scripted())]+([('live',corpus.live())]if args.live else []):
            start=clock();path=SCRATCH/(name+'-bare.json');save(path,tape)
            live_facts=json.loads(run('dotnet',CS,'facts',path));fp=GOLDENS/(name+'-facts.json')
            if args.write:save(fp,live_facts)
            assert fp.exists() and json.loads(fp.read_text())==live_facts,f'{name}: frozen boot facts absent/drift'
            for test,facts in zip(tape['cases'],json.loads(fp.read_text())):test['facts']=facts
            rows=compare(tape,name)
            if name=='live':
                import live
                rows=live.compose(tape,rows,write=args.write)
            data=(json.dumps(rows,sort_keys=True,separators=(',',':'))+'\n').encode();gp=GOLDENS/(name+'.json.gz')
            if args.write:gp.write_bytes(gzip.compress(data,mtime=0))
            assert gp.exists() and gzip.decompress(gp.read_bytes())==data,f'{name}: golden absent/drift'
            item=dict(name=name,start=start,end=clock(),cases=len(tape['cases']),steps=len(rows),packets=sum(len(r.get('packets',[]))for r in rows),sha256=sha(data))
            receipt['runs'].append(item);print(json.dumps(item),flush=True)
        if args.negative_controls:
            import mutants
            receipt['negativeControls']=mutants.check(tape)
        manifest={'schema':'rs-h58-showcase/1','ownedSources':sources(),'goldens':{p.name:sha(p.read_bytes())for p in sorted(GOLDENS.iterdir())if p.name!='manifest.json'}}
        mp=GOLDENS/'manifest.json'
        if args.write:save(mp,manifest)
        assert mp.exists() and json.loads(mp.read_text())==manifest,'owned sources/goldens manifest drift'
    receipt['end']=clock();save(SCRATCH/'last-check.json',receipt)
    print('showcase oracle: production C# == Rust; raw frames, injected clocks, briefing views, income and draws; pristine repeat equal',flush=True)
if __name__=='__main__':main()
