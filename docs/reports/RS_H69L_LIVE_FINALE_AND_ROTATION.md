# RS-H69L — Live finale and rotation

Live kill, flag and artifact victories now publish frozen results, install one complete successor and permit one update check. Codex lane; changes remain in the working tree, with no commits or pushes. Base: `4ba7446a Merge RS-H69K: claimed games on the ordinary path and two-minute ordinary smoke` (`git log --oneline -1 base/rs-h69l`). Started 2026-12-13T03:11:32Z; finished 2026-12-13T05:40:17Z (UTC, `date`).

## Brief items

| Item | Status | Evidence |
| --- | --- | --- |
| 1 Live simulation finale | done | 2026-12-13T03:11:32Z / 2026-12-13T05:39:02Z (`date`): `PROCESS_LIVE_FINALE_PASS scenarios=6 snapshots=407 rotations=10 controls=4`; kills, flags, artifacts and opposite-side simultaneous secures match production C# tick by tick. |
| 2 Successor rejoin | done | 2026-12-13T03:11:32Z / 2026-12-13T05:39:02Z (`date`): `PROCESS_LIVE_FINALE_NETWORK_PASS TCP+WS+ADU2 live combat -> GAME_OVER -> complete retained successor joins; one H67 check`; final-source strict reference check. |
| R1 One peer record across rotations | done | 2026-12-13T03:11:32Z / 2026-12-13T05:39:02Z (`date`): 5 × 80 production-C# snapshots match across two rotations; accounts and directory/player counts retained; disconnect leaves zero peers. |
| R2 Successor seed and lives | done | 2026-12-13T03:11:32Z / 2026-12-13T04:04:24Z (`date`): `SUCCESSOR_PARAMETERS_PASS seed=249 lives=2 two rotations; consecutive server draws exact`; same lives in all C# snapshots. |
| R3 Ordered exactly-once commit | done | 2026-12-13T03:11:32Z / 2026-12-13T04:04:24Z (`date`): `MATCH_END_FAILURES_PASS prepare,publish,install,send,update; complete old/new world; no duplicate results/update`; focused fault test passes 3/3 alone. |
| R4 Countdown projection | done | 2026-12-13T03:11:32Z / 2026-12-13T05:39:02Z (`date`): seven C#/Rust snapshots match strict equality and a late tick, retaining the absolute f64 deadline after the configured f32 duration conversion. |
| L Ledger and glossary | done | 2026-12-13T03:43:40Z / 2026-12-13T04:53:51Z (`date`): glossary validates 1,994 paths; parity validates 11 rows; ledger validates 775 rows, 11 own `PENDING`/`RS-H69L` rows, 11 fields and LF; base bytes unchanged. Classifier audit: 49 paths outside watched set. |

## Wiring and scope

Native design: real H41/H43/H51 callbacks supply H52 kills/flags/artifacts; pilot-specific secure text and score credit follow `FedSrv/FedSrv.CPP:11872-11881,13111-13158` and `Server.Combat.cs:1718-1749,3123-3170`. Callback facts freeze the first winning event's counters and scores rather than collapsing the tick's final state.

Era constraints / C# port policy: frozen H60 publication, rebuilt successors, retained authenticated connections and asynchronous H67 replace native group flush/reset and the standalone updater (`FedSrv/fsmission.cpp:3427-3454,3490-3527`; `AutoUpdate/AutoUpdate.cpp:325-356`; `Server.Lobby.cs:582-618,713-800,1030-1234`; `Server.Update.cs:24-56`). Every fallible assembly/loadout/codec step is prepared before publication; failures are logged, latch Over and never replay results. Injected post-install failure leaves a complete successor, held Over.

Bug fixes: replace one peer record instead of appending, drop parked seats before synchronization, retain account and seeded server RNG/lives, preserve a same-tick eject cookie, and project the f32-configured start duration's absolute f64 target (`Server.cs:1282`; `Server.ReconnectGrace.cs:400-416`; `Server.Lifecycle.cs:78,1644-1648`; `Server.Lobby.cs:2110-2135,2237-2241,5633-5640`). H58 admits completed migrated joins before the later same-tick objective pass (`Server.Broadcast.cs:211`).

Only fixed map/civ/home policy is qualified here. Existing optional ordinary goal, research/preset finale, varying-config rotation and broader AI gates remain unchanged; no full-server certification is claimed. No C# production seam, dependency, deployment or client-code change.

R1 adds only `ResumeSession::migrate_seat` to the expressly permitted fixed-owner file, without changing an existing body or splitting documentation. Searches found no source-hash pin for it; the resume oracle uses dynamic source mutants, and its existing goldens must stay byte-identical. No fixed-owner repin is required.

## Verification

`cargo test --workspace --locked --no-fail-fast`, with `TMPDIR=/tmp`:

| Run (UTC, 2026-12-13) | Passed | Failed | Ignored |
| --- | ---: | ---: | ---: |
| 04:04:24–04:07:36 | 917 | 0 | 2 |
| 04:07:36–04:10:21 | 917 | 0 | 2 |
| 04:10:21–04:12:58 | 917 | 0 | 2 |

All eight new fixture/focused cases passed 3× alone (24 runs, 04:04:14–04:04:24Z). `cargo fmt --all --check` and both default/all-features `cargo clippy --workspace --all-targets --locked -- -D warnings` passed (04:12:58–04:13:18Z). `cargo deny --locked check` was unavailable (`no such command: deny`); dependencies and Cargo files are unchanged.

`dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: **0 warnings, 0 errors**. `tools/build-tools.sh`: **all 220 tool projects built**; final owned process-probe rebuild also has 0 warnings/errors. Writable temporary NuGet caches were used.

All **14** requested legacy steps passed (03:49:19–04:25:36Z): clients check/smoke; admin check/live; join write/strict/live; events check/live; resume strict with both controls; directory check/live; metrics and config checks. Clients smoke reports its inherited WS/UDP harness-listener gaps while passing six consumer checks; the process proofs exercise real TCP/WS/ADU2. Existing join, resume and process golden directories have no tracked diff. No fixed-owner repins.

Full process oracle **write and strict passed**, including all existing controls and both new finale proofs. Write window: 2026-12-13T03:49:45Z / 2026-12-13T04:53:11Z; strict: 2026-12-13T04:53:23Z / 2026-12-13T05:39:02Z. Strict recreated the new observation folders after they were moved aside, and checked the 501-file owned-source manifest. References are repository files, left uncommitted as required by this lane; no scratch-only golden is required. Receipts include `PROCESS_ORACLE_PASS`, `PROCESS_LIVE_FINALE_PASS scenarios=6 snapshots=407 rotations=10 controls=4` and `PROCESS_LIVE_FINALE_NETWORK_PASS`.

Fast: **17,769 cases, 17,758 passed, four assertion failures, seven not executed, 1,073.2 s**, no timing offenders. Failures are the already-ledgered P1091 Classic/Modern software-GL signatures, P1042 zero-allocation assertion (2008 B), and miner-capacity receipt flake. P1042 and miner-capacity each passed **3/3** alone in fresh hosts (04:21:00–04:21:16Z). **Fast remains red**; recurrence is appended to `docs/TEST_FLAKES.md`. No client assertion, threshold or golden changed.

Compact run windows, counts, receipts and reference hashes: [verification.json](RS_H69L_assets/verification.json). Raw logs remain in ignored `.scratch/rs-h69l/evidence/` and `.scratch/rs-h69l/fast-results/`. New public files are below 2 MB; the added-content privacy scan and `git diff --check` pass. The core is an authored deterministic synthetic fixture; no new media. Every brief item is done; the material verification limits are the recorded Fast failures and unavailable optional `cargo deny`.
