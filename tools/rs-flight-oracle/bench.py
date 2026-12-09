#!/usr/bin/env python3
"""Paired Release flight dispatch; literal packets prepared before the meter."""
import fcntl,json,re,statistics,subprocess
import check,corpus

def main():
 receipt=dict(startedUtc=check.clock(),samples=[]);path=check.SCRATCH/'benchmark.json';path.write_text(json.dumps(corpus.benchmark(200),separators=(',',':'))+'\n')
 with open('/tmp/allegiance-test-tiers.lock','a')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  check.run('dotnet','build',check.HERE/'baseline/baseline.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
  check.run('cargo','build','--manifest-path',check.CRATE/'Cargo.toml','--locked','--release','--example','flight_oracle')
  meter=check.SCRATCH/'allocations.so';check.run('cc','-O2','-shared','-fPIC',check.HERE/'allocations.c','-o',meter)
  for sample in range(5):
   row=dict(sample=sample,start=check.clock());states=[]
   for arm in (['rust','csharp']if sample%2==0 else['csharp','rust']):
    env=check.env();cmd=[check.RS,path,'bench','200','1000']if arm=='rust'else['dotnet',check.BASE,path,'bench','200','1000']
    if arm=='rust':env['LD_PRELOAD']=str(meter)
    r=subprocess.run(list(map(str,cmd)),cwd=check.ROOT,env=env,capture_output=True,check=True);data=json.loads(r.stdout);states.append(data.pop('state'));data['stateSha256']=check.sha(states[-1].encode())
    if arm=='rust':
     m=re.search(rb'rs_h56_flight_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m,r.stderr
     data.update(allocationCalls=int(m[1]),allocatedBytes=int(m[2]));assert data['allocationCalls']==data['allocatedBytes']==0,data
    row[arm]=data
   assert states[0]==states[1],'paired accepted-command state differs'
   row['end']=check.clock();receipt['samples'].append(row);print(json.dumps(row),flush=True)
  env=check.env();env['LD_PRELOAD']=str(meter)
  control=subprocess.run([str(check.RS),str(path),'bench','1','1','allocation-control'],cwd=check.ROOT,env=env,capture_output=True,check=True)
  match=re.search(rb'rs_h56_flight_allocations calls=(\d+) requested_bytes=(\d+)',control.stderr);assert match and tuple(map(int,match.groups()))==(1,4096),control.stderr
  receipt['positiveControl']=dict(calls=int(match[1]),bytes=int(match[2]))
  receipt['endedUtc']=check.clock();(check.SCRATCH/'performance.json').write_text(json.dumps(receipt,indent=2)+'\n')
 print('Release pose dispatch: final states equal; zero warmed Rust allocations',flush=True)
if __name__=='__main__':main()
