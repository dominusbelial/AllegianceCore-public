"""Private raw classes/maps execute in ignored scratch; only counts/hashes escape."""
import hashlib,json,struct
from collections import Counter
import check as proof,corpus

def check(core,compare,run):
 start=proof.clock();catalog=json.loads(run('dotnet',proof.CS,core,'catalog'));aggregate=hashlib.sha256();counts=Counter();events=Counter()
 def execute(s):
  s['lifepod']=corpus.dock.hull(30001,0x84,4,0,0)
  data=compare(s,proof.SCRATCH/'private-class.json');aggregate.update(data);events.update(line.split(b'|')[1].decode()for line in data.splitlines())
 for row in catalog['classes']:
  kind=row['kind'];counts[str(kind)]+=1
  if kind==29:
   s=corpus.base([corpus.ship(0)]);s['ships'][0]['hull']=row['row'];s['ships'][0]['parts']=[]
   s['steps']=[corpus.cmd('hit',id=900,target=10),corpus.cmd('accepted',id=900),corpus.cmd('accepted',1002,id=900),corpus.cmd('hit',1002,id=900,target=11)]
  elif kind==31:
   s=corpus.target();s['stations'][0]['type']=row['row'];s['stations'][0]['geometry']=row['geometry']
   s['ships'][0]['hull']=corpus.dock.hull(30000,0x80);s['steps']=[corpus.cmd('request',id=900,target=1),corpus.cmd('countdown',1010,id=900,dt=corpus.bits(10000))]
  else:
   s=corpus.target('probe');s['probes'][0]['row']=row['row']
   delay=struct.unpack_from('<f',bytes.fromhex(row['row']),488)[0];now=1000+max(0,delay)
   s['steps']=[corpus.cmd('request',now,id=900,target=1),corpus.cmd('countdown',now+2,id=900,dt=corpus.bits(2))]
  execute(s)
 warp_count=0;pair_count=0;unresolved=0
 for m in catalog['maps']:
  rows=[bytes.fromhex(r)for r in m['rows']];by_id={struct.unpack_from('<h',r,0)[0]:r for r in rows}
  sector_ids=list(dict.fromkeys(struct.unpack_from('<h',r,104)[0]for r in rows));sectors={id:i for i,id in enumerate(sector_ids)}
  s=corpus.base([corpus.ship(0)]);s['sectorCount']=max(2,len(sectors));s['warps']=[];s['steps']=[];pairs=set()
  for r in rows:
   id,dest,radius=struct.unpack_from('<hhh',r,0);source=struct.unpack_from('<h',r,104)[0];partner=by_id.get(dest)
   destination=sectors.get(struct.unpack_from('<h',partner,104)[0])if partner is not None else sectors.get(dest)
   if partner is None:unresolved+=1
   else:pairs.add(tuple(sorted((id,dest))))
   pos=struct.unpack_from('<fff',r,60);forward=struct.unpack_from('<fff',r,72)
   s['warps'].append(corpus.warp(id,sectors[source],dest,destination,pos,forward,radius));warp_count+=1
  pair_count+=len(pairs)
  for w in s['warps']:
   s['steps'] += [corpus.cmd('transit-set',id=900,warpState=2),corpus.cmd('set',id=900,sector=w['sector'],position=w['position'],velocity=[corpus.bits(2),corpus.bits(3),corpus.bits(-100)])]
   if w['destination']is not None:s['steps'].append(corpus.cmd('route',id=900,target=w['destination']))
   s['steps'].append(corpus.cmd('hit',id=900,target=w['id']))
  if s['steps']:execute(s)
 receipt=dict(startedUtc=start,endedUtc=proof.clock(),coreSha256=proof.sha(core.read_bytes()),classCounts=dict(counts),classesExecuted=sum(counts.values()),igcFiles=catalog['igcFiles'],catalogEntries=catalog['catalogEntries'],missingCatalogFiles=catalog['missingCatalogFiles'],maps=len(catalog['maps']),warps=warp_count,pairs=pair_count,unresolved=unresolved,transcriptSha256=aggregate.hexdigest(),events=dict(events))
 print('private classes: '+json.dumps(receipt),flush=True);return receipt
