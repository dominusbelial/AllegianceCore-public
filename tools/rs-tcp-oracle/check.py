#!/usr/bin/env python3
"""Independent production C# loopback regeneration and strict Rust byte equality.

Owns the shared .NET test lock; never wrap this script in flock. No production
clock seam: logical action barriers normalize wall-time IO completion; explicit
observe actions have generous real-time margins, explained in README.md.
"""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile

ROOT=Path(__file__).resolve().parents[2]
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/tcp-read'
ORACLE=ROOT/'tools/rs-tcp-oracle/bin/Debug/net10.0/rs-tcp-oracle.dll'
RUST=ROOT/'src/Allegiance.Server.Rust/target/debug/examples/tcp_read'
SOURCES=['src/Allegiance.Core/Transport/TcpTransport.cs','src/Allegiance.Core/Transport/SourceAddressBudget.cs','src/Allegiance.Core/Transport/ITransport.cs','src/Allegiance.Core/Transport/ConnectionId.cs','src/Allegiance.Core/Wire/LogonRequest.cs','src/Allegiance.Core/Wire/FedPacket.cs','src/Allegiance.Bot/Bot.cs','tools/rs-tcp-oracle/Program.cs','tools/rs-tcp-oracle/make_scripts.py','tools/rs-tcp-oracle/check.py']

def run(*args,**kw):
    result=subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,**kw)
    if result.returncode:raise RuntimeError(result.stderr.decode(errors='replace'))
    return result.stdout

def difference(a,b,path='timeline'):
    if isinstance(a,dict) and isinstance(b,dict):
        for k in sorted(a.keys()|b.keys()):
            if k not in a or k not in b:return path+'.'+k
            d=difference(a[k],b[k],path+'.'+k)
            if d:return d
    elif isinstance(a,list) and isinstance(b,list):
        for i,(x,y) in enumerate(zip(a,b)):
            d=difference(x,y,f'{path}[{i}]')
            if d:return d
        if len(a)!=len(b):return path+'.length'
    elif a!=b:return path
    return None

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--no-build',action='store_true');p.add_argument('--write',action='store_true');args=p.parse_args()
    if not args.no_build:
        run('dotnet','build','tools/rs-tcp-oracle/rs-tcp-oracle.csproj','-p:NuGetAudit=false','-v:q')
        env=os.environ.copy();env['CARGO_HOME']=str(ROOT/'.scratch/cargo-home');env['TMPDIR']='/tmp'
        subprocess.run(['cargo','build','--locked','--example','tcp_read'],cwd=ROOT/'src/Allegiance.Server.Rust',env=env,check=True)
    manifest={'schema':'rs-h25-tcp-timeline/1','oracleSha':'85ec8623','sources':{s:hashlib.sha256((ROOT/s).read_bytes()).hexdigest() for s in SOURCES},'fixtures':{}}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        for script in sorted(FIXTURES.glob('*.script.json')):
            expected=run('dotnet',ORACLE,script)
            actual=run(RUST,script)
            if expected!=actual:
                field=difference(json.loads(expected),json.loads(actual))
                raise RuntimeError(f'{script.name}: {field}: C# and Rust bytes differ'+f'\nC#: {expected.decode()}\nRust: {actual.decode()}')
            golden=script.with_name(script.name.replace('.script.','.golden.'))
            if args.write:golden.write_bytes(expected)
            elif golden.read_bytes()!=expected:raise RuntimeError(f'{golden.name}: regeneration drift')
            for f in [script,golden]:manifest['fixtures'][f.name]=hashlib.sha256(f.read_bytes()).hexdigest()
            print(f'{script.stem}: {len(json.loads(expected))} action barriers match',flush=True)
        # Real unmodified Bot.Connect + Bot.SendLogonRequest, not a handwritten
        # socket client. Compare exact captured packet to the production encoder.
        server=subprocess.Popen([str(RUST),'listen'],cwd=ROOT,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
        peer=None
        try:
            port=server.stdout.readline().strip()
            peer=subprocess.Popen(['dotnet',str(ORACLE),'peer',port],cwd=ROOT,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
            output,err=server.communicate(timeout=15)
            if server.returncode:raise RuntimeError(err)
            rows=output.splitlines();greet=next(row[6:] for row in rows if row.startswith('greet '));packet=next(row[7:] for row in rows if row.startswith('packet '))
            if bytes.fromhex(greet).decode()!='rs-h25-pilot':raise RuntimeError('unchanged client greet')
            expected_packet=run('dotnet',ORACLE,'packet').decode().strip()
            if packet!=expected_packet:raise RuntimeError('unchanged Bot LOGONREQ bytes differ')
            manifest['unchangedClient']={'greetingUtf8':greet,'packetBytes':len(bytes.fromhex(packet)),'packetSha256':hashlib.sha256(bytes.fromhex(packet)).hexdigest()}
            print(f'unchanged Bot: greeting and {len(bytes.fromhex(packet))}-byte LOGONREQ packet match',flush=True)
        finally:
            if peer is not None:
                try:peer.communicate('\n',timeout=10)
                except subprocess.TimeoutExpired:peer.kill();peer.communicate()
            if server.poll() is None:server.kill();server.communicate()
        # Negative controls actually rerun the Rust listener with a changed
        # admission cap or wrong in-progress deadline; report first event/field.
        controls=[]
        with tempfile.TemporaryDirectory(prefix='rs-h25-controls-') as temp:
            for name,key,value,expected in [('pending-cap','maxPending',2,'timeline[1].outcome'),('frame-deadline','frameMs',20000,'timeline[5].established')]:
                script=FIXTURES/(name+'.script.json');mutant=json.loads(script.read_text())
                if key=='maxPending':mutant['actions']=mutant['actions'][:2]
                else:mutant['actions']=mutant['actions'][:6]
                mutant['settings'][key]=value
                path=Path(temp)/(name+'.json');path.write_text(json.dumps(mutant))
                actual=json.loads(run(RUST,path));golden=json.loads(script.with_name(name+'.golden.json').read_text())[:len(actual)]
                field=difference(golden,actual)
                # Alphabetical comparison finds cap counters before outcome.
                if field != expected:raise RuntimeError(f'negative control {name}: expected {expected}, found {field}')
                controls.append({'control':name,'event':len(actual)-1,'field':field,'changedSetting':key,'actual':actual[-1],'expected':golden[-1]})
                print('negative control '+name+': '+field,flush=True)
        manifest['negativeControls']=controls
        encoded=(json.dumps(manifest,indent=2,sort_keys=True)+'\n').encode()
        dest=FIXTURES/'manifest.json'
        if args.write:dest.write_bytes(encoded)
        elif dest.read_bytes()!=encoded:raise RuntimeError('manifest source/input/receipt drift')
    print('H25 independent loopback oracle clean',flush=True)
if __name__=='__main__':main()
