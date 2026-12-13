#!/usr/bin/env python3
"""Two minutes of ordinary --config flight/fire, paired with production C#, 3x."""
import argparse
import fcntl
import json
import os
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run,endpoint,free_port
WORK=ROOT/'.scratch/rs-h69k/ordinary-smoke'


def operator(work):
    value=json.loads((FIXTURES/'ordinary-smoke.json').read_text())
    value['artPath']=str((ROOT/value['artPath']).resolve());value['webSocket']['port']=free_port()
    work.mkdir(parents=True,exist_ok=True)
    path=work/'server.json';path.write_text(json.dumps(value)+'\n')
    assert not (work/'fixture.json').exists()
    return path


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true',help='diagnostics are observations, never goldens')
    p.add_argument('--runs',type=int,default=3);p.add_argument('--development-seconds',type=float);args=p.parse_args()
    os.environ.pop('ALLEGIANCE_ARTWORK_PATH',None)
    seconds=args.development_seconds or 121
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    receipts=[]
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for iteration in range(1,args.runs+1):
            pair={}
            for backend in ('csharp','rust'):
                work=WORK/str(iteration)/backend;config=operator(work)
                with endpoint(backend,config,work,configured=True) as server:
                    output=work/'clients.json'
                    receipt=run(['dotnet',CS,'ordinary-client',server.uri('tcp'),server.uri('ws'),output,str(seconds)],timeout=seconds+60)
                    value=json.loads(output.read_text());assert value['seconds']>=seconds
                    assert value['configured'] and all(0 in stages and 2 in stages for stages in value['stages'])
                    assert {c['transport'] for c in value['clients']}=={'tcp','ws'}
                    assert all(c['moved'] and c['ownShots']>0 and c['fireControls']>0 and c['messages']>0 for c in value['clients'])
                assert server.process.returncode==0
                diagnostic=next((line for line in server.lines if line.startswith('[ordinary] ')),None)
                assert diagnostic,'ordinary tick/entity counts missing'
                value['server']={k:int(v) for k,v in (part.split('=') for part in diagnostic.split()[1:])}
                pair[backend]=value
                print(f'run={iteration} {backend} seconds={value["seconds"]:.3f} '+receipt.decode().strip()+' '+diagnostic,flush=True)
                for c in value['clients']:
                    print(f'run={iteration} {backend} {c["transport"]} messages={c["messages"]} controls={c["controls"]} ownShots={c["ownShots"]} distance={c["maxDistance"]}',flush=True)
            receipts.append(pair)
            (WORK/'receipts.json').write_text(json.dumps(receipts,indent=2)+'\n')
    qualified=seconds>=120 and args.runs>=3
    print(f'PROCESS_ORDINARY_SMOKE_{"PASS" if qualified else "DEVELOPMENT"} runs={args.runs} seconds={seconds} transports=TCP+WS paired=C# configured=true bots=not-configured',flush=True)
if __name__=='__main__':main()
