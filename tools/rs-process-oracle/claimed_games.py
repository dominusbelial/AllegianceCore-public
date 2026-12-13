#!/usr/bin/env python3
"""Ordinary lobby claim -> resolved world -> exact real-cookie admission."""
import argparse
import base64
import fcntl
import gzip
import json
import os
import subprocess
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run,endpoint,environment
from configured import operator as configured_operator
from check import difference,normalize,mutant
from provisioning import Lobby
from services import wait
WORK=ROOT/'.scratch/rs-h69k/claimed'

def operator(work,overrides,ws=True):
    overrides=dict(overrides);overrides.pop('games',None)
    path=configured_operator(work,overrides,ws)
    value=json.loads(path.read_text());value['games']=[]
    if ws:value['webSocket']['publicUrl']='wss://server.invalid/game'
    path.write_text(json.dumps(value)+'\n')
    return path



def observe(backend,claim,work,binary=None):
    work.mkdir(parents=True,exist_ok=True)
    (work/'fixture.json').unlink(missing_ok=True)
    lobby=Lobby(claim,fail_ready=False)
    try:
        config=operator(work,dict(artPath='tests/Allegiance.Server.Rust.Tests/fixtures/process/claimed-art',games=[],maxGames=1,lobby=dict(url=lobby.url,displayName='RS-H69K',publicAddress='server.invalid')))
        # The protected inventory still refuses ordinary Lobby activation.
        # Only the pre-existing H69C worker uses an explicit fixture envelope;
        # the claimed mission itself has no world/packet script and goes
        # through the same resolved H69J assembly as the cold snapshots.
        value=json.loads(config.read_text())
        fixture=work/'fixture.json';fixture.write_text(json.dumps(dict(server=value,
            world=str(FIXTURES/'claimed-empty-world.json'),config=dict(maps=[dict(file='map',friendly='Synthetic',teams=2)]),periodicOutput=True))+'\n')
        with endpoint(backend,fixture,work,binary=binary) as server:
            wait(lambda:lobby.ready>=1,seconds=15)
            ready=[r for r in lobby.records if r['path'].endswith('/ready')]
            cookie=ready[0]['body']['cookie']
            assert cookie is not None,'valid claim was refused'
            joined={}
            # Admission is compared once per transport, sequentially. The
            # ordinary smoke independently keeps both clients flying together.
            tcp_target=work/'tcp.json'
            run(['dotnet',CS,'client',server.uri('tcp'),tcp_target,'--configured','--join-only','--cookie',str(cookie),'--password','h69k-public','--name','Claimed TCP'],timeout=20)
            joined['tcp']=normalize(json.loads(tcp_target.read_text()))
            target=work/'ws.json';target.unlink(missing_ok=True)
            argv=['dotnet',CS,'client',server.uri('ws'),target,'--configured','--join-only','--cookie',str(cookie),'--password','h69k-public','--name','Claimed WS','--hold-seconds','12']
            with (work/'ws-client.log').open('wb') as log:
                ws=subprocess.Popen(list(map(str,argv)),cwd=ROOT,env=environment(),stdout=log,stderr=subprocess.STDOUT)
                try:
                    wait(lambda:target.exists() or ws.poll() is not None,seconds=15)
                    assert target.exists(),'WS real-cookie admission failed'
                    joined['ws']=normalize(json.loads(target.read_text()))
                    def advertised():
                        return next((r['body']['missions'][0] for r in lobby.records if r['path']=='/api/servers/register'
                            and r['body'].get('missions') and r['body']['missions'][0]['cookie']==cookie),None)
                    wait(advertised,seconds=15)
                    listing=advertised();assert listing['name']==claim['gameName']
                    assert ws.wait(timeout=15)==0
                    wait(lambda:any(line.startswith('[periodic] no one showed up for player-created mission') for line in server.lines),seconds=3)
                finally:
                    if ws.poll() is None:ws.terminate();ws.wait(timeout=5)
            # A second request after native no-show retirement must receive
            # the next actual process cookie, not a fresh hard-coded 1.
            second=claim|dict(id=claim['id']+'-second',gameName=claim['gameName']+' second')
            lobby.claim=second;lobby.claimed=False
            def second_ready():
                return next((r['body']['cookie'] for r in lobby.records if r['path']==f"/api/games/{second['id']}/ready"),None)
            wait(second_ready,seconds=15);second_cookie=second_ready()
            assert second_cookie==cookie+1,'claimed cookie allocator reset after retirement'
            second_target=work/'second.json'
            run(['dotnet',CS,'client',server.uri('tcp'),second_target,'--configured','--join-only','--cookie',str(second_cookie),'--password','h69k-public','--name','Claimed Second','--hold-seconds','12'],timeout=30)
            joined['second']=normalize(json.loads(second_target.read_text()))
            wait(lambda:any(line.startswith('[periodic] no one showed up for player-created mission') and f'(cookie {second_cookie})' in line for line in server.lines),seconds=3)
        assert server.process.returncode==0
        assert f'[claimed] missions=0 nextCookie={second_cookie}' in server.lines,'no-show left a world or reset the cookie allocator' 
        initial=next(r['body'].copy() for r in lobby.records if r['path']=='/api/servers/register')
        initial['port']='<bound-port>'
        records=[r for r in lobby.records if r['path'].endswith('/claim') or r['path'].endswith('/ready')]
        assert len(records)==4 and records[1]['body']['cookie']==cookie and records[3]['body']['cookie']==second_cookie
        # The advertised ready cookie must select this exact mission, not NA.
        return dict(cookie=cookie,secondCookie=second_cookie,requests=records,joined=joined,listing=listing,initialRegister=initial,reaped=True)
    finally:lobby.close()


def check(write=False):
    os.environ.pop('ALLEGIANCE_ARTWORK_PATH',None)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server','--example','process_configured'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    claim=json.loads((FIXTURES/'claimed-request.json').read_text())
    result={};snapshots=0
    alphabet='ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/'
    wire=claim['paramsWire'];assert len(base64.b64decode(wire))==256 and wire.endswith('==')
    noncanonical=wire[:-3]+alphabet[alphabet.index(wire[-3])|1]+wire[-2:]
    whitespace=' \t'+wire[:100]+'\r\n'+wire[100:]+' '

    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for name,overrides in [('valid',{}),('friendly-map',dict(map='Synthetic')),('renamed',dict(gameName='Claimed renamed')),('whitespace-wire',dict(paramsWire=whitespace)),('noncanonical-base64',dict(paramsWire=noncanonical))]:
            request=claim|overrides
            work=WORK/name;config=operator(work,dict(artPath='tests/Allegiance.Server.Rust.Tests/fixtures/process/claimed-art',games=[]),ws=False)
            path=work/'claim.json';path.write_text(json.dumps(request)+'\n')
            rust=json.loads(run([CRATE/'target/debug/examples/process_configured',config,path],timeout=30))
            csharp=json.loads(run(['dotnet',CS,'claimed-probe',config,path],timeout=30))
            (work/'rust.json').write_text(json.dumps(rust)+'\n');(work/'csharp.json').write_text(json.dumps(csharp)+'\n')
            diff=difference(csharp,rust,'claimed.boot');assert not diff,f'{name}: {diff}'
            result[name]=dict(boot=csharp);snapshots+=1
            print(f'claimed {name}: complete cold snapshot exact cookie={csharp["cookie"]}',flush=True)
        pair={backend:observe(backend,claim,WORK/('network-'+backend)) for backend in ('csharp','rust')}
        diff=difference(pair['csharp'],pair['rust'],'claimed.process');assert not diff,diff
        result['network']=pair['csharp']
    golden=HERE/'goldens/claimed-games.json.gz';data=(json.dumps(result,sort_keys=True,separators=(',',':'))+'\n').encode()
    if write:golden.write_bytes(gzip.compress(data,mtime=0))
    else:assert gzip.decompress(golden.read_bytes())==data,'persistent claimed reference differs'
    for name,old,new,file in [
        ('claimed-ready-cookie','directory.complete(claim.id, Some(cookie));','directory.complete(claim.id, Some(cookie.wrapping_add(1)));','server/process.rs'),
        ('claimed-listing','listing = value;','drop(value);','server/services.rs'),
        ('claimed-no-shows','now - created_at > 10.0','false','server/claimed.rs'),
    ]:
        binary=mutant(name,old,new,file_name=file)
        with open('/tmp/allegiance-test-tiers.lock','a') as lock:
            fcntl.flock(lock,fcntl.LOCK_EX)
            caught=False
            try:
                actual=observe('rust',claim,WORK/name,binary)
                caught=bool(difference(result['network'],actual,'claimed.control'))
            except (RuntimeError,TimeoutError,AssertionError):caught=True
            assert caught,name+' control survived'
        print('NEGATIVE_CONTROL '+name+' caught real-cookie admission/publication',flush=True)
    print(f'PROCESS_CLAIMED_PASS snapshots={snapshots} transports=TCP+WS real-cookies=1,2 controls=3',flush=True)



def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');args=p.parse_args();check(args.write)
if __name__=='__main__':main()
