"""Compile actual Rust source mutants in disposable scratch workspaces."""
import gzip,hashlib,json,os,shutil,tempfile
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
PROJECT=ROOT/'src/Allegiance.Server.Rust'
FIX=ROOT/'tests/Allegiance.Server.Rust.Tests/fixtures/udp-schedule'
def check_controls(run,difference):
    rules=[('wrong-backoff-step','self.rto = (self.rto * 2.0).min(3000.0);','self.rto = (self.rto * 1.5).min(3000.0);','failed-send-host'),('wrong-ack-bit','write_var(&mut self.send, &mut offset, id);','write_var(&mut self.send, &mut offset, id ^ 1);','loss-reorder-host')]
    receipts=[];path=Path('src/net/udp_schedule.rs');original=(PROJECT/path).read_text()
    for name,old,new,script in rules:
        if original.count(old)!=1:raise RuntimeError('mutation anchor drift: '+name)
        with tempfile.TemporaryDirectory(prefix='rs-h29-mutant-',dir=ROOT/'.scratch')as tmp:
            root=Path(tmp);crate=root/'src/Allegiance.Server.Rust';crate.mkdir(parents=True);shutil.copytree(PROJECT/'src',crate/'src')
            config=root/'tools/rs-oracle/config';config.parent.mkdir(parents=True);shutil.copytree(ROOT/'tools/rs-oracle/config',config)
            shutil.copytree(ROOT/'tools/rs-journal',root/'tools/rs-journal',ignore=shutil.ignore_patterns('target','bin','obj'))
            (crate/'examples').mkdir();shutil.copy2(PROJECT/'examples/udp_schedule.rs',crate/'examples/udp_schedule.rs')
            support=root/'tests/Allegiance.Server.Rust.Tests/support';support.parent.mkdir(parents=True);shutil.copytree(ROOT/'tests/Allegiance.Server.Rust.Tests/support',support)
            for file in ['Cargo.toml','Cargo.lock']:shutil.copy2(PROJECT/file,crate/file)
            changed=original.replace(old,new);(crate/path).write_text(changed);env=os.environ.copy();env['CARGO_TARGET_DIR']=str(ROOT/'.scratch/rs-h29/mutant-target')
            run('cargo','build','--manifest-path',crate/'Cargo.toml','--locked','--example','udp_schedule',env=env)
            actual=json.loads(run(Path(env['CARGO_TARGET_DIR'])/'debug/examples/udp_schedule',FIX/(script+'.script.json')))
            expected=json.loads(gzip.decompress((FIX/(script+'.golden.json.gz')).read_bytes()))
            for step,(a,b)in enumerate(zip(expected,actual)):
                if a==b:continue
                field=difference(a,b,'step');peer=a['peer']
                if name=='wrong-ack-bit':
                    aa=bytes.fromhex(a['datagrams'][0]['hex']);bb=bytes.fromhex(b['datagrams'][0]['hex'])
                    if aa[5]!=bb[5]or aa[32]^bb[32]!=1:raise RuntimeError('ACK mutant changed unintended field '+field)
                    field='datagrams[0].ackIds[0].bit0'
                elif not field.endswith('.nextDue') or a['state'][peer]['rto']==b['state'][peer]['rto']:raise RuntimeError('backoff mutant changed unintended field '+field)
                receipts.append(dict(control=name,step=step,peer=peer,field=field,sourceMutationSha256=hashlib.sha256(changed.encode()).hexdigest()))
                print(f'negative control {name}: step {step}, peer {peer}, field {field}',flush=True);break
            else:raise RuntimeError('surviving mutation '+name)
    return receipts
