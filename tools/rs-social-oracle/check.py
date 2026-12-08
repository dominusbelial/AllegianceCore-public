#!/usr/bin/env python3
"""Independent C# regeneration and strict Rust byte equality for RS-H55.

Every scripted action list is replayed through the UNCHANGED production server
(the production datagram handler on a booted mission, capturing each outbound
packet with its recipient through the server's own `_testSendCapture` seam) and
through the Rust `session::social` plane. Canonical dumps — the ordered
per-recipient packet list (recipient, message id, bytes) plus readiness, budget
and ballot state — must match byte for byte, then match the saved goldens.

    python3 tools/rs-social-oracle/check.py --write   # first run / refresh
    python3 tools/rs-social-oracle/check.py           # strict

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
WORKSPACE = ROOT / '.scratch/rs-h55-workspace'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-social-oracle/bin/Debug/net10.0/rs-social-oracle.dll'
RUST = CRATE / 'target/debug/examples/social'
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
    subprocess.run(['dotnet', 'build', str(ROOT / 'tools/rs-social-oracle/rs-social-oracle.csproj'),
                    '-c', 'Debug', *BUILD], cwd=ROOT, check=True, capture_output=True)


def build_rust(cwd=None, offline=False, example='social'):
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


SETUP_OPS = {'join', 'logon', 'position', 'advance'}


def strip_setup(rows):
    """Seat steps are RS-H53's join burst (its own oracle's scope); the social
    differential compares their STATE and every social step's packets."""
    for row in rows:
        if row.get('op') in SETUP_OPS:
            row['packets'] = []
    return rows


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


def config(world, teams=2, civ_ids=None, side_names=None, max_players=8, imbalance=1,
           stage=0, lock_sides=False, lock_team_settings=False, auto_start=True,
           min_players=1, minimum_players=1, allow_empty_teams=True, countdown=15,
           budget_max=1000, budget_cost=20, budget_refill=5, moderators=None):
    mission = {
        'cookie': 1, 'over': False, 'stage': stage, 'password': '', 'squadGame': False,
        'maxPlayersPerTeam': max_players, 'maxTeamImbalance': imbalance,
        'lockSides': lock_sides, 'requireInvitation': False, 'allowDefections': True,
        'sides': sides(world),
    }
    out = {
        'maps': MAPS,
        'teams': teams,
        'maxPlayersPerTeam': max_players,
        'maxTeamImbalance': imbalance,
        'allowDefections': True,
        'autoStart': auto_start,
        'minPlayersPerTeam': min_players,
        'minimumPlayersPerTeam': minimum_players,
        'allowEmptyTeams': allow_empty_teams,
        'startCountdownSeconds': countdown,
        'lockTeamSettings': lock_team_settings,
        'chatBudgetMax': budget_max,
        'chatBudgetCost': budget_cost,
        'chatBudgetRefillPerTick': budget_refill,
        'mission': dict(mission),
        'missions': [dict(mission)],
        'reservedShipIds': [npc['id'] for npc in world['npcs']],
    }
    if civ_ids:
        out['civIds'] = civ_ids
    if side_names:
        out['sideNames'] = side_names
    if moderators:
        out['moderatorAccounts'] = moderators
    return out


def logon(peer, now=0, name='Pilot', **extra):
    step = {'op': 'logon', 'peer': peer, 'nowMs': now, 'name': name,
            'version': 216, 'crcFileList': -1, 'cookie': 4294967295, 'time': 100}
    step.update(extra)
    return step


def seat(peer, side, now=0, name=None, **extra):
    return [
        {'op': 'join', 'peer': peer, 'nowMs': now},
        logon(peer, now, name or f'Pilot{peer}', **extra),
        {'op': 'position', 'peer': peer, 'nowMs': now, 'sideId': side},
        {'op': 'advance', 'peer': peer, 'nowMs': now},
    ]


def seat_many(peers):
    steps = []
    for spec in peers:
        peer, side, name = spec[0], spec[1], spec[2]
        extra = spec[3] if len(spec) > 3 else {}
        steps += seat(peer, side, 0, name, **extra)
    return steps


def chat(peer, target, message, recipient=-1, now=0, **extra):
    step = {'op': 'chat', 'peer': peer, 'nowMs': now, 'target': target,
            'recipient': recipient, 'message': message}
    step.update(extra)
    return step


TWO = [(11, 0, 'Host'), (12, 1, 'Guest')]
THREE_SEATS = [(11, 0, 'Host'), (13, 1, 'Rival'), (12, 0, 'Mate')]


def scripts(world2, world3):
    battery = {}

    # ── 1. audiences: every wired chat target, no echo, truncation ────────
    battery['audiences'] = {
        'config': config(world2),
        'steps': seat_many(THREE_SEATS) + [
            chat(11, 0, 'hello everyone'),                    # Everyone (incl. sender)
            chat(11, 5, 'hello team'),                        # Team (side 0, incl. sender)
            chat(12, 5, 'reply team'),
            chat(11, 6, 'psst rival', recipient=13),          # whisper cross-side: same-side filter
            chat(12, 6, 'psst host', recipient=11),           # whisper same-side, no echo
            chat(12, 12, 'group host', recipient=11),         # Group == Individual
            chat(12, 13, 'group noecho', recipient=11),       # GroupNoEcho == Individual
            chat(11, 10, 'sector all', recipient=1),          # AllSector
            chat(11, 11, 'sector friends', recipient=1),      # FriendlySector (side 0)
            chat(11, 1, 'leaders channel'),                   # Leaders
            {'op': 'command', 'peer': 12, 'shipPeer': 12, 'cid': 1, 'objectType': 0, 'objectId': 13},
            chat(12, 8, 'wing zero', recipient=0),            # Wing 0 (leader only, side 0)
            chat(11, 14, 'no selection target'),              # NoSelection: dropped
            chat(11, 5, 'x' * 300),                           # length cap 255 + trailing trim
            chat(11, 5, 'trailing spaces        '),           # CB_ZTS trim
        ],
    }

    # ── 2. budget: paid/unpaid, debt floor, refill ────────────────────────
    battery['budget'] = {
        'config': config(world2, budget_max=40, budget_cost=20, budget_refill=5),
        'steps': seat_many(TWO) + [
            chat(11, 0, 'one'),
            chat(11, 0, 'two'),
            chat(11, 0, 'three'),                             # budget 0: allowed, debt -20
            chat(11, 0, 'four'),                              # -20: dropped, floor
            chat(11, 13, 'free one', recipient=12),           # unpaid: budget >= cost rule
            chat(11, 13, 'free two', recipient=12),
            {'op': 'tick', 'peer': 11, 'nowMs': 1000},
            {'op': 'tick', 'peer': 11, 'nowMs': 2000},
            {'op': 'tick', 'peer': 11, 'nowMs': 3000},
            {'op': 'tick', 'peer': 11, 'nowMs': 4000},
            {'op': 'tick', 'peer': 11, 'nowMs': 5000},
            chat(11, 0, 'refilled'),                          # +5 per tick x5 → 5... still short
            chat(11, 0, 'still short'),
        ],
    }

    # ── 3. moderation: refusals then a leader kick and an owner #ban ──────
    battery['moderation'] = {
        'config': config(world2),
        'steps': seat_many(THREE_SEATS + [(14, 0, 'Fourth')]) + [
            # unprivileged / malformed boots: no packets
            {'op': 'quit', 'peer': 12, 'shipPeer': 14, 'reason': 0},          # non-leader boot
            {'op': 'quit', 'peer': 11, 'shipPeer': 14, 'reason': 8},          # wrong reason
            {'op': 'quit', 'peer': 11, 'shipId': 999, 'reason': 0},           # unknown ship
            {'op': 'quit', 'peer': 13, 'shipPeer': 11, 'reason': 0},          # other side
            # authorized leader boot of a teammate
            {'op': 'quit', 'peer': 11, 'shipPeer': 14, 'reason': 0, 'message': 'booted you'},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['moderation-locked'] = {
        'config': config(world2, stage=2, lock_team_settings=True),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'quit', 'peer': 11, 'shipPeer': 12, 'reason': 0},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    # A team-lobby member (pending switch) is the owner's #ban target.
    battery['moderation-ban'] = {
        'config': config(world2),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'autoaccept', 'peer': 13, 'sideId': 1, 'accept': False},
            {'op': 'switch', 'peer': 12, 'sideId': 1},                        # pending → lobby
            chat(11, 5, '#ban Rival'),                                         # not a lobby name
            chat(12, 5, '#ban Rival'),                                         # non-owner: relayed
            chat(11, 5, '#ban Mate'),                                          # owner boots lobby
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    # A moderator bearer boots a player of another side.
    battery['moderation-moderator'] = {
        'config': config(world2, moderators=['MODSECRET']),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'credential', 'peer': 11, 'cdKey': 'guess'},
            {'op': 'quit', 'peer': 11, 'shipPeer': 13, 'reason': 2},          # wrong bearer: refused
            {'op': 'credential', 'peer': 11, 'cdKey': 'MODSECRET'},
            {'op': 'quit', 'peer': 11, 'shipPeer': 13, 'reason': 2, 'message': 'mod boot'},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    # ── 4. ballots: create, duplicate reply, mutiny gate, tie, expiry ─────
    battery['ballots'] = {
        'config': config(world2),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'stage', 'stage': 2},
            chat(11, 5, '#list'),
            chat(11, 5, '#mutiny'),                            # leader cannot mutiny
            chat(12, 5, '#resign'),                            # ballot 0 to side 0
            chat(12, 5, '#resign'),                            # already in progress reply
            {'op': 'vote', 'peer': 11, 'ballotId': 0, 'agree': False},        # 1 for / 1 against: tie
            {'op': 'vote', 'peer': 13, 'ballotId': 0, 'agree': True},         # ineligible voter
            {'op': 'vote', 'peer': 11, 'ballotId': 7, 'agree': True},         # unknown ballot
            {'op': 'tick', 'peer': 11, 'nowMs': 1000},          # both side-0 votes in → defeated
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    # Expiry exactly on the deadline tick: 30 s after creation, `now > exp`.
    battery['ballot-deadline'] = {
        'config': config(world2),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'stage', 'stage': 2},
            chat(12, 5, '#draw'),                              # expires at 30000 ms
            {'op': 'tick', 'peer': 12, 'nowMs': 30000},        # not yet (strict >)
            {'op': 'snapshot', 'peer': 12},
            {'op': 'tick', 'peer': 12, 'nowMs': 30001},        # resolves: tie → defeated
            {'op': 'snapshot', 'peer': 12},
        ],
    }

    # OfferDraw passes (one for, nobody against) → announcement + AcceptDraw.
    battery['ballot-draw-chain'] = {
        'config': config(world2),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'stage', 'stage': 2},
            chat(11, 5, '#draw'),
            {'op': 'vote', 'peer': 12, 'ballotId': 0, 'agree': True},
            {'op': 'tick', 'peer': 11, 'nowMs': 2000},
            {'op': 'vote', 'peer': 13, 'ballotId': 1, 'agree': True},
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    # ── 5. ready / start ─────────────────────────────────────────────────
    battery['ready-start'] = {
        'config': config(world2, stage=0),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'ready', 'peer': 11, 'ready': True},
            {'op': 'ready', 'peer': 12, 'ready': False},
            {'op': 'forceready', 'peer': 12, 'sideId': 0, 'force': True},     # not leader: refused
            {'op': 'forceready', 'peer': 11, 'sideId': 1, 'force': True},     # wrong side: ignored
            {'op': 'forceready', 'peer': 11, 'sideId': 0, 'force': True},
            {'op': 'ready', 'peer': 13, 'ready': True},                       # side 1 ready
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['start-not-owner'] = {
        'config': config(world2, stage=0),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'start', 'peer': 12},                       # refused: not owner
            {'op': 'start', 'peer': 11},                       # FAllReady fails: side 1 empty
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    battery['start-owner'] = {
        'config': config(world2, stage=0, minimum_players=1),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'ready', 'peer': 11, 'ready': True},
            {'op': 'ready', 'peer': 12, 'ready': True},
            {'op': 'ready', 'peer': 13, 'ready': True},
            {'op': 'start', 'peer': 11},                       # countdown begins
            {'op': 'snapshot', 'peer': 11},
        ],
    }

    # ── 6. command relay (ORDER_CHANGE edge sweep) ────────────────────────
    battery['command-relay'] = {
        'config': config(world2),
        'steps': seat_many(THREE_SEATS) + [
            {'op': 'command', 'peer': 11, 'shipPeer': 11, 'cid': 5, 'objectType': 1, 'objectId': 77},
            {'op': 'sweep'},                                   # first observation latches only
            {'op': 'command', 'peer': 11, 'shipPeer': 11, 'cid': 3, 'objectType': 1, 'objectId': 77},
            {'op': 'sweep'},                                   # change relayed to side 0 minus own
            {'op': 'command', 'peer': 13, 'shipPeer': 13, 'cid': 1, 'objectType': 0, 'objectId': 11},
            {'op': 'sweep'},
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
    mission = {
        'cookie': 1, 'over': False, 'stage': 0, 'password': '', 'squadGame': False,
        'maxPlayersPerTeam': 4, 'maxTeamImbalance': 1, 'lockSides': False,
        'requireInvitation': False, 'allowDefections': True, 'sides': sides_node,
    }
    cfg = {
        'maps': MAPS,
        'teams': teams,
        'maxPlayersPerTeam': 4,
        'maxTeamImbalance': 1,
        'allowDefections': True,
        'mission': dict(mission),
        'missions': [dict(mission)],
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
    parser.add_argument('--only', default=None, help='one script name')
    args = parser.parse_args()

    if not args.no_build:
        build_csharp()
        build_rust()
        build_rust(example='social_serve')
    WORKSPACE.mkdir(parents=True, exist_ok=True)
    world2 = probe_world(placeholder(2), 'base2')
    world3 = probe_world(placeholder(3, THREE_CIVS, THREE_NAMES), 'base3')

    goldens = WORKSPACE / 'goldens'
    goldens.mkdir(exist_ok=True)
    entries = []
    for name, script in scripts(world2, world3).items():
        if args.only and name != args.only:
            continue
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
        csharp = strip_setup(dump(path))
        rust = strip_setup(dump(path, executable=str(RUST)))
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
            ('skipped-leader-check', 'moderation', [
                ('src/session/social.rs',
                 '            if target.side_id != sender.side_id || side.leader != Some(sender.ship_id) {\n'
                 '                return Vec::new();\n'
                 '            }',
                 '            if false {\n'
                 '                return Vec::new();\n'
                 '            }'),
            ]),
            ('echoed-whisper', 'audiences', [
                ('src/session/social.rs',
                 '        self.select_targets(side_id, chat);',
                 '        self.select_targets(ship_id, side_id, chat);'),
                ('src/session/social.rs',
                 '    fn select_targets(&mut self, sender_side: i16, chat: &Chat) {',
                 '    fn select_targets(&mut self, sender_ship: i16, sender_side: i16, chat: &Chat) {'),
                ('src/session/social.rs',
                 '                        && seat.ship_id == chat.recipient\n'
                 '                        && seat.side_id == sender_side',
                 '                        && (seat.ship_id == chat.recipient || seat.ship_id == sender_ship)\n'
                 '                        && seat.side_id == sender_side'),
            ]),
        ]
        by_name = dict(entries)
        for label, script_name, replacements in controls:
            if script_name not in by_name:
                continue
            golden = json.loads((goldens / f'{script_name}.json').read_text())
            executable = mutant_crate(WORKSPACE / f'mutant-{label}', replacements)
            mutated = strip_setup(dump(by_name[script_name], executable=str(executable)))
            differ = first_difference(golden, mutated)
            if differ is None:
                raise SystemExit(f'negative control {label}: NOT caught')
            spot, packet, field = locate(golden, mutated, differ)
            print(f'negative control {label}: caught at {script_name} step {spot} '
                  f'packet {packet} field {field}')

    print(f'H55 independent social oracle clean ({total_rows} scripted rows, '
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
    return root / 'target/debug/examples/social'


if __name__ == '__main__':
    main()
