"""Bounded exact-process lifetime and shared synthetic operator fixture."""
from contextlib import contextmanager
from pathlib import Path
import json
import os
import queue
import signal
import socket
import subprocess
import threading
import time

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/process'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
CS = HERE / 'bin/Debug/net10.0/rs-process-oracle.dll'
RS = CRATE / 'target/debug/allegiance-server'


def environment():
    env = os.environ.copy()
    env.update(TMPDIR='/tmp', NuGetAudit='false')
    env.setdefault('CARGO_HOME', '/tmp/rs-h69-cargo')
    env['PATH'] = str(Path.home() / '.cargo/bin') + os.pathsep + env.get('PATH', '')
    return env


def run(argv, **kwargs):
    result = subprocess.run(list(map(str, argv)), cwd=ROOT, env=environment(), capture_output=True, **kwargs)
    if result.returncode:
        raise RuntimeError(f'{Path(str(argv[0])).name} exit={result.returncode}: ' + (result.stdout + result.stderr).decode(errors='replace')[-2500:])
    return result.stdout


def free_port(udp=False):
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM if udp else socket.SOCK_STREAM) as sock:
        sock.bind(('127.0.0.1', 0))
        return sock.getsockname()[1]


def runtime_fixture(work, *, fixture=None, transport='tcp', lobby=None):
    fixture = Path(fixture or FIXTURES / 'process.json').resolve()
    value = json.loads(fixture.read_text())
    value['world'] = str((fixture.parent / value['world']).resolve())
    server = value.setdefault('server', {})
    if server.get('artPath'):
        server['artPath'] = str((fixture.parent / server['artPath']).resolve())
    server.setdefault('discovery', {})['enabled'] = False
    if transport == 'ws':
        server['webSocket'] = dict(enabled=True, bindAddress='127.0.0.1', port=free_port(),
            path='/game', allowedOrigins=['http://localhost'], allowLoopbackDevelopment=True)
    if transport == 'udp':
        server.setdefault('transport', {}).update(protocol='udp', udpPort=free_port(True))
    if lobby:
        server['lobby'] = dict(url=lobby, displayName='RS-H69 process', publicAddress='server.invalid')
    work.mkdir(parents=True, exist_ok=True)
    path = work / 'fixture.json'
    path.write_text(json.dumps(value, indent=2) + '\n')
    (work / 'server.json').write_text(json.dumps(server, indent=2) + '\n')
    return path


class Endpoint:
    def __init__(self, backend, fixture, work, binary=None, stdin=None, configured=False):
        command = [str(binary or RS), '--process-fixture', str(fixture)] if backend == 'rust' else [
            'dotnet', str(CS), 'serve', str(work / 'server.json')]
        if configured:
            command = [str(binary or RS), '--config', str(fixture)] if backend == 'rust' else [
                'dotnet', str(CS), 'serve-configured', str(fixture)]
        self.log = (work / f'{backend}.stderr.log').open('w')
        self.stdout_path = work / f'{backend}.stdout.log'
        self.process = subprocess.Popen(command, cwd=ROOT, env=environment(), stdin=stdin or subprocess.DEVNULL,
            stdout=subprocess.PIPE, stderr=self.log, text=True)
        self.lines = []
        self.received = queue.Queue()
        def drain():
            for line in self.process.stdout:
                self.lines.append(line.rstrip('\n'))
                self.received.put(line.strip())
        self.reader = threading.Thread(target=drain, daemon=True)
        self.reader.start()
        self.ports = {}
        deadline = time.monotonic() + 15
        while 'port' not in self.ports:
            if self.process.poll() is not None:
                raise RuntimeError(f'{backend} exited before readiness: {self.process.returncode}; ' + (work / f'{backend}.stderr.log').read_text()[-1500:])
            if time.monotonic() >= deadline:
                raise TimeoutError(f'{backend}: readiness deadline')
            try:
                line = self.received.get(timeout=.05)
            except queue.Empty:
                continue
            key, sep, value = line.partition('=')
            if sep and key in ('port', 'ws_port', 'udp_port', 'discovery_port'):
                self.ports[key] = int(value)
        # All port announcements follow TCP readiness. The fixture tells us
        # which ones are mandatory, so a missing enabled listener is a failure.
        config = json.loads(fixture.read_text()) if configured else json.loads(fixture.read_text())['server']
        needed = set()
        if config.get('webSocket', {}).get('enabled'): needed.add('ws_port')
        if config.get('transport', {}).get('protocol') == 'udp': needed.add('udp_port')
        while not needed <= self.ports.keys():
            if time.monotonic() >= deadline: raise TimeoutError('enabled transport missing from announcement')
            line = self.received.get(timeout=max(.001, deadline-time.monotonic()))
            key, sep, value = line.partition('=')
            if sep and key in needed: self.ports[key] = int(value)

    def uri(self, transport='tcp'):
        key = {'tcp':'port','ws':'ws_port','udp':'udp_port'}[transport]
        suffix = '/game' if transport == 'ws' else ''
        return f'{transport}://127.0.0.1:{self.ports[key]}{suffix}'

    def stop(self, number=signal.SIGTERM):
        if self.process.poll() is None:
            self.process.send_signal(number)
            try: self.process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                self.process.kill(); self.process.wait(timeout=5)
                raise AssertionError('orderly drain exceeded deadline')
        self.reader.join(timeout=1)
        self.stdout_path.write_text('\n'.join(self.lines)+'\n')
        self.process.stdout.close()
        self.log.close()
        return self.process.returncode


@contextmanager
def endpoint(backend, fixture, work, **kwargs):
    server = Endpoint.__new__(Endpoint)
    try:
        Endpoint.__init__(server, backend, fixture, work, **kwargs)
        yield server
    finally:
        if hasattr(server, "process"): server.stop()
