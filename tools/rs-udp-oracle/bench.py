#!/usr/bin/env python3
"""Report-only warmed ADU2 packing/record decode/reassembly cost. Owns lock."""
import argparse
import fcntl
import hashlib
import json
import os
import platform
from pathlib import Path
import re
import statistics
import subprocess
ROOT=Path(__file__).resolve().parents[2]
PROJECT=ROOT/'src/Allegiance.Server.Rust'
RUST=PROJECT/'target/release/examples/udp_frame'
CS=ROOT/'tools/rs-udp-oracle/bin/Release/net10.0/rs-udp-oracle.dll'
def run(*args,**kwargs):
    return subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,text=True,check=True,timeout=300,**kwargs)
def clock():return run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip()
def meter(stderr):
    match=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',stderr)
    if not match:raise RuntimeError('missing allocation meter')
    return dict(allocationRequests=int(match[1]),requestedBytes=int(match[2]))
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--samples',type=int,default=5);p.add_argument('--iterations',type=int,default=20000);args=p.parse_args()
    (ROOT/'.scratch/rs-h28').mkdir(parents=True,exist_ok=True)
    shim=ROOT/'.scratch/rs-h28/allocations.so'
    run('gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',ROOT/'tools/rs-igc-oracle/allocations.c','-o',shim)
    receipt=dict(schema='rs-h28-udp-performance/1',startUtc=clock(),host=dict(architecture=platform.machine(),kernel=platform.release(),libc=platform.libc_ver(),affinityCpus=len(os.sched_getaffinity(0))),toolchains=dict(rustc=run('rustc','-Vv').stdout.strip(),cargo=run('cargo','-V').stdout.strip(),dotnet=run('dotnet','--version').stdout.strip()),settings=dict(rust='Pinned Release thin LTO; system allocator; portable target',csharp='Release; DOTNET_TieredCompilation=0; original Transmit/ReadRecord/ReceiveData/DrainCallbacks bodies in proof copies',scope='pack8: 8 already eligible 20-byte records. unpack8: decode and deliver 8 20-byte stream records. reassembly4: 2500-byte frame at fragment order 2,2,0,1 including duplicate. 1000 warm operations; packets and nodes prepared outside measured region. Excludes IO, framing admission/token/ACK checks, retry/scheduling, input hashing, JSON and reflection. C# includes normal callback queue/drain locks and GC; Rust uses borrowed synchronous delivery.',allocations='Rust glibc requested bytes and calls bracketed by safe IO markers; C# current-thread managed requested bytes. New peaks/joins/diagnostics/kernel memory/RSS excluded.'),rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        run('dotnet','build','tools/rs-udp-oracle/rs-udp-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
        run('cargo','build','--manifest-path',PROJECT/'Cargo.toml','--locked','--release','--example','udp_frame')
        renv=os.environ.copy();renv['LD_PRELOAD']=str(shim)
        cenv=os.environ.copy();cenv['DOTNET_TieredCompilation']='0'
        control=run(RUST,'alloc-control',env=renv);receipt['allocationControl']=meter(control.stderr)
        if receipt['allocationControl']['allocationRequests']!=1 or receipt['allocationControl']['requestedBytes']!=4096:raise RuntimeError('missed 4096-byte sensitivity control')
        for mode in ['pack8','unpack8','reassembly4']:
            samples=[]
            for _ in range(args.samples):
                r=run(RUST,'bench',args.iterations,mode,env=renv);rust=json.loads(r.stdout);rust.update(meter(r.stderr))
                if rust['allocationRequests']:raise RuntimeError('Rust steady region allocated: '+str(rust))
                csharp=json.loads(run('dotnet',CS,'bench',args.iterations,mode,env=cenv).stdout)
                for field in ['mode','iterations','datagrams','inputSha256','packedSha256','deliveredBytes','reservedBytes']:
                    if rust[field]!=csharp[field]:raise RuntimeError('benchmark differs: '+field+' '+str(rust)+' '+str(csharp))
                samples.append(dict(rust=rust,csharp=csharp))
            summary={lang:dict(medianNsPerDatagram=statistics.median(s[lang]['nsPerDatagram'] for s in samples),bytesPerDatagram=(0 if lang=='rust' else statistics.median(s[lang]['bytesPerDatagram'] for s in samples))) for lang in ['rust','csharp']}
            receipt['rows'].append(dict(mode=mode,iterations=args.iterations,samples=samples,summary=summary))
            print(f'{mode}: Rust {summary["rust"]["medianNsPerDatagram"]:.2f} ns/datagram; C# {summary["csharp"]["medianNsPerDatagram"]:.2f} ns/datagram; managed C# {summary["csharp"]["bytesPerDatagram"]:.2f} B/datagram; Rust allocations 0',flush=True)
    sources=[str(p.relative_to(ROOT)) for p in sorted((ROOT/'src/Allegiance.Core/Transport').glob('UdpTransport*.cs'))]+['tools/rs-udp-oracle/OracleHooks.cs','src/Allegiance.Server.Rust/src/net/udp_frame.rs','src/Allegiance.Server.Rust/src/net/udp_frame/records.rs','src/Allegiance.Server.Rust/examples/udp_frame.rs','tests/Allegiance.Server.Rust.Tests/support/udp_bench.rs','tools/rs-udp-oracle/Benchmark.cs','tools/rs-udp-oracle/Program.cs','tools/rs-udp-oracle/OracleUdpTransport.Proof.cs','tools/rs-udp-oracle/instrument.py','tools/rs-udp-oracle/bench.py','tools/rs-igc-oracle/allocations.c']
    receipt['sources']={s:hashlib.sha256((ROOT/s).read_bytes()).hexdigest() for s in sources}
    receipt['binaries']={str(f.relative_to(ROOT)):hashlib.sha256(f.read_bytes()).hexdigest() for f in [RUST,CS,CS.parent/'Allegiance.Core.dll']}
    receipt['endUtc']=clock();args.output.write_text(json.dumps(receipt,indent=2,sort_keys=True)+'\n')
if __name__=='__main__':main()
