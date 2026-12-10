#!/usr/bin/env python3
"""Compare decompressed JSON exactly; report compressed identity separately."""
import argparse
import fcntl
import json
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run
from check import difference

WORK=ROOT/'.scratch/rs-h69c/briefings'

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    args=parser.parse_args()
    WORK.mkdir(parents=True,exist_ok=True)
    fixture=FIXTURES/'briefings.json'
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','process_briefing'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    rust=json.loads(run([CRATE/'target/debug/examples/process_briefing',fixture],timeout=30))
    (WORK/'rust.json').write_text(json.dumps(rust)+'\n')
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        csharp=json.loads(run(['dotnet',CS,'briefings',fixture],timeout=30))
        decoded=json.loads(run(['dotnet',CS,'briefings-decode',WORK/'rust.json'],timeout=30))
    assert len(rust)==len(csharp)==len(decoded)
    results=[]
    for rs,cs,client in zip(rust,csharp,decoded):
        assert rs['name']==cs['name']==client['name']
        if rs['jsonHex']!=cs['jsonHex']:
            raise AssertionError(f'scenario={rs["name"]} field=decompressed-json {difference(cs["jsonHex"],rs["jsonHex"])}')
        assert client['jsonHex']==cs['jsonHex'],f'{rs["name"]}: unchanged C# client decode differs'
        same=rs['wireHex']==cs['wireHex']
        print(f'{rs["name"]}: decompressed=byte-equal unchanged-client=decoded compressed-identical={str(same).lower()}',flush=True)
        results.append(dict(name=rs['name'],jsonHex=rs['jsonHex'],rustWireHex=rs['wireHex'],csharpWireHex=cs['wireHex'],compressedIdentical=same))
    golden=HERE/'goldens/briefings.json'
    encoded=json.dumps(results,indent=2)+'\n'
    if args.write:golden.write_text(encoded)
    else:assert golden.read_text()==encoded,'persistent briefing golden differs'
    print(f'PROCESS_BRIEFINGS_PASS scenarios={len(results)} decompressed-identical={len(results)} compressed-identical={sum(r["compressedIdentical"] for r in results)}',flush=True)

if __name__=='__main__':main()
