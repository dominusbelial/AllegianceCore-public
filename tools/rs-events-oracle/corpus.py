#!/usr/bin/env python3
"""Public synthetic, deterministic event tapes. Inputs, never oracle output."""
import copy,itertools,json
from pathlib import Path
HERE=Path(__file__).resolve().parent

def base(sides=2,batch=True,cull=False):
 return dict(sides=sides,sectors=2,batch=batch,cull=cull,ships=[dict(id=j+1,side=j,sector=0,pos=[j*100,0,0],vel=[0,0,0])for j in range(sides)],peers=[dict(id=j+1,ship=j)for j in range(sides)],steps=[])
def shot(source=0,**kw):return dict(op='shot',source=source,**kw)
def step(tick,actions,**kw):return dict(tick=tick,actions=actions,**kw)
def tapes():
 for sides,batch,cull,reuse in itertools.product([2,4],[False,True],[False,True],[False,True]):
  w=base(sides,batch,cull);w['reuse']=reuse
  w['ships'][1]['pos']=[30000,0,0]
  w['steps']=[step(1,[shot(),shot(1),dict(op='hit',source=0,pos=[1.125,2.25,3.5]),dict(op='boundary',peer=1),shot()],periodic=True),step(10,[dict(op='change',ship=0,cloak=.3,seen=[]),shot()],periodic=True),step(11,[dict(op='change',ship=0,seen=list(range(sides))),shot()]),step(20,[dict(op='prune'),dict(op='change',ship=0,cloak=1),shot(),dict(op='leave',peer=2),shot(1)])]
  yield f'fire-{sides}-batch{int(batch)}-cull{int(cull)}-pool{int(reuse)}',w
 for batch in [False,True]:
  w=base(batch=batch);w['ships'][0]['lock']=dict(target=1,fraction=.65,amount=3,mounted=1,loaded=999)
  w['steps']=[step(1,[dict(op='missile',source=0,target=1),shot()]),step(2,[dict(op='change',ship=0,cloak=.2),dict(op='prune')]),step(3,[dict(op='damage',victim=2,attacker=1),dict(op='hit',source=0,target=2),dict(op='destroy',missile=0)]),step(4,[])]
  yield f'missile-lock-track-hit-{int(batch)}',w
 w=base(4);w['stations']=[dict(id=30,side=0,sector=0,seen=[0,1,2,3]),dict(id=31,side=0,sector=1,seen=[0,1,2,3])];w['rocks']=[dict(id=50,sector=0,ore=98.75,seen=[0,2])];w['probes']=[dict(id=60,sector=0,side=0,launcher=0,pos=[10,20,30],seen=[0,1,2],fraction=.8)]
 w['steps']=[step(1,[dict(op='dirty',side=0),dict(op='objective'),dict(op='change',ship=0,mining=0,ore=10),shot(probe=True)]),step(10,[dict(op='station',station=0,hull=.6,shield=.3),dict(op='rock',rock=0,ore=50.999,fraction=.75),dict(op='probe',probe=0,fraction=.4),dict(op='change',ship=0,ore=95),dict(op='objective'),dict(op='static_hit',rock=0)]),step(11,[dict(op='station_remove',station=1),dict(op='objective'),dict(op='change',ship=0,mining=-1,ore=100),dict(op='dirty',side=2)]),step(20,[dict(op='objective')])]
 yield 'objects-miner-objective-four-sides',w
 w=base(4);w['ships'] += [dict(id=5,side=1,sector=1,pos=[0,0,0]),dict(id=6,side=2,sector=0,pos=[0,0,0])];w['peers'] += [dict(id=5,ship=4),dict(id=6,ship=5)]
 w['steps']=[step(1,[dict(op='collision',first=0,second=1)]),step(2,[dict(op='change',ship=0,cloak=.2,seen=[2]),dict(op='collision',first=0)]),step(3,[dict(op='leave',peer=2),dict(op='collision',first=0,second=1)]),step(4,[dict(op='change',ship=0,side=2),dict(op='collision',first=0,second=1)])]
 yield 'collision-seat-change-departure',w
 w=base();
 for ship in w['ships']:ship['state']=32768
 w['steps']=[step(900,[dict(op='change',ship=0,pos=[10,20,30],vel=[1,2,3]),dict(op='change',ship=1,pos=[900,300,600],vel=[1,2,3]),shot(0,pos=[10,20,30]),shot(1,pos=[900,300,600])]),step(901,[dict(op='change',ship=0,pos=[11,22,33]),dict(op='change',ship=1,pos=[910,305,620]),shot(0,pos=[11,22,33]),shot(1,pos=[910,305,620])])]
 yield 'live-session',w
 # Every compact tag and exact fallback. Negative hemisphere and nearest-even ties.
 w=base();w['steps']=[step(1,[shot(vel=[1.125,-2.25,100]),shot(vel=[500,-700,100]),shot(vel=[1,2,3],life=20),dict(op='hit',source=0,pos=[.0078125,-.0234375,3.5],normal=[0,0,-1]),dict(op='hit',source=0,pos=[2000000,0,0],normal=[2,0,0])],periodic=False)]
 yield 'all-gunfire-tags',w

 for batch in [False,True]:
  w=base(batch=batch);w['steps']=[step(1,[dict(op='prepare_round',source=0),dict(op='emit_round',round=0)],periodic=False),step(2,[dict(op='warp_ship',ship=0,sector=1),dict(op='emit_round',round=0),dict(op='impact_round',round=0)],periodic=False),step(3,[shot(sector=1)],periodic=False),step(4,[dict(op='impact_round',round=0)],periodic=False)]
  yield f'launcher-sector-retirement-{int(batch)}',w
 w=base();w['stations']=[dict(id=30,side=0,sector=0,seen=[0,1],consumed=0,stale=[0,1])];w['rocks']=[dict(id=50,sector=0,seen=[0,1],removed=True)];w['steps']=[step(10,[]),step(20,[])]
 yield 'station-consumed-rock-retirement',w
 # Actual native pre-update path versus post-update wrappers, composed with
 # H61 and H62; all ordered bytes, including statuses and poses, are compared.
 for native_order,stage,native_pose,gate,reuse,parallel in itertools.product([False,True],[0,1,2],[False,True],[False,True],[False,True],[False,True]):
  w=base();w.update(cluster_info=True,full=True,native_order=native_order,stage=stage,native_pose=native_pose,gate=gate,reuse=reuse,parallel=parallel)
  w['ships'][1]['side']=0
  w['ships'] += [dict(id=3,side=1,sector=0,pos=[600,0,0],seen=[0]),dict(id=4,side=0,sector=0,pos=[300,0,0],npc=True,pilot=0)]
  w['peers'].append(dict(id=3,ship=2))
  w['steps']=[step(10,[shot()]),step(11,[dict(op='change',ship=0,pos=[5,6,7],seen=[1]),shot(0,pos=[5,6,7]),dict(op='change',ship=1,parent=0)]),step(12,[dict(op='change',ship=0,seen=[],version=1),dict(op='change',ship=1,parent=-1,docked=True),dict(op='stage',stage=2),shot()]),step(40,[dict(op='change',ship=1,docked=False)]),step(111,[]),step(211,[])]
  yield f'schedule-order{int(native_order)}-stage{stage}-pose{int(native_pose)}-gate{int(gate)}-pool{int(reuse)}-parallel{int(parallel)}',w

def write():
 for name,w in tapes():(HERE/'scripts'/f'{name}.json').write_text(json.dumps(w,separators=(',',':'))+'\n')
if __name__=='__main__':write()
