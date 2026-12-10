#!/usr/bin/env python3
"""Strict original-C# / production-Rust / persistent artifact differential."""
import argparse,csv,fcntl,hashlib,itertools,json,os,re,shutil,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
CRATE=ROOT/'src/Allegiance.Server.Rust';WORK=ROOT/'.scratch/rs-h66/oracle'

def env():
 e=os.environ.copy();e.update(TMPDIR='/tmp',CARGO_HOME='/tmp/rs-h41-cargo',NuGetAudit='false',DOTNET_TieredCompilation='0',DOTNET_PROCESSOR_COUNT='4');e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];return e

def run(*cmd,extra_env=None):
 environment=env();environment.update(extra_env or {})
 p=subprocess.run(list(map(str,cmd)),cwd=ROOT,env=environment,capture_output=True)
 if p.returncode:raise RuntimeError((p.stdout+p.stderr).decode(errors='replace')[-4500:].replace(str(ROOT),'.'))
 return p

def difference(name,a,b):
 if a==b:return None
 if name.endswith('.bin'):
  offset=next((n for n,(x,y) in enumerate(zip(a,b)) if x!=y),min(len(a),len(b)))
  return dict(file=name,line=1,field=f'capture byte[{offset}]',expected=a[offset:offset+8].hex(),actual=b[offset:offset+8].hex())
 aa=a.decode().splitlines();bb=b.decode().splitlines()
 for line,(x,y) in enumerate(itertools.zip_longest(aa,bb),1):
  if x==y:continue
  field='line/order/count'
  if name.endswith('.csv') and x is not None and y is not None:
   xx=next(csv.reader([x]));yy=next(csv.reader([y]));col=next((j for j,(v,w) in enumerate(itertools.zip_longest(xx,yy)) if v!=w),0)
   header=['window_start_unix','window_seconds','bucket','count','mean_ms','p95_ms','max_ms','total_ms']
   key=xx[col].split('=',1)[0] if '=' in xx[col] else header[col] if col<len(header) else 'value'
   field=f'column[{col+1}] {key}'
  elif x and 'more unsupported-fmid messages suppressed' in x:field='suppressed'
  elif name.endswith('.jsonl'):
   try:
    expected=json.loads(x);actual=json.loads(y)
    field=next((k for k,v in expected.items() if actual.get(k)!=v),'property order/format')
   except (ValueError,TypeError):field='json bytes'
  return dict(file=name,line=line,field=field,expected=(x or '<missing>')[:180],actual=(y or '<missing>')[:180])

def files(root):return {str(p.relative_to(root)):p.read_bytes() for p in sorted(root.rglob('*')) if p.is_file()}
def compare(expected,actual,label):
 for name in sorted(set(expected)|set(actual)):
  if name not in expected or name not in actual:
   raise AssertionError(label+': '+json.dumps(dict(file=name,line=0,field='artifact presence',expected=name in expected,actual=name in actual)))
  diff=difference(name,expected.get(name,b''),actual.get(name,b''))
  if diff:raise AssertionError(label+': '+json.dumps(diff))

def owned():
 paths=[p for p in HERE.rglob('*') if p.is_file() and not {'obj','bin','__pycache__'} & set(p.relative_to(HERE).parts) and p.name!='manifest.json']
 paths += [CRATE/'src/service/metrics.rs',*(CRATE/'src/service/metrics').rglob('*.rs'),ROOT/'tests/Allegiance.Server.Rust.Tests/metrics.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/metrics_alloc.rs']
 return {str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(paths)}

def driver(binary,tape,dest):
 if dest.exists():shutil.rmtree(dest)
 dest.mkdir(parents=True)
 result=run(*binary,tape,dest,extra_env={"DOTNET_PROCESSOR_COUNT":str(json.loads(tape.read_text()).get("concurrency",4))})
 (dest/'stdout.log').write_bytes(result.stdout);(dest/'stderr.log').write_bytes(result.stderr)
 return files(dest)

def main():
 parser=argparse.ArgumentParser();parser.add_argument('--write',action='store_true');parser.add_argument('--no-build',action='store_true');parser.add_argument('--debug',action='store_true');parser.add_argument('--negative-controls',action='store_true');parser.add_argument('--parsers',action='store_true');args=parser.parse_args()
 WORK.mkdir(parents=True,exist_ok=True);mode='debug' if args.debug else 'release'
 if not args.no_build:
  run('dotnet','build',HERE/'rs-metrics-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
  run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked',*([] if args.debug else ['--release']),'--example','metrics_oracle')
 rust=[CRATE/f'target/{mode}/examples/metrics_oracle'];cs=['dotnet',HERE/'bin/Release/net10.0/rs-metrics-oracle.dll']
 tapes=sorted((HERE/'scripts').glob('*.json'))
 # Lock only .NET executions; never wrap this check.py or its builds in flock.
 with open('/tmp/allegiance-test-tiers.lock','w') as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  for tape in tapes:driver(cs,tape,WORK/'cs'/tape.stem)
  fcntl.flock(lock,fcntl.LOCK_UN)
 for tape in tapes:
  actual=driver(rust,tape,WORK/'rs'/tape.stem);expected=files(WORK/'cs'/tape.stem);compare(expected,actual,tape.stem)
  golden=HERE/'goldens'/tape.stem
  if args.write:
   if golden.exists():shutil.rmtree(golden)
   golden.mkdir(parents=True)
   for name,data in expected.items():p=golden/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(data)
  else:
   if not golden.is_dir():raise AssertionError(f'{tape.stem}: missing persistent golden')
   compare(files(golden),expected,tape.stem+' golden')
  print(f'{tape.stem}: {len(actual)} artifacts / {sum(map(len,actual.values()))} bytes original C# == Rust == golden',flush=True)
 if args.parsers:
  from parsers import check
  check(WORK)
 if args.negative_controls:
  from mutants import check
  check(mode)
 manifest=HERE/'manifest.json'
 if args.write:manifest.write_text(json.dumps(owned(),indent=2)+'\n')
 elif json.loads(manifest.read_text())!=owned():raise AssertionError('owned-source manifest stale')
 print(f'PASS {len(tapes)} tapes; byte-exact stdout stderr capture JSONL CSV; no shared-file pins')
if __name__=='__main__':main()
