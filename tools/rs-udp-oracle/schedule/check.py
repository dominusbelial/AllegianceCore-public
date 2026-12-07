#!/usr/bin/env python3
"""H29 independent scheduling/traversal oracle. Owns the shared .NET lock."""
import argparse,fcntl,gzip,hashlib,json,os,subprocess,sys,importlib.util
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
spec=importlib.util.spec_from_file_location('h28check',ROOT/'tools/rs-udp-oracle/check.py')
h28=importlib.util.module_from_spec(spec);spec.loader.exec_module(h28)
difference=h28.difference
FIX=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/udp-schedule'
PROJECT=ROOT/'src/Allegiance.Server.Rust'
RUST=PROJECT/'target/debug/examples/udp_schedule'
CS=ROOT/'tools/rs-udp-oracle/schedule/bin/Debug/net10.0/schedule-oracle.dll'
def run(*cmd,**kw):
    p=subprocess.run(list(map(str,cmd)),cwd=ROOT,capture_output=True,timeout=180,**kw)
    if p.returncode:raise RuntimeError(p.stdout.decode(errors='replace')+'\n'+p.stderr.decode(errors='replace'))
    return p.stdout

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--development',action='store_true');a=p.parse_args()
    with open('/tmp/allegiance-test-tiers.lock','a')as lock:
        print('Waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        if not a.no_build:
            run('dotnet','build','tools/rs-udp-oracle/schedule/schedule-oracle.csproj','-p:NuGetAudit=false','-v:q')
            run('cargo','build','--manifest-path',PROJECT/'Cargo.toml','--locked','--example','udp_schedule')
        count=0
        for script in sorted(FIX.glob('*.script.json')):
            expected=run('dotnet',CS,script);actual=run(RUST,script)
            if expected!=actual:
                (ROOT/'.scratch/rs-h29/mismatch-csharp.json').write_bytes(expected);(ROOT/'.scratch/rs-h29/mismatch-rust.json').write_bytes(actual)
                field=difference(json.loads(expected),json.loads(actual))
                raise RuntimeError(script.name+': '+str(field))
            golden=script.with_name(script.name.replace('.script.json','.golden.json.gz'));digest=script.with_name(script.name.replace('.script.json','.golden.sha256'))
            if a.write:golden.write_bytes(gzip.compress(expected,mtime=0));digest.write_text(hashlib.sha256(expected).hexdigest()+'\n')
            elif gzip.decompress(golden.read_bytes())!=expected:raise RuntimeError('golden drift '+script.name)
            steps=len(json.loads(actual));count+=steps;print(script.name+f': {steps} steps byte-equal',flush=True)
        if not a.development:
            from loopback import check_loopback,check_fallback
            live=dict(udp=check_loopback(run,CS,RUST),fallback=check_fallback(run,CS,RUST))
            if a.write:(FIX/'loopback.json').write_text(json.dumps(live,indent=2,sort_keys=True)+'\n')
            from controls import check_controls
            controls=check_controls(run,difference)
            sources=list((ROOT/'src/Allegiance.Core/Transport').glob('UdpTransport*.cs'))+[ROOT/'src/Allegiance.Core/Transport'/n for n in ['NatTraversalClient.cs','NatTraversalContracts.cs','StunBinding.cs','DualTransport.cs','TransportFactory.cs','ServerTransportMux.cs','TcpTransport.cs','ITransport.cs','IServerTransport.cs','ConnectionId.cs']]+[ROOT/'src/Allegiance.Core/Profiling/DelayHistogram.cs']
            sources+=list((ROOT/'tools/rs-udp-oracle/schedule').glob('*.cs'))+list((ROOT/'tools/rs-udp-oracle/schedule').glob('*.py'))+list((ROOT/'tools/rs-udp-oracle/schedule').glob('*.csproj'))
            sources+=list((PROJECT/'src/net/udp_schedule').glob('*.rs'))+[PROJECT/'src/net/udp_schedule.rs',PROJECT/'examples/udp_schedule.rs']+list((ROOT/'tests/Allegiance.Server.Rust.Tests/support').glob('udp_schedule*.rs'))+list((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('udp_schedule*.rs'))
            # H28 byte-identical predecessor files are pinned as consumer inputs.
            sources+=[PROJECT/'src/net/udp_frame.rs',PROJECT/'src/net/udp_frame/records.rs']
            fixture_files=[f for f in sorted(FIX.iterdir())if f.name.endswith(('.script.json','.golden.sha256','.golden.json.gz'))]
            manifest=dict(schema='rs-h29-udp-schedule-proof/1',oracleSha='85ec8623',sources={str(f.relative_to(ROOT)):hashlib.sha256(f.read_bytes()).hexdigest()for f in sorted(sources)},fixtures={f.name:hashlib.sha256(f.read_bytes()).hexdigest()for f in fixture_files},negativeControls=controls,scripts=len(list(FIX.glob('*.script.json'))),steps=count)
            encoded=(json.dumps(manifest,indent=2,sort_keys=True)+'\n').encode();dest=FIX/'manifest.json'
            if a.write:dest.write_bytes(encoded)
            elif dest.read_bytes()!=encoded:raise RuntimeError('source/input/golden/control manifest drift')
        from trace import trace
        text=trace();dest=FIX/'loss-reorder.trace.md'
        if a.write:dest.write_text(text)
        elif dest.read_text()!=text:raise RuntimeError('published trace drift')
        print(f'H29 independent UDP scheduling oracle clean: {len(list(FIX.glob("*.script.json")))} scripts / {count} steps',flush=True)
if __name__=='__main__':main()
