#!/usr/bin/env python3
"""Synthetic input scripts only; expected outcomes come from C# execution."""
import json
from pathlib import Path
import struct
ROOT=Path(__file__).resolve().parents[2]
FIX=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/udp'
PAYLOAD=1144
EP='[::ffff:127.0.0.1]:41000'
EP2='[::ffff:127.0.0.1]:41001'

def var(v):
    out=bytearray()
    while v>=128:out.append((v&127)|128);v>>=7
    out.append(v);return out

def record(size=5,index=0,key=0,seq=1,flags=1,data=None):
    out=bytearray([flags])+var(key&0xffffffff)+var(seq)+var(size)
    if size>PAYLOAD:out+=var(index)
    if data is None:data=bytes((i*17+3)&255 for i in range(size))[index*PAYLOAD:(index+1)*PAYLOAD]
    return out+data

def raw(records=None,packet=2,kind=5,acks=(),**kw):
    if records is None:records=[record()]
    d=bytearray(32);struct.pack_into('<IB',d,0,0x32554441,kind)
    d[5]=len(acks);d[6]=len(records);struct.pack_into('<Q',d,24,packet)
    for a in acks:d+=var(a)
    for r in records:d+=r
    return dict(op='raw',hex=d.hex(),**kw)

def a(op,**kw):return dict(op=op,**kw)
def boot(endpoint=EP):return [a('hello',endpoint=endpoint),a('confirm',endpoint=endpoint)]
def greeting(**kw):return raw([record(5,seq=0,flags=3,data=b'Proof')],packet=1,**kw)
def run(name,actions,settings=None):
    (FIX/(name+'.script.json')).write_text(json.dumps(dict(settings=settings or {},actions=actions),indent=2)+'\n')

def main():
    FIX.mkdir(parents=True,exist_ok=True)
    run('handshake',boot()+[a('confirm'),greeting(),a('confirm'),raw([record(seq=1,data=b'hello')]),a('hello',nonce=32),a('confirm')])
    for name,extra in [('wrong-cookie',dict(xorOffset=32)),('wrong-nonce',dict(xorOffset=8)),('wrong-bucket',dict(xorOffset=24)),('wrong-endpoint',dict(endpoint=EP2,**{'from':EP})),('short-confirm',dict(truncate=63))]:
        run(name,[a('hello'),a('confirm',**extra),a('confirm'),greeting()])
    for offset in [0,4,5,6,7,8,24,31,32,47,48,63]:
        run(f'hello-flip-{offset}',[a('hello',xorOffset=offset),a('hello'),a('confirm'),greeting()])
    for nonce,utc in [(0,0),(255,-50),(127,9223372036854775800)]:
        run(f'cookie-boundary-{nonce}',[a('hello',nonce=nonce,utc=utc),a('confirm'),greeting()])
    unicode_name='pilot_🚀<&'.encode()
    run('unicode-greeting',boot()+[raw([record(len(unicode_name),seq=0,flags=3,data=unicode_name)],packet=1)])
    run('hello-length',[a('hello',truncate=7),a('hello',truncate=63),a('hello',truncate=65),a('hello',truncate=1201),*boot(),greeting()])
    run('challenge-budget',[a('hello') for _ in range(66)]+[a('hello',now=10015),a('hello',now=10016),a('hello',now=11016),a('confirm')])
    run('previous-bucket',[a('hello'),a('confirm',utc=1700000010),greeting()])
    run('expired-bucket',[a('hello'),a('confirm',utc=1700000020),a('hello'),a('confirm'),greeting()])
    run('future-bucket',[a('hello',utc=1700000010),a('confirm',utc=1700000000),a('confirm',utc=1700000010),greeting()])
    run('introduction',[a('hello',blocked=True),a('hello'),a('confirm',blocked=True),a('confirm'),a('confirm',blocked=True),a('hello',blocked=True),a('confirm',blocked=True),greeting(blocked=True)])
    for prop in ['maxConnections','maxPending','maxPerIp']:
        run(prop,boot()+boot(EP2)+[greeting(),a('confirm',endpoint=EP2)],{prop:1})
    run('ipv6',boot('[2001:db8::1]:41000')+[greeting(endpoint='[2001:db8::1]:41000'),raw(endpoint='[2001:db8::1]:41000')])
    run('ipv6-scope-per-ip',boot('[2001:db8::1%1]:41000')+boot('[2001:db8::1%2]:41001')+boot('[2001:db8::1%1]:41002'),{'maxPerIp':1})
    run('pending-timeout',boot()+[a('expire',now=13000),a('expire',now=13001),a('confirm'),a('expire',now=44001),a('confirm')])
    run('idle-timeout',boot()+[greeting(),a('expire',now=40000),a('expire',now=40001)])
    run('retired-token',boot()+[greeting(),raw([],kind=9,packet=0),a('confirm'),a('expire',now=40000),a('confirm'),a('expire',now=41001),a('hello'),a('confirm')])
    bad=[('invalid-packet-id',raw(packet=0)),('invalid-packet-count',raw([])),('invalid-record-truncated',raw([b'\1\0\x80'])),('invalid-record-size',raw([record(16777217,data=b'')])),('invalid-record-key',raw([b'\1'+var(1<<32)+var(1)+var(0)])),('invalid-record-varint',raw([b'\1\0'+b'\xff'*9+b'\x02'])),('invalid-fragment-length',raw([record(2000,index=3,data=b'')])),('invalid-fragment-short',raw([record(10,data=b'123')])),('invalid-fragment-index',raw([record(2288,index=2,data=b'')])),('invalid-fragment-flags',raw([record(flags=4)])),('invalid-frame-cap',raw([record(65537)])),('invalid-ordered-flags',raw([record(flags=0)])),('invalid-greeting-key',raw([record(flags=3,key=1,seq=0)])),('invalid-greeting-sequence',raw([record(flags=3,seq=1)])),('invalid-greeting-size',raw([record(129,flags=3,seq=0)])),('ordered-window',raw([record(seq=4098)])),('trailing-data',raw([record(data=b'hello')+b'X']))]
    for name,action in bad:run(name,boot()+[greeting(),action,raw()])
    run('missing-greeting',boot()+[raw([record(seq=0)])])
    run('header-ignore',boot()+[greeting(),raw([],kind=6,acks=[1],xorOffset=5,xor=65),raw([],kind=6,acks=[1],truncate=32),raw([],kind=7,xorOffset=6),raw([],kind=6,xorOffset=8),raw([],kind=7),raw([],kind=8),raw([],kind=42),raw()])
    run('packed-delivery',boot()+[greeting(),raw([record(seq=1,data=b'hello'),record(seq=2,data=b'world'),record(key=-1,seq=(1<<64)-1,data=b'wide!')],acks=[0,127,128,(1<<64)-1])])
    run('ordered-gap',boot()+[greeting(),raw([record(seq=2,data=b'later')]),raw([record(seq=2,data=b'WRONG')]),raw([record(seq=1,data=b'first')]),raw([record(seq=1,data=b'stale')])])
    run('fragment-reorder-duplicate',boot()+[greeting(),raw([record(2500,index=2)],packet=2),raw([record(2500,index=2)],packet=3,now=10010),raw([record(2500,index=0)],packet=4,now=10020),raw([record(2500,index=1)],packet=5,now=10030)])
    run('wrong-fragment-offset',boot()+[greeting(),raw([record(2500,index=0)]),raw([record(2500,index=1)],packet=3),raw([record(2500,index=2)],packet=4)])
    run('inconsistent-fragments',boot()+[greeting(),raw([record(2500)]),raw([record(2501,index=1)])])
    run('inconsistent-reliability',boot()+[greeting(),raw([record(2500,key=1)]),raw([record(2500,index=1,key=1,flags=0)])])
    run('stream-supersede',boot()+[greeting(),raw([record(2500,key=-2147483648,seq=1)]),raw([record(2500,key=-2147483648,seq=2,index=1)]),raw([record(2500,key=-2147483648,seq=1,index=2)]),raw([record(2500,key=-2147483648,seq=2,index=0)]),raw([record(2500,key=-2147483648,seq=2,index=2)])])
    run('stream-zero-stale',boot()+[greeting(),raw([record(key=7,seq=0)]),raw([record(key=7,seq=1)]),raw([record(key=7,seq=1)]),raw([record(key=7,seq=2)])])
    run('reassembly-cap-admit',boot()+[greeting(),raw([record(2500,index=1)])],{'byteCap':2287})
    run('reassembly-cap-grow',boot()+[greeting(),raw([record(2500)]),raw([record(2500,index=1)])],{'byteCap':2287})
    run('reassembly-cap-exact',boot()+[greeting(),raw([record(2500)]),raw([record(2500,index=1)]),raw([record(2500,index=2)])],{'byteCap':2500})
    run('expiry-best-effort',boot()+[greeting(),raw([record(2500,key=1,flags=0)]),a('expire',now=10500),raw([record(2500,key=1,flags=0,index=1)],now=10500),a('expire',now=10501),raw([record(2500,key=1,flags=0,index=2)],now=10502)])
    run('expiry-reliable-progress',boot()+[greeting(),raw([record(2500)]),a('expire',now=15000),raw([record(2500,index=1)],now=15000),a('expire',now=20000),raw([record(2500,index=1)],now=20000),a('expire',now=20001),raw([record(2500,index=2)],now=20002)])
    run('expiry-completed-gap',boot()+[greeting(),raw([record(seq=2)]),a('expire',now=15000),a('expire',now=15001),raw([record(seq=1)]),raw([record(seq=2)])])
    run('ack-full',boot()+[greeting()]+[raw([record(key=1,seq=i+1)],packet=i+2) for i in range(65)])
    frames=[dict(hex=b'hello'.hex(),seq=1),dict(hex=b'world'.hex(),seq=2,key=-1),dict(size=1144,seq=127,key=-2147483648),dict(size=1145,seq=128),dict(size=2500,seq=(1<<64)-1,key=2147483647),dict(size=0,seq=0)]
    run('pack-mtu',[a('pack',token='000102030405060708090a0b0c0d0e0f',frames=frames)])
    run('pack-exact-mtu',[a('pack',token='000102030405060708090a0b0c0d0e0f',frames=[dict(size=1144,seq=1),dict(size=15,seq=2),dict(size=0,seq=3)])])
    run('pack-window-limit',[a('pack',token='000102030405060708090a0b0c0d0e0f',limit=64,frames=[dict(size=20,seq=i) for i in range(4)])])
    run('pack-record-limit',[a('pack',token='000102030405060708090a0b0c0d0e0f',frames=[dict(size=0,seq=0)]*256)])
    for n in [0,1,127,128,1144,1145,65536]:run('pack-size-'+str(n),[a('pack',token='000102030405060708090a0b0c0d0e0f',frames=[dict(size=n,seq=1)])])
    run('assembly-count-cap',boot()+[greeting(),raw([record(0,seq=i,data=b'') for i in range(2,130)]),raw([record(0,seq=i,data=b'') for i in range(130,258)],packet=3),raw([record(0,seq=258,data=b'')],packet=4)])
    run('receive-key-count-cap',boot()+[greeting(),raw([record(0,key=i,seq=1,data=b'') for i in range(1,256)]),raw([record(0,key=256,seq=1,data=b'')],packet=3),raw([record(0,key=257,seq=1,data=b'')],packet=4)])
    run('empty-greeting',boot()+[raw([record(0,seq=0,flags=3,data=b'')],packet=1),raw([record(0,seq=1,data=b'')])])
    run('utf8-greeting',boot()+[raw([record(7,seq=0,flags=3,data=bytes.fromhex('ff61edb080c280'))],packet=1)])
    run('zero-limits',[*boot(),a('hello',endpoint=EP2),a('confirm',endpoint=EP2)],{'maxPending':0})
    run('send-failure-handshake',[a('hello',send=False),a('hello'),a('confirm',send=False),a('confirm'),greeting()])
    run('send-failure-close',boot()+[greeting(),raw(packet=0,send=False),*boot(EP2)])
    run('send-failure-ack',boot()+[greeting()]+[raw([record(key=1,seq=i+1)],packet=i+2,send=False) for i in range(63)]+[raw([record(key=1,seq=64)],packet=65)])
    run('client-handshake',[a('accept'),a('challenge',xorOffset=8),a('challenge',endpoint=EP2),a('challenge'),a('accept',xorOffset=32),a('accept')],{'client':True})
    run('client-rechallenge',[a('challenge'),a('challenge',xorOffset=32),a('accept'),a('challenge')],{'client':True})
    print('wrote',len(list(FIX.glob('*.script.json'))),'public input scripts')
if __name__=='__main__':main()
