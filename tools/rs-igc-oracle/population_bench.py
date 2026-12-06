#!/usr/bin/env python3
"""RS-H23 report-only population time and allocations, all families/maps.txt.
Build Release oracle and Rust examples first. Independent full bytes are checked
before timing. Topology, assembly, miners, IO, JSON and recording are excluded
from phase regions; --population-bench remains available for whole boot timing.
"""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import statistics
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]
RUST = ROOT/'src/Allegiance.Server.Rust/target/release/examples/population'
ORACLE = ROOT/'tools/rs-igc-oracle/bin/Release/net10.0/rs-igc-oracle.dll'
FIXTURES = ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/population'
NAMES = ['SingleRing','DoubleRing','PinWheel','DiamondRing','SnowFlake','SplitBase',
         'Brawl','BigRing','HiLo','HiHigher','Star','InsideOut','Grid','EastWest','LargeSplit']


def run(*args, env=None):
    return subprocess.run(list(map(str,args)), cwd=ROOT, env=env,
                          check=True,capture_output=True,text=True)


def now():
    return run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip()


def verify_release():
    cases=json.loads((FIXTURES/'cases.json').read_text())
    with tempfile.TemporaryFile() as a,tempfile.TemporaryFile() as b:
        subprocess.run(['dotnet',str(ORACLE),'population-stream',str(FIXTURES/'core.bin'),str(FIXTURES/'map.bin'),str(FIXTURES/'cases.json')],cwd=ROOT,check=True,stdout=a,stderr=subprocess.PIPE)
        subprocess.run([str(RUST),'population-stream',str(FIXTURES/'core.bin'),str(FIXTURES/'map.bin'),str(FIXTURES/'cases.json')],cwd=ROOT,check=True,stdout=b,stderr=subprocess.PIPE)
        a.seek(0);b.seek(0)
        for case in cases:
            ha,hb=a.read(4),b.read(4)
            if min(len(ha),len(hb))!=4:raise RuntimeError(case['name']+': Release frame missing')
            va,vb=a.read(int.from_bytes(ha,'little')),b.read(int.from_bytes(hb,'little'))
            if va!=vb or hashlib.sha256(va).hexdigest()!=case['sha256']:raise RuntimeError(case['name']+': Release bytes differ')
        if a.read() or b.read():raise RuntimeError('extra Release frames')
    return len(cases)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',required=True,type=Path)
    parser.add_argument('--samples',type=int,default=7)
    parser.add_argument('--iterations',type=int,default=200)
    args=parser.parse_args()
    if min(args.samples,args.iterations)<1:parser.error('samples/iterations must be positive')
    shim=ROOT/'.scratch/h23-allocations.so'
    run('gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',ROOT/'tools/rs-igc-oracle/allocations.c','-o',shim)
    receipt={'schema':'rs-h23-population-performance/1','startedUtc':now(),
             'host':{'machine':platform.machine(),'libc':platform.libc_ver(),'cpu':next(line.split(':',1)[1].strip() for line in Path('/proc/cpuinfo').read_text().splitlines() if line.startswith('model name')),'affinityCpus':len(os.sched_getaffinity(0))},
             'binaries':{str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest() for p in (RUST,ORACLE)},
             'toolchains':{'rustc':run('rustc','+1.95.0','-V').stdout.strip(),'dotnet':run('dotnet','--version').stdout.strip()},
             'samples':args.samples,'iterations':args.iterations,'warmups':100,
             'scope':'static generated population + runtime population; topology and mission assembly excluded; no debug/unlock/miners/IO/JSON/recording; C# reflection included in static region',
             'allocationMeasure':'Rust external glibc requests/bytes inside safe IO markers; C# GC.GetAllocatedBytesForCurrentThread inside the same phase boundaries',
             'families':[],'private':{'status':'private corpus missing','rows':[]}}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock,tempfile.TemporaryDirectory(prefix='rs-h23-perf-') as temp:
        fcntl.flock(lock,fcntl.LOCK_EX)
        receipt['releaseEqualityCases']=verify_release()
        receipt['measurementStartedUtc']=now()
        options_path=Path(temp)/'options.json'
        def measure(core,map_path,options):
            options_path.write_text(json.dumps(options))
            command=['population-phase-bench',core,map_path,options_path,args.iterations]
            rust,csharp,managed=[],[],[]
            for _ in range(args.samples):
                rust.append(json.loads(run(RUST,*command).stdout))
                env=os.environ.copy();env['DOTNET_TieredCompilation']='0'
                csharp.append(json.loads(run('dotnet',ORACLE,*command,env=env).stdout))
                managed.append(csharp[-1]['managedBytesPerPopulation'])
            env=os.environ.copy();env['LD_PRELOAD']=str(shim)
            allocated=run(RUST,*command,env=env)
            match=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',allocated.stderr)
            if not match:raise RuntimeError('phase allocation meter did not observe safe IO markers')
            calls,requested=(int(v) for v in match.groups())
            if calls % args.iterations or requested % args.iterations:
                raise RuntimeError("nonintegral per-iteration phase allocation counts")
            return {'rustSamples':rust,'csharpSamples':csharp,'rustMedianNs':statistics.median(r['nsPerPopulation'] for r in rust),'csharpMedianNs':statistics.median(r['nsPerPopulation'] for r in csharp),'rustAllocationCalls':calls/args.iterations,'rustRequestedBytes':requested/args.iterations,'csharpManagedBytes':statistics.median(managed)}
        for name in NAMES:
            teams=2 if name=='EastWest' else 4
            options={'generated':True,'missionSeed':42,'spawnCount':0,'game':{'name':'benchmark','teams':teams,'civIds':[i%3 for i in range(teams)],'sideNames':['Side'+str(i) for i in range(teams)],'goals':{'flags':10,'artifacts':10,'conquestPercentage':100,'territoryPercentage':70},'mapGen':{'type':name,'mapSize':1,'seed':42,'playerSectorTreasures':2,'neutralSectorTreasures':4}}}
            row={'family':name,'teams':teams,'mapSize':1,'seed':42,**measure(FIXTURES/'core.bin',FIXTURES/'map.bin',options)}
            receipt['families'].append(row)
            print(f"{name}: Rust {row['rustMedianNs']/1000:.3f} us; C# {row['csharpMedianNs']/1000:.3f} us",flush=True)
        art=os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if art and (Path(art)/'PCore001.igc').is_file():
            art=Path(art)
            catalog=json.loads(run('dotnet',ORACLE,'boot-catalog',art).stdout)
            civs=json.loads(run('dotnet',ORACLE,'boot-civs',art/'PCore001.igc').stdout)
            receipt['private']['status']='checked'
            for entry in catalog:
                name,teams=entry['FileName'],entry['Teams'];path=art/(name if name.lower().endswith('.igc') else name+'.igc')
                if not path.is_file():receipt['private']['rows'].append({'file':name,'status':'missing map: matching equality refusal'});continue
                options={'missionSeed':42,'rotationSeed':42,'spawnCount':0,'game':{'name':'private','teams':teams,'civIds':[civs[i%len(civs)] for i in range(teams)],'sideNames':['Side'+str(i) for i in range(teams)]}}
                row={'file':name,'teams':teams,'status':'measured',**measure(art/'PCore001.igc',path,options)}
                receipt['private']['rows'].append(row)
                print(f"private map {name}: Rust {row['rustMedianNs']/1000:.3f} us; C# {row['csharpMedianNs']/1000:.3f} us",flush=True)
        else:print('private corpus missing: maps.txt performance skipped',flush=True)
    receipt['endedUtc']=now();args.output.write_text(json.dumps(receipt,indent=2)+'\n')


if __name__=='__main__':main()
