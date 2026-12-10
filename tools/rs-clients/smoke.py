#!/usr/bin/env python3
"""Short real-process consumer comparisons; unsupported Rust transports remain explicit gaps."""
import argparse
import fcntl
import json
import os
from pathlib import Path
import subprocess
from urllib.parse import urlsplit

from launch import ROOT, HERE, endpoint, ensure_built

TOOLS = ['p1051-browser-host', 'p1048-ws-proof', 'hud2-proof', 'reconnect-fault']
# The same H53 per-run clock fields, and no other normalization.
CLOCKS = {7: (14, 18), 90: (20, 24)}


def normalized(observation):
    frames = []
    for frame in observation['Frames']:
        data = bytearray.fromhex(frame['Hex'])
        if frame['Fmid'] in CLOCKS:
            start, end = CLOCKS[frame['Fmid']]
            data[start:end] = b'\0' * (end - start)
        frames.append((frame['Fmid'], data.hex()))
    return {key: observation[key] for key in ['Transport', 'Validated', 'Callsign', 'Joined', 'ShipId']} | {'Frames': frames}


def consumer(tool, uri, output, join=False, style=None):
    argv = ['dotnet', str(ROOT / f'tools/{tool}/bin/Debug/net10.0/{tool}.dll'),
            '--server-endpoint', uri, '--timeout-seconds', '5', '--out', str(output)]
    if not join:
        argv.append('--logon-only')
    if style:
        argv += ['--style', style, '--capture', str(output.with_suffix('.png'))]
    result = subprocess.run(argv, cwd=ROOT, capture_output=True, timeout=45,
                            env={**os.environ, 'SDL_VIDEODRIVER': 'offscreen', 'ALSOFT_DRIVERS': 'null'})
    if result.returncode:
        raise RuntimeError(f'{tool} exit={result.returncode}: {(result.stdout + result.stderr).decode(errors="replace")[-3000:]}')
    return json.loads(output.read_text())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--world', type=Path, help='H53 local probe world; enables the full join/HUD comparison')
    parser.add_argument('--out', type=Path, default=ROOT / '.scratch/rs-h70/smoke')
    args = parser.parse_args()
    ensure_built(TOOLS)
    args.out.mkdir(parents=True, exist_ok=True)
    receipts = []
    # This is a .NET consumer test run; wait for the shared tier lock ourselves.
    with open('/tmp/allegiance-test-tiers.lock', 'w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        for tool in TOOLS:
            observed = {}
            for backend in ['rust', 'csharp']:
                with endpoint(backend, log=args.out / f'{tool}-{backend}.log') as uri:
                    observed[backend] = consumer(tool, uri, args.out / f'{tool}-{backend}.json')
            assert normalized(observed['rust']) == normalized(observed['csharp']), f'{tool}: logon differs'
            receipts.append({'tool': tool, 'capability': 'tcp', 'phase': 'logon', 'byteEqual': True,
                             'messages': len(observed['rust']['Frames'])})
            print(f'{tool}: TCP LOGONACK byte-equal; validated callsign and ship ID', flush=True)
        if args.world:
            for tool, style in [('p1051-browser-host', None), ('p1048-ws-proof', None), ('hud2-proof', 'Classic'), ('hud2-proof', 'Modern')]:
                observed = {}
                for backend in ['rust', 'csharp']:
                    with endpoint(backend, HERE / 'fixtures/join.json', args.world, log=args.out / f'join-{tool}-{style}-{backend}.log') as uri:
                        observed[backend] = consumer(tool, uri, args.out / f'join-{tool}-{style}-{backend}.json', True, style)
                left, right = normalized(observed['rust']), normalized(observed['csharp'])
                if left != right:
                    difference = next((i for i, pair in enumerate(zip(left['Frames'], right['Frames'])) if pair[0] != pair[1]), None)
                    raise AssertionError(f'{tool} {style}: join differs at message {difference}; counts {len(left["Frames"])} / {len(right["Frames"])}')
                receipts.append({'tool': tool, 'style': style, 'capability': 'tcp', 'phase': 'join', 'byteEqual': True,
                                 'messages': len(left['Frames'])})
                print(f'{tool} {style or ""}: TCP join through ENTER_GAME byte-equal ({len(left["Frames"])} messages; only 2 named sim-clock fields normalized)', flush=True)
        # Negative capability controls use the actual endpoint's TCP port. No WS or
        # UDP bridge is introduced, and UdpTransport cannot silently fall back.
        with endpoint(log=args.out / 'unsupported-rust.log') as uri:
            port = urlsplit(uri).port
            for scheme, suffix in [('ws', '/game'), ('udp', '')]:
                argv = ['dotnet', str(HERE / 'bin/Debug/net10.0/rs-clients.dll'), 'probe',
                        '--server-endpoint', f'{scheme}://127.0.0.1:{port}{suffix}', '--logon-only', '--timeout-seconds', '.5']
                result = subprocess.run(argv, cwd=ROOT, capture_output=True, timeout=10)
                assert result.returncode != 0, f'{scheme}: unsupported capability unexpectedly succeeded'
                print(f'GAP {scheme}: external join_serve has no listener/handshake; actual client failed without TCP fallback', flush=True)
                receipts.append({'capability': scheme, 'status': 'gap', 'consumerExit': result.returncode})
    (args.out / 'receipt.json').write_text(json.dumps(receipts, indent=2) + '\n')
    print(f'PASS {len(receipts)} external-consumer checks')


if __name__ == '__main__':
    main()
