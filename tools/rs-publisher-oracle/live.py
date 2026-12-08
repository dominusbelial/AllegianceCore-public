#!/usr/bin/env python3
"""RS-H60 genuine session (item 3).

The UNCHANGED client (`Allegiance.Core.Transport.TcpTransport` plus the shipped
`LogonRequest`/`PositionReq`/`Logoff` encoders) connects over real TCP, logs
on, chooses a side and receives the join/launch burst; then the scripted
broadcast frames are fed through the publisher of each arm — the Rust
`broadcast::publisher` served by `examples/join_serve` (RS-H25 reader + RS-H27
writer), and the production C# `BroadcastPublisher` of the unchanged server —
one snapshot per tick. The frames the client receives after ENTER_GAME must be
byte-equal between the arms for the same script.

1. the frames are generated once by the C# arm (`rs-publisher-oracle frame`),
   so both arms feed the very same literal bytes;
2. the world fixture is the RS-H53 probe's dump of the booted mission (the
   unchanged `rs-join-oracle probe`), so both arms boot the same map;

    python3 tools/rs-publisher-oracle/live.py
"""
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h60-live'
ORACLE = ROOT / 'tools/rs-publisher-oracle/bin/Debug/net10.0/rs-publisher-oracle.dll'
JOIN_ORACLE = ROOT / 'tools/rs-join-oracle/bin/Debug/net10.0/rs-join-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/join_serve'
CARGO = os.environ.get('CARGO', 'cargo')
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']
FRAME_COUNT = 2  # the brief requires at least two ticks


def run(*args, env=None, timeout=600):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env,
                            timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:3000]}')
    return result.stdout


def main():
    SCRATCH.mkdir(parents=True, exist_ok=True)
    env = os.environ.copy()
    env.setdefault('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    for project in ('tools/rs-publisher-oracle/rs-publisher-oracle.csproj',
                    'tools/rs-join-oracle/rs-join-oracle.csproj'):
        subprocess.run(['dotnet', 'build', str(ROOT / project), '-c', 'Debug', *BUILD],
                       cwd=ROOT, check=True, capture_output=True, env=env)
    subprocess.run([CARGO, 'build', '--locked', '--example', 'join_serve'],
                   cwd=ROOT / 'src/Allegiance.Server.Rust',
                   env={**env, 'TMPDIR': '/tmp'}, check=True, capture_output=True)

    # 1. The scripted frames, generated once by the C# arm.
    frames = run('dotnet', ORACLE, 'frame', FRAME_COUNT, env=env).decode().split()
    (SCRATCH / 'frames.json').write_text(json.dumps(frames) + '\n')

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
        'broadcast_script': {'frames': [{'bytes': frame, 'key': 0, 'guaranteed': True}
                                        for frame in frames]},
    }
    config_path = SCRATCH / 'harness.json'
    config_path.write_text(json.dumps(fixture, indent=1) + '\n')

    # Rust arm: the unchanged client against the Rust harness (publisher feed).
    process = subprocess.Popen([str(RUST), str(config_path)], cwd=ROOT,
                               stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    try:
        line = process.stdout.readline().strip()
        if not line.startswith('port='):
            raise RuntimeError(f'harness did not print a port: {line!r}')
        port = int(line.split('=', 1)[1])
        rust_stream = json.loads(run('dotnet', ORACLE, 'client', port, env=env))
    finally:
        process.kill()
        process.wait(timeout=10)

    # C# arm: the unchanged client against the unchanged C# server, whose
    # production publisher is fed the same script.
    csharp_stream = json.loads(run('dotnet', ORACLE, 'live-server', str(SCRATCH / 'frames.json'),
                                   env=env))

    def script_frames(stream):
        """The frames after ENTER_GAME whose hex is in the script, in order."""
        ids = [frame['fmid'] for frame in stream]
        if 128 not in ids:
            raise SystemExit('the client never received ENTER_GAME')
        after = stream[ids.index(128) + 1:]
        # The client records the message without the packet CRC; the script
        # frames carry it, so match on the message part (frame minus 8 hex
        # chars).
        wanted = {frame[:-8]: f'PING({i})' for i, frame in enumerate(frames)}
        return [(frame['fmid'], frame['hex']) for frame in after if frame['hex'] in wanted]

    rust = script_frames(rust_stream)
    csharp = script_frames(csharp_stream)
    if rust != csharp:
        for index, (left, right) in enumerate(zip(rust, csharp)):
            if left != right:
                raise SystemExit(f'published frame {index} differs: rust {left} vs csharp {right}')
        raise SystemExit(f'published frame count differs: rust {len(rust)} vs csharp {len(csharp)}')
    if len(rust) != FRAME_COUNT:
        raise SystemExit(f'expected {FRAME_COUNT} published frames, rust saw {len(rust)}')
    print(f'publisher-fed frames byte-equal: {len(rust)} frames over '
          f'{len(rust)} ticks (PING fmid {[fmid for fmid, _ in rust]})')
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    sys.exit(main())