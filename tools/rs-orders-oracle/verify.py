#!/usr/bin/env python3
"""Run requested RS-H45 gates, retain full scratch logs and compact receipts."""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import time
ROOT=Path(__file__).resolve().parents[2]
class check:
    ROOT=ROOT
    CRATE=ROOT/"src/Allegiance.Server.Rust"
    SCRATCH=ROOT/".scratch/rs-h45"
    @staticmethod
    def clock():
        return subprocess.check_output(["date","-u","+%Y-%m-%dT%H:%M:%SZ"],text=True).strip()
    @staticmethod
    def env():
        e=os.environ.copy(); e["TMPDIR"]="/tmp";e["DOTNET_TieredCompilation"]="0"
        e["PATH"]=str(Path.home()/".cargo/bin")+os.pathsep+e["PATH"]; e["CARGO_HOME"]="/tmp/rs-h41-cargo"; e["NUGET_PACKAGES"]=str(ROOT/".scratch/rs-h45/nuget"); e["NUGET_FALLBACK_PACKAGES"]=str(Path.home()/".nuget/packages"); e["NUGET_HTTP_CACHE_PATH"]=str(ROOT/".scratch/rs-h45/nuget-http")
        return e

def main():
    p=argparse.ArgumentParser();p.add_argument('phase',choices=['rust','managed','oracles','fast','isolates','tools']);a=p.parse_args()
    e=check.env();e.setdefault('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork');e.setdefault('ALLEGIANCE_NATIVE_SRC_PATH','/srv/corpus/Allegiance/src');e['NuGetAudit']='false'
    root=check.ROOT;out=root/'docs/reports/RS_H45_assets';out.mkdir(parents=True,exist_ok=True);scratch=check.SCRATCH/'verification';scratch.mkdir(parents=True,exist_ok=True)
    commands=[]
    if a.phase=='rust':
        commands=[('fmt',['cargo','fmt','--manifest-path',str(check.CRATE/'Cargo.toml'),'--check'],False),
            ('clippy',['cargo','clippy','--manifest-path',str(check.CRATE/'Cargo.toml'),'--workspace','--all-targets','--locked','--','-D','warnings'],False)]
        for i in range(3):
            commands.append((f'new-tests-{i+1}',['cargo','test','--manifest-path',str(check.CRATE/'Cargo.toml'),'--locked','--test','orders','--test','orders_alloc'],False))
            commands.append((f'workspace-{i+1}',['cargo','test','--manifest-path',str(check.CRATE/'Cargo.toml'),'--workspace','--locked'],False))
        commands.append(('cargo-deny',['cargo','deny','--manifest-path',str(check.CRATE/'Cargo.toml'),'--locked','check'],False))
    elif a.phase=='managed':
        commands=[('solution',['dotnet','build','AllegianceCore.slnx','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q'],True),('tools',['tools/build-tools.sh'],True)]
        for cls in ['P928AllocationTests','ShipKinematicsGoldenTests']:
            for i in range(3):commands.append((f'{cls}-{i+1}',['dotnet','test','tests/Allegiance.Core.Tests/Allegiance.Core.Tests.csproj','--no-build','--filter',f'FullyQualifiedName~{cls}','--settings','tools/test-tiers/sequential.runsettings','--logger',f'trx;LogFileName={cls}-{i+1}.trx','--results-directory',str(scratch),'--nologo'],True))
    elif a.phase=='tools':
        commands=[('tools',['tools/build-tools.sh'],True)]
    elif a.phase=='oracles':
        paths=['rs-igc-oracle/check.py','rs-igc-oracle/check_h24.py','rs-cvh-oracle/check.py','rs-oracle/bundles/check.py','rs-oracle/schema/check.py','rs-tcp-oracle/check.py','rs-ingress-oracle/check.py','rs-output-oracle/check.py','rs-udp-oracle/check.py','rs-udp-oracle/schedule/check.py','rs-ws-oracle/check.py','rs-motion-oracle/check.py','rs-directory-oracle/check.py','rs-directory-oracle/live.py','rs-stage-oracle/check.py','rs-broadphase-oracle/check.py','rs-identity-oracle/check.py','rs-identity-oracle/live.py','rs-logon-oracle/check.py','rs-logon-oracle/live.py','rs-crypto-vectors/check.py','rs-narrowphase-oracle/check.py','rs-join-oracle/check.py','rs-join-oracle/live.py','rs-contacts-oracle/check.py','rs-equipment-oracle/check.py','rs-team-oracle/check.py','rs-team-oracle/live.py','rs-fire-oracle/check.py','rs-economy-oracle/check.py','rs-expendable-oracle/check.py','rs-treasure-oracle/check.py','rs-social-oracle/check.py','rs-social-oracle/live.py','rs-dock-oracle/check.py','rs-visibility-oracle/check.py']
        for x in paths:
            base=['python3','tools/'+x]+(['--private'] if x=='rs-oracle/bundles/check.py' else [])
            if x in ['rs-identity-oracle/check.py','rs-logon-oracle/check.py','rs-join-oracle/check.py','rs-team-oracle/check.py','rs-social-oracle/check.py']:
                commands.append((x.replace('/','-').replace('.py','')+'-write',base+['--write'],False))
            commands.append((x.replace('/','-').replace('.py','')+'-strict',base,False))
        for x in ['rs-publisher-oracle/check.py','rs-publisher-oracle/live.py','rs-transit-oracle/check.py']:
            commands.append((x.replace('/','-').replace('.py',''),['python3','tools/'+x],False))
    elif a.phase=='isolates':
        for cls,project in [('P1074KeyboardTests.Engaged_browser_autopilot_reads_new_shared_selections','Allegiance.ClientCore.Game.Browser.Tests')]:
            for i in range(3):commands.append((f'{cls}-{i+1}',['dotnet','test',f'tests/{project}/{project}.csproj','--no-build','--filter',f'FullyQualifiedName~{cls}','--settings','tools/test-tiers/sequential.runsettings','--logger',f'trx;LogFileName={cls}-{i+1}.trx','--results-directory',str(scratch),'--nologo'],True))
    else:commands=[('fast',['tools/run-tests.sh','--tier','fast','--no-build','--results-dir',str(scratch/'fast')],False)]
    receipts=[]
    for name,cmd,lock_needed in commands:
        start=check.clock();print(start+' START '+name,flush=True);wall=time.monotonic();path=scratch/(name+'.log')
        with path.open('wb') as log:
            if lock_needed:
                with open('/tmp/allegiance-test-tiers.lock','a') as lock:
                    fcntl.flock(lock,fcntl.LOCK_EX);r=subprocess.run(cmd,cwd=root,env=e,stdout=log,stderr=subprocess.STDOUT)
            else:r=subprocess.run(cmd,cwd=root,env=e,stdout=log,stderr=subprocess.STDOUT)
        blob=path.read_bytes();text=blob.decode(errors='replace').replace(str(root),'$REPO').replace(str(Path.home()),'$HOME')
        # Full logs remain ignored; retain actual diagnostic and summary lines.
        lines=text.splitlines();keep=[line for line in lines if re.search(r'error|warning|FAILED|FAIL|error:|test result:|passed|Passed|failed|Failed|skipped|Skipped|clean|match|equal|caught|negative|built|Warning\(s\)|Error\(s\)|no such command|hash|SHA',line,re.I)]
        compact='\n'.join(keep[-90:] if keep else lines[-30:])
        row=dict(name=name,command=[str(x).replace(str(root),'$REPO') for x in cmd],startedUtc=start,endedUtc=check.clock(),seconds=round(time.monotonic()-wall,3),exit=r.returncode,output=compact[-18000:],fullOutputSha256=hashlib.sha256(blob).hexdigest())
        receipts.append(row);(out/(a.phase+'.json')).write_text(json.dumps(receipts,indent=2)+'\n');print(f"{row['endedUtc']} END {name}: exit={r.returncode} seconds={row['seconds']}",flush=True)
    print(a.phase+': '+str(sum(x['exit']==0 for x in receipts))+'/'+str(len(receipts))+' commands passed',flush=True)
if __name__=='__main__':main()
