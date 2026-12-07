"""Deterministic, raw-bit input scripts. All published hulls are synthetic."""
import math
import random
import struct


def f32(v):
    return struct.unpack('<f', struct.pack('<f', v))[0]


def bits(v):
    return struct.unpack('<I', struct.pack('<f', v))[0]


def time(v):
    return struct.pack('>d', v).hex()


def hull(stats=None, capabilities=0, hull_id=509):
    # Native DataHullTypeIGC layout; actual C# and Rust decoders consume this.
    stats = stats or [52800, 120, 535, 4, 4, 4.666, 4.444, 5.022, 5100, 4900, 4700]
    b = bytearray(540)
    for off, v in zip([400, 372, 364, 404, 408, 376, 380, 384, 388, 392, 396], stats):
        struct.pack_into('<f', b, off, v)
    struct.pack_into('<f', b, 416, 1000)
    struct.pack_into('<f', b, 428, 123.25)
    struct.pack_into('<f', b, 456, 515)
    struct.pack_into('<h', b, 446, hull_id)
    struct.pack_into('<H', b, 494, capabilities)
    return b.hex()


def actor(label='synthetic', stats=None, capabilities=0, ab=False, ga=None, fallback=False, initial=None):
    h = hull(stats, capabilities)
    a = dict(label=label, id=907, hull=None if fallback else h, fallback=h,
             initial=list(map(bits, initial or [120, -40, 370, 9.5, -2.5, -31, 1, 0, 0, 0, 1, 0, 0, 0, 1, .7712, -.4921, .6011, 1000, 123.25])))
    if ab:
        a['ab'] = list(map(bits, [32768.375, 2.3125, 1.875]))
    if ga is not None:
        a['ga'] = list(map(bits, ga + [1] * (25-len(ga))))
    return a


def command(ship=0, mode='execute', dt=.015625, controls=(.6341, -.8117, .0993, .5876), state=0, ripcord=False, start=0, fuel=None):
    c = dict(ship=ship, mode=mode, start=time(start), stop=time(start+dt),
             controls=list(map(bits, controls)), state=state, ripcord=ripcord)
    if fuel is not None:
        c['fuel'] = bits(fuel)
    return c


def smoke():
    # Exact P448a pre-refactor golden starting pose, including its incomplete
    # initial basis (SetForward alone); first Step repairs it.
    xyz = list(map(f32, [.3512, -.9063, -.2345]))
    l2 = f32(f32(f32(xyz[0]*xyz[0])+f32(xyz[1]*xyz[1]))+f32(xyz[2]*xyz[2]))
    reciprocal = f32(1/f32(math.sqrt(l2)))
    backward = [-f32(x*reciprocal) for x in xyz]
    initial = [120, -40, 370, 9.5, -2.5, -31, 1, 0, 0, 0, 1, 0] + backward + [.7712, -.4921, .6011, 1000, 123.25]
    cases = [(.015625, (.6341, -.8117, .0993, .5876), 0),
             (.01875, (0, 0, 0, 0), 32|128|512),
             (.0215, (.9021, .0411, -.7770, .9123), 8),
             (.0133, (1, 0, 0, -1), 0)]
    ships = [actor(f'P448a-S{k+1}', initial=initial) for k in range(4)]
    steps = [command(k, dt=dt, controls=c, state=b, start=dt*n)
             for k, (dt, c, b) in enumerate(cases) for n in range(24)]
    # Set exact stop independently to reproduce dT*i and dT*(i+1).
    for k, (dt, _, _) in enumerate(cases):
        for n in range(24):
            steps[k*24+n]['stop'] = time(dt*(n+1))
    return dict(schema='rs-h35-motion-input/1', ships=ships, steps=steps)


def scripted():
    ships, steps = [], []
    def case(label, commands, **kwargs):
        idx=len(ships); ships.append(actor(label, **kwargs))
        for c in commands:
            c['ship']=idx
            steps.append(c)
    for axis in range(4):
        for sign in [-1, 1]:
            controls=[0,0,0,-1]; controls[axis]=sign
            case(f'axis-{axis}-{sign}', [command(controls=controls) for _ in range(32)])
    for b in [16,32,64,128,256,512,16|32,64|128,256|512,16|32|64|128|256|512,32|64|256,16|128|512,8,8|1024]:
        case(f'buttons-{b}', [command(state=b) for _ in range(32)])
    case('boost-on-off-fuel-zero', [command(state=(1024 if n%60<30 else 0),fuel=(0 if 140<=n<160 else 1000)) for n in range(240)], ab=True, ga=[1.3,1.7,.8,1.2])
    case('boost-partial-mount', [command(state=1024) for _ in range(40)], ab=True)
    ships[-1]['mountedFraction']=bits(.5)
    case('boost-absent', [command(state=1024) for _ in range(40)])
    case('turn-sphere-torque-saturation', [command(dt=dt,controls=(1,-1,1,1)) for dt in [.00001,.05,.2,1,4]*20])
    case('ripcord-moving-boost', [command(ripcord=n%40<20,state=1024) for n in range(120)], ab=True)
    fast=[120,-40,370, 600,-100,500, 1,0,0,0,1,0,0,0,1, .77,-.49,.60,1000,123.25]
    case('over-cruise-speed', [command(controls=(0,0,0,1)) for _ in range(120)], initial=fast)
    case('missing-hull-explicit-fallback', [command() for _ in range(40)], fallback=True)
    case('unknown-side-identity', [command() for _ in range(40)], ga=[2,3,4,5])
    ships[-1]['unknownSide']=True
    for k, ga in enumerate([[1,1,1,1],[1.5,2,1.25,1.1],[.5,.3,.7,1.9]]):
        case(f'side-ga-{k}',[command() for _ in range(80)],ga=ga)
    for dt in [0,-.001,-1e-48,1e-48,1e-40,1e-10,1e-6,.25,4,1000,1e40,float("inf")]:
        for mode in ['execute','pure','turret']:
            case(f'dt-{mode}-{dt}',[command(dt=dt,mode=mode)])
    for start,stop in [(1,1),(1,0),(float('nan'),1),(0,float('nan')),(float('inf'),float('inf'))]:
        c=command(); c['start']=time(start);c['stop']=time(stop)
        case('invalid-time',[c],ab=True)
    for dt in [-1,-.01,0,.01,1]:
        case(f'turret-{dt}',[command(mode='turret',dt=dt,controls=(1,-1,.8,t)) for t in [-1,0,1]*10])
    for yaw in [1-2**-24,1,1+2**-23]:
        case(f'sphere-boundary-{yaw}',[command(controls=(yaw,0,0,1)) for _ in range(40)])
    for label,basis in [('collapsed',[0]*9),('parallel',[1,0,0,0,1,0,0,1,0]),('signed-zero',[1,-0.0,0,-0.0,1,0,0,-0.0,1])]:
        initial=[120,-40,370,9.5,-2.5,-31]+basis+[0,0,0,1000,123.25]
        case('renormalize-'+label,[command()],initial=initial)
    for mode in ['execute','pure','turret']:
        case('overflow-then-finite-'+mode,[command(mode=mode,dt=1e40)]+[command(mode=mode) for _ in range(24)])
    # Every ability class from native HullAbilityBitMask, without private rows.
    for k in range(16):
        stats=[52800+k*512,120+k*4,535+k*30,1+k/8,1+k/4,4.666,4.444,5.022,5100,4900,4700]
        case(f'hull-capability-{k}',[command(state=(32 if n%2 else 0)) for n in range(32)],stats=stats,capabilities=1<<k)
    return dict(schema='rs-h35-motion-input/1',ships=ships,steps=steps)


def random_script(count, seed):
    rng=random.Random(seed)
    ships=[actor(f'seeded-{k}',ab=k%2==0,ga=[1+k/32,1+k/16,1+k/64,1+k/48]) for k in range(16)]
    steps=[]
    buttons=[0,8,16,32,64,128,256,512,16|32,64|128,256|512,32|128|512,1024,1024|8,0x7fffffff,-1]
    for n in range(count):
        steps.append(command(ship=n%len(ships),dt=rng.choice([1/64,1/20,1/128,.001,.25,1e-6]),
            controls=[rng.randint(-65536,65536)/65536 for _ in range(4)],state=rng.choice(buttons),
            mode=('turret' if n%19==0 else 'execute'),ripcord=n%37==0))
    return dict(schema='rs-h35-motion-input/1',seed=seed,ships=ships,steps=steps)
