"""Readable canonical packet/ACK trace from independent C# golden rows."""
import gzip,json,struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
FIX=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/udp-schedule'
def var(data,offset):
    value=0
    for shift in range(0,64,7):
        b=data[offset];offset+=1;value|=(b&127)<<shift
        if b<128:return value,offset
    raise RuntimeError('invalid varint in trace')
def trace():
    rows=json.loads(gzip.decompress((FIX/'loss-reorder-host.golden.json.gz').read_bytes()));script=json.loads((FIX/'loss-reorder-host.script.json').read_bytes())
    lines=['# RS-H29 packet/ACK trace — host to client with loss and reorder','','Generated from the independent C# canonical dump; Rust matches every byte.','`deliver packet=N` selects the zero-based successful datagram ordinal.','Packet 1 is initially lost, packet 2 is delivered first and duplicated.','The ACK for packet 2 is lost; the first retry of packet 1 is delayed',
           'until a second retry has been emitted.','Later selective ACKs converge without delivering either frame twice.','','| Step | Clock ms | Peer / action | Emitted datagrams | Host flight / RTO ms | Client pending ACKs |','| ---: | ---: | --- | --- | --- | --- |']
    now=10000;ordinal=0
    for row,a in zip(rows,script['actions']):
        now=a.get('now',now);datagrams=[]
        for d in row['datagrams']:
            data=bytes.fromhex(d['hex']);offset=32;acks=[]
            for _ in range(data[5]):ack,offset=var(data,offset);acks.append(ack)
            packet=int.from_bytes(data[24:32],'little');kind={5:'DATA',6:'ACK',7:'PING',8:'PONG',9:'CLOSE'}.get(data[4],str(data[4]));tag=f'#{ordinal}'if d['sent']else'failed send'
            datagrams.append(f'{tag} {d["peer"]} {kind} id={packet} ACK={acks} records={data[6]}')
            if d['sent']:ordinal+=1
        host=row['state']['host'];client=row['state']['client'];flight=[s['packet']for s in host['flight']];rto=struct.unpack('<d',bytes.fromhex(host['rto'])[::-1])[0]
        op=row['op']+(f' packet={a["packet"]}'if 'packet'in a else'')
        lines.append(f'| {row["step"]} | {now} | {row["peer"]} {op} | {"; ".join(datagrams)or"—"} | {flight} / {rto:g} | {client["acks"]} |')
    if rows[-1]['state']['host']['flight']:raise RuntimeError('published trace does not converge')
    delivered=[e['body']['hex']for row in rows for e in row['events']if e['event']=='receive'and e['peer']=='client']
    if delivered!=[b'first'.hex(),b'second'.hex()]:raise RuntimeError('published trace delivery order/duplication')
    lines+=['','Final outstanding flight is empty. Delivered application frames, in order:','`first`, `second`, once each. The complete bytes, receiver state, counter values','and all timer IEEE bits are in `loss-reorder-host.golden.json.gz`.','']
    return '\n'.join(lines)
