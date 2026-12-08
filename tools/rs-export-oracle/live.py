#!/usr/bin/env python3
"""RS-H61 genuine session (item 3): two unchanged clients on two sides.

The UNCHANGED client (`Allegiance.Core.Transport.TcpTransport` plus the shipped
`LogonRequest`/`PositionReq`/`Logoff` encoders) connects over real TCP to the
Rust harness (`examples/join_serve`, the RS-H25 reader + RS-H27 writer), logs on
and joins a side. Two clients seat on side 0 and side 1; the harness then feeds
the export frames the Rust sweeps computed for each recipient through the RS-H60
publisher into that peer's writer.

The frames come from the C# arm of the differential on the same tape
(`live-session.script`), i.e. the C# server's production sweeps' per-recipient
bytes for the same script; each client's received export messages must equal
that peer's C# frames, byte for byte and in order.

    python3 tools/rs-export-oracle/live.py
"""
import json
import os
from pathlib import Path
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h61-live'
ORACLE = ROOT / 'tools/rs-export-oracle/bin/Debug/net10.0/rs-export-oracle.dll'
JOIN_ORACLE = ROOT / 'tools/rs-join-oracle/bin/Debug/net10.0/rs-join-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/join_serve'
CARGO = os.environ.get('CARGO', 'cargo')
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']
TAPE = ROOT / 'tools/rs-export-oracle/scripts/live-session.script'


def run(*args, env=None, timeout=600):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env,
                            timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:3000]}')
    return result.stdout


def messages(frame):
    """Split a packed frame's hex into its messages (each message minus the
    packet CRC)."""
    data = bytes.fromhex(frame)
    out = []
    pos = 0
    while pos + 4 <= len(data):
        cb = int.from_bytes(data[pos:pos + 2], 'little')
        if cb < 4 or pos + cb > len(data):
            break
        message = data[pos:pos + cb]
        out.append((int.from_bytes(message[2:4], 'little'), message.hex()))
        pos += cb
    return out


def main():
    SCRATCH.mkdir(parents=True, exist_ok=True)
    env = os.environ.copy()
    env.setdefault('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    for project in ('tools/rs-export-oracle/rs-export-oracle.csproj',
                    'tools/rs-join-oracle/rs-join-oracle.csproj'):
        subprocess.run(['dotnet', 'build', str(ROOT / project), '-c', 'Debug', *BUILD],
                       cwd=ROOT, check=True, capture_output=True, env=env)
    subprocess.run([CARGO, 'build', '--locked', '--example', 'join_serve'],
                   cwd=ROOT / 'src/Allegiance.Server.Rust',
                   env={**env, 'TMPDIR': '/tmp'}, check=True, capture_output=True)

    # 1. The C# server's per-recipient export frames for this script.
    trace = run('dotnet', ORACLE, TAPE, env=env).decode().splitlines()
    expected = {}
    feed = []
    for line in trace:
        if line.startswith('stats'):
            continue
        fields = dict(part.split('=', 1) for part in line.split() if '=' in part)
        peer = int(fields['peer'])
        expected.setdefault(peer, []).extend(messages(fields['hex']))
        feed.append({'peer': peer, 'hex': fields['hex']})
    (SCRATCH / 'csharp-frames.json').write_text(json.dumps(feed, indent=1) + '\n')

    # 2. The world fixture: the unchanged RS-H53 probe's dump.
    world = json.loads(run('dotnet', JOIN_ORACLE, 'probe', env=env))
    (SCRATCH / 'world.json').write_text(json.dumps(world, indent=1) + '\n')
    fixture = {
        'world': 'world.json',
        'config': {
            'maps': [{'file': 'XXV_simple', 'friendly': '25AnniSimple', 'teams': 2},
                     {'file': 'xxv_special', 'friendly': '25AnniSpecial', 'teams': 2}],
            'maxPlayersPerTeam': 1,
            'mission': {'cookie': 1, 'over': False, 'stage': 2, 'password': '',
                        'maxPlayersPerTeam': 1},
            'reservedShipIds': [npc['id'] for npc in world['npcs']],
        },
        'export_script': {'frames': feed},
    }
    fixture_path = SCRATCH / 'harness.json'
    fixture_path.write_text(json.dumps(fixture, indent=1) + '\n')

    # 3. Two unchanged clients, one per side, against the Rust harness.
    process = subprocess.Popen([str(RUST), str(fixture_path)], cwd=ROOT,
                               stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    try:
        line = process.stdout.readline().strip()
        if not line.startswith('port='):
            raise RuntimeError(f'harness did not print a port: {line!r}')
        port = int(line.split('=', 1)[1])
        seen = {}
        # Both seats must be live at once: the harness feeds the export frames
        # only once two clients are joined. Connect side 0 first (its connection
        # id is 1, matching the tape), then side 1 (id 2).
        first = subprocess.Popen(['dotnet', str(ORACLE), 'client',
                                  str(port), '0', 'ExpPilotA'],
                                 cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                 text=True, env=env)
        time.sleep(0.5)
        second = run('dotnet', ORACLE, 'client', port, '1', 'ExpPilotB', env=env)
        first_out = first.stdout.read()
        first.wait(timeout=10)
        stream = json.loads(first_out)
        seen[1] = [(frame['fmid'], frame['hex']) for frame in stream]
        seen[2] = [(frame['fmid'], frame['hex']) for frame in json.loads(second)]
    finally:
        process.kill()
        process.wait(timeout=10)

    # 4. Each client's received export messages equal its C# frames, in order.
    total = 0
    for conn, frames in sorted(expected.items()):
        wanted = list(frames)
        got = [item for item in seen.get(conn, []) if item in wanted]
        # Consume in order so a repeated message cannot satisfy two slots.
        ordered = []
        for item in seen.get(conn, []):
            if wanted and item == wanted[0]:
                ordered.append(item)
                wanted.pop(0)
        if wanted:
            raise SystemExit(f'peer {conn}: the client missed {len(wanted)} export message(s), '
                             f'first {wanted[0]}')
        if len(ordered) != len(frames):
            raise SystemExit(f'peer {conn}: expected {len(frames)} export messages, '
                             f'client saw {len(ordered)}')
        ids = [fmid for fmid, _ in ordered]
        print(f'peer {conn}: {len(ordered)} export messages byte-equal to the C# server '
              f'(fmid {ids})')
        total += len(ordered)
    print(f'export frames over the Rust sockets: {total} messages on 2 sides, '
          f'unchanged clients, byte-equal to the C# server for the same script')
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
