#!/usr/bin/env python3
"""RS-H69I continuation: production C# snapshots and compiled controls."""
import struct
import production_world as proof
import continuation_corpus
from harness import ROOT


def reachable(case, trace):
    if case == 'live-auto-long-travel':
        assert len(trace) == 400
        ship = lambda tick: next(s for s in trace[tick]['ships'] if s['id'] == 8096)
        assert ship(0)['station'] is None and ship(280)['position'] != ship(399)['position']
        return
    lander = next(s for s in trace[0]['ships'] if s['id'] == 900)
    restored = case.endswith(('-inside', '-reverse', '-launch', '-twocarriers'))
    assert (lander['fraction'] == 1065353216) == restored, (case, 'automatic relaunch not reached')
    if restored:
        assert lander['ammo'] > 2 and lander['fuel'] != struct.unpack('<I', struct.pack('<f', 5))[0]


def controls():
    from check import mutant, difference
    from harness import run, FIXTURES, HERE
    import gzip
    import json
    binary = mutant('continuation-carrier-bay-lost',
                    'dock::geometry::carrier_inside(',
                    'false && dock::geometry::carrier_inside(',
                    file_name='server/live/docking.rs', live_example=True)
    case = 'live-carrier-bay-inside'
    actual = json.loads(run([binary, FIXTURES / (case + '.json')], timeout=30))
    expected = json.loads(gzip.decompress((HERE / 'goldens' / (case + '.json.gz')).read_bytes()))
    diff = difference(expected, actual, 'world')
    assert diff and not diff.endswith('missing'), diff
    print(f'NEGATIVE_CONTROL continuation-carrier-bay-lost caught scenario={case} first_divergence={diff}', flush=True)
    binary = mutant('continuation-completed-goto-lost',
                    'receipt.npc.accepted = orders::slots::Command::default();',
                    '/* deliberate stale accepted goto at dock */',
                    file_name='server/live/session.rs', live_example=True)
    case = 'live-auto-long-travel'
    actual = json.loads(run([binary, FIXTURES / (case + '.json')], timeout=30))
    expected = json.loads(gzip.decompress((HERE / 'goldens' / (case + '.json.gz')).read_bytes()))
    diff = difference(expected, actual, 'world')
    assert diff and not diff.endswith('missing'), diff
    print(f'NEGATIVE_CONTROL continuation-completed-goto-lost caught scenario={case} first_divergence={diff}', flush=True)


if __name__ == '__main__':
    proof.CASES = tuple('live-carrier-bay-' + s for s in ('inside', 'outside', 'enemy', 'missing', 'reverse', 'far', 'launch', 'twocarriers')) + ('live-auto-long-travel',)
    proof.WORK = ROOT / '.scratch/rs-h69i/continuation-world'
    proof.reachable = reachable
    proof.controls = controls
    proof.PASS = 'PROCESS_CONTINUATION_WORLD_PASS'
    proof.main(continuation_corpus)
