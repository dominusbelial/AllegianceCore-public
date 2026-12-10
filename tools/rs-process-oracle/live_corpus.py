"""Public synthetic live-world inputs; regeneration is explicit and offline."""
import copy
import importlib.util
import json
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/process'

def write():
    spec = importlib.util.spec_from_file_location('equipment_corpus', ROOT/'tools/rs-equipment-oracle/corpus.py')
    eq = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(eq)
    def put(row, offset, value, fmt='f'):
        struct.pack_into('<'+fmt, row, offset, value)
    def igc(rows):
        body = b''.join(struct.pack('<hi', kind, len(row)) + row for kind, row in rows)
        return struct.pack('<ii', 1, len(body)) + body
    constants = eq.constants()
    for damage in range(20):
        for defense in range(20): put(constants,160+4*(damage*20+defense),1)
    for index, value in {0:10000, 1:10000, 3:15, 5:.1, 6:1, 7:90, 8:80, 10:.5, 11:100, 14:.0001, 30:10, 37:0, 38:0}.items():
        put(constants, index*4, value)
    hull = bytearray.fromhex(eq.hull(hull_id=0, mass=10, thrust=100, speed=120, max_weapons=1, max_fixed=1, fixed_pattern=[True]))
    for offset, value in {368:1, 412:600, 424:10, 452:100}.items(): put(hull, offset, value)
    hull[35:41] = b'Scout\0'
    put(hull, 494, 0x80, 'h')
    projectile = bytearray.fromhex(eq.projectile(77, 300, 2, 10))
    put(projectile, 16, 1)
    projectile[74] = 1
    weapon = bytearray.fromhex(eq.part('weapon', 101, dtime_burst=.125, energy_per_shot=1, c_ammo_per_shot=1))
    shield = bytearray.fromhex(eq.part('shield', 102, rate_regen=.05, max_strength=80))
    cloak = bytearray.fromhex(eq.part('cloak', 103, energy_consumption=1, max_cloaking=.8, on_rate=.2, off_rate=.4))
    afterburner = bytearray.fromhex(eq.part('afterburner', 104, fuel_consumption=2, max_thrust=300, on_rate=1, off_rate=.5))
    core = [(34, constants), (29, hull), (22, projectile), (30,weapon), (30,shield), (30,cloak), (30,afterburner)]
    for identity in range(2):
        civ = bytearray(268)
        civ[8:14] = b'TestC\0'
        for i in range(25): put(civ, 160+i*4, 1)
        put(civ, 262, identity, 'h')
        put(civ, 264, 0, 'h')
        core.append((27, civ))
    bomber=bytearray(hull)
    put(bomber,446,504,'h')
    core.append((29,bomber))
    development=bytearray(468)
    put(development,0,20,'i');put(development,4,1,'I');put(development,464,10,'h')
    development[312]=1
    for i in range(25): put(development,364+4*i,1)
    put(development,368,1.5);put(development,380,1.5);put(development,388,1.3);put(development,396,1.2);put(development,400,1.2);put(development,432,2)
    core.append((32,development))
    station_type = bytearray(524)
    for offset, value in {364:1, 368:1000, 372:800, 376:.01, 380:.02, 384:500, 392:20}.items(): put(station_type, offset, value)
    put(station_type, 388, 3, 'i')
    put(station_type, 452, 0x25, 'h')
    put(station_type, 454, 0x2, 'h')
    core.append((31, station_type))
    bounds=bytearray(igc(core))
    for i,v in {0:1,1:100,2:1}.items(): put(bounds,14+4*i,v)
    crowded=bytearray(igc(core))
    for i,v in {33:.01,34:.01,35:.01,36:.02,37:.02,38:1}.items(): put(crowded,14+4*i,v)
    rows = []
    for identity in range(2):
        cluster = bytearray(92)
        put(cluster, 28, identity, 'h')
        # DataClusterIGC: Igc/igc.h cluster id at 28; active at 88.
        cluster[34:41] = b'Sector\0'
        cluster[88] = 1
        rows.append((13, cluster))
        station = bytearray(88)
        put(station, 0, 5000 if identity == 0 else -5000)
        put(station, 16, 1)
        put(station, 32, -1)
        for offset, value in {52:identity,54:identity,56:100+identity,58:0}.items(): put(station,offset,value,'h')
        station[60:62] = bytes([255,255])
        rows.append((1,station))
    for identity, position in [(200,(1000,0,0)),(201,(2000,0,0)),(202,(10000,0,0))]:
        rock=bytearray(144)
        put(rock,0,1)
        for k,v in enumerate(position): put(rock,4+4*k,v)
        put(rock,20,1);put(rock,36,-1)
        put(rock,56,90);put(rock,60,90)
        put(rock,64,1 if identity == 200 else (2 if identity==201 else 0),'h')
        put(rock,116,1 if identity==202 else 0,'h')
        put(rock,66,identity,'h');put(rock,68,500);put(rock,72,20,'h')
        rock[143]=255
        rows.append((5,rock))
    for identity,sector,partner,position in [(300,0,301,(8000,0,0)),(301,1,300,(12000,0,0))]:
        warp=bytearray(108)
        for offset,value in {0:identity,2:partner,4:30,104:sector}.items(): put(warp,offset,value,'h')
        for i,value in enumerate(position): put(warp,60+4*i,value)
        put(warp,80,-1);put(warp,100,1)
        rows.append((7,warp))
    exspec=importlib.util.spec_from_file_location('expendable_corpus',ROOT/'tools/rs-expendable-oracle/corpus.py')
    ex=importlib.util.module_from_spec(exspec);exspec.loader.exec_module(ex)
    art = FIXTURES/'live'
    art.mkdir(exist_ok=True)
    (art/'core.igc').write_bytes(igc(core))
    inactive_rows=copy.deepcopy(rows)
    for kind,row in inactive_rows:
        if kind==13 and struct.unpack_from('<h',row,28)[0]==0:row[88]=0
    (art/'inactive-map.igc').write_bytes(igc(inactive_rows)[4:])
    (art/'bounds.igc').write_bytes(bounds)
    (art/'crowded.igc').write_bytes(crowded)
    rescue_core=copy.deepcopy(core)
    for identity,caps,length in [(1,0x84,6),(2,0x82,10)]:
        rescue_hull=bytearray(hull)
        put(rescue_hull,446,identity,'h');put(rescue_hull,494,caps,'h');put(rescue_hull,424,length)
        rescue_core.append((29,rescue_hull))
    (art/'rescue.igc').write_bytes(igc(rescue_core))
    treasure_set=bytearray(40)
    put(treasure_set,26,1,'h')
    put(treasure_set,32,500,'H');treasure_set[34]=4;treasure_set[35]=50
    put(treasure_set,36,4,'H');treasure_set[38]=2;treasure_set[39]=50
    (art/'treasure.igc').write_bytes(igc([*rescue_core,(28,treasure_set)]))
    signatures=copy.deepcopy(core)
    for kind,row in signatures:
        if kind==30:
            part=struct.unpack_from('<h',row,372)[0]
            put(row,368,{101:.4,102:.1,103:.02,104:.3}[part])
    (art/'signatures.igc').write_bytes(igc(signatures))
    burnout=copy.deepcopy(core)
    for kind,row in burnout:
        if kind==22:
            for offset,value in {52:0,56:8,60:80,64:0,68:.8}.items():put(row,offset,value)
    (art/'burnout.igc').write_bytes(igc(burnout))
    mine_rows=[]
    for identity,life,power,endurance in [(80,2,2000,2000),(81,2,4000,5000),(82,5,2000,1),(83,.99,2000,1),(84,40,2000,2000)]:
        row=ex.row(24,id=identity,life=life,mine_radius=40,power=power,endurance=endurance)
        mine_rows.append((24,bytearray.fromhex(row['row'])))
    (art/'mines.igc').write_bytes(igc([*core,*mine_rows]))
    (art/'mine-blast.igc').write_bytes(igc([*burnout,*mine_rows]))
    heavy=copy.deepcopy(core)
    heavy_round=bytearray(projectile);put(heavy_round,72,78,'h');put(heavy_round,52,30)
    heavy_weapon=bytearray(weapon);put(heavy_weapon,372,105,'h');put(heavy_weapon,414,78,'h')
    heavy.extend([(22,heavy_round),(30,heavy_weapon)])
    (art/'heavy.igc').write_bytes(igc(heavy))
    lethal=copy.deepcopy(heavy)
    for kind,row in lethal:
        if kind==22 and struct.unpack_from('<h',row,72)[0]==78:put(row,52,3000)
    fragile=bytearray(hull);put(fragile,446,3,'h');put(fragile,452,5)
    lethal.append((29,fragile))
    (art/'lethal.igc').write_bytes(igc(lethal))
    credit=copy.deepcopy(heavy)
    for kind,row in credit:
        if kind==22 and struct.unpack_from('<h',row,72)[0]==77:put(row,52,80)
    credit.extend((kind,copy.deepcopy(row)) for kind,row in rescue_core if kind==29 and struct.unpack_from('<h',row,446)[0]==2)
    (art/'credit.igc').write_bytes(igc(credit))
    nanite=copy.deepcopy(core)
    nanite_round=bytearray(projectile);put(nanite_round,72,79,'h');put(nanite_round,52,-10)
    nanite_weapon=bytearray(weapon);put(nanite_weapon,372,106,'h');put(nanite_weapon,414,79,'h')
    bomber_repair=bytearray(hull);put(bomber_repair,446,4,'h');put(bomber_repair,494,0x280,'h')
    nanite.extend([(22,nanite_round),(30,nanite_weapon),(29,bomber_repair)])
    (art/'nanite.igc').write_bytes(igc(nanite))
    lethal_blast=copy.deepcopy(burnout);lethal_blast.append((29,fragile))
    (art/'lethal-blast.igc').write_bytes(igc(lethal_blast))
    # The loot core adds the two reload-pack rows the kill-drop ammo/fuel legs
    # resolve by part id (Server.Combat.cs:2287-2311).
    pack_ammo=bytearray.fromhex(eq.part('pack',111,pack_type=0))
    pack_fuel=bytearray.fromhex(eq.part('pack',112,pack_type=1))
    loot_core=copy.deepcopy(lethal)
    loot_core.extend([(30,pack_ammo),(30,pack_fuel)])
    (art/'loot.igc').write_bytes(igc(loot_core))
    for name,caps in [('no-restart',0x21),('station-rescue',0x2004)]:
        variant=copy.deepcopy(rescue_core)
        for kind,row in variant:
            if kind==31:put(row,452,caps,'h')
        (art/(name+'.igc')).write_bytes(igc(variant))
    (art/'map.igc').write_bytes(igc(rows)[4:])
    script = dict(core='live/core.igc', map='live/map.igc', seed=123, now=0,
        ships=[dict(id=900,hull=0,side=0,sector=0,position=[0,0,0],velocity=[0,0,0],parts=[101,102,103,104]),
               dict(id=901,hull=0,side=1,sector=0,position=[0,0,-80],velocity=[0,0,0],parts=[102]),
               dict(id=902,hull=0,side=0,sector=1,position=[0,0,0],velocity=[0,0,0],parts=[101])],
        ticks=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(), controls=[dict(id=900,state=32768 if i<20 else 0,values=[0,0,0,-1]),
                                          dict(id=902,state=32768,values=[.1,0,0,1])]) for i in range(40)])
    (FIXTURES/'live-world.json').write_text(json.dumps(script,indent=2)+'\n')
    import session_corpus
    session_corpus.write(script,FIXTURES)
    for name in ('bounds','crowded'):
        danger=copy.deepcopy(script)
        danger['core']='live/'+name+'.igc'
        danger['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[200,0,0],velocity=[0,0,0],parts=[102])]
        danger['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(60)]
        (FIXTURES/('live-'+name+'.json')).write_text(json.dumps(danger,indent=2)+'\n')
    for name,sector in [('rescue',0),('rescue-cross-sector',1),('rescue-refused',0),('station-rescue',0)]:
        rescue=copy.deepcopy(script)
        rescue['core']='live/'+('no-restart' if name=='rescue-refused' else 'station-rescue' if name=='station-rescue' else 'rescue')+'.igc'
        rescue['ships']=[dict(id=900,hull=1,side=0,sector=sector,position=[5010 if name=='station-rescue' else 0,0,0],velocity=[10,0,0],parts=[])]
        if name!='station-rescue':rescue['ships'].append(dict(id=901,hull=2,side=0,sector=sector,position=[10,0,0],velocity=[0,0,0],parts=[]))
        rescue['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=s['id'],state=8,values=[0,0,0,-1]) for s in rescue['ships']]) for i in range(60)]
        (FIXTURES/('live-'+name+'.json')).write_text(json.dumps(rescue,indent=2)+'\n')
    friendly=copy.deepcopy(script)
    friendly['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[5010,0,0],velocity=[-10,0,0],parts=[])]
    friendly['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=8,values=[0,0,0,-1])]) for i in range(60)]
    (FIXTURES/'live-friendly-dock-contact.json').write_text(json.dumps(friendly,indent=2)+'\n')
    dock_case=copy.deepcopy(script)
    dock_case['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[5100,0,0],velocity=[0,0,0],parts=[101,102],ore=3.5)]
    dock_case['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(60)]
    (FIXTURES/'live-dock.json').write_text(json.dumps(dock_case,indent=2)+'\n')
    expiry=copy.deepcopy(script)
    expiry['core']='live/burnout.igc'
    expiry['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[0,0,0],velocity=[0,0,0],parts=[101])]
    expiry['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=32768 if i<10 else 0,values=[0,0,0,-1])]) for i in range(50)]
    expiry['ticks'][10]['spawn']=[dict(id=901,hull=0,side=1,sector=0,position=[30,0,0],velocity=[0,0,0],parts=[102])]
    (FIXTURES/'live-burnout-order.json').write_text(json.dumps(expiry,indent=2)+'\n')
    native_expiry=copy.deepcopy(expiry)
    native_expiry['nativePhases']=True
    native_expiry['ticks'][10]['spawn'][0]['velocity']=[5,0,0]
    (FIXTURES/'live-burnout-native.json').write_text(json.dumps(native_expiry,indent=2)+'\n')
    queue_case=copy.deepcopy(script)
    queue_case['core']='live/heavy.igc'
    queue_case['observeDamage']=True
    queue_case['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[0,0,0],velocity=[0,0,0],parts=[101]),dict(id=901,hull=0,side=1,sector=0,position=[0,0,-80],velocity=[0,0,0],parts=[])]
    queue_case['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=32768 if i<3 else 0,values=[0,0,0,-1])]+([dict(id=902,state=32768,values=[0,0,0,-1])] if i>=4 else [])) for i in range(8)]
    queue_case['ticks'][4]['spawn']=[dict(id=902,hull=0,side=0,sector=0,position=[0,0,-65],velocity=[0,0,0],parts=[105])]
    (FIXTURES/'live-global-contact-order.json').write_text(json.dumps(queue_case,indent=2)+'\n')
    lethal_queue=copy.deepcopy(queue_case)
    lethal_queue['core']='live/lethal.igc'
    lethal_queue['observeKills']=True
    lethal_queue.pop('observeDamage',None)
    for i in range(8,60):lethal_queue['ticks'].append(dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]))
    (FIXTURES/'live-lethal-global-contact.json').write_text(json.dumps(lethal_queue,indent=2)+'\n')
    lethal_expiry=copy.deepcopy(expiry)
    lethal_expiry['core']='live/lethal-blast.igc'
    lethal_expiry['observeKills']=True
    lethal_expiry['ticks'][10]['spawn'][0].update(hull=3,parts=[])
    (FIXTURES/'live-lethal-expiry.json').write_text(json.dumps(lethal_expiry,indent=2)+'\n')
    for name,position in [('station',(5000,0,50)),('rock',(1000,0,50))]:
        kill=copy.deepcopy(script)
        kill['core']='live/lethal.igc'
        kill['ships']=[dict(id=900,hull=0,side=1,sector=0,position=position,velocity=[0,0,0],parts=[105])]
        kill['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=32768 if i<5 else 0,values=[0,0,0,-1])]) for i in range(80)]
        (FIXTURES/('live-lethal-'+name+'.json')).write_text(json.dumps(kill,indent=2)+'\n')
    contact_kill=copy.deepcopy(script)
    contact_kill['core']='live/lethal.igc'
    contact_kill['observeKills']=True
    contact_kill['ships']=[dict(id=900,hull=3,side=1,sector=0,position=[4965,0,0],velocity=[500,0,0],parts=[])]
    contact_kill['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(40)]
    (FIXTURES/'live-lethal-station-contact.json').write_text(json.dumps(contact_kill,indent=2)+'\n')

    # H47 remainder: the root-ship loot block rolls inside the host kill callback
    # (Server.Combat.cs:2228-2351) — parts, ammo, fuel and the carried flag.
    # The seeds are chosen so each case also proves one consumable leg.
    for name,seed in [('live-loot-kill',1),('live-loot-ammo',2),('live-loot-fuel',3)]:
        loot_kill=dict(core='live/loot.igc',map='live/map.igc',seed=seed,now=0,observeKills=True,
            ships=[dict(id=900,hull=0,side=0,sector=0,position=[0,0,0],velocity=[0,0,0],parts=[105]),
                   dict(id=901,hull=3,side=1,sector=0,position=[0,0,-65],velocity=[0,0,0],parts=[101,102],ammo=7,fuel=20,flag=0)],
            ticks=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),
                        controls=[dict(id=900,state=32768 if i<8 else 0,values=[0,0,0,-1])]) for i in range(60)])
        (FIXTURES/(name+'.json')).write_text(json.dumps(loot_kill,indent=2)+'\n')
    # The own-side secure leg (Server.Combat.cs:3087-3121) and its refusal at a
    # foreign-side station.
    for name,sector,position,velocity in [('live-flag-secure',0,[5010,0,0],[-10,0,0]),
                                          ('live-flag-secure-refused',1,[-5010,0,0],[10,0,0])]:
        secure=dict(core='live/core.igc',map='live/map.igc',seed=123,now=0,
            ships=[dict(id=900,hull=0,side=0,sector=sector,position=position,velocity=velocity,parts=[],flag=1)],
            ticks=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(60)])
        (FIXTURES/(name+'.json')).write_text(json.dumps(secure,indent=2)+'\n')

    def pickup(code,payload,amount=0,position=(0,0,0),velocity=(0,0,0),lifespan=120):
        return dict(sector=0,position=position,velocity=velocity,code=code,payload=payload,amount=amount,lifespan=lifespan)
    def loot_case(name,ships,treasures,times):
        value=dict(core='live/treasure.igc',map='live/map.igc',seed=123,now=0,ships=ships,treasures=treasures,
            ticks=[dict(nowBits=struct.pack('>d',time).hex(),controls=[]) for time in times])
        (FIXTURES/(name+'.json')).write_text(json.dumps(value,indent=2)+'\n')
        return value
    collector=dict(id=900,hull=2,side=0,sector=0,position=[0,0,0],velocity=[0,0,0],parts=[101,102],energy=10,ammo=3,fuel=20,fraction=.5,shield=.2)
    loot_case('live-treasure-drift',[],[pickup(4,500,500,position=(100,100,0),velocity=(30,-10,5),lifespan=.5),pickup(5,-2,position=(600,100,0),velocity=(15,5,-10))],[.01,.1,.15,.4,.5,1.3,3.5])
    loot_case('live-treasure-awards',[collector],[pickup(2,31),pickup(1,101,1),pickup(1,102,1),pickup(4,500,500)],[.05,.1,.2,.3])
    left=copy.deepcopy(collector);left['position']=[-8,0,0]
    right=copy.deepcopy(collector);right.update(id=901,side=1,position=[8,0,0])
    loot_case('live-treasure-contested',[left,right],[pickup(4,500,500)],[.05,.1,.2])
    loot_case('live-treasure-flags',[collector],[pickup(5,0),pickup(5,1),pickup(5,-2)],[.05,.1,.2])
    loot_case('live-treasure-chunks',[collector],[pickup(4,500,500,lifespan=.6)],[1.0,1.25])
    regen=loot_case('live-treasure-regen',[],[],[(i+1)*.5 for i in range(250)])
    firing=copy.deepcopy(regen)
    firing['treasureRate']=1/60
    firing['ships']=[dict(id=5464,hull=0,side=0,sector=0,position=[0,0,5000],velocity=[0,0,0],parts=[101])]
    firing['ticks']=[dict(nowBits=struct.pack('>d',float(time)).hex(),controls=[dict(id=5464,state=32768,values=[0,0,0,-1])]) for time in (10,30,60,61,90,120,121)]
    (FIXTURES/'live-treasure-fire-regen.json').write_text(json.dumps(firing,indent=2)+'\n')
    occupied=copy.deepcopy(collector);occupied['id']=5464
    loot_case('live-treasure-wire-space',[occupied],[pickup(4,500,500,position=(100,0,0),lifespan=.1)],[.05,.1,.15,.2])
    regen['treasureRate']=1/60
    (FIXTURES/'live-treasure-regen.json').write_text(json.dumps(regen,indent=2)+'\n')

    credit_case=copy.deepcopy(queue_case)
    credit_case['core']='live/credit.igc'
    credit_case.pop('observeDamage',None);credit_case['observeKills']=True
    credit_case['ships'][0]['ammo']=1
    credit_case['ships'][1]['hull']=2
    credit_case['treasures']=[pickup(1,101,1,position=(0,0,-80))]
    credit_case['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=32768 if i<4 else 0,values=[0,0,0,-1])]+([dict(id=902,state=32768 if i<15 else 0,values=[0,0,0,-1])] if i>=8 else [])) for i in range(60)]
    credit_case['ticks'][8]['spawn']=[dict(id=902,hull=0,side=0,sector=0,position=[0,0,-65],velocity=[0,0,0],parts=[105])]
    (FIXTURES/'live-kill-credit.json').write_text(json.dumps(credit_case,indent=2)+'\n')
    bounds_kill=copy.deepcopy(script)
    bounds_kill['core']='live/bounds.igc';bounds_kill['observeKills']=True
    bounds_kill['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[200,0,0],velocity=[0,0,0],parts=[],fraction=.001,offer=[101,1])]
    bounds_kill['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(20)]
    (FIXTURES/'live-lethal-bounds.json').write_text(json.dumps(bounds_kill,indent=2)+'\n')

    friendly_contact=copy.deepcopy(script)
    friendly_contact['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[-10,0,0],velocity=[100,0,0],parts=[]),dict(id=901,hull=0,side=0,sector=0,position=[10,0,0],velocity=[-100,0,0],parts=[])]
    friendly_contact['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(12)]
    (FIXTURES/'live-friendly-contact-immunity.json').write_text(json.dumps(friendly_contact,indent=2)+'\n')

    for name,native_phases,native_goto,threat,position in [
        ('live-nanite-legacy',False,False,False,(0,0,-100)),
        ('live-nanite-native',True,True,False,(0,0,-100)),
        ('live-nanite-turn',False,False,False,(70,30,-100)),
        ('live-nanite-bomber',True,True,True,(0,0,-100)),
    ]:
        nanite_case=dict(core='live/nanite.igc',map='live/map.igc',seed=123,now=0,nativePhases=native_phases,nativeGoto=native_goto,
            ships=[dict(id=900,hull=0,side=0,sector=0,position=[0,0,0],velocity=[0,0,0],parts=[106],pilot=2,ore=12),
                dict(id=901,hull=4 if threat else 0,side=0,sector=0,position=position,velocity=[0,0,0],parts=[],fraction=.2)],
            actions=[dict(kind='repair',ship=900,target=901)],ticks=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(100)])
        (FIXTURES/(name+'.json')).write_text(json.dumps(nanite_case,indent=2)+'\n')

    ripcord_core = copy.deepcopy(core)
    for kind, row in ripcord_core:
        if kind == 31:
            put(row, 452, 0x2D, 'h')
        if kind == 29:
            put(row, 436, 30)  # RipcordSpeed: a 30 s countdown, no teleport in 6 s
    (art / 'ripcord.igc').write_bytes(igc(ripcord_core))
    for name,native_phases,native_goto,cross in [
        ('live-nanite-station-legacy',False,False,False),
        ('live-nanite-station-native',True,True,False),
        ('live-nanite-warp-legacy',False,False,True),
        ('live-nanite-warp-native',True,True,True),
    ]:
        value=dict(core='live/nanite.igc',map='live/map.igc',seed=123,now=0,nativePhases=native_phases,nativeGoto=native_goto,
            ships=[dict(id=900,hull=0,side=0,sector=0,position=[8000,0,2] if cross else [5000,0,60],velocity=[0,0,-10] if cross else [0,0,0],parts=[106],pilot=2,ore=12)],
            actions=[dict(kind='repair',ship=900,target=901 if cross else 100,station=not cross)],
            ticks=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(60 if cross else 100)])
        if cross:value['ships'].append(dict(id=901,hull=0,side=0,sector=1,position=[12000,0,-70],velocity=[0,0,0],parts=[],fraction=.2))
        (FIXTURES/(name+'.json')).write_text(json.dumps(value,indent=2)+'\n')
    invalid=copy.deepcopy(nanite_case)
    invalid['ships'][1]['side']=1;invalid['ticks']=invalid['ticks'][:1]
    (FIXTURES/'live-nanite-invalid-target.json').write_text(json.dumps(invalid,indent=2)+'\n')

    warp_case=copy.deepcopy(script)
    warp_case['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[8000,0,2],velocity=[0,0,-10],parts=[])]
    warp_case['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(60)]
    (FIXTURES/'live-warp.json').write_text(json.dumps(warp_case,indent=2)+'\n')
    research_case=copy.deepcopy(script)
    research_case['funding']=[dict(side=0,bucket=2,money=20)]
    research_case['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=902,state=32,values=[0,0,0,1])]) for i in range(60)]
    (FIXTURES/'live-research.json').write_text(json.dumps(research_case,indent=2)+'\n')
    station_research=copy.deepcopy(research_case)
    station_research['ships']=[dict(id=900,hull=0,side=1,sector=0,position=[5000,0,80],velocity=[0,0,0],parts=[101])]
    station_research['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=32768,values=[0,0,0,-1])]) for i in range(60)]
    (FIXTURES/'live-station-research.json').write_text(json.dumps(station_research,indent=2)+'\n')
    station_contact=copy.deepcopy(station_research)
    station_contact['ships']=[dict(id=900,hull=0,side=1,sector=0,position=[5100,0,0],velocity=[-40,0,0],parts=[102])]
    station_contact['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=8,values=[0,0,0,-1])]) for i in range(60)]
    (FIXTURES/'live-station-research-contact.json').write_text(json.dumps(station_contact,indent=2)+'\n')
    resources = copy.deepcopy(script)
    resources['ships'] = [script['ships'][0]]
    resources['ticks'] = [dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=(0x400|0x800|32768) if i<20 else 0,values=[.2,-.1,.05,1])]) for i in range(60)]
    (FIXTURES/'live-resources.json').write_text(json.dumps(resources,indent=2)+'\n')
    clocks=copy.deepcopy(script)
    clocks['ticks']=[dict(nowBits=struct.pack('>d',now).hex(),controls=[dict(id=900,state=32768,values=[0,0,0,-1])]) for now in [.1,.25,.5,.75,1,1,1.0000000000000002,1.5,1.99,2.25]]
    (FIXTURES/'live-clocks.json').write_text(json.dumps(clocks,indent=2)+'\n')
    contacts=copy.deepcopy(script)
    contacts['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[-10,0,0],velocity=[10,0,0],parts=[]),
                       dict(id=901,hull=0,side=1,sector=0,position=[10,0,0],velocity=[-10,0,0],parts=[])]
    contacts['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=8,values=[0,0,0,-1]),dict(id=901,state=8,values=[0,0,0,-1])]) for i in range(60)]
    (FIXTURES/'live-contacts.json').write_text(json.dumps(contacts,indent=2)+'\n')
    build = copy.deepcopy(script)
    build['ships'] = [dict(id=900,hull=0,side=0,sector=0,position=[2040,0,0],velocity=[0,0,0],parts=[])]
    build['actions'] = [dict(kind='build',ship=900,rock=201,type=0)]
    build['ticks'] = [dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(620)]
    (FIXTURES/'live-construction.json').write_text(json.dumps(build,indent=2)+'\n')
    recycled=copy.deepcopy(build)
    recycled['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[2040,0,0],velocity=[0,0,0],parts=[101]),dict(id=901,hull=0,side=0,sector=0,position=[2040,0,-300],velocity=[0,0,0],parts=[102])]
    recycled['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=900,state=32768 if 590<=i<600 else 0,values=[0,0,0,-1])]) for i in range(650)]
    recycled['ticks'][600]['spawn']=[dict(id=900,hull=0,side=1,sector=1,position=[0,0,0],velocity=[0,0,0],parts=[])]
    (FIXTURES/'live-recycled-launcher.json').write_text(json.dumps(recycled,indent=2)+'\n')
    seen_build=copy.deepcopy(build)
    seen_build['ships'].append(dict(id=901,hull=0,side=1,sector=0,position=[2100,100,0],velocity=[0,0,0],parts=[]))
    (FIXTURES/'live-construction-seen.json').write_text(json.dumps(seen_build,indent=2)+'\n')
    signatures=copy.deepcopy(script)
    signatures['core']='live/signatures.igc'
    signatures['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[0,0,0],velocity=[0,0,0],parts=[]),dict(id=901,hull=0,side=1,sector=0,position=[400,0,0],velocity=[0,0,0],parts=[101,102,103,104])]
    signatures['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[dict(id=901,state=0x400 | (0x800|32768 if i<20 else 0),values=[0,0,0,-1])]) for i in range(120)]
    (FIXTURES/'live-signatures.json').write_text(json.dumps(signatures,indent=2)+'\n')
    player = copy.deepcopy(script)
    player['ships'] = [dict(id=900,hull=0,side=0,sector=0,position=[1040,0,0],velocity=[0,0,0],parts=[]),
                       dict(id=901,hull=0,side=0,sector=0,position=[1000,40,0],velocity=[0,0,0],parts=[])]
    player['ticks'] = [dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(40)]
    (FIXTURES/'live-mining.json').write_text(json.dumps(player,indent=2)+'\n')
    contested=copy.deepcopy(player)
    contested['ships'][1]['side']=1
    (FIXTURES/'live-contested.json').write_text(json.dumps(contested,indent=2)+'\n')
    overlap=copy.deepcopy(script)
    overlap['ships']=[dict(id=900,hull=0,side=0,sector=0,position=[1010,0,0],velocity=[-10,0,0],parts=[],pilot=0)]
    overlap['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(80)]
    (FIXTURES/'live-mining-contact.json').write_text(json.dumps(overlap,indent=2)+'\n')
    for native in (False, True):
        miner = copy.deepcopy(script)
        miner['nativeGoto'] = native
        miner['nativePhases'] = native
        miner['ships'] = [dict(id=900,hull=0,side=0,sector=0,position=[1070,0,0],velocity=[0,0,0],parts=[],pilot=0)]
        miner['ticks'] = [dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(80)]
        (FIXTURES/('live-miner-native.json' if native else 'live-miner.json')).write_text(json.dumps(miner,indent=2)+'\n')


    # RS-H69G2 — the H43/H46B/H44/H50 remainder corpus. Cores below add only
    # the rows those host rules resolve: priced parts (refund/restock value),
    # a reload-capable station type (resupply) and carrier/board hulls.
    priced = copy.deepcopy(core)
    for kind, row in priced:
        if kind == 30:
            part_id = struct.unpack_from('<h', row, 372)[0]
            if part_id in (101, 102, 103, 104):
                put(row, 0, {101: 1000, 102: 500, 103: 300, 104: 400}[part_id], 'i')
    carrier = bytearray.fromhex(eq.hull(hull_id=6, mass=10, thrust=100, speed=120,
                                max_weapons=2, max_fixed=0, fixed_pattern=[False, False]))
    for offset, value in {368: 1, 412: 600, 424: 20, 452: 100}.items():
        put(carrier, offset, value)
    carrier[35:42] = b'Carrier'
    put(carrier, 494, 0x480, 'h')
    for mount in range(2):
        put(carrier, 540 + 30 * mount + 26, -1, 'h')
    turret_part = bytearray.fromhex(eq.part('weapon', 107, dtime_burst=.125,
                                            energy_per_shot=1, c_ammo_per_shot=1))
    put(turret_part, 0, 700, 'i')
    (art / 'wallet.igc').write_bytes(igc([*priced, (29, carrier), (30, turret_part)]))
    boarder = bytearray.fromhex(eq.hull(hull_id=5, mass=10, thrust=100, speed=120,
                                max_weapons=1, max_fixed=1, fixed_pattern=[True]))
    for offset, value in {368: 1, 412: 600, 424: 10, 452: 100}.items():
        put(boarder, offset, value)
    put(boarder, 494, 0x81, 'h')
    (art / 'capture.igc').write_bytes(igc([*priced, (29, boarder)]))
    reload_core = copy.deepcopy(core)
    for kind, row in reload_core:
        if kind == 31:
            put(row, 452, 0x125, 'h')
    (art / 'reload.igc').write_bytes(igc(reload_core))

    def plain(name, core_file, ships, ticks=40, actions=None, extra=None):
        value = dict(core='live/' + core_file, map='live/map.igc', seed=123, now=0,
                     ships=ships,
                     ticks=[dict(nowBits=struct.pack('>d', (i + 1) * .05).hex(), controls=[])
                            for i in range(ticks)])
        if actions:
            value['actions'] = actions
        if extra:
            value.update(extra)
        (FIXTURES / (name + '.json')).write_text(json.dumps(value, indent=2) + '\n')
        return value

    # H43 remainder — RestockOnDock's pool refill on a peer dock (C#
    # Server.Docking.cs:1889-1911,1922-2037).
    plain('live-dock-restock', 'wallet.igc',
          [dict(id=900, hull=0, side=0, sector=0, position=[5010, 0, 0], velocity=[0, 0, 0],
                parts=[101, 102], peer=True, wallet=100, ammo=0, fuel=0, energy=0,
                fraction=.5, shield=.5)],
          ticks=20, actions=[dict(kind='dock', ship=900, station=100, now=10)])
    # H43 remainder — PerformBoard's refund + turret seating (Server.Docking.cs:
    # 92-231,1789-1805; FedSrv.CPP:2428-2446). Both ships are docked peers;
    # the carrier's slot 1 carries the turret weapon.
    plain('live-board-refund', 'wallet.igc',
          [dict(id=900, hull=0, side=0, sector=0, position=[5010, 0, 0], velocity=[0, 0, 0],
                parts=[101, 102], peer=True, wallet=0),
           dict(id=901, hull=6, side=0, sector=0, position=[5020, 0, 0], velocity=[0, 0, 0],
                parts=[[107, 1]], peer=True)],
          ticks=10,
          actions=[dict(kind='dock', ship=900, station=100, now=10),
                   dict(kind='dock', ship=901, station=100, now=10),
                   dict(kind='board', ship=900, carrier=901, now=10)])
    # H43 remainder — CaptureStationEvent's side counter (fsship.cpp:600-629,
    # Server.Combat.cs:1516-1560). The allied + friendly-fire branch is the
    # reachable capture leg: fixture stations start at full shield.
    plain('live-capture', 'capture.igc',
          [dict(id=900, hull=5, side=1, sector=0, position=[5010, 0, 0], velocity=[0, 0, 0],
                parts=[101])],
          ticks=10, actions=[dict(kind='capture', ship=900, station=100, now=10)])
    # H43/H46B — PerformRelaunch: the carrier-landing restock core, the native
    # fallback launch pose and the autopilot re-task (Server.Docking.cs:1443-1566).
    plain('live-carrier-relaunch', 'wallet.igc',
          [dict(id=900, hull=0, side=0, sector=0, position=[0, 0, 0], velocity=[0, 0, 0],
                parts=[101, 102], peer=True, wallet=1000, ammo=2, fuel=5, energy=4,
                fraction=.4, shield=.2),
           dict(id=901, hull=6, side=0, sector=0, position=[0, 0, 0], velocity=[0, 0, 0],
                parts=[])],
          ticks=10, actions=[dict(kind='relaunch', lander=900, carrier=901, now=10)])
    # H46B remainder — TryStartAmmoResupply's latch and plan goto (Ship.cs:
    # 8594-8698), the afterburner leg (shipIGC.cpp:2752-2754,2830-2833).
    plain('live-wingman-resupply', 'reload.igc',
          [dict(id=900, hull=0, side=0, sector=0, position=[4000, 0, 0], velocity=[0, 0, 0],
                parts=[101], pilot=2, ammo=0)],
          ticks=40, actions=[dict(kind='resupply', ship=900, now=10)],
          extra=dict(npcResupply=True))
    # H46B remainder — the alliance-aware IsFriendlySide gate of the wingman
    # repair plot (Ship.cs:8228-8294, shipIGC.cpp:1223-1224,2653-2665).
    plain('live-repair-allied', 'nanite.igc',
          [dict(id=900, hull=0, side=0, sector=0, position=[0, 0, 0], velocity=[0, 0, 0],
                parts=[106], pilot=2, ore=12),
           dict(id=901, hull=4, side=1, sector=0, position=[0, 0, -100], velocity=[0, 0, 0],
                parts=[], fraction=.2)],
          ticks=100, actions=[dict(kind='repair', ship=900, target=901)],
          extra=dict(alliances=[[0, 1]], alliedViz=True))
    # H44 remainder — the automatic ripcord request leg: an autopiloted NPC
    # travelling cross-cluster asks for a ripcord when a friendly
    # c_sabmRipcord anchor is reachable and safe (native shipIGC.cpp:2064-2078;
    # C# Ship.cs:7415-7490 RequestRipcord).
    plain('live-auto-ripcord', 'ripcord.igc',
          [dict(id=900, hull=0, side=0, sector=1, position=[13000, 0, 0],
                velocity=[0, 0, 0], parts=[101], pilot=2, ore=12),
           dict(id=901, hull=0, side=0, sector=0, position=[100, 0, -70],
                velocity=[0, 0, 0], parts=[], fraction=.2)],
          ticks=120, actions=[dict(kind='repair', ship=900, target=901)],
          extra=dict(observeState=True))
    # H50 remainder — allied visibility legs and the host export latch
    # (FedSrv.CPP:10893-10895,10989-11000; Server/DiscoveryLatch.cs).
    plain('live-alliance-visibility', 'core.igc',
          [dict(id=900, hull=0, side=0, sector=0, position=[0, 0, 0], velocity=[0, 0, 0],
                parts=[]),
           dict(id=901, hull=0, side=1, sector=0, position=[400, 0, 0], velocity=[0, 0, 0],
                parts=[])],
          ticks=60, extra=dict(alliances=[[0, 1]], alliedViz=True, observeExports=True))

    # Real H42 deployment input, followed solely by actual mission ticks.
    mine_case=dict(core='live/mines.igc',map='live/map.igc',seed=123,
        ships=[dict(id=900,hull=0,side=0,sector=0,position=[1000,0,200],velocity=[0,0,0],parts=[])],
        mines=[dict(type=80,launcher=900,sector=0,position=[0,0,0])],
        ticks=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(80)])
    (FIXTURES/'live-mine-expiry.json').write_text(json.dumps(mine_case,indent=2)+'\n')
    moving=copy.deepcopy(mine_case)
    moving['ships'].append(dict(id=901,hull=0,side=1,sector=0,position=[15,0,0],velocity=[10,0,0],parts=[]))
    for tick in moving['ticks']:tick['controls']=[dict(id=901,state=8,values=[0,0,0,-1])]
    (FIXTURES/'live-mine-moving.json').write_text(json.dumps(moving,indent=2)+'\n')
    worst=copy.deepcopy(moving)
    worst['ships'][1].update(position=[10,0,0],velocity=[10,2,0])
    worst['ships'].append(dict(id=902,hull=0,side=1,sector=0,position=[15,20,0],velocity=[7,0,0],parts=[]))
    worst['mines'].append(dict(type=81,launcher=900,sector=0,position=[5,0,0]))
    for tick in worst['ticks']:tick['controls'].append(dict(id=902,state=8,values=[0,0,0,-1]))
    (FIXTURES/'live-mine-worst.json').write_text(json.dumps(worst,indent=2)+'\n')
    native_mines=copy.deepcopy(worst);native_mines.update(nativeGoto=True,nativePhases=True)
    (FIXTURES/'live-mine-native.json').write_text(json.dumps(native_mines,indent=2)+'\n')
    inactive_mines=copy.deepcopy(worst);inactive_mines['map']='live/inactive-map.igc'
    exported_mines=copy.deepcopy(inactive_mines)
    (FIXTURES/'live-mine-exported-map.json').write_text(json.dumps(exported_mines,indent=2)+'\n')
    inactive_mines['inactiveSectors']=[0]
    (FIXTURES/'live-mine-inactive.json').write_text(json.dumps(inactive_mines,indent=2)+'\n')
    for name,kind in [('blast',82),('expiry-blast-order',83)]:
        blast_case=copy.deepcopy(mine_case);blast_case['core']='live/mine-blast.igc'
        blast_case['ships'][0].update(position=[0,0,0],parts=[101]);blast_case['mines'][0]['type']=kind
        for i,tick in enumerate(blast_case['ticks']):tick['controls']=[dict(id=900,state=32768 if i<10 else 0,values=[0,0,0,-1])]
        (FIXTURES/('live-mine-'+name+'.json')).write_text(json.dumps(blast_case,indent=2)+'\n')
    recycled_mine=copy.deepcopy(recycled);recycled_mine['core']='live/mines.igc'
    recycled_mine['mines']=[dict(type=84,launcher=900,sector=0,position=[0,0,0])]
    recycled_mine['ticks'][600]['spawn'][0].update(sector=0,position=[30,0,0],velocity=[10,0,0])
    for tick in recycled_mine['ticks'][600:]:tick['controls'][0]['state']=8
    (FIXTURES/'live-mine-recycled-launcher.json').write_text(json.dumps(recycled_mine,indent=2)+'\n')

if __name__ == '__main__': write()
