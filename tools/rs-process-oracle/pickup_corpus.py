"""Public pickup command inputs; production C# supplies every expectation."""
import copy,json,struct
from economy_corpus import packet
from harness import FIXTURES

CASES=('basic','moving','remote','enemy','notpod','player','native','repeat','docked','norescue','priority','peer','native-remote')
def write():
 base=json.loads((FIXTURES/'live-rescue.json').read_text())
 base.update(session=True,commands=True,automation=True,observePickup=True,attach=[dict(peer=41,ship=900)])
 base['ships'][0].update(position=[3000,1000,-200],velocity=[0,0,0])
 base['ships'][1].update(pilot=2,position=[3000,1000,0],velocity=[0,0,0])
 base['ticks']=[dict(nowBits=struct.pack('>d',(i+1)*.05).hex(),controls=[]) for i in range(240)]
 for suffix in CASES:
  value=copy.deepcopy(base)
  if suffix not in ('basic','moving','native','repeat'):value['ticks']=value['ticks'][:120]
  if suffix=='moving':value['ships'][0]['velocity']=[25,0,-15]
  if suffix in ('remote','native-remote'):value['ships'][0]['sector']=1
  if suffix=='enemy':value['ships'][1].update(side=1,pilot=10)
  if suffix=='notpod':value['ships'][0]['hull']=0
  if suffix=='player':
   value['ships'][1]['pilot']=10
   value['attach'].append(dict(peer=42,ship=901))
  if suffix in ('native','repeat','native-remote'):value['nativeGoto']=True
  if suffix=='docked':value['ships'][0]['station']=100
  if suffix=='norescue':value['ships'][1]['hull']=0
  if suffix=='peer':
   value['ships'][1].update(pilot=10,position=[3000,1000,-200])
   value['attach'].append(dict(peer=42,ship=901))
   value['hostDeath']=True
  if suffix=='priority':
   value['ships'][0]['sector']=1
   value['pickupGoto']=[dict(ship=901,cluster=0,position=[6000,1000,0])]
  value['ticks'][0]['packets']=[dict(peer=41,hex=packet(struct.pack('<HHhhhbb',12,93,901,-1,-1,4,1)))]
  if suffix=='repeat':value['ticks'][10]['packets']=copy.deepcopy(value['ticks'][0]['packets'])
  (FIXTURES/('live-pickup-'+suffix+'.json')).write_text(json.dumps(value,separators=(',',':'))+'\n')
