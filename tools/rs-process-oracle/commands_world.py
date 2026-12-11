#!/usr/bin/env python3
"""H56 command families on the real live graph, compared to production C#."""
import production_world as proof
import commands_corpus
from harness import ROOT


def reachable(case,trace):
    import struct
    index=1 if case.endswith(('-missile','-mine','-probe','-chaff')) else 0
    packets=[p for p in trace[index]['commandPackets'] if struct.unpack_from('<H',bytes.fromhex(p['hex']),2)[0]==177]
    if case.endswith(('-flying','-no-cluster')):
        assert not packets
        return
    assert len(packets)==1 and packets[0]['peer']==41
    message=bytes.fromhex(packets[0]['hex'])
    assert struct.unpack_from('<H',message,2)[0]==177
    expected=case.rsplit('-',1)[-1] in ('ship','seen','station','rock','warp','treasure','mine','probe')
    if case.endswith(('-missile','-chaff')):
        # C# does not populate these models' side-seen bits in the sector
        # visibility sweep. They exist, but the view must keep the position off.
        field='missiles' if case.endswith('-missile') else 'chaff'
        assert trace[0]['launcherResults']==[True] and trace[0][field][0]['id']==7000
    if case.endswith(('-wrong-cluster','-missing-cluster')):expected=False
    assert bool(message[18])==expected,(case,'target visibility not reached')


def controls():
    import gzip,json
    from check import mutant,difference
    from harness import run,HERE,FIXTURES
    for name,old,new,case,file in (
        ('command-view-lost','facts.target(self.treasure.as_ref()?.actors, _world, _viewer, _kind, _id)','None','live-command-view-ship','session.rs'),
        ('command-dock-observer-lost','ship_id: wire,\n                sdr: 3,','ship_id: wire,\n                sdr: 2,','live-command-view-flying','docking.rs'),
        ('command-hidden-view-lost','seen: self.visibility[visibility].seen_by_side(side),','seen: true,','live-command-view-missile','commands.rs'),
    ):
        binary=mutant(name,old,new,file_name='server/live/'+file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and not diff.endswith('missing'),(name,diff)
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)


if __name__=='__main__':
    proof.CASES=tuple('live-command-view-'+s for s in ('ship','enemy-seen','enemy-hidden','station','station-hidden','rock','warp','treasure','unknown','wrong-cluster','no-cluster','missing-cluster','flying','missile','mine','probe','chaff'))
    proof.WORK=ROOT/'.scratch/rs-h69i/commands-world'
    proof.reachable=reachable
    proof.controls=controls
    proof.PASS='PROCESS_COMMANDS_WORLD_PASS'
    proof.main(commands_corpus)
