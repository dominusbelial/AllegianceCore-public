#!/usr/bin/env python3
"""RS-H61 export differential check: the C# production sweeps vs the Rust
`broadcast::export` port on scripted tapes.

Every tape replays through the UNCHANGED production C# server sweeps
(`SweepCrossSideExports`, `SweepCrossSideMineExports`,
`SweepCrossSideDiscoveryExports`, `SweepCrossSideShipStatuses`,
`AnnouncePlayerToMission`, `SendStatusDumpToJoiner`,
`ExportDiscoveredStations`) inside a bare `Server`, captured from the real
`BroadcastPublisher` sink, and through the Rust sweeper offered into the RS-H60
`broadcast::publisher`. Both arms print the same canonical per-step trace — the
ordered frames per recipient, with their raw hex — and the two traces must match
line for line, then match the saved goldens.

    python3 tools/rs-export-oracle/check.py --write   # first run / refresh
    python3 tools/rs-export-oracle/check.py           # strict

Negative controls compile real source mutants (an unseen enemy's status copy
leaking out of the gate, and a swapped discovery sweep order) in a disposable
scratch copy of the crate; the tree is never mutated. Each mutant must be
caught and named by step, tick, recipient, object and field.
"""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'rs-oracle'))
from mutant_manifest import filter_cargo_manifest  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-export-oracle/bin/Debug/net10.0/rs-export-oracle.dll'
SCRIPTS = ROOT / 'tools/rs-export-oracle/scripts'
GOLDENS = ROOT / 'tools/rs-export-oracle/goldens'
SCRATCH = ROOT / '.scratch/rs-h61-mutants'
CARGO = os.environ.get('CARGO', 'cargo')
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']

OBJECT_KINDS = {0: 'ship', 1: 'station', 3: 'mine', 4: 'probe', 5: 'asteroid', 7: 'warp',
                8: 'treasure', 11: 'buildingEffect'}
FMIDS = {26: 'EXPORT(26)', 6: 'OBJECT_SPOTTED(6)', 10: 'PLAYERINFO(10)',
         28: 'TREASURE(28)', 90: 'SHIP_STATUS(90)', 86: 'ASTEROID_DESTROYED(86)'}


def run(*args, env=None, timeout=900, cwd=None):
    result = subprocess.run(list(map(str, args)), cwd=cwd or ROOT, capture_output=True,
                            env=env, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout.decode()


def build_csharp():
    subprocess.run(['dotnet', 'build', str(ROOT / 'tools/rs-export-oracle/rs-export-oracle.csproj'),
                    '-c', 'Debug', *BUILD], cwd=ROOT, check=True, capture_output=True)


def build_rust(cwd=None):
    env = os.environ.copy()
    env['TMPDIR'] = '/tmp'
    args = [CARGO, 'build', '--example', 'export_oracle']
    if cwd is None:
        args.insert(2, '--locked')
    subprocess.run(args, cwd=cwd or CRATE, env=env, check=True, capture_output=True)


def csharp_trace(script):
    return run('dotnet', ORACLE, script, timeout=300).strip().splitlines()


def rust_trace(script, executable=None):
    exe = executable or CRATE / 'target/debug/examples/export_oracle'
    return run(exe, script, timeout=300).strip().splitlines()


def describe(line):
    """Name the object/frame on a trace line, for the divergence report."""
    fields = dict(part.split('=', 1) for part in line.split() if '=' in part)
    fmids = [int(f) for f in fields.get('fmid', '').split(',') if f]
    hex_bytes = bytes.fromhex(fields.get('hex', ''))
    first = FMIDS.get(fmids[0], f'fmid={fmids[0]}') if fmids else 'no message'
    if fmids and fmids[0] == 26 and len(hex_bytes) >= 12:
        kind = OBJECT_KINDS.get(int.from_bytes(hex_bytes[8:12], 'little'), 'unknown')
        return f'EXPORT(26)/OT_{kind}'
    return first


def diff_report(golden, actual, script_path):
    steps = json.loads(Path(script_path).read_text())['steps']
    for index, (want, got) in enumerate(zip(golden, actual)):
        if want != got:
            fields = dict(part.split('=', 1) for part in got.split() if '=' in part)
            step = int(fields.get('step', -1))
            tick = fields.get('tick', '-')
            recipient = fields.get('peer', '-')
            if step >= 0 and step < len(steps) and 'tick' not in fields:
                for prior in reversed(steps[: step + 1]):
                    if 'tick' in prior:
                        tick = prior['tick']
                        break
            field = 'hex' if 'hex' in fields else 'order'
            return (f'caught at step {step} (tick {tick}) recipient {recipient} '
                    f'object {describe(got)} field {field}: golden [{want}] vs actual [{got}]')
    if len(golden) != len(actual):
        extra = actual[len(golden)] if len(actual) > len(golden) else golden[len(actual)]
        return (f'caught at trace length: golden {len(golden)} lines vs actual {len(actual)} '
                f'lines; first divergence object {describe(extra)} field order: [{extra}]')
    return None


def mutant_crate(name, patch):
    """Copy the crate to scratch and apply a real source mutation."""
    target = SCRATCH / name
    if target.exists():
        shutil.rmtree(target)
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copytree(CRATE, target, ignore=shutil.ignore_patterns('target'))
    cargo = target / 'Cargo.toml'
    # The scratch copy sits one level deeper: every relative target path gains
    # one ../ segment, and the crate's include_str! paths gain one too.  The
    # filter drops `[dev-dependencies]` by table (rs-journal is not copied), so
    # a second dev-dependency key cannot break the copy.
    cargo.write_text(filter_cargo_manifest(
        cargo.read_text(), drop_blocks=(),
        replacements=[('members = [".", "../../tools/rs-journal"]', 'members = ["."]'),
                      ('default-members = [".", "../../tools/rs-journal"]',
                       'default-members = ["."]'),
                      ('"../../', '"../../../')]))
    config = target / 'src/config.rs'
    config_text = config.read_text()
    config_text = config_text.replace('"../../../tools/', '"../../../../tools/')
    config.write_text(config_text)
    path = target / 'src/broadcast/export.rs'
    source = path.read_text()
    mutated = patch(source)
    if mutated == source:
        raise RuntimeError(f'{name}: the mutant patch did not apply')
    path.write_text(mutated)
    return target


def mutate_status_leak(text):
    """A side that has LOST sight of an enemy is still handed its last-known
    hull/sector: the hidden-unchanged early return is skipped, so the gate falls
    through and commits/sends the SPOTTED copy for an unseen ship."""
    old = '''                if !now_seen {
                    // Hidden and unchanged: the side already has the hidden copy.
                    continue;
                }'''
    assert old in text
    return text.replace(old, '''                if false && !now_seen {
                    // Hidden and unchanged: the side already has the hidden copy.
                    continue;
                }''')


def mutate_swap_order(text):
    """The discovery sweep emits the sector's rocks before its warps — a
    swapped sweep order the trace must catch."""
    warps_start = text.index('                // warps (`sector.Warps` order)')
    rocks_start = text.index('                // mineable rocks (`sector.Mineable` order)')
    models_start = text.index("                // the sector's model list: probes and treasures")
    warps = text[warps_start:rocks_start]
    rocks = text[rocks_start:models_start]
    return text[:warps_start] + rocks + warps + text[models_start:]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--write', action='store_true', help='refresh the goldens from the C# arm')
    args = parser.parse_args()

    build_csharp()
    build_rust()
    GOLDENS.mkdir(exist_ok=True)
    scripts = sorted(SCRIPTS.glob('*.script'))
    traces = {}
    failures = []
    for script in scripts:
        golden = csharp_trace(script)
        rust = rust_trace(script)
        traces[script.name] = rust
        if args.write:
            (GOLDENS / f'{script.stem}.trace').write_text('\n'.join(golden) + '\n')
            print(f'{script.name}: golden refreshed from the C# arm ({len(golden)} lines)')
            continue
        saved = (GOLDENS / f'{script.stem}.trace').read_text().strip().splitlines()
        if rust != saved:
            failures.append(f'{script.name}: ' + diff_report(saved, rust, script))
            continue
        if golden != saved:
            failures.append(f'{script.name}: the C# arm drifted from the golden')
            continue
        print(f'{script.name}: {len(rust)} trace lines byte-equal (C# == rust == golden)')

    if failures:
        for failure in failures:
            print(failure)
        raise SystemExit('RS-H61 export oracle FAILED')

    if not args.write:
        controls = [
            ('unseen-status-leak', 'lost-cloak.script', mutate_status_leak),
            ('swapped-sweep-order', 'first-discovery.script', mutate_swap_order),
        ]
        for name, script_name, patch in controls:
            crate = mutant_crate(name, patch)
            build_rust(cwd=crate)
            exe = crate / 'target/debug/examples/export_oracle'
            actual = rust_trace(SCRIPTS / script_name, executable=exe)
            saved = (GOLDENS / f'{Path(script_name).stem}.trace').read_text().strip().splitlines()
            report = diff_report(saved, actual, SCRIPTS / script_name)
            if report is None:
                raise SystemExit(f'negative control {name}: NOT caught')
            print(f'negative control {name}: {report}')
        shutil.rmtree(SCRATCH, ignore_errors=True)

    print(f'H61 independent export oracle clean '
          f'({len(scripts)} tapes, per-recipient ordered export/status frames)')
    return 0


if __name__ == '__main__':
    sys.exit(main())
