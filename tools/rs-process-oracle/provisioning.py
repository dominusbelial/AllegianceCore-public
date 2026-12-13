#!/usr/bin/env python3
"""Actual main + production C# against a fake enrolled provisioning lobby.

Invalid claimed params exercise the complete failure/ready-retry relay. Valid
mission creation still requires the incomplete H69 live-world adapter.
"""
import argparse
import fcntl
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
import json
from pathlib import Path
import signal
import subprocess
import threading
from harness import ROOT,HERE,CS,CRATE,endpoint,runtime_fixture,run,environment
from services import wait
from check import difference

WORK=ROOT/'.scratch/rs-h69c/provisioning'
PROOF=dict(serverId='synthetic-enrolled-server',serverSecret='synthetic-enrollment-proof')

class Lobby:
    def __init__(self,claim=None,fail_ready=True):
        self.records=[];self.claimed=False;self.ready=0
        self.claim=claim;self.fail_ready=fail_ready
        owner=self
        class Handler(BaseHTTPRequestHandler):
            protocol_version='HTTP/1.1'
            def log_message(self,*args):pass
            def request(self):
                if 'chunked' in self.headers.get('Transfer-Encoding','').lower():
                    chunks=[]
                    while True:
                        size=int(self.rfile.readline().split(b';',1)[0].strip(),16)
                        if not size:
                            while self.rfile.readline().strip():pass
                            break
                        chunks.append(self.rfile.read(size));assert self.rfile.read(2)==b'\r\n'
                        assert sum(map(len,chunks))<1024*1024
                    raw=b''.join(chunks)
                else:raw=self.rfile.read(int(self.headers.get('Content-Length','0')))
                body=json.loads(raw) if raw else None
                status=200;response={}
                claim=(owner.claim|dict(state='Queued')) if owner.claim else dict(id='synthetic-request',serverId='process-1',core='core.igc',map='map.igc',gameName='Synthetic request',paramsWire='',state='Queued')
                if self.path=='/api/identity/device':
                    response=dict(deviceCode='synthetic-device',userCode='SYNTHETIC',verificationUri='https://example.invalid/approve',expiresIn=300,interval=5)
                elif self.path=='/api/identity/device/poll':response=dict(status='approved',**PROOF)
                elif self.path=='/api/servers/register':response=dict(id='process-1',token='synthetic-process-token')
                elif self.path=='/api/games':
                    response=[] if owner.claimed else [claim|dict(serverId='someone-else'),claim|dict(state='Ready'),claim]
                elif self.path.endswith('/claim'):
                    owner.claimed=True;response=claim|dict(state='Claimed')
                elif self.path.endswith('/ready'):
                    owner.ready+=1;status=503 if owner.fail_ready and owner.ready==1 else 200
                elif self.command!='DELETE':status=404
                owner.records.append(dict(method=self.command,path=self.path,body=body,status=status))
                payload=json.dumps(response).encode()
                self.send_response(status);self.send_header('Content-Length',str(len(payload)));self.send_header('Content-Type','application/json');self.end_headers();self.wfile.write(payload)
            do_GET=request
            do_POST=request
            do_DELETE=request
        self.server=ThreadingHTTPServer(('127.0.0.1',0),Handler);self.server.daemon_threads=True
        self.thread=threading.Thread(target=self.server.serve_forever,daemon=True);self.thread.start()
    @property
    def url(self):return f'http://127.0.0.1:{self.server.server_port}/'
    def close(self):self.server.shutdown();self.server.server_close();self.thread.join(timeout=2)

def observe(backend,loaded):
    work=WORK/('loaded' if loaded else 'grant')/backend;work.mkdir(parents=True,exist_ok=True)
    credential=work/'enrollment.json'
    credential.unlink(missing_ok=True)
    if loaded:credential.write_text(json.dumps(PROOF,separators=(',',':')));credential.chmod(0o600)
    lobby=Lobby()
    try:
        run(['openssl','genpkey','-algorithm','EC','-pkeyopt','ec_paramgen_curve:prime256v1','-out',work/'proof-key.pem'],timeout=10)
        run(['openssl','pkey','-in',work/'proof-key.pem','-pubout','-out',work/'proof-public.pem'],timeout=10)
        fixture=runtime_fixture(work,lobby=lobby.url)
        value=json.loads(fixture.read_text());value['server']['maxGames']=2
        value['server']['lobby']['enrollmentFile']=str(credential.resolve())
        value['server']['reconnect']['enabled']=False
        value['server']['identity']=dict(issuer='https://example.invalid',publicKeyFile=str((work/'proof-public.pem').resolve()),audience=PROOF['serverId'],allowAnonymous=False)
        fixture.write_text(json.dumps(value)+'\n');(work/'server.json').write_text(json.dumps(value['server'])+'\n')
        run(['dotnet',CS,'token',work/'proof-key.pem',work/'ticket'],timeout=10)
        with endpoint(backend,fixture,work) as server:
            wait(lambda:lobby.ready>=2,seconds=15)
            wait(lambda:any(r['path']=='/api/servers/register' and r['body'].get('identityServerId')==PROOF['serverId'] for r in lobby.records),seconds=15)
            consumer=ROOT/'tools/rs-clients/bin/Debug/net10.0/rs-clients.dll'
            argv=['dotnet',consumer,'probe','--server-endpoint',server.uri(),'--name','CallerSpelling','--ticket-file',work/'ticket','--timeout-seconds','5','--out',work/'identity-client.json']
            run(argv,timeout=20)
            identity=json.loads((work/'identity-client.json').read_text())
            assert identity['Validated'] and identity['Callsign']=='CanonicalPilot'
            replay=subprocess.run(list(map(str,argv+['--logon-only'])),cwd=ROOT,env=environment(),capture_output=True,timeout=15)
            assert replay.returncode!=0 and b'lobby join token already used' in replay.stderr+replay.stdout,'verified token replay accepted'
            server.stop(signal.SIGTERM)
            assert server.process.returncode==0
            wait(lambda:any(r['method']=='DELETE' for r in lobby.records))
        actual=json.loads(credential.read_text());assert actual==PROOF
        assert credential.stat().st_mode&0o777==0o600
        # No process credential/path is placed in a golden. These are synthetic
        # proof values only; ports are the exact endpoint-assigned identity.
        for r in lobby.records:
            if r['path']=='/api/servers/register':r['body']['port']='<bound-port>'
        (work/'requests.json').write_text(json.dumps(lobby.records,indent=2)+'\n')
        # Callsign polling owns a second independent C# timer/client. Retain
        # every request and its order within that client, without claiming an
        # order between two concurrent HTTP connections.
        callsigns=[r for r in lobby.records if r['path']=='/api/identity/callsigns']
        polls=[r for r in lobby.records if r['path']=='/api/games']
        assert polls and all(r==dict(method='GET',path='/api/games',body=None,status=200) for r in polls)
        # A read-only poll may straddle the real timer's five-second boundary.
        # Every mutation and both registration bodies remain ordered/exact.
        requests=[r for r in lobby.records if r['path'] not in ('/api/identity/callsigns','/api/games')]
        print(f'{backend} {"loaded" if loaded else "grant"}: observed claim-polls={len(polls)} (all raw requests retained)',flush=True)
        return dict(requests=requests,claimPoll=dict(method='GET',path='/api/games',body=None,status=200),callsignRequests=callsigns,
            enrollment=actual,mode='0600',canonicalCallsign=identity['Callsign'],tokenReplay='refused',exit=0)
    finally:lobby.close()

def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--write',action='store_true');args=parser.parse_args()
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    results={}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for loaded in (True,False):
            label='loaded' if loaded else 'grant'
            pair={backend:observe(backend,loaded) for backend in ('rust','csharp')}
            (WORK/(label+'.json')).write_text(json.dumps(pair,indent=2)+'\n')
            diff=difference(pair['csharp'],pair['rust'])
            assert not diff,f'scenario={label} field={diff}'
            results[label]=pair['rust']
            print(f'{label}: main == production C#; authenticated register; GET/claim; failed ready retained/retried; 0600; DELETE; exit=0',flush=True)
    golden=HERE/'goldens/provisioning.json';encoded=json.dumps(results,indent=2)+'\n'
    if args.write:golden.write_text(encoded)
    else:assert golden.read_text()==encoded,'persistent provisioning golden differs'
    from claimed_games import check as check_claimed
    check_claimed(args.write)
    print('PROCESS_PROVISIONING_PASS scenarios=2 valid-world-creation=ordinary-cookie',flush=True)

if __name__=='__main__':main()
