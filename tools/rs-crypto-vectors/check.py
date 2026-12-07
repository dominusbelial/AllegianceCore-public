#!/usr/bin/env python3
"""RS-H33b ECDSA P-256 vector differential (RS-H33B_BRIEF item 3).

Runs the Wycheproof ECDSA secp256r1 SHA-256 IEEE P1363 verification vectors
(pinned URL and checksum; fetched at run time into `.scratch/rs-h33b-vectors/`
— no key material of any kind is committed) through three verifiers:

1. the Wycheproof expected result per row,
2. the unchanged C# production path (`ECDsa.ImportFromPem` +
   `ECDsa.VerifyData` with SHA-256 and the IEEE P1363 fixed-field format —
   the calls `JoinTokens.Verify` makes), and
3. the new crate-based Rust verifier (`crypto::load_public_key` +
   `crypto::ecdsa_verify`, the `token::verify` acceptance rules).

The vector set covers valid signatures, signature malleability (high `s`),
invalid signatures (r=0, s=0, r/s out of range), integer overflow, point
duplication / point-at-infinity during verification, special-case hashes and
wrong-size signatures. Any disagreement between the three is reported and
fails the run (a difference is a finding, not something to paper over).

Owns the shared .NET test lock for its C# run; never wrap this script in
flock.

    python3 tools/rs-crypto-vectors/check.py
"""
import fcntl
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import urllib.request

ROOT = Path(__file__).resolve().parents[2]
WORKSPACE = ROOT / '.scratch/rs-h33b-vectors'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
TOOL = ROOT / 'tools/rs-crypto-vectors/rs-crypto-vectors.csproj'
ORACLE = TOOL.parent / 'bin/Debug/net10.0/rs-crypto-vectors.dll'
RUST = CRATE / 'target/debug/examples/crypto_vectors'
URL = ('https://raw.githubusercontent.com/C2SP/wycheproof/878e5366008753df2064d40c49f8e2f50f9c6af7/'
       'testvectors_v1/ecdsa_secp256r1_sha256_p1363_test.json')
# google/wycheproof (moved to C2SP/wycheproof), pinned to commit 878e5366 (2026-05-12, the file's last change);
# content also pinned by SHA256 below.
SHA256 = 'c60de693930e386c3a5472d08081623ef8504decc54b38ac01ec6b2a2575c986'
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']


def run(*args, timeout=600):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout


def fetch_vectors():
    WORKSPACE.mkdir(parents=True, exist_ok=True)
    cache = WORKSPACE / 'wycheproof-ecdsa-secp256r1-sha256-p1363.json'
    if cache.exists() and hashlib.sha256(cache.read_bytes()).hexdigest() == SHA256:
        return cache
    print(f'Fetching the pinned Wycheproof vectors ({URL})...', flush=True)
    with urllib.request.urlopen(URL, timeout=60) as response:
        data = response.read()
    digest = hashlib.sha256(data).hexdigest()
    if digest != SHA256:
        raise RuntimeError(f'pinned vector checksum mismatch: {digest}')
    cache.write_bytes(data)
    return cache


def flat_vectors(source):
    """Expand the Wycheproof groups into one flat row per test."""
    document = json.loads(source.read_text())
    rows = []
    for group in document['testGroups']:
        pem = group['publicKeyPem']
        curve = group['publicKey']['curve']
        if curve != 'secp256r1' or group['sha'] != 'SHA-256':
            raise RuntimeError(f'unexpected group {curve}/{group["sha"]}')
        for test in group['tests']:
            rows.append({
                'tcId': test['tcId'],
                'comment': test.get('comment', ''),
                'flags': test.get('flags', []),
                'pem': pem,
                'msgHex': test['msg'],
                'sigHex': test['sig'],
                'expected': test['result'],
            })
    flat = {
        'schema': 'rs-h33b-vectors/1',
        'source': {'url': URL, 'sha256': SHA256},
        'rows': rows,
    }
    path = WORKSPACE / 'vectors.json'
    path.write_text(json.dumps(flat, indent=1) + '\n')
    return path, rows


def main():
    source = fetch_vectors()
    vectors, rows = flat_vectors(source)
    print(f'{len(rows)} vector rows from the pinned Wycheproof file', flush=True)
    run('dotnet', 'build', TOOL, *BUILD, '-v:q', '-nologo')
    env = os.environ.copy()
    env['TMPDIR'] = '/tmp'
    subprocess.run(['cargo', 'build', '--locked', '--example', 'crypto_vectors'],
                   cwd=CRATE, env=env, check=True, capture_output=True)
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        print('Waiting for shared .NET test lock', flush=True)
        fcntl.flock(lock, fcntl.LOCK_EX)
        csharp = json.loads(run('dotnet', ORACLE, vectors))
    rust = json.loads(run(RUST, vectors))
    if len(csharp) != len(rust) or len(csharp) != len(rows):
        raise RuntimeError('row count mismatch between the runners and the vectors')
    by_tc = {row['tcId']: row for row in rows}
    disagreements = []
    key_errors = []
    for csharp_row, rust_row in zip(csharp, rust):
        tc_id = csharp_row['tcId']
        if csharp_row != rust_row:
            disagreements.append((tc_id, csharp_row, rust_row))
        if rust_row['outcome'] == 'key-error':
            key_errors.append((tc_id, rust_row))
            continue
        expected = by_tc[tc_id]['expected']
        verdict = 'accepted' if expected == 'valid' else 'rejected'
        if rust_row['outcome'] != verdict or csharp_row['outcome'] != verdict:
            disagreements.append((tc_id, csharp_row, rust_row))
    flags = {}
    for row in rows:
        for flag in row['flags']:
            flags[flag] = flags.get(flag, 0) + 1
    print(f'vector flags: {json.dumps(flags, sort_keys=True)}', flush=True)
    if key_errors:
        print(f'key-load refusals (unexpected for this vector set): {key_errors}', flush=True)
        disagreements.extend(key_errors)
    if disagreements:
        for tc_id, csharp_row, rust_row in disagreements[:20]:
            row = by_tc[tc_id]
            print(f'DISAGREEMENT tcId={tc_id} ({row["comment"]}; expected {row["expected"]}): '
                  f'C# {csharp_row} vs Rust {rust_row}', flush=True)
        raise RuntimeError(f'{len(disagreements)} vector disagreement(s)')
    accepted = sum(1 for row in csharp if row['outcome'] == 'accepted')
    print(f'RS-H33b vectors clean: {len(rows)} rows — {accepted} accepted, '
          f'{len(rows) - accepted} rejected; C# == Rust == Wycheproof on every row', flush=True)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())