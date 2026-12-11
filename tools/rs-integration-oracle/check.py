#!/usr/bin/env python3
"""RS-H69B short family replay through real main and production C#.

Default mode compares fresh observations with the public C# references and
reports every parity gap; it passes only when the gaps equal the committed,
owned first-divergence inventory (findings.json), so a new or fixed divergence
fails. It never calls an unequal family a parity pass. --require-parity also
fails on any finding (the end state). --write creates references
under this oracle, never in scratch. No production file is changed.
"""
from __future__ import annotations

import argparse
import collections
import copy
import fcntl
import gzip
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import signal
import subprocess
import sys
import time

from contract import normalize, normalize_packet, messages, canonical_own_status_pose, first_divergence, difference
from observe import ROOT, HERE, WORK, CRATE, prepare, read_draws, STREAMS
from services import Service

sys.path.append(str(ROOT / 'tools/rs-process-oracle'))
import harness

CS = HERE / 'bin/Debug/net10.0/rs-integration-oracle.dll'
harness.CS = CS
FIXTURES = ROOT / 'tests/Allegiance.Server.Rust.Tests/fixtures/integration'
SPEC = FIXTURES / 'families.json'
RS = CRATE / 'target/debug/allegiance-server'
# Build caches stay in WORK; observations can be replayed into a fresh
# directory per run (reproducibility proof: INTEGRATION_OBSERVATION_DIR).
OBSERVATIONS = Path(os.environ['INTEGRATION_OBSERVATION_DIR']) if os.environ.get('INTEGRATION_OBSERVATION_DIR') else WORK


def encode(value):
    return (json.dumps(value, sort_keys=True, separators=(',', ':'), ensure_ascii=False) + '\n').encode()


def dotnet(*args, **kwargs):
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        return harness.run(['dotnet', *args], **kwargs)


def merge(target, source):
    for key, value in source.items():
        if isinstance(value, dict) and isinstance(target.get(key), dict):
            merge(target[key], value)
        else:
            target[key] = copy.deepcopy(value)


def build_observed(extra=False):
    crate = prepare(extra)
    target = WORK / 'observed-crate/target'
    harness.run(['cargo', 'build', '--manifest-path', crate / 'Cargo.toml', '--target-dir', target,
        '--locked', '--bin', 'allegiance-server'], timeout=300)
    binary = WORK / ('extra-draw-main' if extra else 'observed-main')
    shutil.copyfile(target / 'debug/allegiance-server', binary)
    binary.chmod(0o755)
    return binary


def build():
    harness.run(['cargo', 'build', '--manifest-path', CRATE / 'Cargo.toml', '--locked', '--bin', 'allegiance-server'], timeout=300)
    dotnet('build', HERE / 'rs-integration-oracle.csproj', '-p:NuGetAudit=false', '-v:q', timeout=300)
    return build_observed()


def fixture(work, family, lobby, feed, observe=True, capture=False):
    path = harness.runtime_fixture(work, fixture=harness.FIXTURES / family['fixture'], lobby=lobby.url)
    value = json.loads(path.read_text())
    value['server']['lobby']['displayName'] = 'RS-H69B public integration'
    value['server']['games'][0]['civSeed'] = 20261207
    # Passive timer-driven regeneration is outside the short command tapes.
    # Its startup treasures stay intact; these explicit zero rates prevent
    # differing wall time on a missing-output deadline from adding RNG draws.
    value['server']['games'][0].setdefault('treasure', {}).update(
        playerSectorTreasureRate=0, neutralSectorTreasureRate=0)
    # RS-F05 — deterministic observation (two production knobs, both pinned
    # explicitly here, never relied on as defaults):
    #   * immutableSnapshot=false: with the snapshot publisher a tick's
    #     deliveries are handed to each peer's writer from another thread and
    #     the writer merges the ordered/stream lanes in a wake-timing order
    #     (measured: three different merges in five runs of one family). Inline
    #     sends keep the writer caught up frame by frame.
    #   * minUpdateHz=0: the default 2 Hz viewer-pose cadence is driven by
    #     wall-clock time (UpdateCadenceNow), so a tape's periodic pattern
    #     phase changes run to run. 0 selects the tick-based deviation-ranked
    #     budget instead (the boot line's "ranked budget only").
    # Payload bytes are identical in both paths (broadcast.encodeOnce requires
    # the snapshot; both serialise the same captured values); only the timing
    # artifacts disappear.
    value['server'].setdefault('broadcast', {}).update(immutableSnapshot=False, minUpdateHz=0)
    merge(value, family.get('overrides', {}))
    merge(value['server'], family.get('server', {}))
    # The serve loop holds the sim until the client's first data frame arrives,
    # so a tape with a simulation-clock event (game length, payday, updates)
    # starts at a fixed tick. logon-identity has no such event and its lobby
    # registration snapshot is compared, so it keeps the normal boot timing.
    value['syncToClient'] = family['name'] != 'logon-identity'
    value['observeRng'] = observe
    if 'duration' in family:
        value['server']['games'][0]['gameLengthSeconds'] = family['duration']
        value['world'] = str(FIXTURES / 'short-world.json')
    if family['name'] == 'update-staging':
        value['server']['updates']['feedUrl'] = feed.url + 'feed/'
        value['server']['updates']['publicKeyPem'] = (WORK / 'feed/public.pem').read_text()
    path.write_bytes(encode(value))
    # The C# reference is the server's own produced stream (CaptureStream),
    # which is written in snapshot/delivery order on the sending side and is
    # independent of the per-peer writer's lane merge. capturePath lives only
    # in the C# server.json, never in the shared fixture the Rust main reads.
    server = dict(value['server'])
    if capture:
        server['capturePath'] = str(work / 'capture.bin')
    (work / 'server.json').write_bytes(encode(server))
    return path


def regenerate_world(write):
    # The only scenario-specific join projection is produced independently by
    # the original production C# probe, before either backend is replayed.
    work = WORK / 'world'
    path = harness.runtime_fixture(work, fixture=harness.FIXTURES / 'normal-game.json')
    value = json.loads(path.read_text())
    value['server']['games'][0]['gameLengthSeconds'] = 2
    path.write_bytes(encode(value)); (work / 'server.json').write_bytes(encode(value['server']))
    expected = dotnet(CS, 'probe', work / 'server.json', timeout=30)
    golden = FIXTURES / 'short-world.json'
    if write:
        golden.write_bytes(expected)
    elif not golden.is_file() or golden.read_bytes() != expected:
        raise ValueError('persistent short-world projection differs from production C#')


def wait(predicate, seconds=5):
    until = time.monotonic() + seconds
    while not predicate():
        if time.monotonic() > until:
            raise TimeoutError('bounded observation deadline')
        time.sleep(.01)


def observe(family, backend, binary=None, record=True):
    label = backend + ('-extra-draw' if binary and binary.name == 'extra-draw-main' else '-observed' if binary else '-clean' if not record else '')
    work = OBSERVATIONS / family['name'] / label
    lobby = Service(); feed = Service(WORK / 'feed')
    server = None
    connection = None
    result = dict(ready=False, exit=None, startup=None, connections=[], console=[], requests=[], feedRequests=[],
        rng=dict(total=dict.fromkeys(STREAMS, 0), draws=[]), staged={}, consoleError=None)
    try:
        path = fixture(work, family, lobby, feed, record, capture=backend == 'csharp')
        # The process owns its own stdin and sockets. A lock covers the whole
        # C# lifetime and shipped .NET client; Rust compilation is outside it.
        with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
            fcntl.flock(lock, fcntl.LOCK_EX)
            try:
                server = harness.Endpoint.__new__(harness.Endpoint)
                harness.Endpoint.__init__(server, backend, path, work, binary=binary, stdin=subprocess.PIPE)
                result['ready'] = True
            except (RuntimeError, TimeoutError) as error:
                result['startup'] = 'refused-before-bind' if 'exited before readiness' in str(error) else 'readiness-deadline'
                stderr = (work / (backend + '.stderr.log')).read_text() if (work / (backend + '.stderr.log')).is_file() else ''
                # Endpoint constructor cleans no state on failure; preserve the
                # refusal diagnostic but never copy host absolute paths public.
                line = next((line for line in stderr.splitlines() if line.startswith('server failed: ')), '')
                result['diagnostic'] = line
                if hasattr(server, 'process'):
                    result['exit'] = server.stop()
            if result['ready']:
                wait(lambda: any(row['method'] == 'POST' for row in lobby.records))
                if family.get('console'):
                    server.process.stdin.write(family['console']); server.process.stdin.flush()
                    prefix = family.get('consoleUntil', '[console] chat history=')
                    try:
                        wait(lambda: any(line.startswith(prefix) for line in server.lines))
                    except TimeoutError:
                        result['consoleError'] = 'required-output-timeout/prefix=' + prefix
                server.process.stdin.close()
                output = work / 'client.json'
                harness.run(['dotnet', CS, 'client', server.uri(), family['name'], output], timeout=15)
                connection = json.loads(output.read_text())
                result['connections'] = [connection]
                if family['name'] == 'update-staging':
                    wait(lambda: any(line.startswith('[update] staged ') for line in server.lines), seconds=8)
                server.stop(signal.SIGTERM)
                result['exit'] = server.process.returncode
                result['console'] = [line for line in server.lines if line.startswith(('usage: ', '[console]', '[player]', '[shutdown]', '[skills]', '[tickprof]', '[gcprof]', '[update]'))]
                wait(lambda: any(row['method'] == 'DELETE' for row in lobby.records))
        if backend == 'rust' and binary:
            result['rng'] = read_draws((work / 'rust.stderr.log').read_text())
        elif backend == 'csharp' and record and (work / 'rng.json').is_file():
            rng = json.loads((work / 'rng.json').read_text())
            result['rng'] = dict(total=rng['total'], draws=rng['draws'])
        if family['name'] == 'update-staging' and backend == 'csharp':
            root = CS.parent / 'autoupdate'
            for relative in ('pending.json', 'staged-manifest.json', 'staging/h69b-synthetic-update.txt'):
                if (root / relative).is_file():
                    result['staged'][relative] = (root / relative).read_bytes().hex()
    finally:
        if server is not None and server.process.poll() is None:
            server.stop()
        result['requests'] = list(lobby.records)
        result['feedRequests'] = list(feed.records)
        lobby.close(); feed.close()
    if backend == 'csharp':
        # Server-produced stream: CaptureStream writes every server->client
        # packet in the order the sending side handed it to the transport, so
        # it is independent of the per-peer writer's ordered/stream merge.
        capture = work / 'capture.bin'
        if not capture.is_file():
            raise ValueError('C# capture file missing: ' + capture.name)
        ship = result['connections'][0]['ship'] if result['connections'] else None
        result['produced'] = canonical_own_status_pose(produced_packets(capture.read_bytes()), ship)
    normalized = normalize(result)
    if 'produced' in normalized:
        # Bound the reference at the client's declared session end: the last
        # barrier reply (PING TimeClient=69001). The capture keeps writing
        # until SIGTERM, and the client exits at whatever point of a tick it
        # reads that reply, so the packets after it (teardown / the rest of the
        # tick) are wall-clock dependent. Families with no barrier fall back to
        # the produced prefix covering the received multiset.
        normalized['produced'] = produced_session(normalized['produced'],
            normalized['connections'][0]['packets'] if normalized['connections'] else [])
    (work / 'observation.json').write_bytes(encode(normalized))
    return normalized


BARRIER_SEQUENCE = 69001


def produced_session(produced, received):
    """The produced stream up to the client's final barrier reply."""
    for index in range(len(produced) - 1, -1, -1):
        raw = bytes.fromhex(produced[index])
        frames = list(messages(raw))
        if len(frames) == 1 and frames[0][2] == 35:
            offset, _, _ = frames[0]
            if int.from_bytes(raw[offset + 4:offset + 8], 'little') == BARRIER_SEQUENCE:
                return produced[:index + 1]
    return produced_window(produced, received)


def produced_window(produced, received):
    """The produced prefix that covers exactly the client's received packets."""
    needed = collections.Counter(received)
    seen = collections.Counter()
    for index, packet in enumerate(produced):
        seen[packet] += 1
        if not needed - seen:
            return produced[:index + 1]
    raise ValueError('produced stream does not cover the received transcript')


def produced_packets(data):
    """Parse a CaptureStream: 'S' = sent, 'R' = received; keep sent packets."""
    frames, offset = [], 0
    while offset + 5 <= len(data):
        direction = data[offset]
        length = int.from_bytes(data[offset + 1:offset + 5], 'little')
        if direction not in (0x53, 0x52) or offset + 5 + length > len(data):
            raise ValueError('capture frame envelope invalid at byte ' + str(offset))
        if direction == 0x53:
            frames.append(normalize_packet(data[offset + 5:offset + 5 + length].hex()))
        offset += 5 + length
    if offset != len(data):
        raise ValueError('capture trailing bytes after the last frame')
    return frames


def wire_view(value):
    """The cross-language view: the client-received transcript, no C# capture."""
    result = copy.deepcopy(value)
    result.pop('produced', None)
    return result


def comparison_view(value):
    """C# side of the finding: the produced send order, canonical pair order."""
    result = copy.deepcopy(value)
    produced = result.pop('produced', [])
    if result['connections']:
        connection = result['connections'][0]
        connection['packets'] = produced
        connection['receivedFmids'] = [m[2] for packet in produced
            for m in messages(bytes.fromhex(packet))]
    return result


def reference_view(value):
    """The deterministic C# reference: produced stream, no writer-merged order."""
    result = copy.deepcopy(value)
    produced = result.pop('produced', [])
    for connection in result['connections']:
        connection.pop('packets', None)
        connection.pop('receivedFmids', None)
    result['produced'] = produced
    return result


def brief_divergence(value):
    if not value:
        return None
    result = copy.deepcopy(value)
    for key in ('expected', 'actual'):
        if isinstance(result.get(key), str) and len(result[key]) > 160:
            result[key] = result[key][:160] + '...'
        elif isinstance(result.get(key), dict):
            original = result[key]
            result[key] = dict(objectKeys=sorted(original), **{name: original[name] for name in ('method', 'path', 'family', 'ship', 'error')
                if name in original and not isinstance(original[name], (dict, list))})
        elif isinstance(result.get(key), list):
            result[key] = dict(listLength=len(result[key]))
    return result


def channel_differences(csharp, rust):
    channels = {}
    for name in ('connections', 'requests', 'console', 'feedRequests', 'staged'):
        channels[name] = brief_divergence(difference(csharp[name], rust[name], name))
    channels['rngCounts'] = brief_divergence(difference(csharp['rng']['total'], rust['rng']['total'], 'rng.total'))
    return channels


def divergence_owner(family, found):
    if found and found.get('fmid') == 90:
        return 'RS-H69E'
    if found and found['field'].startswith('rng.draws.civ'):
        return 'RS-H52B'
    if family['name'] == 'docking-transit':
        return 'RS-H69F'
    return family['owner']


def sources():
    paths = [p for p in HERE.iterdir() if p.is_file() and p.suffix in ('.py', '.cs', '.csproj', '.md')]
    paths += list(FIXTURES.glob('*.json'))
    paths += [ROOT / 'tests/Allegiance.Server.Rust.Tests/integration_contracts.rs']
    return {str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest() for path in sorted(paths)}


def extra_draw_control(family, baseline, csharp):
    if difference(baseline['rng']['total'], csharp['rng']['total']):
        raise ValueError('extra-draw positive baseline lacks C# count equality')
    binary = build_observed(extra=True)
    mutant = observe(family, 'rust', binary=binary)
    found = first_divergence(csharp, mutant)
    expected = csharp['rng']['total']['mission']
    if found != dict(field='rng.total.mission', expected=expected, actual=expected + 1):
        raise ValueError('extra-draw control did not identify exactly one mission draw: ' + repr(found))
    left, right = copy.deepcopy(baseline), copy.deepcopy(mutant)
    left.pop('rng'); right.pop('rng')
    if difference(left, right):
        raise ValueError('extra-draw refusal control unexpectedly changed observable output')
    print(f'NEGATIVE_CONTROL extra-mission-draw caught family=logon-identity stream=mission expected={expected} actual={expected + 1} outgoing-bytes-identical=true', flush=True)
    return found


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write', action='store_true')
    parser.add_argument('--no-build', action='store_true')
    parser.add_argument('--family', action='append', help='development only; does not update references')
    parser.add_argument('--verify-findings', action='store_true', help='accepted for compatibility; the known-divergence inventory is the default contract')
    parser.add_argument('--require-parity', action='store_true', help='also fail on any finding (the end-state parity contract; findings.json must then be empty)')
    args = parser.parse_args()
    if args.write and args.family:
        parser.error('--family is development only; cannot write partial reference data')
    WORK.mkdir(parents=True, exist_ok=True)
    observed_binary = WORK / 'observed-main' if args.no_build else build()
    dotnet(CS, 'create-feed', WORK / 'feed', timeout=20)
    if args.write or not args.family:
        regenerate_world(args.write)
    spec = json.loads(SPEC.read_text())
    references, results, findings, errors = {}, {}, {}, []
    control_baseline = None
    control_csharp = None
    for family in spec['families']:
        name = family['name']
        if args.family and name not in args.family:
            continue
        print('FAMILY_START ' + name, flush=True)
        try:
            cs_obs = observe(family, 'csharp')
            rs_obs = observe(family, 'rust', binary=observed_binary)
            clean_obs = observe(family, 'rust')
            cs, rs, clean = comparison_view(cs_obs), wire_view(rs_obs), wire_view(clean_obs)
            # RS-F05 — the observed-vs-clean byte witness stays a printed
            # diagnostic: the instrumented copy logs at boot only, but the Rust
            # transport has the same two-lane merge as the C# side, so its
            # received order can differ by one stream frame between processes
            # (run 5 of five showed a 176/57 swap). It no longer gates equal or
            # the committed inventory; the RNG instrumentation itself is still
            # guarded by the compiled extra-mission-draw control.
            left, right = copy.deepcopy(rs), copy.deepcopy(clean)
            left.pop('rng'); right.pop('rng')
            witness = difference(left, right, 'observer-effect')
            references[name] = reference_view(cs_obs)
            if name == 'logon-identity':
                control_baseline = rs
                control_csharp = cs
            diff = first_divergence(cs, rs)
            results[name] = dict(equal=diff is None and connection_complete(cs) and connection_complete(rs),
                first=brief_divergence(diff), observerEffect=brief_divergence(witness),
                channels=channel_differences(cs, rs),
                missingOutput={backend: value['connections'][0]['error'] if value['connections'] else 'process-not-ready'
                    for backend, value in [('csharp', cs), ('rust', rs)]},
                draws={backend: value['rng']['total'] for backend, value in [('csharp', cs), ('rust', rs)]})
            if diff or not results[name]['equal']:
                findings[name] = dict(owner=divergence_owner(family, diff), familyOwner=family['owner'],
                    first=brief_divergence(diff),
                    csharpComplete=connection_complete(cs), rustComplete=connection_complete(rs),
                    requiredOutput=results[name]['missingOutput'], channels=results[name]['channels'])
            print('FAMILY_RESULT ' + name + ' ' + json.dumps(results[name], sort_keys=True), flush=True)
        except (RuntimeError, ValueError, TimeoutError, AssertionError) as error:
            errors.append(name + ': ' + str(error)[-1500:])
            print('FAMILY_ERROR ' + name + ' ' + str(error)[-500:], flush=True)
    (WORK / 'results.json').write_bytes(encode(results))
    (WORK / 'findings.json').write_bytes(encode(findings))
    (WORK / 'errors.json').write_bytes(encode(errors))
    if not args.family:
        if control_baseline is not None:
            extra_draw_control(spec['families'][0], control_baseline, control_csharp)
        golden = HERE / 'goldens/csharp.json.gz'
        known = HERE / 'findings.json'
        if args.write:
            golden.parent.mkdir(exist_ok=True)
            golden.write_bytes(gzip.compress(encode(references), mtime=0))
            known.write_bytes(encode(findings))
            (HERE / 'manifest.json').write_bytes(encode(sources()))
        else:
            if json.loads((HERE / 'manifest.json').read_text()) != sources():
                errors.append('owned integration source manifest differs')
            expected = json.loads(gzip.decompress(golden.read_bytes()))
            reference_drift = difference(expected, references, 'csharp-reference')
            if reference_drift:
                errors.append('persistent C# reference drift: ' + json.dumps(brief_divergence(reference_drift)))
            expected_findings = json.loads(known.read_text())
            if findings != expected_findings:
                errors.append('first-divergence inventory differs')
    for error in errors:
        print('INTEGRATION_ERROR ' + error, flush=True)
    equal = sum(value['equal'] for value in results.values())
    print(f'INTEGRATION_REPLAY families={len(results)}/12 equal={equal} findings={len(findings)} errors={len(errors)}', flush=True)
    # Default (gate) contract: every family runs, the C# reference and the
    # first-divergence inventory equal the committed goldens/findings.json, and
    # no harness error occurs. Known gaps stay visible and owned there; a new or
    # fixed divergence fails until findings.json is rewritten with --write.
    return int(bool(errors) or bool(findings) and (args.require_parity or bool(args.family)))


def connection_complete(value):
    return value['ready'] and len(value['connections']) == 1 and value['connections'][0]['error'] is None


if __name__ == '__main__':
    raise SystemExit(main())
