#!/usr/bin/env python3
"""Regenerate RS-H06 with the real C# oracle; check byte equality (default).
Use --write for an intentional golden refresh. Private receipts are opt-in,
never installed into the public bundle, and missing assets are explicit skips.
"""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[3]
HERE = Path(__file__).resolve().parent
PROJECT = HERE.parent / 'bundle-export/bundle-export.csproj'
DLL = PROJECT.parent / 'bin/Debug/net10.0/bundle-export.dll'


def run_export(output, private=False):
    # Export executes the unchanged Wire assertions, so share the workstation's
    # .NET test lock even though this invocation is an offline exporter.
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        print('Waiting for shared .NET test lock', flush=True)
        fcntl.flock(lock, fcntl.LOCK_EX)
        subprocess.run(['dotnet', str(DLL), str(ROOT), str(output)] +
                       (['--private'] if private else []), cwd=ROOT, check=True)


def validate(directory):
    manifest = json.loads((directory / 'manifest.json').read_text())
    schema = json.loads((HERE / 'schema.v1.json').read_text())
    assert set(schema['required']) <= manifest.keys()
    assert manifest['schema'] == 'rs-oracle-fixture-bundle/1'
    assert manifest['oracleSha'] == json.loads((ROOT / 'tools/rs-oracle/manifest/manifest.json').read_text())['oracle_sha']
    assert manifest['endian'] == 'little'
    files = {item['path']: item for item in manifest['files']}
    assert len(files) == len(manifest['files'])
    assert set(files) == {str(p.relative_to(directory)) for p in directory.rglob('*') if p.is_file()} - {'manifest.json', 'SHA256SUMS'}
    for name, item in files.items():
        assert not Path(name).is_absolute() and '..' not in Path(name).parts
        data = (directory / name).read_bytes()
        assert len(data) == item['bytes']
        assert hashlib.sha256(data).hexdigest() == item['sha256'], name
    receipts = {}
    for line in (directory / 'SHA256SUMS').read_text().splitlines():
        digest, name = line.split('  ', 1)
        assert name not in receipts
        receipts[name] = digest
    assert set(receipts) == set(files) | {'manifest.json'}
    for name, digest in receipts.items():
        assert hashlib.sha256((directory / name).read_bytes()).hexdigest() == digest, name
    for vector in json.loads((directory / 'source-vectors.json').read_text()):
        assert vector['Provenance'] in schema['$defs']['provenance']['enum']
        assert hashlib.sha256(bytes.fromhex(vector['Hex'])).hexdigest() == vector['Sha256']
        if vector['Provenance'] == 'literal-native-cited':
            assert vector['NativeCitations'], vector['Id']
    return manifest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write', action='store_true')
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--private', action='store_true', help='also validate mounted private inputs; receipts stay in temporary directory')
    args = parser.parse_args()
    if not args.no_build:
        subprocess.run(['dotnet', 'build', str(PROJECT), '-v:q'], cwd=ROOT, check=True)
    with tempfile.TemporaryDirectory(prefix='rs-h06-') as temp:
        output = Path(temp) / 'public'
        run_export(output, args.private)
        manifest = validate(output)
        target = HERE / 'v1'
        names = {p.name for p in output.iterdir()}
        existing = {p.name for p in target.iterdir() if p.is_file()}
        if args.private:
            private = json.loads(Path(str(output) + '-private-tables.json').read_text())
            print('private corpus:', private['status'], private.get('reason', 'hash-verified decoded tables generated'))
        if args.write:
            target.mkdir(exist_ok=True)
            for name in existing - names:
                (target / name).unlink()
            for name in names:
                (target / name).write_bytes((output / name).read_bytes())
        else:
            drift = sorted(names ^ existing | {name for name in names & existing
                           if (output / name).read_bytes() != (target / name).read_bytes()})
            if drift:
                print('C# fixture bundle drift:\n' + '\n'.join(drift), file=sys.stderr)
                return 1
        print(f"bundle oracle: {len(manifest['files'])} hashed payload files match; manifest and SHA256SUMS match")
    return 0


if __name__ == '__main__':
    sys.exit(main())
