#!/usr/bin/env python3
"""Independent C#/Rust stage/clock proof; takes its own shared .NET lock."""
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
SCRATCH=ROOT/'.scratch/rs-h36'
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/stages'
CRATE=ROOT/'src/Allegiance.Server.Rust'
CS=HERE/'bin/Release/net10.0/rs-stage-oracle.dll'
RS=CRATE/'target/release/examples/stage_oracle'


def env():
    e=os.environ.copy()
    e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH']
    e.setdefault('CARGO_HOME','/tmp/rs-h35-cargo')
    e.setdefault('NUGET_PACKAGES','/tmp/rs-h35-nuget')
    e.setdefault('NUGET_HTTP_CACHE_PATH','/tmp/rs-h35-nuget-http')
    e.setdefault('NUGET_FALLBACK_PACKAGES',str(Path.home()/'.nuget/packages'))
    e['DOTNET_TieredCompilation']='0';e['TMPDIR']='/tmp'
    return e


def run(*args,**kw):
    r=subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,env=env(),**kw)
    if r.returncode:
        sys.stderr.write(r.stdout.decode(errors='replace')+r.stderr.decode(errors='replace'))
        raise RuntimeError(f'{args[0]} exited {r.returncode}')
    return r.stdout


def sha(data):return hashlib.sha256(data).hexdigest()
def clock():return run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip()


def difference(a,b):
    aa,bb=a.splitlines(),b.splitlines()
    for i,(x,y) in enumerate(zip(aa,bb)):
        if x!=y:
            f=x.decode().split('|');g=y.decode().split('|')
            return dict(row=i,tick=int(f[0]),stage=f[1],sector=int(f[2]),object=int(f[3]),
                        expected=x.decode(),actual=y.decode(),field=next((k for k,(x,y) in enumerate(zip(f,g)) if x!=y),-1))
    return dict(row=min(len(aa),len(bb)),error='row count',expected=len(aa),actual=len(bb))


def compare(script,name,binary=RS):
    path=SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs=run('dotnet',CS,path);rs=run(binary,path)
    if cs!=rs:
        (SCRATCH/'expected.trace').write_bytes(cs);(SCRATCH/'actual.trace').write_bytes(rs)
        raise AssertionError(json.dumps(difference(cs,rs)))
    return cs


def build():
    prepare.prepare()
    run('dotnet','build',HERE/'rs-stage-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
    run('dotnet','build',HERE/'baseline/baseline.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
    run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','stage_oracle')


def owned_sources():
    paths=[p for p in HERE.iterdir() if p.is_file() and p.suffix in ['.py','.cs','.rs','.csproj','.md','.c']]
    paths += [HERE/'baseline/baseline.csproj',HERE/'core/core.csproj']
    paths += [CRATE/'src/sim/stages.rs',*sorted((CRATE/'src/sim/stages').glob('*.rs')),
              ROOT/'tests/Allegiance.Server.Rust.Tests/stages.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/stages_alloc.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths)}


def mutants(script):
    source=(CRATE/'src/sim/stages.rs').read_text()
    # Match formatted source too; anchors are exact and fail closed.
    old='["combat", "asteroidCollisions", "shipCollisions", "stationCollisions"]'
    if old not in source:
        old='[\n                "combat",\n                "asteroidCollisions",\n                "shipCollisions",\n                "stationCollisions",\n            ]'
    cases=[('swapped-combat-asteroid',old,old.replace('"combat"','"PLACEHOLDER"').replace('"asteroidCollisions"','"combat"').replace('"PLACEHOLDER"','"asteroidCollisions"'))]
    old='if !self.sectors[si].contains(h) { continue; }'
    if old not in source:old='if !self.sectors[si].contains(h) {\n                    continue;\n                }'
    # Both walks use this guard; eliminating both is still a real omitted check.
    cases.append(('missing-membership-recheck',old,''))
    expected=compare(script,'mutant-input');rows=[]
    for name,old,new in cases:
        assert old in source,('mutation anchor',name)
        crate=SCRATCH/'mutants'/name;(crate/'sim/stages').mkdir(parents=True,exist_ok=True)
        (crate/'sim/stages.rs').write_text(source.replace(old,new))
        (crate/'sim/stages/tidi.rs').write_bytes((CRATE/'src/sim/stages/tidi.rs').read_bytes())
        (crate/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use allegiance_server::{data,world};\npub mod sim { pub use allegiance_server::sim::motion; pub mod stages; }\n')
        (crate/'driver.rs').write_text((HERE/'driver.rs').read_text().replace('use allegiance_server::{','use stage_mutant::{'))
        (crate/'main.rs').write_bytes((HERE/'main.rs').read_bytes())
        (crate/'Cargo.toml').write_text(f'''[workspace]
[package]
name="stage-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="stage-mutant"
path="main.rs"
[dependencies]
allegiance-server={{path="{CRATE}"}}
serde_json={{version="=1.0.154",default-features=false,features=["std","raw_value"]}}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
''')
        run('cargo','build','--offline','--manifest-path',crate/'Cargo.toml','--release')
        actual=run(crate/'target/release/stage-mutant',SCRATCH/'mutant-input.json')
        assert actual!=expected,('mutant survived',name)
        row=dict(name=name,**difference(expected,actual));rows.append(row)
        print('caught compiled mutant: '+json.dumps(row),flush=True)
    return rows


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true');parser.add_argument('--no-build',action='store_true')
    parser.add_argument('--negative-controls',action='store_true')
    args=parser.parse_args();SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True)
    receipt=dict(startedUtc=clock(),rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('stage oracle: waiting for shared .NET test lock',flush=True)
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build:build()
        receipt['observedCsharpSources']={str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in [ROOT/'src/Allegiance.Core/Model/Sector.cs',ROOT/'src/Allegiance.Core/Model/Sector.Scratch.cs',ROOT/'src/Allegiance.Core/Model/Mission.cs',ROOT/'src/Allegiance.Core/Sim/Ship.TickOrder.cs',ROOT/'src/Allegiance.Core/Sim/Ship.cs',ROOT/'src/Allegiance.Core/Sim/TimeDilationController.cs']}
        scripts=corpus.scripts()
        if (FIXTURES/'live.script.json').exists():scripts['live']=json.loads((FIXTURES/'live.script.json').read_text())
        for name,script in scripts.items():
            started=clock();data=compare(script,name);gold=FIXTURES/(name+'.trace.gz');sp=FIXTURES/(name+'.script.json')
            packed=(json.dumps(script,separators=(',',':'))+'\n').encode()
            if args.write:
                gold.write_bytes(gzip.compress(data,mtime=0));sp.write_bytes(packed)
            assert gold.exists() and gzip.decompress(gold.read_bytes())==data, name+' golden drift: deliberate --write required'
            assert sp.read_bytes()==packed,name+' script drift'
            row=dict(name=name,ticks=len(script['ticks']),rows=len(data.splitlines()),sha256=sha(data),startedUtc=started,endedUtc=clock())
            receipt['rows'].append(row);print(json.dumps(row),flush=True)
        digests={row['name']:dict(sha256=row['sha256'],rows=row['rows'],ticks=row['ticks']) for row in receipt['rows']}
        digest_path=FIXTURES/'digests.json'
        if args.write:digest_path.write_text(json.dumps(digests,indent=2)+'\n')
        assert json.loads(digest_path.read_text())==digests,'canonical digest drift'
        if 'live' in scripts:
            variants={}
            for native in [False,True]:
                for queue in [False,True]:
                    name=f'live-{int(native)}-{int(queue)}'
                    script=dict(scripts['live'],native=native,queue=queue)
                    started=clock();data=compare(script,name)
                    row=dict(ticks=len(script['ticks']),rows=len(data.splitlines()),sha256=sha(data))
                    variants[name]=row
                    print(json.dumps(dict(name=name,startedUtc=started,endedUtc=clock(),**row)),flush=True)
            variants_path=FIXTURES/'live.variants.json'
            if args.write:variants_path.write_text(json.dumps(variants,indent=2)+'\n')
            assert json.loads(variants_path.read_text())==variants,'live flag variant digest drift'
            receipt['liveVariants']=variants
            path=SCRATCH/'live.json'
            baseline=run('dotnet',HERE/'baseline/bin/Release/net10.0/rs-oracle-runner.dll',path)
            instrumented=run('dotnet',CS,path)
            state=lambda blob:b'\n'.join(row for row in blob.splitlines() if row.split(b'|')[1] in [b'clock',b'sectorState',b'state'])
            assert state(baseline)==state(instrumented),'instrumentation changed live motion or clock state'
            receipt['pristineCoreControl']=dict(rows=len(state(baseline).splitlines()),sha256=sha(state(baseline)))
            print('pristine production Core: all live motion/clock/sector state bytes equal instrumented Core',flush=True)
        if args.negative_controls:receipt['negativeControls']=mutants(scripts['order-0-0'])
        manifest=dict(schema='rs-h36-stage-goldens/1',ownedSources=owned_sources(),
                      goldens={p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'})
        if args.write:(FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((FIXTURES/'manifest.json').read_text())==manifest,'owned source/input/golden manifest drift'
    receipt['endedUtc']=clock();(SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('stage oracle: all independent C#/Rust stage, clock and motion bytes match',flush=True)

if __name__=='__main__':main()
