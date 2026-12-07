#!/usr/bin/env python3
"""Report-only RS-H30 per-upgrade cost and allocation observations."""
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
RUST = ROOT / 'src/Allegiance.Server.Rust/target/release/examples/ws_upgrade'
CS = ROOT / 'tools/rs-ws-oracle/bin/Release/net10.0/rs-ws-oracle.dll'


def run(*args, env=None):
    return subprocess.run(list(map(str, args)), cwd=ROOT, check=True, capture_output=True, text=True,
                          env=env, timeout=300)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--samples', type=int, default=5)
    args = parser.parse_args()
    shim = ROOT / '.scratch/rs-h30/allocations.so'
    shim.parent.mkdir(parents=True, exist_ok=True)
    run('gcc', '-O2', '-std=c11', '-Wall', '-Wextra', '-Werror', '-fPIC', '-shared',
        ROOT / 'tools/rs-igc-oracle/allocations.c', '-o', shim)
    receipt = {
        'schema': 'rs-h30-ws-upgrade-performance/1',
        'startUtc': run('date', '-u', '+%Y-%m-%dT%H:%M:%SZ').stdout.strip(),
        'host': {
            'architecture': platform.machine(), 'kernel': platform.release(),
            'libc': platform.libc_ver(), 'affinityCpus': len(os.sched_getaffinity(0)),
            'cpu': next(line.split(':', 1)[1].strip() for line in
                        Path('/proc/cpuinfo').read_text().splitlines() if line.startswith('model name')),
        },
        'toolchains': {
            'rustc': run('rustc', '-Vv').stdout.strip(),
            'cargo': run('cargo', '-V').stdout.strip(),
            'dotnet': run('dotnet', '--version').stdout.strip(),
        },
        'settings': {
            'rust': 'Pinned Cargo release (opt-level=3, thin LTO, codegen-units=1); std nonblocking sockets; system allocator',
            'csharp': 'Release, DOTNET_TieredCompilation=0; unchanged production WebSocketServerTransport (Kestrel HTTP/1)',
            'upgradeRegion': 'one raw TCP connect + canonical request write + 101 head read; sequential warm connections; both sides identical request bytes',
            'decideRegion': 'Rust only: warmed parse_head + forwarded resolve + admission decide + accept key over pre-read bytes; no sockets; C# has no separable parse/decide entry point',
            'allocations': 'Rust Linux/glibc allocation requests in the decide region only, via the existing H23 preload markers; C# managed bytes per upgrade over the socket loop',
        },
        'binaries': {str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest()
                     for path in [RUST, CS, CS.parent / 'Allegiance.Server.dll']},
        'sources': {str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest()
                    for path in [ROOT / 'src/Allegiance.Server.Rust/src/net/ws_upgrade.rs',
                                 ROOT / 'src/Allegiance.Server.Rust/examples/ws_upgrade.rs',
                                 ROOT / 'tools/rs-ws-oracle/Benchmark.cs',
                                 ROOT / 'tools/rs-ws-oracle/bench.py',
                                 ROOT / 'tools/rs-igc-oracle/allocations.c']},
        'rows': [],
    }
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        print('Waiting for shared .NET test lock', flush=True)
        fcntl.flock(lock, fcntl.LOCK_EX)
        env = os.environ.copy()
        env['LD_PRELOAD'] = str(shim)
        control = run(RUST, 'alloc-control', env=env)
        match = re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)', control.stderr)
        if not match or int(match[1]) < 1 or int(match[2]) < 4096:
            raise RuntimeError('allocation sensitivity control was missed')
        receipt['allocationControl'] = {'requests': int(match[1]), 'requestedBytes': int(match[2])}
        for count in (100, 1000):
            samples = []
            for sample in range(args.samples):
                env = os.environ.copy()
                env['LD_PRELOAD'] = str(shim)
                result = run(RUST, 'bench', count, 50, env=env)
                rust = json.loads(result.stdout)
                meter = re.search(r'rs_h23_population_allocations calls=(\d+) requested_bytes=(\d+)', result.stderr)
                if not meter:
                    raise RuntimeError('allocation meter did not bracket the decide region')
                rust['decideAllocationRequests'] = int(meter[1])
                rust['decideRequestedBytes'] = int(meter[2])
                if rust['decideAllocationRequests'] != 0:
                    raise RuntimeError('warmed Rust decide region allocated: ' + meter[0])
                env = os.environ.copy()
                env['DOTNET_TieredCompilation'] = '0'
                csharp = json.loads(run('dotnet', CS, 'bench', count, 50, env=env).stdout)
                samples.append({'rust': rust, 'csharp': csharp})
                print(f'{count} upgrades, sample {sample + 1}: Rust {rust["medianNs"]:.1f} ns, '
                      f'C# {csharp["medianNs"]:.1f} ns, decide alloc {rust["decideAllocationRequests"]}',
                      flush=True)
            summary = {
                'upgrades': count,
                'rustMedianNs': statistics.median(sample['rust']['medianNs'] for sample in samples),
                'rustP99Ns': statistics.median(sample['rust']['p99Ns'] for sample in samples),
                'rustDecideMedianNs': statistics.median(sample['rust']['decide']['medianNs'] for sample in samples),
                'csharpMedianNs': statistics.median(sample['csharp']['medianNs'] for sample in samples),
                'csharpP99Ns': statistics.median(sample['csharp']['p99Ns'] for sample in samples),
                'csharpManagedBytesPerUpgrade': statistics.median(
                    sample['csharp']['managedBytesPerUpgrade'] for sample in samples),
                'rustDecideAllocationRequests': max(sample['rust']['decideAllocationRequests'] for sample in samples),
                'sawAccepted': all(sample['rust']['sawAccepted'] and sample['csharp']['sawAccepted']
                                   for sample in samples),
            }
            receipt['rows'].append({'count': count, 'samples': samples, 'summary': summary})
    receipt['finishedUtc'] = run('date', '-u', '+%Y-%m-%dT%H:%M:%SZ').stdout.strip()
    args.output.write_text(json.dumps(receipt, indent=2, sort_keys=True) + '\n')
    print('H30 performance receipt written', flush=True)


if __name__ == '__main__':
    main()
