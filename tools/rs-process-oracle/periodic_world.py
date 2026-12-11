#!/usr/bin/env python3
"""Complete H61/H62/H63 packets over the production C#/Rust live graph."""
import argparse
import fcntl
import gzip
import json
from harness import ROOT, HERE, FIXTURES, CRATE, CS, run
from check import difference

WORK = ROOT/'.scratch/rs-h69e/periodic-world'
CASES = ('live-periodic', 'live-periodic-motion', 'live-periodic-damage', 'live-periodic-targets',
         'live-periodic-probes', 'live-periodic-missiles', 'live-periodic-mines',
         'live-periodic-mining', 'live-periodic-treasures')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write', action='store_true')
    args = parser.parse_args()
    WORK.mkdir(parents=True, exist_ok=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','process_live_world'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    packets = 0
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for case in CASES:
            fixture = FIXTURES/(case+'.json')
            rust = json.loads(run([CRATE/'target/debug/examples/process_live_world',fixture],timeout=30))
            csharp = json.loads(run(['dotnet',CS,'live-world',fixture],timeout=30))
            for name, value in [('rust',rust),('csharp',csharp)]:
                (WORK/(case+'.'+name+'.json')).write_text(json.dumps(value)+'\n')
            diff = difference(csharp,rust,'world')
            assert not diff, f'scenario={case} first_divergence={diff}'
            encoded = (json.dumps(csharp,sort_keys=True,separators=(',',':'))+'\n').encode()
            golden = HERE/'goldens'/(case+'.json.gz')
            if args.write:
                golden.write_bytes(gzip.compress(encoded,mtime=0))
            else:
                assert gzip.decompress(golden.read_bytes()) == encoded, f'{case}: saved C# reference differs'
            count = sum(len(row['periodic']) for row in csharp)
            packets += count
            print(f'{case}: snapshots={len(csharp)} packets={count} bytes/CRC/key/guarantee/order exact',flush=True)
    print(f'PROCESS_PERIODIC_WORLD_PASS scenarios={len(CASES)} packets={packets}',flush=True)


if __name__ == '__main__':
    main()
