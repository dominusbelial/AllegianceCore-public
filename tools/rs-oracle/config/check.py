#!/usr/bin/env python3
"""Regenerate real C# dumps and schema; fail on drift by default (CI safe).
--write intentionally updates golden files and SHA256SUMS after an oracle review.
Does not run tests, mutate the operator environment, or load private artwork.
"""
import argparse
import hashlib
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
HERE=Path(__file__).resolve().parent
FIXTURES=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/config'
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');args=p.parse_args()
 if not args.no_build:subprocess.run(['dotnet','build',str(HERE.parent/'config-dump/config-dump.csproj'),'-v:q'],cwd=ROOT,check=True)
 dll=HERE.parent/'config-dump/bin/Debug/net10.0/config-dump.dll'
 drift=[]
 def check(path,data):
  if args.write:path.write_bytes(data)
  elif not path.is_file() or path.read_bytes()!=data:drift.append(str(path.relative_to(ROOT)))
 result=subprocess.run(['dotnet',str(dll),'--schema'],capture_output=True,check=True)
 check(HERE/'schema.v1.json',result.stdout)
 from build_manifest import build
 manifest=build()
 assert manifest['ledgerRows']==353 and len({r['id'] for r in manifest['settings']})==353
 for row in manifest['settings']:
  if row['sensitive']:
   assert any(name in row['path'].lower() for name in ['secret','password','moderatoraccounts','publickeypem','enrollmentfile']),row['id']
 check(HERE/'manifest.v1.json',(json.dumps(build(),indent=2,ensure_ascii=False)+'\n').encode())
 cases=json.loads((FIXTURES/'cases.json').read_text())
 with tempfile.TemporaryDirectory(prefix='rs-h17-') as td:
  for case in cases:
   request={k:v for k,v in case.items() if k not in ['name','source','exitCode']}
   request['workingDirectory']=str(FIXTURES/case['name'])
   path=Path(td)/'request.json';path.write_text(json.dumps(request))
   result=subprocess.run(['dotnet',str(dll),str(path)],capture_output=True)
   if result.returncode!=case['exitCode']:
    print(f"{case['name']}: exit {result.returncode}, expected {case['exitCode']}: {result.stdout.decode()}",file=sys.stderr);return 1
   check(FIXTURES/case['name']/'expected.json',result.stdout)
 paths=[HERE/'schema.v1.json',HERE/'manifest.v1.json',HERE/'bindings.json',*sorted(FIXTURES.rglob('*'))]
 sums=''.join(f'{hashlib.sha256(path.read_bytes()).hexdigest()}  {path.relative_to(ROOT)}\n' for path in paths if path.is_file() and path.name!='SHA256SUMS')
 check(FIXTURES/'SHA256SUMS',sums.encode())
 if drift:
  print('C# config drift:\n'+'\n'.join(drift),file=sys.stderr);return 1
 print(f'config oracle: {len(cases)} fixtures, schema, manifest and SHA-256 receipts match')
 return 0
if __name__=='__main__':sys.exit(main())
