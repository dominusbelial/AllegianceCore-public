#!/usr/bin/env python3
"""Fresh H51 C#/Rust state -> H52 predicates on every H36 recorded tick.

The pre-victory chain is NOT fabricated score input: both existing H51 drivers
are built and run over the same 1,200-tick combat timeline plus real damage,
ejection, assist, rescue, NPC-death and last-base events. Their entire traces
must match before any field enters the match driver. H51's boundary is event-
driven (as its report states); this does not claim an all-sim main.rs server.
"""
import copy
import importlib.util
import json
import struct
from pathlib import Path
import check
import corpus as own

def load(name,path):
    spec=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m

def upstream(script,name):
    here=check.ROOT/'tools/rs-loss-oracle'
    check.run('dotnet','build',here/'rs-loss-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false')
    check.run('cargo','build','--manifest-path',check.CRATE/'Cargo.toml','--locked','--release','--example','loss_oracle')
    path=check.SCRATCH/(name+'-loss.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    cs=check.run('dotnet',here/'bin/Release/net10.0/rs-loss-oracle.dll',path)
    rs=check.run(check.CRATE/'target/release/examples/loss_oracle',path)
    assert cs==rs,'H51 upstream C#/Rust raw-state/event/draw divergence'
    (check.SCRATCH/(name+'-loss.trace')).write_bytes(cs)
    return cs

def rows(trace):
    grouped={}
    for line in trace.decode().splitlines():
        p=line.split('|');grouped.setdefault(int(p[1]),[]).append(p)
    return grouped

def frozen_step(group,players,now,mode='stations'):
    conn_index={p['connection']:i for i,p in enumerate(players)}
    ship_index={10000+i:i for i in range(len(players))}
    step=dict(mode=mode,now=now,sides=[],stations=[],players=[],upstreamDraws=[],sideoutFacts=[])
    for row in group:
        if row[2]=='side':
            v=list(map(int,row[4:]));step['sides'].append(dict(id=int(row[3]),Kills=v[0],Deaths=v[1],Ejections=v[2],BaseKills=v[3],BaseCaptures=v[4],Active=bool(v[5])))
        elif row[2]=='station':step['stations'].append(dict(id=int(row[3]),side=int(row[4]),remove=row[6]=='0'))
        elif row[2]=='score':
            j=conn_index[int(row[3])]
            s={k:int(v)for k,v in zip(['Kills','Deaths','Ejections','Rescues','Assists'],row[4:9])}
            s.update(zip(['PlayerKills','MinerKills','BuilderKills','LayerKills','CarrierKills','BaseKills','BaseCaptures'],row[9:16]))
            step['players'].append(dict(index=j,score=s))
        elif row[2]=='ship' and int(row[3]) in ship_index:
            step['players'].append(dict(index=ship_index[int(row[3])],side=int(row[5])))
        elif row[2]=='draws':step['upstreamDraws']=list(map(int,row[3:]))
        elif row[2]=='sideout':step['sideoutFacts'].append(dict(id=int(row[3]),active=row[4]=='1',hasRestartBase=row[5]=='1'))
    return step

def corpus():
    h51=load('h52_loss_corpus',check.ROOT/'tools/rs-loss-oracle/corpus.py')
    recording=json.loads((check.ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json').read_text())
    assert len(recording['ticks'])==1200
    ticks=[];now=0.0
    for t in recording['ticks']:
        now+=struct.unpack('>d',bytes.fromhex(t['dt']))[0];ticks.append(own.d(now))
    script=h51.smoke();script['steps']=[]
    script['steps'].append({'mode':'lives','lives':3})
    combat=copy.deepcopy(h51.scripted()['steps'][1:11])
    schedule={50:combat[:3],100:combat[3:5],150:combat[5:6],200:combat[6:7],250:combat[7:8],300:combat[8:10]}
    at=[]
    for k,time in enumerate(ticks):
        script['steps'].append({'mode':'tick','now':time})
        for event in schedule.get(k,[]):event['now']=time;script['steps'].append(event)
        if k==1199:
            script['steps'].append({'mode':'unlist'})
            event=h51._destroy(1052,10000,60.0);event['now']=time;script['steps'].append(event)
        at.append(len(script['steps'])-1)
    trace=upstream(script,'live');grouped=rows(trace)
    roster=[dict(connection=p['conn'],name='seed-'+str(p['conn']),side=p['side'])for p in script['players']]
    steps=[frozen_step(grouped[index],roster,time)for index,time in zip(at,ticks)]
    steps[-1]['event']={'station':1052,'player':0}
    # Once H51 retires the last opposing base, the same post-mutation station
    # facts cause a genuine conquest recompute and frozen GAME_OVER frame.
    result=own.case('live-combat-conquest',steps,{'stage':2,'now':own.d(0),'goals':{'ConquestPercentage':100},'policy':{'allowEmpty':False}},roster=roster)
    # Also use H51's actual two-last-base facts in a fresh batch observation.
    both=h51.scripted();double_trace=upstream(both,'simultaneous');last=rows(double_trace)[len(both['steps'])-1]
    # Extra stations 1053/1054 are H51's construction fixtures; our match
    # world owns only the two original stations, already gone in this fact set.
    batch=frozen_step(last,roster,own.d(61),'deactivated')
    batch['stations']=[s for s in batch['stations']if s['id'] in [1051,1052]]
    batch['sides'].append(dict(id=2,Active=False))
    result2=own.case('h51-simultaneous-lastbase-facts',[batch],roster=roster)
    receipt={'recordedTicks':1200,'h51Steps':len(script['steps']),'h51TraceSha256':check.sha(trace),
             'doubleLossTraceSha256':check.sha(double_trace),'firstClock':ticks[0],'lastClock':ticks[-1],
             'endDraws':steps[-1]['upstreamDraws'],'scope':'fresh production H51 event-driven chain on H36 recorded dt bits; all H52 predicates per tick; conquest result at tick 1199'}
    (check.SCRATCH/'live-chain.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('live chain: '+json.dumps(receipt),flush=True)
    return {'cases':[result,result2]}

if __name__=='__main__':
    # The standalone live entry point owns its lock through the strict checker.
    import subprocess,sys
    raise SystemExit(subprocess.call([sys.executable,str(Path(__file__).with_name('check.py')),'--live','--no-build']))
