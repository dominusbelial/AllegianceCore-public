"""H55 cross-cluster/priority inputs; all expectations come from C#."""
import copy
import json
import struct
from harness import FIXTURES


def write():
    base=json.loads((FIXTURES/'live-auto-wingman.json').read_text())
    base.update(observeTravel=True,wingmanAttacks=[dict(ship=900,target=902)])
    base['ships'][0].update(position=[8000,0,250],velocity=[0,0,-10])
    base['ships'][1].update(sector=1,position=[12000,0,-200])
    base['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(400)]
    for suffix,delta in [('chase',0),('far',1000),('priority-accept',0),('priority-interrupt',0)]:
        value=copy.deepcopy(base)
        value['ships'][1]['position'][0]+=delta
        if suffix.startswith('priority'):
            value['ships'][0].update(position=[3000,1000,0],velocity=[0,0,0])
            value['ships'].append(dict(id=903,hull=0,side=1,sector=0,position=[3000,1000,-200],velocity=[0,0,0],parts=[]))
            if suffix.endswith('interrupt'): value['ships'][-1]['position']=[3500,900,-100]
            value['wingmanAttacks'][0]['behaviour']=0xa2 if suffix.endswith('accept') else 0x62
            value['ticks']=value['ticks'][:240]
        (FIXTURES/('live-travel-'+suffix+'.json')).write_text(json.dumps(value,separators=(',',':'))+'\n')


if __name__=='__main__': write()
