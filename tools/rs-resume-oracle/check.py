#!/usr/bin/env python3
"""Strict independent C#/Rust proof for RS-H57 (reconnect grace, departure).

Runs every committed script through the UNMODIFIED production C# server (the
booted Allegiance.Server's real `ReleasePeerWithReason` / `ReleasePeerOnRequest`
/ `TryResumeParkedPeer` / `AdvanceReconnectGrace` / `DropParkedShipsForMission`
/ `MoveToTeamLobby` paths, captured through the server's own `_testSendCapture`
seam) and through the Rust `session::resume` plane (seated through
`session::join`), and requires identical canonical traces: the ordered outgoing
resume-plane packets as raw hex, the lease table, the seat/ship table, the
surviving planted latches, the side/owner state, the counters and the minted
ids.

Every golden is a committed file under `tools/rs-resume-oracle/goldens/`; the
scripts and the world probe under `tools/rs-resume-oracle/`. Negative controls
compile real source mutants in a disposable scratch copy of the crate.

    python3 tools/rs-resume-oracle/check.py --write   # first run / refresh
    python3 tools/rs-resume-oracle/check.py           # strict
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
GOLDENS = HERE / 'goldens'
SCRIPTS = HERE / 'scripts'
WORKSPACE = ROOT / '.scratch/rs-h57-workspace'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
CSPROJ = HERE / 'rs-resume-oracle.csproj'
CS = HERE / 'bin/Debug/net10.0/rs-resume-oracle.dll'
RS = CRATE / 'target/debug/examples/resume_oracle'
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']


def env():
    e = os.environ.copy()
    e['ALLEGIANCE_ARTWORK_PATH'] = '/srv/corpus/Artwork'
    e['TMPDIR'] = '/tmp'
    e['PATH'] = str(Path.home() / '.cargo/bin') + os.pathsep + e['PATH']
    return e


def run(*args, **kwargs):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, check=True,
                            env=env(), **kwargs)
    return result.stdout


def build():
    run('dotnet', 'build', CSPROJ, '-c', 'Debug', *BUILD)
    run('cargo', 'build', '--manifest-path', CRATE / 'Cargo.toml', '--locked', '--example',
        'resume_oracle')


def dump(script, executable=None):
    executable = Path(executable or CS)
    cmd = (['dotnet', str(executable), 'diff', str(script)] if executable.suffix == '.dll'
           else [str(executable), str(script)])
    return json.loads(run(*cmd))


def first_difference(a, b, path=''):
    if type(a) is not type(b):
        return f'{path or "<root>"}: type {type(a).__name__} != {type(b).__name__}'
    if isinstance(a, dict):
        for key in sorted(set(a) | set(b)):
            if key not in a:
                return f'{path}.{key}: missing in C#'.lstrip('.')
            if key not in b:
                return f'{path}.{key}: missing in Rust'.lstrip('.')
            found = first_difference(a[key], b[key], f'{path}.{key}')
            if found:
                return found
        return None
    if isinstance(a, list):
        if len(a) != len(b):
            return f'{path}: length {len(a)} != {len(b)}'
        for index, (left, right) in enumerate(zip(a, b)):
            found = first_difference(left, right, f'{path}[{index}]')
            if found:
                return found
        return None
    if a != b:
        return f'{path}: {a!r} != {b!r}'
    return None


def mutant_crate(temp, replacements):
    """Copy the real crate into the layout its include paths expect, mutate the
    resume source, and build the example (debug)."""
    shutil.rmtree(temp, ignore_errors=True)
    root = Path(temp) / 'src/Allegiance.Server.Rust'
    root.mkdir(parents=True)
    shutil.copytree(CRATE / 'src', root / 'src')
    shutil.copytree(ROOT / 'tools/rs-oracle/config', Path(temp) / 'tools/rs-oracle/config')
    lines = (CRATE / 'Cargo.toml').read_text().splitlines()
    kept, i, in_dev = [], 0, False
    while i < len(lines):
        line = lines[i]
        stripped = line.strip()
        if stripped == '[[test]]':
            i += 3
            continue
        if stripped == '[[example]]':
            name = lines[i + 1]
            if 'resume_oracle' in name:
                kept.extend([line, name, 'path = "main.rs"'])
            i += 3
            continue
        if stripped == '[dev-dependencies]':
            in_dev = True
        elif in_dev and stripped.startswith('['):
            in_dev = False
        if not in_dev:
            kept.append(line.replace('members = [".", "../../tools/rs-journal"]',
                                     'members = [".",]'))
        i += 1
    (root / 'Cargo.toml').write_text('\n'.join(kept) + '\n')
    shutil.copy(HERE / 'main.rs', root / 'main.rs')
    shutil.copy(HERE / 'driver.rs', root / 'driver.rs')
    for relative, old, new in replacements:
        source = root / relative
        text = source.read_text()
        if old not in text:
            raise RuntimeError(f'mutant anchor missing in {relative}: {old[:70]}')
        source.write_text(text.replace(old, new, 1))
    run('cargo', 'build', '--manifest-path', root / 'Cargo.toml', '--example', 'resume_oracle')
    return root / 'target/debug/examples/resume_oracle'


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--write', action='store_true', help='regenerate the goldens')
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--skip-controls', action='store_true')
    args = parser.parse_args()

    if not SCRIPTS.exists() or not (HERE / 'world.json').exists():
        raise SystemExit('missing committed scripts/world.json; run make_scripts.py once')
    if not args.no_build:
        build()
    GOLDENS.mkdir(exist_ok=True)
    entries = sorted(SCRIPTS.glob('*.json'))
    entries = [(path.name.split('.json')[0], path) for path in entries]

    total_rows = 0
    total_packets = 0
    for name, path in entries:
        csharp = dump(path)
        rust = dump(path, executable=str(RS))
        differ = first_difference(csharp, rust)
        if differ:
            raise SystemExit(f'{name}: C#/Rust differ at {differ}')
        packets = sum(len(row['packets']) for row in csharp)
        total_rows += len(csharp)
        total_packets += packets
        golden = GOLDENS / f'{name}.json'
        if args.write:
            golden.write_text(json.dumps(rust, indent=1, ensure_ascii=False) + '\n')
        else:
            if not golden.exists():
                raise SystemExit(f'{name}: missing golden; run --write once')
            saved = json.loads(golden.read_text())
            if saved != rust:
                raise SystemExit(f'{name}: golden mismatch at {first_difference(saved, rust)}')
        print(f'{name}.script: {len(csharp)} rows / {packets} resume-plane packets byte-equal')

    if not args.skip_controls:
        controls = [
            ('lease-never-expires', 'rejoin-after-expiry', [
                ('src/session/resume/engine.rs',
                 'expires_ms: now_ms + self.config.grace_ms(),',
                 'expires_ms: i64::MAX,'),
            ]),
            ('rejoin-skips-epoch-check', 'stale-epoch-rotation', [
                ('src/session/resume/engine.rs',
                 'if self.leases[index].epoch != mission.epoch {',
                 'if false {'),
            ]),
        ]
        by_name = dict(entries)
        for label, script_name, replacements in controls:
            golden = json.loads((GOLDENS / f'{script_name}.json').read_text())
            executable = mutant_crate(WORKSPACE / f'mutant-{label}', replacements)
            mutated = dump(by_name[script_name], executable=str(executable))
            differ = first_difference(golden, mutated)
            if differ is None:
                raise SystemExit(f'negative control {label}: NOT caught')
            step = differ.split('[')[1].split(']')[0] if '[' in differ else '?'
            print(f'negative control {label}: caught at {script_name} step {step} field {differ}')

    print(f'H57 independent reconnect/departure oracle clean ({total_rows} scripted rows, '
          f'{total_packets} resume-plane packets, {len(entries)} scripts)')


if __name__ == '__main__':
    main()
