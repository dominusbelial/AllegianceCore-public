"""Synthetic public tapes; original H36 clock/control chain read read-only."""
import copy,importlib.util,struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def module(name,path):
 spec=importlib.util.spec_from_file_location(name,ROOT/path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
dock=module('dock_corpus','tools/rs-dock-oracle/corpus.py');ex=module('expendable_corpus','tools/rs-expendable-oracle/corpus.py')
bits=dock.bits;time=dock.time;put=dock.put;cmd=dock.cmd

def ship(i=0,**kw):
 npc=kw.pop('npc',False);pilot=kw.pop('pilot',10);s=dock.ship(i,**kw);b=bytearray.fromhex(s['hull']);put(b,436,2);put(b,440,30);s['hull']=b.hex();s.update(npc=npc,pilot=pilot);return s
def warp(id,sector,partner,destination,position=(0,0,0),forward=(0,0,-1),radius=30,mass=-1):
 return dict(id=id,sector=sector,partner=partner,destination=destination,position=None if position is None else [bits(x)for x in position],forward=[bits(x)for x in forward],radius=radius,mass=bits(mass))
def base(ships=None,stations=None,**kw):
 s=dock.base(ships or [ship(0,pos=(1,2,3),vel=(5,7,-90)),ship(1,pos=(1,2,3),vel=(3,-4,-60))],stations=[] if stations is None else stations,**kw);s['warps']=[warp(10,0,11,1),warp(11,1,10,0,position=(100,200,300),forward=(.3,.4,-.5))];s['sectorCount']=2;return s
def transit():
 s=base();s['steps']=[cmd('approach',id=900,target=1),cmd('hit',id=900,target=10),cmd('hit',id=900,target=11),cmd('accepted',1000,id=900),cmd('accepted',1001.999,id=900),cmd('accepted',1002,id=900),cmd('hit',1002,id=900,target=11)];return s
def reciprocal():
 s=base();s['ships'][1]['sector']=1;s['ships'][1]['pose']=dock.fire.eq.pose(100,200,300,2,3,-70)
 s['steps']=[cmd('both-aleph',dt=bits(0)),cmd('both-aleph',1000.1,dt=bits(.1))];return s
def guard():
 s=base(reentryGuard=True);s['steps']=[cmd('hit',id=900,target=10),cmd('accepted',1000,id=900),cmd('accepted',1002,id=900),cmd('set',1002,id=900,position=[bits(100),bits(200),bits(300)],velocity=[0,0,0]),cmd('aleph',1002,id=900,dt=bits(0)),cmd('transit-set',1002,id=900,intended=11),cmd('aleph',1002,id=900,dt=bits(0))];return s
def route():
 s=base();s['steps']=[cmd('approach',id=900,target=77),cmd('approach',id=900,target=0),cmd('approach',id=900,target=1),cmd('approach',id=900,target=1),cmd('hit',id=900,target=10),cmd('approach',id=900,target=0)];return s
def loaded_bonus():
 s=transit();constants=bytearray.fromhex(s['constants']);put(constants,12,15);s['constants']=constants.hex();return s
def stationary():
 s=base([ship(0,vel=(0,0,0))]);s['steps']=[cmd('hit',id=900,target=10)];return s
def mass(npc=False,limit=0):
 s=base([ship(0,npc=npc)]);s['warps'][0]['mass']=bits(limit);s['steps']=[cmd('hit',id=900,target=10)];return s
def gates():
 s=base();s['steps']=[cmd('set',id=900,fraction=bits(0)),cmd('hit',id=900,target=10),cmd('set',id=900,fraction=bits(1)),cmd('transit-set',id=900,warpState=0),cmd('hit',id=900,target=10)];return s
def target(kind='station',side=0,allow=False,allies=True):
 ships=[ship(0),ship(1,cap=0x40,side=side,pos=(1000,2000,3000))];ships[1]['sector']=1
 stations=[dock.st(100,side=side,sector=1,cap=8,geometry=dock.bay())]if kind=='station'else []
 s=base(ships,stations,allowAllied=allow,allies=[[0,1]]if allies else [],allyGroups=[[0,1]]if allies else [])
 if kind=='probe':s['probes']=[dict(id=800,side=side,sector=1,row=ex.row(25,life=100,projectile=0,ripcord=0)['row'],position=[bits(100),bits(200),bits(300)])]
 s['steps']=[cmd('request',id=900,target=1),cmd('countdown',1001,id=900,dt=bits(1)),cmd('countdown',1002,id=900,dt=bits(1))];return s
def queue_cancel():
 s=target('ship');s['steps']=[cmd('request',id=900,target=1),cmd('countdown',1002,id=900,dt=bits(2),queue=True),cmd('request',1002,id=900,target=-1),cmd('drain-transit',1002)];return s
def retarget():
 s=target();s['stations'].append(dock.st(101,side=0,sector=0,cap=8));s['steps']=[cmd('request',id=900,target=1),cmd('countdown',1001,id=900,dt=bits(.5),retry=True),cmd('request',1001,id=900,target=1),cmd('request',1001,id=900,target=0),cmd('request',1001,id=900,target=777),cmd('request',1001,id=900,target=1)];return s
def request_gates():
 s=target();s['steps']=[cmd('set',id=900,station=100),cmd('request',id=900,target=1),cmd('set',id=900,station=None),cmd('transit-set',id=900,flag=True),cmd('request',id=900,target=1),cmd('transit-set',id=900,flag=False,started=False),cmd('request',id=900,target=1),cmd('transit-set',id=900,started=True),cmd('request',id=900,target=1),cmd('transit-set',id=900,flag=True),cmd('request',id=900,target=-1),cmd('countdown',id=900,dt=bits(2))];return s
def anchor_moved():
 s=target('ship');s['steps']=[cmd('request',id=900,target=1),cmd('set',1001,id=901,sector=0),cmd('countdown',1002,id=900,dt=bits(2))];return s
def anchor_reused():
 s=target('ship');s['steps'].insert(1,cmd('replace-anchor',id=900,target=901));return s
def anchor_vanished():
 s=target('ship');s['steps']=[cmd('request',id=900,target=1),cmd('remove-anchor',id=900,target=901),cmd('countdown',1002,id=900,dt=bits(2))];return s
def energy():
 s=target('ship');s['steps'].insert(0,cmd('set',id=901,energy=bits(29.999)));return s
def retry():
 s=target('ship');s['steps']=[cmd('request',id=900,target=1),cmd('countdown',1002,id=900,dt=bits(3),retry=True),cmd('countdown',1002,id=900,dt=bits(0),queue=True),cmd('drain-transit',1002)];return s
def probe_priority(goal=False):
 s=target('probe');s['probes'].append(dict(s['probes'][0],id=801,row=ex.row(25,id=2,life=100,projectile=0,ripcord=0)['row'],position=[bits(900),0,0]));s['steps'].insert(0,cmd('transit-set',id=900,commandProbe=801));return s
def sweep():
 s=base([ship(0,pos=(0,0,-100),vel=(0,0,-200))]);s['steps']=[cmd('aleph',id=900,dt=bits(1))];return s
def layer():
 s=base([ship(0)]);s['steps']=[cmd('transit-set',id=900,layerSector=0),cmd('aleph',id=900,dt=bits(0))];return s
def live():
 s=dock.live();constants=bytearray.fromhex(s['constants']);put(constants,12,15);s['constants']=constants.hex();s['sectorCount']=2;s['warps']=[warp(10,0,11,1,position=(12000,0,0)),warp(11,1,10,0,position=(15000,0,0))];s['stations'].append(dock.st(101,sector=1,position=(17000,0,0),cap=8,geometry=dock.bay()))
 for i,pos in [(6,(12000,0,0)),(7,(12000,500,0))]:
  x=ship(i,pos=pos,vel=(5,7,-90));x.update(muzzles=[[0,0,0]]*4,fraction=bits(1),shield=bits(0));s['ships'].append(x)
 for i,c in enumerate(s['steps']):
  now=struct.unpack('>d',bytes.fromhex(c['now']))[0]
  # A real cross-sector state is observed for a complete step. Return before
  # sector-0 combat's next model snapshot; no unported sector-1 combat is claimed.
  if i%50==0:c['after'] += [cmd('transit-set',now,id=906,warpState=2),cmd('set',now,id=906,position=[bits(12000),0,0],velocity=[bits(5),bits(7),bits(-90)]),cmd('hit',now,id=906,target=10),cmd('request',now,id=907,target=1),cmd('set',now,id=907,velocity=[bits(10),bits(3),bits(-20)])]
  if i%50==1:c['before'] += [cmd('transit-set',now,id=906,warpState=2),cmd('set',now,id=906,position=[bits(15000),0,0]),cmd('hit',now,id=906,target=11)]
  if i%50==45:c['before'] += [cmd('set',now,id=907,sector=0),cmd('set',now,id=907,position=[bits(12000),bits(500),0])]
  previous=struct.unpack('>d',bytes.fromhex(c['previous']))[0]
  c['after'].append(cmd('countdown',now,sector=0,dt=bits(now-previous)))
 return s
def override_only():
 s=target('ship',1,True);s['allyGroups']=[];return s
def losing_alliance():
 s=target('ship',1,True);s['steps'].insert(1,cmd('transit-set',allowAllied=False));return s
def docked_anchor():
 s=target('ship');s['steps'].insert(1,cmd('set',id=901,station=100));return s
def light_target(can_light):
 s=target('ship');raw=bytearray.fromhex(s['ships'][1]['hull']);put(raw,494,0x1000,'h');s['ships'][1]['hull']=raw.hex()
 if can_light:
  raw=bytearray.fromhex(s['ships'][0]['hull']);put(raw,494,0x2080,'h');s['ships'][0]['hull']=raw.hex()
 return s
def near_goal():
 s=target('probe');s['probes'].append(dict(s['probes'][0],id=801,row=ex.row(25,id=2,life=100,projectile=0,ripcord=0)['row'],position=[bits(900),0,0]));s['steps']=[cmd('set',id=901,position=[bits(1000),0,0]),cmd('transit-set',id=900,goalShip=901)]+s['steps'];return s
def no_mission():
 s=target();s['steps']=[cmd('set',id=900,mission=False),cmd('request',id=900,target=1)];return s
def no_ripcord():
 s=target();raw=bytearray.fromhex(s['ships'][0]['hull']);put(raw,494,0xa0,'h');s['ships'][0]['hull']=raw.hex();return s
def scaled_countdown():
 s=target('ship');s['ga'][20]=bits(2);return s
def gate_flags(kind):
 s=base([ship(0)]);s['warps'][0][kind]=None;s['steps']=[cmd('hit',id=900,target=10)];return s

# P1137 — the station tier is FindTarget's c_ttNearest pick (Igc/shipIGC.cpp:3835-3838,
# Igc/common.cpp:492-493,534-541,622-630), measured from the goal position when the
# ripper has a same-sector goal and from its own position otherwise. The far station
# is FIRST in mission order, so a first-match scan and a nearest scan disagree.
def station_nearest():
    ships=[ship(0,pos=(0,0,0)),ship(1,cap=0x40,side=0,pos=(4000,0,0))];ships[1]['sector']=1
    stations=[dock.st(100,side=0,sector=1,cap=8,position=(5000,0,0),geometry=dock.bay()),
              dock.st(101,side=0,sector=1,cap=8,position=(1000,0,0),geometry=dock.bay())]
    s=base(ships,stations);s['steps']=[cmd('request',id=900,target=1)];return s
def station_nearest_goal():
    s=station_nearest();s['steps']=[cmd('transit-set',id=900,goalShip=901),cmd('request',id=900,target=1)];return s
# P1137 — the ship tier is the lowest ripcord debt (Igc/shipIGC.cpp:3898-3930), where
# the debt is the rippers' RipcordCost the anchor carries (Igc/shipIGC.h:1836-1859).
# Ship 903 rips to ship 901 first, so 901 owes its cost and 902 (debt 0) wins.
def ship_debt():
    ships=[ship(0,pos=(0,0,0)),ship(1,cap=0x40,side=0,pos=(10,0,0)),
           ship(2,cap=0x40,side=0,pos=(900,0,0)),ship(3,cap=0x40,side=0,pos=(0,0,0))]
    ships[1]['sector']=1;ships[2]['sector']=1
    s=base(ships,[]);s['steps']=[cmd('request',id=903,target=1),cmd('request',id=900,target=1)];return s
# Equal debt: squared distance to the goal decides, then mission order.
def ship_debt_goal_tie():
    ships=[ship(0,pos=(0,0,0)),ship(1,cap=0x40,side=0,pos=(10,0,0)),
           ship(2,cap=0x40,side=0,pos=(900,0,0))]
    ships[1]['sector']=1;ships[2]['sector']=1
    s=base(ships,[]);s['steps']=[cmd('transit-set',id=900,goalShip=902),cmd('request',id=900,target=1)];return s
# The native candidate list is the MISSION ship list (Igc/shipIGC.cpp:3724-3770), so an
# NPC ripcord-target hull with no player connection is a legal anchor (here the first).
def ship_npc_first():
    ships=[ship(0,pos=(0,0,0)),ship(1,cap=0x40,side=0,pos=(10,0,0),peer=False),
           ship(2,cap=0x40,side=0,pos=(900,0,0))]
    ships[1]['sector']=1;ships[2]['sector']=1
    s=base(ships,[]);s['steps']=[cmd('request',id=900,target=1)];return s
def suites():
 for name,fn in [('transit',transit),('reciprocal',reciprocal),('guard',guard),('stale-route',route),('stationary',stationary),('loaded-exit-bonus',loaded_bonus),('mass-zero',mass),('mass-npc',lambda:mass(True,1)),('mass-player',lambda:mass(False,1)),('dead-ready',gates),('station',target),('ship',lambda:target('ship')),('probe',lambda:target('probe')),('allied-authorize',lambda:target('station',1,True)),('allied-deny',lambda:target('station',1,False)),('enemy-deny',lambda:target('station',1,True,False)),('queue-cancel',queue_cancel),('retarget',retarget),('request-gates',request_gates),('anchor-moved',anchor_moved),('anchor-vanished',anchor_vanished),('anchor-id-reused',anchor_reused),('energy-abort',energy),('false-use-retry',retry),('command-probe',probe_priority),('sweep',sweep),('layer',layer),('override-only-deny',override_only),('alliance-lost',losing_alliance),('anchor-docked',docked_anchor),('light-authorize',lambda:light_target(True)),('light-deny',lambda:light_target(False)),('goal-probe',near_goal),('no-mission',no_mission),('no-ripcord',no_ripcord),('ga-countdown',scaled_countdown),('dangling',lambda:gate_flags('destination')),('live',live),('station-nearest',station_nearest),('station-nearest-goal',station_nearest_goal),('ship-debt',ship_debt),('ship-debt-goal-tie',ship_debt_goal_tie),('ship-npc-first',ship_npc_first)]:yield name,fn()

def benchmark(n):
 s=base([ship(i,vel=(5,7,-90))for i in range(n)]);constants=bytearray.fromhex(s['constants']);put(constants,12,15);s['constants']=constants.hex();return s
