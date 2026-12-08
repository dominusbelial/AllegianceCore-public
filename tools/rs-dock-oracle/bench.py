#!/usr/bin/env python3
"""Fresh paired processes, exact final states, external measured-loop allocation."""
import fcntl,json,re,statistics,subprocess
import check,corpus

def main():
 receipt=dict(startedUtc=check.clock(),samples=[]);out=check.ROOT/'docs/reports/RS_H43_assets/performance.json'
 check.SCRATCH.mkdir(parents=True,exist_ok=True);path=check.SCRATCH/'benchmark.json';path.write_text(json.dumps(corpus.base(),separators=(',',':'))+'\n')
 with open('/tmp/allegiance-test-tiers.lock','a') as lock:
  print('dock benchmark: waiting for managed test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
  check.run('dotnet','build',check.HERE/'baseline/baseline.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
  check.run('cargo','build','--manifest-path',check.CRATE/'Cargo.toml','--locked','--release','--example','dock_oracle')
  meter=check.SCRATCH/'allocations.so';check.run('cc','-O2','-shared','-fPIC',check.HERE/'allocations.c','-o',meter)
  receipt['toolchains']={k:check.run(*v).decode().strip() for k,v in [('rustc',['rustc','-Vv']),('cargo',['cargo','-V']),('dotnet',['dotnet','--version'])]}
  receipt['binaries']={k:check.sha(p.read_bytes()) for k,p in [('rust',check.RS),('pristineCsharp',check.BASE)]}
  for n in [1,400]:
   path.write_text(json.dumps(corpus.benchmark(n),separators=(',',':'))+'\n')
   for sample in range(5):
    row=dict(pods=n,rescuers=n,dockingShips=n,sample=sample,startedUtc=check.clock());states=[]
    for arm in (['rust','csharp'] if sample%2==0 else ['csharp','rust']):
     e=check.env();ticks=1000
     cmd=[check.RS,path,'bench',str(n),str(ticks)] if arm=='rust' else ['dotnet',check.BASE,path,'bench',str(n),str(ticks)]
     if arm=='rust':e['LD_PRELOAD']=str(meter)
     r=subprocess.run(cmd,cwd=check.ROOT,env=e,capture_output=True,check=True);data=json.loads(r.stdout);states.append(data.pop('state'));data['stateSha256']=check.sha(states[-1].encode())
     if arm=='rust':
      m=re.search(rb'rs_h43_dock_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m,r.stderr
      data.update(allocationCalls=int(m[1]),allocationBytes=int(m[2]));assert data['allocationCalls']==data['allocationBytes']==0,data
     row[arm]=data
    assert states[0]==states[1],check.difference(states[0].encode(),states[1].encode())
    row['endedUtc']=check.clock();receipt['samples'].append(row);out.write_text(json.dumps(receipt,indent=2)+'\n');print(json.dumps(row),flush=True)
  e=check.env();e['LD_PRELOAD']=str(meter)
  r=subprocess.run([check.RS,path,'bench','1','1','allocation-control'],cwd=check.ROOT,env=e,capture_output=True,check=True)
  m=re.search(rb'rs_h43_dock_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m and tuple(map(int,m.groups()))==(1,4096),r.stderr
  receipt['positiveControl']=dict(calls=int(m[1]),bytes=int(m[2]));receipt['endedUtc']=check.clock();out.write_text(json.dumps(receipt,indent=2)+'\n')
 print('dock benchmark: paired final states equal; zero warmed Rust allocations',flush=True)
if __name__=='__main__':main()
