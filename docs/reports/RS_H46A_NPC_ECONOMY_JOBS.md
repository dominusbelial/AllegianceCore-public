# RS-H46A — NPC economy jobs

Started **2026-12-08T22:58:47Z**, base `85ea8222`, Codex lane. All times below
are actual UTC clock readings. Changes remain in the working tree; no commits,
pushes or stash. Finished **2026-12-09T00:19:18Z**, within the five-hour cap.
The seven brief items are implemented and exercised. Repository
qualification remains **not done** because the base fails workspace formatting.

## Brief items

| Item | Status | Start–end UTC; actual output / evidence |
| --- | --- | --- |
| 1. Economy jobs | done | Dec 8 22:58:47–Dec 9 00:07:20. Miners, builders, construction and layers implemented; **20 new tests passed ×3**, zero failures/ignored. [Kernel](../../src/Allegiance.Server.Rust/src/sim/jobs_econ.rs), [test counts](RS_H46A_assets/rust-counts.json). |
| 2. Differential | done | Dec 9 00:00:35–00:05:24. Golden write then strict: **31 public suites equal** against original instrumented C# and pristine C#. Private: **57 classes, 178 cases, 5,295 rows equal**, no unresolved references. [Write](RS_H46A_assets/proof-write.json), [strict](RS_H46A_assets/proof.json). |
| 3. Live-sourced chain | done | Dec 9 00:04:01–00:04:04. **1,200 ticks /190,950 ordered rows equal**; 30 sales/paydays, treasury 1,200; two build starts, one interruption, one replacement station; **2,491 double +240 single draws**. [Strict live receipt](RS_H46A_assets/proof.json). |
| 4. Negative controls | done | Dec 9 00:05:16–00:05:24. Both compiled mutants caught: skipped capacity → **tick 0, ship 900, ore**, `42b40000` vs `42b58000`; double progress → **tick 2, ship 900, position.z**, `418c0000` vs `00000000`. [Mutant hashes and output](RS_H46A_assets/proof.json). |
| 5. Performance / allocations | done | Dec 9 00:03:38–00:05:30 (includes lock/build wait). Release, 200 ships, five paired samples: median **Rust 77.24 µs /C# 134.01 µs** per economy pass; Rust **0 allocations**, C# **62,680 bytes/pass**. All paired final states equal. [Measurements](RS_H46A_assets/performance.json). |
| 6. C# goldens | done | Dec 8 23:16:06–23:19:36. Both Live P928 cases: **2 passed ×3**; ShipKinematics: **4 passed ×3**; zero failures/skips, each class alone under the shared lock. [Run output](RS_H46A_assets/managed.json), [named cases](RS_H46A_assets/test-details.json). |
| 7. Ledger / glossary / parity | done | Dec 8 23:31:46–Dec 9 00:19:02. Classifier exit 0; **10 additive ledger rows**, including its audit row, all `PENDING` / seventh field `RS-H46A`, all 11 fields. Glossary **1,741 paths OK**; **35 LF parity rows validated**; scope/hygiene clean. [Classifier](RS_H46A_assets/classifier.json), [documentation](RS_H46A_assets/documentation.json), [final state](RS_H46A_assets/final-state.json). |
| Repository qualification | not done | Dec 8 22:59:43–Dec 9 00:18:22. Final tools: **199 projects built**. Solution **0 warnings /0 errors**; strict Clippy passed; workspace **491 passed, 0 failed, 2 ignored ×3**. Existing oracle sweep passed after the documented WS lockfile workaround. **Workspace fmt fails on unchanged base file**; `cargo-deny` unavailable. [Rust](RS_H46A_assets/rust.json), [managed](RS_H46A_assets/managed.json), [oracle sweep](RS_H46A_assets/oracles.json), [WS recheck](RS_H46A_assets/ws-recheck.json). |

The kernel uses H43's actual ordered ship/equipment world, H45 legality,
navigation and turn solver, and H40 resource setters. Synchronous host callbacks
retain H41 death, H42 deployment/draws, H48 credit/payday, H49 successor selection
and H50/H51 registration ownership. Ore holds, rocks, effect envelopes and reusable
scratch live in the new owner. Completion consumes the builder before replacement;
interruption releases the rock. Sale notification precedes credit, payday and hold
clear. Tests cover callback retirement, capacity/depletion, competing miners,
signed-zero orientation, loadout clearing and .NET 10 saturating money conversion.
Steady-state scratch/effect capacity is reused without dropping participants.

Only one module declaration and owned Cargo test/example blocks were added to
shared Rust files. No dependencies, production C# edits/seams, clients, services,
environment settings or H46b implementation were added. This is a tested library
slice; no production backend is enabled. Integration boundaries are documented
in the [driver README](../../tools/rs-jobs-econ-oracle/README.md).

The driver calls original C# rules through scratch observation instrumentation;
a second executable links pristine Core/Server. It compares ordered events and
raw float/double bits, resources, station state and RNG consumption per step.
The pristine chain comparison omits pre-existing H43/H44 observation-only rows;
every economy row is retained, and instrumented C# versus Rust compares all rows.
Required mine/sell, depletion, destruction, interruption/restart, completion and
mine/probe cases all ran. Private coverage comprises **22 builder, 11 miner and
24 layer classes**: 143 builder completions, 11 sales, 24 deployments/consumptions.
Only aggregate counts/hashes are public. Strict receipts contain observed source
and binary hashes; the manifest pins **owned files only** and checks source
stability across execution.

The live extension retains the original combat input/control/clock stream
(SHA-256 `e0d0233a2535105fec4029f0faf8474ac7cb433463879f05ceb4460bfc001f11`)
and adds a controlled third economy sector on the same mission/RNG, with scripted
dock/kill boundaries. Its He3 value is 80, unused by the original combat slice.
This proves the controlled live-sourced extension, not an authoritative private
world replay. Entire transcripts compare byte-for-byte at runtime; the public
live golden retains economy rows plus a full transcript digest per tick. Full
traces stay in ignored `.scratch/rs-h46a/` to meet the evidence limit.

Construction uses absolute `Update(now)`, so repeating the identical call is
idempotent. The compiled double-progress control doubles elapsed time, the
non-idempotent interpretation of applying progress twice. Native and C# policy
anchors are classified per rule in [parity](../parity/rs-h46a-jobs-econ.csv).
The mounted native corpus lacks the construction-envelope header: the available
native call sites are cited, while envelope math is explicitly C#-port policy.

Performance times only mining/construction passes: 100 miners +100 builders,
100 warm-up ticks, 1,000 measured ticks, five alternating fresh Release pairs.
Setup, navigation, serialization, cold searches and completion are excluded.
Rust's external allocation meter reports zero calls/bytes in every pair; its
positive control detects **one 4,096-byte allocation**. The independent Rust test
also checks zero warmed allocation/deallocation over 100 passes. C# uses thread
allocation accounting. Results are local shared-CPU observations, report only.

Final Rust verification ran Dec 9 **00:00:35–00:07:20**, with `TMPDIR=/tmp`:
strict Clippy and all six test runs passed. `cargo fmt --check` reports only
`examples/join_serve.rs:300` at the base; its bytes still equal `85ea8222`.
The brief forbids editing that foreign home, so it remains unchanged. Owned
formatting is clean. `cargo deny --locked check` was attempted and reports
`no such command: deny`. These are recorded limitations, not a green full gate.

The solution build ran Dec 8 **22:59:43–23:00:45**, with
`-p:NuGetAudit=false`, zero warnings/errors. The initial tools sweep ran
**23:00:45–23:16:06**, green; the final sweep ran Dec 9 **00:09:45–00:18:22**, with
**all 199 tool projects built**, including the new harness (zero warnings/errors).
[Final tools output](RS_H46A_assets/tools.json).
The **47 existing oracle invocations** ran Dec 8 **22:59:44–23:48:41**;
46 initially passed. WS's disposable mutant crate rejected a pinned yanked
`serde_core` during fresh offline resolution. The unchanged H30/H31 checker was
rerun **23:52:55–23:56:08**, seeding only its disposable crate with the repository
lockfile: all tapes, unchanged C# transport checks and four compiled controls
passed. No foreign sources, dependencies or manifest pins changed. Identity,
logon, join, team and social each ran write then strict; all requested live
checks ran. No extra fast/training/window suites were run, as the brief excludes
them and no C# seam was added.

Full command logs remain ignored under `.scratch/rs-h46a/verification/`;
public receipts contain actual output summaries and full-log hashes. Publication
checks cover decompressed synthetic fixtures and every owned source/receipt.
Evidence is approximately **0.53 MB**, below 2 MB; no private game records,
absolute home paths, personal emails or secrets were found. [Hygiene receipt](RS_H46A_assets/hygiene.json).
