#!/usr/bin/env python3
"""Strict independent C#/Rust raw-bit visibility proof. Owns its .NET lock.

Pins only RS-H50-owned files (the brief's no-shared-pin rule): the oracle's own
sources, the visibility module, and this lane's test/example targets.
"""
import argparse
import fcntl
import gzip
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import corpus

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/visibility'
SCRATCH = ROOT / '.scratch/rs-h50'
CARGO = ROOT / 'src/Allegiance.Server.Rust/Cargo.toml'
CS = HERE / 'bin/Release/net10.0/rs-visibility-oracle.dll'
RS = ROOT / 'src/Allegiance.Server.Rust/target/release/examples/visibility_oracle'


def run(*args, **kwargs):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, check=True, **kwargs)
    return result.stdout


def sha(data):
    return hashlib.sha256(data).hexdigest()


def env():
    e = os.environ.copy()
    e.setdefault('NUGET_PACKAGES', str(SCRATCH / 'nuget'))
    e.setdefault('NUGET_HTTP_CACHE_PATH', str(SCRATCH / 'nuget-http'))
    e.setdefault('NUGET_FALLBACK_PACKAGES', str(Path.home() / '.nuget/packages'))
    e['DOTNET_TieredCompilation'] = '0'
    e['TMPDIR'] = '/tmp'
    e['PATH'] = str(Path.home() / '.cargo/bin') + os.pathsep + e['PATH']
    e.setdefault('CARGO_HOME', str(SCRATCH / 'cargo'))
    return e


def build(e):
    run('dotnet', 'build', HERE / 'rs-visibility-oracle.csproj', '-c', 'Release', '-p:NuGetAudit=false',
        '--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false', env=e)
    run('cargo', 'build', '--manifest-path', CARGO, '--locked', '--release', '--example',
        'visibility_oracle', env=e)


FIELDS = {
    'vis': ['marker', 'step', 'object', 'viewerSide', 'seen', 'currentEye', 'spotterType', 'spotterId'],
    'disc': ['marker', 'step', 'viewerSide', 'kind', 'objectId', 'fresh', 'latchCount'],
    'warpdisc': ['marker', 'step', 'viewerSide', 'revision'],
    'obj': ['marker', 'step', 'object', 'kind', 'objectId', 'side', 'predictable'],
    'step': ['marker', 'step', 'mode', 'outcome'],
    'cls': ['marker', 'classKind', 'classId', 'radius', 'scannerRange', 'signature', 'detectRadius', 'inRange'],
}


def difference(expected, actual):
    a, b = expected.splitlines(), actual.splitlines()
    for k in range(min(len(a), len(b))):
        if a[k] == b[k]:
            continue
        aa, bb = a[k].decode().split('|'), b[k].decode().split('|')
        names = FIELDS.get(aa[0], [])
        for j in range(min(len(aa), len(bb))):
            if aa[j] != bb[j]:
                field = names[j] if j < len(names) else f'column[{j}]'
                return dict(row=k, line=k, field=field,
                            viewerSide=aa[3] if aa[0] == 'vis' else aa[2] if aa[0] == 'disc' else '-',
                            object=aa[2] if aa[0] == 'vis' else aa[4] if aa[0] == 'disc' else '-',
                            tick=aa[1],
                            expected=a[k].decode(), actual=b[k].decode())
        return dict(row=k, field='row-length', expected=len(aa), actual=len(bb))
    return dict(field='row-count', expected=len(a), actual=len(b))


def compare(script, path, e, binary=RS):
    path.write_text(json.dumps(script, separators=(',', ':')) + '\n')
    cs = run('dotnet', CS, path, env=e)
    rs = run(binary, path, env=e)
    if cs != rs:
        (SCRATCH / 'expected.trace').write_bytes(cs)
        (SCRATCH / 'actual.trace').write_bytes(rs)
        raise AssertionError(json.dumps(difference(cs, rs)))
    return cs


def owned_sources():
    paths = [p for p in HERE.iterdir() if p.is_file() and p.suffix in ('.py', '.cs', '.rs', '.csproj', '.md')]
    paths += sorted((ROOT / 'src/Allegiance.Server.Rust/src/visibility').glob('*.rs'))
    paths += [ROOT / 'tests/Allegiance.Server.Rust.Tests/visibility.rs',
              ROOT / 'tests/Allegiance.Server.Rust.Tests/visibility_alloc.rs']
    return {str(p.relative_to(ROOT)): sha(p.read_bytes()) for p in sorted(paths) if p.exists()}


def catalog(e, core):
    """Private corpus: every hull/station class through the port's VisibilityMath.
    Only counts and hashes are published; the table stays in scratch."""
    table = SCRATCH / 'private-classes.json'
    cs = run('dotnet', CS, 'catalog', core, table, env=e)
    rs = run(RS, 'catalog', table, env=e)
    if cs != rs:
        raise AssertionError(json.dumps(difference(cs, rs)))
    rows = json.loads(table.read_text())
    counts = {'hull': sum(1 for r in rows if r['kind'] == 'hull'),
              'station': sum(1 for r in rows if r['kind'] == 'station')}
    receipt = dict(coreSha256=sha(core.read_bytes()), classCounts=counts,
                   classesExecuted=len(rows), traceRows=len(cs.splitlines()),
                   transcriptSha256=sha(cs), inRangeRows=cs.count(b'|1\n'))
    print('private classes: ' + json.dumps(receipt), flush=True)
    return receipt


def bench(e, per_side):
    script = corpus.bench(per_side)
    path = SCRATCH / f'bench-{per_side}.json'
    path.write_text(json.dumps(script, separators=(',', ':')) + '\n')
    cs = json.loads(run('dotnet', CS, path, 'bench', '2000', env=e))
    rs = json.loads(run(RS, path, 'bench', '2000', env=e))
    row = dict(shipsPerSide=per_side, objects=2 * per_side, rust=rs, csharp=cs)
    print('bench: ' + json.dumps(row), flush=True)
    return row


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write', action='store_true')
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--negative-controls', action='store_true')
    parser.add_argument('--core', type=Path)
    parser.add_argument('--bench', action='store_true')
    args = parser.parse_args()
    SCRATCH.mkdir(parents=True, exist_ok=True)
    FIXTURES.mkdir(parents=True, exist_ok=True)
    e = env()
    receipt = {'observedCsharpSources': {str(p): sha((ROOT / p).read_bytes()) for p in [
        Path('src/Allegiance.Core/Model/Sector.cs'),
        Path('src/Allegiance.Core/Sim/SideVisibilityState.cs'),
        Path('src/Allegiance.Core/Sim/VisibilityMath.cs'),
        Path('src/Allegiance.Core/Model/Mission.cs'),
        Path('src/Allegiance.Core/Sim/Ship.cs'),
        Path('src/Allegiance.Core/Sim/Station.cs'),
        Path('src/Allegiance.Core/Sim/Probe.cs'),
        Path('src/Allegiance.Core/Sim/Mine.cs'),
        Path('src/Allegiance.Core/Sim/Treasure.cs'),
        Path('src/Allegiance.Core/Model/ResolvedWarp.cs'),
        Path('src/Allegiance.Server/DiscoveryLatch.cs')]},
        'startedUtc': run('date', '-u', '+%Y-%m-%dT%H:%M:%SZ').decode().strip(), 'rows': []}
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if not args.no_build:
            build(e)
        for name, script in [('smoke', corpus.smoke()), ('scripted', corpus.scripted())]:
            data = compare(script, SCRATCH / (name + '.json'), e)
            golden = FIXTURES / (name + '.trace.gz')
            if args.write:
                golden.write_bytes(gzip.compress(data, mtime=0))
                (FIXTURES / (name + '.script.json')).write_text(json.dumps(script, separators=(',', ':')) + '\n')
            assert golden.exists() and gzip.decompress(golden.read_bytes()) == data, f'{name} golden drift; deliberate --write required'
            row = dict(name=name, steps=len(script['steps']), rows=len(data.splitlines()), sha256=sha(data))
            receipt['rows'].append(row)
            print(json.dumps(row), flush=True)
        live_script = corpus.live()
        data = compare(live_script, SCRATCH / 'live.json', e)
        golden = FIXTURES / 'live.trace.gz'
        if args.write:
            golden.write_bytes(gzip.compress(data, mtime=0))
        assert golden.exists() and gzip.decompress(golden.read_bytes()) == data, 'live golden drift'
        text = data.decode()
        seen_rows = sum(1 for line in text.splitlines() if line.startswith('vis|') and line.split('|')[4] == '1')
        row = dict(name='live', steps=len(live_script['steps']), ticks=1200,
                   rows=len(data.splitlines()), sweeps=text.count('|sweep|ran'),
                   seenBits=seen_rows, discoveries=text.count('\ndisc|') + text.startswith('disc|'),
                   sha256=sha(data))
        receipt['rows'].append(row)
        print(json.dumps(row), flush=True)
        if args.negative_controls:
            import mutants
            receipt['negativeControls'] = mutants.check(e, corpus.scripted(), compare, difference, run)
        if args.core:
            receipt['private'] = catalog(e, args.core)
        if args.bench:
            receipt['bench'] = [bench(e, 1), bench(e, 200)]
        manifest = {'schema': 'rs-h50-visibility-goldens/1', 'ownedSources': owned_sources(),
                    'goldens': {p.name: sha(p.read_bytes()) for p in sorted(FIXTURES.iterdir()) if p.name != 'manifest.json'}}
        if args.write:
            (FIXTURES / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n')
        assert json.loads((FIXTURES / 'manifest.json').read_text()) == manifest, 'owned source/input/golden manifest drift'
    receipt['endedUtc'] = run('date', '-u', '+%Y-%m-%dT%H:%M:%SZ').decode().strip()
    (SCRATCH / 'last-check.json').write_text(json.dumps(receipt, indent=2) + '\n')
    print('visibility oracle: all C#/Rust canonical bytes and owned source/golden hashes match', flush=True)


if __name__ == '__main__':
    try:
        main()
    except subprocess.CalledProcessError as ex:
        sys.stderr.write(ex.stdout.decode(errors='replace') + ex.stderr.decode(errors='replace'))
        raise
