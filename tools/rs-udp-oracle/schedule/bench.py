#!/usr/bin/env python3
"""Report-only warmed H29 scheduling/ACK costs at 1 and 256 peers."""
import argparse,fcntl,hashlib,importlib.util,json,os,platform,re,statistics,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
PROJECT=ROOT/'src/Allegiance.Server.Rust'
RUST=PROJECT/'target/release/examples/udp_schedule'
CS=ROOT/'tools/rs-udp-oracle/schedule/bin/Release/net10.0/schedule-oracle.dll'
def run(*args,**kw):return subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,text=True,check=True,timeout=300,**kw)
def clock():return run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip()
def meter(stderr):
    m=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',stderr)
    if not m:raise RuntimeError('allocation meter missing')
    return dict(allocationRequests=int(m[1]),requestedBytes=int(m[2]))
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--samples',type=int,default=5);p.add_argument('--iterations',type=int,default=100000);a=p.parse_args()
    shim=ROOT/'.scratch/rs-h29/allocations.so';run('gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',ROOT/'tools/rs-igc-oracle/allocations.c','-o',shim)
    receipt=dict(schema='rs-h29-udp-schedule-performance/1',startUtc=clock(),host=dict(architecture=platform.machine(),kernel=platform.release(),libc=platform.libc_ver(),affinityCpus=len(os.sched_getaffinity(0))),toolchains=dict(rustc=run('rustc','-Vv').stdout.strip(),cargo=run('cargo','-V').stdout.strip(),dotnet=run('dotnet','--version').stdout.strip()),scope='Per operation: enqueue copied 20-byte ordered payload, original Tick pacing/transmit, PeerNextDue, then receive a valid selective ACK after 20ms. Round-robin 1/256 warmed peers, 1000 warm operations per peer. Excludes sockets, JSON, hashing, diagnostics, clock system calls and reflection. C# original method bodies include managed allocation/GC; Rust reuses owner storage. One data datagram per operation. No whole-server performance or RSS claim.',rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a')as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        run('dotnet','build','tools/rs-udp-oracle/schedule/schedule-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
        run('cargo','build','--manifest-path',PROJECT/'Cargo.toml','--locked','--release','--example','udp_schedule')
        renv=os.environ.copy();renv['LD_PRELOAD']=str(shim);cenv=os.environ.copy();cenv['DOTNET_TieredCompilation']='0'
        receipt['allocationControl']=meter(run(RUST,'alloc-control',env=renv).stderr)
        if receipt['allocationControl']!=dict(allocationRequests=1,requestedBytes=4096):raise RuntimeError('allocation sensitivity')
        for peers in [1,256]:
            samples=[]
            for _ in range(a.samples):
                r=run(RUST,'bench',peers,a.iterations,env=renv);rust=json.loads(r.stdout);rust.update(meter(r.stderr))
                csharp=json.loads(run('dotnet',CS,'bench',peers,a.iterations,env=cenv).stdout)
                for field in ['peers','iterations','datagrams','dueSum','sent','inFlight','lastWireSha256']:
                    if rust[field]!=csharp[field]:raise RuntimeError(f'benchmark differs {field}: {rust} / {csharp}')
                if rust['allocationRequests']:raise RuntimeError('steady Rust allocation '+str(rust))
                samples.append(dict(rust=rust,csharp=csharp))
            summary={lang:dict(medianNsPerDatagram=statistics.median(s[lang]['nsPerDatagram']for s in samples),bytesPerDatagram=0 if lang=='rust'else statistics.median(s[lang]['bytesPerDatagram']for s in samples))for lang in ['rust','csharp']}
            receipt['rows'].append(dict(peers=peers,samples=samples,summary=summary));print(f'{peers} peers: Rust {summary["rust"]["medianNsPerDatagram"]:.2f} ns/datagram, 0 requested bytes; C# {summary["csharp"]["medianNsPerDatagram"]:.2f} ns/datagram, {summary["csharp"]["bytesPerDatagram"]:.2f} managed bytes',flush=True)
    files=list((PROJECT/'src/net/udp_schedule').glob('*.rs'))+[PROJECT/'src/net/udp_schedule.rs',PROJECT/'examples/udp_schedule.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/support/udp_schedule_bench.rs']+list((ROOT/'tools/rs-udp-oracle/schedule').glob('*.cs'))+list((ROOT/'tools/rs-udp-oracle/schedule').glob('*.py'))+list((ROOT/'src/Allegiance.Core/Transport').glob('UdpTransport*.cs'))
    receipt['sources']={str(f.relative_to(ROOT)):hashlib.sha256(f.read_bytes()).hexdigest()for f in sorted(files)}
    receipt['binaries']={str(f.relative_to(ROOT)):hashlib.sha256(f.read_bytes()).hexdigest()for f in [RUST,CS,CS.parent/'Allegiance.Core.dll']};receipt['endUtc']=clock();a.output.write_text(json.dumps(receipt,indent=2,sort_keys=True)+'\n')
if __name__=='__main__':main()
