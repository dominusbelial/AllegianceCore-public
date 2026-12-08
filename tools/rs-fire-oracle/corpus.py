"""Public synthetic fights; live reuses every H36 clock/control, no private world."""
import copy
import importlib.util
import json
from pathlib import Path
import struct
ROOT=Path(__file__).resolve().parents[2]
# Read-only use of the established synthetic row builders (never manifest pins).
spec=importlib.util.spec_from_file_location('equipment_corpus',ROOT/'tools/rs-equipment-oracle/corpus.py')
eq=importlib.util.module_from_spec(spec);spec.loader.exec_module(eq)
bits=eq.bits
time=eq.time

def put(b,off,value,fmt='f'):struct.pack_into('<'+fmt,b,off,value)
def hull(i=0,hp=100,length=10):
    b=bytearray.fromhex(eq.hull(hull_id=509+i,max_weapons=2,max_fixed=2,fixed_pattern=(True,True)))
    put(b,424,length);put(b,452,hp);b[458]=1
    # Unique synthetic model names drive the production muzzle cache.
    b[8:22]=('synthetic'+str(i)).encode().ljust(14,b'\0')
    return b.hex()
def weapon(i=101,dispersion=0,ammo=1,energy=1,burst=.125,projectile=77):
    b=bytearray.fromhex(eq.part('weapon',i,dtime_burst=burst,energy_per_shot=energy,c_ammo_per_shot=ammo,projectile_type_id=projectile))
    put(b,408,dispersion);return b.hex()
def projectile(i=77,power=12,blast=0,blast_radius=30,speed=900,lifespan=2,radius=1,damage=1,absolute=False):
    b=bytearray.fromhex(eq.projectile(i,speed,lifespan,power))
    for off,v in [(16,radius),(56,blast),(60,blast_radius)]:put(b,off,v)
    b[74]=damage;b[75]=int(absolute);return b.hex()
def ship(i,position=(0,0,0),velocity=(0,0,0),weapons=(),shield=False,hp=100,side=None,**kw):
    parts=[dict(part=w,amount=1,mount=k,fraction=240) for k,w in enumerate(weapons)]
    if shield:parts.append(dict(part=eq.part('shield',103,rate_regen=.45,max_strength=80),amount=1,mount=0,fraction=240))
    return dict(id=900+i,hull=hull(i,hp),pose=eq.pose(*position,*velocity),parts=parts,side=i%3 if side is None else side,
                muzzles=[[bits(v) for v in (2+k,0,-3)] for k in range(2)],fraction=bits(1),shield=bits(.8 if shield else 0),**kw)
def core():
    b=eq.constants()
    put(b,5*4,.1)
    for i in range(20):
        for j in range(20):put(b,160+(i*20+j)*4, .5 if j==3 else (1.5 if j==1 else 1.0))
    return b.hex()
def base(ships,rounds=None):
    return dict(seed=410041,constants=core(),ga=[bits(1)]*25,projectiles=rounds or [projectile()],ships=ships,steps=[])
def cmd(mode,now=1000,**kw):return dict(mode=mode,now=time(now),**kw)
def smoke():
    s=base([ship(0,weapons=[weapon(dispersion=.05)]),ship(1,position=(2,0,-35),shield=True)])
    s['steps']=[cmd('fire',1000.25,ship=0,state=32768),cmd('collide',1000.25,dt=bits(.05)),cmd('flight',1002.5),cmd('flight',1002.6)]
    return s
def damage():
    s=base([ship(0,shield=True),ship(1),ship(2)])
    steps=[]
    for amount in [0,5,20,30,-5,-100,400,5]:steps.append(cmd('hit',1000.1,ship=0,launcher=1,type=1,amount=bits(amount)))
    steps += [cmd('set',ship=0,fraction=bits(1),shield=bits(.8)),cmd('hit',1000.2,ship=0,launcher=1,type=1,amount=bits(30)),
              cmd('hit',1000.3,ship=0,launcher=2,type=1,amount=bits(20)),cmd('hit',1000.4,ship=0,launcher=None,type=1,amount=bits(500))]
    s['steps']=steps;return s
def boundaries():
    s=base([ship(0,weapons=[weapon(101,.1,ammo=2),weapon(102,0,ammo=0,energy=3,burst=.2)],ammo=5),ship(1,position=(20,0,-200),velocity=(2,1,1),shield=True)])
    s['steps']=[cmd('fire',t,ship=0,state=32768,target=1) for t in [1000.125,1000.1250000001,1000.25,1000.5,1001,1002,1003]]
    s['steps'] += [cmd('set',ship=0,energy=bits(0),ammo=0),cmd('fire',1004,ship=0,state=0),cmd('flight',1006),cmd('flight',1006.1)]
    return s
def moving():
    s=base([ship(0,position=(0,0,0),velocity=(5,1,-10),weapons=[weapon(dispersion=.01)]),ship(1,position=(2,0,-100),velocity=(5,1,-10),shield=True)])
    prev=1000
    for i in range(80):
        now=1000+(i+1)*.05;s['steps'].append(cmd('tick',now,previous=time(prev),controls=[dict(ship=0,state=32768,values=[bits(0)]*3+[bits(-1)])]));prev=now
    return s
def blast():
    s=base([ship(0,position=(0,0,0),weapons=[weapon(projectile=78)]),ship(1,position=(2,0,-25),shield=True),ship(2,position=(6,0,-25))], [projectile(78,power=5,blast=90,blast_radius=40,lifespan=.3)])
    s['steps']=[cmd('fire',1000.25,ship=0,state=32768,target=1),cmd('collide',1000.25,dt=bits(.1)),cmd('blast',1000.5,type=1,amount=bits(40),radius=bits(50),position=[bits(v) for v in (0,0,0)],launcher=None),cmd('flight',1001),cmd('flight',1001.01)]
    return s
def simultaneous():
    s=base([ship(0,position=(0,0,0)),ship(1,position=(5,0,0)),ship(2,position=(10,0,0))])
    s['steps']=[cmd('blast',1000.5,type=1,amount=bits(300),radius=bits(30),position=[0,0,0],launcher=None)]
    return s
def repair():
    s=base([ship(0,weapons=[weapon()],side=0),ship(1,position=(2,0,-25),side=0)], [projectile(power=-20)])
    b=bytearray.fromhex(s['ships'][1]['hull']);put(b,494,0x200,'h');s['ships'][1]['hull']=b.hex();s['ships'][0]['experience']=bits(3)
    s['steps']=[cmd('set',ship=1,fraction=bits(.25)),cmd('fire',1000.25,ship=0,state=32768),cmd('collide',1000.25,dt=bits(.1)),cmd('hit',1000.3,ship=1,launcher=0,type=1,amount=bits(-100))]
    return s
def decay():
    s=base([ship(i) for i in range(22)]);s['friendlyFire']=True
    s['steps']=[cmd('hit',1000,ship=0,launcher=i,type=1,amount=bits((i%3+1)*.5)) for i in range(1,22)]
    s['steps'] += [cmd('clock',now=t) for t in [1005,1100,1100,1100,1100,1100,1100,1100,1100]]
    s['steps'] += [cmd('hit',1101,ship=0,launcher=1,type=1,amount=bits(1000))];return s
def revive():
    s=base([ship(0,revive=True,removeOnKill=2),ship(1),ship(2)])
    s['steps']=[cmd('blast',1000.5,type=1,amount=bits(300),radius=bits(30),position=[0,0,0],launcher=None)];return s
def live():
    src=json.loads((ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json').read_text())
    ships=[]
    for k,m in enumerate(src['models']):
        x=ship(k,weapons=[weapon(101+k*2,.015,energy=.1,ammo=0)],shield=True,hp=10000)
        x['pose']=m['initial'];ships.append(x)
    s=base(ships,[projectile(power=4,lifespan=1)]);s['contacts']=True
    controls={k:([bits(1),0,0,bits(1)],0) for k in range(len(ships))};now=1000
    for t in src['ticks']:
        previous=now;now+=struct.unpack('>d',bytes.fromhex(t['dt']))[0]
        for c in t['controls']:
            k=next(i for i,m in enumerate(src['models']) if m['id']==c['id']);controls[k]=(c['values'],c['state'])
        s['steps'].append(cmd('tick',now,previous=time(previous),controls=[dict(ship=k,values=v,state=st) for k,(v,st) in controls.items()]))
    return s
def environment():
    s=base([ship(0,position=(20,0,0),shield=True),ship(1,position=(0,0,0))])
    b=bytearray.fromhex(s['constants'])
    for off,v in [(0,1),(4,10),(8,1)]:put(b,off,v)
    s['constants']=b.hex()
    s['steps']=[cmd('bounds',1000.5,ship=0,dt=bits(1)),cmd('set',ship=0,position=[bits(1000),0,0]),cmd('bounds',1001,ship=0,dt=bits(1)),cmd('bounds',1002,ship=0,dt=bits(1))]
    return s
def static_targets():
    s=base([ship(0),ship(1)])
    for kind in ['station','asteroid']:
        s['steps'] += [cmd(kind,type=1,amount=bits(v)) for v in [0,20,50,-10,200,200,-100,200]]
    return s
def modifiers():
    s=base([ship(0,weapons=[weapon(101,.07,energy=1,ammo=2)],experience=bits(3)),ship(1,position=(2,0,-80),shield=True)])
    s['ga'][14]=bits(1.2);s['ga'][15]=bits(.75);s['ga'][21]=bits(1.3);s['ga'][8]=bits(.8);s['ga'][9]=bits(1.1)
    s['steps']=[cmd('fire',1000.4,ship=0,state=32768),cmd('collide',1000.4,dt=bits(.2)),cmd('hit',1000.5,ship=1,type=1,amount=bits(20),launcher=0)]
    return s
def turret():
    s=base([ship(0,weapons=[weapon(101,.02,energy=1,ammo=0)]),ship(1,position=(0,100,0),velocity=(1,2,0)),ship(2)])
    b=bytearray.fromhex(s['ships'][0]['hull']);b[451]=0;b[568]=0;s['ships'][0]['hull']=b.hex()
    s['ships'][0]['pose'][6:15]=[bits(v) for v in [0,0,-1,0,1,0,1,0,0]]
    s['ships'][2]['pose'][6:15]=[bits(v) for v in [1,0,0,0,0,1,0,-1,0]]
    s['projectiles']=[projectile(blast=10,speed=200,lifespan=2)]
    s['steps']=[cmd('gunner',ship=0,gunner=2,state=32768,target=1),cmd('fire',1000.4,ship=0,state=0),cmd('collide',1000.4,dt=bits(.5))]
    return s
def point_blank():
    s=base([ship(0,weapons=[weapon(energy=1,ammo=0)]),ship(1,position=(2,0,-3))])
    s['steps']=[cmd('fire',1000.25,ship=0,state=32768),cmd('collide',1000.25,dt=bits(.05))];return s
def max_range():
    s=base([ship(0,weapons=[weapon(dispersion=0)]),ship(1,position=(2,0,-190))],[projectile(lifespan=.2)])
    s['steps']=[cmd('fire',1000.25,ship=0,state=32768),cmd('flight',1000.45),cmd('collide',1000.45,dt=bits(.01)),cmd('flight',1000.46)]
    return s
def burnout():
    s=base([ship(0,velocity=(5,0,-2),weapons=[weapon()]),ship(1,position=(3,0,-10),shield=True)], [projectile(blast=10,blast_radius=30,lifespan=.3,speed=20)])
    s['ga'][21]=bits(1.3)
    s['steps']=[cmd('fire',1000.25,ship=0,state=32768),cmd('flight',1000.5),cmd('flight',1000.6),cmd('flight',1000.7)]
    return s
def lifepod_credit():
    s=base([ship(0),ship(1),ship(2)])
    b=bytearray.fromhex(s['ships'][0]['hull']);put(b,494,4,'h');s['ships'][0]['hull']=b.hex()
    s['steps']=[cmd('hit',1000.1,ship=0,launcher=1,type=1,amount=bits(20)),cmd('hit',1000.2,ship=0,launcher=2,type=1,amount=bits(60))]
    return s
def credit_edges():
    s=base([ship(0,side=0)]+[ship(i,side=2 if i==2 else 1,player=i!=3) for i in range(1,6)])
    s['friendlyFire']=True;s['allies']=[[0,2]]
    s['steps']=[cmd('hit',1000.1,ship=0,launcher=i,type=1,amount=bits(amount)) for i,amount in [(1,20),(2,15),(3,14),(4,13),(5,1)]]
    s['steps'] += [cmd('missionLeave',ship=4),cmd('hit',1000.2,ship=0,launcher=None,type=1,amount=bits(200))]
    return s
def crowding():
    s=base([ship(0,shield=True),ship(1)])
    s['crowding']=bits(.125);s['ships'][0]['parts'][0]['fraction']=120
    previous=1000
    for i in range(8):
        now=1000+.1*(i+1);s['steps'].append(cmd('tick',now,previous=time(previous),controls=[]));previous=now
    return s
def reload_cycle():
    a=ship(0,weapons=[weapon()],ammo=2)
    a['parts'].append(dict(part=eq.part('pack',106,pack_type=0),amount=50,mount=-1,fraction=240))
    s=base([a,ship(1,position=(0,0,-35),shield=True)])
    s['steps']=[cmd('fire',1000.5,ship=0,state=32768),cmd('tick',1000.6,previous=time(1000),controls=[]),cmd('tick',1002.6,previous=time(1000.6),controls=[])]
    return s
def simultaneous_credit():
    s=base([ship(0,side=0),ship(1,position=(1,0,0),side=1),ship(2,position=(2,0,0),side=2),ship(3,position=(3,0,0),side=1)])
    s['steps']=[cmd('blast',1000.5,type=1,amount=bits(70),radius=bits(30),position=[0,0,0],launcher=0)]
    return s
def suites():return [(f.__name__,f()) for f in [smoke,damage,boundaries,moving,blast,simultaneous,repair,decay,revive,environment,static_targets,modifiers,turret,point_blank,max_range,burnout,lifepod_credit,credit_edges,crowding,reload_cycle,simultaneous_credit,live]]
if __name__=='__main__':
    out=ROOT/'.scratch/rs-h41';out.mkdir(parents=True,exist_ok=True)
    for name,s in suites():(out/(name+'.json')).write_text(json.dumps(s,separators=(',',':'))+'\n')
