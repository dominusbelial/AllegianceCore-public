#!/usr/bin/env python3
"""Regenerate H24 with the independent C# host and compare every byte to Rust.

The input scripts and core/map bytes are public synthetic H23 fixtures. This
checker takes its own shared .NET test lock; never wrap it in flock.
"""
import argparse
import fcntl
import json
import os
from pathlib import Path
import subprocess
import tempfile

ROOT=Path(__file__).resolve().parents[2]
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner'
ORACLE=ROOT/'tools/rs-igc-oracle/bin/Debug/net10.0/rs-igc-oracle.dll'
RUST=ROOT/'src/Allegiance.Server.Rust/target/debug/examples/tick_owner'


def run(*args):
    return subprocess.run(list(map(str,args)),cwd=ROOT,check=True,capture_output=True).stdout


def first_difference(a,b,path='owner'):
    if isinstance(a,dict) and isinstance(b,dict):
        for k in sorted(a.keys()|b.keys()):
            if k not in a or k not in b:return path+'.'+k+': property missing'
            found=first_difference(a[k],b[k],path+'.'+k)
            if found:return found
    elif isinstance(a,list) and isinstance(b,list):
        for i,(x,y) in enumerate(zip(a,b)):
            found=first_difference(x,y,f'{path}[{i}]')
            if found:return found
        if len(a)!=len(b):return path+': length differs'
    elif a!=b:return path+': value differs'
    return None


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--no-build',action='store_true')
    parser.add_argument('--write',action='store_true',help='intentional public golden refresh')
    args=parser.parse_args()
    if not args.no_build:
        run('dotnet','build','tools/rs-igc-oracle/rs-igc-oracle.csproj','-p:NuGetAudit=false','-v:q')
        env=os.environ.copy();env['CARGO_HOME']=str(ROOT/'.scratch/cargo-home')
        subprocess.run(['cargo','build','--locked','--example','tick_owner'],cwd=ROOT/'src/Allegiance.Server.Rust',env=env,check=True)
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('Waiting for shared .NET test lock',flush=True)
        fcntl.flock(lock,fcntl.LOCK_EX)
        with tempfile.TemporaryDirectory(prefix='rs-h24-public-') as temp:
            run('dotnet',ORACLE,'export-h24',temp)
            scripts=sorted(FIXTURES.glob('*.script.json'))
            for script in scripts:
                name=script.name.replace('.script.json','.golden.json')
                oracle=(Path(temp)/name).read_bytes()
                actual=run(RUST,script)
                if actual!=oracle:
                    raise RuntimeError(name+': '+str(first_difference(json.loads(oracle),json.loads(actual))))
                if args.write:(FIXTURES/name).write_bytes(oracle)
                elif (FIXTURES/name).read_bytes()!=oracle:
                    raise RuntimeError(name+': independent C# regeneration drift')
            manifest=(Path(temp)/'manifest.json').read_bytes()
            if args.write:(FIXTURES/'manifest.json').write_bytes(manifest)
            elif (FIXTURES/'manifest.json').read_bytes()!=manifest:
                raise RuntimeError('manifest.json: source/input/golden hash drift')
            print(f'H24: {len(scripts)} scripts regenerated; every canonical C#/Rust byte matches')


if __name__=='__main__':
    main()
