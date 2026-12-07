#!/usr/bin/env python3
"""Report-only motion microbenchmark: matched state, original C#, actual allocations."""
import argparse
import fcntl
import json
import os
import platform
import re
import statistics
import time
from pathlib import Path
import check
import corpus


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--samples',type=int,default=5)
    parser.add_argument('--iterations',type=int,default=1000000)
    parser.add_argument('--no-build',action='store_true')
    args=parser.parse_args()
    assert args.samples>0 and args.iterations>0
    e=check.env();check.SCRATCH.mkdir(parents=True,exist_ok=True)
    receipt=dict(schema='rs-h35-motion-performance/1',startedUtc=check.run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip(),
        host=dict(machine=platform.machine(),libc=platform.libc_ver(),cpu=next(s.split(':',1)[1].strip() for s in Path('/proc/cpuinfo').read_text().splitlines() if s.startswith('model name')),affinityCpus=len(os.sched_getaffinity(0))),
        toolchains=dict(rustc=check.run('rustc','-Vv',env=e).decode().splitlines(),dotnet=check.run('dotnet','--version',env=e).decode().strip()),
        settings=dict(rust='portable Release opt-level=3 thin LTO one CGU; no fast math/FMA',csharp='Release; DOTNET_TieredCompilation=0',warmupSteps=10000,iterations=args.iterations,samples=args.samples),
        scope='Ship.ExecuteMove vs Rust execute_move; per-step state/control assignment and afterburner prediction; no position integration, collision, hashing, formatting or IO in timed loop; Rust GA products are cached, C# resolves effective stats each step',rows=[])
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build:check.build(e)
        script=dict(schema='rs-h35-motion-input/1',ships=[corpus.actor(ab=True,ga=[1.3,1.7,.8,1.2])],steps=[corpus.command(state=1024)])
        path=check.SCRATCH/'bench.json';check.compare(script,path,e)
        shim=check.SCRATCH/'allocations.so'
        check.run('gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',check.HERE/'allocations.c','-o',shim)
        import subprocess
        def measure(count,kind,extra=None):
            cmd=([str(check.RS)] if kind=='rust' else ['dotnet',str(check.CS)])+[str(path),'bench',str(count),str(args.iterations)]
            ee=e.copy()
            if extra=='meter':ee['LD_PRELOAD']=str(shim)
            if extra=='control':ee['LD_PRELOAD']=str(shim);cmd.append('alloc-control')
            result=subprocess.run(cmd,cwd=check.ROOT,env=ee,capture_output=True,check=True)
            first,trace=result.stdout.split(b'\n',1)
            return json.loads(first),trace,result.stderr.decode()
        for count in [1,400]:
            rust=[];cs=[];allocated=[];expected=None
            for sample in range(args.samples):
                cells={}
                for kind in (['rust','csharp'] if sample%2==0 else ['csharp','rust']):
                    cells[kind]=measure(count,kind)
                r,rt,_=cells['rust'];c,ct,_=cells['csharp']
                assert rt==ct,check.difference(ct,rt)
                if expected is None:expected=rt
                assert expected==rt,'nondeterministic sample state'
                rust.append(r['nsPerStep']);cs.append(c['nsPerStep']);allocated.append(c['allocatedBytes'])
            _,trace,stderr=measure(count,'rust','meter')
            assert trace==expected
            meter=re.search(r'rs_h35_motion_allocations calls=(\d+) requested_bytes=(\d+)',stderr)
            assert meter,'missing allocation marker receipt'
            calls,requested=map(int,meter.groups());assert (calls,requested)==(0,0),(calls,requested)
            _,trace,stderr=measure(count,'rust','control')
            assert trace==expected
            control=re.search(r'rs_h35_motion_allocations calls=(\d+) requested_bytes=(\d+)',stderr)
            assert control and tuple(map(int,control.groups()))==(1,4096),stderr
            row=dict(ships=count,rustNsPerShipStep=rust,csharpNsPerShipStep=cs,rustMedianNs=statistics.median(rust),csharpMedianNs=statistics.median(cs),csharpManagedAllocatedBytes=allocated,rustAllocationCalls=calls,rustRequestedBytes=requested,allocationSensitivity=dict(calls=1,bytes=4096),finalStateSha256=check.sha(expected))
            receipt['rows'].append(row);print(json.dumps(row),flush=True)
    receipt['endedUtc']=check.run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip()
    args.output.write_text(json.dumps(receipt,indent=2)+'\n')


if __name__=='__main__':main()
