"""RS-H24 WIP classification must need neither commits nor index writes."""
import importlib.util
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

PATH = Path(__file__).resolve().parents[1] / 'classify_changes.py'
SPEC = importlib.util.spec_from_file_location('worktree_classifier', PATH)
MODULE = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = MODULE
SPEC.loader.exec_module(MODULE)

class WorktreeTests(unittest.TestCase):
    def test_tracked_deletion_modification_and_new_files(self):
        replies = [b'M\0src/a.cs\0D\0src/b.cs\0', b'tools/new.cs\0']
        with patch.object(MODULE, 'git', side_effect=replies) as git:
            self.assertEqual(MODULE.worktree_paths(Path('.'), 'abcdef0'),
                             [('M', 'src/a.cs'), ('D', 'src/b.cs'), ('A', 'tools/new.cs')])
            self.assertEqual([c.args[1] for c in git.call_args_list], ['diff', 'ls-files'])
    def test_worktree_hunks_use_base_diff(self):
        with patch.object(MODULE, 'git', return_value=b'@@ -12,2 +12,3 @@\n') as git:
            self.assertEqual(MODULE.hunks_for(Path('.'), 'PENDING', 'a.cs', 'abcdef0'),
                             [MODULE.Hunk(12, 2, 12, 3)])
            self.assertEqual(git.call_args.args[1:], ('diff', '-U0', 'abcdef0', '--', 'a.cs'))
    def test_pending_rows_keep_watched_contract_and_owner(self):
        manifest={'watched': {'files': [{'path': 'src/a.cs'}]}}
        with patch.object(MODULE,'json_load',return_value=manifest), \
             patch.object(MODULE,'load_index',return_value={}), \
             patch.object(MODULE,'scope_owners',return_value=[]), \
             patch.object(MODULE,'scope_owner_for',return_value='RS-H24'), \
             patch.object(MODULE,'worktree_paths',return_value=[('M','src/a.cs')]), \
             patch.object(MODULE,'hunks_for',return_value=[]):
            rows=MODULE.classify(Path('.'),Path('manifest'),Path('ledger'),'abcdef0','WORKTREE')
        self.assertEqual(len(rows),1)
        self.assertEqual(rows[0]['commit'],'PENDING')
        self.assertEqual(rows[0]['task_owner'],'RS-H24')
        self.assertEqual(rows[0]['status'],'outstanding')
        self.assertIn('src/a.cs',rows[0]['symbol_contract'])

if __name__ == '__main__':
    unittest.main()
