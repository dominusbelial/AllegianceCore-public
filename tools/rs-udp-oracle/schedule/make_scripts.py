#!/usr/bin/env python3
"""Synthetic input scripts, with no Rust-generated expected behavior."""
import json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
FIX=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/udp-schedule'
def action(op,peer='host',**kw):return dict(op=op,peer=peer,**kw)
def write(name,actions,peers=None):
    script=dict(peers=peers or dict(host=dict(host=True),client=dict(host=False)),actions=actions)
    (FIX/(name+'.script.json')).write_text(json.dumps(script,indent=2,sort_keys=True)+'\n')
def main():
    FIX.mkdir(exist_ok=True,parents=True)
    for source,target in [('host','client'),('client','host')]:
        # Datagram 0 lost; datagram 1 arrives first; its ACK is lost. The
        # first retry is delayed until after the second retry has been emitted;
        # selective ACKs eventually clear debt without redelivering data.
        a=[action('send',source,hex=b'first'.hex()),action('tick',source),action('send',source,hex=b'second'.hex()),action('tick',source,now=10010),action('deliver',target,packet=1,now=10020),action('deliver',target,packet=1),action('tick',target,now=10040),action('tick',source,now=10300),action('tick',source,now=10900),action('deliver',target,packet=3,now=10910),action('deliver',target,packet=4),action('tick',target,now=10930),action('deliver',source,packet=5,now=10940),action('ack',source,packet=9999),action('tick',source,now=14500),action('deliver',target,packet=7,now=14510),action('tick',target,now=14530),action('deliver',source,packet=8,now=14540),action('deliver',target,packet=9,now=14541)]
        write('loss-reorder-'+source,a)
        write('mixed-'+source,[action('send',source,size=2500),action('send',source,size=20,key=1,guaranteed=False),action('send',source,size=30,key=2),action('send',source,size=0),action('tick',source),action('send',source,size=40,key=2,fill=77),action('tick',source,now=10020),action('tick',source,now=10300),action('tick',source,now=10600),action('tick',source,now=10900)])
        write('failed-send-'+source,[action('send',source,size=500),action('queueAck',source,packet=130),action('tick',source,success=False),action('tick',source,now=10299),action('tick',source,now=10300,success=False),action('tick',source,now=10899),action('tick',source,now=10900),action('ack',source,packet=1,now=10920)])
        write('best-effort-'+source,[action('send',source,size=100,key=1,guaranteed=False),action('tick',source),action('tick',source,now=10300),action('tick',source,now=10500),action('tick',source,now=10501)])
        write('graceful-close-'+source,[action('close',source)]+[action('tick',source,now=n)for n in [10000,10019,10020,10040,10060,10080,10100]])
        write('close-blocked-'+source,[action('send',source,size=20),action('tick',source),action('close',source),action('tick',source,now=15000),action('tick',source,now=15001)])
    write('ack-rtt-karn',[action('send',size=100),action('tick'),action('ack',packet=1,now=10000),action('send',size=100,key=1),action('tick',now=10030),action('ack',packet=2,now=10031),action('ack',packet=2,now=10040),action('send',size=100,key=2),action('tick',now=10100),action('tick',now=10400),action('ack',packet=3,now=10420)])
    write('retry-capped',[action('send',size=20),action('tick')]+[action('tick',now=n)for n in [10300,10900,12100,14500,17500,20500,23500,26500,29500,32500,35500,38500,40000,40001]])
    write('ack-slots',[action('queueAck',packet=n)for n in [128,1,0,2**64-1,128,2]]+[action('tick',now=10019),action('tick',now=10020,success=False),action('tick',now=10039),action('tick',now=10040),action('queueAck',packet=555),action('queueAck',packet=3),action('send',hex='aabbcc'),action('tick',now=10041)])
    write('ack-limit',[action('queueAck',packet=n,success=False)for n in range(1,131)]+[action('tick',now=10020),action('tick',now=10040),action('tick',now=10060)])
    write('pacing',[action('send',size=3000),action('set',budget=0),action('tick'),action('tick',now=10001),action('tick',now=11000),action('tick',now=12300)],dict(host=dict(rate=1200)))
    write('fair-stream-slots',[action('send',key=k,size=s)for k,s in [(0,10),(1,20),(2,30),(-1,40),(0,50)]]+[action('tick'),action('ack',packet=1,now=10010)]+[action('send',key=k,size=10)for k in [3,2,1]]+[action('tick',now=10020)])
    write('superseded-flight',[action('send',key=1,size=2500),action('send',size=3000),action('tick'),action('send',key=1,size=10),action('tick',now=10300),action('ack',packet=1,now=10320),action('ack',packet=2),action('tick',now=10900)])
    for reliable in [False,True]:
        write('queue-cap-'+str(reliable).lower(),[action('send',key=1,size=60,guaranteed=reliable),action('tick'),action('send',key=1,size=80,guaranteed=reliable),action('send',key=2,size=21,guaranteed=reliable),action('tick',now=10300)],dict(host=dict(byteCap=100)))
    write('keepalive-timeout',[action('tick',now=n,success=n!=12000)for n in [11999,12000,13999,14000,40000,40001]])
    write('pending-host-timeout',[action('tick',now=13000),action('tick',now=13001)],dict(host=dict(published=False)))
    for ipv6 in [False,True]:
        write('stun-codec-'+('v6'if ipv6 else'v4'),[action('stun',mapped='[2001:db8::1234]:42000'if ipv6 else'203.0.113.7:42000'),action('stun',xorOffset=8),action('stun',outSize=20),action('stun',receiptLength=15),action('stun',request='000100002112a442'+bytes(range(12)).hex())],dict(host={}))
    write('stun-malformed',[action('stun',request=raw)for raw in ['', '000100002112a442'+bytes(12).hex(),'000100042112a442'+bytes(12).hex()+'00010000','000100042112a442'+bytes(12).hex()+'80260008']],dict(host={}))
    write('stun-timeout',[action('discover',endpoint='[::ffff:127.0.0.1]:3478')]+[action('advance',now=n)for n in [10499,10500,10999,11000,11500,11999,12000]],dict(host={}))
    write('stun-success',[action('discover',endpoint='[::ffff:127.0.0.1]:3478'),action('stunReply',wrongSource=True),action('stunReply',xorOffset=8),action('advance',now=10500),action('stunReply',mapped='203.0.113.8:45000')],dict(host={}))
    write('stun-closed',[action('stop'),action('discover')],dict(host={}))
    write('stun-close-during',[action('discover'),action('stop'),action('advance',now=10500)],dict(host={}))
    write('stun-cancel',[action('discover'),action('cancel')],dict(host={}))
    for success in [True,False]:
        a=[action('punch',endpoint='[::ffff:203.0.113.9]:42000')]
        if success:a += [action('probe',endpoint='[::ffff:203.0.113.9]:42000',kind=1),action('canIntroduce',endpoint='[::ffff:203.0.113.9]:42000')]
        a += [action('advance',now=10000+100*i)for i in range(1,26 if not success else 6)]
        a += [action('canIntroduce',endpoint='[::ffff:203.0.113.9]:42000',now=20000),action('canIntroduce',endpoint='[::ffff:203.0.113.9]:42000',now=20001)]
        write('punch-'+('success'if success else'failure'),a,dict(host=dict(requireIntroductions=True)))
    for remaining in [0,-1,11001,1,11000,0.5,11000.01,9999.9]:
        write('punch-expiry-'+str(remaining),[action('punch',remaining=remaining),action('advance',now=10100)],dict(host={}))
    write('punch-whitespace-secret',[action('punch',secret=' 00112233445566778899AABBCCDDEEFF ')],dict(host={}))
    write('punch-bad-secret',[action('punch',secret='bad')],dict(host={}))
    write('punch-refusal',[action('punch'),action('probe',xorOffset=8),action('probe',xorOffset=6),action('probe',kind=3),action('probe',endpoint='[::ffff:203.0.113.2]:41001')]+[action('probe',kind=1)for _ in range(34)],dict(host={}))
    write('punch-cap',[action('punch',endpoint=f'[::ffff:203.0.113.1]:{41000+i}')for i in range(33)]+[action('punch',endpoint='[::ffff:203.0.113.1]:41000'),action('advance',now=21001),action('punch',endpoint='[::ffff:203.0.113.1]:41000')],dict(host={}))
    write('fallback',[action('fallback',failure=f,**kw)for f in ['timeout','io','socket','cancelled','argument','other','success']for kw in [{},{'cancelled':True},{'explicitPort':4500},{'environmentPort':4501},{'explicitPort':0,'environmentPort':4501}]],dict(host={}))
    write('stable-mapping',[action('stable'),action('stable',secondary='203.0.113.7:42001')],dict(host={}))
    write('delay-histogram',[action('delayDrain')]+[action('delayRecord',ticks=t)for t in [-1,0,1,1000,1001,2000,2001,3000,10_000,2_000_000]]+[action('delayDrain'),action('delayDrain')],dict(host={}))
    write('deadline-heap',[action('schedule',id=i,lastSend=10000+(i%3)*10)for i in range(1,13)]+[action('schedule',id=2,lastSend=10100),action('forget',id=3),action('ready',id=5),action('ready',id=5),action('collect',now=11999),action('collect',now=12000),action('collect',now=12010),action('collect',now=12020),action('collect',now=12100)],dict(host={}))
    write('deadline-compaction',[action('schedule',id=1,lastSend=10000+i)for i in range(1030)]+[action('collect',now=13029)],dict(host={}))
    mux_actions=[dict(op='join',listener=0,inner=4294967295),dict(op='join',listener=1,inner=4294967295),dict(op='receive',listener=1,inner=4294967295,hex='aabb'),dict(op='send',outer=1,hex='cc'),dict(op='send',outer=2,hex='dd'),dict(op='leave',listener=1,inner=4294967295),dict(op='receive',listener=1,inner=4294967295,hex='ee'),dict(op='join',listener=1,inner=1),dict(op='receive',listener=0,inner=4294967295,hex='ff'),dict(op='send',outer=2,hex='01'),dict(op='send',outer=3,hex='02')]
    write('mux-source-identity',[action('mux',actions=mux_actions)],dict(host={}))
    nat_cases=[{},dict(enabled=False),dict(primaryPort=0),dict(secondaryPort=3478),dict(stunTimeout=True),dict(noReceipt=True),dict(secondary='203.0.113.7:42001'),dict(empty=True),dict(address='bad'),dict(port=0),dict(address='2001:db8::1'),dict(address='fe80::1'),dict(punchFailure=True),dict(secret='bad'),dict(remaining=0)]+[dict(joinFailure=f)for f in ['timeout','socket','io','cancelled']]
    write('nat-client-orchestration',[action('natConnect',**case)for case in nat_cases],dict(host={}))
    # A client rejects host-only greeting flags before generating an ACK.
    bad_greet=bytearray(32);bad_greet[:4]=bytes.fromhex('41445532');bad_greet[4]=5;bad_greet[6]=1;bad_greet[8:24]=bytes(range(16));bad_greet[24]=1;bad_greet.extend([3,0,0,0])
    write('client-rejects-greeting',[action('raw',peer='client',hex=bad_greet.hex())],dict(client=dict(host=False)))
    write('client-clock',[action('clientClock',actions=[dict(op='service',now=10000),dict(op='service',now=10199),dict(op='service',now=10200),dict(op='challenge',now=10201),dict(op='service',now=10201),dict(op='challenge',now=10202),dict(op='service',now=10202),dict(op='accept',now=10203),dict(op='service',now=10203)])],dict(host={}))
    write('full-width-packets',[action('set',nextPacket=2**64-2,nextOrdered=2**64-2,streamCursor=2**32-1),action('send',key=-2147483648,size=1),action('send',size=1),action('tick'),action('ack',packet=2**64-1,now=10020),action('send',size=1),action('tick',now=10040),action('ack',packet=0,now=10060),action('queueAck',packet=2**64-1),action('tick',now=10080)],dict(host={}))
if __name__=='__main__':main()
