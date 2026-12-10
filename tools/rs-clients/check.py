#!/usr/bin/env python3
"""Check endpoint parsing, bounded launch/cleanup, and generated-script parsing/help only."""
import fcntl
from pathlib import Path
import socket
import select
import subprocess
import sys
import tempfile
import time
from urllib.parse import urlsplit

import launch
from generate import SCRIPTS


def main():
    launch.ensure_built()
    with open('/tmp/allegiance-test-tiers.lock', 'w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        subprocess.run(['dotnet', str(launch.CSHARP), 'self-test'], check=True)
    # A consumer failure still closes the endpoint and releases the exact port.
    try:
        with launch.endpoint(timeout=5) as uri:
            port = urlsplit(uri).port
            raise RuntimeError('injected consumer failure')
    except RuntimeError as error:
        assert str(error) == 'injected consumer failure'
    with socket.socket() as probe:
        probe.settimeout(.5)
        assert probe.connect_ex(('127.0.0.1', port)) != 0, 'owned endpoint leaked its listener'
    # SIGTERM must unwind the CLI and close both its consumer and fixture endpoint.
    process = subprocess.Popen([sys.executable, str(launch.HERE / 'launch.py'), '--', sys.executable,
                                '-c', 'import time; print("CONSUMER_READY", flush=True); time.sleep(30)'],
                               cwd=launch.ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    try:
        assert select.select([process.stdout], [], [], 5)[0], 'CLI did not become ready'
        line = process.stdout.readline().decode().strip()
        assert line.startswith('ENDPOINT_READY '), line
        cli_port = urlsplit(line.split()[-1]).port
        assert process.stdout.readline().decode().strip() == 'CONSUMER_READY'
        process.terminate()
        assert process.wait(timeout=5) == 143
        with socket.socket() as probe:
            probe.settimeout(.5)
            assert probe.connect_ex(('127.0.0.1', cli_port)) != 0, 'SIGTERM leaked endpoint'
    finally:
        if process.poll() is None:
            process.kill(); process.wait(timeout=5)
        process.stdout.close(); process.stderr.close()
    original = launch.RUST
    with tempfile.TemporaryDirectory(dir=launch.ROOT / '.scratch', prefix='rs-h70-check-') as directory:
        child = Path(directory) / 'child.py'
        child.write_text('#!/usr/bin/env python3\nimport time\ntime.sleep(10)\n')
        child.chmod(0o755)
        launch.RUST = child
        before = time.monotonic()
        try:
            with launch.endpoint(timeout=.1):
                raise AssertionError('unannounced endpoint became ready')
        except TimeoutError:
            assert time.monotonic() - before < 2, 'startup deadline was not bounded'
        child.write_text('#!/usr/bin/env python3\nraise SystemExit(7)\n')
        try:
            with launch.endpoint(timeout=1):
                raise AssertionError('dead endpoint became ready')
        except RuntimeError:
            pass
        finally:
            launch.RUST = original
    for name in SCRIPTS:
        path = launch.HERE / 'v3v4' / name
        compile(path.read_text(), str(path), 'exec')
        subprocess.run(['python3', str(path), '--help'], check=True, capture_output=True, timeout=5)
    print(f'RS_H70_CHECK_PASS parser=20 launcher=4 generated_help={len(SCRIPTS)}; no V3/V4 consumers run')


if __name__ == '__main__':
    main()
