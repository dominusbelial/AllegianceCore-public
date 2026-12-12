#!/usr/bin/env python3
"""Real-config H55 pregame/budgets and H36 TiDi adapters versus production C#."""
import argparse
import fcntl
import gzip
import json
import os
from configured import operator
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run
from check import difference,mutant
WORK=ROOT/'.scratch/rs-h69j/configured-policy'
CASES=('budget','ready','manual-start','dilation','fixed-dilation','next-match-off')


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');args=p.parse_args()
    os.environ.pop('ALLEGIANCE_ARTWORK_PATH',None)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','process_configured_policy'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    expected={};steps=0
    # Lease the .NET case phase as one batch; mutant compilation stays outside.
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for name in CASES:
            work=WORK/name
            source=json.loads((FIXTURES/('configured-policy-'+name+'.json')).read_text())
            config=operator(work,source['overrides'],ws=False);source['config']=str(config)
            script=work/'steps.json';script.write_text(json.dumps(source)+'\n')
            rust=json.loads(run([CRATE/'target/debug/examples/process_configured_policy',script],timeout=30))
            csharp=json.loads(run(['dotnet',CS,'configured-policy',script],timeout=30))
            for label,value in [('rust',rust),('csharp',csharp)]:
                (work/(label+'.json')).write_text(json.dumps(value)+'\n')
            diff=difference(csharp,rust,'configured.policy')
            assert not diff,f'scenario={name} first_divergence={diff}'
            expected[name]=csharp;steps+=len(csharp)
            print(f'{name}: snapshots={len(csharp)} packets and raw double bits exact',flush=True)
    data=(json.dumps(expected,sort_keys=True,separators=(',',':'))+'\n').encode();golden=HERE/'goldens/configured-policy.json.gz'
    if args.write:golden.write_bytes(gzip.compress(data,mtime=0))
    else:assert gzip.decompress(golden.read_bytes())==data,'persistent configured policy reference differs'
    for name,old,new,file,case,field in [
        ('configured-budget','chat_budget_max: n("transport.chatBudgetMax", 1000),','chat_budget_max: 1,','social.rs','budget','budgets'),
        ('configured-tidi','alpha: number(v, "liveSettings.timeDilationAlpha", 0.07),','alpha: 0.,','dilation.rs','dilation','controller'),
        ('configured-next-match','flag(v, "liveSettings.autoNextMatch.enabled", true)','true','../matchplay.rs','next-match-off','nextMatch'),
        ('configured-ready','auto_start: flag(g, "autoStart", true),','auto_start: false,','social.rs','ready','packets'),
    ]:
        binary=mutant(name,old,new,file_name='server/configured/'+file,driver_example='process_configured_policy')
        actual=json.loads(run([binary,WORK/case/'steps.json'],timeout=30))
        diff=difference(expected[case],actual,'configured.policy')
        assert diff and field in diff,(name,diff)
        print('NEGATIVE_CONTROL '+name+' caught '+diff,flush=True)
    print(f'PROCESS_CONFIGURED_POLICY_PASS scenarios={len(CASES)} snapshots={steps} controls=4',flush=True)


if __name__=='__main__':main()
