"""Public session inputs for the production C#/Rust live graph, no outputs."""
import copy
import json
import struct
from pathlib import Path

def write(script, fixtures):
    from check import crc
    def packet(*messages):
        body=b''.join(messages)
        return (body+struct.pack('<I',crc(body))).hex()
    def update(clock=0,cookie=1,position=(0,0,0),controls=(0,0,0,-127),state=0):
        body=struct.pack('<IBI3f',clock,cookie,clock,*position)+bytes(8)+struct.pack('<H4b',state,*controls)+bytes(9)
        return struct.pack('<HH',48,24)+body
    def save(name,value):
        (fixtures/(name+'.json')).write_text(json.dumps(value,indent=2)+'\n')
    base=copy.deepcopy(script)
    base.update(session=True,attach=[dict(peer=41,ship=900),dict(peer=42,ship=901)])
    base['ships'][1]['position']=[1000,0,-80]
    base['ships']=base['ships'][:2]
    base['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[],packets=[
        dict(peer=41,hex=packet(update(controls=(12,-8,0,127),state=32768 if i<60 else 0))),
        dict(peer=42,hex=packet(update(controls=(-8,0,0,63))))]) for i in range(120)]
    save('live-session-controls',base)
    native=copy.deepcopy(base)
    native['ships'][0]['position']=[1000,0,0]
    native['ticks']=[]
    for i in range(80):
        clock=i*50
        message=update(clock=clock,cookie=9 if i in (5,9) else 1,position=(1000+min(i,10),0,0),controls=(0,0,0,-127))
        if i in (12,13): message=update(clock=200,cookie=1,position=(1000,0,0))
        if i==20: message=update(clock=1000,cookie=1,position=(4000,0,0))
        native['ticks'].append(dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[],packets=[dict(peer=41,hex=packet(message))]))
    save('live-session-native',native)
    reuse=copy.deepcopy(base)
    reuse['core']='live/mines.igc'
    reuse['ships'][0]['parts']=[]
    reuse['ships'][0]['position']=[500,0,-300]
    reuse['ships'][1]['parts']=[101]
    reuse['ships'][1]['position']=[0,0,0]
    reuse.update(objectCounter=899,treasures=[dict(sector=0,position=[500,0,0],velocity=[0,0,0],lifespan=.2,payload=500,amount=1,code=4)],mines=[dict(type=80,launcher=900,sector=0,position=[2000,0,0])])
    reuse['ticks']=[]
    for i in range(130):
        tick=dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[],packets=[dict(peer=42,hex=packet(update(state=32768 if i<5 or 10<=i<25 or 42<=i<48 else 0)))])
        if i==10:
            tick.update(retire=[900],objectCounter=899,spawn=[dict(id=900,hull=0,side=1,sector=0,position=[500,0,-300],velocity=[0,0,0],parts=[])])
        if i==22: tick.update(retire=[900],objectCounter=900)
        if i==70: tick.update(objectCounter=900,placeTreasures=[dict(position=[500,0,0],lifespan=.2)])
        if i==80: tick.update(objectCounter=900,placeMines=[dict(type=80)])
        # Old peer remains bound to the old incarnation-qualified entity until
        # explicit release; these stale controls must never steer its successor.
        if i>10: tick['packets'].append(dict(peer=41,hex=packet(update(controls=(127,0,0,127)))))
        reuse['ticks'].append(tick)
    save('live-session-reuse',reuse)
    def records(path):
        blob=path.read_bytes();offset=8
        while offset<len(blob):
            kind,size=struct.unpack_from('<hi',blob,offset);offset+=6
            yield kind,bytearray(blob[offset:offset+size]);offset+=size
    rows=list(records(fixtures/'live/lethal.igc'))
    for kind,row in records(fixtures/'live/rescue.igc'):
        if kind==29 and struct.unpack_from('<h',row,446)[0]==1:rows.append((kind,row))
    for kind,row in rows:
        if kind==27:struct.pack_into('<h',row,260,1)
    body=b''.join(struct.pack('<hi',kind,len(row))+row for kind,row in rows)
    (fixtures/'live/session-death.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    # Process-only free-energy weapons sustain two full minutes of observed
    # firing before the fixture pilots engage. All physics remains native.
    flight_rows=copy.deepcopy(rows)
    for kind,row in flight_rows:
        if kind==30 and struct.unpack_from('<h',row,372)[0] in (101,105):
            struct.pack_into('<f',row,404,0);struct.pack_into('<h',row,412,0)
    flight_body=b''.join(struct.pack('<hi',kind,len(row))+row for kind,row in flight_rows)
    (fixtures/'live/session-flight.igc').write_bytes(struct.pack('<ii',1,len(flight_body))+flight_body)
    process_map=bytearray((fixtures/'live/map.igc').read_bytes());offset=4
    while offset<len(process_map):
        kind,size=struct.unpack_from('<hi',process_map,offset);offset+=6
        if kind==1 and struct.unpack_from('<h',process_map,offset+56)[0]==101:
            struct.pack_into('<3f',process_map,offset,5000,0,-80)
            struct.pack_into('<h',process_map,offset+52,0)
        offset+=size
    (fixtures/'live/session-map.igc').write_bytes(process_map)


    death=copy.deepcopy(base)
    death.update(core='live/session-death.igc',hostDeath=True,observeKills=True,serverSeed=20261207)
    death['ships'][0].update(parts=[105],ammo=1000)
    death['ships'][1].update(parts=[],position=[0,0,-80],ammo=0,fuel=0)
    death['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[],packets=[dict(peer=41,hex=packet(update(state=32768 if i<20 else 0)))]) for i in range(100)]
    save('live-session-eject',death)
    retired=copy.deepcopy(death)
    retired['ticks']=retired['ticks'][:20]
    for i,tick in enumerate(retired['ticks']):
        tick['packets']=[dict(peer=41,hex=packet(update(state=32768 if i<4 else 0)))]
    retired['ticks'][4].update(retire=[900],spawn=[dict(id=900,hull=0,side=1,sector=0,position=[2000,2000,0],velocity=[0,0,0],parts=[])])
    save('live-session-retired-credit',retired)
    relay=copy.deepcopy(death);relay['relay']=True
    save('live-session-relay',relay)
    sideout=copy.deepcopy(death);sideout.update(lives=0,sideCount=3,observeKills=False)
    sideout['ships'].append(dict(id=902,hull=0,side=2,sector=0,position=[5000,5000,0],velocity=[0,0,0],parts=[]))
    sideout['attach'].append(dict(peer=43,ship=902))
    save('live-session-sideout',sideout)
    bounds=json.loads((fixtures/'live-lethal-bounds.json').read_text())
    bounds.update(session=True,attach=[dict(peer=41,ship=900)],hostDeath=True,observeKills=True,serverSeed=20261207)
    save('live-session-bounds',bounds)

    blast_rows=copy.deepcopy(rows)
    for kind,row in blast_rows:
        if kind==22:
            struct.pack_into('<f',row,52,0);struct.pack_into('<f',row,56,20000);struct.pack_into('<f',row,60,20)
    body=b''.join(struct.pack('<hi',kind,len(row))+row for kind,row in blast_rows)
    (fixtures/'live/session-blast.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    blast=copy.deepcopy(death);blast['core']='live/session-blast.igc'
    save('live-session-blast',blast)
    bonus=copy.deepcopy(blast)
    bonus['ships'].append(dict(id=902,hull=0,side=1,sector=0,position=[5,0,-80],velocity=[0,0,0],parts=[],ammo=0,fuel=0))
    bonus['attach'].append(dict(peer=43,ship=902))
    bonus['ticks']=bonus['ticks'][:50]
    save('live-session-bonus',bonus)
    crowded=json.loads((fixtures/'live-crowded.json').read_text())
    crowded.update(session=True,attach=[dict(peer=41,ship=900)],hostDeath=True,observeKills=True,serverSeed=20261207)
    crowded['ships'][0].update(fraction=.000001,parts=[])
    crowded['ticks']=crowded['ticks'][:20]
    save('live-session-crowding',crowded)
    # Named-frame geometry is public synthetic text. The H20 parser computes
    # the transform and scale; this driver supplies no expected muzzle values.
    art=fixtures/'live/weapon-art';art.mkdir(exist_ok=True)
    (art/'session.cvh').write_text('2 1 1 1 1\n0\ngun\n-1 0 2\n0 0 1\n')
    weapon_rows=list(records(fixtures/'live/core.igc'))
    for kind,row in weapon_rows:
        if kind==29:
            row[8:22]=b'session\0'+bytes(6)
            row[544:557]=b'gun\0'+bytes(9)
    def igc(rows):
        body=b''.join(struct.pack('<hi',kind,len(row))+row for kind,row in rows)
        return struct.pack('<ii',1,len(body))+body
    (fixtures/'live/session-weapons.igc').write_bytes(igc(weapon_rows))
    muzzle=copy.deepcopy(base);muzzle.update(core='live/session-weapons.igc',weaponArt='live/weapon-art')
    save('live-session-muzzle',muzzle)
    blast_rows=copy.deepcopy(weapon_rows)
    for kind,row in blast_rows:
        if kind==22:
            struct.pack_into('<f',row,52,0);struct.pack_into('<f',row,56,10);struct.pack_into('<f',row,60,20)
    (fixtures/'live/session-target.igc').write_bytes(igc(blast_rows))
    target=copy.deepcopy(muzzle);target['core']='live/session-target.igc'
    target['ships'][1].update(position=[0,0,-180],velocity=[10,0,0],parts=[])
    target['weaponTargets']=[dict(ship=900,target=901)]
    target['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[],packets=[dict(peer=41,hex=packet(update(state=32768 if i<20 else 0)))]) for i in range(40)]
    save('live-session-target',target)
    turret_rows=copy.deepcopy(weapon_rows)
    for kind,row in turret_rows:
        if kind==29:row[568]=0
    (fixtures/'live/session-turret.igc').write_bytes(igc(turret_rows))
    turret=copy.deepcopy(muzzle);turret['core']='live/session-turret.igc'
    turret['ships'].append(dict(id=902,hull=0,side=0,sector=0,position=[0,0,0],velocity=[0,0,0],parts=[]))
    turret['gunners']=[dict(carrier=900,gunner=902,forward=[1,0,0])]
    turret['weaponTargets']=[dict(ship=902,target=901)]
    turret['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=902,state=32768 if i<20 else 0,values=[0,0,0,-1])],packets=[dict(peer=41,hex=packet(update(controls=(12,0,0,-127))))]) for i in range(40)]
    save('live-session-gunner',turret)

    teams=copy.deepcopy(base)
    teams.update(core='live/session-death.igc',teams=True,hostDeath=True,serverSeed=20261207)
    teams['ships'].append(dict(id=902,hull=0,side=1,sector=0,position=[1000,500,0],velocity=[0,0,0],parts=[]))
    teams['ticks']=teams['ticks'][:20]
    for tick in teams['ticks']: tick['packets']=[]
    def team_message(fmid,side): return struct.pack('<HHhh',8,fmid,side,0) if fmid==123 else struct.pack('<HHhxx',8,fmid,side)
    teams['ticks'][0]['packets']=[dict(peer=41,hex=packet(team_message(123,1)))]
    teams['ticks'][1]['packets']=[dict(peer=41,hex=packet(team_message(123,1)),bot=True)]
    teams['ticks'][2]['packets']=[dict(peer=42,hex=packet(team_message(39,0)))]
    teams['ticks'][3]['packets']=[dict(peer=41,hex=packet(team_message(123,1)),bot=True)]
    teams['ticks'][4]['packets']=[dict(peer=42,hex=packet(team_message(39,0)))]
    teams['ticks'][6]['attach']=[dict(peer=43,ship=902)]
    teams['ticks'][7]['packets']=[dict(peer=41,hex=packet(team_message(123,1)),bot=True)]
    save('live-session-teams',teams)

    stale_team=copy.deepcopy(retired);stale_team.update(teams=True,observeKills=False,bindingProof=True)
    stale_team['ticks'][4]['spawn'][0]['side']=0
    stale_team['ticks'][5]['packets']=[dict(peer=41,hex=packet(team_message(39,1)))]
    save('live-session-stale-team',stale_team)
