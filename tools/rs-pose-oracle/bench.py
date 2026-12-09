#!/usr/bin/env python3
"""Report-only Release benchmark: 200 moving ships/peers, 2 and 4 sides.
Alternating fresh-process pairs; empty sinks on both arms. C# includes its
production ship-state/status wrapper and reflection entrypoint cost. Rust
includes projection, H60 CRC/publication/flush and fixture clock advancement.
"""
import json,re,statistics,subprocess
from check import ROOT,HERE,CRATE,CS,RS,run,env,SCRATCH
from corpus import base

def main():
 run('dotnet','build',HERE/'rs-pose-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
 run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','pose_oracle')
 meter=SCRATCH/'allocations.so';run('cc','-O2','-shared','-fPIC',HERE/'allocations.c','-o',meter)
 results=[]
 for sides in [2,4]:
  tape=base(sides=sides,n=200);tape.update(sample=False,iterations=1000);tape['peers']=[dict(id=700+j,ship=j)for j in range(200)];tape['steps']=[dict(tick=0)]
  path=SCRATCH/f'bench-{sides}.json';path.write_text(json.dumps(tape)+'\n')
  for pair in range(3):
   r=dict(sides=sides,pair=pair)
   for arm in (['rust','csharp']if pair%2==0 else ['csharp','rust']):
    e=env();cmd=['dotnet',str(CS),str(path),'bench']if arm=='csharp'else[str(RS),str(path),'bench']
    if arm=='rust':e['LD_PRELOAD']=str(meter)
    p=subprocess.run(cmd,cwd=ROOT,env=e,capture_output=True,text=True);assert p.returncode==0,p.stderr
    r[arm]={k:float(v)for k,v in re.findall(r'(\w+)=([\d.]+)',p.stdout)}
    if arm=='rust':
     match=re.search(r'rs_h62_pose_allocations calls=(\d+) requested_bytes=(\d+)',p.stderr);assert match,p.stderr
     r[arm].update(allocations=int(match[1]),requested_bytes=int(match[2]))
   results.append(r);print(json.dumps(r),flush=True)
  e=env();e['LD_PRELOAD']=str(meter);p=subprocess.run([str(RS),str(path),'bench','allocation-control'],cwd=ROOT,env=e,capture_output=True,text=True);assert p.returncode==0
  match=re.search(r'rs_h62_pose_allocations calls=(\d+) requested_bytes=(\d+)',p.stderr);assert match and int(match[1])>=1 and int(match[2])>=4096
  print(f'positive allocation control sides={sides}: {match.group(0)}',flush=True)
 (SCRATCH/'performance.json').write_text(json.dumps(results,indent=2)+'\n')
 for sides in [2,4]:
  rows=[r for r in results if r['sides']==sides]
  print(f"sides={sides} median ns/tick rust={statistics.median(r['rust']['ns_per_tick']for r in rows):.2f} csharp={statistics.median(r['csharp']['ns_per_tick']for r in rows):.2f}")
if __name__=='__main__':main()
