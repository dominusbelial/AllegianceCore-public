#!/usr/bin/env python3
"""Readable CSV view of the explicit compressed coverage manifest."""
import argparse
import csv
import gzip
import json
from pathlib import Path
import sys

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--source', default='', help='substring of the repository-relative C# declaration identity')
parser.add_argument('--session', help='exact owning RS-H session')
parser.add_argument('--excluded', action='store_true')
args = parser.parse_args()
manifest = json.loads(gzip.decompress((Path(__file__).parent / 'manifest.v1.json.gz').read_bytes()))
output = csv.writer(sys.stdout, lineterminator='\n')
output.writerow(['responsibility', 'session', 'module', 'disposition', 'reason'])
for identity, key in sorted(manifest['declarations'].items()):
    owner = manifest['owners'][key]
    if args.source not in identity or args.session and owner['session'] != args.session:
        continue
    if args.excluded and owner['disposition'] != 'excluded':
        continue
    output.writerow([identity, owner['session'], owner['module'], owner['disposition'], owner['reason']])
