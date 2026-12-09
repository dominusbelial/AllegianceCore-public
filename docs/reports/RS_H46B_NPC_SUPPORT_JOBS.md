# RS-H46B — Rust server port: NPC support jobs (wingmen, carriers, resupply, repair, chatter)

Started **2026-12-08T22:59:35Z** (actual `date` reading, lane-mac lane); base `85ea8222`.
Report created first and kept current. Time cap 5 h. No commits, pushes or stash;
changes remain in the working tree.

Continuation session (2026-12-08 23:00 UTC →): item 1 was already done; items 2–7 and
the verification were carried out here. The differential **did** prove three item-1
divergences, fixed in the owned model files (cited per item below).

## Brief items

Times are actual `date -u` readings. An item without a run is `not done`.

| Item | Status | Start–end (UTC) and evidence |
| --- | --- | --- |
| 1. Support jobs (`sim/jobs_support*`) | done | 23:05–23:25 (prior session); this session's differential corrected `wingman.rs` (SetGoto mutual exclusion + CommandTarget setter sync on the chase/station legs), `carrier.rs` (P166 DefendTarget plan leg for both pilot classes, DronePlanChanged latch gates, forget-accepted on the defend write) and `repair.rs` (CommandTarget sync in `set_order`). **12 unit tests pass** in all three gate runs. |
| 2. Differential oracle | done | 23:15–01:04. `tools/rs-jobs-support-oracle/`: C# runner compiles the **pristine** Core+Server via ProjectReference and drives the production methods through public members/reflection (no instrumentation → the runner is its own pristine control); Rust runner replays the same tape through `sim::jobs_support`. 7 suites (wingman-attack, wingman-visibility, carrier, resupply, repair, chatter, classes) compare job state, targets, repair controls/state bits, P299 credit restored+total, chatter cues and the per-step draw count as raw bits; **zero draws asserted on every suite**. Strict run: `jobs-support oracle: all support-job events and raw bits equal; zero draws` (01:17, `--write` goldens + `--no-build` strict). Divergences it caught and fixed (item 1): chase/station legs must run the C# `SetGoto` mutual exclusion (Ship.cs:6311-6345) with the accepted memory restored, the `AttackTarget` setter's CommandTarget sync (Ship.cs:2340-2348), and the `GotoWaypoint`/`DefendTarget` setter DronePlanChanged gates (Ship.cs:2200-2212, 2373-2385). |
| 3. Live-sourced run | done | 01:10–01:18. `live-chain` suite: the RS-H36..H45 1,200-tick cadence from `tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json` (v1/combat.json lineage) — same dt stamps — extended with a combat wingman (periodic scan + priority interruption every 100 ticks), a carrier/lander pair (accepted-goto re-task at tick 600), a nanite repairer (plot every 10 ticks, doubled credit every 100) and a resupply wingman (station leg at tick 300, arrival at 320/330). 1,389 steps / 12,525 rows: **every job event, repair value (restored+total bits) and the draw count (0) equal per step**; chain ships ride as sector-1 context (their motion belongs to the H36..H45 oracles — stated reduction). Golden `live-chain.trace.gz`. |
| 4. Negative controls | done | 01:06–01:18. Compiled mutants (`mutants.py`, standalone crates against the real model): **skipped wingman visibility** (reacquire gate dropped) caught at tick 5, ship 900, field `attack`; **repair credit without the doubling rule** caught at tick 17, credit `total` (3e99999a expected vs 3e4ccccd actual). Both named by tick/ship/field in the strict `--negative-controls` run. |
| 5. Performance note | done | 01:20–01:28. `bench.py`, 200 support drones × 1,000 ticks, 5 paired samples (`.scratch/rs-h46b/performance.json`): **Rust ~16.1 ns/drone/tick, 0 allocation calls/bytes** in the bracketed measured loop (glibc LD_PRELOAD meter); **C# ~1,093 ns/drone/tick, ~76 KB/tick** GC-allocated. The C# arm drives the pristine methods through cached reflection (no compiled seam exists) — its figure includes that dispatch cost plus the production chat-string formatting; the Rust model returns Copy decisions with a static line template (zero steady-state allocation by construction). Report only; no production backend. |
| 6. C# goldens | done | 01:28–01:40, under `/tmp/allegiance-test-tiers.lock`, artwork at `/srv/corpus/Artwork`. `P928AllocationTests` (both Live cases): **Passed 2/2, Skipped 0 — 3× alone**. `ShipKinematicsGoldenTests`: **Passed 4/4 — 3× alone**. No C# seam added. |
| 7. Ledger and glossary | done | 01:40–01:50. Glossary bullet added (Rust server port section); `tools/check-glossary-links.py` OK (1,740 paths). `classify_changes.py --from 85ea8222 --to WORKTREE --audit-clean` run: **7 appended `changes.csv` rows** (1 audit + 6 content), all `commit=PENDING`, **owner field 7 `RS-H46B` on every row including the audit row**; Python `csv` validation: every row 11 fields. Parity: **15 LF-only rows** in `docs/parity/rs-h46b-support.csv` (native/C# citations per rule; test-only reachability — H56 dispatch not wired). |

## Verification

- `cargo fmt --check` clean (after `cargo fmt`); `cargo clippy --workspace --all-targets --locked -- -D warnings` clean; `cargo test --workspace --locked` **3× with `TMPDIR=/tmp`: all suites ok, 0 failed** (jobs_support 12/12 each run); `cargo deny --locked check`: **advisories ok, bans ok, licenses ok, sources ok**. `#![forbid(unsafe_code)]` kept (no unsafe added; the allocation meter is the read-only C shim compiled by `bench.py`).
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: **0 errors / 0 warnings**. `tools/build-tools.sh`: **all 199 tool projects built**.
- Existing-oracle gauntlet (`.scratch/rs-h46b/gauntlet.log`, 01:47–02:26 UTC):
  every check from the brief's list, run in order — **48 PASS, 1 FAIL**.
  identity/logon/join/team got one `--write` then strict, social got one
  `--write`; live.py run for directory/identity/logon/join/team/social/
  publisher/export; udp schedule variant included. The single failure
  (`rs-ws-oracle`, its mutant-crate build) is **pre-existing and environmental**:
  the crate pins `serde_core = "=1.0.229"` at base `85ea8222`, that version is
  yanked, and the mutant crate resolves fresh `--offline` with no lock, so
  cargo refuses it. Reproduced identically with the **base** Cargo.toml (exit
  101, same yanked-version error); my changes do not touch that path, and the
  ws oracle's own filtered build never reaches the differential. Not fixed:
  the fix would require editing the read-only ws oracle or the base pin.
- New oracle: `tools/rs-jobs-support-oracle/check.py --write` then strict (+`--negative-controls`) — clean; fixtures `tests/Allegiance.Server.Rust.Tests/fixtures/jobs-support/` (120 KB, manifest pins only owned files — no shared file pinned).

## Gauntlet summary

```
PASS igc 01:55:25      PASS igc-h24 01:58:08     PASS cvh 01:58:22
PASS bundles 01:58:41  PASS schema 01:58:42      PASS tcp 01:59:02
PASS ingress 01:59:30  PASS output 02:00:06      PASS udp 02:00:33
PASS udp-schedule 02:01:03                       FAIL ws 02:01:46 (pre-existing, see above)
PASS motion 02:02:21  PASS directory 02:02:57    PASS directory-live 02:03:18
PASS stage 02:03:38   PASS broadphase 02:03:52   PASS identity-write 02:06:24
PASS identity 02:08:51  PASS identity-live 02:09:05  PASS crypto 02:09:06
PASS logon-write 02:09:38  PASS logon 02:10:09   PASS logon-live 02:10:12
PASS narrowphase 02:10:29  PASS join-write 02:11:02  PASS join 02:11:29
PASS join-live 02:11:30  PASS contacts 02:11:50  PASS equipment 02:12:26
PASS team-write 02:13:02  PASS team 02:13:31     PASS team-live 02:13:32
PASS fire 02:14:23   PASS economy 02:15:11       PASS expendable 02:16:04
PASS treasure 02:16:50  PASS social-write 02:17:39  PASS social 02:18:09
PASS social-live 02:18:13  PASS dock 02:19:27    PASS visibility 02:21:47
PASS publisher 02:22:28  PASS publisher-live 02:22:33  PASS transit 02:23:49
PASS export 02:24:29  PASS export-live 02:24:35  PASS orders 02:25:23
PASS orders-live 02:25:25  PASS jobs-support 02:26:32 (--negative-controls)
GAUNTLET-DONE 02:26:32
```

(The run log itself is the authoritative record.)

## Out of scope (unchanged)

Mining, building and layers (RS-H46a), research/production decisions (RS-H49), loss
scoring (RS-H51), any C# behaviour change, extra test suites, 200v200/rig/VPS work, a
production server. No new dependency; the only shared-file edits are the one-line
`src/sim.rs` declaration and the owned `[[test]]`/`[[example]]` Cargo blocks.
