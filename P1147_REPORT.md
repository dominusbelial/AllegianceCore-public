# P1147_REPORT.md — starmap cluster-goto buoy uses the client's buoy-id counter, not a hard-coded 0

- Started: 2026-12-15T14:20:00-05:00
- Base: `1edae3daf` "fix(parity): P1146 autopilot disengages on any throttle writer, not only a value change"
  (origin/master, Claude's tree)
- Lane: hermes, worktree `/home/domingo/wt-p1147`, branch `hermes/p1147`
- Scope: desktop client only (`Allegiance.ClientCore.Game`: `Rendering/StarmapClick.cs`,
  `Game1.Commanding.cs`, `Game1.StarmapClick.cs`, `Game1.Panes.cs`), tests, one parity row.
  Rust frozen and untouched; NO server, wire, sim or bot change (item 4 confirmed none is needed);
  no HUD change. I made no commit, push or `git stash`: the dispatcher recorded its own WIP commit
  on `hermes/p1147` (`a55754b4c`, "WIP p1147 (hermes lane, spark deepseek-v4.1-flash)"), and the
  final report/ledger edits below stay in the working tree for Claude's review.

## Brief items

| item | done / not done | actual run evidence |
|------|-----------------|---------------------|
| 1. Cluster-goto buoy id from the SAME per-client allocator as position orders (`_positionBuoyId`, skipping ids in `World.CommandBuoys`); `BuildClusterGotoBuoy` takes the id as a parameter (no hidden 0 default); update both desktop call sites; one helper, no second counter | **done** | `Rendering/StarmapClick.cs:101-107` — `BuildClusterGotoBuoy(short clusterId, short buoyId)`, mandatory parameter, `BuoyId: buoyId`. The ONE allocator is `Game1.Commanding.cs:365-385` `NextProvisionalBuoyId()` (skip ids in `World.CommandBuoys`, count down from `_positionBuoyId = 30000`, under `_session.Gate`); the position path (`Game1.Commanding.cs:411-413`) and BOTH starmap call sites now draw from it: `Game1.StarmapClick.cs:281` (composing → goto to the compose recipient, console.cpp:1753-1791) and `Game1.Panes.cs:1265` (`IssueStarmapGoto`, own ship). No second counter exists: `_positionBuoyId` is still the only field (grep `_positionBuoyId` → 1 declaration + the helper). |
| 2. Check whether the position path's `RegisterCommandBuoy(buoy)` before send should also apply to the cluster-goto path; do it if the sender's own accepted/queued order can reference the buoy; cite the native line either way | **done — NOT added, with cites** | The sender's own accepted/queued order CANNOT reference the cluster-goto buoy in the port, so no local registration was added (rationale + native cites in "Findings → Item 2" below; the reasoning is also recorded inline at the `IssueStarmapGoto` call site, `Game1.Panes.cs:1244-1264`). |
| 3. Browser client: does it issue a starmap/sector cluster goto? If yes apply the same rule with `_waypointId`; if not, say so (do not add the feature) | **done — it does NOT** | `src/Allegiance.ClientCore.Game.Browser` has exactly ONE `SendChatBuoy` call: `Game1.Sectors.cs:109` inside `FlyToWaypoint` — a POSITION waypoint (`DataBuoyIGC.CBuoyWaypoint`, `Game1.Sectors.cs:107`) with its own `_waypointId` allocator (`Game1.Sectors.cs:21`, `:104-108`, registers the buoy because the browser autopilot flies `TargetKind.Buoy`, `Game1.Sectors.cs:110` → `Game1.Flight.cs:499`). Grep for `CBuoyCluster` / `BuildClusterGotoBuoy` / `IssueStarmapGoto` / `StarmapClick` across the browser project → no matches; its starmap (`Game1.Sectors.cs:113-135`) only draws, `SelectWarp` (`:84-99`) engages autopilot to a warp without any CHATBUOY. No feature added, per the brief. |
| 4. Server: confirm nothing assumes a cluster-goto buoy id of 0; no wire/server change expected; stop and report if a server-side dependency on 0 exists | **done — no dependency exists; no server change made** | The only `BuoyId` read anywhere in `src/Allegiance.Server` is the `[chatbuoy]` LOG line (`Server.Dispatch.cs:791`). The P403/P541 self-goto translation keys on `buoy.Db.Type == DataBuoyIGC.CBuoyCluster`, `orderTargetsSelf` (ChatTarget + OidRecipient) and `serverFliesSender` (`Server.Dispatch.cs:811-829`) — never the id. The relay re-encodes the decoded message capping only the text and restamping `Cd.SidSender` (`Server.Dispatch.cs:838-843`); the whole `DataBuoyIGC` block (id included) is forwarded unchanged, exactly like native `ForwardChatMessage` (FedSrv/FedSrv.CPP:5295-5308, id stamped at :5301). `src/Allegiance.Bot` has ZERO `BuoyId` references; its `SendChatBuoy` (`Bot.cs:1266`) is a generic sender and every caller passes explicit ids (P403/P541 live tests use 5441/5482, `LiveChatBuoyWireTests` 8150, tools 30000/-30000). Existing P403/P541/ChatBuoy live tests re-run green (see Verification). |
| 5a. Update `StarmapClickGotoTests.BuildClusterGotoBuoy_MatchesNative` for the parameterised id (position/cluster/type/visibility still native) | **done** | `tests/Allegiance.ClientCore.MonoGame.Tests/StarmapClickGotoTests.cs:120-149` — asserts `BuoyId == 29999` (the caller's allocator id) plus the untouched native fields (position (0,0,0), clusterID, `c_buoyCluster`, invisible); new `BuildClusterGotoBuoy_HasNoHiddenDefaultBuoyId` reflection guard pins that the `buoyId` parameter stays mandatory (`IsOptional == false`). |
| 5b. Two consecutive starmap gotos from one client carry DIFFERENT ids, both distinct from the client's outstanding waypoint ids | **done** | `tests/Allegiance.ClientCore.MonoGame.Tests/P1147ClusterGotoBuoyIdTests.cs`: `Provisional_buoy_allocator_skips_claimed_ids_and_never_repeats` (30000 claimed → 29999, 29998) and `Two_consecutive_starmap_gotos_carry_different_buoy_ids` — drives the REAL `RunConsolePickCluster` composing-goto call site twice over a loopback TCP transport and decodes the two wire CHATBUOYs: ids 29999/29998, both ≠ 0, both ≠ the outstanding waypoint id 30000, buoy bytes still native (position/cluster/type/visibility, clusters 7/8). |
| 5c. Receiving side (ClientWorld): two cluster-goto CHATBUOYs from the same sender to different sectors resolve to their own sectors; releasing/replacing one order keeps the other's buoy; show the test FAILS with the old fixed-0 id, then passes | **done — red shown, then green** | End-to-end: `P1147ClusterGotoBuoyIdTests.Receiver_resolves_two_sender_cluster_goto_orders_and_replacing_one_keeps_the_other` (the two REAL captured wire CHATBUOYs are delivered to a teammate `ClientWorld` through the real `ReceiveChat` → `RegisterCommandBuoy` path; order #1 → sector 7, order #2 → sector 8; accepting #2 releases #1's buoy (P1145) but KEEPS #2's). Pure receiver contract: `tests/Allegiance.ClientCore.Tests/P1147ClusterGotoProvenanceTests.cs` (3 tests: own-sector resolution for both buoys, replace-keeps-the-other, reject-pending-keeps-accepted). **RED demonstration:** with `BuildClusterGotoBuoy` temporarily forced back to `BuoyId: 0` the rebuild+run gave `Failed: 3, Passed: 26` — `BuildClusterGotoBuoy_MatchesNative` (Expected: 29999, Actual: 0), `Two_consecutive_starmap_gotos_carry_different_buoy_ids` (Expected: Not 0, Actual: 0) and the end-to-end receiver test (both CHATBUOYs collided on (sender, 0)); reverted → 29/29 + 9/9 green. |
| 5d. Existing P403/P541/ChatBuoy live tests still pass (run the ones touching CHATBUOY 3×) | **done** | `P403BuoyGotoLiveTests` + `P541GotoGateLiveTests` + `LiveChatBuoyWireTests` (Allegiance.Core.Tests): **7/7 × 3**. `ChatBuoyLiveTests` (Allegiance.ClientCore.Tests): **2/2 × 3**. |
| 6. Parity row with the native cites; keep CSV column counts, LF only | **done** | `docs/parity/parity-matrix.csv` fedmsg `108 CHATBUOY` row (line 289) port_cite_or_reason extended with the P1147 note + all native cites (igc.h:1921, buoyigc.cpp:58, missionigc.h:852-855, clintlib.cpp:2434-2440, FedSrv.CPP:5295-5308, appmsg.cpp:2660-2686/:2667, sectormap.cpp:1553-1566). 6 columns / 723 rows verified by `scripts/parity-scorecard.py` (validated 723 rows, exit 0); `grep -c $'\r'` → 0. |

## Native sources read (before changing anything)

Corpus `/srv/corpus/Allegiance/src/` (read-only). Every cite below was opened and verified:

- `WinTrek/sectormap.cpp:1550-1567` — the "other-sector" left-click branch: `DataBuoyIGC db;`
  (`:1553`), `db.position = Vector(0, 0, 0);` (`:1555`), `db.clusterID = pClusterFound->GetObjectID();`
  (`:1556`), `db.type = c_buoyCluster;` (`:1557`), then
  `CreateObject(trekClient.m_now, OT_buoy, &db, sizeof(db))` (`:1559`) — the buoy is created on the
  CLIENT, and `db.buoyID` is never assigned.
- `Igc/igc.h:1921` — `DataBuoyIGC(void) { buoyID = NA; visible = true; }` — the default id is NA,
  so `CreateObject` cannot carry a fixed id.
- `Igc/buoyigc.cpp:58` — `m_buoyID = (dataBuoy->buoyID == NA) ? pMission->GenerateNewBuoyID() : dataBuoy->buoyID;`
  — NA takes the next id from the mission's own counter.
- `Igc/missionigc.h:852-855` — `BuoyID GenerateNewBuoyID(void) { return m_nextBuoyID++; }`.
- `clintlib/clintlib.cpp:2432-2444` — `SendChat` with `otTarget == OT_buoy` creates `FM_CS_CHATBUOY`
  and exports the buoy (`pmodelTarget->Export(&(pfmChatBuoy->db))`, `:2440`) — the generated id rides
  the wire message. `:2463-2470` — "We always get chats we send": the sender's own client processes
  its order locally through `ReceiveChat` with the buoy model.
- `FedSrv/FedSrv.CPP:5295-5308` — `case FM_CS_CHATBUOY:` stamps `cd.sidSender` (`:5301`) and calls
  `ForwardChatMessage(..., &(pfmBuoy->db))` — the buoy block (id included) is forwarded unchanged.
- `clintlib/appmsg.cpp:2660-2686` — the receiving client recreates the buoy from the wire `db`
  (`CreateObject(lastUpdate, OT_buoy, &(pfmBuoy->db), …)`, `:2669`) keeping the SENDER's id, and
  `:2667` skips the whole leg when `sidSender == m_ship` (the sender already has its local object).

## Findings

### Native behaviour vs the port

**Native:** every cluster-goto buoy gets a fresh id from the CLIENT's own mission counter
(`Igc/igc.h:1921` buoyID=NA → `Igc/buoyigc.cpp:58` → `Igc/missionigc.h:852-855`), the id rides the
CHATBUOY export (`clintlib.cpp:2434-2440`), the server forwards it verbatim (`FedSrv.CPP:5295-5308`)
and receivers recreate the buoy with the sender's id (`appmsg.cpp:2660-2686`). Two buoys from one
client can therefore never share an id.

**Port gap:** `Rendering.StarmapClick.BuildClusterGotoBuoy` hard-coded `BuoyId: 0`
(`src/Allegiance.ClientCore.Game/Rendering/StarmapClick.cs:85` before the fix). The port keys
received buoys by (sender, id) (`ClientWorld.Orders.cs:119` `_senderBuoys`, P1137; release on
replace, P1145), so a second starmap goto from the same client overwrote the first one's entry: a
teammate still holding the first order saw its waypoint resolve to the second order's sector, and
releasing/replacing one order dropped the other's buoy. The position-order path already did it right
(per-client counter down from 30000, `Game1.Commanding.cs:363`, `:390-391`; browser
`Game1.Sectors.cs:21`, `:104-107`) — the cluster-goto path simply never drew from it.

**Classification: native design.** The id is client-assigned per client by construction; the hard-coded
0 was a port simplification with a real receiver-side consequence.

### Fix

- `src/Allegiance.ClientCore.Game/Rendering/StarmapClick.cs` — `BuildClusterGotoBuoy(short clusterId,
  short buoyId)`: the id is a MANDATORY parameter (no default, per the brief); the doc block carries the
  native cites and the collision rationale. Position/cluster/type/visibility bytes unchanged.
- `src/Allegiance.ClientCore.Game/Game1.Commanding.cs` — the ONE allocator:
  `NextProvisionalBuoyId()` (`:365-385`) skips ids already in `World.CommandBuoys` and decrements
  `_positionBuoyId` (still 30000, still the only counter) under `_session.Gate`. The position-order
  path (`:411-413`) now calls it (behaviour identical: the skip loop moved verbatim into the helper;
  the decrement simply happens under the same lock as the skip).
- `src/Allegiance.ClientCore.Game/Game1.StarmapClick.cs:281` — the composing starmap-goto leg
  (console.cpp:1753-1791) passes `NextProvisionalBuoyId()`.
- `src/Allegiance.ClientCore.Game/Game1.Panes.cs:1265` — `IssueStarmapGoto` (own ship) passes
  `NextProvisionalBuoyId()`.
- No wire, server, bot, sim, HUD or browser change; no flag/preset touched.

### Item 2 — why NO local `RegisterCommandBuoy` on the cluster-goto path

Native keeps the sender's own buoy object locally because the sender's own ship PROCESSES its order:
`CreateObject(OT_buoy, …)` (`sectormap.cpp:1559`) puts the object in the sender's mission, and
`SendChat`'s local echo ("We always get chats we send", `clintlib.cpp:2463-2470`) delivers
`c_cidGoto`/`OT_buoy` to the sender's own ship, whose command slots then name that object; the wire
self-echo is skipped at `appmsg.cpp:2667` precisely because the local object already exists.

In the port, the sender's own accepted/queued order CANNOT reference the cluster-goto buoy:

1. `IssueStarmapGoto` flies the own ship with the CLIENT autopilot at `TargetKind.Cluster`
   (`Game1.Panes.cs:1281`, the P541/P508 design) — the autopilot resolves the cluster directly and
   never looks a buoy id up (`Game1.FlightInput.cs:3439` only resolves `TargetKind.Buoy`, which this
   path never sets).
2. No client-side command slot is ever created from an outgoing CHATBUOY: the port's queued-order
   slot is server-side (P424/P457) and the server's CHATBUOY branch only relays + (legacy senders)
   `SetGoto` (`Server.Dispatch.cs:747-852`); `QueueOrdersFromRelayedChat` runs for CHATMESSAGE only
   (`Server.Dispatch.cs:681`).
3. For the self-addressed order the server DOES relay the CHATBUOY back to the sender (the addressed
   peer IS the sender — `SelectChatTargets` Individual, `Server.Lobby.cs:4536-4542`, has no `from`
   exclusion), and the sender's `ReceiveChat` then registers the buoy under own provenance
   (`ClientWorld.Callbacks.cs:299`; `Orders.cs:130-131` `BuoySender` maps `MyShipId → Na`) — the
   port's equivalent of native's local object, without any sender-side bookkeeping.
4. The desktop position path does NOT pre-register its buoys either (`Game1.Commanding.cs:411-416`);
   only the BROWSER position path does (`Game1.Sectors.cs:108`) — and it must, because its autopilot
   flies `TargetKind.Buoy` and resolves the buoy through `TryCommandBuoy` every frame
   (`Game1.Flight.cs:499`). The desktop cluster-goto path has no such lookup, so registering would
   add a table entry nothing reads (the allocator's uniqueness comes from the counter decrement, and
   the skip loop only needs to avoid ids already claimed in the shared table).

### Item 3 — browser client

The browser client does NOT issue a starmap/sector cluster goto at all. Its only CHATBUOY send is
`FlyToWaypoint` (`Game1.Sectors.cs:100-112`), a POSITION waypoint (`CBuoyWaypoint`) that already uses
the `_waypointId` allocator and registers the buoy for its `TargetKind.Buoy` autopilot. Its starmap
interaction is draw-only (`DrawBrowserStarmap`, `:113-135`) plus `SelectWarp` autopilot (`:84-99`, no
CHATBUOY). Per the brief, the feature was NOT added; the shared `Rendering/StarmapClick.cs` compiles
into the browser assembly (source-compiled head) but has no browser caller.

### Item 4 — server

Confirmed no server-side dependency on a cluster-goto buoy id of 0 (see the brief-items table):
the id is logged only (`Server.Dispatch.cs:791`), the P403/P541 translation keys on type/recipient/
flyer (`:811-829`), and the relay forwards the buoy block unchanged (`:838-843`). No wire or server
change was made; the existing P403/P541/ChatBuoy live tests pass unchanged (3× each).

## Tests

- `tests/Allegiance.ClientCore.MonoGame.Tests/StarmapClickGotoTests.cs` — `BuildClusterGotoBuoy_MatchesNative`
  updated for the parameterised id (29999) with position/cluster/type/visibility still native; new
  `BuildClusterGotoBuoy_HasNoHiddenDefaultBuoyId` reflection guard (the parameter must stay mandatory).
- `tests/Allegiance.ClientCore.MonoGame.Tests/P1147ClusterGotoBuoyIdTests.cs` (new, 3 tests) —
  allocator skip/no-repeat; two consecutive REAL `RunConsolePickCluster` gotos over loopback TCP with
  distinct non-zero ids skipping the outstanding waypoint id; end-to-end receiver resolution +
  replace-keeps-the-other through the real `ReceiveChat` path. The headless `Game1` harness installs
  `_positionBuoyId = 30000` explicitly (GetUninitializedObject skips field initializers — the P748
  discipline the P764 harness documents).
- `tests/Allegiance.ClientCore.Tests/P1147ClusterGotoProvenanceTests.cs` (new, 3 tests) — the
  receiver-side contract with the ids the fixed sender hands out: both buoys resolve to their own
  sectors; replacing one accepted order releases its buoy (P1145) while the live order's buoy
  survives; rejecting the pending order keeps the accepted order's buoy.

## Verification

All .NET runs waited on `/tmp/allegiance-test-tiers.lock` (`flock`) with
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`; `TMPDIR` stayed outside the
worktree (`/home/domingo/.hermes/cache/scratch`, the `PlayerBundlePathsTests` rule). Build/test
scratch is `.scratch/` inside the worktree (git-ignored; scripts copied to the evidence dir); raw
logs are in `~/allegiance-evidence/P1147/`. This container has NO DNS/network (api.nuget.org
unreachable), so every build/test run added `-p:NuGetAudit=false` — the NU1900 vulnerability-DB
fetch cannot complete offline and `TreatWarningsAsErrors` promotes it; all packages resolve from the
local NuGet cache (`build-tools.sh` ran through a `DOTNET=` wrapper injecting the same flag).

- **Build:** `dotnet build AllegianceCore.slnx` → **Build succeeded, 0 Warning(s), 0 Error(s)**
  (final re-run after every edit: `build-final.log`; a fresh gate rebuild on the finished tree —
  after the showcase runs, `build-gate-final.log` — returned the same 0/0, exit 0).
- **tools/build-tools.sh:** **all 220 tool projects built**, exit 0, every project `0 Warning(s) /
  0 Error(s)` (`build-tools.log`).
- **AOT publish:** not required — `src/Allegiance.Server` and `src/Allegiance.Core` did not change
  (client-only diff; items 3/4 confirmed no server change is needed).
- **New/affected tests (3× alone, `--no-build`, locked):**
  - `P1147ClusterGotoBuoyIdTests` + `StarmapClickGotoTests` (MonoGame.Tests): **29/29, 29/29, 29/29**.
  - `P1147ClusterGotoProvenanceTests` + `P1137BuoyProvenanceTests` + `P1145OrderBuoyReleaseTests`
    (ClientCore.Tests): **9/9, 9/9, 9/9**.
  - **RED demonstration (brief item 5c):** with `BuildClusterGotoBuoy` temporarily forced back to
    `BuoyId: 0` (the pre-fix builder) and rebuilt: **Failed: 3, Passed: 26** —
    `BuildClusterGotoBuoy_MatchesNative` (Expected: 29999, Actual: 0),
    `Two_consecutive_starmap_gotos_carry_different_buoy_ids` (Expected: Not 0, Actual: 0) and
    `Receiver_resolves_two_sender_cluster_goto_orders_and_replacing_one_keeps_the_other` (the two
    wire CHATBUOYs collided on (sender, 0)). Reverted → **29/29 + 9/9 green** (the runs above).
- **CHATBUOY live tests 3× (brief item 5d):** `P403BuoyGotoLiveTests` + `P541GotoGateLiveTests` +
  `LiveChatBuoyWireTests` (Core.Tests): **7/7 × 3**; `ChatBuoyLiveTests` (ClientCore.Tests):
  **2/2 × 3**.
- **Fast tier (ONE sweep, `tools/run-tests.sh --tier fast --no-build` — the runner's internal build
  cannot restore offline, so the full solution build above fed it):** **17,965 cases, 698.9 s** —
  17,950 passed / 8 failed / 7 not executed; Fast infrastructure checks PASS; 11 passing cases
  exceeded the calibrated 12.849 s limit (the known heavy-fixture families: P832b 13.8 s, P796 civ 25
  12.9 s / civ 35 18.7 s, P814b 16.4 s, SC2 civ 3 13.3 s / civ 25 21.9 s, P942 civ 5 13.5 s, SC3
  12.9 s, NpcWingmanAttack 33.3 s, P1000 civ 3 14.5 s, P999 civ 5 21.6 s). The 8 failures are ALL
  ledgered families; each was run **3× alone** (`isolated.log`):
  - `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920 Classic **and**
    Modern — failed **3/3 alone** with the exact ledgered goldens (`C100F69A43C7A4E8` /
    `1093B39B5B9BA161` instead of `DEAF3D5912741439` / `28FB84F3BD41A188`): this host's
    software-GL rasterisation characterization (P1096/P1098/P1099/P1145/P1146 entries); P1147
    changes no HUD/renderer code.
  - `Hud12bReviewFixTests.HUD_formatted_readouts_allocate_nothing_in_steady_state` (sweep: 7,640 B
    over 10,000 frames) — **pass / pass / pass** alone: ledgered load-sensitive allocation family.
  - `DeadLatchRespawnLiveTests.Remote_client_sees_victim_again_after_death_and_respawn` —
    **pass / pass / pass** alone: ledgered (line 306/543 entries).
  - `WarpTransitServerTests.ShipInsideWarp_GetsTransited_AndPeerSeesSectorChange`,
    `P864dTeamLobbyClientListLiveTests.A_lobby_player_requests_a_side…`,
    `NpcWingmanLeadLiveTests.Wingman_fire_gate_leads_a_laterally_moving_enemy`,
    `NpcWingmanAttackLiveTests.Wingman_engages_nearest_enemy…` — **4/4 × pass / pass / pass**
    alone: all repeatedly ledgered sweep-context families. None touches the starmap/CHATBUOY path;
    P1147 changes no server/sim/bot code. Ledger entry: `docs/TEST_FLAKES.md` (P1147 section).
- **Showcase 5×** (`P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds` +
  `P924_swapped_showcase_never_parks_with_target_for_five_seconds`, artwork from `local.env`): two
  5-batch gate runs on this tree, both fully logged. Batch A (`showcase-1..5.log`): **4/5 green** —
  7 m 4 s, 12 m 33 s, 13 m, 10 m 21 s; iteration 4 failed ONLY the secondary objective-count gate
  (`reached=19/30`). Batch B, the clean re-run after the session restart (`showcase5-1..5.log`):
  **3/5 green** — 6 m 49 s / 8 m 33 s / 7 m 51 s; both failures were its slowest batches
  (10 m 42 s: `P924_swapped_…` `reached=21/30`; 13 m 50 s: `Local_…` `reached=17/30`) at host load
  5.8–35.9 (other lanes' full suites on the shared box). Isolated 5× alone, both tests
  (`showcase5-iso-1..5.log`): fail 2/2 (`reached=18/30`, `20/30`; 16 m 8 s; load 24.9 at start) /
  pass (6 m 42 s) / pass (11 m 6 s) / pass (6 m 21 s) / fail 1/2 (`Local` `reached=20/30`, 13 m 8 s).
  Every failure is the arrival guard `Assert.True(reached.Count >= 24)`
  (`tests/Allegiance.ClientCore.Tests/P700ShowcaseLiveTests.cs:135`) inside the fixed 480 s window,
  and every failure came from the slowest run; the never-PARK predicate itself held in EVERY run
  (`Assert.True(now - since <= 5)`, `:100`; observed `longest speed<1 with target` 0.70–3.31 s, i.e.
  nothing parked). Same load-sensitive family/signature and base rate (2/5–4/5 green) as the
  P1141/P1145/P1146 entries. The test drives the server sim + `BotManager` only and never constructs
  `Game1` or the starmap path, so nothing in this desktop client-side diff can reach it.
- **Docs/scorecard:** `python3 scripts/parity-scorecard.py` → exit 0, `parity-matrix.csv: validated
  723 rows`; the edited row parses with 6 columns; `grep -c $'\r' docs/parity/parity-matrix.csv` → 0
  (LF kept). `tools/check-glossary-links.py` → "GLOSSARY.md link check OK (2006 distinct paths
  checked)".
- **Raw logs** (outside the repo, lane-rules evidence size): `~/allegiance-evidence/P1147/` —
  `build-final.log`, `build-gate-final.log` (fresh gate rebuild on the finished tree),
  `build-tools.log`, `fast-tier.log` + per-project logs/TRX from
  `TestResults/tiers-20261215T223117.622425Z/`, `isolated.log`, `showcase-summary.log` +
  `showcase-1..5.log` (full console output, iteration 4 holds the 70 KB failure trace), the
  earlier `showcase-1-5.log`, the second batch `showcase5-summary.log` + `showcase5-1..5.log`, the
  isolated reruns `showcase5-isolated.log` + `showcase5-isolated2.log` + `showcase5-iso-1..5.log`,
  and the gate scripts (`p1147-dotnet-wrapper.sh`, `p1147-isolated.sh`, `p1147-showcase.sh`,
  `.scratch/p1147-showcase5*.sh`).

## Unfinished / notes

- Nothing in the brief is open. The only skips are the AOT publish — the lane rules require it
  only when `src/Allegiance.Server` or `src/Allegiance.Core` changed (neither did) — and the
  Live/perf tiers, which run on Claude's mini test runner per merged batch.
- Environment note: this container has NO DNS/network (api.nuget.org unreachable), so every
  build/test invocation added `-p:NuGetAudit=false` (the NU1900 vulnerability-DB fetch cannot
  complete offline and `TreatWarningsAsErrors` promotes it); all packages resolve from the local
  NuGet cache. The ONE fast-tier sweep ran `tools/run-tests.sh --tier fast --no-build` against the
  full solution build immediately before it (the runner's internal restore cannot complete
  offline). No gate item was skipped because of this.
- Pre-existing observation, OUT of scope and NOT changed: the desktop starmap-goto sends do not
  pass a `commandId` to `SendChatBuoy` (`Game1.StarmapClick.cs:299`, `Game1.Panes.cs:1266` — the
  parameter defaults to -1), while native's `SendChat` carries `c_cidGoto`
  (sectormap.cpp:1563-1566); the browser position path does pass `CidGoto`
  (`Game1.Sectors.cs:109`). Nothing in the port reads it on this path (the server's P403/P541
  translation keys on buoy type + recipient + flyer, `Server.Dispatch.cs:811-829`, and the client
  autopilot flies the cluster directly), so it has no behavioural effect — but it is a wire-level
  divergence from native worth a future parity pass.
- The P1091 golden pair's 3/3-alone failure is the EXACT ledgered host software-GL signature
  (same goldens as the P1146 entry), not a new observation; the other six Fast-sweep failures all
  pass 3/3 alone. Both are ledgered in `docs/TEST_FLAKES.md` (P1147 section).

## Files changed

- `src/Allegiance.ClientCore.Game/Rendering/StarmapClick.cs` — `BuildClusterGotoBuoy(short, short)`,
  mandatory id parameter + native-cite doc block.
- `src/Allegiance.ClientCore.Game/Game1.Commanding.cs` — `NextProvisionalBuoyId()` (the ONE
  per-client allocator); the position-order path now draws from it.
- `src/Allegiance.ClientCore.Game/Game1.StarmapClick.cs` — composing starmap-goto call site passes
  the allocator id.
- `src/Allegiance.ClientCore.Game/Game1.Panes.cs` — `IssueStarmapGoto` call site passes the
  allocator id (+ the item-2 rationale comment).
- `tests/Allegiance.ClientCore.MonoGame.Tests/StarmapClickGotoTests.cs` — parameterised-id update +
  no-hidden-default guard.
- `tests/Allegiance.ClientCore.MonoGame.Tests/P1147ClusterGotoBuoyIdTests.cs` (new, 3 tests).
- `tests/Allegiance.ClientCore.Tests/P1147ClusterGotoProvenanceTests.cs` (new, 3 tests).
- `docs/parity/parity-matrix.csv` — fedmsg `108 CHATBUOY` row (P1147 note + native cites).
- `P1147_REPORT.md` (this file).

Not touched: `src/Allegiance.Server.Rust`, `tests/Allegiance.Server.Rust.Tests`, `tools/rs-*`,
`docs/plans/rust-server` (Rust frozen); any server, wire, bot, sim or browser code (items 3/4
confirmed no change is needed there); any HUD renderer (HUD unaffected); `GLOSSARY.md` — no new
system/term: the P1137/P1145 buoy-provenance area has no GLOSSARY entry today (sibling-lane
convention), and the invariant is recorded in the code comments, the parity row and this report.
