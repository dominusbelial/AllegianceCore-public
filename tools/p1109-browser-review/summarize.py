"""Print frame distributions, browser resource totals and actual generation sizes in bytes."""
import argparse
from collections import defaultdict
import gzip
import json
import math
import re
from pathlib import Path
import statistics


def group(path):
    if '/packs/' in path:
        return 'packs'
    if path.endswith('.wasm'):
        if '/_framework/' in path and 'dotnet.native.' not in path:
            return 'managed Webcil'
        return 'native Wasm'
    if path.endswith('.dll'):
        return 'DLL'
    if path.endswith('.dat'):
        return 'globalization'
    if path.endswith('.js'):
        return 'JavaScript'
    return 'other'


def sides(files):
    sizes = [0, 0, 0]
    for file in files:
        for i, ext in enumerate(('', '.gz', '.br')):
            side = Path(str(file) + ext)
            if side.is_file():
                sizes[i] += side.stat().st_size
    return [len(files), *sizes]


def generation(root):
    files = defaultdict(list)
    for file in root.rglob('*'):
        if file.is_file() and file.suffix not in ('.br','.gz'):
            files[group('/' + file.relative_to(root).as_posix())].append(file)
    print('Generation: files, raw, gzip and Brotli sidecars (absent = 0)')
    for key, paths in sorted(files.items()):
        print(key, sides(paths))
    used = set()
    for stage in ('starter','join','sector','battle'):
        f = root / (stage + '-manifest.json')
        if not f.exists():
            continue
        data = json.loads(f.read_text())
        groups = data['sectors'] if stage == 'sector' else [data]
        paths = {root/a['path'] for g in groups for a in g['assets']}
        print(stage, 'incremental', sides(paths-used), 'manifest raw/gzip9', f.stat().st_size, len(gzip.compress(f.read_bytes(),mtime=0)))
        used.update(paths)


def samples(file):
    receipt = json.loads(file.read_text())
    for name in ('menu','battle','settled'):
        if name not in receipt:
            continue
        data = receipt[name]
        print(name,'frames',len(data['frames']),'first frame',data['firstFrame'])
        for metric in ('gap','tick','kni','jsToManaged','draws','state','uploads','textures','bindTexture','bindBuffer','vertexAttribPointer'):
            values = sorted(row.get(metric,0) for row in data['frames'])
            print(metric,*(round(v,3) for v in [statistics.mean(values),values[math.ceil(len(values)*.95)-1],values[math.ceil(len(values)*.99)-1]]))
        resources = defaultdict(lambda:[0,0,0,0])
        for r in data['resources']:
            totals = resources[group(r['path'])]
            for i,v in enumerate([1,r['decoded'],r['encoded'],r['transfer']]):
                totals[i] += v
        print('Resource Timing cumulative: requests, decoded, encoded, transfer',dict(resources))
        print('GC from/to, ms',data['from'],data['to'],data.get('elapsed'))
        if data.get('from') and data.get('to') and data.get('elapsed'):
            seconds = data['elapsed'] / 1000
            pauses = [float(match[1]) for line in data.get('gcLog', [])
                      if (match := re.search(r'\bstw ([\d.]+)ms', line))]
            print('Allocated B/s', (data['to'][0] - data['from'][0]) / seconds,
                  'pause count, pauses/s, STW ms/s, max ms',
                  len(pauses), len(pauses) / seconds, sum(pauses) / seconds, max(pauses, default=0))
        largest = max(data['frames'], key=lambda r: r['tick'])
        print('Longest tick', largest)
        for when in ('before','after'):
            m=data[when]
            print(when,m['flight']['battle'],m['battlePacks'],m['managedHeapBytes'])
    if 'micro' in receipt:
        print('Mission.Update and snapshot measurements',receipt['micro'])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('generation',type=Path)
    parser.add_argument('sample',nargs='?',type=Path)
    args=parser.parse_args()
    generation(args.generation)
    if args.sample:
        samples(args.sample)
