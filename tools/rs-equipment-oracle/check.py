#!/usr/bin/env python3
"""Strict independent C#/Rust raw-bit equipment proof. Owns its .NET lock."""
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
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/equipment'
SCRATCH=ROOT/'.scratch/rs-h40'
CARGO=ROOT/'src/Allegiance.Server.Rust/Cargo.toml'
CS=HERE/'bin/Release/net10.0/rs-equipment-oracle.dll'
RS=ROOT/'src/Allegiance.Server.Rust/target/release/examples/equipment_oracle'
HEADER=['step','ship','outcome','mass','energy','ammo','fuel','shield','cloaking','cloakActive','cloakLevel',
        'abPower','abActive','stateM','reloadAmmo','reloadFuel','position.x','position.y','position.z',
        'velocity.x','velocity.y','velocity.z','partCount']
FLOAT_FIELDS={'mass','energy','fuel','shield','cloaking','cloakLevel','abPower','position.x','position.y',
              'position.z','velocity.x','velocity.y','velocity.z','mountedFraction','cloakLevelBits'}
TIME_FIELDS={'reloadAmmo','reloadFuel','timeLoaded','nextFire'}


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
    e.setdefault('CARGO_HOME','/tmp/rs-h40-cargo')
    return e


def build(e):
    run('dotnet','build',HERE/'rs-equipment-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false',env=e)
    run('cargo','build','--manifest-path',CARGO,'--locked','--release','--example','equipment_oracle',env=e)


def ulp(a,b):
    a,b=int(a,16),int(b,16)
    def ordered(x): return (~x&0xffffffff) if x&0x80000000 else (x|0x80000000)
    return abs(ordered(a)-ordered(b))


def field_name(j):
    if j<len(HEADER): return HEADER[j]
    k=j-23
    part,off=divmod(k,6)
    part_fields=['equipmentType','mountId','amount','mountedFraction','timeLoaded','fractionMounted']
    if off<6: return f'part[{part}].{part_fields[off]}'
    k=j-23-6*0
    # weapon rows follow the part rows; count parts from the row itself
    return f'weapon[{j}]'


def difference(expected,actual):
    a,b=expected.splitlines(),actual.splitlines()
    for k in range(min(len(a),len(b))):
        if a[k]==b[k]: continue
        aa,bb=a[k].decode().split('|'),b[k].decode().split('|')
        n=int(aa[22]) if len(aa)>22 else 0
        for j in range(min(len(aa),len(bb))):
            if aa[j]!=bb[j]:
                name=HEADER[j] if j<23 else (
                    f'part[{(j-23)//6}].{["equipmentType","mountId","amount","mountedFraction","timeLoaded","fractionMounted"][(j-23)%6]}'
                    if j-23<6*n else
                    f'weapon[{(j-23-6*n)//5}].{["active","nextFire","firingShot","firingBurst","eligible"][(j-23-6*n)%5]}')
                delta=ulp(aa[j],bb[j]) if (name in FLOAT_FIELDS or 'mountedFraction' in name or name.endswith('nextFire') or 'timeLoaded' in name) else None
                return dict(step=k,ship=aa[1],field=name,expected=aa[j],actual=bb[j],ulp=delta)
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
    paths+=list((ROOT/'src/Allegiance.Server.Rust/src/sim/equipment').glob('*.rs')) if (ROOT/'src/Allegiance.Server.Rust/src/sim/equipment').exists() else []
    paths+=[ROOT/'src/Allegiance.Server.Rust/src/sim/equipment.rs',
            ROOT/'tests/Allegiance.Server.Rust.Tests/equipment.rs',
            ROOT/'tests/Allegiance.Server.Rust.Tests/equipment_alloc.rs']
    return {str(p.relative_to(ROOT)):sha(p.read_bytes()) for p in sorted(paths) if p.exists()}


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--no-build',action='store_true')
    parser.add_argument('--core',type=Path)
    parser.add_argument('--negative-controls',action='store_true')
    args=parser.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True);FIXTURES.mkdir(parents=True,exist_ok=True)
    e=env();receipt={'observedCsharpSources':{str(p):sha((ROOT/p).read_bytes()) for p in [Path('src/Allegiance.Core/Sim/MountedPart.cs'),Path('src/Allegiance.Core/Sim/Ship.Equipment.cs'),Path('src/Allegiance.Core/Sim/Ship.cs'),Path('src/Allegiance.Core/Sim/Weapon.cs'),Path('src/Allegiance.Core/Sim/ShipControlState.cs'),Path('src/Allegiance.Core/Data/DataHullTypeIGC.cs'),Path('src/Allegiance.Core/Data/DataPartTypeIGC.cs')]},'startedUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip(),'rows':[]}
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
        live_script=corpus.live()
        data=compare(live_script,SCRATCH/'live.json',e)
        # Only the gzip golden is committed for the 10,800-row live tape
        # (evidence cap); corpus.live() regenerates the script deterministically.
        golden=FIXTURES/'live.trace.gz'
        if args.write:
            golden.write_bytes(gzip.compress(data,mtime=0))
        assert golden.exists() and gzip.decompress(golden.read_bytes())==data,'live golden drift'
        row=dict(name='live',steps=len(live_script['steps']),ticks=1200,sha256=sha(data))
        receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if args.core:
            started=time.monotonic()
            cs=run('dotnet',CS,args.core,'slots',env=e)
            rs=run(RS,args.core,'slots',env=e)
            assert cs==rs,'static-table slot layout drift'
            golden=FIXTURES/'slot-layouts.trace.gz'
            if args.write: golden.write_bytes(gzip.compress(cs,mtime=0))
            assert golden.exists() and gzip.decompress(golden.read_bytes())==cs,'slot-layout golden drift'
            hulls=sum(1 for l in cs.decode().splitlines() if l.startswith('hull|'))
            row=dict(name='slot-layouts',hulls=hulls,coreSha256=sha(args.core.read_bytes()),sha256=sha(cs),seconds=time.monotonic()-started)
            receipt['rows'].append(row);print(json.dumps(row),flush=True)
        if args.negative_controls:
            import mutants
            receipt['negativeControls']=mutants.check(e,corpus.scripted(),compare,difference,run)
        manifest={'schema':'rs-h40-equipment-goldens/1','ownedSources':owned_sources(),
                  'goldens':{p.name:sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name!='manifest.json'},
                  'header':HEADER}
        if args.write: (FIXTURES/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        assert json.loads((FIXTURES/'manifest.json').read_text())==manifest,'owned source/input/golden manifest drift'
    receipt['endedUtc']=run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip()
    (SCRATCH/'last-check.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('equipment oracle: all C#/Rust canonical bytes and owned source/golden hashes match',flush=True)


if __name__=='__main__':
    try:main()
    except subprocess.CalledProcessError as ex:
        sys.stderr.write(ex.stdout.decode(errors='replace')+ex.stderr.decode(errors='replace'));raise