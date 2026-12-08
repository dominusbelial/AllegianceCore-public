# RS-H43 — Dock, board and rescue

Started **2026-12-08T10:54:40Z**; report finalized **2026-12-08T12:35:12Z**. All clocks are actual UTC `date -u` readings. Base `c6664b9e`; Codex lane. No commits, pushes or stash.

## Brief items

| Item | Status | Actual run evidence | Start UTC | End UTC |
|---|---|---|---|---|
| 1. Dock kernel | done | 20 functional/golden tests + allocation test pass 3×; fmt/clippy clean; workspace 3× passes. [Rust receipt](RS_H43_assets/rust.json). | 2026-12-08T10:54:40Z | 2026-12-08T12:32:55Z |
| 2. Differential | done | Write→fresh strict: 36 public tapes / 1,350 steps / 107,949 rows each; pristine C# equal. All 153 private bay classes equal. [Write](RS_H43_assets/oracle-write.json), [strict](RS_H43_assets/oracle-strict.json). | 2026-12-08T12:18:14Z | 2026-12-08T12:32:43Z |
| 3. Live-sourced run | done | 1,200 ticks / 105,604 rows, exact events/state/RNG; 12 dock/eject/rescue cycles. Pristine control equal. [Strict receipt](RS_H43_assets/oracle-strict.json). | 2026-12-08T12:31:25Z | 2026-12-08T12:31:26Z |
| 4. Negative controls | done | Both compiled mutants caught: tick 0 deny→membership, field event; tick 0 rescue-attempt, rescuer 901→902. [Strict receipt](RS_H43_assets/oracle-strict.json). | 2026-12-08T12:32:36Z | 2026-12-08T12:32:43Z |
| 5. Performance note | done | Ten fresh-process pairs; identical states; zero Rust loop allocations; positive control 1 call / 4,096 bytes. [Receipt](RS_H43_assets/performance.json). | 2026-12-08T12:30:15Z | 2026-12-08T12:30:52Z |
| 6. C# goldens | done | Both P928 Live cases: 2 passed ×3, no skips. ShipKinematicsGoldenTests: 4 passed ×3, no skips. [Receipt](RS_H43_assets/managed.json). | 2026-12-08T11:10:50Z | 2026-12-08T11:15:55Z |
| 7. Ledger and glossary | done | Six appended PENDING/RS-H43 rows; all 450 ledger rows have 11 fields. Additive glossary; 41 LF parity rows validate. [Ledger](RS_H43_assets/ledger.json), [audit](RS_H43_assets/hygiene.json). | 2026-12-08T12:21:40Z | 2026-12-08T12:34:42Z |
| Full repository qualification | not done | Every requested run completed; Fast remains red for the four ledgered assertions and five timing offenders below. Other required checks pass; optional cargo-deny unavailable. | 2026-12-08T10:55:21Z | 2026-12-08T12:35:12Z |

The owned kernel covers station/carrier bays, approach/steering, debounce and refusal, capture/allied callbacks, seats and promotion, launch servicing, ejection, oxygen expiry and ship/station/probe rescue. H40 equipment remains the single resource state. Sorted identity lookup preserves separate sector traversal order; nested snapshot epochs protect retired slots through synchronous callbacks. Storage grows at population/loadout peaks, with no participant truncation. Integration contracts are in [README](../../tools/rs-dock-oracle/README.md).

The harness invokes original C# Core/Server methods in observation-only scratch copies and an independent pristine-production process. There is no production C# seam. It compares ordered callbacks plus raw pose, controls, resources, part/cargo accumulators, gunner/seat bindings, clocks, station launch state and sector membership. Private coverage: **117 stations + 36 carriers**, zero missing models, 3,081 garage checks, 989 inside results, 183 successful docks, 234 station launches and 72 carrier relaunches. Only private counts and hashes are published.

The live chain reuses every clock/control of the H36..H42 combat tape on the same Mission/ships/RNG, adding 12 normal docks, 12 ejections/ship rescues and 24 undocks. This is a controlled live-sourced synthetic world, not a production server or authoritative private-world replay. Transit, AI, scoring and client dispatch remain with H44/H46/H51/H56. All 41 [parity rows](../parity/rs-h43-dock.csv) are test-only and earn zero production headline credit.

## Verification

`dotnet build AllegianceCore.slnx -p:NuGetAudit=false` passed with **0 warnings / 0 errors** (10:55:21–10:56:16 UTC). The final **192-project** `tools/build-tools.sh` sweep passed, including the new driver, with **0 warnings / 0 errors** (12:18:28–12:30:12 UTC, including lock wait). [Managed receipt](RS_H43_assets/managed.json), [tools receipt](RS_H43_assets/tools-details.json).

The required existing oracle sweep completed 56 invocations. Its sole transient failure was narrowphase compiling an intermediate H43 enum import; after correction, its strict recheck passed. Every required oracle now has a passing strict result, including identity/logon/join/team write→strict and their live checks. No existing oracle pins required edits. [Sweep](RS_H43_assets/oracles.json), [recheck](RS_H43_assets/narrow-recheck.json). The UDP schedule check's nondeterministic loopback receipt was hashed and restored to base bytes. [Receipt](RS_H43_assets/schedule-receipt.json).

Exactly one `tools/run-tests.sh --tier fast --no-build` invocation ran (11:16:04–11:27:00 UTC): **17,738 passed / 4 failed / 7 skipped**, 17,749 discovered. Infrastructure passed; five passing cases also exceeded the 11.525-second calibrated limit. Existing [flake ledger](../TEST_FLAKES.md) signatures:

- P1091 1920/default Modern: `1093B39B5B9BA161` vs `28FB84F3BD41A188`; Classic: `C100F69A43C7A4E8` vs `DEAF3D5912741439`.
- ThreePeerSeededSessionTests: side expected 1, actual −2; **1 passed ×3 alone**.
- AsteroidMinedLiveTests: queued receipts expected 1, actual 2; **3 passed ×3 alone**.
- Timing: SC2NaniteSupport civ 3/25, P814Gunner, P999CivStrategy civ 5 and P750NativeAsteroidTypes, all passed.

[Fast summary](RS_H43_assets/fast-summary.json), [failure details](RS_H43_assets/test-details.json), [isolations](RS_H43_assets/isolates.json). These passing isolations do not turn the failed Fast gate green.

`TMPDIR=/tmp` Rust qualification: `cargo fmt --check`; `cargo clippy --workspace --all-targets --locked -- -D warnings`; new targets `dock`/`dock_alloc` 3× alone; `cargo test --workspace --locked` 3× — **all pass**. Final run: 12:24:55–12:32:55 UTC. `cargo deny --locked check` could not run: **no such command: deny**. [Receipt](RS_H43_assets/rust.json). Library `#![forbid(unsafe_code)]` remains; unsafe allocator forwarding is confined to the isolated test executable, and the separate process meter is C.

Actual own proof commands: `python3 tools/rs-dock-oracle/check.py --write --no-build --negative-controls --core /srv/corpus/Artwork/PCore001.igc`, then the same command without `--write --no-build` for a fresh strict rebuild. All source hashes stayed unchanged through each run. Write, strict and benchmark use the **same Rust and pristine C# binary hashes**; public and private transcript hashes agree between write and strict. The managed lock is acquired internally; no oracle was wrapped in flock.

## Performance

`python3 tools/rs-dock-oracle/bench.py`: five samples per size, 100 warmups and 1,000 measured ticks per process, alternating arm order. Report only; shared local CPU load and no affinity control. Rust/C# final raw states are identical in all ten pairs.

| Pods / rescuers / docking ships | Rust median µs/tick (range) | C# median µs/tick (range) | C# allocated bytes/tick |
|---|---:|---:|---:|
| 1 / 1 / 1 | 0.102 (0.100–0.169) | 0.944 (0.890–0.986) | 1,248 |
| 400 / 400 / 400 | 590.763 (584.387–653.491) | 5335.855 (5285.747–5843.346) | 489,624 |

Rust measured **zero allocation calls / bytes** in every timed loop; the actual 4,096-byte control was detected. The independent warmed allocator test also measures zero allocations **and frees** through rescue drains, docking, seat churn, promotion, ejection and oxygen. Timings cover rescue detection/queueing and normal dock latching, including resets. Rescue placement, restock, scoring, networking, construction and formatting are outside this timing; C# retains its production diagnostic-string work. [Paired samples/toolchains/binary hashes](RS_H43_assets/performance.json).

The [scope/hygiene audit](RS_H43_assets/hygiene.json) checks tracked and untracked publishable changes, including decompressed fixtures: production C# and Cargo.lock unchanged; one module declaration; own Cargo targets only; additive shared edits; 31 owned source pins and **zero shared pins**; no secrets, personal emails, absolute home paths, private IPs or new media. Evidence is below **2,000,000 bytes**. The supplied brief remains untouched and untracked. No service/config/client changes, commits, pushes or stash; nothing is staged and HEAD remains at the base. The commit-only publish guard reports “no new commits”; the separate working-tree scan covers the actual edits.
