#!/usr/bin/env python3
"""Report-only stage-loop microbenchmark, independent fresh processes."""
import argparse
import fcntl
import json
import os
import platform
import re
import statistics
import subprocess
import check
import corpus


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=check.Path,required=True);p.add_argument('--samples',type=int,default=5);p.add_argument('--iterations',type=int,default=3000);p.add_argument('--no-build',action='store_true');p.add_argument('--overhead-only',action='store_true');a=p.parse_args()
    check.SCRATCH.mkdir(parents=True,exist_ok=True)
    receipt=dict(schema='rs-h36-stage-performance/1',startedUtc=check.clock(),architecture=platform.machine(),workload='dispatch-only' if a.overhead_only else 'stages-plus-motion',
        toolchains=dict(dotnet=check.run('dotnet','--version').decode().strip(),rustc=check.run('rustc','-Vv').decode().strip()),
        scope=('Dispatch-only uses unchanged forward-time guards with model clocks set to 1e9; phase and model walks still visit all 400 ships. ' if a.overhead_only else '')+'Serial stage dispatch, membership snapshots/rechecks and motion; collision/damage/AI/equipment bodies stubbed in C# and supplied as no-op hooks in Rust. 400 synthetic ships, 1 or 40 sectors. Boot, parse, formatting and proof excluded. Instrumented C# loop is original Core ordering; original native ship phase ToArray allocations remain. No server capacity/latency claim.',rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not a.no_build:check.build()
        meter=check.SCRATCH/'stage-allocations.so'
        check.run('cc','-shared','-fPIC','-O2',check.HERE/'allocations.c','-o',meter)
        for sectors in [1,40]:
            for native in [False,True]:
                s=corpus.base(sectors=sectors,ticks=1,native=native,queue=native)
                s['models']=[corpus.ship(k+1,k%sectors,**({'clock':corpus.time(1e9)} if a.overhead_only else {})) for k in range(400)]
                path=check.SCRATCH/f'bench-{sectors}-{int(native)}.json';path.write_text(json.dumps(s)+'\n')
                samples=[]
                for k in range(a.samples):
                    row={}
                    # Alternate process order, retain individual measurements.
                    for arm in (['rust','csharp'] if k%2==0 else ['csharp','rust']):
                        if arm=='csharp':
                            r=check.run('dotnet',check.CS,path,'bench',a.iterations)
                            row[arm]=json.loads(r)
                        else:
                            e=check.env();e['LD_PRELOAD']=str(meter)
                            r=subprocess.run([str(check.RS),str(path),'bench',str(a.iterations)],env=e,capture_output=True,check=True)
                            row[arm]=json.loads(r.stdout)
                            m=re.search(rb'rs_h36_stage_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr)
                            assert m,r.stderr
                            row[arm].update(allocations=int(m[1]),allocatedBytes=int(m[2]))
                            assert int(m[1])==0 and int(m[2])==0,row
                    samples.append(row)
                # Exact proof at this population/order, outside timing.
                transcript=check.compare(s,f'bench-proof-{sectors}-{int(native)}')
                row=dict(sectors=sectors,ships=400,native=native,samples=samples,
                    rustMedianNs=statistics.median(x['rust']['nsPerTick'] for x in samples),
                    csharpMedianNs=statistics.median(x['csharp']['nsPerTick'] for x in samples),
                    proofSha256=check.sha(transcript))
                receipt['rows'].append(row);print(json.dumps({k:v for k,v in row.items() if k!='samples'}),flush=True)
        # Sensitize the external meter, bracketing an actual 4096-byte Vec.
        e=check.env();e['LD_PRELOAD']=str(meter)
        r=subprocess.run([str(check.RS),str(path),'bench','0','alloc-control'],env=e,capture_output=True,check=True)
        m=re.search(rb'rs_h36_stage_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr)
        assert m and int(m[1])==1 and int(m[2])==4096,r.stderr
        receipt['allocationControl']=dict(calls=int(m[1]),requestedBytes=int(m[2]))
    receipt['endedUtc']=check.clock();a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps(receipt,indent=2)+'\n')
    print('stage benchmark: zero Rust measured allocations; meter control 1 call / 4096 bytes',flush=True)

if __name__=='__main__':main()
