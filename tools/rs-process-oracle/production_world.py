#!/usr/bin/env python3
"""H69H production-C# NPC production composition, exact snapshots and bytes."""
import argparse
import fcntl
import gzip
import json
import struct
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run
from check import difference,mutant

CASES=('live-production-wingman','live-production-builder','live-production-layer','live-production-inactive','live-production-wrap','live-production-wave','live-production-effects-loss','live-production-audience','live-production-stations','live-production-npc-upgrade','live-production-npc-parts','live-production-npc-dock','live-production-boot','live-production-build-upgrade',
       'live-production-peer-donate','live-production-peer-donate-refund','live-production-peer-donate-funds','live-production-peer-donate-negative','live-production-peer-donate-unknown','live-production-lost-home')
WORK=ROOT/'.scratch/rs-h69h/production-world'
PASS='PROCESS_PRODUCTION_WORLD_PASS'

def reachable(case,trace):
    count=len(trace[-1]['production'])
    expected=0 if case.endswith(('-inactive','-effects-loss','-stations','-donate-funds','-donate-negative','-donate-unknown')) else 66 if case.endswith('-wave') else 3 if case.endswith('-boot') else 1
    assert count==expected,(case,'actual production count',count,expected)
    if case.endswith('-builder'):assert trace[-1]['production'][0]['waits'] and trace[-1]['production'][0]['builder']==1
    if case.endswith('-lost-home'):
        assert all(s['id']!=100 for s in trace[-1]['stations'])
        wire=trace[-1]['production'][0]['ship']
        position=next(s for s in trace[-1]['ships'] if s['id']==wire)['position'][0]
        assert struct.unpack('<f',struct.pack('<I',position))[0]>19000
    if case.endswith('-wrap'):assert trace[-1]['production'][0]['ship']==1
    if case.endswith('-audience'):
        assert len({p['peer'] for t in trace for p in t['productionPackets'] if struct.unpack_from('<H',bytes.fromhex(p['hex']),2)[0]==65})==24
        assert len({p['peer'] for t in trace for p in t['productionPackets'] if struct.unpack_from('<H',bytes.fromhex(p['hex']),2)[0]==10})==25
    if case.endswith('-stations'):assert sum(s['side']==0 and s['type']==2 for s in trace[-1]['stations'])==20
    if case.endswith(('-npc-upgrade','-npc-dock')):assert trace[-1]['productionJoin'][0]['hull']==2
    if case.endswith('-npc-parts'):assert struct.unpack_from('<h',bytes.fromhex(trace[-1]['loadouts'][0]),11)[0]==109
    if case.endswith('-build-upgrade'):assert trace[0]['productionJoin'][0]['hull']==0 and trace[-1]['productionJoin'][0]['hull']==2
    if case.endswith(('-peer-donate','-donate-refund')):assert trace[0]['ships'][0]['wallet']==90

def controls():
    cases=(
        ('production-record-lost','pending.extend_from_slice(&records[..*count]);','let _ = records;','production.rs','live-production-wingman',''),
        ('production-object-sequence','let wire = self.server_ship_ids.allocate();','let wire = self.object_ids.allocate();','production.rs','live-production-wingman',''),
        ('production-preferred-lost','for part in hull.preferred_parts_types {','for part in [] {','production.rs','live-production-wingman',''),
        ('production-publication-lost','for message in messages {','for message in messages.into_iter().take(0) {','production.rs','live-production-audience','productionPackets'),
        ('production-upgrade-lost','let next = engine.station_successor_view(id, &dev).id;','let next = id;','production.rs','live-production-stations','stations'),
        ('production-announcement-lost','self.mission_send(&info);','let _ = info;','production.rs','live-production-wingman','productionPackets'),
        ('production-join-lost','world.npcs.extend(views);','let _ = views;','../session_projection.rs','live-production-builder','productionJoin'),
        ('production-eager-npc-lost','self.upgrade_docked_npcs(side, mission.last_update);','let _ = (side,mission.last_update);','production.rs','live-production-npc-upgrade',''),
        ('production-dock-npc-lost','world.ship(ship).filter(|s| s.pilot_type < 10)','world.ship(ship).filter(|_| false)','docking.rs','live-production-npc-dock',''),
        ('production-build-npc-lost','for ship in ships {','for ship in ships.into_iter().take(0) {','economy.rs','live-production-build-upgrade',''),
        ('production-peer-investment-lost','engine.bucket_donate(0, request.i_bucket, request.money_given);','let _ = request;','production.rs','live-production-peer-donate',''),
        ('production-dead-home','s.sector == home && s.side == spawn.side && !s.dead','s.sector == home && s.side == spawn.side','production.rs','live-production-lost-home',''),
    )
    for name,old,new,file,case,field in cases:
        binary=mutant(name,old,new,file_name='server/live/'+file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and field in diff and not diff.endswith('missing'),(name,diff)
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)

def main(corpus=None):
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--skip-controls',action='store_true',help='development only')
    args=parser.parse_args()
    if args.write:
        import production_corpus
        (corpus or production_corpus).write()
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
            reachable(case,csharp)
            encoded=(json.dumps(csharp,sort_keys=True,separators=(',',':'))+'\n').encode()
            golden=HERE/'goldens'/(case+'.json.gz')
            if args.write:golden.write_bytes(gzip.compress(encoded,mtime=0))
            else:assert gzip.decompress(golden.read_bytes())==encoded,f'{case}: persistent C# reference differs'
            count+=len(csharp)
            print(f'{case}: snapshots={len(csharp)} production-C# raw bits and packet bytes exact',flush=True)
    if not args.skip_controls:controls()
    print(f'{PASS} scenarios={len(CASES)} snapshots={count}',flush=True)

if __name__=='__main__':main()
