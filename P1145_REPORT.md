# P1145_REPORT.md — Batch follow-ups: autopilot throttle/match-speed disengage, order-buoy release, mid-game joiner donate default

- Started: 2026-12-14T20:47:09-05:00 (`date -Iseconds`)
- Ended: 2026-12-14T23:29:11-05:00 (`date -Iseconds`)
- Base: `base/p1145` = `a58fdd9fd` "Merge P1144: player autopilot auto-ripcord to a cross-sector friendly station (A-02, native parity)"
- Time cap: 4 h
- Scope: three leftovers of the astra 6.3 gameplay parity batch (P1137–P1144). Rust server frozen (`src/Allegiance.Server.Rust/`,
  `tools/rs-*` untouched). No commits/pushes/`git stash`; the changes stay in the working tree.

## Brief items

| item | done / not done | actual run evidence |
|------|-----------------|---------------------|
| 1. Autopilot disengage on throttle-axis change + match speed (desktop + browser) | **done** | `P1143AutopilotParityTests` **32/32 ×3 alone** (flock, `--no-build`). Old code: with `ThrottleChanged` removed from `DisengagesAutopilot()` (the pre-P1145 rule, field kept so the file still compiles) the same run reports **Failed: 2** — exactly the two new rows `throttle axis moved [A-01b]` and `match-speed re-derived the axis [A-01b]` — then reverted → green again. Native citation in code + test: `WinTrek.cpp:8253` (`bControlsInUse = SenseJoystick(...)`), `:11015` (its `bThrottleChange` return), `:10862-10869` (axis past `g_fJoystickDeadZone`), `:10918-10935` (TK_ThrottleUp/Down), `:10939-10961` (presets), `:10966-10975` (held TK_MatchSpeed), disengage at `:8302-8317`. |
| 2. Release a replaced order's received waypoint buoy (client) | **done** | new `P1145OrderBuoyReleaseTests` **3/3 ×3 alone**; old code (the three `ReleaseCommandBuoy` calls removed, nothing else) → **Failed: 3, Passed: 0**, restored → green. Port-only bookkeeping → classified **port bug** (native has one mission-wide buoy id counter and `IshipIGC` slot objects, `Igc/shipIGC.h:721-772`; the provenance table exists only because independent client missions share provisional ids, `Igc/missionigc.h:852-855`, `Igc/buoyigc.cpp:58`). |
| 3. Mid-game joiner donate default (server) | **done** | native gives the joiner the default (`FedSrv/fsmission.cpp:718-723` in `CFSMission::AddPlayerToSide`: STAGE_STARTED/STARTING → `SetAutoDonate((pfsPlayer != pfsLeader) ? pfsLeader : NULL, 0, true)`, then `SendMissionInfo`'s money/autodonate loop `:4276-4302`) — evidence written below. `PlayerMoneyAutoDonateTests` **12/12 ×3 alone** (incl. the new `Mid_game_joiner_on_the_real_side_select_path_gets_the_donate_default`, which seats through the real POSITIONREQ path with no hand-made `TryJoinSide`); old code (the new hook removed) → **Failed: 5** (the new test + the four tests that now run the real path), restored → 12/12 again. |

One-line native classification per item:

| item | classification |
|------|----------------|
| 1 | **native design** — any pilot throttle change is control input (`WinTrek.cpp:8253/11015`, `:8302-8317`, "Spunky #76 #282"); the port omitted the analogue/match-speed sources. |
| 2 | **port bug** — port-only provenance bookkeeping (native cannot leak a buoy: one mission-wide id counter, `missionigc.h:852-855`); three slot writes skipped the release that the other four already do. |
| 3 | **native design** — the started-stage join branch deliberately gives a mid-game joiner the same donate default as the start reset (`fsmission.cpp:718-723`); the port's hook simply could not reach a first seat. |


## Native sources read (before changing anything)

Corpus `/srv/corpus/Allegiance/src/` (read-only; the brief's `WinTrek/WinTrek.cpp:8280/10881` resolve there):

- `WinTrek/WinTrek.cpp:8234` — `buttonsM = GetStateM() & (coastButtonIGC | cloakActiveIGC)` (persistent bits),
  unchanged from P1143.
- `:8245-8253` — `... bool bControlsInUse = SenseJoystick(&js, bNoCameraControl, bAllowKeyboardMovement, bUpdateThrottle);`
  — the disengage flag is SEEDED with SenseJoystick's return value.
- `:11015` — `return bThrottleChange;` (the only return of `SenseJoystick`); set at `:10866-10868`
  (`fabs(js throttle − trekClient.fOldJoyThrottle) > g_fJoystickDeadZone`), `:10924`/`:10934`
  (TK_ThrottleUp/Down), `:10943`/`:10949`/`:10955`/`:10961` (TK_ThrottleZero/33/66/Full), `:10975`
  (held TK_MatchSpeed → `GetThrottle(pmodel)`, `:122-134`).
- `:8254-8280` — `fAutoPilot` block: `oldButtonsM != buttonsM` (thrust keys) OR `js.button1..button6`
  (`button6` = `TK_MatchSpeed` from SenseJoystick's `newButton6`, `:10881`, `:10999-11006`) ⇒ `bControlsInUse`;
  `:8302-8317` `if (bControlsInUse) { SetAutoPilot(false); SwitchToJoyThrottle(); … }`.
- `:10820`, `:10858-10869`, `:10978-10985` — the throttle-latch bookkeeping: the take-over test compares the
  current axis with the value the latch last held, so a resting/held axis never produces the edge.
- `FedSrv/fsmission.cpp:539-834` `CFSMission::AddPlayerToSide`; `:716-724` the STAGE_STARTED/STARTING branch
  (`SetAutoDonate((pfsPlayer != pfsLeader) ? pfsLeader : NULL, 0, true)`); `:4276-4302` `SendMissionInfo`'s
  `AUTODONATE` + `SET_MONEY` loop; `FedSrv/fsship.cpp:1293-1352` `CFSPlayer::SetAutoDonate` (cycle resolution).
- `FedSrv/fsmission.cpp:1990-2024` `StartCountdown`'s per-side reset (P1140 C-01; leader cleared, wallets zeroed,
  non-leaders → leader) — the pre-start counterpart, already ported.
- `Igc/shipIGC.h:721-772` — `SetCommand(i, target, cid)` per slot (`c_cmdQueued=0/c_cmdAccepted=1/c_cmdCurrent=2/
  c_cmdPlan=3`); the slots are independent, which is why a buoy still named by a sibling slot must stay.
- `Igc/missionigc.h:852-855`, `Igc/buoyigc.cpp:58` — one mission-wide `GenerateNewBuoyID` counter (the reason the
  port's per-sender provenance table exists at all).

## Findings

### Item 1 — autopilot disengage on throttle-axis change and match speed

**Native behaviour:** while `fAutoPilot`, `bControlsInUse` starts as SenseJoystick's `bThrottleChange` return
(`WinTrek.cpp:8253` ← `:11015`), so the SAME frame that moves the throttle axis disengages:
the stick moving more than `g_fJoystickDeadZone` from its last value (`:10866-10868`), any TK_ThrottleUp/Down
step (`:10924`/`:10934`), any throttle preset (`:10943-10961`) and the held TK_MatchSpeed key (`:10975`,
which also re-derives the axis via `GetThrottle`, `:122-134`). It is an EDGE (`bThrottleChange` is only set on a
change), so a held axis at any value leaves the autopilot alone; and the fire/booster groups reach the same
disengage through `js.button1..button6` (`:8279-8280`).

**Port gap:** `FlightInputState.DisengagesAutopilot` (P1143) held exactly the key/button set; the persistent
throttle axis (`_throttle`, P445) was never consulted, so neither the analogue throttle, the throttle keys'
saturated steps, nor the held TK_MatchSpeed key dumped a running autopilot. (The brief assumed the throttle
KEYS already disengaged; they did not — they now do, through the same axis-edge rule, which is native's own
path for them.)

**Fix (default path only; no flag/preset touched):**
- `src/Allegiance.ClientCore.Game/Flight/FlightInput.cs`
  - `FlightInputState.ThrottleChanged` — a new trailing optional flag: the per-frame axis EDGE (native
    `bThrottleChange`), carrying the citations above and stating that the autopilot plan's own throttle rides
    `apControls`, never this axis.
  - `DisengagesAutopilot()` ORs `ThrottleChanged` (a resting axis is still not manual input).
  - `FlightInput.ThrottleAxisChanged(previous, current, analogTookOver)` — the pure edge rule:
    `analogTookOver || current != previous`; equal values are never a change, the analogue latch's own
    `JoystickFlightResult.ThrottleMoved` (the native `> deadzone` take-over edge, already pinned by
    `P1118FlightSourceTests.ThrottleMoved_IsTheNativeTakeOverEdge`) is always one.
- `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs` — desktop: the pilot axis is captured
  (`throttleAxisBefore`) before the frame's writers (`ApplyThrottleKeys`, the wheel, match speed, and the
  pad/touch shoulder steps inside `ApplyAnalogFlightSources`), the USB joystick's `jsr.ThrottleMoved` is
  hoisted, and the disengage check composes
  `input = input with { ThrottleChanged = FlightInput.ThrottleAxisChanged(throttleAxisBefore, _throttle, joystickThrottleMoved || _analogThrottleMoved) }`.
- `src/Allegiance.ClientCore.Game/Game1.GamePadFlight.cs` — `_analogThrottleMoved` (pad fold) and the same
  edge set in `Game1.Touch.cs` / `Game1.VrInput.cs` for the shared pad/touch/VR latches (a port-only analogue
  device set; native has one stick, the USB joystick path is its port home).
- `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs` — the browser head captures the axis before its
  own writers (`ThrottleUp/Down/Zero/Full`, `MatchSpeed`/`Throttle33/66` in `ApplyBrowserKeyboardActions`, the
  pad shoulder steps) and sets the same flag before its disengage check.
- The flag is CONSUMED and cleared once per flying frame (`_analogThrottleMoved = false`), and the baseline is
  a within-frame value (not a cross-frame latch), so a resting axis — or a value left over from an earlier
  frame — can never keep the autopilot from engaging.

**Native classification:** native design — any pilot throttle change is control input (`Spunky #76 #282`,
`g_bActivity` at `:8316`); the port simply omitted the analogue/match-speed sources.

**Tests:** `tests/Allegiance.ClientCore.MonoGame.Tests/P1143AutopilotParityTests.cs` — the pre-P1145 pin
(`"throttle axis moved"` = NON-disengaging, line 82) is replaced by two disengaging rows
(`throttle axis moved [A-01b]`, `match-speed re-derived the axis [A-01b]`), the resting-axis rows moved to
`NonDisengagingStates` ("throttle axis at rest", "throttle axis at full, at rest") with the native edge
citation, and a new `ThrottleAxisChanged_IsTheNativeEdge` theory (4 cases) pins the shared pure rule.
32/32 ×3, must-fail-if-removed verified (see the items table).

### Item 2 — release a replaced order's received waypoint buoy

**Native behaviour:** N/A for the table itself (port-only bookkeeping). Native's own model cannot leak a buoy:
a waypoint buoy id comes from one mission-wide counter (`Igc/missionigc.h:852-855`, `Igc/buoyigc.cpp:58`) and
the mission registry owns the buoy until no command slot references it; the port's independent client missions
hand out the same numbers and P1137 therefore keeps a per-sender provenance table.

**Port gap (port bug):** `ReleaseCommandBuoy` (P1137, `ClientWorld.Orders.cs`) is called by
`ClearAcceptedCommand`, `SetCurrentCommand`, `RejectQueuedCommand` and `Apply(QueuedCommandUpdate)`, each as
"capture the replaced value, assign, then release". Three slot writes skipped it:
`AcceptQueuedCommand`'s `else MyAcceptedCommand = command`, and `Apply(OrderChange)` for `CmdAccepted` and
`CmdCurrent`. A teammate waypoint order that was later replaced therefore kept its `_senderBuoys` entry and its
claim on the shared id table for the whole mission.

**Fix:** all three now capture the replaced command, assign, then call `ReleaseCommandBuoy(replaced)` — the same
order as the existing helpers, so a buoy still named by a sibling slot (queued/accepted/current) is kept, and a
buoy that no slot names frees its id-table claim as well.

**Native classification:** port bug (no native counterpart; native cannot leak).

**Tests:** `tests/Allegiance.ClientCore.Tests/P1145OrderBuoyReleaseTests.cs` (3):
`Accepting_a_new_order_releases_the_replaced_accepted_orders_buoy`,
`CmdAccepted_from_the_wire_releases_the_replaced_accepted_buoy`,
`CmdCurrent_release_keeps_a_buoy_another_slot_still_names` (also pins the assign-then-release ordering: clearing
the accepted slot keeps the buoy while the current slot names it, and replacing the current slot then frees it).

### Item 3 — mid-game joiner donate default

**Native answer (the question the brief asked): YES — a mid-game joiner gets a donate default.**
`CFSMission::AddPlayerToSide` branches on the stage: when it is NOT `STAGE_NOTSTARTED` (i.e. the game is
`STAGE_STARTED` or `STAGE_STARTING`) the final block runs

```c
// set them to auto-donate to the team leader
CFSPlayer* pfsLeader = GetLeader(pside->GetObjectID());
pfsPlayer->SetAutoDonate((pfsPlayer != pfsLeader) ? pfsLeader : NULL, 0, true);
```

(`FedSrv/fsmission.cpp:718-723`), then sends the briefing text and `SendMissionInfo(pfsPlayer, pside)`
(`:735`), whose money/autodonate loop emits `AUTODONATE(116)` + `SET_MONEY(115)` for every teammate
(`:4276-4302`). `SetAutoDonate(..., 0, true)` resolves the cycle (`FedSrv/fsship.cpp:1293-1352`): the joiner
donates to the leader, unless the leader is already donating to someone else (then to that player), and a
joiner who IS the new leader donates to nobody. The joiner's wallet itself is 0 at join (`assert
pfsPlayer->GetMoney() == 0`, `fsmission.cpp:598`); income arrives via payday shares, which route to the resolved target
(`DoPayday`, `fsmission.cpp:2310-2324`). So the default matters: without it a late joiner's payday share stays
in their own wallet instead of the commander's.

**Port gap:** the P197 hook lives at the tail of `TryJoinSideCore` (`Server.Lobby.cs:~4404-4421`) and resolves
the joiner through `LiveOf(ship)` / `LeaderShip(...)`, which search `_peerShips`. On the side-select path
(`CompleteSideSelection` → `TryJoinSideCore(...)` → `CompleteJoinAndLaunch(...)`) the peer is registered only
inside `CompleteJoinAndLaunch`, so `LiveOf` was null and BOTH the default and the resync were skipped for every
first seat (explicit pick and auto-assign alike). Pre-start joiners were covered by
`SeedStartWalletsAndDonations` at game start (P1140 C-01), so the real gap was exactly the mid-game joiner.

**Fix (server, `src/Allegiance.Server/Server.Lobby.cs`)**: after `CompleteJoinAndLaunch` registers the seat,
`CompleteSideSelection` re-fires the same two native sends once — `SetAutoDonate(seatedLive, leader, 0,
bSend: true)` with `leader = null` when the join made the ship the side leader, then
`SyncMoneyStateToJoiner(mission, side, from)` — in native's order, gated on
`mission.Stage is Started or Starting`, and guarded by `!wasRegistered` (captured before the join burst) so a
peer that arrives through a prior seat (side switch / resume, whose `TryJoinSideCore` hook already ran) cannot
double-fire. Pre-start and auto paths, `SeedStartWalletsAndDonations`, the leader election and the
`TryJoinSideCore` hook are untouched.

**Native classification:** native design (the started-stage branch is deliberate — it is the same default the
start reset gives everyone, `fsmission.cpp:2022-2023`).

**Tests:** `tests/Allegiance.Core.Tests/PlayerMoneyAutoDonateTests.cs` —
`Mid_game_joiner_on_the_real_side_select_path_gets_the_donate_default` (artwork-gated live server; explicit
POSITIONREQ seat after the game started; asserts the wallet relationship, the side-wide `AUTODONATE(116)`, and
the `SET_MONEY`/`AUTODONATE` resync the joiner receives). The hand-made `TryJoinSide` re-fires in
`SeatLeaderAndMateStarted`/`SeatDirect` were removed (they existed only because of this gap), so the join-default
and payday tests now exercise the real path: 12/12 ×3, 5 failures when the new hook is removed.

## Verification

All .NET runs waited on `/tmp/allegiance-test-tiers.lock` (`flock`) with
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`; the full Fast tier was run with the project's
own runner (which takes that lock itself). `TMPDIR` was kept outside the worktree (the `PlayerBundlePathsTests`
rule).

- **Build:** `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` (flock, no build servers) → **Build succeeded,
  0 Warning(s), 0 Error(s)**. `tools/build-tools.sh` → **all 220 tool projects built**, exit 0 (one
  `0 Warning(s) / 0 Error(s)` per project).
- **AOT publish** (`src/Allegiance.Server` changed): `dotnet publish src/Allegiance.Server/Allegiance.Server.csproj
  -c Release -r linux-x64 --self-contained -p:PublishAot=true -p:NuGetAudit=false -o <scratch>` → exit 0,
  `Allegiance.Server -> <scratch>/` (27.4 MB native binary), **0 warnings, 0 IL2026/IL3050**.
- **Item tests (3× alone):**
  - `P1143AutopilotParityTests` → 32/32, 32/32, 32/32 (item 1; old-code run: Failed 2).
  - `P1145OrderBuoyReleaseTests` → 3/3, 3/3, 3/3 (item 2; old-code run: Failed 3, Passed 0).
  - `PlayerMoneyAutoDonateTests` → 12/12, 12/12, 12/12 (item 3; old-code run: Failed 5).
- **Full Fast tier** (`python3 tools/test-tiers/runner.py --tier fast`, one run):
  **17,930 tests, 657.4 s, FAIL** — the sweep is red only on ledgered families (see below):
  `Allegiance.ClientCore.MonoGame.Tests` 7152 passed / 2 failed (`P1091HudOverlapTests` 1920 default Classic +
  Modern, the ledgered software-GL hashes); `Allegiance.ClientCore.Tests` 2693 passed 0 failed;
  `Allegiance.Core.Tests` 7032 passed / 2 failed (`P1129PodNavigationTests.Warm_routes_allocate_zero_even_when_the_pod_moves`
  and `WarpTransitServerTests.ShipInsideWarp_GetsTransited_AndPeerSeesSectorChange`); `Allegiance.ClientCore.Browser.Tests`
  69, `Allegiance.ClientCore.Game.Browser.Tests` 567, `Allegiance.Lobby.Tests` 332, `Allegiance.Update.Tests` 55,
  quarantine 2 + 17 — all green. Fast infrastructure checks PASS; six passing cases exceeded the calibrated 10 s
  limit (the known heavy fixture families, listed in `docs/TEST_FLAKES.md`). Raw per-project logs (outside the
  repo, lane-rules evidence size rule): `~/allegiance-evidence/P1145/fast-tier-logs/*.log` (plus
  `fast-tier.log`, `isolation.log`, `showcase.log`, `showcase-iso.log`, `p928.log`, `build-tools.log`,
  `aot.log`, `final-build.log` in the same directory).
  - **P1091**: failed **3/3 alone** with the exact signature `C100F69A43C7A4E8` / `1093B39B5B9BA161` already
    recorded in P1096/P1098/P1099 — this host's software-GL rasterisation, untouched by P1145 (no HUD/renderer
    change).
  - **P1129PodNavigation**: **3/3 alone** green (3 cases each) → load flake, new observation ledgered.
  - **WarpTransitServerTests**: **3/3 alone** green (4 cases each) → already-ledgered sweep flake.
- **P928 Live goldens ×3:** `P928AllocationTests` (both supplementary rows) **2/2 ×3**, unchanged — no golden was
  updated (no item touches the sim trace: the client input edge, the client buoy bookkeeping and the server join
  default are outside `P928Trace`).
- **Showcase 5×** (the project's light gate for bots/flight/sim-affected work): **4/5 green** —
  14 m 14 s / 9 m 20 s / 11 m 45 s / 11 m 37 s; the one failing batch was the slowest (8 m 3 s wall) and failed
  BOTH never-parks cases together. **Isolated 3× alone: pass / pass / pass** (2 cases per run, 7 m 26 s / 8 m 3 s /
  6 m 30 s) — the same "4/5, failure in the slowest run" base rate the P1141 ledger entry records for this
  load-sensitive test on the shared host; ledgered in `docs/TEST_FLAKES.md`.
- **Docs/scorecard:** `python3 scripts/parity-scorecard.py` → exit 0; `python3 tools/check-glossary-links.py` →
  "GLOSSARY.md link check OK (2003 distinct paths checked)"; the two parity CSVs parse with their exact column
  counts and 0 CR bytes (LF kept).

## Files changed

- `src/Allegiance.ClientCore.Game/Flight/FlightInput.cs`
- `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs`
- `src/Allegiance.ClientCore.Game/Game1.GamePadFlight.cs`
- `src/Allegiance.ClientCore.Game/Game1.Touch.cs`
- `src/Allegiance.ClientCore.Game/Game1.VrInput.cs`
- `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs`
- `src/Allegiance.ClientCore/State/ClientWorld.Orders.cs`
- `src/Allegiance.Server/Server.Lobby.cs`
- `tests/Allegiance.ClientCore.MonoGame.Tests/P1143AutopilotParityTests.cs`
- `tests/Allegiance.ClientCore.Tests/P1145OrderBuoyReleaseTests.cs` (new)
- `tests/Allegiance.Core.Tests/PlayerMoneyAutoDonateTests.cs`
- `docs/parity/sim-rules-matrix.csv` (SIM-0276, SIM-0489), `docs/parity/parity-matrix.csv` (93 ORDER_CHANGE)
- `docs/TEST_FLAKES.md` (P1145 Fast/showcase observations)
- `P1145_REPORT.md` (this file)
