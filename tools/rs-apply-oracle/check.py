#!/usr/bin/env python3
"""RS-H68 strict differential for update apply and recovery.

The C# driver writes the staged state with the unchanged production
`UpdateState` writer, then applies and recovers it with the unchanged
`UpdateApplier` (installing its internal test seam by reflection; a "process
death" is a plain exception the applier deliberately does not catch). The Rust
driver runs every boot as a real child process of `apply_oracle` and prints the
same `field|value` blocks, which must be byte equal, then equal to the committed
golden `tools/rs-apply-oracle/golden.dump`.

Also asserted, not just compared:
  * restart proof — every crash case's final tree equals `clean-apply`'s;
  * the prior executable is present, intact and executable after every
    interrupted boot (`bin/server` runs with exit 0 and an old/new SHA);
  * two compiled negative controls, each caught at a named (case, run, field):
      - `skipped-journal-write` — no journal written before a replace,
      - `ignored-attempt-limit` — the retry cap never discards the update.

    python3 tools/rs-apply-oracle/check.py --write   # first run / refresh
    python3 tools/rs-apply-oracle/check.py           # strict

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

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
WORKSPACE = ROOT / '.scratch/rs-h68-workspace'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
CSHARP = HERE / 'bin/Debug/net10.0/rs-apply-oracle.dll'
RUST = CRATE / 'target/debug/examples/apply_oracle'
CARGO = os.environ.get('CARGO', 'cargo')

OLD_SERVER = b'#!/bin/sh\nexit 0\n'
NEW_SERVER = b'#!/bin/sh\n# v2\nexit 0\n'

# Only files RS-H68 owns are pinned — never a shared file (Cargo.toml,
# Cargo.lock, lib.rs, service.rs, ledgers, glossary).
SOURCES = [
    'src/Allegiance.Server.Rust/src/service/update_apply.rs',
    'src/Allegiance.Server.Rust/src/service/update_apply/applier.rs',
    'src/Allegiance.Server.Rust/src/service/update_apply/journal.rs',
    'src/Allegiance.Server.Rust/src/service/update_apply/paths.rs',
    'src/Allegiance.Server.Rust/src/service/update_apply/recovery.rs',
    'src/Allegiance.Server.Rust/src/service/update_apply/state.rs',
    'tests/Allegiance.Server.Rust.Tests/update_apply.rs',
    'tools/rs-apply-oracle/main.rs',
    'tools/rs-apply-oracle/Program.cs',
    'tools/rs-apply-oracle/check.py',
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
    run('dotnet', 'build', HERE / 'rs-apply-oracle.csproj', '-p:NuGetAudit=false', '-v:q',
        '--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false')
    args = [CARGO, 'build', '--example', 'apply_oracle']
    args.append('--offline' if offline else '--locked')
    result = subprocess.run(list(map(str, args)), cwd=CRATE, capture_output=True, env=env(), timeout=900)
    if result.returncode:
        sys.stderr.write((result.stdout + result.stderr).decode(errors='replace'))
        raise RuntimeError('cargo build --example apply_oracle failed')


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


def rows_of(text, header):
    for head, rows in blocks(text):
        if head == header:
            return rows
    raise RuntimeError(f'missing block {header}')


def value_of(rows, field, default='-'):
    """The first row of a single-valued field (last wins for state files)."""
    values = [value for name, value in rows if name == field]
    return values[0] if values else default


def header_for(case, run_number):
    return f'== case {case} run {run_number}'


# ---------------------------------------------------------------------------
# Assertions that go beyond "the two sides agree"
# ---------------------------------------------------------------------------

def check_restarts(text, cases):
    """Every crash case's final tree equals clean-apply's, and every interrupted
    boot left a runnable `bin/server`."""
    clean_rows = rows_of(text, header_for('clean-apply', 1))
    clean_final = sorted((field, value) for field, value in clean_rows
                         if field in ('file', 'state'))
    old_sha, new_sha = sha(OLD_SERVER), sha(NEW_SERVER)
    interrupted = 0
    for case in cases:
        if not case.startswith('crash-'):
            continue
        crash = rows_of(text, header_for(case, 1))
        assert value_of(crash, 'journal') != '-', f'{case}: the interrupted boot left no journal'
        # The prior executable is present, intact (old or new bytes) and runs.
        exec_row = value_of(crash, 'exec', '')
        path, digest, mode, code = exec_row.split('|')
        assert path == 'bin/server', f'{case}: unexpected exec row {exec_row}'
        assert digest in (old_sha, new_sha), f'{case}: the executable is torn ({digest})'
        assert mode == '0755', f'{case}: the executable lost its mode ({mode})'
        assert code == '0', f'{case}: the executable no longer runs ({code})'
        interrupted += 1
        runs = [head for head, _ in blocks(text) if head.startswith(f'== case {case} ')]
        final_rows = rows_of(text, runs[-1])
        final_sorted = sorted((field, value) for field, value in final_rows
                              if field in ('file', 'state'))
        assert final_sorted == clean_final, f'{case}: the two restarts did not reach the clean final tree'
        assert value_of(final_rows, 'pending') == '-', f'{case}: a marker survived the restarts'
        assert value_of(final_rows, 'journal') == '-', f'{case}: a journal survived the restarts'
    return interrupted


# ---------------------------------------------------------------------------
# Compiled negative controls: real source mutants in a disposable copy.
# ---------------------------------------------------------------------------

def mutant_crate(temp, source, replacements):
    target = Path(temp)
    shutil.copytree(CRATE / 'src', target / 'src')
    (target / 'examples').mkdir()
    shutil.copyfile(HERE / 'main.rs', target / 'examples/apply_oracle.rs')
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
    path = target / source
    text = path.read_text()
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f'mutant anchor missing: {old[:70]}')
        text = text.replace(old, new, 1)
    path.write_text(text)
    result = subprocess.run([CARGO, 'build', '--example', 'apply_oracle', '--offline'],
                            cwd=target, capture_output=True, env=env(), timeout=900)
    if result.returncode:
        sys.stderr.write((result.stdout + result.stderr).decode(errors='replace'))
        raise RuntimeError('mutant crate failed to build')
    return target / 'target/debug/examples/apply_oracle'


CONTROLS = [
    ('skipped-journal-write', 'crash-backup-1', 'Backup#1', 'journal',
     'src/service/update_apply/applier.rs', [
        ('''    *slot = Some(journal.clone());
    journal::write(app_root, journal).map_err(caught_io)''',
         '''    *slot = Some(journal.clone());
    Ok(()) // mutant: no journal written before a replace'''),
    ]),
    ('ignored-attempt-limit', 'attempt-limit', 'AfterCopy#1', 'log',
     'src/service/update_apply/state.rs', [
        ('''    if attempts >= MAX_APPLY_ATTEMPTS {''',
         '''    if false { // mutant: the retry cap never discards'''),
    ]),
]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--write', action='store_true')
    parser.add_argument('--no-build', action='store_true')
    args = parser.parse_args()

    WORKSPACE.mkdir(parents=True, exist_ok=True)
    receipt: dict[str, object] = {'schema': 'rs-h68-update-apply/1', 'startedUtc': clock()}
    if not args.no_build:
        build()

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
    cases = [head.split()[2] for head in case_blocks if head.startswith('== case ')]
    unique_cases = sorted(set(cases))
    interrupted = check_restarts(csharp, unique_cases)
    print(f'C# == Rust: {len(case_blocks)} blocks / {rows} rows byte-equal'
          + (' (golden written)' if args.write else ' (golden matched)'), flush=True)
    print(f'restart proof: {interrupted} interrupted boots left a runnable bin/server; '
          f'every crash case reached the clean final tree', flush=True)

    observed = []
    scratch = ROOT / '.scratch'
    created = []
    try:
        for index, (name, case, step, field, source, replacements) in enumerate(CONTROLS):
            temp = scratch / f'rs-h68-controls-{os.getpid()}-{index}'
            shutil.rmtree(temp, ignore_errors=True)
            created.append(temp)
            binary = mutant_crate(temp, source, replacements)
            actual = run(binary, WORKSPACE)
            if actual == csharp:
                raise RuntimeError(f'negative control {name} was NOT caught')
            difference = first_difference(csharp, actual)
            if not difference or not difference['case'].startswith(f'== case {case} '):
                raise RuntimeError(f'negative control {name} caught at an unexpected place: {difference}')
            if difference['field'] != field:
                raise RuntimeError(f'negative control {name} caught at field {difference["field"]}, '
                                   f'expected {field}: {difference}')
            observed.append({'control': name, 'case': case, 'step': step, 'field': field,
                             'source': source, **difference})
            print(f"negative control {name}: caught at {difference['case']} step {step} "
                  f"field {difference['field']} (expected {difference['expected']!r}, "
                  f"got {difference['actual']!r})", flush=True)
    finally:
        for temp in created:
            shutil.rmtree(temp, ignore_errors=True)

    receipt.update(endedUtc=clock(), blocks=len(case_blocks), rows=rows,
                   cases=unique_cases, interruptedBoots=interrupted,
                   sources={source: sha((ROOT / source).read_bytes()) for source in SOURCES},
                   golden=sha(golden.read_bytes()), controls=observed)
    if args.write:
        (WORKSPACE / 'manifest.json').write_text(json.dumps(receipt, indent=2) + '\n')
    print(f'RS-H68 update-apply oracle clean ({len(case_blocks)} blocks, '
          f'{len(observed)} negative controls caught)', flush=True)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
