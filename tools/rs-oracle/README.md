# tools/rs-oracle — frozen oracle, crosswalk and drift classifier (RS-H01)

The Rust server port keeps C# at the oracle SHA as the behaviour authority
(`docs/plans/RUST_SERVER_PLAN.md` §1, §4, §7). This directory holds the
machinery every later session consumes:

| Path | Owner row | Purpose |
|---|---|---|
| `manifest/manifest.json` | RS-H01 | Frozen digests, shipped-asset hashes, recomputed RS2 counts, private-corpus locators. Schema in `manifest/README.md`. |
| `manifest/private-inputs.json` | RS-H01 | Artwork corpus by locator + expected SHA-256 only (no bytes). |
| `build_manifest.py` | RS-H01 | Deterministic generator for the manifest. |
| `build_crosswalk.py` | RS-H01 | Regenerates `docs/plans/rust-server/ledger/{rules,wire,config}.csv` from the RS2 inventories and `docs/parity/*.csv`. |
| `classify_changes.py` | RS-H01 (consumed by RS-H79) | Diffs the watched path set and drafts outstanding ledger rows; `--check` gates stale rows. |
| `bundles/`, `bundle-export/` | RS-H06 | Versioned independent Wire bytes, production examples, CRC/refusal fixtures, decoded table manifests and explicit private-corpus skip; see `bundles/README.md`. |
| `tests/` | RS-H01 | Determinism, fixture-branch, outside-set, sensitivity and `--check` tests. |

## Commands

```sh
# Freeze / refresh the manifest (deterministic)
python3 tools/rs-oracle/build_manifest.py --sha 85ec8623

# Refresh the private-corpus locators + hashes (needs ALLEGIANCE_ARTWORK_PATH)
python3 tools/rs-oracle/build_manifest.py --sha 85ec8623 --scan-private

# Regenerate the rule/wire/config crosswalk
python3 tools/rs-oracle/build_crosswalk.py

# Draft ledger rows for every watched-path change since the acknowledged SHA
python3 tools/rs-oracle/classify_changes.py --from 85ec8623 --to HEAD \
    --append docs/plans/rust-server/ledger/changes.csv

# Same, plus one impact=none row per commit that touches no watched path
python3 tools/rs-oracle/classify_changes.py --from 85ec8623 --to HEAD --audit-clean \
    --append docs/plans/rust-server/ledger/changes.csv

# Gate: exit non-zero when outstanding rows are older than two review cycles
python3 tools/rs-oracle/classify_changes.py --check

# Tests (fresh processes)
python3 -m unittest discover -s tools/rs-oracle/tests -v
```

## What the classifier does and does not do

* It diffs only paths listed in `manifest.watched.files`. A change outside that
  set produces no row (unless `--audit-clean` is asked to record the audit).
* It maps each changed file to likely contracts from the crosswalk by line:
  parity row ids (`rule:`), wire ids (`wire:`), config keys (`config:`) and
  external consumers (`consumer:`). Line-precise hunks beat file-level cites.
* It **never decides impact**. Every draft row is `impact=unclassified`,
  `status=outstanding`, with `task_owner` from the crosswalk/task sequence or
  `unassigned`. Plan §7: "a changed file is a review trigger, not proof of
  impact".
* `--check` reads the ledger (default `docs/plans/rust-server/ledger/changes.csv`)
  and fails when an outstanding row's commit is older than
  `--max-cycles × --cycle-days` (default 2 × 3.5 days, twice-weekly reviews).
  RS-H79 wires it into CI; this session does not edit workflows.

## Determinism and safety

Stdlib only, no network, sorted output, LF endings, relative repo paths only.
Fixture repositories are created under `.scratch/` (git-ignored) and removed by
the tests; nothing is ever pushed.
