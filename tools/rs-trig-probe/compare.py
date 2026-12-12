#!/usr/bin/env python3
"""RS-F12 — drive the C# and Rust arms of the eject-direction probe and report
the first differing intermediate plus per-intermediate mismatch counts.

The C# arm is the oracle (production `System.Numerics.Vector3` + `MathF`); the
Rust arm has two shapes: `fixed` (the post-fix production code) and `old` (the
pre-fix production code, `nx / sq` true division).

Modes:
  build                 build both arms
  recorded              the RS-F10 failing draw position (pair index 3 of the
                        seed-12052026 `_rand` stream, tape geometry): text dump
                        + first-differing-intermediate report
  rng [count]           `count` RNG-derived cases (default 1,000,000) from
                        consecutive `System.Random(12052026)` NextDouble pairs:
                        binary per-intermediate comparison, C# vs fixed, C# vs
                        old, and fixed vs old
  sincos                exhaustive sin/cos comparison over every f32 in
                        [0, 0x40c90fdc] (the reachable yaw domain), per 2^20
                        chunk; mismatching chunks are dumped and listed
  all                   recorded + rng + sincos

Receipts go to .scratch/rs-f12/ (never committed). Exit status is non-zero when
the `fixed` arm differs from C# or when sin/cos differs anywhere.
"""
from __future__ import annotations

import argparse
import array
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
WORK = ROOT / '.scratch/rs-f12'
CS_DLL = HERE / 'bin/Release/net10.0/rs-trig-probe.dll'
RS_TARGET = WORK / 'rust-target'
RS_BIN = RS_TARGET / 'release/rs-trig-probe-rust'

FIELDS = [
    'sinPitch', 'cosPitch', 'yaw', 'cosYaw', 'sinYaw',
    'fx', 'fy', 'fz',
    'dpx', 'dpy', 'dpz', 'length2', 'scale',
    'fNewx', 'fNewy', 'fNewz', 'l2', 'sq', 'inv',
    'fpx', 'fpy', 'fpz',
    'fwdx', 'fwdy', 'fwdz',
    'vpx', 'vpy', 'vpz',
]
SEED = 12052026
TAPE_PAIR = 3          # 3 loot-roll samples, then the eject's pitch/yaw pair


def env():
    e = os.environ.copy()
    e['TMPDIR'] = '/tmp'
    e['DOTNET_TieredCompilation'] = '0'
    # Build artifacts stay in the ignored .scratch workspace, never in the tree.
    e['CARGO_TARGET_DIR'] = str(RS_TARGET)
    return e


def run(*args, **kwargs):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True, env=env(), **kwargs)
    if result.returncode:
        sys.stderr.write(result.stdout.decode(errors='replace')[-2000:])
        sys.stderr.write(result.stderr.decode(errors='replace')[-2000:])
        raise SystemExit(f'failed: {" ".join(map(str, args))}')
    return result.stdout


def build():
    run('dotnet', 'build', HERE / 'rs-trig-probe.csproj', '-c', 'Release', '-p:NuGetAudit=false',
        '--disable-build-servers', '-nodeReuse:false', '-p:UseSharedCompilation=false')
    run('cargo', 'build', '--manifest-path', HERE / 'rust/Cargo.toml', '--release')
    print('probe: both arms built')


def cs(*args):
    return run('dotnet', CS_DLL, *args)


def rs(*args):
    return run(RS_BIN, *args)


def text_rows(path):
    rows = []
    for line in Path(path).read_text().splitlines():
        cols = line.split()
        rows.append(dict((k, v) for k, v in (c.split('=', 1) for c in cols[2:])))
    return rows


def compare_text(tag, expected, actual):
    """First differing intermediate + per-intermediate mismatch counts."""
    counts = {f: 0 for f in FIELDS}
    first = None
    for i, (a, b) in enumerate(zip(expected, actual)):
        for f in FIELDS:
            if a[f] != b[f]:
                counts[f] += 1
                if first is None:
                    first = dict(case=i, field=f, expected=a[f], actual=b[f])
    return dict(tag=tag, cases=len(expected), first=first,
                mismatches={f: n for f, n in counts.items() if n})


def compare_binary(tag, expected_path, actual_path):
    want = array.array('I')
    got = array.array('I')
    want.frombytes(Path(expected_path).read_bytes())
    got.frombytes(Path(actual_path).read_bytes())
    if len(want) != len(got):
        raise SystemExit(f'{tag}: record counts differ {len(want)} vs {len(got)}')
    cases = len(want) // len(FIELDS)
    counts = {}
    first = None
    for k, field in enumerate(FIELDS):
        a = want[k::len(FIELDS)]
        b = got[k::len(FIELDS)]
        diff = [i for i in range(cases) if a[i] != b[i]]
        if diff:
            counts[field] = len(diff)
            if first is None or diff[0] < first['case']:
                first = dict(case=diff[0], field=field, expected=f'{a[diff[0]]:08x}',
                             actual=f'{b[diff[0]]:08x}')
    return dict(tag=tag, cases=cases, first=first, mismatches=counts)


def recorded():
    WORK.mkdir(parents=True, exist_ok=True)
    cases = WORK / 'recorded-cases.txt'
    # skip=3: three loot-roll samples (`Next(5)` x3 for a 1-part + ammo + fuel
    # victim), then the eject's pitch/yaw pair — the RS-F10 failing position.
    cs('gen', SEED, 1, cases, 'tape', TAPE_PAIR)
    cs_txt = WORK / 'recorded-cs.txt'
    rs_txt = WORK / 'recorded-rs.txt'
    cs('cases', cases, cs_txt, 'text')
    rs('cases', cases, rs_txt, 'text')
    want, got = text_rows(cs_txt), text_rows(rs_txt)
    fixed = compare_text('recorded-fixed', want, got)
    row = want[0]
    print('recorded draw pair', TAPE_PAIR, 'C# f =', row['fpx'], row['fpy'], row['fpz'],
          'v =', row['vpx'], row['vpy'], row['vpz'], 'inv =', row['inv'])
    print('recorded fixed:', json.dumps(fixed['mismatches']), 'first', json.dumps(fixed['first']))
    # the same cases through the pre-fix Rust shape
    rs_old = WORK / 'recorded-rs-old.txt'
    rs('cases', cases, rs_old, 'text', 'old')
    old = compare_text('recorded-old', want, text_rows(rs_old))
    print('recorded old  :', json.dumps(old['mismatches']), 'first', json.dumps(old['first']))
    return dict(tag='recorded', cases=len(want), cs_row=row,
                fixed=fixed, old=old)


def rng(count):
    WORK.mkdir(parents=True, exist_ok=True)
    cases = WORK / 'rng-cases.txt'
    cs('gen', SEED, count, cases, 'mix')
    out = {}
    cs_bin = WORK / 'rng-cs.bin'
    cs('cases', cases, cs_bin)
    for tag, args in (
        ('fixed', ['cases', cases, WORK / 'rng-rs-fixed.bin']),
        ('old', ['cases', cases, WORK / 'rng-rs-old.bin', 'binary', 'old']),
    ):
        rs(*args)
        out[tag] = compare_binary('rng-cs-vs-' + tag, cs_bin, WORK / f'rng-rs-{tag}.bin')
        print(f'rng C# vs {tag}: cases={out[tag]["cases"]} '
              f'mismatches={json.dumps(out[tag]["mismatches"])} first={json.dumps(out[tag]["first"])}')
    out['fixed-vs-old'] = compare_binary('fixed-vs-old', WORK / 'rng-rs-fixed.bin',
                                         WORK / 'rng-rs-old.bin')
    print('rng fixed vs old:', json.dumps(out['fixed-vs-old']['mismatches']),
          'first', json.dumps(out['fixed-vs-old']['first']))
    return dict(tag='rng', cases=count, **out)


def sincos():
    WORK.mkdir(parents=True, exist_ok=True)
    cs_out = WORK / 'sincos-cs.txt'
    rs_out = WORK / 'sincos-rs.txt'
    print(cs('sincos', cs_out).decode().strip())
    print(rs('sincos', rs_out).decode().strip())
    want = [l.split() for l in Path(cs_out).read_text().splitlines() if not l.startswith('#')]
    got = [l.split() for l in Path(rs_out).read_text().splitlines() if not l.startswith('#')]
    if len(want) != len(got):
        raise SystemExit(f'sincos: chunk counts differ {len(want)} vs {len(got)}')
    bad = [w[0] for w, g in zip(want, got) if w[3:] != g[3:]]
    inputs = sum(int(w[2], 16) - int(w[1], 16) + 1 for w in want)
    row = dict(tag='sincos', inputs=inputs, chunks=len(want), mismatchingChunks=bad[:20],
               mismatchChunkCount=len(bad))
    print(f'sincos inputs={inputs} chunks={len(want)} mismatching chunks={len(bad)}')
    if bad:
        details = []
        for chunk in bad[:3]:
            cs_bin = WORK / f'sincos-cs-{chunk}.bin'
            rs_bin = WORK / f'sincos-rs-{chunk}.bin'
            cs('sincos-dump', chunk, cs_bin)
            rs('sincos-dump', chunk, rs_bin)
            a = array.array('I'); a.frombytes(cs_bin.read_bytes())
            b = array.array('I'); b.frombytes(rs_bin.read_bytes())
            lo = int(want[int(chunk)][1], 16)
            for k in range(len(a) // 2):
                if a[2 * k] != b[2 * k] or a[2 * k + 1] != b[2 * k + 1]:
                    details.append(dict(chunk=int(chunk), input=f'{lo + k:08x}',
                                        sinCs=f'{a[2*k]:08x}', sinRs=f'{b[2*k]:08x}',
                                        cosCs=f'{a[2*k+1]:08x}', cosRs=f'{b[2*k+1]:08x}'))
                    if len(details) >= 20:
                        break
            if len(details) >= 20:
                break
        row['mismatchingInputs'] = details
        print('first mismatching inputs:', json.dumps(details[:5]))
    return row


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['build', 'recorded', 'rng', 'sincos', 'all'])
    parser.add_argument('--count', type=int, default=1_000_000)
    parser.add_argument('--no-build', action='store_true')
    args = parser.parse_args()
    WORK.mkdir(parents=True, exist_ok=True)
    if not args.no_build:
        build()
    receipt = {}
    if args.mode in ('recorded', 'all'):
        receipt['recorded'] = recorded()
    if args.mode in ('rng', 'all'):
        receipt['rng'] = rng(args.count)
    if args.mode in ('sincos', 'all'):
        receipt['sincos'] = sincos()
    (WORK / 'probe-receipt.json').write_text(json.dumps(receipt, indent=2) + '\n')
    ok = True
    if 'recorded' in receipt:
        ok = ok and not receipt['recorded']['fixed']['mismatches']
    if 'rng' in receipt:
        ok = ok and not receipt['rng']['fixed']['mismatches']
    if 'sincos' in receipt:
        ok = ok and receipt['sincos']['mismatchChunkCount'] == 0
    print('PROBE_RECEIPT', 'OK' if ok else 'MISMATCH', WORK / 'probe-receipt.json')
    sys.exit(0 if ok else 1)


if __name__ == '__main__':
    main()
