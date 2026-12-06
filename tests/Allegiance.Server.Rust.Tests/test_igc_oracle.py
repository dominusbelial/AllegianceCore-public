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
BOOT_RECEIPT = None
POPULATION_RECEIPT = None


def locked_dotnet(*args, stdout=subprocess.PIPE):
    if _LOCK is not None:
        return subprocess.run(['dotnet', *map(str, args)], cwd=ROOT, check=True, stdout=stdout, stderr=subprocess.PIPE)
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        return subprocess.run(['dotnet', *map(str, args)], cwd=ROOT, check=True, stdout=stdout, stderr=subprocess.PIPE)


def first_difference(a, b, path='topology'):
    if isinstance(a, dict) and isinstance(b, dict):
        for key in sorted(a.keys() | b.keys()):
            here = f'{path}.{key}'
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
            return f'{path}[{min(len(a), len(b))}]: missing/extra row'
    elif a != b:
        return f'{path}: expected {a}, got {b}'
    return None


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

    def test_public_boot_oracle_drift(self):
        with tempfile.TemporaryDirectory(prefix='rs-h21-public-') as temp:
            locked_dotnet(ORACLE, 'export-h21', temp)
            expected = FIXTURES.parent/'file_map'
            actual = Path(temp)
            self.assertEqual({p.name for p in expected.iterdir()}, {p.name for p in actual.iterdir()})
            for path in expected.iterdir():
                self.assertTrue(path.read_bytes() == (actual/path.name).read_bytes(), path.name + ': C# boot fixture drift')

    def test_public_boot_bytes(self):
        directory = FIXTURES.parent/'file_map'
        for case in json.loads((directory/'cases.json').read_text()):
            name = case['name']
            result = subprocess.run([str(RUST.with_name('file_map')), 'boot', str(directory/case['coreFile']),
                                     str(directory/case['mapFile']), str(directory/case['optionsFile'])],
                                    cwd=ROOT, check=True, capture_output=True)
            self.assertTrue(result.stdout == (directory/case['expectedFile']).read_bytes(), name + ': boot bytes differ')

    def test_public_topology_oracle_drift(self):
        with tempfile.TemporaryDirectory(prefix='rs-h22-public-') as temp:
            locked_dotnet(ORACLE, 'export-h22', temp)
            expected = FIXTURES.parent/'topology'
            actual = Path(temp)
            self.assertEqual({p.name for p in expected.iterdir()}, {p.name for p in actual.iterdir()})
            for path in expected.iterdir():
                self.assertTrue(path.read_bytes() == (actual/path.name).read_bytes(), path.name + ': C# topology/RNG fixture drift')

    def test_public_topology_raw_bytes(self):
        # Complete ordered graph AND transcript, for every case. Spool large
        # raw streams outside the repo instead of retaining megabytes of rows.
        manifest = FIXTURES.parent/'topology/cases.json'
        cases = json.loads(manifest.read_text())
        with tempfile.TemporaryFile() as expected, tempfile.TemporaryFile() as actual:
            locked_dotnet(ORACLE, 'topology-stream', manifest, stdout=expected)
            subprocess.run([str(RUST.with_name('topology')), 'topology-stream', str(manifest)],
                           cwd=ROOT, check=True, stdout=actual, stderr=subprocess.PIPE)
            expected.seek(0)
            actual.seek(0)
            for case in cases:
                prefix_a, prefix_b = expected.read(4), actual.read(4)
                self.assertEqual(len(prefix_a), 4, case['name'] + ': oracle frame missing')
                self.assertEqual(len(prefix_b), 4, case['name'] + ': Rust frame missing')
                a = expected.read(int.from_bytes(prefix_a, 'little'))
                b = actual.read(int.from_bytes(prefix_b, 'little'))
                if a != b:
                    self.fail(case['name'] + ': ' + str(first_difference(json.loads(a), json.loads(b))))
                self.assertEqual(hashlib.sha256(a).hexdigest(), case['sha256'], case['name'])
            self.assertEqual(expected.read(), b'')
            self.assertEqual(actual.read(), b'')
        print(f'public H22: {len(cases)} full graph/transcript canonical byte streams match')

    def test_public_population_oracle_drift(self):
        with tempfile.TemporaryDirectory(prefix='rs-h23-public-') as temp:
            locked_dotnet(ORACLE, 'export-h23', temp)
            expected = FIXTURES.parent/'population'
            actual = Path(temp)
            self.assertEqual({p.name for p in expected.iterdir()}, {p.name for p in actual.iterdir()})
            for path in expected.iterdir():
                self.assertTrue(path.read_bytes() == (actual/path.name).read_bytes(), path.name + ': C# population fixture drift')

    def test_public_population_raw_bytes(self):
        directory = FIXTURES.parent/'population'
        manifest = directory/'cases.json'
        cases = json.loads(manifest.read_text())
        with tempfile.TemporaryFile() as expected, tempfile.TemporaryFile() as actual:
            locked_dotnet(ORACLE, 'population-stream', directory/'core.bin', directory/'map.bin', manifest, stdout=expected)
            subprocess.run([str(RUST.with_name('population')), 'population-stream', str(directory/'core.bin'), str(directory/'map.bin'), str(manifest)],
                           cwd=ROOT, check=True, stdout=actual, stderr=subprocess.PIPE)
            expected.seek(0)
            actual.seek(0)
            for case in cases:
                prefix_a, prefix_b = expected.read(4), actual.read(4)
                self.assertEqual(len(prefix_a), 4, case['name'] + ': oracle frame missing')
                self.assertEqual(len(prefix_b), 4, case['name'] + ': Rust frame missing')
                a = expected.read(int.from_bytes(prefix_a, 'little'))
                b = actual.read(int.from_bytes(prefix_b, 'little'))
                if a != b:
                    self.fail(case['name'] + ': ' + str(first_difference(json.loads(a), json.loads(b), 'population')))
                self.assertEqual(hashlib.sha256(a).hexdigest(), case['sha256'], case['name'])
            self.assertEqual(expected.read(), b'')
            self.assertEqual(actual.read(), b'')
        print(f'public H23: {len(cases)} complete boot and map/mission draw streams match')

    def test_private_file_map_boots(self):
        directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if not directory or not (Path(directory)/'PCore001.igc').is_file():
            if BOOT_RECEIPT:
                BOOT_RECEIPT.write_text(json.dumps({'schema':'rs-h21-private-boots/1','status':'skipped','reason':'private corpus missing'}, indent=2)+'\n')
            self.skipTest('private corpus missing')
        directory = Path(directory)
        frozen = json.loads((ROOT/'tools/rs-oracle/manifest/private-inputs.json').read_text())
        for item in frozen['files']:
            path = directory/item['locator'].split('/',1)[1]
            self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(), item['sha256'], 'private input changed')
        catalog = json.loads(locked_dotnet(ORACLE, 'boot-catalog', directory).stdout)
        civs = json.loads(locked_dotnet(ORACLE, 'boot-civs', directory/'PCore001.igc').stdout)
        self.assertTrue(civs, 'private core has no legal civilizations')
        self.assertEqual(len(catalog), frozen['maps']['entries'])
        expected_inputs = {row['name']:row for row in frozen['maps']['files']}
        receipts = []
        with tempfile.TemporaryDirectory(prefix='rs-h21-private-options-') as temp:
            options_path = Path(temp)/'options.json'
            for entry in catalog:
                name = entry['FileName']
                path = directory/(name if name.lower().endswith('.igc') else name+'.igc')
                frozen_input = expected_inputs[name]
                self.assertEqual(path.is_file(), frozen_input['exists'], 'private map presence changed: '+name)
                if path.is_file():
                    self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(), frozen_input['sha256'], 'private map changed: '+name)
                row = {'file':name,'teams':entry['Teams'],'inputSha256':frozen_input['sha256'],'status':'booted' if path.is_file() else 'missing map: matching refusal'}
                for debug in (False, True):
                    teams = entry['Teams']
                    options = {'game':{'name':'private','teams':teams,'civIds':[civs[i%len(civs)] for i in range(teams)],
                                       'sideNames':['Side'+str(i) for i in range(teams)]},
                               'debugMode':debug,'civSeed':42,'spawnCount':6}
                    options_path.write_text(json.dumps(options))
                    args = ['boot', directory/'PCore001.igc', path, options_path]
                    expected = locked_dotnet(ORACLE,*args).stdout
                    actual = subprocess.run([str(RUST.with_name('file_map')),*map(str,args)], cwd=ROOT, check=True, capture_output=True).stdout
                    # Never print private decoded values, including on failure.
                    self.assertTrue(expected == actual, name+(': debug' if debug else ': ordinary')+' boot bytes differ (contents suppressed)')
                    value = json.loads(actual)
                    if path.is_file():
                        self.assertIsNone(value['Error'], name+': unexpected boot refusal (contents suppressed)')
                    else:
                        self.assertEqual(value['Error']['Class'], 'System.IO.InvalidDataException')
                    row['debugSha256' if debug else 'ordinarySha256'] = hashlib.sha256(actual).hexdigest()
                receipts.append(row)
        if BOOT_RECEIPT:
            BOOT_RECEIPT.write_text(json.dumps({'schema':'rs-h21-private-boots/1','status':'checked','files':receipts}, indent=2)+'\n')
        print('private H21: '+str(len(receipts))+' catalog entries; '+str(sum(row['status']=='booted' for row in receipts))+' present maps boot byte-equal in ordinary/debug modes; absent files give matching refusals')

    def test_private_population_boots(self):
        directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if not directory or not (Path(directory)/'PCore001.igc').is_file():
            if POPULATION_RECEIPT:
                POPULATION_RECEIPT.write_text(json.dumps({'status':'skipped','reason':'private corpus missing'})+'\n')
            self.skipTest('private corpus missing')
        directory = Path(directory)
        frozen = json.loads((ROOT/'tools/rs-oracle/manifest/private-inputs.json').read_text())
        for item in frozen['files']:
            path = directory/item['locator'].split('/',1)[1]
            digest = hashlib.sha256(path.read_bytes()).hexdigest()
            self.assertEqual(digest, item['sha256'], 'private input changed')
            print('H23 input '+path.name+' sha256='+digest)
        catalog = json.loads(locked_dotnet(ORACLE, 'boot-catalog', directory).stdout)
        civs = json.loads(locked_dotnet(ORACLE, 'boot-civs', directory/'PCore001.igc').stdout)
        expected_inputs = {row['name']:row for row in frozen['maps']['files']}
        receipts = []
        with tempfile.TemporaryDirectory(prefix='rs-h23-private-') as temp:
            options_path = Path(temp)/'options.json'
            for entry in catalog:
                name, teams = entry['FileName'], entry['Teams']
                path = directory/(name if name.lower().endswith('.igc') else name+'.igc')
                frozen_input = expected_inputs[name]
                self.assertEqual(path.is_file(), frozen_input['exists'], 'private map presence changed')
                if path.is_file():
                    digest = hashlib.sha256(path.read_bytes()).hexdigest()
                    self.assertEqual(digest, frozen_input['sha256'], 'private map changed')
                    print('H23 input '+path.name+' sha256='+digest)
                row = {'file':name,'teams':teams,'inputSha256':frozen_input['sha256'],'status':'booted' if path.is_file() else 'matching missing-file refusal'}
                for debug in (False, True):
                    options = {'game':{'name':'private','teams':teams,'civIds':[civs[i%len(civs)] for i in range(teams)],'sideNames':['Side'+str(i) for i in range(teams)]},'debugMode':debug,'missionSeed':42,'rotationSeed':42,'spawnCount':6}
                    options_path.write_text(json.dumps(options))
                    args = ['population', directory/'PCore001.igc', path, options_path]
                    expected = locked_dotnet(ORACLE,*args).stdout
                    actual = subprocess.run([str(RUST.with_name('population')),*map(str,args)], cwd=ROOT,check=True,capture_output=True).stdout
                    self.assertTrue(expected == actual, name+': populated boot bytes differ (private contents suppressed)')
                    value = json.loads(actual)
                    self.assertEqual(value['Error'] is None, path.is_file(), name+': unexpected population outcome')
                    row['debugSha256' if debug else 'ordinarySha256'] = hashlib.sha256(actual).hexdigest()
                receipts.append(row)
        if POPULATION_RECEIPT:
            POPULATION_RECEIPT.write_text(json.dumps({'schema':'rs-h23-private-boots/1','status':'checked','files':receipts},indent=2)+'\n')
        print(f'private H23: {len(receipts)} maps.txt entries, complete boot/transcripts match ordinary/debug')

    def test_private_generated_population(self):
        directory = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
        if not directory or not (Path(directory)/'PCore001.igc').is_file():
            self.skipTest('private corpus missing')
        directory = Path(directory)
        core = directory/'PCore001.igc'
        frozen = json.loads((ROOT/'tools/rs-oracle/manifest/private-inputs.json').read_text())
        expected_hash = next(v['sha256'] for v in frozen['files'] if v['locator'].endswith('/PCore001.igc'))
        self.assertEqual(hashlib.sha256(core.read_bytes()).hexdigest(), expected_hash)
        print('H23 generated input PCore001.igc sha256='+expected_hash)
        civs = json.loads(locked_dotnet(ORACLE, 'boot-civs', core).stdout)
        names = ['SingleRing','DoubleRing','PinWheel','DiamondRing','SnowFlake','SplitBase','Brawl','BigRing','HiLo','HiHigher','Star','InsideOut','Grid','EastWest','LargeSplit']
        rows = []
        types = set()
        with tempfile.TemporaryDirectory(prefix='rs-h23-private-generated-') as temp:
            options_path = Path(temp)/'options.json'
            for family in names:
                for teams,swap in ((2,False),(2,True),(3,False)):
                    options = {'generated':True,'missionSeed':42,'spawnCount':6,'game':{'name':'private-generated','teams':teams,'civIds':[civs[i%len(civs)] for i in range(teams)],'sideNames':['Side'+str(i) for i in range(teams)],'homeSwap':'on' if swap else 'off','goals':{'flags':10,'artifacts':10,'conquestPercentage':100,'territoryPercentage':70},'mapGen':{'type':family,'seed':42,'mapSize':1,'playerSectorTreasures':2,'neutralSectorTreasures':4}}}
                    options_path.write_text(json.dumps(options))
                    args = ['population',core,Path(temp)/'not-read.igc',options_path]
                    expected = locked_dotnet(ORACLE,*args).stdout
                    actual = subprocess.run([str(RUST.with_name('population')),*map(str,args)],cwd=ROOT,check=True,capture_output=True).stdout
                    self.assertTrue(expected == actual,family+': generated private-core boot differs (contents suppressed)')
                    value = json.loads(actual)
                    refused = family=='DiamondRing' and teams==2 or family=='EastWest' and teams==3
                    self.assertEqual(value['Error'] is not None,refused)
                    if not refused:
                        types.update(side['InitialStationTypeId'] for side in value['Outcome']['Sides'])
                    rows.append({'family':family,'teams':teams,'swapped':swap,'status':'matching refusal' if refused else 'booted','sha256':hashlib.sha256(actual).hexdigest()})
        self.assertGreater(len(types),1,'private generated proof must exercise distinct civilization station types')
        if POPULATION_RECEIPT:
            path = POPULATION_RECEIPT.with_name(POPULATION_RECEIPT.stem+'-generated'+POPULATION_RECEIPT.suffix)
            path.write_text(json.dumps({'schema':'rs-h23-private-generated/1','inputSha256':expected_hash,'cases':rows},indent=2)+'\n')
        print(f'private H23 generated: {len(rows)} complete byte streams; distinct civilization station types covered')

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
    global _LOCK, BOOT_RECEIPT, POPULATION_RECEIPT
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--boot-receipt', type=Path)
    parser.add_argument('--population-receipt', type=Path)
    args, remaining = parser.parse_known_args()
    BOOT_RECEIPT = args.boot_receipt
    POPULATION_RECEIPT = args.population_receipt
    if not args.no_build:
        for project in ('tools/rs-igc-oracle/rs-igc-oracle.csproj', 'tools/rs-oracle/bundle-export/bundle-export.csproj'):
            subprocess.run(['dotnet','build',project,'-v:q'], cwd=ROOT, check=True)
        subprocess.run(['cargo','build','--locked','--example','igc_tables','--example','file_map','--example','topology','--example','population'], cwd=ROOT/'src/Allegiance.Server.Rust', check=True)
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
