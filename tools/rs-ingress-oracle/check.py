#!/usr/bin/env python3
"""H26 independent production C# regeneration, byte equality and real mutants.

Owns /tmp/allegiance-test-tiers.lock. Never wrap this script in flock.
"""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT=Path(__file__).resolve().parents[2]
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/ingress'
PROJECT=ROOT/'src/Allegiance.Server.Rust'
CS=ROOT/'tools/rs-ingress-oracle/bin/Debug/net10.0/rs-ingress-oracle.dll'
RUST=PROJECT/'target/debug/examples/ingress'
SOURCES=[
 'src/Allegiance.Server/ServerHost.cs','src/Allegiance.Server/InboundPacket.cs',
 'src/Allegiance.Core/Transport/ITransport.cs','src/Allegiance.Core/Transport/TcpTransport.cs',
 'src/Allegiance.Core/Wire/FedPacket.cs','src/Allegiance.Core/Wire/Ping.cs',
 'tests/Allegiance.Core.Tests/Transport/P1101IngressTests.cs','src/Allegiance.Bot/Bot.cs',
 'src/Allegiance.Server.Rust/src/net/ingress.rs','src/Allegiance.Server.Rust/examples/ingress.rs',
 'tests/Allegiance.Server.Rust.Tests/support/ingress_scenario.rs',
 'tools/rs-ingress-oracle/Program.cs','tools/rs-ingress-oracle/check.py','tools/rs-ingress-oracle/make_scripts.py',
]
def run(*args,**kwargs):
    result=subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,timeout=300,**kwargs)
    if result.returncode:raise RuntimeError(result.stderr.decode(errors='replace')+'\n'+result.stdout.decode(errors='replace'))
    return result.stdout

def difference(a,b,path='rows'):
    if isinstance(a,dict) and isinstance(b,dict):
        for key in sorted(a.keys()|b.keys()):
            if key not in a or key not in b:return path+'.'+key
            value=difference(a[key],b[key],path+'.'+key)
            if value:return value
    elif isinstance(a,list) and isinstance(b,list):
        for i,(x,y) in enumerate(zip(a,b)):
            value=difference(x,y,f'{path}[{i}]')
            if value:return value
        if len(a)!=len(b):return path+'.length'
    elif a!=b:return path
    return None

def controls():
    # Compile actual source mutations in disposable isolated workspaces. The
    # real working tree, lockfile and wire-lane sources are never modified.
    original=(PROJECT/'src/net/ingress.rs').read_text()
    changes=[
      ('swapped-fair-share-rotation','.position(|p| *p > self.last_selected_peer)',
       '.position(|p| *p < self.last_selected_peer)','p1101-six-drains.on.script.json'),
      ('wrong-rollback-charge','account.bytes = (account.bytes - charge).max(0);',
       'account.bytes = (account.bytes - len as i64).max(0);','bytes-rollback.on.script.json'),
    ]
    receipts=[]
    for name,old,new,script in changes:
        if old not in original:raise RuntimeError('mutation anchor absent: '+name)
        with tempfile.TemporaryDirectory(prefix='rs-h26-mutant-',dir=ROOT/'.scratch') as tmp:
            root=Path(tmp);crate=root/'src/Allegiance.Server.Rust';crate.mkdir(parents=True)
            shutil.copytree(PROJECT/'src',crate/'src')
            config=root/'tools/rs-oracle/config';config.parent.mkdir(parents=True)
            shutil.copytree(ROOT/'tools/rs-oracle/config',config)
            (crate/'examples').mkdir();shutil.copy2(PROJECT/'examples/ingress.rs',crate/'examples/ingress.rs')
            support=root/'tests/Allegiance.Server.Rust.Tests/support';support.mkdir(parents=True)
            shutil.copy2(ROOT/'tests/Allegiance.Server.Rust.Tests/support/ingress_scenario.rs',support/'ingress_scenario.rs')
            manifest=(PROJECT/'Cargo.toml').read_text().replace('members = [".", "../../tools/rs-journal"]','members = ["."]').replace('default-members = [".", "../../tools/rs-journal"]','default-members = ["."]')
            # Keep the locked path dependency resolvable; no journal source edit.
            journal=root/'tools/rs-journal';journal.parent.mkdir(parents=True,exist_ok=True);shutil.copytree(ROOT/'tools/rs-journal',journal,ignore=shutil.ignore_patterns('target','bin','obj'))
            (crate/'Cargo.toml').write_text(manifest);shutil.copy2(PROJECT/'Cargo.lock',crate/'Cargo.lock')
            changed=original.replace(old,new);(crate/'src/net/ingress.rs').write_text(changed)
            env=os.environ.copy();env['CARGO_TARGET_DIR']=str(ROOT/'.scratch/rs-h26/mutant-target')
            run('cargo','build','--manifest-path',crate/'Cargo.toml','--locked','--example','ingress',env=env)
            actual=json.loads(run(Path(env['CARGO_TARGET_DIR'])/'debug/examples/ingress',FIXTURES/script))
            expected=json.loads((FIXTURES/script.replace('.script.','.golden.')).read_bytes())
            drains=[(a,b) for a,b in zip(expected,actual) if a['op']=='drain']
            for drain,(a,b) in enumerate(drains,1):
                if a==b:continue
                if name=='swapped-fair-share-rotation':
                    field=difference(a['deliveries'],b['deliveries'],'deliveries')
                    index=next(i for i,(x,y) in enumerate(zip(a['deliveries'],b['deliveries'])) if x!=y)
                    peer=a['deliveries'][index]['peer']
                    if peer!=b['deliveries'][index]['peer']:field=f'deliveries[{index}].peer'
                else:
                    field=difference(a['charges'],b['charges'],'charges');peer=1
                if not field:raise RuntimeError('mutant missed requested field')
                receipts.append({'control':name,'drain':drain,'peer':peer,'field':field,'sourceMutationSha256':hashlib.sha256(changed.encode()).hexdigest()})
                print(f'negative control {name}: drain {drain}, peer {peer}, {field}',flush=True)
                break
            else:raise RuntimeError('surviving mutant '+name)
    return receipts

def assert_p1101_tape(rows):
    from make_scripts import CAPTURED
    expected=['1+P1 1/1 2+P2 3+P3','1/2 2/1 2/2 3/1','1/3 2/3 3/2 3/3','1/4 1- 2/4 3/4','2- 3-','']
    actual=[]
    for row in rows:
        if row['op']!='drain':continue
        tokens=[]
        for event in row['deliveries']:
            peer=event['peer'];kind=event['kind']
            if kind=='join':tokens.append(f'{peer}+{event["name"]}')
            elif kind=='leave':tokens.append(f'{peer}-')
            else:tokens.append(f'{peer}/{CAPTURED.index(event["hex"])+1}')
        actual.append(' '.join(tokens))
    if actual!=expected:raise RuntimeError('original P1101 six-drain baseline drift')

def loopback(mode):
    expected=run('dotnet',CS,'loopback',str(mode).lower())
    server=subprocess.Popen([str(RUST),'listen',str(mode).lower()],cwd=ROOT,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
    peer=None
    try:
        port=server.stdout.readline().strip()
        peer=subprocess.Popen(['dotnet',str(CS),'peer',port],cwd=ROOT,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
        output,err=server.communicate(timeout=20)
        if server.returncode:raise RuntimeError(err)
        actual=output.encode()
        if expected!=actual:raise RuntimeError('loopback: '+str(difference(json.loads(expected),json.loads(actual))))
        rows=json.loads(actual);events=rows[0]['deliveries']
        if [e['kind'] for e in events]!=['join','packet'] or events[1]['decode']['messages'][0]['id']!=1:raise RuntimeError('LOGONREQ position')
        body=bytes.fromhex(events[1]['hex'])
        if run('dotnet',CS,'packet').decode().strip()!=body.hex():raise RuntimeError('unchanged Bot LOGONREQ bytes')
        return expected,{'mode':mode,'drain':1,'position':1,'peer':1,'packetBytes':len(body),'sha256':hashlib.sha256(body).hexdigest()}
    finally:
        if peer is not None:
            try:peer.communicate('\n',timeout=10)
            except subprocess.TimeoutExpired:peer.kill();peer.communicate()
        if server.poll() is None:server.kill();server.communicate()

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');args=p.parse_args()
    manifest={'schema':'rs-h26-ingress-proof/1','oracleSha':'85ec8623','sources':{s:hashlib.sha256((ROOT/s).read_bytes()).hexdigest() for s in SOURCES},'fixtures':{}}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build:
            run('dotnet','build','tools/rs-ingress-oracle/rs-ingress-oracle.csproj','-p:NuGetAudit=false','-v:q')
            run('cargo','build','--manifest-path',PROJECT/'Cargo.toml','--locked','--example','ingress')
        for script in sorted(FIXTURES.glob('*.script.json')):
            expected=run('dotnet',CS,script);actual=run(RUST,script)
            if expected!=actual:
                field=difference(json.loads(expected),json.loads(actual))
                (ROOT/'.scratch/rs-h26/mismatch-csharp.json').write_bytes(expected)
                (ROOT/'.scratch/rs-h26/mismatch-rust.json').write_bytes(actual)
                raise RuntimeError(f'{script.name}: {field}: C# and Rust differ')
            if script.name.startswith('p1101-six-drains.'):assert_p1101_tape(json.loads(expected))
            golden=script.with_name(script.name.replace('.script.','.golden.'))
            if args.write:golden.write_bytes(expected)
            elif golden.read_bytes()!=expected:raise RuntimeError('regeneration drift: '+golden.name)
            for path in [script,golden]:manifest['fixtures'][path.name]=hashlib.sha256(path.read_bytes()).hexdigest()
            print(f'{script.name}: {sum(r["op"]=="drain" for r in json.loads(actual))} drains byte-equal',flush=True)
        manifest['loopbacks']=[]
        for mode in [False,True]:
            data,receipt=loopback(mode);manifest['loopbacks'].append(receipt)
            golden=FIXTURES/f'loopback.{"on" if mode else "off"}.golden.json'
            if args.write:golden.write_bytes(data)
            elif golden.read_bytes()!=data:raise RuntimeError('loopback drift')
            manifest['fixtures'][golden.name]=hashlib.sha256(data).hexdigest()
            print(f'unchanged Bot predecode={mode}: LOGONREQ at drain 1 / position 1',flush=True)
        manifest['negativeControls']=controls()
        encoded=(json.dumps(manifest,indent=2,sort_keys=True)+'\n').encode();dest=FIXTURES/'manifest.json'
        if args.write:dest.write_bytes(encoded)
        elif dest.read_bytes()!=encoded:raise RuntimeError('source/fixture/controls manifest drift')
    print('H26 independent ordered ingress oracle clean',flush=True)
if __name__=='__main__':main()
