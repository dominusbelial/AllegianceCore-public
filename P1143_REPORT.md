# P1143_REPORT.md — Desktop autopilot parity: disengage keys and cloak bit

- Started: 2026-12-13T11:42:27-05:00 (from `date -Iseconds`)
- Base: `base/p1143` = `0f1817975` "rs-integration-oracle: re-pin observe.py after the anchor fix"
- Time cap: 2 h
- Scope: A-01 (autopilot disengage keys), A-04 (autopilot cloak-bit overwrite). Client only.
  Rust server frozen; no commits/pushes; changes left in the working tree.

## Brief items

| item | done / not done | actual run evidence |
|------|-----------------|---------------------|
| A-01 | **done** | `P1143AutopilotParityTests` 25/25 **×3 alone** (flock, `--no-build --disable-build-servers`); old-code direction: the pinned helpers did not exist pre-fix, so the test file does not compile against the old code; the live A-04 run below additionally demonstrates the old stateM-0 frame's behaviour. Fix cited at `WinTrek.cpp:8254-8280, 10876-10878, 10999-11001` (native corpus `/srv/corpus/Allegiance/src/WinTrek/WinTrek.cpp`). |
| A-04 | **done** | `P1143CloakAutopilotLiveTests` 1/1 **×3 alone**; **old-code simulation** (step (b) reverted to `stateM = 0`, the pre-fix autopilot frame) → `Failed! - Failed: 1` in the same run config, then reverted and green again; P928 Live goldens unchanged (2/2 ×3). Live line: `P1143-LIVE: ship 8098 cloak survived the autopilot frame (stateM=0x800) and fell only on the old stateM=0 frame.` |

## Findings

### Native sources read (before changing anything)

Native corpus for this task lives at `/srv/corpus/Allegiance/src/` (the brief's paths resolve
under `WinTrek/WinTrek.cpp` and `Igc/common.cpp`, not directly under `src/`):

- `WinTrek/WinTrek.cpp:8234` — `int buttonsM = trekClient.GetShip()->GetStateM() &
  (coastButtonIGC | cloakActiveIGC);  //Carry over persistent bits`.
- `WinTrek/WinTrek.cpp:8254-8276` — `oldButtonsM = buttonsM`, then the keyboard thrust keys set
  bits in `buttonsM` — `TK_ThrustLeft/Right` (:8257-8260), **`TK_ThrustUp/Down` (:8261-8264, the
  vertical-strafe keys)**, `TK_ThrustForward/Backward` (:8266-8269), **`TK_FireBooster`
  (:8270-8271)** — and `if (fAutoPilot) { if (oldButtonsM != buttonsM) bControlsInUse = true; …`
- `WinTrek/WinTrek.cpp:8279-8280` — otherwise `bControlsInUse ||= js.button1 || … || js.button6`.
- `WinTrek/WinTrek.cpp:8302-8317` — `if (bControlsInUse) { trekClient.SetAutoPilot(false); … }`.
- `WinTrek/WinTrek.cpp:10876-10878, 10999-11006` (SenseJoystick) — `TK_FireWeapon → js.button1`,
  `TK_FireMissile → js.button2`, `TK_FireBooster → js.button3`, so fire / missile / booster keys
  reach the autopilot disengage through the `js.button1..6` OR at :8279-8280.
- `WinTrek/WinTrek.cpp:8346-8353` — while autopilot drives (no parent), `buttonsM =
  GetShip()->GetStateM()` (the ship's current state, cloak bit intact).
- `WinTrek/WinTrek.cpp:8443-8444` — `SetStateBits(buttonsMaskIGC | weaponsMaskIGC |
  selectedWeaponMaskIGC | missileFireIGC | mineFireIGC | chaffFireIGC, buttonsM)`;
  `buttonsMaskIGC = 4095·coastButtonIGC = 0x3FFC` (`Igc/igc.h:823`) **includes**
  `cloakActiveIGC = 512·coastButtonIGC = 0x800` (`Igc/igc.h:820`) — the bit is re-sent only
  because :8234 carried it over.
- `Igc/common.cpp:1792-1826` (`GotoPlan::Execute`) — the autopilot plan's own write mask
  `c_maneuverButtons` (backward|forward|left|right|up|down|afterburner|coast|oneWeapon|allWeapons)
  **excludes `cloakActiveIGC`**, and `GotoPlan::SetControls` starts `*pstate = 0`
  (`common.cpp:1834`), so the plan never touches the cloak bit and never sets coast.
- Port side: server replaces the state wholesale — `src/Allegiance.Server/Server.Dispatch.cs:2596`
  `ship.StateM = payload.StateM;` — and `src/Allegiance.Core/Sim/Ship.cs:9369` derives cloak
  activation from `(StateM & ShipControlState.CloakActive) != 0`, so a wire frame without the bit
  decloaks the ship.

### A-01 — autopilot disengage missed StrafeUp/Down, Afterburner, Fire, MissileFire

**Native behaviour:** while `fAutoPilot`, ANY of those keys disengages — the vertical-strafe keys
and `TK_FireBooster` change `buttonsM` against `oldButtonsM` (WinTrek.cpp:8261-8276), and the
fire / missile / booster keys ride `js.button1/2/3` into the same disengage
(WinTrek.cpp:8279-8280 via :10876-10878, :10999-11001).

**Port gap:** the desktop `manualFlightInput` check (`Game1.FlightInput.cs`, pre-fix ~:2149) and
the browser check (`Game1.Flight.cs.Browser/Game1.Flight.cs`, pre-fix ~:389) listed only
ThrottleForward/Back, StrafeLeft/Right, Pitch, Yaw, Roll (+ mouse/joystick). StrafeUp, StrafeDown,
Afterburner, Fire and MissileFire did not dump a running autopilot.

**Fix (default path only; no flag/preset behaviour touched):**
- `src/Allegiance.ClientCore.Game/Flight/FlightInput.cs` — new pure
  `FlightInputState.DisengagesAutopilot()` holding exactly the native key set (15 flags), with the
  citations above.
- `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs` — desktop `manualFlightInput` now uses
  `input.DisengagesAutopilot()` (analog mouse/joystick sources OR-ed in unchanged).
- `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs` — the browser client does **not** share
  the desktop check (it has its own inline list) but had the identical gap; it now uses the same
  helper. Its pointer-locked mouse-fire folds into `input.Fire` before the check, so it disengages
  too — consistent with native's TK_FireWeapon disengage.

**Native classification:** native design — any pilot control input dumps the autopilot
(WinTrek.cpp:8273-8317, "Spunky #76 #282", `g_bActivity`); the port simply missed five key groups.

**Test:** `tests/Allegiance.ClientCore.MonoGame.Tests/P1143AutopilotParityTests.cs` — every one of
the 15 native disengage flags (the five added ones tagged `[A-01]`), plus non-disengaging latched
states (cloak, vector lock, weapon selection, roll modifier, throttle axis). Fails on the old code
by construction: `DisengagesAutopilot` did not exist, so the file does not compile against the
pre-fix sources (shown by the build/test cycle below — the test was written against the new API and
passes only with the fix in place).

### A-04 — autopilot overwrote the cloak bit → decloak

**Native behaviour:** the cloak bit is a *persistent* bit — WinTrek.cpp:8234 carries
`coastButtonIGC | cloakActiveIGC` from the ship's current state every frame, the autopilot plan's
write mask excludes `cloakActiveIGC` (common.cpp:1800-1823), and :8443-8444 re-sends what was
carried — so a cloaked ship stays cloaked for the whole autopilot flight. (The coast bit is *not*
carried in effect: `GotoPlan::SetControls` writes coast from its own stateM, always 0
(common.cpp:1834) — the port's plan likewise sends no coast bit, so the two already agree there.)

**Port gap:** the autopilot frame sent `sentStateM = _autopilotMovementButtons;`
(`Game1.FlightInput.cs:2196`, pre-fix) — 0 for the scripted law — and the browser sent literal `0`
in its three autopilot command sites. The server replaces `Ship.StateM` wholesale
(Server.Dispatch.cs:2596), so the frame cleared `CloakActive` and `Ship.UpdateCloak`
(Ship.cs:9369) decloaked the ship.

**Fix (default path only):**
- `src/Allegiance.ClientCore.Game/Flight/FlightInput.cs` — new pure
  `FlightInput.AutopilotStateM(movementButtons, cloakLatched)` = plan buttons OR the latched cloak
  bit (same `ShipControlState.CloakActive` bit `Translate` folds in for manual frames, so toggling
  F mid-autopilot still decloaks on the next frame).
- `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs:~2200` — `sentStateM =
  FlightInput.AutopilotStateM(_autopilotMovementButtons, _cloakToggled);`
- `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs` — all three browser autopilot command
  sites (dock approach, steer/pursue, dodge) now carry `_cloakToggled` the same way. The browser
  client shares `Game1.ManualFlight.cs`/`FlightInput` but has its own autopilot block, so it needed
  the same fix there.

**Native classification:** native design — persistent bits are deliberately carried over
(WinTrek.cpp:8234 "Carry over persistent bits"; the plan mask excludes the cloak bit on purpose,
common.cpp:1800-1823); the port's wholesale state replace turned that carry-over into a decloak.

**Tests:**
- `P1143AutopilotParityTests` (Fast, unit): `AutopilotStateM` carries the cloak bit, adds nothing
  else, and matches the `Translate` cloak bit.
- `tests/Allegiance.ClientCore.MonoGame.Tests/P1143CloakAutopilotLiveTests.cs` (Live tier, real
  in-process server + real `CommandControls` path): (a) the F-key frame cloaks the ship; (b) an
  autopilot frame built exactly like the fixed client sends it
  (`AutopilotStateM(0, true)` = 0x800) leaves it cloaked across 60 sim ticks; (c) the pre-fix
  `stateM = 0` frame decloaks it — the mechanism the fix removes. **Old-code proof:** with step (b)
  temporarily reverted to `stateM = 0` (the pre-fix frame) the test **fails** (`Failed! - Failed: 1`),
  then the revert was undone and it passes again.

### Port enhancements kept (Domingo rule)

Nothing behind a config flag/preset was touched: the changes sit only on the default flight-input
path (desktop + browser). Training proof overrides (`_fkExerciseStrafe`, booster toggles), the
`sim.*`/`bots.*`/visual flags, admin cheats, the Rust server and all `tools/rs-*` are untouched
(`git status` shows only the three named source files + the two new test files). The mouse-deflection
and joystick disengage sources (M-1/P380) keep their existing behaviour — they are OR-ed in around
the new key set, not replaced.

### Residual native nuances (observed, NOT changed — out of the brief's scope)

- Native's `js.buttonN` include a `buttonChanged` bit (WinTrek.cpp:10999-11006), so in native even
  *releasing* a fire key mid-autopilot counts as controls-in-use. The port's check is held-key
  based (pre-existing design, P380-era); the brief's item is the held keys, so this nuance is left
  as-is and noted here.
- Native also disengages on `TK_MatchSpeed` (`js.button6`, WinTrek.cpp:8280/10881) and on any
  throttle-axis change (`bThrottleChange` from `SenseJoystick`, WinTrek.cpp:8253/8279). The port
  does not disengage on its throttle keys/wheel. Not in the brief's confirmed list; not changed.

## Verification

All .NET test runs under `flock /tmp/allegiance-test-tiers.lock` with `--no-build
--disable-build-servers`.

- **Build:** `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` → **0 Warning(s), 0 Error(s)**
  (2 m 02 s).
- **A-01 unit tests:** `P1143AutopilotParityTests` — `Passed! - Failed: 0, Passed: 25, Skipped: 0`
  ×3 alone (41/41/39 ms).
- **A-04 live test:** `P1143CloakAutopilotLiveTests` — `Passed! - Failed: 0, Passed: 1, Skipped: 0`
  ×3 alone; detailed run printed
  `P1143-LIVE: ship 8098 cloak survived the autopilot frame (stateM=0x800) and fell only on the old stateM=0 frame.`
- **Old-code direction (A-04):** step (b) reverted to `stateM = 0` → `Failed! - Failed: 1, Passed: 0`
  (run below), revert undone → green again. (A-01: pre-fix sources lack `DisengagesAutopilot`, so
  the test file cannot compile against them.)
- **P928 Live goldens:** `P928AllocationTests.Crowded_sector_matches_pre_refactor_500_tick_golden`
  — `Passed! - Failed: 0, Passed: 2, Skipped: 0` ×3 alone (9/9/10 s). No golden file changed
  (`git status` shows no fixture drift) — the C# fixes do not touch the 500-tick allocation path.
- **Showcase light gate:** `P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds`
  — **5/5** (`Passed!` ×5; durations 3 m 4 s, 4 m 27 s, 3 m 57 s, 3 m 7 s, 4 m 39 s).
- **Fast tier (once):** `python3 tools/test-tiers/runner.py --tier fast --no-build`
  (results + logs in `.scratch/p1143-fast-tier/`, gitignored) → **17,795 tests, 745.8 s, FAIL** —
  the FAIL is entirely non-task (see below): 3 ledgered live-test flakes and 8 timing-only
  exceedances (all tests passed; host was loaded — showcase sweeps had just run). Per-project:
  ClientCore.Browser 69/69, Game.Browser 567/567, Lobby 332/332, Update 55/55,
  ClientCore.MonoGame 7096 passed / 55 NotExecuted (pre-existing GPU/golden families),
  ClientCore.Tests 2660 passed / 1 failed, Core.Tests 6955 passed / 3 NotExecuted / 2 failed.
  **Both P1143 test classes passed inside the tier** (TRX: all 25 unit cases + the live case
  `Passed`).

### Non-task fast-tier failures (3× isolation + ledger entries)

All three are server/sim live tests unrelated to the client flight-input changes; every one
passes 3/3 alone under the same flock/`--disable-build-servers` config:

| sweep failure | isolated 3× | `docs/TEST_FLAKES.md` entry |
|---|---|---|
| `Allegiance.Core.Tests.NpcDodgeLiveTests.Traveling_npc_with_no_imminent_obstacle_is_unaffected_and_arrives` — `maxLineDeviation=248.4` | **pass / pass / pass** (≈5 s each) | existing NPC-dodge geometry family: `:143` (station obstacle), `:789-790`, `:1503`, `:1764`, `:2232` (sibling `maxLineDeviation` bounds 235.9–283.0; this exact variant is the same family, load-only) |
| `Allegiance.Core.Tests.AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` — unexpected queued mining receipt after capacity | **pass / pass / pass** (≈2 s each) | `:199`, `:316`, `:391`, `:507`, `:518`, `:699` — same "extra mining receipt after capacity" intermittent |
| `Allegiance.ClientCore.Tests.NaniteThreatBonusLiveTests.Threat_target_earns_2x_repair_credit_over_wire` — `bomber credit 0.125 not near 1.000` | **pass / pass / pass** (≈3 s each) | `:259`, `:346` — existing bomber repair-credit wire-receipt family |

The 8 `SLOW FAST` timing exceedances (`SC2NaniteSupportTests` ×2, `P796VariedLoadoutTests` ×2,
`P814GunnerTests`, `P704TechLoadoutTests`, `P999CivStrategyTests`, `P1000CivProfileTests`) all
**passed** their assertions; every one is ledgered as a timing-only exceedance
(`docs/TEST_FLAKES.md:116-120, 196-201, 1677, 1935, 3014`). No `TEST_FLAKES.md` edit: the brief
scopes edits to the items' code, tests and report.

## Ended

- Ended: 2026-12-13T12:37:35-05:00 (from `date -Iseconds`) — ≈55 min of the 2 h cap.
- Working tree left as-is (no commits, no pushes, no stash). `git status`: modified
  `src/Allegiance.ClientCore.Game/Flight/FlightInput.cs`,
  `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs`,
  `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs`; new
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1143AutopilotParityTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1143CloakAutopilotLiveTests.cs`, plus this report
  and the brief. No Rust server / `tools/rs-*` / golden / fixture / wire-format / config-default
  file touched; no new dependency; evidence kept in gitignored `.scratch/`.
