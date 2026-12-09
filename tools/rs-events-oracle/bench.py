#!/usr/bin/env python3
"""Report-only fan-out benchmark, same 200-shot script in both Release arms."""
import fcntl,json
from check import ROOT,HERE,CRATE,CS,RS,SCRATCH,run
from corpus import base,shot,step

def main():
 run('dotnet','build',HERE/'rs-events-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
 run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','events_oracle')
 receipts=[]
 with open('/tmp/allegiance-test-tiers.lock','w')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  for sides in [2,4]:
   for batch in [False,True]:
    w=base(sides,batch=batch);w['ships']=[dict(id=j+1,side=j%sides,sector=0,pos=[j*10,0,0],vel=[0,0,0])for j in range(200)];w['steps']=[step(10,[shot(j,pos=[j*10,0,0])for j in range(200)])];w['iterations']=1000
    path=SCRATCH/f'bench-{sides}-{int(batch)}.json';path.write_text(json.dumps(w)+'\n')
    for repeat in [1,2,3]:
     cs=run('dotnet',CS,path,'bench').decode().strip();rs=run(RS,path,'bench').decode().strip();entry=dict(sides=sides,ships=200,recipients=sides,mode="direct production delegates; prebuilt inputs",batch=batch,repeat=repeat,iterations=1000,csharp=cs,rust=rs);receipts.append(entry);print(json.dumps(entry),flush=True)
 (SCRATCH/'bench-results.json').write_text(json.dumps(receipts,indent=2)+'\n')
if __name__=='__main__':main()
