"""RS-H46B public synthetic support-job tapes.

Every fact the Rust driver consumes is computed here from the same scripted
world the C# arm reads live; any disagreement between the reference rules and
the production C# shows up as a differing trace line in check.py. Private
corpus records stay out of this file (counts/hashes only, via --core).
"""
import copy,importlib.util,json,struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def module(name,path):
 spec=importlib.util.spec_from_file_location(name,ROOT/path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
dock=module('dock_corpus','tools/rs-dock-oracle/corpus.py');fire=module('fire_corpus','tools/rs-fire-oracle/corpus.py')
ex=module('expendable_corpus','tools/rs-expendable-oracle/corpus.py');transit=module('transit_corpus','tools/rs-transit-oracle/corpus.py')
bits=fire.bits;time=fire.time;put=fire.put

def f32(x):return struct.unpack('<f',struct.pack('<f',x))[0]
def hull(id=509,cap=0x82,length=10,signature=1.0,scanner=10000.0,**kw):
 b=bytearray.fromhex(dock.hull(id,cap,length,**kw));put(b,412,scanner);put(b,368,signature);return b.hex()
def pose(x=0.0,y=0.0,z=0.0,vx=0.0,vy=0.0,vz=0.0):
 return [bits(v) for v in (x,y,z,vx,vy,vz,1,0,0,0,1,0,0,0,1,0.7712,-0.4921,0.6011)]
def ship(i,cap=0x82,pos=(0,0,0),vel=(0,0,0),side=0,sector=0,station=None,npc=False,pilot=10,parts=None,flag=None,**kw):
 s=dict(id=900+i,hull=hull(509+i,cap),pose=pose(*pos,*vel),parts=parts or [],side=side,sector=sector,station=station,npc=npc,pilot=pilot)
 if flag is not None:s['flag']=flag
 s.update(kw);return s
def wingman(i,**kw):return ship(i,npc=True,pilot=2,**kw)
def station(id=100,side=0,sector=0,cap=0x100,position=(0,0,-150),**kw):
 return dict(id=id,side=side,sector=sector,type=dock.station_type(id,cap),position=[bits(x) for x in position],**kw)
def probe(id=800,side=1,sector=0,position=(300,0,0)):
 return dict(id=id,side=side,sector=sector,row=ex.row(25,id=2,life=100,projectile=0,ripcord=0)['row'],position=[bits(x) for x in position])
def cmd(mode,now=1000,**kw):return dict(mode=mode,now=time(now),**kw)
def nanite_weapon(mount=0,projectile=78):
 return dict(part=fire.weapon(101,0,ammo=0,energy=0,projectile=projectile),amount=1,mount=mount,fraction=255)
def nanite_projectile():
 return fire.projectile(78,power=-20,blast=0,blast_radius=0,speed=300,lifespan=3,radius=1,damage=0)
def target(type,id):return dict(type=type,id=id)
SHIP,STATION,PROBE=0,1,4
def seen(handle,kind,sector,position,side=1,present=True,dead=False,docked=False,flag=False,damageable=True):
 return dict(handle=handle,kind=kind,sector=sector,position=[bits(x) for x in position],side=side,present=present,side_known=False,flag=flag,signature=bits(1.0),signature_scale=bits(1.0),radius=bits(5.0),dead=dead,docked=docked,damageable=damageable)
def ref_of(type,id):return dict(type=type,id=id)

def base(ships,stations=None,warps=None,probes=None,rocks=None,sectorCount=2,supportResupply=True,watch=None,projectiles=None,**kw):
 constants=bytearray.fromhex(fire.core())
 return dict(seed=460046,support=True,supportResupply=supportResupply,sectorCount=sectorCount,
  constants=constants.hex(),ga=[bits(1)]*25,lifepod=hull(33,0x84,4),
  projectiles=[nanite_projectile()] if projectiles is None else projectiles,
  ships=ships,stations=stations if stations is not None else [],warps=warps or [],probes=probes or [],
  orderRocks=rocks or [],watch=watch or [],steps=[],**kw)

# ── Wingman accepted-attack lifecycle ─────────────────────────────────────
def wingman_attack():
 s=base([wingman(0),ship(1,side=1,flag=1),ship(2,side=1,pos=(200,0,0),flag=2)],
  stations=[station(100,side=1,sector=1,position=(0,0,-150))],
  warps=[transit.warp(10,1,11,0,position=(150,0,0))],
  probes=[probe()],watch=[900])
 st=s['steps']
 st.append(cmd('attack',id=900,target=target(SHIP,901)))
 # Target jumps to a sector with no warp mouth near it: the accepted attack
 # is dropped and the plan attack cleared (Ship.NpcUpdates.cs:122-141).
 st.append(cmd('set',id=901,sector=1,position=[bits(5000),0,0]))
 st.append(cmd('travel',1001,id=900,active=seen(901,'ship',1,(5000,0,0)),accepted=ref_of(SHIP,901),reacquire=False,priority=None))
 # A destination warp mouth within strict 800 units keeps the accepted order
 # and writes the cluster goto (shipIGC.cpp:2707-2730).
 st.append(cmd('attack',id=900,target=target(SHIP,901)))
 st.append(cmd('set',id=901,position=[bits(200),0,0]))
 st.append(cmd('travel',1002,id=900,active=seen(901,'ship',1,(200,0,0)),accepted=ref_of(SHIP,901),reacquire=False,priority=None))
 # The chase leg keeps the accepted order beside the cluster goto; the scan
 # must NOT reacquire a target that is not locally present (the visibility
 # fact the negative controls remove).
 st.append(cmd('set',id=900,cooldown=0))
 st.append(cmd('travel',1002.5,id=900,active=seen(901,'ship',1,(200,0,0),flag=True),accepted=ref_of(SHIP,901),reacquire=False,priority=None))
 # The goto periodically reacquires the visible accepted enemy.
 st.append(cmd('set',id=901,sector=0,position=[bits(100),0,0]))
 st.append(cmd('set',id=900,cooldown=0))
 st.append(cmd('travel',1003,id=900,active=seen(901,'ship',0,(100,0,0),flag=True),accepted=ref_of(SHIP,901),reacquire=True,priority=None))
 # Priority interruption with the investigate bit clear: the goto is displaced
 # and remembered, the priority is attacked, chat fires (Ship.NpcUpdates.cs:166-183).
 st.append(cmd('set',id=900,goto=dict(kind=0,sector=0,position=[bits(0),bits(0),bits(0)])))
 st.append(cmd('set',id=900,behaviour=0x62,timeRanAway=time(990)))
 st.append(cmd('travel',1004,id=900,active=seen(901,'ship',0,(100,0,0),flag=True),accepted=ref_of(SHIP,901),reacquire=False,priority=dict(handle=901,ref=ref_of(SHIP,901))))
 # The 0x80 investigate bit accepts the priority instead (and clears itself).
 st.append(cmd('set',id=900,goto=dict(kind=0,sector=0,position=[bits(0),bits(0),bits(0)])))
 st.append(cmd('set',id=900,behaviour=0xA2,timeRanAway=time(990)))
 st.append(cmd('travel',1005,id=900,active=seen(901,'ship',0,(100,0,0),flag=True),accepted=ref_of(SHIP,901),reacquire=False,priority=dict(handle=901,ref=ref_of(SHIP,901))))
 # The accepted station attack recovers after a retreat as a cluster goto.
 st.append(cmd('attack',id=900,target=target(STATION,100)))
 st.append(cmd('travel',1006,id=900,active=seen(100,'station',1,(0,0,-150),side=1),accepted=ref_of(STATION,100),reacquire=False,priority=None))
 # A probe target rides the static slot.
 st.append(cmd('attack',id=900,target=target(PROBE,800)))
 # The periodic scan is on a 100-tick cooldown ...
 st.append(cmd('set',id=900,cooldown=5))
 st.append(cmd('set',id=900,goto=dict(kind=0,sector=0,position=[bits(0),bits(0),bits(0)])))
 st.append(cmd('travel',1007,id=900,active=seen(901,'ship',0,(100,0,0),flag=True),accepted=ref_of(SHIP,901),reacquire=True,priority=None))
 # ... and a getting-ammo wingman skips the whole scan (P767 / SIM-0100).
 st.append(cmd('set',id=900,gettingAmmo=True))
 st.append(cmd('travel',1008,id=900,active=seen(901,'ship',0,(100,0,0),flag=True),accepted=ref_of(SHIP,901),reacquire=True,priority=None))
 st.append(cmd('set',id=900,gettingAmmo=False))
 return s

def wingman_visibility():
 s=base([wingman(0),ship(1,side=1,flag=1,pos=(300,0,0)),ship(2,side=1,pos=(300,0,0)),ship(3,side=1,pos=(50000,0,0)),ship(4,side=1,pos=(300,0,0),sector=1)],watch=[900])
 st=s['steps']
 # A flag carrier is always visible; an unknown-side ship inside the scanner
 # with clear line of sight is visible too; out of scanner range and out of
 # the sector are not (Ship.NpcUpdates.cs:54-77).
 cases=[(1,seen(901,'ship',0,(300,0,0),flag=True),True),(2,seen(902,'ship',0,(300,0,0)),True),(3,seen(903,'ship',0,(50000,0,0)),False),(4,seen(904,'ship',1,(300,0,0),present=False),False)]
 for i,(id,active,reacq) in enumerate(cases):
  st.append(cmd('attack',1000+i,id=900,target=target(SHIP,900+id)))
  st.append(cmd('set',1000+i,id=900,goto=dict(kind=0,sector=0,position=[bits(0),bits(0),bits(0)]),cooldown=0))
  st.append(cmd('travel',1001+i,id=900,active=active,accepted=ref_of(SHIP,900+id),reacquire=reacq,priority=None))
 return s

# ── Carrier relaunch re-task and recovery gate ────────────────────────────
def carrier():
 s=base([ship(0,cap=0x482),wingman(1,cap=0x92),ship(2,cap=0x92,npc=False,pilot=10)],watch=[901,902])
 st=s['steps']
 # The land-on-carrier capability pair (Sector.cs:1819-1820).
 for lander_cap,carrier_cap in [(0x10,0x400),(0x02,0x400),(0x10,0x82),(0x10,0x600),(0x04,0x400)]:
  st.append(dict(mode='canland',lander=hull(600,lander_cap),carrier=hull(601,carrier_cap)))
 # An autopiloted lander whose accepted slot still names the carrier with
 # c_cidGoto is re-slotted to c_cidDefend on the carrier (FedSrv.CPP:13020-13028).
 st.append(cmd('set',id=901,goto=dict(kind=1,sector=0,position=[bits(0),bits(0),bits(0)])))
 st.append(cmd('accepted',id=901,target=target(SHIP,900),cid=5))
 st.append(cmd('retask',lander=901,carrier=900,carrier_ref=ref_of(SHIP,900),accepted=ref_of(SHIP,900),accepted_id=5,pilot=2,autopilot=True))
 # Every other autopiloted lander gets the plan cleared (ClearRelaunchPlan).
 st.append(cmd('set',id=901,goto=dict(kind=0,sector=0,position=[bits(1),bits(2),bits(3)])))
 st.append(cmd('accepted',id=901,target=None,cid=-1))
 st.append(cmd('retask',lander=901,carrier=900,carrier_ref=ref_of(SHIP,900),accepted=None,accepted_id=-1,pilot=2,autopilot=True))
 # A player-piloted lander takes the same re-task (the port writes the P166
 # DefendTarget plan leg for both pilot classes, Server.Docking.cs:1601-1604).
 st.append(cmd('set',id=902,goto=dict(kind=1,sector=0,position=[bits(0),bits(0),bits(0)])))
 st.append(cmd('accepted',id=902,target=target(SHIP,900),cid=5))
 st.append(cmd('retask',lander=902,carrier=900,carrier_ref=ref_of(SHIP,900),accepted=ref_of(SHIP,900),accepted_id=5,pilot=10,autopilot=True))
 # A non-autopiloted lander is untouched (FedSrv.CPP:13020 gate).
 st.append(cmd('set',id=902,goto=None))
 st.append(cmd('accepted',id=902,target=None,cid=-1))
 st.append(cmd('retask',lander=902,carrier=900,carrier_ref=ref_of(SHIP,900),accepted=None,accepted_id=-1,pilot=10,autopilot=False))
 return s

# ── Resupply / pickup round trip ──────────────────────────────────────────
def resupply():
 s=base([wingman(0),wingman(3,cap=0x92),ship(2,cap=0x482,pos=(50,0,0)),wingman(4,sector=2),wingman(5),ship(6,npc=False,pilot=10)],
  stations=[station(100,position=(100,0,0)),station(102,cap=0x40,position=(10,0,0)),station(101,sector=1,position=(1000,0,0))],
  sectorCount=3,watch=[900,903,904,905])
 st=s['steps']
 def facts(ship_id,own,position,gate=True,npc=True,pilot=2,dead=False,docked=False,parent=False,land=False,stations=(),carriers=(),fallback=None):
  return dict(gate=gate,npc=npc,pilot=pilot,dead=dead,docked=docked,parent=parent,land_on_carrier=land,own=own,position=[bits(x) for x in position],
   stations=[dict(id=i,friendly=f,reload=r,position=[bits(x) for x in p]) for i,f,r,p in stations],
   carriers=[dict(handle=h,same_side=same,dead=d,carrier=c,position=[bits(x) for x in p]) for h,same,d,c,p in carriers],
   fallback=fallback)
 local=[(100,True,True,(100,0,0)),(102,True,False,(10,0,0))]
 # Station leg: nearest friendly c_sabmReload station (102 is not reload).
 st.append(cmd('resupply',id=900,facts=facts(900,900,(0,0,0),stations=local,carriers=[(902,True,False,True,(50,0,0))])))
 # Arrival: ammo > 0 drops the latch and the resupply plan (shipIGC.cpp:1713-1720).
 st.append(cmd('set',id=900,ammo=5))
 st.append(cmd('preplot',1001,id=900,parent=False,building=False,carrier=None))
 # Carrier leg: a nearer strictly-same-side living carrier wins for a
 # land-on-carrier hull (clintlib.cpp:3706-3709).
 st.append(cmd('resupply',1002,id=903,facts=facts(903,903,(0,0,0),land=True,stations=local,carriers=[(902,True,False,True,(50,0,0))])))
 # A dead carrier drops the latch silently (the plan survives).
 st.append(cmd('set',id=902,dead=True))
 st.append(cmd('preplot',1003,id=903,parent=False,building=False,carrier=dict(dead=True,gone=False,side_changed=False)))
 # Gates: a player pilot and a docked wingman never start ...
 st.append(cmd('resupply',1005,id=906,facts=facts(906,906,(0,0,0),pilot=10,npc=False)))
 st.append(cmd('set',id=900,station=100))
 st.append(cmd('resupply',1006,id=900,facts=facts(900,900,(0,0,0),docked=True)))
 st.append(cmd('set',id=900,station=None))
 # ... and the mission option itself gates the branch (Mission.NpcWingmanAmmoResupply).
 st.append(cmd('mission',resupplyGate=False))
 st.append(cmd('resupply',1007,id=900,facts=facts(900,900,(0,0,0),gate=False)))
 st.append(cmd('mission',resupplyGate=True))
 return s

# ── Ship and station repair, nanite credit ────────────────────────────────
def repair():
 s=base([wingman(0,parts=[nanite_weapon()]),ship(1,pos=(0,0,-100)),ship(4,cap=0x282,pos=(0,0,-100)),ship(5,side=1,pos=(9000,0,0))],
  stations=[station(100,position=(0,0,-150))],watch=[900,901,904])
 st=s['steps']
 def weapon():return dict(power=bits(-20),speed=bits(300),lifespan=bits(3),ammo=False,speed_ammo=bits(1),absolute=False)
 def tgt(station=False,dead=False,docked=False,sector=0,friendly=True,live=True,present=True,position=(0,0,-100),velocity=(0,0,0),radius=5.0,fraction=0.5):
  return dict(station=station,dead=dead,docked=docked,sector=sector if sector is not None else None,friendly=friendly,live=live,present=present,
   position=[bits(x) for x in position],velocity=[bits(x) for x in velocity],radius=bits(radius),fraction=bits(fraction))
 # Ship repair: aligned, inside 95% of lifespan, target needs repair → fire.
 st.append(cmd('set',id=901,fraction=bits(0.5)))
 st.append(cmd('repair-order',id=900,target=target(SHIP,901)))
 st.append(cmd('repair-plot',1000.05,id=900,dt=bits(1000.05-1000),dodged=False,mine_launcher=False,mine_threat=False,weapon=weapon(),target=tgt(fraction=0.5)))
 # Full health: no fire bit.
 st.append(cmd('set',id=901,fraction=bits(1)))
 st.append(cmd('repair-plot',1000.10,id=900,dt=bits(1000.10-1000),dodged=False,mine_launcher=False,mine_threat=False,weapon=weapon(),target=tgt(fraction=1.0)))
 # A docked or enemy target invalidates the order (shipIGC.cpp:2669-2671 gate).
 st.append(cmd('set',id=901,station=100))
 st.append(cmd('repair-plot',1000.15,id=900,dt=bits(1000.15-1000),dodged=False,mine_launcher=False,mine_threat=False,weapon=weapon(),target=tgt(docked=True,fraction=0.5)))
 st.append(cmd('repair-order',id=900,target=target(SHIP,905)))
 st.append(cmd('repair-plot',1000.20,id=900,dt=bits(1000.20-1000),dodged=False,mine_launcher=False,mine_threat=False,weapon=weapon(),target=tgt(friendly=False,fraction=0.5)))
 # A cross-cluster target holds the order for the travel leg.
 st.append(cmd('set',id=901,station=None,sector=1))
 st.append(cmd('repair-order',id=900,target=target(SHIP,901)))
 st.append(cmd('repair-plot',1000.25,id=900,dt=bits(1000.25-1000),dodged=False,mine_launcher=False,mine_threat=False,weapon=weapon(),target=tgt(sector=1,fraction=0.5)))
 # Station repair: always needs repair; live and friendly → fire.
 st.append(cmd('repair-order',id=900,target=None,station=100))
 st.append(cmd('repair-plot',1000.30,id=900,dt=bits(1000.30-1000),dodged=False,mine_launcher=False,mine_threat=False,weapon=weapon(),target=tgt(station=True,position=(0,0,-150),radius=100.0)))
 # P299 credit: plain hull and the doubled threat-to-station hull; the
 # over-repair tail is clipped before the credit (Ship.cs:5553-5568).
 st.append(cmd('set',id=901,fraction=bits(0.5)))
 st.append(cmd('set',id=904,fraction=bits(0.5)))
 st.append(cmd('credit',target=901,launcher=900,type=0,amount=bits(-10),restored=bits(0.1),threat=False))
 st.append(cmd('credit',target=904,launcher=900,type=0,amount=bits(-10),restored=bits(0.1),threat=True))
 st.append(cmd('set',id=901,fraction=bits(0.9)))
 st.append(cmd('credit',target=901,launcher=900,type=0,amount=bits(-50),restored=bits(f32(0.5-f32(f32(0.9+0.5)-1.0))),threat=False))
 return s

# ── Chatter cues ──────────────────────────────────────────────────────────
def chatter():
 s=base([wingman(0,parts=[nanite_weapon()]),ship(1,side=1,flag=1,pos=(0,0,-1500)),ship(2,side=1,flag=2,pos=(400,0,0))],[station(100,position=(0,0,-150))],watch=[900])
 st=s['steps']
 # Every drone-family cue resolves to its native stem; other families do not.
 for sound in [1323,1327,1328,1329,1331,1332,1337,1342,1343,1396,9999]:
  st.append(dict(mode='cue',sound=sound))
 # The range-state switch cue from the real combat plot (Ship.NpcUpdates.cs:326):
 # t >= 1.5x lifespan (the target sits ~5s out at speed 300 vs lifespan 3),
 # the 0x40 investigate bit and a nearer priority target (902).
 st.append(cmd('attack',id=900,target=target(SHIP,901)))
 st.append(cmd('set',id=900,behaviour=0x62,timeRanAway=time(990),lastUpdate=time(1000)))
 st.append(cmd('combat',1001,id=900,priority=ref_of(SHIP,902)))
 # The combat plot's own control writes are H45's flight-AI territory (proven
 # there); reset both arms to neutral so this slice compares the cue only.
 st.append(cmd('set',id=900,controls=[bits(0),bits(0),bits(0),bits(-1)]))
 # The resupply plea (Ship.cs:8649).
 st.append(cmd('resupply',1002,id=900,facts=dict(gate=True,npc=True,pilot=2,dead=False,docked=False,parent=False,land_on_carrier=False,own=900,position=[bits(0),bits(0),bits(0)],
  stations=[dict(id=100,friendly=True,reload=True,position=[bits(0),bits(0),bits(-150)])],carriers=[],fallback=None)))
 return s

# ── Every support drone class in one tape ─────────────────────────────────
def classes():
 s=base([wingman(0,parts=[nanite_weapon()]),ship(1,cap=0x482),wingman(2,cap=0x92),ship(3,side=1,flag=1),ship(4,cap=0x282,pos=(0,0,-100)),wingman(5,sector=1),ship(6,side=1,flag=2,pos=(200,0,0))],
  stations=[station(100,position=(0,0,-150))],warps=[transit.warp(10,1,11,0,position=(150,0,0))],probes=[probe()],
  sectorCount=2,watch=[900,901,902,903,904,905])
 st=s['steps']
 # Combat wingman: accepted attack, priority interruption with chatter.
 st.append(cmd('attack',id=900,target=target(SHIP,903)))
 st.append(cmd('set',id=900,goto=dict(kind=0,sector=0,position=[bits(0),bits(0),bits(0)]),cooldown=0))
 st.append(cmd('set',id=900,behaviour=0xA2,timeRanAway=time(990)))
 st.append(cmd('travel',1001,id=900,active=seen(903,'ship',0,(0,0,0),flag=True),accepted=ref_of(SHIP,903),reacquire=False,priority=dict(handle=903,ref=ref_of(SHIP,903))))
 # Carrier re-task after relaunch.
 st.append(cmd('accepted',id=902,target=target(SHIP,901),cid=5))
 st.append(cmd('retask',lander=902,carrier=901,carrier_ref=ref_of(SHIP,901),accepted=ref_of(SHIP,901),accepted_id=5,pilot=2,autopilot=True))
 # Resupply wingman: carrier leg then arrival.
 st.append(cmd('resupply',1002,id=902,facts=dict(gate=True,npc=True,pilot=2,dead=False,docked=False,parent=False,land_on_carrier=True,own=902,position=[bits(0),bits(0),bits(0)],stations=[],carriers=[dict(handle=901,same_side=True,dead=False,carrier=True,position=[bits(10),bits(0),bits(0)])],fallback=None)))
 st.append(cmd('set',id=902,ammo=3))
 st.append(cmd('preplot',1003,id=902,parent=False,building=False,carrier=None))
 # Repairer: ship order, fire plot, doubled credit on the threat hull.
 st.append(cmd('set',id=904,fraction=bits(0.5)))
 st.append(cmd('repair-order',id=900,target=target(SHIP,904)))
 st.append(cmd('repair-plot',1000.20,id=900,dt=bits(1000.20-1000),dodged=False,mine_launcher=False,mine_threat=False,
  weapon=dict(power=bits(-20),speed=bits(300),lifespan=bits(3),ammo=False,speed_ammo=bits(1),absolute=False),
  target=dict(station=False,dead=False,docked=False,sector=0,friendly=True,live=True,present=True,position=[bits(0),bits(0),bits(-100)],velocity=[0,0,0],radius=bits(5),fraction=bits(0.5))))
 st.append(cmd('set',id=904,fraction=bits(0.5)))
 st.append(cmd('credit',target=904,launcher=900,type=0,amount=bits(-10),restored=bits(0.1),threat=True))
 # Station targets and the cross-cluster fallback.
 st.append(cmd('attack',id=905,target=target(STATION,100)))
 st.append(cmd('repair-order',id=900,target=None,station=100))
 return s

def live_chain():
 """The RS-H36..H45 live benchmark cadence (fixtures/stages/live.script.json,
 derived from v1/combat.json): the same 1,200 tick dt stamps, extended with a
 combat wingman, a carrier/lander pair, a nanite repairer and a resupply
 wingman. The chain's own ships ride as sector-1 context models (their motion
 belongs to the H36..H45 oracles); every support-job event, repair value and
 the draw count must agree per tick across the two arms."""
 src=json.loads((ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json').read_text())
 ships=[]
 # All chain context models ride in sector 1; sector 0 stays the support
 # stage so the priority scans see only the scripted drones.
 for k,m in enumerate(src['models']):
  ships.append(dict(id=m['id']+3000,hull=hull(700+k),pose=m['initial'],side=k%2,sector=1,station=None,npc=False,pilot=10,parts=[]))
 # The support drones (sector 0).
 ships += [wingman(50,pos=(0,0,0)),ship(51,side=1,pos=(300,0,0),flag=51),
  wingman(52,pos=(0,0,-50),parts=[nanite_weapon()]),ship(53,pos=(0,0,-150)),
  ship(55,cap=0x482,pos=(2000,0,0)),wingman(56,cap=0x92,pos=(2000,0,0)),
  wingman(57,pos=(4000,0,0)),ship(58,cap=0x282,pos=(0,0,-250))]
 s=base(ships,[station(100,position=(4000,0,-100))],sectorCount=2,watch=[950,951,952,953,955,956,957,958])
 now=1000.0
 weapon=dict(power=bits(-20),speed=bits(300),lifespan=bits(3),ammo=False,speed_ammo=bits(1),absolute=False)
 def repair_target(fraction):
  return dict(station=False,dead=False,docked=False,sector=0,friendly=True,live=True,present=True,
   position=[bits(0),bits(0),bits(-150)],velocity=[0,0,0],radius=bits(5),fraction=bits(fraction))
 for tick,t in enumerate(src['ticks']):
  now+=struct.unpack('>d',bytes.fromhex(t['dt']))[0]
  if tick==0:
   # The combat wingman accepts its attack order once at the start; the
   # resupply wingman keeps an accepted order too, so the pre-plot's plan
   # validation never re-decides a default attack after the trip ends.
   s['steps'].append(cmd('attack',now,id=950,target=target(SHIP,951)))
   s['steps'].append(cmd('attack',now,id=957,target=target(SHIP,951)))
  # Wingman: periodic scan; every 100 ticks a priority interruption fires.
  s['steps'].append(cmd('travel',now,id=950,active=seen(951,'ship',0,(300,0,0),flag=True),accepted=ref_of(SHIP,951),reacquire=False,priority=None))
  if tick%100==50:
   s['steps'].append(cmd('set',now,id=950,goto=dict(kind=0,sector=0,position=[bits(0),bits(0),bits(0)])))
   s['steps'].append(cmd('set',now,id=950,behaviour=0x62,timeRanAway=time(now-20)))
   s['steps'].append(cmd('travel',now,id=950,active=seen(951,'ship',0,(300,0,0),flag=True),accepted=ref_of(SHIP,951),reacquire=False,priority=dict(handle=951,ref=ref_of(SHIP,951))))
  # Repairer: order once, plot every 10 ticks, credit every 100 ticks.
  if tick==0:
   s['steps'].append(cmd('set',now,id=953,fraction=bits(0.5)))
   s['steps'].append(cmd('set',now,id=958,fraction=bits(0.5)))
   s['steps'].append(cmd('repair-order',now,id=952,target=target(SHIP,953)))
  if tick%10==0:
   s['steps'].append(cmd('repair-plot',now,id=952,dt=bits(now-1000),dodged=False,mine_launcher=False,mine_threat=False,weapon=weapon,target=repair_target(0.5)))
  if tick%100==0 and tick>0:
   # Reset the hull before each credit so every round is an unclipped 0.1
   # (the over-repair clip case is covered by the repair suite).
   s['steps'].append(cmd('set',now,id=958,fraction=bits(0.5)))
   s['steps'].append(cmd('credit',now,target=958,launcher=952,type=0,amount=bits(-10),restored=bits(0.1),threat=True))
  # Carrier/lander: accepted goto at tick 0, re-tasked at tick 600.
  if tick==0:
   s['steps'].append(cmd('set',now,id=956,goto=dict(kind=1,sector=0,position=[bits(0),bits(0),bits(0)])))
   s['steps'].append(cmd('accepted',now,id=956,target=target(SHIP,955),cid=5))
  if tick==600:
   s['steps'].append(cmd('retask',now,lander=956,carrier=955,carrier_ref=ref_of(SHIP,955),accepted=ref_of(SHIP,955),accepted_id=5,pilot=2,autopilot=True))
  # Resupply wingman: depleted at tick 300, ammo arrives at tick 320.
  if tick==300:
   s['steps'].append(cmd('resupply',now,id=957,facts=dict(gate=True,npc=True,pilot=2,dead=False,docked=False,parent=False,land_on_carrier=False,own=957,position=[bits(4000),bits(0),bits(0)],
    stations=[dict(id=100,friendly=True,reload=True,position=[bits(4000),bits(0),bits(-100)])],carriers=[],fallback=None)))
  if tick==320:
   s['steps'].append(cmd('set',now,id=957,ammo=5))
  if tick==330:
   s['steps'].append(cmd('preplot',now,id=957,parent=False,building=False,carrier=None))
 return s

def benchmark(n):
 # The item-5 benchmark tape: n support drones (half wingmen, a quarter
 # repairers, the rest resupply askers) plus the enemy/target/station context.
 nw=n//2;nr=n//4;ns=n-nw-nr
 ships=[]
 for i in range(nw):ships.append(dict(id=1000+i,hull=hull(1000+i),pose=pose(),side=0,sector=0,station=None,npc=True,pilot=2,parts=[]))
 ships.append(dict(id=901,hull=hull(901),pose=pose(300,0,0),side=1,sector=0,station=None,npc=False,pilot=10,parts=[],flag=901))
 ships.append(dict(id=902,hull=hull(902),pose=pose(0,0,-100),side=0,sector=0,station=None,npc=False,pilot=10,parts=[]))
 for i in range(nr):ships.append(dict(id=1100+i,hull=hull(1100+i),pose=pose(),side=0,sector=0,station=None,npc=True,pilot=2,parts=[nanite_weapon()]))
 for i in range(ns):ships.append(dict(id=1200+i,hull=hull(1200+i),pose=pose(),side=0,sector=0,station=None,npc=True,pilot=2,parts=[]))
 return base(ships,[station(100,position=(100,0,0))],watch=[])

def suites():
 for name,fn in [('wingman-attack',wingman_attack),('wingman-visibility',wingman_visibility),('carrier',carrier),('resupply',resupply),('repair',repair),('chatter',chatter),('classes',classes),('live-chain',live_chain)]:
  yield name,fn()

 import defend_retreat
 yield from defend_retreat.suites()
