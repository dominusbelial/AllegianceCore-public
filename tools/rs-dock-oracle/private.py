"""Run every private station/carrier class with bays; publish counts/hashes only."""
import hashlib,json,struct
from collections import Counter
import check as proof,corpus

def interior(slot,radius=5):
 # Test-input construction only: project a point into inward half-spaces.
 point=[0.,0.,0.]
 for _ in range(300):
  worst=0
  for origin,normal in slot:
   n2=sum(x*x for x in normal)
   if n2==0:continue
   gap=radius*n2-sum((x-y)*n for x,y,n in zip(point,origin,normal))
   if gap>0:
    point=[x+n*(gap+1e-4)/n2 for x,n in zip(point,normal)];worst=max(worst,gap)
  if worst<1e-5:return point
 return None

def check(core,compare,run):
 start=proof.clock();catalog=json.loads(run('dotnet',proof.CS,core,'private-classes'));aggregate=hashlib.sha256();counts=Counter();events=Counter();accepted=Counter()
 for row in catalog['classes']:
  s=corpus.base();g=row['geometry'];raw=bytes.fromhex(row['row']);kind=row['kind'];counts[str(kind)]+=1
  if kind==31:
   s['stations'][0]['type']=row['row'];s['stations'][0]['geometry']=g
   s['steps']=[corpus.cmd('station-garage',id=900,target=100),corpus.cmd('dock',id=900,target=100)]
   for slot in g['lands']:
    for plane in slot:
     p,n=plane
     for distance in [-6,0,6]:
      s['steps'].extend([corpus.cmd('set',id=900,position=[corpus.bits(x+y*distance)for x,y in zip(p,n)]),corpus.cmd('station-garage',id=900,target=100)])
   for slot in g['lands']:
    point=interior(slot)
    if point is not None:
     s['steps'].extend([corpus.cmd('set',id=900,station=None,position=[corpus.bits(x)for x in point]),corpus.cmd('station-garage',id=900,target=100),corpus.cmd('dock',id=900,target=100)])
   for now in [1001,1001.00001]:s['steps'].extend([corpus.cmd('set',now,id=900,station=100),corpus.cmd('undock',now,id=900)])
  else:
   s['ships'][0]['hull']=row['row'];s['ships'][0]['parts']=[];s['ships'][1]['hull']=corpus.hull(510,0x10)
   s['carrierBays']=[dict(id=900,geometry=g)];s['steps']=[corpus.cmd('carrier-garage',id=901,target=900),corpus.cmd('relaunch',id=901,target=900),corpus.cmd('relaunch',id=901,target=900)]
  data=compare(s,proof.SCRATCH/'private-class.json');aggregate.update(data);events.update(x.split(b'|')[1].decode()for x in data.splitlines())
  for line in data.splitlines():
   fields=line.split(b'|')
   if fields[1]==b'garage'and fields[-1]==b'1':accepted['garageInside']+=1
   if fields[1]==b'result'and fields[2]==b'dock'and fields[-1]==b'1':accepted['dock']+=1
 receipt=dict(startedUtc=start,endedUtc=proof.clock(),coreSha256=proof.sha(core.read_bytes()),classCounts=dict(counts),classesExecuted=sum(counts.values()),missingModels=catalog['missingModels'],transcriptSha256=aggregate.hexdigest(),events=dict(events),accepted=dict(accepted))
 print('private classes: '+json.dumps(receipt),flush=True);return receipt
