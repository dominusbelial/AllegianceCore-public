"""Host automation inputs; expected state comes only from production C#."""
import copy
import json
import struct
from harness import FIXTURES
import production_corpus

def write():
    production_corpus.write()
    base=json.loads((FIXTURES/'live-production-boot.json').read_text())
    base.update(automation=True,productionFunding=[])
    base['ships'][0]['station']=100
    base['ships'][2].update(sector=1,position=[-2000,1000,0])
    base['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(280)]
    for suffix,policy in [('cooldown',[]),('stay',[dict(ship=8096,stay=True)]),('goto',[dict(ship=8096,accepted=5)]),('build',[dict(ship=8096,accepted=9)]),('mine',[dict(ship=8096,accepted=8)])]:
        value=copy.deepcopy(base);value['npcPolicies']=policy
        # Forced launch is an admission-phase proof. Keep its travel leg short;
        # the cooldown cases independently cover launch at the 10s boundary.
        if suffix in ('goto','build'):value['ticks']=value['ticks'][:60]
        (FIXTURES/('live-auto-'+suffix+'.json')).write_text(json.dumps(value,separators=(',',':'))+'\n')
    # A genuine idle wingman chooses the nearest visible hostile ship and
    # supplies the weapon controls to the same live H41 update this tick.
    combat=copy.deepcopy(base)
    combat.update(initialMiners=0,automation=True,observeState=True,observeProduction=False)
    combat['ships']=[dict(id=900,hull=0,side=0,sector=0,pilot=2,position=[3000,1000,0],velocity=[0,0,0],parts=[101]),
                     dict(id=902,hull=0,side=1,sector=0,position=[3000,1000,-160],velocity=[0,0,0],parts=[]),
                     dict(id=901,hull=0,side=0,sector=0,position=[6000,1000,0],velocity=[0,0,0],parts=[])]
    combat['attach']=[dict(peer=41,ship=901),dict(peer=42,ship=902)]
    combat['ticks']=combat['ticks'][:60]
    (FIXTURES/'live-auto-wingman.json').write_text(json.dumps(combat,separators=(',',':'))+'\n')
    named=copy.deepcopy(combat);named['ships'][1]['name']='Réseau'
    (FIXTURES/'live-auto-wingman-name.json').write_text(json.dumps(named,separators=(',',':'))+'\n')
    nearest=copy.deepcopy(combat)
    nearest['ships'].append(dict(id=903,hull=0,side=1,sector=0,position=[3000,1000,-120],velocity=[0,0,0],parts=[]))
    (FIXTURES/'live-auto-wingman-nearest.json').write_text(json.dumps(nearest,separators=(',',':'))+'\n')
    retired=copy.deepcopy(combat)
    retired['ticks'][5].update(detach=[42],retire=[902])
    (FIXTURES/'live-auto-wingman-retired.json').write_text(json.dumps(retired,separators=(',',':'))+'\n')
    from economy_corpus import packet
    for name,command in [('stay',-3),('launch',5),('enemy',5)]:
        ordered=copy.deepcopy(base)
        target=8097 if name=='enemy' else 8096
        ordered['ticks']=ordered['ticks'][:60]
        ordered['ticks'][0]['packets']=[dict(peer=41,hex=packet(struct.pack('<HHhhhbb',12,93,target,-1,-1,command,1)))]
        (FIXTURES/('live-auto-order-'+name+'.json')).write_text(json.dumps(ordered,separators=(',',':'))+'\n')

if __name__=='__main__':write()
