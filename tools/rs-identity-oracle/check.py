#!/usr/bin/env python3
"""Independent C# regeneration and strict Rust byte equality for RS-H33.

Owns the shared .NET test lock; never wrap this script in flock. Each scripted
action list is replayed through the unchanged production C# components
(`JoinTokens.Verify`, `Server.BindIdentity` / `ValidateIdentityConfiguration` /
`IdentityWelcome` on an uninitialized instance, the internal `LobbyHeartbeat`
enrollment half on a mock clock and a scripted HTTP handler,
`RegisteredCallsignCache`) and through the Rust `service::identity` module.
Canonical dumps must match byte for byte, then match the saved goldens.

No key material is ever committed: the disposable trust roots (P-256 keys,
issued tokens, scripts and goldens) are generated at run time into
`.scratch/rs-h33-workspace/` (gitignored) and reused by strict runs;
`--write` regenerates the whole workspace. Negative controls compile real
source mutants in a disposable scratch copy of the crate; the tree is never
mutated.

    python3 tools/rs-identity-oracle/check.py --write   # first run / refresh
    python3 tools/rs-identity-oracle/check.py           # strict
"""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

ROOT = Path(__file__).resolve().parents[2]
WORKSPACE = ROOT / '.scratch/rs-h33-workspace'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-identity-oracle/bin/Debug/net10.0/rs-identity-oracle.dll'
RUST = CRATE / 'target/debug/examples/identity'
CARGO = os.environ.get('CARGO', 'cargo')
# Only files RS-H33 owns are pinned in the manifest — never a shared file
# (Cargo.toml, lib.rs, service.rs, ledgers, glossary).
SOURCES = [
    'src/Allegiance.Server.Rust/src/service/identity.rs',
    'src/Allegiance.Server.Rust/src/service/identity/crypto.rs',
    'src/Allegiance.Server.Rust/src/service/identity/token.rs',
    'src/Allegiance.Server.Rust/src/service/identity/bind.rs',
    'src/Allegiance.Server.Rust/src/service/identity/enroll.rs',
    'src/Allegiance.Server.Rust/src/service/identity/callsign.rs',
    'src/Allegiance.Server.Rust/src/service/identity/http.rs',
    'src/Allegiance.Server.Rust/examples/identity.rs',
    'tools/rs-identity-oracle/Program.cs',
    'tools/rs-identity-oracle/TokenOracle.cs',
    'tools/rs-identity-oracle/BindOracle.cs',
    'tools/rs-identity-oracle/EnrollOracle.cs',
    'tools/rs-identity-oracle/ClientProbe.cs',
    'tools/rs-identity-oracle/Bench.cs',
    'tools/rs-identity-oracle/check.py',
]
MUTABLE_FILES = ('enrollment.json', 'rotate.pem')


def reset_mutable():
    """Both drivers share the workspace directory; each side must start from
    the same clean file state (the C# run writes credential files too)."""
    for name in MUTABLE_FILES:
        path = WORKSPACE / name
        if path.exists():
            path.unlink()


def mode_of(script_name):
    head = script_name.split('.script.')[0]
    if head.startswith('bind'):
        return 'bind'
    if head.startswith('enroll'):
        return 'enroll'
    if head.startswith('callsign'):
        return 'callsign'
    return 'verify'


def run(*args, env=None, timeout=600):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env,
                            timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout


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
    diffs = all_differences(a, b)
    if not diffs:
        return None
    return min(diffs, key=lambda path: (path.count('['), len(path)))


def first_row(dump, path):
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
        return {'step': rows[step].get('step'), 'op': rows[step].get('op')}
    return None


def build_rust(cwd, offline=False):
    env = os.environ.copy()
    env['TMPDIR'] = '/tmp'
    args = [CARGO, 'build', '--locked', '--example', 'identity']
    args.append('--offline' if offline else '--locked')
    if offline:
        args = [CARGO, 'build', '--example', 'identity']
    subprocess.run(args, cwd=cwd, env=env, check=True, capture_output=True)


def mutant_crate(temp, source_rel, replacements):
    """Copy the crate without workspace/dev members and mutate real source."""
    target = Path(temp)
    shutil.copytree(CRATE / 'src', target / 'src')
    shutil.copytree(CRATE / 'examples', target / 'examples')
    lines = (CRATE / 'Cargo.toml').read_text().splitlines()
    kept, skip, in_dev = [], 0, False
    for line in lines:
        if line.strip() == '[[test]]':
            skip = 2
            continue
        if skip:
            skip -= 1
            continue
        if line.strip() == '[dev-dependencies]':
            in_dev = True
            continue
        if in_dev and line.startswith('['):
            in_dev = False
        if in_dev:
            continue
        kept.append(line.replace('members = [".", "../../tools/rs-journal"]', 'members = ["."]'))
    (target / 'Cargo.toml').write_text('\n'.join(kept) + '\n')
    source = target / 'src' / source_rel
    text = source.read_text()
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f'mutant anchor missing: {old[:60]}')
        text = text.replace(old, new, 1)
    source.write_text(text)
    build_rust(target, offline=True)
    return target / 'target/debug/examples/identity'


# ---------------------------------------------------------------------------
# Workspace generation: disposable keys, issued tokens, the scripts.
# ---------------------------------------------------------------------------

ISSUER = 'https://lobby.invalid'


def b64url_decode(text):
    import base64
    padded = text + '=' * (-len(text) % 4)
    return base64.urlsafe_b64decode(padded)


def b64url_encode(data):
    import base64
    return base64.urlsafe_b64encode(data).rstrip(b'=').decode()


def issue(key, issuer, audience, account, callsign, now_ms, squads=None):
    args = ['dotnet', ORACLE, 'issue', str(key), issuer, audience, account, callsign, str(now_ms)]
    if squads is not None:
        args.append(json.dumps(squads))
    return run(*args).decode().strip()


def bind_scripts(now_ms, key_a):
    """The bind batteries whose tokens must be valid on the REAL clock (the
    production BindIdentity clock is not injectable). Regenerated per run under
    the shared lock so the differential never races token expiry."""
    account = '0123456789abcdef0123456789abcdef'
    scripts = {}
    bind_token = issue(key_a, ISSUER, 'server-1', account, 'Wingman', now_ms - 30_000,
                       squads=[{'id': 'squad-2', 'name': 'Iron Wall', 'canLead': False}])
    scripts['bind-verified'] = {
        'config': {'identity': {'issuer': ISSUER, 'publicKeyFile': 'key-a-public.pem',
                                'audience': 'server-1', 'allowAnonymous': True},
                   'enrollmentFile': ''},
        'steps': [
            {'op': 'bind', 'ticket': bind_token.encode().hex(), 'nowMs': now_ms, 'peer': 1},
            # The replay: the same jti cannot bind twice.
            {'op': 'bind', 'ticket': bind_token.encode().hex(), 'nowMs': now_ms, 'peer': 2},
            # A different peer, same token — still the replay cache.
            {'op': 'bind', 'ticket': bind_token.encode().hex(), 'nowMs': now_ms + 1000, 'peer': 3},
            {'op': 'snapshot'},
            {'op': 'welcome', 'name': 'Wingman'},
            {'op': 'welcome', 'name': None},
        ],
    }
    enrollment_token = issue(key_a, ISSUER, 'srv-enrolled', account, 'Wingman', now_ms - 30_000)
    scripts['bind-audience'] = {
        'config': {'identity': {'issuer': ISSUER, 'publicKeyFile': 'key-a-public.pem',
                                'audience': '', 'allowAnonymous': True},
                   'enrollmentFile': 'enrollment.json'},
        'steps': [
            {'op': 'writeFile', 'path': 'enrollment.json',
             'content': '{"serverId":"srv-enrolled","serverSecret":"synthetic-secret"}'},
            {'op': 'bind', 'ticket': enrollment_token.encode().hex(), 'nowMs': now_ms, 'peer': 1},
            # A null serverId binds "" — the audience stays unresolved.
            {'op': 'writeFile', 'path': 'enrollment.json', 'content': 'null'},
            {'op': 'bind', 'ticket': enrollment_token.encode().hex(), 'nowMs': now_ms, 'peer': 2},
            # Unparseable JSON is the swallowed IOException/JsonException class.
            {'op': 'writeFile', 'path': 'enrollment.json', 'content': '{not json'},
            {'op': 'bind', 'ticket': enrollment_token.encode().hex(), 'nowMs': now_ms, 'peer': 3},
            # No file at all.
            {'op': 'removeFile', 'path': 'enrollment.json'},
            {'op': 'bind', 'ticket': enrollment_token.encode().hex(), 'nowMs': now_ms, 'peer': 4},
        ],
    }
    reopen_token = issue(key_a, ISSUER, 'server-1', account, 'Wingman', now_ms - 30_000)
    scripts['bind-reopen'] = {
        'config': {'identity': {'issuer': ISSUER, 'publicKeyFile': 'rotate.pem',
                                'audience': 'server-1', 'allowAnonymous': True},
                   'enrollmentFile': ''},
        'steps': [
            # The pinned file starts as the wrong trust root.
            {'op': 'writeFile', 'path': 'rotate.pem',
             'content': (WORKSPACE / 'key-b-public.pem').read_text()},
            {'op': 'bind', 'ticket': reopen_token.encode().hex(), 'nowMs': now_ms, 'peer': 1},
            # The operator rotates the file; the next bind re-reads it.
            {'op': 'writeFile', 'path': 'rotate.pem',
             'content': (WORKSPACE / 'key-a-public.pem').read_text()},
            {'op': 'bind', 'ticket': reopen_token.encode().hex(), 'nowMs': now_ms, 'peer': 2},
            # The file goes missing mid-run.
            {'op': 'removeFile', 'path': 'rotate.pem'},
            {'op': 'bind', 'ticket': reopen_token.encode().hex(), 'nowMs': now_ms, 'peer': 3},
        ],
    }
    # The replay-cache prune is observed with a real sleep (61 s) because the
    # C# clock is the real one: after exp the entry is pruned on the next
    # verified bind and the stale token is then merely expired.
    short_token = issue(key_a, ISSUER, 'server-1', account, 'Wingman', now_ms - 30_000)
    later_token = issue(key_a, ISSUER, 'server-1', account, 'Later', now_ms + 60_000)
    scripts['bind-replay-expiry'] = {
        'config': {'identity': {'issuer': ISSUER, 'publicKeyFile': 'key-a-public.pem',
                                'audience': 'server-1', 'allowAnonymous': True},
                   'enrollmentFile': ''},
        'steps': [
            {'op': 'bind', 'ticket': short_token.encode().hex(), 'nowMs': now_ms, 'peer': 1},
            {'op': 'bind', 'ticket': short_token.encode().hex(), 'nowMs': now_ms, 'peer': 2},
            {'op': 'snapshot'},
            # Real time passes the token's exp on both clocks.
            {'op': 'sleepMs', 'ms': 61_000},
            # A verified bind prunes the expired entry.
            {'op': 'bind', 'ticket': later_token.encode().hex(),
             'nowMs': now_ms + 61_000, 'peer': 3},
            {'op': 'snapshot'},
            # The stale token is expired now, not a replay.
            {'op': 'bind', 'ticket': short_token.encode().hex(),
             'nowMs': now_ms + 61_000, 'peer': 4},
        ],
    }
    return scripts


FRESH_BIND_SCRIPTS = ('bind-verified', 'bind-audience', 'bind-reopen', 'bind-replay-expiry')


def make_workspace():
    """Generate every script from run-time disposable keys. Returns the list
    of script names."""
    if WORKSPACE.exists():
        shutil.rmtree(WORKSPACE)
    WORKSPACE.mkdir(parents=True)
    now_ms = int(time.time() * 1000)
    # Two disposable P-256 trust roots (private keys never leave .scratch).
    run('dotnet', ORACLE, 'keygen', WORKSPACE / 'key-a-private.pem', WORKSPACE / 'key-a-public.pem')
    run('dotnet', ORACLE, 'keygen', WORKSPACE / 'key-b-private.pem', WORKSPACE / 'key-b-public.pem')
    key_a = WORKSPACE / 'key-a-private.pem'
    key_b = WORKSPACE / 'key-b-private.pem'
    pub_a = (WORKSPACE / 'key-a-public.pem').read_text()
    pub_b = (WORKSPACE / 'key-b-public.pem').read_text()

    account = '0123456789abcdef0123456789abcdef'
    scripts = {}

    # --- token verification battery ---------------------------------------
    valid = issue(key_a, ISSUER, 'server-1', account, 'Wingman', now_ms - 30_000,
                  squads=[{'id': 'squad-1', 'name': 'Wolf Pack', 'canLead': True}])
    wrong_audience = issue(key_a, ISSUER, 'server-OTHER', account, 'Wingman', now_ms - 30_000)
    expired = issue(key_a, ISSUER, 'server-1', account, 'Wingman', now_ms - 200_000)
    not_yet_valid = issue(key_a, ISSUER, 'server-1', account, 'Wingman', now_ms + 200_000)
    # A tampered payload: the signature no longer covers the callsign.
    head, payload, signature = valid.split('.')
    tampered_payload = json.loads(b64url_decode(payload))
    tampered_payload['callsign'] = 'Impersonator'
    tampered = head + '.' + b64url_encode(json.dumps(tampered_payload, separators=(',', ':')).encode()) + '.' + signature
    # A flipped signature bit.
    sig_bytes = bytearray(b64url_decode(signature))
    sig_bytes[10] ^= 0x01
    bad_signature = head + '.' + payload + '.' + b64url_encode(bytes(sig_bytes))
    steps = [
        {'op': 'verify', 'token': valid, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': valid, 'issuer': ISSUER, 'audience': 'server-OTHER',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': wrong_audience, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': expired, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': not_yet_valid, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': tampered, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': bad_signature, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        # The expiry boundary itself: verified exactly at exp — C# refuses
        # (exp > now), the negative control flips this.
        {'op': 'verify', 'token': issue(key_a, ISSUER, 'server-1', account, 'Boundary',
                                        now_ms - 60_000), 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        # A token signed by the other trust root.
        {'op': 'verify', 'token': issue(key_b, ISSUER, 'server-1', account, 'Wingman', now_ms - 30_000),
         'issuer': ISSUER, 'audience': 'server-1', 'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        # Key-load refusals: missing file, headerless garbage, garbage body
        # and a valid SPKI whose point the curve refuses.
        {'op': 'verify', 'token': valid, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'missing-key.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': valid, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'garbage-key.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': valid, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'garbage2-key.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': valid, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'badpoint-key.pem', 'nowMs': now_ms},
        # Structural refusals.
        {'op': 'verify', 'token': 'not.a.token', 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': '.'.join(valid.split('.')[:2]) + '.', 'issuer': ISSUER,
         'audience': 'server-1', 'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
        {'op': 'verify', 'token': 'x' * 5729, 'issuer': ISSUER, 'audience': 'server-1',
         'publicKeyFile': 'key-a-public.pem', 'nowMs': now_ms},
    ]
    (WORKSPACE / 'garbage-key.pem').write_text('not a pem at all\n')
    (WORKSPACE / 'garbage2-key.pem').write_text(
        '-----BEGIN PUBLIC KEY-----\n!!!!not base64!!!!\n-----END PUBLIC KEY-----\n')
    # A valid SPKI envelope whose point bytes the curve refuses.
    import base64 as _b64
    body = ''.join(pub_a.strip().splitlines()[1:-1])
    raw = bytearray(_b64.urlsafe_b64decode(body + '=' * (-len(body) % 4)))
    raw[-1] ^= 1
    bad = _b64.b64encode(bytes(raw)).decode()
    wrapped = '\n'.join(bad[i:i + 64] for i in range(0, len(bad), 64))
    (WORKSPACE / 'badpoint-key.pem').write_text(
        f'-----BEGIN PUBLIC KEY-----\n{wrapped}\n-----END PUBLIC KEY-----\n')
    scripts['token-valid'] = {'steps': steps}

    # --- time-sensitive bind batteries (see bind_scripts below) -------------
    scripts.update(bind_scripts(now_ms, key_a))

    # --- configuration validation ------------------------------------------
    scripts['bind-validate'] = {
        'config': {'identity': {'issuer': ISSUER, 'publicKeyFile': 'key-a-public.pem',
                                'audience': 'server-1', 'allowAnonymous': True},
                   'enrollmentFile': ''},
        'steps': [
            {'op': 'validate'},
        ],
    }
    scripts['bind-validate-missing-key'] = {
        'config': {'identity': {'issuer': ISSUER, 'publicKeyFile': 'no-such-key.pem',
                                'audience': 'server-1', 'allowAnonymous': True},
                   'enrollmentFile': ''},
        'steps': [
            {'op': 'validate'},
        ],
    }
    scripts['bind-validate-blank'] = {
        'config': {'identity': {'issuer': '  ', 'publicKeyFile': 'key-a-public.pem',
                                'audience': '', 'allowAnonymous': True},
                   'enrollmentFile': ''},
        'steps': [
            {'op': 'validate'},
        ],
    }
    scripts['bind-validate-enrollment-only'] = {
        'config': {'identity': None, 'enrollmentFile': 'enrollment.json'},
        'steps': [
            {'op': 'validate'},
        ],
    }

    # --- enrollment (device grant) battery ---------------------------------
    grant = {'deviceCode': 'device-code-1', 'userCode': 'ABCD-EFGH',
             'verificationUri': 'http://127.0.0.1/identity.html', 'expiresIn': 300, 'interval': 5}
    scripts['enroll-flow'] = {
        'config': {'displayName': 'RS-H33 Probe', 'enrollmentFile': 'enrollment.json'},
        'startMs': now_ms,
        'actions': [
            {'op': 'respond', 'status': 200, 'body': json.dumps(grant)},
            {'op': 'tick', 'advanceMs': 0},
            # The poll deadline is +5 s; a tick inside it is skipped.
            {'op': 'respond', 'status': 200, 'body': '{"deviceCode":"device-code-1"}'},
            {'op': 'tick', 'advanceMs': 1000},
            {'op': 'tick', 'advanceMs': 5000},
            # Still pending.
            {'op': 'respond', 'status': 200, 'body': '{"status":"pending"}'},
            {'op': 'tick', 'advanceMs': 5000},
            # Approved: the credential file is written 0600.
            {'op': 'respond', 'status': 200,
             'body': json.dumps({'status': 'approved', 'serverId': 'srv-1',
                                 'serverSecret': 'synthetic-server-secret'})},
            {'op': 'tick', 'advanceMs': 5000},
            {'op': 'readFile'},
            {'op': 'reconstruct'},
        ],
    }
    scripts['enroll-expired'] = {
        'config': {'displayName': 'RS-H33 Probe', 'enrollmentFile': 'enrollment.json'},
        'startMs': now_ms,
        'actions': [
            {'op': 'respond', 'status': 200, 'body': json.dumps(grant)},
            {'op': 'tick', 'advanceMs': 0},
            {'op': 'respond', 'status': 200, 'body': '{"status":"expired"}'},
            {'op': 'tick', 'advanceMs': 5000},
            # The retry is armed for five minutes.
            {'op': 'respond', 'status': 200, 'body': json.dumps(grant)},
            {'op': 'tick', 'advanceMs': 4 * 60_000},
            {'op': 'tick', 'advanceMs': 60_000},
        ],
    }
    scripts['enroll-retry'] = {
        'config': {'displayName': 'RS-H33 Probe', 'enrollmentFile': 'enrollment.json'},
        'startMs': now_ms,
        'actions': [
            # A network failure arms the 5-minute retry.
            {'op': 'respond', 'throw': 'network', 'detail': 'socket refused'},
            {'op': 'tick', 'advanceMs': 0},
            {'op': 'tick', 'advanceMs': 60_000},
            # The second failure doubles it to 10.
            {'op': 'respond', 'throw': 'timeout', 'detail': 'deadline'},
            {'op': 'tick', 'advanceMs': 4 * 60_000},
            {'op': 'tick', 'advanceMs': 6 * 60_000},
            # An HTTP 500 shares the same catch path.
            {'op': 'respond', 'status': 500},
            {'op': 'tick', 'advanceMs': 9 * 60_000},
            {'op': 'tick', 'advanceMs': 11 * 60_000},
            # A healthy lobby starts a fresh grant.
            {'op': 'respond', 'status': 200, 'body': json.dumps(grant)},
            {'op': 'tick', 'advanceMs': 20 * 60_000},
        ],
    }
    scripts['enroll-file'] = {
        'config': {'displayName': 'RS-H33 Probe', 'enrollmentFile': 'enrollment.json'},
        'startMs': now_ms,
        'actions': [
            {'op': 'readFile'},
            {'op': 'writeFile', 'content': 'null'},
            {'op': 'reconstruct'},
            {'op': 'writeFile', 'content': '{bad json'},
            {'op': 'reconstruct'},
            {'op': 'writeFile',
             'content': '{"serverId":"srv-9","serverSecret":"synthetic"}'},
            {'op': 'reconstruct'},
            # An approved grant must not clobber an existing credential file
            # (FileMode.CreateNew is the IOException the catch turns into the
            # retry).
            {'op': 'respond', 'status': 200, 'body': json.dumps(grant)},
            {'op': 'tick', 'advanceMs': 0},
            {'op': 'respond', 'status': 200,
             'body': json.dumps({'status': 'approved', 'serverId': 'srv-1',
                                 'serverSecret': 'synthetic-server-secret'})},
            {'op': 'tick', 'advanceMs': 5000},
        ],
    }

    # --- registered-callsign cache -----------------------------------------
    scripts['callsign-refresh'] = {
        'startMs': now_ms,
        'actions': [
            {'op': 'respond', 'status': 200,
             'body': json.dumps(['Ad\u00admin', 'Wing-man', '', 'admin'])},
            {'op': 'tick', 'advanceMs': 0},
            {'op': 'contains', 'name': 'ADMIN'},
            {'op': 'contains', 'name': 'ad\u00admin'},
            {'op': 'contains', 'name': 'Wing Man'},
            {'op': 'contains', 'name': ''},
            {'op': 'contains', 'name': 'Nobody'},
            # Inside the 60-second window: skipped, no request.
            {'op': 'respond', 'status': 200, 'body': '[]'},
            {'op': 'tick', 'advanceMs': 30_000},
            # A failing lobby keeps the snapshot (fail open).
            {'op': 'respond', 'status': 503},
            {'op': 'tick', 'advanceMs': 61_000},
            {'op': 'contains', 'name': 'ADMIN'},
            # A network failure keeps it too.
            {'op': 'respond', 'throw': 'network', 'detail': 'refused'},
            {'op': 'tick', 'advanceMs': 61_000},
            {'op': 'contains', 'name': 'ADMIN'},
            # Recovery replaces the snapshot.
            {'op': 'respond', 'status': 200, 'body': '["New Name"]'},
            {'op': 'tick', 'advanceMs': 61_000},
            {'op': 'contains', 'name': 'ADMIN'},
            {'op': 'contains', 'name': 'NEW NAME'},
        ],
    }
    scripts['callsign-null'] = {
        'startMs': now_ms,
        'actions': [
            {'op': 'respond', 'status': 200, 'body': 'null'},
            {'op': 'tick', 'advanceMs': 0},
            {'op': 'respond', 'status': 200, 'body': '[5]'},
            {'op': 'tick', 'advanceMs': 61_000},
            {'op': 'contains', 'name': 'Anyone'},
        ],
    }

    for name, script in scripts.items():
        (WORKSPACE / f'{name}.script.json').write_text(json.dumps(script, indent=2) + '\n')
    return sorted(scripts)


def check(write, no_build):
    if not no_build:
        run('dotnet', 'build', 'tools/rs-identity-oracle/rs-identity-oracle.csproj',
            '-p:NuGetAudit=false', '-v:q', '--disable-build-servers', '-nodeReuse:false',
            '-p:UseSharedCompilation=false')
        build_rust(CRATE)
    if write or not (WORKSPACE / 'token-valid.script.json').exists():
        print('Generating the disposable workspace (keys, tokens, scripts)...', flush=True)
        make_workspace()
    manifest = {
        'schema': 'rs-h33-identity/1',
        'oracleSha': '26a34ab1',
        'sources': {source: hashlib.sha256((ROOT / source).read_bytes()).hexdigest()
                    for source in SOURCES},
        'fixtures': {},
    }
    rows_total = 0
    scripts = sorted(WORKSPACE.glob('*.script.json'))
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        print('Waiting for shared .NET test lock', flush=True)
        fcntl.flock(lock, fcntl.LOCK_EX)
        key_a = WORKSPACE / 'key-a-private.pem'
        for script in scripts:
            mode = mode_of(script.name)
            stem = script.name.split('.script.')[0]
            fresh = stem in FRESH_BIND_SCRIPTS
            if fresh:
                # Regenerate the time-sensitive tokens right before the run so
                # the real-clock C# path and the scripted Rust clock agree.
                now_ms = int(time.time() * 1000)
                regenerated = bind_scripts(now_ms, key_a)[stem]
                script.write_text(json.dumps(regenerated, indent=2) + '\n')
            reset_mutable()
            expected = run('dotnet', ORACLE, mode, script)
            reset_mutable()
            actual = run(RUST, mode, script)
            if expected != actual:
                field = difference(json.loads(expected), json.loads(actual))
                row = first_row(actual, field)
                raise RuntimeError(f'{script.name}: {field} ({row}): C# and Rust bytes differ\n'
                                   f'C#: {expected.decode()[:1200]}\nRust: {actual.decode()[:1200]}')
            golden = script.with_name(script.name.replace('.script.', '.golden.'))
            if fresh:
                # The tokens are per-run by construction; the gate is the
                # C#-vs-Rust byte equality above. Record the dump as evidence.
                golden.write_bytes(expected)
            elif write:
                golden.write_bytes(expected)
            elif golden.read_bytes() != expected:
                raise RuntimeError(f'{golden.name}: regeneration drift')
            for item in (script, golden):
                manifest['fixtures'][item.name] = hashlib.sha256(item.read_bytes()).hexdigest()
            rows = len(json.loads(expected))
            rows_total += rows
            print(f'{script.stem}: {rows} rows byte-equal'
                  + (' (fresh tokens)' if fresh else ''), flush=True)
    # Compiled negative controls: an off-by-one expiry and a skipped audience
    # check, each a real source mutant in a scratch copy of the crate.
    controls = [
        ('expiry-off-by-one', 'token-valid', 'service/identity/token.rs',
         [('|| claims.exp <= seconds', '|| claims.exp < seconds')]),
        ('skipped-audience-check', 'bind-audience', 'service/identity/bind.rs',
         [('''        if audience.is_empty() {
            return (
                Verdict::Denied {
                    failure: failure.clone(),
                    reason: DenialReason::AudienceUnresolved,
                },
                failure,
                None,
            );
        }''', '        // mutant: audience check removed')]),
    ]
    observed = []
    scratch = ROOT / '.scratch'
    scratch.mkdir(exist_ok=True)
    created = []
    try:
        for index, (name, script_name, source_rel, replacements) in enumerate(controls):
            temp = scratch / f'rs-h33-controls-{os.getpid()}-{index}'
            shutil.rmtree(temp, ignore_errors=True)
            created.append(temp)
            binary = mutant_crate(temp, source_rel, replacements)
            script = WORKSPACE / f'{script_name}.script.json'
            actual = run(binary, mode_of(script.name), script)
            expected = (WORKSPACE / script.name.replace('.script.', '.golden.')).read_bytes()
            if actual == expected:
                raise RuntimeError(f'negative control {name} was NOT caught')
            field = difference(json.loads(expected), json.loads(actual))
            row = first_row(actual, field)
            observed.append((name, script_name, field, row))
            print(f'negative control {name}: caught at {script_name} {row} field {field}',
                  flush=True)
    finally:
        for temp in created:
            shutil.rmtree(temp, ignore_errors=True)
    if write:
        (WORKSPACE / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n')
    print(f'H33 independent identity/enrollment oracle clean ({rows_total} scripted rows)')
    return 0


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--write', action='store_true')
    parser.add_argument('--no-build', action='store_true')
    args = parser.parse_args()
    raise SystemExit(check(args.write, args.no_build))