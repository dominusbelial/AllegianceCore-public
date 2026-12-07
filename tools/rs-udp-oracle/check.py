#!/usr/bin/env python3
"""H28 byte-exact independent C# UDP oracle. Owns shared .NET lock."""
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
FIX=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/udp'
PROJECT=ROOT/'src/Allegiance.Server.Rust'
CS=ROOT/'tools/rs-udp-oracle/bin/Debug/net10.0/rs-udp-oracle.dll'
RUST=PROJECT/'target/debug/examples/udp_frame'
SOURCES=[str(p.relative_to(ROOT)) for p in sorted((ROOT/'src/Allegiance.Core/Transport').glob('UdpTransport*.cs'))]+[
 'src/Allegiance.Core/Transport/TcpTransport.cs','src/Allegiance.Core/Profiling/DelayHistogram.cs',
 'src/Allegiance.Core/Transport/ITransport.cs','src/Allegiance.Core/Transport/IServerTransport.cs','src/Allegiance.Core/Transport/ConnectionId.cs',
 'src/Allegiance.Server.Rust/src/net/udp_frame.rs',
 'src/Allegiance.Server.Rust/src/net/udp_frame/cookie.rs',
 'src/Allegiance.Server.Rust/src/net/udp_frame/records.rs',
 'src/Allegiance.Server.Rust/examples/udp_frame.rs',
 'tests/Allegiance.Server.Rust.Tests/support/udp_scenario.rs',
 'tests/Allegiance.Server.Rust.Tests/support/udp_loopback.rs',
 'tests/Allegiance.Server.Rust.Tests/support/udp_bench.rs','tools/rs-udp-oracle/Benchmark.cs',
 'tools/rs-udp-oracle/loopback.py','tools/rs-udp-oracle/rs-udp-oracle.csproj',
 'tools/rs-udp-oracle/instrument.py','tools/rs-udp-oracle/Program.cs',
 'tools/rs-udp-oracle/OracleHooks.cs','tools/rs-udp-oracle/OracleUdpTransport.Proof.cs',
 'tools/rs-udp-oracle/NativePeer.cs','tools/rs-udp-oracle/check.py','tools/rs-udp-oracle/make_scripts.py',
]
def run(*args,**kw):
    result=subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,timeout=300,**kw)
    if result.returncode:raise RuntimeError(result.stderr.decode(errors='replace')+'\n'+result.stdout.decode(errors='replace'))
    return result.stdout

def difference(a,b,path='rows'):
    if isinstance(a,dict) and isinstance(b,dict):
        for key in sorted(a.keys()|b.keys()):
            if key not in a or key not in b:return path+'.'+key
            delta=difference(a[key],b[key],path+'.'+key)
            if delta:return delta
    elif isinstance(a,list) and isinstance(b,list):
        for i,(x,y) in enumerate(zip(a,b)):
            delta=difference(x,y,f'{path}[{i}]')
            if delta:return delta
        if len(a)!=len(b):return path+'.length'
    elif a!=b:return path
    return None

def controls():
    mutations=[('wrong-cookie-byte','src/net/udp_frame/cookie.rs','sha256(&outer)[..16].try_into().unwrap()',
      '{ let mut token: [u8; 16] = sha256(&outer)[..16].try_into().unwrap(); token[0] ^= 1; token }','wrong-cookie.script.json'),
      ('wrong-fragment-offset','src/net/udp_frame/records.rs','a.data[index * PAYLOAD..index * PAYLOAD + data.len()].copy_from_slice(data);',
      'let start = index * PAYLOAD - usize::from(index > 0); a.data[start..start + data.len()].copy_from_slice(data);','wrong-fragment-offset.script.json')]
    receipts=[]
    for name,path,old,new,script in mutations:
        original=(PROJECT/path).read_text()
        if original.count(old)!=1:raise RuntimeError('mutation anchor changed: '+name)
        with tempfile.TemporaryDirectory(prefix='rs-h28-mutant-',dir=ROOT/'.scratch') as tmp:
            root=Path(tmp);crate=root/'src/Allegiance.Server.Rust';crate.mkdir(parents=True)
            shutil.copytree(PROJECT/'src',crate/'src')
            config=root/'tools/rs-oracle/config';config.parent.mkdir(parents=True);shutil.copytree(ROOT/'tools/rs-oracle/config',config)
            journal=root/'tools/rs-journal';shutil.copytree(ROOT/'tools/rs-journal',journal,ignore=shutil.ignore_patterns('target','bin','obj'))
            (crate/'examples').mkdir();shutil.copy2(PROJECT/'examples/udp_frame.rs',crate/'examples/udp_frame.rs')
            support=root/'tests/Allegiance.Server.Rust.Tests/support';support.parent.mkdir(parents=True)
            shutil.copytree(ROOT/'tests/Allegiance.Server.Rust.Tests/support',support)
            shutil.copy2(PROJECT/'Cargo.toml',crate/'Cargo.toml');shutil.copy2(PROJECT/'Cargo.lock',crate/'Cargo.lock')
            changed=original.replace(old,new);(crate/path).write_text(changed)
            env=os.environ.copy();env['CARGO_TARGET_DIR']=str(ROOT/'.scratch/rs-h28/mutant-target')
            run('cargo','build','--manifest-path',crate/'Cargo.toml','--locked','--example','udp_frame',env=env)
            actual=json.loads(run(Path(env['CARGO_TARGET_DIR'])/'debug/examples/udp_frame',FIX/script))
            expected=json.loads((FIX/script.replace('.script.','.golden.')).read_bytes())
            for step,(a,b) in enumerate(zip(expected,actual)):
                if a==b:continue
                field=difference(a,b,'step')
                if name=='wrong-cookie-byte':
                    first=bytes.fromhex(a['datagrams'][0]['hex']);second=bytes.fromhex(b['datagrams'][0]['hex'])
                    offset=next(i for i,(x,y) in enumerate(zip(first,second)) if x!=y)
                    if offset!=32:raise RuntimeError('cookie mutant changed wrong field')
                    field='datagrams[0].cookie[0]';peer=a['datagrams'][0]['endpoint']
                else:
                    if not field.endswith('.data.sha256'):raise RuntimeError('offset mutant changed wrong field: '+field)
                    peer=1
                receipts.append(dict(control=name,step=step,peer=peer,field=field,sourceMutationSha256=hashlib.sha256(changed.encode()).hexdigest()))
                print(f'negative control {name}: step {step}, peer {peer}, field {field}',flush=True)
                break
            else:raise RuntimeError('surviving mutation: '+name)
    return receipts

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--development',action='store_true',help='compare scripts only, no manifest/control certification');args=p.parse_args()
    (ROOT/'.scratch/rs-h28').mkdir(parents=True,exist_ok=True)
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build:
            run('dotnet','build','tools/rs-udp-oracle/rs-udp-oracle.csproj','-p:NuGetAudit=false','-v:q')
            run('cargo','build','--manifest-path',PROJECT/'Cargo.toml','--locked','--example','udp_frame')
        manifest=dict(schema='rs-h28-udp-proof/1',oracleSha='85ec8623',sources={s:hashlib.sha256((ROOT/s).read_bytes()).hexdigest() for s in SOURCES},fixtures={})
        steps=0
        for script in sorted(FIX.glob('*.script.json')):
            expected=run('dotnet',CS,script);actual=run(RUST,script)
            if expected!=actual:
                (ROOT/'.scratch/rs-h28/mismatch-csharp.json').write_bytes(expected);(ROOT/'.scratch/rs-h28/mismatch-rust.json').write_bytes(actual)
                raise RuntimeError(script.name+': '+str(difference(json.loads(expected),json.loads(actual)))+' C# and Rust differ')
            golden=script.with_name(script.name.replace('.script.','.golden.'))
            if args.write:golden.write_bytes(expected)
            elif golden.read_bytes()!=expected:raise RuntimeError('C# regeneration drift: '+golden.name)
            for file in (script,golden):manifest['fixtures'][file.name]=hashlib.sha256(file.read_bytes()).hexdigest()
            count=len(json.loads(actual));steps+=count
            print(f'{script.name}: {count} steps byte-equal',flush=True)
        if args.development:return
        from loopback import check_loopback
        manifest['loopback']=check_loopback(run,CS,RUST)
        manifest['negativeControls']=controls()
        encoded=(json.dumps(manifest,indent=2,sort_keys=True)+'\n').encode();dest=FIX/'manifest.json'
        if args.write:dest.write_bytes(encoded)
        elif dest.read_bytes()!=encoded:raise RuntimeError('source/input/golden/control manifest drift')
    print(f'H28 independent UDP oracle clean: {len(list(FIX.glob("*.script.json")))} scripts / {steps} steps',flush=True)
if __name__=='__main__':main()
