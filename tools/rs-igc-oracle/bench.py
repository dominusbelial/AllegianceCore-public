#!/usr/bin/env python3
"""Linux/glibc H18 load timing and allocation receipt; no performance target.
Build the Release oracle and Rust example first. Private bytes never exported.
Timing excludes disk IO and JSON. C# loads all 14 tables; H18 only covers four.
"""
import fcntl
import json
import os
from pathlib import Path
import re
import statistics
import subprocess

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT/'.scratch'
RUST = ROOT/'src/Allegiance.Server.Rust/target/release/examples/igc_tables'
CSHARP = ROOT/'tools/rs-igc-oracle/bin/Release/net10.0/rs-igc-oracle.dll'
SHIM = SCRATCH/'h18-allocations.so'


def run(path, count, parse=False, allocations=False):
    env = os.environ.copy()
    if allocations:
        env['LD_PRELOAD'] = str(SHIM)
    result = subprocess.run([str(RUST),'bench',str(path),str(count)]+(['--parse'] if parse else []),
                            env=env, check=True, capture_output=True, text=True)
    if allocations:
        match = re.search(r'rs_h18_allocations calls=(\d+) requested_bytes=(\d+)',result.stderr)
        assert match, 'allocation meter did not run'
        return tuple(map(int,match.groups()))
    return float(re.search(r'ns_per_load=([\d.]+)',result.stdout)[1])


def main():
    SCRATCH.mkdir(exist_ok=True)
    subprocess.run(['gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',
                    str(ROOT/'tools/rs-igc-oracle/allocations.c'),'-o',str(SHIM)],check=True)
    inputs = [('synthetic',ROOT/'tools/rs-oracle/bundles/v1/synthetic-core.igc',10000)]
    art = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
    if art and (Path(art)/'PCore001.igc').is_file():
        inputs.append(('private-core',Path(art)/'PCore001.igc',1000))
    else:
        print('SKIP: private corpus missing')
    receipts=[]
    for label,path,count in inputs:
        for parse in (False,True):
            samples=[run(path,count,parse) for _ in range(7)]
            zero=run(path,0,parse,True)
            measured=run(path,count,parse,True)
            receipts.append(dict(input=label,language='Rust',parse=parse,iterations=count,
                                 medianNs=statistics.median(samples),minNs=min(samples),maxNs=max(samples),
                                 allocationCallsPerLoad=(measured[0]-zero[0])/count,
                                 requestedBytesPerLoad=(measured[1]-zero[1])/count))
        samples=[]
        for _ in range(7):
            result=subprocess.run(['dotnet',str(CSHARP),'bench',str(path),str(count)],check=True,capture_output=True,text=True,
                                  env={**os.environ,'DOTNET_TieredCompilation':'0'})
            samples.append(json.loads(result.stdout))
        receipts.append(dict(input=label,language='C#',parse=False,iterations=count,
                             medianNs=statistics.median(v['nsPerLoad'] for v in samples),
                             minNs=min(v['nsPerLoad'] for v in samples),maxNs=max(v['nsPerLoad'] for v in samples),
                             allocatedBytesPerLoad=statistics.median(v['allocatedBytesPerLoad'] for v in samples)))
    print(json.dumps(dict(schema='rs-h18-load-bench/1',samples=receipts),indent=2))


if __name__=='__main__':
    # Serialize the entire measurement, including Rust, against .NET tests.
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        main()
