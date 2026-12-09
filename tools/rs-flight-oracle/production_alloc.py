"""Prove H56B adds no warmed request allocations beyond the H49 buy owner."""
import argparse,json,re,subprocess
import check,corpus

def main():
 p=argparse.ArgumentParser();p.add_argument('--no-build',action='store_true');a=p.parse_args()
 check.SCRATCH.mkdir(parents=True,exist_ok=True)
 path=check.SCRATCH/'production-alloc.json';path.write_text(json.dumps(corpus.routing(),separators=(',',':'))+'\n')
 if not a.no_build:check.run('cargo','build','--manifest-path',check.CRATE/'Cargo.toml','--locked','--release','--example','flight_oracle')
 meter=check.SCRATCH/'allocations.so';check.run('cc','-O2','-shared','-fPIC',check.HERE/'allocations.c','-o',meter)
 receipt=dict(start=check.clock(),commands=1000,workloads=[])
 for mode,control in [('swap',False),('direct-buy',False),('buy',False),('swap',True)]:
  e=check.env();e['LD_PRELOAD']=str(meter)
  cmd=[str(check.RS),str(path),'production-alloc',mode,'1000']+(['allocation-control']if control else[])
  r=subprocess.run(cmd,cwd=check.ROOT,env=e,capture_output=True)
  assert r.returncode==0,(r.stdout+r.stderr).decode()
  m=re.search(rb'rs_h56_flight_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m,r.stderr
  row=dict(mode=mode,control=control,calls=int(m[1]),bytes=int(m[2]));receipt['workloads'].append(row);print(json.dumps(row),flush=True)
 swap,direct,buy,control=receipt['workloads']
 assert swap['calls']==swap['bytes']==0,swap
 assert (buy['calls'],buy['bytes'])==(direct['calls'],direct['bytes']),(direct,buy)
 assert control['calls']==1000 and control['bytes']==4096000,control
 receipt['end']=check.clock();(check.SCRATCH/'production-allocations.json').write_text(json.dumps(receipt,indent=2)+'\n')
 print('H56B allocation proof clean: swaps zero; buys equal H49; meter control caught',flush=True)
if __name__=='__main__':main()
