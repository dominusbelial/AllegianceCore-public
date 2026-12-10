#!/usr/bin/env python3
"""Synthetic public tapes, retained in scripts/ for fresh-checkout strict runs."""
import json,struct,copy,datetime
from pathlib import Path
HERE=Path(__file__).resolve().parent
UNIX=1796864400

def packet(*ids):
 return b''.join(struct.pack('<HHI',8,i,i) for i in ids).hex()+'00000000'
def write():
 tapes={}
 tapes['numbers']={'kind':'numbers','values':[repr(v) for v in [0.,-0.,.5,-.5,.005,-.005,1.005,1.015,9.9995,1234.56789,1e-8,-1e-8,1e17,.000099999,1e-4,1e9,1.2e9,1.25,-1.25,0.9999999999999999]]}
 tapes['cadence']={'kind':'cadence','now':0,'minHz':2,'tiers':True,'steps':[dict(op='observe',peer=1,pairs=4,older1=2,older3=1,packetBytes=1000,extraBytes=100,promotions=2,messages=[10,3,1],ages=[[0,.01,False],[1,1.01,False],[2,3.1,True],[3,20,False]],tierAges=[[0,.1,False],[1,3.1,False],[2,15,True]]),dict(op='observe',peer=2,pairs=2,older1=1,older3=1,packetBytes=400,extraBytes=20,promotions=3,messages=[2,0,4],ages=[[0,4,False],[3,10.06,False]],tierAges=[[0,4,False],[2,10.06,False]]),dict(op='retire',peer=2),dict(op='report',now=5),dict(op='report',now=5),dict(op='observe',peer=1,pairs=1,older1=0,older3=0,packetBytes=50,extraBytes=0,promotions=0,messages=[1,0,0],ages=[[0,.001,False]],tierAges=[[0,.001,False]]),dict(op='report',now=10)]}
 tapes['capture']={'kind':'capture','steps':[
  {'op':'append','sent':True,'hex':packet(90)}, {'op':'append','sent':False,'hex':'00ff10007f'}, {'op':'append','hex':''}, {'op':'read'},
  *({'op':'read','hex':h} for h in ['', '53','530000','ff00000000','53ffffffff','5301000004','53030000000102','5300000000ff','005300000000','53000000005200000000']),
  {'op':'read','hex':'005300000000ff','start':1,'count':5}]}
 rt=lambda alloc,pause,gc,heap=8388608,pauses=[]:dict(allocated=alloc,pause=pause,gc=gc,heap=heap,pauses=pauses)
 tapes['profiler']={'kind':'profiler','unix':UNIX,'ms':0,'runtime':rt(0,0,[0,0,0]),'config':dict(csv=True,interval=5,slow=20,slowCapture=True,label='pool sim.timeScale=1'),'steps':[
  dict(op='tick',ms=0,unix=UNIX+1,wall=10,buckets=[dict(name='step:sim',ms=2,allocated=4096),dict(name='step:broadcast',ms=3,allocated=8192),dict(name='step:sim',ms=.25)],sectors=[[4,100,20],[2,60,10]],endRuntime=rt(102400,0,[0,0,0])),
  dict(op='tick',ms=50,unix=UNIX+5,wall=25,buckets=[dict(name='step:sim',ms=8.5,allocated=1048576),dict(name='step:broadcast',ms=8.5,allocated=524288),dict(name='Sector.Update',ms=1.23456),dict(name='zero',ms=0)],workers=[1,2.5,1],endRuntime=rt(2097152,2.5,[1,0,0],pauses=[.5,2])),
  dict(op='label',value=''),dict(op='tick',ms=100,unix=UNIX+6,wall=20,buckets=[],endRuntime=rt(2098176,2.5,[1,0,0])),
  dict(op='report',ms=140,unix=UNIX+10,runtime=rt(3145728,3,[2,1,0])),dict(op='report',ms=140,unix=UNIX+10,runtime=rt(3145728,3,[2,1,0]))]}
 subjects=[dict(id=j,sector=0,side=0,pos=[0,0,0],vel=[0,0,0]) for j in range(1,11)]
 for key,j in [('docked',2),('dead',3),('lifepod',4),('parented',5)]:subjects[j-1][key]=True
 subjects[5]['sector']=1
 steps=[dict(op='advance',second=100)]
 for j in range(1,11):steps.append(dict(op='send',peer=1,hex=packet(20+j)))
 steps.extend([dict(op='send',peer=1,hex=packet(90,26,90)),dict(op='send',peer=1,hex='01000200'),dict(op='send',peer=2,hex=packet(2000)),dict(op='send',peer=1,bytes=100,key=2,category=1,split=30),dict(op='send',peer=2,bytes=50,key=12),dict(op='send',peer=2,hex=packet(57),key=-1),dict(op='send',peer=1,hex=packet(213),category=4)])
 for j in [2,3,4,5,6,7,8,99]:steps.append(dict(op='stamp',peer=1,ship=j,sim=1000,pos=[10,0,0] if j==8 else [0,0,0]))
 steps.extend([dict(op='stamp',peer=2,ship=8,sim=6000),dict(op='sweep',peer=1,sim=6000),dict(op='sweep',peer=1,sim=10000),dict(op='sweep',peer=2,sim=10000),dict(op='report',now=100,sim=10000,unix=UNIX,seconds=5,queues=dict(coalesced=7,dropped=2,totalBytes=200,maxBytes=150,ordered=3,stream=2,oldest=100)),dict(op='advance',second=101),dict(op='retirePeer',peer=2),dict(op='report',now=101,sim=11000,unix=UNIX+1,seconds=1),dict(op='advance',second=106),dict(op='report',now=106,sim=12000,unix=UNIX+6,seconds=5),dict(op='retireShips',keep=[8]),dict(op='reset'),dict(op='advance',second=110),dict(op='send',peer=1,hex=packet(90)),dict(op='report',now=110,sim=10,unix=UNIX+10,seconds=4)])
 tapes['broadcast']={'kind':'broadcast','subjects':subjects,'peers':[dict(id=1,ship=1,sector=0,tracked=[2,3,4,5,6,7,8,9,10,99]),dict(id=2,ship=1,sector=0,tracked=[8,9])],'steps':steps}
 tapes['console']={'kind':'console','steps':[
  dict(op='gated',count=100,text='disabled'),dict(op='counts'),dict(op='verbose',value=True),
  *[dict(op='gated',text=f'[{tag}] synthetic') for tag in ['projectile','projectile-hit','xexport','teamloadout','lead','orderchange']],
  dict(op='drain'),dict(op='err',text='separate stderr\n'),dict(op='install'),dict(op='out',text='partial '),dict(op='err',text='same sink\n'),dict(op='out',text='CR\r\n'),dict(op='char',text='\r'),dict(op='char',text='x'),dict(op='flush'),dict(op='drain'),dict(op='counts'),
  dict(op='gated',text='bounded',count=8195),dict(op='counts'),dict(op='reset'),dict(op='counts'),dict(op='verbose',value=True),dict(op='gated',text='one'),dict(op='complete'),dict(op='gated',text='after close'),dict(op='counts'),dict(op='drain'),dict(op='uninstall'),
  *[dict(op='sanitize',text=text,max=length) for text,length in [('a\n\r\x1b\u200b\u202etest',128),('abcdef',3),('🛰abc',1),('x\u00ady\ufeff',128),('',0)]],dict(op='sanitize',text=None)]}
 tapes['suppression']={'kind':'console','steps':[dict(op='rate',peer=7,fmid=999,count=206,ms=0),dict(op='rate',peer=8,count=6,ms=1),dict(op='rate',peer=7,count=6,ms=4999),dict(op='rate',peer=7,count=1,ms=5000),dict(op='remove',peer=7),dict(op='rate',peer=7,count=1,ms=5000),dict(op='trap',source='7',player='Pilot\n\x1b',ship=9,count=11,ms=6000),dict(op='trap',source='7',player='Pilot',ship=9,count=1,ms=7000)]}
 tapes['scheduling']={'kind':'scheduling','ms':0,'steps':[dict(op='sample',ms=1000),dict(op='sample',ms=1000),dict(op='drain',ms=1800,threads=2,pending=32,completed=40,sync=3),dict(op='complete',ms=1900),dict(op='sample',ms=2000),*[dict(op='delay',ticks=t) for t in [-3,0,500,1000,1001,8_000_000,99_000_000]],dict(op='drain',ms=2050,threads=4,pending=1,completed=50),dict(op='complete',ms=2100),dict(op='sample',ms=2101),dict(op='drain',ms=2200,threads=4,pending=0,completed=55),dict(op='sample',ms=3200),dict(op='dispose'),dict(op='complete',ms=3300),dict(op='drain',ms=4000,threads=4,completed=60)]}
 counters=dict(timeouts=1,packets=25,bytes=1000,timeoutsPerSecond=.2,packetsPerSecond=5,bytesPerSecond=200)
 send=dict(op='send',seconds=5,enqueuedBytes=1000,writtenBytes=20,queuedBytes=980,queueGrowthBytes=980,collapsed=True,counters=counters,
  peers=[dict(peer=7,enqueuedBytes=1000,writtenBytes=20,queuedBytes=980,noProgressMs=4000,inflightBytes=30,supersededFrames=8,pollBlocked=2),dict(peer=8,enqueuedBytes=0,writtenBytes=0,queuedBytes=0,noProgressMs=0,inflightBytes=0,supersededFrames=0,pollBlocked=0)],
  workers=[dict(state='Writing',writeCalls=5,busyWriteMs=3000.1234,longestWriteMs=1500.0001,currentWriteMs=1000),dict(state='Idle',writeCalls=0,busyWriteMs=0,longestWriteMs=0,currentWriteMs=0)],reliable=dict(parked=4,parkedLane=3,shed=[0,0,3,1],coalesced=[0,7,9,0]))
 tapes['windows']={'kind':'windows','steps':[send,dict(op='egress',seconds=5,rows=[dict(fmid=fmid,offeredBytes=1000+idx*100,offeredMessages=4,sentBytes=600+idx*50,sentMessages=3,coalescedBytes=100,coalescedFrames=2,droppedBytes=10,droppedFrames=1,harness=idx%2==0,stream=idx%3==0) for idx,fmid in enumerate([90,78,176,175,26,57,179,92,991,853,211,214,65536])]),dict(op='transport',seconds=5,protocols=[dict(protocol=p,sends=20+j,bytes=1000+200*j,drops=j,droppedBytes=j*50,queueBytesHighWater=2000,queueEntriesHighWater=30,disconnects={'Shutdown':1,'IdleTimeout':2}) for j,p in enumerate(['tcp','ws','udp'])]),dict(op='payload',bytes=800,packets=20,enqueued=1000,written=20,peers=2,seconds=5,gc=[2,1,0],allocated=1048576,logDrops=3),dict(op='payload',bytes=0,packets=0,enqueued=500,written=40,peers=2,seconds=5,gc=[3,1,0],allocated=1572864,logDrops=5),dict(op='tidi',scale=.875,cost=.05555,mode='auto'),dict(op='queue',peers=2,ordered=4,stream=2,maxBytes=1000,totalBytes=1500,oldest=500),dict(op='queue',peers=0),dict(op='health',buffered=0,drained=0,deferred=10,wouldBlock=2),dict(op='health',buffered=2,drained=20,deferred=10,wouldBlock=2),dict(op='health',buffered=2,drained=25,deferred=13,wouldBlock=2)]}
 receipts=[dict(op='researchSummary'),dict(op='research',tech=10,name='Tech <A>',sim=1.125),dict(op='research',tech=11,name='Tech B',sim=5.5555),dict(op='researchSummary'),dict(op='skill',side=0,skill=0,count=50),dict(op='skill',side=1,skill=4,count=1000),dict(op='skill',side=None,skill=0,count=10),dict(op='skill',side=9,skill=0,count=10),dict(op='damage',side=0,station=False,type=0,count=2),dict(op='damage',side=0,station=True,type=255,count=3),dict(op='skills'),dict(op='skills',final=True),dict(op='skill',side=0,skill=0),dict(op='skills',final=True),dict(op='skills'),dict(op='begin',ship=1,sim=10,deadline=110),dict(op='pod',ship=1,sim=12,pos=[110,0,0]),dict(op='pod',ship=1,sim=13,pos=[100,0,0]),dict(op='pod',ship=1,sim=15,sector=1,pos=[10,0,0]),dict(op='pod',ship=1,sim=17,sector=0,pos=[10,0,0]),dict(op='pod',ship=1,sim=20,outcome='docked'),dict(op='pod',ship=1,sim=21,outcome='docked'),dict(op='begin',ship=2,sim=22),dict(op='pod',ship=2,sim=30,outcome='oxygen'),dict(op='podWindow',sim=70),dict(op='podWindow',sim=71),dict(op='playlog',maxBytes=1024,entries=[])]
 # Keep explicit records readable; the repeated long ids force the monthly cap.
 receipts[-1]['entries']=[dict(id='nov',start='2026-11-01T00:00:00Z',end='2026-11-02T00:00:00Z',winner=0),dict(id='dec',start='2026-12-01T00:00:00Z',end='2026-12-02T00:00:00Z',winner=1)]+[dict(id='cap-'+str(j)+'x'*240,start='2026-12-01T00:00:00Z',end='2026-12-03T00:00:00Z') for j in range(3)]+[dict(id='old',start='2025-01-01T00:00:00Z',end='2025-01-02T00:00:00Z')]
 tapes['receipts']={'kind':'receipts','unix':UNIX,'match':7,'sides':[1,0],'subjects':[dict(id=1,sector=0,hull=2,lifepod=True,length=10,pos=[200,0,0]),dict(id=2,sector=1,hull=2,lifepod=True,pos=[300,0,0])],'home':dict(id=10,sector=0,type=1,model='base<&>',radius=100),'steps':receipts}
 tapes['windows']['steps'] += [dict(op='snapshot',built=3,buildTicks=12_345_600,buildAllocated=100,publishTicks=7_500_000,published=2,coalesced=1,dropped=4,failures=1,containers=2,heavy=60,single=10,light=30,relative=60,publishAllocated=1024),dict(op='snapshot'),dict(op='reconnect',enabled=True,parked=10,resumed=6,expired=1,refused=2,current=3),dict(op='reconnect',enabled=False),dict(op='fire',sent=100,never=2,initial=2,refresh=3,hidden=4,culled=50),dict(op='fire')]
 tapes['windows']['steps'] += [dict(op='table',empty=True),dict(op='table',ticks=17968644001234567,seconds=5.25,rows=[dict(fmid=90,offeredBytes=24,offeredMessages=2,sentBytes=12,sentMessages=1,coalescedBytes=12,coalescedMessages=1,coalescedFrames=1,droppedBytes=0,droppedMessages=0,droppedFrames=0),dict(fmid=65536,harness=True,stream=True,offeredBytes=9,offeredMessages=0,sentBytes=9,sentMessages=0)])]
 tapes['matches']={'kind':'matches','worldSides':2,'cap':900,'steps':[dict(op='match',match=1,seed=66,goals=' goals=conquest',homes=' homeSwap=False homes=1050,1051',map=' map=synthetic mapSeed=66 rotation=cycle#0'),dict(op='armed',epoch='00000000000000000000000000000066',side=0,deadline=100.125,timeout=900),dict(op='deadline',winner=0,criterion='kills',values='side=0 kills=3 deaths=1; side=1 kills=1 deaths=3',epoch='00000000000000000000000000000066',side=0),dict(op='cap',winner=0,criterion='kills',values='side=0 kills=3 deaths=1; side=1 kills=1 deaths=3',elapsed=900.001),dict(op='over',winner=0,peers=2,packetBytes=144),dict(op='match',match=2,seed=67,homes=' homeSwap=True homes=1051,1050',map=' map=synthetic mapSeed=67 rotation=cycle#0'),dict(op='over',winner=None,peers=2,packetBytes=144)]}
 tapes['receipt-errors']={'kind':'receipts','sides':[],'steps':[dict(op='playlog',failure=True,entries=[dict(id='failure'+str(j),start='2026-12-01T00:00:00Z',end='2026-12-02T00:00:00Z') for j in range(101)])]}
 tapes['scheduling-tcp']=copy.deepcopy(tapes['scheduling']);tapes['scheduling-tcp']['udp']=False
 tapes['profiler-consumers']=copy.deepcopy(tapes['profiler']);tapes['profiler-consumers']['steps'].pop()
 tapes['receipt-rotation-clock']={'kind':'receipts','sides':[],'steps':[dict(op='playlog',clockDates=['2026-12-31T23:59:59.999Z','2027-01-01T00:00:00Z'],entries=[dict(id='oldest',start='2026-01-01T00:00:00Z',end='2026-01-02T00:00:00Z'),dict(id='new-year',start='2027-01-01T00:00:00Z',end='2027-01-01T00:00:01Z')])]}
 tapes['receipts']['steps'][-1]['entries'].insert(2,dict(type='session',id='session',start='2026-12-01T15:23:41.123Z',end='2026-12-01T15:24:41.248Z',startExtraTicks=4567,endExtraTicks=1234,seconds=60.125,callsign='public-synthetic<&>',kind='guest',client='browser',kills=2,deaths=1,ejects=1,launched=True))
 for tape in tapes.values():
  for step in tape.get('steps',[]):
   if step.get('op')=='playlog':
    if 'clockDates' in step:step['clockTicks']=[int(round(datetime.datetime.fromisoformat(v.replace('Z','+00:00')).timestamp()*1000))*10000 for v in step.pop('clockDates')]
    for entry in step['entries']:
     for key in ['start','end']:
      value=datetime.datetime.fromisoformat(entry[key].replace('Z','+00:00'));entry[key+'Ticks']=int(round(value.timestamp()*1000))*10000+entry.get(key+'ExtraTicks',0)
 for concurrency in [1,4,64]:
  ids=[7,44,81,2**31,2**32-1]+[j*37+7 for j in range(3,160)]
  steps=[dict(op='meta'),dict(op='advance',second=100)]
  for count,peer in enumerate(ids,1):
   steps.append(dict(op='send',peer=peer,hex=packet(90)))
   if count in [5,10,38,80,160]:steps.append(dict(op='meta'))
  steps += [dict(op='report',now=100,sim=5000,seconds=5)]
  steps += [dict(op='retirePeer',peer=peer) for peer in ids[::3]]
  steps += [dict(op='meta'),dict(op='report',now=100,sim=5000,seconds=5),dict(op='reset'),dict(op='meta')]
  steps += [dict(op='send',peer=peer,hex=packet(90)) for peer in [4001,7,31,5011,2**32-1]]
  steps += [dict(op='meta'),dict(op='report',now=100,sim=5000,seconds=5)]
  steps += [dict(op='retirePeer',peer=peer) for peer in [4001,7,31,5011,2**32-1]]
  steps += [dict(op='reset'),dict(op='meta')]
  tapes['registry-'+str(concurrency)]={'kind':'broadcast','concurrency':concurrency,'steps':steps}
 tapes['profiler-nanoseconds']={'kind':'profiler','ns':0,'unix':UNIX,'runtime':rt(0,0,[0,0,0]),'config':dict(csv=True,interval=5),'steps':[dict(op='tick',ns=0,unix=UNIX+1,wallNs=1234560,buckets=[dict(name='step:raw',ms=1.23456)]),dict(op='tick',ns=10_000_000,unix=UNIX+2,wallNs=1234500,buckets=[dict(name='step:raw',ms=.00015)]),dict(op='report',unix=UNIX+5)]}
 tapes['scheduling-nanoseconds']={'kind':'scheduling','ns':0,'steps':[dict(op='drain',ns=160,completed=1),dict(op='sample',ns=1_000_000_000),dict(op='drain',ns=1_000_000_160,completed=2),dict(op='complete',ns=1_000_000_210),dict(op='drain',ns=1_000_000_310,completed=3)]}
 for profiler in [False,True]:
  tapes['broadcast-boot-'+str(int(profiler))]={'kind':'broadcast','profiler':profiler,'steps':[dict(op='boot',enabled=False),dict(op='boot',enabled=True)]+[dict(op='flag',configured=cfg,environment=value) for cfg,value in [(False,None),(True,''),(False,' TRUE '),(True,'0'),(False,'yes')]]}
 tapes['research-strategy']={'kind':'receipts','match':7,'sides':[0,1],'cookie':66,'strategy':True,'steps':[dict(op='research',tech=10,name='Tech A',sim=1.125),dict(op='research',tech=11,name='Tech B',sim=5.5555),dict(op='researchSummary')]}
 out=HERE/'scripts';out.mkdir(exist_ok=True)
 for name,tape in tapes.items():(out/(name+'.json')).write_text(json.dumps(tape,indent=2,ensure_ascii=True)+'\n')
 print(f'{len(tapes)} synthetic tapes')
if __name__=='__main__':write()
