#!/usr/bin/env python3
"""Report-only warmed output/fan-out costs and real socket call counts."""
import argparse,fcntl,hashlib,json,os,platform,re,statistics,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
PROJECT=ROOT/'src/Allegiance.Server.Rust'
RUST=PROJECT/'target/release/examples/output'
CS=ROOT/'tools/rs-output-oracle/bin/Release/net10.0/rs-output-oracle.dll'
def run(*args,**kw):return subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,text=True,check=True,timeout=300,**kw)
def clock():return run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip()
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--samples',type=int,default=5);a=p.parse_args()
    shim=ROOT/'.scratch/rs-h27/allocations.so';run('gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',ROOT/'tools/rs-igc-oracle/allocations.c','-o',shim)
    receipt=dict(schema='rs-h27-output-performance/1',startUtc=clock(),host=dict(architecture=platform.machine(),kernel=platform.release(),libc=platform.libc_ver(),affinityCpus=len(os.sched_getaffinity(0))),toolchains=dict(rustc=run('rustc','-Vv').stdout.strip(),cargo=run('cargo','-V').stdout.strip(),dotnet=run('dotnet','--version').stdout.strip()),settings=dict(rust='Pinned Release thin LTO, system allocator',csharp='Release, DOTNET_TieredCompilation=0; bound production enqueue/drain delegates; actual mux lookup per target',scope='Eight ordered 20-byte bodies per connection per logical batch; framing, fan-out, queue and known-byte fake-send completion; 1000 warm ticks; excludes IO, JSON, reflection and admission; Rust shares framed slabs; C# copies into per-peer pools',socketProbe='Separate untimed real TCP pass with actual socket writers; reader synchronizes each successful write; counts socket API calls, not kernel tracing; 8 frames per peer, no artificial acceptance limit',allocations='Rust Linux/glibc requested bytes/requests in marker-bracketed measured region; C# current-thread managed bytes; startup/socket probes outside'),rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        run('dotnet','build','tools/rs-output-oracle/rs-output-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
        run('cargo','build','--manifest-path',PROJECT/'Cargo.toml','--locked','--release','--example','output')
        env=os.environ.copy();env['LD_PRELOAD']=str(shim)
        control=run(RUST,'alloc-control',env=env);m=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',control.stderr)
        if not m or int(m[1])<1 or int(m[2])<4096:raise RuntimeError('missed allocation control')
        receipt['allocationControl']=dict(requests=int(m[1]),bytes=int(m[2]))
        for count,iterations in [(1,100000),(256,1000)]:
          for mode in ['pool','legacy']:
            for batch in [False,True]:
              samples=[]
              for i in range(a.samples):
                r=run(RUST,'bench',count,iterations,mode,str(batch).lower(),env=env);rust=json.loads(r.stdout)
                m=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr)
                if not m:raise RuntimeError('missing allocation meter')
                rust['allocationRequests']=int(m[1]);rust['requestedBytes']=int(m[2])
                if int(m[1])!=0:raise RuntimeError('warmed Rust allocated: '+m[0])
                csenv=os.environ.copy();csenv['DOTNET_TieredCompilation']='0'
                csharp=json.loads(run('dotnet',CS,'bench',count,iterations,mode,str(batch).lower(),env=csenv).stdout)
                expected=1 if mode=='pool' and batch else 8
                for result in [rust,csharp]:
                    if result['realCallsPerEightFrameBatch']!=expected or result['callsPerEightFrameBatch']!=expected:raise RuntimeError('unexpected batch socket count')
                samples.append(dict(rust=rust,csharp=csharp))
              summary={lang:dict(medianNsPerFrame=statistics.median(s[lang]['nsPerFrame'] for s in samples),realCallsPerEightFrameBatch=samples[0][lang]['realCallsPerEightFrameBatch']) for lang in ['rust','csharp']}
              receipt['rows'].append(dict(connections=count,mode=mode,batch=batch,iterations=iterations,samples=samples,summary=summary))
              print(f'{count} connections {mode} batch={batch}: Rust {summary["rust"]["medianNsPerFrame"]:.2f} ns/frame, C# {summary["csharp"]["medianNsPerFrame"]:.2f}; real calls/batch {expected}; Rust allocations 0',flush=True)
    sources=['src/Allegiance.Server.Rust/src/net/writer.rs','src/Allegiance.Server.Rust/src/net/mux.rs','src/Allegiance.Server.Rust/examples/output.rs','tests/Allegiance.Server.Rust.Tests/support/output_bench.rs','tools/rs-output-oracle/Benchmark.cs','tools/rs-output-oracle/Program.cs','tools/rs-output-oracle/bench.py','tools/rs-igc-oracle/allocations.c']
    receipt['sources']={s:hashlib.sha256((ROOT/s).read_bytes()).hexdigest() for s in sources};receipt['binaries']={str(f.relative_to(ROOT)):hashlib.sha256(f.read_bytes()).hexdigest() for f in [RUST,CS,CS.parent/'Allegiance.Core.dll']};receipt['endUtc']=clock();a.output.write_text(json.dumps(receipt,indent=2,sort_keys=True)+'\n')
if __name__=='__main__':main()
