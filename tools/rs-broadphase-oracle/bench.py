#!/usr/bin/env python3
"""Report-only broadphase microbenchmark; complete vectors, no server claim."""
import argparse
import fcntl
import json
import platform
import re
import statistics
import subprocess
import check
import corpus

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=check.Path,required=True);p.add_argument('--samples',type=int,default=5);p.add_argument('--no-build',action='store_true');a=p.parse_args()
    receipt=dict(schema='rs-h37-performance/1',startedUtc=check.clock(),architecture=platform.machine(),
        scope='Warmed scalar broadphase only; C# enumerates/counts original candidate stream, Rust materializes/reuses required ordered vector. Same SetStep inputs, preparation/parse/hash excluded. Fresh processes, alternating arms; no SIMD, capacity or tail-latency claim.',
        toolchains=dict(dotnet=check.run('dotnet','--version').decode().strip(),rustc=check.run('rustc','-Vv').decode().strip()),rows=[])
    check.SCRATCH.mkdir(parents=True,exist_ok=True)
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not a.no_build:check.build()
        meter=check.SCRATCH/'broadphase-allocations.so';check.run('cc','-shared','-fPIC','-O2',check.HERE/'allocations.c','-o',meter)
        for n in [40,400,2000]:
            for dense in [False,True]:
                path=check.SCRATCH/f'bench-{n}-{int(dense)}.json';path.write_text(json.dumps(corpus.benchmark(n,dense))+'\n')
                iterations={40:3000,400:500,2000:30}[n];samples=[]
                for k in range(a.samples):
                    row={}
                    for arm in (['rust','csharp'] if k%2==0 else ['csharp','rust']):
                        if arm=='csharp':row[arm]=json.loads(check.run('dotnet',check.CS,path,'bench',iterations))
                        else:
                            e=check.env();e['LD_PRELOAD']=str(meter)
                            r=subprocess.run([str(check.RS),str(path),'bench',str(iterations)],env=e,capture_output=True,check=True)
                            row[arm]=json.loads(r.stdout);m=re.search(rb'rs_h37_broadphase_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m,r.stderr
                            row[arm].update(allocations=int(m[1]),allocatedBytes=int(m[2]));assert int(m[1])==0 and int(m[2])==0,row
                    assert row['rust']['totalPairs']==row['csharp']['totalPairs'];samples.append(row)
                # Exact complete ordered-pair digest, outside measured loops.
                cs=json.loads(check.run('dotnet',check.CS,path,'digest'));rs=json.loads(check.run(check.RS,path,'digest'));assert cs==rs,(cs,rs)
                row=dict(colliders=n,dense=dense,iterations=iterations,samples=samples,rustMedianNs=statistics.median(x['rust']['nsPerStep'] for x in samples),
                    csharpMedianNs=statistics.median(x['csharp']['nsPerStep'] for x in samples),proof=cs)
                receipt['rows'].append(row);print(json.dumps({k:v for k,v in row.items() if k!='samples'}),flush=True)
        e=check.env();e['LD_PRELOAD']=str(meter)
        r=subprocess.run([str(check.RS),str(path),'bench','0','alloc-control'],env=e,capture_output=True,check=True)
        m=re.search(rb'rs_h37_broadphase_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m and int(m[1])==1 and int(m[2])==4096,r.stderr
        receipt['allocationControl']=dict(calls=int(m[1]),requestedBytes=int(m[2]))
    receipt['endedUtc']=check.clock();a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps(receipt,indent=2)+'\n')
    print('broadphase benchmark: Rust zero measured allocations; positive control 1 call / 4096 bytes',flush=True)
if __name__=='__main__':main()
