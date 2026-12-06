#!/usr/bin/env python3
"""Independent production C# output oracle. Owns the shared .NET test lock."""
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
PROJECT=ROOT/'src/Allegiance.Server.Rust'
FIX=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/output'
CS=ROOT/'tools/rs-output-oracle/bin/Debug/net10.0/rs-output-oracle.dll'
RUST=PROJECT/'target/debug/examples/output'
SOURCES=['src/Allegiance.Core/Transport/TcpTransport.cs','src/Allegiance.Core/Transport/ServerTransportMux.cs','src/Allegiance.Core/Transport/EgressAccounting.Transports.cs','src/Allegiance.Bot/Bot.cs','src/Allegiance.Server.Rust/src/net/writer.rs','src/Allegiance.Server.Rust/src/net/mux.rs','src/Allegiance.Server.Rust/examples/output.rs','tests/Allegiance.Server.Rust.Tests/support/output_scenario.rs','tools/rs-output-oracle/Program.cs','tools/rs-output-oracle/BotEndpoint.cs','tools/rs-output-oracle/loopback.py','tests/Allegiance.Server.Rust.Tests/support/output_bot.rs','tests/Allegiance.Server.Rust.Tests/support/output_bench.rs','tools/rs-output-oracle/check.py','tools/rs-output-oracle/make_scripts.py']
def run(*args,**kw):
    p=subprocess.run(list(map(str,args)),cwd=ROOT,capture_output=True,timeout=300,**kw)
    if p.returncode:raise RuntimeError(p.stderr.decode(errors='replace')+'\n'+p.stdout.decode(errors='replace'))
    return p.stdout

def diff(a,b,path='rows'):
    if isinstance(a,dict) and isinstance(b,dict):
        for k in sorted(a.keys()|b.keys()):
            if k not in a or k not in b:return path+'.'+k
            d=diff(a[k],b[k],path+'.'+k)
            if d:return d
    elif isinstance(a,list) and isinstance(b,list):
        for i,(x,y) in enumerate(zip(a,b)):
            d=diff(x,y,f'{path}[{i}]')
            if d:return d
        if len(a)!=len(b):return path+'.length'
    elif a!=b:return path

def compare(expected,actual,name):
    if expected==actual:return
    (ROOT/'.scratch/rs-h27/mismatch-csharp.json').write_bytes(expected)
    (ROOT/'.scratch/rs-h27/mismatch-rust.json').write_bytes(actual)
    a,b=json.loads(expected),json.loads(actual)
    for row,other in zip(a,b):
        if row!=other:raise RuntimeError(f'{name}: step {row["step"]}, connection {row["connection"]}, field {diff(row,other,"row")}')
    raise RuntimeError(name+': '+str(diff(a,b)))

def controls():
    source=(PROJECT/'src/net/writer.rs').read_text()
    variants=[('swapped-lane-order','for lane in 0..3 {','for lane in [0, 2, 1] {','priority.pool.single.script.json'),('wrong-partial-offset','s.offset += n;','s.offset += n.saturating_sub(1);','partial-1.pool.single.script.json')]
    results=[]
    for name,old,new,script in variants:
        if source.count(old)!=1:raise RuntimeError('mutation anchor: '+name)
        with tempfile.TemporaryDirectory(prefix='mutant-',dir=ROOT/'.scratch/rs-h27') as tmp:
            root=Path(tmp);crate=root/'src/Allegiance.Server.Rust';crate.mkdir(parents=True)
            shutil.copytree(PROJECT/'src',crate/'src');(crate/'src/net/writer.rs').write_text(source.replace(old,new))
            (crate/'examples').mkdir();shutil.copy2(PROJECT/'examples/output.rs',crate/'examples/output.rs')
            support=root/'tests/Allegiance.Server.Rust.Tests/support';support.mkdir(parents=True);shutil.copy2(ROOT/'tests/Allegiance.Server.Rust.Tests/support/output_scenario.rs',support/'output_scenario.rs');shutil.copy2(ROOT/'tests/Allegiance.Server.Rust.Tests/support/output_bot.rs',support/'output_bot.rs');shutil.copy2(ROOT/'tests/Allegiance.Server.Rust.Tests/support/output_bench.rs',support/'output_bench.rs')
            (root/'tools').mkdir();shutil.copytree(ROOT/'tools/rs-journal',root/'tools/rs-journal',ignore=shutil.ignore_patterns('target','bin','obj'))
            config=root/'tools/rs-oracle/config';config.parent.mkdir();shutil.copytree(ROOT/'tools/rs-oracle/config',config)
            shutil.copy2(PROJECT/'Cargo.toml',crate/'Cargo.toml');shutil.copy2(PROJECT/'Cargo.lock',crate/'Cargo.lock')
            env=os.environ.copy();env['CARGO_TARGET_DIR']=str(ROOT/'.scratch/rs-h27/mutant-target')
            run('cargo','build','--manifest-path',crate/'Cargo.toml','--locked','--example','output',env=env)
            actual=json.loads(run(Path(env['CARGO_TARGET_DIR'])/'debug/examples/output',FIX/script))
            expected=json.loads((FIX/script.replace('.script.','.golden.')).read_bytes())
            for a,b in zip(expected,actual):
                if a==b:continue
                field=diff(a,b,'row')
                receipt=dict(control=name,step=a['step'],connection=a['connection'],field=field,sourceMutationSha256=hashlib.sha256(source.replace(old,new).encode()).hexdigest())
                results.append(receipt);print(f'negative control {name}: step {a["step"]}, connection {a["connection"]}, field {field}',flush=True);break
            else:raise RuntimeError('surviving mutant: '+name)
    return results

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--skip-controls',action='store_true');args=p.parse_args()
    (ROOT/'.scratch/rs-h27').mkdir(exist_ok=True,parents=True)
    manifest=dict(schema='rs-h27-output/1',oracleSha='85ec8623',sources={s:hashlib.sha256((ROOT/s).read_bytes()).hexdigest() for s in SOURCES},fixtures={})
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build:
            run('dotnet','build','tools/rs-output-oracle/rs-output-oracle.csproj','-p:NuGetAudit=false','-v:q')
            run('cargo','build','--manifest-path',PROJECT/'Cargo.toml','--locked','--example','output')
        steps=0
        for script in sorted(FIX.glob('*.script.json')):
            expected=run('dotnet',CS,script);actual=run(RUST,script);compare(expected,actual,script.name)
            golden=script.with_name(script.name.replace('.script.','.golden.'))
            if args.write:golden.write_bytes(expected)
            elif expected!=golden.read_bytes():raise RuntimeError('independent regeneration drift: '+golden.name)
            steps+=len(json.loads(actual))
            for f in [script,golden]:manifest['fixtures'][f.name]=hashlib.sha256(f.read_bytes()).hexdigest()
        print(f'{len(list(FIX.glob("*.script.json")))} scripts / {steps} step dumps byte-equal in both modes, batch off/on',flush=True)
        # Repeat every applicable action tape through real sockets, preserving
        # scripted acceptance boundaries; one-byte readers validate each chunk.
        real_count=0
        for script in sorted(FIX.glob('*.script.json')):
            if json.loads(script.read_bytes()).get('connections',1)==0:continue
            expected=run('dotnet',CS,script,'--real');actual=run(RUST,script,'--real');compare(expected,actual,'real '+script.name)
            compare(script.with_name(script.name.replace('.script.','.golden.')).read_bytes(),actual,'real/scripted '+script.name);real_count+=1
        manifest['realSocketScripts']=real_count
        print(f'{real_count} real loopback scripts with one-byte throttled readers byte-equal',flush=True)
        if args.skip_controls:return
        manifest['negativeControls']=controls()
        # Bot proof is run independently by the checker, sharing its lock.
        from loopback import bot_proof
        manifest['bot']=bot_proof(args.write)
        for path in FIX.glob('bot.*.stream.hex'):manifest['fixtures'][path.name]=hashlib.sha256(path.read_bytes()).hexdigest()
        encoded=(json.dumps(manifest,indent=2,sort_keys=True)+'\n').encode()
        if args.write:(FIX/'manifest.json').write_bytes(encoded)
        elif encoded!=(FIX/'manifest.json').read_bytes():raise RuntimeError('source/fixtures/control manifest drift')
    print('H27 independent TCP output/mux oracle clean',flush=True)
if __name__=='__main__':main()
