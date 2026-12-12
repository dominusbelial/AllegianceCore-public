#!/usr/bin/env python3
"""Ordinary resolved-config cold snapshots and real TCP/WS admission, with controls."""
import argparse
import fcntl
import gzip
import json
import os
from pathlib import Path
from contextlib import nullcontext
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run,endpoint,free_port
from check import difference,normalize,mutant

WORK=ROOT/'.scratch/rs-h69j/configured'


def merge(value,overrides):
    for key,item in overrides.items():
        if isinstance(item,dict):merge(value.setdefault(key,{}),item)
        elif key=='games':merge(value[key][0],item[0])
        else:value[key]=item
    return value


def operator(work,overrides=None,ws=True):
    value=json.loads((FIXTURES/'configured-game.json').read_text())
    merge(value,overrides or {})
    value['artPath']=str((ROOT/value['artPath']).resolve())
    if ws:value['webSocket']=dict(enabled=True,bindAddress='127.0.0.1',port=free_port(),path='/game',allowedOrigins=['http://localhost'],allowLoopbackDevelopment=True)
    work.mkdir(parents=True,exist_ok=True)
    path=work/'server.json';path.write_text(json.dumps(value)+'\n')
    # Deliberately no fixture.json, world path or fixture-only mode switch.
    assert not (work/'fixture.json').exists()
    return path


def transcript(binary,backend,config,work,transport,*,lease_held=False):
    work.mkdir(parents=True,exist_ok=True)
    with nullcontext() if lease_held else open('/tmp/allegiance-test-tiers.lock','a') as lock:
        if not lease_held:fcntl.flock(lock,fcntl.LOCK_EX)
        with endpoint(backend,config,work,binary=binary,configured=True) as server:
            target=work/'client.json'
            run(['dotnet',CS,'client',server.uri(transport),target,'--configured','--join-only'],timeout=30)
            observed=json.loads(target.read_text())
    assert server.process.returncode==0,'ordinary process did not drain'
    value=normalize(observed)
    # GameState is the complete ordinary NotStarted join terminal, not an
    # ENTER_GAME forced by the older Started fixture harness.
    messages=[]
    for raw in observed['connections'][0]:
        data=bytes.fromhex(raw);at=0
        while at<len(data)-4:
            length=int.from_bytes(data[at:at+2],'little');fmid=int.from_bytes(data[at+2:at+4],'little')
            messages.append((fmid,data[at:at+length]));at+=length
    assert messages[-1][0]==155 and all(fmid!=128 for fmid,_ in messages),'ordinary terminal'
    stages=[int.from_bytes(data[4:8],'little') for fmid,data in messages if fmid==37]
    assert stages==[0],f'ordinary stage changed: {stages}'
    return value


def controls(expected,config):
    binary=mutant('configured-mission-core','core_version: input.core.version,','core_version: input.core.version.wrapping_add(1),',file_name='server/configured.rs')
    actual=transcript(binary,'rust',config,WORK/'control-core','tcp')
    diff=difference(expected,actual,'configured.admission')
    assert diff,'wrong configured core mutant survived'
    print('NEGATIVE_CONTROL configured-mission-core caught '+diff,flush=True)
    binary=mutant('configured-world-empty','let mut join = super::configured::join(&config, &cold)?;','let mut join = engine::Config::default();',file_name='server/bootstrap.rs')
    caught=False
    try:transcript(binary,'rust',config,WORK/'control-world','tcp')
    except (RuntimeError,TimeoutError,AssertionError):caught=True
    assert caught,'missing ordinary admission projection survived'
    print('NEGATIVE_CONTROL configured-world-empty caught ordinary admission/readiness',flush=True)


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--write',action='store_true');args=parser.parse_args()
    # Public proof uses its authored artwork, not a caller's corpus override.
    os.environ.pop('ALLEGIANCE_ARTWORK_PATH',None)
    WORK.mkdir(parents=True,exist_ok=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server','--example','process_configured'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    cases=json.loads((FIXTURES/'configured-cases.json').read_text());result={};packets=0
    # Lease the .NET case phase as one batch; builds and controls stay outside.
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for case in cases:
            name=case['name'];work=WORK/name;config=operator(work,case['overrides'])
            rust=json.loads(run([CRATE/'target/debug/examples/process_configured',config],timeout=30))
            csharp=json.loads(run(['dotnet',CS,'probe-configured',config],timeout=30))
            for label,value in [('rust',rust),('csharp',csharp)]:
                (work/(label+'-boot.json')).write_text(json.dumps(value)+'\n')
            diff=difference(csharp,rust,'configured.boot')
            assert not diff,f'scenario={name} first_divergence={diff}'
            joined={}
            for transport in ['tcp','ws']:
                observed={backend:transcript(None,backend,config,work/(transport+'-'+backend),transport,lease_held=True) for backend in ['csharp','rust']}
                diff=difference(observed['csharp'],observed['rust'],'configured.admission')
                assert not diff,f'scenario={name}/{transport} first_divergence={diff}'
                joined[transport]=observed['csharp'];packets+=len(joined[transport]['connections'][0])
            result[name]=dict(boot=csharp,joined=joined)
            print(f'{name}: cold snapshot and TCP/WS NotStarted admission exact',flush=True)
    data=(json.dumps(result,sort_keys=True,separators=(',',':'))+'\n').encode()
    golden=HERE/'goldens/configured.json.gz'
    if args.write:golden.write_bytes(gzip.compress(data,mtime=0))
    else:assert gzip.decompress(golden.read_bytes())==data,'persistent configured reference differs'
    controls(result['defaults']['joined']['tcp'],WORK/'defaults/server.json')
    print(f'PROCESS_CONFIGURED_PASS scenarios={len(cases)} transports=TCP+WS packets={packets} boot=decoded-inputs stage=NotStarted controls=2',flush=True)


if __name__=='__main__':main()
