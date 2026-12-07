#!/usr/bin/env python3
"""RS-H34 genuine short session (item 3).

The UNCHANGED client (`Allegiance.Core.Transport.TcpTransport` plus
`LogonRequest.Encode`) connects over real TCP, completes logon + welcome, pings
across the reply-throttle interval and logs off:

1. against a harness that serves the Rust admission engine over the RS-H25 TCP
   reader and the RS-H27 output writer (`examples/logon_serve`);
2. against the unchanged C# server (`dotnet rs-logon-oracle server`).

Both message streams are compared byte for byte, apart from the named per-run
field (the PING echo's `timeServer`, stamped from each server's own clock).

    python3 tools/rs-logon-oracle/live.py
"""
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h34-live'
ORACLE = ROOT / 'tools/rs-logon-oracle/bin/Debug/net10.0/rs-logon-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/logon_serve'
CARGO = os.environ.get('CARGO', 'cargo')

# The admission observation set: PLAYERINFO(10) is the mission's own player
# list (the map's two NPC ships here), a mission fixture outside the admission
# decision; it is filtered on both sides exactly as in the scripted differential.
OBSERVED = {2, 3, 11, 35, 42, 124, 211}
NAMES = {2: 'LOGONACK', 3: 'LOGOFF', 10: 'PLAYERINFO', 11: 'STATIC_MAP_INFO',
         35: 'PING', 42: 'DELPOSITIONREQ', 124: 'QUIT_MISSION', 211: 'SIDE_ROSTER'}


def run(*args, env=None, timeout=300):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env,
                            timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:3000]}')
    return result.stdout


def probe():
    env = os.environ.copy()
    env.setdefault('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    return json.loads(run('dotnet', ORACLE, 'probe', env=env))


def fixture(sides):
    return {
        'maps': [],
        'missions': [{'cookie': 1, 'over': False, 'password': '', 'squadGame': False,
                      'sides': sides}],
        # XXV_simple's own two ships hold ids 8096/8097 (the C# IsShipIdLive scan).
        'reservedShipIds': [8096, 8097],
    }


def normalize(stream):
    """Zero the PING echo's timeServer (bytes 8..12, the named per-run field)."""
    out = []
    for frame in stream:
        if frame['fmid'] not in OBSERVED:
            continue
        hex_bytes = bytearray(bytes.fromhex(frame['hex']))
        if frame['fmid'] == 35:
            hex_bytes[8:12] = b'\0\0\0\0'
        out.append((frame['fmid'], hex_bytes.hex()))
    return out


def start_harness(config_path):
    process = subprocess.Popen([str(RUST), str(config_path)], cwd=ROOT,
                               stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    line = process.stdout.readline().strip()
    if not line.startswith('port='):
        process.kill()
        raise RuntimeError(f'harness did not print a port: {line!r} '
                           f'{process.stderr.read()[:500]}')
    return process, int(line.split('=', 1)[1])


def main():
    SCRATCH.mkdir(parents=True, exist_ok=True)
    env = os.environ.copy()
    env.setdefault('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    subprocess.run([CARGO, 'build', '--locked', '--example', 'logon_serve'],
                   cwd=ROOT / 'src/Allegiance.Server.Rust', env={**env, 'TMPDIR': '/tmp'},
                   check=True, capture_output=True)
    sides = probe()['sides']
    config_path = SCRATCH / 'harness.json'
    config_path.write_text(json.dumps(fixture(sides), indent=1) + '\n')

    process, port = start_harness(config_path)
    try:
        rust_stream = json.loads(run('dotnet', ORACLE, 'client', port, env=env))
    finally:
        process.kill()
        process.wait(timeout=10)
    csharp_stream = json.loads(run('dotnet', ORACLE, 'server', env=env))

    rust_norm = normalize(rust_stream)
    csharp_norm = normalize(csharp_stream)
    print('rust harness frames: ' + ', '.join(f'{f}:{NAMES[f]}' for f, _ in rust_norm))
    print('csharp server frames: ' + ', '.join(f'{f}:{NAMES[f]}' for f, _ in csharp_norm))
    rust_ids = [f for f, _ in rust_norm]
    csharp_ids = [f for f, _ in csharp_norm]
    if rust_ids != csharp_ids:
        raise SystemExit(f'message order differs: rust {rust_ids} vs csharp {csharp_ids}')
    if rust_norm != csharp_norm:
        for index, (left, right) in enumerate(zip(rust_norm, csharp_norm)):
            if left != right:
                raise SystemExit(f'frame {index} ({NAMES[left[0]]}) differs after '
                                 f'normalising the per-run PING timeServer')
        raise SystemExit('stream length differs')
    counts = {name: rust_ids.count(fmid) for fmid, name in
              ((2, 'LOGONACK'), (11, 'STATIC_MAP_INFO'), (211, 'SIDE_ROSTER'),
               (35, 'PING'), (3, 'LOGOFF'))}
    print(f'streams byte-equal after the named per-run field: {counts} '
          f'({len(rust_norm)} frames each)')
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
