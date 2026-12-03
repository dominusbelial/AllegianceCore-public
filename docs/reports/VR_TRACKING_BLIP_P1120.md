# P1120 — a brief VR tracking loss must not take the throttle away

Date: 2026-12-02
Repo: worktree `wt-p1120` of AllegianceCore (branch `hermes/p1120`, base `10ca338ab` = master P1119 plus the P1118 WIP
commit). Changes are left in the working tree; nothing committed, nothing pushed.
Corpus on this lane: artwork `/srv/corpus/Artwork`, native source `/srv/corpus/Allegiance/src` (`local.env`).

Clock: 17:48 → 18:24 (36 min, inside the 1.5-hour cap; the readings below are the `date` output at each step boundary).
Scratch under `.scratch/` (NuGet cache, `XDG_CONFIG_HOME`, tier log), deleted at hand-off; `TMPDIR` for the tier run
outside the worktree.

## Brief items

| # | Item | Status | Evidence | Start → end |
|---|---|---|---|---|
| 1 | Pin the blip as a fast-tier test (VR-only 1-frame and few-frame loss, plus an idle connected pad); pre-fix numbers recorded | `done` | §1: `BriefTrackingLoss_KeepsTheThrottle`, 4 cases; pre-fix run `Failed: 4, Passed: 13` of the class, actual `-1, 0.8, 0.8, -1, -1, -1, -1` (exactly the brief's regression) | 17:48 → 17:53 |
| 2 | Fix: a tracking loss alone must not take the throttle away or reset the latch's engagement; justify the long-loss decision | `done` | §2/§3: `VrFlightPresent` + device-scoped latch reset, arbiter `Sync` keeps the VR owner unless a pad/touch latch is actually flying; post-fix `-1, 0.8, 0.8, -1, 0.8, 0.8, 0.8`; Debug build 0/0 at 17:55 | 17:53 → 17:56 |
| 3 | No behaviour change elsewhere; every existing assertion unchanged | `done` | §4: whole class 17/17 (13 old cases untouched), affected slice 637 passed / 1 pre-existing skip ×3, browser pad suite 38/38 ×3, fast tier §5; no assertion edited | 17:56 → 18:23 |

## 1. The regression, pinned

New test `BriefTrackingLoss_KeepsTheThrottle` in
`tests/Allegiance.ClientCore.MonoGame.Tests/P1118FlightSourceTests.cs` drives the real composition
(`Game1.ApplyAnalogFlightSources`) on the P1118 rig (`NewRig(vr: true)`, `Step`, `Vr`) — VR controllers only, stick at
0 for one frame and then held at 0.8, then tracking lost for 1 or 3 frames and back:

| Case | Pre-fix actual | Expected / post-fix |
|---|---|---|
| VR only, 1 lost frame | `-1, 0.8, 0.8, -1, -1, -1, -1` | `-1, 0.8, 0.8, -1, 0.8, 0.8, 0.8` |
| VR only, 3 lost frames | `-1, 0.8, 0.8, -1, -1, -1, -1, -1, -1` | `-1, 0.8, 0.8, -1, -1, -1, 0.8, 0.8, 0.8` |
| Pad connected, idle (never moved its throttle), 1 lost frame | `-1, 0.8, 0.8, -1, -1, -1, -1` | `-1, 0.8, 0.8, -1, 0.8, 0.8, 0.8` |
| Same, 3 lost frames | `-1, 0.8, 0.8, -1, -1, -1, -1, -1, -1` | `-1, 0.8, 0.8, -1, -1, -1, 0.8, 0.8, 0.8` |

Run before the fix (`dotnet test --filter FullyQualifiedName~P1118FlightSourceTests`, 54 ms):
`Failed: 4, Passed: 13, Skipped: 0, Total: 17` — the brief's `-1, 0.8, 0.8, -1, -1, -1, -1` reproduced exactly, and
the throttle stays on the keyboard axis for every frame after the blip.

Cause, in code:

* `SyncVrFlightSource` (`Game1.VrInput.cs:58-64`) reset `_vrFlight` on **every** tracking edge, both the loss and the
  resume.
* `FlightThrottleArbiter.Sync` (`Flight/FlightThrottleArbiter.cs:89-95`) handed ownership to the keyboard (`None`)
  whenever `Owner == Vr && !vrTracked` and no pad was present.
* On return, the reset latch's first sample is only its baseline (`JoystickFlightController.cs:255-260`, native
  `WinTrek.cpp:10858-10864`) so it carries no value, and `VrOwns` is false — and even if the arbiter had kept the VR
  as owner, the stick had not drifted from the anchor (`FlightThrottleArbiter.cs:113-114`), so the VR could never
  reclaim without moving the stick more than the dead zone from the position it was already at.

## 2. The fix — the latch belongs to the device, not to the tracking state

Three small changes, no new concept and no new state machine:

1. **`Game1.VrInput.cs`** — a new `VrFlightPresent` (a frame sink is attached) beside `VrFlightTracked` (that plus a
   valid aim pose, `src/Allegiance.ClientCore.Vr/OpenXrActionSet.cs:207`, `Tracked: aimValid`).
   `SyncVrFlightSource` now resets `_vrFlight` **only** when the device itself goes away or arrives (the P1118
   "a reconnect starts from a clean slate" rule of `JoystickFlightController.Reset`), never on a tracking edge.
2. **`FlightThrottleArbiter`** — `NotePad` also records whether the pad/touch latch holds a live latched throttle
   (`gpr.ThrottleOverride is not null`), and `Sync(padPresent, vrPresent, vrTracked)` keeps the VR as owner when the
   controllers merely stop reporting. It releases the VR only when the VR device is gone, or when the pad/touch latch
   is actually being flown — the P1118 "controllers set down while the pad is in use" hand-off, which stays on the
   first untracked frame with the pad's own live value.
3. **`Game1.FlightSources.cs`** — passes `VrFlightPresent` to `Sync`; the fold order is unchanged.

Ownership therefore still moves only on (a) the native take-over edge (`ThrottleMoved`,
`WinTrek.cpp:10866-10869`), (b) the anchor drift rule (a stick moved past the dead zone from where it was left), or
(c) a source that is really gone (its device disappeared, or the pad/touch panel went away). A tracking loss is none
of those, so it changes nothing: the lost frames show the keyboard value because the VR fold is skipped while
untracked, and on the frame tracking resumes the VR's latched value is folded again.

Native parity: native has one always-present DirectInput device (`engine/dinput.cpp:726-793`), so it has no tracking
concept at all; nothing in `SenseJoystick` clears `joyThrottle` because a sample went missing — only an explicit
keyboard throttle command does (`WinTrek.cpp:10923-10960`, the autopilot/`GetThrottle` path at `:10970-10975`), and
while the latch is engaged `fOldJoyThrottle` simply tracks the live axis (`:10978-10985`). Dropping the latch on a
sampling gap was the port's invention, and it is the bug.

## 3. Long loss: no timeout, deliberately

**Decision: a long loss behaves exactly like a blip** (the VR keeps the latch and its engagement unless another source
is actually flying). Why:

* **Native has no tracking or timeout rule to port.** Every rule in this area needs a native `file:line` (AGENTS.md);
  a "controllers set down for N seconds" threshold would be an invented rule. The native latch is only ever cleared
  by a keyboard throttle command, not by time or a missing sample (`WinTrek.cpp:10923-10960`, `:10978-10985`).
* **A clock threshold reintroduces the exact regression class being fixed.** The bug is an edge that drops the latch
  without the player doing anything; a timeout is such an edge, and it would fire at a different wall-clock moment at
  60 and 144 Hz for the same stick input — the brief's own gentle-push rule forbids frame-rate-dependent throttle
  decisions.
* **The dangerous long case is already covered immediately.** If the player has moved on to the pad/touch device, its
  latch is flying and takes the throttle over on the first untracked frame with its own live value, and the arbiter
  anchors the VR's stick there — so no stale VR value can jump in when the controllers come back
  (`ThrottleHandsOffBetweenPadAndControllers_WithoutAStaleJump`, unchanged and green).
* **If nothing else is flying, resuming at the latch's value is correct.** The throttle axis is absolute, the latch
  re-baselines on the first post-return sample, and the controllers' sticks self-centre, so a real set-down returns at
  the centred value (no thrust); meanwhile the keyboard's own throttle is live during the loss because the VR fold is
  skipped while untracked.

**Known boundary (by design, from P1118's pinned hand-off):** if a pad/touch latch is already *flying* (engaged and
resting at a value of its own), a one-frame VR blip does hand it the throttle on that frame, and the VR reclaims only
by moving its stick past the dead zone from where it was left. That is indistinguishable, within the same frame, from
the real set-down P1118 pins (`ThrottleHandsOffBetweenPadAndControllers_WithoutAStaleJump` expects the pad's live
value on the first untracked frame), and the brief requires that guarantee unchanged. The required case — a pad that
has never moved its throttle — keeps the throttle with the VR (§1).

## 4. No behaviour change elsewhere

* **Existing P1118 assertions: none changed.** The whole class is 17/17 (13 old cases + 4 new). The hand-off,
  "source that moved last", gentle-push, resting-controller, precedence, composing and keyboard-only pins all pass
  untouched. The only source-visible signature change is `NotePad`'s extra `float? latchedOverride` argument, an
  additive parameter at two call sites (pad fold, touch fold).
* **Pad-only:** the pad still owns the throttle from its first movement; `Sync` does nothing when the pad is present
  and no VR sink is attached (`VrFlightPresent` false, `Owner` never `Vr`).
* **Touch-only:** same latch, same offer flag, same fold.
* **VR-only:** `VrOnly_PinnedSequence` unchanged; with no pad the only difference is that a tracking loss no longer
  costs the throttle beyond its own frames.
* **Keyboard-only / composing:** `SyncVrFlightSource` resets nothing for a flat game (never present), and the composing
  frame still skips every analog fold.
* **Browser head:** `src/Allegiance.ClientCore.Game.Browser` compiles only the shared pad fold (it excludes all
  `Game1*.cs` except a fixed list that contains `Game1.GamePadFlight.cs` and not `Game1.FlightSources.cs` /
  `Game1.VrInput.cs`), so it never calls `Sync` and `_padOffersThrottle` is never read there — the browser throttle
  path is unchanged.
* **GLOSSARY.md §16** gained the P1120 sentence on the tracking-loss rule.

## 5. Gate (light gate)

All builds/tests with `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` (lane rule
2026-11-09); `tools/build-tools.sh` runs plain `dotnet build`, so it got `MSBUILDDISABLENODEREUSE=1` and
`DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1` in the environment instead. NuGet cache and `XDG_CONFIG_HOME` under
`.scratch/`.

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` (Debug) | **0 warnings, 0 errors** (17:55) |
| `dotnet build AllegianceCore.slnx -c Release` | **0 warnings, 0 errors** (17:58) |
| `tools/build-tools.sh` | **all 162 tool projects built**, 0 warnings 0 errors (17:59 → 18:09) |
| `P1118FlightSourceTests` alone | **17/17** (13 unchanged + 4 new), 3× |
| Affected slice `P1118` / `P1115` / `Vr` / `GamePad` / `Touch` / `Joystick` / `FlightInput` (MonoGame.Tests) | **637 passed, 1 pre-existing skip**, 3× alone (the skip is `P940BasicFlightInputTests`' training-voice case, unchanged from P1118) |
| Browser `P1053GamepadTests` + `Flight*` (Game.Browser.Tests) | **38/38**, 3× alone, test file untouched |
| `tools/run-tests.sh --tier fast --no-build` | **16,917 tests, 577.5 s — FAIL**: main sweep 16,886 passed / 5 failed / 7 not executed, plus 19 quarantine re-runs passed; 9/9 infrastructure checks pass, 6 over-limit executions — the 5 failures are outside this change (§5.1) |

The runner builds with plain `dotnet build`, so the solution was built first with the lane flags and the tier ran with
`--no-build` against that Debug build (final source). Results: `TestResults/tiers-20261202T230924.879720Z/`
(git-excluded, deleted at hand-off).

### 5.1 Failures outside this change (each re-run 3× alone)

* `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920, default scale, **Classic and
  Modern**) — the ledgered software-GL rasterisation signature of this host
  (`docs/TEST_FLAKES.md:23`, `:94`): 3/3 isolated runs give `RGBA 1920 Classic C100F69A43C7A4E8…` and
  `RGBA 1920 Modern 1093B39B5B9BA161…` instead of `DEAF3D5912741439…` / `28FB84F3BD41A188…`, and the other 19 cases
  of the class pass each time. No HUD or rendering file was touched.
* `BS1BenchmarkSharingTests.Timeout_retains_payload_and_retries_without_waiting_forever` — ledgered P1056 fast-tier
  cameo (`docs/TEST_FLAKES.md:724`, timed 6.43 s outside `[1.5, 5]`); here 5 s in the loaded sweep, then **3/3 pass
  alone** (2 s).
* `CrossSideCombatVisibilityLiveTests.SameSide_pairStillSeesProjectileAndMissile` — ledgered load flake
  (`docs/TEST_FLAKES.md:4566`); **3/3 pass alone** (1 s).
* `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` — ledgered P1056 cameo
  (`docs/TEST_FLAKES.md:721`, "2 `AsteroidMined` events at capacity"); **3/3 pass alone** (1 s).
* The 6 over-limit executions (SC2Nanite 18.2 s, P814b 17.3 s, P796 13.9 s, P1000 14.2 s, P999 15.6 s, P942 11.8 s)
  are the host's usual loaded-sweep timing; all passed. No new flake class appeared, so no `docs/TEST_FLAKES.md` entry
  was added; no assertion, timeout, calibration, quarantine or filter was changed.

## 6. Files

Changed: `src/Allegiance.ClientCore.Game/Flight/FlightThrottleArbiter.cs` (`NotePad` offer flag, the P1120 `Sync`
rule), `Game1.VrInput.cs` (`VrFlightPresent`, device-scoped `SyncVrFlightSource`), `Game1.FlightSources.cs` (the `Sync`
call and its comments), `Game1.GamePadFlight.cs` / `Game1.Touch.cs` (the extra `NotePad` argument), `GLOSSARY.md`
§16, and the new cases in `tests/Allegiance.ClientCore.MonoGame.Tests/P1118FlightSourceTests.cs`.

