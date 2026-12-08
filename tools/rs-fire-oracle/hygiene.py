#!/usr/bin/env python3
"""Working-tree scope, public evidence and documentation checks for RS-H41."""
import csv,hashlib,json,re,subprocess
from pathlib import Path
import check
ROOT=check.ROOT

def main():
    receipt={'startedUtc':check.clock()}
    commands=[['python3','tools/check-glossary-links.py'],['python3','scripts/parity-scorecard.py'],['python3','scripts/parity-scorecard.py','docs/parity/rs-h41-fire.csv'],['bash','scripts/publish-guard.sh','e133d04e','HEAD']]
    receipt['checks']=[]
    for command in commands:
        r=subprocess.run(command,cwd=ROOT,capture_output=True,text=True)
        output=(r.stdout+r.stderr).replace(str(ROOT),'$REPO').replace(str(Path.home()),'$HOME')
        receipt['checks'].append({'command':command,'exit':r.returncode,'output':output[-5000:]});assert r.returncode==0,output
    changed=set(check.run('git','diff','--name-only').decode().splitlines())|set(check.run('git','ls-files','--others','--exclude-standard').decode().splitlines())
    changed.discard('RS-H41_BRIEF.md')
    allowed=lambda p:p in ['GLOSSARY.md','src/Allegiance.Server.Rust/Cargo.toml','src/Allegiance.Server.Rust/src/sim.rs','src/Allegiance.Server.Rust/src/sim/fire.rs','docs/parity/rs-h41-fire.csv','docs/reports/RS_H41_WEAPONS_DAMAGE.md','docs/plans/rust-server/ledger/changes.csv'] or p.startswith(('src/Allegiance.Server.Rust/src/sim/fire/','tools/rs-fire-oracle/','docs/reports/RS_H41_assets/','tests/Allegiance.Server.Rust.Tests/fixtures/fire/')) or p in ['tests/Allegiance.Server.Rust.Tests/fire.rs','tests/Allegiance.Server.Rust.Tests/fire_alloc.rs']
    unexpected=[p for p in sorted(changed) if not allowed(p)]
    receipt['changedPaths']=sorted(changed);receipt['unexpectedPaths']=unexpected;assert not unexpected,unexpected
    assert not check.run('git','diff','--cached','--name-only'),'staging area changed'
    # Shared registries retain exactly the authorized additive declarations.
    sim=check.run('git','diff','--','src/Allegiance.Server.Rust/src/sim.rs').decode();assert [x for x in sim.splitlines() if x.startswith('+') and not x.startswith('+++') and x!='+']==['+pub mod fire;']
    cargo=check.run('git','diff','--','src/Allegiance.Server.Rust/Cargo.toml').decode();assert not [x for x in cargo.splitlines() if x.startswith('-') and not x.startswith('---')]
    assert '[dependencies]' not in '\n'.join(x[1:] for x in cargo.splitlines() if x.startswith('+') and not x.startswith('+++'))
    bad=[]
    for name in sorted(changed):
        path=ROOT/name
        if not path.is_file() or path.suffix=='.gz':continue
        text=path.read_text(errors='replace')
        if re.search(r'/ho'+r'me/|/Us'+r'ers/|[A-Z]:\\Us'+r'ers\\',text):bad.append((name,'absolute home path'))
        if re.search(r'-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|\b(?:ghp|github_pat|sk-proj)-[A-Za-z0-9_]{16,}',text):bad.append((name,'key/token material'))
        if re.search(r'\b(?:10(?:\.\d{1,3}){3}|192\.168(?:\.\d{1,3}){2}|172\.(?:1[6-9]|2\d|3[01])(?:\.\d{1,3}){2})\b',text):bad.append((name,'private network address'))
        if re.search(r'\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b',text):bad.append((name,'email address'))
    receipt['hygieneFindings']=bad;assert not bad,bad
    # Evidence means committed synthetic fixtures and report receipts, excluding
    # source code and ignored raw/private scratch outputs.
    evidence=[p for folder in ['tests/Allegiance.Server.Rust.Tests/fixtures/fire','docs/reports/RS_H41_assets'] for p in (ROOT/folder).rglob('*') if p.is_file()]
    receipt['evidenceBytes']=sum(p.stat().st_size for p in evidence);assert receipt['evidenceBytes']<=2000000
    rows=list(csv.reader((ROOT/'docs/plans/rust-server/ledger/changes.csv').open(newline='')));assert all(len(row)==11 for row in rows)
    added=list(csv.reader(line[1:] for line in check.run('git','diff','--','docs/plans/rust-server/ledger/changes.csv').decode().splitlines() if line.startswith('+') and not line.startswith('+++')))
    assert added and all(len(row)==11 and row[0]=='PENDING' and row[6]=='RS-H41' for row in added)
    receipt['newLedgerRows']=len(added)
    parity=(ROOT/'docs/parity/rs-h41-fire.csv').read_bytes();assert b'\r' not in parity
    receipt['parityRows']=len(list(csv.reader(parity.decode().splitlines())))-1
    manifest=json.loads((check.FIXTURES/'manifest.json').read_text())
    prohibited={'Cargo.toml','Cargo.lock','lib.rs','sim.rs','collision.rs','service.rs','session.rs','rules.rs','net.rs'}
    assert not [p for p in manifest['ownedSources'] if Path(p).name in prohibited or 'ledger/' in p or p.endswith('GLOSSARY.md')]
    receipt['ownedManifestPins']=len(manifest['ownedSources']);receipt['endedUtc']=check.clock()
    (ROOT/'docs/reports/RS_H41_assets/hygiene.json').write_text(json.dumps(receipt,indent=2)+'\n')
    print('RS-H41 scope/hygiene/documentation clean; '+str(receipt['evidenceBytes'])+' evidence bytes')
if __name__=='__main__':main()
