"""Public synthetic job tapes. All numeric inputs preserve their raw bits."""
import copy,importlib.util,random,struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def module(name,path):
 spec=importlib.util.spec_from_file_location(name,ROOT/path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
orders=module('orders_corpus','tools/rs-orders-oracle/corpus.py');transit=orders.transit;dock=transit.dock;ex=transit.ex
bits=orders.bits;time=transit.time;vec=orders.vec;cmd=transit.cmd

def rock(id=700,pos=(0,0,0),sector=0,ore=100,maximum=100,mask=9,radius=20,axis=(0,0,0)):
 return dict(id=id,position=vec(pos),sector=sector,ore=bits(ore),max=bits(maximum),mask=mask,radius=bits(radius),axis=vec(axis))
def build_type(id=200,mask=8,radius=150):
 b=bytearray.fromhex(dock.station_type(id,cap=0x25,radius=radius));struct.pack_into('<h',b,454,mask);return b.hex()
def job(i=0,ore=0,rate=1,capacity=90,**kw):return dict(id=900+i,ore=bits(ore),rate=bits(rate),capacity=bits(capacity),**kw)
def base(pilots=(0,),**kw):
 s=transit.base([transit.ship(i,npc=p<10,pilot=p,pos=(0,0,40),peer=False)for i,p in enumerate(pilots)],stations=[dock.st(cap=0x25,position=(0,0,1000))]);s.update(native=False,training=False)
 constants=bytearray.fromhex(s['constants']);struct.pack_into('<f',constants,7*4,90);struct.pack_into('<f',constants,8*4,80);struct.pack_into('<f',constants,14*4,0);s['constants']=constants.hex()
 s['econ']=dict(rocks=[rock()],jobs=[job(i,**({'buildType':build_type()}if p==6 else {}))for i,p in enumerate(pilots)],nextStation=1000)
 s.update(kw);return s

def roundtrip():
 s=base();s['econ']['jobs'][0].update(rate=bits(31),capacity=bits(90));s['steps']=[cmd('pre',id=900)]
 for i in range(3):s['steps'].append(cmd('mine',1001+i,dt=bits(1)))
 s['steps'] += [cmd('pre',1004,id=900),cmd('dock-sell',1005,id=900,station=100),cmd('set',1006,id=900,station=None),cmd('pre',1006,id=900),cmd('mine',1007,dt=bits(1))]
 return s

def depletion():
 s=base();s['econ']['rocks'][0].update(ore=bits(24),max=bits(24));s['econ']['jobs'][0]['mining']=700;s['econ']['jobs'][0]['rate']=bits(19);s['steps']=[cmd('mine',1001,dt=bits(1)),cmd('mine',1002,dt=bits(1)),cmd('pre',1003,id=900),cmd('pre',1004,id=900),cmd('dock-sell',1005,id=900,station=100)];return s

def full_destroyed():
 s=roundtrip();s['steps']=s['steps'][:4]+[cmd('kill',1004,id=900),cmd('pre',1005,id=900),cmd('mine',1006,dt=bits(1))];return s

def arbitration(enemy=False,allied=False,players=False):
 s=base((0,0,10 if players else 0));s['econ']['rocks']=[rock(ore=10000,maximum=10000)];s['econ']['jobs']=[job(0,ore=12,mining=700),job(1,ore=2,mining=700),job(2,ore=2,**({}if players else dict(mining=700)))];
 if enemy:s['ships'][2]['side']=1
 if allied:s['allowAllied']=True
 s['steps']=[cmd('mine',1001,dt=bits(1)),cmd('mine',1002,dt=bits(1))];return s

def ready_edges():
 s=base();s['econ']['jobs'][0]['mining']=700;s['steps']=[]
 for p,velocity in [(54.999,0),(55,0),(55.001,0),(40,.999),(40,1),(40,1.001)]:
  s['steps'] += [cmd('set',id=900,position=vec((0,0,p)),velocity=vec((velocity,0,0))),cmd('mine',1001,dt=bits(.01))]
 return s

def build(restart=False,scale=1):
 s=base((6,6));s['ships'][1]['pose']=dock.fire.eq.pose(0,0,45,0,0,0);s['econ']['scale']=time(scale);s['steps']=[cmd('build-order',id=900,rock=700),cmd('parked',id=900),cmd('effects',1005),cmd('drill',1005,id=900)]
 if restart:s['steps'] += [cmd('kill',1006,id=900),cmd('effects',1006),cmd('build-order',1007,id=901,rock=700),cmd('parked',1007,id=901)];start=1007
 else:start=1000
 for dt in [0,9.999999,10,10.00001,19.999999,20,29.999999,30,30.000001,39.99999,40,41]:s['steps'].append(cmd('effects',start+dt/scale))
 return s

def construction_rock_phase():
 s=build();s['steps']=s['steps'][:2]+[cmd('mine',1030,dt=bits(0)),cmd('effects',1030),cmd('effects',1040)];return s

def default_builder():
 s=base((6,6,5));s['econ']['rocks'] += [rock(701,pos=(1000,0,0)),rock(702,sector=1)];s['econ']['jobs'][2]['layer']=700
 s['steps']=[cmd('job-state',id=900,waits=True),cmd('pre',id=900),cmd('job-state',id=900,waits=False),cmd('pre',id=900),cmd('pre',id=901),cmd('decide',id=902)];return s

def drill():
 s=base((6,));s['econ']['rocks'][0]['axis']=vec((0,0,1));s['steps']=[cmd('build-order',id=900,rock=700)]
 for p,vel in [((0,0,40),(0,0,0)),((8,0,40),(0,0,0)),((0,0,100),(0,0,0)),((0,0,40),(2,0,0)),((0,0,40),(0,0,0))]:s['steps'] += [cmd('set',id=900,position=vec(p),velocity=vec(vel)),cmd('drill',id=900)]
 return s

def layer(kind='mine',native=False,unknown=False):
 s=base((5,));s['native']=native
 s['econ']['jobs'][0].update(laidType=999 if unknown else 77,laidKind='unknown'if unknown else kind)
 if kind=='mine':s['econMines']=[ex.row(24,id=77)['row']]
 else:s['probes']=[dict(row=ex.row(25,id=77,projectile=0,ammo=0)['row'],id=500,position=vec((10000,0,0)),side=0)]
 s['steps']=[cmd('job-state',id=900,lay=dict(sector=0,position=vec((0,0,40)),reach=bits(10))),cmd('lay',1001,id=900)]
 if native:s['steps'] += [cmd('job-state',1002,id=900,finished=True),cmd('lay',1002,id=900)]
 return s

def arm_layer(kind='mine'):
 s=layer(kind);s['steps']=[cmd('arm-layer',id=900,warp=10,**({'mineRadius':bits(40)}if kind=='mine'else {})),cmd('set',id=900,position=vec((0,0,0))),cmd('lay',1001,id=900)];return s

def teleport():
 s=base();s['stations']=[dock.st(cap=0x800,position=(0,0,0),side=1)];s['econ']['jobs'][0]['ore']=bits(50);s['steps']=[cmd('job-state',id=900,plan=100,planCommand=5),cmd('set',id=900,position=vec((0,0,205))),cmd('teleport-sell',id=900),cmd('set',id=900,position=vec((0,0,204.99)),velocity=vec((100,0,0))),cmd('teleport-sell',id=900)];return s

def sell_guards():
 s=base((10,10));s['stations']=[dock.st(cap=0x25),dock.st(101,cap=0x24),dock.st(102,side=1,cap=0x25)];s['econ']['jobs']=[job(0,ore=30),job(1,ore=20)];s['steps']=[cmd('dock-sell',id=900,station=101),cmd('set',id=900,station=None),cmd('dock-sell',id=900,station=102),cmd('set',id=900,station=None),cmd('dock-sell',id=900,station=100),cmd('dock-sell',id=901,station=100)];return s

def selection():
 s=base((0,0,5));s['ships'][0]['pose']=dock.fire.eq.pose(0,0,10000,0,0,0);s['econ']['rocks']=[rock(700,pos=(0,0,0),ore=22.5),rock(701,pos=(0,0,20000)),rock(702,sector=1,pos=(0,0,10000))];s['steps']=[cmd('decide',id=900),cmd('decide',id=901),cmd('decide',id=902)];return s

def random_mining():
 rng=random.Random(46001);s=base((0,0,0,0));s['econ']['rocks']=[rock(700+i,ore=10000,maximum=10000,pos=(i*1000,0,0))for i in range(4)];s['steps']=[]
 for i in range(4):s['ships'][i]['pose']=dock.fire.eq.pose(i*1000,0,40,0,0,0);s['econ']['jobs'][i].update(mining=700+i,rate=bits(rng.uniform(.001,10)),capacity=bits(rng.uniform(5,95)))
 for n in range(600):
  i=rng.randrange(4);s['steps'].append(cmd('job-state',1000+n*.05,id=900+i,ore=bits(rng.uniform(0,94))))
  s['steps'].append(cmd('mine',1000+n*.05,dt=bits(rng.uniform(0,.25))))
 return s

def scripted_suites():
 for name,fn in [('mine-sell',roundtrip),('depleted',depletion),('full-miner-destroyed',full_destroyed),('least-ore',arbitration),('enemy-lockout',lambda:arbitration(True)),('player-contender',lambda:arbitration(players=True)),('readiness-edges',ready_edges),('build-completion',build),('build-interrupted-restarted',lambda:build(True)),('build-scale',lambda:build(scale=3)),('asteroid-build-boundary',construction_rock_phase),('builder-defaults',default_builder),('drill-track',drill),('mine-layer',layer),('probe-layer',lambda:layer('probe')),('native-layer',lambda:layer(native=True)),('unknown-layer',lambda:layer(unknown=True)),('arm-mine',arm_layer),('arm-probe',lambda:arm_layer('probe')),('teleport-unload',teleport),('sale-guards',sell_guards),('selection',selection),('seeded-mining',random_mining)]:yield name,fn()

def benchmark(n=200):
 s=base(tuple([0]*(n//2)+[6]*(n-n//2)));s['econ']['rocks']=[]
 for i in range(n):
  s['ships'][i]['pose']=dock.fire.eq.pose(i*1000,0,40,0,0,0)
  s['econ']['rocks'].append(rock(700+i,pos=(i*1000,0,0),ore=100000,maximum=100000))
  s['econ']['jobs'][i]['mining'if i<n//2 else'builder']=700+i
 return s

def live():
 s=orders.live();constants=bytearray.fromhex(s['constants']);struct.pack_into('<f',constants,32,80);s['constants']=constants.hex();s['sectorCount']=3;s['econ']=dict(rocks=[rock(720,pos=(60000,60000,60000),sector=2,ore=1000,maximum=1000),rock(721,pos=(62000,60000,60000),sector=2,mask=8)],jobs=[job(10,mining=720,capacity=.5),job(11,buildType=build_type(),builder=721),job(12,buildType=build_type(),builder=721)],nextStation=1000)
 for i,p,pos in [(10,0,(60000,60000,60040)),(11,6,(62000,60000,60040)),(12,6,(62000,60000,60045))]:
  sh=transit.ship(i,npc=True,pilot=p,peer=False,pos=pos);sh.update(muzzles=[[0,0,0]]*4,fraction=bits(1),shield=bits(0),sector=2);s['ships'].append(sh)
 s['stations'].append(dock.st(102,sector=2,position=(60000,60000,60600),cap=0x25))
 for tick,c in enumerate(s['steps']):
  now=struct.unpack('>d',bytes.fromhex(c['now']))[0];previous=struct.unpack('>d',bytes.fromhex(c['previous']))[0]
  c['econBefore']=[];c['econAfter']=[]
  if tick==0:c['econAfter'].append(cmd('start',now,id=911,rock=721,sector=2))
  if tick==100:c['econAfter'].append(cmd('job-state',now,id=911,dead=True))
  if tick==120:c['econAfter'].append(cmd('start',now,id=912,rock=721,sector=2))
  if tick%40==20:c['econAfter'].append(cmd('dock-sell',now,id=910,station=102))
  if tick%40==21:c['econAfter'] += [cmd('set',now,id=910,station=None),cmd('job-state',now,id=910,mining=720)]
  c['econAfter'] += [cmd('pre',now,id=910),cmd('mine',now,sector=2,dt=bits(now-previous)),cmd('effects',now,sector=2)]
 return s




def mining_controls():
 s=base();s['econ']['jobs'][0]['mining']=700;s['steps']=[]
 for p in [(0,0,40),(20,0,20),(-20,10,20),(0,0,-40),(0,0,0)]:
  s['steps'] += [cmd('set',1000.05,id=900,position=vec(p),velocity=vec((0,0,0))),cmd('mining-controls',1000.05,id=900)]
 return s




def attributes():
 s=roundtrip();s['ga'][17]=bits(1.3);s['ga'][18]=bits(1.7);s['ga'][19]=bits(1.1)
 constants=bytearray.fromhex(s['constants']);struct.pack_into('<f',constants,32,81.37);s['constants']=constants.hex()
 s['econ']['jobs'][0].update(ore=bits(98.75),rate=bits(.73),mining=700)
 s['steps']=[cmd('mine',1001,dt=bits(.37)),cmd('dock-sell',1002,id=900,station=100)]
 return s



def sale_conversion(ore=1e20,value=None):
 s=base();s['econ']['jobs'][0]['ore']=bits(ore)
 if value is not None:
  constants=bytearray.fromhex(s['constants']);struct.pack_into('<f',constants,32,value);s['constants']=constants.hex()
 s['steps']=[cmd('dock-sell',1001,id=900,station=100)];return s

def suites():
 yield from scripted_suites()
 yield 'live',live()
 yield 'mining-controls',mining_controls()
 yield 'side-attributes',attributes()
 for name,ore,value in [('large',1e20,None),('infinite',float('inf'),None),('nan-ore',float('nan'),None),('nan-value',1,float('nan')),('negative-value',1,-float('inf'))]:
  yield 'sale-conversion-'+name,sale_conversion(ore,value)
