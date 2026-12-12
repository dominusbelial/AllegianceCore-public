#!/usr/bin/env python3
"""Independent C# Kestrel regeneration and strict Rust byte equality for RS-H30.

Owns the shared .NET test lock; never wrap this script in flock. Every scripted
request is replayed over real loopback sockets on BOTH sides: the C# oracle hosts
the unchanged production WebSocketServerTransport, the Rust driver hosts
`net::ws_upgrade::Server`. Canonical dumps must match byte for byte, then match
the saved goldens. Negative controls compile real source mutants in a disposable
scratch copy of the crate; the tree is never mutated.
"""
import argparse
import fcntl
import hashlib
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'rs-oracle'))
from mutant_manifest import filter_cargo_manifest  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/ws-upgrade'
PEER_FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/ws-peer'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-ws-oracle/bin/Debug/net10.0/rs-ws-oracle.dll'
RUST = CRATE / 'target/debug/examples/ws_upgrade'
PEER_RUST = CRATE / 'target/debug/examples/ws_peer'
CARGO = os.environ.get('CARGO', 'cargo')
SOURCES = [
    'src/Allegiance.Server/Transport/WebSocketConfig.cs',
    'src/Allegiance.Server/Transport/WebSocketAdmission.cs',
    'src/Allegiance.Server/Transport/WebSocketServerTransport.cs',
    'src/Allegiance.Core/Transport/SourceAddressBudget.cs',
    'src/Allegiance.Core/Transport/ITransport.cs',
    'src/Allegiance.Core/Transport/ConnectionId.cs',
    'src/Allegiance.Core/Transport/WebSocketTransport.cs',
    'src/Allegiance.Server.Rust/src/net/ws_upgrade.rs',
    'src/Allegiance.Server.Rust/examples/ws_upgrade.rs',
    'tools/rs-ws-oracle/Program.cs',
    'tools/rs-ws-oracle/Client.cs',
    'tools/rs-ws-oracle/make_scripts.py',
    'tools/rs-ws-oracle/check.py',
]
# RS-H31 peer sources are pinned in their own manifest, so the frozen RS-H30
# receipt keeps its exact source set.
PEER_SOURCES = SOURCES + [
    'src/Allegiance.Server/Transport/WebSocketSendQueue.cs',
    'src/Allegiance.Core/Transport/WebSocketClientSendQueue.cs',
    'src/Allegiance.Core/Transport/ReliableTelemetry.cs',
    'src/Allegiance.Core/Transport/EgressAccounting.cs',
    'src/Allegiance.Core/Transport/EgressAccounting.Transports.cs',
    'src/Allegiance.Core/Wire/LogonRequest.cs',
    'src/Allegiance.Core/Wire/LogonAck.cs',
    'src/Allegiance.Server.Rust/src/net/ws_peer.rs',
    'src/Allegiance.Server.Rust/examples/ws_peer.rs',
    'tools/rs-ws-oracle/Peer.cs',
    'tools/rs-ws-oracle/make_scripts.py',
]


def run(*args, env=None, timeout=300):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout


def run_traced(*args, env=None, timeout=300):
    """run() that also returns the driver's stderr (WSD_TRACE counter snapshots).

    The trace is written to stderr only: it never changes a dump, and it names
    the exact counters the driver sampled when a comparison fails.
    """
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout, result.stderr.decode(errors='replace')


def trace_tail(trace, limit=8):
    lines = [line for line in trace.splitlines() if line.startswith('trace ')]
    return '\n'.join(lines[-limit:])


# Report the decision-bearing field first, then bookkeeping, so a negative
# control names the rule it broke rather than an alphabetical artifact.
FIELD_ORDER = ['status', 'outcome', 'statusLine', 'headers', 'bodyHex', 'peerId',
               'peerAddress', 'sourceKey', 'physicalKey', 'attempts', 'live', 'pending',
               'sources', 'datePresent']


def all_differences(a, b, path='', out=None):
    if out is None:
        out = []
    if isinstance(a, dict) and isinstance(b, dict):
        for key in sorted(set(a) | set(b)):
            if key not in a or key not in b:
                out.append(f'{path}.{key}')
            else:
                all_differences(a[key], b[key], f'{path}.{key}', out)
    elif isinstance(a, list) and isinstance(b, list):
        for index, (left, right) in enumerate(zip(a, b)):
            all_differences(left, right, f'{path}[{index}]', out)
        if len(a) != len(b):
            out.append(f'{path}.length')
    elif a != b:
        out.append(path)
    return out


def difference(a, b):
    """The most decision-bearing first differing field, then the earliest row."""
    diffs = all_differences(a, b)
    if not diffs:
        return None

    def rank(path):
        leaf = path.rsplit('.', 1)[-1]
        row = 0
        start = path.find('[')
        if start >= 0:
            row = int(path[start + 1:path.find(']', start)])
        order = FIELD_ORDER.index(leaf) if leaf in FIELD_ORDER else len(FIELD_ORDER)
        return (order, row)

    return min(diffs, key=rank)


def first_row(dump, path):
    """Locate the row (script step / connection / op) holding a diff path."""
    if not path:
        return None
    index = path.find('[')
    if index < 0:
        return None
    end = path.find(']', index)
    try:
        step = int(path[index + 1:end])
    except ValueError:
        return None
    rows = json.loads(dump)
    if 0 <= step < len(rows):
        return {'step': rows[step]['step'], 'connection': rows[step]['connection'], 'op': rows[step]['op']}
    return None


def build_rust(example, cwd, offline=False):
    env = os.environ.copy()
    env['CARGO_HOME'] = str(ROOT / '.scratch/cargo-home')
    env['TMPDIR'] = '/tmp'
    args = [CARGO, 'build', '--example', example]
    args.append('--offline' if offline else '--locked')
    subprocess.run(args, cwd=cwd, env=env, check=True, capture_output=True)


def mutant_crate(temp, name, replacements):
    """Copy the crate (no workspace/dev-only members) and apply real mutations."""
    target = Path(temp) / name if name else Path(temp)
    shutil.copytree(CRATE / 'src', target / 'src')
    shutil.copytree(CRATE / 'examples', target / 'examples')
    (target / 'Cargo.toml').write_text(filter_cargo_manifest(
        (CRATE / 'Cargo.toml').read_text(),
        drop_blocks=('[[test]]',),
        replacements=[('members = [".", "../../tools/rs-journal"]', 'members = ["."]')]))
    source = target / 'src/net/ws_upgrade.rs'
    text = source.read_text()
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f'mutant {name}: anchor missing: {old[:60]}')
        text = text.replace(old, new, 1)
    source.write_text(text)
    build_rust('ws_upgrade', target, offline=True)
    return target / 'target/debug/examples/ws_upgrade'


PEER_INFLIGHT_GHOST = '''        let (ghost_key, ghost_guaranteed, ghost_since) =
            (frame.key, frame.guaranteed, frame.since);
        self.inflight = Some(frame);
        if ghost_key != 0 {
            let ghost = Frame {
                data: self.rent(0),
                key: ghost_key,
                guaranteed: ghost_guaranteed,
                since: ghost_since,
            };
            let node = self.push_back(ghost);
            self.keys.insert(ghost_key, node);
        }
        true'''
PEER_FRAGMENT_LIMIT = '''            let limit = if self.fragments == 0 {
                self.settings.idle_timeout_ms
            } else {
                self.settings
                    .fragment_progress_timeout_ms
                    .min(self.settings.message_timeout_ms - (now - self.start_ms))
            };'''


def peer_mutant_crate(temp, replacements):
    """Copy the crate and mutate `net/ws_peer.rs`, then build the peer driver."""
    target = Path(temp)
    shutil.copytree(CRATE / 'src', target / 'src')
    shutil.copytree(CRATE / 'examples', target / 'examples')
    (target / 'Cargo.toml').write_text(filter_cargo_manifest(
        (CRATE / 'Cargo.toml').read_text(),
        drop_blocks=('[[test]]',),
        replacements=[('members = [".", "../../tools/rs-journal"]', 'members = ["."]')]))
    source = target / 'src/net/ws_peer.rs'
    text = source.read_text()
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f'peer mutant: anchor missing: {old[:60]}')
        text = text.replace(old, new, 1)
    source.write_text(text)
    build_rust('ws_peer', target, offline=True)
    return target / 'target/debug/examples/ws_peer'


def logon_pair(server_args):
    """Run one server mode and the unchanged C# client; return both receipts."""
    server = subprocess.Popen([str(arg) for arg in server_args], cwd=ROOT, stdin=subprocess.PIPE,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    try:
        assert server.stdout is not None
        port = server.stdout.readline().strip()
        client = subprocess.run(['dotnet', str(ORACLE), 'logon-client', port], cwd=ROOT,
                                capture_output=True, text=True, timeout=30)
        output = server.communicate('\n', timeout=30)[0]
        receipt = json.loads(output[output.index('{'):]) if '{' in output else {}
        return receipt, json.loads(client.stdout)
    finally:
        if server.poll() is None:
            server.kill()
            server.communicate()


def check_peer(write, no_build):
    """RS-H31 framing/send-queue differential, unchanged client and controls."""
    if not no_build:
        build_rust('ws_peer', CRATE)
    manifest = {
        'schema': 'rs-h31-ws-peer/1',
        'oracleSha': '85ec8623',
        'sources': {source: hashlib.sha256((ROOT / source).read_bytes()).hexdigest() for source in PEER_SOURCES},
        'fixtures': {},
    }
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        print('Waiting for shared .NET test lock (peer)', flush=True)
        fcntl.flock(lock, fcntl.LOCK_EX)
        rows_total = 0
        for script in sorted(PEER_FIXTURES.glob('*.script.json')):
            expected = run('dotnet', ORACLE, 'peer', script)
            actual = run(PEER_RUST, 'run', script)
            if expected != actual:
                field = difference(json.loads(expected), json.loads(actual))
                row = first_row(actual, field)
                raise RuntimeError(f'{script.name}: {field} ({row}): C# and Rust bytes differ\n'
                                   f'C#: {expected.decode()[:1200]}\nRust: {actual.decode()[:1200]}')
            golden = script.with_name(script.name.replace('.script.', '.golden.'))
            if write:
                golden.write_bytes(expected)
            elif golden.read_bytes() != expected:
                raise RuntimeError(f'{golden.name}: regeneration drift')
            for item in (script, golden):
                manifest['fixtures'][item.name] = hashlib.sha256(item.read_bytes()).hexdigest()
            rows = len(json.loads(expected))
            rows_total += rows
            print(f'{script.stem}: {rows} rows byte-equal', flush=True)
        # Item 4: the unchanged production C# client performs a real LOGONREQ
        # through the RS-H30 upgrade and the Rust ws_peer send queue, and the
        # reply bytes/decoded result equal the production C# server path.
        cs_receipt, cs_client = logon_pair(['dotnet', str(ORACLE), 'logon-server'])
        rs_receipt, rs_client = logon_pair([str(PEER_RUST), 'serve-logon'])
        canonical = lambda value: json.dumps(value, sort_keys=True)
        if canonical(cs_receipt) != canonical(rs_receipt):
            raise RuntimeError(f'logon server receipts differ\nC#: {canonical(cs_receipt)}\nRust: {canonical(rs_receipt)}')
        if canonical(cs_client) != canonical(rs_client):
            raise RuntimeError(f'unchanged client receipts differ\nC#: {canonical(cs_client)}\nRust: {canonical(rs_client)}')
        manifest['unchangedClient'] = {
            'client': 'Allegiance.Core.Transport.WebSocketTransport',
            'server': 'production C# WebSocketServerTransport vs Rust net::ws_peer',
            'requestBytes': cs_client['request']['len'],
            'replyBytes': cs_client['reply']['len'],
            'replyHex': cs_client['replyHex'],
            'decoded': cs_client['decoded'],
        }
        print(f"unchanged C# WebSocketTransport: LOGONREQ {cs_client['request']['len']} B -> "
              f"LOGONACK {cs_client['reply']['len']} B byte-equal ({rows_total} scripted rows)", flush=True)
        # Compiled negative controls: a wrong in-flight replacement and a wrong
        # fragment deadline, each a real source mutant in a scratch copy.
        controls = [
            ('inflight-replaceable', 'replace-inflight',
             [('        self.inflight = Some(frame);\n        true', PEER_INFLIGHT_GHOST)]),
            ('fragment-deadline-idle', 'fragment-deadline',
             [(PEER_FRAGMENT_LIMIT, '            let limit = self.settings.idle_timeout_ms;')]),
        ]
        observed = []
        scratch = ROOT / '.scratch'
        scratch.mkdir(exist_ok=True)
        created = []
        try:
            for index, (name, script_name, replacements) in enumerate(controls):
                temp = scratch / f'rs-h31-controls-{os.getpid()}-{index}'
                shutil.rmtree(temp, ignore_errors=True)
                created.append(temp)
                binary = peer_mutant_crate(temp, replacements)
                script = PEER_FIXTURES / f'{script_name}.script.json'
                actual = run(binary, 'run', script)
                golden = json.loads((PEER_FIXTURES / f'{script_name}.golden.json').read_text())
                field = difference(golden, json.loads(actual))
                if field is None:
                    raise RuntimeError(f'negative control {name}: mutant not caught')
                row = first_row(actual, field)
                observed.append({'control': name, 'script': script_name, 'step': row, 'field': field})
                print(f'negative control {name}: {script_name} {row} field {field}', flush=True)
        finally:
            for temp in created:
                shutil.rmtree(temp, ignore_errors=True)
        manifest['negativeControls'] = observed
        encoded = (json.dumps(manifest, indent=2, sort_keys=True) + '\n').encode()
        destination = PEER_FIXTURES / 'manifest.json'
        if write:
            destination.write_bytes(encoded)
        elif destination.read_bytes() != encoded:
            raise RuntimeError('peer manifest source/input/receipt drift')
    print('H31 independent WebSocket framing/queue oracle clean', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--write', action='store_true')
    args = parser.parse_args()
    if not args.no_build:
        run('dotnet', 'build', 'tools/rs-ws-oracle/rs-ws-oracle.csproj', '-p:NuGetAudit=false', '-v:q',
            '--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false')
        build_rust('ws_upgrade', CRATE)
    manifest = {
        'schema': 'rs-h30-ws-upgrade/1',
        'oracleSha': '85ec8623',
        'sources': {source: hashlib.sha256((ROOT / source).read_bytes()).hexdigest() for source in SOURCES},
        'fixtures': {},
    }
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        print('Waiting for shared .NET test lock', flush=True)
        fcntl.flock(lock, fcntl.LOCK_EX)
        for script in sorted(FIXTURES.glob('*.script.json')):
            expected, trace = run_traced('dotnet', ORACLE, script, env=dict(os.environ, WSD_TRACE='1'))
            actual = run(RUST, 'run', script)
            if expected != actual:
                field = difference(json.loads(expected), json.loads(actual))
                row = first_row(actual, field)
                raise RuntimeError(f'{script.name}: {field} ({row}): C# and Rust bytes differ\n'
                                   f'C#: {expected.decode()[:1200]}\nRust: {actual.decode()[:1200]}\n'
                                   f'trace (last steps):\n{trace_tail(trace)}')
            golden = script.with_name(script.name.replace('.script.', '.golden.'))
            if args.write:
                golden.write_bytes(expected)
            elif golden.read_bytes() != expected:
                raise RuntimeError(f'{golden.name}: regeneration drift')
            for item in (script, golden):
                manifest['fixtures'][item.name] = hashlib.sha256(item.read_bytes()).hexdigest()
            print(f'{script.stem}: {len(json.loads(expected))} rows byte-equal', flush=True)
        # Unchanged production C# client (WebSocketTransport, the browser path)
        # completes a real opening handshake against the Rust upgrade owner.
        server = subprocess.Popen([str(RUST), 'listen'], cwd=ROOT, stdin=subprocess.PIPE,
                                  stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            assert server.stdout is not None
            port = server.stdout.readline().strip()
            client = subprocess.run(['dotnet', str(ORACLE), 'client', port, 'http://localhost'],
                                    cwd=ROOT, capture_output=True, text=True, timeout=30)
            output = server.communicate('\n', timeout=30)[0]
            if 'connected=True' not in client.stdout:
                raise RuntimeError(f'unchanged client did not complete: {client.stdout}')
            request_line = next(line for line in output.splitlines() if line.startswith('request '))
            # Ephemeral inputs are not policy: the listener port (Host) and the
            # client's random RFC 6455 nonce are normalized before hashing.
            head = bytes.fromhex(request_line.split(' ', 1)[1])
            head = re.sub(rb'(?i)(Host: )[^\r\n]+', rb'\1<host>', head)
            head = re.sub(rb'(?i)(Sec-WebSocket-Key: )[^\r\n]+', rb'\1<key>', head)
            if b'Sec-WebSocket-Key: ' not in head or b'Origin: http://localhost' not in head:
                raise RuntimeError('unchanged client request head differs')
            manifest['unchangedClient'] = {
                'client': 'Allegiance.Core.Transport.WebSocketTransport',
                'origin': 'http://localhost',
                'requestSha256': hashlib.sha256(head).hexdigest(),
                'requestBytes': len(head),
                'connected': True,
                'protocol': 'websocket',
            }
            print(f'unchanged C# WebSocketTransport: handshake complete, {len(head)}-byte head', flush=True)
        finally:
            if server.poll() is None:
                server.kill()
                server.communicate()
        # Compiled negative controls: a real wrong Origin comparison and a real
        # missing lease release, in disposable scratch copies.
        controls = [
            ('origin-case-insensitive', 'refusal-cases',
             [('.any(|origin| Some(origin.as_str()) == head.first("Origin"))',
               '.any(|origin| head.first("Origin").is_some_and(|v| origin.eq_ignore_ascii_case(v)))')]),
            ('source-lease-not-released', 'accept-basic',
             [('        if let Some(lease) = connection.lease.take() {\n            self.sources.release(lease);\n        }',
               '        let _ = connection.lease.take();')]),
            # A real counter difference with identical wire bytes: an extra
            # upgrade-source attempt charge moves only `source.attempts`. This is
            # the field the RS-F08 sampling race produced; the fixed driver must
            # still report it as a strict failure.
            ('attempt-charged-twice', 'accept-basic',
             [('    outcome.charged = Some(source_budget_key(address));',
               '    outcome.charged = Some(source_budget_key(address));\n    sources.attempts += 1;')]),
        ]
        observed = []
        # The scratch crate must sit exactly one directory under `.scratch`: the
        # crate includes ../../..-relative generated config JSON.
        scratch = ROOT / '.scratch'
        scratch.mkdir(exist_ok=True)
        created = []
        try:
            for index, (name, script_name, replacements) in enumerate(controls):
                temp = scratch / f'rs-h30-controls-{os.getpid()}-{index}'
                shutil.rmtree(temp, ignore_errors=True)
                created.append(temp)
                binary = mutant_crate(temp, '', replacements)
                script = FIXTURES / f'{script_name}.script.json'
                actual = run(binary, 'run', script)
                golden = json.loads((FIXTURES / f'{script_name}.golden.json').read_text())
                field = difference(golden, json.loads(actual))
                if field is None:
                    raise RuntimeError(f'negative control {name}: mutant not caught')
                row = first_row(actual, field)
                observed.append({'control': name, 'request': script_name, 'step': row, 'field': field})
                print(f'negative control {name}: {script_name} {row} field {field}', flush=True)
        finally:
            for temp in created:
                shutil.rmtree(temp, ignore_errors=True)
        manifest['negativeControls'] = observed
        encoded = (json.dumps(manifest, indent=2, sort_keys=True) + '\n').encode()
        destination = FIXTURES / 'manifest.json'
        if args.write:
            destination.write_bytes(encoded)
        elif destination.read_bytes() != encoded:
            raise RuntimeError('manifest source/input/receipt drift')
    print('H30 independent WebSocket upgrade oracle clean', flush=True)
    check_peer(args.write, args.no_build)


if __name__ == '__main__':
    main()
