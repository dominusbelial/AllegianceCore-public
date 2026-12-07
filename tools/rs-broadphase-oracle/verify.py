#!/usr/bin/env python3
"""Run requested RS-H37 gates, retain full scratch logs and compact receipts."""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import time
import check

def main():
    p=argparse.ArgumentParser();p.add_argument('phase',choices=['rust','managed','oracles','fast','isolation','npc-isolation']);a=p.parse_args()
    e=check.env();e.setdefault('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork');e.setdefault('ALLEGIANCE_NATIVE_SRC_PATH','/srv/corpus/Allegiance/src');e['NuGetAudit']='false'
    root=check.ROOT;out=root/'docs/reports/RS_H37_assets';out.mkdir(parents=True,exist_ok=True);scratch=check.SCRATCH/'verification';scratch.mkdir(parents=True,exist_ok=True)
    cargo=['cargo','--manifest-path',str(check.CRATE/'Cargo.toml')]
    commands=[]
    if a.phase=='rust':
        commands=[('fmt',['cargo','fmt','--manifest-path',str(check.CRATE/'Cargo.toml'),'--check'],False),
            ('clippy',['cargo','clippy','--manifest-path',str(check.CRATE/'Cargo.toml'),'--workspace','--all-targets','--locked','--','-D','warnings'],False)]
        for i in range(3):
            commands.append((f'new-tests-{i+1}',['cargo','test','--manifest-path',str(check.CRATE/'Cargo.toml'),'--locked','--test','broadphase','--test','broadphase_alloc'],False))
            commands.append((f'workspace-{i+1}',['cargo','test','--manifest-path',str(check.CRATE/'Cargo.toml'),'--workspace','--locked'],False))
        commands.append(('cargo-deny',['cargo','deny','--manifest-path',str(check.CRATE/'Cargo.toml'),'--locked','check'],False))
    elif a.phase=='managed':
        commands=[('solution',['dotnet','build','AllegianceCore.slnx','-p:NuGetAudit=false','--disable-build-servers','-nodeReuse:false','-p:UseSharedCompilation=false','-v:q'],True),('tools',['tools/build-tools.sh'],True)]
        for cls in ['P928AllocationTests','ShipKinematicsGoldenTests']:
            for i in range(3):commands.append((f'{cls}-{i+1}',['dotnet','test','tests/Allegiance.Core.Tests/Allegiance.Core.Tests.csproj','--no-build','--filter',f'FullyQualifiedName~{cls}','--settings','tools/test-tiers/sequential.runsettings','--logger',f'trx;LogFileName={cls}-{i+1}.trx','--results-directory',str(scratch),'--nologo'],True))
    elif a.phase=='oracles':
        paths=['rs-igc-oracle/check.py','rs-igc-oracle/check_h24.py','rs-cvh-oracle/check.py','rs-oracle/bundles/check.py','rs-oracle/schema/check.py','rs-tcp-oracle/check.py','rs-ingress-oracle/check.py','rs-output-oracle/check.py','rs-udp-oracle/check.py','rs-udp-oracle/schedule/check.py','rs-ws-oracle/check.py','rs-motion-oracle/check.py','rs-directory-oracle/check.py','rs-directory-oracle/live.py','rs-stage-oracle/check.py']
        commands=[(x.replace('/','-').replace('.py',''),['python3','tools/'+x]+(['--private'] if x=='rs-oracle/bundles/check.py' else []),False) for x in paths]
    elif a.phase=='isolation':
        commands=[(f'P890-aim-{i+1}',['dotnet','test','tests/Allegiance.ClientCore.Tests/Allegiance.ClientCore.Tests.csproj','--no-build','--filter','FullyQualifiedName~P890OwnAimLoopbackTests.Turning_and_firing_preserve_client_aim','--settings','tools/test-tiers/sequential.runsettings','--logger',f'trx;LogFileName=P890-aim-{i+1}.trx','--results-directory',str(scratch),'--nologo'],True) for i in range(3)]
    elif a.phase=='npc-isolation':
        for method in ['NpcWingmanAttackLiveTests.Wingman_engages_nearest_enemy_closes_distance_and_deals_damage','NpcAutopilotLiveTests.Damaged_npc_take_cover_now_produces_observable_movement']:
            for i in range(3):
                name=method.split('.')[0]+'-'+str(i+1)
                commands.append((name,['dotnet','test','tests/Allegiance.Core.Tests/Allegiance.Core.Tests.csproj','--no-build','--filter','FullyQualifiedName~'+method,'--settings','tools/test-tiers/sequential.runsettings','--logger','trx;LogFileName='+name+'.trx','--results-directory',str(scratch),'--nologo'],True))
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
