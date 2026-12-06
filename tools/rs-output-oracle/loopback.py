"""Transparent one-byte proxy observes outbound bytes into the unchanged Bot."""
import hashlib
import json
import socket
import struct
import subprocess
import threading
import time
from check import ROOT,CS,RUST,FIX,run

def one(endpoint,packets,mode,batch):
    command=['dotnet',str(CS),'listen',mode,str(batch).lower(),str(packets)] if endpoint=='csharp' else [str(RUST),'listen',mode,str(batch).lower(),str(packets)]
    server=subprocess.Popen(command,cwd=ROOT,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
    listener=socket.socket();listener.bind(('127.0.0.1',0));listener.listen();listener.settimeout(15)
    captured=bytearray();errors=[];ready=threading.Event();sockets=[]
    expected=b''.join(b'\x02'+struct.pack('<I',len(bytes.fromhex(p)))+bytes.fromhex(p) for p in json.loads(packets.read_bytes()))
    def proxy():
        try:
            port=int(server.stdout.readline().strip());down,_=listener.accept();up=socket.create_connection(('127.0.0.1',port),timeout=10);sockets.extend([down,up]);down.settimeout(10);up.settimeout(10)
            def upstream():
                try:
                    while True:
                        chunk=down.recv(4096)
                        if not chunk:break
                        up.sendall(chunk)
                except OSError:pass
            thread=threading.Thread(target=upstream,daemon=True);thread.start()
            while len(captured)<len(expected):
                chunk=up.recv(1)
                if not chunk:break
                captured.extend(chunk);down.sendall(chunk)
                if len(captured)%8==0:time.sleep(.001)
            ready.set()
        except Exception as e:errors.append(str(e));ready.set()
    thread=threading.Thread(target=proxy,daemon=True);thread.start()
    bot=subprocess.Popen(['dotnet',str(CS),'bot',str(listener.getsockname()[1])],cwd=ROOT,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
    try:
        if not ready.wait(20):raise RuntimeError('Bot proxy timed out')
        if errors:raise RuntimeError(errors)
        # Bot serializes a JSON receipt after its existing WaitForAck succeeds.
        lines=[]
        while True:
            line=bot.stdout.readline()
            if not line:raise RuntimeError('Bot exited before ACK: '+bot.stderr.read())
            lines.append(line)
            if line.strip()=='}':break
        raw=''.join(lines);start=raw.find('{');receipt=json.loads(raw[start:])
        if receipt!=dict(name='rs-h27-pilot',ship=27,cookie=123,validated=True):raise RuntimeError('Bot ACK fields: '+repr(receipt))
        if bytes(captured)!=expected:raise RuntimeError('Bot outbound stream differs from independent C# frame bytes')
        bot.communicate('\n',timeout=10);server.communicate('\n',timeout=10)
        if bot.returncode or server.returncode:raise RuntimeError('Bot/endpoint exit')
        return bytes(captured),receipt
    finally:
        for process in [bot,server]:
            if process.poll() is None:process.kill();process.communicate()
        for sock in sockets:sock.close()
        listener.close();thread.join(timeout=2)

def bot_proof(write=False):
    packets=ROOT/'.scratch/rs-h27/bot-packets.json';packets.write_bytes(run('dotnet',CS,'bot-packets'))
    receipts=[]
    for mode in ['pool','legacy']:
      for batch in [False,True]:
        expected,ack=one('csharp',packets,mode,batch);actual,_=one('rust',packets,mode,batch)
        if expected!=actual:raise RuntimeError('unchanged Bot C#/Rust outbound bytes')
        name=f'bot.{mode}.{"batch" if batch else "single"}.stream.hex'
        encoded=actual.hex()+'\n'
        if write:(FIX/name).write_text(encoded)
        elif (FIX/name).read_text()!=encoded:raise RuntimeError('Bot stream golden drift')
        receipts.append(dict(mode=mode,batch=batch,frames=3,bytes=len(actual),sha256=hashlib.sha256(actual).hexdigest(),ack=ack))
        print(f'unchanged Bot {mode} batch={batch}: {len(actual)} outbound bytes / 3 frames equal to C#',flush=True)
    return receipts
