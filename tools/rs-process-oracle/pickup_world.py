#!/usr/bin/env python3
"""H56 pickup admission and H46/H43 intercept/rescue composition, exact C#."""
import production_world as proof
import pickup_corpus
from harness import ROOT


def reachable(case,trace):
    target=lambda row: next(s['target'] for s in row['pickupState'] if s['ship']==901)
    suffix=case.removeprefix('live-pickup-')
    if suffix in ('enemy','notpod','remote','docked','norescue'):
        assert all(target(row) is None for row in trace),(case,'refusal/invalid target not reached')
    else:
        assert target(trace[0])==900,(case,'real pickup not admitted')
    if suffix in ('basic','moving','native','repeat'):
        assert target(trace[-1]) is None
        assert next(s for s in trace[-1]['ships'] if s['id']==900)['station']==100,(case,'real H43 rescue missing')
    if suffix=='peer':
        assert next(s for s in trace[-1]['ships'] if s['id']==900)['station']==100
        assert next(s for s in trace[-1]['scores'] if s['peer']==42)['rescues']==1
        assert {p['peer'] for p in trace[0]['commandPackets']}=={41,42}
    if suffix=='player':
        assert target(trace[-1])==900
        assert any(p['peer']==42 for p in trace[0]['commandPackets']),'queued player reply missing'
    if suffix in ('priority','native-remote'):
        assert target(trace[-1])==900,'higher-priority goto must preserve pending remote pickup'
        assert next(s for s in trace[-1]['ships'] if s['id']==900)['sector']==1


def controls():
    import gzip,json
    from check import mutant,difference
    from harness import run,HERE,FIXTURES
    for name,old,new,case,file in (
        ('pickup-admission-lost','if request.command_id as i16 != orders::slots::PICKUP {','if true {','basic','session.rs'),
        ('pickup-fast-lost','goal.brake_start,\n                        false,','goal.brake_start,\n                        true,','basic','navigation.rs'),
        ('pickup-clear-lost','pod.sector == ship.sector','true','remote','navigation.rs'),
        ('pickup-native-enter-lost','objective: native::Objective::Enter,','objective: native::Objective::Goto,','native','navigation.rs'),
        ('pickup-notice-lost','owner.perform_rescue(0, 1);','let _ = &mut owner;','basic','docking.rs'),
        ('pickup-score-lost','host.scores.insert(peer.conn, owner.scores[i]);','let _ = (peer.conn, owner.scores[i]);','peer','docking.rs'),
        ('pickup-priority-lost','let pickup = if target.is_none()','let pickup = if true','priority','navigation.rs'),
    ):
        case='live-pickup-'+case
        binary=mutant(name,old,new,file_name='server/live/'+file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and not diff.endswith('missing'),(name,diff)
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)


if __name__=='__main__':
    proof.CASES=tuple('live-pickup-'+s for s in pickup_corpus.CASES)
    proof.WORK=ROOT/'.scratch/rs-h69i/pickup-world'
    proof.reachable=reachable
    proof.controls=controls
    proof.PASS='PROCESS_PICKUP_WORLD_PASS'
    proof.main(pickup_corpus)
