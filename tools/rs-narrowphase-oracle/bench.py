#!/usr/bin/env python3
"""Warmed scalar narrowphase microbenchmarks; fresh processes, alternating arms."""
import argparse
import fcntl
import json
import platform
import re
import statistics
import subprocess
import check
import corpus

def benchmark(n,repeated):
    c=[corpus.collider(i+1,hull=i%2,position=((i%2 if repeated else i)*.00001,.1,.2),velocity=(0,0,0)) for i in range(n)]
    return dict(mode='colliders',hulls=corpus.HULLS,steps=[corpus.step(*c)])
def main():
    p=argparse.ArgumentParser();p.add_argument('--output',type=check.Path,required=True);p.add_argument('--samples',type=int,default=5);p.add_argument('--no-build',action='store_true');a=p.parse_args()
    receipt=dict(startedUtc=check.clock(),architecture=platform.machine(),toolchains=dict(dotnet=check.run('dotnet','--version')[0].decode().strip(),rustc=check.run('rustc','-Vv')[0].decode().strip()),scope='kernel: pre-generated H37 pairs, uncached TestPair only. bench: warmed full detection including bounds/broadphase/cache and sorted hit delivery on both sides; Rust also retains per-candidate results. Rust hit-index sorting is benchmark adapter code; H39 owns the production queue. Complete ordered-hit SHA256s must agree. Preparation/parse/hash/output excluded. Report only.',rows=[])
    check.SCRATCH.mkdir(parents=True,exist_ok=True)
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not a.no_build:check.build()
        receipt['measuredRustSources']={str(p.relative_to(check.ROOT)):check.sha(p.read_bytes()) for p in [check.CRATE/'src/collision/narrowphase.rs',*sorted((check.CRATE/'src/collision/narrowphase').glob('*.rs'))]};receipt['rustBinarySha256']=check.sha(check.RS.read_bytes())
        meter=check.SCRATCH/'narrowphase-allocations.so';check.run('cc','-shared','-fPIC','-O2',check.HERE/'allocations.c','-o',meter)
        for n in [40,400]:
            for repeated in [False,True]:
                for mode in ['kernel','bench']:
                    path=check.SCRATCH/f'bench-{n}-{int(repeated)}.json';path.write_text(json.dumps(benchmark(n,repeated))+'\n');samples=[]
                    iterations={40:100,400:3}[n] if mode=='kernel' or not repeated else {40:2000,400:100}[n]
                    for k in range(a.samples):
                        row={}
                        for arm in (['rust','csharp'] if k%2==0 else ['csharp','rust']):
                            if arm=='csharp':row[arm]=json.loads(check.run('dotnet',check.BASELINE,path,mode,iterations)[0])
                            else:
                                e=check.env();e['LD_PRELOAD']=str(meter)
                                r=subprocess.run([str(check.RS),str(path),mode,str(iterations)],cwd=check.ROOT,env=e,capture_output=True,check=True)
                                row[arm]=json.loads(r.stdout);m=re.search(rb'rs_h38_narrowphase_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m,r.stderr
                                row[arm].update(allocations=int(m[1]),allocatedBytes=int(m[2]));assert int(m[1])==int(m[2])==0,row
                        assert row['rust']['pairs']==row['csharp']['pairs'] and row['rust']['hits']==row['csharp']['hits']
                        if mode=='bench':assert row['rust']['orderedHitSha256']==row['csharp']['orderedHitSha256']
                        samples.append(row)
                    pairs=samples[0]['rust']['pairs'];rust=statistics.median(r['rust']['nsPerStep'] for r in samples);cs=statistics.median(r['csharp']['nsPerStep'] for r in samples)
                    row=dict(colliders=n,repeatedGeometry=repeated,mode=mode,iterations=iterations,pairs=pairs,rustMedianNsPerPair=rust/pairs,csharpMedianNsPerPair=cs/pairs,speedup=cs/rust,cacheHitRate=(1-samples[0]['rust']['geometricPairTests']/pairs) if mode=='bench' else 0,samples=samples)
                    receipt['rows'].append(row);print(json.dumps({k:v for k,v in row.items() if k!='samples'}),flush=True)
        e=check.env();e['LD_PRELOAD']=str(meter)
        r=subprocess.run([str(check.RS),str(path),'bench','0','allocation-control'],cwd=check.ROOT,env=e,capture_output=True,check=True)
        m=re.search(rb'rs_h38_narrowphase_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m and int(m[1])==1 and int(m[2])==4096,r.stderr
        receipt['allocationControl']=dict(calls=int(m[1]),requestedBytes=int(m[2]))
    receipt['endedUtc']=check.clock();a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps(receipt,indent=2)+'\n')
    print('narrowphase performance: Rust zero allocations; sensitized by 1 call / 4096 bytes',flush=True)
if __name__=='__main__':main()
