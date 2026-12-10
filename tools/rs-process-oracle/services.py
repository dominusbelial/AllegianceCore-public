#!/usr/bin/env python3
"""Actual directory, discovery, console and drain observations through main.

Retains raw fake-lobby JSON requests and reports composition gaps. Does not
silently normalize mission fields or classify a missing payload as equal.
"""
import fcntl
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
import json
from pathlib import Path
import re
import signal
import socket
import threading
import time

from harness import ROOT,HERE,FIXTURES,CS,endpoint,free_port,runtime_fixture,run
from check import difference,normalize

WORK=ROOT/'.scratch/rs-h69/services'


class Lobby:
    def __init__(self):
        self.records=[]
        owner=self
        class Handler(BaseHTTPRequestHandler):
            protocol_version='HTTP/1.1'
            def log_message(self,*args):pass
            def request(self):
                if 'chunked' in self.headers.get('Transfer-Encoding','').lower():
                    chunks=[]
                    while True:
                        size=int(self.rfile.readline().split(b';',1)[0].strip(),16)
                        if size==0:
                            while self.rfile.readline().strip():pass
                            break
                        chunks.append(self.rfile.read(size));assert self.rfile.read(2)==b'\r\n'
                        assert sum(map(len,chunks))<1024*1024
                    body=b''.join(chunks)
                else:body=self.rfile.read(int(self.headers.get('Content-Length','0')))
                owner.records.append(dict(method=self.command,path=self.path,body=json.loads(body) if body else None))
                payload=json.dumps(dict(id='process-1',token='synthetic-process-token')).encode() if self.command=='POST' else b'{}'
                self.send_response(200 if self.command in ('POST','DELETE') else 404)
                self.send_header('Content-Length',str(len(payload)));self.send_header('Content-Type','application/json');self.end_headers();self.wfile.write(payload)
            do_POST=request
            do_DELETE=request
            do_GET=request
        self.server=ThreadingHTTPServer(('127.0.0.1',0),Handler)
        self.server.daemon_threads=True
        self.thread=threading.Thread(target=self.server.serve_forever,daemon=True);self.thread.start()
    @property
    def url(self):return f'http://127.0.0.1:{self.server.server_port}/'
    def close(self):self.server.shutdown();self.server.server_close();self.thread.join(timeout=2)


def wait(predicate,seconds=10):
    until=time.monotonic()+seconds
    while not predicate():
        if time.monotonic()>until:raise TimeoutError('service observation deadline')
        time.sleep(.01)


def observe(backend):
    work=WORK/backend;work.mkdir(parents=True,exist_ok=True);lobby=Lobby()
    try:
        fixture=runtime_fixture(work,lobby=lobby.url)
        value=json.loads(fixture.read_text());port=free_port(True)
        value['server']['port']=free_port()
        value['server']['transport'].update(protocol='udp',udpPort=free_port(True))
        value['server']['webSocket']=dict(enabled=True,bindAddress='127.0.0.1',port=free_port(),path='/game',allowedOrigins=['http://localhost'],allowLoopbackDevelopment=True)
        value['server']['discovery']=dict(enabled=True,port=port,rateLimitPerSecond=20,multicastGroup='')
        fixture.write_text(json.dumps(value)+'\n');(work/'server.json').write_text(json.dumps(value['server'])+'\n')
        with endpoint(backend,fixture,work,stdin=-1) as server:
            wait(lambda:any(r['method']=='POST' for r in lobby.records))
            # Same bounded console script before a player joins. Closing stdin
            # must not drain either process; both then serve a real logon.
            server.process.stdin.write('help\nplayers\n');server.process.stdin.close()
            wait(lambda:any(line.startswith('usage: ') for line in server.lines))
            sessions={}
            # UDP fresh join first, then retain its seat across TCP and WS.
            # The reverse order additionally reaches C#'s H62/H63 periodic
            # output before UDP LOGON; that known composition gap is reported,
            # never stripped from the observation or normalized away.
            for transport in ('udp','tcp','ws'):
                output=work/(transport+'-client.json')
                # Retain the same parked pilot across transport changes. A
                # requested LOGOFF would deactivate the now-empty started side
                # in production C#, making a later fresh side-0 join invalid.
                run(['dotnet',CS,'client',server.uri(transport),output,'--park',*(['--join-only'] if transport=='udp' else [])],timeout=30)
                sessions[transport]=normalize(json.loads(output.read_text()))
                time.sleep(.1)
            time.sleep(.15)
            with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as sock:
                sock.settimeout(3);sock.sendto(b'{"Magic":"allegiance-disc","V":1,"Nonce":"process"}',('127.0.0.1',port))
                discovery=json.loads(sock.recvfrom(4096)[0])
            server.stop(signal.SIGINT)
            assert server.process.returncode==0
            wait(lambda:any(r['method']=='DELETE' for r in lobby.records))
        request_file=work/'requests.json';request_file.write_text(json.dumps(lobby.records,indent=2)+'\n')
        return dict(sessions=sessions,requests=lobby.records,discovery=discovery,console=[re.sub(r'\d+ ticks, \d+ overruns','<ticks> ticks, <overruns> overruns',line)
            for line in server.lines if line.startswith(('usage: ','[console] players=','[shutdown] clean: '))],exit=server.process.returncode)
    finally:lobby.close()


def main():
    result={};errors=[]
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for backend in ('rust','csharp'):
            try:result[backend]=observe(backend);print(f'{backend}: POST, stdin commands/EOF, TCP/WS join+resume, UDP join, LAN reply, SIGINT, DELETE, exit=0',flush=True)
            except Exception as error:errors.append(backend+': '+str(error));print('GAP '+errors[-1],flush=True)
    WORK.mkdir(parents=True,exist_ok=True)
    (WORK/'observations.json').write_text(json.dumps(result,indent=2)+'\n')
    if len(result)==2:
        # Port fields are endpoint identities assigned by the OS, explicitly
        # named, not arbitrary wildcard normalization of payload fields.
        for value in result.values():
            for key in ('GamePort','ResponderPort','UdpPort'):
                if key in value['discovery']:value['discovery'][key]='<bound-port>'
            for request in value['requests']:
                if request['body']:
                    for key in ('port','udpPort'):
                        if key in request['body']:request['body'][key]='<configured/bound-port>'
        diff=difference(result['csharp'],result['rust'],'services')
        if diff:errors.append(diff);print('SERVICE_COMPOSITION_GAP field='+diff,flush=True)
        else:print('PROCESS_SERVICES_PASS mixed-transports/console/discovery/requests/drain',flush=True)
        (WORK/'normalized.json').write_text(json.dumps(result['rust'],indent=2)+'\n')
    return int(bool(errors))


if __name__=='__main__':raise SystemExit(main())
