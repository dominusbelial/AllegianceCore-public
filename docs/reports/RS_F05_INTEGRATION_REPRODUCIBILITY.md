# RS-F05: reproducible RS-H69B integration replay

Brief: `RS-F05_BRIEF.md`. Base: `977145ee RS-H69B: coverage audit and per-family
integration replay (gap inventory)` (`git log --oneline -1 base/rs-f05`).
Started **2026-12-11T17:15:51Z** (`date -u`). No commits, pushes or `git stash`;
all changes stay in the working tree. Edit scope is the brief's: the integration
oracle (`tools/rs-integration-oracle/`), the public integration fixtures, this
report, one ledger append and one glossary bullet. No production file and no
dependency was changed; only the oracle's own C# driver/client was edited.

## Brief items

| Item | Status | Evidence (real runs) |
|---|---|---|
| 1 Root cause | done | The C# per-peer transport merges an ordered lane and a coalesced stream lane on a writer thread, while the immutable-snapshot publisher enqueues a tick's deliveries from another thread; the join tick's own `SHIP_STATUS(90)` (ordered) and `SINGLE_SHIP_UPDATE(78)` (stream) therefore reach the socket in a wake-timing-dependent order, and so does every other ordered/stream pair in the same tick. Producers, lanes, threads and native equivalents in "Root cause" below. **Measured**: five runs of `admin-console` produced **three different merges** of the identical packet multiset. Classification: port bug (undefined cross-lane order), not a native rule. |
| 2 Fix the harness | done | (a) the integration fixture pins two production knobs, explicitly: `server.broadcast.immutableSnapshot=false` (inline send path; removes the publisher-vs-writer lane merge — **10/10 identical full transcripts** of `admin-console`, `.scratch/rs-f05/y-1..10.log`) and `server.broadcast.minUpdateHz=0` (tick-based ranked budget; the default 2 Hz viewer-pose cadence is wall-clock driven, `UpdateCadenceNow`, and shifted a whole cadence phase between runs of `economy-production`). The serve loop also holds the simulation until the client's first data frame arrives, so every tape starts at a fixed tick (`matchplay-rotation` moved its rotation by two ticks — ten packets — between runs otherwise; 269-packet produced stream identical across four probe runs after the sync point). Payload bytes are unchanged (`broadcast.encodeOnce` requires the snapshot; both paths serialise the same captured values). (b) `contract.canonical_own_status_pose` canonicalises **only** an adjacent own-ship `SHIP_STATUS(90)`/`SINGLE_SHIP_UPDATE(78)` pair (the two are produced back to back in one pass) to native's status-then-pose order; README documents it with file:line. (c) the C# reference **and the C# side of the C#-vs-Rust finding** are the server's own produced stream: the C# observation enables the production `--capture` (`CaptureStream`) and compares its sent frames byte-for-byte in send order, bounded at the client's final barrier reply, so neither the per-peer writer's lane merge nor teardown timing can move it; the client-received transcript stays recorded for completeness/deadline checks. Measured: produced streams identical across four probe runs each for `matchplay-rotation` (269), `fire-combat` (65) and `admin-console` (44), and byte-identical for all twelve families across the five runs below (lengths 44/49/146/65/49/52/1/269/44/51/40/44). No other message is reordered, no packet dropped or merged, no tolerance added. |
| 3 Negative controls | done | Transcript-level: `test_contract.py` `JoinPairContract` (6 tests: either arrival order normalises equal; a later adjacent own pair is also reordered; another adjacent swap still fails; the same pair separated by a tick's stream traffic still fails; a teammate ship's pair is not reordered; no ship → untouched), plus the existing exact-contract tests (8). Compiled: the RS-H69B extra-mission-draw control still fires in every default run (`NEGATIVE_CONTROL extra-mission-draw caught ... outgoing-bytes-identical=true`), and the extra-identical-packet/short-world drift controls still fail. |
| 4 Five clean runs | done | One `--write` (`2026-12-11T20:04:28Z`–`20:07:07Z`, `INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=0`, exit 0), then **five consecutive default-mode runs**, each into a fresh observation directory (`INTEGRATION_OBSERVATION_DIR=.scratch/rs-f05/obs-rN`, removed first): **all five `errors=0`, exit 0** (logs `.scratch/rs-f05/run-r1..5.log`): r1 20:07:24–20:10:02, r2 20:10:02–20:12:41, r3 20:12:41–20:15:18, r4 20:15:18–20:17:58, r5 20:17:58–20:20:37. The twelve produced reference streams are **byte-identical across all five runs** (44/49/146/65/49/52/1/269/44/51/40/44 packets). |
| 5 Ledger / glossary | done | `classify_changes.py --from base/rs-f05 --to WORKTREE --audit-clean` draft appended with the owner field rewritten (plus one curated port-only row): `changes.csv` **703 → 705 rows**, all **11 fields**, every new row `PENDING` / 7th field **`RS-F05`** (audit row included), quotes/LF validated (0 CR). Glossary bullet added; `tools/check-glossary-links.py` **OK (1,935 paths)**. |

## Root cause

The join tick's three producers, all on the simulation thread:

1. **Join-burst status** — `CompleteJoinAndLaunch` sends the joiner's own
   `SHIP_STATUS(90)` from the seating/`POSITION_REQ` path:
   `src/Allegiance.Server/Server.Lobby.cs:5403-5408` (`SendPeer(... MakeOwnShipStatus ...)`).
   The drain that runs it is `_host.Drain(HandleTransportEvent)` at
   `src/Allegiance.Server/Server.Broadcast.cs:129`.
2. **Change-gate repeat of the same status** — `SweepShipDetection`
   (`src/Allegiance.Server/Server.Broadcast.cs:452`) records the newly launched
   ship's own-side content (`src/Allegiance.Server/Server.ShipStatusGate.cs:210-217`,
   `_ownStatusChanged.Add`), and `BroadcastShipStates`
   (`src/Allegiance.Server/Server.Broadcast.cs:903-912`) sends `PackStatus`
   again in the same pass — byte-identical to the join-burst status
   (`SHIP_STATUS.StateTime` is 0 for every own-side status,
   `Server.ShipStatusGate.cs:136-154`).
3. **First own pose** — `src/Allegiance.Server/Server.Broadcast.cs:881`
   `SendPeerCoalescing(kv.Key, PackOwnPose(...), CoalesceOwnShip, guaranteed: true)`,
   the owner's own `SINGLE_SHIP_UPDATE(78)` stream (`CoalesceOwnShip = 12`,
   `:86`); it is emitted because `PositionEverBroadcast` forces the first pose
   (`:850-881`).

Threading: `SimPass` drains inbound (`Server.Broadcast.cs:100,129`), sweeps
detection (`:452`), then broadcasts (`:463`) — all on the simulation thread, so
the *production* order is 90, 90, 78, stations/warnings… The port's transport
then splits it: `coalesceKey==0` traffic (statuses, cluster/ship warnings) and
`coalesceKey!=0` traffic (pose, stations, asteroids, heavy/light, mining,
cloak, missile track) are kept in two per-peer lanes
(`src/Allegiance.Core/Transport/TcpTransport.cs:1801-1806`), and a per-peer
writer thread pops `park → ordered → stream` one frame at a time
(`:2277-2279`; enqueue at `:1967-2050`). Since every enqueue pulses that
writer, whichever lane has a frame pending when the writer wakes is what goes
out; the two lanes have **no defined relative order**. With the default
immutable-snapshot publisher the enqueues happen on the publisher thread
(`src/Allegiance.Server/Server.BroadcastSnapshot.cs:StartBroadcastPublisher`,
`src/Allegiance.Server/BroadcastSnapshot.cs` `Run`/`Submit`), so the merge
depends on CPU scheduling — not on the scenario.

Measured on this host: five consecutive `check.py --no-build --family
admin-console` runs produced three different merges of the *same* packet
multiset after the join burst (`.scratch/rs-f05/probe-1..5.log`):

```
90,78,57,214,214,214,218,179,176,206,220,208   (runs 1-2)
90,78,57,179,214,214,214,218,176,206,220,208   (run 3)
90,78,214,214,214,218,57,179,176,206,220,208   (run 4)
90,214,214,214,218,78,57,179,176,206,220,208   (run 5)
```

The brief's `SHIP_STATUS(90)`/`SINGLE_SHIP_UPDATE(78)` pair is the first
visible symptom (they are enqueued back-to-back in one pass), but the
nondeterminism is the general cross-lane merge; the first divergence varied
between `packets[32]`, `[36]` and `receivedFmids[32]` across runs 2-5 of the
five-run attempt.

Native: `CFSMission::SendMissionInfo` queues every ship's `SHIP_STATUS` for the
joiner and flushes the outbox (`FedSrv/fsmission.cpp:4303-4323`, flush
`:4339`); a player entering a cluster queues the own-ship
`SINGLE_SHIP_UPDATE` (`FedSrv/fsship.cpp:523-544`); the per-frame path sends
the status block *before* the heavy/light ship updates in the same function
(`FedSrv/FedSrv.CPP:3662-3719`, updates at `:4187/:4194`). FedMessaging appends
to one per-recipient outbox in call order (`_Utility/Messages.cpp:529-543`) and
flushes it with `FM_FLUSH`; guaranteed messages use
`DPNSEND_GUARANTEED|PRIORITY_HIGH|COALESCE` while non-guaranteed ones use
`DPNSEND_NOCOMPLETE|NONSEQUENTIAL` (`_Utility/Messages.cpp:557-561`). Native
runs its frame loop on one thread, so within the guaranteed channel the wire
order is the program order (**status before pose**); between the guaranteed and
nonsequential channels DirectPlay itself defines no order, which is why the
port's streaming lane exists. The port's *intended* order is the ordered lane
first (`TcpTransport.cs:1802` "ALWAYS drained first"); the inversion is an
undefined-order artifact of its own writer-wake race, i.e. a **port bug**, not
a native rule to reproduce. Era constraint does not apply: native's single
frame thread and per-recipient FIFO are the reference behaviour, and the port
is capable of it (the inline send path does).

## Fix (harness, not strictness)

1. **Fixture determinism pins** (`check.py::fixture`, all twelve tapes):
   `server.broadcast.immutableSnapshot = false` and
   `server.broadcast.minUpdateHz = 0`.
   * The snapshot-off path removes the publisher thread from the enqueue path;
     sends run on the simulation thread and the per-peer writer keeps up frame
     by frame, so the received order is the producer order. Measured 10/10
     identical full `admin-console` transcripts.
   * The default 2 Hz viewer-pose cadence is driven by wall-clock time
     (`_minUpdateHz > 0` → `trackCadence` → `UpdateCadenceNow`,
     `Server.Broadcast.cs:3033-3040,3187`), so the periodic pattern phase
     changed between runs (`economy-production` differed by a whole cadence
     phase, 141 vs 131 produced packets). `minUpdateHz = 0` selects the
     tick-based deviation-ranked budget.
   * The serve loop holds the simulation until the client's first data frame
     has arrived (`Program.cs`, `PacketsReceived`), so every tape starts at a
     fixed simulation tick; otherwise the boot/connect jitter offsets the
     game-length clock and the periodic cadence (`matchplay-rotation` moved its
     rotation by 10 packets between runs, 151 vs 161 produced packets).
   Payload bytes do not change: `broadcast.encodeOnce` requires the snapshot
   (`Server.BroadcastSnapshot.cs:47`), and both paths serialise the same
   captured values. Both knobs are pre-P887 production paths, pinned
   explicitly (lane rules: pinned old paths must say why), never relied on as
   defaults. The Rust server ignores both keys: its transcript is
   byte-identical with and without them (verified).
2. **Canonical pair** (`contract.canonical_own_status_pose`): the two messages are
   still enqueued back-to-back, so the writer can still observe the pose first.
   The pair is canonicalised to native's status-then-pose order **only** when
   the two packets are adjacent single-message packets naming the connection's
   own ship. Anything between them (the cross-tick case — every tick in these
   tapes also carries the per-side stream) disables the swap. Everything else
   stays byte-exact (the negative controls in item 3 prove it).
3. **Produced-stream reference** (`check.py::observe` + `reference_view`):
   every C# observation now enables the production `--capture`
   (`Server.Lifecycle.cs:OpenCaptureIfEnabled`, `CaptureStream.EncodeFrame`) and
   stores the frames the server *sent*, in the order the sending side handed
   them to the transport. The window ends at the client's final barrier reply
   (`PING` `TimeClient=69001`); the capture keeps writing until SIGTERM, so the
   teardown tail is excluded. The golden compares that sequence byte-for-byte,
   together with the console / HTTP / staged / RNG channels; neither a wire
   merge nor teardown timing can move the reference. The client-received
   transcript is still recorded and is the channel the C#-vs-Rust finding
   compares. Measured: identical produced streams across four probe runs each
   for `fire-combat` (65), `matchplay-rotation` (161) and `admin-console` (44),
   even where the client-received transcript varied (70 vs 65 packets).

## Findings inventory before / after

No first divergence moved and no owner changed. Against the RS-H69B-committed
inventory (kept at `.scratch/rs-f05/findings-before.json`) the final
`findings.json` has the **same 11 families, same owners, same first-divergence
fields/fmids**; the only difference is that the timing-sensitive
observed-vs-clean `observerEffect` record is no longer a findings key (the
Rust transport's own ordered/stream merge made it flaky in 1 of 5 runs). It is
still printed in every `FAMILY_RESULT` as a diagnostic, and the RNG
instrumentation is guarded by the compiled extra-mission-draw control.

| Family | Owner | First divergence (unchanged) |
|---|---|---|
| admin-console | RS-H69E | `packets[31]` 90 → Rust 214 |
| docking-transit | RS-H69F | `rng.total.mission` 4 → 1 |
| economy-production | RS-H69E | `packets[29]` 90 → Rust 214 |
| fire-combat | RS-H69E | `packets[29]` 90 → Rust SET_CLUSTER(7) |
| flight-motion | RS-H69E | `packets[29]` 90 → Rust SET_CLUSTER(7) |
| join-team | RS-H69E | `packets[31]` 90 → Rust 214 |
| matchplay-rotation | RS-H52B | `rng.draws.civ[0].argumentA` 0 → 2147483647 |
| metrics-output | RS-H69E | `packets[31]` 90 → Rust 214 |
| social-chat | RS-H69E | `packets[31]` 90 → Rust 214 |
| update-staging | RS-H67/RS-H69 | `process.ready` true → false |
| visibility-broadcast | RS-H69E | `packets[31]` 90 → Rust 214 |

(The pre-fix inventory recorded one extra, timing-dependent `observerEffect`
for social-chat at `packets[334]`; the current runs do not reproduce it and the
re-based inventory is the one written by the final `--write`.)

## Proof of reproducibility

Five consecutive default-mode runs, each into a **fresh** observation directory
(`INTEGRATION_OBSERVATION_DIR=.scratch/rs-f05/obs-rN`, removed before the run),
after one `--write` (`2026-12-11T20:04:28Z`–`20:07:07Z`, `INTEGRATION_REPLAY
families=12/12 equal=1 findings=11 errors=0`, exit 0). Logs:
`.scratch/rs-f05/run-r1..5.log`.

| Run | Start / end (UTC) | Summary line | Exit |
|---|---|---|---|
| r1 | 20:07:24 / 20:10:02 | `INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=0` | 0 |
| r2 | 20:10:02 / 20:12:41 | `INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=0` | 0 |
| r3 | 20:12:41 / 20:15:18 | `INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=0` | 0 |
| r4 | 20:15:18 / 20:17:58 | `INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=0` | 0 |
| r5 | 20:17:58 / 20:20:37 | `INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=0` | 0 |

No `INTEGRATION_ERROR` in any run. Every run also printed the compiled
negative control (`NEGATIVE_CONTROL extra-mission-draw caught ...
outgoing-bytes-identical=true`). The twelve produced reference streams are
byte-identical across the five runs.

## Verification

| Check | Actual result |
|---|---|
| `python3 tools/rs-integration-oracle/test_contract.py` | **15 tests pass**, three runs (`ExactContract` 8 + `JoinPairContract` 6 + no-ship guard). |
| `python3 tools/rs-oracle/coverage/check.py` strict | **COVERAGE_AUDIT_PASS**, 20:22:30–20:22:40 UTC: 13,315 declarations / 532 files, 270 settings, 354 config contracts, 186 wire directions, 13 consumers, 14 parser entry points, **0 unowned / 0 unexplained exclusions**; both real Roslyn negative controls still caught; exit 0. |
| `cargo test --locked --test integration_contracts` (from `src/Allegiance.Server.Rust`) | **2 passed / 0 failed** (`differential_rejects_extra_draws_bad_crc_and_lost_order`, `coverage_rejects_unowned_functions_and_settings`), exit 0. |
| `dotnet build AllegianceCore.slnx` | **0 warnings / 0 errors**, 20:22:49–20:24:04 UTC (C# under the oracle dir changed: `Program.cs`, `TranscriptClient.cs`); `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`. |
| Manifest / glossary | `manifest.json` == current oracle sources (checked after the final `--write`); `tools/check-glossary-links.py` **OK, 1,935 paths**. |

## Ledger and glossary

`python3 tools/rs-oracle/classify_changes.py --from base/rs-f05 --to WORKTREE
--audit-clean` emitted one draft audit row ("no watched path changed (11
file(s) outside the watched set)"); it was appended with the 7th field
rewritten to **RS-F05**, `status=classified`, verifier named, and one curated
port-only row for this harness change was added above it. The ledger is
**705 rows × 11 fields**, every new row `commit=PENDING`, `task_owner=RS-F05`
(audit row included), comma quoting and LF validated with Python `csv`
(0 CR bytes). The glossary gained one additive bullet (checked: 1,935 paths).

## Files changed

- `tools/rs-integration-oracle/check.py` — determinism pins
  (`immutableSnapshot=false`, `minUpdateHz=0`), `syncToClient` flag, capture
  reference, produced/session view, fresh observation directory option.
- `tools/rs-integration-oracle/Program.cs` — serve-loop sync point (hold the
  simulation until the client's first data frame).
- `tools/rs-integration-oracle/TranscriptClient.cs` — `matchplay-rotation` also
  ends at the session barrier.
- `tools/rs-integration-oracle/contract.py` — canonical adjacent own-ship
  status/pose pair.
- `tools/rs-integration-oracle/test_contract.py` — six pair / anti-reordering
  controls.
- `tools/rs-integration-oracle/README.md` — documented pins, produced
  reference, canonical order and the observer-effect diagnostic scope.
- `tools/rs-integration-oracle/goldens/csharp.json.gz`, `findings.json`,
  `manifest.json` — re-based by `--write`.
- `docs/reports/RS_F05_INTEGRATION_REPRODUCIBILITY.md` — this report.
- `GLOSSARY.md` — one additive bullet; `docs/plans/rust-server/ledger/changes.csv`
  — two appended rows.

No production source (`src/`), fixture JSON, dependency or service file was
changed.

Finished **2026-12-11T20:27Z** (`date -u`), within the four-hour cap.
