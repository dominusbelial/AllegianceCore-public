# RS1 — Rust server planning report

Completed as a planning-only first draft on `codex/rs1`, based on `a4aa0505374781cb6463b166c23612eaa310c654`. No Rust implementation, C# server/client changes, commits, pushes, remote-host access or toolchain installations were performed.

The deliverable is [RUST_SERVER_PLAN.md](../plans/RUST_SERVER_PLAN.md). It covers the measurement/stop gate, current interfaces and shared Core, determinism and differential oracle, architecture, eight ordered phases with entry/exit criteria, maintenance alongside the C# feature lane, ranked risks and toolchain/CI/compose rollout. It ends with questions for Domingo/Claude; execution remains for a later reviewed dispatch.

The recommendation is measurement and C# allocation/algorithm/layout experiments before funding a full rewrite. A Rust prototype must demonstrate a representative whole-tick benefit; isolated kernel speed is insufficient. No rig performance numbers were independently verified.

Verified findings that affect the plan:

* Pause measurement already exists in opt-in `[slowtick]`; the missing evidence is continuous peak-window pause share, rather than a completely absent pause API (`src/Allegiance.Core/Profiling/TickProfiler.cs:203`, `src/Allegiance.Core/Profiling/TickProfiler.cs:349`).
* Seeded maps and benchmark seeds do not make full matches deterministic: production weapons still default to ambient RNG, and cadence/identity/ping paths use wall clocks (`src/Allegiance.Core/Sim/Weapon.cs:82`, `src/Allegiance.Core/Sim/Ship.cs:3006`, `src/Allegiance.Server/Server.UpdateCadence.cs:23`). The first oracle milestone is C# vs C# replay.
* The native FedMsg matrix has 136 rows, while 20 additional implemented message IDs used by Server are outside it. [wire-matrix-gaps.csv](../plans/rust-server/wire-matrix-gaps.csv) enumerates only those omissions, preserving the existing matrix as the main inventory.
* The [surface inventory](../plans/rust-server/surface-inventory.json) records 167 config properties, 22 CLI aliases, 26 literal Server environment reads, 195 literal log tags and 51 project references to Server. Those in-process consumers require explicit dispositions alongside wire compatibility.
* Source enumeration found 34,595 physical C# lines in Server and 65,890 in Core. Rust tooling is not available on this workstation's PATH; runner/rig tooling remains unverified. Native checkout HEAD was `052f51791e0980519a1d95441e4ac01f5840ab02`, with 25 pre-existing working-tree entries; per-file citation hashes identify the actual reference bytes.

Only a pointer to the plan was added to GLOSSARY.md. Supplementary inventories include source anchors/hashes and a re-grep receipt. No parity CSV was changed because no gameplay rule was ported.

## Validation

[validation.json](RS1_assets/validation.json) records the final results. Source citations were checked by reading each exact nonblank source line and requiring `rg -n -F` to return the cited line number; their semantic relevance was separately reviewed. Inventories were cross-checked against the stated enumeration scopes; no rig-only configuration or parser completeness is claimed.

The initial simultaneous solution/tools build collided on generated MonoGame content and also hit the sandbox's read-only default NuGet HTTP cache. Sequential builds with a worktree-local `NUGET_HTTP_CACHE_PATH` resolved those issues. All 88 tools built; a cached NU1900 warning in strobe-proof was cleared by forced restore followed by a zero-warning build. No source or warning policy was changed.

The single Fast sweep completed in 309.5 s: **10,923 passed / 6 failed / 3 optional skips**, with no timing offenders or quarantine flakes. The five `PlayerBundlePathsTests` failures came from temporary install paths inheriting the checkout's `local.env`; the profile-editor failure came from the read-only default user configuration directory. Both environment limitations are already documented in `docs/TEST_FLAKES.md:28` and `docs/TEST_FLAKES.md:32`. The original suite result remains **FAIL** and the whole sweep was not repeated.

The isolated verification uses a `/proc/<parent>/fd/3` lexical alias to the same disk-backed worktree scratch directory for TMPDIR, plus task-local XDG_CONFIG_HOME. This changes test environment only; assertions and production code are unchanged. The complete nine-case path class passed **3/3 isolated invocations**; the exact profile-editor method passed **3/3 isolated invocations**. These are environment-context failures, not new load flakes, and no new ledger entry was needed.

The solution build passed with **0 warnings / 0 errors**; all **88 tools** built. Base compose, debugserver overlay and Postgres overlay `config --quiet` checks passed (a disposable placeholder supplied the required Postgres password solely for config validation). Glossary links, Markdown local links, LF/table structure and `git diff --check` passed.

No new or affected tests were introduced, so the new-test three-run requirement does not apply. No AOT publish was required because Server/Core were unchanged. Temporary build/test caches were used only under ignored worktree scratch; only compact validation summaries are retained in the deliverable.

## Remaining review work

Domingo/Claude should approve or amend the proposed performance thresholds, choose whether to fund P0, supply the exact rig workload/config and private parser inventory, and assign toolchain/oracle maintenance ownership. The plan explicitly holds remote experiments and deployment with the operator.
