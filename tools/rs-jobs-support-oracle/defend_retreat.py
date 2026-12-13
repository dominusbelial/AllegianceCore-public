"""RS-H69N public tapes; both arms construct the same live job world."""
import copy
import corpus as c
b=c.bits

def armed(i=0,power=20,**kw):
    s=c.wingman(i,parts=[c.nanite_weapon(projectile=78)],**kw)
    s['name']=f'Guard{i}'
    return s

def base(ships,**kw):
    for s in ships:s.setdefault('name',f"Ship{s['id']}")
    return c.base(ships,defendRetreat=True,**kw)

def defend_acquire(power=20,armed_guard=True,allied=False):
    guard=armed(pos=(9000,0,0)) if armed_guard else c.wingman(0,pos=(9000,0,0))
    s=base([guard,c.ship(1,pos=(10000,0,0)),c.ship(2,side=1,pos=(10100,0,0)),c.ship(3,side=1,pos=(9900,0,0)),c.ship(4,side=None,pos=(10001,0,0)),c.ship(5,side=1,pos=(10002,0,0),npc=True,pilot=0)],projectiles=[c.fire.projectile(78,power=power)],allied=allied)
    st=s['steps'];st += [c.cmd('set',id=900,defend=901),c.cmd('set',id=900,missileLock=b(.75)),c.cmd('defend',id=900)]
    # The first equal-distance target wins. No repeated chat during cooldown.
    st += [c.cmd('defend',1001+i,id=900) for i in range(200)]
    st += [c.cmd('set',id=902,position=[b(14000),0,0]),c.cmd('defend',1201,id=900),c.cmd('defend',1202,id=900)]
    return s

def defend_ranges():
    s=base([armed(),c.ship(1,pos=(1000,0,0)),c.ship(2,side=1,pos=(3300,0,0)),c.ship(3,side=1,pos=(2300,0,0))],projectiles=[c.fire.projectile(78,power=20)])
    st=s['steps'];st += [c.cmd('set',id=900,defend=901)]
    # Strict 1500 acquisition; then 2200 evaluation and 1000 switch margin.
    for distance in [1500,1499.999755859375]:
        st += [c.cmd('set',id=903,position=[b(1000+distance),0,0]),c.cmd('seed-job',id=900,attackTarget=None,commandTarget=None),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900)]
    for distance,near in [(2200,100),(2200.000244140625,100),(2300,1300),(2300,1299.999755859375),(3500,2500),(3500.00048828125,2500)]:
        st += [c.cmd('set',id=902,position=[b(1000+distance),0,0]),c.cmd('set',id=903,position=[b(1000+near),0,0]),c.cmd('seed-job',id=900,attackTarget=902,commandTarget=902),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900)]
    return s

def defend_runaway():
    s=base([armed(),c.ship(1,pos=(123,456,789)),c.ship(2,side=1,pos=(3000,456,789)),c.ship(3,side=1,pos=(10000,0,0))],projectiles=[c.fire.projectile(78,power=20)])
    st=s['steps'];st.append(c.cmd('set',id=900,defend=901))
    for velocity in [(0,0,0),(-100,-100,-100),(-30,0,0),(-30.0001,0,0)]:
        st += [c.cmd('set',id=902,velocity=[b(v) for v in velocity]),c.cmd('seed-job',id=900,attackTarget=902,commandTarget=902),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900)]
    # Degenerate direction, exactly -30, then strictly less than -30.
    st += [c.cmd('set',id=901,position=[0,0,0])]
    for velocity in [(-100,0,0),(0,0,0)]:
        st += [c.cmd('set',id=902,velocity=[b(v) for v in velocity]),c.cmd('seed-job',id=900,attackTarget=902),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900)]
    st += [c.cmd('set',id=901,position=[b(1000),0,0])]
    for velocity in [(-30,0,0),(-30.0001,0,0)]:
        st += [c.cmd('set',id=902,velocity=[b(v) for v in velocity]),c.cmd('seed-job',id=900,attackTarget=902),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900)]
    return s

def defend_invalid():
    s=base([armed(),c.ship(1),c.ship(2,side=1,pos=(100,0,0)),c.ship(3,side=1,pos=(150,0,0))],projectiles=[c.fire.projectile(78,power=20)])
    st=s['steps'];st += [c.cmd('set',id=900,defend=901)]
    for change,undo in [(dict(dead=True),dict(dead=False)),(dict(station=100),dict(station=None)),(dict(sector=1),dict(sector=0)),(dict(side=0),dict(side=1)),(dict(side=None),dict(side=1))]:
        st += [c.cmd('seed-job',id=900,attackTarget=902,commandTarget=902),c.cmd('set',id=902,**change),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900),c.cmd('set',id=902,**undo)]
    st += [c.cmd('set',id=901,sector=1),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900),c.cmd('set',id=900,defend=None,cooldown=5),c.cmd('defend',id=900)]
    return s

def defend_visibility():
    rock=dict(id=700,sector=0,position=[b(500),0,0],radius=50,mask=1)
    s=base([armed(),c.ship(1,pos=(1000,0,0)),c.ship(2,side=1,pos=(1100,0,0))],rocks=[rock],projectiles=[c.fire.projectile(78,power=20)])
    s['steps']=[c.cmd('set',id=900,defend=901),c.cmd('defend',id=900),c.cmd('set',id=902,flag=1),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900),c.cmd('set',id=902,flag=None),c.cmd('seed-job',id=900,attackTarget=None,commandTarget=None),c.cmd('set',id=902,position=[b(1000),b(2000),0]),c.cmd('set',id=900,cooldown=0),c.cmd('defend',id=900)]
    return s

def retreat_base(pilot=2,gun=None,shield=False,stations=None,**kw):
    parts=[]
    if gun is not None:parts.append(c.nanite_weapon(projectile=78))
    if shield:parts.append(dict(part=c.fire.eq.part('shield',103,rate_regen=.45,max_strength=80),amount=1,mount=0,fraction=240))
    s=base([c.ship(0,npc=True,pilot=pilot,parts=parts),c.ship(1,side=1,pos=(500,0,0))],stations=stations if stations is not None else [c.station(100,cap=0x40,position=(100,0,0))],projectiles=[c.fire.projectile(78,power=20 if gun is None else gun)],**kw)
    return s

def retreat_wingman():
    s=retreat_base();st=s['steps']
    st += [c.cmd('attack',id=900,target=c.target(0,901)),c.cmd('set',id=900,fraction=b(.59),timeRanAway=c.time(1000)),c.cmd('retreat',1030.999999,id=900),c.cmd('retreat',1031,id=900),c.cmd('set',id=900,fraction=b(.6)),c.cmd('retreat',1040.999999,id=900),c.cmd('retreat',1041,id=900)]
    # 60% has precedence when both bits are set. Strict 30% boundary otherwise.
    for behaviour,fraction in [(0x30,.59),(0x10,.3),(0x10,.29999998211860657),(0,.2),(0x20,.6),(0x20,.5999999642372131)]:
        st += [c.cmd('attack',1100,id=900,target=c.target(0,901)),c.cmd('set',1100,id=900,fraction=b(fraction),fractionLastOrder=b(1),behaviour=behaviour,timeRanAway=c.time(1000)),c.cmd('retreat',1100,id=900),c.cmd('set',id=900,fraction=b(1)),c.cmd('retreat',1120,id=900)]
    return s

def retreat_exempt(gun=None,accepted=False,pilot=2):
    s=retreat_base(pilot=pilot,gun=gun);st=s['steps']
    if accepted:st.append(c.cmd('accepted',id=900,target=c.target(1,100),cid=1))
    st += [c.cmd('set',id=900,fraction=b(.2),fractionLastOrder=b(1),timeRanAway=c.time(1000)),c.cmd('retreat',1031,id=900)]
    return s

def retreat_gates():
    s=retreat_base();st=s['steps']
    for change,undo in [(dict(parent=901),dict(parent=None)),(dict(building=True),dict(building=False)),(dict(station=100),dict(station=None)),(dict(dead=True),dict(dead=False))]:
        st += [c.cmd('set',id=900,fraction=b(.2),fractionLastOrder=b(1),timeRanAway=c.time(1000)),c.cmd('set',id=900,**change),c.cmd('retreat',1031,id=900),c.cmd('set',id=900,**undo)]
    st += [c.cmd('set',id=900,fraction=b(.2),fractionLastOrder=b(1),timeRanAway=c.time(1000)),c.cmd('retreat',1031,id=900)]
    return s

def retreat_miner(remote=False):
    rock=dict(id=700,sector=0,position=[b(500),0,0],radius=10,mask=1)
    s=retreat_base(pilot=0,rocks=[rock],warps=[c.transit.warp(10,0,11,1),c.transit.warp(11,1,10,0)])
    st=s['steps'];st += [c.cmd('accepted',id=900,target=c.target(1,100),cid=5),c.cmd('seed-job',id=900,mine=700,mining=700,isMining=True,planStation=100,planCid=5,acceptedStation=100,acceptedCid=5),c.cmd('set',id=900,fraction=b(.49),fractionLastOrder=b(1),timeRanAway=c.time(1000)),c.cmd('retreat',1031,id=900)]
    if remote:st.append(c.cmd('set',id=900,sector=1))
    st += [c.cmd('set',id=900,fraction=b(.95)),c.cmd('retreat',1041,id=900)]
    return s

def retreat_builder(pilot=6,remote=False,repair=True):
    rock=dict(id=700,sector=1 if remote else 0,position=[b(100),0,0],radius=10,mask=1)
    s=retreat_base(pilot=pilot,rocks=[rock],stations=[c.station(100,cap=0x40 if repair else 0,position=(100,0,0))])
    st=s['steps'];st.append(c.cmd('seed-job',id=900,build=700) if pilot==6 else c.cmd('seed-job',id=900,lay=dict(sector=1 if remote else 0,position=[b(100),0,0],reach=b(300))))
    # Build equal to repair distance: hold. Farther than repair: run.
    st += [c.cmd('set',id=900,fraction=b(.9),timeRanAway=c.time(1000)),c.cmd('retreat',1031,id=900)]
    if not remote:
        st += [c.cmd('set',id=900,position=[b(-1),0,0]),c.cmd('retreat',1032,id=900)]
        # Re-seed a build that is farther than the repair station.
        st.append(c.cmd('seed-job',id=900,build=None,lay=dict(sector=0,position=[b(1000),0,0],reach=b(300))))
        st.append(c.cmd('retreat',1033,id=900))
    # Builder resumes even without healing, unless it takes additional damage.
    st += [c.cmd('retreat',1043,id=900)]
    return s

def retreat_shield():
    s=retreat_base(pilot=0,shield=True);st=s['steps']
    for hull,shield in [(.95,.75),(.95,.7499999403953552),(.949999988079071,1),(.5,1),(.5000000596046448,1)]:
        st += [c.cmd('set',id=900,fraction=b(hull),fractionLastOrder=b(hull),shield=b(shield),timeRanAway=c.time(1000)),c.cmd('retreat',1031,id=900),c.cmd('set',id=900,fraction=b(1),shield=b(1)),c.cmd('retreat',1041,id=900)]
    return s

def retreat_destinations(kind):
    # Station-before-ship ties; 0x40 ability; land-on-carrier gate; first BFS
    # sector wins even if another same-hop station is geometrically nearer.
    s=retreat_base(stations=[])
    s['sectorCount']=4
    s['ships'][0]['hull']=c.hull(509,0x92 if kind!='no-land' else 0x82)
    s['ships'] += [c.ship(2,cap=0x442,pos=(50,0,0),side=0,name='RepairShip'),c.ship(3,cap=0x482,pos=(10,0,0),side=0,name='CarrierOnly')]
    if kind in ('tie','near-station'):s['stations']=[c.station(100,cap=0x40,position=(50 if kind=='tie' else 49,0,0))]
    if kind=='bfs':
        s['ships'][2]['sector']=3
        s['stations']=[c.station(100,sector=1,cap=0x40,position=(5000,0,0)),c.station(101,sector=2,cap=0x40,position=(1,0,0))]
        s['warps']=[c.transit.warp(10,0,11,1),c.transit.warp(11,1,10,0),c.transit.warp(12,0,13,2),c.transit.warp(13,2,12,0)]
    if kind=='none':s['ships'][2]['hull']=c.hull(511,0x482)
    s['steps']=[c.cmd('set',id=900,fraction=b(.2),timeRanAway=c.time(1000)),c.cmd('retreat',1031,id=900),c.cmd('set',id=900,fraction=b(1)),c.cmd('retreat',1041,id=900)]
    return s

def retreat_saved_goal(kind):
    s=retreat_base();s['ships'].append(c.ship(2,side=1,pos=(600,0,0),name='Enemy'))
    st=s['steps']
    if kind=='defend':
        st += [c.cmd('set',id=900,defend=901),c.cmd('seed-job',id=900,attackTarget=902,commandTarget=902)]
    elif kind=='goto':
        st.append(c.cmd('set',id=900,goto=dict(kind=0,sector=1,position=[b(1.25),b(-2.5),b(8)])))
    elif kind=='pickup':st.append(c.cmd('set',id=900,pickup=901))
    else:st.append(c.cmd('attack',id=900,target=c.target(0,901)))
    st += [c.cmd('set',id=900,fraction=b(.4),fractionLastOrder=b(1),timeRanAway=c.time(1000)),c.cmd('retreat',1031,id=900)]
    if kind=='interrupted':st.append(c.cmd('attack',1032,id=900,target=c.target(0,902)))
    st += [c.cmd('set',id=900,fraction=b(1)),c.cmd('retreat',1041,id=900)]
    return s

def suites():
    yield 'defend-acquire',defend_acquire()
    yield 'defend-unarmed',defend_acquire(armed_guard=False)
    yield 'defend-nanite',defend_acquire(power=-20)
    yield 'defend-zero-power',defend_acquire(power=0)
    yield 'defend-allied',defend_acquire(allied=True)
    yield 'defend-ranges',defend_ranges()
    yield 'defend-runaway',defend_runaway()
    yield 'defend-invalid',defend_invalid()
    yield 'defend-visibility',defend_visibility()
    yield 'retreat-wingman',retreat_wingman()
    for kind in ['defend','goto','pickup','interrupted']:yield 'retreat-saved-'+kind,retreat_saved_goal(kind)
    yield 'retreat-nanite',retreat_exempt(gun=-20)
    yield 'retreat-station-exempt',retreat_exempt(accepted=True)
    typed=retreat_exempt();typed['steps'].insert(0,c.cmd('seed-job',id=900,acceptedStation=100,acceptedCid=1));yield 'retreat-typed-station-exempt',typed
    yield 'retreat-carrier-exempt',retreat_exempt(pilot=9)
    yield 'retreat-player-exempt',retreat_exempt(pilot=10)
    yield 'retreat-gates',retreat_gates()
    yield 'retreat-miner-restore',retreat_miner()
    yield 'retreat-miner-redecide',retreat_miner(remote=True)
    yield 'retreat-builder',retreat_builder()
    yield 'retreat-builder-remote',retreat_builder(remote=True)
    yield 'retreat-builder-no-repair',retreat_builder(remote=True,repair=False)
    yield 'retreat-layer',retreat_builder(pilot=5)
    yield 'retreat-shield',retreat_shield()
    for kind in ['ship','tie','near-station','no-land','bfs','none']:
        yield 'retreat-destination-'+kind,retreat_destinations(kind)

def qualify(name,data):
    """Activity assertions supplement exact traces and prevent empty proofs."""
    lines=[line.split('|') for line in data.decode().splitlines()]
    chats=[line[5] for line in lines if line[1]=='chat']
    jobs=[line for line in lines if line[1]=='jobs' and line[2]=='900']
    assert jobs,name+' missing extended state'
    assert all(line[2]=='0' for line in lines if line[1]=='rng'),name+' unexpected random draw'
    quiet={'defend-unarmed','defend-nanite','defend-zero-power','defend-allied','retreat-nanite','retreat-station-exempt','retreat-typed-station-exempt','retreat-carrier-exempt','retreat-player-exempt','retreat-builder-no-repair','retreat-destination-no-land','retreat-destination-none'}
    if name in quiet:assert not chats,name+' exemption failed'
    elif name.startswith('retreat-'):assert chats,name+' never retreated'
    if name=='retreat-gates':assert [line[0] for line in lines if line[1]=='chat']==['17'],name+' guard bypassed before the final eligible tick'
    if name=='defend-acquire':
        assert chats==['Attacking Ship902 (100.000000) to defend Ship901*','Returning to defend Ship901'],chats
    if name=='defend-ranges':assert any('m) to defend' in text for text in chats) and any(text.startswith('Returning') for text in chats),chats
    if name=='defend-visibility':assert len(chats)==1 and chats[0].endswith('Ship901*'),chats
    if name in {'retreat-miner-restore','retreat-miner-redecide'}:
        assert jobs[-1][24:26]==(['100','5'] if name.endswith('restore') else ['-1','-1']),name+' typed accepted pair'
        # Independent model/wire accepted order must survive either outcome.
        support=[line for line in lines if line[1]=='support' and line[2]=='900'][-1]
        assert support[7:10]==['5','1','100'],name+' model accepted pair changed'
    if name=='retreat-destination-bfs':assert jobs[1][3]=='100',name+' BFS sector ordering'
    if name=='retreat-destination-tie':assert jobs[1][3]=='100' and jobs[1][11]=='-1',name+' station tie ordering'
    if name=='retreat-destination-ship':assert jobs[1][3]=='-1' and jobs[1][11]=='902',name+' repair hull ability'
    if name=='retreat-saved-interrupted':
        assert jobs[-1][13]=='0',name+' stale snapshot'
        assert [line for line in lines if line[1]=='support' and line[2]=='900'][-1][3]=='902',name+' new order lost'
