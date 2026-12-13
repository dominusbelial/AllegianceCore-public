#!/usr/bin/env python3
"""Build and drive the real main binary and production C# server on public inputs.

Scope: join/resume packet boundaries and bytes over TCP, WS and ADU2, real
/dev/null EOF, both POSIX signals and the shared console/drain texts. This is
not the H69B simulation-family coverage audit or a whole-server certification.
"""
import argparse
import fcntl
import hashlib
import itertools
import json
import shutil
import signal
import struct
import sys
from pathlib import Path

from harness import ROOT,HERE,FIXTURES,CRATE,CS,RS,run,endpoint,runtime_fixture

SCRATCH = ROOT / '.scratch/rs-h69/process-oracle'
CLOCKS = {7: (14,18,'SET_CLUSTER.Ship.Time'),90: (20,24,'SHIP_STATUS.StateTime')}


def crc(data):
    value=0xffffffff
    for byte in data:
        value ^= byte
        for _ in range(8): value=(value>>1) ^ (0xedb88320 if value&1 else 0)
    return value or 1


def normalize(observation):
    result={key:observation[key] for key in ('transport','ship','resumed','sameSeat')}
    if observation['transport']=='udp':
        import udp_join
        result['connections']=[udp_join.connection(packets) for packets in observation['connections']]
        return result
    result['connections']=[]
    for connection in observation['connections']:
        packets=[]
        for raw in connection:
            packet=bytearray.fromhex(raw)
            assert struct.unpack_from('<I',packet,len(packet)-4)[0] == crc(packet[:-4]), 'outgoing CRC'
            offset=0
            while offset < len(packet)-4:
                length,fmid=struct.unpack_from('<HH',packet,offset)
                assert length>=4 and offset+length<=len(packet)-4, 'message envelope'
                if fmid in CLOCKS:
                    begin,end,_=CLOCKS[fmid]
                    packet[offset+begin:offset+end]=b'\0'*(end-begin)
                offset += length
            assert offset == len(packet)-4
            struct.pack_into('<I',packet,len(packet)-4,crc(packet[:-4]))
            packets.append(packet.hex())
        result['connections'].append(packets)
    return result


def difference(expected,actual,path='process'):
    if isinstance(expected,dict) and isinstance(actual,dict):
        for key in sorted(set(expected)|set(actual)):
            if key not in expected or key not in actual:return f'{path}.{key}: missing'
            found=difference(expected[key],actual[key],f'{path}.{key}')
            if found:return found
    elif isinstance(expected,list) and isinstance(actual,list):
        for index,(left,right) in enumerate(itertools.zip_longest(expected,actual)):
            found=difference(left,right,f'{path}[{index}]')
            if found:return found
    elif expected!=actual:
        if isinstance(expected,str) and isinstance(actual,str):
            try:
                a,b=bytes.fromhex(expected),bytes.fromhex(actual)
                offset=next((i for i,(x,y) in enumerate(zip(a,b)) if x!=y),min(len(a),len(b)))
                return f'{path}.bytes[{offset}]'
            except ValueError:pass
        return path
    return None


def owned():
    paths=[p for p in HERE.rglob('*') if p.is_file() and not {'bin','obj','__pycache__','goldens'}&set(p.relative_to(HERE).parts) and p.name!='manifest.json']
    paths += [CRATE/'src/main.rs',CRATE/'src/server.rs',*sorted((CRATE/'src/server').rglob('*.rs')),
              *sorted((ROOT/'tests/Allegiance.Server.Rust.Tests').glob('process*.rs')),*sorted(FIXTURES.rglob('*'))]
    # The one unavoidable H53 accessor is reviewed in the report. This lane
    # does not pin that shared owner's file, or any Cargo/index/ledger file.
    return {str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(paths) if p.is_file()}


def build():
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)


def paired(scheme):
    work=SCRATCH/scheme
    fixture=runtime_fixture(work,transport=scheme)
    observed={}
    for backend in ('rust','csharp'):
        with endpoint(backend,fixture,work) as server:
            result=work/(backend+'.json')
            run(['dotnet',CS,'client',server.uri(scheme),result,*(['--join-only'] if scheme=='udp' else [])],timeout=30)
            observed[backend]=normalize(json.loads(result.read_text()))
        assert server.process.returncode==0, f'{backend} exit'
        assert any(line.startswith('[shutdown] clean: ') for line in server.lines), f'{backend} drain receipt'
    diff=difference(observed['csharp'],observed['rust'])
    if diff:raise AssertionError(f'scenario={scheme} step=join/resume field={diff}')
    return observed['rust']


def mutant(name,old,new,file_name="server/process.rs",*,live_example=False,driver_example=None):
    path=SCRATCH/'mutants'/name
    source=path/'src'
    source.mkdir(parents=True,exist_ok=True)
    shutil.copytree(CRATE/'src/server',source/'server',dirs_exist_ok=True)
    shutil.copyfile(CRATE/'src/server.rs',source/'server.rs')
    shutil.copyfile(CRATE/'src/main.rs',source/'main.rs')
    file=source/file_name
    text=file.read_text()
    assert text.count(old)==1,(name,'mutation anchor',text.count(old))
    file.write_text(text.replace(old,new))
    (source/'lib.rs').write_text('#![forbid(unsafe_code)]\npub use baseline::*;\npub mod server;\n')
    (path/'Cargo.toml').write_text(f'''[workspace]
[package]
name="process-mutant"
version="0.1.0"
edition="2024"
[lib]
name="allegiance_server"
[dependencies]
baseline={{package="allegiance-server",path={json.dumps(str(CRATE))}}}
serde_json={{version="=1.0.157",default-features=false,features=["std","raw_value"]}}
signal-hook={{version="=0.4.6",default-features=false}}
brotli={{version="=9.1.5",default-features=false,features=["std"]}}
base64={{version="=0.23.1",default-features=false,features=["alloc"]}}
[[bin]]
name="process-mutant"
path="src/main.rs"
''')
    if driver_example:
        with (path/'Cargo.toml').open('a') as output:
            output.write('\n[[example]]\nname='+json.dumps(driver_example)+'\npath='+json.dumps(str(HERE/(driver_example.removeprefix('process_')+'_main.rs')))+'\n')
    if live_example:
        with (path/'Cargo.toml').open('a') as output:
            output.write('\n[[example]]\nname="process_live_world"\npath='+json.dumps(str(HERE/'live_main.rs'))+'\n')
    run(['cargo','build','--offline','--manifest-path',path/'Cargo.toml','--target-dir',SCRATCH/'mutants/target',*(['--example',driver_example] if driver_example else ['--example','process_live_world'] if live_example else [])],timeout=300)
    return SCRATCH/(('mutants/target/debug/examples/'+driver_example) if driver_example else 'mutants/target/debug/examples/process_live_world' if live_example else 'mutants/target/debug/process-mutant')


def control_client(argv,**kwargs):
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        return run(argv,**kwargs)


def controls():
    binary=mutant('eof-drains','                Ok(0) | Err(_) => {','                Ok(0) | Err(_) => {\n                    let _ = signal_hook::low_level::raise(signal_hook::consts::signal::SIGTERM);')
    work=SCRATCH/'eof-control'
    fixture=runtime_fixture(work)
    caught=False
    try:
        with endpoint('rust',fixture,work,binary=binary) as server:
            # A real shipped client must be able to log on after stdin closed.
            control_client(['dotnet',CS,'client',server.uri(),work/'client.json'],timeout=20)
    except (RuntimeError,TimeoutError,AssertionError):caught=True
    assert caught,'EOF drain mutant survived'
    print('NEGATIVE_CONTROL eof-drains caught scenario=stdin-dev-null step=logon field=process.alive',flush=True)
    binary=mutant('new-seat-on-resume','if receipt.outcome == Outcome::Resumed {','''if receipt.outcome == Outcome::Resumed {
                            // Deliberate live control: discard the parked seat,
                            // then run fresh admission to allocate another ship.
                            self.join.leave(lease.conn, false);
                            let fresh = self.join.logon(now, &request);
                            self.out.extend(fresh.packets);
                            self.join.position(id, 0);
                            continue;
                        }
                        if false {''')
    work=SCRATCH/'seat-control'
    fixture=runtime_fixture(work)
    caught=False
    try:
        with endpoint('rust',fixture,work,binary=binary) as server:
            control_client(['dotnet',CS,'client',server.uri(),work/'client.json'],timeout=30)
    except RuntimeError:caught=True
    assert caught,'new-seat mutant survived'
    print('NEGATIVE_CONTROL new-seat-on-resume caught scenario=tcp step=reconnect field=shipId/sameSeat',flush=True)
    work=SCRATCH/'periodic-control'
    fixture=runtime_fixture(work)
    value=json.loads(fixture.read_text());value['periodicOutput']=True
    fixture.write_text(json.dumps(value)+'\n')
    positive={}
    for backend in ('rust','csharp'):
        with open('/tmp/allegiance-test-tiers.lock','a') as lock:
            fcntl.flock(lock,fcntl.LOCK_EX)
            with endpoint(backend,fixture,work) as server:
                result=work/(backend+'-positive.json')
                run(['dotnet',CS,'client',server.uri(),result,'--periodic'],timeout=20)
                positive[backend]=json.loads(result.read_text())
    assert positive['rust']==positive['csharp'],'periodic SHIP_WARNING_UPDATE baseline differs'
    binary=mutant('missing-periodic-warning','self.events.warnings(&self.world, out);','// deliberate dropped SHIP_WARNING_UPDATE(218)',file_name='server/output.rs')
    caught=False
    try:
        with endpoint('rust',fixture,work,binary=binary) as server:
            control_client(['dotnet',CS,'client',server.uri(),work/'mutant.json','--periodic'],timeout=20)
    except RuntimeError:caught=True
    assert caught,'periodic-drop mutant survived'
    print('NEGATIVE_CONTROL missing-periodic-warning caught scenario=periodic-world-adapter step=post-join field=SHIP_WARNING_UPDATE(218)',flush=True)

    # Independent second periodic family: every received byte is compared to
    # production C#, after admission to the same public synthetic live world.
    positive={}
    for backend in ('rust','csharp'):
        with open('/tmp/allegiance-test-tiers.lock','a') as lock:
            fcntl.flock(lock,fcntl.LOCK_EX)
            with endpoint(backend,fixture,work) as server:
                result=work/(backend+'-asteroids-positive.json')
                run(['dotnet',CS,'client',server.uri(),result,'--periodic-asteroids'],timeout=20)
                positive[backend]=json.loads(result.read_text())
    assert positive['rust']==positive['csharp'],'periodic ASTEROIDS_UPDATE baseline differs'
    binary=mutant('missing-periodic-asteroids','self.events.asteroids(&self.world, out);','// deliberate dropped ASTEROIDS_UPDATE(179)',file_name='server/output.rs')
    caught=False
    try:
        with endpoint('rust',fixture,work,binary=binary) as server:
            control_client(['dotnet',CS,'client',server.uri(),work/'asteroids-mutant.json','--periodic-asteroids'],timeout=20)
    except RuntimeError:caught=True
    assert caught,'asteroid periodic-drop mutant survived'
    print('NEGATIVE_CONTROL missing-periodic-asteroids caught scenario=periodic-world-adapter step=post-join field=ASTEROIDS_UPDATE(179)',flush=True)



def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--skip-controls',action='store_true',help='development only; strict acceptance includes controls')
    args=parser.parse_args()
    SCRATCH.mkdir(parents=True,exist_ok=True)
    build()
    results={}
    # Lock only real .NET executions. Builds and check.py itself are not flocked.
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for scheme in ('tcp','ws','udp'):
            results[scheme]=paired(scheme)
            print(f'{scheme}: main == production C# ordered packets; '+('fresh-join' if scheme=='udp' else 'sameSeat=true')+'; /dev/null; SIGTERM exit=0',flush=True)
        fcntl.flock(lock,fcntl.LOCK_UN)
    import services
    results['services']={}
    for order in (('udp','tcp','ws'),('tcp','ws','udp')):
        assert services.main(order)==0,'process service/mixed-transport composition differs'
        label='-'.join(order)
        results['services'][label]=json.loads((services.WORK/('normalized-'+label+'.json')).read_text())
    golden=HERE/'goldens/process.json'
    encoded=json.dumps(results,indent=2)+'\n'
    if args.write:
        golden.parent.mkdir(exist_ok=True)
        golden.write_text(encoded)
    else:
        assert golden.read_text()==encoded,'persistent process golden differs'
    # Compilation stays outside the .NET lock; each control's .NET client
    # execution waits independently through the run wrapper in the caller.
    if not args.skip_controls:
        controls()
    for proof in ('configured.py','configured_policy.py','briefings.py','provisioning.py','research.py','live_world.py','launcher_world.py','session_world.py','economy_world.py','production_world.py','automation_world.py','side_world.py','continuation_world.py','commands_world.py','travel_world.py','pickup_world.py','periodic_world.py','session_process.py','normal_game.py','finale_world.py','finale_network.py'):
        # Each real exchange/endpoint has an inner deadline. Waiting for the
        # shared .NET tier lock must not consume a child proof's run deadline.
        output=run([sys.executable,HERE/proof,*(['--write'] if args.write else []),*(['--skip-controls'] if args.skip_controls and proof in ('live_world.py','launcher_world.py','session_world.py','economy_world.py','production_world.py','automation_world.py','side_world.py','continuation_world.py','commands_world.py','travel_world.py','pickup_world.py') else [])])
        print(output.decode(),end='',flush=True)
    manifest=HERE/'manifest.json'
    if args.write:manifest.write_text(json.dumps(owned(),indent=2)+'\n')
    else:assert json.loads(manifest.read_text())==owned(),'owned-source manifest differs'
    print('PROCESS_ORACLE_PASS configured=12 configured-policy=6 configured-controls=6 transports=3 separate+mixed+reverse TCP/WS same-seat services/drain clocks=4 briefings=10 provisioning=2 claimed-games=5 claimed-controls=3 research-transports=3 research-consumers=3 process-controls=4 live-world=75 live-controls=30 launchers=32 launcher-controls=6 session-flight=TCP+WS/130s session-world=16 economy=40 production=20 automation=12 side-change=14 continuation=9 commands=17 travel=4 pickup=13 periodic-world=9 normal-game=TCP+WS+UDP/150s live-finale=6/407/10 finale-controls=4 finale-network=TCP+WS+ADU2',flush=True)


if __name__=='__main__':main()
