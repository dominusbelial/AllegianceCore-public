"""Compile actual mutated owned modules in disposable crates, never the tree."""
import json
import shutil
import check
import corpus

def check():
    # Import module explicitly: function name intentionally is the public hook.
    import importlib
    oracle=importlib.import_module('check')
    expected=oracle.run('dotnet',oracle.CS,oracle.SCRATCH/'scripted.json')
    edits=[('tie-to-wrong-side','matchplay.rs','self.sides.iter().find(|s| match criterion',
            'self.sides.iter().rev().find(|s| match criterion'),
           ('game-over-skips-stage','matchplay/lifecycle.rs','self.stage = Stage::Over;',
            '// MUTANT: stage change omitted')]
    results=[]
    for name,file,old,new in edits:
        directory=oracle.SCRATCH/'mutants'/name;directory.mkdir(parents=True,exist_ok=True)
        src=oracle.CRATE/'src/rules'
        shutil.copy2(src/'matchplay.rs',directory/'matchplay.rs')
        shutil.copytree(src/'matchplay',directory/'matchplay',dirs_exist_ok=True)
        for path in [directory/'matchplay.rs',*list((directory/'matchplay').glob('*.rs'))]:
            source=path.read_text().replace('crate::world::','allegiance_server::world::').replace('crate::wire::','allegiance_server::wire::')
            path.write_text(source)
        target=directory/file;source=target.read_text()
        # rustfmt can wrap the iterator: match across whitespace only at the
        # distinctive semantic anchor, refusing ambiguous edits.
        if old not in source and name=='tie-to-wrong-side':
            old='self.sides.iter().find(|s| match criterion {'
        if old not in source and name=='tie-to-wrong-side':
            old='''self.sides.iter().find(|s| match criterion'''
        assert source.count(old)==1,f'{name}: mutation anchor absent/ambiguous'
        target.write_text(source.replace(old,new))
        driver=(oracle.HERE/'driver.rs').read_text().replace('use allegiance_server::{','use match_mutant::{')
        driver=driver.replace('use allegiance_server::rules::matchplay::StationEvent;','use match_mutant::rules::matchplay::StationEvent;')
        (directory/'driver.rs').write_text(driver)
        (directory/'main.rs').write_text((oracle.HERE/'main.rs').read_text())
        (directory/'lib.rs').write_text('''#![forbid(unsafe_code)]
pub use allegiance_server::world;
pub use allegiance_server::rules::loss;
pub mod matchplay;
pub mod rules {pub use crate::matchplay;pub use allegiance_server::rules::loss;}
''')
        (directory/'Cargo.toml').write_text('''[workspace]
[package]
name="match-mutant"
version="0.0.0"
edition="2024"
[lib]
path="lib.rs"
[[bin]]
name="match-mutant"
path="main.rs"
[dependencies]
allegiance-server={path="../../../../src/Allegiance.Server.Rust"}
serde_json={version="=1.0.157",default-features=false,features=["std","raw_value"]}
[profile.release]
opt-level=3
lto="thin"
codegen-units=1
''')
        # Reuse a writable target cache; --offline resolves only the exact
        # existing workspace dependencies. No new production dependency.
        e=oracle.env();e['CARGO_TARGET_DIR']=str(oracle.SCRATCH/'mutant-target')
        oracle.run('cargo','build','--manifest-path',directory/'Cargo.toml','--release','--offline',e=e)
        actual=oracle.run(oracle.SCRATCH/'mutant-target/release/match-mutant',oracle.SCRATCH/'scripted.json')
        assert actual!=expected,f'{name}: survived'
        result=dict(mutant=name,**oracle.difference(expected,actual));results.append(result)
        print('negative control: '+json.dumps(result),flush=True)
    return results
