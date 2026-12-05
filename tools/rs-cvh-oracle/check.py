#!/usr/bin/env python3
"""RS-H20 independent fixture drift, Rust/C# equality and private digest proof.
Private dumps stay in memory; --receipt writes only names and SHA-256 digests.
Every C# oracle run takes /tmp/allegiance-test-tiers.lock.
"""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/cvh'
ORACLE = ROOT / 'tools/rs-cvh-oracle/bin/Debug/net10.0/rs-cvh-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/cvh_geometry'
RECEIPT = None
LOCK = None


def run(*args):
    return subprocess.run(list(map(str, args)), cwd=ROOT, check=True, capture_output=True).stdout


def dotnet(*args):
    if LOCK is not None:
        return run('dotnet', ORACLE, *args)
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        return run('dotnet', ORACLE, *args)


def first_difference(a, b, path=''):
    if isinstance(a, dict) and isinstance(b, dict):
        for key in sorted(a.keys() | b.keys()):
            here = f'{path}.{key}' if path else key
            if key not in a or key not in b:
                return here + ': property missing'
            diff = first_difference(a[key], b[key], here)
            if diff:
                return diff
    elif isinstance(a, list) and isinstance(b, list):
        for i, (x, y) in enumerate(zip(a, b)):
            diff = first_difference(x, y, f'{path}[{i}]')
            if diff:
                return diff
        if len(a) != len(b):
            return path + ': length differs'
    elif a != b:
        return path + ': value differs'
    return None


class OracleTests(unittest.TestCase):
    def test_public_fixture_drift(self):
        with tempfile.TemporaryDirectory(prefix='rs-h20-public-') as temp:
            dotnet('export', temp)
            actual = Path(temp)
            expected_names = {p.name for p in FIXTURES.iterdir() if p.is_file()}
            self.assertEqual(expected_names, {p.name for p in actual.iterdir()})
            for name in sorted(expected_names):
                self.assertTrue((FIXTURES/name).read_bytes() == (actual/name).read_bytes(), name + ': C# regeneration drift')

    def test_rust_public_bytes(self):
        with tempfile.TemporaryDirectory(prefix='rs-h20-options-') as temp:
            options = Path(temp)/'options.json'
            cases = json.loads((FIXTURES/'cases.json').read_text())
            for case in cases:
                options.write_text(json.dumps(case))
                path = FIXTURES/case['file'] if case['file'] else Path(temp)/'absent.cvh'
                actual = run(RUST, 'dump', path, options)
                expected = (FIXTURES/(case['name']+'.json')).read_bytes()
                self.assertTrue(actual == expected, case['name'] + ': ' + str(first_difference(json.loads(expected), json.loads(actual))))
            actual = run(RUST, 'cache', FIXTURES/'single.cvh', FIXTURES/'cache-requests.json')
            expected = (FIXTURES/'cache.json').read_bytes()
            self.assertTrue(actual == expected, 'cache requests: ' + str(first_difference(json.loads(expected), json.loads(actual))))

    def test_private_server_type_geometry(self):
        directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if not directory or not (Path(directory)/'PCore001.igc').is_file():
            self.skipTest('private corpus missing')
        directory = Path(directory)
        manifest = json.loads((ROOT/'tools/rs-oracle/manifest/private-inputs.json').read_text())
        core = next(v for v in manifest['files'] if v['locator'].endswith('/PCore001.igc'))
        self.assertEqual(hashlib.sha256((directory/'PCore001.igc').read_bytes()).hexdigest(), core['sha256'])
        expected = json.loads(dotnet('resolve', directory))
        with tempfile.TemporaryDirectory(prefix='rs-h20-private-types-') as temp:
            catalog = Path(temp)/'catalog.json'
            catalog.write_text(json.dumps(expected['catalog']))
            raw = run(RUST, 'resolve', directory, catalog)
            actual = json.loads(raw)
        difference = first_difference(expected['resolved'], actual)
        self.assertIsNone(difference, 'private geometry mismatch at ' + str(difference))
        self.assertEqual(hashlib.sha256(raw).hexdigest(), expected['resolvedSha256'], 'private server geometry digest mismatch')
        if RECEIPT:
            RECEIPT.with_name(RECEIPT.stem+'-types.json').write_text(json.dumps({'schema':'rs-h20-private-types/1', 'hulls':len(actual['hulls']), 'stations':len(actual['stations']), 'sha256':expected['resolvedSha256']}, indent=2)+'\n')
        print('private server geometry: ' + str(len(actual['hulls'])) + ' hulls, ' + str(len(actual['stations'])) + ' stations match C#')

    def test_private_corpus_digests(self):
        directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if not directory or not Path(directory).is_dir() or not any(Path(directory).glob('*.cvh')):
            self.skipTest('private corpus missing')
        directory = Path(directory)
        expected = json.loads(dotnet('digests', directory))
        actual = json.loads(run(RUST, 'digests', directory))
        self.assertTrue(expected, 'empty private CVH corpus')
        # Never emit decoded private data, even on an assertion failure.
        self.assertEqual(len(expected), len(actual))
        for oracle, rust in zip(expected, actual):
            self.assertEqual(oracle, rust, 'private file digest mismatch')
        # Check the frozen corpus identity as well as decode equality.
        manifest = json.loads((ROOT/'tools/rs-oracle/manifest/private-inputs.json').read_text())
        frozen = manifest['cvh_corpus']
        records = [f"{row['file']}\t{row['inputSha256']}" for row in expected]
        aggregate = hashlib.sha256('\n'.join(records).encode()).hexdigest()
        self.assertEqual(len(expected), frozen['count'])
        self.assertEqual(aggregate, frozen['sha256'], 'frozen CVH corpus changed')
        print(f'private CVH: {len(expected)} per-file input/decode digests match C#')
        if RECEIPT:
            RECEIPT.parent.mkdir(parents=True, exist_ok=True)
            RECEIPT.write_text(json.dumps({'schema':'rs-h20-private-digests/1', 'files':expected}, indent=2)+'\n')


def main():
    global RECEIPT, LOCK
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--receipt', type=Path)
    args, remaining = parser.parse_known_args()
    RECEIPT = args.receipt
    if not args.no_build:
        subprocess.run(['dotnet', 'build', 'tools/rs-cvh-oracle/rs-cvh-oracle.csproj', '-v:q', '-p:NuGetAudit=false'], cwd=ROOT, check=True)
        subprocess.run(['cargo', 'build', '--locked', '--example', 'cvh_geometry'], cwd=ROOT/'src/Allegiance.Server.Rust', check=True)
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        LOCK = lock
        try:
            unittest.main(argv=[__file__, *remaining], verbosity=2)
        finally:
            LOCK = None


if __name__ == '__main__':
    main()
