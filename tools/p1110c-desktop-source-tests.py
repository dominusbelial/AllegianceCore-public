#!/usr/bin/env python3
"""Verify the desktop-active renderer sources are byte-identical to P1110b."""
import hashlib
from pathlib import Path
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[1]
EXPECTED = {
    'PlanetPoster': '05dd6181521d098939b5b3788bf6e8b96ece8149131a338d579b2ba4b7d1713e',
    'MoonRenderer': '34c211c88d8408528d4a7349dbb72962249e65443a894261063b71110808c9d4',
    'BlackSkyRenderer': '6596106bb6f58922d1358282cc202de26b5032799c91b496210480b9db47da6c',
    'AlephGlimpseRenderer': 'd3a8fb6f196eeffc4a70302f0e754259b39f5230165f1a9a78c489491c2ef52a',
}


class DesktopSources(unittest.TestCase):
    def test_desktop_sources_match_p1110b(self):
        for name, digest in EXPECTED.items():
            with self.subTest(renderer=name):
                source = (ROOT / 'src/Allegiance.ClientCore.Game/Rendering' / (name + '.cs')).read_bytes()
                output = subprocess.run(['cpp', '-P', '-w', '-x', 'c', '-'],
                                        input=source, check=True, capture_output=True).stdout
                self.assertEqual(digest, hashlib.sha256(output).hexdigest())


if __name__ == '__main__':
    unittest.main()
