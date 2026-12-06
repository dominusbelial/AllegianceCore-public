#!/usr/bin/env python3
"""Authored public synthetic socket actions, no C# expected outcomes here."""
import json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
DEST=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/tcp-read'

def outer(kind,body):return bytes([kind])+len(body).to_bytes(4,'little')+body

def connect(n):return {'op':'connect','connection':n}
def send(n,b,until='pending',**kw):return {'op':'send','connection':n,'hex':b.hex(),'until':until,**kw}
def greet(n,name=b'pilot',**kw):return send(n,outer(1,name),'joined',pending=0,**kw)
def packet(n,b=b'\xff'*4,**kw):return send(n,outer(2,b),'packet',**kw)
def eof(n):return {'op':'eof','connection':n}
def end(n):return {'op':'shutdown','connection':n}
def script(name,actions,**kw):
    settings={'maxConnections':8,'maxPerIp':8,'maxPending':8,'maxFrame':65536,'greetMs':2000,'frameMs':1000,'idleMs':20000}|kw
    (DEST/(name+'.script.json')).write_text(json.dumps({'settings':settings,'actions':actions},indent=2)+'\n')

def main():
    script('pending-cap',[
        connect(1),connect(2),greet(1),connect(3),greet(3),packet(1,chunk=1),
        send(3,outer(2,b'\xff'*4)*2,'packet',packets=2),eof(3),connect(4),eof(4),packet(1),end(1)],maxPending=1)
    for name,settings in [('total-cap',{'maxConnections':2}),('per-ip-cap',{'maxPerIp':2})]:
        script(name,[connect(1),greet(1),connect(2),greet(2),connect(3),eof(2),connect(4),greet(4),packet(1),packet(4),end(1)],**settings)
    actions=[connect(1),greet(1)]
    for n,b in enumerate([outer(2,b''),bytes([1])+int(4097).to_bytes(4,'little'),bytes([1])+int(2**32-1).to_bytes(4,'little')],2):
        actions += [connect(n),send(n,b,'closed'),packet(1)]
    actions += [connect(5),eof(5),connect(6),send(6,b'\x01\x04'),eof(6),connect(7),send(7,outer(1,b'abcd')[:-1]),eof(7),packet(1),end(1)]
    script('greeting-refusals',actions)
    actions=[connect(1),greet(1)]
    for n,b in enumerate([outer(2,bytes(k)) for k in range(4)]+[outer(1,b'1234'),bytes([2])+int(65).to_bytes(4,'little'),bytes([2])+int(2**32-1).to_bytes(4,'little')],2):
        actions += [connect(n),greet(n),send(n,b,'closed'),packet(1)]
    actions += [connect(9),greet(9),send(9,b'\x02\x04'),eof(9),connect(10),greet(10),send(10,outer(2,b'1234')[:-1]),eof(10),packet(1,bytes(64)),end(1)]
    script('data-refusals',actions,maxFrame=64)
    script('greet-timeout',[connect(1),greet(1),connect(2),send(2,b'\x01\x04'),{'op':'expire','connection':2},packet(1),end(1)],greetMs=300)
    script('greet-silent-timeout',[connect(1),greet(1),connect(2),{'op':'expire','connection':2},packet(1),end(1)],greetMs=300)
    script('frame-deadline',[connect(1),greet(1),connect(2),greet(2),send(2,b'\x02'),{'op':'observe','connection':2,'delayMs':600},packet(1),end(1)],frameMs=200)
    script('body-deadline',[connect(1),greet(1),connect(2),greet(2),send(2,outer(2,b'12345678')[:-1]),{'op':'observe','connection':2,'delayMs':600},packet(1),end(1)],frameMs=200)
    script('idle-deadline',[connect(1),greet(1),{'op':'expire','connection':1},end(1)],idleMs=300)
    script('greeting-boundary',[connect(1),greet(1,b'A'*4096,chunk=127),packet(1),end(1)])
    script('greeting-empty',[connect(1),greet(1,b''),packet(1),end(1)])
    script('greeting-utf8',[connect(1),greet(1,'piloto-\u00e9-\U0001f680'.encode()),packet(1),end(1)])
    for name,raw in [('utf8-invalid',bytes([0xc0,0xaf,0xed,0xa0,0x80,0xff])),('utf8-truncated',bytes([0xf0,0x9f,0x9a]))]:
        script('greeting-'+name,[connect(1),greet(1,raw),packet(1),end(1)])
    script('greet-dribble-deadline',[connect(1),greet(1),connect(2),send(2,outer(1,b'abcd')[:-3]),{'op':'observe','connection':2,'delayMs':350},send(2,b'b'),{'op':'observe','connection':2,'delayMs':600},packet(1),end(1)],greetMs=700)
    script('idle-then-frame',[connect(1),greet(1),{'op':'observe','connection':1,'delayMs':350},send(1,b'\x02'),{'op':'observe','connection':1,'delayMs':600},send(1,outer(2,b'\xff'*4)[1:],'packet'),end(1)],idleMs=600,frameMs=1000)
    script('cap-precedence-total',[connect(1),connect(2),eof(1),end(1)],maxConnections=1,maxPerIp=1,maxPending=1)
    script('cap-precedence-ip',[connect(1),connect(2),eof(1),end(1)],maxPerIp=1,maxPending=1)
    script('shutdown-pending',[connect(1),end(1)])
if __name__=='__main__':main()
