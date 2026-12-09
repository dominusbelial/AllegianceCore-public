# RS-H56 — Flight commands and receipts

Started 2026-12-09T04:02:16Z; verification completed 2026-12-09T05:30:35Z (1 h 28 m 19 s).
Codex lane; no commits or pushes. Base `c5842e9e`.

## Brief items

| Item | Status | Start (UTC) | End (UTC) | Evidence |
| --- | --- | --- | --- | --- |
| 1 — Flight dispatch | done | 2026-12-09T04:02:16Z | 2026-12-09T04:55:50Z | Shared owners called from `session/flight*`; four new tests passed 3× alone. |
| 2 — Differential and inbound branch coverage | done | 2026-12-09T04:02:16Z | 2026-12-09T05:28:44Z | All 25 Release suites match unchanged Server/Core; final write→strict golden and owned-source manifest checks exit 0. Branch table below. |
| 3 — Live-sourced 1,200 ticks | done | 2026-12-09T04:02:16Z | 2026-12-09T05:28:44Z | 90,147 rows and 63 packets match; combat pilot's quantized poses feed subsequent combat steps; exact draws every tick. |
| 4 — Negative controls | done | 2026-12-09T05:28:11Z | 2026-12-09T05:28:26Z | Both compiled mutants caught at the expected field; tick/ship table below. |
| 5 — Performance and allocations | done | 2026-12-09T05:00:02Z | 2026-12-09T05:04:43Z | Five paired Release runs; Rust median 186.65 ns/command vs C# 656.19; zero warmed Rust allocations and active-meter control. |
| 6 — C# goldens | done | 2026-12-09T04:05:40Z | 2026-12-09T04:06:07Z | P928AllocationTests (both Live cases) 3×; ShipKinematicsGoldenTests 3×; every invocation exit 0. |
| 7 — Ledger and glossary | done | 2026-12-09T05:00:17Z | 2026-12-09T05:30:35Z | Classifier audit + eight rows: PENDING / RS-H56; all 517 ledger rows parse as 11 fields. Glossary links and 26 LF parity rows validate. |

## Implementation and proof

`session/flight.rs` owns connection identity and receipts; its submodules dispatch through existing
H35 motion, H40 equipment, H42 fire, H43 dock, H44 transit, H45 orders, H46 jobs and H47 treasure
owners. Required synchronous `Site` hooks expose owner effects and static world facts. No backend
is enabled. H62 can consume a turret relay once; the SET_CLUSTER owner calls
`authorized_reposition` to rebase travel credit without reopening the monotonic replay window.
Native rules and deliberate C# policy differences are individually recorded in
[`rs-h56-flight.csv`](../parity/rs-h56-flight.csv); all rows have test-only reachability.

The only shared-module accessor is `SocialSession::charge_flight_relay`, forwarding to the existing
private `charge(peer, true)` without changing that algorithm. It is necessary for wing assignments
to spend the same H55 debt as chat; a flight-local bucket would violate C# P1022. All other shared
interfaces are unchanged. Cargo adds only this lane's example and integration-test targets; no new
dependency, production C# seam, service or operator setting.

The C# driver calls the actual datagram dispatcher, using observation-only scratch Server sources
and pristine production Core. A second unchanged Server/Core arm checks that observations do not
alter packets, state or draws. Pilot branch receipts are explicit; other commands compare their
ordered packets, owner/trap events, state and orders. Generated client echoes are first recorded by
C#, frozen as literal input bytes, replayed by C# and then consumed by Rust. The live run executes
the inherited H36–H46 combat/economy chain with isolated flight/ripcord actors and the shared RNG.
The live run also feeds the original combat pilot's accepted quantized pose into every next
combat step; expected state is never fed to the Rust arm. Ten plain golden/SHA pairs also run
without .NET. The final live trace SHA-256 is
`0abd5de4de6756bb4408ee4279f49de8c8983ab1eb6c4cc7755366948995604e`.

## Negative controls

Both scratch mutants are compiled, executed against frozen independent C# goldens and required
to diverge first in the named field. Shared production modules are untouched.

| Mutant | First divergence | Expected | Actual |
| --- | --- | --- | --- |
| Remove pilot timing gate | Tick 6, ship 900, receipt `outcome` | `out-of-date` | `accepted` |
| Undo H44 anchor debit at owned integration boundary | Tick 41, ship 914, `energy` | `42b40000` (90) | `42f00000` (120) |

## Inbound branches

Fixture names refer to `tools/rs-flight-oracle/corpus.py`. Every command uses existing wire codecs.

| Branch (wire ID) | Gate / observable behavior | Fixture |
| --- | --- | --- |
| SHIP_UPDATE (24), legacy zero-time | Started/flying/non-child; packet-local legacy controls and native echo handshake | `legacy`, `scripted-echoes`, `authority` |
| SHIP_UPDATE (24), timed | Cookie, matching inner time, monotonic time, one pose/instant, inclusive ±1.5 s, legal position, velocity and travel budget | `poses`, `timing-boundaries`, `catch-up`, `travel-budget`, `training-origin` |
| SHIP_UPDATE correction | Orientation/catch-up ordering, exact reset + CRC, wrapping cookie, next good command | `poses`, `cookie-wrap`, `scripted-echoes`, `live-combat` |
| ACTIVE_TURRET_UPDATE (99) | Actual gunner, shared replay guard, strict ±1.5 s; caught-up live pose and original reported relay pose | `turrets` |
| INACTIVE_TURRET_UPDATE (100) | Actual gunner; clear weapon state and pending relay, retain last record | `turrets` |
| BOARD_SHIP (103) | Started/non-ghost, same-side parent; H43 board/eject or BOARD_NACK | `board-promote` |
| PROMOTE (190) | Started/non-ghost; own child mount only; H43 role swap and sector/side recipients | `board-promote` |
| VIEW_CLUSTER (104) | Docked target visibility/sector; NA clear; flying spectator-admin extension | `views` |
| RELOAD (129) | Pilot equipment gate; 1–5 entries, ordered partial effects, bad mount trap, canonical relay | `reloads`, `equipment-dispatch` |
| ORDER_CHANGE (93), player | Slot/target/sender authority; H45 queued replies including reject and join | `orders`, `queued-join` |
| ORDER_CHANGE (93), NPC | Same-side authorization; stay/launch/return/pickup; H46 build hand-off | `npc-orders` |
| SET_WINGID (106) | Self or leader teammate; negative short allowed, upper limit 10, commanded flag and shared chat budget | `wing-authority-budget` |
| RIPCORD_REQUEST (184) | H44 request/cancel, actual countdown and ship-anchor energy debit | `live-combat` |
| FIRE_MISSILE (70) | Authenticated ship; stage/flying/parent, equipment amount trap, H42 owner call | `equipment-dispatch`; positive authorized-owner integration test |
| FIRE_EXPENDABLE (82) | Stage/flying/parent, recognized equipment kind and amount; H42 owner call | `equipment-dispatch` |
| TREASURE_ACK (163) | Stage before offer consumption; subsequent refusal consumes offer; hull/mount/cargo/merge, -6 decline and H47 draws | `treasure-ack` |
| SUICIDE (80) | Started/flying; child-or-admin; owner death sequence | `suicide-gates` |
| REQ_PING_DATA (195) | Strictly >5 s debounce; mission roster or seatless full roster; exact reply bytes | `ping-roster` |
| BUY_LOADOUT (4) | Decode only → `route_to_rules_production` | `production-routes` |
| SWAP_PART (34) | Decode only → same routing point | `production-routes` |
| DROP_PART (33) | Decode only → same routing point | `production-routes` |
| Inbound SHIP_RESET (183) / unknown ID | TrapHack boot-kind diagnostic, C# log-and-ignore policy, eight events/1,000 ms | `malformed-reset`, `trap-budget` |
| Malformed body / missing ship | Decode refusal before authority; missing peer has no actor | `malformed-reset`, `authority` |

The existing H08 framing owner handles bad CRC; `Site::bad_packet` exposes its connection-close
action. Flight dispatch does not duplicate transport or reconnect policy. Paused dispatch returns
without mutation; scheduling/pause and reconnect integration remain their owning lanes.

## Verification

Release differential, compiled controls, benchmark and requested repository gates have run.
Compact actual receipts, hashes and per-command timestamps: [`proof.json`](RS_H56_assets/proof.json).
All targeted checks passed; the full Fast gate remains red as detailed below, and Cargo deny
is unavailable. Final strict oracle run: 05:28:26–05:28:44Z, exit 0.

| Gate | Actual output / UTC interval |
| --- | --- |
| `cargo fmt --check` | exit 0; 04:55:50–04:55:51 |
| Workspace Clippy, all targets, locked, `-D warnings` | exit 0; 04:55:51 |
| `cargo test --workspace --locked`, `TMPDIR=/tmp`, 3× | Each: 507 passed, 2 existing ignored, 0 failed, 91 target summaries; 04:55:51–04:58:28, 04:58:28–05:00:52, 05:00:52–05:03:14 |
| New `flight` integration target, 3× alone | Four passed each time; 04:55:48–04:55:50 |
| `cargo deny --locked check` availability | Not run: installed Cargo reports `no such command: deny` |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | exit 0, 0 warnings / 0 errors; 04:04:40–04:05:40 |
| `tools/build-tools.sh` with writable package cache | exit 0; all 201 projects built with 0 warnings / 0 errors; 05:15:21–05:26:53 |
| P928AllocationTests, 3× alone, artwork, both Live cases | Every run exit 0; 04:05:40–04:05:48, 04:05:48–04:05:56, 04:05:56–04:06:04 |
| ShipKinematicsGoldenTests, 3× alone | Every run exit 0; 04:06:04–04:06:05, 04:06:05–04:06:06, 04:06:06–04:06:07 |
| All 50 distinct existing oracle commands named in brief | Final exit 0 for each, including required write→strict and live commands; 04:17:51–04:54:20 |
| `tools/run-tests.sh --tier fast --no-build`, artwork | **FAIL**; 17,738 passed / 4 failed / 7 not executed; all 9 infrastructure checks passed; 05:03:32–05:15:21 (633.94 s tier execution) |
| Glossary / parity / ledger validation | Glossary: 1,752 paths; parity: 26 rows; ledger: 517 rows × 11 fields with nine new PENDING / RS-H56 rows; exit 0 |

The existing-oracle sweep initially compiled join while the new flight module was being edited;
join write, strict and live then all passed at 04:53:02–04:54:20. No C# source pin needed refreshing.
The H46A live checker rewrote its report asset; that generated side effect was restored, leaving
other lanes' files unchanged. New proof controls initially failed to compile because their scratch
wrapper omitted the existing visibility re-export; only the owned proof wrapper was corrected.

The first `tools/build-tools.sh` attempt (04:53:32–05:03:32) failed only restoring the shader
tool's missing package to a read-only NuGet cache. The successful rerun used a writable scratch
package cache and existing read-only fallback caches. .NET tests/checkers acquire the shared lock; oracle
`check.py` programs are never wrapped in a second lock. No training/window suite was run.

The fast tier reproduced four existing families in [`TEST_FLAKES.md`](../TEST_FLAKES.md):
P1091 1920/default Classic hash `C100F69A43C7A4E8` vs `DEAF3D5912741439`, Modern hash
`1093B39B5B9BA161` vs `28FB84F3BD41A188`; `NpcPilotTypeGateLiveTests.Non_miner_idle_npc_stands_by_despite_minable_asteroid`
travelled 368.643; and `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity`
expected one receipt, observed two. Five passing cases exceeded the unchanged 11.522 s limit:
P796 civ 35 (12.343 s), P814 gunner preference (17.066 s), SC2 Nanite support civ 25 (17.869 s),
P999 civ 5 (13.230 s), P750 showcase rocks (12.795 s). No new isolated-run evidence, cause,
renderer golden refresh or fix is claimed. This full gate remains red. These are unchanged C#
tests; the Rust backend is inactive.

Full local logs live under `.scratch/rs-h56/`; public fixtures and compact receipts total less than
1 MB, below the 2 MB cap, with only synthetic data. The content scan found zero secrets, personal emails,
absolute home paths or private IPs. The pre-existing internal brief is left untouched and excluded
from public evidence. No commits, pushes or stash operations.

## Performance (report only)

Five alternating fresh-process pairs, 200 ships × 1,000 timed commands after 100 warmup rounds,
prebuilt identical literal packets, Release on both arms, .NET tiered compilation disabled.
Every sample accepted all 200,000 commands and ended with the same accepted-state SHA-256
`feba554cd0c53312fc3704183df55778e825fb2ca46e9343b37926264eb45bd8`.

| Measurement | Rust | C# |
| --- | --- | --- |
| Median ns / inbound command | 186.65 | 656.19 |
| Observed range, ns / command | 184.94–193.76 | 653.51–661.36 |
| Allocated bytes / 200,000 commands | 0 | 126,424,000 |
| Warm Rust allocation calls | 0 | — |

Median cost ratio is 3.52×. The external glibc allocation meter caught its deliberate 4,096-byte
allocation (one call); measurement includes decoding, framing/CRC, authority and pose processing.
C# uses its current-thread allocation counter. Both include fixture clock advancement (C# reflection
once per 200 commands). This measures this accepted-pose workload on this host, not whole-server
capacity or a performance acceptance gate. Raw paired results: `.scratch/rs-h56/performance.json`.

## Follow-ups

Wire the single production routing point to RS-H49 when its public interface lands; buy/swap/drop rules are excluded by the brief.
H62/H69 bind the required owner hooks, H53 seat registration/retirement, authorized SET_CLUSTER
receipt rebasing and one-shot turret relay consumption when assembling the server.
