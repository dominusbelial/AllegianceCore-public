#!/usr/bin/env python3
"""Linux/glibc H18/H19 load timing and allocation receipt; no performance target.
Build the Release oracle and Rust example first. Private bytes never exported.
Default timing excludes disk IO and JSON. --full covers all 14 tables;
--full --catalogs also includes catalog filesystem IO and plan validation.
"""
import argparse
import tempfile
import fcntl
import json
import os
from pathlib import Path
import re
import statistics
import subprocess

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT/'.scratch'
RUST = ROOT/'src/Allegiance.Server.Rust/target/release/examples/igc_tables'
CSHARP = ROOT/'tools/rs-igc-oracle/bin/Release/net10.0/rs-igc-oracle.dll'
SHIM = SCRATCH/'h18-allocations.so'


def run(path, count, parse=False, allocations=False, full=False, catalog_args=()):
    env = os.environ.copy()
    if allocations:
        env['LD_PRELOAD'] = str(SHIM)
    result = subprocess.run([str(RUST),'bench-full' if full else 'bench',str(path),str(count)]+(['--parse'] if parse else [])+list(map(str,catalog_args)),
                            env=env, check=True, capture_output=True, text=True)
    if allocations:
        match = re.search(r'rs_h18_allocations calls=(\d+) requested_bytes=(\d+)',result.stderr)
        assert match, 'allocation meter did not run'
        return tuple(map(int,match.groups()))
    return float(re.search(r'ns_per_load=([\d.]+)',result.stdout)[1])


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--full",action="store_true",help="all H18+H19 static tables")
    parser.add_argument("--catalogs",action="store_true",help="also load maps/ranks and validate authored plans, including disk IO")
    args=parser.parse_args()
    if args.catalogs and not args.full:parser.error("--catalogs requires --full")
    temp=tempfile.TemporaryDirectory(prefix="rsh19-bench-")
    public=Path(temp.name)
    (public/"maps.txt").write_text("2\n2,Arena,arena\n6,Six,arena6\n")
    (public/"ranks.txt").write_text("2\n0,Recruit\n1,Pilot\n")
    SCRATCH.mkdir(exist_ok=True)
    subprocess.run(['gcc','-O2','-std=c11','-Wall','-Wextra','-Werror','-fPIC','-shared',
                    str(ROOT/'tools/rs-igc-oracle/allocations.c'),'-o',str(SHIM)],check=True)
    inputs = [('synthetic',ROOT/'tools/rs-oracle/bundles/v1/synthetic-core.igc',1000 if args.catalogs else 10000,public,'synthetic-core')]
    art = os.environ.get('ALLEGIANCE_ARTWORK_PATH')
    if art and (Path(art)/'PCore001.igc').is_file():
        inputs.append(('private-core',Path(art)/'PCore001.igc',100 if args.catalogs else 1000,Path(art),'PCore001'))
    else:
        print('SKIP: private corpus missing')
    receipts=[]
    for label,path,count,catalog,core_name in inputs:
        catalog_args=["--catalogs",catalog,"--plans",ROOT/"data/showcase-plans","--core-name",core_name] if args.catalogs else []
        for parse in (False,True):
            samples=[run(path,count,parse,full=args.full,catalog_args=catalog_args) for _ in range(7)]
            zero=run(path,0,parse,True,full=args.full,catalog_args=catalog_args)
            measured=run(path,count,parse,True,full=args.full,catalog_args=catalog_args)
            receipts.append(dict(input=label,language='Rust',parse=parse,iterations=count,
                                 samplesNs=samples,medianNs=statistics.median(samples),minNs=min(samples),maxNs=max(samples),
                                 allocationBaseline=zero,allocationMeasured=measured,
                                 allocationCallsPerLoad=(measured[0]-zero[0])/count,
                                 requestedBytesPerLoad=(measured[1]-zero[1])/count))
        samples=[]
        for _ in range(7):
            result=subprocess.run(['dotnet',str(CSHARP),'bench-full' if args.full else 'bench',str(path),str(count),*map(str,catalog_args)],check=True,capture_output=True,text=True,
                                  env={**os.environ,'DOTNET_TieredCompilation':'0'})
            samples.append(json.loads(result.stdout))
        receipts.append(dict(input=label,language='C#',parse=False,iterations=count,
                             samplesNs=[v['nsPerLoad'] for v in samples],
                             medianNs=statistics.median(v['nsPerLoad'] for v in samples),
                             minNs=min(v['nsPerLoad'] for v in samples),maxNs=max(v['nsPerLoad'] for v in samples),
                             allocatedBytesPerLoad=statistics.median(v['allocatedBytesPerLoad'] for v in samples)))
    temp.cleanup()
    print(json.dumps(dict(schema='rs-h19-load-bench/1' if args.full else 'rs-h18-load-bench/1',fullTables=args.full,catalogIo=args.catalogs,warmupLoads=100,samplesPerRecipe=7,samples=receipts),indent=2))


if __name__=='__main__':
    # Serialize the entire measurement, including Rust, against .NET tests.
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        main()
