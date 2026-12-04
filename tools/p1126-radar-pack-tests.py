#!/usr/bin/env python3
"""P1126 headless checks for the ordinary scene builder's native radar closure."""
import importlib.util
from pathlib import Path
import struct
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('scene_packs', Path(__file__).with_name('p1066-scene-packs.py'))
scene = importlib.util.module_from_spec(spec)
spec.loader.exec_module(scene)

class RadarPacks(unittest.TestCase):
    def test_native_core_and_map_icon_offsets_and_case_folding(self):
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp); data=bytearray()
            for kind,size,offset,name in [(29,540,22,'fighter'),(31,524,22,'station'),(32,468,22,'tech'),
                (34,424,22,'weapon'),(23,524,450,'missile'),(24,480,450,'mine'),(25,492,450,'probe'),
                (26,480,450,'chaff'),(5,144,100,'rock'),(4,104,19,'aleph')]:
                payload=bytearray(size); payload[offset:offset+len(name)]=name.encode()
                data+=struct.pack('<hi',kind,size)+payload
            core=root/'core.igc';core.write_bytes(struct.pack('<ii',1,len(data))+data)
            paths={'core.igc':core}
            expected=[]
            for name in ['fighter','station','tech','weapon','missile','mine','probe','chaff','rock','aleph']:
                filename=name+'bmp.mdl';path=root/(filename.upper());path.write_bytes(b'original')
                paths[filename]=path;expected.append(filename)
            self.assertEqual(sorted(expected),scene.radar_icon_sources(paths))
    def test_compact_launcher_is_not_misread_as_buyable_and_absent_art_is_not_published(self):
        with tempfile.TemporaryDirectory() as tmp:
            core=Path(tmp)/'core.igc';record=struct.pack('<hi',34,24)+bytes(24)
            core.write_bytes(struct.pack('<ii',1,len(record))+record)
            self.assertEqual([],scene.radar_icon_sources({'core.igc':core}))

if __name__=='__main__': unittest.main()
