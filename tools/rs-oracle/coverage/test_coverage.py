"""Pure manifest accountability controls; no .NET process or test-tier lease."""
import copy
import gzip
import json
from pathlib import Path
import unittest

import check


class Accountability(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.manifest = json.loads(gzip.decompress(check.MANIFEST.read_bytes()))
        cls.scan = dict(files=cls.manifest['files'], declarations=[dict(id=identity) for identity in cls.manifest['declarations']])

    def test_current_explicit_assignments(self):
        check.validate_declarations(self.scan, self.manifest)
        for group in self.manifest['owners'].values():
            self.assertTrue(group['reason'].strip())
            if group['disposition'] == 'owned':
                self.assertTrue((check.ROOT / group['module']).is_file())

    def test_new_function_in_existing_owned_file_cannot_inherit(self):
        scan = copy.deepcopy(self.scan)
        scan['declarations'].append(dict(id='src/Allegiance.Server/Server.cs::Allegiance.Server.Server::method:NewUnowned()'))
        with self.assertRaisesRegex(ValueError, 'UNOWNED_DECLARATION.*NewUnowned'):
            check.validate_declarations(scan, self.manifest)

    def test_removed_function_is_stale(self):
        scan = copy.deepcopy(self.scan)
        scan['declarations'].pop()
        with self.assertRaisesRegex(ValueError, 'STALE_DECLARATION'):
            check.validate_declarations(scan, self.manifest)

    def test_duplicate_identity_is_rejected(self):
        scan = copy.deepcopy(self.scan)
        scan['declarations'].append(scan['declarations'][0])
        with self.assertRaisesRegex(ValueError, 'duplicate declaration'):
            check.validate_declarations(scan, self.manifest)

    def test_empty_tracked_source_file_is_still_audited(self):
        scan = copy.deepcopy(self.scan)
        scan['files'].append('src/Allegiance.Server/NewEmpty.cs')
        with self.assertRaisesRegex(ValueError, 'file inventory'):
            check.validate_declarations(scan, self.manifest)

    def test_missing_owner_definition_is_rejected(self):
        manifest = copy.deepcopy(self.manifest)
        manifest['declarations'][next(iter(manifest['declarations']))] = 'missing-owner'
        with self.assertRaisesRegex(ValueError, 'unknown owner'):
            check.validate_declarations(self.scan, manifest)

    def test_every_current_setting_present_and_quick_play_is_resolved(self):
        schema = json.loads((check.ROOT / 'tools/rs-oracle/config/schema.v1.json').read_text())
        settings, _, _, findings = check.config_rows(schema)
        self.assertEqual(findings, [])
        self.assertEqual(settings['ServerConfig.QuickPlayBalance']['consumer'], 'RS-H53')

    def test_new_setting_is_a_real_h17_finding(self):
        schema = json.loads((check.ROOT / 'tools/rs-oracle/config/schema.v1.json').read_text())
        schema['types']['ServerConfig']['unownedControl'] = dict(type='bool', default=False)
        _, _, _, findings = check.config_rows(schema)
        self.assertEqual(findings, [dict(id='ServerConfig.UnownedControl', owner='RS-H17',
            reason='C# setting missing from Rust support/refusal manifest; may be silently ignored.')])


if __name__ == '__main__':
    unittest.main()
