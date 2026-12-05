#!/usr/bin/env python3
"""Same-host, seven-sample CVH parse + bay/muzzle load comparison (RS-H20).
Read inputs before timing. No IO/JSON in the measured loop. Rust allocations
use H18's external glibc shim, subtracting an identical zero-iteration process.
C# reports managed allocated bytes; allocation call counts are not comparable.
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
RUST = ROOT/'src/Allegiance.Server.Rust/target/release/examples/cvh_geometry'
CSHARP = ROOT/'tools/rs-cvh-oracle/bin/Release/net10.0/rs-cvh-oracle.dll'
SHIM = SCRATCH/'h20-allocations.so'


def rust(directory, count, allocations=False):
    env = os.environ.copy()
    if allocations:
        env['LD_PRELOAD'] = str(SHIM)
    result = subprocess.run([str(RUST), 'bench', str(directory), str(count)], env=env, check=True, capture_output=True, text=True)
    if allocations:
        match = re.search(r'rs_h18_allocations calls=(\d+) requested_bytes=(\d+)', result.stderr)
        if not match:
            raise RuntimeError('allocation meter did not run')
        return tuple(map(int, match.groups()))
    return float(re.search(r'ns_per_set=([\d.]+)', result.stdout)[1])


def main():
    SCRATCH.mkdir(exist_ok=True)
    # Reuse the reviewed, unchanged H18 measurement tool. This is not linked
    # into the Rust executable and introduces no server unsafe code or crate.
    subprocess.run(['gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',
                    str(ROOT/'tools/rs-igc-oracle/allocations.c'),'-o',str(SHIM)], check=True)
    inputs = [('synthetic',ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/cvh',1000)]
    directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
    if directory and Path(directory).is_dir() and any(Path(directory).glob('*.cvh')):
        inputs.append(('private-cvh',Path(directory),50))
    else:
        print('SKIP: private corpus missing')
    receipts = []
    for label, directory, count in inputs:
        files = len(list(directory.glob('*.cvh')))
        samples = [rust(directory,count) for _ in range(7)]
        zero = rust(directory,0,True)
        measured = rust(directory,count,True)
        receipts.append(dict(input=label,language='Rust',files=files,iterations=count,
                             medianNs=statistics.median(samples),minNs=min(samples),maxNs=max(samples),
                             allocationCallsPerSet=(measured[0]-zero[0])/count,
                             requestedBytesPerSet=(measured[1]-zero[1])/count))
        samples = []
        for _ in range(7):
            result = subprocess.run(['dotnet',str(CSHARP),'bench',str(directory),str(count)],check=True,capture_output=True,text=True,
                                    env={**os.environ,'DOTNET_TieredCompilation':'0'})
            samples.append(json.loads(result.stdout))
        receipts.append(dict(input=label,language='C#',files=files,iterations=count,
                             medianNs=statistics.median(v['nsPerSet'] for v in samples),
                             minNs=min(v['nsPerSet'] for v in samples),maxNs=max(v['nsPerSet'] for v in samples),
                             allocatedBytesPerSet=statistics.median(v['allocatedBytesPerSet'] for v in samples)))
    print(json.dumps(dict(schema='rs-h20-load-bench/1',samples=receipts),indent=2))


if __name__ == '__main__':
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        main()
