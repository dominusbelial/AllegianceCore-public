"""Run every economy drone class using private rows; publish counts/hashes only."""
import collections,copy,json,struct
import check as checker,corpus

def check(core,compare,run):
 started=checker.clock();classes=json.loads(run('dotnet',checker.CS,core,'catalog-econ'))
 def row_id(row,off):return struct.unpack_from('<h',bytes.fromhex(row),off)[0]
 hulls={row_id(x['row'],446):x['row']for x in classes if x['kind']==29}
 drones=[x['row']for x in classes if x['kind']==33 and bytes.fromhex(x['row'])[376]in [0,5,6]]
 stations=[x['row']for x in classes if x['kind']==31]
 mines={row_id(x['row'],446):x['row']for x in classes if x['kind']==24}
 probes={row_id(x['row'],446):x['row']for x in classes if x['kind']==25}
 constants=next(x['row']for x in classes if x['kind']==34)
 results=[];missing=collections.Counter();episodes=collections.Counter()
 for k,drone in enumerate(drones):
  b=bytes.fromhex(drone);pilot=b[376];hid=row_id(drone,378);did=row_id(drone,380);etid=row_id(drone,382)
  if hid not in hulls:missing['hull']+=1;continue
  s=corpus.base((pilot,));s['constants']=constants;s['ships'][0]['hull']=hulls[hid];s['lifepod']=corpus.dock.hull(30001,0x84,4,0,0)
  length=struct.unpack_from('<f',bytes.fromhex(hulls[hid]),424)[0];s['ships'][0]['pose']=corpus.dock.fire.eq.pose(0,0,20+0.5*length+10,0,0,0)
  if pilot==0:
   s['econ']['rocks'][0].update(ore=corpus.bits(10000),max=corpus.bits(10000));s['econ']['jobs'][0].update(mining=700,rate=corpus.bits(1.0),capacity=struct.unpack_from('<I',bytes.fromhex(constants),28)[0]);s['steps']=[corpus.cmd('mine',1001,dt=corpus.bits(.37)),corpus.cmd('job-state',id=900,ore=corpus.bits(89.99)),corpus.cmd('mine',1002,dt=corpus.bits(1)),corpus.cmd('dock-sell',id=900,station=100)]
  elif pilot==6:
   types=[t for t in stations if row_id(t,458)==did]
   if not types:missing['builderStationAssociation']+=1;types=[corpus.build_type()]
   for typ in types:
    t=copy.deepcopy(s);mask=row_id(typ,454);t['econ']['jobs'][0]['buildType']=typ;t['econ']['rocks'][0]['mask']=mask
    t['steps']=[corpus.cmd('build-order',id=900,rock=700),corpus.cmd('parked',id=900),corpus.cmd('effects',1015),corpus.cmd('effects',1030),corpus.cmd('effects',1040)]
    path=checker.SCRATCH/f'private-builder-{k}-{row_id(typ,446)}.json';data=compare(t,path);events=collections.Counter(line.split(b'|')[1].decode()for line in data.splitlines());assert events['built']==events['build-start']==1;episodes['builderCompletions']+=1;results.append((pilot,checker.sha(path.read_bytes()),checker.sha(data),len(data.splitlines())))
   continue
  else:
   kind='mine'if etid in mines else'probe'if etid in probes else'unknown'
   if kind=='unknown':missing['layerExpendable']+=1
   s['econ']['jobs'][0].update(laidType=etid,laidKind=kind)
   if kind=='mine':s['econMines']=[mines[etid]]
   elif kind=='probe':s['probes']=[dict(row=probes[etid],id=500,position=corpus.vec((10000,0,0)),side=0)]
   s['steps']=[corpus.cmd('job-state',id=900,lay=dict(sector=0,position=list(s['ships'][0]['pose'][:3]),reach=corpus.bits(10))),corpus.cmd('lay',1001,id=900)]
  path=checker.SCRATCH/f'private-drone-{k}.json';data=compare(s,path);events=collections.Counter(line.split(b'|')[1].decode()for line in data.splitlines())
  if pilot==0:
   first=next(line for line in data.splitlines()if b'|job|900|'in line);assert int(first.split(b'|')[3],16)>0
   assert events['payday']==1;episodes['minerSales']+=1
  elif pilot==5 and kind!='unknown':
   assert events['layer-kill']==1;episodes['layerDeploys']+=events['deploy'];episodes['layerConsumptions']+=1
  results.append((pilot,checker.sha(path.read_bytes()),checker.sha(data),len(data.splitlines())))
 result=dict(startedUtc=started,endedUtc=checker.clock(),coreSha256=checker.sha(core.read_bytes()),droneClasses=len(drones),pilotCounts=dict(collections.Counter(str(bytes.fromhex(row)[376])for row in drones)),executedCases=len(results),executedPilotCounts=dict(collections.Counter(str(r[0])for r in results)),unresolved=dict(missing),episodes=dict(episodes),inputSetSha256=checker.sha(''.join(r[1]for r in results).encode()),transcriptSetSha256=checker.sha(''.join(r[2]for r in results).encode()),rows=sum(r[3]for r in results))
 print('private economy classes: '+json.dumps(result),flush=True);return result
