"""Public production/core/allocator inputs for the independent host probe."""
import copy
import json
import struct
from harness import FIXTURES
from economy_corpus import records,packet

def write():
    def save(name,row): (FIXTURES/(name+'.json')).write_text(json.dumps(row,separators=(',',':'))+'\n')
    rows=list(records(FIXTURES/'live/wallet.igc'))
    for kind,row in rows:
        if kind==29:
            struct.pack_into('<14h',row,466,101,*([-1]*13))
    for identity,pilot in [(20,2),(21,6),(22,0),(23,5)]:
        drone=bytearray(384);struct.pack_into('<iI',drone,0,10,1)
        drone[35:39]=b'NPC\0'
        struct.pack_into('<3f',drone,364,1,1,.5);drone[376]=pilot
        struct.pack_into('<hhh',drone,378,0,identity,-1)
        rows.append((33,drone))
    station=copy.deepcopy(next(r for k,r in rows if k==31))
    struct.pack_into('<iI',station,0,10,1);struct.pack_into('<h',station,446,1);struct.pack_into('<h',station,448,-1);struct.pack_into('<h',station,458,21)
    rows.append((31,station))
    def core(name,rows):
        body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in rows)
        (FIXTURES/('live/'+name+'.igc')).write_bytes(struct.pack('<ii',1,len(body))+body)
    core('production',rows)
    base=json.loads((FIXTURES/'live-peer-cash.json').read_text())
    base.pop('treasures',None)
    base.update(core='live/production.igc',observeProduction=True,serverCounter=899,externalShipIds=[899,903],
        productionFunding=[dict(side=0,kind=4,item=20,money=10)],
        ticks=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(45)])
    save('live-production-wingman',base)
    builder=copy.deepcopy(base);builder['productionFunding']=[dict(side=0,kind=5,item=1,money=10)]
    save('live-production-builder',builder)
    layered=copy.deepcopy(base);layered['productionFunding']=[dict(side=0,kind=4,item=23,money=10)]
    save('live-production-layer',layered)
    inactive=copy.deepcopy(base);inactive['inactiveSides']=[0]
    save('live-production-inactive',inactive)
    wave_rows=copy.deepcopy(rows)
    template=next(r for k,r in rows if k==33 and struct.unpack_from('<h',r,380)[0]==20)
    for identity in range(24,54):
        drone=copy.deepcopy(template);struct.pack_into('<h',drone,380,identity);wave_rows.append((33,drone))
    core('production-wave',wave_rows)
    wave=copy.deepcopy(base);wave['core']='live/production-wave.igc'
    # 33 distinct repeatable buckets finish together, then finish a second
    # wave: neither the 32-record scratch bound nor history can drop a spawn.
    funding=[dict(side=0,kind=4,item=identity,money=10) for identity in [20,*range(24,54)]]
    # Include two more wingmen to exceed the tape's 32-record scratch capacity.
    for identity in [54,55]:
        drone=copy.deepcopy(template);struct.pack_into('<h',drone,380,identity);wave_rows.append((33,drone))
        funding.append(dict(side=0,kind=4,item=identity,money=10))
    core('production-wave',wave_rows)
    wave['productionFunding']=funding
    wave['ticks'][21]['productionFunding']=funding
    save('live-production-wave',wave)
    wrap=copy.deepcopy(base);wrap.update(serverCounter=65535,externalShipIds=[-1,0])
    save('live-production-wrap',wrap)
    effects_rows=copy.deepcopy(rows)
    for kind,row in effects_rows:
        if kind==31 and struct.unpack_from('<h',row,446)[0]==0:
            row[312]=2;struct.pack_into('<h',row,448,2)
        if kind==33 and struct.unpack_from('<h',row,380)[0]==22:
            row[262]=2;struct.pack_into('<I',row,4,5)
    upgraded=copy.deepcopy(next(r for k,r in effects_rows if k==31 and struct.unpack_from('<h',r,446)[0]==0))
    upgraded[262]=1;upgraded[312]=0;upgraded[396]=0
    struct.pack_into('<hh',upgraded,446,2,-1)
    effects_rows.append((31,upgraded))
    core('production-effects',effects_rows)
    effects=copy.deepcopy(base);effects['core']='live/production-effects.igc'
    effects['productionFunding']=[dict(side=0,kind=3,item=10,money=20),dict(side=0,kind=4,item=22,money=10)]
    save('live-production-effects-loss',effects)
    audience=copy.deepcopy(base)
    audience['ships']=[];audience['attach']=[]
    for i in range(25):
        audience['ships'].append(dict(id=900+i,hull=0,side=0 if i<24 else 1,sector=0,position=[1000+i*100,1000,0],velocity=[0,0,0],parts=[]))
        audience['attach'].append(dict(peer=41+i,ship=900+i))
    save('live-production-audience',audience)
    # More than the fixed H49 tape's 16 station rows: the host walks every
    # actual station when the native completion callback upgrades its type.
    raw=(FIXTURES/'live/map.igc').read_bytes();offset=4;map_rows=[]
    while offset<len(raw):
        kind,size=struct.unpack_from('<hi',raw,offset);offset+=6
        map_rows.append((kind,bytearray(raw[offset:offset+size])));offset+=size
    template=next(r for k,r in map_rows if k==1 and struct.unpack_from('<h',r,52)[0]==0)
    for identity in range(110,129):
        station=copy.deepcopy(template);struct.pack_into('<h',station,56,identity);struct.pack_into('<f',station,0,20000+(identity-110)*500)
        map_rows.append((1,station))
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in map_rows)
    (FIXTURES/'live/production-stations.igc').write_bytes(struct.pack('<i',len(body))+body)
    stations=copy.deepcopy(effects);stations['map']='live/production-stations.igc'
    stations['productionFunding']=stations['productionFunding'][:1]
    save('live-production-stations',stations)
    lost_home=copy.deepcopy(base)
    lost_home['map']='live/production-stations.igc'
    lost_home['ticks'][0]['hostActions']=[dict(kind='killStation',ship=900,station=100)]
    save('live-production-lost-home',lost_home)
    upgrade_rows=copy.deepcopy(rows)
    hull=copy.deepcopy(next(r for k,r in upgrade_rows if k==29 and struct.unpack_from('<h',r,446)[0]==0))
    struct.pack_into('<h',hull,446,2);struct.pack_into('<h',hull,448,-1);hull[262]=1
    struct.pack_into('<14h',hull,466,101,102,*([-1]*12))
    for kind,row in upgrade_rows:
        if kind==29 and struct.unpack_from('<h',row,446)[0]==0:struct.pack_into('<h',row,448,2)
        if kind==30 and len(row)>24 and struct.unpack_from('<h',row,372)[0]==101:struct.pack_into('<h',row,374,109)
    part=copy.deepcopy(next(r for k,r in upgrade_rows if k==30 and len(r)>24 and struct.unpack_from('<h',r,372)[0]==101))
    struct.pack_into('<hh',part,372,109,-1);part[262]=1
    upgrade_rows.extend([(29,hull),(30,part)])
    core('production-upgrades',upgrade_rows)
    upgrade=copy.deepcopy(base);upgrade['core']='live/production-upgrades.igc'
    upgrade['attach']=upgrade['attach'][1:]
    upgrade['ships'][0].update(pilot=2,drone=20,station=100,parts=[101],ammo=50,fuel=20,energy=10)
    upgrade['productionFunding']=[dict(side=0,kind=3,item=10,money=20)]
    save('live-production-npc-upgrade',upgrade)
    part_rows=copy.deepcopy(upgrade_rows)
    for kind,row in part_rows:
        if kind==29 and struct.unpack_from('<h',row,446)[0]==0:struct.pack_into('<h',row,448,-1)
    core('production-parts',part_rows)
    parts=copy.deepcopy(upgrade);parts['core']='live/production-parts.igc'
    parts['ships'][0]['inventory']=[dict(part=101,amount=1,mount=-1)]
    save('live-production-npc-parts',parts)
    arrival=copy.deepcopy(base);arrival['core']='live/production-upgrades.igc'
    arrival['productionFunding']=upgrade['productionFunding']
    arrival['ticks'][22]['spawn']=[dict(id=950,hull=0,side=0,sector=0,position=[5010,0,0],velocity=[0,0,0],parts=[101],pilot=2,drone=20)]
    save('live-production-npc-dock',arrival)
    boot=copy.deepcopy(base);boot.update(initialMiners=1,serverCounter=8096,externalShipIds=[])
    save('live-production-boot',boot)
    build_rows=copy.deepcopy(upgrade_rows)
    for kind,row in build_rows:
        if kind==31 and struct.unpack_from('<h',row,446)[0]==0:row[396]=1
    core('production-build',build_rows)
    build=copy.deepcopy(upgrade);build['core']='live/production-build.igc';build['productionFunding']=[]
    build['ships'].append(dict(id=950,hull=0,side=0,sector=0,position=[2040,0,0],velocity=[0,0,0],parts=[]))
    build['actions']=[dict(kind='build',ship=950,rock=201,type=0)]
    build['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(620)]
    save('live-production-build-upgrade',build)
    for name,amount,bucket,money in [('donate',10,3,100),('donate-refund',20,3,100),('donate-funds',10,3,5),('donate-negative',-1,3,100),('donate-unknown',10,32767,100)]:
        investment=copy.deepcopy(base);investment['productionFunding']=[];investment['ships'][0]['wallet']=money
        investment['ticks'][0]['packets']=[dict(peer=41,hex=packet(struct.pack('<HHih2x',12,64,amount,bucket)))]
        save('live-production-peer-'+name,investment)

if __name__=='__main__':write()
