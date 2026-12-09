#!/usr/bin/env python3
"""Production C# ↔ Rust ↔ persistent goldens; no shared-file manifest pins."""
import argparse,fcntl,gzip,hashlib,itertools,json,os,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
CRATE=ROOT/'src/Allegiance.Server.Rust';SCRATCH=ROOT/'.scratch/rs-h63'
CS=HERE/'bin/Release/net10.0/rs-events-oracle.dll';RS=CRATE/'target/release/examples/events_oracle'
def env():
 e=os.environ.copy();e.update(TMPDIR='/tmp',CARGO_HOME='/tmp/rs-h41-cargo',DOTNET_TieredCompilation='0',NuGetAudit='false');e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];return e
def run(*cmd,**kw):
 p=subprocess.run(list(map(str,cmd)),env=env(),cwd=ROOT,capture_output=True,**kw)
 if p.returncode:raise RuntimeError((p.stdout+p.stderr).decode(errors='replace')[-4000:])
 return p.stdout

def difference(a,b):
 for row,(x,y)in enumerate(itertools.zip_longest(a.decode().splitlines(),b.decode().splitlines())):
  if x==y:continue
  xx=(x or '').split('|');yy=(y or '').split('|');field='frame/order/count'
  if len(xx)>5 and len(yy)>5:
   aa=bytes.fromhex(xx[5]);bb=bytes.fromhex(yy[5]);off=next((i for i,(p,q)in enumerate(zip(aa,bb))if p!=q),min(len(aa),len(bb)));field=f'bytes[{off}] fmid={int.from_bytes(aa[2:4],"little")}'
  return dict(row=row,tick=xx[0]if xx else'?',recipient=xx[2]if len(xx)>2 else'?',field=field,expected=x,actual=y)
 return None

def owned():
 paths=[p for p in HERE.rglob('*')if p.is_file()and not {'bin','obj','__pycache__','goldens'}&set(p.relative_to(HERE).parts)and p.name!='manifest.json']
 paths += [CRATE/'src/broadcast/events.rs',*sorted((CRATE/'src/broadcast/events').glob('*.rs')),ROOT/'tests/Allegiance.Server.Rust.Tests/events.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/events_alloc.rs']
 return {str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest()for p in sorted(paths)if p.exists()}

def main():
 p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--debug',action='store_true');p.add_argument('--negative-controls',action='store_true');args=p.parse_args();SCRATCH.mkdir(parents=True,exist_ok=True)
 if not args.no_build:
  run('dotnet','build',HERE/'rs-events-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
  run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked',*([]if args.debug else['--release']),'--example','events_oracle')
 binary=CRATE/'target/debug/examples/events_oracle'if args.debug else RS
 count=0
 # The driver is a test run; honor the shared .NET tiers lock here, never
 # wrapping this script itself in flock (mutants/builds stay outside the lock).
 with open('/tmp/allegiance-test-tiers.lock','w')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  for script in sorted((HERE/'scripts').glob('*.json')):
   cs=run('dotnet',CS,script);rs=run(binary,script);diff=difference(cs,rs)
   if diff:raise RuntimeError(script.name+': '+json.dumps(diff))
   golden=HERE/'goldens'/(script.stem+'.trace.gz')
   if args.write:golden.write_bytes(gzip.compress(cs,mtime=0))
   elif not golden.exists()or gzip.decompress(golden.read_bytes())!=cs:raise RuntimeError(golden.name+': stale/missing golden')
   print(f'{script.stem}: {len(cs.splitlines())} rows production C# == Rust == golden',flush=True);count+=1
  fcntl.flock(lock,fcntl.LOCK_UN)
 if args.negative_controls:
  from mutants import check
  check()
 manifest=HERE/'manifest.json'
 if args.write:manifest.write_text(json.dumps(owned(),indent=2)+'\n')
 elif json.loads(manifest.read_text())!=owned():raise RuntimeError('owned-source manifest stale')
 print(f'PASS {count} tapes; per-recipient ordered bytes, stream keys and guarantees')
if __name__=='__main__':main()
