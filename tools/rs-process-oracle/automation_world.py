#!/usr/bin/env python3
"""H69H actual host NPC launch phase, independent C# snapshots and controls."""
import gzip
import json
import production_world as proof
from check import mutant,difference
from harness import ROOT,HERE,FIXTURES,run
import automation_corpus

def reachable(case,trace):
    if '-wingman' in case:
        assert any(t['projectiles'] for t in trace)
        expected=903 if case.endswith('-nearest') else 902
        assert trace[0]['automationState'][0]['attack']==expected
        assert trace[0]['automationPackets'][0]['peer']==41
        if case.endswith('-retired'):
            # Sector.Terminate removes membership without nulling Sector on
            # the still-referenced object (C# Sector.cs:605-626).
            assert trace[-1]['automationState'][0]['attack']==902
        else:assert any(s['fraction'] < 1065353216 for t in trace for s in t['ships'] if s['id']==expected)
        if case.endswith(('-wingman','-wingman-name')):
            assert all(s['id']!=902 for s in trace[-1]['ships'])
            assert trace[-1]['automationState'][0]['attack'] is None
        return
    if '-order-' in case:
        station=next(s for s in trace[0]['ships'] if s['id']==8096)['station']
        if case.endswith('-launch'):assert station is None
        else:assert station==100
        if not case.endswith('-enemy'):assert trace[0]['automationPackets']
        return
    npc=lambda tick:next(s for s in trace[tick]['ships'] if s['id']==8096)
    assert all(next(s for s in t['ships'] if s['id']==900)['station']==100 for t in trace)
    if case.endswith('-stay'):assert all(next(s for s in t['ships'] if s['id']==8096)['station']==100 for t in trace)
    elif case.endswith(('-goto','-build')):assert npc(0)['station'] is None
    else:assert npc(198)['station']==100 and npc(199)['station'] is None
    if not case.endswith(('-goto','-build')):
        assert next(s for s in trace[-1]['ships'] if s['id']==8097)['station'] is None

def controls():
    for name,old,new,case,file in (
        ('auto-launch-lost','ships.undock(id, None, now, speed, rng, site);','let _ = (id,now,speed,rng,site);','live-auto-cooldown','session.rs'),
        ('auto-launch-stay-lost','receipt.is_some_and(|a| a.npc.stay_docked)','false','live-auto-stay','session.rs'),
        ('auto-launch-player','ship.pilot_type >= 10','false','live-auto-cooldown','session.rs'),
        ('auto-wingman-selection-lost','self.wingman_default(index);','let _ = index;','live-auto-wingman','economy.rs'),
        ('auto-wingman-aim-lost','self.wingman_plot(index, e, &scratch.obstacles, before);','let _ = before;','live-auto-wingman','navigation.rs'),
        ('auto-wingman-nearest-lost','if d < distance {','if best.is_none() {','live-auto-wingman-nearest','ai.rs'),
        ('auto-wingman-reference-lost','self.state.retain_ai_target(index);','let _ = index;','live-auto-wingman-retired','ships.rs'),
        ('auto-wingman-death-reference-lost','self.retain_ai_target(index);','let _ = index;','live-auto-wingman','combat.rs'),
        ('auto-wingman-chat-lost','self.side_send(own.side.unwrap(), &encoded);\n    }\n    pub(super) fn wingman_plot(','let _ = encoded;\n    }\n    pub(super) fn wingman_plot(','live-auto-wingman','ai.rs'),
        ('auto-wingman-encoding-lost','let text = format!("Attacking {}", self.actor_name(id));','let text = format!("Attacking {}", self.actor_name(id)).replace(\'é\', "?");','live-auto-wingman-name','ai.rs'),
        ('auto-order-launch-lost','|ships, rng, site| ships.undock(id, None, now, speed, rng, site)','|ships, rng, site| { let _ = (id, now, speed, rng, site); }','live-auto-order-launch','session.rs'),
        ('auto-order-stay-lost','self.flight.message_in_packet(','if fmid == 93 { return false; }\n        self.flight.message_in_packet(','live-auto-order-stay','session.rs'),
    ):
        binary=mutant(name,old,new,file_name='server/live/'+file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and not diff.endswith('missing'),(name,diff)
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)

if __name__=='__main__':
    proof.CASES=tuple('live-auto-'+s for s in ('cooldown','stay','goto','build','mine','wingman','wingman-name','wingman-nearest','wingman-retired','order-stay','order-launch','order-enemy'))
    proof.WORK=ROOT/'.scratch/rs-h69h/automation-world'
    proof.reachable=reachable
    proof.controls=controls
    proof.PASS='PROCESS_AUTOMATION_WORLD_PASS'
    proof.main(automation_corpus)
