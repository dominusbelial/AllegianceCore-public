#!/usr/bin/env python3
"""H55 travel on the production graph, exact C# state and wire bits."""
import production_world as proof
import travel_corpus
from harness import ROOT


def reachable(case,trace):
    if case.endswith('-chase'):
        assert trace[0]['travelState'][0]['goto']['cluster']==1
        assert any(next(s for s in t['ships'] if s['id']==900)['sector']==1 for t in trace)
    elif case.endswith('-far'):
        assert trace[0]['automationState'][0]['attack'] is None
    else:
        assert any(t['automationState'][0]['attack']==903 for t in trace)


def controls():
    import gzip,json
    from check import mutant,difference
    from harness import run,HERE,FIXTURES
    for name,old,new,case,file in (
        ('travel-lost','self.wingman_travel(index, e.time, &transit.warps);','/* deliberate missing travel */','live-travel-chase','navigation.rs'),
        ('travel-priority-lost','let result = wingman::travel_tick(','let priority = None; let result = wingman::travel_tick(','live-travel-priority-accept','ai.rs'),
    ):
        binary=mutant(name,old,new,file_name='server/live/'+file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and not diff.endswith('missing'),(name,diff)
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)


if __name__=='__main__':
    proof.CASES=tuple('live-travel-'+s for s in ('chase','far','priority-accept','priority-interrupt'))
    proof.WORK=ROOT/'.scratch/rs-h69i/travel-world'
    proof.reachable=reachable
    proof.controls=controls
    proof.PASS='PROCESS_TRAVEL_WORLD_PASS'
    proof.main(travel_corpus)
