# P1146_REPORT.md — autopilot disengage: throttle-key / preset / match-speed presses count even when the value does not move

- Started: 2026-12-15T08:35:00-05:00
- Base: `af3657701` "fix(parity): P1145 autopilot throttle-axis disengage, order-buoy release,
  mid-game joiner auto-donate default" (origin/master)
- Lane: hermes, worktree `/home/domingo/wt-p1146`, branch `hermes/p1146`
- Scope: client flight input only (desktop `Allegiance.ClientCore.Game`, browser
  `Allegiance.ClientCore.Game.Browser`, shared `Flight/FlightInput.cs`), tests, parity notes,
  GLOSSARY. Rust frozen and untouched; no server/sim change. No commits, pushes or `git stash` —
  the changes stay in the working tree.

## Brief items

| item | done / not done | actual run evidence |
|------|-----------------|---------------------|
| 1. Replace the value comparison with a per-frame "a throttle writer fired" flag (OR-ed with the analogue take-over edge); keep or replace `FlightInput.ThrottleAxisChanged` | **done** | `FlightInput.ThrottleAxisChanged` is REPLACED by the pure `FlightInput.ThrottleChange(ThrottleWriter writers, bool analogTookOver)` over a new `[Flags] enum FlightInput.ThrottleWriter { None, Step, Preset, MatchSpeed }` (`src/Allegiance.ClientCore.Game/Flight/FlightInput.cs:303-355`). Both heads OR their bit in at every writer site and fold the set through `ThrottleChange` at the disengage check. The old value-compare rule fails the new tests: with the helper forced to the old behaviour (`=> analogTookOver;`) the P1146 file reports **Failed: 14, Passed: 17** (the preset-at-value ×4, saturated step ×2, held match speed, held preset, pad-step-at-full ×2 and the four writer-combination rows); restored → **60/60** (P1146 + P1143 together) green. |
| 2. Desktop writer sites: `ApplyThrottleKeys`, wheel, MatchSpeed, pad shoulder, touch steps | **done** | `Game1.FlightInput.cs:965` / `:971` (Up/Down step), `:997` (preset LEVEL), `:1727` / `:1735` (wheel steps), `:1755` (match speed LEVEL), `:1677` and `:2199` (per-frame reset/consume), `:2196` (fold); `Game1.GamePadFlight.cs:118` / `:124` (RB/LB shoulder), `Game1.Touch.cs:176` / `:182` (touch up/down). |
| 3. Browser writer sites: `Game1.Flight.cs` Up/Down/Zero/Full, `Game1.KeyboardActions.cs` MatchSpeed/33/66 | **done** | browser `Game1.Flight.cs:409` (reset), `:413` / `:418` (Up/Down), `:426` (Zero/Full LEVEL), `:465` (fold), `:467` (clear); `Game1.KeyboardActions.cs:51` (match speed LEVEL), `:58` (33/66 LEVEL). |
| 4. Level semantics: presets/MatchSpeed count every HELD frame, Up/Down count the frames the port actually steps, writes unchanged | **done** | The preset WRITE stays press-edge (the `!_thZeroWasDown` / `Edge(...)` blocks are untouched); the flag is a plain `if (thZero || th33 || th66 || thFull)` / `ActionDown(keys, ...)` level check (`Game1.FlightInput.cs:997`, browser `Game1.Flight.cs:426`, `Game1.KeyboardActions.cs:58`). Up/Down/wheel/pad/touch set `Step` only inside the branch that actually steps — no rate limiter was added (native's `bHandleThrottle` / wheel delay, `WinTrek.cpp:8180`, `:8246-8253`, remain unported by design). `P1146AutopilotThrottleWriterTests.Held_preset_keeps_disengaging_on_every_frame_held` and `...MatchSpeed_held_with_an_equal_value_disengages_every_frame` pin the level rows; `Held_shoulder_without_a_step_fires_no_writer` pins the step-frame rule. |
| 5. Not writers: autopilot plan throttle, hangar/launch/training/pane resets, composing-chat frames | **done** | New source-guard test `Only_the_pilot_writer_sites_touch_the_throttle_writer_set` asserts `_throttleWriters` exists in exactly five source files (the field + the writer sites) and nowhere else; `Reset_and_proof_paths_write_the_axis_without_a_writer_flag` (theory, 7 files) pins `Game1.Hangar.cs`, `Game1.Panes.cs`, `Game1.Training.cs`, `Game1.LoadoutV2Input.cs`, `Game1.AutoProof.cs`, `Game1.FlightProof.cs`, `Game1.ChatSubjectProof.cs` writing `_throttle =` with no writer flag. The composing gate is native's flight-focus removal (`WinTrek.cpp:9441-9445` `SetFocus(false)`): desktop writers sit inside `if (!composing)`, browser writers read the already-neutral `keys` sample (`Game1.Flight.cs:376`). |
| 6. Tests | **done** | `tests/Allegiance.ClientCore.MonoGame.Tests/P1146AutopilotThrottleWriterTests.cs` (31 cases): Full at full, Zero at -1, Up at +1 (and Down at -1), MatchSpeed held with an equal value ×5 frames, preset held ×5 frames, resting axis ×4 values, analogue take-over, the writer matrix, the two source guards, and four host-level rows driving the REAL `Game1.ApplyAnalogFlightSources` pad fold on a headless `Game1` (P1118 harness) — RB at +1 / LB at -1 saturate yet fire `Step`, a held shoulder with no new edge fires nothing, a resting pad axis fires nothing. `P1143AutopilotParityTests` updated (its `ThrottleAxisChanged_IsTheNativeEdge` theory replaced by `ThrottleChanged_carrier_is_the_native_disengage_input`; the two A-01b rows renamed to writer phrasing). **60/60 ×3 alone** (P1146+P1143), and **60/60** again after restoring the negative run. |
| 7. P1145 parity rows | **done** | `docs/parity/sim-rules-matrix.csv` SIM-0276 note rewritten: the P1145 sentence ("the edge, never the axis value") is corrected to "native never compares the axis value for the keyboard sources" with the writer-LEVEL rule, the new cites and the new evidence names. 17 columns / 864 rows preserved, LF only (`grep -c $'\r'` → 0). `parity-matrix.csv` had no value-compare wording (its P1145 row is the ORDER_CHANGE buoy release) → untouched. GLOSSARY.md Autopilot entry gained the P1146 disengage paragraph. |

## Native sources read (before changing anything)

Corpus `/srv/corpus/Allegiance/src/` (read-only). Native `WinTrek/WinTrek.cpp`:

- `:8253` — `bool bControlsInUse = SenseJoystick(&js, bNoCameraControl, bAllowKeyboardMovement, bUpdateThrottle);`
  the disengage flag is SEEDED with SenseJoystick's return value.
- `:8180` — `static bool bUpdateThrottle = true;` and `:8182-8183` the `delay[]` table; `:8246-8253` refills it
  from `delay[m_iWheelDelay]` and hands it in as `bHandleThrottle` — native's step rate limiter (not ported).
- `:8302-8317` — `if (bControlsInUse) { trekClient.SetAutoPilot(false); SwitchToJoyThrottle(); fAutoPilot = false; … }`.
- `:10866-10868` — `fabs(js->controls.jsValues[c_axisThrottle] − trekClient.fOldJoyThrottle) > g_fJoystickDeadZone`
  → `bThrottleChange = true; joyThrottle = true` (the analogue EDGE, unchanged from P1145).
- `:10881` — `bool newButton6 = m_ptrekInput->IsTrekKeyDown(TK_MatchSpeed, bReadKeyboard);`
- `:10917-10936` — `bHandleThrottle && IsTrekKeyDown(TK_ThrottleUp/Down)` → `trekThrottle ± 0.2` saturating at ±1,
  `joyThrottle = false`, `bThrottleChange = true`, `bHandleThrottle = false`.
- `:10939-10961` — `IsTrekKeyDown(TK_ThrottleZero/33/66/Full)` else-if chain; each sets `trekThrottle` to
  −1 / −0.3 / 0.3 / 1 and `bThrottleChange = true` on EVERY sampled frame the key is down (no value test).
- `:10968-10975` — `if (newButton6) { pmodel = GetCurrentTarget(); if (pmodel) { trekThrottle = GetThrottle(pmodel);
  joyThrottle = false; bThrottleChange = true; } }` (LEVEL, every frame held with a target).
- `:11015` — `return bThrottleChange;` (the only return of `SenseJoystick`).
- `:9441-9445` — `case TK_StartChat: { m_pconsoleImage->StartChat(); m_ptrekInput->SetFocus(false); }` — flight
  focus (and therefore every `bReadKeyboard` key) is removed while composing.
- `:8254-8276`, `:8279-8280` — the `oldButtonsM != buttonsM` / `js.button1..button6` disengage sources (P1143,
  unchanged).

## Findings

### Native behaviour vs the port

**Native:** while `fAutoPilot`, `bControlsInUse` starts as SenseJoystick's `bThrottleChange` return
(`WinTrek.cpp:8253` ← `:11015`) and the disengage follows in the same frame (`:8302-8317`). `bThrottleChange` is
set UNCONDITIONALLY in each keyboard branch: the Up/Down steps (`:10923-10935`), the four presets
(`:10942-10961`) and the held TK_MatchSpeed key (`:10973`). Only the analogue stick's take-over is an edge
(`:10866-10868`). So pressing Full when already at full, Zero when already stopped, Up when already at +1, or
holding MatchSpeed at the value the axis already has are all a throttle change in native — and all disengage.

**Port gap (P1145 follow-up):** P1145 derived the flag by comparing the axis before/after the frame's writers
(`ThrottleAxisChanged(previous, current) = analogTookOver || current != previous`). That is right for the analogue
edge but wrong for the keyboard sources: a preset that writes the value the axis already holds, a saturated step
and a held MatchSpeed at an equal value produce `current == previous` and therefore no disengage. A secondary
consequence: the port's preset/MatchSpeed sources were also EDGE-only for the disengage flag, while native counts
every held frame.

**Classification: native design.** The unconditional `bThrottleChange = true` in each branch is deliberate (Spunky
#76/#282; the rate limiter is the only gate), and `SetAutoPilot(false)` follows from any pilot throttle change.
The port's value comparison was the deviation.

### Fix

- `src/Allegiance.ClientCore.Game/Flight/FlightInput.cs`
  - `[Flags] enum FlightInput.ThrottleWriter { None = 0, Step = 1, Preset = 2, MatchSpeed = 4 }` (`:303-339`) —
    one bit per native writer source, with the native cites and the level/edge notes.
  - `FlightInput.ThrottleChange(ThrottleWriter writers, bool analogTookOver = false)` (`:354-355`) —
    `writers != None || analogTookOver`: the pure form of native's `bThrottleChange`. **It never looks at the axis
    value** — that is the whole point of the fix.
  - `FlightInput.ThrottleAxisChanged` REMOVED (its only remaining purpose was the value compare). Doc blocks of
    `FlightInputState.ThrottleChanged` and `DisengagesAutopilot` rewritten for the writer rule.
- Desktop (`src/Allegiance.ClientCore.Game`)
  - `Game1.GamePadFlight.cs:34-48` — the shared per-frame `_throttleWriters` field (this partial is compiled into
    both heads), cleared once per frame by each host.
  - `Game1.FlightInput.cs:1677` clears it before the frame's writers; `ApplyThrottleKeys` sets `Step` on the Up/Down
    edges (`:965`, `:971`) and `Preset` level on any held preset (`:997`, inside the `!composing` gate); the wheel
    loops set `Step` on each applied detent (`:1727`, `:1735`); MatchSpeed sets `MatchSpeed` every held frame with a
    resolvable target (`:1755`); the disengage check is
    `input = input with { ThrottleChanged = FlightInput.ThrottleChange(_throttleWriters, joystickThrottleMoved || _analogThrottleMoved) }`
    (`:2196-2201`), still gated by `!composing && !SpectatorCameraActive && !CommandCameraActive`.
  - `Game1.GamePadFlight.cs:118` / `:124` (pad RB/LB) and `Game1.Touch.cs:176` / `:182` (touch up/down) set `Step`.
  - The USB joystick keeps its own `JoystickFlightResult.ThrottleMoved` edge (`Game1.FlightInput.cs:1909`,
    `:1940`, folded at `:2197`), and the pad/touch/VR latches keep `_analogThrottleMoved`
    (`Game1.GamePadFlight.cs:86`, `Game1.Touch.cs:130`, `Game1.VrInput.cs:136`) — the P1145 analogue path is
    untouched.
- Browser (`src/Allegiance.ClientCore.Game.Browser`)
  - `Game1.Flight.cs:409` clear; `:413` / `:418` Up/Down `Step`; `:426` Zero/Full `Preset` level while `ActionDown`
    (the write stays `Edge(...)`); `:465` fold with `_analogThrottleMoved`; `:467` clear.
  - `Game1.KeyboardActions.cs:51` MatchSpeed level; `:58` Throttle33/66 level (writes unchanged, still `Edge`).
- The autopilot plan's own throttle (`TryGetAutopilotControls` → `apControls`) still never touches the flag, and
  the hangar/launch/training/pane/loadout/proof resets to `FlightInput.DefaultThrottle` were not modified (guarded
  by the new source-scan test).
- No flag, preset, tuning value or server/sim code was touched; the throttle WRITE behaviour is byte-identical to
  the base tree (only the disengage flag changed).

### Tests

`tests/Allegiance.ClientCore.MonoGame.Tests/P1146AutopilotThrottleWriterTests.cs` — 31 cases:
the pure writer matrix (7 rows); Full/Zero/33/66 pressed at the value already held (4 rows, each asserting the axis
value does NOT move); Up at +1 / Down at -1 (2); MatchSpeed held at an equal value over 5 frames; preset held over
5 frames; resting axis at 4 values; the two source guards (writer-file set; the 7 reset/proof files); and 4
host-level rows through the production `ApplyAnalogFlightSources` pad fold (headless `Game1`, the P1118 harness):
RB at +1, LB at -1, held shoulder without a new edge, resting pad axis.

`tests/Allegiance.ClientCore.MonoGame.Tests/P1143AutopilotParityTests.cs` — the removed-API theory
(`ThrottleAxisChanged_IsTheNativeEdge`) is replaced by `ThrottleChanged_carrier_is_the_native_disengage_input`, and
the two A-01b theory rows are renamed to the writer phrasing.

## Verification

All .NET runs waited on `/tmp/allegiance-test-tiers.lock` (`flock`) with
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`; `TMPDIR` stayed outside the worktree
(`/home/domingo/.hermes/cache/scratch`, the `PlayerBundlePathsTests` rule). Build/test scratch is `.scratch/`
inside the worktree (git-ignored); raw logs are copied to `~/allegiance-evidence/P1146/`.

- **Build:** `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` → **Build succeeded, 0 Warning(s), 0 Error(s)**
  (1 m 10 s).
- **tools/build-tools.sh:** **all 220 tool projects built**, exit 0, every project `0 Warning(s) / 0 Error(s)`.
- **AOT publish:** not required (no `src/Allegiance.Server` / `src/Allegiance.Core` change).
- **Item tests (3× alone, `--no-build`):** `P1146AutopilotThrottleWriterTests` + `P1143AutopilotParityTests` →
  **60/60, 60/60, 60/60** (68 / 80 / 79 ms). Negative run (writer set ignored = the pre-P1146 value compare) →
  **Failed 14, Passed 17**; restored → **60/60**.
- **Fast tier (ONE sweep, `tools/run-tests.sh --tier fast`):** **17,958 tests, 638.9 s, FAIL** (17,947 passed /
  4 failed / 7 not executed, plus 2 + 17 quarantine green) — Fast infrastructure checks PASS; all project runs
  green except three ledgered families:
  - `Allegiance.ClientCore.MonoGame.Tests` 7,180 passed / 2 failed / 4 not executed — `P1091HudOverlapTests.
    Painted_mount_rows_and_entity_readouts_are_distinct` 1920 Classic **and** Modern; isolated **3/3 FAILED** with
    the long-ledgered hashes (`C100F69A43C7A4E8` / `1093B39B5B9BA161` instead of `DEAF3D5912741439` /
    `28FB84F3BD41A188`) — this host's software-GL rasterisation, and P1146 touches no HUD/renderer.
  - `Allegiance.Core.Tests` 7,049 passed / 2 failed / 3 not executed — `NpcWingmanRangeMaintenanceLiveTests.
    Wingman_throttle_responds_to_target_closing_speed` (passed in all three isolated runs) and `AsteroidMinedLiveTests.
    No_broadcast_fires_once_miner_hits_capacity` (expected 1, got 2; isolated **pass / fail / pass**, the same
    signature already ledgered in several earlier entries of `docs/TEST_FLAKES.md`). Both are pre-existing
    server/sim families; this task changes no server code.
  - `Allegiance.ClientCore.Tests` 2,693, `Allegiance.ClientCore.Browser.Tests` 69,
    `Allegiance.ClientCore.Game.Browser.Tests` 567, `Allegiance.Lobby.Tests` 332, `Allegiance.Update.Tests` 55,
    quarantine 2 + 17 — all green.
  - Four passing cases exceeded the calibrated 10 s limit (SC2 civ 25 16.5 s, P796 civ 35 17.0 s, P814b 21.2 s,
    P1000 civ 3 16.2 s) — the known heavy-fixture families in `docs/TEST_FLAKES.md`.
- **Showcase 5×** (`P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds` +
  `P924_swapped_showcase_never_parks_with_target_for_five_seconds`, artwork env from `local.env`):
  **2/5 batches fully green** — 9 m 37 s and 6 m 57 s green; the three SLOWEST batches (11 m 38 s, 10 m 42 s,
  12 m 57 s, host load 13.9-30.6 on the shared box) each failed the same `P924_swapped_…` assertion
  "Most showcase ships must reach their objectives" (`reached.Count >= 24` of 30 within the fixed 480 s window,
  `P700ShowcaseLiveTests.cs:135`), i.e. the scenario ran out of wall-clock window rather than parking or trapping.
  **Isolated 3× alone: pass / pass / pass** (3 m 26 s / 3 m 30 s / 5 m 36 s — it breaks out early at ~3.5 min when
  unloaded), the same load-sensitive signature the P1141/P1145 entries record for this family. The test drives the
  server sim + `BotManager` only (no `Game1`, no client flight input), so nothing in this diff can reach it.
- **Docs/scorecard:** `python3 scripts/parity-scorecard.py` → exit 0; `python3 tools/check-glossary-links.py` →
  "GLOSSARY.md link check OK (2006 distinct paths checked)"; `sim-rules-matrix.csv` parses with 17 columns / 864
  rows and 0 CR bytes (LF kept).
- **Raw logs** (outside the repo, lane-rules evidence size): `~/allegiance-evidence/P1146/` — `build.log`,
  `build-tools.log`, `fast-tier.log` + per-project TRX/`.log` from `TestResults/tiers-20261215T135540.617343Z/`,
  `p1146-run1..3.log`, `p1146-old.log`, `p1146-green-after-restore.log`, `iso-core-1..3.log`,
  `iso-p1091-1..3.log`, `showcase-1..5.log`, `showcase-iso-1..3.log`.

## Unfinished / notes

- Nothing in the brief is open. The ONLY skip is the AOT publish, which the lane rules require only when
  `src/Allegiance.Server` or `src/Allegiance.Core` changed (neither did).

## Files changed

- `src/Allegiance.ClientCore.Game/Flight/FlightInput.cs`
- `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs`
- `src/Allegiance.ClientCore.Game/Game1.GamePadFlight.cs`
- `src/Allegiance.ClientCore.Game/Game1.Touch.cs`
- `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs`
- `src/Allegiance.ClientCore.Game.Browser/Game1.KeyboardActions.cs`
- `tests/Allegiance.ClientCore.MonoGame.Tests/P1146AutopilotThrottleWriterTests.cs` (new)
- `tests/Allegiance.ClientCore.MonoGame.Tests/P1143AutopilotParityTests.cs`
- `docs/parity/sim-rules-matrix.csv` (SIM-0276 note)
- `GLOSSARY.md` (Autopilot entry)
- `docs/TEST_FLAKES.md` (P1146 sweep/showcase observations)
- `P1146_REPORT.md` (this file)

Not touched: `src/Allegiance.Server.Rust`, `tests/Allegiance.Server.Rust.Tests`, `tools/rs-*`,
`docs/plans/rust-server`, any server or sim code, any HUD renderer, any flag/preset default.
