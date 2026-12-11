#!/usr/bin/env python3
"""Regenerate real C# dumps and schema; fail on drift by default (CI safe).
--write intentionally updates golden files and SHA256SUMS after an oracle review.
Does not run tests, mutate the operator environment, or load private artwork.
"""
import argparse
import fcntl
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

def dotnet(*args, **kwargs):
 # Lease individual .NET executions, never the checker or Rust build work.
 with open('/tmp/allegiance-test-tiers.lock','a') as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  return subprocess.run(['dotnet',*map(str,args)],**kwargs)

def schema_ledger_drift(schema, rows):
 from build_manifest import PREFIX, property_path
 expected={(owner,name):property_path(owner,name)
           for owner,members in schema['types'].items() if owner in PREFIX
           for name in members}
 actual={}
 errors=[]
 for row in rows:
  if row['kind']!='property':continue
  owner,name=row['owner_class'],row['name']
  key=(owner,name[0].lower()+name[1:])
  if key in actual:errors.append(f'duplicate ledger property: {owner}.{name}')
  actual[key]=property_path(owner,name) if owner in PREFIX else owner+'.'+name
 for key in sorted(expected.keys()-actual.keys()):
  errors.append(f'missing ledger property: {key[0]}.{key[1]} (path {expected[key]})')
 for key in sorted(actual.keys()-expected.keys()):
  errors.append(f'ledger property absent from schema: {key[0]}.{key[1]} (path {actual[key]})')
 for owner in sorted(schema['types'].keys()-PREFIX.keys()):
  errors.append(f'schema type has no manifest path mapping: {owner}')
 return errors

def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--no-build',action='store_true');args=p.parse_args()
 from build_manifest import build, ledger_rows
 rows=ledger_rows()
 errors=schema_ledger_drift(json.loads((HERE/'schema.v1.json').read_text()),rows)
 if errors:
  print('schema/ledger drift:\n'+'\n'.join(errors),file=sys.stderr);return 1
 if not args.no_build:dotnet('build',HERE.parent/'config-dump/config-dump.csproj','-v:q',cwd=ROOT,check=True)
 dll=HERE.parent/'config-dump/bin/Debug/net10.0/config-dump.dll'
 drift=[]
 def check(path,data):
  if args.write:path.write_bytes(data)
  elif not path.is_file() or path.read_bytes()!=data:drift.append(str(path.relative_to(ROOT)))
 result=dotnet(dll,'--schema',capture_output=True,check=True)
 errors=schema_ledger_drift(json.loads(result.stdout),rows)
 if errors:
  print('schema/ledger drift:\n'+'\n'.join(errors),file=sys.stderr);return 1
 check(HERE/'schema.v1.json',result.stdout)
 manifest=build()
 ledger_ids={row['owner_class']+'.'+row['name'] for row in rows}
 manifest_ids=[row['id'] for row in manifest['settings']]
 assert manifest['ledgerRows']==len(rows)==len(manifest_ids)==len(set(manifest_ids))
 assert set(manifest_ids)==ledger_ids, 'manifest must cover every ledger id'
 for row in manifest['settings']:
  if row['sensitive']:
   assert any(name in row['path'].lower() for name in ['secret','password','moderatoraccounts','publickeypem','enrollmentfile']),row['id']
 check(HERE/'manifest.v1.json',(json.dumps(manifest,indent=2,ensure_ascii=False)+'\n').encode())
 cases=json.loads((FIXTURES/'cases.json').read_text())
 with tempfile.TemporaryDirectory(prefix='rs-h17-') as td:
  for case in cases:
   request={k:v for k,v in case.items() if k not in ['name','source','exitCode']}
   request['workingDirectory']=str(FIXTURES/case['name'])
   path=Path(td)/'request.json';path.write_text(json.dumps(request))
   result=dotnet(dll,path,capture_output=True)
   if result.returncode!=case['exitCode']:
    print(f"{case['name']}: exit {result.returncode}, expected {case['exitCode']}: {result.stdout.decode()}",file=sys.stderr);return 1
   check(FIXTURES/case['name']/'expected.json',result.stdout)
 paths=[HERE/'schema.v1.json',HERE/'manifest.v1.json',HERE/'bindings.json',HERE/'supported.json',*sorted(FIXTURES.rglob('*'))]
 sums=''.join(f'{hashlib.sha256(path.read_bytes()).hexdigest()}  {path.relative_to(ROOT)}\n' for path in paths if path.is_file() and path.name!='SHA256SUMS')
 check(FIXTURES/'SHA256SUMS',sums.encode())
 if drift:
  print('C# config drift:\n'+'\n'.join(drift),file=sys.stderr);return 1
 print(f'config oracle: {len(cases)} fixtures, schema, manifest and SHA-256 receipts match')
 return 0
if __name__=='__main__':sys.exit(main())
