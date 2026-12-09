# RS-H58 — showcase and skirmish policy

Base `f02ca81b`; Codex lane. Started **2026-12-09T20:26:04Z** (`date -u`).
Finished **2026-12-09T21:25:01Z** (58 min 57 s, within the 5 h cap). All clocks below are actual UTC `date` readings.
No commits, pushes or stash. Changes remain in the working tree.

## Brief items

| Item | Status | Start / end (UTC, 2026-12-09) | Actual run evidence |
| --- | --- | --- | --- |
| 1. Showcase/skirmish policy | done | 20:26:04 / 21:16:35 | `rules/showcase.rs` + `showcase/`; focused tests **12 passed ×3**, allocation test **1 passed ×3**. Policy/map/preset differential passed; allocation output below. |
| 2. Differential | done | 21:14:52 / 21:19:49 | `check.py --write --live --negative-controls`, then strict from an initially absent `.scratch/rs-h58-fresh/`: **10 scenarios / 59 steps / 126 frames**, every briefing/objective/deadline/income/draw/packet equal; pristine C# repeat equal. Auxiliary **12 validations / 44 skirmish profiles / 3 research maps / 4 debug cases / 6 type draws** equal. |
| 3. Live-sourced run | done | 21:16:24 / 21:19:34 | **34 policy observations → 35 H52A steps → 3 H52B steps**, full C#/Rust traces equal; winner side 2 at simulation time 7; actual next-match receipt is match 2, civ seed `1573945525`. |
| 4. Negative controls | done | 21:16:28 / 21:19:49 | Both actual source mutants compiled in disposable crates and caught in `live-showcase-to-receipt`: epoch one tick late, step **9**, `deadline` **7 → 7.5**; deadline ignores pause, step **15**, `now` **4 → 504**. |
| 5. C# goldens | done | 20:28:28 / 20:29:16 | Each class **3× alone**, with artwork and the shared lock: `P745BFinaleTests` **9/9**, `TestUnlockGrantLiveTests` **2/2**, `TestHarnessEconomyGrantLiveTests` **3/3**, P928 Live goldens **2/2**; **zero failures/skips** in all 12 invocations. |
| 6. Ledger/glossary | done | 20:56:13 / 21:21:29 | Classifier: `rows=1`, final 33-file worktree snapshot. **5 appended rows**, commit `PENDING`, owner field 7 `RS-H58` including audit row; all **569 ledger rows have 11 fields**, LF. Parity: **23 implemented test-only rows**, validated; glossary **1800 links OK**. |

## Delivered policy and boundaries

The new module ports C# policy: P473/P509/P655 grants; P703/P727 plan views,
loop flag, research/income pacing and conflict order; P745B finale authorization,
epoch retirement and last-base snapshots; P930 cap/strict timeout precedence;
P953 research-map reserves; P378/P379/P387/P388/P402 debug settings/topology,
boot countdown and spawn mix; SP-6/P789/P799/P837/P1116 skirmish presets; local
pause and LAN-end. Each rule is classified with C#/native citations in
`docs/parity/rs-h58-showcase.csv`.

These are **C#-port policies**. Native underlying parameters/rules remain
`Igc/igc.h:1162,1185,1246-1249,1526-1528`,
`FedSrv/fsmission.cpp:1992-2004,2294-2326,2339-2504,2514-2552` and
`Igc/asteroidigc.cpp:126-137,231-255`. H52A performs ranking/frozen GAME_OVER;
H52B performs actual successor selection/population/migration. Their code is
unchanged. Shared source edits are one `pub mod showcase;` line and owned
Cargo test/example blocks. No dependency, production C# seam, client edit,
foreign-lane edit or backend/main wiring was added.

The retained embedded C# host supplies the existing H16/H53 opaque Brotli codec.
Rust independently computes briefing content/completion order/loop/epoch and
packet order; the host encodes that Rust view. Compression is a shared boundary,
not an independent Rust compressor. Expected timeline packets never become
Rust inputs. Objective snapshots and all outgoing frames include exact bytes,
recipient order and CRC; policy draws are zero on both mission/server streams.
Map-type selection separately proves the six exact draws and resulting order.

Income observations tick a separate production `Mission.Update` world through
its existing `StrategyPayday` hook, using public synthetic station data and no
treasure regeneration. Live composition injects research completion and side
score facts, retains every policy observation including pause, then runs the
existing match/rotation drivers. It does not simulate flight/combat, the research
commander, bots or sockets. Debug boot state/deadline is re-asserted against real
C# Boot and the existing H52 countdown. Long authored side names are covered by
a byte-equal C# scenario; reusable summary/frame buffers are sized at admission.

Allocation output, identical in all three isolated runs:

```
showcase allocation proof: 1000 active + 1000 paused ticks / 400000 changed notices + 1200 summary/result deliveries; allocations=0
```

## Verification

| Check | Actual result |
| --- | --- |
| Solution build | `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: **0 warnings / 0 errors** (`.scratch/rs-h58/solution.log`). |
| All tool projects | `tools/build-tools.sh`: **all 209 tool projects built**, zero warnings/errors; `NuGetAudit=false` supplied as an MSBuild environment property (`build-tools.log`, 21:05:01–21:13:15). |
| Rust formatting/Clippy | `cargo fmt --check` and workspace/all-targets locked Clippy with `-D warnings`: **passed** (`fmt.log`, `clippy.log`). `TMPDIR=/tmp` for every Rust gate. |
| Rust workspace, three runs | **601 passed / 0 failed / 2 existing ignored per run**, all locked: 21:15:36–21:18:19, 21:18:19–21:20:56, 21:20:56–21:23:52 (`workspace-1.log` through `workspace-3.log`; `final-rust-receipt.json`). |
| Cargo deny | **Unavailable**: `cargo deny --version` reports no such command (`deny-version.log`). |
| New oracle write → strict | **Passed**, including live and both compiled controls. Strict began with no fresh scratch directory, using only `tools/rs-showcase-oracle/goldens/` as its baseline. **19 owned source hashes match; no shared file pins.** These public-location artifacts remain uncommitted per the lane instruction. |
| Existing match oracle | **Passed** with `--live`: 82 scripted cases / 181 steps / 2637 rows; live 2 cases / 1203 steps / 14456 rows; raw bytes equal and manifest clean (`regression-match.log`). |
| Existing rotation oracle | **Passed**: 7 scripts / 39 rows / 196 rotation-plane packets; both source controls caught (`regression-rotation.log`). |
| Existing loss oracle | **Passed**: smoke 1 / scripted 15 / live 1214 steps; raw traces and owned hashes match (`regression-loss.log`). |
| Existing economy oracle | **Not passed: shared-file pin only.** Smoke 4 / scripted 34 / live 2406 steps all C# == Rust; terminal assertion `owned source/input/golden manifest drift` (`regression-economy.log`). |
| Existing production oracle | **Not passed: shared-file pin only.** Scripted 43 / live 2406 steps all C# == Rust; same terminal manifest assertion (`regression-production.log`). |
| Documentation/hygiene | Glossary/parity checks, Python CSV validation, `git diff --check` and working-tree hygiene scan passed. Public evidence approximately **70 KB**, under 2 MiB; no media, secrets, personal emails, absolute home paths or private IPs. `publish-guard`: **no new commits**. |

The economy and production manifests both pin the shared `src/rules.rs` file.
Each pin matches the base exactly; adding the required showcase declaration is
the **only** mismatched source hash. All behavioral goldens still match. The
brief forbids editing those oracle directories and forbids new shared-file pins,
so neither their checker nor manifest was changed. No stale C# pin was found.
The overall verification gate therefore remains **not done** despite passing
behavioral comparisons; merge review must resolve those two legacy shared pins.

Logs/clock receipts are under `.scratch/rs-h58/`; the fresh strict receipt is
`.scratch/rs-h58-fresh/last-check.json`. No full transcript or private artwork is
included in public evidence. The two existing ignored Rust doctests are unchanged.
