#!/usr/bin/env python3
"""RS-H54 genuine session (item 3).

Two UNCHANGED clients (`Allegiance.Core.Transport.TcpTransport` plus the
shipped `LogonRequest`/`PositionReq`/`MissionParamsMsg` codecs) log on, pick
different sides, receive the whole join/launch burst, then the first re-sends a
mission-parameter block (concession goal + a smaller per-team cap):

1. against a harness that serves the Rust team plane over the RS-H25 TCP reader
   and the RS-H27 output writer (`examples/team_serve`);
2. against the unchanged C# server (`dotnet rs-team-oracle server <fixture>`).

Both client streams are compared: the join burst up to ENTER_GAME byte for byte
after normalising the two named per-run clock fields, then the post-burst team
messages (MISSIONDEF/SIDE_INACTIVE/CHANGE_ALLIANCES/SIDE_ROSTER/SET_TEAM_INFO/
AUTO_ACCEPT/leader+owner/join+quit/DELPOSITIONREQ/POSITIONREQ/LOCK_SIDES).

    python3 tools/rs-team-oracle/live.py
"""
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h54-live'
ORACLE = ROOT / 'tools/rs-team-oracle/bin/Debug/net10.0/rs-team-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/team_serve'
CARGO = os.environ.get('CARGO', 'cargo')

TEAM_IDS = {15, 38, 40, 42, 44, 52, 68, 121, 123, 124, 125, 126, 197, 211}
NAMES = {3: 'LOGOFF', 7: 'SET_CLUSTER', 15: 'SET_TEAM_INFO', 38: 'MISSIONDEF',
         40: 'POSITIONREQ', 42: 'DELPOSITIONREQ', 44: 'LOCK_SIDES', 52: 'AUTO_ACCEPT',
         68: 'SIDE_INACTIVE', 121: 'SET_TEAM_LEADER', 123: 'SET_MISSION_OWNER',
         124: 'QUIT_MISSION', 125: 'JOIN_SIDE', 126: 'QUIT_SIDE', 128: 'ENTER_GAME',
         197: 'CHANGE_ALLIANCES', 211: 'SIDE_ROSTER'}


def run(*args, env=None, timeout=120):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env,
                            timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout


def probe(cfg, path):
    env = os.environ.copy()
    env.setdefault('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    path.write_text(json.dumps(cfg, indent=1) + '\n')
    return json.loads(run('dotnet', ORACLE, 'probe', path, env=env))


def start_harness(config_path):
    process = subprocess.Popen([str(RUST), str(config_path)], cwd=ROOT,
                               stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    line = process.stdout.readline().strip()
    if not line.startswith('port='):
        process.kill()
        raise RuntimeError(f'harness did not print a port: {line!r} '
                           f'{process.stderr.read()[:500]}')
    return process, int(line.split('=', 1)[1])


def normalize(stream, post=False):
    """The join-sync prefix (through ENTER_GAME) with the named per-run clock
    fields zeroed, or the post-burst team messages."""
    out = []
    entered = False
    for frame in stream:
        fmid = frame['fmid']
        data = bytearray(bytes.fromhex(frame['hex']))
        if fmid == 7:
            data[14:18] = b'\0\0\0\0'      # ServerShipUpdate.time
        elif fmid == 90:
            data[20:24] = b'\0\0\0\0'      # ShipStatus.StateTime
        terminal = fmid in (128, 155)   # ENTER_GAME, or the lobby burst's GAME_STATE
        if post:
            if entered and fmid in TEAM_IDS:
                out.append((fmid, data.hex()))
            if terminal:
                entered = True
        else:
            if entered:
                continue
            out.append((fmid, data.hex()))
            if terminal:
                entered = True
    return out


def main():
    SCRATCH.mkdir(parents=True, exist_ok=True)
    env = os.environ.copy()
    env.setdefault('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    subprocess.run([CARGO, 'build', '--locked', '--example', 'team_serve'],
                   cwd=ROOT / 'src/Allegiance.Server.Rust', env={**env, 'TMPDIR': '/tmp'},
                   check=True, capture_output=True)
    maps = [{'file': 'XXV_simple', 'friendly': '25AnniSimple', 'teams': 2},
            {'file': 'xxv_special', 'friendly': '25AnniSpecial', 'teams': 2}]
    placeholder = {
        'maps': maps, 'teams': 2, 'maxPlayersPerTeam': 4, 'maxTeamImbalance': 1,
        'allowDefections': True,
        'mission': {'cookie': 1, 'over': False, 'stage': 0, 'password': '', 'squadGame': False,
                    'maxPlayersPerTeam': 4, 'maxTeamImbalance': 1, 'lockSides': False,
                    'requireInvitation': False, 'allowDefections': True,
                    'sides': [{'id': 0, 'civId': 1, 'name': 'x', 'rgba': [0, 0, 0, 1065353216]},
                              {'id': 1, 'civId': 3, 'name': 'y', 'rgba': [0, 0, 0, 1065353216]}]},
        'missions': [{'cookie': 1, 'over': False, 'stage': 0, 'password': '', 'squadGame': False,
                      'maxPlayersPerTeam': 4, 'maxTeamImbalance': 1, 'lockSides': False,
                      'requireInvitation': False, 'allowDefections': True,
                      'sides': [{'id': 0, 'civId': 1, 'name': 'x', 'rgba': [0, 0, 0, 1065353216]},
                                {'id': 1, 'civId': 3, 'name': 'y', 'rgba': [0, 0, 0, 1065353216]}]}],
        'reservedShipIds': [],
    }
    world = probe(placeholder, SCRATCH / 'probe.json')
    sides = [{k: side[k] for k in ('id', 'civId', 'name', 'rgba')} for side in world['sides']]
    placeholder['mission']['sides'] = sides
    placeholder['missions'][0]['sides'] = sides
    placeholder['reservedShipIds'] = [npc['id'] for npc in world['npcs']]
    (SCRATCH / 'world.json').write_text(json.dumps(world, indent=1) + '\n')
    fixture = {'world': 'world.json', 'config': placeholder}
    fixture_path = SCRATCH / 'fixture.json'
    fixture_path.write_text(json.dumps(fixture, indent=1) + '\n')

    process, port = start_harness(fixture_path)
    try:
        rust = json.loads(run('dotnet', ORACLE, 'client', port, 'TeamPilotA', env=env))
    finally:
        process.kill()
        process.wait(timeout=10)
    csharp = json.loads(run('dotnet', ORACLE, 'server', fixture_path, env=env))

    ok = True
    for who in ('a', 'b'):
        for mode, post in (('join-sync', False), ('team', True)):
            left = normalize(rust[who], post=post)
            right = normalize(csharp[who], post=post)
            ids_l = [f for f, _ in left]
            ids_r = [f for f, _ in right]
            label = f'client {who} {mode}'
            if ids_l != ids_r:
                ok = False
                print(f'{label}: message order differs: rust {ids_l} vs csharp {ids_r}')
                continue
            if left != right:
                ok = False
                for index, (frame_l, frame_r) in enumerate(zip(left, right)):
                    if frame_l != frame_r:
                        print(f'{label}: frame {index} ({NAMES.get(frame_l[0], frame_l[0])}) differs')
                        break
                continue
            print(f'{label}: {len(left)} frames byte-equal '
                  f'({", ".join(str(f) for f in ids_l)})')
    if not ok:
        raise SystemExit('RS-H54 live streams differ')
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
