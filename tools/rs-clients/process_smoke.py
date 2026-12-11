#!/usr/bin/env python3
"""H69 main vs production C#, using H70 unchanged consumers and normalization."""
import argparse
import fcntl
import json
import os
from pathlib import Path
import subprocess
import sys

from launch import ensure_built,ROOT,HERE
from smoke import consumer,normalized
sys.path.insert(0,str(ROOT/'tools/rs-process-oracle'))
from harness import endpoint,run,runtime_fixture,CS,environment
from process_launch import ensure_process_built
import periodic_compare


def observe(tool,uri,output,style):
    argv=['dotnet',str(ROOT/f'tools/{tool}/bin/Debug/net10.0/{tool}.dll'),
          '--server-endpoint',uri,'--timeout-seconds','8','--out',str(output)]
    if uri.startswith('ws:'):argv += ['--origin','http://localhost']
    if style:argv += ['--style',style,'--capture',str(output.with_suffix('.png'))]
    result=subprocess.run(argv,cwd=ROOT,capture_output=True,timeout=45,
        env={**environment(),'SDL_VIDEODRIVER':'offscreen','ALSOFT_DRIVERS':'null'})
    if result.returncode:raise RuntimeError((result.stdout+result.stderr).decode(errors='replace')[-1600:])
    return json.loads(output.read_text())


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--world',type=Path,required=True,help='local H53 production probe; never publish private world bytes')
    parser.add_argument('--out',type=Path,default=ROOT/'.scratch/rs-h69/external')
    parser.add_argument('--periodic-variance',action='store_true',help='compare all UDP messages by independent ADU2 lane against repeated production C# observations')
    args=parser.parse_args();args.out.mkdir(parents=True,exist_ok=True)
    ensure_built(['p1051-browser-host','p1048-ws-proof','hud2-proof','reconnect-fault'])
    ensure_process_built()
    run(['dotnet','build',ROOT/'tools/rs-process-oracle/rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'])
    fixture=json.loads((HERE/'fixtures/join.json').read_text())
    fixture['world']=str(args.world.resolve())
    world=json.loads(args.world.read_text())
    fixture['config']['reservedShipIds']=[npc['id'] for npc in world['npcs']]
    fixture['server']=dict(artPath=os.environ.get('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork'),
        staticCore='PCore001.igc',port=0,bindAddress='127.0.0.1',updatesPerSecond=20,
        discovery=dict(enabled=False),reconnect=dict(enabled=True,graceSeconds=5),
        games=[dict(name='RS-H53 join',map='XXV_simple.igc',teams=2,maxPlayersPerTeam=1,
                    civIds=[1,3],sideNames=['Alpha','Bravo'])])
    source=args.out/'source.json';source.write_text(json.dumps(fixture)+'\n')
    results=[]
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for transport in ('tcp','ws','udp'):
            for tool,style in [('p1051-browser-host',None),('p1048-ws-proof',None),('hud2-proof','Classic'),('hud2-proof','Modern')]:
                label=f'{transport}-{tool}-{style or "transport"}';work=args.out/label
                runtime=runtime_fixture(work,fixture=source,transport=transport)
                observations={};errors=[]
                for backend in ('rust','csharp'):
                    try:
                        with endpoint(backend,runtime,work) as server:
                            observations[backend]=observe(tool,server.uri(transport),work/(backend+'.json'),style)
                    except Exception as error:errors.append(backend+': '+str(error))
                diff=None;periodic=None
                if len(observations)==2:
                    left,right=normalized(observations['rust']),normalized(observations['csharp'])
                    if args.periodic_variance and transport=='udp':
                        samples=[observations['csharp']]
                        for index in range(7):
                            with endpoint('csharp',runtime,work) as server:
                                samples.append(observe(tool,server.uri(transport),work/f'csharp-variance-{index}.json',style))
                        try:
                            reference=periodic_compare.calibrated(samples)
                            periodic=periodic_compare.compare(reference,observations['rust'])
                            periodic['variance']=periodic_compare.receipt(reference)
                            assert {k:v for k,v in left.items() if k!='Frames'}=={k:v for k,v in right.items() if k!='Frames'},'consumer metadata differs'
                        except AssertionError as error:diff=str(error)
                    elif left!=right:
                        index=next((i for i,pair in enumerate(zip(left['Frames'],right['Frames'])) if pair[0]!=pair[1]),min(len(left['Frames']),len(right['Frames'])))
                        diff=f'ordered message {index}; counts {len(left["Frames"])}/{len(right["Frames"])}'
                passed=not errors and diff is None
                results.append(dict(scenario=label,passed=passed,difference=diff,errors=errors,periodic=periodic))
                print(('PASS ' if passed else 'GAP ')+label+': '+(diff or '; '.join(errors) or 'H70 normalized observations equal'),flush=True)
        # H70's fault proxy uses TCP. This is the unchanged ConnectionSession,
        # and its own adapter exits nonzero if the assigned ship ID changes.
        work=args.out/'reconnect';runtime=runtime_fixture(work,fixture=source)
        for backend in ('rust','csharp'):
            try:
                with endpoint(backend,runtime,work) as server:
                    output=work/(backend+'.json')
                    run(['dotnet',ROOT/'tools/reconnect-fault/bin/Debug/net10.0/reconnect-fault.dll',
                        '--server-endpoint',server.uri(),'--rounds','1','--grace','5','--out',output],timeout=30)
                    result=json.loads(output.read_text());assert result['sameSeat'] is True
                results.append(dict(scenario=backend+'-reconnect-fault',passed=True,sameSeat=True))
                print(f'PASS {backend} reconnect-fault sameSeat=true',flush=True)
            except Exception as error:
                results.append(dict(scenario=backend+'-reconnect-fault',passed=False,error=str(error)))
                print(f'GAP {backend} reconnect-fault: {error}',flush=True)
    (args.out/'receipt.json').write_text(json.dumps(results,indent=2)+'\n')
    print(f'EXTERNAL_PROCESS_RESULT {sum(r["passed"] for r in results)}/{len(results)}',flush=True)
    return int(any(not r['passed'] for r in results))


if __name__=='__main__':raise SystemExit(main())
