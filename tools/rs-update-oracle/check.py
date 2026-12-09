#!/usr/bin/env python3
"""RS-H67 strict differential for signed-update staging.

The C# driver builds synthetic releases with the production
`UpdateManifestBuilder`/`UpdateSignature` and stages them with the unchanged
`UpdateClient` (a local `HttpListener` feed, like the repo's loopback tests).
The Rust driver stages the same feeds through `service::update_stage` on a
directory feed. Both print the same `field|value` blocks; they must be byte
equal, then equal to the committed golden `tools/rs-update-oracle/golden.dump`.

No key material is committed: the feed signing key is a per-run throwaway
(`UpdateSignature.GenerateKeyPair`) written into the gitignored workspace
`.scratch/rs-h67-workspace/`.

Negative controls compile two real source mutants of the crate in a disposable
scratch copy (the tree is never mutated) and must be caught, naming case+field:
  * `skipped-signature`  — the manifest signature check removed,
  * `accepted-hash-mismatch` — the per-file SHA-256 comparison bypassed.

    python3 tools/rs-update-oracle/check.py --write   # first run / refresh
    python3 tools/rs-update-oracle/check.py           # strict

No flock: this script builds and runs a standalone tool, not the .NET test
suite (`/tmp/allegiance-test-tiers.lock` guards test runs only).
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
WORKSPACE = ROOT / '.scratch/rs-h67-workspace'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
CSHARP = HERE / 'bin/Debug/net10.0/rs-update-oracle.dll'
RUST = CRATE / 'target/debug/examples/update_stage_oracle'
CARGO = os.environ.get('CARGO', 'cargo')

# Only files RS-H67 owns are pinned — never a shared file (Cargo.toml,
# Cargo.lock, lib.rs, service.rs, ledgers, glossary).
SOURCES = [
    'src/Allegiance.Server.Rust/src/service/update_stage.rs',
    'src/Allegiance.Server.Rust/src/service/update_stage/feed.rs',
    'src/Allegiance.Server.Rust/src/service/update_stage/state.rs',
    'src/Allegiance.Server.Rust/src/service/update_stage/staging.rs',
    'src/Allegiance.Server.Rust/src/service/update_stage/dirfeed.rs',
    'src/Allegiance.Server.Rust/src/service/update_stage/trigger.rs',
    'tests/Allegiance.Server.Rust.Tests/update_stage.rs',
    'tools/rs-update-oracle/main.rs',
    'tools/rs-update-oracle/Program.cs',
    'tools/rs-update-oracle/check.py',
]


def env():
    values = os.environ.copy()
    values.update(TMPDIR='/tmp', DOTNET_TieredCompilation='0', NuGetAudit='false')
    values['PATH'] = str(Path.home() / '.cargo/bin') + os.pathsep + values['PATH']
    return values


def run(*args, timeout=900):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env(), timeout=timeout)
    if result.returncode:
        sys.stderr.write((result.stdout + result.stderr).decode(errors='replace'))
        raise RuntimeError(f'command failed: {args[0]}')
    return result.stdout.decode('utf-8')


def clock():
    return subprocess.check_output(['date', '-u', '+%Y-%m-%dT%H:%M:%SZ'], text=True).strip()


def sha(bytes_):
    return hashlib.sha256(bytes_).hexdigest()


def build(offline=False):
    run('dotnet', 'build', HERE / 'rs-update-oracle.csproj', '-p:NuGetAudit=false', '-v:q',
        '--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false')
    args = [CARGO, 'build', '--example', 'update_stage_oracle']
    args.append('--offline' if offline else '--locked')
    result = subprocess.run(list(map(str, args)), cwd=CRATE, capture_output=True, env=env(), timeout=900)
    if result.returncode:
        sys.stderr.write((result.stdout + result.stderr).decode(errors='replace'))
        raise RuntimeError('cargo build --example update_stage_oracle failed')


def blocks(text):
    """Split the dump into (header, [(field, value)]) blocks."""
    result = []
    for line in text.splitlines():
        if line.startswith('== '):
            result.append((line, []))
        else:
            field, _, value = line.partition('|')
            result[-1][1].append((field, value))
    if not result:
        raise RuntimeError('empty dump')
    return result


def first_difference(expected, actual):
    """The smallest (case, run, field) that differs, or None."""
    left, right = blocks(expected), blocks(actual)
    for index, ((head, left_rows), (_, right_rows)) in enumerate(zip(left, right)):
        if head != right[index][0]:
            return {'case': head, 'field': 'case-header', 'expected': head, 'actual': right[index][0]}
        for (field, value), (other_field, other_value) in zip(left_rows, right_rows):
            if field != other_field:
                return {'case': head, 'field': field, 'expected': f'{field}|{value}',
                        'actual': f'{other_field}|{other_value}'}
            if value != other_value:
                return {'case': head, 'field': field, 'expected': value, 'actual': other_value}
        if len(left_rows) != len(right_rows):
            longer = left_rows if len(left_rows) > len(right_rows) else right_rows
            return {'case': head, 'field': 'line-count',
                    'expected': len(left_rows), 'actual': len(right_rows),
                    'row': longer[min(len(left_rows), len(right_rows))]}
    if len(left) != len(right):
        return {'case': 'block-count', 'field': 'blocks', 'expected': len(left), 'actual': len(right)}
    return None


# ---------------------------------------------------------------------------
# Compiled negative controls: real source mutants in a disposable copy.
# ---------------------------------------------------------------------------

def mutant_crate(temp, replacements):
    target = Path(temp)
    shutil.copytree(CRATE / 'src', target / 'src')
    (target / 'examples').mkdir()
    shutil.copyfile(HERE / 'main.rs', target / 'examples/update_stage_oracle.rs')
    kept, skip, in_dev = [], 0, False
    for line in (CRATE / 'Cargo.toml').read_text().splitlines():
        if line.strip() in ('[[test]]', '[[example]]'):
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
    source = target / 'src/service/update_stage/staging.rs'
    text = source.read_text()
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f'mutant anchor missing: {old[:70]}')
        text = text.replace(old, new, 1)
    source.write_text(text)
    result = subprocess.run([CARGO, 'build', '--example', 'update_stage_oracle', '--offline'],
                            cwd=target, capture_output=True, env=env(), timeout=900)
    if result.returncode:
        sys.stderr.write((result.stdout + result.stderr).decode(errors='replace'))
        raise RuntimeError('mutant crate failed to build')
    return target / 'target/debug/examples/update_stage_oracle'


CONTROLS = [
    ('skipped-signature', 'wrong-key', [
        ('''    if !verify_signature(&manifest_bytes, &index.signature, options.public_key_pem) {
        return Err("feed manifest failed its signature verification".to_owned());
    }
''', '    // mutant: manifest signature check removed\n'),
    ]),
    ('accepted-hash-mismatch', 'hash-mismatch', [
        ('''        if !feed::sha256_hex(&payload).eq_ignore_ascii_case(&entry.sha256) {''',
         '''        if false {'''),
    ]),
]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--write', action='store_true')
    parser.add_argument('--no-build', action='store_true')
    args = parser.parse_args()

    WORKSPACE.mkdir(parents=True, exist_ok=True)
    receipt = {'schema': 'rs-h67-update-stage/1', 'startedUtc': clock()}
    if not args.no_build:
        build()

    # The C# driver rebuilds the feeds (fresh throwaway key) and runs every case.
    csharp = run('dotnet', CSHARP, WORKSPACE)
    rust = run(RUST, WORKSPACE)
    if csharp != rust:
        (WORKSPACE / 'expected.dump').write_text(csharp)
        (WORKSPACE / 'actual.dump').write_text(rust)
        raise RuntimeError('C# and Rust dumps differ: '
                           + json.dumps(first_difference(csharp, rust), ensure_ascii=False))

    golden = HERE / 'golden.dump'  # committed; strict mode needs it on a fresh checkout
    if args.write:
        golden.write_text(csharp)
    elif not golden.exists() or golden.read_text() != csharp:
        (WORKSPACE / 'drift.dump').write_text(csharp)
        raise RuntimeError('regeneration drift: the dump does not match the golden')

    case_blocks = [head for head, _ in blocks(csharp)]
    rows = sum(len(rows_) for _, rows_ in blocks(csharp))
    print(f'C# == Rust: {len(case_blocks)} blocks / {rows} rows byte-equal'
          + (' (golden written)' if args.write else ' (golden matched)'), flush=True)

    observed = []
    scratch = ROOT / '.scratch'
    created = []
    try:
        for index, (name, case, replacements) in enumerate(CONTROLS):
            temp = scratch / f'rs-h67-controls-{os.getpid()}-{index}'
            shutil.rmtree(temp, ignore_errors=True)
            created.append(temp)
            binary = mutant_crate(temp, replacements)
            actual = run(binary, WORKSPACE)
            if actual == csharp:
                raise RuntimeError(f'negative control {name} was NOT caught')
            difference = first_difference(csharp, actual)
            if not difference or not difference['case'].startswith(f'== case {case} '):
                raise RuntimeError(f'negative control {name} caught at an unexpected place: {difference}')
            observed.append({'control': name, 'case': case, **difference})
            print(f"negative control {name}: caught at {difference['case']} field {difference['field']} "
                  f"(expected {difference['expected']!r}, got {difference['actual']!r})", flush=True)
    finally:
        for temp in created:
            shutil.rmtree(temp, ignore_errors=True)

    receipt.update(endedUtc=clock(), blocks=len(case_blocks), rows=rows,
                   sources={source: sha((ROOT / source).read_bytes()) for source in SOURCES},
                   golden=sha(golden.read_bytes()), controls=observed)
    if args.write:
        (WORKSPACE / 'manifest.json').write_text(json.dumps(receipt, indent=2) + '\n')
    print(f"RS-H67 update-stage oracle clean ({len(case_blocks)} blocks, "
          f"{len(observed)} negative controls caught)", flush=True)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
