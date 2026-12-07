#!/usr/bin/env python3
"""RS-H32 genuine-lobby proof.

Runs the unchanged `Allegiance.Lobby` on loopback with disposable synthetic
identities (no real deployment key, hostname or address), registers first the
production C# `LobbyHeartbeat` and then the Rust directory client, and compares
the two public listings byte for byte after removing the identity/timestamp
fields the directory itself assigns. It also drives the lobby's expiry window,
watches the Rust client re-register, and runs one real UDP discovery probe from
the unchanged C# client discovery code (DiscoveryEngine.ProbeTargetAsync)
against the Rust responder.

    python3 tools/rs-directory-oracle/live.py

Everything it writes stays under `.scratch/rs-h32-live/` (never committed).
"""
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import time
import urllib.request

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h32-live'
ORACLE = ROOT / 'tools/rs-directory-oracle/bin/Debug/net10.0/rs-directory-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/directory'
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']
NORMALIZED = ('id', 'registeredUtc', 'lastSeenUtc')


def free_port():
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
        probe.bind(('127.0.0.1', 0))
        return probe.getsockname()[1]


def get(url, timeout=5):
    with urllib.request.urlopen(url, timeout=timeout) as response:
        return response.status, response.read()


def wait_health(url, seconds=60):
    deadline = time.time() + seconds
    while time.time() < deadline:
        try:
            status, _ = get(url + '/healthz', timeout=1)
            if status == 200:
                return
        except OSError:
            pass
        time.sleep(0.2)
    raise RuntimeError('lobby did not become healthy')


def listings(url):
    _, body = get(url + '/api/servers')
    return json.loads(body)


def wait_until(predicate, what, seconds=20):
    deadline = time.time() + seconds
    while time.time() < deadline:
        if predicate():
            return
        time.sleep(0.2)
    raise RuntimeError(f'timed out waiting for {what}')


def main():
    SCRATCH.mkdir(parents=True, exist_ok=True)
    port = free_port()
    url = f'http://127.0.0.1:{port}'
    environment = os.environ.copy()
    environment.update({
        'Lobby__MaxAgeSeconds': '6',
        'Lobby__SweepIntervalSeconds': '1',
        'ASPNETCORE_URLS': url,
        'TMPDIR': '/tmp',
    })
    transcript = []
    subprocess.run(['dotnet', 'build', 'src/Allegiance.Lobby/Allegiance.Lobby.csproj', '-v:q', *BUILD],
                   cwd=ROOT, check=True, capture_output=True)
    lobby_log = open(SCRATCH / 'lobby.log', 'w')
    lobby = subprocess.Popen(['dotnet', 'run', '--project',
                              str(ROOT / 'src/Allegiance.Lobby/Allegiance.Lobby.csproj'),
                              '--no-build', '--urls', url],
                             cwd=SCRATCH, env=environment, stdout=lobby_log, stderr=subprocess.STDOUT)
    wait_health(url)
    transcript.append(f'lobby healthy on {url} (MaxAgeSeconds=6, sweep 1 s)')
    try:
        # --- the Rust directory client registers -----------------------------
        rust = subprocess.run([str(RUST), 'live', url, 'RS-H32 Probe', '6073', '2500'],
                              cwd=ROOT, capture_output=True, text=True, timeout=60, check=True)
        rust_phases = [json.loads(line) for line in rust.stdout.splitlines() if line.startswith('{')]
        transcript.append('rust client: ' + ' '.join(f"{p['phase']}={p['outcome']}" for p in rust_phases))
        # The listing is gone again after the clean deregistration.
        wait_until(lambda: not any(entry['name'] == 'RS-H32 Probe' for entry in listings(url)),
                   'rust deregistration')
        transcript.append('rust listing removed by its shutdown DELETE')
    finally:
        pass
    # --- the production C# LobbyHeartbeat registers --------------------------
    csharp = subprocess.run(['dotnet', str(ORACLE), 'live', url, 'RS-H32 Probe', '6073', '3'],
                            cwd=ROOT, capture_output=True, text=True, timeout=60, check=True)
    transcript.append('csharp client: ' + csharp.stdout.strip())
    wait_until(lambda: not any(entry['name'] == 'RS-H32 Probe' for entry in listings(url)),
               'csharp deregistration')

    # Register both again and compare the published rows without the directory's
    # own identity/timestamp fields.
    def capture(command, wait_seconds):
        process = subprocess.Popen(command, cwd=ROOT, stdout=subprocess.PIPE, text=True)
        try:
            wait_until(lambda: any(entry['name'] == 'RS-H32 Probe' for entry in listings(url)),
                       'registration')
            time.sleep(wait_seconds)
            rows = [entry for entry in listings(url) if entry['name'] == 'RS-H32 Probe']
            return rows, process.communicate(timeout=30)[0]
        finally:
            if process.poll() is None:
                process.kill()

    csharp_rows, csharp_out = capture(['dotnet', str(ORACLE), 'live', url, 'RS-H32 Probe', '6073', '4'], 0.5)
    wait_until(lambda: not any(entry['name'] == 'RS-H32 Probe' for entry in listings(url)), 'csharp cleanup')
    rust_rows, rust_out = capture([str(RUST), 'live', url, 'RS-H32 Probe', '6073', '4000'], 0.5)
    wait_until(lambda: not any(entry['name'] == 'RS-H32 Probe' for entry in listings(url)), 'rust cleanup')

    def normalized(row):
        return {key: value for key, value in row.items() if key not in NORMALIZED}

    if len(csharp_rows) != 1 or len(rust_rows) != 1:
        raise RuntimeError(f'expected one listing each, got C#={len(csharp_rows)} Rust={len(rust_rows)}')
    csharp_listing, rust_listing = normalized(csharp_rows[0]), normalized(rust_rows[0])
    if json.dumps(csharp_listing, sort_keys=True) != json.dumps(rust_listing, sort_keys=True):
        raise RuntimeError('listings differ beyond the identity fields\n'
                           f'C#: {json.dumps(csharp_listing, sort_keys=True)}\n'
                           f'Rust: {json.dumps(rust_listing, sort_keys=True)}')
    transcript.append('C# and Rust listing JSON byte-equal after removing '
                      + ', '.join(NORMALIZED))
    transcript.append('listing: ' + json.dumps(csharp_listing, sort_keys=True))

    # --- expiry then re-register against the genuine lobby ------------------
    expiry = subprocess.run([str(RUST), 'live-expiry', url, 'RS-H32 Probe', '6073', '7500'],
                            cwd=ROOT, capture_output=True, text=True, timeout=90, check=True)
    phases = [json.loads(line) for line in expiry.stdout.splitlines() if line.startswith('{')]
    transcript.append('expiry: ' + ' '.join(f"{p['phase']}={p['outcome']}({p['id'][:6]})" for p in phases))
    by_phase = {phase['phase']: phase for phase in phases}
    if by_phase['register']['outcome'] != 'published':
        raise RuntimeError('expiry proof: the first registration did not publish')
    if by_phase['refresh']['outcome'] != 'rejected-409':
        raise RuntimeError(f"expiry proof: refresh was {by_phase['refresh']['outcome']}, not a 409")
    if by_phase['reregister']['outcome'] != 'published':
        raise RuntimeError('expiry proof: the fresh registration did not publish')
    if by_phase['reregister']['id'] == by_phase['register']['id']:
        raise RuntimeError('expiry proof: the re-registration reused the expired id')
    transcript.append('expired listing re-registered with a new id')

    # --- one real UDP discovery probe, unchanged C# client -> Rust responder -
    responder_port = free_port()
    server = subprocess.Popen([str(RUST), 'serve', str(responder_port), '6073', '12'],
                              cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    try:
        assert server.stdout is not None
        bound = server.stdout.readline().strip()
        if int(bound) != responder_port:
            raise RuntimeError(f'responder bound {bound}, not {responder_port}')
        probe = subprocess.run(['dotnet', str(ORACLE), 'probe', '127.0.0.1', str(responder_port)],
                               cwd=ROOT, capture_output=True, text=True, timeout=30)
        transcript.append('discovery probe: ' + probe.stdout.strip())
        if probe.returncode != 0:
            raise RuntimeError(f'unchanged client probe found nothing: {probe.stderr}')
        found = json.loads(probe.stdout)
        expected = {'name': 'RS-H32 Rust Discovery', 'map': 'PCore001.igc', 'port': 6073,
                    'players': 3, 'maxPlayers': 16, 'version': '216', 'udpPort': 6074,
                    'hostLink': 'Unknown'}
        for key, value in expected.items():
            if found[key] != value:
                raise RuntimeError(f'discovery reply field {key}: {found[key]!r} != {value!r}')
        transcript.append('unchanged DiscoveryEngine found every advertised field')
    finally:
        if server.poll() is None:
            server.kill()
        server.communicate()

    lobby_log.flush()
    lobby.terminate()
    try:
        lobby.wait(timeout=15)
    except subprocess.TimeoutExpired:
        lobby.kill()
    lobby_log.close()
    log_text = (SCRATCH / 'lobby.log').read_text(errors='replace')
    if 'server connected:' not in log_text or 'server disconnected:' not in log_text:
        raise RuntimeError('the lobby log carries no connect/disconnect lifecycle line')
    transcript.append('lobby log: lifecycle connect + disconnect lines present')
    (SCRATCH / 'transcript.txt').write_text('\n'.join(transcript) + '\n')
    print('\n'.join(transcript))
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
