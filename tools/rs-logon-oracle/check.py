#!/usr/bin/env python3
"""Independent C# regeneration and strict Rust byte equality for RS-H34.

Every scripted action list is replayed through the UNCHANGED production server
(`Server.Dispatch.cs` LOGONREQ / PING / LOGOFF on a booted instance, the exact
outbound packets captured by the server's own `_testSendCapture` seam) and
through the Rust `session::logon` module. Canonical dumps must match byte for
byte, then match the saved goldens (deterministic scripts only; the scripts
whose tokens/jtis are generated per run are compared C#-vs-Rust within the run).

No key material is committed: the disposable trust root, the issued tokens and
the scripts/goldens are generated at run time into
`.scratch/rs-h34-workspace/` (gitignored). Negative controls compile real
source mutants in a disposable scratch copy of the crate; the tree is never
mutated.

    python3 tools/rs-logon-oracle/check.py --write   # first run / refresh
    python3 tools/rs-logon-oracle/check.py           # strict
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

ROOT = Path(__file__).resolve().parents[2]
WORKSPACE = ROOT / '.scratch/rs-h34-workspace'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-logon-oracle/bin/Debug/net10.0/rs-logon-oracle.dll'
IDENTITY = ROOT / 'tools/rs-identity-oracle/bin/Debug/net10.0/rs-identity-oracle.dll'
RUST = CRATE / 'target/debug/examples/logon'
CARGO = os.environ.get('CARGO', 'cargo')
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']

# Only files RS-H34 owns are pinned — never a shared file (Cargo.toml, lib.rs,
# session.rs, ledgers, glossary).
ISSUER = 'https://lobby.invalid'
ACCOUNT = 'feedfacefeedfacefeedfacefeedface'


def run(*args, env=None, timeout=900):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env,
                            timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout


def build_csharp():
    subprocess.run(['dotnet', 'build', str(ROOT / 'tools/rs-logon-oracle/rs-logon-oracle.csproj'),
                    '-c', 'Debug', *BUILD], cwd=ROOT, check=True, capture_output=True)
    if not IDENTITY.exists():
        subprocess.run(['dotnet', 'build', str(ROOT / 'tools/rs-identity-oracle/rs-identity-oracle.csproj'),
                        '-c', 'Debug', *BUILD], cwd=ROOT, check=True, capture_output=True)


def build_rust(cwd=None, offline=False):
    env = os.environ.copy()
    env['TMPDIR'] = '/tmp'
    args = [CARGO, 'build', '--example', 'logon', '--offline' if offline else '--locked']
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
        return {'step': rows[step].get('step'), 'op': rows[step].get('op')}
    return None


# ---------------------------------------------------------------------------
# Fixture + script generation.
# ---------------------------------------------------------------------------

SIDES = [
    {'id': 0, 'civId': 1, 'name': 'Alpha', 'rgba': [1060945085, 1059102881, 0, 1065353216]},
    {'id': 1, 'civId': 3, 'name': 'Bravo', 'rgba': [0, 1057655435, 1062853082, 1065353216]},
]
MAPS = [
    {'file': 'XXV_simple', 'friendly': '25AnniSimple', 'teams': 2},
    {'file': 'xxv_special', 'friendly': '25AnniSpecial', 'teams': 2},
]
MISSION = {'cookie': 1, 'over': False, 'password': '', 'squadGame': False, 'sides': SIDES}


def config(**overrides):
    base = {
        'maps': MAPS,
        'missions': [dict(MISSION)],
        'identity': None,
        'pingIntervalMs': 1000,
        'requireFileList': False,
        'expectedFileListCrc': None,
        'minimumClientVersion': None,
        'alwaysRefuseDuplicateLogons': False,
        'reservedCallsigns': [],
        'reackRetryMs': 1000,
        'reservedShipIds': [8096, 8097],
    }
    base.update(overrides)
    return base


def logon(peer, now, name='Pilot', **extra):
    step = {'op': 'logon', 'peer': peer, 'nowMs': now, 'name': name,
            'version': 216, 'crcFileList': -1, 'cookie': 4294967295, 'time': 100}
    step.update(extra)
    return step


def scripts(now_ms, key_path, public_key_path):
    def issue(account, callsign, at_ms):
        out = run('dotnet', IDENTITY, 'issue', key_path, ISSUER, 'server-1', account,
                  callsign, str(at_ms))
        return out.decode().strip()

    valid = issue(ACCOUNT, 'Pilot', now_ms - 30_000)
    expired = issue(ACCOUNT, 'Pilot', now_ms - 200_000)
    wrong_audience = run('dotnet', IDENTITY, 'issue', key_path, ISSUER, 'server-OTHER',
                         ACCOUNT, 'Pilot', str(now_ms - 30_000)).decode().strip()
    replacement = issue(ACCOUNT, 'Pilot', now_ms - 20_000)
    identity = {'issuer': ISSUER, 'publicKeyFile': str(public_key_path),
                'audience': 'server-1', 'allowAnonymous': True}

    battery = {}
    battery['logon-valid'] = {
        'config': config(),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
            logon(11, 500),
            logon(11, 1000),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 1000},
        ],
    }
    battery['refuse-name'] = {
        'config': config(),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, name='x' * 25),
            logon(11, 0, name='bad\u0001name'),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['refuse-version'] = {
        'config': config(),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, version=215),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['refuse-duplicate'] = {
        'config': config(),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            logon(12, 0, name='pilot'),
            logon(11, 0),
            {'op': 'snapshot', 'peer': 12, 'nowMs': 0},
        ],
    }
    battery['refuse-file'] = {
        'config': config(requireFileList=True),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, crcFileList=0),
            logon(11, 0, crcFileList=7),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['refuse-client-version'] = {
        'config': config(minimumClientVersion='2.0.0'),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            logon(11, 0, clientVersion='1.0.0'),
            logon(11, 0, clientVersion='v2.0.1'),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['refuse-reserved'] = {
        'config': config(identity=identity, reservedCallsigns=['Pilot']),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['refuse-anonymous'] = {
        'config': config(identity={**identity, 'allowAnonymous': False}),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['identity-verified'] = {
        'config': config(identity=identity),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': now_ms},
            logon(11, now_ms, ticket=valid.encode().hex()),
            logon(12, now_ms, ticket=valid.encode().hex()),          # replay
            logon(13, now_ms, ticket=expired.encode().hex()),        # expired
            logon(14, now_ms, ticket=wrong_audience.encode().hex()), # foreign audience
            {'op': 'snapshot', 'peer': 11, 'nowMs': now_ms},
        ],
    }
    battery['guard-lockout'] = {
        'config': config(missions=[{**MISSION, 'password': 'pw'}]),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0, password='bad'),
            logon(12, 0, password='bad'),
            logon(13, 0, password='bad'),
            logon(14, 0, password='bad'),
            logon(15, 0, password='bad'),
            {'op': 'snapshot', 'peer': 16, 'nowMs': 0},
            logon(16, 0),                       # dropped during the back-off
            logon(16, 16000),                   # the 15 s back-off has expired
            {'op': 'snapshot', 'peer': 16, 'nowMs': 16000},
        ],
    }
    battery['ping-throttle'] = {
        'config': config(),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'ping', 'peer': 11, 'nowMs': 0, 'timeClient': 1},
            {'op': 'ping', 'peer': 11, 'nowMs': 0, 'timeClient': 2, 'sleepMs': 0},
            {'op': 'ping', 'peer': 11, 'nowMs': 1100, 'timeClient': 3, 'sleepMs': 1100},
            {'op': 'ping', 'peer': 11, 'nowMs': 1100, 'timeClient': 4},
        ],
    }
    battery['leave-welcome'] = {
        'config': config(),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'leave', 'peer': 11, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['disconnect-mid-logon'] = {
        'config': config(),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'disconnect', 'peer': 11, 'nowMs': 0},
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['replacement'] = {
        'config': config(identity=identity),
        'steps': [
            {'op': 'join', 'peer': 10, 'nowMs': now_ms},
            logon(10, now_ms, ticket=valid.encode().hex()),
            {'op': 'seat', 'peer': 10, 'nowMs': now_ms, 'sideId': 0, 'cookie': 1},
            {'op': 'snapshot', 'peer': 10, 'nowMs': now_ms},
            {'op': 'join', 'peer': 11, 'nowMs': now_ms},
            logon(11, now_ms, ticket=replacement.encode().hex()),
            {'op': 'snapshot', 'peer': 11, 'nowMs': now_ms},
        ],
    }
    battery['no-mission'] = {
        'config': config(missions=[]),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    battery['over-mission'] = {
        'config': config(missions=[{**MISSION, 'over': True}]),
        'steps': [
            {'op': 'join', 'peer': 11, 'nowMs': 0},
            logon(11, 0),
            {'op': 'snapshot', 'peer': 11, 'nowMs': 0},
        ],
    }
    return battery


FRESH = ('identity-verified', 'replacement')


def make_workspace():
    if WORKSPACE.exists():
        shutil.rmtree(WORKSPACE)
    WORKSPACE.mkdir(parents=True)
    (WORKSPACE / 'goldens').mkdir()
    now_ms = int(time.time() * 1000)
    key = WORKSPACE / 'key-private.pem'
    public = WORKSPACE / 'key-public.pem'
    run('dotnet', IDENTITY, 'keygen', key, public)
    battery = scripts(now_ms, key, public)
    for name, script in battery.items():
        path = WORKSPACE / f'{name}.script.json'
        path.write_text(json.dumps(script, indent=1, ensure_ascii=False) + '\n')


def refresh_fresh_scripts():
    """The identity scripts' tokens must be valid on the real C# clock
    (`BindIdentity` reads `DateTimeOffset.UtcNow`), so a strict run reissues
    them and overwrites the recorded dumps as evidence."""
    now_ms = int(time.time() * 1000)
    battery = scripts(now_ms, WORKSPACE / 'key-private.pem', WORKSPACE / 'key-public.pem')
    for name in FRESH:
        path = WORKSPACE / f'{name}.script.json'
        path.write_text(json.dumps(battery[name], indent=1, ensure_ascii=False) + '\n')


def mutant_crate(temp, replacements):
    """Copy the crate's real source into the same relative layout the crate's
    `include_str!` paths expect (`../../../tools/rs-oracle/config`), mutate the
    real admission source and build the example."""
    shutil.rmtree(temp, ignore_errors=True)
    root = Path(temp) / 'src/Allegiance.Server.Rust'
    root.mkdir(parents=True)
    shutil.copytree(CRATE / 'src', root / 'src')
    shutil.copytree(CRATE / 'examples', root / 'examples')
    shutil.copytree(ROOT / 'tools/rs-oracle/config',
                    Path(temp) / 'tools/rs-oracle/config')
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
    source = root / 'src/session/logon/admission.rs'
    text = source.read_text()
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f'mutant anchor missing: {old[:70]}')
        text = text.replace(old, new, 1)
    source.write_text(text)
    build_rust(root, offline=True)
    return root / 'target/debug/examples/logon'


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
        make_workspace()
    else:
        refresh_fresh_scripts()
    goldens = WORKSPACE / 'goldens'
    goldens.mkdir(exist_ok=True)
    entries = sorted((p for p in WORKSPACE.glob('*.script.json')),
                     key=lambda p: p.name)
    entries = [(p.name.split('.script.')[0], p) for p in entries]

    total_rows = 0
    compared = 0
    for name, path in entries:
        csharp = dump(path)
        rust = dump(path, executable=str(RUST))
        if csharp != rust:
            differ = first_difference(csharp, rust)
            spot = row_of(differ, csharp)
            raise SystemExit(f'{name}: C#/Rust differ at {differ} ({spot})')
        total_rows += len(csharp)
        compared += 1
        golden = goldens / f'{name}.json'
        if args.write or name in FRESH:
            golden.write_text(json.dumps(rust, indent=1, ensure_ascii=False) + '\n')
        else:
            if not golden.exists():
                raise SystemExit(f'{name}: missing golden; run --write once')
            saved = json.loads(golden.read_text())
            if saved != rust:
                differ = first_difference(saved, rust)
                spot = row_of(differ, rust)
                raise SystemExit(f'{name}: golden mismatch at {differ} ({spot})')
        print(f'{name}.script: {len(csharp)} rows byte-equal'
              + ('' if name not in FRESH else ' (fresh tokens)'))

    if not args.skip_controls:
        controls = [
            ('welcome-order',
             [('frames.push(self.static_map_info_frame());',
               'frames.insert(0, self.static_map_info_frame());')]),
            ('ping-throttle-off',
             [('if !self.ping.should_answer(peer, now_ms) {',
               'if false && !self.ping.should_answer(peer, now_ms) {')]),
        ]
        control_scripts = {'welcome-order': 'logon-valid', 'ping-throttle-off': 'ping-throttle'}
        for label, replacements in controls:
            name = control_scripts[label]
            script = dict((n, p) for n, p in entries)[name]
            golden = json.loads((goldens / f'{name}.json').read_text())
            target = WORKSPACE / f'mutant-{label}'
            executable = mutant_crate(target, replacements)
            mutated = dump(script, executable=str(executable))
            differ = first_difference(golden, mutated)
            if differ is None:
                raise SystemExit(f'negative control {label}: NOT caught')
            spot = row_of(differ, mutated)
            print(f'negative control {label}: caught at {name} {spot} field {differ}')

    print(f'H34 independent logon/ping/leave oracle clean ({total_rows} scripted rows, '
          f'{compared} scripts)')


if __name__ == '__main__':
    main()
