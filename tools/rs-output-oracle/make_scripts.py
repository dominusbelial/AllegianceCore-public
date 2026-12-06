#!/usr/bin/env python3
"""Public authored action scripts only; contains no expected output."""
import json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
DEST=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/output'
def enqueue(value,key=0,guaranteed=True,**kw):
    return dict(op='enqueue',hex=bytes([value]*4).hex(),key=key,guaranteed=guaranteed,**kw)
def drain(n=1000000,outcome='sent',**kw):return dict(op='drain',bytes=n,outcome=outcome,**kw)
def main():
    DEST.mkdir(exist_ok=True)
    for mode in ['pool','legacy']:
      for batch in [False,True]:
        cases={}
        for n in range(10):
          cases[f'partial-{n}']=[enqueue(1,7,False),drain(n),enqueue(2,7,False),enqueue(3,7,True),enqueue(4),drain(0,'blocked'),drain(),drain(),drain(),drain()]
        cases['priority']=[enqueue(1,1,False),enqueue(2,2,False),enqueue(3,1,True),enqueue(4),enqueue(5,0,False),drain(),drain(),drain(),drain(),drain()]
        cases['gather']=[enqueue(1),enqueue(2,1,False),enqueue(3,2,False),drain(13),enqueue(4,1,False),enqueue(5),drain(0,'blocked'),drain(),drain(),drain(),drain()]
        cases['flush']=[enqueue(1,1,False),enqueue(2),drain(1),dict(op='flush'),enqueue(3),drain(),drain(),drain()]
        cases['flush-expiry']=[enqueue(1),drain(1),dict(op='flush'),dict(op='expire'),drain()]
        cases['flush-empty']=[dict(op='flush'),enqueue(1),drain()]
        cases['timeout']=[enqueue(1),enqueue(2,1,False),drain(1),drain(0,'timeout'),enqueue(3),drain()]
        cases['error']=[enqueue(1),drain(0,'error'),drain()]
        cases['zero-progress']=[enqueue(1),drain(0),drain()]
        cases['no-progress']=[enqueue(1),dict(op='stale'),enqueue(2),drain()]
        cases['human-flow']=[dict(op='human',value=True),enqueue(1),dict(op='stale'),enqueue(2),drain(),drain()]
        cases['shed']=[enqueue(1,1,False),enqueue(2,2,True),enqueue(3),enqueue(4,2,True),drain(),drain()]
        cases['hard-cap']=[dict(op='human',value=True)]+[enqueue(i) for i in range(1,6)]+[drain()]
        cases['overflow']=[enqueue(1),enqueue(2),dict(op='overflow'),enqueue(3),drain()]
        cases['park']=[enqueue(1,1,False),enqueue(2,0,False),enqueue(3),drain(),drain(),drain()]
        cases['fanout']=[dict(op='fanout',hex='01020304',targets=[1,2,3],key=1,guaranteed=False),enqueue(2,connection=2)]+[drain(connection=i) for i in [1,2,3,2]]
        for name,actions in cases.items():
          root=dict(mode=mode,batch=batch,actions=actions)
          if name in ['shed','overflow']:root['capacity']=15
          if name=='hard-cap':root['hardCap']=30
          if name=='park':root['park']=True
          if name=='fanout':root['connections']=3
          path=DEST/f'{name}.{mode}.{"batch" if batch else "single"}.script.json'
          path.write_text(json.dumps(root,indent=2,sort_keys=True)+'\n')
    mux_actions=[dict(op='join',listener=0,inner=4294967295),dict(op='join',listener=1,inner=4294967295),dict(op='join',listener=0,inner=0),dict(op='join',listener=0,inner=2147483648),dict(op='join',listener=0,inner=4294967295),dict(op='fanout',targets=[1,2,3,4,99],hex='01020304',key=-2147483648,guaranteed=True),dict(op='receive',listener=1,inner=4294967295,hex='05060708'),dict(op='leave',listener=0,inner=4294967295),dict(op='enqueue',connection=1,hex='05060708'),dict(op='join',listener=0,inner=4294967295),dict(op='enqueue',connection=6,hex='090a0b0c'),dict(op='receive',listener=0,inner=111,hex='0000')]
    for name,cursor,actions in [('mux',0,mux_actions),('mux-exhaustion',4294967294,[dict(op='join',listener=0,inner=0),dict(op='join',listener=1,inner=4294967295),dict(op='leave',listener=0,inner=0),dict(op='join',listener=0,inner=1)])]:
      (DEST/f'{name}.script.json').write_text(json.dumps(dict(mode='pool',batch=False,connections=0,listeners=2,cursor=cursor,actions=actions),indent=2,sort_keys=True)+'\n')
if __name__=='__main__':main()
