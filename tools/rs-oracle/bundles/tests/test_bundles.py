"""Public fixture integrity/coverage, independent CRC and private-corpus skip contract."""
import collections
import hashlib
import importlib.util
import json
import os
import re
from pathlib import Path
import shutil
import tempfile
import unittest
import zlib

HERE = Path(__file__).resolve().parents[1]
ROOT = HERE.parents[2]
BUNDLE = HERE / 'v1'
spec = importlib.util.spec_from_file_location('bundle_check', HERE / 'check.py')
check = importlib.util.module_from_spec(spec)
spec.loader.exec_module(check)


def read(name):
    return json.loads((BUNDLE / name).read_text())


class BundleTests(unittest.TestCase):
    def test_manifest_hashes_and_all_source_inputs_are_current(self):
        manifest = check.validate(BUNDLE)
        for source in manifest['inputs']:
            self.assertEqual(hashlib.sha256((ROOT / source['Path']).read_bytes()).hexdigest(), source['Sha256'], source['Path'])
        listed = {source['Path'] for source in manifest['inputs']}
        self.assertTrue({str(p.relative_to(ROOT)) for p in (ROOT / 'tests/Allegiance.Core.Tests/Wire').glob('*.cs')} <= listed)
        coverage = read('source-coverage.json')
        self.assertEqual(coverage['files'], len(list((ROOT / 'tests/Allegiance.Core.Tests/Wire').glob('*.cs'))))
        self.assertGreaterEqual(coverage['testCases'], 388)
        self.assertTrue(all(site['status'] == 'exported' for site in read('literal-sites.json')))
        # These literals target ReadOnlySpan<byte>, rather than byte[]. A
        # separate source scan guards against losing them in array-only taps.
        empty_literals = {v['Source'] for v in read('source-vectors.json') if v['Hex'] == '' and v['Role'] == 'literal-array'}
        for source in (ROOT / 'tests/Allegiance.Core.Tests/Wire').glob('*.cs'):
            text = source.read_text()
            for match in re.finditer(r'\.Decode\(\[\]\)', text):
                line = text.count('\n', 0, match.start()) + 1
                self.assertIn(f'{source.relative_to(ROOT)}:{line}', empty_literals)
        # A provenance source must name the actual declaring file, even when
        # class/file names differ (MissionStageMessage lives in MissionStage.cs).
        for vector in read('production.json')['examples']:
            source, line = vector['source'].rsplit(':', 1)
            self.assertTrue((ROOT / source).is_file(), source)
            self.assertGreater(int(line), 0)

    def test_crc_against_independent_standard_library_and_guard(self):
        vectors = read('crc.json')['vectors']
        self.assertTrue({'ieee-check-no-final-xor', 'zero-mapped-to-one', 'multi-message', 'captured-numeric-packet'} <= {v['name'] for v in vectors})
        for vector in vectors:
            raw = bytes.fromhex(vector['hex'])
            running = zlib.crc32(raw) ^ 0xffffffff
            self.assertEqual(int(vector['expected'], 16), running or 1, vector['name'])
        packet = (BUNDLE / 'captured-numeric-packet.bin').read_bytes()
        self.assertEqual((zlib.crc32(packet[:-4]) ^ 0xffffffff) or 1, int.from_bytes(packet[-4:], 'little'))

    def test_native_goldens_remain_separate_from_encoder_results(self):
        vectors = read('source-vectors.json')
        groups = collections.defaultdict(list)
        for vector in vectors:
            groups[vector['Id'].split('|')[0]].append(vector)
            if vector['Provenance'] == 'literal-native-cited':
                self.assertTrue(vector['NativeCitations'])
        for case in ['ByteLevelTests.LogonAck_EmitsExactDeclaredBytes[0]', 'ByteLevelTests.LogonRequest_EmitsExactDeclaredBytes[0]', 'ExportShipWireTests.ExportShip_EmitsExactDeclaredBytes[0]']:
            # Locate the ship method by its actual name rather than copy a vector.
            if case not in groups and case.startswith('ExportShip'):
                candidates = [k for k, items in groups.items() if k.startswith('ExportShipWireTests.') and any(v['Role'] == 'asserted-expected' for v in items)]
                self.assertTrue(candidates)
                case = candidates[0]
            expected = {v['Hex'] for v in groups[case] if v['Role'] == 'asserted-expected' and v['Provenance'] != 'csharp-production'}
            production = {v['Hex'] for v in groups[case] if v['Provenance'] == 'csharp-production'}
            self.assertTrue(expected & production, case)

    def test_every_codec_family_and_export_subtype_has_an_example(self):
        rows = read('wire-coverage.json')
        self.assertEqual(len(rows), 157)
        self.assertEqual({r['consumer'] for r in rows}, {f'RS-H{i:02d}' for i in range(10, 17)})
        examples = read('production.json')['examples']
        ids = {e['id'] for e in examples}
        for row in rows:
            if row['statusAtOracle'] == 'inactive':
                self.assertEqual(row['serverSitesAtOracle'], '')
            else:
                self.assertIn(row['id'], ids, row['message'])
        exports = [e for e in examples if e['id'] == 26]
        self.assertEqual(len(exports), 8)
        self.assertEqual(len({int.from_bytes(bytes.fromhex(e['hex'])[8:12], 'little', signed=True) for e in exports}), 8)
        self.assertEqual(len([r for r in rows if r['consumer'] == 'RS-H16']), 21)

    def test_refusal_layers_and_recovery_are_explicit(self):
        errors = {e['name']: e for e in read('errors.json')}
        self.assertEqual(errors['short-header']['exceptionType'], 'System.ArgumentException')
        self.assertEqual(errors['bad-length']['exceptionType'], 'Allegiance.Core.Wire.FedCrcException')
        self.assertEqual(errors['bad-crc']['exceptionType'], 'Allegiance.Core.Wire.FedCrcException')
        self.assertEqual(errors['over-long-var-item']['exceptionType'], 'System.ArgumentOutOfRangeException')
        self.assertEqual(errors['unknown-id']['status'], 'accepted')
        for outcome in read('dispatcher-outcomes.json'):
            self.assertEqual(outcome['status'], 'ignored')
            self.assertEqual(outcome['closed'], 0)
            self.assertEqual(outcome['peerStillSeated'], outcome['initial']['seated'])
            self.assertTrue(outcome['nextValidReplyHex'])
            self.assertEqual(outcome['trapRecords'], min(outcome['repetitions'], 8) if outcome['initial']['seated'] else 0)
            self.assertEqual(outcome['refusalLogs'], min(outcome['repetitions'], 5))

    def test_canonical_decoded_tables_and_legacy_alr(self):
        tables = read('tables.json')['inputs']
        for input_file in tables:
            for table in input_file['tables']:
                self.assertEqual(table['rowCount'], len(table['ids']))
                self.assertEqual(table['rowCount'], len(table['canonical']))
                raw = (json.dumps(table['canonical'], indent=2, ensure_ascii=True) + '\n').encode()
                self.assertEqual(hashlib.sha256(raw).hexdigest(), table['sha256'], table['name'])
        plain = {t['name']: t['sha256'] for t in tables[0]['tables']}
        encrypted = {t['name']: t['sha256'] for t in tables[2]['tables']}
        self.assertEqual(plain, encrypted)
        self.assertEqual(len(plain), 14)
        self.assertEqual(len(tables[1]['tables']), 4)
        constants = next(t for t in tables[0]['tables'] if t['name'] == 'Constants')['canonical'][0]['FloatConstants']
        self.assertEqual(constants[:3], [{'f32': '80000000'}, {'f32': '3f800000'}, {'f32': '7fc01234'}])
        legacy = read('alr.json')['legacy']
        self.assertEqual(legacy['version'], 'P729RPL1')
        self.assertEqual(legacy['decodedThrough'], 'ConnectionSession.ReplayPacket')
        self.assertEqual(legacy['decodedMessageId'], 35)

    def test_hash_tamper_is_rejected(self):
        with tempfile.TemporaryDirectory(prefix='rs-h06-tamper-') as temp:
            copy = Path(temp) / 'bundle'
            shutil.copytree(BUNDLE, copy)
            data = bytearray((copy / 'var-item-max.bin').read_bytes())
            data[17] ^= 1
            (copy / 'var-item-max.bin').write_bytes(data)
            with self.assertRaisesRegex(AssertionError, 'var-item-max.bin'):
                check.validate(copy)

    def test_mounted_private_corpus_or_explicit_skip(self):
        locator = json.loads((ROOT / 'tools/rs-oracle/manifest/private-inputs.json').read_text())
        directory = os.environ.get(locator['corpus_locator']['env'])
        if not directory or not (Path(directory) / 'PCore001.igc').is_file():
            self.skipTest('private corpus missing')
        with tempfile.TemporaryDirectory(prefix='rs-h06-private-test-') as temp:
            check.run_export(Path(temp) / 'public', private=True)
            receipt = json.loads((Path(temp) / 'public-private-tables.json').read_text())
            if receipt['status'] == 'skipped':
                self.skipTest(receipt['reason'])
            self.assertEqual(receipt['status'], 'generated')
            self.assertEqual(len(receipt['inputs']), 1 + sum(m['exists'] for m in locator['maps']['files']))
            for item in receipt['inputs']:
                for table in item['tables']:
                    self.assertIsNone(table['canonical'], 'private decoded rows must stay unexported')
                    self.assertEqual(table['rowCount'], len(table['ids']))
                    self.assertEqual(len(table['sha256']), 64)


if __name__ == '__main__':
    unittest.main()
