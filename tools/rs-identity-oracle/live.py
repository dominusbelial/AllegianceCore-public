#!/usr/bin/env python3
"""RS-H33 genuine-lobby proof.

Runs the unchanged `Allegiance.Lobby` on loopback with disposable trust roots
and synthetic identities generated at run time (no real deployment key,
hostname or credential; nothing committed — everything stays under
`.scratch/rs-h33-live/`):

1. a SQLite identity database is seeded with one synthetic account and its
   session (the operator/player credential the approvals use);
2. the Rust enrollment client completes a device grant against the lobby and
   writes its 0600 credential file; the production C# `LobbyHeartbeat`
   enrollment half does the same with a second grant;
3. the server registers with its enrollment credentials (the lobby verifies
   them), and the UNCHANGED client sign-in path (`LobbyIdentityClient`)
   obtains a lobby-issued join token (item 4);
4. the Rust and C# verifiers accept that token with identical claims; a
   tampered and a replayed token are refused identically.

    python3 tools/rs-identity-oracle/live.py
"""
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import threading
import time
import urllib.request

ROOT = Path(__file__).resolve().parents[2]
SCRATCH = ROOT / '.scratch/rs-h33-live'
ORACLE = ROOT / 'tools/rs-identity-oracle/bin/Debug/net10.0/rs-identity-oracle.dll'
RUST = ROOT / 'src/Allegiance.Server.Rust/target/debug/examples/identity'
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']


def free_port():
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
        probe.bind(('127.0.0.1', 0))
        return probe.getsockname()[1]


def get(url, timeout=5):
    with urllib.request.urlopen(url, timeout=timeout) as response:
        return response.status, response.read()


def post_json(url, payload, headers=None, timeout=10):
    request = urllib.request.Request(
        url, data=json.dumps(payload).encode(),
        headers={'Content-Type': 'application/json', **(headers or {})}, method='POST')
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            return response.status, response.read()
    except urllib.error.HTTPError as error:
        return error.code, error.read()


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


def wait_until(predicate, what, seconds=30):
    deadline = time.time() + seconds
    while time.time() < deadline:
        if predicate():
            return
        time.sleep(0.2)
    raise RuntimeError(f'timed out waiting for {what}')


def seed_database(path, account_id, callsign, session_secret):
    """One synthetic account + its session. IdentityStore.Hash is the SHA-256
    hex (uppercase) of the secret; Authenticate compares that exact form."""
    import sqlite3
    connection = sqlite3.connect(path)
    connection.execute('CREATE TABLE IF NOT EXISTS accounts '
                       '(id TEXT PRIMARY KEY, callsign TEXT NOT NULL, normalized TEXT NOT NULL UNIQUE)')
    connection.execute('CREATE TABLE IF NOT EXISTS sessions '
                       '(hash TEXT PRIMARY KEY, account_id TEXT NOT NULL, expires BIGINT NOT NULL)')
    normalized = callsign.upper()
    hashed = hashlib.sha256(session_secret.encode()).hexdigest().upper()
    connection.execute('INSERT OR REPLACE INTO accounts(id,callsign,normalized) VALUES(?,?,?)',
                       (account_id, callsign, normalized))
    connection.execute('INSERT OR REPLACE INTO sessions(hash,account_id,expires) VALUES(?,?,?)',
                       (hashed, account_id, int(time.time()) + 43200))
    connection.commit()
    connection.close()


def approve_when_started(process, url, session, transcript, label):
    """Read the driver's `started` line and approve the device grant with the
    seeded session while the process polls."""
    phase = None
    for line in process.stdout:
        # The C# driver's heartbeat logs to the console too; only the phase
        # lines are JSON.
        if line.startswith('{'):
            phase = json.loads(line)
            break
    if phase is None:
        raise RuntimeError(f'{label}: no start line')
    if phase['phase'] not in ('started', 'start'):
        raise RuntimeError(f'{label}: unexpected first phase {phase}')
    status, body = post_json(url + '/api/identity/device/approve',
                             {'userCode': phase['userCode']},
                             headers={'Authorization': f'Bearer {session}'})
    if status != 204:
        raise RuntimeError(f'{label}: approval refused ({status}): {body.decode(errors="replace")[:200]}')
    transcript.append(f'{label}: device grant approved for user code {phase["userCode"]}')
    return phase


def run_driver(command, url, session, transcript, label, timeout=90):
    process = subprocess.Popen(command, cwd=ROOT, stdout=subprocess.PIPE,
                               stderr=subprocess.PIPE, text=True)
    try:
        approve_when_started(process, url, session, transcript, label)
        stdout, stderr = process.communicate(timeout=timeout)
        if process.returncode:
            raise RuntimeError(f'{label} failed: {stderr[:400]}')
        phases = [json.loads(line) for line in stdout.splitlines() if line.startswith('{')]
        enrolled = [phase for phase in phases if phase['phase'] == 'enrolled']
        if not enrolled:
            raise RuntimeError(f'{label}: never enrolled')
        transcript.append(f'{label}: enrolled as {enrolled[0]["serverId"]}')
        return enrolled[0]['serverId']
    finally:
        if process.poll() is None:
            process.kill()


def main():
    if SCRATCH.exists():
        shutil.rmtree(SCRATCH)
    SCRATCH.mkdir(parents=True)
    transcript = []
    port = free_port()
    url = f'http://127.0.0.1:{port}'

    # --- disposable synthetic identities (generated here, never committed) --
    account_id = 'a1b2c3d4e5f60718293a4b5c6d7e8f90'
    callsign = 'Live Pilot'
    session = 'rs-h33-synthetic-session'
    seed_database(SCRATCH / 'accounts.db', account_id, callsign, session)

    environment = os.environ.copy()
    environment.update({
        'ASPNETCORE_URLS': url,
        'Lobby__Identity__PublicUrl': url,
        'Lobby__Identity__ConnectionString': f'Data Source={SCRATCH / "accounts.db"}',
        'Lobby__Identity__SigningKeyFile': str(SCRATCH / 'signing-key.pem'),
        'Lobby__Identity__PublicKeyFile': str(SCRATCH / 'public-key.pem'),
        'Lobby__Identity__OperatorAccountIds__0': account_id,
        'TMPDIR': '/tmp',
    })
    subprocess.run(['dotnet', 'build', 'src/Allegiance.Lobby/Allegiance.Lobby.csproj', '-v:q', *BUILD],
                   cwd=ROOT, check=True, capture_output=True)
    lobby_log = open(SCRATCH / 'lobby.log', 'w')
    lobby = subprocess.Popen(['dotnet', 'run', '--project',
                              str(ROOT / 'src/Allegiance.Lobby/Allegiance.Lobby.csproj'),
                              '--no-build', '--urls', url],
                             cwd=SCRATCH, env=environment, stdout=lobby_log, stderr=subprocess.STDOUT)
    wait_health(url)
    transcript.append(f'lobby healthy on {url} (disposable trust root, synthetic identities)')
    try:
        # --- the Rust enrollment client completes a device grant -----------
        rust_server = run_driver(
            [str(RUST), 'live-enroll', url, 'RS-H33 Rust Probe',
             str(SCRATCH / 'rust-enrollment.json'), '90'],
            url, session, transcript, 'rust enrollment')
        rust_file = json.loads((SCRATCH / 'rust-enrollment.json').read_text())
        mode = (SCRATCH / 'rust-enrollment.json').stat().st_mode & 0o777
        transcript.append(f'rust credential file written mode 0{mode:03o} '
                          f'({", ".join(sorted(rust_file))})')
        if mode != 0o600:
            raise RuntimeError(f'rust credential file mode is 0{mode:03o}, not 0600')

        # --- the production C# enrollment half does the same ---------------
        csharp_server = run_driver(
            ['dotnet', ORACLE, 'live-enroll', url, 'RS-H33 C# Probe',
             str(SCRATCH / 'csharp-enrollment.json'), '90'],
            url, session, transcript, 'csharp enrollment')
        csharp_file = json.loads((SCRATCH / 'csharp-enrollment.json').read_text())
        if sorted(csharp_file) != sorted(rust_file):
            raise RuntimeError('C# and Rust credential files carry different members')
        transcript.append('C# and Rust enrollment files carry the same members '
                          '(serverId, serverSecret)')

        # --- register with the enrollment credentials (the lobby verifies) --
        status, body = post_json(url + '/api/servers/register', {
            'name': 'RS-H33 Probe', 'address': '127.0.0.1', 'port': 6073,
            'missionName': 'RS-H33 Probe', 'coreFile': 'PCore001.igc', 'version': '216',
            'identityServerId': rust_server, 'identityServerSecret': rust_file['serverSecret'],
        })
        if status != 200:
            raise RuntimeError(f'registration refused ({status}): {body.decode(errors="replace")[:200]}')
        transcript.append(f'server registered verified as {rust_server}')

        # --- the unchanged client obtains a lobby-issued join token --------
        client_process = subprocess.Popen(
            ['dotnet', ORACLE, 'client', url, rust_server, '90'],
            cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        approve_when_started(client_process, url, session, transcript, 'client device grant')
        stdout, stderr = client_process.communicate(timeout=120)
        if client_process.returncode:
            raise RuntimeError(f'client probe failed: {stderr[:400]}')
        client_phases = [json.loads(line) for line in stdout.splitlines() if line.startswith('{')]
        done = [phase for phase in client_phases if phase['phase'] == 'done']
        if not done:
            raise RuntimeError('client never finished')
        token = done[0]['token']
        transcript.append(f'unchanged LobbyIdentityClient obtained a join token for {done[0]["account"]["callsign"]}')

        # --- both verifiers accept it with identical claims ----------------
        issuer = url
        audience = rust_server
        now_ms = int(time.time() * 1000)
        verify_script = {'steps': [{
            'op': 'verify', 'token': token, 'issuer': issuer, 'audience': audience,
            'publicKeyFile': 'public-key.pem', 'nowMs': now_ms,
        }]}
        (SCRATCH / 'verify.script.json').write_text(json.dumps(verify_script, indent=2))
        csharp_verify = json.loads(subprocess.run(
            ['dotnet', ORACLE, 'verify', SCRATCH / 'verify.script.json'],
            cwd=ROOT, capture_output=True, text=True, check=True).stdout)
        rust_verify = json.loads(subprocess.run(
            [str(RUST), 'verify', SCRATCH / 'verify.script.json'],
            cwd=ROOT, capture_output=True, text=True, check=True).stdout)
        if csharp_verify != rust_verify or csharp_verify[0]['verdict'] != 'accepted':
            raise RuntimeError('C# and Rust verifier claims differ:\n'
                               f'C#: {json.dumps(csharp_verify)}\nRust: {json.dumps(rust_verify)}')
        claims = csharp_verify[0]['claims']
        transcript.append('C# and Rust verifiers accept the lobby token with identical claims: '
                          + json.dumps(claims, sort_keys=True))

        # --- a tampered token is refused identically -----------------------
        head, payload, signature = token.split('.')
        tampered = head + '.' + payload + '.' + (
            signature[:10] + ('A' if signature[10] != 'A' else 'B') + signature[11:])
        tamper_script = {'steps': [{
            'op': 'verify', 'token': tampered, 'issuer': issuer, 'audience': audience,
            'publicKeyFile': 'public-key.pem', 'nowMs': int(time.time() * 1000),
        }]}
        (SCRATCH / 'tamper.script.json').write_text(json.dumps(tamper_script, indent=2))
        csharp_tamper = json.loads(subprocess.run(
            ['dotnet', ORACLE, 'verify', SCRATCH / 'tamper.script.json'],
            cwd=ROOT, capture_output=True, text=True, check=True).stdout)
        rust_tamper = json.loads(subprocess.run(
            [str(RUST), 'verify', SCRATCH / 'tamper.script.json'],
            cwd=ROOT, capture_output=True, text=True, check=True).stdout)
        if csharp_tamper != rust_tamper or csharp_tamper[0]['verdict'] != 'rejected':
            raise RuntimeError('tampered token not refused identically')
        transcript.append('tampered token refused identically by both verifiers')

        # --- a replayed token is refused identically -----------------------
        bind_script = {
            'config': {'identity': {'issuer': issuer, 'publicKeyFile': 'public-key.pem',
                                    'audience': audience, 'allowAnonymous': True},
                       'enrollmentFile': ''},
            'steps': [
                {'op': 'bind', 'ticket': token.encode().hex(),
                 'nowMs': int(time.time() * 1000), 'peer': 1},
                {'op': 'bind', 'ticket': token.encode().hex(),
                 'nowMs': int(time.time() * 1000), 'peer': 2},
            ],
        }
        (SCRATCH / 'bind.script.json').write_text(json.dumps(bind_script, indent=2))
        csharp_bind = json.loads(subprocess.run(
            ['dotnet', ORACLE, 'bind', SCRATCH / 'bind.script.json'],
            cwd=ROOT, capture_output=True, text=True, check=True).stdout)
        rust_bind = json.loads(subprocess.run(
            [str(RUST), 'bind', SCRATCH / 'bind.script.json'],
            cwd=ROOT, capture_output=True, text=True, check=True).stdout)
        if csharp_bind != rust_bind:
            raise RuntimeError('bind dumps differ:\n'
                               f'C#: {json.dumps(csharp_bind)}\nRust: {json.dumps(rust_bind)}')
        if csharp_bind[0]['verdict'] != 'verified' or csharp_bind[1]['verdict'] != 'denied' \
                or csharp_bind[1]['reason'] != 'replay':
            raise RuntimeError(f'expected verified-then-replay, got '
                               f'{csharp_bind[0]["verdict"]} then {csharp_bind[1]}')
        transcript.append('replayed token: first bind verified, second refused as replay '
                          '(identical C#/Rust dumps)')

    finally:
        lobby_log.flush()
        lobby.terminate()
        try:
            lobby.wait(timeout=15)
        except subprocess.TimeoutExpired:
            lobby.kill()
        lobby_log.close()
    log_text = (SCRATCH / 'lobby.log').read_text(errors='replace')
    if 'Now listening on' not in log_text:
        raise RuntimeError('the lobby log carries no listening line')
    transcript.append('lobby log: listening line present')
    (SCRATCH / 'transcript.txt').write_text('\n'.join(transcript) + '\n')
    print('\n'.join(transcript))
    print(f'evidence: {SCRATCH}')
    return 0


if __name__ == '__main__':
    sys.exit(main())