# RS-H06 fixture export

Started: **2026-12-05T16:16:14Z**. Final implementation checks: **2026-12-05T17:01:59Z**.
Codex lane; base `2f11171dd48a444a894bd4b27ff4a4ef0204c2e0`, frozen oracle
`85ec8623c1cb4c50a5293a970bb340ddee1530ec`. No commits, pushes or stash.
All item starts include shared brief/source review; end times are acceptance
checkpoints taken from `date -u`. Final report/hygiene closure is recorded below.

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Bundle format | done | Versioned schema, manifest, source hashes, provenance/redaction and SHA256SUMS | 2026-12-05T16:16:14Z | 2026-12-05T16:41:05Z |
| 2. Wire byte vectors | done | 908 source vectors; all 114 literal source locations; 156 codec types / eight EXPORT subtypes; six numeric-only captured message types | 2026-12-05T16:16:14Z | 2026-12-05T17:01:59Z |
| 3. Error outcomes | done | Exact API exceptions/accepted results; actual unknown-ID dispatch before logon and seated, flood budgets, peer state and next valid PING | 2026-12-05T16:16:14Z | 2026-12-05T16:41:05Z |
| 4. Data-table manifests | done | 14 static / four map tables, encrypted core, legacy ALR; 38 private inputs / 162 tables; explicit missing-corpus skip | 2026-12-05T16:16:14Z | 2026-12-05T16:41:05Z |
| 5. Exporter and drift check | done | Isolated C# project + depth-one build wrapper, non-writing drift checker and rust.yml gate | 2026-12-05T16:16:14Z | 2026-12-05T17:01:59Z |
| 6. Rust reader smoke | done | Three integrity/CRC tests, no new crate; fmt/clippy and workspace tests 3x | 2026-12-05T16:16:14Z | 2026-12-05T17:01:59Z |
| 7. Clean-checkout verification | done | Fresh detached worktree; public receipts and private table manifests byte-identical | 2026-12-05T16:16:14Z | 2026-12-05T17:01:45Z |
| 8. Ledger and glossary | done | Glossary, parity provenance and five RS-H06 PENDING ledger rows from classifier audit + explicit tooling contracts | 2026-12-05T16:16:14Z | 2026-12-05T17:06:46Z |

## Result and contract

The versioned public bundle is [tools/rs-oracle/bundles/v1](../../tools/rs-oracle/bundles/v1/).
Its [README](../../tools/rs-oracle/bundles/README.md) documents every payload,
canonical table serialization, provenance, private-data handling and reproduction.
The C# generator is `tools/rs-oracle/bundle-export/bundle-export.csproj`; its
wrapper is discovered by `tools/build-tools.sh`. CI runs the drift checker and
Python contract tests next to the existing config drift gate.

The exporter compiles copied Wire test sources with Roslyn value-returning taps
and executes **388 original public test cases**, retaining their Xunit assertions.
It extracts arrays, byte-span collection literals, manual/declarative expected
buffers and production calls without copying literal vectors by hand. The
published CRC scalar expectations and input bytes are also read from the original
tests. The one artwork-only live-world method is explicitly excluded from export;
the actual Wire test project runs it with artwork during focused verification.

The 908 vectors remain distinguished by provenance: **210 literal-native-cited,
44 hand-worked, 654 production or conservatively production-derived**. Each has
a test source location and raw-byte digest. Original test native citations stay
with the vector. Direct production snapshots precede later malformed-input
mutations; authored expected buffers are captured after their writes complete.
A separate scan verifies empty `Decode([])` span cases were not lost.

All **156 IFedMessage codec types**, **149 IDs**, all **eight EXPORT subtypes**
and all **21 port extension rows** have production encoder examples. The full
**157-row** frozen crosswalk retains direction/consumer and inactive status.
Nine inactive/no-producer rows remain inactive; one has an existing offline
codec. No production server producer is added. Captures retain exact bytes only
for numeric-only IDs 14,35,37,60,78,115 and one untouched allowlisted packet with
its original CRC. Other capture messages, names, chat, auth and private table
payloads are omitted. The committed capture is unchanged.

CRC fixtures cover the published check, empty seed, single zero, a zero residue
mapped to one, mixed messages and the original captured CRC. Boundary fixtures
include a 65,535-byte frame with var offset 20 / length 65,515, compressed pose
with sentinel/maximum values, truncations, ushort length wrap and packet count
caps. Exceptions record full invariant-culture type/message and their API layer.
Framing accepts unknown IDs; the real dispatcher records the existing soft
refusal, rate-limited TrapHack/unsupported diagnostics and a successful next
valid PING for both unseated and seated peers. Only diagnostic clocks/windows
are pinned in memory; no server source seam or policy is changed.

Synthetic plain/encrypted IGC inputs exercise the real IgcReader, StaticCore.Load
and MissionMap.Load. Per-table hashes cover canonical **decoded fields**, not raw
payloads or IDs alone; row/ID order stays observable, and raw IEEE representations
retain negative zero and NaN payload bits. The synthetic P729RPL1 legacy ALR goes
through BattleReplay and ConnectionSession.ReplayPacket, with a final state hash.

Private mode verifies every frozen top-level file and expected-present map
locator by SHA-256. This host generated **one core + 37 maps = 38 inputs / 162
tables**, recording counts, ordered IDs and canonical decoded-table hashes.
Private rows and original bytes are never written. The private receipt stays
beside the public output, outside the repository. Without the corpus, generation
prints `SKIP: private corpus missing`, writes a structured skipped result, and
the unittest reports that exact skip reason. Hash mismatches fail. Both branches
were exercised. Public bytes match regardless of corpus availability.

No C# wire/encoder/decoder behavior, Rust packet/data codec, simulation rule,
service, store, listener or environment variable was added. All protected oracle,
journal, checkpoint, state, tape and determinism paths remain untouched.
Native references are existing-rule reachability only, with no new game-rule
parity credit; see `docs/parity/rs-h06-fixtures.csv`.

## Reproducibility finding and clean worktree

The first fresh-worktree run correctly failed on one production-derived research
briefing vector: the original test selected between tied largest authored plans
using filesystem enumeration order. The copied exporter harness now sorts
Directory.GetFiles ordinally before the original selection and hashes all
public authored plan inputs and their reader source. Original test and production
sources remain unchanged. This also makes different checkout file order a
meaningful negative control rather than a hidden source of golden drift.

To honor the no-commit lane, a temporary shared local clone hosted a fresh
**detached git worktree** at the base SHA. Exact tracked WIP changes and new task
files were overlaid (excluding the supplied brief, local configuration, caches
and build outputs). The exporter and dependencies rebuilt there from clean
bin/obj directories. The clean missing-corpus drift check passed; original and
fresh worktree exports then matched every public receipt and the entire private
manifest byte for byte. The final snapshot covered 46 candidate files;
report receipts were refreshed afterward without changing fixture inputs.
No WIP commit or root index mutation was needed; temporary checkouts were removed.

Public SHA256SUMS digest: `49a1f4a12f344c9f3d00b7581671d09283c9fc6b1aa373d6cd22c5b75b286fb8`.
Private table-manifest digest: `39be5fe8d3377557cc2d0492052369adb0692996f3bb62e08629a506d5617e77`.
The manifest hashes all 19 payload files; SHA256SUMS also covers the manifest.
Self-hashing exclusions are explicit. The Rust test rejects missing/extra files
and checks every listed digest, vector digest and CRC.

## Verification

- Solution build: **0 warnings / 0 errors**, SDK 10.0.404, normal NuGet audit.
  Read-only default caches initially blocked bootstrap; final builds used writable
  ignored scratch caches. No audit/source/advisory exception was introduced.
- `tools/build-tools.sh`: **all 167 tool projects built**. The final exporter
  revisions were also rebuilt independently with **0 warnings / 0 errors**.
- Actual Wire classes with artwork under the shared test lock: **389/389 x3**
  fresh processes, including the artwork-backed method omitted from export.
- New Python contract tests: **8/8 x3** with mounted private inputs; **7 pass /
  1 explicit private-corpus skip x3** without them. Byte tampering is rejected.
- Final non-writing drift check: public fixtures, manifest and SHA256SUMS match;
  private inputs verify. A fresh worktree independently regenerates both.
- Rust `fmt --check`, `clippy --workspace --all-targets --locked -- -D warnings`:
  pass. `cargo test --workspace --locked`: **16/16 x3**, including all three new
  bundle tests. Rust 1.95.0 via the requested toolchain path and scratch CARGO_HOME;
  existing serde_json only, no new crate.
- Glossary link check, parity scorecard, diff whitespace check and candidate
  public-hygiene scan pass. The publish guard confirms no new commits; the
  separate candidate scan is the meaningful worktree-content check.

## Full fast-tier result and isolation

Exactly **one** full .NET fast-tier run: **17,593 cases in 697.620 seconds**,
**17,583 passed / 3 failed / 7 not executed**. All nine infrastructure checks
pass; coverage is complete and no process aborts. The calibrated limit was
**12.100 seconds**. The original broad gate remains **red**.

The three assertions are outside this task and match existing flake-ledger
families. Every failed/over-limit method ran in **three fresh isolated processes**
under the shared lock:

| Method / family | Broad observation | Isolated outcome |
| --- | --- | --- |
| P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct | Classic + Modern, 1920 default; existing software-GL hashes C100F69A43C7A4E8 / 1093B39B5B9BA161 | 19 passed / same 2 failed in each run; exact existing signatures |
| MinerDecisionCycleLiveTests.Idle_npc_repeats_mine_sell_cycle_indefinitely_after_first_sell | cycle 1 mining not begun; 51.165 s | 1/1 x3; 4.008 / 5.422 / 4.149 s |
| P796 varied loadouts | one passing case 14.689 s | 3/3 x3; all below calibrated limit |
| P814b turret seats | passing case 17.901 s | 1/1 x3; all below calibrated limit |
| SC2 nanite support | one passing case 16.436 s | 2/2 x3; all below calibrated limit |
| P999 civilization buy gates | one passing case 19.537 s | 10/10 x3; all below calibrated limit |

The five timing offenders include the failed miner case. Existing ledger
references and exact isolated timings are in the compact receipts. No assertion,
HUD golden, test tier, timeout, quarantine, calibration or flake-ledger entry was
changed to mask these results. All 389 Wire cases also pass in the broad run.

## Ledger, hygiene and receipts

The unchanged classifier does not accept an uncommitted revision directly.
The existing read-only `tools/rs-oracle/config/classify_wip.py` adapter invokes
`tools/rs-oracle/classify_changes.py` with `--from 2f11171d --to WIP --audit-clean`;
it maps WIP Git queries to worktree reads without staging or new Git objects.
It finds no watched production-path change. Its audit row and four explicit
fixture/data/Rust/documentation rows have owner **RS-H06**, commit **PENDING**,
and outstanding review status in `docs/plans/rust-server/ledger/changes.csv`.
The integrating reviewer replaces PENDING at merge.

Compact sanitized receipts are in [RS_H06_FIXTURE_EXPORT_assets](RS_H06_FIXTURE_EXPORT_assets/).
Their own checksum list is separate from the bundle's. Raw logs and private
receipts remain outside tracked content. Candidate scans find no secret,
personal-email, absolute-home or private-IP additions. New binary inputs were
reviewed as authored synthetic records or strictly allowlisted bytes from the
already-committed capture; no private game-data bytes or rows were added.
The supplied brief remains untouched. HEAD and the root index remain unchanged.
All changes are left in the working tree. Total curated task content is below
**2 MB**; final size and closure clock are recorded in the hygiene receipt.

Report and hygiene closure: **2026-12-05T17:06:46Z** (within the four-hour cap).
