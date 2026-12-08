#!/usr/bin/env python3
"""RS-H53 genuine session (item 3).

The UNCHANGED client (`Allegiance.Core.Transport.TcpTransport` plus the shipped
`LogonRequest`/`PositionReq`/`Logoff` encoders) connects over real TCP, logs on,
chooses a side, receives the whole join/launch burst and logs off:

1. against a harness that serves the Rust join plane over the RS-H25 TCP reader
   and the RS-H27 output writer (`examples/join_serve`);
2. against the unchanged C# server (`dotnet rs-join-oracle server`).

Both message streams are compared byte for byte. The fixture world is the C#
probe's dump, so both arms start from the same map and catalogs.

    python3 tools/rs-join-oracle/live.py
"""
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h53-live'
ORACLE = ROOT / 'tools/rs-join-oracle/bin/Debug/net10.0/rs-join-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/join_serve'
CARGO = os.environ.get('CARGO', 'cargo')

# The join-plane observation set (the client-visible burst).
NAMES = {2: 'LOGONACK', 3: 'LOGOFF', 5: 'BUY_LOADOUT_ACK', 7: 'SET_CLUSTER',
         9: 'SET_BRIEFING_TEXT', 10: 'PLAYERINFO', 11: 'STATIC_MAP_INFO',
         13: 'RANK_INFO', 26: 'EXPORT', 37: 'MISSION_STAGE', 38: 'MISSIONDEF',
         42: 'DELPOSITIONREQ', 52: 'AUTO_ACCEPT', 61: 'DOCKED', 65: 'BUCKET_STATUS',
         89: 'TREASURE_SETS', 90: 'SHIP_STATUS', 95: 'JOINED_MISSION',
         115: 'SET_MONEY', 121: 'SET_TEAM_LEADER', 123: 'SET_MISSION_OWNER',
         124: 'QUIT_MISSION', 125: 'JOIN_SIDE', 128: 'ENTER_GAME',
         155: 'GAME_STATE', 191: 'CREATE_BUCKETS', 197: 'CHANGE_ALLIANCES',
         200: 'CLUSTERINFO', 211: 'SIDE_ROSTER', 991: 'TIMESCALE'}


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
    subprocess.run([CARGO, 'build', '--locked', '--example', 'join_serve'],
                   cwd=ROOT / 'src/Allegiance.Server.Rust', env={**env, 'TMPDIR': '/tmp'},
                   check=True, capture_output=True)
    world = probe()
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
    }
    config_path = SCRATCH / 'harness.json'
    config_path.write_text(json.dumps(fixture, indent=1) + '\n')

    process, port = start_harness(config_path)
    try:
        rust_stream = json.loads(run('dotnet', ORACLE, 'client', port, env=env))
    finally:
        process.kill()
        process.wait(timeout=10)
    csharp_stream = json.loads(run('dotnet', ORACLE, 'server', env=env))

    def normalize(stream):
        """The join-sync stream: logon through ENTER_GAME, with the named
        per-run clock fields zeroed — the SET_CLUSTER ship-update time and the
        SHIP_STATUS stateTime are each server's own sim tick. The C# server
        keeps ticking afterwards and its per-tick broadcast (SHIP_STATUS /
        EXPORT) is the broadcast plane, not the join burst — named below."""
        out = []
        for frame in stream:
            fmid = frame['fmid']
            data = bytearray(bytes.fromhex(frame['hex']))
            if fmid == 7:
                data[14:18] = b'\0\0\0\0'      # ServerShipUpdate.time
            elif fmid == 90:
                data[20:24] = b'\0\0\0\0'      # ShipStatus.StateTime
            out.append((fmid, data.hex()))
            if fmid == 128:  # ENTER_GAME ends the join burst
                break
        return out

    def post_burst(stream):
        ids = [frame['fmid'] for frame in stream]
        if 128 not in ids:
            return []
        return ids[ids.index(128) + 1:]

    rust_norm = normalize(rust_stream)
    csharp_norm = normalize(csharp_stream)
    print('rust harness frames: ' + ', '.join(f'{f}:{NAMES.get(f, f)}' for f, _ in rust_norm))
    print('csharp server frames: ' + ', '.join(f'{f}:{NAMES.get(f, f)}' for f, _ in csharp_norm))
    rust_ids = [f for f, _ in rust_norm]
    csharp_ids = [f for f, _ in csharp_norm]
    if rust_ids != csharp_ids:
        raise SystemExit(f'message order differs: rust {rust_ids} vs csharp {csharp_ids}')
    if rust_norm != csharp_norm:
        for index, (left, right) in enumerate(zip(rust_norm, csharp_norm)):
            if left != right:
                raise SystemExit(f'frame {index} ({NAMES.get(left[0], left[0])}) differs')
        raise SystemExit('stream length differs')
    counts = {}
    for fmid, _ in rust_norm:
        counts[fmid] = counts.get(fmid, 0) + 1
    print(f'join-sync streams byte-equal: {len(rust_norm)} frames, '
          f'{len(counts)} distinct ids, {sum(counts.values())} messages')
    print('post-burst per-tick frames (broadcast plane, excluded): '
          f'rust {post_burst(rust_stream)} csharp {post_burst(csharp_stream)}')
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
