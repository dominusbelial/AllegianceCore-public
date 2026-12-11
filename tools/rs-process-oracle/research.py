#!/usr/bin/env python3
"""Selected H58 facts -> actual main join -> unchanged browser/HUD consumers.

This is a fixture composition proof, not live research-plan selection. No
compressed frame is supplied to either server. C# uses ResearchBriefingFor.
"""
import argparse
import fcntl
import json
import os
import struct
import sys

from harness import ROOT,HERE,FIXTURES,CRATE,CS,run,endpoint,runtime_fixture
from check import normalize,difference

sys.path.insert(0,str(ROOT/'tools/rs-clients'))
from launch import ensure_built
from process_smoke import observe
from smoke import normalized

WORK=ROOT/'.scratch/rs-h69c/research'


def packet_messages(connection):
    for raw in connection:
        packet=bytes.fromhex(raw);offset=0
        while offset<len(packet)-4:
            size,fmid=struct.unpack_from('<HH',packet,offset)
            yield fmid,packet[offset:offset+size]
            offset+=size


def artwork_fixture():
    """Generate private world/selected-view facts locally; never publish them."""
    work=WORK/'artwork';work.mkdir(parents=True,exist_ok=True)
    value=json.loads((FIXTURES/'research.json').read_text())
    value['coldBoot']=False
    value['server']=dict(artPath=os.environ.get('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork'),
        staticCore='PCore001.igc',port=0,bindAddress='127.0.0.1',updatesPerSecond=20,
        maxGames=1,discovery=dict(enabled=False),reconnect=dict(enabled=True,graceSeconds=5),
        games=[dict(name='RS-H69 research consumer',map='XXV_simple.igc',teams=2,maxPlayersPerTeam=1,
            initialMinersPerTeam=0,civIds=[1,3],sideNames=['Alpha','Bravo'])])
    fact=value['researchBriefings'][0]
    fact['plan'].update(core='PCore001',civId=1)
    source=work/'fixture.json'
    source.write_text(json.dumps(value)+'\n')
    (work/'server.json').write_text(json.dumps(value['server'])+'\n')
    world=json.loads(run(['dotnet',CS,'probe',work/'server.json'],timeout=60))
    assert not world['npcs'],'selected-plan consumer fixture requires zero initial NPCs'
    # The production C# view supplies current completed-bucket facts, not a
    # compressed expected frame. Rust independently calls H58 and its encoder.
    value['researchBriefings']=world.pop('researchBriefings')
    value['researchBriefings'][0]['plan']['coreVersion']=world['coreVersion']
    (work/'world.json').write_text(json.dumps(world)+'\n')
    value['world']=str((work/'world.json').resolve())
    value['config']['reservedShipIds']=[]
    value['config']['mission']['maxPlayersPerTeam']=1
    source.write_text(json.dumps(value)+'\n')
    return source


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    args=parser.parse_args()
    WORK.mkdir(parents=True,exist_ok=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    ensure_built(['p1051-browser-host','hud2-proof'])
    paired={};consumers=[]
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for transport in ('tcp','ws','udp'):
            work=WORK/transport
            fixture=runtime_fixture(work,fixture=FIXTURES/'research.json',transport=transport)
            observed={}
            for backend in ('rust','csharp'):
                with endpoint(backend,fixture,work) as server:
                    result=work/(backend+'.json')
                    run(['dotnet',CS,'client',server.uri(transport),result,'--join-only'],timeout=30)
                    observed[backend]=normalize(json.loads(result.read_text()))
            diff=difference(observed['csharp'],observed['rust'])
            assert diff is None,f'scenario=selected-research-{transport} step=join field={diff}'
            # The complete comparison above includes every UDP stream. These
            # adjacency checks concern the reliable join lane: ADU2 permits a
            # keyed periodic packet between two reliable briefing messages.
            connection=observed['rust']['connections'][0]
            if isinstance(connection,dict):connection=connection['ordered']
            messages=list(packet_messages(connection))
            ids=[fmid for fmid,_ in messages]
            assert ids.count(992)==ids.count(996)==1
            selected=ids.index(992)
            assert ids[selected-1] in (65,191) and ids[selected+1]==9,'research briefing join order'
            paired[transport]=observed['rust']
            print(f'{transport}: selected-plan facts -> H58 -> main; C# ordered bytes equal; 992 after buckets before briefing text',flush=True)
        artwork=artwork_fixture()
        for tool,style in [('p1051-browser-host',None),('hud2-proof','Classic'),('hud2-proof','Modern')]:
            label=tool+'-'+(style or 'transport');work=WORK/label
            fixture=runtime_fixture(work,fixture=artwork)
            observed={}
            for backend in ('rust','csharp'):
                with endpoint(backend,fixture,work) as server:
                    observed[backend]=observe(tool,server.uri(),work/(backend+'.json'),style)
                ids=[f['Fmid'] for f in observed[backend]['Frames']]
                assert ids.count(992)==ids.count(996)==1,(label,backend,'both dynamic briefings required')
            assert normalized(observed['rust'])==normalized(observed['csharp']),(label,'unchanged consumer differs')
            consumers.append(dict(consumer=label,briefings=[992,996],equal=True))
            print(f'{label}: unchanged consumer accepted 992+996; normalized C# bytes equal',flush=True)
    encoded=json.dumps(dict(transports=paired,consumers=consumers),indent=2)+'\n'
    golden=HERE/'goldens/research.json'
    if args.write:golden.write_text(encoded)
    else:assert golden.read_text()==encoded,'persistent research composition golden differs'
    print('PROCESS_RESEARCH_PASS transports=3 consumers=3 codecs=992+996 live-plan-selection=not-composed',flush=True)


if __name__=='__main__':main()
