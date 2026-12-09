# rs-apply-oracle — RS-H68 apply and recover differential

The independent C# half and the Rust half of the update apply/recover proof
(`RS-H68_BRIEF.md` items 2–4). The C# arm is authoritative: it writes the staged
state with the unchanged production `UpdateState` writer (`installed.json`,
`staged-manifest.json`, `pending.json`, the staging bytes), then applies and
recovers it with the unchanged `UpdateApplier`. The only test hook is the
production internal `UpdateApplyTestSeam`, which the driver installs by
reflection exactly as `tests/Allegiance.Update.Tests` does through
`InternalsVisibleTo`; nothing in `src/Allegiance.Update/` is edited.

```
python3 tools/rs-apply-oracle/check.py --write   # first run / refresh
python3 tools/rs-apply-oracle/check.py           # strict
```

No flock: the script builds and runs a standalone tool, not the .NET test suite
(`/tmp/allegiance-test-tiers.lock` guards test runs only).

## What is compared

One block per case and **boot** (`field|value` lines), byte for byte:

| Field | Meaning |
|---|---|
| `outcome` | `UpdateApplyOutcome` (`applied`/`failed`, version, detail — the C# null version prints empty) |
| `crash` | an injected process death at a named step (`after-copy#2`): no outcome, the journal stays |
| `log` | every line the applier writes, verbatim |
| `exec` | `bin/server`: SHA-256, Unix mode and the exit code of running it (the prior executable proof) |
| `pending` / `installed` / `discarded` / `journal` | the exact on-disk bytes (`-` when absent) |
| `file` | every application file (the state subtree excluded): path, SHA-256, mode, size |
| `state` | every file under the state root: same columns |

Boots are sequential: a crash case's later boots run on the tree the crash left,
exactly like process restarts. The state root is `<appRoot>/autoupdate`; in the
`separate-roots` case it is a **separate physical directory** reachable there
through a directory symlink (C# has no separate-root parameter, and the port
keeps the same logical layout).

## Cases

* `clean-apply` — four replacements (one executable, one in a new directory),
  one unchanged staged file, two obsolete files removed, the player's own file
  kept;
* `attempt-limit` — three boots failing at `after-copy#1` (each rolls back) reach
  the retry cap: the marker, staging and staged manifest are discarded, the P976
  tombstone is written, and the fourth boot reports `no pending update`;
* `corrupt-journal` — an unreadable journal refuses the apply with nothing
  touched and no attempt counted;
* `missing-staged` — a staged file absent: the whole set is verified before the
  first mutation;
* `obsolete-only` — deletions only (no staged installs), `installed.json` still
  committed;
* `separate-roots` — clean apply with the state on a separate directory;
* `crash-backup-1`, `crash-mode-1`, `crash-copy-1`, `crash-copy-2`,
  `crash-delete-1`, `crash-before-commit`, `crash-after-installed`,
  `crash-after-commit` — an interruption after every persistent step, then **two
  restarts** to the same final tree as `clean-apply` (asserted by `check.py`,
  not just compared), with `bin/server` present, intact (old or new bytes),
  executable and running after every interrupted boot.

## Assertions beyond equality

`check.py` requires:

* C# and Rust dumps byte-equal **and** equal to the committed golden
  `tools/rs-apply-oracle/golden.dump` (strict mode works on a fresh checkout);
* every crash case's final tree equals `clean-apply`'s final tree, with no marker
  and no journal left;
* every interrupted boot's `bin/server` runs with exit 0, mode 0755 and either
  the old or the new SHA-256 (never a torn file).

## Negative controls

`check.py` compiles two real source mutants in a disposable scratch copy of the
crate (the tree is never mutated) and requires each to be caught at a named
case, step and field:

* `skipped-journal-write` (the journal write in `write_journal` removed) →
  caught at `crash-backup-1` run 1, step `Backup#1`, field `journal`;
* `ignored-attempt-limit` (the retry cap in `record_apply_failure` disabled) →
  caught at `attempt-limit` run 3, step `AfterCopy#1`, field `log` (the discard
  line is missing).

## Rust restart proof

Every Rust boot is a real child process of `apply_oracle`
(`--apply <app-root> [--die|--fail step:ordinal]`). An injected death returns
from `service::update_apply` with the journal and the partial tree on disk and
exits 3 without unwinding — the same disk state a kill leaves — then two more
child processes restart on that tree and must reach the C# final state.

## Workspace

`.scratch/rs-h68-workspace/` (gitignored): per case `install-initial` (the v1
tree plus the staged state), `case.json` (the boot sequence), and the two arms'
trees; `manifest.json` (source hashes, counts, control receipts). The golden is
committed under this directory and holds only synthetic fixture bytes — no
keys, no private data.
