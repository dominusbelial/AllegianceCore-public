"""Public flight tapes. Every wire command reaches the unchanged C# decoder;
physics fixtures and live clocks are composed from the preceding owner lanes.
"""
import copy,importlib.util,json,struct,math
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def module(name,path):
 spec=importlib.util.spec_from_file_location(name,ROOT/path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
transit=module('transit_flight','tools/rs-transit-oracle/corpus.py');dock=transit.dock
bits=transit.bits;time=transit.time

def msg(fmid,tail=b''):return struct.pack('<HH',4+len(tail),fmid)+tail
def velocity(v):
 speed=math.sqrt(sum(x*x for x in v))
 if speed<1:return bytes(5)
 word=int(speed*8)&0xffff
 for x,sign in zip(v,[0x2000,0x4000,0x8000]):
  if x<0:word|=sign
 return struct.pack('<HBBB',word,*[max(0,min(240,int(abs(x)/speed*240+.5)))for x in v])
def pose(clock=1000000,cookie=0,position=(1000,0,0),vel=(0,0,0),controls=(0,0,0,-127),rates=(0,0,0),state=0,payload_time=None,q=None):
 return msg(24,struct.pack('<IBI3f',clock,cookie,clock if payload_time is None else payload_time,*position)+(bytes(8)if q is None else q)+struct.pack('<H4b',state,*controls)+velocity(vel)+struct.pack('<3bB',*rates,0))
def active(clock=1000000,outer=None,controls=(0,0,0,-127)):
 return msg(99,struct.pack('<II4b',clock if outer is None else outer,clock,*controls)+bytes(8))
def wire(data,now=1000,peer=900,**kw):return dict(mode='wire',now=time(now),peer=peer,hex=data.hex(),**kw)
def state(id=900,now=1000,**kw):return dict(mode='state',now=time(now),id=id,**kw)
def set_(id=900,now=1000,**kw):return dict(mode='set',now=time(now),id=id,**kw)
def ship(i=0,**kw):
 s=transit.ship(i,pos=(1000+i*100,0,0),vel=(0,0,0),**kw);s['pose'][15:]=[0]*3;return s
def base(ships=None):return transit.base(ships or [ship(),ship(1)])
def poses():
 s=base();s['steps']=[
  wire(pose()),wire(pose(clock=1000001),now=1000),# one instant
  wire(pose(clock=1000000),now=1000.1),# replay
  wire(pose(clock=1000001,payload_time=1000002),now=1000.1),
  wire(pose(clock=1000100,cookie=99),now=1000.1),
  wire(pose(clock=998599),now=1000.1),# >1.5 old
  wire(pose(clock=1001601,controls=(13,21,31,63)),now=1000.1),# < -1.5 new
  wire(pose(clock=1000100,position=(0,0,0),controls=(25,35,45,55),state=32),now=1000.1),
  wire(pose(clock=1000100,position=(90000,0,0)),now=1000.1),
  wire(pose(clock=1000100,position=(float('nan'),0,0)),now=1000.1),
  wire(pose(clock=1000100,position=(3000,0,0),q=struct.pack('<Hhhh',46340,0,23169,0),rates=(3,4,5)),now=1000.1),# correction cookie1
  wire(pose(clock=1000200),now=1000.2),# old cookie
  wire(pose(clock=1000200,cookie=1),now=1000.2),# next good
  wire(pose(clock=1000300,cookie=1,vel=(0,0,900)),now=1000.3),# speed reject
  wire(pose(clock=1000400,cookie=2),now=1000.4),
 ]
 return s
def boundaries():
 s=base();s['steps']=[wire(pose(clock=998500)),wire(pose(clock=1001501),now=1000.001),wire(pose(clock=1001502),now=1000.002),wire(pose(clock=1001600),now=1000.1)]
 return s
def catchup():
 s=base();s['steps']=[]
 for n,dt in enumerate([.001,.05,.249,.25,.251,.999,1.49,-.001,-.25,-1.49]):
  now=1001+n*2
  s['steps'].append(wire(pose(clock=round((now-dt)*1000),position=(1000,0,0),controls=(13,-21,31,-127),rates=(4,-5,6)),now))
 return s
def authority():
 s=base();s['steps']=[state(stage=0),wire(pose()),state(stage=2,parent=901,turret=2),wire(pose()),state(parent=None),set_(station=100),wire(pose()),set_(station=None),set_(mission=False),wire(pose()),set_(mission=True),state(sectorNull=True),wire(pose()),wire(pose(),peer=77)]
 return s
def legacy():
 s=base();s['steps']=[wire(pose(clock=0,cookie=99,controls=(1,2,3,4))),wire(pose(clock=1000100),now=1000.1),wire(pose(clock=0,controls=(4,5,6,7)),now=1000.1),wire(pose(clock=1000200),now=1000.2)]
 return s
def packet(*messages):
 raw=b''.join(messages);crc=0xffffffff
 for b in raw:
  crc^=b
  for _ in range(8):crc=(crc>>1)^(0xedb88320 if crc&1 else 0)
 return raw+struct.pack('<I',crc or 1)
def echoes():
 s=base();s['steps']=[wire(packet(pose(clock=0,controls=(1,2,3,4)),pose()),packet=True),wire(packet(pose(clock=0,controls=(5,6,7,8)),pose(clock=1000100,cookie=77)),now=1000.1,packet=True),wire(packet(pose(clock=0,controls=(9,10,11,12)),pose(clock=1000200,position=(3000,0,0))),now=1000.2,packet=True),wire(packet(pose(clock=0,controls=(13,14,15,16)),pose(clock=1000300,cookie=1)),now=1000.3,packet=True)]
 return s
def board():
 s=base([ship(station=100,parts=[dock.part(2),dock.part(3,102)]),ship(1,station=100),ship(2,station=100,admin=True)])
 s['steps']=[wire(msg(103,struct.pack('<h',900)),peer=901),wire(msg(103,struct.pack('<h',-1)),peer=901),wire(msg(103,struct.pack('<h',-1)),peer=901),wire(msg(103,struct.pack('<h',777)),peer=901),wire(msg(103,struct.pack('<h',900)),peer=901),set_(station=None),wire(msg(103,struct.pack('<h',-1)),peer=901),wire(msg(190,struct.pack('<bB',2,0))),wire(msg(190,struct.pack('<bB',99,0))),state(id=901,ghost=True),wire(msg(103,struct.pack('<h',900)),peer=901)]
 return s
def turrets():
 s=base();s['steps']=[wire(active()),state(id=901,parent=900,turret=2),state(id=901,clock=time(1000)),wire(active(1000000,controls=(13,21,31,63)),peer=901),wire(active(1000000),peer=901),wire(active(1001500),peer=901),wire(active(998500),peer=901),wire(active(1000200),peer=901),wire(msg(100),peer=901),wire(pose(clock=1000100),peer=901)]
 return s
def views():
 s=base([ship(station=100),ship(1),ship(2,admin=True)])
 s['steps']=[wire(msg(104,struct.pack('<3h',0,0,901))),wire(msg(104,struct.pack('<3h',0,0,777))),wire(msg(104,struct.pack('<3h',-1,-1,-1))),wire(msg(104,struct.pack('<3h',77,0,901))),wire(msg(104,struct.pack('<3h',0,0,900)),peer=901),wire(msg(104,struct.pack('<3h',1,-1,-1)),peer=902)]
 return s
def reload(entries,ship=900):
 raw=b''.join(struct.pack('<hbB',amount,mount,0)for mount,amount in entries)
 return msg(129,struct.pack('<HHh',10,len(raw),ship)+raw)
def reloads():
 parts=[dock.part(0),dict(part=dock.fire.eq.part('pack',601,pack_type=0),amount=20,mount=255,fraction=240),dict(part=dock.fire.eq.part('pack',602,pack_type=1),amount=25,mount=254,fraction=240)]
 s=base([ship(parts=parts),ship(1)]);s['steps']=[set_(ammo=10,fuel=bits(10)),wire(reload([(-1,5)])),wire(reload([(-2,-1)])),wire(reload([(-1,3),(1,2),(-1,4)])),wire(reload([])),wire(reload([(-1,1)]*6)),state(parent=901,turret=2),wire(reload([(-1,1)])),state(parent=None),wire(reload([(-5,-1)]))]
 return s
def order(slot=2,cid=1,target=901,ship=900,kind=0):return msg(93,struct.pack('<3h2b',ship,target,kind,cid,slot))
def orders():
 s=base();s['steps']=[wire(order()),wire(order(slot=1,cid=5)),wire(order(slot=2,target=-1)),wire(order(slot=2,target=777)),wire(order(slot=1,ship=901)),wire(order(slot=3)),state(queued=[5,901]),wire(order(slot=0,cid=1)),wire(order(slot=0,cid=5)),state(queued=[1,901]),wire(order(slot=0,cid=-1)),wire(order(slot=1,ship=777)),state(stage=0),wire(order())]
 return s
def routing():
 # The synthetic core is independently decoded by production C# and Rust.
 def hull_(id,price,successor=-1):
  b=bytearray.fromhex(dock.hull(id));struct.pack_into('<i',b,0,price);struct.pack_into('<h',b,448,successor)
  for i in range(4):struct.pack_into('<h',b,540+i*30+26,1)
  return b.hex()
 def part_(id,price,mask=1,kind='weapon'):
  b=bytearray.fromhex(dock.fire.weapon(id)if kind=='weapon'else dock.fire.eq.part('pack',id,pack_type=0))
  struct.pack_into('<i',b,0,price);struct.pack_into('<h',b,374,-1);struct.pack_into('<h',b,378,mask);return b.hex()
 p101=part_(101,25);p102=part_(102,30);p103=part_(103,50,2);p104=part_(104,10);p601=part_(601,0,0,'pack')
 rows=[ship(station=100,parts=[dict(part=p101,amount=1,mount=0,fraction=240),dict(part=p102,amount=1,mount=255,fraction=240)]),ship(1,station=100),ship(2,side=1),ship(3)]
 for i,r in enumerate(rows):r['hull']=hull_(509+i,1000);r['wallet']=10000
 rows[3]['sector']=1;rows[0]['refundableHull']=1000
 s=base(rows);s['stations']=[dock.st()];s.update(production=True,productionHulls=[hull_(600,250,601),hull_(601,100),hull_(602,50000)],productionParts=[p103,p601,p104])
 def buy(h=509,parts=((101,1,0),),launch=False,peer=900):
  blob=struct.pack('<h',h)+b''.join(struct.pack('<hhBB',p,a,m,240)for p,a,m in parts)
  return wire(msg(4,struct.pack('<HHB',9,len(blob),launch)+blob),peer=peer)
 def swap(old=0,new=-1,et=1,target=901,peer=900):return wire(msg(34,struct.pack('<hhbb',target,et,old,new)),peer=peer)
 def drop(mount=0,et=1,target=901,peer=900):return wire(msg(33,struct.pack('<hhBB',target,et,mount&255,0)),peer=peer)
 def command(c,label):c['case']=label;return c
 steps=[command(buy(parts=((101,1,0),(102,1,255))),'valid-buy'),
  command(buy(600),'successor-hull-refund'),command(buy(601,((103,1,0),)),'incompatible-part'),
  command(buy(602),'insufficient-funds'),command(buy(777),'unknown-hull'),
  state(stage=0),command(buy(601,((101,1,0),(102,1,255),(104,1,2))),'buy-before-start'),
  command(swap(),'swap-before-start'),command(drop(),'drop-before-start'),state(stage=2),
  command(swap(),'swap-docked'),command(drop(),'drop-docked'),set_(station=None),set_(partState=[dict(part=104,fraction=bits(.37234),loaded=time(17))]),
  command(buy(509),'buy-flying'),command(buy(777),'unknown-hull-flying'),
  command(swap(),'swap-exchange-ignores-other-ship-id'),command(swap(-1,1),'swap-move'),command(swap(-2,2),'swap-empty-noop'),
  command(swap(1,1),'swap-same-mount-echo'),command(drop(1),'drop-echo-ignores-other-ship-id'),
  command(drop(1),'drop-empty-noop'),command(drop(2,4),'drop-badreq'),
  state(parent=901,turret=2),command(swap(),'swap-boarded'),command(drop(),'drop-boarded'),state(parent=None),
  state(sectorNull=True),command(swap(),'swap-no-sector'),command(drop(),'drop-no-sector'),set_(sector=0),
  set_(fraction=bits(0)),command(swap(),'swap-dead'),command(drop(),'drop-dead'),set_(fraction=bits(1)),
  set_(side=-1),command(swap(),'swap-invalid-side'),command(drop(),'drop-invalid-side'),set_(side=0),
  command(swap(peer=77),'swap-no-ship'),command(drop(peer=77),'drop-no-ship'),command(buy(peer=77),'buy-no-ship'),
  set_(station=100),state(ghost=True),command(buy(601),'buy-ghost'),state(ghost=False),
  state(parent=901,turret=2),command(buy(601),'buy-boarded'),state(parent=None),
  set_(mission=False),command(buy(601),'buy-no-mission'),set_(mission=True),
  command(buy(601,((101,-1,0),)),'buy-negative-amount'),
  command(buy(601,((601,0,255),)),'buy-empty-pack'),dict(mode='production-state',id=900,cargoAmount=0),set_(station=None),
  command(drop(-1,6),'drop-empty-consumable'),
  command(buy(601,launch=True),'buy-flying-launch-refused'),set_(station=100),
  command(buy(601,((101,1,0),(102,1,255))),'refill-before-budget'),set_(station=None)]
 steps += [command(swap(0,0),'swap-budget-'+str(i))for i in range(55)]
 s['steps']=steps
 return s
def malformed():
 s=base();s['steps']=[wire(msg(24,b'\0')),wire(pose()),wire(msg(183,bytes(48))),wire(msg(999)),wire(pose(clock=1000100),now=1000.1)]
 return s
def traps():
 s=base();s['steps']=[wire(packet(*[msg(999)]*12),packet=True),wire(msg(999),now=1000.999),wire(msg(999),now=1001),wire(pose(clock=1001001),now=1001.001)]
 return s
def live():
 econ=module('econ_flight','tools/rs-jobs-econ-oracle/corpus.py');s=econ.live()
 for i,cap,pos in [(13,0x82,(50000,0,0)),(14,0x40,(55000,0,0)),(15,0x82,(50000,1000,0))]:
  x=ship(i,cap=cap);x['pose']=dock.fire.eq.pose(*pos,0,0,0);x['pose'][15:]=[0]*3;x.update(muzzles=[[0,0,0]]*4,fraction=bits(1),shield=bits(0));s['ships'].append(x)
 s['steps'][0]['before'].append(set_(id=914,sector=2,position=[bits(55000),0,0],energy=bits(120)))
 for tick,c in enumerate(s['steps']):
  now=struct.unpack('>d',bytes.fromhex(c['now']))[0]
  c['after'].append(dict(mode='countdown',now=c['now'],sector=2,dt=bits(now-struct.unpack('>d',bytes.fromhex(c['previous']))[0])))
  # The original combat pilot also crosses flight dispatch every tick. Its
  # quantized accepted pose feeds the next real combat step in both arms.
  c['flight']=[dict(mode='echo',now=c['now'],peer=900),dict(mode='echo',now=c['now'],peer=913,offset=1000 if tick%40==0 else 0)]
  if tick%40==1:c['flight'].insert(0,dict(mode='echo',now=c['now'],peer=913,deltaMs=1501))
  if tick%100==0:
   c['flight'].append(wire(msg(184,struct.pack('<h',2)),now,peer=915))
  if tick%100==50:c['flight'].append(wire(msg(184,struct.pack('<h',-1)),now,peer=915))
 return s
def pings():
 s=base();s['steps']=[wire(msg(195)),wire(msg(195),now=1005),wire(msg(195),now=1005.0001),wire(msg(195),peer=77),wire(msg(195),now=1001,peer=77),wire(msg(195,b'\x00'))]
 return s
def treasure():
 pack=dict(part=dock.fire.eq.part('pack',601,pack_type=0),amount=1,mount=255,fraction=240)
 s=base([ship(),ship(1,parts=[dock.part(0),dock.part(1,102),pack])]);s['steps']=[]
 for part,amount,mount in [(101,2,0),(101,32767,0),(102,2,0),(101,2,8),(101,3,255),(601,500,254),(601,2,255),(101,2,128),(101,2,250)]:
  s['steps'] += [state(offer=[part,amount]),wire(msg(163,bytes([mount,0])))]
 s['steps'] += [state(stage=0,offer=[101,1]),wire(msg(163,bytes([1,0]))),state(stage=2),wire(msg(163,bytes([1,0]))),state(offer=[101,2]),set_(side=-1),wire(msg(163,bytes([1,0])))]
 return s
def npc_orders():
 s=base([ship(),ship(1,npc=True,pilot=2,peer=False),ship(2,npc=True,pilot=9,peer=False,station=100),ship(3,cap=0x84),ship(4,npc=True,pilot=6,peer=False,cap=-32640)]);s['stations']=[dock.st(cap=0x1040)];s['npcFlightState']=True
 s['steps']=[wire(order(ship=901)),wire(order(ship=901,slot=0,cid=5)),wire(order(ship=901,slot=2,cid=1)),wire(order(ship=902,cid=-3)),wire(order(ship=902,cid=5)),wire(order(cid=9,slot=1,kind=5,target=710)),wire(order(ship=904,cid=9,slot=1,kind=5,target=710)),wire(order(ship=901,cid=4),peer=903),wire(order(ship=900,cid=4),peer=903),wire(order(ship=900,cid=4),peer=902)]
 return s
def wings():
 s=base();s['steps']=[wire(msg(106,struct.pack('<hhBB',901,2,1,0))),wire(msg(106,struct.pack('<hhBB',900,2,1,0))),state(leader=True),wire(msg(106,struct.pack('<hhBB',901,-1,0,0))),wire(msg(106,struct.pack('<hhBB',900,10,0,0))),state(stage=0),wire(msg(106,struct.pack('<hhBB',900,3,0,0)))]
 s['steps'] += [wire(msg(106,struct.pack('<hhBB',900,i%10,0,0)))for i in range(55)]
 return s
def equipment_dispatch():
 s=base([ship(parts=[dock.part(0)]),ship(1,admin=True)])
 missile=bytearray(msg(70,bytes(28)));struct.pack_into('<HHfIhhh',missile,4,32,0,.75,1000000,17,777,0);struct.pack_into('<ih',missile,24,0,901);missile=bytes(missile)
 s['steps']=[wire(msg(82,struct.pack('<h',3))),wire(missile),wire(msg(82,struct.pack('<h',1))),wire(reload([(-1,1)]),peer=901),state(parent=901,turret=2),wire(msg(82,struct.pack('<h',1))),wire(missile),state(parent=None,stage=0),wire(msg(82,struct.pack('<h',1))),wire(missile),state(stage=2),set_(station=100),wire(msg(82,struct.pack('<h',1))),wire(missile),set_(station=None,partState=[dict(part=101,fraction=bits(1),loaded=time(0))])]
 return s
def suicides():
 s=base([ship(),ship(1,admin=True)]);s['steps']=[wire(msg(80)),wire(msg(80),peer=901),state(parent=901,turret=2),wire(msg(80)),set_(station=100),wire(msg(80)),set_(station=None),state(stage=0),wire(msg(80),peer=901)]
 return s
def cookie_wrap():
 s=base();s['steps']=[state(cookie=255),wire(pose(cookie=255,position=(3000,0,0))),wire(pose(clock=1000100,cookie=0),now=1000.1)];return s
def travel_budget():
 s=base();s['steps']=[wire(pose(clock=1000000+i,position=(1000+3*i,0,0)),1000+i*.001)for i in range(10)];return s
def queued_join():
 s=base();s['steps']=[state(id=901,wing=-1),state(queued=[7,901]),wire(order(slot=0,cid=7)),wire(order(slot=0,cid=-1)),wire(order(slot=0,cid=1))];return s
def training_origin():
 s=base();s['training']=True;s['localTraining']=True;s['ships'][0]['pose'][:3]=[0]*3;s['steps']=[wire(pose(position=(0,0,0)))];return s
def suites():
 for name,fn in [('poses',poses),('timing-boundaries',boundaries),('catch-up',catchup),('authority',authority),('legacy',legacy),('scripted-echoes',echoes),('board-promote',board),('turrets',turrets),('views',views),('reloads',reloads),('orders',orders),('malformed-reset',malformed),('trap-budget',traps),('ping-roster',pings),('production-routes',routing),('treasure-ack',treasure),('npc-orders',npc_orders),('wing-authority-budget',wings),('equipment-dispatch',equipment_dispatch),('suicide-gates',suicides),('cookie-wrap',cookie_wrap),('travel-budget',travel_budget),('queued-join',queued_join),('training-origin',training_origin),('live-combat',live)]:yield name,fn()

def benchmark(n=200):
 s=base([ship(i)for i in range(n)]);s['steps']=[wire(pose(clock=0))];return s
if __name__=='__main__':
 path=ROOT/'.scratch/rs-h56/scripts';path.mkdir(parents=True,exist_ok=True)
 for name,s in suites():(path/(name+'.json')).write_text(json.dumps(s,separators=(',',':'))+'\n')
