#!/usr/bin/env python3
"""RS-H46B item 5: paired C#/Rust support-job tick benchmark (report only).

Fresh paired processes; the Rust arm runs under the RS-H45 external glibc
allocation meter (compiled from the read-only rs-orders-oracle source); the
C# arm reports GC.GetTotalAllocatedBytes. The C# arm drives the pristine
production methods through cached reflection — its dispatch cost is part of
its harness and is labelled as such in the report.
"""
import fcntl,json,re,statistics,subprocess
import check,corpus

def main():
 receipt=dict(startedUtc=check.clock(),samples=[]);out=check.SCRATCH/'performance.json'
 check.SCRATCH.mkdir(parents=True,exist_ok=True);path=check.SCRATCH/'benchmark.json'
 with open('/tmp/allegiance-test-tiers.lock','a') as lock:
  print('jobs-support benchmark: waiting for managed lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
  check.run('dotnet','build',check.HERE/'rs-jobs-support-oracle.csproj','-c','Release','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q')
  check.run('cargo','build','--manifest-path',check.CRATE/'Cargo.toml','--locked','--release','--example','jobs_support_oracle')
  meter=check.SCRATCH/'allocations.so'
  check.run('cc','-O2','-shared','-fPIC',check.ROOT/'tools/rs-orders-oracle/allocations.c','-o',meter)
  receipt['toolchains']={k:check.run(*v).decode().strip() for k,v in [('rustc',['rustc','-Vv']),('cargo',['cargo','-V']),('dotnet',['dotnet','--version'])]}
  receipt['binaries']={k:check.sha(p.read_bytes()) for k,p in [('rust',check.RS),('csharp',check.CS)]}
  for n in [200]:
   path.write_text(json.dumps(corpus.benchmark(n),separators=(',',':'))+'\n')
   for sample in range(5):
    row=dict(ships=n,sample=sample,startedUtc=check.clock());ticks=1000
    for arm in (['rust','csharp'] if sample%2==0 else ['csharp','rust']):
     e=check.env()
     cmd=[check.RS,path,'bench',str(n),str(ticks)] if arm=='rust' else ['dotnet',check.CS,path,'bench',str(n),str(ticks)]
     if arm=='rust':e['LD_PRELOAD']=str(meter)
     r=subprocess.run(cmd,cwd=check.ROOT,env=e,capture_output=True,check=True);data=json.loads(r.stdout)
     if arm=='rust':
      m=re.search(rb'rs_h45_orders_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr)
      assert m,r.stderr
      data['rust'].update(allocationCalls=int(m[1]),allocationBytes=int(m[2]))
      assert data['rust']['allocationCalls']==data['rust']['allocationBytes']==0,data
     row[arm]=data[arm]
    row['endedUtc']=check.clock();receipt['samples'].append(row);out.write_text(json.dumps(receipt,indent=2)+'\n');print(json.dumps(row),flush=True)
  receipt['endedUtc']=check.clock();out.write_text(json.dumps(receipt,indent=2)+'\n')
 print('jobs-support benchmark: paired runs recorded; zero warmed Rust allocations',flush=True)
if __name__=='__main__':main()
