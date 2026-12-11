#!/usr/bin/env python3
"""RS-H60 publisher differential check: C# production publisher vs the Rust
publisher on scripted tapes.

Every tape is replayed through the UNCHANGED production `BroadcastPublisher`
(reached through reflection, like the other rs-*-oracles; the builder
lifecycle ops emulate the Server side of `BeginBroadcastSnapshot` /
`CompleteBroadcastSnapshot`) and through the Rust `broadcast::publisher`.
Both arms print the same canonical trace — the ordered offer/completion list
(recipient, stream key, guarantee, category, bytes as raw hex, lease ordinal,
op ordinal, post-publish markers) plus the publisher counters — and the two
traces must match line for line, then match the saved goldens (regenerated
from the C# arm with `--write`).

    python3 tools/rs-publisher-oracle/check.py --write   # first run / refresh
    python3 tools/rs-publisher-oracle/check.py           # strict

Negative controls compile real source mutants (a doubled lease release and a
swapped publication order) in a disposable scratch copy of the crate; the tree
is never mutated. Each mutant must be caught and named by step, recipient and
field.
"""

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'rs-oracle'))
from mutant_manifest import filter_cargo_manifest  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
CRATE = ROOT / 'src/Allegiance.Server.Rust'
ORACLE = ROOT / 'tools/rs-publisher-oracle/bin/Debug/net10.0/rs-publisher-oracle.dll'
SCRIPTS = ROOT / 'tools/rs-publisher-oracle/scripts'
GOLDENS = ROOT / 'tools/rs-publisher-oracle/goldens'
SCRATCH = ROOT / '.scratch/rs-h60-mutants'
CARGO = os.environ.get('CARGO', 'cargo')
BUILD = ['--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false',
         '-p:NuGetAudit=false']


def run(*args, env=None, timeout=900, cwd=None):
    result = subprocess.run(list(map(str, args)), cwd=cwd or ROOT, capture_output=True,
                            env=env, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed: {result.stderr.decode(errors="replace")[:4000]}')
    return result.stdout.decode()


def build_csharp():
    subprocess.run(['dotnet', 'build', str(ROOT / 'tools/rs-publisher-oracle/rs-publisher-oracle.csproj'),
                    '-c', 'Debug', *BUILD], cwd=ROOT, check=True, capture_output=True)


def build_rust(cwd=None):
    env = os.environ.copy()
    env['TMPDIR'] = '/tmp'
    # The mutant copies drop a workspace member, so their manifest no longer
    # matches the copied lock; they build unlocked (the real crate stays
    # --locked everywhere else).
    args = [CARGO, 'build', '--example', 'publisher_oracle']
    if cwd is None:
        args.insert(2, '--locked')
    subprocess.run(args, cwd=cwd or CRATE, env=env, check=True, capture_output=True)


def csharp_trace(script):
    return run('dotnet', ORACLE, 'diff', script, timeout=300).strip().splitlines()


def rust_trace(script, executable=None):
    exe = executable or CRATE / 'target/debug/examples/publisher_oracle'
    return run(exe, script, timeout=300).strip().splitlines()


def diff_report(golden, actual, script_path):
    """Name the first divergence: step, recipient and field."""
    import json
    steps = json.loads(Path(script_path).read_text())['steps']
    for index, (want, got) in enumerate(zip(golden, actual)):
        if want != got:
            step = None
            for part in got.split():
                if part.startswith('step='):
                    step = int(part.split('=', 1)[1])
            tick = '-'
            if step is not None:
                for prior in reversed(steps[: step + 1]):
                    if prior.get('op') == 'begin':
                        tick = prior['tick']
                        break
            recipient = '-'
            field = 'order'
            for part in got.split():
                if part.startswith('peer='):
                    recipient = part.split('=', 1)[1]
            want_fields = dict(part.split('=', 1) for part in want.split() if '=' in part)
            got_fields = dict(part.split('=', 1) for part in got.split() if '=' in part)
            for key in ('bytes', 'lease', 'key', 'category', 'guaranteed'):
                if want_fields.get(key) != got_fields.get(key):
                    field = key
                    break
            return (f'caught at step {step} (tick {tick}) recipient {recipient} '
                    f'field {field}: golden [{want}] vs actual [{got}]')
    if len(golden) != len(actual):
        return (f'caught at trace length: golden {len(golden)} lines vs actual '
                f'{len(actual)} lines')
    return None


def mutant_crate(name, patch):
    """Copy the crate to .scratch and apply a real source mutation."""
    target = SCRATCH / name
    if target.exists():
        shutil.rmtree(target)
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copytree(CRATE, target, ignore=shutil.ignore_patterns('target'))
    # The scratch copy leaves the real workspace: drop the rs-journal member
    # and dev-dependency (the publisher oracle needs neither).  The filter drops
    # `[dev-dependencies]` by table, so a second dev-dependency key cannot
    # break the copy.
    cargo = target / 'Cargo.toml'
    cargo.write_text(filter_cargo_manifest(
        cargo.read_text(), drop_blocks=(),
        replacements=[('members = [".", "../../tools/rs-journal"]', 'members = ["."]'),
                      ('default-members = [".", "../../tools/rs-journal"]',
                       'default-members = ["."]'),
                      # The scratch copy sits one level deeper, so every
                      # relative target path (examples) gains one ../ segment.
                      ('"../../', '"../../../')]))
    # The crate's include_str! paths are relative to the crate directory too.
    config = target / 'src/config.rs'
    config_text = config.read_text()
    config_text = config_text.replace('"../../../tools/', '"../../../../tools/')
    config.write_text(config_text)
    path = target / 'src/broadcast/publisher.rs'
    text = path.read_text()
    mutated = patch(text)
    if mutated == text:
        raise RuntimeError(f'{name}: the mutant patch did not apply')
    path.write_text(mutated)
    return target


def mutate_lease_reuse(text):
    # Reuse a lease before completion: the offer loop returns the lease while
    # the snapshot is still active, and the contained double-release guard is
    # removed, so the same buffer is handed out again while outstanding — the
    # "two leases on the same buffer" bug C# warns about
    # (BroadcastSnapshot.cs:190-196).
    old_guard = "if let Some(lease) = lease.filter(|lease| !store.slabs[lease.0 as usize].free) {"
    new_guard = "if let Some(lease) = lease {"
    assert old_guard in text
    text = text.replace(old_guard, new_guard)
    old_offer = 'fail(&shared, &format!("send failed: {}", error.0));\n            }'
    new_offer = ('fail(&shared, &format!("send failed: {}", error.0));\n            }\n'
                 '            release_packet(&shared, delivery.packet);')
    assert old_offer in text
    return text.replace(old_offer, new_offer)


def mutate_swap_order(text):
    # Publish the deliveries of a multi-delivery snapshot in reverse order.
    old = '''        for index in 0..snapshot.deliveries.len() {
            let delivery = snapshot.deliveries[index];'''
    new = '''        let order: Vec<usize> = if snapshot.deliveries.len() > 1 {
            (0..snapshot.deliveries.len()).rev().collect()
        } else {
            (0..snapshot.deliveries.len()).collect()
        };
        for index in order {
            let delivery = snapshot.deliveries[index];'''
    assert old in text
    return text.replace(old, new)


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
            failures.append(diff_report(saved, rust, script))
            continue
        if golden != saved:
            failures.append(f'{script.name}: the C# arm drifted from the golden')
            continue
        print(f'{script.name}: {len(rust)} trace lines byte-equal (C# == rust == golden)')

    # The pending-stream-index arms must behave identically: the index is a
    # lookup structure, never a decision change (BroadcastSnapshot.cs:164-183).
    if not args.write:
        on = traces.get('slow-send-spanning-tick.script', [])
        off = traces.get('slow-send-index-off.script', [])
        if on != off:
            failures.append('pending stream index changed the trace between the on and off arms')
        else:
            print('pending stream index on/off: identical traces')

    if failures:
        for failure in failures:
            print(failure)
        raise SystemExit('RS-H60 publisher oracle FAILED')

    if not args.write:
        # Negative controls: real source mutants, caught and named.
        controls = [
            ('lease-reuse-before-completion', 'lease-reuse.script', mutate_lease_reuse),
            ('swapped-publication-order', 'ordered-interleave.script', mutate_swap_order),
        ]
        for name, script_name, patch in controls:
            crate = mutant_crate(name, patch)
            build_rust(cwd=crate)
            exe = crate / 'target/debug/examples/publisher_oracle'
            actual = rust_trace(SCRIPTS / script_name, executable=exe)
            saved = (GOLDENS / f'{Path(script_name).stem}.trace').read_text().strip().splitlines()
            report = diff_report(saved, actual, SCRIPTS / script_name)
            if report is None:
                raise SystemExit(f'negative control {name}: NOT caught')
            print(f'negative control {name}: {report}')
        shutil.rmtree(SCRATCH, ignore_errors=True)

    print(f'H60 independent publisher oracle clean '
          f'({len(scripts)} scripts, ordered offer/completion traces)')
    return 0


if __name__ == '__main__':
    sys.exit(main())