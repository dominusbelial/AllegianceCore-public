# P1115 — Quest Q3: Touch controller flight input for the OpenXR client

Date: 2026-11-30
Repo: worktree `wt-p1115` of AllegianceCore (branch `hermes/p1115`, base `5b7f08cd3` — ragesaq's VR client plus
P1113 and P1114). Changes are left in the working tree; nothing committed, nothing pushed.
Corpus on this lane: artwork `/srv/corpus/Artwork`, native source `/srv/corpus/Allegiance/src` (`local.env`).

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 1 | One OpenXR action set with throttle, pitch/yaw, roll, strafe, fire, missile, next/previous target, nearest enemy, afterburner, recenter, menu, menu pointer (aim pose + select); suggested bindings for the Oculus Touch and KHR simple profiles; default mapping table in the report | done | §1, §2: `VrActionCatalog` (16 actions, 4 profiles, 49 bindings), `OpenXrActionSet`; the mapping table below | 45 min |
| 2 | Feed the existing flight path (reuse `GamePadFlightRoles` semantics and dead zones, no second flight model; keyboard and gamepad keep working) | done | §3: `VrFlightMapping` → `GamePadFlightRoles.Gather` → the game's own `JoystickFlightController`; `Game1.ApplyVrFlight` at the gamepad/touch seam; tests pin the pad parity | 40 min |
| 3 | Menus: aim pose + trigger as a pointer on the virtual screen; how the ray hits the screen quad | done | §4: `VrScreenPointer` + `VirtualScreen` quad geometry; the pointer feeds the port's pointer surfaces through `PointerMouse` | 30 min |
| 4 | Recenter moves to the controller (hold menu or a chosen button), keeping the joystick binding | done | §5: either thumbstick click, or the menu held 0.8 s (`VrMenuButton`); the joystick's `ViewRecenter` path untouched | 20 min |
| 5 | Proof without a headset: fast-tier tests over the mapping plus a Monado run showing an action press reaching the flight input | **not done (Monado half)** | §6: 22 new tests green 3× alone, 365 affected tests green 3× alone, fast tier green — but the Monado run reached a live session and action set without a press reaching the game: the injected key never arrived as action state (no window manager stops Monado's qwerty SDL window from taking the synthetic keys), so the required press line is **missing** | 30 min + 70 min (Monado, blocked) |
| 6 | Hand-off: `## Quest run` section for Claude's headset check | done | §9 | 10 min |

Total hands-on time: ~4 h 15 min of work (over the brief's 3 h cap, see §8) — the Monado attempt consumed the last
hour and still did not produce the press.

## 1. Action set

`VrActionCatalog` (`src/Allegiance.ClientCore.Game/Vr/VrActionCatalog.cs`) is the **single table**: action names,
types and every suggested binding. `OpenXrActionSet` (`src/Allegiance.ClientCore.Vr/OpenXrActionSet.cs`) builds from
it — `xrCreateActionSet`, one `xrCreateAction` per entry, one suggested-binding call per profile, then
`xrAttachSessionActionSets` and an action space for the aim pose. Nothing in the presenter hard-codes a path, and the
report prints the same table, so the three cannot drift.

The set `allegiance_flight` has **16 actions**:

| Action | Type | Meaning in the game |
|---|---|---|
| `throttle` | float | left stick Y → cruise throttle |
| `strafe` | float | left stick X → side thrusters (digital, §3) |
| `pitch` | float | right stick Y |
| `yaw` | float | right stick X |
| `roll_left`, `roll_right` | float | the two grips (roll = right − left) |
| `select` | bool | right trigger: **fire in flight, pointer click in a menu** |
| `missile` | bool | left trigger |
| `afterburner` | bool | left X button (Touch) |
| `next_target`, `previous_target`, `nearest_target` | bool | right A, right B, left Y (Touch) |
| `recenter` | bool | either thumbstick click |
| `menu` | bool | left menu button (tap) |
| `aim` | pose | right-hand aim pose (Touch/WMR), right grip pose (simple) |
| `haptic` | vibration | one 30 ms pulse on fire |

### Suggested bindings

Two profiles are the brief's, two more are carried because the headset-free run needs them:

| Profile | Why |
|---|---|
| `/interaction_profiles/oculus/touch_controller` | Quest 3 through WiVRn, and the standalone Quest build later |
| `/interaction_profiles/khr/simple_controller` | the fallback every runtime must offer |
| `/interaction_profiles/microsoft/motion_controller` | Monado registers this Windows Mixed Reality profile; its `qwerty` test controllers are WMR devices |
| `/interaction_profiles/hp/mixed_reality_controller` | the newer WMR table (an HP headset); Monado 25 rejects it without `XR_EXT_hp_mixed_reality_controller` (logged) |

Paths are absolute component paths (`/user/hand/.../input/...`); the sticks bind their `x`/`y` components because
each flight axis is one float action. The full table is `VrActionCatalog.Bindings` (`VrActionCatalog.Describe()`
prints it, and `Validate()` checks it: no undeclared action, no duplicate triple, every action bound, the Touch
profile carrying every action).

## 2. Mapping table (default)

| Controller input | Touch (Quest) | Simple | WMR (Monado) | Game input |
|---|---|---|---|---|
| Left stick Y | `thumbstick/y` | — | `thumbstick/y` | throttle (0.5 latched by the pad controller) |
| Left stick X | `thumbstick/x` | — | `thumbstick/x` | strafe: left/right side-thruster bits past ±0.5 |
| Right stick Y | `thumbstick/y` | — | `thumbstick/y` | pitch (stick up = pitch up) |
| Right stick X | `thumbstick/x` | — | `thumbstick/x` | yaw (right = yaw right) |
| Left grip | `squeeze/value` | `squeeze/click` | `squeeze/click` | roll left |
| Right grip | `squeeze/value` | `squeeze/click` | `squeeze/click` | roll right |
| Right trigger | `trigger/value` | `select/click` | `trigger/value` | fire (held) / pointer click |
| Left trigger | `trigger/value` | — | `trigger/value` | fire missile (held, 250 ms send throttle) |
| Left menu | `menu/click` | `menu/click` | `menu/click` | tap = main menu, hold 0.8 s = recenter |
| Left X | `x/click` | — | — | afterburner (held) |
| Right A / right B / left Y | `a/click`, `b/click`, `y/click` | — | — | next / previous / nearest target |
| Either thumbstick click | `thumbstick/click` | — | `thumbstick/click` | recenter |
| Right aim pose | `aim/pose` | `grip/pose` | `aim/pose` | menu pointer ray |

The simple controller has one select, one menu and two grips, so it flies nothing but roll; a menu **hold** gives it
a recenter without a spare button. The WMR profiles have no face buttons: afterburner and the three targeting
actions stay unbound there (documented in `VrActionCatalog`).

## 3. Flight path — no second flight model

`VrFlightMapping` (`Game/Vr/VrFlightMapping.cs`) is three lines of translation:

* `Axes(state)` = `GamePadFlightRoles.Gather(roll, throttle, yaw, pitch, DefaultLayout)` — the **pad's own mapper**,
  same role order (left X = roll, left Y = throttle, right X = yaw, right Y = pitch), same sign correction, same
  pitch inversion the pad needs so stick-up pitches up.
* The result goes to `_gamePadFlight.Update(axes)` — the **game's own `JoystickFlightController`**, the one the pad
  and touch paths feed, so native's dead zone, rescale and throttle latch (`WinTrek.cpp:10855-10882`) apply
  unchanged. `Game1.ApplyVrFlight` then merges it into the frame's `FlightCommand` exactly as
  `ApplyGamePadFlight` does (`Game1.GamePadFlight.cs:26-68`): turn axes override when active, throttle takes the
  latch override when engaged, and buttons OR into `stateM`.
* Strafe: an axis in nobody's flight model here — like the joystick's side thrusters the stick becomes the
  `ShipControlState.LeftButton`/`RightButton` bits past `VrFlightMapping.StrafeThreshold` (0.5), the bits the Q/E
  keys and the HOTAS strafe buttons set (`Game1.FlightInput.cs:2173-2177`).
* Buttons reuse the key paths: `FlightInput.FireContribution` (group/single weapon selection), the
  `AfterburnerButton` bit, `SendFireMissile` with the 250 ms throttle (`Game1.FlightInput.cs:1826-1840`),
  `HandleTargetCycleKey` / `SelectRemainderTarget` for the three targeting actions, and `ToggleMainMenu` for the
  menu. A per-change log line (`[vr] flight input: ...`) shows the dead-zoned axes the sim receives.

Precedence: `ApplyVrFlight` runs after the pad/touch block (`Game1.FlightInput.cs:2199-2205`), so a tracked Touch
controller wins the turn axes over a pad's sticks while the pad's buttons still OR in from the block above;
keyboard stays the base layer, and composing gates it like every other analog source. With no VR sink,
`ApplyVrFlight` returns the command untouched — flat desktop behaviour is byte-identical.

## 4. Menus and the pointer

The presenter polls the action set once per headset frame (`OpenXrActionSet.Poll`), locates the aim pose in the
**seat space** (`_space`, the recentred local space the eyes and the screens are placed in) and stores
`VrControllerState` for the game (`IVrFrameSink.Controllers`, one frame of latency: MonoGame draws before the next
update reads it).

`VrScreenPointer` (`Game/Vr/VrScreenPointer.cs`) is the hit test:

1. The screen quad's four corners come from the geometry the frame is actually showing:
   * stereo frame → `VrHudGeometry.PanelCorners(VrHudZones.ModalPanel, w, h)` — docked screens and menus are drawn
     whole on the modal panel (2 m ahead, 0°, 2.2 m wide);
   * flat frame → `VrScreenPointer.FlatCorners(w, h)`, the **virtual screen** quad: centre `(0, 0, −2)`
     (`VirtualScreen.DistanceMetres`), width 2.4 m (`WidthMetres`), height from the back buffer's aspect. A test
     pins those two constants against `VirtualScreen` so the pointer cannot drift from the quad the presenter
     builds (`VirtualScreen.cs:12-16`).
2. `TryHit` crosses the ray (aim origin, direction = the pose's −Z, as OpenXR poses look down −Z) with the quad's
   plane: `t = dot(topLeft − origin, n) / dot(direction, n)` with `n = cross(topRight − topLeft, bottomLeft − topLeft)`.
   It misses when `t <= 0` (quad behind), the ray is parallel, or the hit's local coordinates
   `u = dot(hit − topLeft, across)/|across|²`, `v = dot(hit − topLeft, down)/|down|²` fall outside 0..1.
3. `Pixel(uv, w, h)` maps `u`/`v` straight to the back-buffer pixel (clamped inside the image).

The game turns a hit into the `MouseState` its pointer surfaces already read (`PointerMouse` in
`Game1.VrInput.cs`), with the left button = `select` (the trigger). `PointerMouse` is used by `ReadProofMouse`
(starmap, loadout — `Game1.TrainingProof.Advanced.cs:22-24`), the hangar controls (`Game1.Hangar.cs:233`) and the
intro splash (`Game1.IntroScreen.cs:116`); the pointer is active only outside flight (or docked), so in flight the
same trigger fires instead of clicking. The key-driven overlays (Esc menu, options, keybind, player pings) are not
pointer surfaces in this port — the menu **button** opens and operates them, and the hand-off says so.

## 5. Recenter

Three routes into the same `VrRecenterRequest` queue (`OpenXrPresenter.Recenter()` → `_recenter.Press()`):

* the controller's `recenter` action (either thumbstick click) — rising edge in `OpenXrActionSet.Poll`;
* the menu button **held** past `VrMenuButton.HoldSeconds` (0.8 s): `VrMenuButton` turns a tap into a menu edge on
  release and a hold into one recenter, never both (`Game/Vr/VrMenuButton.cs`), tested in §6;
* the joystick's `ViewRecenter` binding, unchanged (`Game1.FlightInput.cs:1446-1451` → `RecenterVr` →
  `VrFrameSinkHost.Recenter`).

A controller recenter is logged `[vr] controller recenter`, and the existing request logic keeps its wait-for-tracking
behaviour (`VrRecenterRequest`, 90 frames).

## 6. Proof

**Tests (fast tier, no OpenXR runtime):** `tests/Allegiance.ClientCore.MonoGame.Tests/P1115VrControllerTests.cs`,
22 tests: the catalog validates; both WMR + Touch profiles carry every flight action; the simple profile carries only
select/menu/grips/aim; sticks equal `GamePadFlightRoles.Gather`; grips roll right-positive and cancel; strafe bits at
the threshold; dead zone and throttle latch equal the pad's (same controller instance, first-sample baseline, latch
value); menu tap vs hold vs hold-across-a-frame; ray hits centre/corner, misses past the edge/behind/parallel; modal
corners on the panel; flat corners pinned to `VirtualScreen`; pixels clamped; the host passes `Controllers` through.

Results (see §7): 22/22 green 3× alone; 365 directly affected (`Vr*`, `GamePadFlight`) green 3× alone; fast tier green.

**Monado run (required, NOT achieved).** The lane has no root, so Monado 25.0 was unpacked from Debian packages into
`.scratch/monado/root` (with its dependency tree, Vulkan lavapipe for the compositor) and run from there:

* Xvfb `:99`; `monado-service` with `QWERTY_ENABLE=true`, `XRT_COMPOSITOR_NULL=true` (and, in a second attempt, the
  Vulkan/XCB compositor), `VK_ICD_FILENAMES` → lavapipe;
* the real DesktopGL head, `--vr`, `XR_RUNTIME_JSON` → a Monado runtime manifest, `ALLEGIANCE_OPENXR_LOADER` →
  Debian's `libopenxr_loader.so.1`. It reached a **live session**: `[vr] OpenXR runtime: Monado(XRT) ... 25.0.0`,
  `[vr] headset: Monado: Qwerty HMD`, session states Idle → Ready → Synchronized → Visible → Focused, frames and the
  800×450 screen swapchain (`client3.log` in `.scratch/monado/`, deleted with the scratch dir);
* the action set was created and attached: `[vr] action set 'allegiance_flight': 16 actions, 49 bindings suggested`;
  Monado accepted the Touch profile and the Windows Mixed Reality profile (silent success) and reported its own
  limits for the others (`hp/mixed_reality_controller` needs `XR_EXT_hp_mixed_reality_controller`; KHR simple rejects
  `squeeze/click`), which the presenter now logs per profile and, when a profile is rejected wholesale, re-suggests
  binding by binding so the rest survives.

**What did not work:** driving the qwerty controller. Its SDL window ("Monado", 1280×720) appears under Xvfb, but
there is no window manager, and keys sent with `xdotool` to that window (focus set via `XSetInputFocus`, then
XTEST) never produced a `[vr] controllers:` line — the action states stayed inactive, so no action press reached the
flight input and there is no Monado evidence line. The Monado half of item 5 is therefore **not done**; the next
attempt should enable `XR_EXT_hp_mixed_reality_controller` at instance creation (so the qwerty WMR device matches its
native profile) and run a window manager (or Monado's remote driver) so the SDL window receives the keys.

## 7. Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` (Debug), `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` | **0 warnings, 0 errors** |
| `dotnet build AllegianceCore.slnx -c Release` (same flags, run after the last source change) | **0 warnings, 0 errors** |
| `tools/build-tools.sh` | **162 tool projects built**, 0 warnings, 0 errors |
| `P1115VrControllerTests` 3× alone | 22/22, 22/22, 22/22 |
| `Vr*` + `GamePadFlight*` 3× alone | 365/365, 365/365, 365/365 |
| `tools/run-tests.sh --tier fast` | 6571 passed, 4 not executed, **3 failed — all pre-existing and ledgered** (see below); the tier reports FAIL on those |

The three fast-tier failures are outside this change and match `docs/TEST_FLAKES.md`:

* `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(width: 1920, Classic and Modern)` —
  failed 3/3 in isolation with the ledger's exact golden-hash signature (`TEST_FLAKES.md:67`: this host's software
  GL rasterisation, recorded in P1096/P1098). No HUD or rendering file was touched here.
* `P1017BuyFlowLiveTests.Money_change_while_docked_flips_need_and_buy_Live` — failed once under the full sweep,
  **passed 3/3 alone** (`TEST_FLAKES.md:1043` records the same load flake).

No new flake was found, so `docs/TEST_FLAKES.md` is unchanged.

Gate environment: `XDG_CONFIG_HOME` and `NUGET_PACKAGES` under `.scratch/`, all builds and test runs with the lane's
MSBuild flags. Evidence logs outside the repo: `~/allegiance-evidence/P1115/monado_client3.log` (the Monado run).

## 8. Files and notes

New: `Game/Vr/VrActionCatalog.cs`, `Game/Vr/VrControllerState.cs`, `Game/Vr/VrFlightMapping.cs`,
`Game/Vr/VrMenuButton.cs`, `Game/Vr/VrScreenPointer.cs`, `ClientCore.Vr/OpenXrActionSet.cs`,
`Game/Game1.VrInput.cs`, `tests/.../P1115VrControllerTests.cs`.
Changed: `ClientCore.Vr/OpenXrPresenter.cs` (action set, per-frame poll, controller log, recenter, teardown),
`Game/Vr/IVrFrameSink.cs` + `VrFrameSinkHost.cs` (`Controllers`), `Game1.FlightInput.cs` (the `ApplyVrFlight` call),
`Game1.TrainingProof.Advanced.cs`, `Game1.Hangar.cs`, `Game1.IntroScreen.cs` (`PointerMouse`), `GLOSSARY.md` §16.

**Over the time cap:** the brief allows 3 hours; the Monado dependency hunt and the input-injection dead end pushed
this to about 4 h 15 min. Nothing outside the worktree and `.scratch/` was touched; the Monado tree and the Xvfb
display were started by this lane and stopped by PID.

## 9. Quest run

What Claude should check on the headset (Quest 3 streamed by WiVRn, `--vr` with `ALLEGIANCE_OPENXR_LOADER` pointing
at WiVRn's loader, or the standalone Quest build later). Each line pairs the binding with what should happen and the
log line that proves it:

1. **Tracking/menus first:** the flat screens should be reachable by aiming the right controller at the virtual
   screen; the trigger should click what the crosshair of the pointer is over (hangar buttons, loadout Buy/Launch,
   starmap sectors, intro/connect screens). Log: nothing VR-specific (the pointer feeds the ordinary mouse state);
   if clicks land offset, the quad is the modal panel in stereo vs the virtual screen when flat (§4).
2. **Left stick = throttle/strafe:** push up → the throttle latch takes over (`[vr] flight input: throttle ...`);
   push left/right past halfway → side thrusters (`StateM` bits; the ship slides).
3. **Right stick = pitch/yaw:** push up → nose up (not down — the pad's pitch inversion is reused); right → yaw
   right.
4. **Grips = roll:** squeeze left → roll left, right → roll right; both → no roll.
5. **Right trigger = fire:** held fire; a 30 ms pulse on the trigger hand (`haptic`) should be felt.
6. **Left trigger = missile:** launches with the 250 ms throttle (`[vr] missile -> FIRE_MISSILE(70)`), magazine
   permitting.
7. **Face buttons = targeting:** A next target, B previous, Y nearest (`[vr] controller next/previous/nearest
   target`); X = afterburner (held).
8. **Menu button:** tap → the main menu (`[vr] controller menu`); **hold 0.8 s** → recenter (`[vr] controller
   recenter`, then `[vr] view recentred (turn ... degrees)`).
9. **Thumbstick click = recenter** on either hand (same log).
10. **Coexistence:** with a gamepad connected, the VR sticks should win the turn axes and the pad's buttons should
    still fire; the keyboard must fly unchanged when the controllers are set down.
11. **Recenter from the joystick** still works (unchanged binding).
12. **Failure path:** if WiVRn's runtime does not offer a profile, the log lists the skipped paths per profile
    (`[vr] interaction profile ...`); the session must keep running with the rest.
