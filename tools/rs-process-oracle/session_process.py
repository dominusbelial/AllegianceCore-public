#!/usr/bin/env python3
"""Two shipped TCP/WS transports fly/fight through main; C# paired diagnostics."""
import argparse
import fcntl
import json
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run,runtime_fixture,endpoint

WORK=ROOT/'.scratch/rs-h69f/session-process'
def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--write',action='store_true')
    p.add_argument('--seconds',type=float,default=130,help='130 seconds includes warm-up and 120 seconds of observed firing before combat; shorter runs are development-only')
    args=p.parse_args()
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    setup=runtime_fixture(WORK/'probe',fixture=FIXTURES/'session-process.json',transport='ws')
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        reference=run(['dotnet',CS,'probe',setup.parent/'server.json'],timeout=30)
        world=FIXTURES/'session-world.json'
        if args.write:
            pending=world.with_name(world.name+'.tmp');pending.write_bytes(reference);pending.replace(world)
        else:assert world.read_bytes()==reference,'persistent session world differs from C# boot'
        observations={}
        for backend in ('rust','csharp'):
            work=WORK/backend
            fixture=runtime_fixture(work,fixture=FIXTURES/'session-process.json',transport='ws')
            with endpoint(backend,fixture,work) as server:
                output=work/'clients.json'
                receipt=run(['dotnet',CS,'flight-client',server.uri('tcp'),server.uri('ws'),output,str(args.seconds)],timeout=args.seconds+40)
                result=json.loads(output.read_text())
                assert result['seconds']>=args.seconds
                assert len(result['clients'])==2 and {c['transport'] for c in result['clients']}=={'tcp','ws'}
                assert all(c['moved'] and c['controls']>0 and c['messages']>0 and c['ownShots']>0 for c in result['clients'])
                if args.seconds>=130:assert all(c['fireSeconds']>=120 and c['ownFireSeconds']>=120 for c in result['clients'])
                assert result['clients'][1]['ejects']>0 and result['clients'][1]['respawns']>0
                print(f'{backend}: '+receipt.decode().strip(),flush=True)
            assert server.process.returncode==0,'clean signal drain'
            diagnostic=next((line for line in server.lines if line.startswith('[session-fixture] ')),None)
            assert diagnostic,'actual tick/entity counts missing'
            result['server']={key:int(value) for key,value in (field.split('=') for field in diagnostic.split()[1:])}
            observations[backend]=result
            print(f'{backend}: '+diagnostic,flush=True)
            for client in result['clients']:
                print(f"{backend} {client['transport']}: messages={client['messages']} frames={client['frames']} controls={client['controls']} moved={client['moved']} ownShots={client['ownShots']} ownFireSeconds={client['ownFireSeconds']:.3f} fireSeconds={client['fireSeconds']:.3f} kills={client['kills']} ejects={client['ejects']} respawns={client['respawns']}",flush=True)
        (WORK/'receipt.json').write_text(json.dumps(observations,indent=2)+'\n')
    print(f'PROCESS_SESSION_FLIGHT_{"PASS" if args.seconds>=130 else "DEVELOPMENT"} seconds={args.seconds} transports=TCP+WS paired=C# fixture-only',flush=True)
if __name__=='__main__':main()
