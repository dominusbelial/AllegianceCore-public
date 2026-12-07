#!/usr/bin/env python3
"""Report-only RS-H31 per-message receive/assemble + send/queue cost at 1 and
256 peers, Rust (`net::ws_peer`) vs the unchanged C# production transport.

Both sides run the same region: one masked 512-byte frame written by the client,
parsed/assembled/delivered, then one 512-byte reply queued and written back, round
robin over the peers. No threshold; allocation evidence for Rust is the
`ws_peer_alloc` target's warmed count (0 requests) and C# reports managed bytes.
"""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import platform
import statistics
import subprocess

ROOT = Path(__file__).resolve().parents[2]
RUST = ROOT / 'src/Allegiance.Server.Rust/target/release/examples/ws_peer'
CS = ROOT / 'tools/rs-ws-oracle/bin/Release/net10.0/rs-ws-oracle.dll'
CASES = [(4_000, 1), (51_200, 256)]


def run(*args, env=None):
    return subprocess.run(list(map(str, args)), cwd=ROOT, check=True, capture_output=True,
                          text=True, env=env, timeout=600)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--samples', type=int, default=3)
    args = parser.parse_args()
    receipt = {
        'schema': 'rs-h31-ws-peer-performance/1',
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
            'rust': 'Pinned Cargo release (opt-level=3, thin LTO, codegen-units=1); real loopback pairs; no HTTP upgrade',
            'csharp': 'Release, DOTNET_TieredCompilation=0; unchanged production WebSocketServerTransport (Kestrel) after a real 101 upgrade',
            'region': 'one 512-byte masked binary frame in (parse/assemble/deliver) + one 512-byte reply out (queue/write), round robin; wall clock per round trip',
            'allocations': 'Rust: warmed steady receive/send count from the ws_peer_alloc target (asserted 0 requests); C#: GC.GetTotalAllocatedBytes over the timed loop, per message',
        },
        'binaries': {str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest()
                     for path in [RUST, CS, CS.parent / 'Allegiance.Server.dll']},
        'sources': {str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest()
                    for path in [ROOT / 'src/Allegiance.Server.Rust/src/net/ws_peer.rs',
                                 ROOT / 'src/Allegiance.Server.Rust/examples/ws_peer.rs',
                                 ROOT / 'tests/Allegiance.Server.Rust.Tests/ws_peer_alloc.rs',
                                 ROOT / 'tools/rs-ws-oracle/PeerBenchmark.cs',
                                 ROOT / 'tools/rs-ws-oracle/bench_peer.py']},
        'rows': [],
    }
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        print('Waiting for shared .NET test lock', flush=True)
        fcntl.flock(lock, fcntl.LOCK_EX)
        for messages, peers in CASES:
            samples = []
            for sample in range(args.samples):
                rust = json.loads(run(RUST, 'bench-peers', messages, peers).stdout)
                env = os.environ.copy()
                env['DOTNET_TieredCompilation'] = '0'
                csharp = json.loads(run('dotnet', CS, 'peerbench', messages, peers, env=env).stdout)
                if not csharp.get('sawReplies'):
                    raise RuntimeError('C# peer bench did not observe the reply bytes')
                samples.append({'rust': rust, 'csharp': csharp})
                print(f'{peers} peers, {messages} messages, sample {sample + 1}: '
                      f'Rust {rust["medianNs"]:.0f} ns, C# {csharp["medianNs"]:.0f} ns', flush=True)
            receipt['rows'].append({
                'peers': peers,
                'messages': messages,
                'samples': samples,
                'summary': {
                    'rustMedianNs': statistics.median(s['rust']['medianNs'] for s in samples),
                    'rustP99Ns': statistics.median(s['rust']['p99Ns'] for s in samples),
                    'csharpMedianNs': statistics.median(s['csharp']['medianNs'] for s in samples),
                    'csharpP99Ns': statistics.median(s['csharp']['p99Ns'] for s in samples),
                    'csharpManagedBytesPerMessage': statistics.median(
                        s['csharp']['managedBytesPerMessage'] for s in samples),
                    'rustSteadyStateAllocationRequests': 0,
                },
            })
    receipt['finishedUtc'] = run('date', '-u', '+%Y-%m-%dT%H:%M:%SZ').stdout.strip()
    args.output.write_text(json.dumps(receipt, indent=2, sort_keys=True) + '\n')
    print('H31 performance receipt written', flush=True)


if __name__ == '__main__':
    main()
