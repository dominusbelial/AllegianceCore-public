"""Sanitized synthetic contact scenes. IEEE words are serialized as integers."""
import copy, random, struct

def bits(x):return struct.unpack('<I',struct.pack('<f',x))[0]
def vec(v):return list(map(bits,v))
def time(x):return struct.pack('>d',x).hex()
def body(id,p=(0,0,0),v=(0,0,0),r=1,kind='ship',mass=100,**kw):
    return dict(id=id,kind=kind,position=vec(p),velocity=vec(v),radius=bits(r),mass=bits(mass),hp=bits(1000),side=0,**kw)
def scene(name,*b,dt=1,native=True,**kw):return dict(name=name,bodies=list(b),dt=bits(dt),native=native,**kw)
def poly(vertices,center=(0,0,0)):
    n=len(vertices);return f'{n} {n*(n-1)} '+' '.join(map(str,center))+'\n'+''.join(' '.join(map(str,v))+f' {n-1}\n'+' '.join(str(j) for j in range(n) if j!=i)+'\n' for i,v in enumerate(vertices))
CUBE=[(x,y,z) for x in [-1,1] for y in [-1,1] for z in [-1,1]]
HULLS=['2 1 1 1 1\n1\n'+poly(CUBE),'2 1 1 1 1\n1\n'+poly([(-1,-1,-1),(1,1,-1),(1,-1,1),(-1,1,1)]),'4 3 1 .5 1.25\n2\n'+poly([(x-1,y,z) for x,y,z in CUBE],(-1,0,0))+poly([(x+1,y,z) for x,y,z in CUBE],(1,0,0))]
def scripts():
    cases=[]
    base=[scene('ship-asteroid',body(90,(-3,0,0),(4,0,0)),body(2,kind='asteroid')),
          scene('ship-station',body(90,(-3,0,0),(4,0,0)),body(2,kind='station')),
          scene('ship-ship',body(90,(-3,0,0),(4,0,0),mass=10),body(2,mass=30)),
          scene('zero-masses',body(90,(-3,0,0),(4,0,0),mass=0),body(2,mass=0)),
          scene('pair-order-tie',body(90,(-3,0,0),(4,0,0)),body(2),body(1,(3,0,0),(-4,0,0))),
          scene('wall-then-third',body(90,(-4,0,0),(8,0,0)),body(2,(-6,0,0)),body(1,kind='asteroid')),
          scene('simultaneous-end',body(90,(-3,0,0),(4,0,0)),body(2),body(1,(3,0,0),(-4,0,0)),dt=.25),
          scene('tick-end-redetection',body(90,(6,8,0),(-3,-4,0),r=2.5),body(2,r=2.5),body(1,(-4,0,0),r=2.5,kind='station'),dt=1),
          scene('resting',body(90,(.5,0,0)),body(2,kind='asteroid')),
          scene('outgoing',body(90,(.5,0,0),(1,0,0)),body(2,kind='asteroid')),
          scene('coincident',body(90,v=(1,0,0)),body(2,kind='asteroid'))]
    for native in [False,True]:
        for s in base:
            s=copy.deepcopy(s);s['native']=native;cases.append(s)
        for v in [-1e-44,-1e-20,-0.,0.,1e-20,1e-44]:
            cases.append(scene('debounce-projection',body(90,(.5,0,0),(v,0,0)),body(2,kind='asteroid'),native=native,dt=.05))
        for word in [0,0x80000000,0x7fc12345,0xffc23456,0x7fa12345,0xffa23456]:
            a=body(90,p=(.5,.2,-.3));a['velocity']=[word,word,word]
            cases.append(scene('velocity-bits',a,body(2,kind='asteroid'),native=native,dt=.05))
        for m1,m2 in [(0x80000000,0),(0x7fc12345,0xffc23456),(0x7fa12345,0xffa23456),(0x7f800000,0x7f800000)]:
            a=body(90,p=(-3,0,0),v=(4,0,0));b=body(2);a['mass']=m1;b['mass']=m2
            cases.append(scene('mass-bits',a,b,native=native,dt=.5))
        for born in [.5-2**-25,.5,.5+2**-24,1,1+2**-22]:
            cases.append(scene('newborn-boundary',body(90,(-1,0,0),(4,0,0),movementStart=time(born)),body(2,kind='asteroid'),native=native))
        for h in range(3):
            for static in ['ship','asteroid','station']:
                cases.append(scene('cvh-'+static,body(90,(-3,.2,.3),(4,-.1,-.2),hull=h),body(2,kind=static,hull=h),native=native,dt=.5))
    rng=random.Random(390039)
    randoms=[]
    for i in range(256):
        n=rng.randrange(2,6);b=[]
        for j in range(n):
            kind='ship' if j<2 else rng.choice(['ship','asteroid','station']);kw={}
            if i%3==0:kw['hull']=rng.randrange(3)
            b.append(body(100-j,p=[rng.uniform(-4,4) for _ in range(3)],v=[rng.uniform(-8,8) for _ in range(3)] if kind=='ship' else (0,0,0),mass=rng.uniform(1,200),kind=kind,**kw))
        b.sort(key=lambda b: {'ship':0,'asteroid':1,'station':2}[b['kind']])
        randoms.append(scene('seeded',*b,dt=rng.choice([.001,.05,.5]),native=i%2==0))
    return dict(separation=separation(),boundaries=dict(mode='contacts',hulls=HULLS,steps=cases),random=dict(mode='contacts',hulls=HULLS,steps=randoms))

def separation():
    steps=[]
    for h in [None,0,1,2]:
        for shape in [-4,-3,-2,0]:
            if shape==-2 and h is None:continue
            ha=shape if shape<0 or h is not None else -3
            for equal in [False,True]:
                for p in [(0,0,0),(.25,.5,.75),(2,.2,-.1)]:
                    a=body(1,p=p,v=(-.5,.1,.2));b=body(2,v=(.1,-.2,.3))
                    if h is not None:a['hull']=h;b['hull']=h
                    a['shape']=ha;b['shape']=ha
                    steps.append(dict(a=a,b=b,ha=ha,hb=ha,equal=equal,dt=bits(.1)))
    for word in [0,0x80000000,0x7fc12345,0xffc23456,0x7fa12345,0xffa23456,0x7f800000,0xff800000]:
        for member in ['position','velocity']:
            a=body(1,p=(.2,.3,.4),v=(.5,.6,.7));b=body(2)
            a[member]=[word,word,word]
            steps.append(dict(a=a,b=b,ha=-3,hb=-3,equal=True,dt=bits(.1)))
    for raw in [[0x7fa12345,0xffa23456,0x7fc34567],[0xffc12345,0x7fc23456,0xffc34567]]:
        a=body(1,p=(.2,.3,.4),v=(.5,.6,.7));b=body(2);a['position']=raw;b['velocity']=raw
        steps.append(dict(a=a,b=b,ha=-3,hb=-3,equal=True,dt=bits(.1)))
    for h in range(3):
        a=body(1,p=(.2,.3,.4),v=(.5,.6,.7),hull=h);b=body(2,hull=h)
        a['orientation']=vec((0,1,0,-1,0,0,0,0,1));b['orientation']=vec((0,0,-1,0,1,0,1,0,0))
        steps.append(dict(a=a,b=b,ha=0,hb=0,equal=True,dt=bits(.1)))
    return dict(mode='separate',hulls=HULLS,steps=steps)
