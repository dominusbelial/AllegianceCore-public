#!/usr/bin/env python3
"""No-commit adapter for the frozen classifier: --from BASE --to WIP.
Reuses classify_changes.py's watched set, crosswalk, hunk matching and output.
Only its git queries for synthetic revision WIP are mapped to read-only worktree
queries. Neither HEAD nor the index is modified; no Git objects are created.
"""
import importlib.util
import sys
from pathlib import Path
HERE=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('rs_h17_classifier',HERE.parent/'classify_changes.py')
module=importlib.util.module_from_spec(spec);sys.modules[spec.name]=module;spec.loader.exec_module(module)
original=module.git
def worktree_git(repo,*args,check=True):
 if args[:2]==('rev-list','--reverse') and args[-1].endswith('..WIP'):
  return original(repo,'rev-list','--reverse',args[-1][:-3]+'HEAD',check=check)+b'WIP\n'
 if args and args[0]=='diff-tree' and 'WIP' in args:
  if '--name-status' in args:
   changed=original(repo,'diff','--no-renames','--name-status','-z','HEAD',check=check)
   untracked=original(repo,'ls-files','--others','--exclude-standard','-z',check=check).split(b'\0')
   return changed+b''.join(b'A\0'+path+b'\0' for path in untracked if path)
  if '-p' in args:
   return original(repo,'diff','--no-renames','-p','-U0','HEAD','--',args[-1],check=check)
 return original(repo,*args,check=check)
module.git=worktree_git
if __name__=='__main__':sys.exit(module.main())
