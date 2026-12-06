#!/usr/bin/env python3
"""RS-H22 topology-only time and allocation observations, all 15 families.
Build Release rs-igc-oracle and the Rust topology example first. No population,
IO, JSON or transcript recording is timed. C# includes reflection overhead.
Uses the existing Linux/glibc preload meter; changes no allocator/dependency.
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
import tempfile

ROOT = Path(__file__).resolve().parents[2]
RUST = ROOT/'src/Allegiance.Server.Rust/target/release/examples/topology'
ORACLE = ROOT/'tools/rs-igc-oracle/bin/Release/net10.0/rs-igc-oracle.dll'
NAMES = ['SingleRing', 'DoubleRing', 'PinWheel', 'DiamondRing', 'SnowFlake', 'SplitBase',
         'Brawl', 'BigRing', 'HiLo', 'HiHigher', 'Star', 'InsideOut', 'Grid', 'EastWest', 'LargeSplit']


def now():
    return run('date', '-u', '+%Y-%m-%dT%H:%M:%SZ').stdout.strip()


def run(*args, env=None):
    return subprocess.run(list(map(str, args)), cwd=ROOT, env=env,
                          check=True, capture_output=True, text=True)


def verify_release():
    manifest = ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/topology/cases.json'
    cases = json.loads(manifest.read_text())
    with tempfile.TemporaryFile() as expected, tempfile.TemporaryFile() as actual:
        subprocess.run(['dotnet', str(ORACLE), 'topology-stream', str(manifest)],
                       cwd=ROOT, check=True, stdout=expected, stderr=subprocess.PIPE)
        subprocess.run([str(RUST), 'topology-stream', str(manifest)],
                       cwd=ROOT, check=True, stdout=actual, stderr=subprocess.PIPE)
        expected.seek(0)
        actual.seek(0)
        for case in cases:
            header_a, header_b = expected.read(4), actual.read(4)
            if min(len(header_a), len(header_b)) != 4:
                raise RuntimeError(case['name'] + ': Release frame missing')
            a = expected.read(int.from_bytes(header_a, 'little'))
            b = actual.read(int.from_bytes(header_b, 'little'))
            if a != b or hashlib.sha256(a).hexdigest() != case['sha256']:
                raise RuntimeError(case['name'] + ': Release bytes differ')
        if expected.read() or actual.read():
            raise RuntimeError('extra Release frames')
    return len(cases)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--samples', type=int, default=7)
    parser.add_argument('--iterations', type=int, default=10000)
    args = parser.parse_args()
    if min(args.samples, args.iterations) < 1:
        parser.error('samples and iterations must be positive')
    shim = ROOT/'.scratch/h22-allocations.so'
    run('gcc', '-O2', '-std=c11', '-Wall', '-Wextra', '-Werror', '-fPIC', '-shared',
        ROOT/'tools/rs-igc-oracle/allocations.c', '-o', shim)
    receipt = {'schema': 'rs-h22-topology-performance/1', 'startedUtc': now(),
               'host': {'machine': platform.machine(), 'platform': platform.platform(),
                        'libc': platform.libc_ver(), 'cpu': next(line.split(':', 1)[1].strip() for line in Path('/proc/cpuinfo').read_text().splitlines() if line.startswith('model name')),
                        'affinityCpus': len(os.sched_getaffinity(0))},
               'toolchains': {'rustc': run('rustc', '+1.95.0', '-V').stdout.strip(),
                              'dotnet': run('dotnet', '--version').stdout.strip(),
                              'dotnetRuntimes': run('dotnet', '--list-runtimes').stdout.splitlines()},
               'binaries': {str(p.relative_to(ROOT)): hashlib.sha256(p.read_bytes()).hexdigest() for p in (RUST, ORACLE)},
               'warmups': 100, 'iterations': args.iterations, 'samples': args.samples,
               'scope': 'GenerateLayout + PlaceWarps; RNG initialization included; no population, IO, core decode, JSON or recording; C# reflection/tuple boxing included',
               'rows': []}
    # Runtime inventory can contain local installation paths: retain only
    # product/version in the public receipt.
    receipt['toolchains']['dotnetRuntimes'] = [line.split(' [', 1)[0] for line in receipt['toolchains']['dotnetRuntimes']]
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        receipt['releaseEqualityCases'] = verify_release()
        receipt['measurementStartedUtc'] = now()
        for kind, name in enumerate(NAMES):
            teams = 2 if name == 'EastWest' else 4
            params = ['topology-bench', kind, teams, 1, 42, teams, '453b8000']
            rust, csharp, managed = [], [], []
            for _ in range(args.samples):
                rust.append(json.loads(run(RUST, *params, args.iterations).stdout)['nsPerGeneration'])
                env = os.environ.copy()
                env['DOTNET_TieredCompilation'] = '0'
                value = json.loads(run('dotnet', ORACLE, *params, args.iterations, env=env).stdout)
                csharp.append(value['nsPerGeneration'])
                managed.append(value['managedBytesPerGeneration'])
            def allocations(count):
                env = os.environ.copy()
                env['LD_PRELOAD'] = str(shim)
                result = run(RUST, *params, count, env=env)
                match = re.search(r'rs_h18_allocations calls=(\d+) requested_bytes=(\d+)', result.stderr)
                if not match:
                    raise RuntimeError('allocation shim did not run')
                return tuple(map(int, match.groups()))
            base, measured = allocations(0), allocations(args.iterations)
            row = {'family': name, 'type': kind, 'teams': teams, 'mapSize': 1, 'seed': 42, 'radiusBits': '453b8000',
                   'rustNs': rust, 'csharpNs': csharp, 'rustMedianNs': statistics.median(rust),
                   'csharpMedianNs': statistics.median(csharp), 'csharpManagedBytes': managed,
                   'rustAllocationCalls': (measured[0]-base[0])/args.iterations,
                   'rustRequestedBytes': (measured[1]-base[1])/args.iterations}
            receipt['rows'].append(row)
            print(f"{name}: Rust {row['rustMedianNs'] / 1000:.3f} us, C# {row['csharpMedianNs'] / 1000:.3f} us", flush=True)
    receipt['endedUtc'] = now()
    args.output.write_text(json.dumps(receipt, indent=2)+'\n')


if __name__ == '__main__':
    main()
