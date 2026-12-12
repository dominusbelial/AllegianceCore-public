#!/usr/bin/env python3
"""H69F independent production-C# session/live scalar and callback comparison."""
import argparse
import fcntl
import gzip
import json
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run
from check import difference,mutant

CASES=('live-session-controls','live-session-native','live-session-reuse','live-session-eject','live-session-muzzle','live-session-target','live-session-gunner','live-session-sideout','live-session-bounds','live-session-teams','live-session-blast','live-session-crowding','live-session-relay','live-session-retired-credit','live-session-bonus','live-session-stale-team')
WORK=ROOT/'.scratch/rs-h69f/session-world'
def controls():
    cases=(
        ('session-dropped-ingress',"""        self.flight.message_in_packet(
            peer,
            message,
            &mut world.state.ships,
            &mut world.transit,
            &mut site,
            &mut context.scripted,
            &mut context.saved,
        );""","""        if fmid != 24 {
            self.flight.message_in_packet(peer, message, &mut world.state.ships,
                &mut world.transit, &mut site, &mut context.scripted, &mut context.saved);
        }""",'session.rs','live-session-controls','ships'),
        ('session-wire-rebind',"""        if world.resolve_entity(key).is_none() {
            return false;
        }""","""        if world.resolve_entity(key).is_none() {
            if let Some(actor)=world.state.actor(self.flight.actor(peer).unwrap().wire_id) {
                let index=self.flight.peer_index(peer).unwrap();
                self.flight.actors[index].ship=actor.identity;
            }
        }""",'session.rs','live-session-reuse','ships'),
        ('session-registry-counter','        let mut projection = Self::default();','        live.state.object_ids.set_counter(live.object_counter()+1);\n        let mut projection = Self::default();','registry.rs','live-session-reuse',''),
        ('session-live-wire-pose','        p.fuel = 1.0;','        p.fuel = 0.0;','projection.rs','live-session-controls','wire'),
        ('session-live-inventory','eq.hull.hull_id, &parts, false, false','eq.hull.hull_id, &[], false, false','session.rs','live-session-controls','loadouts'),
        ('session-registry-peer','entity.peer = Some(peer);','entity.peer = None;','registry.rs','live-session-controls','registry'),
        ('session-host-death','            self.host_death(target);','            let _ = target;','combat.rs','live-session-eject','aftermath'),
        ('session-pending-hit','(1, p.source_part, 0)','(1, -1, 0)','combat.rs','live-session-eject','killingHit'),
        ('session-muzzle','hull.length.value(), &frames','0.0, &frames','weapons.rs','live-session-muzzle',''),
        ('session-gunner','gunner: gunner.map(|g| g.equipment.kinematics.orientation),','gunner: None,','weapons.rs','live-session-gunner',''),
        ('session-target','target: target.map(|t| fire::AimTarget {','target: None::<&dock::Ship>.map(|t| fire::AimTarget {','weapons.rs','live-session-target',''),
        ('session-resume-owner','mission.owner_side = live.state.owner_side;','mission.owner_side = None;','../session_projection.rs','live-session-teams','teams.resumeOwner'),
        ('session-teams-owner','live.state.owner_side = snapshot.mission_owner_side;','live.state.owner_side = None;','teams.rs','live-session-teams','teams'),
        ('session-teams-side','ship.side = Some(row.side_id);','let _ = ship;','teams.rs','live-session-teams',''),
        ('session-blast-source','(4, part, kind)','(4, -1, 0)','combat.rs','live-session-blast','killingHit'),
        ('session-crowding-source','Some((8, -1, 0))','Some((0, -1, 0))','health.rs','live-session-crowding','killingHit'),
        ('session-hit-relay','self.events.victim_damage(&self.world, v, a, *amount, out);','let _ = (v,a,amount);','../output.rs','live-session-relay','hitRelay'),
        ('session-retired-credit','let Some(source) = state.retired_sources.get(&identity) else {','let Some(source) = None::<&RetiredSource> else {','death.rs','live-session-retired-credit','aftermath'),
        ('session-lost-experience','state.experience.insert(id, next.experience);','state.experience.insert(id, 0.0);','death.rs','live-session-bonus','killBonus'),
        ('session-frozen-blast-launcher','if d.kind == fire::DealerKind::Ship {','if false {','combat.rs','live-session-bonus','kills'),
        ('session-team-wire-rebind','live.state.ships.ship_mut(key.identity)','live.state.ship_mut(view.ship_id)','teams.rs','live-session-stale-team','teams'),
        ('session-output-wire-rebind','session.binding(peer.id)','None::<super::registry::Key>','projection.rs','live-session-stale-team','outputBindings'),
        ('session-side-out','cfg.lives = self.lives;','cfg.lives = 32767;','death.rs','live-session-sideout','aftermath'),
    )
    for name,old,new,file,case,field in cases:
        binary=mutant(name,old,new,file_name='server/live/'+file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and field in diff and not diff.endswith('missing'),(name,diff)
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)
def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--write',action='store_true')
    p.add_argument('--skip-controls',action='store_true',help='development only')
    args=p.parse_args()
    WORK.mkdir(parents=True,exist_ok=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','process_live_world'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    count=0
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for case in CASES:
            fixture=FIXTURES/(case+'.json')
            rust=json.loads(run([CRATE/'target/debug/examples/process_live_world',fixture],timeout=30))
            csharp=json.loads(run(['dotnet',CS,'live-world',fixture],timeout=30))
            for name,value in (('rust',rust),('csharp',csharp)):
                (WORK/(case+'.'+name+'.json')).write_text(json.dumps(value,indent=2)+'\n')
            diff=difference(csharp,rust,'world')
            assert diff is None,f'scenario={case} first_divergence={diff}'
            kinds={h['kind'] for t in csharp for h in t.get('killingHit',[])}
            required={'live-session-eject':{1,7},'live-session-blast':{4,7},'live-session-bounds':{6},'live-session-crowding':{8},'live-session-retired-credit':{1,7}}.get(case,set())
            assert required<=kinds,(case,'required lethal path absent',kinds)
            if case=='live-session-stale-team':assert csharp[-1]['outputBindings'][0]['ship'] is None and any(s['id']==900 and s['side']==0 for s in csharp[-1]['teams']['liveSides'])
            if case=='live-session-retired-credit':assert csharp[-1]['scores'][0]['kills']>0
            if case=='live-session-bonus':assert any(s['value']>0 for t in csharp for s in t['killBonus']) and csharp[-1]['scores'][0]['kills']>=2
            if case=='live-session-relay':assert any(t['hitRelay'] for t in csharp)
            if case=='live-session-sideout':assert any(not s['active'] for t in csharp for s in t['sideScores'])
            if case=='live-session-teams':
                assert {t['teams']['owner'] for t in csharp}=={0,1}
                assert len(csharp[-1]['teams']['ships'])==3
                assert csharp[0]['teams']['ships'][1]['side'] != csharp[-1]['teams']['ships'][1]['side']
            if case=='live-session-reuse':assert {r['kind'] for t in csharp for r in t['registry'] if r['wire']==900}>={0,2,6,8}
            encoded=(json.dumps(csharp,sort_keys=True,separators=(',',':'))+'\n').encode()
            golden=HERE/'goldens'/(case+'.json.gz')
            if args.write:
                pending=golden.with_name(golden.name+'.tmp')
                pending.write_bytes(gzip.compress(encoded,mtime=0));pending.replace(golden)
            else:assert gzip.decompress(golden.read_bytes())==encoded,f'{case}: persistent C# reference differs'
            count+=len(csharp)
            print(f'{case}: snapshots={len(csharp)} production-C# raw bits exact',flush=True)
    if not args.skip_controls:controls()
    print(f'PROCESS_SESSION_WORLD_PASS scenarios={len(CASES)} snapshots={count}',flush=True)
if __name__=='__main__':main()
