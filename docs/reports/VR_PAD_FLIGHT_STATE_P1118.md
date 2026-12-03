# P1118 — VR controllers and a gamepad share one flight controller (double update per frame)

Date: 2026-12-01
Repo: worktree `wt-p1118` of AllegianceCore (branch `hermes/p1118`, base `3832a38d9` — master with P1115 and P1117).
Changes are left in the working tree; nothing committed, nothing pushed.
Corpus on this lane: artwork `/srv/corpus/Artwork`, native source `/srv/corpus/Allegiance/src` (`local.env`).

Clock: 12:11 → 13:31 (1 h 20 min, inside the 2-hour cap). Scratch under `.scratch/` (NuGet cache,
`XDG_CONFIG_HOME`), deleted at hand-off; evidence logs in `~/allegiance-evidence/P1118/`.

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 1 | Reproduce in a fast-tier test (pad + tracked controllers in the same frames; before numbers reported) | done | §1: `P1118FlightSourceTests`, 13 tests; the pre-fix numbers below come from driving the real composition. Before: pad stick held at 0.50 with the VR throttle ramping → `[0.05, 0.15, …]` vs VR alone `[-1.00, 0.15, …]`; pad at 1.00 with tracked-but-resting controllers → `[-1.00, 0.00, 0.00, 0.00]` instead of `[-1.00, 1.00, 1.00, 1.00]` | 25 min |
| 2 | Fix — one flight state per analog source (choice a); justify; state the throttle hand-off | done | §2/§3: `_vrFlight` (a second `JoystickFlightController`), `FlightThrottleArbiter`, `Game1.ApplyAnalogFlightSources`; hand-off pinned by tests | 20 min |
| 3 | No behaviour change elsewhere (pad-only, touch-only, keyboard-only, VR-only pinned; existing gamepad/touch/P1115 tests green unchanged) | done | §4: 633 cases (the `P1115/Vr/GamePad/Touch/Joystick/FlightInput` slice incl. all 22 P1115 tests, plus the new class) green 3× alone on the final source; browser `P1053`/`Flight*` 38 cases green 3× unchanged | 10 min |
| 4 | Browser head `Game1.Flight.cs:325` unaffected | done | §5: the browser head compiles only the shared pad fold; it has no VR sink and no `ApplyVrFlight`, and its suite is green 3× | 5 min |

Gate: §6.

## 1. The bug, reproduced

`Game1` owns one `JoystickFlightController` (`_gamePadFlight`, `Game1.cs:1214`). Its per-frame state is native's
throttle latch (`_oldJoyThrottle`, `_joyThrottleEngaged`, `_seenFirstSample`;
`Flight/JoystickFlightController.cs:160-271`; native `WinTrek/WinTrek.cpp:10855-10882`). Three call sites updated it
with different axis sets: `ApplyGamePadFlight` (`Game1.GamePadFlight.cs:30`), `ApplyTouchFlight`
(`Game1.Touch.cs:123`) and `ApplyVrFlight` (`Game1.VrInput.cs:88`). Pad and touch are exclusive
(`Game1.FlightInput.cs:2191-2198`) but the VR call ran after them unconditionally (`:2204-2205`), so with a pad
connected and controllers tracked, one latch saw the pad's axes and then the VR axes every frame: each source's
baseline (`fOldJoyThrottle`) and take-over test were taken against the *other* source's throttle value.

The reproduction drives the **real** composition (`Game1.ApplyAnalogFlightSources`: pad fold, then the VR fold, in
production order) on a headless `Game1` with a synthetic connected pad and a real `VrFrameSinkHost` whose sink
carries `VrControllerState`. Pre-fix numbers (recorded before the fix; kept in
`~/allegiance-evidence/P1118/probe.txt`):

| Scenario (both sources in every frame) | Pre-fix pad+VR | VR alone / pad alone |
|---|---|---|
| VR throttle ramps 0.05 → 0.95, pad stick idle (0) | `[-1.00, 0.15, 0.25, 0.35, 0.45, 0.55, 0.65, 0.75, 0.85, 0.95]` | same — this case happened to agree |
| Same ramp, pad stick held at 0.50 | `[0.05, 0.15, 0.25, 0.35, 0.45, 0.55, 0.65, 0.75, 0.85, 0.95]` | `[-1.00, 0.15, 0.25, …]` — the pad's 0.50 became the VR latch's baseline, so the VR seized the throttle a frame early |
| Pad stick 0 → 1.0 held, controllers tracked but at rest | `[-1.00, 0.00, 0.00, 0.00]` | `[-1.00, 1.00, 1.00, 1.00]` — the VR's resting latch carried 0 and killed the pad's throttle |
| Hand-off pad → controllers → pad (9 frames) | `[-1.00, 0.00, 0.00, 0.40, 0.40, 1.00, 1.00, 0.40, 0.80]` | frame 2 lost to the resting VR latch; frame 8 jumped to the VR's stale 0.40 while the pad was held at 1.0 |

So the symptom the brief describes is exact: the throttle **jumps** (a resting tracked controller forces 0), it
**chatters** relative to the source the player is using, and a stale latched value can reappear after a switch.

## 2. The fix — choice (a), a second controller for VR

**Chosen: (a) a second `JoystickFlightController` for VR** (`_vrFlight`, `Game1.VrInput.cs`), not (b) skipping the
pad/touch analog path while controllers are tracked.

Why (a):

* **It is the port's existing rule for a second device.** `Game1.cs:1209-1213` already gives the Bluetooth pad its
  own controller "separate instance so the USB joystick and a pad never contend on the same throttle-latch state";
  the VR controller is a third device and gets the same treatment. No new concept, and native's dead zone, rescale
  and latch (`WinTrek.cpp:10783-10789`, `:10855-10882`) stay in exactly one implementation.
* **(b) would kill the pad exactly where the brief says the problem is real.** "Desktop VR with a pad on the desk"
  and "hand-held pads next to a Quest" are cases where the pad is the device being flown while the controllers are
  merely *tracked*; skipping the pad's sticks whenever a controller is tracked would take the pad's throttle and
  turn axes away from the player who is holding it. (a) keeps the pad flying and only arbitrates the one shared
  resource, the throttle latch.
* **(a) also fixes the touch+VR double update**, which is real on the Android/Quest panel head: P1113 makes
  `TouchAvailable()` true there, so on a Quest with no pad `ApplyTouchFlight` and `ApplyVrFlight` both fed the one
  latch. (b) would have had to drop touch as well.
* It keeps the P1115 precedence untouched: VR wins the turn axes over the pad's sticks when its stick is past the
  dead zone, the pad's buttons still OR in, and every source still skips a composing frame.

No instance is updated twice per frame: `_joystickFlight` (USB joystick), `_gamePadFlight` (pad/touch) and
`_vrFlight` (XR controllers) each get exactly one `Update` per frame from their own source.

**Throttle arbitration.** Two live latches still have to pick one value. Native has one device, so its ownership is
one flag: `trekClient.joyThrottle` is set when the stick moves past the dead zone (`WinTrek.cpp:10866-10869`) and
cleared when a keyboard throttle command takes over (`:10923-10960`). With two analog devices the same rule
generalises to **the source the player moved last owns the throttle**: `FlightThrottleArbiter`
(`Flight/FlightThrottleArbiter.cs`) takes the throttle on the native take-over edge (the new
`JoystickFlightResult.ThrottleMoved`, the latch's own test at `:10866-10869`; a first sample never counts,
`:10860-10864`) and a source that has flown before can take it back by moving its axis more than the dead zone away
from the position it was left at when the other source took over (the arbiter anchors the losing stick there). The
second test is deliberately not a frame-to-frame delta: a gentle push must reclaim the throttle the same way at 60
and 144 Hz. Only the owner's latched value is folded into `ControlData.Throttle`; the other latch keeps running (so
it stays live and correct) but cannot impose its value. A source that disappears (`Sync`) hands the throttle to the
other present source, or to the keyboard/P445 axis when none is left.

## 3. What happens to the throttle on a mid-flight switch

* **Pad → controllers:** the controllers' first sample is only their latch baseline, so the throttle keeps the
  pad's live value until the player actually moves a stick; the first movement hands ownership to the VR latch. No
  jump.
* **Controllers → pad:** when the controllers stop tracking, the VR latch is reset on that same frame
  (`SyncVrFlightSource`, before the pad folds) and the arbiter hands ownership to the pad, which carries its own
  live stick value. The pad does not inherit the VR value and the keyboard does not take a frame.
* **Controllers set down and picked up again while the pad is in use:** the VR latch restarts from a baseline; its
  previous (stale) latched value cannot jump in.
* **Pad unplugged / touch gone:** ownership falls to the VR latch if it is tracked, otherwise to the keyboard
  throttle axis — never to the latch of a device that is no longer there.

Pinned by `ThrottleHandsOffBetweenPadAndControllers_WithoutAStaleJump` (`[-1, 1, 1, 0.4, 0.4, 1, 1, 1, 0.8]`) and
`TheSourceThatMovedLastOwnsTheThrottle` (the pad can take the throttle back by moving again).

## 4. No behaviour change elsewhere

* **Pad-only** (no VR sink): the same `_gamePadFlight` instance, one `Update` per frame, and the owner is `Pad` from
  the first throttle movement — i.e. exactly the frames where the old code had a non-null override. Gating on
  ownership is therefore a no-op. `PadOnly_PinnedSequence` pins the latch sequence and the native dead-zone/rescale
  numbers (−0.5556 for a 0.6 stick, 0 inside ±0.1).
* **Touch-only:** same latch instance (`_gamePadFlight`) and the same `NotePad`/ownership rule as the pad, so the
  touch fold is unchanged (`Composing_StillSkipsEveryAnalogSource` also pins the pre-existing "skipped composer
  frame leaves no baseline" behaviour).
* **VR-only:** the VR now feeds its own instance; with no pad and no touch it received only VR axes before too, so
  the frames are identical. `VrOnly_PinnedSequence` pins the latch sequence, the turn-axis signs and the
  fire/strafe state bits.
* **Keyboard-only / no sources:** `KeyboardOnly_IsUntouchedWithNoSources` pins that the command comes back
  byte-identical with no sink and with an untracked controller.
* **Turn-axis precedence** (P1115): VR inside its dead zone leaves the pad's stick flying; past it the controllers
  win (`TurnAxes_PrecedenceIsUnchanged`).
* **Existing tests unchanged and green:** all 22 `P1115VrControllerTests` and the whole
  `P1115|Vr|GamePad|Touch|Joystick|FlightInput` slice — 622 passed / 1 pre-existing skip, 3× alone.

## 5. Browser head

`src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs:325` calls `ApplyGamePadFlight(command)` with its own
`_browserPad`. That head compiles the shared `Game1.GamePadFlight.cs` but **not** `Game1.VrInput.cs` /
`Game1.FlightInput.cs`, so it has no `_vrHost`, no `ApplyVrFlight` and no VR call site: the pad fold is the only
analog source there, the arbiter's owner becomes `Pad` exactly when the pad's own latch engages, and the throttle
result is identical. The arbiter is created on first use, so the headless `Game1` the browser tests build without
running field initialisers still gets one. Verified: `P1053GamepadTests` + `Flight*` in
`tests/Allegiance.ClientCore.Game.Browser.Tests` — 38 passed, 3× alone, with the test file untouched. (While
developing, a same-named second overload of `ApplyGamePadFlight` made P1053's `GetMethod` ambiguous; the fold was
renamed `ApplyGamePadFold` so the existing test keeps resolving the one entry point — that is the only reason the
name differs.)

## 6. Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` (Debug), `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` | **0 warnings, 0 errors** (final source) |
| `dotnet build AllegianceCore.slnx -c Release` (same flags, after the last source change) | **0 warnings, 0 errors** |
| `tools/build-tools.sh` (with the lane's MSBuild flags) | **162/162 tool projects built**, 0 warnings 0 errors (final pass; two earlier passes hit transient MSBuild contention — `hud12/hud13-proof`, then `font1c-proof`, each built alone 3/3 and 2/2 with 0/0; §6 note) |
| `P1118FlightSourceTests` alone | **13/13**, 3× |
| Affected slice `P1115|Vr|GamePad|Touch|Joystick|FlightInput` + the new class (combined filter), final source | **633 passed, 1 pre-existing skip**, 3× |
| Browser `P1053GamepadTests` + `Flight*` (Game.Browser.Tests), final source | **38/38**, 3× (existing test file untouched) |
| `tools/run-tests.sh --tier fast --no-build` (post-build, final source) | **16,911 tests, 600.0 s — 3 failed, 7 not executed**, 9/9 infrastructure checks pass, 7 over-limit executions (host load). The failures are outside this change: §6.1 |

The runner builds with plain `dotnet build` (`runner.py:240`, no lane flags), so the
solution was built first with `--disable-build-servers -nodeReuse:false
-p:UseSharedCompilation=false` and the tier was run with `--no-build` (lane rule
2026-11-09). Results: `TestResults/tiers-20261201T181600.684205Z/` (git-excluded,
deleted at hand-off); tool log `~/allegiance-evidence/P1118/build-tools.log`.

### 6.1 Failures outside this change

* `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(1920, Classic and Modern)` — the
  ledgered software-GL rasterisation signature from this host, exactly: observed
  `RGBA 1920 Classic C100F69A43C7A4E8…` / `Modern 1093B39B5B9BA161…` instead of
  `DEAF3D5912741439…` / `28FB84F3BD41A188…` (`docs/TEST_FLAKES.md:67`). No HUD or rendering file was touched.
* `LiveRipcordTests.Station_anchor_reaching_zero_relocates_to_launch_shape_and_clears` — a Core sim test
  (untouched by this change) that failed once in the loaded sweep and passed **3/3 alone** (0.40 / 0.43 / 0.42 s):
  registered in `docs/TEST_FLAKES.md` as a new load observation in the existing `LiveRipcordTests` family.
* The 7 over-limit ("SLOW FAST") executions (SC2Nanite 19.7 s, P814b 20.0 s, P999 20.2 s, P750 18.5 s, P1000
  17.3 s, P796 13.6 s, P832b 12.1 s) are the host's usual loaded-sweep timing; all passed.

No assertion, timeout, calibration, quarantine or filter was changed.

## 7. Files

New: `src/Allegiance.ClientCore.Game/Flight/FlightThrottleArbiter.cs`,
`src/Allegiance.ClientCore.Game/Game1.FlightSources.cs`,
`tests/Allegiance.ClientCore.MonoGame.Tests/P1118FlightSourceTests.cs`.

Changed: `Flight/JoystickFlightController.cs` (`JoystickFlightResult.ThrottleMoved`; latch math untouched),
`Game1.GamePadFlight.cs` (the fold split out as `ApplyGamePadFold`, arbiter note/gate), `Game1.Touch.cs` (same note/
gate on the shared latch), `Game1.VrInput.cs` (`_vrFlight`, `VrFlightTracked`, `SyncVrFlightSource`, arbiter),
`Game1.FlightInput.cs` (the composition call), `GLOSSARY.md` §16, `docs/TEST_FLAKES.md` (P1118 entry).

### Notes

* Bug found while developing: a same-named second overload of `ApplyGamePadFlight` made the existing browser test
  (`P1053GamepadTests`, which resolves the method by name) ambiguous, and a `readonly` field initialiser does not run
  for the headless `Game1` those tests build. Fixed by naming the fold `ApplyGamePadFold` and creating the arbiter on
  first use — the existing tests are unchanged.
* Time: 12:11 → 13:31 (1 h 20 min), inside the cap. The gate's bulk is `tools/build-tools.sh` (~10 minutes per pass on
  this host, three passes needed after two transient MSBuild-contention losses) and the ten-minute fast tier.

