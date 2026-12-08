#!/usr/bin/env python3
"""RS-H55 genuine session (item 3).

Two UNCHANGED clients (`Allegiance.Core.Transport.TcpTransport` plus the
shipped `LogonRequest`/`PositionReq`/`ChatMessage`/`Vote`/`PlayerReady` codecs)
log on, take the same side, chat (everyone/team/whisper), mark ready (the
ready-up countdown starts the lone side), then start a `#resign` ballot and vote
on it:

1. against a harness that serves the Rust social plane over the RS-H25 TCP
   reader and the RS-H27 output writer (`examples/social_serve`);
2. against the unchanged C# server (`dotnet rs-social-oracle server <fixture>`).

Both client streams are compared: the join burst up to the lobby GAME_STATE /
ENTER_GAME byte for byte after normalising the named per-run clock fields, then
the post-burst social messages (CHATMESSAGE/SET_START_TIME/MISSION_STAGE/PING/
BALLOT/PLAYER_READY/TEAM_READY/JOIN_SIDE/ENTER_GAME) in order.

    python3 tools/rs-social-oracle/live.py
"""
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h55-live'
ORACLE = ROOT / 'tools/rs-social-oracle/bin/Debug/net10.0/rs-social-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/social_serve'
CARGO = os.environ.get('CARGO', 'cargo')

SOCIAL_IDS = {10, 14, 17, 23, 35, 37, 45, 46, 52, 65, 125, 126, 128, 191}
NAMES = {2: 'LOGONACK', 7: 'SET_CLUSTER', 14: 'SET_START_TIME', 17: 'BALLOT',
         23: 'CHATMESSAGE', 35: 'PING', 37: 'MISSION_STAGE', 45: 'PLAYER_READY',
         46: 'TEAM_READY', 52: 'AUTO_ACCEPT', 65: 'BUCKET_STATUS', 125: 'JOIN_SIDE',
         126: 'QUIT_SIDE', 128: 'ENTER_GAME', 155: 'GAME_STATE', 191: 'CREATE_BUCKETS'}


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
    """The join-sync prefix (through GAME_STATE/ENTER_GAME) with the named
    per-run clock fields zeroed, or the post-burst social messages."""
    out = []
    entered = False
    for frame in stream:
        fmid = frame['fmid']
        data = bytearray(bytes.fromhex(frame['hex']))
        if fmid == 7:
            data[14:18] = b'\0\0\0\0'      # ServerShipUpdate.time
        elif fmid == 90:
            data[20:24] = b'\0\0\0\0'      # ShipStatus.StateTime
        elif fmid == 35:
            data[8:12] = b'\0\0\0\0'       # Ping.TimeServer (the countdown clock sample)
        elif fmid == 14:
            data[4:8] = b'\0\0\0\0'        # SET_START_TIME.TimeStart (per-run deadline)
        elif fmid == 17:
            data[16:20] = b'\0\0\0\0'      # BALLOT.TimeExpiration (per-run deadline)
        terminal = fmid in (128, 155)   # ENTER_GAME, or the lobby burst's GAME_STATE
        if post:
            if entered and fmid in SOCIAL_IDS:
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
    subprocess.run([CARGO, 'build', '--locked', '--example', 'social_serve'],
                   cwd=ROOT / 'src/Allegiance.Server.Rust', env={**env, 'TMPDIR': '/tmp'},
                   check=True, capture_output=True)
    maps = [{'file': 'XXV_simple', 'friendly': '25AnniSimple', 'teams': 2},
            {'file': 'xxv_special', 'friendly': '25AnniSpecial', 'teams': 2}]
    placeholder = {
        'maps': maps, 'teams': 2, 'maxPlayersPerTeam': 8, 'maxTeamImbalance': 32767,
        'allowDefections': True, 'autoStart': True, 'minPlayersPerTeam': 1,
        'minimumPlayersPerTeam': 0, 'allowEmptyTeams': True,
        'startCountdownSeconds': 1,
        'mission': {'cookie': 1, 'over': False, 'stage': 0, 'password': '', 'squadGame': False,
                    'maxPlayersPerTeam': 8, 'maxTeamImbalance': 32767, 'lockSides': False,
                    'requireInvitation': False, 'allowDefections': True,
                    'sides': [{'id': 0, 'civId': 1, 'name': 'Alpha',
                               'rgba': [0, 0, 0, 1065353216]},
                              {'id': 1, 'civId': 3, 'name': 'Bravo',
                               'rgba': [0, 0, 0, 1065353216]}]},
        'missions': [{'cookie': 1, 'over': False, 'stage': 0, 'password': '', 'squadGame': False,
                      'maxPlayersPerTeam': 8, 'maxTeamImbalance': 32767, 'lockSides': False,
                      'requireInvitation': False, 'allowDefections': True,
                      'sides': [{'id': 0, 'civId': 1, 'name': 'Alpha',
                                 'rgba': [0, 0, 0, 1065353216]},
                                {'id': 1, 'civId': 3, 'name': 'Bravo',
                                 'rgba': [0, 0, 0, 1065353216]}]}],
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
        rust = json.loads(run('dotnet', ORACLE, 'client', port, env=env))
    finally:
        process.kill()
        process.wait(timeout=10)
    csharp = json.loads(run('dotnet', ORACLE, 'server', fixture_path, env=env))

    ok = True
    for who in ('a', 'b'):
        for mode, post in (('join-sync', False), ('social', True)):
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
        raise SystemExit('RS-H55 live streams differ')
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
