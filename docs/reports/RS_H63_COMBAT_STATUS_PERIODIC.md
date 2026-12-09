# RS-H63 combat, status and periodic output

Base `7e9df05e`; Codex lane. Started **2026-12-09T21:44:49Z** (`date -u`).
Finished **2026-12-09T23:03:47Z** (within the 5 h cap). UTC intervals include implementation, runs and acceptance; endpoints
are recorded clock reads. No commits, pushes or stash.

## Brief items

| Item | Status | Start / end UTC (2026-12-09) | Actual run evidence |
| --- | --- | --- | --- |
| 1. Combat/status/periodic output | done | 21:44:49 / 22:57:30 | `events.rs` + `events/`; **18 behavior tests ×3**, **1 allocation test ×3** on final sources, including H60/H62 staging. `.scratch/rs-h63/close-gates.log`. |
| 2. Scripted differential | done | 21:58:09 / 22:57:30 | Final write → strict: **121 tapes / 17,005 rows**, production C# == Rust == persistent golden. `.scratch/rs-h63/events-receipt-strict.log`. |
| 3. Two-side real session | done | 22:27:11 / 22:59:21 | Final `live.py`: **34 frames**, **17 per peer**, byte-equal; all **4 actual flight/fire inputs** audited. `.scratch/rs-h63/events-live-final.log`. |
| 4. Negative controls | done | 22:24:56 / 22:57:30 | Both final compiled controls caught: tick 1 / peer 2 / byte 18 and tick 10 / peer 1 / byte 0. `.scratch/rs-h63/events-receipt-strict.log`. |
| 5. Release performance/allocation | done | 22:27:19 / 22:59:42 | **12 Release measurements**, direct production delegates/prebuilt inputs; medians below; Rust **0 allocations** in all tested modes. `.scratch/rs-h63/events-bench-final.log`. |
| 6. C# goldens 3× alone | done | 21:54:01 / 22:04:14 | **24 processes / 243 tests passed**, no skips; both P928 Live cases with artwork. `.scratch/rs-h63/csharp-gate.log`. |
| 7. Ledger/glossary/parity | done | 22:19:50 / 23:03:47 | Classifier audit + 5 rows; **6 `RS-H63` / `PENDING` rows**; **575 rows ×11 fields**, quoted commas/LF; **15 parity rows**; **1,807 glossary links OK**; hygiene clean. |

## Implementation and scope

The new `broadcast::events` owner provides synchronous fire/status callbacks and
H60 offers, without changing fixed owners or production C#. P992 source
identity/status/pose dependencies precede effects; P993 culling precedes hydration;
P994 compact tags and legacy shots preserve expression widths, CRCs, lifecycle
flushes and record-aligned splitting. A sorted generation-identity lookup and
one effect encode per fan-out avoid repeated scans/encoding. Projectile owner
mission/sector survives launcher transit, preventing effects in another sector.

P1094 collision audiences revalidate current seats and preserve party/group
order. Missile launch, known-object tracking, destruction clear/notice/explosion,
owner lock/mining/cloak/track feedback, station/rock/probe cadences and sector/ship
warnings use the production audiences and stream keys. Already captured
pre-departure batches retain FIFO; new effects exclude departed peers. Hidden
live source fields/fire never hydrate an unseen recipient; H61's explicit hidden
status transition and previously known independent missiles retain C# behavior.

`ShipStates` handles own/mate/NPC status, Detected, loadout identity and graph
refreshes, including the legacy cross-side path that H61's fixed API leaves
inactive. `PoseStage` calls H62 through a recycled H60 sink without a transport,
then interleaves detached own/mate packets and publishes ranked packets after
statics, retaining H62's publication category. H61 performs station discovery
through the callback; H58 performs objectives. No accessor to a fixed owner was
needed. The native schedule snapshots mission **instances**, seals the pre-update
snapshot, then captures combat. Combat uses the old C# tick; the suffix uses the
incremented tick (`Server.Broadcast.cs:259-261`).

Native origins: `FedSrv/FedSrv.CPP:4237-4254`, `FedSrv/fsship.cpp:237-334,817-915`,
`Igc/weaponIGC.cpp:142-348`, `Igc/projectileIGC.cpp:193,220-226` and
`WinTrek/trekigc.cpp:5025-5071`. Thin-client relays/feedback, P992/P993/P994,
P1094, P991/HUD-17 pooling and refresh policies are explicitly classified as
**C# port designs** in `docs/parity/rs-h63-events.csv`.

No dependency, service, server env var, main/backend wiring, client edit, C# seam,
foreign-lane change or existing oracle edit was added. Only owned targets and the
single module declaration were appended to shared Rust files.

## Differential and message accounting

The C# driver invokes unchanged production handlers and the real publisher;
no copied C# selection/encoding algorithm supplies expected output. All inputs
are synthetic. Comparison includes ordered frame boundaries, raw hex, key and
guarantee for each recipient at every step. The 96-case schedule matrix composes
H61/H62/H63 across native pre/post order, all three initial stages, native/legacy
poses, status gate, pooled/legacy encoding and serial/parallel C# builds. Other
tapes cover all compact tags, culling, cloak seen/lost, missile lock/track/hit,
miner filling, static changes, objective changes, 2/4 sides, live seat changes,
mid-tick departure, launcher transit and consumed-rock retirement.

| ID | Rust producer/owner | Compared case |
| --- | --- | --- |
| 6 | `Events::stations` → H61 identity callback | `objects-miner-objective-four-sides`; `station-consumed-rock-retirement` |
| 12 | `Events::shot` legacy | `fire-*-batch0-*`; `launcher-sector-retirement-0` |
| 20 | `Events::send` lifecycle boundary | `fire-*`; all boundary IDs also unit-tested |
| 26 | emission/`ShipStates` identity; H61 station callback | `all-gunfire-tags`; `schedule-*`; object tapes |
| 57 | `Events::stations` | object tapes |
| 70 | `Events::fire_missile` | `missile-lock-track-hit-*` |
| 78 | emission pose; H62 via `PoseStage` | `fire-*`; `schedule-*`; TCP |
| 83 | `Events::destroy_missile` | `missile-lock-track-hit-*` |
| 86 | `Events::stations` → H61 stale-rock retirement | `station-consumed-rock-retirement` |
| 90 | emission/`ShipStates`; H61 gated cross-side | `fire-*`; `schedule-*` |
| 92 | `Events::probes` | `objects-miner-objective-four-sides` |
| 175 | H62 via `PoseStage::ranked` | `schedule-*` |
| 176 | H62 via `PoseStage::ranked` | `schedule-*` |
| 179 | `Events::asteroids` | `objects-miner-objective-four-sides` |
| 200 | `ShipStates::project` graph refresh | `schedule-*` at initial/200-tick deadlines |
| 204 | `Events::locks` | `missile-lock-track-hit-*` |
| 205 | `Events::missiles` and destruction clear | `missile-lock-track-hit-*` |
| 206 | `Events::mining` | object tape; every periodic case; TCP |
| 207 | `Events::destroy_missile` explosion | `missile-lock-track-hit-*` |
| 208 | `Events::track` | missile tapes; parent-carrier unit case; TCP |
| 213 | `Events::hit` legacy | `fire-*-batch0-*`; static debris and transit cases |
| 214 | `Events::threats` | collision/object/schedule tapes |
| 216 | `Events::collision` | `collision-seat-change-departure` |
| 217 | `Events::victim_damage` | `missile-lock-track-hit-*` |
| 218 | `Events::warnings` | periodic/schedule tapes; TCP |
| 220 | `Events::cloak` | cloak tapes; carrier unit case; TCP |
| 221 | `Events::shot/hit` compact batches | `all-gunfire-tags`; `fire-*-batch1-*`; TCP |
| 995 | schedule hook → H58 `Objectives::advance` | `objects-miner-objective-four-sides` |

Lifecycle IDs 7/37/38/95/124/125/126/105/20/77/166/183/61 are recognized by the
mixed-packet boundary walker; H43/H51/H52/H53/H54/H56 retain their payload rules.
They pass through `Events::send`. Retired extensions 209/210/212/219 have no
producer, matching the explicit removals in `Server.Broadcast.cs:537-570`.

Goldens/manifests reside under `tools/rs-events-oracle/` (deterministic gzip,
about 170 KB total traces), never only in `.scratch`. The explicit no-commit
instruction takes precedence over wording requiring a commit during this lane:
these are persistent, check-in-ready working-tree files. Strict mode recomputes
both arms and reads only those golden files. No shared file is manifest-pinned.

Compiled controls, actual output:

```
culled-shot-still-sent: tick 1, recipient 2, bytes[18] fmid=26
post-combat-mining-pre-combat: tick 10, recipient 1, bytes[0] fmid=26
```

The first control leaks hydration before the forbidden shot; the second moves
owner mining into the real pre-combat schedule. Both compile in disposable
crates. The TCP run uses the existing `join_serve` feed after two opposite-side
clients join and each sends two real SHIP_UPDATE messages with AllWeapons set.
Received messages match the independent C# script. This is a projection/transport
proof; production simulation wiring remains H69.

## Performance and allocation

| Sides / recipients | Mode | C# µs/tick | Rust µs/tick | C# B/tick | Rust allocations |
| --- | --- | ---: | ---: | ---: | ---: |
| 2 | legacy | 88.0 | 52.8 | 84,698.8 | 0 |
| 2 | batch | 80.4 | 40.1 | 14,657.8 | 0 |
| 4 | legacy | 130.9 | 92.7 | 100,698.8 | 0 |
| 4 | batch | 115.1 | 73.4 | 14,737.8 | 0 |

Final Release medians (22:59:21–22:59:42 UTC). Both arms prebuild 200 projectile/shot inputs;
C# caches direct delegates to production methods. JSON parsing, reflection
lookup and simulation construction are outside the timed window. One recipient
per side; begin → 200 fan-outs → complete/flush; 100 warm-up ticks and 1,000
measured ticks, three repetitions per mode. The script clock is held constant to isolate cached-source
fire fan-out; this is a report-only microbenchmark, not a whole-server result.
The advancing-clock allocation windows also exercise source-pose refreshes.

The standalone counting allocator proves **0 steady-state allocations**, including
H60 publication, for 2/4 sides × batch on/off × culling on/off. A second window
covers H62 staging and H63 status/legacy cross-side composition with 200 moving
ships, changing Detected bits and native/legacy poses × status gate on/off.
Allocator sensitivity is checked before measurement. Production retains
`#![forbid(unsafe_code)]`; only the separate test allocator uses unsafe forwarding.

## Verification

- `TMPDIR=/tmp cargo test --workspace --locked`: final-library runs **6/7/8
  all exit 0**, **102 result blocks / 620 passed / 0 failed** each (2 pre-existing
  ignored documentation examples), 22:42:20–22:51:48 UTC. Final focused targets
  pass **18/18 ×3** and **1/1 ×3** alone. `cargo fmt --check` and workspace
  all-target Clippy with `--locked -- -D warnings` exit 0; the final oracle edit
  also passed both. Rust/Cargo **1.95.0**, linux x86_64, LLVM **22.1.2**, portable
  `fxsr/sse/sse2` target. `cargo deny --locked check` is unavailable:
  `error: no such command: deny`.
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: **0 warnings, 0 errors**
  twice; final run `.scratch/rs-h63/dotnet-build-final.log` (32.21 s).
- `tools/build-tools.sh`: **all 210 tool projects built**, exit 0; final
  oracle Debug/Release builds also have 0 warnings/errors. Earlier attempts
  exposed sandbox-only NuGet writes outside allowed roots. The final sweep uses
  a temporary `DOTNET` wrapper adding `-p:NuGetAudit=false` to every build and
  `NUGET_PACKAGES=/tmp/rs-h63-nuget-packages`; cached versions are read through
  links, missing packages restore under `/tmp`. No repository setting changed.
- Required existing oracles: publisher/check + live, export/check + live,
  pose/check + live, fire/check and loss/check: **8/8 exit 0**,
  22:16:26–22:18:50 UTC; `.scratch/rs-h63/old-oracles.log`. No pin refreshed.
- C# classes, each 3× alone under `/tmp/allegiance-test-tiers.lock`, with artwork:
  P992GunfireTraffic **8**, P993FireAudienceCull **21**, P993FlagOffWirePin **2**,
  P994GunfireBatch **38**, P994GunfireBatchLive **7**, P1094CollisionRoster **2**,
  Hud17PooledStatus **1**, P928Allocation **2** per run; all **243 passed**.
  No `check.py` was wrapped in flock. No C# seam was added, so its extra class/Fast
  gate does not apply; extra suites outside the brief were not run.
- Ledger: 6 additive rows, including classifier audit, all `PENDING` / `RS-H63`;
  Python CSV validates every row has 11 fields, comma quoting and LF endings.
  Parity: **15 implemented test-only rows validated**; no production credit
  claimed. Glossary: **1,807 links OK**. Final classifier: one audit row for
  **271 changed files outside the frozen watched set**, assigned to `RS-H63`.
  No secrets, personal emails, absolute home paths, private IPs, private game
  data or new media in public artifacts; owned files/shared additions and all
  121 synthetic traces scanned. `git diff --check` passes. Evidence summary
  `.scratch/rs-h63/receipt-evidence.txt` plus persistent traces is under 2 MB.
