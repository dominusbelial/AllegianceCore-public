"""RS-F11 production-router tapes: exact causal frames across drain boundaries.

No packet-family filtering. The only wire normalization is the process oracle's
existing SET_CLUSTER/SHIP_STATUS clock fields (CRC verified and rebuilt). The
resume's replacement physical connection maps back to the retained logical ID.
These tapes drive dispatch and publication boundaries, without periodic mission
updates; dispatch.py also retains its ten real TCP/tick family comparisons.
"""
from pathlib import Path
import copy
import fcntl
import importlib.util
import json
import subprocess
import struct

from harness import ROOT, HERE, CRATE, runtime_fixture, environment, run
CS = HERE / "bin/Debug/net10.0/rs-process-oracle.dll"
# dispatch.py also loads the integration oracle, whose module has the same
# filename. Bind the process wire contract by exact path, never sys.path order.
_contract_spec = importlib.util.spec_from_file_location('f11_process_contract', HERE/'check.py')
_contract = importlib.util.module_from_spec(_contract_spec)
_contract_spec.loader.exec_module(_contract)
difference, normalize = _contract.difference, _contract.normalize

WORK = ROOT / '.scratch/rs-f11/order'
TEST = 'server::process::order_tests::dispatch_order_tape'


def scenarios():
    default = json.loads((ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/process/dispatch-order.json').read_text())
    setup = [dict(op='admit', peer=p, name=f'Order {p}', side=s) for p,s in ((41,0),(43,1),(42,0))]
    # Initialize H54 on an already seated peer as the real process does.
    setup += [dict(op='packet', messages=['060027000000']), dict(op='clear')]
    messages = default['steps'][2]['messages']
    result = {}
    for mode in ('batch', 'single', 'ticks'):
        steps = copy.deepcopy(setup)
        if mode == 'batch': steps += [dict(op='packet', messages=messages)]
        else:
            for i, message in enumerate(messages):
                steps += [dict(op='packet', messages=[message], tick=20+i if mode=='ticks' else 20,
                    ms=1000+50*i if mode=='ticks' else 1000)]
                if mode=='ticks': steps += [dict(op='freeze')]
        result['purchase-'+mode] = dict(steps=steps+[dict(op='capture')])
    result['purchase-visible-teammate'] = dict(steps=copy.deepcopy(setup[:-1])+[dict(op='publish'),dict(op='clear'),dict(op='packet',messages=messages),dict(op='capture')])
    launched = copy.deepcopy(result['purchase-batch']['steps'][:-1])
    bad=bytearray.fromhex(messages[-1]);struct.pack_into('<I',bad,4,1000);struct.pack_into('<I',bad,9,1000)
    struct.pack_into('<fff',bad,13,20000,10000,1000)
    follow=bytearray.fromhex(messages[-1]);follow[8]=3
    result['correction-cookie'] = dict(steps=copy.deepcopy(launched)+[
        dict(op='clear'),dict(op='packet',messages=[bad.hex(),follow.hex()]),dict(op='capture')])
    result['retained-resume'] = dict(steps=launched+[
        dict(op='clear'),dict(op='disconnect',ms=2000),
        dict(op='resume',peer=51,name='Order 41',ms=2050),dict(op='capture',ms=2050)])
    result['expired-seat'] = dict(steps=launched+[
        dict(op='clear'),dict(op='disconnect',ms=2000),dict(op='advance',ms=6999),
        dict(op='advance',ms=7000),dict(op='capture',ms=7000),
        dict(op='advance',ms=7050),dict(op='capture',ms=7050)])
    return result


def view(rows, resume=False):
    result=copy.deepcopy(rows)
    for row in result:
        row['seats']=sorted(41 if resume and p==51 else p for p in row['seats'])
        raw=[bytes.fromhex(p['hex']) for p in row['packets']]
        normalized=normalize(dict(transport='tcp',ship=0,resumed=0,sameSeat=True,
            connections=[[b.hex() for b in raw]]))['connections'][0]
        for p,b in zip(row['packets'],normalized):
            p['hex']=b
            if resume and p['peer']==51:p['peer']=41
    return result


def rust(script, crate=CRATE):
    env=environment();env.update(RS_F11_TAPE=str(script),RS_F11_RESULT=str(WORK/'rust-result.json'))
    cmd=['cargo','test','--manifest-path',str(crate/'Cargo.toml'),'--locked','--lib',TEST,'--','--exact']
    proc=subprocess.run(cmd,cwd=ROOT,env=env,capture_output=True,timeout=600)
    if proc.returncode:raise RuntimeError((proc.stdout+proc.stderr).decode()[-3500:])
    return json.loads((WORK/'rust-result.json').read_text())


def check(write=False, controls=True):
    WORK.mkdir(parents=True,exist_ok=True)
    fixture=runtime_fixture(WORK,fixture=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/process/session-process.json')
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    actual={}; expected={}; raw={}
    tapes=scenarios()
    for name,tape in tapes.items():
        tape['config']=str(WORK/'server.json')
        script=WORK/(name+'.json');script.write_text(json.dumps(tape)+'\n')
        raw[name]=rust(script)
        actual[name]=view(raw[name],name=='retained-resume')
        (WORK/(name+'.rust.json')).write_text(json.dumps(raw[name],indent=2)+'\n')
    # Only managed executions own the shared test lock. Every Rust build and
    # compiled mutation stays outside it; no oracle script is wrapped in flock.
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for name in tapes:
            cs=json.loads(run(['dotnet',CS,'dispatch-order',WORK/(name+'.json')],timeout=30))
            expected[name]=view(cs,name=='retained-resume')
            (WORK/(name+'.csharp.json')).write_text(json.dumps(cs,indent=2)+'\n')
            diff=difference(expected[name],actual[name])
            assert diff is None, f'RS-F11 {name} field={diff}'
            print(f'DISPATCH_ORDER {name} C#=Rust packets='+str(sum(len(r['packets']) for r in raw[name])),flush=True)
    for name in ('purchase-single','purchase-ticks'):
        assert actual[name]==actual['purchase-batch'],name+' batching changed output'
    assert actual['expired-seat'][0]['seats']==[42,43]
    assert actual['expired-seat'][0]['packets'] and not actual['expired-seat'][1]['packets']
    print('DISPATCH_BATCHING_PASS one-batch=single-packets=split-ticks exact-causal-output',flush=True)
    golden=HERE/'goldens/dispatch-order.json'
    if controls:
        rejection_controls(expected)
    if write:golden.write_text(json.dumps(expected,sort_keys=True,indent=2)+'\n')
    else:assert json.loads(golden.read_text())==expected,'dispatch-order committed golden drift'
    print('DISPATCH_ORDER_PASS scenarios=7 controls='+str(7 if controls else 0),flush=True)


def rejection_controls(expected):
    import shutil
    import sys
    sys.path.insert(0,str(ROOT/'tools/rs-oracle'))
    from mutant_manifest import filter_cargo_manifest
    cases=[
        ('queued-ack-rewritten', 'server/process.rs',
         'fn freeze_packet(&mut self, mut packet: Packet) {',
         '''fn freeze_packet(&mut self, mut packet: Packet) {
             for m in &mut packet.messages {
                 if m.get(2..4) == Some(&5u16.to_le_bytes()) { m[8] = 0; }
             }
         ''', 'purchase-batch'),
        ('resume-template-replayed','server/live/session.rs',
         '*message = Self::loadout(world, entry.wire);','let _ = Self::loadout(world, entry.wire);','retained-resume'),
        ('second-live-dispatch','server/process.rs',
         'let purchased = world.session.message_with_budget(',
         '''world.session.packet_with_budget(
             &mut world.live, id,
             &{ let mut b = vec![0; message.len()+4]; frame::pack_into(&[message], &mut b).unwrap(); b },
             sim_now, tick, now, &mut |_| true,
         );
         let purchased = world.session.message_with_budget(''','purchase-batch'),
        ('resume-status-dump-lost', 'server/process.rs',
         'burst = output.resume_status_dump(lease.conn, burst);',
         'let _ = output;', 'retained-resume'),
        ('resume-wrong-mission', 'server/process.rs',
         'if world.key.cookie != self.join.snapshot().cookie {\n                                    continue;\n                                }',
         '/* deliberately project unrelated missions */', 'retained-resume'),
        ('correction-cookie-lost', 'server/live/session.rs',
         'host.bind(\n                peer,\n                key.identity,\n                self.flight.actor(peer).unwrap().pose.cookie,\n            );',
         'let _ = (peer, key, host);', 'correction-cookie'),
        ('expired-seat-kept', 'server/process.rs',
         'if self.resume.ships.get(&ship).is_none_or(|s| !s.alive) {',
         'if !self.resume.ships.contains_key(&ship) {', 'expired-seat'),
    ]
    for label,path,old,new,scenario in cases:
        crate=WORK/'mutant'
        shutil.copytree(CRATE/'src',crate/'src',dirs_exist_ok=True)
        # Retain the real lockfile/dependencies. Only the omitted local dev
        # member and non-library Cargo targets are removed in this copy.
        manifest=filter_cargo_manifest((CRATE/'Cargo.toml').read_text()).replace(', "../../tools/rs-journal"','')
        (crate/'Cargo.toml').write_text(manifest)
        import re
        lock=(CRATE/'Cargo.lock').read_text().replace(' "rs-journal",\n','')
        lock=re.sub(r'\n\[\[package\]\]\nname = "rs-journal"\n.*?(?=\n\[\[package\]\]|\Z)','',lock,flags=re.S)
        (crate/'Cargo.lock').write_text(lock)
        config=crate.parent.parent/'tools/rs-oracle/config';config.mkdir(parents=True,exist_ok=True)
        for name in ('schema.v1.json','manifest.v1.json','bindings.json'):
            shutil.copyfile(ROOT/'tools/rs-oracle/config'/name,config/name)
        tests=crate.parent.parent/'tests/Allegiance.Server.Rust.Tests';tests.mkdir(parents=True,exist_ok=True)
        shutil.copyfile(ROOT/'tests/Allegiance.Server.Rust.Tests/process_order.rs',tests/'process_order.rs')
        fixtures=tests/'fixtures/process';fixtures.parent.mkdir(parents=True,exist_ok=True)
        if not fixtures.exists():fixtures.symlink_to(ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/process',target_is_directory=True)
        file=crate/'src'/path;source=file.read_text();assert source.count(old)==1,(label,'mutation site')
        file.write_text(source.replace(old,new))
        value=view(rust(WORK/(scenario+'.json'),crate),scenario=='retained-resume')
        diff=difference(expected[scenario],value)
        assert diff,label+' survived'
        print(f'NEGATIVE_CONTROL {label} caught scenario={scenario} field={diff}',flush=True)
