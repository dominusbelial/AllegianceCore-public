"""RS-H69I H56 host command inputs; no expected state or packets."""
import copy
import json
import struct
from harness import FIXTURES
from economy_corpus import packet


def write():
    base=json.loads((FIXTURES/'live-session-controls.json').read_text())
    base.update(commands=True)
    base['ships'][0].update(station=100,position=[5000,0,0])
    base['ships'][1].update(side=0,position=[5010,0,0],parts=[])
    base['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[],packets=[]) for i in range(30)]
    for suffix,cluster,kind,wire in [('ship',0,0,901),('enemy-seen',0,0,901),('enemy-hidden',0,0,901),
        ('station',0,1,100),('station-hidden',1,1,101),('rock',0,5,200),('warp',0,7,300),
        ('treasure',0,8,7000),('unknown',0,1,999),('wrong-cluster',1,0,901),
        ('no-cluster',-1,0,901),('missing-cluster',77,1,100),('flying',0,1,100)]:
        value=copy.deepcopy(base)
        if suffix.startswith('enemy-'): value['ships'][1]['side']=1
        if suffix=='enemy-hidden': value['ships'][1]['position']=[0,0,0]
        if suffix=='rock': value['ships'][1]['position']=[1000,0,10]
        if suffix=='warp': value['ships'][1]['position']=[8000,0,10]
        if suffix=='flying':
            value['ships'][0].pop('station')
            value['ships'][0]['position']=[3000,1000,0]
        if suffix=='treasure':
            value['objectCounter']=7000
            value['treasures']=[dict(sector=0,position=[5000,100,0],velocity=[10,0,0],lifespan=20,payload=500,amount=1,code=4)]
        value['ticks'][0]['packets']=[dict(peer=41,hex=packet(struct.pack('<HHhhh',10,104,cluster,kind,wire)))]
        (FIXTURES/('live-command-view-'+suffix+'.json')).write_text(json.dumps(value,separators=(',',':'))+'\n')
    # Resolve every non-static object family accepted by the production view
    # handler. Creation is input setup through the existing H42 driver, never
    # a simulated reply or an admission of the still-gated fire commands.
    for suffix,kind,part,et in [('missile',2,290,None),('mine',3,291,3),('probe',4,292,3),('chaff',10,293,0)]:
        value=copy.deepcopy(base)
        value.update(core='live/launchers.igc',observeLaunchers=True,objectCounter=7000)
        value['ships'][1].update(position=[5010,1000,0],inventory=[dict(part=part,amount=2)])
        value['ticks'][0]['armament']=[dict(ship=901,op='missile',client=True,lock=1,now=.001)] if et is None else [dict(ship=901,op='dispenser',et=et,now=.001)]
        value['ticks'][1]['packets']=[dict(peer=41,hex=packet(struct.pack('<HHhhh',10,104,0,kind,7000)))]
        (FIXTURES/('live-command-view-'+suffix+'.json')).write_text(json.dumps(value,separators=(',',':'))+'\n')
