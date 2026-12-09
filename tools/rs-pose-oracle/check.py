#!/usr/bin/env python3
"""Strict C# production ↔ Rust ↔ persistent golden differential.

Use --write once to generate goldens under this directory, then run strict.
No fixture dependency is stored only in .scratch. The owned-source manifest
excludes all shared files; production oracle source hashes are receipt data.
"""
import argparse,fcntl,hashlib,itertools,json,os,subprocess,sys
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
CRATE=ROOT/'src/Allegiance.Server.Rust';SCRATCH=ROOT/'.scratch/rs-h62'
CS=HERE/'bin/Release/net10.0/rs-pose-oracle.dll';RS=CRATE/'target/release/examples/pose_oracle'
def env():
 e=os.environ.copy();e.update(TMPDIR='/tmp',CARGO_HOME='/tmp/rs-h41-cargo',DOTNET_TieredCompilation='0',NuGetAudit='false');e['PATH']=str(Path.home()/'.cargo/bin')+os.pathsep+e['PATH'];return e
def run(*cmd,**kw):
 p=subprocess.run(list(map(str,cmd)),env=env(),cwd=ROOT,capture_output=True,**kw)
 if p.returncode:raise RuntimeError((p.stdout+p.stderr).decode(errors='replace')[-5000:])
 return p.stdout
def records(data):
 result={};pos=0
 while pos+4<len(data):
  length=int.from_bytes(data[pos:pos+2],'little');kind=int.from_bytes(data[pos+2:pos+4],'little')
  if length<4 or pos+length>len(data)-4:break
  if kind in [175,176]:
   start=pos+int.from_bytes(data[pos+8:pos+10],'little');size=int.from_bytes(data[pos+10:pos+12],'little');width=39 if kind==176 else 8
   result['heavy'if kind==176 else'light']=[int.from_bytes(data[j:j+2],'little',signed=True)for j in range(start,start+size,width)]
  pos+=length
 return result
def difference(a,b):
 for n,(x,y)in enumerate(itertools.zip_longest(a.decode().splitlines(),b.decode().splitlines())):
  if x==y:continue
  xx=(x or '').split('|');yy=(y or '').split('|');tick=xx[0]if xx else '?';kind=xx[1]if len(xx)>1 else 'length';peer=xx[2]if len(xx)>2 else '?';ship='?';field=kind
  if kind=='frame'and len(xx)>5 and len(yy)>5:
   aa=bytes.fromhex(xx[5]);bb=bytes.fromhex(yy[5]);off=next((i for i,(p,q)in enumerate(zip(aa,bb))if p!=q),min(len(aa),len(bb)))
   fmid=int.from_bytes(aa[2:4],'little');field=f'bytes[{off}] fmid={fmid}'
   if fmid==176:
    start=int.from_bytes(aa[8:10],'little');end=int.from_bytes(aa[0:2],'little');pos=start+max(0,(off-start)//39)*39
    if pos+2<=end:ship=int.from_bytes(aa[pos:pos+2],'little',signed=True)
   elif fmid==78:ship=int.from_bytes(aa[8:10],'little',signed=True)
   rr,ss=records(aa),records(bb)
   for record_kind in ['heavy','light']:
    if rr.get(record_kind,[])!=ss.get(record_kind,[]):
     left,right=rr.get(record_kind,[]),ss.get(record_kind,[])
     pair=next((pair for pair in itertools.zip_longest(left,right)if pair[0]!=pair[1]))
     ship=pair[0]if pair[0]is not None else pair[1];field=record_kind+'.ship-order/count';break
  elif kind=='stamp':ship=xx[3];field='last-pose/has-pose/tier'
  elif kind=='deviation':ship=peer;peer='shared';field='deviation'
  return dict(row=n,tick=tick,recipient=peer,ship=ship,field=field,expected=x,actual=y)
 return None
def owned():
 paths=[p for p in HERE.rglob('*')if p.is_file()and not {'bin','obj','__pycache__','goldens'}&set(p.relative_to(HERE).parts)and p.name!='manifest.json']
 paths += [CRATE/'src/broadcast/pose.rs',*sorted((CRATE/'src/broadcast/pose').glob('*.rs')),ROOT/'tests/Allegiance.Server.Rust.Tests/pose.rs',ROOT/'tests/Allegiance.Server.Rust.Tests/pose_alloc.rs']
 return {str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest()for p in sorted(paths)}
def mutant(name,old,new,file):
 d=SCRATCH/'mutants'/name;d.mkdir(parents=True,exist_ok=True);home=d/'src/broadcast/pose';home.mkdir(parents=True,exist_ok=True)
 for n in ['cadence.rs','encode.rs']:(home/n).write_text((CRATE/'src/broadcast/pose'/n).read_text())
 (home/'mod.rs').write_text((CRATE/'src/broadcast/pose.rs').read_text())
 p=home/('mod.rs'if file=='pose.rs'else Path(file).name);s=p.read_text();assert old in s;p.write_text(s.replace(old,new))
 (d/'src/lib.rs').write_text('pub use baseline::{session,sim,wire};\npub mod broadcast { pub use baseline::broadcast::publisher; pub mod pose; }\n')
 (d/'Cargo.toml').write_text(f'''[package]\nname="pose-mutant"\nversion="0.1.0"\nedition="2024"\n[workspace]\n[lib]\nname="allegiance_server"\n[dependencies]\nbaseline={{package="allegiance-server",path={json.dumps(str(CRATE))}}}\nserde_json="1"\n[[example]]\nname="pose_oracle"\npath={json.dumps(str(HERE/'main.rs'))}\n''')
 run('cargo','build','--release','--manifest-path',d/'Cargo.toml','--target-dir',SCRATCH/'mutants/target','--example','pose_oracle')
 return SCRATCH/'mutants/target/release/examples/pose_oracle'
def main():
 p=argparse.ArgumentParser();p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');p.add_argument('--negative-controls',action='store_true');args=p.parse_args();SCRATCH.mkdir(parents=True,exist_ok=True)
 if not args.no_build:
  run('dotnet','build',HERE/'rs-pose-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
  run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--release','--example','pose_oracle')
 count=0
 for script in sorted((HERE/'scripts').glob('*.json')):
  cs=run('dotnet',CS,script);rs=run(RS,script);diff=difference(cs,rs)
  if diff:raise RuntimeError(script.name+': '+json.dumps(diff))
  golden=HERE/'goldens'/(script.stem+'.trace')
  if args.write:golden.write_bytes(cs)
  elif not golden.exists() or golden.read_bytes()!=cs:raise RuntimeError(f'{golden.name}: stale/missing golden')
  print(f'{script.stem}: {len(cs.splitlines())} rows production C# == Rust == golden');count+=1
 manifest=HERE/'manifest.json'
 if args.write:manifest.write_text(json.dumps(owned(),indent=2)+'\n')
 elif json.loads(manifest.read_text())!=owned():raise RuntimeError('owned-source manifest stale')
 if args.negative_controls:
  controls=[('age-floor-ignored','let due = now - s.last_pose >= 1. / hz;','let due = false;','pose/cadence.rs','age-floor-starvation'),('quota-off-by-one','let served_limit = heavy_count + 2;','let served_limit = heavy_count + 3;','pose.rs','quota-ties-density')]
  for name,old,new,file,tape in controls:
   binary=mutant(name,old,new,file);script=HERE/'scripts'/(tape+'.json');diff=difference(run('dotnet',CS,script),run(binary,script));assert diff and diff['ship']!='?',name+' survived or unnamed ship';(SCRATCH/(name+'.json')).write_text(json.dumps(diff,indent=2)+'\n');print(name+': caught '+json.dumps({k:v for k,v in diff.items()if k not in ['expected','actual']}))
 print(f'PASS {count} tapes; ordered pose bytes, keys, guarantees, latches, deviations and age bands')
if __name__=='__main__':main()
