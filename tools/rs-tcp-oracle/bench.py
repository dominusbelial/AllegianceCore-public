#!/usr/bin/env python3
"""Report-only same-host H25 loopback latency/read/allocation observations."""
import argparse
import fcntl
import hashlib
import json
import math
import os
from pathlib import Path
import platform
import re
import statistics
import subprocess

ROOT=Path(__file__).resolve().parents[2]
RUST=ROOT/'src/Allegiance.Server.Rust/target/release/examples/tcp_read'
CS=ROOT/'tools/rs-tcp-oracle/bin/Release/net10.0/rs-tcp-oracle.dll'
def run(*a,env=None):return subprocess.run(list(map(str,a)),cwd=ROOT,check=True,capture_output=True,text=True,env=env,timeout=180)
def quantile(values,q):
    s=sorted(values);return s[min(len(s)-1,math.ceil(len(s)*q)-1)]
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--samples',type=int,default=5);args=p.parse_args()
    if args.samples<1:p.error('samples must be positive')
    shim=ROOT/'.scratch/rs-h25/allocations.so';shim.parent.mkdir(parents=True,exist_ok=True)
    run('gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',ROOT/'tools/rs-igc-oracle/allocations.c','-o',shim)
    receipt={'schema':'rs-h25-tcp-performance/1','startedUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip(),
        'host':{'architecture':platform.machine(),'kernel':platform.release(),'libc':platform.libc_ver(),'affinityCpus':len(os.sched_getaffinity(0)),
            'cpu':next(line.split(':',1)[1].strip() for line in Path('/proc/cpuinfo').read_text().splitlines() if line.startswith('model name'))},
        'toolchains':{'rustc':run('rustc','+1.95.0','-Vv').stdout.strip(),'cargo':run('cargo','-V').stdout.strip(),'dotnet':run('dotnet','--version').stdout.strip()},
        'settings':{'rust':'Pinned Cargo release (opt-level=3, thin LTO, codegen-units=1); std nonblocking caller IO turn; system allocator',
            'csharp':'Release, DOTNET_TieredCompilation=0; production pool transport with one sender worker; production per-peer readers',
            'packet':'4-byte empty FedPacket with 5-byte outer frame; 10 warm rounds per socket',
            'latency':'accept completion through greeting and first packet callback; C# System.Net.Sockets AcceptStop EventListener, Rust accept clock sampled immediately after accept; serial admissions to 1 or 256 live sockets; first connection is cold in each fresh process',
            'endToEnd':'all client writes plus drain to callback completion; producer and server same process; no replies or ingress scheduler',
            'readOnly':'prequeued kernel-ready bytes; Rust Reader vs unchanged C# private ReadFrame bound once to a delegate; no reflection, writes, admission, JSON or full CRC decode in timer',
            'latencyQuantile':'Nearest-rank p99 (ceil(N * 0.99)); cohort of 1 has only 5 cold observations, cohort of 256 has 1280 observations',
            'allocations':'Rust Linux/glibc allocation requests across BOTH measured loops via existing preload markers; C# managed process bytes for endToEnd, current-thread bytes for readOnly; warmup outside; no per-frame observer allocation'},
        'binaries':{str(f.relative_to(ROOT)):hashlib.sha256(f.read_bytes()).hexdigest() for f in [RUST,CS,CS.parent/'Allegiance.Core.dll']},
        'sources':{str(f.relative_to(ROOT)):hashlib.sha256(f.read_bytes()).hexdigest() for f in [ROOT/'src/Allegiance.Server.Rust/src/transport/tcp_read.rs',ROOT/'src/Allegiance.Server.Rust/examples/tcp_read.rs',ROOT/'tools/rs-tcp-oracle/Benchmark.cs',ROOT/'tools/rs-igc-oracle/allocations.c',ROOT/'tools/rs-tcp-oracle/bench.py']},'rows':[]}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        env=os.environ.copy();env['LD_PRELOAD']=str(shim)
        control=run(RUST,'alloc-control',env=env)
        match=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',control.stderr)
        if not match or int(match[1])<1 or int(match[2])<4096:raise RuntimeError('allocation sensitivity control was missed')
        receipt['allocationControl']={'requests':int(match[1]),'requestedBytes':int(match[2]),'expectedMinimumBytes':4096}
        for count,rounds in [(1,10000),(256,500)]:
            samples=[]
            for sample in range(args.samples):
                env=os.environ.copy();env['LD_PRELOAD']=str(shim)
                result=run(RUST,'bench',count,rounds,env=env);rust=json.loads(result.stdout)
                m=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',result.stderr)
                if not m:raise RuntimeError('external allocator meter did not bracket measured loops')
                rust['allocationRequests']=int(m[1]);rust['requestedBytes']=int(m[2])
                if rust['allocationRequests']!=0:raise RuntimeError('steady state Rust allocated: '+m[0])
                env=os.environ.copy();env['DOTNET_TieredCompilation']='0'
                csharp=json.loads(run('dotnet',CS,'bench',count,rounds,env=env).stdout)
                samples.append({'rust':rust,'csharp':csharp})
                print(f'{count} connections, sample {sample+1}: Rust {rust["nsPerFrame"]:.1f} ns/frame, C# {csharp["nsPerFrame"]:.1f}, Rust alloc {rust["allocationRequests"]}',flush=True)
            summary={}
            for lang in ['rust','csharp']:
                latencies=[v for sample in samples for v in sample[lang]['firstFrameUs']]
                summary[lang]={'firstFrameMedianUs':statistics.median(latencies),'firstFrameP99Us':quantile(latencies,.99),
                    'endToEndMedianNsPerFrame':statistics.median(sample[lang]['nsPerFrame'] for sample in samples),
                    'readOnlyMedianNsPerFrame':statistics.median(sample[lang]['readOnly']['nsPerFrame'] for sample in samples)}
            receipt['rows'].append({'connections':count,'rounds':rounds,'samples':samples,'summary':summary})
    receipt['finishedUtc']=run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip();args.output.write_text(json.dumps(receipt,indent=2,sort_keys=True)+'\n')
if __name__=='__main__':main()
