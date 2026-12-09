"""Public synthetic pose tapes. No corpus-derived ships or media."""
import json
from pathlib import Path
HERE=Path(__file__).resolve().parent

def base(native=True,gate=True,sides=2,n=12):
 return dict(native=native,gate=gate,sides=sides,sectors=2,sample=True,
  ships=[dict(id=100+j,side=j%sides,pos=[j*900,0,0],vel=[1,2,3],ammo=1)for j in range(n)],
  peers=[dict(id=700+j,ship=j)for j in range(8)],steps=[])

def suites():
 for native in [True,False]:
  for gate in [True,False]:
   t=base(native,gate)
   t['steps']=[dict(tick=0,fail=True),dict(tick=1),dict(tick=2,changes=[dict(ship=1,ripcord=True,pos=[950,5,-3])]),dict(tick=3,changes=[dict(ship=1,ripcord=False)]),dict(tick=100),dict(tick=101,changes=[dict(ship=2,side=1)]),dict(tick=103,changes=[dict(ship=0,pos=[50,0,0])]),dict(tick=104,leave=707),dict(tick=105,join=dict(id=800,ship=11)),dict(tick=205)]
   yield f'p1089-{int(native)}-{int(gate)}',t
 t=base(n=70);t['peers']=[dict(id=700+j,ship=j)for j in range(4)];t['min_hz']=0
 t['ships'][0]['target']=69
 t['steps']=[dict(tick=i,changes=[dict(ship=j,pos=[j*30+i*2,j%3,0])for j in range(70)])for i in range(12)]
 yield 'quota-ties-density',t
 t=base(n=30);t['peers']=[dict(id=701,ship=0)];t['min_hz']=2
 t['steps']=[dict(tick=i,now=i/4,changes=[dict(ship=j,deviation=100)for j in range(1,5)])for i in range(10)]
 yield 'age-floor-starvation',t
 t=base(n=8);t['ships'][1]['parent']=0;t['peers']=[dict(id=700+j,ship=j)for j in range(4)]
 t['steps']=[dict(tick=0,mission_time=1000,relay=dict(ship=1,time_ms=1000000)),dict(tick=1,changes=[dict(ship=0,pos=[100,200,300])]),dict(tick=2,mission_time=1001.5,relay=dict(ship=1,time_ms=1000000)),dict(tick=3,mission_time=1001.5001,relay=dict(ship=1,time_ms=1000000)),dict(tick=4),dict(tick=5,changes=[dict(ship=1,state=16384)])]
 yield 'moving-parent-turret',t
 for sides in [2,4]:
  t=base(sides=sides);t['tiers']=True;t['promotion_epsilon']=10
  t['ships'][0]['target']=7
  t['steps']=[dict(tick=i,changes=[dict(ship=9,pos=[8100+i*200,0,0])])for i in range(15)]
  t['steps'] += [dict(tick=20,changes=[dict(ship=0,sector=1)]),dict(tick=21),dict(tick=22,changes=[dict(ship=0,sector=0)]),dict(tick=23,changes=[dict(ship=8,cloak=1)]),dict(tick=24,changes=[dict(ship=8,cloak=0)])]
  yield f'tiers-{sides}-sides',t
 t=base(n=2);t['peers']=[dict(id=1,ship=0),dict(id=2,ship=1)]
 t['steps']=[dict(tick=900,changes=[dict(ship=0,pos=[10,20,30]),dict(ship=1,pos=[900,300,600])]),dict(tick=901,changes=[dict(ship=0,pos=[11,22,33]),dict(ship=1,pos=[910,305,620])])]
 yield 'live-session',t

 for reuse in [False,True]:
  t=base(sides=4,n=16);t.update(tiers=True,reuse=reuse,alliances=[0,0,1,1],promotion_epsilon=10)
  t['ships'][0]['target']=7;t['ships'][0]['weapon_range']=4500
  t['ships'][3]['weapon_range']=8000
  t['steps']=[dict(tick=i,changes=[dict(ship=j,pos=[j*900+i*3,j*7-i,j%2*200],controls=[.25,-.5,.125,.75],orientation=[0,0,1,0,1,0,-1,0,0],turn_rates=[.1,-.2,.3],power=.7,ore=.2,ammo=.3,hull_frac=.6,shield=.2,mining=i%2==0)for j in range(16)])for i in range(8)]
  for ship in t['ships']:ship['energy']=.5
  t['steps'] += [dict(tick=10,changes=[dict(ship=0,shield=.25)]),dict(tick=11)]
  yield f'motion-fields-allies-reuse-{int(reuse)}',t

 t=base(n=8);t['ships'][1]['parent']=0;t['ships'][2]['parent']=1;t['peers']=[dict(id=700+j,ship=j)for j in range(4)]
 t['steps']=[dict(tick=i,changes=[dict(ship=0,pos=[i*100,0,0]),dict(ship=1,pos=[900+i*25,0,0])])for i in range(3)]
 yield 'nested-parent-source',t

 for hz in [0,2]:
  for sample in [False,True]:
   t=base(n=8);t.update(min_hz=hz,sample=sample)
   t['steps']=[dict(tick=i,changes=[dict(ship=1,pos=[900+i,0,0])])for i in range(3)]
   yield f'p1088-floor-{hz}-sample-{int(sample)}',t

def write():
 (HERE/'scripts').mkdir(exist_ok=True)
 for name,t in suites():(HERE/'scripts'/f'{name}.json').write_text(json.dumps(t,separators=(',',':'))+'\n')
if __name__=='__main__':write()
