#!/usr/bin/env python3
"""Strict independent C#/Rust restart-and-rotation proof. Owns its .NET lock.

Runs the same frozen scripts through the UNMODIFIED production C# (the booted
Allegiance.Server's real `DeclareGameOver` → `RotateMissionAfterGameOver` →
`DrainPendingRotation` / `AdvanceAutoRestarts` paths) and the Rust
`rules::rotation` port, and requires byte-identical canonical traces: the
selected map/goal/civ/home receipt, the successor world seed and digest, the
migrated roster, the surviving retirement keys, the ordered rotation-plane
packets as raw hex, and the draw-visible seeds.

The C# driver re-asserts the script's frozen `initial` state against the live
production state before it runs (fail-closed), and every golden is a committed
file under `tools/rs-rotation-oracle/goldens/`.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'rs-oracle'))
from mutant_manifest import filter_cargo_manifest  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
GOLDENS = HERE / 'goldens'
WORKSPACE = ROOT / '.scratch/rs-h52b-workspace'
SCRIPTS = HERE / 'scripts'
CARGO = ROOT / 'src/Allegiance.Server.Rust/Cargo.toml'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
CS = HERE / 'bin/Release/net10.0/rs-rotation-oracle.dll'
RS = CRATE / 'target/debug/examples/rotation_oracle'

PACKET_IDS = [14, 37, 45, 46, 121, 123]


def run(*args, **kwargs):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, check=True, **kwargs)
    return result.stdout


def env():
    e = os.environ.copy()
    e.setdefault('NUGET_PACKAGES', str(WORKSPACE / 'nuget'))
    e.setdefault('NUGET_HTTP_CACHE_PATH', str(WORKSPACE / 'nuget-http'))
    e.setdefault('NUGET_FALLBACK_PACKAGES', str(Path.home() / '.nuget/packages'))
    e['ALLEGIANCE_ARTWORK_PATH'] = '/srv/corpus/Artwork'
    e['TMPDIR'] = '/tmp'
    e['PATH'] = str(Path.home() / '.cargo/bin') + os.pathsep + e['PATH']
    return e


def build(e):
    run('dotnet', 'build', HERE / 'rs-rotation-oracle.csproj', '-c', 'Release',
        '-p:NuGetAudit=false', '--disable-build-servers', '-nodeReuse:false',
        '-p:UseSharedCompilation=false', env=e)
    run('cargo', 'build', '--manifest-path', CARGO, '--locked', '--example',
        'rotation_oracle', env=e)


def dump(script, executable=None):
    executable = Path(executable or CS)
    cmd = (['dotnet', str(executable), 'diff', str(script)] if executable.suffix == '.dll'
           else [str(executable), str(script)])
    out = run(*cmd, env=env())
    return json.loads(out)


# ---------------------------------------------------------------------------
# Scripts (deterministic; every value that steers a draw is explicit).

def two_game(games_extra=None):
    games = [
        {"name": "RS-H52B A", "map": "m2xspiderw.igc", "teams": 2, "civIds": [25, 3],
         "sideNames": ["Alpha", "Bravo"], "civSeed": 5252, "civRotation": "alternate",
         "homeSwap": "alternate", "autoRestart": True, "restartCountdownSeconds": 60},
        {"name": "RS-H52B B", "map": "XXV_simple.igc", "teams": 2, "civIds": [18, 4],
         "sideNames": ["Charlie", "Delta"], "civSeed": 5253},
    ]
    for k, extra in enumerate(games_extra or []):
        games[k].update(extra)
    return games


def peers(count=2, second_mission=True):
    out = []
    for i in range(count):
        out.append({"peer": 11 + i, "name": f"Pilot {chr(65 + i)}", "side": i % 2, "game": 0})
    if second_mission:
        out.append({"peer": 13, "name": "Pilot C", "side": 0, "game": 1})
    return out


def latches():
    # (recipient, subject) keys: a migrant recipient, a non-migrant recipient,
    # and subjects of the retired world plus a subject live elsewhere.
    # Ids below the allocator's 8096 floor, so no burst can re-add a planted
    # key: a migrant recipient (11), two non-migrant recipients (99, 13) and a
    # second migrant-recipient key.
    return [{"recipient": 11, "ship": 7000}, {"recipient": 99, "ship": 7001},
            {"recipient": 13, "ship": 7002}, {"recipient": 11, "ship": 7003}]


def rotation_steps(with_advance=True, rotations=2):
    steps = [{"op": "snapshot", "nowMs": 0},
             {"op": "gameover", "game": 0, "winner": 0, "reason": "RS-H52B rotation 1",
              "nowMs": 100000},
             {"op": "drain", "nowMs": 100000},
             {"op": "snapshot", "nowMs": 100000}]
    if with_advance:
        steps.append({"op": "advance", "nowMs": 140000})
    if rotations > 1:
        steps.append({"op": "gameover", "game": 0, "winner": 1, "reason": "RS-H52B rotation 2",
                      "nowMs": 200000})
        steps.append({"op": "drain", "nowMs": 200000})
        steps.append({"op": "snapshot", "nowMs": 200000})
    return steps


def scripts():
    battery = {}
    battery['map-cycle-goal-cycle'] = {
        'serverSeed': 20261209, 'packetIds': PACKET_IDS,
        'mapRotation': {'mode': 'cycle', 'seed': 424242,
                        'entries': [{'map': 'm2xspiderw.igc'}, {'map': 'XXV_simple.igc'}]},
        'goalRotation': {'mode': 'cycle',
                         'entries': [{'name': 'conquest', 'goals': {'conquest': 100}},
                                     {'name': 'flags', 'goals': {'flags': 10}}]},
        'games': two_game(), 'autoNextMatch': {'enabled': True, 'intermissionSeconds': 30},
        'peers': peers(), 'latches': latches(), 'steps': rotation_steps(),
    }
    battery['map-random-goal-random'] = {
        'serverSeed': 20261210, 'packetIds': PACKET_IDS,
        'mapRotation': {'mode': 'random', 'seed': 9001,
                        'entries': [{'map': 'm2xspiderw.igc'},
                                    {'mapGen': {'type': 'SingleRing', 'seed': 777}},
                                    {'map': 'XXV_simple.igc'}]},
        'goalRotation': {'mode': 'random',
                         'entries': [{'name': 'kills', 'goals': {'kills': 20}},
                                     {'name': 'artifacts', 'goals': {'artifacts': 10}},
                                     {'name': 'flags', 'goals': {'flags': 10}}]},
        'games': two_game([{"civIds": [18, 4], "civSeed": 6161, "homeSwap": "off",
                            "autoRestart": True, "restartCountdownSeconds": 90}]),
        'autoNextMatch': {'enabled': False, 'intermissionSeconds': 0},
        'peers': peers(), 'latches': latches(),
        'steps': [{'op': 'snapshot', 'nowMs': 0},
                  {'op': 'gameover', 'game': 0, 'winner': 1, 'reason': 'random 1', 'nowMs': 100000},
                  {'op': 'drain', 'nowMs': 100000},
                  {'op': 'advance', 'nowMs': 175000},   # briefing warning (remaining 15)
                  {'op': 'advance', 'nowMs': 191000},   # deadline -> force-ready + start
                  {'op': 'gameover', 'game': 0, 'winner': 0, 'reason': 'random 2', 'nowMs': 300000},
                  {'op': 'drain', 'nowMs': 300000},
                  {'op': 'snapshot', 'nowMs': 300000}],
    }
    battery['fixed-map-random-civs'] = {
        'serverSeed': 20261211, 'packetIds': PACKET_IDS,
        'games': [{"name": "RS-H52B fixed", "map": "m2xspiderw.igc", "teams": 2,
                   "civIds": [-1, -1], "sideNames": ["Red", "Blue"], "civSeed": 424242,
                   "civRotation": "alternate", "homeSwap": "off",
                   "autoRestart": True, "restartCountdownSeconds": 45}],
        'autoNextMatch': {'enabled': True, 'intermissionSeconds': 20},
        'peers': peers(2, second_mission=False), 'latches': latches(),
        'steps': rotation_steps(),
    }
    battery['many-peers'] = {
        'serverSeed': 20261212, 'packetIds': PACKET_IDS,
        'mapRotation': {'mode': 'cycle', 'seed': 31337,
                        'entries': [{'map': 'm2xspiderw.igc'}, {'map': 'XXV_simple.igc'}]},
        'games': two_game([{"autoRestart": True, "restartCountdownSeconds": 30}]),
        'autoNextMatch': {'enabled': True, 'intermissionSeconds': 30},
        'peers': peers(10, second_mission=False),
        'latches': latches(),
        'steps': [{'op': 'snapshot', 'nowMs': 0},
                  {'op': 'gameover', 'game': 0, 'winner': 0, 'reason': 'many 1', 'nowMs': 100000},
                  {'op': 'drain', 'nowMs': 100000}, {'op': 'drain', 'nowMs': 100000},
                  {'op': 'drain', 'nowMs': 100000}, {'op': 'drain', 'nowMs': 100000},
                  {'op': 'drain', 'nowMs': 100000}, {'op': 'snapshot', 'nowMs': 100000},
                  {'op': 'gameover', 'game': 0, 'winner': 1, 'reason': 'many 2', 'nowMs': 200000},
                  {'op': 'drain', 'nowMs': 200000}, {'op': 'drain', 'nowMs': 200000},
                  {'op': 'drain', 'nowMs': 200000}, {'op': 'drain', 'nowMs': 200000},
                  {'op': 'drain', 'nowMs': 200000}, {'op': 'snapshot', 'nowMs': 200000}],
    }
    battery['seed-draw-divergence'] = {
        # RS-F06 — the rotation stream's second draw and the civ stream's first
        # draw diverge between `Random.Next()` and `Next(Int32.MaxValue)`: with
        # rotation seed 249 the successor-seed draw (match 2) differs, and with
        # civ seed 106 the civ-seed draw (match 2) differs. Before the fix the
        # C# and Rust traces disagree at `matchup.civSeed`/`matchup.map`;
        # after it they are byte-identical.
        'serverSeed': 20261213, 'packetIds': PACKET_IDS,
        'mapRotation': {'mode': 'cycle', 'seed': 249,
                        'entries': [{'map': 'm2xspiderw.igc'}, {'map': 'XXV_simple.igc'}]},
        'games': two_game([{"civSeed": 106}]),
        'autoNextMatch': {'enabled': True, 'intermissionSeconds': 30},
        'peers': peers(), 'latches': latches(), 'steps': rotation_steps(),
    }
    battery['map-one-entry'] = {
        'expectError': True, 'serverSeed': 1, 'packetIds': PACKET_IDS,
        'mapRotation': {'mode': 'cycle', 'seed': 1,
                        'entries': [{'map': 'm2xspiderw.igc'}]},
        'games': two_game(), 'autoNextMatch': {'enabled': True, 'intermissionSeconds': 30},
        'peers': [], 'latches': [], 'steps': [],
    }
    battery['invalid-map-name'] = {
        'expectError': True, 'serverSeed': 1, 'packetIds': PACKET_IDS,
        'mapRotation': {'mode': 'cycle', 'seed': 1,
                        'entries': [{'map': 'bad map.igc'}, {'map': 'm2xspiderw.igc'}]},
        'games': two_game(), 'autoNextMatch': {'enabled': True, 'intermissionSeconds': 30},
        'peers': [], 'latches': [], 'steps': [],
    }
    battery['invalid-mapgen-type'] = {
        'expectError': True, 'serverSeed': 1, 'packetIds': PACKET_IDS,
        'mapRotation': {'mode': 'cycle', 'seed': 1,
                        'entries': [{'mapGen': {'type': 'NotATopology'}}, {'map': 'm2xspiderw.igc'}]},
        'games': two_game(), 'autoNextMatch': {'enabled': True, 'intermissionSeconds': 30},
        'peers': [], 'latches': [], 'steps': [],
    }
    return battery


def make_workspace():
    """Seed the committed scripts with the C#-measured initial state (the
    fail-closed `initial` block), then freeze goldens."""
    if WORKSPACE.exists():
        shutil.rmtree(WORKSPACE)
    WORKSPACE.mkdir(parents=True)
    SCRIPTS.mkdir(exist_ok=True)
    GOLDENS.mkdir(exist_ok=True)
    for name, script in scripts().items():
        base = WORKSPACE / f'{name}.base.json'
        base.write_text(json.dumps(script, indent=1) + '\n')
        csharp = dump(base)
        if isinstance(csharp, list) and csharp:
            script['initial'] = csharp[0]['state']
        (SCRIPTS / f'{name}.json').write_text(json.dumps(script, indent=1) + '\n')


def mutant_crate(temp, replacements):
    """Copy the crate's real sources into the layout its include paths expect,
    mutate the rotation source, and build the example (debug)."""
    shutil.rmtree(temp, ignore_errors=True)
    root = Path(temp) / 'src/Allegiance.Server.Rust'
    root.mkdir(parents=True)
    shutil.copytree(CRATE / 'src', root / 'src')
    # `src/config.rs` embeds the oracle config schema by relative path.
    shutil.copytree(ROOT / 'tools/rs-oracle/config',
                    Path(temp) / 'tools/rs-oracle/config')
    (root / 'Cargo.toml').write_text(filter_cargo_manifest(
        (CRATE / 'Cargo.toml').read_text(),
        keep_examples=('rotation_oracle',),
        replacements=[('members = [".", "../../tools/rs-journal"]', 'members = [".",]')]))
    shutil.copy(HERE / 'main.rs', root / 'main.rs')
    shutil.copy(HERE / 'driver.rs', root / 'driver.rs')
    for relative, old, new in replacements:
        source = root / relative
        text = source.read_text()
        if old not in text:
            raise RuntimeError(f'mutant anchor missing in {relative}: {old[:70]}')
        source.write_text(text.replace(old, new, 1))
    run('cargo', 'build', '--manifest-path', root / 'Cargo.toml', '--example',
        'rotation_oracle', env=env())
    return root / 'target/debug/examples/rotation_oracle'


def first_difference(a, b, path=''):
    if type(a) is not type(b):
        return f'{path or "<root>"}: type {type(a).__name__} != {type(b).__name__}'
    if isinstance(a, dict):
        for key in sorted(set(a) | set(b)):
            if key not in a:
                return f'{path}.{key}: missing in C#'.lstrip('.')
            if key not in b:
                return f'{path}.{key}: missing in Rust'.lstrip('.')
            d = first_difference(a[key], b[key], f'{path}.{key}')
            if d:
                return d
        return None
    if isinstance(a, list):
        if len(a) != len(b):
            return f'{path}: length {len(a)} != {len(b)}'
        for i, (x, y) in enumerate(zip(a, b)):
            d = first_difference(x, y, f'{path}[{i}]')
            if d:
                return d
        return None
    if a != b:
        return f'{path}: {a!r} != {b!r}'
    return None


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'))


def sha(value):
    return hashlib.sha256(canonical(value).encode()).hexdigest()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--write', action='store_true', help='regenerate the goldens')
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--skip-controls', action='store_true')
    args = parser.parse_args()

    e = env()
    if not args.no_build:
        build(e)
    if args.write or not SCRIPTS.exists():
        if not args.write and not SCRIPTS.exists():
            raise SystemExit('missing committed scripts; run --write once')
        make_workspace()
    GOLDENS.mkdir(exist_ok=True)
    entries = sorted(SCRIPTS.glob('*.json'))
    entries = [(p.name.split('.json')[0], p) for p in entries]

    total_rows = 0
    total_packets = 0
    for name, path in entries:
        csharp = dump(path)
        rust = dump(path, executable=str(RS))
        if csharp != rust:
            differ = first_difference(csharp, rust)
            raise SystemExit(f'{name}: C#/Rust differ at {differ}')
        packets = sum(len(row['packets']) for row in csharp) if isinstance(csharp, list) else 0
        total_rows += len(csharp) if isinstance(csharp, list) else 0
        total_packets += packets
        golden = GOLDENS / f'{name}.json'
        if args.write:
            golden.write_text(json.dumps(rust, indent=1, ensure_ascii=False) + '\n')
        else:
            if not golden.exists():
                raise SystemExit(f'{name}: missing golden; run --write once')
            saved = json.loads(golden.read_text())
            if saved != rust:
                differ = first_difference(saved, rust)
                raise SystemExit(f'{name}: golden mismatch at {differ}')
        if isinstance(csharp, dict) and 'error' in csharp:
            print(f"{name}.script: refused with '{csharp['error']}' (C# and Rust equal)")
        else:
            print(f'{name}.script: {len(csharp)} rows / {packets} rotation-plane packets byte-equal')

    if not args.skip_controls:
        controls = [
            ('index-does-not-advance', ['map-cycle-goal-cycle', 'many-peers'], [
                ('src/rules/rotation/select.rs',
                 'MapMode::Cycle => (self.map_match % i64::from(len)) as i32,',
                 'MapMode::Cycle => 0,'),
            ]),
            ('successor-seed-from-wrong-draw', ['map-cycle-goal-cycle', 'many-peers'], [
                ('src/rules/rotation/select.rs',
                 'let drawn_seed = stream.next_i32();',
                 'let drawn_seed = stream.next_max(len).expect("entry count") + 100;'),
            ]),
        ]
        by_name = dict(entries)
        for label, script_names, replacements in controls:
            executable = mutant_crate(WORKSPACE / f'mutant-{label}', replacements)
            caught = False
            for script_name in script_names:
                golden = json.loads((GOLDENS / f'{script_name}.json').read_text())
                mutated = dump(by_name[script_name], executable=str(executable))
                differ = first_difference(golden, mutated)
                if differ is not None:
                    print(f'negative control {label}: caught at {script_name} field {differ}')
                    caught = True
                    break
            if not caught:
                raise SystemExit(f'negative control {label}: NOT caught')

    print(f'H52B independent restart/rotation oracle clean ({total_rows} scripted rows, '
          f'{total_packets} rotation-plane packets, {len(entries)} scripts)')


if __name__ == '__main__':
    main()
