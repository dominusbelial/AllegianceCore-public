#!/usr/bin/env python3
"""RS-H55 performance note (report only).

Chat fan-out (Everyone), a whisper and one ballot create+resolve per iteration,
measured at 1 and 200 seated players on both arms:

* C#: the unchanged production dispatch (`rs-social-oracle bench <script>`),
  Debug build.
* Rust: `examples/social bench <script>` with a counting global allocator,
  release build.

    python3 tools/rs-social-oracle/bench.py
"""
import json
import os
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h55-bench'
ORACLE = ROOT / 'tools/rs-social-oracle/bin/Debug/net10.0/rs-social-oracle.dll'
CARGO = os.environ.get('CARGO', 'cargo')
RUST = ROOT / 'src/Allegiance.Server.Rust/target/release/examples/social'


def run(*args, env=None, timeout=1200):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env,
                            timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:3000]}')
    return result.stdout


def main():
    SCRATCH.mkdir(parents=True, exist_ok=True)
    env = os.environ.copy()
    env.setdefault('ALLEGIANCE_ARTWORK_PATH', '/srv/corpus/Artwork')
    subprocess.run(['cargo', 'build', '--release', '--locked', '--example', 'social'],
                   cwd=ROOT / 'src/Allegiance.Server.Rust', env={**env, 'TMPDIR': '/tmp'},
                   check=True, capture_output=True)
    maps = [{'file': 'XXV_simple', 'friendly': '25AnniSimple', 'teams': 2},
            {'file': 'xxv_special', 'friendly': '25AnniSpecial', 'teams': 2}]
    placeholder = {
        'maps': maps, 'teams': 2, 'maxPlayersPerTeam': 250, 'maxTeamImbalance': 1,
        'chatBudgetMax': 200000, 'chatBudgetCost': 20, 'chatBudgetRefillPerTick': 5,
        'allowDefections': True,
        'mission': {'cookie': 1, 'over': False, 'stage': 2, 'password': '', 'squadGame': False,
                    'maxPlayersPerTeam': 250, 'maxTeamImbalance': 1,
        'chatBudgetMax': 200000, 'chatBudgetCost': 20, 'chatBudgetRefillPerTick': 5, 'lockSides': False,
                    'requireInvitation': False, 'allowDefections': True,
                    'sides': [{'id': 0, 'civId': 1, 'name': 'Alpha',
                               'rgba': [0, 0, 0, 1065353216]},
                              {'id': 1, 'civId': 3, 'name': 'Bravo',
                               'rgba': [0, 0, 0, 1065353216]}]},
        'missions': [{'cookie': 1, 'over': False, 'stage': 2, 'password': '', 'squadGame': False,
                      'maxPlayersPerTeam': 250, 'maxTeamImbalance': 1,
        'chatBudgetMax': 200000, 'chatBudgetCost': 20, 'chatBudgetRefillPerTick': 5, 'lockSides': False,
                      'requireInvitation': False, 'allowDefections': True,
                      'sides': [{'id': 0, 'civId': 1, 'name': 'Alpha',
                                 'rgba': [0, 0, 0, 1065353216]},
                                {'id': 1, 'civId': 3, 'name': 'Bravo',
                                 'rgba': [0, 0, 0, 1065353216]}]}],
        'reservedShipIds': [],
    }
    probe_path = SCRATCH / 'probe.json'
    probe_path.write_text(json.dumps(placeholder, indent=1) + '\n')
    world = json.loads(run('dotnet', ORACLE, 'probe', probe_path, env=env))
    sides = [{k: side[k] for k in ('id', 'civId', 'name', 'rgba')} for side in world['sides']]
    placeholder['mission']['sides'] = sides
    placeholder['missions'][0]['sides'] = sides
    placeholder['reservedShipIds'] = [npc['id'] for npc in world['npcs']]
    (SCRATCH / 'world.json').write_text(json.dumps(world, indent=1) + '\n')

    rows = []
    for players in (1, 200):
        script = {'world': 'world.json', 'config': placeholder, 'players': players}
        path = SCRATCH / f'bench-{players}.json'
        path.write_text(json.dumps(script, indent=1) + '\n')
        csharp = json.loads(run('dotnet', ORACLE, 'bench', path, env=env, timeout=1800))
        rust = json.loads(run(RUST, 'bench', path, env=env, timeout=1800))
        rows.append((players, csharp, rust))

    print(f'| op | players | Rust release µs/op | C# Debug µs/op | Rust packets/op | '
          f'Rust allocs/op | Rust B/op |')
    print(f'| --- | ---: | ---: | ---: | ---: | ---: | ---: |')
    for players, csharp, rust in rows:
        for key, label in (('fanOut', 'chat everyone'), ('whisper', 'whisper'),
                           ('ballot', 'ballot create+resolve'), ('dropped', 'chat (budget empty)')):
            iterations = rust['iterations']
            packets = rust[f'{key}Packets'] / iterations
            allocs = rust.get(f'{key}Allocations')
            bytes_ = rust.get(f'{key}AllocatedBytes')
            print(f'| {label} | {players} | {rust[f"{key}Microseconds"]:.2f} | '
                  f'{csharp.get(f"{key}Microseconds", 0):.2f} | {packets:.1f} | '
                  f'{"n/a" if allocs is None else f"{allocs / iterations:.1f}"} | '
                  f'{"n/a" if bytes_ is None else f"{bytes_ / iterations:.0f}"} |')
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
