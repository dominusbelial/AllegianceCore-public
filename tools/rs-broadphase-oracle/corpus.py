"""Synthetic public scenes only; IEEE input bits, stable seeded generation."""
import copy
import json
from pathlib import Path
import struct

def bits(v):return struct.unpack('<I',struct.pack('<f',v))[0]
def time(v):return struct.pack('>d',v).hex()
def vec(v):return list(map(bits,v))
KINDS=['other','ship','projectile','missile','probe','mine','treasure','asteroid','station']
HULL='2 3 4 5 1.25\n1\n4 12 0 0 0\n-20 -2 -2 3\n1 2 3\n2 20 -2 3\n0 2 3\n2 -2 20 3\n0 1 3\n-2 -2 -2 3\n0 1 2\n'
HULLS=[HULL,HULL.replace('2 3 4 5 1.25','0 3 4 5 1.25'),HULL.replace('2 3 4 5 1.25','-2 3 4 5 1.25'),'3 4 5 6 2\n0\n',HULL.replace('1\n4 12','2\n4 12')+HULL.split('\n',2)[2]]
def collider(id,kind='ship',position=(0,0,0),velocity=(0,0,0),radius=1,**kw):
    return dict(id=id,kind=kind,position=vec(position),velocity=vec(velocity),radius=bits(radius),**kw)
def body(id,kind='ship',position=(0,0,0),velocity=(0,0,0),size=2,**kw):
    return dict(id=id,kind=kind,position=vec(position),velocity=vec(velocity),size=bits(size),**kw)
def direct(cs,filter='all',dt=.05,**kw):return dict(colliders=cs,filter=filter,dt=bits(dt),**kw)
def formation(models,rocks=None,stations=None,**kw):
    return dict(models=models,rocks=rocks or [],stations=stations or [],passes=['combat','asteroid','ship','station','native'],dt=bits(.05),**kw)

def scripts():
    out={}
    steps=[direct([]),direct([collider(9)]),direct([collider(1),collider(2)]),
        direct([collider(1),collider(2,position=(2,0,0))]),
        direct([collider(1),collider(2,position=(0,2,0))]),
        direct([collider(1),collider(2,position=(0,0,2))]),
        direct([collider(1),collider(2,position=(struct.unpack('<f',struct.pack('<I',bits(2)-1))[0],0,0))]),
        direct([collider(1,position=(-100,0,0),velocity=(4000,0,0)),collider(2,position=(100,0,0),velocity=(-4000,0,0))]),
        direct([collider(1,position=(0,-100,0),velocity=(0,4000,0)),collider(2,position=(0,100,0),velocity=(0,-4000,0))]),
        direct([collider(1,position=(0,0,-100),velocity=(0,0,4000)),collider(2,position=(0,0,100),velocity=(0,0,-4000))]),
        direct([collider(1,position=(-0.,0.,-0.),velocity=(-0.,-0.,0.)),collider(2,position=(0.,-0.,0.))],dt=0),
        direct([collider(1,velocity=(10,-20,30)),collider(2,static=True,velocity=(float('inf'),float('nan'),float('-inf')))],dt=-.05),
        direct([collider(1,velocity=(1,2,3)),collider(2)],dt=1,start=bits(.75)),
        direct([collider(1,position=(1e-38,-1e-38,0),velocity=(1e-38,1e-38,-1e-38),radius=1e-39),collider(2,radius=0)],dt=1e-10)]
    for static in [False,True]:
        steps.append(direct([collider(1,position=(-0.,-0.,-0.),velocity=(0.,-0.,-0.),radius=0,static=static),collider(2,position=(0.,0.,0.),radius=0)],dt=0))
    out['boundaries']=dict(mode='colliders',hulls=HULLS,steps=steps)
    cs=[collider(100+i,k) for i,k in enumerate(KINDS)]
    steps=[direct(copy.deepcopy(cs),f) for f in ['all','combat','asteroid','station','native']]
    steps.append(direct([collider(1,'ship',category=1,mask=2),collider(2,'projectile',category=2,mask=1),collider(3,'probe',category=4,mask=65535),collider(4,'other',category=0,mask=0)],'masks'))
    steps.append(direct([collider(1,KINDS[i%9],position=(i*.1,0,0),category=1<<(i%8),mask=(i*31)&255) for i in range(24)],'masks'))
    out['categories']=dict(mode='colliders',hulls=HULLS,steps=steps)
    steps=[]
    for n in list(range(2,21))+[40,1023,1024,1025,2000]:
        # Exact crossover and one below/above. The tail moves the probe while
        # keeping crowded members at the same coordinate.
        for crowded in sorted(set([max(0,(n*3+3)//4-1),(n*3+3)//4,min(n,(n*3+3)//4+1)])) if n<=40 else [0]:
            cs=[collider(n-i,position=((0 if i<crowded else (i-crowded+1)*10),0,0)) for i in range(n)]
            steps.append(direct(cs))
    # Equal-spread ties select X then Y; also explicit Y/Z maxima.
    for axis in range(3):
        for reverse in [False,True]:
            cs=[collider(10-i,position=tuple(((-1 if reverse else 1)*i*1.7 if k==axis else 0) for k in range(3))) for i in range(6)]
            steps.append(direct(cs))
    out['switch-and-order']=dict(mode='colliders',hulls=HULLS,steps=steps)
    steps=[]
    for hi in range(len(HULLS)):
        for shape in [None,-4,-3,-2,-1,0,127]:
            cs=[collider(1,hull=hi,radius=3),collider(2,position=(1,1,1))]
            if shape is not None:cs[0]['shape']=shape
            steps.append(direct(cs))
    for shape in [-4,-3,-2,-1]:steps.append(direct([collider(1,fallback=shape),collider(2)]))
    out['hull-bounds']=dict(mode='colliders',hulls=HULLS,steps=steps)
    models=[body(i+1,k,position=(i*1000,0,0),velocity=(i*.25,0,0),hull=i%len(HULLS)) for i,k in enumerate(KINDS)]
    # Unsupported model kinds are ignored; static targets live in separate lists.
    rocks=[body(30,'asteroid',position=(10000,0,0),size=10,hull=0),body(31,'asteroid',size=4,validPosition=False)]
    stations=[body(40,'station',position=(12000,0,0),size=20,hull=4),body(41,'station',size=12,validPosition=False)]
    steps=[formation([]),formation([body(1)]),formation(models,rocks,stations)]
    for flag in ['dead','docked','parent','mission','inSector','member','rescue']:
        ms=copy.deepcopy(models)
        for b in ms:
            if b['kind']=='ship' or flag in ['dead','member']:b[flag]=flag not in ['mission','inSector','member']
        rs=copy.deepcopy(rocks);sts=copy.deepcopy(stations)
        if flag=='dead':
            for b in rs+sts:b['dead']=True
        steps.append(formation(ms,rs,sts))
    steps.append(formation([body(1,velocity=(0,0,0)),body(2,velocity=(-0.,0,0))],rocks,stations))
    steps.append(formation([body(1,velocity=(1,2,3)),body(2,velocity=(1,2,3)),body(3,'other')],rocks,stations))
    steps.append(formation([body(1,velocity=(float('nan'),0,0)),body(2,velocity=(0,0,0))],rocks,stations))
    steps.append(formation([body(1,velocity=(10,20,-30),movementStart=time(.04),hull=0,cachedHull=4),body(2,'projectile',velocity=(-60,0,0),movementStart=time(.025))],rocks,stations,nativeTime=time(.02)))
    steps.append(formation([body(1,velocity=(2,0,0),movementStart=time(-1)),body(2,'missile',velocity=(1,0,0),movementStart=time(.1))],rocks,stations,nativeTime=time(.05)))
    # Real ordered remove/add operations on the actual C# sector.
    for ops in [[],[dict(op='remove',id=2)],[dict(op='remove',id=2),dict(op='add',id=2)],
                [dict(op='remove',id=1),dict(op='add',id=1),dict(op='remove',id=3),dict(op='add',id=3)]]:
        steps.append(formation([body(1),body(2,'projectile'),body(3,velocity=(1,0,0)),body(4,'probe')],rocks,stations,ops=ops))
    # Duplicate logical references must remain distinct registration entries.
    steps.append(formation([body(1),body(2,'projectile'),body(1,duplicate=1)],rocks,stations))
    for models_zero in [[],[body(1)]]:
        boundary=formation(models_zero);boundary['dt']=bits(0);steps.append(boundary)
    out['formation']=dict(mode='formation',hulls=HULLS,steps=steps)
    # Deliberately C#-admissible pathological inputs: retain rather than repair
    # any sparse-vs-full-predicate mismatch; check.py reports each separately.
    steps=[]
    for component in range(3):
        for raw in [0x7fc00000,0xffc00000,0x7f800000,0xff800000]:
            cs=[collider(i+1,position=(i*20,0,0)) for i in range(5)]
            cs[0]['position'][component]=raw
            steps.append(direct(cs))
    for radius in [0,-1,float('inf'),float('nan')]:
        steps.append(direct([collider(1,radius=radius),collider(2,position=(0,0,0)),collider(3,position=(20,0,0))]))
    steps.append(direct([collider(1,velocity=(float('inf'),0,0)),collider(2)],dt=0))
    steps.append(direct([collider(1,velocity=(1,2,3)),collider(2)],dt=float('inf')))
    steps.append(direct([collider(1),collider(2)],dt=float('nan')))
    for raw in [0x7fc12345,0xffc98765,0x7f812345,0xff898765]:
        for field in ['position','velocity','radius']:
            cs=[collider(1),collider(2),collider(3,position=(20,0,0))]
            if field=='radius':cs[0][field]=raw
            else:cs[0][field][0]=raw
            steps.append(direct(cs))
    for raw in [0x7fc12345,0xffc98765,0x7f812345,0xff898765]:
        cs=[collider(1),collider(2)]
        cs[0]['position'][0]=raw;cs[0]['velocity'][0]=0xffc24680;cs[0]['radius']=0x7fc54321
        steps.append(direct(cs))
    steps.append(direct([collider(1),collider(2)],dt=float('nan'),start=0xffc24680))
    out['nonfinite-policy']=dict(mode='colliders',hulls=HULLS,steps=steps)
    return out

def random_scene(seed,count):
    state=seed
    def draw():
        nonlocal state
        state^=(state<<13)&0xffffffff;state^=state>>17;state^=(state<<5)&0xffffffff;state&=0xffffffff
        return state
    steps=[]
    for step in range(count):
        n=draw()%101;cs=[];dense=step%4==0
        for i in range(n):
            p=[((draw()%20001)-10000)/(10000 if dense else 7) for _ in range(3)]
            v=[((draw()%20001)-10000)/3 for _ in range(3)]
            cs.append(collider(draw(),KINDS[draw()%len(KINDS)],position=p,velocity=v,radius=(draw()%201)/10,
                static=draw()%5==0,mask=draw()%256))
        steps.append(direct(cs,['all','combat','asteroid','station','native','masks'][draw()%6],dt=[0,.05,-.05,.25,1][draw()%5]))
    return dict(mode='colliders',hulls=HULLS,steps=steps)

def benchmark(n,dense):
    cs=[collider(i+1,KINDS[1+i%8],position=((i%5)*.01 if dense else i*1.5,0,0),velocity=(.5,0,0)) for i in range(n)]
    return dict(mode='colliders',hulls=[],steps=[direct(cs,'all')])
