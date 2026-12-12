#!/usr/bin/env python3
"""RS-F07/RS-F11 exact dispatch scenarios and compiled rejection controls.

Uses the H69B authored clients and RNG observer with a symmetric, explicit
session window: every frame through the final PING 69001, inclusive. Raw wire
order is separately checked before H69B's own-status/pose normalization. This
new scenario does not change that oracle or its acceptance/inventory contract.
"""
from __future__ import annotations
import argparse
import copy
import importlib.util
import json
from pathlib import Path
import shutil
import sys

ROOT = Path(__file__).resolve().parents[2]
INTEGRATION = ROOT / 'tools/rs-integration-oracle'
sys.path.insert(0, str(INTEGRATION))
spec = importlib.util.spec_from_file_location('dispatch_integration', INTEGRATION / 'check.py')
replay = importlib.util.module_from_spec(spec)
spec.loader.exec_module(replay)
WORK = ROOT / '.scratch/rs-f07/dispatch'


def current_own_pairs(connection):
    # Same adjacent-pair rule, following JOINED_MISSION identities in the
    # transcript. A rotated ship is a new own ship, never another player's.
    packets = list(connection['packets'])
    own = connection['ship']
    for i, encoded in enumerate(packets):
        raw = bytes.fromhex(encoded)
        for offset, size, fmid in replay.messages(raw):
            if fmid == 95 and size == 20:
                own = int.from_bytes(raw[offset+4:offset+6], 'little', signed=True)
        if i + 1 < len(packets):
            packets[i:i+2] = replay.canonical_own_status_pose(packets[i:i+2], own)
    connection['packets'] = packets
    connection['receivedFmids'] = [fmid for packet in packets
        for _, _, fmid in replay.messages(bytes.fromhex(packet))]


def bounded(value):
    """Apply the same declared end to both full observed transcripts."""
    result = copy.deepcopy(value)
    if not result['ready'] or not result['connections']:
        return result
    connection = result['connections'][0]
    if connection['error'] is not None:
        return result
    for i, packet in enumerate(connection['packets']):
        raw = bytes.fromhex(packet)
        if any(fmid == 35 and int.from_bytes(raw[offset+4:offset+8], 'little') == 69001
               for offset, _, fmid in replay.messages(raw)):
            connection['packets'] = connection['packets'][:i+1]
            current_own_pairs(connection)
            return result
    raise AssertionError('complete scenario lacks its final barrier')


def raw_join_order(observation):
    connection = observation['connections'][0]
    raw = json.loads((Path(observation['_directory']) / 'client.json').read_text())['packets']
    ship = connection['ship']
    statuses, poses = [], []
    for index, encoded in enumerate(raw):
        packet = bytes.fromhex(encoded)
        for offset, size, fmid in replay.messages(packet):
            if fmid == 90 and int.from_bytes(packet[offset+4:offset+6], 'little', signed=True) == ship:
                statuses.append(index)
            if fmid == 78 and int.from_bytes(packet[offset+6:offset+8], 'little', signed=True) == ship:
                poses.append(index)
    return len(statuses) >= 2 and poses and statuses[1] < poses[0]


def observe(family, binary=None):
    result = replay.observe(family, 'rust', binary=binary)
    result['_directory'] = str(replay.OBSERVATIONS / family['name'] / ('rust-observed' if binary else 'rust'))
    return result


def view(observation):
    result = copy.deepcopy(observation)
    result.pop('_directory', None)
    return bounded(replay.wire_view(result))


def mutant(name, path, old, new):
    crate = replay.prepare()
    replace_once(crate / 'src' / path, old, new)
    replay.harness.run(['cargo', 'build', '--manifest-path', crate / 'Cargo.toml', '--target-dir',
        replay.WORK/'observed-crate/target', '--locked', '--bin', 'allegiance-server'], timeout=600)
    dest = WORK / name
    shutil.copyfile(replay.WORK/'observed-crate/target/debug/allegiance-server', dest)
    dest.chmod(0o755)
    return dest


def replace_once(path, old, new):
    source = path.read_text()
    assert source.count(old) == 1, f'{path.name}: expected one mutation site'
    path.write_text(source.replace(old, new))


def rust_test_control(label, path, old, new, test):
    crate = replay.prepare()
    replace_once(crate / 'src' / path, old, new)
    tests = crate/'tests'
    tests.mkdir(exist_ok=True)
    shutil.copyfile(ROOT/'tests/Allegiance.Server.Rust.Tests/process_dispatch.rs', tests/'process_dispatch.rs')
    fixture_root = crate.parent.parent/'tests/Allegiance.Server.Rust.Tests/fixtures/process'
    fixture_root.parent.mkdir(parents=True, exist_ok=True)
    if not fixture_root.exists():
        fixture_root.symlink_to(ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/process', target_is_directory=True)
    manifest = crate/'Cargo.toml'
    manifest.write_text(manifest.read_text() + '\n[[test]]\nname = "process_dispatch"\npath = "tests/process_dispatch.rs"\n')
    try:
        replay.harness.run(['cargo', 'test', '--manifest-path', manifest, '--target-dir',
            replay.WORK/'observed-crate/target', '--locked', '--test', 'process_dispatch', test,
            '--', '--exact'], timeout=600)
    except RuntimeError as error:
        assert 'test result: FAILED' in str(error) and test in str(error), 'control failed outside its assertion: ' + str(error)
        (WORK/(label+'.log')).write_text(str(error)+'\n')
    else:
        raise AssertionError(label + ' survived')
    print(f'NEGATIVE_CONTROL {label} caught test={test} field=assertion', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--no-controls', action='store_true')
    parser.add_argument('--write', action='store_true', help='refresh this oracle\'s private source receipt after the new scenario passes')
    args = parser.parse_args()
    if args.write and args.no_controls:
        parser.error('--write requires every compiled control')
    WORK.mkdir(parents=True, exist_ok=True)
    # This new scenario owns its disposable build. It must not overwrite the
    # existing integration oracle's observed crate or binary during a replay.
    replay.WORK = WORK/'build'
    replay.WORK.mkdir(parents=True, exist_ok=True)
    replay.prepare.__globals__['WORK'] = replay.WORK
    replay.OBSERVATIONS = WORK/'observations'
    binary = replay.build()
    families = {f['name']: f for f in json.loads(replay.SPEC.read_text())['families']}
    # The standard integration fixture freezes the process at rotation, before
    # its client can send the final barrier. This new complete-session scenario
    # uses the existing fixture switch on both production backends.
    families['matchplay-rotation'] = copy.deepcopy(families['matchplay-rotation'])
    families['matchplay-rotation'].setdefault('overrides', {})['freezeAfterRotation'] = False
    names = ('visibility-broadcast', 'join-team', 'social-chat', 'docking-transit',
             'economy-production', 'metrics-output', 'matchplay-rotation',
             'admin-console', 'flight-motion', 'fire-combat')
    expected, actual = {}, {}
    failures = []
    for name in names:
        family = families[name]
        cs = replay.comparison_view(replay.observe(family, 'csharp'))
        rs = observe(family, binary)
        expected[name], actual[name] = bounded(cs), view(rs)
        diff = replay.first_divergence(expected[name], actual[name])
        complete = replay.connection_complete(expected[name]) and replay.connection_complete(actual[name])
        if diff or not complete:
            failures.append(name)
        print('DISPATCH_SCENARIO ' + name + ' ' + json.dumps(dict(equal=diff is None and complete,
            first=replay.brief_divergence(diff), complete=complete)), flush=True)
        if name == 'visibility-broadcast':
            assert raw_join_order(rs), 'raw wire join status must precede its first own pose'
            print('RAW_WIRE_ORDER status-then-pose pass (without normalization)', flush=True)
    (WORK/'scenarios.json').write_text(json.dumps(dict(expected=expected, actual=actual),sort_keys=True)+'\n')
    assert not failures, 'dispatch baseline unequal: ' + ', '.join(failures)
    if not args.no_controls:
        controls = [
            ('missing-own-status', 'visibility-broadcast', 'server/output.rs',
             'self.out.offer(peer, bytes, key, guaranteed);\n                        self.flush_pose();',
             'self.flush_pose(); // deliberate missing broadcast status'),
            ('wrong-raw-order', 'visibility-broadcast', 'server/process.rs',
             'self.emissions.native_own_status_order();',
             'self.emissions.native_own_status_order();\n'
             '        for i in 1..self.emissions.0.len() {\n'
             '            let a = &self.emissions.0[i-1]; let b = &self.emissions.0[i];\n'
             '            if a.peer == b.peer && a.bytes.get(2..4) == Some(&90u16.to_le_bytes())\n'
             '                && b.bytes.get(2..4) == Some(&78u16.to_le_bytes())\n'
             '                && a.bytes.get(4..6) == b.bytes.get(6..8) {\n'
             '                self.emissions.0.swap(i-1, i); break;\n'
             '            }\n'
             '        }'),
            ('missing-ready', 'join-team', 'server/process.rs', '45 | 47 | 157', '47 | 157'),
            ('missing-chat', 'social-chat', 'server/process.rs',
             '23 if self.social.is_some() => self.chat', '2300 if self.social.is_some() => self.chat'),
            ('missing-undock', 'docking-transit', 'server/live/session.rs', 'if fmid == 48 {', 'if fmid == 4800 {'),
            ('missing-donation', 'economy-production', 'server/live/session.rs', 'if fmid == 67 {', 'if fmid == 6700 {'),
            ('missing-skills', 'metrics-output', 'server/process.rs',
             '.map(|w| w.live.state.skills.snapshot())', '.filter(|_| false).map(|w| w.live.state.skills.snapshot())'),
            ('scaled-map-seed', 'matchplay-rotation', 'server/world.rs',
             'None => random.next_i32(),', 'None => random.next_max(i32::MAX).unwrap(),'),
            ('late-gunfire-tick', 'fire-combat', 'server/process.rs',
             'tick.saturating_sub(1),', 'tick,'),
        ]
        for label, name, path, old, new in controls:
            mutated = mutant(label, path, old, new)
            observation = observe(families[name], mutated)
            if label == 'wrong-raw-order':
                assert not raw_join_order(observation), 'raw order mutant survived'
                assert replay.first_divergence(expected[name], view(observation)) is None, 'order control changed more than the canonical pair'
                field = 'raw-wire.status-before-pose'
            else:
                diff = replay.first_divergence(expected[name], view(observation))
                assert diff or not replay.connection_complete(view(observation)), label + ' survived'
                field = diff['field'] if diff else 'required-output'
            print(f'NEGATIVE_CONTROL {label} caught family={name} field={field}', flush=True)
        rust_test_control('missing-ripcord', 'server/live/session.rs',
            'let is_ripcord_request = fmid == 184;', 'let is_ripcord_request = false;',
            'docked_launch_and_ripcord_cancel_share_the_ordered_ingress_packet')
        rust_test_control('scaled-kernel-map-seed', 'rules/rotation/world.rs',
            'None => self.mission_rng.next_i32(),', 'None => self.mission_rng.next_max(i32::MAX).unwrap(),',
            'successor_fixed_map_seed_is_raw_next_in_both_builders')
        rust_test_control('dead-hull-station', 'server/live/production.rs',
            '.filter(|m| m.live && m.side == Some(side))', '.filter(|m| m.side == Some(side))',
            'destroyed_stations_cannot_enable_hull_investment')
    import dispatch_order
    dispatch_order.check(write=args.write, controls=not args.no_controls)
    # Source receipts cover only the existing process oracle's private files.
    receipt_spec = importlib.util.spec_from_file_location('dispatch_process_receipt', Path(__file__).with_name('check.py'))
    receipt = importlib.util.module_from_spec(receipt_spec)
    receipt_spec.loader.exec_module(receipt)
    if args.write:
        (receipt.HERE/'manifest.json').write_text(json.dumps(receipt.owned(), indent=2)+'\n')
        print('DISPATCH_MANIFEST_REFRESH private-source-receipt; existing goldens untouched', flush=True)
    else:
        assert json.loads((receipt.HERE/'manifest.json').read_text()) == receipt.owned(), 'private process source receipt drift'
    print('DISPATCH_PARITY_PASS scenarios=17 raw-order=exact controls=' + ('0' if args.no_controls else '19'), flush=True)


if __name__ == '__main__':
    main()
