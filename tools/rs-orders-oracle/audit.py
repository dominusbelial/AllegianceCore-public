#!/usr/bin/env python3
"""Owned-tree documentation, classifier/CSV, scope and publication checks."""
import argparse,csv,gzip,hashlib,io,json,re,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'docs/reports/RS_H45_assets'
BASE='d926a3a7'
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
  for row in rows:row[0]='PENDING';row[6]='RS-H45';row[9]='Codex audit; independent review pending';row[10]='classified'
  evidence='tools/rs-orders-oracle/check.py; docs/reports/RS_H45_ORDERS_FLIGHT_AI.md'
  for symbol,contract,cite,impact in [
   ('sim/orders command slots queue acceptance expiry and defaults','RS-H45/slots','Igc/shipIGC.h:721-790; WinTrek/WinTrek.cpp:10583-10727','implementation'),
   ('sim/orders native waypoint controls target visibility and legacy travel','RS-H45/planning','Igc/common.cpp:894-1011; Igc/common.cpp:1157-2333','implementation'),
   ('sim/orders H43 H44 shared navigation and ripcord intent','RS-H45/navigation','Igc/shipIGC.cpp:3974-4390; no foreign source accessor needed','implementation'),
   ('sim/orders wingman flight sight memory and accepted pursuit','RS-H45/combat','Igc/shipIGC.cpp:2350-2790; H46 jobs and H56 dispatch remain separate','implementation'),
   ('Original scratch pristine C# raw-state differential and private class sweep','RS-H45/differential','port-only: original entrypoints; private counts and hashes only','verification'),
   ('Live sourced H35 H45 shared equipment and mission RNG','RS-H45/live','port-only: retain all 1200 H36 combat clocks and control rows','verification'),
   ('Compiled validation and zero-draw dodge-order controls','RS-H45/negative','port-only: C# Dodge has no RNG draws; candidate reversal is the explicit equivalent control','verification'),
   ('Release timing zero allocation and repository qualification','RS-H45/performance','port-only: 200 ordered ships; local report only; no production backend','verification'),
   ('Cargo targets glossary parity and concise receipt','RS-H45/docs','port-only: additive shared edits; no dependencies operator settings or production C# edits','documentation'),
  ]:rows.append(['PENDING',symbol,contract,cite,evidence,impact,'RS-H45','next review (<=2 working days)','','independent review pending','classified'])
  with LEDGER.open('a',newline='')as f:csv.writer(f,lineterminator='\n').writerows(rows)
  all_rows=list(csv.reader(io.StringIO(LEDGER.read_text())));assert all(len(row)==11 for row in all_rows)
  assert all(row[0]=='PENDING'and row[6]=='RS-H45'for row in rows)
  assert LEDGER.read_bytes().startswith(original)
  (OUT/'classifier.json').write_text(json.dumps({'startedUtc':start,'endedUtc':clock(),'classifier':r,'appendedRows':rows,'totalRows':len(all_rows)-1,'allRowsHaveElevenFields':True,'allNewOwners':'RS-H45','allNewCommits':'PENDING'},indent=2)+'\n')
 start=clock();checks=[run('python3','tools/check-glossary-links.py'),run('python3','scripts/parity-scorecard.py'),run('python3','scripts/parity-scorecard.py','docs/parity/rs-h45-orders.csv'),run('git','diff','--check'),run('bash','scripts/publish-guard.sh',BASE,'HEAD')]
 assert all(c['exit']==0 for c in checks),checks
 parity=(ROOT/'docs/parity/rs-h45-orders.csv').read_bytes();assert b'\r'not in parity
 (OUT/'documentation.json').write_text(json.dumps({'startedUtc':start,'endedUtc':clock(),'checks':checks,'parityLfOnly':True},indent=2)+'\n')
 owned=[]
 for prefix in ['tools/rs-orders-oracle','src/Allegiance.Server.Rust/src/sim/orders','tests/Allegiance.Server.Rust.Tests/fixtures/orders','docs/reports/RS_H45_assets']:
  owned.extend(p for p in (ROOT/prefix).rglob('*')if p.is_file()and not {'bin','obj','__pycache__'}&set(p.parts))
 owned+=[ROOT/'src/Allegiance.Server.Rust/src/sim/orders.rs',ROOT/'docs/parity/rs-h45-orders.csv',ROOT/'docs/reports/RS_H45_ORDERS_FLIGHT_AI.md']
 owned+=list((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('orders*.rs'))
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
 evidence=sum(p.stat().st_size for p in owned if '/fixtures/orders/'in p.as_posix()or '/RS_H45_assets/'in p.as_posix());assert evidence<=2_000_000,evidence
 status=subprocess.check_output(['git','status','--porcelain','--untracked-files=all'],cwd=ROOT).decode().splitlines();allowed=['tools/rs-orders-oracle/','src/Allegiance.Server.Rust/src/sim/orders','tests/Allegiance.Server.Rust.Tests/orders','tests/Allegiance.Server.Rust.Tests/fixtures/orders/','docs/reports/RS_H45','docs/parity/rs-h45-orders.csv','GLOSSARY.md','src/Allegiance.Server.Rust/Cargo.toml','src/Allegiance.Server.Rust/src/sim.rs','docs/plans/rust-server/ledger/changes.csv','docs/TEST_FLAKES.md','RS-H45_BRIEF.md']
 assert all(any(line[3:].startswith(p)for p in allowed)for line in status),status
 (OUT/'hygiene.json').write_text(json.dumps({'startedUtc':start,'endedUtc':clock(),'head':BASE,'indexUnchanged':True,'scannedFiles':len(owned),'findings':findings,'evidenceBytes':evidence,'scopeClean':True,'noDependencyOrProductionCsharpChanges':True},indent=2)+'\n')
 print('H44 audit: CSV, glossary, parity, scope and hygiene passed; evidence bytes='+str(evidence))
if __name__=='__main__':main()
