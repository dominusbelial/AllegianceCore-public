# RS-H56B — Production routing

Started 2026-12-09T08:38:58-05:00; report finalized 2026-12-09T09:26:24-05:00. Actual `date` clocks;
intervals include shared-lock waits. Base `5320fccb`; Codex lane. Report created
before implementation. No commits, pushes or stash; changes remain in the working tree.

## Brief items

| Item | Status | Start (-05) | End (-05) | Actual run evidence |
| --- | --- | --- | --- | --- |
| 1 — Routing | done | 2026-12-09 08:38:58 | 2026-12-09 09:22:13 | Authenticated H49 calls, C# gates/replies/audiences, H47 drop hook; final Release flight target **4 passed**, 3× alone. |
| 2 — Differential | done | 2026-12-09 08:41:09 | 2026-12-09 09:23:30 | Write → strict, **25 suites clean**; production fixture **93 commands / 116 steps / 3,131 rows / 180 packets**, exact C#/Rust/pristine equality. |
| 3 — Negative controls | done | 2026-12-09 08:52:45 | 2026-12-09 09:22:25 | All four compiled controls caught; new controls named below. |
| 4 — Ledger and glossary | done | 2026-12-09 08:52:45 | 2026-12-09 09:26:24 | Classifier `--from 5320fccb --to WORKTREE --audit-clean`; **5 PENDING / RS-H56B rows**, audit included; Python CSV: **546 rows × 11 fields**. Glossary **1,775 paths**; parity **32 test-only implemented rows**; validators exit 0. |
| Verification gate | not done | 2026-12-09 08:55:43 | 2026-12-09 09:26:24 | All requested runs completed; debug workspace gate fails at the unchanged H49 ACK assertion. |

## Result and proof

`session/flight/production.rs` calls public `buy_loadout`, `swap_part` and
`drop_part` with the authenticated ship. Buy retains C#’s pre-start availability,
unknown-hull no-ACK and refusal ACK behavior; swap/drop enforce started/flying/
side/parent gates, and swap spends H55’s existing relay budget. H49 owns pricing,
successors and inventory rules. Its exact framed bytes publish in order with
side/sector recipients; accepted inventory projects before synchronous sends.
Drop echoes before H47’s `DropAmount`/existing treasure hook; empty consumables
create no treasure. Native/C# provenance: `docs/parity/rs-h56-flight.csv`.

The Site hook keeps its arguments and changes its return from `()` to
`&mut Production`: the decode-only callback previously exposed neither the
existing owner nor its outcomes/replies. No H49 accessor or rule changes were
needed. The existing inventory hook preserves untouched H40 mount fractions and
loaded deadlines; the fixture checks their raw bits. Checked-in C# sources,
clients, other lanes’ modules/oracles, dependencies and service configuration
remain unchanged. Python preparation generates fixture-only C# plumbing in
ignored scratch; both C# arms use the actual dispatcher, with unchanged
Server/Core in the pristine arm. No production backend is enabled.

The successor case requests 600, receives 601 and refunds **930**. Money goes to
900/901/903 before ACK 900; swap/drop echoes reach sector peers 900/901/902,
including docked 901, excluding remote 903. Forged wire ship ID 901 still acts on
authenticated ship 900. Valid/refused buys, incompatible parts, funds, unknown
hulls, flying buys, swap exchange/move/no-op/same-mount echo, drop echo/no-op/bad
request, missing peer and the authority/budget boundaries are explicit cases.
The original **1,200-tick live chain** reruns unchanged; production inputs are
scripted. Final production trace SHA-256:
`9d60547c4dc01ccb03aa334317f5953a19a68a0769d55bd986a1c9268ff2968f`.

| New compiled control | First divergence | Expected → mutated |
| --- | --- | --- |
| Buy without docked gate | step **14**, ship **900**, `bytes` | refusal ACK → MONEY_CHANGE |
| Swap echo dropped | step **16**, ship **900**, `packet.bytes` | SWAP_PART echo → missing |

Warmed allocation proof, **1,000 requests each**: same-mount swaps **0 calls /
0 bytes**; direct H49 buys and routed buys both **3,000 calls / 316,000 bytes**.
The positive control records **1,000 calls / 4,096,000 bytes**. Routing adds no
allocation above the owner’s request work; cold setup is outside the interval.

## Verification

Compact actual clocks, commands, hashes and control receipts: [proof.json](RS_H56B_assets/proof.json).
Full local output: `.scratch/rs-h56b/`. Oracles take their own shared .NET lock;
no `check.py` is wrapped in `flock`.

| Check | Actual result / interval (-05) |
| --- | --- |
| `cargo fmt --check` | exit 0; 09:20:09–09:20:10 |
| Workspace Clippy, all targets, locked, warnings denied | exit 0; 09:15:28–09:15:34 |
| Final flight target, Release, 3× alone | **4 passed / 0 failed** each; 09:20:55–09:21:05, 09:22:13, 09:22:13 |
| `cargo test --workspace --locked --no-fail-fast`, `TMPDIR=/tmp`, 3× | **563 passed / 1 failed / 2 ignored** each, 95 summaries; 09:01:19–09:04:01, 09:06:23–09:09:01, 09:11:12–09:13:48 |
| Cargo deny | Attempted 09:00:09; unavailable: `no such command: deny`. |
| Flight `--write --negative-controls` then strict | exit 0 for both; 09:04:52–09:22:25 and 09:20:54–09:23:30 |
| Production strict `--negative-controls` | exit 0; 08:58:41–09:02:09; **2,400 live ticks**, both controls caught, owned hashes unchanged. |
| Treasure strict | exit 0; 08:58:42–09:02:19; **1,200 live ticks**, raw bytes/hashes equal. |
| Dock strict `--negative-controls --core PCore001.igc` | exit 0; 08:58:43–09:05:05; **153 private classes**, none missing; both controls caught. |
| Solution build, `NuGetAudit=false` | exit 0; 08:59:15–09:06:20; **0 warnings / 0 errors**. |
| `tools/build-tools.sh`, writable cache | exit 0; 08:59:16–09:18:31; **205 projects**, **0 warnings / 0 errors**. |
| Final allocation proof | exit 0; 09:20:09; owner baseline equal and meter control caught. |

**Unresolved debug gate:** `rules/production.rs:723` already contains
`debug_assert_eq!(n, M::FIXED_SIZE)` at the base SHA. It panics on a valid
variable-length buy ACK: **23 bytes vs its 9-byte header**. The debug isolated
flight target also reproduced it (**3 passed / 1 failed**, 08:56:38–08:56:51).
It is deterministic, not a flake. H49 and its strict source pin remain untouched
under the brief’s read-only restriction. The proposed one-line assertion fix
was requested but has not been authorized; that fix would also require an exact
H49 manifest source-hash refresh. Release proofs pass; the debug gate is **not
green** and verification is marked `not done`.

Worktree hygiene scan: **0 content hits / 0 new media** (internal brief excluded).
No extra test suites were run under the brief’s scope exclusion.
