"""Synthetic public tapes; no decoded private records are written here."""
import copy,importlib.util,json,struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location('fire_corpus',ROOT/'tools/rs-fire-oracle/corpus.py');fire=importlib.util.module_from_spec(spec);spec.loader.exec_module(fire)
bits=fire.bits;time=fire.time

def put(b,off,x,fmt='f'):struct.pack_into('<'+fmt,b,off,x)
def row(kind,id=1,life=8,radius=2,hp=100,abilities=0,**kw):
    b=bytearray({23:524,24:480,25:492,26:468}[kind]);b[99:124]=b'Synthetic expendable'.ljust(25,b'\0')
    for off,x in [(16,radius),(52,1),(56,life),(60,1),(440,hp)]:put(b,off,x)
    put(b,446,id,'h');put(b,448,abilities,'h');b[444]=1
    tails={23:{'acceleration':(464,20),'turn':(468,2),'speed':(472,40),'lock_time':(476,2),'ready':(480,.3),'max_lock':(484,1),'resistance':(488,1),'dispersion':(492,0),'angle':(496,1.5),'power':(500,20),'blast':(504,0),'blast_radius':(508,20)},24:{'mine_radius':(464,40),'power':(468,100),'endurance':(472,2000)},25:{'scanner':(464,1000),'burst':(468,.125),'dispersion':(472,.03),'accuracy':(476,.8),'ripcord':(488,-1)},26:{'strength':(464,1)}}
    for key,(off,x) in tails[kind].items():put(b,off,kw.get(key,x))
    if kind==23:b[516]=1
    if kind==24:b[476]=1
    if kind==25:put(b,480,kw.get('ammo',12),'h');put(b,482,kw.get('projectile',77),'h')
    return dict(kind=kind,row=b.hex())
def base(**kw):
    types=[row(23),row(24),row(25),row(26),dict(kind=22,row=fire.projectile(blast_radius=0))]
    ships=[fire.ship(0,position=(0,0,0)),fire.ship(1,position=(10,0,-200),velocity=(1,0,0)),fire.ship(2,position=(0,0,-150))]
    for ship in ships:
        b=bytearray.fromhex(ship['hull']);put(b,368,1);ship['hull']=b.hex()
    return dict(seed=420042,constants=fire.core(),ga=[bits(1)]*25,types=types,ships=ships,steps=[],**kw)
def cmd(mode,now=1000,**kw):return dict(mode=mode,now=time(now),**kw)
def lock_spoof():
    s=base();s['types'][3]=row(26,strength=4)
    s['steps']=[cmd('lock',id=900,target=901,dt=time(.5)),cmd('missile',id=900,target=901),cmd('tick',1000.1),cmd('tick',1000.35),cmd('chaff',1000.35,id=901),cmd('tick',1000.5),cmd('tick',1001),cmd('remove',id=1001),cmd('tick',1001.1),cmd('tick',1009),cmd('tick',1009.1)]
    return s
def lock_lost():
    s=base();s['steps']=[cmd('lock',id=900,target=901,dt=time(.1)),cmd('set',id=901,position=[bits(x) for x in (0,0,200)]),cmd('lock',id=900,target=901,dt=time(1)),cmd('lock',id=900,target=None,dt=time(1)),cmd('missile',id=900,target=901),cmd('remove',id=901),cmd('tick',1000.1),cmd('tick',1000.5),cmd('tick',1002)];return s
def guidance():
    s=base();s['steps']=[cmd('missile',id=900,target=901,lock=bits(.25))]
    s['steps'] += [cmd('tick',1000+i*.05) for i in range(1,101)]
    return s
def behind():
    s=base();s['ships'][1]['pose']=fire.eq.pose(0,0,200,0,0,0);s['steps']=[cmd('missile',id=900,target=901)]+[cmd('tick',1000+i*.05) for i in range(1,50)];return s
def mine_edges():
    s=base();s['steps']=[cmd('mine',id=900),cmd('strength',id=1000,amount=bits(0)),cmd('strength',id=1000,amount=bits(100)),cmd('strength',id=1000,amount=bits(2672.5886)),cmd('strength',id=1000,amount=bits(.01)),cmd('mine',id=900),cmd('attrition',id=1001,amount=bits(2000)),cmd('attrition',id=1001,amount=bits(20000)),cmd('tick',1008),cmd('tick',1008.0001)];return s
def mine_dwell():
    s=base();s['ships'][1]['pose']=fire.eq.pose(10,0,0,80,0,0);s['ships'][2]['pose']=fire.eq.pose(-10,0,0,100,0,0)
    s['steps']=[cmd('mine',id=900),cmd('mine',id=900)]+[cmd('mines',t,dt=bits(.05)) for t in [1000.999,1001,1001.1,1001.5,1001.6,1002,1003]];return s
def probe_lifetime():
    s=base();s['types'][2]=row(25,projectile=0,ripcord=1)
    s['steps']=[cmd('probe',id=900),cmd('scan',id=1000,target=901),cmd('tick',1000.5),cmd('seen',id=1000,side=1,seen=True),cmd('tick',1001),cmd('notice',id=1000,active=True),cmd('tick',1008)];return s
def probe_fire():
    s=base();s['types'][2]=row(25,abilities=0x48,life=40,ammo=3)
    s['steps']=[cmd('probe',id=900),cmd('tick',1005),cmd('tick',1005.00001),cmd('tick',1006),cmd('tick',1007)];return s
def probe_target():
    s=base();s['types'][2]=row(25,abilities=0x1008,life=40,ammo=0)
    s['steps']=[cmd('probe',id=900),cmd('target',id=1000,target=901),cmd('tick',1005.1),cmd('remove',id=901),cmd('tick',1006),cmd('tick',1040)];return s
def damage(kind):
    s=base();s['types'][2]=row(25,projectile=0,ripcord=0)
    s['steps']=[cmd(kind,id=900,target=901)]
    for a in [0,-10,1,10,1000,1000]:s['steps'].append(cmd('damage',1000.1,id=1000,target=901,damage=1,amount=bits(a),position=[bits(1),0,0]))
    return s
def simultaneous():
    s=base();s['types'][0]=row(23,life=1);s['types'][1]=row(24,life=1);s['types'][2]=row(25,life=1,projectile=0,ripcord=0);s['types'][3]=row(26,life=1)
    s['steps']=[cmd(k,id=900) for k in ['missile','mine','probe','chaff','mine','probe','missile']]+[cmd('tick',t) for t in [1001,1001,1001.001,1002]];return s

def suites():
    for name,fn in [('lock-spoof',lock_spoof),('lock-lost',lock_lost),('guidance',guidance),('behind',behind),('mine-edges',mine_edges),('mine-dwell',mine_dwell),('probe-lifetime',probe_lifetime),('probe-fire',probe_fire),('probe-target',probe_target),('missile-damage',lambda:damage('missile')),('probe-damage',lambda:damage('probe')),('simultaneous',simultaneous)]:yield name,fn()

def impact(blast=0,dud=False,capture=False):
    s=base();s['types'][0]=row(23,acceleration=0,ready=0,blast=blast,abilities=1 if capture else 0)
    s['ships'][1]['pose']=fire.eq.pose(0,0,-25,0,0,0)
    s['steps']=[cmd('missile',id=900,target=901,dud=dud),cmd('collide',1000.1,dt=bits(1)),cmd('tick',1009),cmd('tick',1009.1)];return s

def chain_blast():
    s=base();s['types'][0]=row(23,blast=20,blast_radius=30,hp=1)
    s['ships'][1]['pose']=fire.eq.pose(1,0,0,0,0,0);s['ships'][2]['pose']=fire.eq.pose(2,0,0,0,0,0)
    s['steps']=[cmd('missile',id=900,target=901),cmd('missile',id=901,target=900),cmd('mine',id=902),cmd('damage',1000.1,id=1000,target=901,damage=1,amount=bits(100),position=[bits(1),0,0])];return s

def notice_audiences():
    s=base(allies=[[0,1]]);s['types'][2]=row(25,projectile=0,ripcord=0)
    s['steps']=[cmd('probe',id=900),cmd('notice',id=1000,active=True),cmd('seen',id=1000,side=1,seen=True),cmd('notice',id=1000,active=False),cmd('seen',id=1000,side=2,seen=True),cmd('notice',id=1000,active=False),cmd('tick',1008)];return s

def probe_priority(aoe=False):
    s=base();s['types'][2]=row(25,abilities=0xc8,life=40,ammo=0)
    s['types'][4]=dict(kind=22,row=fire.projectile(blast_radius=2 if aoe else 0))
    s['steps']=[cmd('missile',id=901,target=900),cmd('probe',id=900),cmd('tick',1005.01),cmd('tick',1005.1)];return s

original_suites=suites
def suites():
    yield from original_suites()
    for name,fn in [('impact',impact),('impact-blast',lambda:impact(20)),('dud',lambda:impact(20,True)),('capture',lambda:impact(20,False,True)),('chain-blast',chain_blast),('notice-audiences',notice_audiences),('probe-priority-direct',probe_priority),('probe-priority-aoe',lambda:probe_priority(True))]:yield name,fn()

def live():
    chain=fire.live();s=base();s['live']=True;s['ships']=chain['ships']
    for ship in s['ships']:
        b=bytearray.fromhex(ship['hull']);put(b,368,1);ship['hull']=b.hex()
    s['types']=[row(23,life=3,blast=2),row(24,life=6,mine_radius=1000,power=1),row(25,abilities=0xc8,life=8,ammo=0,scanner=10000,dispersion=.02,ripcord=1),row(26,life=2,strength=4),*[dict(kind=22,row=r) for r in chain['projectiles']]]
    for tick,c in enumerate(chain['steps']):
        c=copy.deepcopy(c);c['mode']='live';now=struct.unpack('>d',bytes.fromhex(c['now']))[0];actions=[]
        if tick%15==0:actions.append(cmd('missile',now,id=900,target=901))
        if tick%100==0:actions.append(cmd('probe',now,id=900))
        if tick%50==0:actions.append(cmd('mine',now,id=900))
        if tick%30==7:actions.append(cmd('chaff',now,id=901))
        if tick%20==0:actions.append(cmd('scan-all',now))
        c['actions']=actions;s['steps'].append(c)
    assert len(s['steps'])==1200
    return s

extended_suites=suites
def suites():
    yield from extended_suites()
    yield 'live',live()

def probe_backdated():
    s=base();s['types'][2]=row(25,projectile=0,ripcord=1)
    s['steps']=[cmd('probe-born',id=900,created=time(1001)),cmd('tick',1001.5),cmd('tick',1008)];return s

def scanner_los():
    s=base();s['types'][2]=row(25,projectile=0);s['rocks']=[dict(position=[bits(x) for x in (5,0,-100)],radius=bits(60))]
    s['steps']=[cmd('probe',id=900),cmd('scan',id=1000,target=901),cmd('set',id=901,position=[bits(x) for x in (200,0,-100)]),cmd('scan',id=1000,target=901)];return s

def probe_rejection():
    s=base();s['types'][2]=row(25,projectile=0,ripcord=0);s['rocks']=[dict(position=[0,0,0],radius=bits(60))]
    s['steps']=[cmd('probe',id=900)];return s

def numeric_edges():
    s=base();s['types'][0]=row(23,hp=0,life=0,acceleration=0);s['types'][1]=row(24,endurance=0,life=0);s['types'][3]=row(26,strength=0,life=0)
    s['steps']=[cmd('missile',id=900,target=901),cmd('chaff',id=901),cmd('mine',id=900),cmd('strength',id=1002,amount=bits(0)),cmd('tick',1000),cmd('tick',1000.001)];return s

all_suites=suites
def suites():
    yield from all_suites()
    for name,fn in [('probe-backdated',probe_backdated),('scanner-los',scanner_los),('probe-rejection',probe_rejection),('numeric-edges',numeric_edges)]:yield name,fn()

def missile_credit():
    s=impact();b=bytearray.fromhex(s['ships'][1]['hull']);put(b,452,120);s['ships'][1]['hull']=b.hex()
    s['steps'].insert(0,cmd('damage',id=901,target=902,damage=1,amount=bits(70)))
    return s

def mine_credit():
    s=base();s['types'][1]=row(24,power=10000);s['ships'][1]['pose']=fire.eq.pose(10,0,0,80,0,0);b=bytearray.fromhex(s['ships'][1]['hull']);put(b,452,10);s['ships'][1]['hull']=b.hex()
    s['steps']=[cmd('mine',id=900),cmd('mines',1001.1,dt=bits(.05))];return s

def probe_credit():
    s=base();s['types'][2]=row(25,abilities=0x48,life=30,ammo=1,dispersion=0);s['ships'][1]['pose']=fire.eq.pose(0,0,-20,0,0,0);b=bytearray.fromhex(s['ships'][1]['hull']);put(b,452,10);s['ships'][1]['hull']=b.hex()
    s['steps']=[cmd('probe',id=900),cmd('tick',1005.01),cmd('collide',1005.01,dt=bits(.1))];return s

complete_suites=suites
def suites():
    yield from complete_suites()
    yield 'missile-top-dealer-credit',missile_credit()
    yield 'mine-kill-credit',mine_credit()
    yield 'probe-kill-credit',probe_credit()


def probe_fallback_credit():
    s=probe_credit();s['steps'][1:1]=[cmd('mission-leave',id=900),cmd('set',id=900,position=[bits(10000),0,0])];return s

def notice_mission_filter():
    s=notice_audiences();s['steps']=[cmd('probe',id=900),cmd('seen',id=1000,side=1,seen=True),cmd('seen',id=1000,side=2,seen=True),cmd('mission-leave',id=901),cmd('notice',id=1000,active=True),cmd('notice',id=1000,active=False)];return s

final_suites=suites
def suites():
    yield from final_suites()
    yield 'probe-fallback-credit',probe_fallback_credit()
    yield 'notice-mission-filter',notice_mission_filter()


def warp_contact(bomb=False):
    s=base();s['types'][0]=row(23,blast=20,abilities=2 if bomb else 0)
    s['steps']=[cmd('missile',id=900),cmd('warp-contact',1000.5,id=1000,position=[bits(10),0,0])];return s

boundary_suites=suites
def suites():
    yield from boundary_suites()
    yield 'warp-contact',warp_contact()
    yield 'warp-bomb-contact',warp_contact(True)
