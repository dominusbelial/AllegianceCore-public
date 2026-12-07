"""Unchanged Core UdpTransport through an external scripted UDP relay."""
import hashlib,json,select,socket,subprocess,time
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
def check_loopback(run,cs,rust):
    server=subprocess.Popen([str(rust),'listen'],cwd=ROOT,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
    peer=None
    try:
        port=server.stdout.readline().strip()
        if not port.isdecimal():raise RuntimeError('Rust scheduling listener failed: '+server.stderr.read())
        destination=('127.0.0.1',int(port));relay=socket.socket(socket.AF_INET,socket.SOCK_DGRAM);relay.bind(('127.0.0.1',0));relay.setblocking(False)
        peer=subprocess.Popen(['dotnet',str(cs),'peer',str(relay.getsockname()[1])],cwd=ROOT,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
        released=False
        client=None;counts={'c2s':0,'s2c':0};held={};ack_drop={'c2s':False,'s2c':False};trace=[];end=time.monotonic()+25
        while server.poll() is None or peer.poll() is None:
            if time.monotonic()>end:raise RuntimeError('lossy relay deadline')
            if server.poll() is not None and not released:peer.stdin.write('done\n');peer.stdin.flush();released=True
            ready,_,_=select.select([relay],[],[],.02)
            if not ready:continue
            data,source=relay.recvfrom(2048)
            if source==destination:direction='s2c';target=client
            else:direction='c2s';target=destination;client=source
            if target is None:raise RuntimeError('server sent before client')
            kind=data[4]if len(data)>4 else 0
            if kind==5:
                counts[direction]+=1;ordinal=counts[direction];packet=int.from_bytes(data[24:32],'little')
                # Keep the greeting intact; first application packet is dropped.
                dropped=2 if direction=='c2s'else 1
                if ordinal==dropped:trace.append(dict(direction=direction,action='drop-data',ordinal=ordinal,packet=packet));continue
                if ordinal==dropped+1:held[direction]=(data,target);trace.append(dict(direction=direction,action='hold-data',ordinal=ordinal,packet=packet));continue
                relay.sendto(data,target);trace.append(dict(direction=direction,action='forward-data',ordinal=ordinal,packet=packet))
                if direction in held:
                    old,old_target=held.pop(direction);relay.sendto(old,old_target);relay.sendto(data,target)
                    trace.append(dict(direction=direction,action='release-held-and-duplicate-current',ordinal=ordinal,packet=packet))
                continue
            if kind==6 and not ack_drop[direction]:ack_drop[direction]=True;trace.append(dict(direction=direction,action='drop-ack'));continue
            relay.sendto(data,target)
        pout,perr=peer.communicate(timeout=3);sout,serr=server.communicate(timeout=3)
        if peer.returncode or server.returncode:raise RuntimeError(perr+'\n'+serr)
        p=json.loads(pout);s=json.loads(sout)
        def digest(d):return hashlib.sha256(d).hexdigest()
        client_data=[bytes((i*17+3)&255 for i in range(2500)),b'client-one',b'client-two']
        server_data=[bytes((i*17+9)&255 for i in range(2500)),b'server-one',b'server-two']
        if p['received']!=list(map(digest,server_data)) or s['received']!=list(map(digest,client_data)):raise RuntimeError('lossy loopback delivered bytes/order')
        if p['inFlight'] or s['inFlight'] or s['pendingAcks'] or p['retransmits']<1 or s['retransmits']<1:raise RuntimeError('lossy ACK convergence/retransmission')
        if held or not all(ack_drop.values()):raise RuntimeError('lossy relay did not exercise reorder and ACK loss')
        for direction in counts:
            if not any(t['direction']==direction and t['action']=='release-held-and-duplicate-current'for t in trace):raise RuntimeError('missing reorder/duplicate direction')
        receipt=dict(csharp=p,rust=s,relay=trace,ackLoss=ack_drop)
        print('unchanged C# lossy UDP loopback: loss/reorder/duplication/ACK loss; both directions retransmit and converge to zero flight',flush=True)
        return receipt
    finally:
        for process in [peer,server]:
            if process is not None and process.poll()is None:process.kill();process.communicate()

def check_fallback(run,cs,rust):
    server=subprocess.Popen([str(rust),'fallback-listen'],cwd=ROOT,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
    try:
        port=server.stdout.readline().strip()
        if not port.isdecimal():raise RuntimeError('TCP fallback listener')
        client=json.loads(run('dotnet',cs,'fallback-peer',port))
        server.stdin.write("done\n");server.stdin.flush()
        stdout,stderr=server.communicate(timeout=10)
        if server.returncode:raise RuntimeError(stderr)
        host=json.loads(stdout)
        if client!={'transport':'tcp','connected':True,'handshakeWaitAtLeast3s':True,'received':'fallback-server'}:raise RuntimeError('unchanged TCP fallback outcome '+str(client))
        if host['received']!='fallback-client':raise RuntimeError('fallback client bytes')
        print('unchanged C# TransportFactory fallback: UDP handshake timeout -> real TCP greeting and bidirectional exact bytes',flush=True)
        return dict(client=client,server=host)
    finally:
        if server.poll()is None:server.kill();server.communicate()
