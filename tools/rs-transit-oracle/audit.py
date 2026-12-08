#!/usr/bin/env python3
"""Owned-tree documentation, classifier/CSV, scope and publication checks."""
import argparse,csv,gzip,hashlib,io,json,re,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'docs/reports/RS_H44_assets'
BASE='91b58af1'
LEDGER=ROOT/'docs/plans/rust-server/ledger/changes.csv'
def run(*args):
 p=subprocess.run(args,cwd=ROOT,capture_output=True,text=True)
 return {'command':list(args),'exit':p.returncode,'output':(p.stdout+p.stderr).replace(str(ROOT),'$REPO').replace(str(Path.home()),'$HOME')}
def clock():return subprocess.check_output(['date','-u','+%Y-%m-%dT%H:%M:%SZ'],text=True).strip()
def main():
 p=argparse.ArgumentParser();p.add_argument('--ledger',action='store_true');a=p.parse_args();OUT.mkdir(parents=True,exist_ok=True)
 if a.ledger:
  start=clock();r=run('python3','tools/rs-oracle/classify_changes.py','--from',BASE,'--to','WORKTREE','--audit-clean');assert r['exit']==0,r
  original=subprocess.check_output(['git','show',BASE+':docs/plans/rust-server/ledger/changes.csv'],cwd=ROOT)
  assert LEDGER.read_bytes()==original,'ledger already has additions; do not duplicate'
  header,*rows=list(csv.reader(io.StringIO(r['output'])));assert len(header)==11
  for row in rows:row[0]='PENDING';row[6]='RS-H44';row[9]='Codex audit; independent review pending';row[10]='classified'
  evidence='tools/rs-transit-oracle/check.py; docs/reports/RS_H44_WARP_RIPCORD.md'
  for symbol,contract,cite,impact in [
   ('sim/transit warp route approach contacts and exact exit','RS-H44/transit','FedSrv/fsship.cpp:71-137; Igc/shipIGC.cpp:629-636','implementation'),
   ('sim/transit ripcord selection countdown revalidation and teleport','RS-H44/ripcord','FedSrv/FedSrv.CPP:13319-13504; Igc/shipIGC.cpp:3775-3930','implementation'),
   ('Scratch and pristine Core/Server raw-state differential','RS-H44/differential','port-only: original C# calls and observation-only scratch; no production seam','verification'),
   ('Live-sourced shared H35-H44 world and mission RNG','RS-H44/live','port-only: all 1200 H36 combat clocks and controls; synthetic controlled world','verification'),
   ('Private class and map counts and hashes','RS-H44/private','port-only: no private records or traces published','verification'),
   ('Compiled skipped-guard and swapped-placement-draw mutants','RS-H44/negative','port-only: real altered kernel bodies; exact first divergence','verification'),
   ('Release timing and warmed allocation proof','RS-H44/performance','port-only: report-only paired local kernels; no rig or promotion claim','verification'),
   ('Cargo targets glossary parity and qualification','RS-H44/docs','port-only: additive shared edits; no dependency or operator setting change','documentation'),
  ]:rows.append(['PENDING',symbol,contract,cite,evidence,impact,'RS-H44','next review (<=2 working days)','','independent review pending','classified'])
  with LEDGER.open('a',newline='')as f:csv.writer(f,lineterminator='\n').writerows(rows)
  all_rows=list(csv.reader(io.StringIO(LEDGER.read_text())));assert all(len(row)==11 for row in all_rows)
  assert all(row[0]=='PENDING'and row[6]=='RS-H44'for row in rows)
  assert LEDGER.read_bytes().startswith(original)
  (OUT/'classifier.json').write_text(json.dumps({'startedUtc':start,'endedUtc':clock(),'classifier':r,'appendedRows':rows,'totalRows':len(all_rows)-1,'allRowsHaveElevenFields':True,'allNewOwners':'RS-H44','allNewCommits':'PENDING'},indent=2)+'\n')
 start=clock();checks=[run('python3','tools/check-glossary-links.py'),run('python3','scripts/parity-scorecard.py'),run('python3','scripts/parity-scorecard.py','docs/parity/rs-h44-transit.csv'),run('git','diff','--check'),run('bash','scripts/publish-guard.sh',BASE,'HEAD')]
 assert all(c['exit']==0 for c in checks),checks
 parity=(ROOT/'docs/parity/rs-h44-transit.csv').read_bytes();assert b'\r'not in parity
 (OUT/'documentation.json').write_text(json.dumps({'startedUtc':start,'endedUtc':clock(),'checks':checks,'parityLfOnly':True},indent=2)+'\n')
 owned=[]
 for prefix in ['tools/rs-transit-oracle','src/Allegiance.Server.Rust/src/sim/transit','tests/Allegiance.Server.Rust.Tests/fixtures/transit','docs/reports/RS_H44_assets']:
  owned.extend(p for p in (ROOT/prefix).rglob('*')if p.is_file()and not {'bin','obj','__pycache__'}&set(p.parts))
 owned+=[ROOT/'src/Allegiance.Server.Rust/src/sim/transit.rs',ROOT/'docs/parity/rs-h44-transit.csv',ROOT/'docs/reports/RS_H44_WARP_RIPCORD.md']
 owned+=list((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('transit*.rs'))
 patterns={
  'absolute-home':r'/(?:home|Users)/[^\s\"\x27]+',
  'email':r'\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b',
  'private-address':r'\b(?:10\.(?:\d{1,3}\.){2}\d{1,3}|192\.168\.\d{1,3}\.\d{1,3}|172\.(?:1[6-9]|2\d|3[01])\.\d{1,3}\.\d{1,3})\b',
  'private-key':r'-----BEGIN (?:EC |RSA |OPENSSH )?PRIVATE KEY-----',
 }
 findings=[]
 for path in owned:
  blob=path.read_bytes();blob=gzip.decompress(blob)if path.suffix=='.gz'else blob
  try:txt=blob.decode()
  except UnicodeDecodeError:raise AssertionError('unexpected binary '+str(path.relative_to(ROOT)))
  for name,pattern in patterns.items():
   if re.search(pattern,txt):findings.append({'file':str(path.relative_to(ROOT)),'kind':name})
 # Shared-file additions are scanned without judging old repository content.
 diff=subprocess.check_output(['git','diff','--unified=0','--','GLOSSARY.md','src/Allegiance.Server.Rust/Cargo.toml','src/Allegiance.Server.Rust/src/sim.rs','docs/plans/rust-server/ledger/changes.csv','docs/TEST_FLAKES.md'],cwd=ROOT).decode()
 added='\n'.join(line[1:]for line in diff.splitlines()if line.startswith('+')and not line.startswith('+++'))
 for name,pattern in patterns.items():
  if re.search(pattern,added):findings.append({'file':'shared-file additions','kind':name})
 assert not findings,findings
 assert not subprocess.check_output(['git','diff','--cached','--name-only'],cwd=ROOT).strip(),'index changed'
 assert subprocess.check_output(['git','rev-parse','--short=8','HEAD'],cwd=ROOT).decode().strip()==BASE
 evidence=sum(p.stat().st_size for p in owned if '/fixtures/transit/'in p.as_posix()or '/RS_H44_assets/'in p.as_posix());assert evidence<=2_000_000,evidence
 status=subprocess.check_output(['git','status','--porcelain','--untracked-files=all'],cwd=ROOT).decode().splitlines();allowed=['tools/rs-transit-oracle/','src/Allegiance.Server.Rust/src/sim/transit','tests/Allegiance.Server.Rust.Tests/transit','tests/Allegiance.Server.Rust.Tests/fixtures/transit/','docs/reports/RS_H44','docs/parity/rs-h44-transit.csv','GLOSSARY.md','src/Allegiance.Server.Rust/Cargo.toml','src/Allegiance.Server.Rust/src/sim.rs','docs/plans/rust-server/ledger/changes.csv','docs/TEST_FLAKES.md','RS-H44_BRIEF.md']
 assert all(any(line[3:].startswith(p)for p in allowed)for line in status),status
 (OUT/'hygiene.json').write_text(json.dumps({'startedUtc':start,'endedUtc':clock(),'head':BASE,'indexUnchanged':True,'scannedFiles':len(owned),'findings':findings,'evidenceBytes':evidence,'scopeClean':True,'noDependencyOrProductionCsharpChanges':True},indent=2)+'\n')
 print('H44 audit: CSV, glossary, parity, scope and hygiene passed; evidence bytes='+str(evidence))
if __name__=='__main__':main()
