#!/usr/bin/env python3
"""Validate the owned RS-H38 working tree without staging or committing."""
import csv
import gzip
import json
from pathlib import Path
import re
import subprocess
import check

def run(*args):return check.run(*args)[0]

def main():
    root=check.ROOT;started=check.clock()
    paths=set(run('git','diff','--name-only','410e5a0e').decode().splitlines())
    paths.update(run('git','ls-files','--others','--exclude-standard').decode().splitlines())
    # User-supplied internal brief predates this task. Leave it untracked.
    paths.discard('RS-H38_BRIEF.md')
    allowed=['GLOSSARY.md','src/Allegiance.Server.Rust/Cargo.toml','src/Allegiance.Server.Rust/src/collision.rs',
        'src/Allegiance.Server.Rust/src/collision/narrowphase','tools/rs-narrowphase-oracle/',
        'tests/Allegiance.Server.Rust.Tests/narrowphase','tests/Allegiance.Server.Rust.Tests/fixtures/narrowphase/',
        'tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner/manifest.json',
        'docs/parity/rs-h38-narrowphase.csv','docs/plans/rust-server/ledger/changes.csv','docs/reports/RS_H38_','docs/TEST_FLAKES.md']
    assert all(any(p.startswith(a) for a in allowed) for p in paths),sorted(paths)
    # The brief explicitly requests every existing --write followed by strict.
    # H24's inherited manifest had one stale base-source hash. Permit only that
    # exact correction, with all scripts, goldens and other source pins fixed.
    manifest_path='tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner/manifest.json'
    old=json.loads(run('git','show','410e5a0e:'+manifest_path));new=json.loads((root/manifest_path).read_bytes())
    source='src/Allegiance.Server/Server.Lobby.cs'
    digest=check.sha((root/source).read_bytes())
    assert check.sha(run('git','show','410e5a0e:'+source))==digest,'production source changed'
    pins=next(v for v in old.values() if isinstance(v,list) and any(isinstance(x,dict) and x.get('Path')==source for x in v))
    next(x for x in pins if x.get('Path')==source)['Sha256']=digest
    assert old==new,'H24 refresh changed more than the stale base source hash'
    guard=(root/'scripts/publish-guard.sh').read_text();secret=re.search("SECRET_RE='([^']+)'",guard)[1]
    bad=[];media=[]
    media_re=re.search("MEDIA_RE='([^']+)'",guard)[1]
    for name in sorted(paths):
        p=root/name
        if not p.is_file():continue
        if re.search(media_re,name,re.I):media.append(name)
        blob=gzip.decompress(p.read_bytes()) if p.suffix=='.gz' else p.read_bytes()
        text=blob.decode(errors='replace')
        if name=='tools/rs-narrowphase-oracle/hygiene.py':continue # scanner definitions, like publish-guard's own exclusion
        # Existing ledger/glossary content is not a new public addition.
        if name in ['GLOSSARY.md','docs/plans/rust-server/ledger/changes.csv','docs/TEST_FLAKES.md']:
            diff=run('git','diff','410e5a0e','--',name).decode();text='\n'.join(x[1:] for x in diff.splitlines() if x.startswith('+') and not x.startswith('+++'))
        for pattern in [secret,r'/home/[A-Za-z0-9_-]+/',r'\b[\w.+-]+@(?:gmail|hotmail|yahoo)\.com\b',r'\b(?:10\.(?:\d{1,3}\.){2}\d{1,3}|192\.168\.\d{1,3}\.\d{1,3}|172\.(?:1[6-9]|2\d|3[01])\.\d{1,3}\.\d{1,3})\b']:
            if re.search(pattern,text):bad.append(name)
    assert not bad,('public content scan',sorted(set(bad)))
    assert not media,('new media needs review',media)
    assert run('git','diff','--cached','--name-only')==b'', 'index contains staged changes'
    ledger=list(csv.reader((root/'docs/plans/rust-server/ledger/changes.csv').open(newline='')))
    assert all(len(row)==11 for row in ledger),'ledger column count'
    owned=[row for row in ledger[1:] if row[6]=='RS-H38']
    assert owned and all(row[0]=='PENDING' for row in owned),'RS-H38 commit/owner'
    assert any('no watched path' in row[1] for row in owned),'missing classifier audit row'
    parity=root/'docs/parity/rs-h38-narrowphase.csv';assert b'\r' not in parity.read_bytes(),'parity LF only'
    evidence=sum(p.stat().st_size for base in [root/'tests/Allegiance.Server.Rust.Tests/fixtures/narrowphase',root/'docs/reports/RS_H38_assets'] for p in base.rglob('*') if p.is_file())
    assert evidence<=2_000_000,('evidence cap',evidence)
    row=dict(startedUtc=started,endedUtc=check.clock(),pathsChecked=len(paths),ledgerRows=len(ledger)-1,ownedLedgerRows=len(owned),parityRows=len(list(csv.reader(parity.open())))-1,evidenceBytes=evidence,
        secretPersonalHomePrivateAddressHits=0,newMedia=media,productionCsharpAndClientsChanged=False,indexUnchanged=True)
    target=root/'docs/reports/RS_H38_assets/hygiene.json';target.write_text(json.dumps(row,indent=2)+'\n');print(json.dumps(row))
if __name__=='__main__':main()
