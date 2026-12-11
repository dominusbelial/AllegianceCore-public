#!/usr/bin/env python3
"""RS-H69I Started-side transition, compared to production C# dispatch."""
import production_world as proof
import continuation_corpus
from harness import ROOT


def reachable(case, trace):
    if '-pending' in case:
        assert trace[1]['teams']['ships'][0]['side'] == -2
        assert trace[-1]['teams']['ships'][0]['side'] == (-2 if case.endswith('-decline') else 1)
        return
    if case.endswith('-decline'):
        assert trace[0]['teams']['ships'][0]['side'] == 0
        return
    wire = 901 if case.endswith('-nonleader') else 900
    assert next(s for s in trace[0]['teams']['ships'] if s['ship'] == wire)['side'] == 1
    assert next(s for s in trace[0]['ships'] if s['id'] == wire)['station'] == 101
    if case.endswith('-return'):
        assert trace[-1]['teams']['ships'][0]['side'] == 0



def controls():
    import gzip
    import json
    from check import mutant, difference
    from harness import HERE, FIXTURES, run
    for name, old, new, case, file in (
        ('side-reset-lost', 'ship.equipment.parts.clear();', '/* deliberate lost side-reset inventory */', 'live-side-started-prices', 'side_change.rs'),
        ('side-refund-lost', 'self.state.economy.give_side_money(old_side, payday);', 'let _ = payday;', 'live-side-started-prices', 'side_change.rs'),
        ('side-dock-pose-lost', 'ship.position = home.position;', 'ship.position = Vector::ZERO;', 'live-side-started', 'side_change.rs'),
        ('side-snapshot-lost', 'packets.push(Packet::single(peer, world.cluster_info.clone()));', '/* deliberate missing CLUSTERINFO */', 'live-side-started', 'side_change.rs'),
        ('side-flag-lost', 'self.state.side_drop_flag(id, wire, now);', '/* deliberate lost flag departure */', 'live-side-started-flag', 'side_change.rs'),
        ('side-donors-lost', 'self.state.retarget_side_donors(id, old_side, successor);', 'let _ = successor;', 'live-side-started-donors', 'side_change.rs'),
        ('side-stage-lost', 'if matches!(before.stage, 1 | 2) {', 'if false {', 'live-side-started', 'teams.rs'),
    ):
        binary = mutant(name, old, new, file_name='server/live/' + file, live_example=True)
        actual = json.loads(run([binary, FIXTURES / (case + '.json')], timeout=30))
        expected = json.loads(gzip.decompress((HERE / 'goldens' / (case + '.json.gz')).read_bytes()))
        diff = difference(expected, actual, 'world')
        assert diff and not diff.endswith('missing'), (name, diff)
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}', flush=True)


if __name__ == '__main__':
    proof.CASES = ('live-side-started',) + tuple('live-side-started-' + s for s in ('prices', 'status', 'return', 'nonleader', 'decline', 'flag', 'donors', 'pending', 'pending-decline', 'crew', 'starting', 'outside-flag', 'outside-artifact'))
    proof.WORK = ROOT / '.scratch/rs-h69i/side-world'
    proof.reachable = reachable
    proof.controls = controls
    proof.PASS = 'PROCESS_SIDE_WORLD_PASS'
    proof.main(continuation_corpus)
