"""Public tiny tapes: production world facts, exact f32/f64 clocks, no sleeps.

The live chain is constructed separately by live.py from freshly compared H51
production traces, retaining the H36 recording's 1,200 exact dt bit patterns.
"""
import copy
import json
import struct
from pathlib import Path
HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
def f(x):return struct.pack('>f',x).hex()
def d(x):return struct.pack('>d',x).hex()
def facts():return json.loads((HERE/'facts.json').read_text())
def players(n=3):
    return [dict(connection=700+i,name=['Pilot Alpha','Pilot Bravo','Pilot Charlie'][i%3]+(str(i) if i>=3 else ''),side=i%3,
                 rank=i+1,score={'PlayerKills':f(1.25+i/4),'Rescues':i,'Assists':i+2}) for i in range(n)]
def case(name,steps,setup=None,roster=None,unlist=True):
    config={'stage':2,'now':d(10),'policy':{'allowEmpty':False,'startAllowEmpty':False}}
    if setup:config.update(copy.deepcopy(setup))
    return dict(name=name,facts=facts(),players=copy.deepcopy(players() if roster is None else roster),setup=config,
                steps=([{'mode':'unlist'}] if unlist else [])+copy.deepcopy(steps))
def end(mode='flags',**kw):return {'mode':mode,'now':d(20),**kw}
def side(id,**kw):return dict(id=id,**kw)
def scripted():
    cases=[case('goal-population-rankings',[end('populate')],{'stage':0,'goals':{'ConquestPercentage':100,'TerritoryPercentage':70}})]
    for mode,goal,counter in [('flags','TeamKills','Kills'),('flags','Flags','Flags'),('prosperity','Artifacts','Artifacts')]:
        for tie in [False,True]:
            values=[side(2,**{counter:5})]+([side(0,**{counter:5})] if tie else [])
            cases.append(case(f'{counter.lower()}-{"tie-first" if tie else "win"}',[end(mode,sides=values)],{'goals':{goal:5}}))
    cases.append(case('prosperity-completion-first',[end('prosperity',sides=[side(0,moneyCompleted=True),side(2,moneyCompleted=True)])],{'goals':{'TeamMoney':f(1),'Artifacts':5}}))
    cases.append(case('flags-before-kills',[end(sides=[side(0,Kills=5),side(2,Flags=5)])],{'goals':{'Flags':5,'TeamKills':5}}))
    cases.append(case('prosperity-before-artifacts',[end('prosperity',sides=[side(0,Artifacts=5),side(2,moneyCompleted=True)])],{'goals':{'Artifacts':5,'TeamMoney':f(1)}}))
    for stage in [0,1,3]:
        cases.append(case(f'stage-{stage}-goal-guards',[end(),end('prosperity'),end('stations'),end('countdown')],
            {'stage':stage,'goals':{'TeamKills':1,'Flags':1,'Artifacts':1,'TeamMoney':f(1),'ConquestPercentage':50,'GameLengthSeconds':f(1)},
             'sides':[side(0,Kills=5,Flags=5,Artifacts=5,moneyCompleted=True)]}))
    cases.append(case('starting-prosperity-allowed',[end('prosperity')],{'stage':1,'goals':{'TeamMoney':f(1)},'sides':[side(1,moneyCompleted=True)]}))
    cases.append(case('conquest-changed-last-side',[end('stations'),end('stations')],{'goals':{'ConquestPercentage':50}}))
    cases.append(case('conquest-no-change-no-winner',[end('stations')],{'goals':{'ConquestPercentage':50},'sides':[side(0,ConquestPercent=50),side(1,ConquestPercent=50)]}))
    cases.append(case('conquest-zero-stations',[end('stations',stations=[{'id':1051,'remove':True},{'id':1052,'remove':True}])],{'goals':{'ConquestPercentage':100}}))
    cases.append(case('conquest-100',[end('stations',stations=[{'id':1052,'remove':True}])],{'goals':{'ConquestPercentage':100}}))
    cases.append(case('conquest-excludes-retired-instance-not-reused-wire',[
        end('stations',replaceStation={'id':1052,'side':2},excluded=1052)],{'goals':{'ConquestPercentage':50}}))
    cases.append(case('conquest-excluded',[end('stations',excluded=1052)],{'goals':{'ConquestPercentage':100}}))
    cases.append(case('territory-changed-last-side',[end('stations')],{'goals':{'TerritoryPercentage':5}}))
    cases.append(case('territory-mixed-sector',[end('stations',stations=[{'id':1052,'side':0}])],{'goals':{'TerritoryPercentage':10}}))
    cases.append(case('starting-conquest-empty-allowed',[end('stations')],{'stage':1,'policy':{'allowEmpty':True},'goals':{'ConquestPercentage':50}}))
    cases.append(case('one-active-empty-suppresses',[end('stations')],{'policy':{'allowEmpty':True},'goals':{'ConquestPercentage':50},'sides':[side(1,Active=False),side(2,Active=False)]}))
    cases.append(case('allied-conquest-overrides',[end('stations')],{'goals':{'ConquestPercentage':100},'sides':[side(0,AllyGroup=7),side(1,AllyGroup=7),side(2,Active=False,AllyGroup=7)]}))
    for event in [{'station':1052,'built':True},{'station':1052,'captured':True,'player':0},{'station':1052,'player':0},{'station':1052}]:
        name='station-'+('build' if event.get('built') else 'capture' if event.get('captured') else 'kill' if 'player' in event else 'domination')
        cases.append(case(name,[end('stations',stations=[{'id':1052,'remove':True}],event=event)],{'goals':{'ConquestPercentage':100}}))
    # Native countdown criteria; zero maxima tie and fall through. For each
    # tie, Charlie was outside the leaders but wins the NEXT fresh ranking.
    criteria=[('ConquestPercentage',100,None),('TerritoryPercentage',70,'TerritoryCount'),('TeamMoney',f(1),'moneyMs'),('Artifacts',10,'Artifacts'),('Flags',10,'Flags')]
    for goal,value,counter in criteria:
        for tie in [False,True]:
            updates=[];st=[]
            if counter:updates=[side(0,**{counter:5}),side(1,**{counter:5 if tie else 2}),side(2,Kills=9)]
            else:
                st=[] if tie else [{'id':1052,'side':0}]
                updates=[side(2,Kills=9)]
            cases.append(case(f'clock-{goal}-{"tie-fallback" if tie else "win"}',[end('countdown',now=d(30),sides=updates,stations=st)],{'countdownStart':d(10),'goals':{goal:value,'GameLengthSeconds':f(10)}}))
    cases.append(case('clock-kills-fewer-deaths',[end('countdown',now=d(30),sides=[side(0,Kills=5,Deaths=2),side(1,Kills=5,Deaths=1),side(2,Kills=4)])],{'goals':{'GameLengthSeconds':f(10)}}))
    cases.append(case('clock-true-draw',[end('countdown',now=d(30))],{'goals':{'GameLengthSeconds':f(10)}}))
    cases.append(case('clock-strict-boundary',[end('countdown',now=d(20)),end('countdown',now=d(20.00000000001)),end('countdown',now=d(21))],{'countdownStart':d(10),'goals':{'GameLengthSeconds':f(10)}}))
    for value in [f(0),f(-1),'7f800000','7fc00000']:
        cases.append(case('clock-disabled-'+value,[end('countdown',now=d(1e8))],{'goals':{'GameLengthSeconds':value}}))
    cases.append(case('showcase-station-kills-deadline',[end('countdown',deadline=True,stationCriterion=True,sides=[side(2,stationKills=7)])],{'policy':{'showcase':True}}))
    for mode in ['inactive','deactivated']:
        for active in [[True,False,False],[False,False,False],[True,True,True]]:
            cases.append(case(f'{mode}-{sum(active)}-active',[end(mode)],{'sides':[side(i,Active=a)for i,a in enumerate(active)]}))
        cases.append(case(mode+'-all-allied',[end(mode)],{'sides':[side(0,AllyGroup=5),side(1,AllyGroup=5),side(2,Active=False,AllyGroup=5)]}))
        cases.append(case(mode+'-starting-empty-guard',[end(mode)],{'stage':1,'policy':{'allowEmpty':True},'sides':[side(1,Active=False),side(2,Active=False)]}))
        cases.append(case(mode+'-debug',[end(mode)],{'policy':{'debug':True},'sides':[side(1,Active=False),side(2,Active=False)]}))
    cases.append(case('inactive-lobby-guard',[end('inactive')],{'stage':0,'sides':[side(1,Active=False),side(2,Active=False)]}))
    cases.append(case('one-populated-side-keeps-tally-winner',[end('inactive')],
        {'sides':[side(0,AllyGroup=5),side(1,AllyGroup=5),side(2,Active=False,AllyGroup=5)]},roster=players(1)))
    cases.append(case('zero-populated-alliance-override',[end('inactive')],{'sides':[side(1,Active=False),side(2,Active=False)]},roster=[]))
    cases.append(case('simultaneous-lastbase-facts',[end('deactivated',stations=[{'id':1051,'remove':True},{'id':1052,'remove':True}],sides=[side(0,Active=False),side(1,Active=False),side(2,Active=False)])]))
    cases.append(case('dead-registered-restart-walk',[end('tick',stations=[{'id':1051,'dead':True}])]))
    cases.append(case('training-refuses-game-over',[end('declare',winner=0,reason='lesson owns completion'),end('stations')],{'policy':{'training':True},'goals':{'ConquestPercentage':50}}))
    cases.append(case('explicit-draw-idempotency',[end('declare',winner=-1,reason='The game was declared a draw'),end('declare',winner=1,reason='must not replace')]))
    cases.append(case('countdown-start-and-strict-completion',[{'mode':'start','seconds':f(.25),'now':d(10)},{'mode':'advance','now':d(10.25)},{'mode':'advance','now':d(10.3)}],{'stage':0},unlist=False))
    cases.append(case('countdown-f32-seconds-promoted',[
        {'mode':'start','seconds':f(.1),'now':d(10)},
        {'mode':'advance','now':d(10.1)},
        {'mode':'advance','now':d(10.10000001)}],{'stage':0},unlist=False))
    cases.append(case('countdown-wire-milliseconds-overflow',[
        {'mode':'start','seconds':f(.1),'now':d(4294967.293)},
        {'mode':'advance','now':d(4294967.5)}],{'stage':0},unlist=False))
    cases.append(case('countdown-wire-negative-time',[
        {'mode':'start','seconds':f(.25),'now':d(-.1)},
        {'mode':'advance','now':d(.2)}],{'stage':0},unlist=False))
    cases.append(case('ordered-lastbase-loss-idempotent',[
        end('deactivated',sides=[side(0,Active=False),side(2,Active=False)],stations=[{'id':1051,'remove':True}]),
        end('deactivated',sides=[side(1,Active=False)],stations=[{'id':1052,'remove':True}])]))
    cases.append(case('countdown-no-player-hold',[{'mode':'start','seconds':f(0),'now':d(10)},{'mode':'advance','now':d(10.1)}],{'stage':0},roster=[],unlist=False))
    for mission_empty,config_empty in [(True,False),(False,True)]:
        cases.append(case(f'countdown-mission-AET-{mission_empty}-config-AET-{config_empty}',[
            {'mode':'start','seconds':f(0),'now':d(10)},
            {'mode':'advance','now':d(10.1)}],
            {'stage':0,'policy':{'allowEmpty':mission_empty,'startAllowEmpty':config_empty}},roster=[],unlist=False))
    # Player roster/score evidence includes mixed mission audiences, departed
    # tail, zero-time gates, fractional credits, anti-stack and command credit.
    roster=players(4)
    roster[0].update(rank=4,career=f(100),repair=f(2.5),commandStart=d(2),score={
        'PlayerKills':f(1.75),'MinerKills':f(4.5),'BuilderKills':f(.75),'LayerKills':f(3),'CarrierKills':f(.25),
        'BaseKills':f(2.5),'BaseCaptures':f(1.5),'WarpsSpotted':3,'AsteroidsSpotted':2,'TechsRecovered':1,
        'Artifacts':2,'Flags':3,'HighValueTargetsSpotted':9,'Rescues':4,'Kills':40000,'Deaths':-40000,'Assists':7,'TimePlayed':f(5)})
    roster[1].update(career=f(1),score={'PlayerKills':f(3),'TimePlayed':f(10),'TimeCommanded':f(12)})
    roster[2].update(connected=False,career=f(9),score={'Score':f(23),'TimePlayed':f(7),'Rescues':2,'TimeCommanded':f(30)})
    roster[3].update(inScope=False)
    roster += [dict(connection=790,name='Never flew',side=0,connected=False,score={'TimePlayed':f(0)}),dict(connection=791,name='Lobby departed',side=-1,connected=False,score={'TimePlayed':f(8)})]
    cases.append(case('full-score-and-departed-roster',[end('declare',winner=0,reason='score proof')],roster=roster))
    cases.append(case('side-only-shares-roster',[end('sideonly',winner=-1,reason='Your side has been eliminated.',targets=[701])],roster=roster))
    narrow=players(2)
    narrow[0].update(name='Long-É-漢-🚀-abcdefghijklmnopq',score={
        'Kills':2147483647,'Deaths':-2147483648,'BaseKills':'7f800000','BaseCaptures':'7fc00000',
        'TimePlayed':f(5),'Score':'80000000','Assists':32768})
    cases.append(case('sideonly-counter-narrowing-and-latin1',[
        end('sideonly',winner=-1,reason='É 漢 🚀 result',targets=[701])],roster=narrow))
    for n in [0,1,50,51,101]:
        cases.append(case(f'roster-chunks-{n}',[end('declare',winner=0,reason='chunk proof')],roster=players(n)))
    return {'cases':cases}
