#!/usr/bin/env python3
"""Opt-in H69 main-process backend. H70's join_serve defaults are unchanged."""
from contextlib import contextmanager
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(ROOT/'tools/rs-process-oracle'))
from harness import endpoint,environment,free_port,RS


def ensure_process_built():
    subprocess.run(['cargo','build','--manifest-path',str(ROOT/'src/Allegiance.Server.Rust/Cargo.toml'),
                    '--locked','--bin','allegiance-server'],cwd=ROOT,env=environment(),check=True,stdout=subprocess.DEVNULL)


@contextmanager
def process_endpoint(fixture=None,world=None,timeout=15,log=None,transport='tcp'):
    # timeout retains the H70 callable contract; the shared process owner has
    # its own 15-second readiness bound and always reaps the exact child.
    if timeout<=0 or timeout>120:raise ValueError('readiness timeout must be in (0,120]')
    fixture=Path(fixture or HERE/'fixtures/logon.json').resolve()
    (ROOT/'.scratch').mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='rs-h69-client-',dir=ROOT/'.scratch') as directory:
        work=Path(directory)
        value=json.loads(fixture.read_text())
        source=Path(world).resolve() if world else (fixture.parent/value['world']).resolve()
        value['world']=str(source)
        if value['config'].get('mission') is not None:
            data=json.loads(source.read_text())
            if not data.get('sides') or not data.get('sectors'):raise ValueError('join requires a populated world')
            value['config']['reservedShipIds']=[npc['id'] for npc in data.get('npcs',[])]
        server=value.setdefault('server',dict(port=0,bindAddress='127.0.0.1',
            discovery=dict(enabled=False),reconnect=dict(enabled=True,graceSeconds=5)))
        if server.get('artPath'):server['artPath']=str((fixture.parent/server['artPath']).resolve())
        if transport=='ws':server['webSocket']=dict(enabled=True,bindAddress='127.0.0.1',port=free_port(),
            path='/game',allowedOrigins=['http://localhost'],allowLoopbackDevelopment=True)
        if transport=='udp':server.setdefault('transport',{}).update(protocol='udp',udpPort=free_port(True))
        runtime=work/'fixture.json';runtime.write_text(json.dumps(value)+'\n')
        with endpoint('rust',runtime,work) as process:
            yield process.uri(transport)
        if log:
            Path(log).write_text('\n'.join(process.lines)+'\n'+(work/'rust.stderr.log').read_text())


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--fixture',type=Path,default=HERE/'fixtures/logon.json')
    parser.add_argument('--world',type=Path)
    parser.add_argument('--transport',choices=['tcp','ws','udp'],default='tcp')
    parser.add_argument('command',nargs=argparse.REMAINDER)
    args=parser.parse_args()
    command=args.command[1:] if args.command[:1]==['--'] else args.command
    if not command:parser.error('provide a consumer command after --')
    ensure_process_built()
    with process_endpoint(args.fixture,args.world,transport=args.transport) as uri:
        print('PROCESS_ENDPOINT_READY '+uri,flush=True)
        child=subprocess.Popen([part.replace('{server_endpoint}',uri) for part in command],cwd=ROOT)
        try:return child.wait(timeout=120)
        finally:
            if child.poll() is None:
                child.terminate()
                try:child.wait(timeout=5)
                except subprocess.TimeoutExpired:child.kill();child.wait(timeout=5)


if __name__=='__main__':raise SystemExit(main())
