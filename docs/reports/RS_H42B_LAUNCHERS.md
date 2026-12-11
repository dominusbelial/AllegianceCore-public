# RS-H42B launchers, missiles, probes and chaff

Base: `base/rs-h42b` = `e58fda11 ledger: commit SHA for RS-H69F`
(`git log --oneline -1 base/rs-h42b`). Started **2026-12-10T22:02:47Z**;
finished **2026-12-11T00:00:48Z**, within the five-hour deadline **2026-12-11T03:02:47Z**.
Times were read from the clock using `date -u` (UTC). Earlier report text is retained.
Codex lane: changes remain in the working tree; no commits, pushes, staging or stash.
All five implementation items are delivered; the separate Fast gate remains **RED** below.

## Brief items

Assessment, implementation and verification overlap; every window starts at brief assessment.
Logs below are relative to `.scratch/rs-h42b/` (ignored).

| Item | Status | Start / end (UTC) | Actual run evidence |
|---|---|---|---|
| 1 Sim launchers | done | 2026-12-10T22:02:47Z / 2026-12-10T23:21:00Z | `focused-final-{1,2,3}.log`: 33/33 each; production-C# snapshots cover capacity, mounting/load boundaries, manual reload, automatic same-type preference/alternative swap, depletion and dispenser debounce. |
| 2 Missiles | done | 2026-12-10T22:02:47Z / 2026-12-11T00:00:09Z | `process-strict-final.log`: lock/fire/refusal, early client dud, inherited velocity, guidance, expiry/chain blasts, impact, capture and direct/blast kill-source labels match C#; fire, refusal, capture-armor and blast-label compiled controls caught. |
| 3 Probes and chaff | done | 2026-12-10T22:02:47Z / 2026-12-11T00:00:09Z | Same strict run: sight/static contacts, armed rounds, moving/displaced deployment, CVH emission, spoof/growth/expiry and wire reuse; ordinary and paired delayed warp-bomb contacts compare; sight and decoy controls caught. |
| 4 Live composition | done | 2026-12-10T22:02:47Z / 2026-12-11T00:00:09Z | Full `--write` then strict PASS: 32 launcher scenarios / 2,362 snapshots / six compiled controls, plus all 67 prior live scenarios / 6,321 snapshots / 24 controls; native ship phases compared. TCP+WS real flight runs 130 s per backend. |
| 5 Ledger and glossary | done | 2026-12-10T22:02:47Z / 2026-12-11T00:00:48Z | `classifier.log`, `ledger.log`, `parity.log`, `glossary.log`, `hygiene.log`: classifier audit, eight additive 11-field PENDING/RS-H42B rows, 16 LF parity rows, 1,891 glossary paths, hygiene PASS. |

## Delivered behavior and boundaries

`sim/launcher.rs` supplies resolved missile/mine/probe/chaff equipment, readiness clocks,
capacity, fixed-size cargo selection/transfer and empty-edge reload/drop. Existing H42
bodies own lock math, guidance, impacts, probe weapons and chaff. Live composition calls
these owners at `dispensers`, `missileLock` and `missileFire`, maintaining model/contact
order, sight, shared IDs and canonical ships. Historical probe rounds first update on the
next captured model pass. Secondary blasts use FIFO order and one frozen capped recipient
batch; only actual H41 damaged callbacks notify. Same-chunk post-capture damage uses the
new owner's armor pool immediately. Missile blasts retain missile source kind even when
gun and missile type IDs overlap.

Native/C# authority and differences are classified per rule in
`docs/parity/rs-h42b-launchers.csv`. Wiring cites `Ship.cs:9764-9781`,
`Ship.Equipment.cs:84-204`, `Server.Lifecycle.cs:980`,
`Server.ShipCommands.cs:817-839`, `Sector.cs:1083-1092,2330-2377,4073-4199,4575-4691`.
The direct/blast source labels are C# telemetry (`HitSource.cs:6-14`,
`Sector.cs:2472-2474,4165`), not a claimed native packet field.
All 16 new parity rows remain **test-only**, earning no production coverage credit.

The only fixed-owner exception is additive read-only `SideVisibility.has_state`:
`EquipmentTarget.cs:81-89` calls `SideVisibilityState.cs:183` to distinguish hidden state
from an uninitialized side requiring a sweep. This reuses the exact predicate without
another visibility cache or a split doc comment. That shared file is not manifest-pinned.
No dependency, production C# seam or client change was added.

Ordinary Games, H56 launcher packet dispatch, full periodic output, host station
victory/scoring and match activation remain the other sessions' gated work. This completes
the brief's live simulation gap; it does not certify the whole server. Public inputs and
references are left in the working tree for review, under the oracle and fixtures.

## Verification and remaining gate failures

- `rust-final-times.log`: final focused tests **33 passed ×3**; workspace **842 passed /
  0 failed / 2 ignored ×3**, across 116 binaries, with `TMPDIR=/tmp` and `--locked`
  (2026-12-10T23:20:57Z–23:30:47Z). `fmt-final.log` and `clippy-final.log` are clean;
  Clippy uses `--workspace --all-targets --locked -- -D warnings`. `cargo deny` is
  unavailable (`no such command: deny`, `deny-final.log`); dependencies/lockfile unchanged.
- `solution.log`: solution build **0 warnings / 0 errors**. `build-tools.log`: all **217**
  projects built. `probe-final-build.log`: final owned C# probe build **0 warnings / 0 errors**.
  These use `-p:NuGetAudit=false` / `NuGetAudit=false` and writable `/tmp` NuGet caches.
- `process-write-final.log`, `process-strict-final.log`: both **PASS**. Besides the new
  32/2,362/six controls: 67/6,321/24 earlier live controls, 16 session scenarios / 1,080
  snapshots / 17 controls, three process controls, three transports plus mixed services,
  ten briefings, two provisioning cases, three research consumers, and TCP+WS 130 s flight per backend.
  `fresh-strict.log` records removal of prior scratch proof outputs before strict mode;
  references and manifests are public files, never scratch-only expected state.
- Sixteen pre-existing session references omitted the already-published `sideFlags` on
  this base. They were regenerated through production C# only. The audit proves **only
  sideFlags were added**, with every other value unchanged (`baseline-session-goldens.log`,
  `session-reference-refresh.log`, `session-golden-refresh-audit.log`). No fixed-owner or
  stale C# source pin was refreshed. The old session blast mutant anchor was adjusted to
  the new typed source so its original compiled control remains effective.
- Required legacy sweep: **all 14 steps PASS** (`legacy-final-summary.txt`): clients check/smoke; admin check/live; join write/strict/live;
  events check/live; resume check; directory check/live; metrics check; config check.
  Actual .NET executions took the shared tier lease; oracle scripts were never flocked.
- ONE `tools/run-tests.sh --tier fast` run is **RED** (`fast.log`,
  `fast-results/summary.json`): 17,262 passed / three failed / seven not executed among
  17,272 observed; **477 missing** after the ClientCore testhost aborted. Failures match
  already-ledgered `docs/TEST_FLAKES.md` families: P1091 Classic/Modern 1920/default software-GL
  hashes; idle wingman travelled 32.290 m; and `not connected` at `TcpTransport.Send` →
  `ConnectionSession.SendPing` → `KeepAliveLoop`. Civ3 P1000 took 24.598 s against the
  calibrated 17.508 s limit. Wingman isolation passed **3×** (`wingman-{1,2,3}.log`);
  the renderer, keepalive crash, missing coverage and timing gate remain unresolved.
  No renderer golden, client implementation or quarantine was changed to hide these.
- Final glossary/parity/ledger checks and `git diff --check` pass. All eight own ledger rows,
  including classifier audit, have `PENDING`, owner `RS-H42B`, 11 CSV fields and LF endings;
  prior ledger/glossary/report text is preserved. The manifest pins 231 owned relative
  files and no shared file. Hygiene scans changed files and decompressed goldens for secrets, personal emails,
  home paths and private IPs; total public changed evidence remains below **2 MB**.

No brief implementation item remains. Merge review must retain the explicit Fast/deny
limitations and the ordinary-game/output reachability boundaries above.
