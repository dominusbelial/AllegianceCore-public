"""Public synthetic planner tapes; no private names or data."""
import copy,importlib.util,random,struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def module(name,path):
 s=importlib.util.spec_from_file_location(name,ROOT/path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
transit=module('transit_corpus','tools/rs-transit-oracle/corpus.py')
bits=transit.bits
def vec(v):return list(map(bits,v))
def mover(position=(0,0,0),velocity=(0,0,0),**kw):
 x=dict(position=vec(position),velocity=vec(velocity),orientation=vec((1,0,0,0,1,0,0,0,1)),radius=bits(5),turn=vec((100,100,2,2,100,100,0,0,1000)),maxRoll=bits(2),torqueRoll=bits(100),rateRoll=bits(0),experimental=False);x.update(kw);return x
def target(position=(0,0,-500),kind=0,objective=0,**kw):
 x=dict(key=7,cluster=1,kind=kind,objective=objective,position=vec(position),radius=bits(10),velocity=vec((0,0,0)),axis=vec((0,0,0)),pickup=False,warpDestination=-1,present=True);x.update(kw);return x
def obstacle(position=(0,0,-50),kind=1,**kw):
 x=dict(key=8,kind=kind,position=vec(position),velocity=vec((0,0,0)),radius=bits(10),ignore=False);x.update(kw);return x
def step(**kw):
 x=dict(op='native',mover=mover(),target=target(),obstacles=[],bays=[],cluster=1,reset=False,options=dict(dt=bits(.05),back=bits(.5),boost=False,dodge=True,active=True,pending=False,boostTarget=None));x.update(kw);return x
def pure(steps):return dict(pure=True,hull=transit.ship()['hull'],steps=steps)
def masks():
 return pure([step(mover=mover(velocity=(0,0,-v)),target=target((0,0,-d)))for v in [0,.1,1,10,50,100]for d in [0,14,15,20,30,50,100,500,2000]])
def geometry():
 cases=[]
 for kind in range(7):
  for objective in range(2):
   for p in [(0,0,25),(10,5,25),(100,20,25),(0,0,-25),(0,0,0)]:
    cases.append(step(mover=mover(position=p),target=target((0,0,0),kind,objective,axis=vec((0,0,1))),bays=[[vec((0,0,0)),vec((0,0,1))]]))
 return pure(cases)
def dodge():
 cases=[]
 for kind in range(7):
  for v in [0,50,50.000004,60]:
   for p in [(0,0,-50),(2,1,-50),(1,0,0),(0,0,0)]:cases.append(step(mover=mover(velocity=(0,0,-v)),obstacles=[obstacle(p,kind)]))
 cases += [step(mover=mover(velocity=(0,0,-60)),obstacles=[obstacle(ignore=True)]),step(mover=mover(velocity=(0,0,-60)),obstacles=[obstacle(key=7)]),step(mover=mover(velocity=(0,0,-60)),obstacles=[obstacle((0,0,-50)),obstacle((5,0,-50),3)])]
 return pure(cases)
def flags():
 cases=[]
 for active in [False,True]:
  for pending in [False,True]:
   for present in [False,True]:
    for distance in [1999,2000,2001]:
     x=step(mover=mover(velocity=(0,0,-60)),target=target((0,0,-distance),present=present),obstacles=[obstacle()]);x['options'].update(active=active,pending=pending,boost=True);cases.append(x)
 return pure(cases)
def waypoints():
 cases=[step(target=target(cluster=3),warp=10),step(target=target(cluster=3)),step(cluster=2,target=target(cluster=3)),step(cluster=2,target=target(cluster=2)),step(cluster=2,target=target(cluster=3,kind=4,objective=1,warpDestination=4)),step(cluster=4,target=target(cluster=3,kind=4,objective=1,warpDestination=4))]
 return pure(cases)
def path():
 edges=[dict(from_=1,to=2,warp=10,position=vec((0,0,90)),visible=True),dict(from_=1,to=3,warp=20,position=vec((0,0,10)),visible=True),dict(from_=2,to=4,warp=11,position=vec((0,0,0)),visible=True),dict(from_=3,to=4,warp=21,position=vec((0,0,0)),visible=True)]
 for x in edges:x['from']=x.pop('from_')
 cases=[step(op='route',target=target(cluster=4),edges=copy.deepcopy(edges),clusters=[[1,True],[2,True],[3,False],[4,False]],coward=c)for c in [False,True]]
 x=copy.deepcopy(cases[-1]);x['edges'][0]['visible']=False;cases.append(x)
 x=copy.deepcopy(cases[0]);x['target']['cluster']=99;cases.append(x)
 return pure(cases)
def legacy():
 return pure([step(op='legacy',mover=mover(velocity=(0,0,-60)),target=target(p),obstacles=[obstacle((1,0,-50))],previous=vec((.3,.4,.5,.6)),legacy=[bits(60),bits(420),brake])for p in [(0,0,0),(0,0,1),(0,0,-60),(0,0,-420),(300,0,-500),(-500,300,20)]for brake in [False,True]])
def random_cases():
 rng=random.Random(45001);cases=[]
 for _ in range(1500):
  p=lambda s:tuple(rng.uniform(-s,s)for _ in range(3))
  m=mover(position=p(200),velocity=p(100));m['turn']=vec((rng.uniform(1,500),rng.uniform(1,400),rng.uniform(.01,4),rng.uniform(.01,4),rng.uniform(0,1000),rng.uniform(0,1000),rng.uniform(-2,2),rng.uniform(-2,2),rng.uniform(1,10000)))
  t=target(p(1000),rng.randrange(7),rng.randrange(2),velocity=vec(p(100)),axis=vec((0,0,1)),pickup=rng.choice([True,False]));obs=[obstacle(p(500),rng.randrange(7),key=10+i,velocity=vec(p(5)))for i in range(5)]
  cases.append(step(mover=m,target=t,obstacles=obs,bays=[[vec((0,0,0)),vec((0,0,1))],[vec((1,0,0)),vec((1,0,0))]]))
 return pure(cases)
def command(cid=5,slot=1,type=9,id=700,ship=900):return dict(mode='command',cid=cid,slot=slot,target=None if id is None else dict(type=type,id=id),id=ship)
def orders_base(training=True,native=True):
 s=transit.base([transit.ship(0,npc=True,pilot=2),transit.ship(1,pos=(100,0,-500),side=1)]);s.update(orders=True,training=training,native=native,buoys=[dict(id=700,sector=0,type=0,position=vec((0,0,-500)),visible=True),dict(id=701,sector=1,type=1,position=vec((0,0,-250)),visible=False)]);return s
def slots():
 s=orders_base();s['steps']=[command(slot=0),dict(mode='autopilot',id=900,value=True),command(),command(),dict(mode='order-state',id=900,lock=bits(.9),fraction=bits(.6),gettingAmmo=True,runningAway=True,cooldown=99,seenTime=transit.time(1000)),command(slot=3),command(cid=1,type=0,id=901),dict(mode='complete',id=900),command(cid=-3,id=None),dict(mode='autopilot',id=900,value=False),dict(mode='retire-orders',id=900)];return s
def slot_multiplayer():
 s=slots();s['training']=False;return s
def queue():
 s=orders_base(False,False);s['ships'][0]['npc']=False;s['ships'][0]['pilot']=10
 s['steps']=[dict(mode='queue-order',id=900,cid=5,target=dict(type=0,id=901)),dict(mode='respond-order',id=900,cid=1),dict(mode='expire-orders',now=transit.time(1014.999)),dict(mode='respond-order',id=900,cid=5),dict(mode='queue-order',id=900,cid=1,target=dict(type=0,id=901)),dict(mode='expire-orders',now=transit.time(1015)),dict(mode='queue-order',id=900,cid=5,target=None),dict(mode='respond-order',id=900,cid=-1),dict(mode='queue-order',id=900,cid=-1,target=None)];return s
def scout(native=True):
 s=orders_base(True,native);s['warps'][0]['position']=vec((10000,0,0));s['warps'][1]['position']=vec((10000,0,0));s['ships'][0]['pose']=transit.dock.fire.eq.pose(100,0,0)
 s['steps']=[dict(mode='autopilot',id=900,value=True),command(),dict(mode='plot-orders',id=900,now=transit.time(1000.05)),dict(mode='set',id=900,position=vec((0,0,-470))),dict(mode='plot-orders',id=900,now=transit.time(1000.1))];return s
def target_changes(kind):
 s=scout();s['ships'][1]['side']=0;s['steps']=s['steps'][:1]+[command(type=0,id=901),dict(mode='plot-orders',id=900,now=transit.time(1000.05))]
 if kind in ['cloak','wrong-side']:s['ships'][1]['pose']=transit.dock.fire.eq.pose(100,0,-80)
 change={'dead':dict(mode='order-state',id=901,dead=True),'docked':dict(mode='set',id=901,station=100),'warp':dict(mode='set',id=901,sector=1),'cloak':dict(mode='order-state',id=901,side=1,cloaking=bits(0)),'wrong-side':dict(mode='order-state',id=901,side=1)}[kind]
 if kind=='docked':s['stations']=[transit.dock.st()]
 s['steps'] += [change,dict(mode='plot-orders',id=900,now=transit.time(1000.1))];return s
def return_base(native=True):
 s=scout(native);s['stations']=[transit.dock.st(geometry=transit.dock.bay())];s['steps']=[dict(mode='autopilot',id=900,value=True),command(type=1,id=100),dict(mode='plot-orders',id=900,now=transit.time(1000.05)),dict(mode='set',id=900,position=vec((0,0,115))),dict(mode='plot-orders',id=900,now=transit.time(1000.1))];return s
def cross_sector(native=True):
 s=scout(native);s['seenWarps']=[10,11];s['buoys'][0]['sector']=1;s['steps']=[dict(mode='autopilot',id=900,value=True),command(),dict(mode='plot-orders',id=900,now=transit.time(1000.05)),dict(mode='hit',id=900,target=10),dict(mode='plot-orders',id=900,now=transit.time(1000.1))];return s
def legality():
 s=orders_base();s['ships']=[transit.ship(i,npc=pt<10,pilot=pt,pos=(i*100,0,0))for i,pt in enumerate([0,2,5,6,9,10,11])];s['stations']=[transit.dock.st(100),transit.dock.st(101,side=1)];s['orderRocks']=[dict(id=710,sector=0,position=vec((1000,0,0)),mask=9)];s['builderMask']=8
 targets=[None,dict(type=0,id=906),dict(type=1,id=100),dict(type=1,id=101),dict(type=5,id=710),dict(type=7,id=10),dict(type=9,id=700)]
 s['steps']=[dict(mode='legal-order',id=900+i,cid=cid,target=t,shape=shape)for i in range(7)for cid in [-3,-1,0,1,2,3,4,5,6,7,8,9,42]for t in targets for shape in ['model','body','goto','layer']];return s
def attack(change=None):
 s=orders_base(False,True);s['warps'][0]['position']=vec((10000,0,0));s['ships'][0]['parts']=[transit.dock.part(0)];s['ships'][1]['pose']=transit.dock.fire.eq.pose(10,20,-300,5,10,-20);raw=bytearray.fromhex(s['ships'][0]['hull']);transit.put(raw,452,1000);s['ships'][0]['hull']=raw.hex()
 s['steps']=[dict(mode='attack',id=900,target=dict(type=0,id=901)),dict(mode='plot-combat',id=900,now=transit.time(1000.05))]
 if change=='dead':s['steps'] += [dict(mode='order-state',id=901,dead=True),dict(mode='plot-combat',id=900,now=transit.time(1000.1))]
 elif change=='warp':
  s['steps'] += [dict(mode='set',id=901,sector=1),dict(mode='set',id=901,position=vec((10000,0,0))),dict(mode='plot-combat',id=900,now=transit.time(1000.1))]
 elif change=='cloak':
  s['steps'] += [dict(mode='order-state',id=901,cloaking=bits(0))]
  for t in [1000,1003,1003.001,1005,1005.001]:s['steps'] += [dict(mode='order-state',id=900,lastUpdate=transit.time(t)),dict(mode='plot-combat',id=900,now=transit.time(t+.05))]
 elif change=='wrong-side':s['steps'] += [dict(mode='order-state',id=901,side=0),dict(mode='plot-combat',id=900,now=transit.time(1000.1))]
 else:
  for dist in [10,100,300,600,1500,5000]:s['steps'] += [dict(mode='set',id=901,position=vec((0,0,-dist))),dict(mode='plot-combat',id=900,now=transit.time(1000.1))]
 return s
def benchmark(n):
 cases=random_cases()['steps'];return pure(cases[:n])
def suites():
 for name,fn in [('goto-masks',masks),('approach-geometry',geometry),('dodge',dodge),('pending-hidden-boost',flags),('waypoints',waypoints),('native-path',path),('legacy-law',legacy),('legacy-dock-float-edges',legacy_dock_edges),('seeded-planner-grid',random_cases)]:yield name,fn()
 for name,fn in [('command-slots',slots),('multiplayer-slots',slot_multiplayer),('queued-expiry',queue)]:yield name,fn()
 for name,fn in [('scout-native',scout),('scout-legacy',lambda:scout(False)),('return-base',return_base),('return-base-legacy',lambda:return_base(False)),('cross-sector-native',cross_sector),('cross-sector-legacy',lambda:cross_sector(False)),('target-dead',lambda:target_changes('dead')),('target-docked',lambda:target_changes('docked')),('target-warps',lambda:target_changes('warp')),('target-cloaked',lambda:target_changes('cloak')),('target-wrong-side',lambda:target_changes('wrong-side')),('legality-defaults',legality)]:yield name,fn()
 for name,fn in [('attack',attack),('training-accepted-attack',training_attack),('attack-dead',lambda:attack('dead')),('attack-warps',lambda:attack('warp')),('attack-follow',attack_follow),('attack-cloaked',lambda:attack('cloak')),('attack-wrong-side',lambda:attack('wrong-side')),('npc-ripcord-safe',npc_ripcord),('npc-ripcord-retry',lambda:npc_ripcord(True)),('live',live)]:yield name,fn()

def live():
 s=transit.live();s.update(native=True,orderedIds=[908,909],training=False)
 for i,pos,pilot,npc in [(8,(30000,30000,30000),9,True),(9,(-30000,-30000,-30000),10,False)]:
  x=transit.ship(i,pos=pos,vel=(10,3,-20),npc=npc,pilot=pilot);x.update(muzzles=[[0,0,0]]*4,fraction=bits(1),shield=bits(0));s['ships'].append(x)
 for tick,c in enumerate(s['steps']):
  c['orderBefore']=[]
  if tick%200==0:
   c['orderBefore']=[dict(mode='goto',id=908,kind=0,sector=0,position=vec((50000,33000+(tick//200)*1000,25000)),now=c['now']),dict(mode='goto',id=909,kind=0,sector=0,position=vec((-50000,-30000-(tick//200)*1000,-25000)),now=c['now'])]
 return s

def npc_ripcord(unsafe=False):
 s=cross_sector();s['ships'][0]['pilot']=9;s['stations']=[transit.dock.st(100,sector=1,cap=8,position=(17000,0,0))]
 s['steps']=s['steps'][:3]
 if unsafe:
  s['ships'][0]['pose']=transit.dock.fire.eq.pose(0,0,0,0,0,-100);s['ships'][1]['pose']=transit.dock.fire.eq.pose(0,0,-50);s['ships'][1]['side']=0
  s['steps'] += [dict(mode='set',id=901,sector=1),dict(mode='plot-orders',id=900,now=transit.time(1004.999)),dict(mode='plot-orders',id=900,now=transit.time(1005.05))]
 return s

def attack_follow():
 s=attack('warp');s['steps'][-2]['position']=list(s['warps'][1]['position']);s['steps'] += [dict(mode='plot-combat',id=900,now=transit.time(1000.2))];return s

def training_attack():
 s=attack('dead');s['training']=True;s['steps']=[dict(mode='autopilot',id=900,value=True),command(cid=1,type=0,id=901)]+s['steps'][1:];return s

def legacy_dock_edges():
 cases=[]
 for dt in [0,-1,.05,float('inf'),float('nan')]:
  x=step(op='legacy-dock',mover=mover(position=(0,0,25)),target=target((0,0,0),2,1),bays=[[vec((0,0,0)),vec((0,0,1))]]);x['options']['dt']=bits(dt);cases.append(x)
 x=copy.deepcopy(cases[2]);x['mover']['orientation'][5]=bits(float('nan'));cases.append(x)
 return pure(cases)
