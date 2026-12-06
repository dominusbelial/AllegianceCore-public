#!/usr/bin/env python3
"""RS-H21 authored boot timing and allocations, using the existing IGC oracle.
Preload Core/Map once; exclude IO, decoding, JSON and join preview. C# builds
real Mission/Ship objects through reflection; Rust builds boot descriptors.
These scope-labeled startup observations are not a full-server speedup claim.
Build the Release oracle and file_map example first. All measurements take
the shared test lock. Only names, counts, timing and allocation numbers escape.
"""
import argparse
import fcntl
import json
import os
from pathlib import Path
import platform
import re
import statistics
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]
RUST = ROOT/'src/Allegiance.Server.Rust/target/release/examples/file_map'
CSHARP = ROOT/'tools/rs-igc-oracle/bin/Release/net10.0/rs-igc-oracle.dll'
SHIM = ROOT/'.scratch/h21-allocations.so'


def run(*args, env=None):
    return subprocess.run(list(map(str, args)), cwd=ROOT, env=env,
                          check=True, capture_output=True, text=True)


def rust(core, map_path, options, count, meter=False):
    env = os.environ.copy()
    if meter:
        env['LD_PRELOAD'] = str(SHIM)
    result = run(RUST, 'boot-bench', core, map_path, options, count, env=env)
    if meter:
        match = re.search(r'rs_h18_allocations calls=(\d+) requested_bytes=(\d+)', result.stderr)
        if not match:
            raise RuntimeError('allocation meter did not run')
        return tuple(map(int, match.groups()))
    return json.loads(result.stdout)['nsPerBoot']


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--samples', type=int, default=7)
    args = parser.parse_args()
    if args.samples < 1:
        parser.error('--samples must be positive')
    run('gcc', '-O2', '-std=c11', '-Wall', '-Wextra', '-Werror', '-fPIC', '-shared',
        ROOT/'tools/rs-igc-oracle/allocations.c', '-o', SHIM)
    bundle = ROOT/'tools/rs-oracle/bundles/v1'
    inputs = [('synthetic', bundle/'synthetic-core.igc', bundle/'synthetic-map.igc', 2, [0, 0], 10000)]
    missing = []
    art = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
    if art and (Path(art)/'PCore001.igc').is_file():
        art = Path(art)
        civs = json.loads(run('dotnet', CSHARP, 'boot-civs', art/'PCore001.igc').stdout)
        catalog = json.loads(run('dotnet', CSHARP, 'boot-catalog', art).stdout)
        for entry in catalog:
            name = entry['FileName']
            path = art/(name if name.lower().endswith('.igc') else name+'.igc')
            if path.is_file():
                n = entry['Teams']
                inputs.append((name, art/'PCore001.igc', path, n, [civs[i % len(civs)] for i in range(n)], 100))
            else:
                missing.append(name)
        private = 'mounted'
    else:
        private = 'private corpus missing'
    receipts = []
    with tempfile.TemporaryDirectory(prefix='rs-h21-bench-') as temp:
        options = Path(temp)/'options.json'
        for name, core, map_path, teams, civs, count in inputs:
            options.write_text(json.dumps({'game':{'name':'benchmark','teams':teams,'civIds':civs,
                                                   'sideNames':['Side'+str(i) for i in range(teams)]},
                                           'civSeed':42,'spawnCount':0}))
            rs = [rust(core, map_path, options, count) for _ in range(args.samples)]
            baseline = rust(core, map_path, options, 0, True)
            measured = rust(core, map_path, options, count, True)
            cs = [json.loads(run('dotnet', CSHARP, 'boot-bench', core, map_path, options, count,
                                env={**os.environ, 'DOTNET_TieredCompilation':'0'}).stdout)
                  for _ in range(args.samples)]
            receipts.append({'input':name,'iterations':count,'rustSamplesNs':rs,
                             'rustMedianNs':statistics.median(rs),'rustAllocationBaseline':baseline,
                             'rustAllocationMeasured':measured,'rustAllocationCallsPerBoot':(measured[0]-baseline[0])/count,
                             'rustRequestedBytesPerBoot':(measured[1]-baseline[1])/count,
                             'csharpSamplesNs':[v['nsPerBoot'] for v in cs],
                             'csharpMedianNs':statistics.median(v['nsPerBoot'] for v in cs),
                             'csharpManagedBytesPerBoot':statistics.median(v['allocatedBytesPerBoot'] for v in cs)})
    cpu = next((line.split(':',1)[1].strip() for line in Path('/proc/cpuinfo').read_text().splitlines()
                if line.startswith('model name')), 'unknown')
    value = {'schema':'rs-h21-boot-bench/1','warmupBoots':100,'samplesPerInput':args.samples,
             'scope':'predecoded authored assembly, compatibility, debug-off homes/tech and initial-miner descriptors; C# real Mission/Ship construction through reflection; excludes join previews, IO, decoding, JSON and H23 generated population',
             'privateCorpus':private,'missingCatalogFiles':missing,
             'host':{'cpu':cpu,'architecture':platform.machine(),'kernel':platform.release(),
                     'affinityCpus':len(os.sched_getaffinity(0)),
                     'libc':platform.libc_ver(),'rust':run(Path.home()/'.cargo/bin/rustc','--version').stdout.strip(),
                     'dotnetSdk':run('dotnet','--version').stdout.strip()},
             'inputs':receipts}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(value, indent=2)+'\n')
    print('boot benchmark: '+str(len(receipts))+' inputs; '+private+'; '+str(len(missing))+' missing catalog files')


if __name__ == '__main__':
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        main()
