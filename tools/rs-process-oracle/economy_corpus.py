"""Public H69H inputs only; no expected state is produced here."""
import copy
import json
import struct
from harness import FIXTURES
from check import crc

def packet(*messages):
    body=b''.join(messages)
    return (body+struct.pack('<I',crc(body))).hex()

def buy(hull,parts=(),launch=False):
    blob=struct.pack('<h',hull)+b''.join(struct.pack('<hhBB',p,a,m,0) for p,a,m in parts)
    return struct.pack('<HHHHB',9+len(blob),4,9,len(blob),int(launch))+blob

def acknowledgement(mount):
    return struct.pack('<HHBB',6,163,mount,0)

def records(path):
    blob=path.read_bytes();offset=8
    while offset<len(blob):
        kind,size=struct.unpack_from('<hi',blob,offset);offset+=6
        yield kind,bytearray(blob[offset:offset+size]);offset+=size

def write():
    def save(name,value):
        (FIXTURES/(name+'.json')).write_text(json.dumps(value,separators=(',',':'))+'\n')
    for source,name in [('wallet','economy'),('launchers','economy-launchers')]:
        rows=list(records(FIXTURES/('live/'+source+'.igc')))
        for kind,row in rows:
            if kind==29:struct.pack_into('<h',row,494,struct.unpack_from('<h',row,494)[0]|2)
        body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in rows)
        (FIXTURES/('live/'+name+'.igc')).write_bytes(struct.pack('<ii',1,len(body))+body)
    base=dict(core='live/economy.igc',map='live/map.igc',seed=123,now=0,session=True,peerEconomy=True,
        ships=[dict(id=900,hull=0,side=0,sector=0,position=[1000,1000,0],velocity=[0,0,0],parts=[]),
               dict(id=901,hull=0,side=0,sector=0,position=[2000,1000,0],velocity=[0,0,0],parts=[]),
               dict(id=902,hull=0,side=1,sector=0,position=[3000,1000,0],velocity=[0,0,0],parts=[])],
        attach=[dict(peer=41,ship=900),dict(peer=42,ship=901),dict(peer=43,ship=902)],
        ticks=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(8)])
    cash=copy.deepcopy(base)
    cash['treasures']=[dict(sector=0,position=[1000,1000,0],velocity=[0,0,0],lifespan=10,payload=100,amount=100,code=4)]
    save('live-peer-cash',cash)
    parked=copy.deepcopy(cash)
    parked['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(45)]
    parked['ticks'][1]['peerConnected']=[[41,False]]
    parked['ticks'][3]['placeTreasures']=[dict(position=[1000,1000,0],lifespan=10,payload=50,amount=50,code=4)]
    parked['ticks'][25]['peerConnected']=[[41,True]]
    save('live-peer-cash-parked',parked)
    donated=copy.deepcopy(cash);donated['autoDonate']=[[900,901]]
    save('live-peer-cash-donate',donated)
    reused=copy.deepcopy(donated)
    reused['ticks'][1].update(detach=[42],retire=[901],spawn=[dict(id=901,hull=0,side=0,sector=0,position=[2000,1000,0],velocity=[0,0,0],parts=[])],placeTreasures=[dict(position=[1000,1000,0],lifespan=10,payload=100,amount=100,code=4)])
    reused['ticks'].extend(dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(8,45))
    save('live-peer-cash-retired-target',reused)
    clamp=copy.deepcopy(cash);clamp['ships'][0]['wallet']=2147483640
    save('live-peer-cash-clamp',clamp)
    npc=copy.deepcopy(cash);npc['attach']=npc['attach'][1:];npc['ships'][0]['pilot']=2
    npc['ticks'][0]['hitTreasures']=[dict(ship=900,index=0)]
    save('live-peer-cash-npc',npc)
    part=copy.deepcopy(base)
    part['treasures']=[dict(sector=0,position=[1000,1000,0],velocity=[0,0,0],lifespan=10,payload=101,amount=1,code=1)]
    part['ticks'][1]['packets']=[dict(peer=41,hex=packet(acknowledgement(255)))]
    save('live-peer-part-accept',part)
    parked_part=copy.deepcopy(part)
    parked_part['ticks'][1]['peerConnected']=[[42,False]]
    save('live-peer-part-parked-audience',parked_part)
    declined=copy.deepcopy(part);declined['ticks'][1]['packets'][0]['hex']=packet(acknowledgement(250))
    save('live-peer-part-decline',declined)
    invalid=copy.deepcopy(part);invalid['ticks'][1]['packets'][0]['hex']=packet(acknowledgement(8))
    save('live-peer-part-invalid',invalid)
    pending=copy.deepcopy(part);pending['treasures'].append(dict(sector=0,position=[1000,1000,0],velocity=[0,0,0],lifespan=10,payload=102,amount=1,code=1))
    save('live-peer-part-pending',pending)
    launch=copy.deepcopy(base)
    launch['core']='live/purchase.igc'
    launch['ships'][0].update(station=100,wallet=10000,parts=[101],position=[5000,0,0])
    launch['ships'][1]['position']=[2000,1000,0]
    launch['ticks'][0]['packets']=[dict(peer=41,hex=packet(buy(504,[(101,1,0),(102,1,0)],False)))]
    source=list(records(FIXTURES/'live/wallet.igc'))
    wide_hull=copy.deepcopy(next(r for k,r in source if k==29 and struct.unpack_from('<h',r,446)[0]==0))
    struct.pack_into('<h',wide_hull,446,3)
    wide_hull[450]=wide_hull[451]=8
    wide_hull=wide_hull[:540]+wide_hull[540:570]*8
    source.append((29,wide_hull))
    for kind,row in source:
        if kind==29:
            identity=struct.unpack_from('<h',row,446)[0]
            if identity==504:struct.pack_into('<i',row,0,2000)
        if kind==30 and struct.unpack_from('<h',row,372)[0]==101:struct.pack_into('<i',row,0,1000)
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in source)
    (FIXTURES/'live/purchase.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    effect_rows=copy.deepcopy(source)
    for kind,row in effect_rows:
        if kind==31:row[312]=2;row[396]=0
        if kind==30 and len(row)>24 and struct.unpack_from('<h',row,372)[0]==101:row[262]=2
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in effect_rows)
    (FIXTURES/'live/purchase-effects.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    effects=copy.deepcopy(launch);effects['core']='live/purchase-effects.igc';effects['ships'][0]['parts']=[]
    effects['ticks'][0]['packets'][0]['hex']=packet(buy(0,[(101,1,0)],False))
    save('live-purchase-building-tech',effects)
    save('live-purchase-hull',launch)
    refused=copy.deepcopy(launch);refused['ships'][0]['wallet']=0
    save('live-purchase-funds',refused)
    free=copy.deepcopy(launch);free['ships'][0].update(wallet=0,freeSpawn=True)
    free['ticks'][0]['packets'][0]['hex']=packet(buy(0,[(101,1,0)],False))
    save('live-purchase-free-kit',free)
    unknown=copy.deepcopy(launch);unknown['ticks'][0]['packets'][0]['hex']=packet(buy(32767,[],False))
    save('live-purchase-unknown',unknown)
    flying=copy.deepcopy(launch);del flying['ships'][0]['station']
    save('live-purchase-flying',flying)
    accepted=copy.deepcopy(launch);accepted['ticks'][0]['packets'][0]['hex']=packet(buy(0,[(101,1,0)],True))
    save('live-purchase-launch',accepted)
    repaired=copy.deepcopy(accepted);repaired['ships'][0].update(energy=0,ammo=0,fuel=0,shield=.2,fraction=.5)
    save('live-purchase-launch-repair',repaired)
    mixed=copy.deepcopy(accepted)
    def update(clock,cookie,controls,state):
        body=struct.pack('<IBI3f',clock,cookie,clock,5000,0,0)+bytes(8)+struct.pack('<H4b',state,*controls)+bytes(9)
        return struct.pack('<HH',48,24)+body
    mixed['ticks'][0]['packets'][0]['hex']=packet(buy(0,[(101,1,0)],True),update(0,2,(127,0,0,127),32768),buy(0,[],False),update(10,2,(0,0,0,-127),0))
    save('live-purchase-mixed',mixed)
    wide=copy.deepcopy(launch)
    wide['ships'][0].update(hull=3,parts=[[101,i] for i in range(8)]+[102,103,104],wallet=0,freeSpawn=True)
    wide_parts=[(101,1,i) for i in range(8)]+[(102,1,0),(103,1,0),(104,1,0)]
    wide['ticks'][0]['packets'][0]['hex']=packet(buy(3,wide_parts,False))
    save('live-purchase-wide',wide)
    successor=copy.deepcopy(source)
    new_hull=copy.deepcopy(next(r for k,r in successor if k==29 and struct.unpack_from('<h',r,446)[0]==504))
    struct.pack_into('<h',new_hull,446,2);struct.pack_into('<i',new_hull,0,3000)
    new_part=copy.deepcopy(next(r for k,r in successor if k==30 and len(r)>24 and struct.unpack_from('<h',r,372)[0]==101))
    struct.pack_into('<h',new_part,372,109);struct.pack_into('<i',new_part,0,1500)
    for kind,row in successor:
        if kind==29 and struct.unpack_from('<h',row,446)[0]==504:struct.pack_into('<h',row,448,2)
        if kind==30 and len(row)>24 and struct.unpack_from('<h',row,372)[0]==101:struct.pack_into('<h',row,374,109)
    successor.extend([(29,new_hull),(30,new_part)])
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in successor)
    (FIXTURES/'live/purchase-successor.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    upgraded=copy.deepcopy(launch);upgraded['core']='live/purchase-successor.igc'
    save('live-purchase-successor',upgraded)
    salvage=copy.deepcopy(successor)
    for kind,row in salvage:
        if kind==30 and len(row)>24 and struct.unpack_from('<h',row,372)[0]==101:row[262]=2
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in salvage)
    (FIXTURES/'live/purchase-salvage.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    owned=copy.deepcopy(launch);owned['core']='live/purchase-salvage.igc';owned['ships'][0].update(hull=3,wallet=0)
    owned['ticks'][0]['packets'][0]['hex']=packet(buy(3,[(101,1,0),(101,1,1)],False))
    save('live-purchase-salvage',owned)
    negative=copy.deepcopy(launch);negative['ticks'][0]['packets'][0]['hex']=packet(buy(0,[(101,-1,0)],False))
    save('live-purchase-negative',negative)
    occupied=copy.deepcopy(launch);occupied['ticks'][0]['packets'][0]['hex']=packet(buy(0,[(102,1,0),(102,1,0),(101,1,0)],False))
    save('live-purchase-occupied',occupied)
    launcher=copy.deepcopy(part);launcher['core']='live/economy-launchers.igc';launcher['treasures'][0].update(payload=290,amount=32767)
    launcher['ticks'][1]['packets'][0]['hex']=packet(acknowledgement(0))
    save('live-peer-launcher-accept',launcher)
    merge=copy.deepcopy(launcher);merge['ships'][0]['inventory']=[dict(part=290,amount=1,fraction=120)]
    save('live-peer-launcher-merge',merge)
    decline_launcher=copy.deepcopy(launcher);decline_launcher['ticks'][1]['packets'][0]['hex']=packet(acknowledgement(250))
    save('live-peer-launcher-decline',decline_launcher)
    power=copy.deepcopy(part);power['treasures'][0].update(code=2,payload=31,amount=1);power['ticks'][1]['packets']=[]
    power['ships'][0].update(parts=[102],ammo=0,fuel=0,energy=0,fraction=.5,shield=.2)
    save('live-peer-powerup',power)
    restock=copy.deepcopy(base);restock['core']='live/economy-launchers.igc';restock['observeLaunchers']=True
    restock['ships'][0].update(station=100,wallet=10000,parts=[],position=[5000,0,0])
    restock['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(170)]
    restock['ticks'][0]['packets']=[dict(peer=41,hex=packet(buy(0,[(290,1,0)],True)))]
    restock['ticks'][1]['hostActions']=[dict(kind='removePart',ship=900,et=2,mount=0)]
    save('live-purchase-desired-restock',restock)
    refill=copy.deepcopy(restock);refill['ticks'][1].pop('hostActions')
    save('live-purchase-launcher-refill',refill)
    paid_rows=list(records(FIXTURES/'live/economy-launchers.igc'))
    for kind,row in paid_rows:
        if kind==30 and len(row)==24 and struct.unpack_from('<h',row,2)[0]==290:struct.pack_into('<h',row,4,294)
        if kind==23 and struct.unpack_from('<h',row,446)[0]==94:struct.pack_into('<i',row,64,1000);row[326]=1
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in paid_rows)
    (FIXTURES/'live/purchase-restock.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    for money,suffix in [(0,'funds'),(10000,'paid')]:
        rebuy=copy.deepcopy(restock);rebuy['core']='live/purchase-restock.igc';rebuy['ships'][0]['wallet']=money
        rebuy['ticks'][1]['productionFunding']=[dict(side=0,kind=3,item=10,money=20)]
        save('live-purchase-desired-'+suffix,rebuy)
    board=copy.deepcopy(base);board['core']='live/purchase.igc'
    board['ships'][0].update(station=100,wallet=0,parts=[101],freeSpawn=True)
    board['ships'][0]['hull']=504
    board['ships'][1].update(station=100,hull=6,parts=[[107,1]],wallet=10000)
    board['ticks'][0]['hostActions']=[dict(kind='board',ship=900,carrier=901)]
    board['ticks'][1]['packets']=[dict(peer=42,hex=packet(buy(0,[(101,1,0)],False)))]
    save('live-purchase-passenger-hull',board)
    same=copy.deepcopy(board);same['ticks'][1]['packets'][0]['hex']=packet(buy(6,[],False))
    save('live-purchase-passenger-empty',same)
    kept=copy.deepcopy(board);kept['ticks'][1]['packets'][0]['hex']=packet(buy(6,[(107,1,1)],False))
    save('live-purchase-passenger-kept',kept)
    wide_rows=list(records(FIXTURES/'live/economy.igc'))
    for kind,row in wide_rows:
        if kind==31:struct.pack_into('<i',row,388,1000)
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in wide_rows)
    (FIXTURES/'live/economy-wide.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    many=copy.deepcopy(npc);many['core']='live/economy-wide.igc'
    many['ships']=many['ships'][:1];many['attach']=[]
    many['ships'][0]['pilot']=9
    many['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(45)]
    many['ticks'][0]['hitTreasures']=[dict(ship=900,index=0)]
    many['treasures'][0].update(payload=32767,amount=32767)
    for i in range(67):
        many['ships'].append(dict(id=901+i,hull=0,side=0 if i<65 else 1,sector=0,position=[2000+i*70,2000,0],velocity=[0,0,0],parts=[]))
        many['attach'].append(dict(peer=41+i,ship=901+i))
    save('live-peer-wide',many)
    fan=copy.deepcopy(many);fan['autoDonate']=[[901+i,901] for i in range(65)]
    fan['ships'][1]['wallet']=2147483640
    save('live-peer-wide-donate',fan)
    retired=copy.deepcopy(fan);retired['ticks'][1].update(detach=[41],retire=[901])
    save('live-peer-wide-retired',retired)
    transitions=copy.deepcopy(many)
    transitions['ticks'][2]['peerConnected']=[[41+i,False] for i in range(10)]
    transitions['ticks'][3]['placeTreasures']=[dict(position=[1000,1000,0],lifespan=10,payload=1000,amount=1000,code=4)]
    transitions['ticks'][3]['hitTreasures']=[dict(ship=900,index=0)]
    transitions['ticks'][25]['peerConnected']=[[41+i,True] for i in range(10)]
    save('live-peer-wide-transition',transitions)

if __name__=='__main__':write()
