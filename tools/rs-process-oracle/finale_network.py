#!/usr/bin/env python3
"""Unchanged TCP/WS/ADU2 clients receive a live kill victory and successor join."""
import argparse
import fcntl
import gzip
import json
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run,runtime_fixture,endpoint,free_port
from normal_game import normalized
from check import difference

WORK=ROOT/'.scratch/rs-h69l/finale-network'

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');args=p.parse_args()
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    observed={}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for backend in ('csharp','rust'):
            work=WORK/backend;fixture=runtime_fixture(work,fixture=FIXTURES/'finale-network.json',transport='ws')
            value=json.loads(fixture.read_text());value['server']['transport'].update(protocol='udp',udpPort=free_port(True));fixture.write_text(json.dumps(value)+'\n');(work/'server.json').write_text(json.dumps(value['server'])+'\n')
            with endpoint(backend,fixture,work) as server:
                result=work/'clients.json'
                output=run(['dotnet',CS,'normal-client',server.uri('tcp'),server.uri('ws'),server.uri('udp'),result,'20'],timeout=35)
                observed[backend]=normalized(json.loads(result.read_text()),10)
                print(backend+': '+output.decode().strip()+' live combat victory',flush=True)
            assert '[live-finale-fixture] combat ships admitted; victory belongs to the simulation' in server.lines
            if backend=='rust':assert '[normal-fixture] rotations=1 updateChecks=1 stage=NotStarted' in server.lines
            assert server.process.returncode==0
    diff=difference(observed['csharp'],observed['rust'],'finale.network');assert not diff,diff
    data=(json.dumps(observed['csharp'],sort_keys=True,separators=(',',':'))+'\n').encode();golden=HERE/'goldens/live-finale-network.json.gz'
    if args.write:golden.write_bytes(gzip.compress(data,mtime=0))
    else:assert gzip.decompress(golden.read_bytes())==data,'committed live-finale network reference differs'
    print('PROCESS_LIVE_FINALE_NETWORK_PASS TCP+WS+ADU2 live combat -> GAME_OVER -> complete retained successor joins; one H67 check',flush=True)

if __name__=='__main__':main()
