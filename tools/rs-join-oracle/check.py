#!/usr/bin/env python3
"""Independent C# regeneration and strict Rust byte equality for RS-H53.

Every scripted action list is replayed through the UNCHANGED production server
(`Server.TestProcessDatagram` for LOGONREQ/POSITIONREQ/LOGOFF and the production
`AdvanceSideSelection` drain on a booted mission, capturing each outbound packet
with its recipient through the server's own `_testSendCapture` seam) and through
the Rust `session::join` plane. Canonical dumps — the ordered per-recipient
packet list (recipient, message id, bytes) plus seat/side/home state — must
match byte for byte, then match the saved goldens.

The world fixture is the C# `probe` mode's dump of the booted mission (map
payloads, catalogs, params block, hulls, NPCs, side buckets), so both arms see
the same world.

    python3 tools/rs-join-oracle/check.py --write   # first run / refresh
    python3 tools/rs-join-oracle/check.py           # strict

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
WORKSPACE = ROOT / '.scratch/rs-h53-workspace'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-join-oracle/bin/Debug/net10.0/rs-join-oracle.dll'
RUST = CRATE / 'target/debug/examples/join'
CARGO = os.environ.get('CARGO', 'cargo')
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']

MAPS = [
    {'file': 'XXV_simple', 'friendly': '25AnniSimple', 'teams': 2},
    {'file': 'xxv_special', 'friendly': '25AnniSpecial', 'teams': 2},
]

MISSION = {
    'cookie': 1, 'over': False, 'stage': 2, 'password': '', 'squadGame': False,
    'maxPlayersPerTeam': 1, 'maxTeamImbalance': 0x7ffe, 'lockSides': False,
    'requireInvitation': False, 'allowDefections': False,
}


def run(*args, env=None, timeout=900, cwd=None):
    result = subprocess.run(list(map(str, args)), cwd=cwd or ROOT, capture_output=True,
                            env=env, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout


def build_csharp():
    subprocess.run(['dotnet', 'build', str(ROOT / 'tools/rs-join-oracle/rs-join-oracle.csproj'),
                    '-c', 'Debug', *BUILD], cwd=ROOT, check=True, capture_output=True)


def build_rust(cwd=None, offline=False):
    env = os.environ.copy()
    env['TMPDIR'] = '/tmp'
    args = [CARGO, 'build', '--example', 'join', '--offline' if offline else '--locked']
    subprocess.run(args, cwd=cwd or CRATE, env=env, check=True, capture_output=True)


def dump(script, executable=None):
    env = os.environ.copy()
    env['ALLEGIANCE_ARTWORK_PATH'] = env.get('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    if executable is None:
        out = run('dotnet', ORACLE, 'diff', script, env=env)
    else:
        out = run(executable, 'diff', script, env=env, timeout=300)
    return json.loads(out)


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
    """The recipient/fmid at the first differing packet, when the path names one."""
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


# ---------------------------------------------------------------------------
# Fixture + scripts.
# ---------------------------------------------------------------------------

def probe():
    env = os.environ.copy()
    env['ALLEGIANCE_ARTWORK_PATH'] = env.get('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    return json.loads(run('dotnet', ORACLE, 'probe', env=env))


def sides(world):
    return [{k: side[k] for k in ('id', 'civId', 'name', 'rgba')} for side in world['sides']]


def config(world, **overrides):
    explicit = overrides.pop('mission', 'unset')
    mission = dict(MISSION)
    if explicit not in ('unset', None):
        mission.update(explicit)
    base = {
        'maps': MAPS,
        'maxPlayersPerTeam': mission['maxPlayersPerTeam'],
        'maxTeamImbalance': mission['maxTeamImbalance'],
        'mission': dict(mission) if explicit is not None else None,
        'missions': [dict(mission, sides=sides(world))] if explicit is not None else [],
        'reservedShipIds': [npc['id'] for npc in world['npcs']],
    }
    base.update(overrides)
    return base


def logon(peer, now, name='Pilot', **extra):
    step = {'op': 'logon', 'peer': peer, 'nowMs': now, 'name': name,
            'version': 216, 'crcFileList': -1, 'cookie': 4294967295, 'time': 100}
    step.update(extra)
    return step


def scripts(world):
    battery = {}
    battery['single-join'] = {
        'config': config(world),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': 1},
            {'op': 'advance', 'peer': 11, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['auto-side'] = {
        'config': config(world),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': -1},
            {'op': 'advance', 'peer': 11, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['empty-mission'] = {
        'config': config(world, missions=[], mission=None),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'advance', 'peer': 11, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['occupied-mission'] = {
        'config': config(world),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, name='Host'),
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': 0},
            {'op': 'advance', 'peer': 11, 'nowMs': 0},
            {'op': 'join', 'peer': 12, 'nowMs': 0},
            logon(12, 0, name='Guest'),
            {'op': 'position', 'peer': 12, 'nowMs': 0, 'sideId': 1},
            {'op': 'advance', 'peer': 12, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 12, 'nowMs': 0},
        ],
    }
    battery['password-right'] = {
        'config': config(world, mission={'password': 'secret'}),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, password='secret'),
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': 0},
            {'op': 'advance', 'peer': 11, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['password-wrong'] = {
        'config': config(world, mission={'password': 'secret'}),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, password='bad'),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['full-mission'] = {
        'config': config(world),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, name='Host'),
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': 0},
            {'op': 'advance', 'peer': 11, 'nowMs': 0},
            {'op': 'join', 'peer': 12, 'nowMs': 0},
            logon(12, 0, name='Guest'),
            {'op': 'position', 'peer': 12, 'nowMs': 0, 'sideId': 0},
            {'op': 'advance', 'peer': 12, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 12, 'nowMs': 0},
        ],
    }
    battery['join-in-progress'] = {
        'config': config(world, mission={'stage': 2}),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': 0},
            {'op': 'advance', 'peer': 11, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['late-side-selection'] = {
        'config': config(world),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'advance', 'peer': 11, 'nowMs': 0},      # nothing requested yet
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
            {'op': 'position', 'peer': 11, 'nowMs': 500, 'sideId': 1},
            {'op': 'advance', 'peer': 11, 'nowMs': 500},
            {'op': 'snapshot', 'peer': 11, 'nowMs': 500},
        ],
    }
    battery['two-joins-one-tick'] = {
        'config': config(world),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, name='First'),
            {'op': 'join', 'peer': 12, 'nowMs': 0},
            logon(12, 0, name='Second'),
            {'op': 'position', 'peer': 12, 'nowMs': 0, 'sideId': 1},
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': 0},
            {'op': 'advance', 'peer': 0, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 0, 'nowMs': 0},
        ],
    }
    # The survivor keeps the mission alive: a mission whose last player leaves
    # rotates to a fresh NotStarted world (RS-H52's scope), which this session
    # does not own.
    battery['leave-then-rejoin'] = {
        'config': config(world, mission={'stage': 0}),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, name='First'),
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': 0},
            {'op': 'join', 'peer': 12, 'nowMs': 0},
            logon(12, 0, name='Held'),
            {'op': 'position', 'peer': 12, 'nowMs': 0, 'sideId': 1},
            {'op': 'advance', 'peer': 0, 'nowMs': 0},
            {'op': 'leave', 'peer': 11, 'nowMs': 100},
            {'op': 'join', 'peer': 13, 'nowMs': 200},
            logon(13, 0, name='First'),
            {'op': 'position', 'peer': 13, 'nowMs': 200, 'sideId': 0},
            {'op': 'advance', 'peer': 13, 'nowMs': 200},
            {'op': 'snapshot', 'peer': 13, 'nowMs': 200},
        ],
    }
    battery['leave-then-defect'] = {
        'config': config(world, mission={'stage': 0}),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, name='First'),
            {'op': 'position', 'peer': 11, 'nowMs': 0, 'sideId': 0},
            {'op': 'join', 'peer': 12, 'nowMs': 0},
            logon(12, 0, name='Held'),
            {'op': 'position', 'peer': 12, 'nowMs': 0, 'sideId': 1},
            {'op': 'advance', 'peer': 0, 'nowMs': 0},
            {'op': 'leave', 'peer': 11, 'nowMs': 100},
            {'op': 'join', 'peer': 13, 'nowMs': 200},
            logon(13, 0, name='First'),
            {'op': 'position', 'peer': 13, 'nowMs': 200, 'sideId': 1},
            {'op': 'advance', 'peer': 13, 'nowMs': 200},
            {'op': 'snapshot', 'peer': 13, 'nowMs': 200},
        ],
    }
    return battery


def make_workspace():
    if WORKSPACE.exists():
        shutil.rmtree(WORKSPACE)
    WORKSPACE.mkdir(parents=True)
    (WORKSPACE / 'goldens').mkdir()
    world = probe()
    (WORKSPACE / 'world.json').write_text(json.dumps(world, indent=1) + '\n')
    for name, script in scripts(world).items():
        script = {'world': 'world.json', **script}
        (WORKSPACE / f'{name}.script.json').write_text(
            json.dumps(script, indent=1, ensure_ascii=False) + '\n')


def mutant_crate(temp, replacements):
    """Copy the crate's real source into the layout its `include_str!` paths
    expect, mutate the join source, and build the example."""
    shutil.rmtree(temp, ignore_errors=True)
    root = Path(temp) / 'src/Allegiance.Server.Rust'
    root.mkdir(parents=True)
    shutil.copytree(CRATE / 'src', root / 'src')
    shutil.copytree(CRATE / 'examples', root / 'examples')
    shutil.copytree(ROOT / 'tools/rs-oracle/config', Path(temp) / 'tools/rs-oracle/config')
    lines = (CRATE / 'Cargo.toml').read_text().splitlines()
    kept, skip, in_dev = [], 0, False
    for line in lines:
        if line.strip() == '[[test]]':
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
    return root / 'target/debug/examples/join'


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--write', action='store_true', help='regenerate the goldens')
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--skip-controls', action='store_true')
    args = parser.parse_args()

    if not args.no_build:
        build_csharp()
        build_rust()
    if args.write or not WORKSPACE.exists():
        build_csharp()
        make_workspace()
    goldens = WORKSPACE / 'goldens'
    goldens.mkdir(exist_ok=True)
    entries = sorted(WORKSPACE.glob('*.script.json'), key=lambda p: p.name)
    entries = [(p.name.split('.script.')[0], p) for p in entries]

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
        print(f'{name}.script: {len(csharp)} rows / {sum(len(r["packets"]) for r in csharp)} '
              f'packets byte-equal')

    if not args.skip_controls:
        controls = [
            ('swapped-burst-pair', 'single-join', [
                ('src/session/join/engine.rs',
                 '        packets.push(Packet::single(peer, definition));\n'
                 '        packets.push(Packet::single(peer, burst::change_alliances(sides.len())));',
                 '        packets.push(Packet::single(peer, burst::change_alliances(sides.len())));\n'
                 '        packets.push(Packet::single(peer, definition));'),
            ]),
            ('wrong-home-sector', 'single-join', [
                ('src/session/join/engine.rs',
                 'sector_id: home.id,',
                 'sector_id: home.id + 1,'),
                ('src/session/join/engine.rs',
                 'burst::set_cluster(&body, home.id, ship_id, bits, self.tick, cookie_value)',
                 'burst::set_cluster(&body, home.id + 1, ship_id, bits, self.tick, cookie_value)'),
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
            spot = row_of(differ, mutated)
            packet = packet_of(differ, mutated)
            print(f'negative control {label}: caught at {script_name} step {spot} '
                  f'packet {packet} field {differ}')

    print(f'H53 independent mission join/roster oracle clean ({total_rows} scripted rows, '
          f'{total_packets} per-recipient packets, {len(entries)} scripts)')


if __name__ == '__main__':
    main()
