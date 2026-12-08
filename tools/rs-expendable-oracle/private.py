"""Execute all private missile/mine/probe classes, publishing counts/hashes only."""
import hashlib,json,struct
from collections import Counter
import check as proof,corpus

def check(core,compare,run):
 start=proof.clock();rows=json.loads(run('dotnet',proof.CS,core,'catalog'))
 projectiles=[r for r in rows if r['kind']==22];classes=[r for r in rows if r['kind'] in (23,24,25,26)]
 aggregate=hashlib.sha256();counts=Counter();events=Counter()
 for row in classes:
  b=bytes.fromhex(row['row']);kind=row['kind'];id=struct.unpack_from('<h',b,446)[0];life=struct.unpack_from('<f',b,56)[0]
  s=corpus.base();s['types']=[row,*projectiles];counts[str(kind)]+=1
  if kind==23:
   ready=struct.unpack_from('<f',b,480)[0];hp=struct.unpack_from('<f',b,440)[0]
   s['steps']=[corpus.cmd('lock',id=900,type=id,target=901,dt=corpus.time(.5)),corpus.cmd('missile',id=900,type=id,target=901),corpus.cmd('tick',1000+max(.001,ready+.001)),corpus.cmd('tick',1000+max(.01,ready+.05)),corpus.cmd('damage',1001+max(0,ready),id=1000,target=901,damage=1,amount=corpus.bits(max(1,hp*10)),position=[corpus.bits(1),0,0])]
  elif kind==24:
   endurance=struct.unpack_from('<f',b,472)[0]
   s['ships'][1]['pose']=corpus.fire.eq.pose(10,0,0,80,0,0)
   s['steps']=[corpus.cmd('mine',id=900,type=id),corpus.cmd('strength',id=1000,amount=corpus.bits(endurance*.1)),corpus.cmd('mines',1001.1,dt=corpus.bits(.1)),corpus.cmd('tick',1000+life),corpus.cmd('tick',1000+life+.001)]
  elif kind==25:
   hp=struct.unpack_from('<f',b,440)[0];s['ships'][1]['pose']=corpus.fire.eq.pose(0,0,-10,0,0,0)
   s['steps']=[corpus.cmd('probe',id=900,type=id),corpus.cmd('scan',id=1000,target=901),corpus.cmd('target',id=1000,target=901),corpus.cmd('tick',1005.01),corpus.cmd('tick',1030.01),corpus.cmd('damage',1030.02,id=1000,target=901,damage=1,amount=corpus.bits(max(1,hp*10)),position=[corpus.bits(1),0,0]),corpus.cmd('tick',1000+life+.001)]
  else:
   s['steps']=[corpus.cmd('chaff',id=900,type=id),corpus.cmd('tick',1000+life*.5),corpus.cmd('tick',1000+life)]
  data=compare(s,proof.SCRATCH/'private-class.json');aggregate.update(data);current=Counter(x.split(b'|')[1].decode() for x in data.splitlines())
  assert current['launch']==1,'private class did not launch'
  if kind==23:assert current['missile-destroy']>0,'private missile never destroyed'
  if kind==24:assert current['mine-destroy']>0,'private mine never destroyed'
  if kind==25:assert current['scan']>0 and current['probe-destroy']>0,'private probe never scanned/destroyed'
  events.update(current)
 receipt=dict(startedUtc=start,endedUtc=proof.clock(),coreSha256=proof.sha(core.read_bytes()),classCounts=dict(counts),classesExecuted=len(classes),transcriptSha256=aggregate.hexdigest(),events=dict(events));print('private classes: '+json.dumps(receipt),flush=True);return receipt
