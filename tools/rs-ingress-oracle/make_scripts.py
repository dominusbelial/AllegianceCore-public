#!/usr/bin/env python3
"""Public H26 inputs, sourced from P1101IngressTests.Captured and tick recipe.

No production rule is implemented here; the two executables independently run
these arrivals through ServerHost and Ingress. No ALJ format is added.
"""
import json
from pathlib import Path
import zlib
ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/ingress'
CAPTURED=[
 '10002300010000000000000000000000589bc3df',
 '10002300020000000000000000000000a8495da8',
 '10002300030000000000000000000000c705f833',
 '1000230004000000000000000000000048ec6047',
]
def packet(body):
    crc=(zlib.crc32(body)^0xffffffff) or 1
    return (body+crc.to_bytes(4,'little')).hex()
def join(p):return {'op':'join','peer':p}
def receive(p,hex=CAPTURED[0],**kw):return {'op':'packet','peer':p,'hex':hex,**kw}
def drain(**kw):return {'op':'drain',**kw}
def main():
    OUT.mkdir(parents=True,exist_ok=True)
    cases={}
    actions=[]
    for peer in [3,1,2]:
        actions += [join(peer)]+[receive(peer,h,owned=True) for h in CAPTURED]+[{'op':'leave','peer':peer}]
    actions += [drain(budget=4,share=2) for _ in range(6)]
    cases['p1101-six-drains']=({},actions)
    tiny=[join(1)]+[receive(1,h,owned=i%2==0) for i,h in enumerate(['','00','0000','000000',packet(b''),packet(bytes([4,0,255,127])),packet(bytes([2,0,2,0])),packet(bytes([4,0,35,0])),CAPTURED[0]])]+[drain(),drain()]
    cases['tiny-and-decode-errors']=({},tiny)
    cases['bytes-rollback']=({'maxBytes':200},[join(1),receive(1,packet(b'')),receive(1,packet(b'')),receive(1,''),receive(1,CAPTURED[0],owned=True),drain(),receive(1,''),drain()])
    cases['events-rollback']=({'maxBytes':1000,'maxEvents':2},[join(1),receive(1,packet(b'')),receive(1,''),receive(1,'00'),receive(1,CAPTURED[0],owned=True),drain(),receive(1,''),drain()])
    cases['handler-failure']=({},[join(1),receive(1),receive(1,CAPTURED[1]),join(2),receive(2),drain(hook={'peer':1,'kind':'packet','fail':True}),receive(1,CAPTURED[2]),drain()])
    actions=[receive(1,CAPTURED[2]),join(5),receive(5)]
    for nested in [False,True]:
        cases['nested-drain' if nested else 'reentry-cutoff']=({},[join(1),receive(1),receive(1,CAPTURED[1]),join(2),receive(2),drain(hook={'peer':1,'kind':'packet','actions':actions,'nested':nested,'fail':nested}),drain()])
    base=[join(1),receive(1,pending=True,token='slow'),{'op':'leave','peer':1},join(2),receive(2)]
    cases['late-ready']=({},base+[drain(),{'op':'ready','token':'slow'},drain(),receive(1),drain()])
    cases['boundary-cutoff']=({},base+[drain(boundary=[{'op':'ready','token':'slow'},join(8),receive(8)]),drain(),drain()])
    cases['pending-seam-unjoined']=({},[receive(9,pending=True,token='unjoined'),{'op':'leave','peer':9},drain(),{'op':'ready','token':'unjoined'},drain()])
    cases['mass-leave']=({},[{'op':'mass','count':513,'hex':CAPTURED[0]},drain(),drain()])
    cases['zero-and-negative-budgets']=({},[join(0),receive(0),join(4294967295),receive(4294967295),{'op':'lost'},drain(budget=0),drain(budget=-1),drain(budget=1,share=0),drain(budget=3,share=-1),drain()])
    # C# must not recreate an account when a queued receive releases after retire.
    cases['never-insert-release']=({},[join(1),receive(1),{'op':'remove','peer':1},drain(),drain()])
    for name,(settings,actions) in cases.items():
        for mode in [False,True]:
            script={'schema':'rs-h26-ingress-actions/1','settings':{'predecode':mode,**settings},'actions':actions}
            (OUT/f'{name}.{"on" if mode else "off"}.script.json').write_text(json.dumps(script,indent=2)+'\n')
if __name__=='__main__':main()
