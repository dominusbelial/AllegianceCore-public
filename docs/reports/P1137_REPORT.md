# P1137 — Ripcord anchor parity (C# + Rust) and client waypoint-buoy ID collisions

- Repo: `AllegianceCore`; lane worktree on branch `hermes/p1137`.
- Base commit: **`0f1817975 rs-integration-oracle: re-pin observe.py after the anchor fix`** (`base/p1137`).
- Started: **2026-12-13 10:35 (-05)**. Finished: **2026-12-13 13:42 (-05)**.
- Native reference: `/srv/corpus/Allegiance/src` (read-only). Artwork: `/srv/corpus/Artwork`.
- No commits, no pushes, no `git stash`; everything is left in the working tree.

## Brief items

| Item | State | Evidence (actual runs) |
| --- | --- | --- |
| 1. Ripcord station tier = nearest, as native | done | `src/Allegiance.Server/Server.cs` tier 2 and `src/Allegiance.Server.Rust/src/sim/transit/ripcord.rs` station loop rewritten to FindTarget's `c_ttNearest` rule. Tests: `P1137RipcordAnchorTests` (`Station_tier_picks_nearest_by_ship_position_when_no_goal_exists`, `Station_tier_picks_nearest_to_the_goal_when_one_exists`), Rust `station_tier_picks_nearest_by_goal_and_by_ship_position`; oracle suites `station-nearest`, `station-nearest-goal`. |
| 2. Ripcord ship tier = lowest debt, as native | done | Same two files: tier 4 now walks the mission ship list and orders by ripcord debt with the goal-distance tie break. Tests: `Ship_tier_picks_lowest_ripcord_debt_before_mission_order`, `Ship_tier_breaks_equal_debt_by_goal_distance_then_mission_order`, `Ship_tier_uses_mission_ships_including_npcs_and_skips_the_source_ship`; Rust `ship_tier_picks_lowest_ripcord_debt_before_mission_order`, `ship_tier_breaks_equal_debt_by_goal_distance_then_mission_order`, `ship_tier_uses_mission_ships_including_npcs_and_skips_the_source_ship`; oracle suites `ship-debt`, `ship-debt-goal-tie`, `ship-npc-first`. |
| 3. Client waypoint-buoy collisions | done | `ClientWorld` keys received buoys by `(sender, id)`, own buoys own their id, sender-aware resolution across the autopilot/HUD paths, prune on order replacement and full clear on mission end. Tests: `P1137BuoyProvenanceTests` (3 cases). |
| 4. Goto-buoy IDs vs training fixed IDs | done | One mission buoy counter that skips reserved/registered ids (`Mission.Registry.cs`); training scripts declare their ids and the host claims them at mission Start. Tests: `P1137BuoyIdTests` (counter never returns a reserved/registered id across 9,000 allocations + the real goto path) and `P1137TrainingBuoyIdsTests` (Mission 4 → 700/701, Mission 2 → 950, Mission 8 → 8801/8802). |

## What changed

Server / Core:

- `src/Allegiance.Server/Server.cs` (`FindRipcordModel`): tier 2 returns the **nearest** friendly
  `c_sabmRipcord` station measured from the goal position when the ripper has a same-sector goal and
  from its own position otherwise; tier 4 picks the mission ship with the **lowest ripcord debt**
  (goal-distance tie break, then mission order) over the native candidate list instead of the first
  entry of `_peerShips`. Doc comment updated.
- `src/Allegiance.Server.Rust/src/sim/transit/ripcord.rs`: the same two rules, plus a `ripcord_debt`
  helper; the tier-4 candidate enumeration moved from `Transit::peers` to `World::ships` (live slots).
- `src/Allegiance.Core/Model/Mission.Registry.cs`: one mission buoy counter
  (`GenerateNewBuoyID`) that skips ids another buoy source already owns, `ReserveBuoyId` for fixed
  ids, and `AddBuoy` claiming its id. The in-use set is a fixed 4 KB bitmap so the waypoint path stays
  allocation-free (`P869b` zero-byte gate).

Client:

- `src/Allegiance.ClientCore/State/ClientWorld.Orders.cs`: `_senderBuoys` provenance table, per-id
  owner map, `RegisterCommandBuoy(buoy, sender)`, `TryCommandBuoy(sender, id)` /
  `TryCommandBuoy(command)`, `ReleaseCommandBuoy` pruning, `ClearCommandBuoys`, and a sender-aware
  `TryCommandTarget`. The accepted/current command mirrors keep a target's provenance.
- `src/Allegiance.ClientCore/State/ClientWorld.Callbacks.cs`: `ReceiveChat(ChatBuoy)` registers the
  buoy with `message.Cd.SidSender`.
- `src/Allegiance.ClientCore/State/ClientWorld.cs`: `QUEUED_COMMAND_UPDATE` carries its `SenderId`
  and releases a replaced order's buoy; the three mission-reset sites use `ClearCommandBuoys`.
- `src/Allegiance.ClientCore/State/ClientLiveState.cs`: `QueuedCommandState` gains
  `SenderId = -1`.
- `src/Allegiance.ClientCore.Game/Game1.FlightTargets.cs`: `AutopilotTarget` gains `Sender = -1`.
- `src/Allegiance.ClientCore.Game/Game1.ReceivedOrders.cs`: `CommandSelection` passes the accepted
  order's sender into the autopilot target.
- `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs`, `Game1.TargetCommit.cs`,
  `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs`: buoy position/sector/liveness resolve
  through `world.TryCommandBuoy(target.Sender, target.Id, …)`.
- `src/Allegiance.ClientCore/Training/TrainingMission.cs`, `Mission2/4/6/8/10.cs`,
  `src/Allegiance.ClientCore/Training/ITrainingSite.cs`,
  `src/Allegiance.ClientCore.Game/Training/ClientTrainingSite.cs`: training scripts declare their
  waypoint ids (`BuoyIds`) and the client site claims them in the embedded mission at Start.
- `tests/Allegiance.ClientCore.MonoGame.Tests/Hud12bSourceGuardTests.cs`: the source-guard literal now
  matches the new (sender-carrying) `CommandSelection` line.

Tests / fixtures added:

- `tests/Allegiance.Core.Tests/P1137RipcordAnchorTests.cs` (5 anchor cases + 1 buoy-counter case).
- `tests/Allegiance.ClientCore.Tests/P1137BuoyProvenanceTests.cs` (3 cases).
- `tests/Allegiance.ClientCore.Tests/P1137TrainingBuoyIdsTests.cs` (3 cases).
- `tests/Allegiance.Server.Rust.Tests/transit.rs`: 4 new tests.
- `tools/rs-transit-oracle/corpus.py`: 5 new suites (see below).
- `tests/Allegiance.Server.Rust.Tests/fixtures/transit/`: 10 new golden files; `manifest.json`
  refreshed by the oracle's own `--write`.
- `docs/plans/rust-server/ledger/changes.csv`: 2 PENDING rows (owner `P1137`).

## Native rules and citations

Ripcord anchor search (`CshipIGC::FindRipcordModel`, `Igc/shipIGC.cpp:3718-3973`):

1. **Station tier** — `FindTarget(this, positionGoal ? (c_ttFriendly|c_ttStation|c_ttNearest)
   : (c_ttFriendly|c_ttStation), NULL, pcluster, positionGoal, NULL, c_sabmRipcord)`
   (`Igc/shipIGC.cpp:3833-3838`). `FindTarget` adds `c_ttNearest` itself when the mask has neither
   `c_ttFront` nor `c_ttNearest` and a ship or position exists (`Igc/common.cpp:492-493`), measures
   the squared distance from `pposition` — the goal position when given, else the searching ship's own
   position (`Igc/common.cpp:534-541`, `585-588`), and replaces on `d < distance` only
   (`Igc/common.cpp:622-630`), so an exact tie keeps the first station in list order. Eligibility is
   the station's own `c_sabmRipcord` plus the friendly-side rule, and an **allied** station is eligible
   only when the mission allows allied rip (`Igc/common.cpp:294-320`).
2. **Ship tier candidate list** — `pairs` is filled from the mission ship list: every ship except
   `GetSourceShip()` (`Igc/shipIGC.h:1481-1484`: self, or a turret/passenger's parent), on the side
   (allied sides admitted only under `bAllowAlliedRip`), whose `GetRipcordCluster` is non-null
   (base-hull capability + a cluster, `Igc/igc.h:4915-4921`), and whose pair cluster is the searched
   sector (`Igc/shipIGC.cpp:3724-3770`, `3905`). NPC hulls are candidates.
3. **Ship tier choice** — lowest `GetRipcordDebt()`, tie-broken by squared distance to the goal when a
   goal exists (`Igc/shipIGC.cpp:3898-3930`); the debt counter is adjusted by `SetRipcordModel`, which
   adds the *ripper's* `RipcordCost` to a ship anchor and removes it when the anchor changes
   (`Igc/shipIGC.h:1836-1859`, cost from `Igc/shipIGC.cpp:1405,4670`).

Buoys:

4. One mission-wide buoy counter, `m_nextBuoyID(0)` / `GenerateNewBuoyID` (`Igc/missionigc.h:389`,
   `852-855`), used by the ship's own waypoint buoy and by the training scripts
   (`training/mission2.cpp:212`, `mission4.cpp:317,874`, `mission6.cpp:494-495`,
   `mission10.cpp:490-491`); a buoy created with an explicit id keeps it (`Igc/buoyigc.cpp:58`).
5. Local client waypoint buoys are mission objects created before their order
   (`training/mission4.cpp:333-337`); the cluster-goto buoy leaves `buoyID` unset so the mission
   allocates one (`WinTrek/sectormap.cpp:1553-1557`, `Igc/buoyigc.cpp:58`).

## Classification of the differences found

| Difference | Class | Decision |
| --- | --- | --- |
| Port station tier returned the first friendly station in sector order | **bug (port)** | fixed: nearest by goal, else by ship position (`Igc/common.cpp:492-493,534-541,622-630`) |
| Port ship tier returned the first entry of `_peerShips` | **bug (port)** | fixed: lowest debt, goal-distance tie break (`Igc/shipIGC.cpp:3898-3930`) |
| Port ship tier candidate set = connected players | **port-only concept native lacks** (`_peerShips`, `Transit::peers`) | fixed: mission ship list (`Igc/shipIGC.cpp:3724-3770`); NPC ripcord-target hulls are candidates again, and the live Rust server's tier no longer depends on a list nothing fills |
| Port dropped a turret/passenger's own parent exclusion | **bug (port)** | fixed: `GetSourceShip()` (`Igc/shipIGC.h:1481-1484`) |
| Port had no ripcord debt at all | **missing rule (port)** | fixed as a derived quantity (see below) |
| Native `m_ripcordDebt` keeps the *set-time* cost when a hull changes mid-ripcord, then subtracts the *new* cost on clear | **era constraint / native accounting slip** | the port derives the debt from the live rips (`Σ RipcordCost` of the ships anchored to the candidate), which is exact in every state reachable through `SetRipcordModel`; documented in both files |
| Native station tier additionally requires `pship->CanSee(station)` (`Igc/common.cpp:566`) | **era constraint (visibility model)** | unchanged: the port resolves own-side visibility through its scanner/side sweep, and re-opening the visibility seam here is out of this task (documented in the tier comment) |
| Port `FindRipcordModel` still omits the command-target **ship** tier (`Igc/shipIGC.cpp:3816-3831`) and the warp-adjacent-cluster expansion (`Igc/shipIGC.cpp:3936-3972`) | **pre-existing, documented scoping** | unchanged (the expansion would make `RIPCORD_DENIED` unreachable on `XXV_simple`) |
| Port client waypoint ids are per-client counters (30000 down) and the cluster buoy uses `BuoyId: 0`; native allocates every buoy from the mission counter | **port-only convention** | received buoys are now provenance-keyed so two clients' identical numbers keep both targets; the client cluster-goto placeholder id `0` is left as-is (the port has no client mission counter and the server relays buoys wire-only, so nothing registers it by id). Follow-up below. |
| Port training missions hardcode their waypoint ids (700+, 950+, 5001+, 8801+) while the goto counter starts at 0 | **latent bug (port)** | fixed by reservation, native's "one counter" guarantee restored (`Igc/missionigc.h:852-855`) |

## Item details

### 1 + 2 — C# and Rust, identical rules

- Station tier: `origin = goal ?? ship.Position`; strict `<` on squared distance over the sector's
  station list; same-side/allied-with-`bAllowAlliedRip` eligibility unchanged (verified: the native
  `FindTarget` default is `bAllies = 1` — `Igc/igc.h:4634-4643` — and the station exception at
  `Igc/common.cpp:301-320` admits an allied station only under `bAllowAlliedRip`, which is exactly the
  port's `Friendly()`).
- Ship tier: candidates from the mission ship list (C#: `Mission.GetShips()`; Rust: `World::ships`
  filtered to live slots), excluding self and the parent, same-sector, friendly, ripcord-target hull;
  pick = lowest debt, then smallest squared distance to the goal (exact float equality on the tie, as
  native), then first in mission order.
- Oracle agreement: the C# runner (`tools/rs-transit-oracle`, real `Server.HandleRipcordRequest`) and
  the Rust example produce byte-identical traces for the five new suites; the anchors observed in the
  written goldens are `station-nearest → station 101` (second in list order, nearest to the ship),
  `station-nearest-goal → station 100` (nearest to the goal), `ship-debt → ship 902` (901 carries ship
  903's cost), `ship-debt-goal-tie → ship 902` (goal-distance tie break), `ship-npc-first → ship 901`
  (NPC, first in mission order).

### 3 — client waypoint buoys

- Every client hands out provisional ids from its own counter (desktop `_positionBuoyId = 30000`,
  browser `_waypointId = 30000`, `StarmapClick.BuildClusterGotoBuoy(... BuoyId: 0)`); the wire carries
  the sender's provisional id unchanged, so the numeric id is not an identity. Native avoids this only
  because each side of the link has one mission counter.
- The port now stores every received buoy under `(sender, id)` and lets a received buoy claim the
  shared id table only while the id is free. Own/local registrations always own their id. Resolution
  takes the order's sender first, then only a shared entry owned by that sender (or by this client for
  its own orders).
- `QUEUED_COMMAND_UPDATE` carries `SenderId` into `QueuedCommandState`, so a teammate's order resolves
  to the buoy that came with it while the local player's own waypoint geometry survives; the accepted →
  current mirror keeps the provenance (native copies the accepted slot verbatim,
  `WinTrek/WinTrek.cpp:10408-10412`).
- Pruning: a replaced/consumed pending order drops its sender-qualified entry (and the shared entry if
  that sender owned it) unless a live slot still names it; mission reset clears both tables.

### 4 — goto-buoy ids vs training ids

- `Mission.GenerateNewBuoyID` is now a single counter that skips any id in use (registered buoy or
  reserved script id), and `ReserveBuoyId` steps the counter past a fixed id exactly as native's single
  counter would.
- A training mission collects the ids it declares while building its goal tree (`TrainingMission.BuoyIds`)
  and, at `TrainingMission.Start`, asks the site to claim them (`ITrainingSite.ReserveBuoyIds`, a default
  interface method so fakes are unaffected); `ClientTrainingSite` claims them in the embedded mission
  before any order can allocate a goto buoy.
- The fix does not change the ids training scripts use (700/950/5001/8801 as before); it makes them
  unallocatable by the goto path.

## Transit oracle: goldens refreshed with `--write`

Command: `python3 tools/rs-transit-oracle/check.py --write` (then a strict run, see verification).

New suites and the goldens they produced:

| Suite | New golden files | Why it exists |
| --- | --- | --- |
| `station-nearest` | `station-nearest.trace.gz`, `station-nearest.script.json.gz` | two friendly stations, far one first; station tier must pick the nearest to the **ship** |
| `station-nearest-goal` | `station-nearest-goal.trace.gz`, `station-nearest-goal.script.json.gz` | same stations with a goal model; the pick must be nearest to the **goal** |
| `ship-debt` | `ship-debt.trace.gz`, `ship-debt.script.json.gz` | ship 903 rips to 901 first, so 901 carries its cost and 900 must pick 902 (debt 0) |
| `ship-debt-goal-tie` | `ship-debt-goal-tie.trace.gz`, `ship-debt-goal-tie.script.json.gz` | equal debt; squared goal distance decides |
| `ship-npc-first` | `ship-npc-first.trace.gz`, `ship-npc-first.script.json.gz` | an NPC ripcord-target hull is a legal anchor (first in mission order) |

`tests/Allegiance.Server.Rust.Tests/fixtures/transit/manifest.json` was rewritten by the same `--write`
(new owned-source hashes and the five new goldens). **No pre-existing golden changed content**: the
`live` suite and all other traces kept their exact SHA-256 (verified with `git status`/`git diff`
after the run — only `manifest.json` is modified, the rest are new files).

## Oracle manifests that pin files changed here (not repinned)

- `tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner/manifest.json` pins
  `src/Allegiance.Core/Model/Mission.Registry.cs`, which item 4 changes. Its test
  `tick_owner.rs::oracle_manifest_binds_production_sources_synthetic_inputs_scripts_and_goldens` now
  fails on the source-hash bind only ("Sources hash drift") — functional cases still pass. **Not
  repinned**, per the brief; Claude repins at merge.
- `tools/rs-oracle/manifest/manifest.json` also lists `src/Allegiance.Core/Model/Mission.Registry.cs`
  (line 2407) — same follow-up.

## Merge note (Claude, 2026-12-13)

The Rust port was stopped while this task ran (Domingo, 2026-12-13: Rust code frozen). The merge keeps only the C#
changes: `src/Allegiance.Server.Rust/` (ripcord.rs), the Rust transit test, the transit-oracle corpus, goldens and
manifest, and the rust-server ledger rows were left out. Review fix: the three `ReleaseCommandBuoy` calls in
`ClientWorld.Orders.cs` (accepted clear, current replace, queued reject) ran while the slot still named the order, so
the prune never fired; they now release after the slot changes.

## Verification

All commands run in this worktree; `.NET` runs waited on `/tmp/allegiance-test-tiers.lock` (`flock`) and used
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`.

### Build gates

- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false …` → **Build succeeded, 0 Warning(s), 0 Error(s)**
  (final run 2026-12-13 13:35, after every source edit).
- `tools/build-tools.sh` → **`build-tools: all 220 tool projects built`**, exit 0 (log `.scratch/build-tools.log`).
- AOT publish (`dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release -r linux-x64
  --self-contained -p:PublishAot=true -o .scratch/aot-publish`) → **exit 0**, 0 warnings, **0 IL2026 / 0 IL3050**,
  native binary `.scratch/aot-publish/Allegiance.Server` (27 MB).

### Fast tier (one full run, final tree)

`tools/run-tests.sh --tier fast` (TMPDIR=/tmp) → `TestResults/tiers-20261213T171908.345076Z/summary.json`,
**696.0 s**, calibration factor 1.408 (Fast limit 14.08 s):

| Project | Tests | Outcome |
| --- | --- | --- |
| Allegiance.ClientCore.Browser.Tests | 69 | 69 passed |
| Allegiance.ClientCore.Game.Browser.Tests | 567 | 567 passed |
| Allegiance.Lobby.Tests | 332 | 332 passed |
| Allegiance.Update.Tests | 55 | 55 passed |
| Allegiance.ClientCore.MonoGame.Tests | 7,125 | 7,119 passed / **2 failed** (P1091 software-GL goldens) / 4 not executed |
| Allegiance.ClientCore.Tests | 2,667 | 2,667 passed |
| Allegiance.Core.Tests | 6,966 | 6,963 passed / 3 not executed |
| **Total** | **17,781** | **17,772 passed, 2 failed, 7 not executed** |

The two failures are the ledgered host characterisation, not this change:
`P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920 default, Classic + Modern)
produce this host's software-GL goldens `C100F69A43C7A4E8…` / `1093B39B5B9BA161…` instead of the checked-in
`DEAF3D5912741439…` / `28FB84F3BD41A188…` — the exact signature recorded in `docs/TEST_FLAKES.md` (rows for
P1091/P1096/P1098/P1099) and repeated 3/3 on isolated runs by earlier tasks. Per-project logs:
`TestResults/tiers-20261213T171908.345076Z/fast/*.log`.

Two test expectations had to move with the change (they assert the port's exact old shape, not the native rule):
`tests/Allegiance.ClientCore.MonoGame.Tests/Hud12bSourceGuardTests.cs` pins the `CommandSelection` source line
(now `…, UseDefault: false, Sender: c.SenderId)`), and the `P1130CommandsTests.Accept_reject_clear_and_composing_gate…`
case compares the accepted and current command records — the current-target mirror now keeps the accepted order's
sender (`ClientWorld.Apply(OrderChange)`), so the two slots are equal again. Both are 21/21 ×3 below.

An earlier fast sweep on the same tree (before those two fixes) also produced
`MissileTrackWarningLiveTests.Warning_routes_by_the_source_ship_for_pilot_and_gunner(gunner: False)` (25.8 s,
ledgered load flake — it passed in the final sweep) and
`LivePositionRequestTests.Empty_side_request_auto_accepts` (ledgered early-receipt flake; passed in the final
sweep), plus the two P1091 rows.

### Each new / changed test 3× alone

| Test set | Runs | Result |
| --- | --- | --- |
| `P1137RipcordAnchorTests` (5) | 3 | 5/5, 5/5, 5/5 |
| `P1137BuoyIdTests` (1) | 3 | 1/1, 1/1, 1/1 |
| `P1137BuoyProvenanceTests` (3) | 3 | 3/3, 3/3, 3/3 |
| `P1137TrainingBuoyIdsTests` (3) | 3 | 3/3, 3/3, 3/3 |
| `P1130CommandsTests` + `Hud12bSourceGuardTests` (21, expectations moved with the change) | 3 | 21/21 ×3 |
| `P869bReviewTests` (5, zero-allocation gate over the new goto path) | 3 | 5/5 ×3, plus 12/12 repeated combined runs at normal load (see the load note below) |
| Rust `transit` (17) | 3 | 17 passed ×3 |
| Rust `tick_owner` (8) | 3 | 7 passed / 1 failed ×3 — the pinned-source drift described above |

Load note for `P869b`: before the fix the zero-byte gate failed **deterministically** with 21,712 bytes
(the first version of the reservation kept a `HashSet<short>`, which grows). With the fixed 4 KB bitmap it is 0
in every isolated run; during a period of very high host load (AOT publish + `build-tools.sh` + the fast tier
running concurrently, load average ~14) three runs of a combined filter measured stray 3,576 / 7,768 bytes, and
12/12 repeats afterwards at normal load were 0. Recorded as a load-sensitive observation, not a code path.

### P928 Live goldens 3×

`--filter "FullyQualifiedName~P928"` (Core.Tests): **10/10 passed 3× in a row** (7 s, 8 s, 8 s).

### Showcase never-parks 5×

`P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds`:
run 1 (inside the full class) **failed** on the ledgered arrival-count family (Local ran the whole 480 s window),
runs 2–5 alone **passed** (3 m 57 s, 4 m 14 s, 4 m 29 s, 3 m 33 s) — 4 passes / 1 failure, matching the base
rate for the longstanding P700/P924 arrival-count family (`docs/TEST_FLAKES.md`, P822/P817 history); no park
assertion (`Parked >5s`) fired in any run, and `idleWithTarget` stayed 0.

### Rust

From `src/Allegiance.Server.Rust` with `CARGO_HOME=<worktree>/.scratch/cargo-home`, `TMPDIR=/tmp`:

- `cargo fmt --all --check` → clean.
- `cargo clippy --workspace --all-targets --locked -- -D warnings` → clean (`Finished dev profile`).
- `cargo test --workspace --locked --no-fail-fast` → **959 passed, 1 failed, 2 ignored (doc-tests)**. The single
  failure is `tick_owner::oracle_manifest_binds_production_sources_synthetic_inputs_scripts_and_goldens`
  ("Sources hash drift" on `src/Allegiance.Core/Model/Mission.Registry.cs`), deterministic 3/3 — the pinned
  manifest the brief says **not** to repin.

### Transit oracle

- `python3 tools/rs-transit-oracle/check.py --write` → every suite equal (C# instrumented == C# pristine ==
  Rust); 43 suites including the 5 new ones; goldens + `manifest.json` refreshed.
- Strict: `python3 tools/rs-transit-oracle/check.py --negative-controls` → **exit 0**,
  `transit oracle: all ordered events and raw bits equal; pristine Core control equal`, and both compiled
  mutants caught (`skipped-reentry-guard`, `swapped-exit-placement-draw-order`). Log `.scratch/transit-strict.log`.

### Hygiene

Public-repo hygiene: no `/home/...` paths, secrets or private IPs in the diff (`git diff | grep` clean); LF only in
`docs/plans/rust-server/ledger/changes.csv` (`grep -c $'\r'` = 0, 11 fields per row).

## Follow-ups (not done here, by design)

- `docs/parity/rs-h44-transit.csv` row "Command probe station player-probe then peer-ship tiers" still
  says the port "enumerates registered peers"; it should read "nearest station / lowest-debt mission
  ship". Out of the brief's edit list — flagging for Claude.
- Repin the two oracle manifests that bind `Mission.Registry.cs` at merge (above).
- The client cluster-goto buoy keeps the placeholder id `0` (`StarmapClick.cs:85`); a client-local
  allocator (or a server-issued id) would remove the last per-id ambiguity, but it needs a wire or
  mission-counter decision and touches the pinned `StarmapClickGotoTests` expectation.
