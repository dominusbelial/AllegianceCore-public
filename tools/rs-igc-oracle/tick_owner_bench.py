#!/usr/bin/env python3
"""H24 empty-owner observations; no threshold or whole-server speedup claim.

Build the Rust tick_owner example and rs-igc-oracle in Release first. C# times
production TickSim directly, Rust times Owner.step; JSON/boot/reflection are
outside both timers. Managed bytes and native allocation requests are distinct.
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

ROOT = Path(__file__).resolve().parents[2]
RUST = ROOT/'src/Allegiance.Server.Rust/target/release/examples/tick_owner'
ORACLE = ROOT/'tools/rs-igc-oracle/bin/Release/net10.0/rs-igc-oracle.dll'
SCRIPT = ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner/lifecycle.script.json'


def run(*args, env=None):
    return subprocess.run(list(map(str,args)),cwd=ROOT,env=env,
                          check=True,capture_output=True,text=True)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--iterations',type=int,default=100000)
    parser.add_argument('--samples',type=int,default=7)
    args=parser.parse_args()
    if min(args.iterations,args.samples)<1:
        parser.error('positive iterations and samples required')
    shim=ROOT/'.scratch/rs-h24/allocations.so'
    run('gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',ROOT/'tools/rs-igc-oracle/allocations.c','-o',shim)
    receipt={'schema':'rs-h24-owner-performance/1',
             'startedUtc':run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip(),
             'host':{'machine':platform.machine(),'platform':platform.platform(),'libc':platform.libc_ver(),
                     'cpu':next(line.split(':',1)[1].strip() for line in Path('/proc/cpuinfo').read_text().splitlines() if line.startswith('model name')),
                     'affinityCpus':len(os.sched_getaffinity(0))},
             'toolchains':{'rustc':run('rustc','+1.95.0','-V').stdout.strip(),'dotnetSdk':run('dotnet','--version').stdout.strip(),
                           'dotnetRuntimes':[line.split(' [',1)[0] for line in run('dotnet','--list-runtimes').stdout.splitlines()]},
             'settings':{'rust':'Cargo release: opt-level=3, thin LTO, codegen-units=1, system allocator',
                         'csharp':'Release; DOTNET_TieredCompilation=0; oracle executable runtime settings'},
             'warmups':1000,'samples':args.samples,'iterations':args.iterations,
             'scope':'NotStarted H23 worlds; Rust Owner.step versus production C# Server.TickSim; no movement, IO, reflection, JSON, profiler or boot timed; Rust has owner phase hooks, C# additionally executes existing empty broadcast/rule host code',
             'binaries':{str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest() for p in (RUST,ORACLE,ORACLE.parent/'Allegiance.Server.dll',ORACLE.parent/'Allegiance.Core.dll')},
             'sources':{path:hashlib.sha256((ROOT/path).read_bytes()).hexdigest() for path in [
                 'src/Allegiance.Server.Rust/src/tick.rs','src/Allegiance.Server.Rust/src/world.rs',
                 'src/Allegiance.Server.Rust/src/world/arena.rs','src/Allegiance.Server.Rust/src/world/ids.rs',
                 'tests/Allegiance.Server.Rust.Tests/support/tick_owner_scenario.rs','tools/rs-igc-oracle/H24.cs']},
             'rows':[]}
    env=os.environ.copy();env['DOTNET_TieredCompilation']='0'
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        # Release bytes must agree too; do not time a divergent optimization.
        expected=run('dotnet',ORACLE,'owner',SCRIPT,env=env).stdout
        actual=run(RUST,SCRIPT).stdout
        if expected!=actual:
            raise RuntimeError('Release lifecycle byte equality failed')
        receipt['releaseEqualitySha256']=hashlib.sha256(actual.encode()).hexdigest()
        for missions in (1,16):
            rust=[];csharp=[];managed=[]
            for _ in range(args.samples):
                rust.append(json.loads(run(RUST,SCRIPT,'bench',missions,args.iterations).stdout)['nsPerStep'])
                measured=json.loads(run('dotnet',ORACLE,'owner-bench',SCRIPT,missions,args.iterations,env=env).stdout)
                csharp.append(measured['nsPerStep']);managed.append(measured['allocatedBytesPerStep'])
            meter_env=os.environ.copy();meter_env['LD_PRELOAD']=str(shim)
            measured=run(RUST,SCRIPT,'bench',missions,args.iterations,env=meter_env)
            meter=re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)',measured.stderr)
            if not meter:
                raise RuntimeError('external phase allocation meter did not run')
            calls,requested=map(int,meter.groups())
            receipt['rows'].append({'missions':missions,'rustNsPerStep':rust,'csharpNsPerStep':csharp,
                'rustMedianNs':statistics.median(rust),'csharpMedianNs':statistics.median(csharp),
                'csharpManagedBytesPerStep':managed,'rustMeasuredAllocationCalls':calls,'rustMeasuredRequestedBytes':requested,
                'allocationMethod':'existing Linux/glibc preload meter; historical H23 begin/end IO markers bracket ONLY H24 measured steps'})
    receipt['endedUtc']=run('date','-u','+%Y-%m-%dT%H:%M:%SZ').stdout.strip()
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(receipt,indent=2)+'\n')
    print(json.dumps(receipt,indent=2))


if __name__=='__main__':
    main()
