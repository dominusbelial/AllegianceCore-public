"""Execute all private hull/drone class defaults; publish counts/hashes only."""
import copy,json,struct
from collections import Counter
from pathlib import Path
import corpus,check as checker
def check(core,compare,run):
 started=checker.clock();raw=core.read_bytes();classes=json.loads(run('dotnet',checker.CS,core,'catalog-orders'))
 hulls={struct.unpack_from('<h',bytes.fromhex(x['row']),446)[0]:x['row']for x in classes if x['kind']==29}
 # Use the native record's hull/pilot association for every drone class.
 rows=[];unresolved=0
 for x in classes:
  row=bytes.fromhex(x['row'])
  if x['kind']==29:rows.append((x['row'],10))
  else:
   hid=struct.unpack_from('<h',row,378)[0]
   if hid not in hulls:unresolved+=1
   # GetDefaultOrder and both Default legality branches never read our hull.
   # Orphan legacy references can therefore execute this exact operation on
   # the public synthetic hull without pretending the class is spawnable.
   rows.append((hulls.get(hid,corpus.transit.dock.hull(30002)),row[376]))
 assert not ({30000,30001,30002}&set(hulls)),'reserved public fixture hull collision'
 s=corpus.legality();s['lifepod']=corpus.transit.dock.hull(30001,0x84,4,0,0);s['ships']=[];s['steps']=[]
 for i,(hull,pilot)in enumerate(rows):
  ship=corpus.transit.ship(i,npc=pilot<10,pilot=pilot);ship['hull']=hull;s['ships'].append(ship)
  for target in [None,dict(type=0,id=30000),dict(type=1,id=100),dict(type=1,id=101),dict(type=5,id=710),dict(type=7,id=10),dict(type=9,id=700)]:
   for shape in ['model','body']:
    s['steps'].append(dict(mode='legal-order',id=ship['id'],cid=0,target=target,shape=shape))
 enemy=corpus.transit.ship(0,side=1);enemy['id']=30000;enemy['hull']=corpus.transit.dock.hull(30000);s['ships'].append(enemy)
 path=checker.SCRATCH/'private-defaults.json';data=compare(s,path)
 result=dict(startedUtc=started,endedUtc=checker.clock(),coreSha256=checker.sha(raw),classCounts=dict(Counter('hull'if x['kind']==29 else'drone'for x in classes)),executedClasses=len(rows),unresolvedHullReferences=unresolved,publicStandinsForHullIndependentDefaults=unresolved,steps=len(s['steps']),pilotCounts=dict(Counter(str(p)for _,p in rows)),inputSha256=checker.sha(path.read_bytes()),transcriptSha256=checker.sha(data),rows=len(data.splitlines()))

 print("private defaults: "+json.dumps(result),flush=True);return result
