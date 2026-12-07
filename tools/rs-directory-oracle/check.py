#!/usr/bin/env python3
"""Independent C# regeneration and strict Rust byte equality for RS-H32.

Owns the shared .NET test lock; never wrap this script in flock. Each scripted
action list is replayed through the unchanged production C# components
(`DiscoveryResponder.ProcessRequest`, the internal `LobbyHeartbeat` listing half
on a mock clock and a scripted HTTP handler, `DiscoveryLatch`) and through the
Rust `service::directory` module. Canonical dumps must match byte for byte, then
match the saved goldens. Negative controls compile real source mutants in a
disposable scratch copy of the crate; the tree is never mutated.
"""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/directory'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-directory-oracle/bin/Debug/net10.0/rs-directory-oracle.dll'
RUST = CRATE / 'target/debug/examples/directory'
CARGO = os.environ.get('CARGO', 'cargo')
SOURCES = [
    'src/Allegiance.Server/Discovery/DiscoveryResponder.cs',
    'src/Allegiance.Core/Discovery/DiscoveryProtocol.cs',
    'src/Allegiance.Server/DiscoveryLatch.cs',
    'src/Allegiance.Server/LobbyHeartbeat.cs',
    'src/Allegiance.Server.Rust/src/service/directory.rs',
    'src/Allegiance.Server.Rust/src/service/directory/json.rs',
    'src/Allegiance.Server.Rust/src/service/directory/discovery.rs',
    'src/Allegiance.Server.Rust/src/service/directory/client.rs',
    'src/Allegiance.Server.Rust/src/service/directory/latch.rs',
    'src/Allegiance.Server.Rust/examples/directory.rs',
    'tools/rs-directory-oracle/Program.cs',
    'tools/rs-directory-oracle/DiscoveryOracle.cs',
    'tools/rs-directory-oracle/ClientOracle.cs',
    'tools/rs-directory-oracle/LatchOracle.cs',
    'tools/rs-directory-oracle/make_scripts.py',
    'tools/rs-directory-oracle/check.py',
]
FIELD_ORDER = ['outcome', 'status', 'replyHex', 'requestHex', 'replyBytes', 'windowCount',
               'answered', 'dropped', 'bodyHex', 'method', 'path', 'contentType', 'log',
               'state', 'added', 'count', 'removalVersion', 'objectCount', 'objects',
               'slots', 'op', 'step']
MODE_OF = {'discovery': 'discovery', 'client': 'client', 'latch': 'latch'}


def run(*args, env=None, timeout=600):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env,
                            timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout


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


def difference(a, b):
    diffs = all_differences(a, b)
    if not diffs:
        return None

    def rank(path):
        leaf = path.rsplit('.', 1)[-1]
        row = 0
        start = path.find('[')
        if start >= 0:
            row = int(path[start + 1:path.find(']', start)])
        order = FIELD_ORDER.index(leaf) if leaf in FIELD_ORDER else len(FIELD_ORDER)
        return (order, row)

    return min(diffs, key=rank)


def first_row(dump, path):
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
    rows = json.loads(dump)
    if 0 <= step < len(rows):
        return {'step': rows[step]['step'], 'op': rows[step]['op']}
    return None


def build_rust(cwd, offline=False):
    env = os.environ.copy()
    env['TMPDIR'] = '/tmp'
    args = [CARGO, 'build', '--example', 'directory']
    args.append('--offline' if offline else '--locked')
    subprocess.run(args, cwd=cwd, env=env, check=True, capture_output=True)


def mutant_crate(temp, replacements):
    """Copy the crate without workspace/dev members and mutate real source."""
    target = Path(temp)
    shutil.copytree(CRATE / 'src', target / 'src')
    shutil.copytree(CRATE / 'examples', target / 'examples')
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
        kept.append(line.replace('members = [".", "../../tools/rs-journal"]', 'members = ["."]'))
    (target / 'Cargo.toml').write_text('\n'.join(kept) + '\n')
    source = target / 'src/service/directory/client.rs'
    text = source.read_text()
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f'mutant anchor missing: {old[:60]}')
        text = text.replace(old, new, 1)
    source.write_text(text)
    build_rust(target, offline=True)
    return target / 'target/debug/examples/directory'


RETRY_DELAY = '''pub const DIRTY_INTERVAL_MS: i64 = 10_000;'''
DROPPED_FIELD = '''    out.push(b',');
    json::write_key(out, "maxPlayers");
    let max_players = match &payload.missions {
        Some(missions) => missions.iter().map(|m| m.game.max_players_per_game).sum(),
        None => payload.game.as_ref().map_or(0, |g| g.max_players_per_game),
    };
    json::write_i64(out, max_players as i64);'''


def check(write, no_build):
    if not no_build:
        run('dotnet', 'build', 'tools/rs-directory-oracle/rs-directory-oracle.csproj',
            '-p:NuGetAudit=false', '-v:q', '--disable-build-servers', '-nodeReuse:false',
            '-p:UseSharedCompilation=false')
        build_rust(CRATE)
    manifest = {
        'schema': 'rs-h32-directory/1',
        'oracleSha': '85ec8623',
        'sources': {source: hashlib.sha256((ROOT / source).read_bytes()).hexdigest()
                    for source in SOURCES},
        'fixtures': {},
    }
    rows_total = 0
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        print('Waiting for shared .NET test lock', flush=True)
        fcntl.flock(lock, fcntl.LOCK_EX)
        for script in sorted(FIXTURES.glob('*.script.json')):
            mode = MODE_OF[script.name.split('-', 1)[0]]
            expected = run('dotnet', ORACLE, mode, script)
            actual = run(RUST, mode, script)
            if expected != actual:
                field = difference(json.loads(expected), json.loads(actual))
                row = first_row(actual, field)
                raise RuntimeError(f'{script.name}: {field} ({row}): C# and Rust bytes differ\n'
                                   f'C#: {expected.decode()[:1200]}\nRust: {actual.decode()[:1200]}')
            golden = script.with_name(script.name.replace('.script.', '.golden.'))
            if write:
                golden.write_bytes(expected)
            elif golden.read_bytes() != expected:
                raise RuntimeError(f'{golden.name}: regeneration drift')
            for item in (script, golden):
                manifest['fixtures'][item.name] = hashlib.sha256(item.read_bytes()).hexdigest()
            rows = len(json.loads(expected))
            rows_total += rows
            print(f'{script.stem}: {rows} rows byte-equal', flush=True)
    # Compiled negative controls: a wrong retry delay and a dropped listing
    # field, each a real source mutant in a scratch copy of the crate.
    controls = [
        ('retry-delay', 'client-publish',
         [(RETRY_DELAY, 'pub const DIRTY_INTERVAL_MS: i64 = 5_000;')]),
        ('dropped-listing-field', 'client-publish',
         [(DROPPED_FIELD, '    out.push(b\',\');')]),
    ]
    observed = []
    scratch = ROOT / '.scratch'
    scratch.mkdir(exist_ok=True)
    created = []
    try:
        for index, (name, script_name, replacements) in enumerate(controls):
            temp = scratch / f'rs-h32-controls-{os.getpid()}-{index}'
            shutil.rmtree(temp, ignore_errors=True)
            created.append(temp)
            binary = mutant_crate(temp, replacements)
            script = FIXTURES / f'{script_name}.script.json'
            actual = run(binary, 'client', script)
            golden = json.loads((FIXTURES / f'{script_name}.golden.json').read_text())
            field = difference(golden, json.loads(actual))
            if field is None:
                raise RuntimeError(f'negative control {name}: mutant not caught')
            row = first_row(actual, field)
            observed.append({'control': name, 'script': script_name, 'step': row, 'field': field})
            print(f'negative control {name}: {script_name} {row} field {field}', flush=True)
    finally:
        for temp in created:
            shutil.rmtree(temp, ignore_errors=True)
    manifest['negativeControls'] = observed
    encoded = (json.dumps(manifest, indent=2, sort_keys=True) + '\n').encode()
    destination = FIXTURES / 'manifest.json'
    if write:
        destination.write_bytes(encoded)
    elif destination.read_bytes() != encoded:
        raise RuntimeError('directory manifest source/input/receipt drift')
    print(f'H32 independent directory/discovery oracle clean ({rows_total} scripted rows)', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--write', action='store_true')
    args = parser.parse_args()
    check(args.write, args.no_build)


if __name__ == '__main__':
    main()
