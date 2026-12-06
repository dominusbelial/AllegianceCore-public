#!/usr/bin/env python3
"""RS-H18 oracle drift and private-table equality. Private rows stay in memory.
Run after building both tools (or omit --no-build); missing corpus is a real
unittest skip. All C# oracle execution takes the shared .NET test lock.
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
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/igc'
ORACLE = ROOT / 'tools/rs-igc-oracle/bin/Debug/net10.0/rs-igc-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/igc_tables'
BUNDLE = ROOT / 'tools/rs-oracle/bundle-export/bin/Debug/net10.0/bundle-export.dll'
_LOCK = None


def locked_dotnet(*args):
    if _LOCK is not None:
        return subprocess.run(['dotnet', *map(str, args)], cwd=ROOT, check=True, capture_output=True)
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        return subprocess.run(['dotnet', *map(str, args)], cwd=ROOT, check=True, capture_output=True)


class OracleTests(unittest.TestCase):
    def test_public_oracle_drift(self):
        with tempfile.TemporaryDirectory(prefix='rs-h18-') as temp:
            locked_dotnet(ORACLE, 'export', temp)
            generated = Path(temp)
            expected = {p.name for p in FIXTURES.iterdir() if p.is_file()}
            actual = {p.name for p in generated.iterdir() if p.is_file()}
            self.assertEqual(expected, actual)
            for name in sorted(expected):
                self.assertEqual((FIXTURES/name).read_bytes(), (generated/name).read_bytes(), name)

    def test_public_catalog_oracle_drift(self):
        with tempfile.TemporaryDirectory(prefix='rs-h19-') as temp:
            locked_dotnet(ORACLE, 'export-h19', temp)
            expected_dir = FIXTURES.parent / 'catalog'
            generated = Path(temp)
            expected = {p.name for p in expected_dir.iterdir() if p.is_file()}
            self.assertEqual(expected, {p.name for p in generated.iterdir() if p.is_file()})
            for name in sorted(expected):
                self.assertEqual((expected_dir/name).read_bytes(), (generated/name).read_bytes(), name)

    def test_private_all_catalog_tables(self):
        directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if not directory or not (Path(directory)/'PCore001.igc').is_file():
            self.skipTest('private corpus missing')
        with tempfile.TemporaryDirectory(prefix='rs-h19-private-') as temp:
            output = Path(temp)/'public'
            locked_dotnet(BUNDLE, ROOT, output, '--private')
            receipt = json.loads(Path(str(output)+'-private-tables.json').read_text())
            if receipt['status'] == 'skipped':
                self.skipTest(receipt['reason'])
            self.assertEqual(receipt['status'], 'generated')
            inputs = 0
            tables = 0
            for expected in receipt['inputs']:
                name = expected['locator'].split('/', 1)[1]
                path = Path(directory)/name
                # H06 map locators name the actual basename (including suffix).
                self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(), expected['inputSha256'])
                run = subprocess.run([str(RUST), 'dump-full', str(path)], cwd=ROOT, check=True, capture_output=True)
                actual = json.loads(run.stdout)['inputs'][0]
                for key in ('inputSha256','recordCount','wrapper','version'):
                    self.assertEqual(actual[key], expected[key], f'private {key}')
                self.assertEqual({t['name'] for t in actual['tables']}, {t['name'] for t in expected['tables']})
                for table in actual['tables']:
                    oracle = next(t for t in expected['tables'] if t['name']==table['name'])
                    for key in ('rowCount','ids','sha256'):
                        self.assertEqual(table[key], oracle[key], f"private {table['name']}.{key}")
                    tables += 1
                inputs += 1
            self.assertGreater(inputs, 1, 'core and authored map inputs required')
            print(f'private H19: all table counts/ordered IDs/canonical hashes match RS-H06; inputs={inputs}, tables={tables}')

    def test_private_catalog_files_and_bundled_plans(self):
        directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if not directory or not (Path(directory)/'PCore001.igc').is_file():
            self.skipTest('private corpus missing')
        plans = ROOT/'data/showcase-plans'
        args = ['catalogs',directory,plans,'PCore001',Path(directory)/'PCore001.igc']
        expected = locked_dotnet(ORACLE, *args).stdout
        run = subprocess.run([str(RUST),*map(str,args)], cwd=ROOT, check=True, capture_output=True)
        # Raw C# UTF-8 bytes, including default escaping, sorted fields and LF.
        self.assertTrue(run.stdout == expected, 'private catalog files and bundled plans differ (contents suppressed)')
        values = json.loads(run.stdout)
        print('private H19 catalog files/plans: exact C# bytes match; counts=' + ','.join(f'{k}:{len(v)}' for k,v in values.items()))

    def test_private_tables(self):
        directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if not directory or not (Path(directory)/'PCore001.igc').is_file():
            self.skipTest('private corpus missing')
        # Use the actual frozen H06 manifest producer, not a new expected decoder.
        with tempfile.TemporaryDirectory(prefix='rs-h18-private-') as temp:
            output = Path(temp)/'public'
            locked_dotnet(BUNDLE, ROOT, output, '--private')
            receipt = json.loads(Path(str(output)+'-private-tables.json').read_text())
            if receipt['status'] == 'skipped':
                self.skipTest(receipt['reason'])
            self.assertEqual(receipt['status'], 'generated')
            core_count = 0
            for expected in receipt['inputs']:
                if expected['wrapper'] != 'VersionAndDataSize':
                    continue  # RS-H21 map tables are outside H18.
                core_count += 1
                name = expected['locator'].split('/', 1)[1]
                path = Path(directory)/name
                self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(), expected['inputSha256'])
                # Private rows are captured in memory only, never saved or printed.
                run = subprocess.run([str(RUST), 'dump', str(path)], cwd=ROOT, check=True, capture_output=True)
                actual = json.loads(run.stdout)['inputs'][0]
                self.assertEqual(actual['inputSha256'], expected['inputSha256'])
                self.assertEqual(actual['recordCount'], expected['recordCount'])
                self.assertEqual({t['name'] for t in actual['tables']}, {'Constants','HullTypes','Launchers','PartTypes'})
                for table in actual['tables']:
                    oracle = next(t for t in expected['tables'] if t['name']==table['name'])
                    for key in ('rowCount','ids','sha256'):
                        self.assertEqual(table[key], oracle[key], f"private {table['name']}.{key}")
                print('private core: four table counts/ordered IDs/canonical hashes match RS-H06; counts=' + ','.join(f"{t['name']}:{t['rowCount']}" for t in actual['tables']))
            self.assertGreater(core_count, 0, 'no core inputs checked')


def main():
    global _LOCK
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--no-build', action='store_true')
    args, remaining = parser.parse_known_args()
    if not args.no_build:
        for project in ('tools/rs-igc-oracle/rs-igc-oracle.csproj', 'tools/rs-oracle/bundle-export/bundle-export.csproj'):
            subprocess.run(['dotnet','build',project,'-v:q'], cwd=ROOT, check=True)
        subprocess.run(['cargo','build','--locked','--example','igc_tables'], cwd=ROOT/'src/Allegiance.Server.Rust', check=True)
    # One lease for the complete checker avoids reacquiring between its oracle
    # calls on a shared workstation. Imported unittest cases still lock per call.
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        _LOCK = lock
        try:
            unittest.main(argv=[__file__, *remaining], verbosity=2)
        finally:
            _LOCK = None


if __name__ == '__main__':
    main()
