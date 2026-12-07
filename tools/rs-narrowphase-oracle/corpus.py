"""Public synthetic geometry and reproducible IEEE-bit scenes only."""
import random
import struct

def bits(x):return struct.unpack('<I',struct.pack('<f',x))[0]
def vec(x):return list(map(bits,x))
def collider(id,position=(0,0,0),velocity=(0,0,0),radius=2,**kw):
    return dict(id=id,kind='ship',position=vec(position),velocity=vec(velocity),radius=bits(radius),**kw)
def step(*c,dt=.05,label='all'):return dict(colliders=list(c),dt=bits(dt),filter=label)
def poly(vertices,center=(0,0,0)):
    n=len(vertices)
    return f'{n} {n*(n-1)} '+ ' '.join(map(str,center))+'\n'+''.join(' '.join(map(str,v))+f' {n-1}\n'+' '.join(str(j) for j in range(n) if j!=i)+'\n' for i,v in enumerate(vertices))
CUBE=[(x,y,z) for x in [-1,1] for y in [-1,1] for z in [-1,1]]
TETRA=[(-1,-1,-1),(1,1,-1),(1,-1,1),(-1,1,1)]
HULLS=['2 1 1 1 1\n1\n'+poly(CUBE), '2 1 1 1 1\n1\n'+poly(TETRA),
       '4 3 1 .5 1.25\n2\n'+poly([(x-1,y,z) for x,y,z in CUBE],(-1,0,0))+poly([(x+1,y,z) for x,y,z in CUBE],(1,0,0)),
       '2 1 1 1 1\n2\n'+poly(CUBE)+poly(CUBE)]
def scripts():
    cases=[]
    for name,p,v in [('face',(4,0,0),(-10,0,0)),('edge',(3,3,0),(-10,-10,0)),('corner',(3,3,3),(-10,-10,-10)),('deep',(.01,.02,.03),(0,0,0)),('shallow',(1.99999,0,0),(-.001,0,0)),('coincident',(0,0,0),(0,0,0)),('grazing',(4,2,0),(-20,0,0)),('miss',(4,2.00001,0),(-20,0,0))]:
        for h in range(len(HULLS)):
            for ha,hb in [(None,None),(h,None),(None,h),(h,h)]:
                a=collider(90,position=p,velocity=v);b=collider(2)
                if ha is not None:a['hull']=ha
                if hb is not None:b['hull']=hb
                cases.append(step(a,b,dt=.5))
    for dt in [0,-0.,1e-8,.05,1]:
        for h in range(len(HULLS)):
            for shape in [-4,-3,-2,None]:
                a=collider(1,position=(1,.1,.2),velocity=(-0.,0.,-0.),hull=h);b=collider(2,position=(-0.,0.,-0.))
                if shape is not None:a['shape']=shape
                cases.append(step(a,b,dt=dt))
    # Native sphere tolerance, strict tangency and small/large scale boundaries.
    for radius in [0,1e-20,1e-6,1,10000,1e18]:
        for dt in [0,.05]:
            cases.append(step(collider(1,radius=radius),collider(2,position=(radius*1.9,0,0),radius=radius),dt=dt))
    for t in [.05,.05+1/128,.05+1/128+1e-6]:
        cases.append(step(collider(1,position=(-4-100*t,0,0),velocity=(100,0,0)),collider(2)))
    # Missing-hull fallback, point and signed-zero contracts.
    for raw in [0x00000000,0x80000000,0x7fc00000,0xffc00001,0x7fa00001,0x7f800000,0xff800000]:
        a=collider(1);a['velocity'][0]=raw;cases.append(step(a,collider(2)))
    for raw in [[0x7fa12345,0xffa23456,0x7fc34567],[0xffc12345,0x7fc23456,0xffc34567]]:
        a=collider(1);a['velocity']=raw;cases.append(step(a,collider(2)))
    # Exact swept-sphere discriminant zero at t=1, using the 3-4-5 triangle.
    # Both swept AABBs overlap strictly; a stationary axis tangent would be
    # correctly filtered by H37 before narrowphase.
    cases.append(step(collider(1,position=(7,1,0),velocity=(-4,3,0),radius=2.5),collider(2,radius=2.5),dt=2))
    for y in [3-1e-6,3,3+1e-6]:
        cases.append(step(collider(1,position=(4,y,0),velocity=(-10,0,0)),collider(2,hull=0),dt=1))
    boundaries=dict(mode='colliders',hulls=HULLS,steps=cases)
    caches=[]
    for n,groups in [(40,1),(40,2),(40,21),(303,301)]:
        c=[collider(i+1,hull=(i%groups)%4,position=((i%groups)*(3 if groups>256 else .0001),0,0)) for i in range(n)]
        caches.append(step(*c))
    # +0/-0 and distinct hull reference identities; original identities must
    # still scatter separately.
    c=[collider(i+1,hull=i%4) for i in range(24)]
    for i in range(4,24,2):c[i]['velocity'][0]=0x80000000
    caches.append(step(*c))
    return dict(boundaries=boundaries,cache=dict(mode='colliders',hulls=HULLS,steps=caches),random=random_scenes(),simplex=simplex_scenes())
def random_scenes(seed=380038,count=1200):
    rng=random.Random(seed);steps=[]
    for i in range(count):
        n=rng.randrange(2,9);c=[]
        for j in range(n):
            scale=rng.choice([.001,1,100,10000]) if i%3==0 else 1
            p=[rng.uniform(-3,3)*scale for _ in range(3)]
            v=[rng.uniform(-20,20)*scale for _ in range(3)]
            kw={} if i%4==0 else dict(hull=rng.randrange(4))
            if i%7==0:kw['shape']=-2
            # Exact orthogonal non-identity frames; no trig/library uncertainty.
            if i%5==0:kw['orientation']=vec((0,1,0,-1,0,0,0,0,1))
            c.append(collider(100-j,position=p,velocity=v,radius=2*scale,**kw))
        steps.append(step(*c,dt=rng.choice([0,.001,.05,.5])))
    return dict(mode='colliders',hulls=HULLS,steps=steps)

def simplex_scenes():
    rng=random.Random(380039);steps=[]
    for n in range(1,5):
        for _ in range(500):
            scale=rng.choice([1e-10,.001,1,10000,1e10])
            steps.append(dict(points=[vec([rng.uniform(-2,2)*scale for _ in range(3)]) for _ in range(n)]))
        for p in [[(0,0,0)]*n,[(1,0,0)]*n,[(i-1,0,0) for i in range(n)],[(i%2,i//2,0) for i in range(n)]]:
            steps.append(dict(points=list(map(vec,p))))
    for raw in [0,0x80000000,0x7fc00001,0xffc12345,0x7fa12345,0x7f800000,0xff800000]:
        for n in range(1,5):
            points=[vec((i-1,i%2,-0.)) for i in range(n)];points[0][0]=raw
            steps.append(dict(points=points))
    return dict(mode='simplex',steps=steps)
