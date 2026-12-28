#!/usr/bin/env python3
"""B1 publication originals, closure, provenance and unchanged join regressions."""
import gzip
import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import struct
import unittest


def module(name, file):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(file))
    value = importlib.util.module_from_spec(spec); spec.loader.exec_module(value)
    return value


packs = module('scene_packs', 'p1066-scene-packs.py')
provenance = module('scene_provenance', 'p1061-browser-provenance.py')


class ScenePacksTests(unittest.TestCase):
    def test_native_and_processed_sources_retain_their_specific_licenses(self):
        self.assertIn('MIT', packs.provenance('f104bmp.mdl'))
        self.assertIn('CC BY 4.0', packs.provenance('p589obj/helix-nebula.png'))
        for slug in ['helix-nebula', 'lion-nebula-nasa']:
            derived = packs.provenance('p589obj/' + slug + '-' + 'a'*64 + '.rgba')
            self.assertIn('derived premultiplied pixels', derived)
            self.assertIn('Public Domain' if slug == 'lion-nebula-nasa' else 'CC BY 4.0', derived)
        nasa = packs.provenance('p589obj/lion-nebula-nasa.png')
        self.assertIn('Public Domain', nasa)
        self.assertNotIn('CC BY', nasa)
        self.assertIn('CC BY 4.0', packs.provenance('p589gal/000.png'))
        self.assertIn('Derived raw premultiplied atlas', packs.provenance('p589gal/atlas-' + 'a'*64 + '.rgba'))
        with self.assertRaisesRegex(ValueError, 'Missing scene artwork attribution'):
            packs.provenance('p589obj/uncredited.png')

    def test_verified_original_closure_join_unchanged_and_hashed_notice_attribution(self):
        with tempfile.TemporaryDirectory(prefix='p1066-packs-') as directory:
            root, art = Path(directory) / 'generation', Path(directory) / 'art'
            (root / 'packs').mkdir(parents=True); art.mkdir()
            # P1073 — generated-map families and the native hangar launch animation are
            # part of the published set; the fixture supplies every required stem so a
            # genuinely missing publication file still fails closed below.
            generated = ['nebplnt36bmp', 'nebplnt35bmp', 'nebplnt02bmp', 'nebplnt23bmp', 'nebplnt19bmp',
                         'nebplnt01bmp', 'nebplnt03bmp', 'nebplnt04bmp', 'nebplnt05bmp', 'nebplnt06bmp',
                         'nebplnt07bmp', 'nebplnt08bmp', 'nebplnt09bmp', 'nebplnt10bmp', 'nebplnt11bmp',
                         'nebplnt12bmp', 'nebplnt16bmp', 'nebplnt24bmp', 'nebplnt25bmp', 'nebplnt29bmp',
                         'nebplnt30bmp', 'nebplnt31bmp', 'nebplnt33bmp', 'nebplnt37bmp',
                         'plnt19bmp', 'plnt42bmp', 'alephbmp', 'animlaunch', 'animlaunchbmp',
                         'bgrnd03', 'bgrnd03bmp', 'bgrnd05', 'bgrnd05bmp', 'bgrnd51', 'bgrnd51bmp',
                         'bgrnd52', 'bgrnd52bmp', 'bgrnd53', 'bgrnd53bmp', 'bgrnd55', 'bgrnd55bmp',
                         'bgrnd56', 'bgrnd56bmp'] + [f'globe{n}' for n in range(1, 9)] + [f'environment{n}bmp' for n in range(1, 9)]
            for name in ['moonbmp', 'moon7bmp', 'moonnebbmp', 'f104bmp', 'f105bmp', 'f106bmp', 'f101bmp', 'debris1bmp', 'build', 'exp20bmp', 'exp22bmp', 'exp23bmp', 'exp24bmp', 'exp25bmp', 'fx18bmp', 'fx09bmp', 'fx11bmp', 'f103bmp', 'utl10', 'fxminebmp', 'cc_cmtexbmp', 'sectorwarningbmp', 'sectorcapitalbmp', 'sectorbomberbmp', 'sectorminerbmp', 'sectorcombatbmp'] + generated:
                (art / (name + '.mdl')).write_text('fixture ' + name)
            (art / 'lens30.x').write_bytes(b'fixture lens geometry')
            (art / 'e_telebmp.mdl').write_text('use "model"; ImageFromFile("e_tele.png", false);')
            (art / 'e_tele.png').write_bytes(b'fixture original teleport')
            # P1069 B2 — exhaust art closure (scripts import their PNGs).
            (art / 'e_smokebmp.mdl').write_text('use "model"; ImageFromFile("e_smoke.png", false);')
            (art / 'e_smoke.png').write_bytes(b'fixture original smoke')
            (art / 'e_firebmp.mdl').write_text('use "model"; ImageFromFile("e_fire.png", false);')
            (art / 'e_fire.png').write_bytes(b'fixture original fire')
            (art / 'p589obj').mkdir(); (art / 'p589obj/helix-nebula.png').write_bytes(b'fixture processed painting')
            (art / 'giantobj').mkdir(); (art / 'giantobj/milkyway_terra.png').write_bytes(b'fixture processed giant')
            (art / 'giant-objects.json').write_text('{"objects":[{"image":"milkyway_terra.png","cluster_id":1057}]}')
            join = b'{"version":2,"assets":[]}'
            (root / 'join-manifest.json').write_bytes(join)
            (root / 'battle-manifest.json').write_text('{"version":1,"assets":[],"packs":[]}')
            (art / 'p589gal').mkdir()
            for name in ['002.png', '001.png', '003.png']:
                (art / 'p589gal' / name).write_bytes(b'fixture sprite ' + name.encode())
            atlas_root = Path(directory) / 'derived'
            (atlas_root / 'p589gal').mkdir(parents=True)
            source_hash = packs.galaxy_source_hash(art, list((art / 'p589gal').glob('*.png')))
            atlas_name = 'p589gal/atlas-' + source_hash + '.rgba'
            atlas = (struct.pack('<8s5i32s', b'GALATLAS', 1, 1024, 28, 3, 3, bytes.fromhex(source_hash)) +
                     struct.pack('<4f', 2/1024, 2/28, 26/1024, 26/28) * 4 + bytes(1024*28*4))
            (atlas_root / atlas_name).write_bytes(atlas)
            (atlas_root / 'p589obj').mkdir()
            painting_hash = packs.galaxy_source_hash(art, [art / 'p589obj/helix-nebula.png'])
            painting_name = 'p589obj/helix-nebula-' + painting_hash + '.rgba'
            painting_data = struct.pack('<8s3i32s', b'PMULRGBA', 1, 2, 3, bytes.fromhex(painting_hash)) + bytes(24)
            (atlas_root / painting_name).write_bytes(painting_data)
            # Without the atlas no photograph of the old black sky is published.
            plain = packs.build(root, art)
            self.assertEqual([], plain['derivedFiles'])
            plain_index = json.loads((root / 'battle-manifest.json').read_text())
            self.assertFalse(any(a['source'].startswith(('p589', 'giant')) for a in plain_index['assets']))
            self.assertFalse(any(p['key'] in ('scene-paintings', 'scene-giants') for p in plain_index['packs']))
            self.assertEqual([], plain_index['sceneGiantSectors'])
            self.assertNotIn('NASA', (root / 'scene-NOTICE.txt').read_text())
            receipt = packs.build(root, art, atlas_root)
            self.assertEqual([atlas_name, painting_name], [a['source'] for a in receipt['derivedFiles']])
            self.assertFalse(any(a['source'].startswith('p589obj/') for a in receipt['originalFiles']))
            self.assertEqual(painting_hash, receipt['distantTextures'][0]['sourceHash'])
            self.assertFalse(any(a['source'].startswith('p589gal/') for a in receipt['originalFiles']))
            self.assertEqual(source_hash, receipt['galaxyAtlas']['sourceHash'])
            self.assertEqual(3, receipt['galaxyAtlas']['spriteCount'])
            self.assertTrue(receipt['joinUnchanged'])
            self.assertEqual(join, (root / 'join-manifest.json').read_bytes())
            index = json.loads((root / 'battle-manifest.json').read_text())
            native = next(p for p in index['packs'] if p['key'] == 'scene-b1')
            names = {n for p in index['packs'] for n in p['sources']}
            # P1124: every DrawMini warning tier ships original bytes in the
            # existing verified priority-1 scene closure (join stays unchanged).
            for stem in ['sectorwarningbmp', 'sectorcapitalbmp', 'sectorbomberbmp', 'sectorminerbmp', 'sectorcombatbmp']:
                self.assertIn(stem + '.mdl', native['sources'])
                asset = next(a for a in index['assets'] if a['source'] == stem + '.mdl')
                self.assertEqual((art / (stem + '.mdl')).read_bytes(), (root / asset['path']).read_bytes())
            self.assertNotIn('build.mdl', native['sources'])
            self.assertFalse(any(n.startswith('p589') for n in native['sources']))
            self.assertEqual([1057], index['sceneGiantSectors'])
            self.assertIn('e_tele.png', names); self.assertIn('giant-objects.json', names)
            # P1069 B2 — the exhaust pack is its own verified closure and carries
            # the scripts' imported PNGs (original bytes only).
            engine = next(p for p in index['packs'] if p['key'] == 'scene-engines')
            self.assertEqual(['e_fire.png', 'e_firebmp.mdl', 'e_smoke.png', 'e_smokebmp.mdl'], engine['sources'])
            self.assertNotIn('e_tele.png', engine['sources'])
            paintings = next(p for p in index['packs'] if p['key'] == 'scene-paintings')
            self.assertEqual([painting_name, atlas_name], sorted(paintings['sources'], reverse=True))
            self.assertFalse(any(n.startswith('p589gal/') and n.endswith('.png') for n in names))
            for a in index['assets']:
                data = (root / a['path']).read_bytes()
                self.assertEqual(data, ((atlas_root if a['source'].endswith('.rgba') else art) / a['source']).read_bytes())
                self.assertEqual(hashlib.sha256(data).hexdigest(), a['sha256'])
                self.assertEqual(data, gzip.decompress((root / (a['path'] + '.gz')).read_bytes()))
            painting = next(a for a in index['assets'] if a['source'].startswith('p589obj/'))
            self.assertIn('CC BY 4.0', painting['provenance'])
            # Publisher fingerprints notices before emitting final provenance.
            hashed = 'scene-NOTICE.012345.txt'
            (root / 'scene-NOTICE.txt').rename(root / hashed)
            (root / 'app-manifest.json').write_text(json.dumps({'files': {'scene-NOTICE.txt': hashed}}))
            self.assertEqual(hashed, provenance.notice_path(root, 'scene-NOTICE.txt'))
            saved = provenance.load(root)
            self.assertTrue(any(hashed in a['provenance'] for p in saved for a in p['assets']))
            self.assertIn('NASA', (root / hashed).read_text())
            self.assertIn('P1110 derived galaxy atlas', (root / hashed).read_text())
            # A rebuilt index replaces an older derived member as well as PNGs.
            stale = dict(next(a for a in index['assets'] if a['source'] == atlas_name))
            stale['source'] = 'p589gal/atlas-' + '0'*64 + '.rgba'
            index['assets'].append(stale)
            (root / 'battle-manifest.json').write_text(json.dumps(index))
            packs.build(root, art, atlas_root)
            rebuilt = json.loads((root / 'battle-manifest.json').read_text())
            self.assertNotIn(stale['source'], [a['source'] for a in rebuilt['assets']])
            self.assertEqual(len(rebuilt['packs']), len({p['key'] for p in rebuilt['packs']}))
            # Rebuild removes both the original PNG and stale derived painting.
            stale_painting = dict(painting); stale_painting['source'] = 'p589obj/helix-nebula-' + '0'*64 + '.rgba'
            rebuilt['assets'] += [stale_painting, dict(painting, source='p589obj/helix-nebula.png')]
            (root / 'battle-manifest.json').write_text(json.dumps(rebuilt))
            packs.build(root, art, atlas_root)
            self.assertNotIn(stale_painting['source'], [a['source'] for a in json.loads((root / 'battle-manifest.json').read_text())['assets']])
            for bad in [painting_data[:-1], painting_data + b'x', b'BADMAGIC' + painting_data[8:],
                        painting_data[:20] + bytes(32) + painting_data[52:],
                        struct.pack('<8s3i32s', b'PMULRGBA', 1, 1025, 1, bytes.fromhex(painting_hash)) + bytes(4100)]:
                (atlas_root / painting_name).write_bytes(bad)
                with self.assertRaisesRegex(ValueError, 'Invalid/stale'):
                    packs.build(root, art, atlas_root)
            (atlas_root / painting_name).write_bytes(painting_data)
            (art / 'p589obj/helix-nebula.png').write_bytes(b'changed painting')
            with self.assertRaises(FileNotFoundError):
                packs.build(root, art, atlas_root)
            (art / 'p589obj/helix-nebula.png').write_bytes(b'fixture processed painting')
            # The source commitment cannot be reused after a source changes.
            (art / 'p589gal/001.png').write_bytes(b'changed source')
            with self.assertRaises(FileNotFoundError):
                packs.build(root, art, atlas_root)
            (art / 'p589gal/001.png').write_bytes(b'fixture sprite 001.png')
            (atlas_root / atlas_name).write_bytes(atlas[:-1])
            with self.assertRaisesRegex(ValueError, 'Invalid/stale'):
                packs.build(root, art, atlas_root)

    def test_missing_required_scene_art_fails_closed(self):
        with tempfile.TemporaryDirectory(prefix='p1066-missing-') as directory:
            root, art = Path(directory) / 'generation', Path(directory) / 'art'
            (root / 'packs').mkdir(parents=True); art.mkdir()
            (root / 'join-manifest.json').write_text('{"version":2,"assets":[]}')
            (root / 'battle-manifest.json').write_text('{"version":1,"assets":[],"packs":[]}')
            with self.assertRaisesRegex(ValueError, 'Missing desktop scene artwork'):
                packs.build(root, art)


if __name__ == '__main__':
    unittest.main()
