"""Real unchanged C# UDP peer against Rust; all bytes independently checked."""
import json
import subprocess
from pathlib import Path
from make_scripts import record,raw
ROOT=Path(__file__).resolve().parents[2]

def check_loopback(run,cs,rust):
    server=subprocess.Popen([str(rust),'listen'],cwd=ROOT,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
    peer=None
    try:
        port=server.stdout.readline().strip()
        if not port.isdecimal():raise RuntimeError('Rust loopback listener failed')
        peer=subprocess.Popen(['dotnet',str(cs),'peer',port],cwd=ROOT,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
        pout,perr=peer.communicate(timeout=15)
        sout,serr=server.communicate(timeout=15)
        if peer.returncode or server.returncode:raise RuntimeError(perr+'\n'+serr)
        p=json.loads(pout);s=json.loads(sout)
        expected_nonce=bytes(range(160,176)).hex()
        if s['nonce']!=expected_nonce:raise RuntimeError('injected client nonce')
        cookie=run('dotnet',cs,'cookie',s['endpoint'],expected_nonce,str(s['bucket'])).decode().strip()
        if s['token']!=cookie:raise RuntimeError('actual loopback endpoint BCL cookie mismatch')
        if p['received']!=[b'server-one'.hex(),b'server-two'.hex()] or not p['connected']:raise RuntimeError('unchanged C# delivered records')
        if s['received']!=[b'client-one'.hex(),b'client-two'.hex()]:raise RuntimeError('Rust delivered records')
        if s['handshake']!=[1,3]:raise RuntimeError('loopback handshake kinds')
        emitted=s['emitted']
        if [e['kind'] for e in emitted]!=[2,4,5]:raise RuntimeError('loopback output kinds')
        for kind,entry in zip([2,4],emitted):
            actual=bytes.fromhex(entry['bytes']);expected=bytearray(64);expected[:5]=bytes.fromhex('41445532')+bytes([kind]);expected[8:24]=bytes.fromhex(expected_nonce)
            expected[24:32]=s['bucket'].to_bytes(8,'little',signed=True);expected[32:48]=bytes.fromhex(cookie)
            if actual!=expected:raise RuntimeError('golden handshake fields on real socket')
        # C# outputs: greeting seq 0, then the staged two-message packed batch.
        if not any(d['records']>=2 for d in s['inbound']):raise RuntimeError('C# did not send packed records')
        expected_packet=bytearray.fromhex(raw([record(10,seq=0,data=b'server-one'),record(10,seq=1,data=b'server-two')],packet=1)['hex']);expected_packet[8:24]=bytes.fromhex(cookie)
        if bytes.fromhex(emitted[-1]['bytes'])!=expected_packet:raise RuntimeError('real Rust packed outbound fields')
        # Decode every C# datagram independently, checking flags/key/sequence/size,
        # payload, padding, ACK prefix and bounded varints, not just delivery.
        bodies=[]
        def take(data,offset):
            value=0
            for shift in range(0,64,7):
                byte=data[offset];offset+=1
                if shift==63 and byte>1:raise RuntimeError('overflow varint')
                value|=(byte&127)<<shift
                if byte<128:return value,offset
            raise RuntimeError('unterminated varint')
        for item in s['inbound']:
            data=bytes.fromhex(item['bytes']);offset=32
            if data[:5]!=bytes.fromhex('4144553205') or data[7]!=0 or data[8:24].hex()!=cookie or int.from_bytes(data[24:32],'little')==0:raise RuntimeError('C# record header')
            for _ in range(data[5]):_,offset=take(data,offset)
            for _ in range(data[6]):
                flags=data[offset];offset+=1;key,offset=take(data,offset);seq,offset=take(data,offset);size,offset=take(data,offset)
                if key or size>1144:raise RuntimeError('unexpected peer frame')
                payload=data[offset:offset+size];offset+=size;bodies.append((flags,seq,payload))
            if offset!=len(data):raise RuntimeError('C# record trailing bytes')
        if bodies!=[(3,0,b'Proof'),(1,1,b'client-one'),(1,2,b'client-two')]:raise RuntimeError('C# golden record fields')
        receipt=dict(transport='unchanged Core UdpTransport',handshakeKinds=[1,2,3,4],helloBytes=64,confirmBytes=64,nonce=expected_nonce,cookie='independent BCL equality at actual ephemeral endpoint',clientPackedRecords=max(d['records'] for d in s['inbound']),serverPackedRecords=2,clientDelivered=p['received'],serverDelivered=s['received'])
        print('unchanged C# UDP loopback: challenge/confirm, BCL cookie, packed records both directions byte-equal',flush=True)
        return receipt
    finally:
        for process in [peer,server]:
            if process is not None and process.poll() is None:process.kill();process.communicate()
