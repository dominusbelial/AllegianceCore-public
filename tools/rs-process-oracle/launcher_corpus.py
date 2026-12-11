"""RS-H42B synthetic launcher inputs, independent of reference output."""
import copy,importlib.util,json,struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
FIX=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/process'
def load(name,path):
    spec=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
ex=load('h42_corpus',ROOT/'tools/rs-expendable-oracle/corpus.py')
def write():
    raw=(FIX/'live/core.igc').read_bytes();rows=[];offset=8
    while offset<len(raw):
        kind,length=struct.unpack_from('<hi',raw,offset);offset+=6;row=bytearray(raw[offset:offset+length]);offset+=length
        if kind==29:
            for o in (460,462,464):struct.pack_into('<h',row,o,12)
            for et in (0,2,3):struct.pack_into('<h',row,510+2*et,3)
        if kind==27 and struct.unpack_from('<h',row,262)[0]==0:
            struct.pack_into('<f',row,160+16*4,1.5);struct.pack_into('<f',row,160+22*4,1.25)
        if kind==34:struct.pack_into('<f',row,32*4,.5)
        rows.append((kind,row))
    for kind,id in ((23,90),(24,91),(25,92),(26,93),(23,94),(25,95),(23,96),(23,97),(23,98),(23,99),(23,100)):
        kw={}
        if kind==25:kw.update(projectile=0,scanner=1800,life=6)
        if id==95:kw.update(abilities=0x48,projectile=77,ammo=3,life=12,dispersion=0)
        if id==96:kw.update(abilities=2,blast=30,blast_radius=150,power=50,ready=0,acceleration=0,speed=100)
        if id==97:kw.update(max_lock=0,blast=30,blast_radius=150,ready=0,acceleration=0,speed=100)
        if id==98:kw.update(abilities=1,blast=500,blast_radius=150,power=750,ready=0,acceleration=0,speed=100)
        if id==99:kw.update(life=.2,hp=1,blast=200,blast_radius=150,power=0,ready=0,acceleration=0,speed=40)
        if id==100:kw.update(life=5,hp=1,blast=100,blast_radius=200,power=0,ready=0,acceleration=0,speed=0,max_lock=0)
        if kind==26:kw.update(strength=100,life=1.5)
        r=bytearray.fromhex(ex.row(kind,id=id,**kw)['row'])
        struct.pack_into('<h',r,436,1);struct.pack_into('<h',r,438,3)
        struct.pack_into('<f',r,428,.125)
        rows.append((kind,r))
        l=bytearray(24);struct.pack_into('<5h',l,0,4,200+id,-1,1,id);rows.append((30,l))
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in rows)
    (FIX/'live/launchers.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    base=json.loads((FIX/'live-world.json').read_text());base.update(core='live/launchers.igc',observeLaunchers=True,actions=[],funding=[])
    base['ships']=[copy.deepcopy(base['ships'][0])];ship=base['ships'][0];ship.update(position=[0,1000,0],velocity=[0,0,0],parts=[],side=0)
    def tick(t,ops=()):return dict(nowBits=struct.pack('>d',t).hex(),controls=[],inventory=list(ops))
    def op(kind,**kw):return dict(ship=ship['id'],op=kind,**kw)
    scenarios={}
    s=copy.deepcopy(base);s['ships'][0]['inventory']=[dict(part=290,amount=32767),dict(part=291,amount=2,fraction=120),dict(part=293,amount=2,fraction=0),dict(part=290,amount=3,mount=-1),dict(part=290,amount=3,mount=-5)]
    s['ticks']=[tick(0),tick(.1,[op('reload',mount=-1,amount=1)]),tick(.2,[op('reload',mount=-5,amount=3)]),tick(.3,[op('reload',mount=-1,amount=0)]),tick(.4,[op('mount',part=294,amount=1,mount=-5),op('reload',mount=-5,amount=-1)]),tick(2.5),tick(3.1)]
    scenarios['live-launcher-mount-reload']=s
    s=copy.deepcopy(base);s['ships'][0]['inventory']=[dict(part=290,amount=0),dict(part=290,amount=2,mount=-1),dict(part=290,amount=3,mount=-5)]
    s['ticks']=[tick(.1,[op('auto',et=2)]),tick(.2),tick(3.01)]
    scenarios['live-launcher-auto-topup']=s
    s=copy.deepcopy(base);s['ships'][0]['inventory']=[dict(part=291,amount=0),dict(part=292,amount=2,mount=-1),dict(part=292,amount=3,mount=-3),dict(part=291,amount=1,mount=-5)]
    s['ticks']=[tick(.1,[op('auto',et=3)]),tick(.2)]
    scenarios['live-launcher-auto-prefer']=s
    s=copy.deepcopy(base);s['ships'][0]['inventory']=[dict(part=291,amount=0),dict(part=292,amount=2,mount=-1),dict(part=292,amount=3,mount=-3)]
    s['ticks']=[tick(.1,[op('auto',et=3)]),tick(.2),tick(3.01)]
    scenarios['live-launcher-auto-swap']=s
    s=copy.deepcopy(base);s['ships'][0]['inventory']=[dict(part=293,amount=0),dict(part=290,amount=1,mount=-1)]
    s['ticks']=[tick(.1,[op('auto',et=0),op('auto',et=0)]),tick(.2)]
    scenarios['live-launcher-depleted']=s
    def combat_base():
        s=copy.deepcopy(base);target=copy.deepcopy(s['ships'][0]);target.update(id=901,side=1,position=[0,1000,-200],parts=[])
        s['ships'].append(target);s['ships'][0]['inventory']=[dict(part=290,amount=3)]
        s['weaponTargets']=[dict(ship=900,target=901)];s['observeDamage']=True
        return s
    def controls(ship,state):return dict(id=ship,values=[0,0,0,-1],state=state)
    s=combat_base();s['ticks']=[tick(i*.05) for i in range(1,201)]
    for i,t in enumerate(s['ticks']): t['controls']=[controls(900,0x10000 if i>=20 else 0)]
    scenarios['live-missile-held-impact']=s
    s=combat_base();s['ships'][1]['position']=[75,1000,-300]
    s['ticks']=[tick(i*.05) for i in range(1,201)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x10000 if 20<=i<21 else 0)]
    scenarios['live-missile-guidance']=s
    s=combat_base();s['ships'][1]['side']=0;s['ticks']=[tick(i*.05) for i in range(1,41)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x10000 if i>=10 else 0)]
    scenarios['live-missile-lock-friendly']=s
    s=combat_base();s['ships'][1]['position']=[0,1000,-700];s['ticks']=[tick(i*.05) for i in range(1,41)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x10000 if i>=10 else 0)]
    scenarios['live-missile-lock-hidden']=s
    s=combat_base();s['ships'][0]['inventory'][0]['fraction']=0
    s['ticks']=[tick(.1),tick(.2),tick(.3),tick(1),tick(2),tick(8.5),tick(9)]
    s['ticks'][0]['armament']=[dict(op='missile',ship=900,now=0,client=True,lock=1)]
    scenarios['live-missile-client-dud']=s
    s=combat_base();s['ships'][0]['inventory']=[dict(part=292,amount=1)]
    s['ships'][1]['position']=[0,1000,1400]
    s['ticks']=[tick(i*.05) for i in range(1,141)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x20000 if i==0 else 0)]
    scenarios['live-probe-held-sight']=s
    s=combat_base();s['ships'][0]['inventory']=[dict(part=291,amount=1)]
    s['ticks']=[tick(i*.05) for i in range(1,201)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x20000 if i==0 else 0)]
    scenarios['live-mine-launcher']=s
    s=combat_base();s['ships'][1]['position']=[0,1000,-500];s['ships'][1]['inventory']=[dict(part=293,amount=1)]
    s['ticks']=[tick(i*.05) for i in range(1,111)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x10000 if i==20 else 0),controls(901,0x40000 if i==30 else 0)]
    scenarios['live-chaff-decoy']=s
    s=combat_base();s['ships'][0]['inventory']=[dict(part=295,amount=1)]
    s['ticks']=[tick(i*.05) for i in range(1,161)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x20000 if i==0 else 0)]
    scenarios['live-probe-armed']=s
    # Aleph points at -Z; launch just in front, never teleport the launcher.
    for name,part in [('live-missile-warp-bomb',296),('live-missile-warp-impact',297)]:
        s=combat_base();s['ships'][0].update(position=[8000,0,150],inventory=[dict(part=part,amount=1)])
        s['ships'][1].update(sector=1,position=[12000,0,50])
        s['weaponTargets']=[];s['ticks']=[tick(i*.05) for i in range(1,61)]
        for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x10000 if i==0 else 0)]
        s['ticks'][0]['armament']=[dict(op='target',ship=900,type=7,target=300)]
        scenarios[name]=s
    s=combat_base();s['ships'][0]['inventory']=[dict(part=290,amount=2,fraction=120),dict(part=290,amount=3,mount=-1)]
    s['ticks']=[tick(t) for t in [0,.5,1,2,3,3.0001,4,4.0002,5,6,7.1]]
    for t in s['ticks']:t['controls']=[controls(900,0x10000)]
    scenarios['live-launcher-load-boundary']=s
    s=combat_base();s['ticks']=[tick(i*.05) for i in range(1,31)]
    s['ticks'][10]['armament']=[dict(op='missile',ship=900,now=.55,client=True,lock=1),dict(op='missile',ship=900,now=.55,client=True,lock=1)]
    scenarios['live-missile-request-lock-cap']=s
    s=combat_base();s['ships'][0]['inventory']=[dict(part=292,amount=4)]
    s['ticks']=[tick(t) for t in [.1,.6,.60001,1,2]]
    s['ticks'][0]['armament']=[dict(op='dispenser',ship=900,et=3,now=.1),dict(op='dispenser',ship=900,et=3,now=.1)]
    s['ticks'][1]['armament']=[dict(op='dispenser',ship=900,et=3,now=.6)]
    s['ticks'][2]['armament']=[dict(op='dispenser',ship=900,et=3,now=.60001)]
    scenarios['live-dispenser-request-debounce']=s
    s=copy.deepcopy(scenarios['live-missile-held-impact']);s['nativePhases']=True
    scenarios['live-missile-native-phases']=s
    s=combat_base();s['ships'][0].update(side=None)
    s['ticks']=[tick(.1),tick(.5)];s['ticks'][0]['armament']=[dict(op='missile',ship=900,now=.1,client=True,lock=1)]
    scenarios['live-missile-sideless-refused']=s
    s=combat_base();s['ships'][0].update(sector=1,position=[-5000,0,160],inventory=[dict(part=298,amount=1)])
    s['weaponTargets']=[];s['ticks']=[tick(i*.05) for i in range(1,61)]
    s['ticks'][0]['armament']=[dict(op='target',ship=900,type=1,target=101)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x10000 if i==0 else 0)]
    scenarios['live-missile-station-capture']=s
    s=combat_base();s['ships'][0]['inventory']=[dict(part=299,amount=1)]
    s['ships'][1]['position']=[0,1000,-40]
    s['ticks']=[tick(i*.05) for i in range(1,21)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x10000 if i==0 else 0)]
    s['observeMissileSources']=True
    scenarios['live-missile-expiry-blast']=s
    s=combat_base();s['ships'][0]['inventory']=[dict(part=299,amount=1)]
    s['ships'][1].update(position=[0,1000,-120],inventory=[dict(part=300,amount=1)])
    s['ticks']=[tick(i*.05) for i in range(1,21)]
    for i,t in enumerate(s['ticks']):t['controls']=[controls(900,0x10000 if i==0 else 0),controls(901,0x10000 if i==0 else 0)]
    scenarios['live-missile-chain-blast']=s
    s=copy.deepcopy(scenarios['live-chaff-decoy'])
    s['ticks'][61]['objectCounter']=5464
    s['ticks'][61]['inventory']=[dict(op='mount',ship=901,part=293,amount=1,mount=0)]
    s['ticks'][61]['armament']=[dict(op='dispenser',ship=901,et=0,now=3.05)]
    scenarios['live-chaff-wire-reuse']=s
    s=copy.deepcopy(scenarios['live-missile-guidance']);s['ships'][0]['velocity']=[20,10,-5];s['ships'][1]['fraction']=.2;s['observeMissileSources']=True
    scenarios['live-missile-carrier-velocity']=s
    s=copy.deepcopy(scenarios['live-probe-held-sight']);s['ships'][0]['velocity']=[20,0,0]
    scenarios['live-probe-moving-drop']=s
    for name,position in [('live-probe-station-displace',[5000,0,-20]),('live-probe-center-preserved',[5000,0,-12]),('live-probe-warp-displace',[8000,0,-20])]:
        s=copy.deepcopy(scenarios['live-probe-held-sight']);s['ships'][0]['position']=position;s['ticks']=s['ticks'][:20];scenarios[name]=s
    capture_rows=copy.deepcopy(rows)
    for kind,row in capture_rows:
        if kind==27 and struct.unpack_from('<h',row,262)[0]==0:
            struct.pack_into('<f',row,160+4*4,2);struct.pack_into('<f',row,160+6*4,1.5)
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in capture_rows)
    (FIX/'live/launcher-capture-ga.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    s=scenarios['live-missile-station-capture'];s.update(core='live/launcher-capture-ga.igc',sideCount=3)
    attacker=copy.deepcopy(s['ships'][0]);attacker.update(id=902,side=2,position=[-4985,0,105],inventory=[dict(part=297,amount=1)])
    s['ships'].append(attacker)
    s['ticks'][0]['armament'].append(dict(op='target',ship=902,type=1,target=101))
    for i,t in enumerate(s['ticks']):t['controls'].append(controls(902,0x10000 if i==10 else 0))
    art=FIX/'live/launcher-art';art.mkdir(exist_ok=True)
    convex='2 1 1 1 1\n1\n6 24 0 0 0\n'
    vertices=[(2,0,0),(-2,0,0),(0,2,0),(0,-2,0),(0,0,2),(0,0,-2)]
    for i,v in enumerate(vertices):
        neighbors=[str(j) for j in range(6) if j!=i and j!=(i^1)]
        convex+=' '.join(map(str,v))+' 4\n'+' '.join(neighbors)+'\n'
    (art/'launcher.cvh').write_text(convex+'chaff\n-1 2 3\n0 0 1\n')
    (art/'sentry.cvh').write_text(convex+'wepemt\n-2 0 1\n0 0 1\n')
    geometry_rows=copy.deepcopy(rows)
    for kind,row in geometry_rows:
        if kind==29:row[8:22]=b'launcher\0'+bytes(5)
        if kind==25:row[24:37]=b'sentry\0'+bytes(6)
    body=b''.join(struct.pack('<hi',k,len(r))+r for k,r in geometry_rows)
    (FIX/'live/launcher-geometry.igc').write_bytes(struct.pack('<ii',1,len(body))+body)
    for case,source in [('live-chaff-emission','live-chaff-decoy'),('live-probe-emission','live-probe-armed')]:
        s=copy.deepcopy(scenarios[source]);s.update(core='live/launcher-geometry.igc',launcherArt='live/launcher-art');scenarios[case]=s
    for name,s in scenarios.items():
        # Keep setup readable and generated ticks to one input row per line.
        setup=json.dumps({k:v for k,v in s.items() if k!='ticks'},indent=2)[:-2]
        ticks=',\n'.join('    '+json.dumps(t,separators=(',',':')) for t in s['ticks'])
        (FIX/(name+'.json')).write_text(setup+',\n  "ticks": [\n'+ticks+'\n  ]\n}\n')
    return tuple(scenarios)
if __name__=='__main__':print('\n'.join(write()))
