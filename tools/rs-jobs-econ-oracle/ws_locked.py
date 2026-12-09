#!/usr/bin/env python3
"""Run unchanged H30/H31 checks with the base lock in disposable mutant crates.

The frozen serde_core version is yanked. Fresh offline resolution rejects it,
while Cargo honors the repository's already-locked graph. This changes only
scratch build setup, not any oracle source, dependency version or decision.
"""
import importlib.util
import os
from pathlib import Path
import shutil
import sys

ROOT = Path(__file__).resolve().parents[2]
HERE = ROOT / 'tools/rs-ws-oracle'
sys.path.insert(0, str(HERE))
os.environ['PATH'] = str(Path.home() / '.cargo/bin') + os.pathsep + os.environ['PATH']
spec = importlib.util.spec_from_file_location('unchanged_ws_oracle', HERE / 'check.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
original_build = module.build_rust


def locked_build(*args, **kwargs):
    if len(args) > 1 and Path(args[1]) != module.CRATE:
        shutil.copyfile(module.CRATE / 'Cargo.lock', Path(args[1]) / 'Cargo.lock')
    return original_build(*args, **kwargs)


if __name__ == '__main__':
    module.build_rust = locked_build
    sys.argv = [str(HERE / 'check.py')]
    module.main()
