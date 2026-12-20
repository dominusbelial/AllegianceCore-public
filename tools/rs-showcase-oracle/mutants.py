"""Compiled source controls in disposable crates. Production tree is untouched."""
import importlib
import json
import re
import shutil

def check(tape):
    oracle=importlib.import_module('check')
    path=oracle.SCRATCH/'mutant-input.json';oracle.save(path,tape)
    started=oracle.clock()
    expected=json.loads(oracle.run('dotnet',oracle.CS,'run',path))
    changes=[('finale-epoch-one-tick-late',r'let deadline = now \+ config\.finale_timeout_seconds;', 'let deadline = now + 0.5 + config.finale_timeout_seconds;'),
             ('deadline-ignores-pause',r'if self\.paused\s*\{\s*return None;?\s*\}', 'if self.paused { self.now += period; return Some(self.now); } // MUTANT: paused wall ticks advance deadlines')]
    results=[]
    for name,pattern,replacement in changes:
        directory=oracle.SCRATCH/'mutants'/name
        (directory/'rules').mkdir(parents=True,exist_ok=True)
        shutil.copy2(oracle.CRATE/'src/rules/showcase.rs',directory/'rules/showcase.rs')
        shutil.copytree(oracle.CRATE/'src/rules/showcase',directory/'rules/showcase',dirs_exist_ok=True)
        p=directory/'rules/showcase.rs';source=p.read_text()
        source,count=re.subn(pattern,replacement,source)
        assert count==1,f'{name}: mutation anchor absent/ambiguous'
        p.write_text(source)
        (directory/'lib.rs').write_text('''#![forbid(unsafe_code)]
pub use allegiance_server::{data,wire,world};
pub mod rules {pub use allegiance_server::rules::matchplay;pub mod showcase;}
''')
        for file in ['main.rs','aux_oracle.rs']:
            source=(oracle.HERE/file).read_text()
            if file=='main.rs':source=source.replace('use allegiance_server::{','use showcase_mutant::{')
            (directory/file).write_text(source)
        (directory/'Cargo.toml').write_text('''[workspace]
[package]
name="showcase-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="showcase-mutant"
path="main.rs"
[dependencies]
allegiance-server={path="../../../../src/Allegiance.Server.Rust"}
serde_json={version="=1.0.157",default-features=false,features=["std","raw_value"]}
base64={version="=0.23.1",default-features=false,features=["alloc"]}
''')
        e=oracle.env();e['CARGO_TARGET_DIR']=str(oracle.SCRATCH/'mutant-target')
        oracle.run('cargo','build','--manifest-path',directory/'Cargo.toml','--offline',e=e)
        actual=oracle.fill_codec(json.loads(oracle.run(oracle.SCRATCH/'mutant-target/debug/showcase-mutant',path)))
        diff=oracle.difference(expected,actual)
        assert diff,f'{name}: survived'
        field=diff[0];index=int(re.search(r'\[(\d+)\]',field).group(1));row=expected[index]
        result=dict(start=started,end=oracle.clock(),mutant=name,scenario=row['scenario'],step=row['step'],field=field,expected=diff[1],actual=diff[2])
        results.append(result);print('negative control: '+json.dumps(result),flush=True)
    return results
