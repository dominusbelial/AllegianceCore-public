"""Public synthetic dock/rescue tapes. Private records stay in ignored scratch."""
import copy,importlib.util,json,struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location('fire_corpus',ROOT/'tools/rs-fire-oracle/corpus.py');fire=importlib.util.module_from_spec(spec);spec.loader.exec_module(fire)
bits=fire.bits;time=fire.time;put=fire.put

def hull(id=509,cap=0x82,length=10,weapons=4,fixed=2,model='synthetic'):
 b=bytearray.fromhex(fire.eq.hull(hull_id=id,max_weapons=weapons,max_fixed=fixed,fixed_pattern=tuple(i<fixed for i in range(weapons))))
 put(b,424,length);put(b,452,100);put(b,494,cap,'h');b[8:22]=model.encode().ljust(14,b'\0');return b.hex()
def station_type(id=1,cap=0x1024,radius=100,model='syntheticbay'):
 b=bytearray(524);b[8:22]=model.encode().ljust(14,b'\0')
 for off,v in [(364,1),(368,1000),(372,1000),(392,radius)]:put(b,off,v)
 put(b,446,id,'h');put(b,452,cap,'h');return b.hex()
def ship(i,cap=0x82,pos=(0,0,0),vel=(0,0,0),station=None,side=0,peer=True,admin=False,parts=None,**kw):
 return dict(id=900+i,hull=hull(509+i,cap),pose=fire.eq.pose(*pos,*vel),parts=parts or [],side=side,peer=peer,admin=admin,station=station,sector=0,**kw)
def st(id=100,side=0,sector=0,cap=0x1024,position=(0,0,0),geometry=None,**kw):
 return dict(id=id,side=side,sector=sector,type=station_type(id,cap),position=[bits(x)for x in position],geometry=geometry,**kw)
def cmd(mode,now=1000,**kw):return dict(mode=mode,now=time(now),**kw)
def base(ships=None,stations=None,**kw):
 constants=bytearray.fromhex(fire.core());put(constants,31*4,300);put(constants,4*4,50)
 return dict(seed=430043,constants=constants.hex(),ga=[bits(1)]*25,ships=ships or [ship(0),ship(1),ship(2)],stations=[st()] if stations is None else stations,lifepod=hull(33,0x84,4,0,0),projectiles=[fire.projectile()],steps=[],**kw)
def part(mount=2,id=101,**kw):return dict(part=fire.weapon(id),amount=1,mount=mount,fraction=255,**kw)
def bay(launches=True):
 return dict(capitals=1,lands=[[[[0,0,0],[0,0,1]],[[0,0,1000],[0,0,-1]]]],launches=[[[0,0,100],[0,0,1]],[[100,0,0],[1,0,0]]] if launches else [])
def dock_gates():
 s=base([ship(0,pos=(0,0,0),side=1)]);s['steps']=[cmd('dock',id=900,target=100),cmd('set',id=900,side=0,lastLaunch=time(1000)),cmd('dock',1007.999,id=900,target=100),cmd('dock',1008,id=900,target=100),cmd('dock',1009,id=900,target=100)];return s
def board_leave():
 s=base([ship(0,station=100,parts=[part(2),part(3,102)]),ship(1,station=100),ship(2,station=100),ship(3,station=100,admin=True)])
 s['steps']=[cmd('board',id=901,target=900),cmd('board',id=902,target=900),cmd('board',id=903,target=900),cmd('board',id=901,target=900),cmd('leave',id=901,target=900),cmd('board',id=901,target=900),cmd('set',id=900,station=None),cmd('leave',id=901,target=900),cmd('board',id=901,target=900)];return s
def board_gates():
 s=base([ship(0,station=100,parts=[part(2)]),ship(1,station=100),ship(2,station=100,side=1),ship(3,station=100,peer=False)])
 s['steps']=[cmd('board',id=900,target=900),cmd('board',id=902,target=900),cmd('board',id=901,target=903),cmd('set',id=901,station=None),cmd('board',id=901,target=900),cmd('set',id=901,station=100),cmd('board',id=901,target=900),cmd('board',id=902,target=901)];return s
def promote():
 s=board_leave();s['ships'][0]['parts'].append(dict(part=fire.eq.part('pack',601,pack_type=0),amount=23,mount=255,fraction=37));s['steps']=s['steps'][:3]+[cmd('set',id=900,fraction=bits(.4),shield=bits(.6),energy=bits(30),ammo=12,fuel=bits(50)),cmd('promote',id=901),cmd('promote',id=902),cmd('leave',id=900,target=902)];return s
def rescue_ties(rescuers=2):
 ships=[ship(0,cap=0x84),ship(1,cap=0x82),ship(2,cap=0x82 if rescuers==2 else 0x84)]
 s=base(ships);s['steps']=[cmd('rescue-pairs'),cmd('rescue-pairs'),cmd('drain'),cmd('rescue-pairs'),cmd('drain')];return s
def contact():
 s=base([ship(0,cap=0x84,pos=(500,0,0)),ship(1),ship(2,cap=0x84,pos=(800,0,0))]);s['steps']=[cmd('contact',id=900,target=901),cmd('contact',id=900,target=901),cmd('contact',id=902,target=901),cmd('drain')];return s
def no_home():
 s=rescue_ties();s['stations']=[];return s
def eject():
 s=base([ship(0,pos=(3,4,5),vel=(10,2,-4)),ship(1,pos=(30,40,-500))]);s['steps']=[cmd('eject',id=900,target=901),cmd('oxygen',1005,id=900),cmd('oxygen',1300,id=900),cmd('oxygen',1300.0001,id=900),cmd('oxygen',1301,id=900)];return s
def eject_turrets():
 s=board_leave();s['steps']=s['steps'][:3]+[cmd('set',id=900,station=None),cmd('eject',id=900,target=None),cmd('rescue-pairs'),cmd('drain')];return s
def parent_dock():
 s=board_leave();s['steps']=s['steps'][:3]+[cmd('set',id=900,station=None),cmd('set',id=901,station=None),cmd('set',id=902,station=None),cmd('set',id=903,station=None),cmd('dock',id=900,target=100)];return s
def geometry():
 s=base([ship(0,pos=(0,0,-10)),ship(1,pos=(0,0,10))],[st(geometry=bay())]);s['steps']=[cmd('dock',id=900,target=100),cmd('dock',id=901,target=100)];return s
def station_rescue():
 s=base([ship(0,cap=0x84),ship(1,cap=0x84)],[st(cap=0x2004)]);s['steps']=[cmd('station-rescue'),cmd('drain'),cmd('oxygen',2000,id=900)];return s
def landing(fallback=False):
 s=base([ship(0,cap=0x400,pos=(10,0,10),vel=(3,4,5)),ship(1,cap=0x10,pos=(10,0,25),vel=(1,2,3))]);s['carrierBays']=[dict(id=900,geometry=bay(not fallback))];s['steps']=[cmd('relaunch',id=901,target=900),cmd('relaunch',id=901,target=900)];return s
def approaches():
 s=base();steps=[]
 for x,y,z,rest,rate,pref in [(0,0,200,0,0,0),(0,0,200,0,.02,0),(9,0,200,200,0,0),(100,0,200,100,0,-1),(0,0,-200,10,0,0),(0,0,0,10,0,1),(0,100,200,0,0,1)]:
  steps.append(cmd('approach',position=[bits(v)for v in(x,y,z)],rest=[bits(v)for v in(x,y,z-rest)],distance=bits(rest),yaw=bits(rate),preference=pref,bays=[[[0,0,20],[0,0,1]],[[0,100,20],[0,0,1]]]))
 s['steps']=steps;return s

def live():
 spec=importlib.util.spec_from_file_location('expendable_corpus',ROOT/'tools/rs-expendable-oracle/corpus.py');ex=importlib.util.module_from_spec(spec);spec.loader.exec_module(ex)
 s=ex.live();constants=bytearray.fromhex(s['constants']);put(constants,31*4,300);put(constants,4*4,50);s['constants']=constants.hex();s['projectiles']=[r['row']for r in s['types']if r['kind']==22];s['seed']=430043;s['chain']=True;s['sectorCount']=1;s['lifepod']=hull(33,0x84,4,0,0);s['stations']=[st(position=(6000,0,0))]
 for x in s['ships']:x.update(peer=True,admin=False,sector=0,station=None)
 for i,position in [(3,(8000,500,0)),(4,(8500,500,0)),(5,(9000,500,0))]:
  x=ship(i,pos=position);x.update(muzzles=[[0,0,0]]*4,fraction=bits(1),shield=bits(0));s['ships'].append(x)
 for tick,c in enumerate(s['steps']):
  now=struct.unpack('>d',bytes.fromhex(c['now']))[0];before=[];after=[]
  # A docked row is observed for one complete tick. Relaunch precedes the next
  # model snapshot, so the original H36 stage clock and members remain shared.
  if tick%100==1:before.append(cmd('undock',now,id=903))
  if tick%100==0:after.extend([cmd('set',now,id=903,position=[bits(6000),0,0],lastLaunch=time(0)),cmd('dock',now,id=903,target=100)])
  if tick%100==50:
   after.extend([cmd('set',now,id=903,position=[bits(8000),bits(500),0]),cmd('eject',now,id=903,target=None),cmd('set',now,id=904,position=[bits(8000),bits(500),0]),cmd('set',now,id=905,position=[bits(8000),bits(500),0]),cmd('begin',now),cmd('rescue-pairs',now),cmd('drain',now)])
  if tick%100==51:before.extend([cmd('undock',now,id=903),cmd('set',now,id=904,position=[bits(8500),bits(500),0]),cmd('set',now,id=905,position=[bits(9000),bits(500),0])])
  c['before']=before;c['after']=after
 assert len(s['steps'])==1200
 return s


def benchmark(n):
 ships=[]
 for i in range(n):
  ships.extend([ship(3*i,cap=0x84,pos=(1000+50*i,0,0),peer=False),ship(3*i+1,cap=0x82,pos=(1000+50*i,0,0),peer=False),ship(3*i+2,cap=0x80,peer=False)])
 return base(ships)

def allied(pod=False,home=True):
 ships=[ship(0,cap=0x84 if pod else 0x82),ship(1,cap=0x80,pos=(4000,0,0))]
 stations=[st(side=1)]+([st(101,side=0,sector=1)]if home else [])
 s=base(ships,stations,allies=[[0,1]]);s['steps']=[cmd('dock',id=900,target=100)];return s
def allied_children():
 s=board_leave();s['allies']=[[0,1]];s['stations'][0]['side']=1
 s['steps']=s['steps'][:1]+[cmd('set',id=900,station=None),cmd('set',id=901,station=None),cmd('dock',id=900,target=100)];return s


def denied_states():
 s=base([ship(0)]);s['steps']=[cmd('set',id=900,fraction=bits(0)),cmd('dock',id=900,target=100),cmd('set',id=900,fraction=bits(1),side=None),cmd('dock',id=900,target=100),cmd('set',id=900,side=0,mission=False),cmd('dock',id=900,target=100),cmd('set',id=900,mission=True,lastWarp=time(1000)),cmd('dock',1001.999,id=900,target=100),cmd('station-state',target=100,resolved=False),cmd('dock',1002,id=900,target=100),cmd('remove-station',target=100),cmd('dock',1003,id=900,target=100)];return s
def capture():
 s=base([ship(0,cap=0x81,side=1)]);s['steps']=[cmd('dock',id=900,target=100),cmd('station-state',target=100,shield=bits(.099)),cmd('dock',id=900,target=100)];return s
def home_order():
 s=base([ship(0,cap=0x84)],[st(101,sector=1),st(100),st(102,position=(10,0,0))]);s['steps']=[cmd('home',id=900),cmd('set',id=900,position=[bits(9),0,0]),cmd('home',id=900),cmd('set',id=900,sector=1),cmd('home',id=900)];return s
def oxygen_home():
 s=eject();s['steps']=[s['steps'][0],cmd('oxygen',1300,id=900),cmd('oxygen',1300.00001,id=900,dock=True),cmd('oxygen',1301,id=900,dock=True)];return s


def probe_rescue(cap=0x2000,side=0,allied=False,home=True):
 spec=importlib.util.spec_from_file_location('probe_corpus',ROOT/'tools/rs-expendable-oracle/corpus.py');ex=importlib.util.module_from_spec(spec);spec.loader.exec_module(ex)
 s=base([ship(0,cap=0x84,pos=(100,0,0),vel=(2000,0,0))],None if home else [])
 if allied:s['allies']=[[0,1]];s['allyGroups']=[[0,1]]
 s['probes']=[dict(id=200,row=ex.row(25,abilities=cap,radius=6,projectile=0)['row'],position=[0,0,0],side=side)]
 s['steps']=[cmd('probe-rescue',dt=bits(.1)),cmd('probe-rescue',dt=bits(.1)),cmd('drain')];return s


def math_cases():
 s=base();basis=[bits(v)for v in (1,0,0,0,1,0,0,0,1)]
 for i,(mask,goal,facing)in enumerate([(4,(1,2,-3),(1,2,-3)),(264,(0,0,-1),(0,0,-1)),(0,(0,0,100),(0,0,100)),(64,(10,10,10),(10,10,10)),(2,(0,0,0),(0,0,0)),(4,(-4,1,-50),(-4,1,-50))]):
  s['steps'].append(cmd('math',mask=mask,goal=[bits(x)for x in goal],facing=[bits(x)for x in facing],velocity=[bits(10),bits(20),bits(30)],basis=basis,turn=[bits(x)for x in (2.5,120,4.666,3.7,5000,4000,.7,-.8,5100)],rest=bits(10),dt=bits(.033),stop=[bits(x)for x in ([0,5100,2.5,120,4.444]if i==0 else [100+i*.123,5100,2.5,120,4.444])]))
 return s


def probe_override():
 s=probe_rescue(side=1);s['allies']=[[0,1]];return s

def launch_services(reload=True,fuel=100.75):
 parts=[dict(part=fire.eq.part('shield',602,rate_regen=.1,max_strength=100),amount=1,mount=0,fraction=30),dict(part=fire.eq.part('afterburner',603,fuel_consumption=1,max_thrust=100,on_rate=.4,off_rate=.5),amount=1,mount=0,fraction=80),dict(part=fire.eq.part('pack',604,pack_type=0),amount=3,mount=0,fraction=50),dict(part=fire.eq.part('pack',605,pack_type=1),amount=5,mount=1,fraction=60),dict(part=fire.eq.part('pack',606,pack_type=1),amount=7,mount=255,fraction=70)]
 s=base([ship(0,station=100,parts=parts)],[st(cap=0x1024|(0x140 if reload else 0))]);h=bytearray.fromhex(s['ships'][0]['hull']);put(h,416,fuel);s['ships'][0]['hull']=h.hex()
 s['steps']=[cmd('set',id=900,fraction=bits(.4),shield=bits(.2),energy=bits(5),fuel=bits(12),ammo=8,afterburnerActive=True,afterburnerPower=bits(.7)),cmd('undock',1001,id=900)]
 return s

def promote_services():
 s=board_leave();s['ships'][0]['parts']+=launch_services()['ships'][0]['parts'];s['steps']=s['steps'][:3]+[cmd('set',id=900,afterburnerActive=True,afterburnerPower=bits(.7),partState=[dict(part=602,fraction=bits(.1234567),loaded=time(1007)),dict(part=606,fraction=bits(.7654321),loaded=time(1009))]),cmd('promote',id=901)]
 return s

def suites():
 cases=[('dock-gates',dock_gates),('board-leave',board_leave),('board-gates',board_gates),('promote',promote),('promote-services',promote_services),('two-rescuers',rescue_ties),('two-pods',lambda:rescue_ties(1)),('contact',contact),('no-home',no_home),('eject-timeout',eject),('eject-turrets',eject_turrets),('parent-dock',parent_dock),('station-geometry',geometry),('station-rescue',station_rescue),('carrier-launch',landing),('carrier-fallback',lambda:landing(True)),('approach',approaches),('allied-rearm',allied),('allied-pod',lambda:allied(True)),('allied-pod-no-home',lambda:allied(True,False)),('allied-children-refuse',allied_children),('denied-states',denied_states),('capture-shields',capture),('home-order',home_order),('oxygen-home',oxygen_home),('probe-swept-rescue',probe_rescue),('probe-allied-rescue',lambda:probe_rescue(side=1,allied=True)),('probe-enemy-refuse',lambda:probe_rescue(side=1)),('probe-rescue-any',lambda:probe_rescue(0x4000,1)),('probe-rescue-no-home',lambda:probe_rescue(home=False)),('probe-override-refuse',probe_override),('launch-services',launch_services),('launch-services-no-cap',lambda:launch_services(False)),('launch-fuel-short',lambda:launch_services(True,40000.75)),('approach-math',math_cases),('live',live)]
 for name,fn in cases:yield name,fn()
