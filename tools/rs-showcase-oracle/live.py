"""H58 production policy -> existing independent H52A/H52B drivers.

All active ticks and paused observations feed the H52A real ranking/result
path. The observed winner/time feed the H52B real next-world build/migration.
No full ship physics, research commander, socket IO or bot battle is claimed.
"""
import copy
import importlib.util
import json
import struct
import check

def load(name,path):
    spec=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
def compose(tape,rows,write=False):
    started=check.clock()
    root=check.ROOT;crate=check.CRATE
    match=root/'tools/rs-match-oracle';rotation=root/'tools/rs-rotation-oracle'
    for directory,example in [(match,'match_oracle'),(rotation,'rotation_oracle')]:
        check.run('dotnet','build',directory/(directory.name+'.csproj'),'-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false')
        check.run('cargo','build','--manifest-path',crate/'Cargo.toml','--locked','--example',example)
    corpus=load('h58_match_corpus',match/'corpus.py')
    d=lambda x:struct.pack('>d',x).hex()
    steps=[]
    for row in rows:
        steps.append(dict(mode='countdown',now=d(row['now']),deadline=row['stage']==3,
            sides=[dict(id=s['id'],Kills=s['kills'],Deaths=s['deaths'],Active=s['active'])for s in row['sides']]))
    case=corpus.case('h58-live-ranking',steps,dict(stage=2,now=d(0),countdownStart=d(0),
        goals={'TeamKills':32767},policy={'showcase':True}),roster=[dict(connection=700+i,name='Pilot '+str(i),side=i)for i in range(3)])
    # No natural countdown: H58's real finale supplies the forced boundary.
    path=check.SCRATCH/'live-match.json';check.save(path,dict(cases=[case]))
    expected=check.run('dotnet',match/'bin/Release/net10.0/rs-match-oracle.dll',path)
    actual=check.run(crate/'target/debug/examples/match_oracle',path)
    assert expected==actual,'H58 -> H52A production state/packet divergence'
    results={int(p[1]):p for p in (line.split('|')for line in expected.decode().splitlines())if p[2]=='result'}
    for index,row in enumerate(rows):
        result=results[index+1] # first H52A step is its boundary unlist operation
        assert int(result[3])==row['stage'],f'H52A stage drift at H58 step {index}'
        if row['stage']==3:assert int(result[4])==row['winner'],f'H52A winner drift at H58 step {index}'
    first=next(r for r in rows if r['stage']==3)
    scenario=dict(serverSeed=58,packetIds=[14,35,37,45,46,121,123],
        games=[dict(name='H58 successor',map='XXV_simple.igc',mapGen=dict(type='SingleRing',seed=58,playerSectorTreasures=0,neutralSectorTreasures=0),teams=3,civIds=[1,3,1],sideNames=['Side 0','Side 1','Side 2'],civSeed=580,autoRestart=True,goals=dict(kills=32767))],
        autoNextMatch=dict(enabled=True,intermissionSeconds=1),
        peers=[dict(peer=700+i,name='Pilot '+str(i),side=i,game=0)for i in range(3)],latches=[],steps=[dict(op='snapshot')])
    rp=check.SCRATCH/'live-rotation.json';check.save(rp,scenario)
    cs=rotation/'bin/Release/net10.0/rs-rotation-oracle.dll'
    initial=json.loads(check.run('dotnet',cs,'diff',rp))[0]['state']
    gp=check.GOLDENS/'live-rotation-initial.json'
    if write:check.save(gp,initial)
    assert gp.exists() and json.loads(gp.read_text())==initial,'live H52B initial world drift'
    scenario['initial']=json.loads(gp.read_text())
    now_ms=round(first['now']*1000)
    scenario['steps']=[dict(op='gameover',game=0,nowMs=now_ms,winner=first['winner'],reason=first['reason']),dict(op='drain',nowMs=now_ms),dict(op='advance',nowMs=now_ms+1000)]
    check.save(rp,scenario)
    rc=json.loads(check.run('dotnet',cs,'diff',rp));rr=json.loads(check.run(crate/'target/debug/examples/rotation_oracle',rp))
    assert rc==rr,f'H58 -> H52B first difference {check.difference(rc,rr)}'
    next_match=rc[0]['state']['matchup']
    assert next_match,'missing actual next-match receipt'
    rows=copy.deepcopy(rows)
    for r in rows:
        if r['stage']==3:r['nextMatch']=next_match
    proof=dict(start=started,end=check.clock(),policySteps=len(rows),rankingSteps=len(results),rotationSteps=len(rc),
        matchTraceSha256=check.sha(expected),rotationTraceSha256=check.sha(json.dumps(rc,sort_keys=True).encode()),
        winner=first['winner'],endedAt=first['now'],nextMatch=next_match,
        scope='production policy ticks + paused observations; H52A ranking/publication every step; H52B real successor assembly/migration; no full physics/bots/socket simulation')
    check.save(check.SCRATCH/'live-composition.json',proof)
    print('live composition: '+json.dumps(proof),flush=True)
    # Keep full compared rotation packets grouped as the source driver emitted.
    rows.append(dict(scenario='live-next-match',step=len(rows),op='nextMatch',nextMatch=next_match,rotation=rc,packets=[]))
    return rows
