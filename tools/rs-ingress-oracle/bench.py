#!/usr/bin/env python3
"""Report-only warmed H26 ingress timing and allocator observations.

Owns the shared .NET test lock. No production backend, IO or sim workload.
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

ROOT=Path(__file__).resolve().parents[2]
RUST=ROOT/'src/Allegiance.Server.Rust/target/release/examples/ingress'
CS=ROOT/'tools/rs-ingress-oracle/bin/Release/net10.0/rs-ingress-oracle.dll'
def run(*args,env=None):return subprocess.run(list(map(str,args)),cwd=ROOT,check=True,capture_output=True,text=True,env=env,timeout=300)
def digest(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--output',type=Path,required=True);parser.add_argument('--samples',type=int,default=5);args=parser.parse_args()
    if args.samples<1:parser.error('samples must be positive')
    shim=ROOT/'.scratch/rs-h26/allocations.so';shim.parent.mkdir(parents=True,exist_ok=True)
    run('gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',ROOT/'tools/rs-igc-oracle/allocations.c','-o',shim)
    receipt={'schema':'rs-h26-ingress-performance/1','startUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip(),
        'host':{'architecture':platform.machine(),'kernel':platform.release(),'libc':platform.libc_ver(),'affinityCpus':len(os.sched_getaffinity(0)),
        'cpu':next(line.split(':',1)[1].strip() for line in Path('/proc/cpuinfo').read_text().splitlines() if line.startswith('model name'))},
        'scope':'one borrowed 20-byte PING per peer per tick; admission+optional state-independent predecode+drain; 1000 warm ticks; no IO, handlers, journal, joins or JSON inside timing',
        'allocationMeasure':'Rust Linux/glibc requests and requested bytes via existing external preload meter; C# GC.GetAllocatedBytesForCurrentThread; warmup and observers outside brackets',
        'settings':{'rust':'pinned 1.95.0 release; opt-level 3, thin LTO, codegen-units 1, system allocator; safe std publication mutex','csharp':'Release, DOTNET_TieredCompilation=0; unchanged production ServerHost; compiled delegate bound once; no reflection during timing'},
        'toolchains':{'rustc':run('rustc','-Vv').stdout.strip(),'cargo':run('cargo','-V').stdout.strip(),'dotnet':run('dotnet','--version').stdout.strip()},
        'sources':{p:digest(ROOT/p) for p in ['src/Allegiance.Server.Rust/src/net/ingress.rs','src/Allegiance.Server.Rust/examples/ingress.rs','tools/rs-ingress-oracle/Benchmark.cs','tools/rs-ingress-oracle/bench.py','tools/rs-igc-oracle/allocations.c']},'rows':[]}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        run('dotnet','build','tools/rs-ingress-oracle/rs-ingress-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
        run('cargo','build','--manifest-path',ROOT/'src/Allegiance.Server.Rust/Cargo.toml','--release','--locked','--example','ingress')
        receipt['binaries']={str(p.relative_to(ROOT)):digest(p) for p in [RUST,CS,CS.parent/'Allegiance.Server.dll',CS.parent/'Allegiance.Core.dll']}
        rustenv=os.environ.copy();rustenv['LD_PRELOAD']=str(shim)
        sample=run(RUST,'alloc-control',env=rustenv)
        meter=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',sample.stderr)
        if not meter or int(meter[1])<1 or int(meter[2])<4096:raise RuntimeError('allocation sensitivity control missed')
        receipt['allocationControl']={'requests':int(meter[1]),'requestedBytes':int(meter[2])}
        for mode in [False,True]:
            for peers,iterations in [(1,100000),(256,2000)]:
                samples=[]
                for _ in range(args.samples):
                    result=run(RUST,'bench',peers,iterations,str(mode).lower(),env=rustenv);rust=json.loads(result.stdout)
                    meter=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',result.stderr)
                    if not meter:raise RuntimeError('missing Rust allocation brackets')
                    rust['allocationRequests']=int(meter[1]);rust['requestedBytes']=int(meter[2])
                    if rust['allocationRequests']!=0:raise RuntimeError('steady state allocated')
                    csenv=os.environ.copy();csenv['DOTNET_TieredCompilation']='0'
                    csharp=json.loads(run('dotnet',CS,'bench',peers,iterations,str(mode).lower(),env=csenv).stdout)
                    samples.append({'rust':rust,'csharp':csharp})
                summary={lang:{'medianNsPerEvent':statistics.median(s[lang]['nsPerEvent'] for s in samples)} for lang in ['rust','csharp']}
                summary['rust']['allocationRequests']=0;summary['csharp']['medianBytesPerEvent']=statistics.median(s['csharp']['bytesPerEvent'] for s in samples)
                receipt['rows'].append({'peers':peers,'predecode':mode,'iterations':iterations,'samples':samples,'summary':summary})
                print(f'{peers} peers predecode={mode}: Rust {summary["rust"]["medianNsPerEvent"]:.2f} ns/event / 0 allocations; C# {summary["csharp"]["medianNsPerEvent"]:.2f} ns/event / {summary["csharp"]["medianBytesPerEvent"]:.2f} B/event',flush=True)
    receipt['endUtc']=run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip();args.output.write_text(json.dumps(receipt,indent=2,sort_keys=True)+'\n')
if __name__=='__main__':main()
