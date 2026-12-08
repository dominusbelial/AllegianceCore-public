#!/usr/bin/env python3
"""Independent C# regeneration and strict Rust byte equality for RS-H54.

Every scripted action list is replayed through the UNCHANGED production server
(the production datagram handler on a booted mission, capturing each outbound
packet with its recipient through the server's own `_testSendCapture` seam) and
through the Rust `session::team` plane. Canonical dumps — the ordered
per-recipient packet list (recipient, message id, bytes) plus seat/side/owner
state — must match byte for byte, then match the saved goldens.

The world fixture is the C# `probe` mode's dump of the booted mission for the
script's own config (map payloads, catalogs, params block, hulls, NPCs, side
buckets, civilisation ids), so both arms see the same world.

    python3 tools/rs-team-oracle/check.py --write   # first run / refresh
    python3 tools/rs-team-oracle/check.py           # strict

Negative controls compile real source mutants in a disposable scratch copy of
the crate; the tree is never mutated.
"""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[2]
WORKSPACE = ROOT / '.scratch/rs-h54-workspace'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-team-oracle/bin/Debug/net10.0/rs-team-oracle.dll'
RUST = CRATE / 'target/debug/examples/team'
CARGO = os.environ.get('CARGO', 'cargo')
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']

MAPS = [
    {'file': 'XXV_simple', 'friendly': '25AnniSimple', 'teams': 2},
    {'file': 'xxv_special', 'friendly': '25AnniSpecial', 'teams': 2},
]
THREE_CIVS = [1, 3, 2]
THREE_NAMES = ['Alpha', 'Bravo', 'Charlie']


def run(*args, env=None, timeout=900, cwd=None):
    result = subprocess.run(list(map(str, args)), cwd=cwd or ROOT, capture_output=True,
                            env=env, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout


def build_csharp():
    subprocess.run(['dotnet', 'build', str(ROOT / 'tools/rs-team-oracle/rs-team-oracle.csproj'),
                    '-c', 'Debug', *BUILD], cwd=ROOT, check=True, capture_output=True)


def build_rust(cwd=None, offline=False, example='team'):
    env = os.environ.copy()
    env['TMPDIR'] = '/tmp'
    args = [CARGO, 'build', '--example', example, '--offline' if offline else '--locked']
    subprocess.run(args, cwd=cwd or CRATE, env=env, check=True, capture_output=True)


def dump(script, executable=None):
    env = os.environ.copy()
    env['ALLEGIANCE_ARTWORK_PATH'] = env.get('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    if executable is None:
        out = run('dotnet', ORACLE, 'diff', script, env=env)
    else:
        out = run(executable, 'diff', script, env=env, timeout=300)
    return json.loads(out)


def probe(config_path):
    env = os.environ.copy()
    env['ALLEGIANCE_ARTWORK_PATH'] = env.get('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    return json.loads(run('dotnet', ORACLE, 'probe', config_path, env=env))


def all_differences(a, b, path='', out=None):
    if out is None:
        out = []
    if isinstance(a, dict) and isinstance(b, dict):
        for key in sorted(set(a) | set(b)):
            if key not in a or key not in b:
                out.append(f'{path}.{key}')
            else:
                all_differences(a[key], b[key], f'{path}.{key}', out)
    elif isinstance(a, list) and isinstance(b, list):
        for index, (left, right) in enumerate(zip(a, b)):
            all_differences(left, right, f'{path}[{index}]', out)
        if len(a) != len(b):
            out.append(f'{path}.length')
    elif a != b:
        out.append(path)
    return out


def first_difference(a, b):
    diffs = all_differences(a, b)
    if not diffs:
        return None
    return min(diffs, key=lambda path: (path.count('['), len(path)))


def row_of(path, rows):
    if not path:
        return None
    index = path.find('[')
    if index < 0:
        return None
    end = path.find(']', index)
    try:
        step = int(path[index + 1:end])
    except ValueError:
        return None
    if 0 <= step < len(rows):
        row = rows[step]
        return {'step': row.get('step'), 'op': row.get('op')}
    return None


def packet_of(path, rows):
    if not path:
        return None
    marker = path.find('.packets[')
    if marker < 0:
        return None
    start = marker + len('.packets[')
    end = path.find(']', start)
    try:
        step = int(path[1:path.find(']')])
        index = int(path[start:end])
    except ValueError:
        return None
    packets = rows[step].get('packets') if 0 <= step < len(rows) else None
    if not packets or index >= len(packets):
        return None
    packet = packets[index]
    return {'recipient': packet['recipient'],
            'fmid': packet['messages'][0]['fmid'] if packet['messages'] else None}


def locate(golden, mutated, differ):
    """Name the step, the first differing packet's recipient/fmid and the
    field path — a length-only diff still names the concrete packet."""
    spot = row_of(differ, mutated)
    packet = packet_of(differ, mutated)
    if packet is not None:
        return spot, packet, differ
    if not spot:
        return spot, packet, differ
    step = spot['step']
    left = golden[step]['packets'] if step < len(golden) else []
    right = mutated[step]['packets'] if step < len(mutated) else []
    for index in range(max(len(left), len(right))):
        if index >= len(left) or index >= len(right) or left[index] != right[index]:
            source = right[index] if index < len(right) else left[index]
            packet = {'recipient': source['recipient'],
                      'fmid': source['messages'][0]['fmid'] if source['messages'] else None}
            field = differ if differ else f'[{step}].packets[{index}]'
            if index < len(left) and index < len(right):
                inner = first_difference(left[index], right[index])
                if inner:
                    field = f'[{step}].packets[{index}]' + inner
            return spot, packet, field
    return spot, packet, differ


# ---------------------------------------------------------------------------
# Fixture + scripts.
# ---------------------------------------------------------------------------

def sides(world):
    return [{k: side[k] for k in ('id', 'civId', 'name', 'rgba')} for side in world['sides']]


def config(world, teams=2, civ_ids=None, side_names=None, max_players=4, imbalance=1,
           squad=False, defections=True, stage=0, lock_sides=False, lock_team_settings=False):
    mission = {
        'cookie': 1, 'over': False, 'stage': stage, 'password': '', 'squadGame': squad,
        'maxPlayersPerTeam': max_players, 'maxTeamImbalance': imbalance,
        'lockSides': lock_sides, 'requireInvitation': False,
        'allowDefections': defections, 'sides': sides(world),
    }
    out = {
        'maps': MAPS,
        'teams': teams,
        'maxPlayersPerTeam': max_players,
        'maxTeamImbalance': imbalance,
        'allowDefections': defections,
        'squadGame': squad,
        'lockTeamSettings': lock_team_settings,
        'mission': dict(mission),
        'missions': [dict(mission)],
        'reservedShipIds': [npc['id'] for npc in world['npcs']],
    }
    if civ_ids:
        out['civIds'] = civ_ids
    if side_names:
        out['sideNames'] = side_names
    return out


def three(world3, **kwargs):
    return config(world3, teams=3, civ_ids=THREE_CIVS, side_names=THREE_NAMES, **kwargs)


def logon(peer, now=0, name='Pilot', **extra):
    step = {'op': 'logon', 'peer': peer, 'nowMs': now, 'name': name,
            'version': 216, 'crcFileList': -1, 'cookie': 4294967295, 'time': 100}
    step.update(extra)
    return step


def seat(peer, side, now=0, name=None):
    return [
        {'op': 'join', 'peer': peer, 'nowMs': now},
        logon(peer, now, name or f'Pilot{peer}'),
        {'op': 'position', 'peer': peer, 'nowMs': now, 'sideId': side},
        {'op': 'advance', 'peer': peer, 'nowMs': now},
    ]


def seat_many(peers):
    steps = []
    for peer, side, name in peers:
        steps += seat(peer, side, 0, name)
    return steps


def fnv1a(text):
    h = 2166136261
    for ch in text:
        h ^= ord(ch)
        h = (h * 16777619) & 0xFFFFFFFF
    return h - 0x100000000 if h & 0x80000000 else h


TWO = [(11, 0, 'Host'), (12, 1, 'Guest')]


def scripts(world2, world3):
    battery = {}

    battery['wrong-role'] = {
        'config': config(world2),
        'steps': seat_many(TWO) + [
            {'op': 'missionparams', 'peer': 12, 'conquestPercentage': 100},
            {'op': 'teaminfo', 'peer': 11, 'sideId': 1, 'squadId': -1, 'name': 'Nope'},
            {'op': 'alliance', 'peer': 12, 'sideId': 0, 'sideAlly': 1},
            {'op': 'locksides', 'peer': 12, 'lock': True},
            {'op': 'owner', 'peer': 11, 'sideId': 1, 'bot': False},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['wrong-stage'] = {
        'config': config(world2, stage=2),
        'steps': seat_many(TWO) + [
            {'op': 'missionparams', 'peer': 11, 'conquestPercentage': 100,
             'nMaxPlayersPerTeam': 5},
            {'op': 'teaminfo', 'peer': 11, 'sideId': 0, 'squadId': -1, 'name': 'Late'},
            {'op': 'alliance', 'peer': 11, 'sideId': 0, 'sideAlly': 1},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['grow-3-sides'] = {
        'config': config(world2),
        'steps': seat_many(TWO) + [
            {'op': 'missionparams', 'peer': 11, 'conquestPercentage': 100,
             'nTeams': 3, 'nMaxPlayersPerTeam': 3, 'rgCivId': [1, 3, 2]},
            {'op': 'snapshot', 'peer': 11},
            {'op': 'missionparams', 'peer': 11, 'conquestPercentage': 100, 'nTeams': 2},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['alliance-3'] = {
        'config': three(world3),
        'steps': seat_many(TWO) + [
            {'op': 'alliance', 'peer': 11, 'sideId': 0, 'sideAlly': 1},
            {'op': 'snapshot', 'peer': 11},
            {'op': 'alliance', 'peer': 11, 'sideId': 2, 'sideAlly': 0},
            {'op': 'snapshot', 'peer': 11},
            {'op': 'alliance', 'peer': 11, 'sideId': 0, 'sideAlly': -1},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['owner-transfer'] = {
        'config': config(world2),
        'steps': seat_many(TWO) + [
            {'op': 'owner', 'peer': 12, 'sideId': 1, 'bot': True},
            {'op': 'missionparams', 'peer': 11, 'conquestPercentage': 100,
             'nMaxPlayersPerTeam': 3},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['switch-request-accept'] = {
        'config': three(world3),
        'steps': seat_many(TWO) + [
            {'op': 'autoaccept', 'peer': 12, 'sideId': 1, 'accept': False},
            {'op': 'switch', 'peer': 11, 'sideId': 1},
            {'op': 'posack', 'peer': 12, 'shipPeer': 11, 'sideId': 1, 'accepted': True},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['switch-request-decline'] = {
        'config': three(world3),
        'steps': seat_many(TWO) + [
            {'op': 'autoaccept', 'peer': 12, 'sideId': 1, 'accept': False},
            {'op': 'switch', 'peer': 11, 'sideId': 1},
            {'op': 'posack', 'peer': 12, 'shipPeer': 11, 'sideId': 1, 'accepted': False},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['lock-sides'] = {
        'config': three(world3),
        'steps': seat_many(TWO) + [
            {'op': 'locksides', 'peer': 11, 'lock': True},
            {'op': 'switch', 'peer': 12, 'sideId': 0},
            {'op': 'snapshot', 'peer': 12},
        ],
    }

    battery['team-imbalance'] = {
        'config': three(world3, max_players=5, imbalance=0x7FFE, stage=2),
        'steps': seat_many(TWO) + [
            {'op': 'rank', 'peer': 11, 'rank': 6},
            {'op': 'rank', 'peer': 12, 'rank': 6},
            {'op': 'switch', 'peer': 12, 'sideId': 0},
            {'op': 'snapshot', 'peer': 12},
        ],
    }

    battery['rank-bounds'] = {
        'config': three(world3),
        'steps': seat_many(TWO) + [
            {'op': 'rank', 'peer': 12, 'rank': 6},
            {'op': 'missionparams', 'peer': 11, 'conquestPercentage': 100, 'iMaxRank': 5},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['squad-join-boot'] = {
        'config': three(world3),
        'steps': seat_many(TWO) + [
            {'op': 'squads', 'peer': 11,
             'squads': [{'id': 's1', 'name': 'Blue Squad', 'canLead': True},
                        {'id': 's2', 'name': 'Red Squad', 'canLead': True}]},
            {'op': 'squads', 'peer': 12,
             'squads': [{'id': 's1', 'name': 'Blue Squad', 'canLead': False}]},
            {'op': 'missionparams', 'peer': 11, 'conquestPercentage': 100,
             'bits': {'squadGame': True}},
            {'op': 'switch', 'peer': 12, 'sideId': 0},
            {'op': 'teaminfo', 'peer': 11, 'sideId': 0, 'squadId': fnv1a('s2'), 'name': ''},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['leader-leave'] = {
        'config': three(world3),
        'steps': seat_many(TWO) + [
            {'op': 'leave', 'peer': 11, 'nowMs': 100},
            {'op': 'snapshot', 'peer': 12},
        ],
    }

    battery['leader-succession'] = {
        'config': three(world3),
        'steps': seat_many(TWO) + [
            {'op': 'autoaccept', 'peer': 11, 'sideId': 0, 'accept': False},
            {'op': 'switch', 'peer': 12, 'sideId': 0},
            {'op': 'posack', 'peer': 11, 'shipPeer': 12, 'sideId': 0, 'accepted': True},
            {'op': 'leave', 'peer': 11, 'nowMs': 100},
            {'op': 'snapshot', 'peer': 12},
        ],
    }

    return battery


def probe_world(cfg, name):
    probe_path = WORKSPACE / f'probe-{name}.json'
    probe_path.write_text(json.dumps(cfg, indent=1) + '\n')
    return probe(probe_path)


def placeholder(teams, civ_ids=None, names=None):
    sides_node = [{'id': i, 'civId': 1, 'name': 'x', 'rgba': [0, 0, 0, 1065353216]}
                  for i in range(teams)]
    cfg = {
        'maps': MAPS,
        'teams': teams,
        'maxPlayersPerTeam': 4,
        'maxTeamImbalance': 1,
        'allowDefections': True,
        'mission': {
            'cookie': 1, 'over': False, 'stage': 0, 'password': '', 'squadGame': False,
            'maxPlayersPerTeam': 4, 'maxTeamImbalance': 1, 'lockSides': False,
            'requireInvitation': False, 'allowDefections': True, 'sides': sides_node,
        },
        'missions': [{
            'cookie': 1, 'over': False, 'stage': 0, 'password': '', 'squadGame': False,
            'maxPlayersPerTeam': 4, 'maxTeamImbalance': 1, 'lockSides': False,
            'requireInvitation': False, 'allowDefections': True, 'sides': sides_node,
        }],
        'reservedShipIds': [],
    }
    if civ_ids:
        cfg['civIds'] = civ_ids
    if names:
        cfg['sideNames'] = names
    return cfg


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--write', action='store_true', help='regenerate the goldens')
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--skip-controls', action='store_true')
    args = parser.parse_args()

    if not args.no_build:
        build_csharp()
        build_rust()
        build_rust(example='team_serve')
    WORKSPACE.mkdir(parents=True, exist_ok=True)
    world2 = probe_world(placeholder(2), 'base2')
    world3 = probe_world(placeholder(3, THREE_CIVS, THREE_NAMES), 'base3')

    goldens = WORKSPACE / 'goldens'
    goldens.mkdir(exist_ok=True)
    entries = []
    for name, script in scripts(world2, world3).items():
        cfg = script['config']
        world_path = WORKSPACE / f'world-{name}.json'
        if not world_path.exists():
            world_path.write_text(json.dumps(probe_world(cfg, name), indent=1) + '\n')
        script = {'world': world_path.name, **script}
        script_path = WORKSPACE / f'{name}.script.json'
        script_path.write_text(json.dumps(script, indent=1, ensure_ascii=False) + '\n')
        entries.append((name, script_path))

    total_rows = 0
    total_packets = 0
    for name, path in entries:
        csharp = dump(path)
        rust = dump(path, executable=str(RUST))
        if csharp != rust:
            differ = first_difference(csharp, rust)
            spot = row_of(differ, csharp)
            packet = packet_of(differ, csharp)
            raise SystemExit(f'{name}: C#/Rust differ at {differ} (step {spot}, packet {packet})')
        total_rows += len(csharp)
        total_packets += sum(len(row['packets']) for row in csharp)
        golden = goldens / f'{name}.json'
        if args.write:
            golden.write_text(json.dumps(rust, indent=1, ensure_ascii=False) + '\n')
        else:
            if not golden.exists():
                raise SystemExit(f'{name}: missing golden; run --write once')
            saved = json.loads(golden.read_text())
            if saved != rust:
                differ = first_difference(saved, rust)
                spot = row_of(differ, rust)
                raise SystemExit(f'{name}: golden mismatch at {differ} (step {spot})')
        print(f'{name}.script: {len(csharp)} rows / '
              f'{sum(len(r["packets"]) for r in csharp)} packets byte-equal')

    if not args.skip_controls:
        controls = [
            ('skipped-owner-check', 'wrong-role', [
                ('src/session/team/mod.rs',
                 '        if !team.is_owner_peer(peer) {\n'
                 '            return Vec::new();\n'
                 '        }\n'
                 '        let current = team.params;',
                 '        let current = team.params;'),
            ]),
            ('wrong-side-count-rule', 'grow-3-sides', [
                ('src/session/team/mod.rs',
                 '    if new_teams > team.sides.len() as i16 {',
                 '    if new_teams > team.sides.len() as i16 + 1 {'),
            ]),
        ]
        by_name = dict(entries)
        for label, script_name, replacements in controls:
            golden = json.loads((goldens / f'{script_name}.json').read_text())
            executable = mutant_crate(WORKSPACE / f'mutant-{label}', replacements)
            mutated = dump(by_name[script_name], executable=str(executable))
            differ = first_difference(golden, mutated)
            if differ is None:
                raise SystemExit(f'negative control {label}: NOT caught')
            spot, packet, field = locate(golden, mutated, differ)
            print(f'negative control {label}: caught at {script_name} step {spot} '
                  f'packet {packet} field {field}')

    print(f'H54 independent team/owner/params oracle clean ({total_rows} scripted rows, '
          f'{total_packets} per-recipient packets, {len(entries)} scripts)')


def mutant_crate(temp, replacements):
    shutil.rmtree(temp, ignore_errors=True)
    root = Path(temp) / 'src/Allegiance.Server.Rust'
    root.mkdir(parents=True)
    shutil.copytree(CRATE / 'src', root / 'src')
    shutil.copytree(CRATE / 'examples', root / 'examples')
    shutil.copytree(ROOT / 'tools/rs-oracle/config', Path(temp) / 'tools/rs-oracle/config')
    lines = (CRATE / 'Cargo.toml').read_text().splitlines()
    kept, skip, in_dev = [], 0, False
    for line in lines:
        if line.strip() in ('[[test]]', '[[example]]'):
            skip = 2
            continue
        if skip:
            skip -= 1
            continue
        if line.strip() == '[dev-dependencies]':
            in_dev = True
            continue
        if in_dev and line.startswith('['):
            in_dev = False
        if in_dev:
            continue
        kept.append(line.replace('members = [".", "../../tools/rs-journal"]', 'members = ["."]')
                    .replace('path = "../../src/Allegiance.Server.Rust/examples/',
                             'path = "examples/'))
    (root / 'Cargo.toml').write_text('\n'.join(kept) + '\n')
    for relative, old, new in replacements:
        source = root / relative
        text = source.read_text()
        if old not in text:
            raise RuntimeError(f'mutant anchor missing in {relative}: {old[:70]}')
        source.write_text(text.replace(old, new, 1))
    build_rust(root, offline=True)
    return root / 'target/debug/examples/team'


if __name__ == '__main__':
    main()
