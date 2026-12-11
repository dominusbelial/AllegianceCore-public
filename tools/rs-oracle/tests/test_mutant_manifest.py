#!/usr/bin/env python3
"""RS-F02 regression: mutant-manifest filtering with three-or-more key blocks.

Runs without cargo (pure string + `tomllib`):

    python3 -m unittest discover -s tools/rs-oracle/tests -p 'test_mutant_manifest.py' -v

The 2026-12-10 gate-4 failure: the copiers dropped a `[[test]]`/`[[example]]`
block as header plus exactly two lines, so a block carrying `required-features`
left that key behind; two leftovers collided and the mutant manifest no longer
parsed.  `filter_cargo_manifest` drops the header plus every key line up to the
next table header, whatever the key count.
"""

from __future__ import annotations

import sys
import tomllib
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from mutant_manifest import filter_cargo_manifest  # noqa: E402

MANIFEST = '''\
[package]
name = "demo"

[[test]]
name = "four_keys"
path = "../../tests/four_keys.rs"
required-features = ["extra"]
edition = "2021"

# RS-X — a comment that sits between blocks
[[test]]
name = "two_keys"
path = "../../tests/two_keys.rs"

[features]
extra = []

[[example]]
name = "demo_oracle"
path = "../../tools/demo-oracle/main.rs"
required-features = ["extra"]

[[example]]
name = "other"
path = "../../tools/other/main.rs"

[dev-dependencies]
rs-journal = { version = "=0.1.0", path = "../../tools/rs-journal" }
tempfile = "3"
'''

DROPPED = ('test', 'example', 'dev-dependencies')


class FilterTests(unittest.TestCase):
    def assert_clean(self, out, source):
        """Parses, drops exactly the block/dev tables, and leaves no orphan."""
        data = tomllib.loads(out)          # duplicate/orphan keys raise here
        expected = tomllib.loads(source)
        for table in DROPPED:
            expected.pop(table, None)
        self.assertEqual(expected, data)
        self.assertNotIn('required-features', out)
        self.assertNotIn('../../tests/', out)
        self.assertNotIn('rs-journal = ', out)

    def test_four_key_block_and_comment(self):
        out = filter_cargo_manifest(MANIFEST)
        self.assert_clean(out, MANIFEST)
        # the comment between the blocks survives, inert as it is
        self.assertIn('# RS-X', out)

    def test_dev_dependencies_dropped_whole_table(self):
        out = filter_cargo_manifest(MANIFEST)
        self.assertNotIn('dev-dependencies', out)
        self.assertNotIn('tempfile', out)
        self.assertEqual('demo', tomllib.loads(out)['package']['name'])

    def test_block_at_eof_is_dropped(self):
        text = '[package]\nname = "demo"\n\n[[test]]\nname = "last"\n' \
               'path = "../../tests/last.rs"\nrequired-features = ["extra"]\n'
        out = filter_cargo_manifest(text)
        self.assert_clean(out, text)
        self.assertNotIn('[[test]]', out)

    def test_keep_examples_rewrites_the_kept_path(self):
        out = filter_cargo_manifest(MANIFEST, keep_examples=('demo_oracle',))
        data = tomllib.loads(out)
        self.assertEqual([{'name': 'demo_oracle', 'path': 'main.rs'}], data['example'])
        self.assertNotIn('required-features', out)

    def test_array_literal_is_not_a_block_end(self):
        text = '[package]\nname = "demo"\n\n[[test]]\nname = "x"\npath = "y"\n' \
               'required-features = [\n    "a",\n    "b"\n]\n\n[features]\na = []\n'
        out = filter_cargo_manifest(text)
        self.assertEqual({'package': {'name': 'demo'}, 'features': {'a': []}},
                         tomllib.loads(out))
        self.assertNotIn('required-features', out)

    def test_real_manifest_parses_without_test_or_example_tables(self):
        crate = ROOT / 'src/Allegiance.Server.Rust/Cargo.toml'
        source = crate.read_text()
        out = filter_cargo_manifest(source)
        self.assert_clean(out, source)


if __name__ == '__main__':
    unittest.main()
