#!/usr/bin/env python3
"""Live combat/secure victories and retained successor joins against TickSim."""
import argparse
import fcntl
import gzip
import json
import os
import re
import shutil
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run,runtime_fixture
from check import difference,normalize,mutant
from configured import operator

WORK=ROOT/'.scratch/rs-h69l/finale'
CASES=('kills','flags','artifacts','flags-tie','artifacts-tie')

def normalized(rows):
    for row in rows:
        for packet in row['packets']:
            packet['hex']=normalize(dict(transport='tcp',ship=0,resumed=False,sameSeat=True,connections=[[packet['hex']]]))['connections'][0][0]
    return rows

def rust_trace(case,manifest=None,target=None):
    output=WORK/(case+'-rust.json')
    os.environ.update(RS_H69L_CASE=case,RS_H69L_ROOT=str(ROOT),RS_H69L_TRACE=str(output))
    argv=['cargo','test','--manifest-path',manifest or CRATE/'Cargo.toml','--locked','--lib','finale_tests::finale_trace']
    if target:argv+=['--target-dir',target]
    receipt=run([*argv,'--','--nocapture'],timeout=300).decode()
    assert 'LIVE_FINALE_PASS' in receipt,receipt[-1500:]
    print(next(line for line in receipt.splitlines() if line.startswith('LIVE_FINALE_PASS')),flush=True)
    return normalized(json.loads(output.read_text()))

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--write',action='store_true');p.add_argument('--skip-controls',action='store_true');args=p.parse_args()
    WORK.mkdir(parents=True,exist_ok=True)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    expected={};count=0
    for case in CASES:
        work=WORK/case;fixture=runtime_fixture(work,fixture=FIXTURES/f'finale-{case}.json')
        config=work/'server.json'
        with open('/tmp/allegiance-test-tiers.lock','a') as lock:
            fcntl.flock(lock,fcntl.LOCK_EX)
            reference=run(['dotnet',CS,'probe',config],timeout=30)
            world=FIXTURES/f'finale-{case}-world.json'
            if args.write:world.write_bytes(reference)
            else:assert world.read_bytes()==reference,f'{case}: committed boot projection differs'
            csharp=normalized(json.loads(run(['dotnet',CS,'finale-world',config],timeout=30)))
        rust=rust_trace(case)
        for label,value in [('csharp',csharp),('rust',rust)]:
            (work/(label+'.json')).write_text(json.dumps(value)+'\n')
        diff=difference(csharp,rust,'live.finale')
        assert not diff,f'scenario={case} first_divergence={diff}'
        expected[case]=csharp;count+=len(csharp)
        print(f'{case}: snapshots={len(csharp)} real-tick victory, results and complete successor join packets exact',flush=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','process_configured_policy'],timeout=300)
    clock=json.loads((FIXTURES/'finale-countdown.json').read_text());clock_work=WORK/'countdown'
    config=operator(clock_work,clock['overrides'],ws=False);clock['config']=str(config)
    script=clock_work/'steps.json';script.write_text(json.dumps(clock)+'\n')
    rust=json.loads(run([CRATE/'target/debug/examples/process_configured_policy',script],timeout=30))
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        csharp=json.loads(run(['dotnet',CS,'configured-policy',script],timeout=30))
    diff=difference(csharp,rust,'countdown.projection');assert not diff,diff
    expected['countdown']=csharp;count+=len(csharp)
    print(f'countdown: snapshots={len(csharp)} strict expiry and unquantized target exact',flush=True)
    data=(json.dumps(expected,sort_keys=True,separators=(',',':'))+'\n').encode();golden=HERE/'goldens/live-finale.json.gz'
    if args.write:golden.write_bytes(gzip.compress(data,mtime=0))
    else:assert gzip.decompress(golden.read_bytes())==data,'persistent live finale reference differs'
    if not args.skip_controls:
        for name,old,new,file,case in [
            ('finale-missed-fire','if self.failure.is_none() {\n            let facts','if false {\n            let facts','server/matchplay.rs','kills'),
            ('finale-double-fire','if finished.update {\n                updates.on_game_over()?;\n            }','if finished.update {\n                updates.on_game_over()?; updates.on_game_over()?;\n            }','server/process/rotation.rs','kills'),
            ('finale-callback-collapse','fact.apply(&mut self.matcher);','/* deliberate end-of-tick collapse */','server/matchplay.rs','flags-tie'),
        ]:
            # This is the normal compiled adapter mutant; unit tests retain
            # the private process replay and fault seam, with absolute include
            # paths only in the disposable, untracked crate.
            mutant(name,old,new,file_name=file)
            path=ROOT/'.scratch/rs-h69/process-oracle/mutants'/name
            source=path/'src/server/process.rs';text=source.read_text()
            text=re.sub(r'#\[path = "\.\./\.\./\.\./\.\./tests/Allegiance.Server.Rust.Tests/(process_(?:order|finale)\.rs)"\]',lambda m:'#[path = '+json.dumps(str(ROOT/'tests/Allegiance.Server.Rust.Tests'/m[1]))+']',text)
            source.write_text(text)
            caught=False
            try:
                actual=rust_trace(case,path/'Cargo.toml',WORK/'mutant-target')
                diff=difference(expected[case],actual,'live.finale')
                caught=bool(diff)
                if caught:print('NEGATIVE_CONTROL '+name+' caught '+diff,flush=True)
            except (RuntimeError,AssertionError) as error:
                message=str(error)
                assert 'could not compile' not in message,message
                caught=True
                print('NEGATIVE_CONTROL '+name+' caught '+message[-600:].replace('\n',' '),flush=True)
            assert caught,f'{name}: survived'
        binary=mutant('finale-countdown-late','self.countdown_start = target;','self.countdown_start = now;',file_name='server/configured/social.rs',driver_example='process_configured_policy')
        actual=json.loads(run([binary,script],timeout=30));diff=difference(expected['countdown'],actual,'countdown.projection')
        assert diff and 'countdownStartBits' in diff,diff
        print('NEGATIVE_CONTROL finale-countdown-late caught '+diff,flush=True)
    print(f'PROCESS_LIVE_FINALE_PASS scenarios={len(CASES)+1} snapshots={count} rotations=10 controls={0 if args.skip_controls else 4}',flush=True)

if __name__=='__main__':main()
