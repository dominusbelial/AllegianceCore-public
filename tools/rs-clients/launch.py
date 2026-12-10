#!/usr/bin/env python3
"""Own a fixture endpoint, wait for bounded TCP readiness, run a consumer, reap the child."""
import argparse
from contextlib import contextmanager
import json
import os
from pathlib import Path
import select
import signal
import socket
import subprocess
import tempfile
import threading
import time

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/join_serve'
CSHARP = HERE / 'bin/Debug/net10.0/rs-clients.dll'
CONSUMERS = ('p1051-browser-host', 'p1048-ws-proof', 'hud2-proof', 'reconnect-fault')


def ensure_built(consumers=()):
    """Build what the harness runs, so it passes on a fresh checkout (Claude, RS-H70 gate fix 2026-12-09)."""
    env = dict(os.environ, PATH=str(Path.home() / '.cargo/bin') + os.pathsep + os.environ.get('PATH', ''))
    subprocess.run(['cargo', 'build', '--locked', '--quiet', '--example', 'join_serve'],
                   cwd=ROOT / 'src/Allegiance.Server.Rust', env=env, check=True)
    for project in [HERE / 'rs-clients.csproj', *(ROOT / f'tools/{c}/{c}.csproj' for c in consumers)]:
        subprocess.run(['dotnet', 'build', str(project), '-nologo', '-v', 'q', '-c', 'Debug', '-p:NuGetAudit=false'],
                       cwd=ROOT, env=env, check=True, stdout=subprocess.DEVNULL)


def wait_port(process, port, timeout):
    deadline = time.monotonic() + timeout
    while True:
        if process.poll() is not None:
            raise RuntimeError(f'endpoint exited before readiness: {process.returncode}')
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise TimeoutError('endpoint TCP readiness deadline exceeded')
        try:
            with socket.create_connection(('127.0.0.1', port), min(.2, remaining)):
                return
        except OSError:
            # A failed connection is the readiness test; bounded backoff is not readiness.
            select.select([], [], [], min(.025, remaining))


@contextmanager
def endpoint(backend='rust', fixture=None, world=None, timeout=15, log=None):
    """Yield a URI; temporary config and exact owned process are cleaned on every exit."""
    if backend == 'process':
        from process_launch import process_endpoint
        with process_endpoint(fixture, world, timeout, log) as uri:
            yield uri
        return
    with tempfile.TemporaryDirectory(prefix='rs-h70-', dir=ROOT / '.scratch') as directory:
        scratch = Path(directory)
        fixture = Path(fixture or HERE / 'fixtures/logon.json').resolve()
        config = json.loads(fixture.read_text())
        source_world = Path(world).resolve() if world else (fixture.parent / config['world']).resolve()
        if config['config'].get('mission') is not None:
            world_data = json.loads(source_world.read_text())
            if not world_data.get('sides') or not world_data.get('sectors'):
                raise ValueError('join.json requires --world from the local H53 probe; the public synthetic world is logon-only')
            config['config']['reservedShipIds'] = [npc['id'] for npc in world_data.get('npcs', [])]
        config['world'] = str(source_world)
        runtime = scratch / 'fixture.json'
        runtime.write_text(json.dumps(config))
        command = [str(RUST), str(runtime)] if backend == 'rust' else [
            'dotnet', str(CSHARP), 'serve-csharp', '--ready-file', str(scratch / 'ready'), '--fixture', str(runtime)]
        with (Path(log) if log else scratch / 'stderr.log').open('w') as errors:
            process = subprocess.Popen(command, cwd=ROOT, stdout=subprocess.PIPE, stderr=errors)
            try:
                deadline = time.monotonic() + timeout
                # Read bytewise: TextIO buffering can hide a second line from select().
                line = bytearray()
                while True:
                    remaining = deadline - time.monotonic()
                    if remaining <= 0:
                        raise TimeoutError('endpoint did not announce its port before the deadline')
                    readable, _, _ = select.select([process.stdout], [], [], min(.1, remaining))
                    if not readable:
                        if process.poll() is not None:
                            raise RuntimeError(f'endpoint exited before port announcement: {process.returncode}')
                        continue
                    char = os.read(process.stdout.fileno(), 1)
                    if not char:
                        raise RuntimeError('endpoint closed stdout before announcing its port')
                    line.extend(char)
                    if len(line) > 65536:
                        raise RuntimeError('oversize endpoint announcement')
                    if char == b'\n':
                        text = line.decode(errors='replace').strip()
                        line.clear()
                        if text.startswith('port='):
                            port = int(text[5:])
                            if not 1 <= port <= 65535:
                                raise ValueError('endpoint announced an invalid port')
                            break
                wait_port(process, port, max(.001, deadline - time.monotonic()))
                # Announcements are complete; drain subsequent logs to avoid a full pipe.
                def discard_logs():
                    while process.stdout.read(8192):
                        pass
                drain = threading.Thread(target=discard_logs, daemon=True)
                drain.start()
                yield f'tcp://127.0.0.1:{port}'
            finally:
                if process.poll() is None:
                    process.terminate()
                    try:
                        process.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        process.wait(timeout=5)
                if 'drain' in locals():
                    drain.join(timeout=2)
                process.stdout.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--backend', choices=['rust', 'csharp', 'process'], default='rust')
    parser.add_argument('--fixture', type=Path, default=HERE / 'fixtures/logon.json')
    parser.add_argument('--world', type=Path, help='Local H53 probe world for the join template; never publish private worlds')
    parser.add_argument('--ready-timeout', type=float, default=15)
    parser.add_argument('--consumer-timeout', type=float, default=120)
    parser.add_argument('command', nargs=argparse.REMAINDER, help='After --: consumer argv; {server_endpoint} is replaced')
    args = parser.parse_args()
    if not 0 < args.ready_timeout <= 120 or not 0 < args.consumer_timeout <= 21600:
        parser.error('timeouts must be positive and bounded (readiness <=120; consumer <=21600)')
    command = args.command[1:] if args.command[:1] == ['--'] else args.command
    if not command:
        parser.error('provide a consumer command after --')
    def stop_signal(number, _frame):
        raise SystemExit(128 + number)
    signal.signal(signal.SIGTERM, stop_signal)
    signal.signal(signal.SIGINT, stop_signal)
    (ROOT / '.scratch').mkdir(exist_ok=True)
    if args.backend == 'process':
        from process_launch import ensure_process_built
        ensure_process_built()
    with endpoint(args.backend, args.fixture, args.world, args.ready_timeout) as uri:
        print(f'ENDPOINT_READY backend={args.backend} {uri}', flush=True)
        consumer = subprocess.Popen([part.replace('{server_endpoint}', uri) for part in command], cwd=ROOT)
        try:
            return consumer.wait(timeout=args.consumer_timeout)
        finally:
            if consumer.poll() is None:
                consumer.terminate()
                try:
                    consumer.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    consumer.kill()
                    consumer.wait(timeout=5)


if __name__ == '__main__':
    raise SystemExit(main())
