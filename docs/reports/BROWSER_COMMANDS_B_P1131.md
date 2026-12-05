# Browser commands B — P1131

Started **2026-12-05 13:56:27 UTC**; finished **2026-12-05 16:18:26 UTC**
(2 h 21 min 59 s, within the four-hour cap). No commits, pushes or stash.
Feature work is implemented; the literal unchanged-assertion gate remains unresolved below.
Base: `9d73c09eb1d2dcc5a22fdaf8e0feb31c2ebd6f25`.

## Brief items

Times are UTC on 2026-12-05. End means the latest qualification/assessment, including unsuccessful gates.

| Item | Status | Evidence | Start | End |
| --- | --- | --- | --- | --- |
| 1. Command camera | done | Shared transitions, tracking, framing, edge pan and drone history; exact cross-head cases and real DOM chords. | 13:56:27 | 15:54:30 |
| 2. Rectangle and group selection | done | Shared threshold/release/Shift paths; identical fixture sets; real scaled browser drag selects seven bots and the other pilot. | 13:56:27 | 15:54:30 |
| 3. Command bar and orders | done | Shared bar/fanout; exact waypoint/build messages; four real browser Defend orders accepted and acted on. | 13:56:27 | 15:54:30 |
| 4. Command HUD lines and grid | done | Wiring exclusions empty; retained CPU/GPU buffers; Classic and Modern warm counters all zero. | 13:56:27 | 15:54:30 |
| 5. Docked and ghost view | done | Actual-station/confirmed-sector gates, unlaunched reference, remote-view effects test and four real docked pairs. | 13:56:27 | 15:54:30 |
| 6. Desktop unchanged | not done | Final pristine repeat: 1,848 combinations, zero pixel/semantic differences; literal unchanged-test requirement conflicts with the old browser-camera-absence assertion below. | 13:56:27 | 16:18:26 |
| 7. Headless parity | done | 36 cross-head cases ×3, shared command cases ×3 in both heads, projection bits, browser remote-view regression; all new cases pass. | 13:56:27 | 15:54:30 |
| 8. Same-moment proof | done | 28 reviewed pairs; actual wire and bot movement in every variant; zero page errors; paired cost windows with the tactical camera open. | 13:56:27 | 15:54:30 |
| Verification gates | not done | All checks executed, including final complete Fast and 1,848 pristine comparisons; a green literal gate remains blocked by the unchanged browser assertion. Other exceptions match the existing ledger. | 13:56:27 | 16:18:26 |

## Implementation

Both heads compile `Game1.Commanding.cs`, `Game1.CommandPicking.cs` and
`Game1.CommandDrawing.cs`. Per-head `Game1.CommandState.cs` adapts lifecycle,
pointer ownership and renderer dependencies. Desktop-specific benchmark/spectator
sector selection and scene collection remain in `Game1.CommandViewState.cs`.
The browser reuses its real chase/cockpit history, controls free-pointer ownership,
and suppresses pilot controls in command cameras using the existing desktop gate.
A docked/ghost reference does not write a world pose or advance the own-ship simulator.
Scene, radar, warp effects and selection use the server-confirmed preview sector.
The hangar's real Command action opens the shared view. Game1 handles that camera
action before the loadout-only model's existing unsupported-screen fallback.

The catalog chords need no additional P1074 browser replacement:

| Action | Port chord |
| --- | --- |
| ViewCommand | F3 |
| ToggleCommand | Shift+F6; native layout Shift+F3 |
| TrackCommandView | Ctrl+F7 |
| DroneFollow | Ctrl+F8 |
| DroneCockpit | Ctrl+F9 |

The browser supplies every desktop `HudModelAdapter.Create` option by name.
`P1124HudWiringTests` requires the five command-view inputs and an **empty exclusion
list**. Radar uses `CommandCameraActive` in both heads; the existing desktop VR
HUD gate already uses the same property. Grid preference uses `console-settings.json`
in the existing profile store. No service, backing store, port, environment variable,
server, wire, Android or Rust change was introduced.

Exact cross-head wire tests caught MonoGame/KNI unprojection rounding differences
in the serialized waypoint Z coordinate at 800×480. The shared
`Rendering/CommandPointerProjection.cs` preserves desktop scalar operation order.
Thousands of component-bit comparisons agree with the original desktop framework;
wire messages are compared byte-for-byte, without tolerance or quantization.
Attribution and the upstream license are in
`docs/licenses/MonoGame-command-projection.txt` and browser notices.

HUD lines, snapshot lists and grid geometry retain storage. Live measurement also
found KNI allocating a 24-byte WebGL buffer wrapper on every `DrawUserPrimitives`
call. Browser grid drawing now uses a retained `DynamicVertexBuffer`, disposed with
the game; desktop retains its original drawing path and vertex order.

## Verification

- `dotnet build AllegianceCore.slnx`: **0 warnings, 0 errors** on frozen source.
- `tools/build-tools.sh`: **all 165 projects pass**, including the final shared renderer.
- **261 classes ×3 alone**, 783 completed fresh test-host invocations. This includes
  every named command/camera/commandee/drag/order/HUD class, all browser classes,
  skins, direct consumers and training-camera consumers. No missing invocations.
- New tests: 18 shared command-view cases in each head, 36 exact real-assembly
  cross-head cases, one desktop projection-bit case and one browser scene-preview
  case; all pass ×3. Both styles and 1920×1080 / 800×480 are covered.
- Six DOM/cache test files: **50 cases ×3**, all pass, including five new pointer,
  F3 ownership, drawing-buffer scaling and command-wheel cases.
- `P881aTrainingMissionsTests`: all **17 cases ×3**, including its six Live lessons
  and Nanite completion, with artwork. No training rules were changed.
- Glossary links, parity CSV validation, whitespace and working-tree hygiene checks
  pass. A normal production publish contains no proof exports.
- One complete final-source Fast: **17,642 passed / 4 failed / 6 skipped**, 17,652
  discovered cases, 582.309 seconds. Failures are the unchanged browser assertion,
  the two ledgered P1091 hashes and the ledgered ballot receipt below. Three passing
  cases also exceeded the calibrated 11.526-second budget. Infrastructure checks pass.
  Source/test/tool fingerprint is unchanged across the run and retained
  in `.scratch/p1131/source-final-fingerprint.json`.

Existing assertions remain unchanged except the explicitly requested P1124 wiring
update. **Source-text path-only test changes: none.** No flake ledger entries were
added or changed. The six existing skips are the three Meshy-pack checks, the artwork
manifest check and two P760 dock-callback checks; no new test is skipped.

The isolated exceptions are judged against `docs/TEST_FLAKES.md`:

| Case | Isolation result | Qualification |
| --- | --- | --- |
| P1091 default 1920 Classic/Modern HUD hashes | 19 pass / 2 fail in each of three hosts | Exact ledgered hashes `C100F69A43C7A4E8…` / `1093B39B5B9BA161…`; pristine desktop pixels also agree. |
| TurretGunnerFireLiveTests server-projectile window | fail / pass / pass | Exact existing one-second “no turret projectiles” signature; this test drives unchanged turret primitives/server directly. |
| P974 overall join deadline, seen in an interrupted Fast attempt | pass / pass / pass alone | Existing null-ACK/deadline signature; the three fresh isolated checks pass. |
| Ballot resign terminal receipt, final Fast | pass / pass / pass alone | Exact ledgered ordering: passed-ballot chat arrived before the expected terminal chat. No ballot/server source changed. |
| P796 varied-loadout, SC2 Nanite support, P814 turret preference timing | all method/theory cases pass ×3 alone | Existing load-sensitive timing rows; all isolated case durations are below the calibrated budget. |
| P1129 browser command-camera assertion | 24 pass / 1 fail in each of three hosts | Direct task conflict, not a flake; see below. |


Isolated per-case timing ranges (all three fresh hosts):

- `P796VariedLoadoutTests.Varied_equips_every_legal_hull_and_part_of_the_role_over_many_purchases`: 3.279–5.415 s; 9 passing cases.
- `SC2NaniteSupportTests.Support_selection_obeys_research_dock_budget_and_mounts`: 2.980–4.063 s; 6 passing cases.
- `P814GunnerTests.P814b_TurretCarrier_pref_keeps_or_beats_the_Best_hulls_turret_seats`: 3.098–3.124 s; 3 passing cases.

A supplemental runner's initial 540-second wrapper was too short for the complete
Live lesson class; its complete repeats used a 3,600-second wrapper, without changing
test deadlines. Interrupted/duplicate runner attempts and the SIGTERM-interrupted
Fast/desktop comparison are retained as raw receipts and are not counted as completed
gates. The final desktop comparison and complete Fast run use a foreground PTY.

[Compact validation receipt](BROWSER_COMMANDS_B_P1131_assets/validation.json).
The 783 isolated class invocations record 11,303 passed / 10 failed test executions
(the listed repeated exceptions), with no missing invocation.

## Existing assertion conflict

`tests/_shared/P1129HudFrameTests.cs:43` asserts
`Assert.Equal(!browser, CommandCameraActive)`: the browser must lack this feature.
P1131 requires the feature and simultaneously prohibits changing existing assertions.
That assertion remains unchanged. Clarification was requested; no authorization to
edit it has arrived. Its failure is a **task conflict**, and prevents a green literal
unchanged-test gate. It has not been hidden, skipped or ledgered.

## Pristine desktop comparison

An untouched `git archive HEAD` export built the baseline `hud2-proof` executable.
The P1129 comparison covers **1,848 combinations**, including command-camera frames:
**zero unmasked pixel differences, zero semantic differences and zero corrupt
goldens**. The existing animation masks account for 84 animation-only differences in the final repeat (83 in the first comparison).
The tool discovers the parent worktree's `.git` and labels this archived build
“dirty”; the archived baseline sources were not edited.
[Compact receipt](BROWSER_COMMANDS_B_P1131_assets/desktop-baseline.json).
The final-source repeat also passes all 1,848 combinations.

## Same-moment proof and panel review

The four `docked-command` PNG pairs and their grouped receipts were refreshed by
[P1131B](BROWSER_DOCKED_COMMAND_MODELS_P1131B.md) after fixing browser model uploads
and asteroid clipping while docked. That report contains the replacement scene
evidence and isolated frame-cost measurements; the other 24 panels retain this run.

The existing `tools/p1124-hud-proof` **Commands** slice now supports
`commands-b-captures`, `commands-b-timing` and `commands-b`. The accepted run uses
real authenticated browser WebSocket and desktop TCP sessions and ordinary production
camera, selection, command-bar and order handlers. Both pilots dock at the same
constructed station. No world pose, selected set, order slot or HUD value is fabricated.

For comparison only, the scratch overlay centers the camera on actual friendly
positions (the actual station while docked), uses the shared 20 km zoom limit,
and enables the existing desktop centered-pointer/instant-camera proof switches.
Tactical/docked camera numbers match exactly. Live drone poses and prior chase-camera
history differ between the two real pilots; matched-history numbers are exact in
the headless fixtures. Receipt sampling gaps are **8.137–184.024 ms**.

The browser drags over real teammates, picks Defend on the actual bar and right-clicks
a projected visible ship. Seven receiving bots accept the real target/verb and show
authoritative movement in **all four** style/size variants. Each pilot excludes
itself from selection, so live group identity differs only by the other human.
Both see the same bot set, recipient count and command model fields.

All **28 paired PNGs were visually reviewed** (desktop left, browser right):

- **A:** command camera/grid/bar and HUD fields agree. Images differ with the two
  pilots' targets, own health/order/chat state, live pose samples and existing per-head
  rendering. Modern's existing collision placement responds to different labels;
  inherited 800-pixel crowding/clipping remains.
- **B:** same drone action, subject and summary; live pose samples and independent
  chase history differ, in addition to A. Matched-state camera parity is tested exactly.
- **C:** same actual dock station, confirmed sector, command camera/grid/bar and
  summary; pilot-specific chat/order labels differ, as in A.

| Panel | Classic 1920 | Classic 800 | Modern 1920 | Modern 800 |
| --- | --- | --- | --- | --- |
| three-quarter | [diff A](BROWSER_COMMANDS_B_P1131_assets/three-quarter-Classic-1920.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/three-quarter-Classic-800.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/three-quarter-Modern-1920.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/three-quarter-Modern-800.png) |
| top-down | [diff A](BROWSER_COMMANDS_B_P1131_assets/top-down-Classic-1920.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/top-down-Classic-800.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/top-down-Modern-1920.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/top-down-Modern-800.png) |
| drag-group | [diff A](BROWSER_COMMANDS_B_P1131_assets/drag-group-Classic-1920.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/drag-group-Classic-800.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/drag-group-Modern-1920.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/drag-group-Modern-800.png) |
| ordered | [diff A](BROWSER_COMMANDS_B_P1131_assets/ordered-Classic-1920.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/ordered-Classic-800.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/ordered-Modern-1920.png) | [diff A](BROWSER_COMMANDS_B_P1131_assets/ordered-Modern-800.png) |
| drone-follow | [diff B](BROWSER_COMMANDS_B_P1131_assets/drone-follow-Classic-1920.png) | [diff B](BROWSER_COMMANDS_B_P1131_assets/drone-follow-Classic-800.png) | [diff B](BROWSER_COMMANDS_B_P1131_assets/drone-follow-Modern-1920.png) | [diff B](BROWSER_COMMANDS_B_P1131_assets/drone-follow-Modern-800.png) |
| drone-cockpit | [diff B](BROWSER_COMMANDS_B_P1131_assets/drone-cockpit-Classic-1920.png) | [diff B](BROWSER_COMMANDS_B_P1131_assets/drone-cockpit-Classic-800.png) | [diff B](BROWSER_COMMANDS_B_P1131_assets/drone-cockpit-Modern-1920.png) | [diff B](BROWSER_COMMANDS_B_P1131_assets/drone-cockpit-Modern-800.png) |
| docked-command | [diff C](BROWSER_COMMANDS_B_P1131_assets/docked-command-Classic-1920.png) | [diff C](BROWSER_COMMANDS_B_P1131_assets/docked-command-Classic-800.png) | [diff C](BROWSER_COMMANDS_B_P1131_assets/docked-command-Modern-1920.png) | [diff C](BROWSER_COMMANDS_B_P1131_assets/docked-command-Modern-800.png) |

[Capture/index and delivery receipt](BROWSER_COMMANDS_B_P1131_assets/captures.json).
**Zero JavaScript page errors.** The pre-sign-in identity probe returns its expected
HTTP 401; no page exception is suppressed.

Earlier driver attempts are rejected/superseded: combat killed the first pilot;
holding friends before travel left them at home; a rectangle touched the corner map;
a short press missed a camera edge; and the desktop proof helper retained an already
selected group while the browser cycled. The driver now waits for real input frames,
checks actual camera orientation, uses real selection cycling and validates the
complete receipt matrix. A reused, already finalized scratch publish also failed
boot and was replaced with a fresh generation. Those attempts are not evidence.

## Browser frame cost

One connection, the same docked-sector tactical camera open at 1920×1080, both styles.
Each style warms for 10 seconds; each before/after window settles for two seconds and
samples for 15 seconds. Desktop rendering, other proofs, builds and tests are idle.
The before window omits the new grid/lines/chrome and shared flight-command capture.
Readbacks and serialization occur outside scoped work. These are software-WebGL CPU
measurements, without a GPU-completion fence.

| Style | Before CPU mean / p95 ms | After CPU mean / p95 ms | After RAF mean ms | Warm maximum bytes: inputs / grid+lines / chrome |
| --- | --- | --- | --- | --- |
| Classic | 4.653 / 5.5 | 4.874 / 5.8 | 16.666 | 0 / 0 / 0 |
| Modern | 4.243 / 5.4 | 4.819 / 5.6 | 16.666 | 0 / 0 / 0 |

The after scopes cover 912 Classic and 911 Modern frames: **zero allocated bytes
total and zero maximum bytes in every measured scope**. Headless warm camera/pan,
HUD-line, object-collection and geometry loops also allocate zero. Whole runtime
and network heap activity remains nonzero and is reported separately; the scoped
zero is not a claim that the entire live client allocates nothing.
[Compact timing receipt](BROWSER_COMMANDS_B_P1131_assets/performance.json).

Only this report, reviewed PNG pairs and compact JSON summaries are retained as
repository evidence. Large raw captures, rejected attempts, pristine source,
build logs, TRX files and timing samples remain under `.scratch/p1131/`:
`live-complete`, `hud-baseline`, `affected*`, `supplemental*`, `extra*`, `audit`,
`focused-frozen`, `fast-qualified` and their adjacent logs. Reproduction details
are in `tools/p1124-hud-proof/README.md`.

## Native classification (design / era constraint / bug)

Native citations are tracked in `docs/parity/p1131-browser-command-view.csv`.
These rows reuse existing desktop native-derived rules and claim no new native
scorecard credit.

- **Design:** inherited desktop framing/projection, fixed normalized overlap radius,
  independent drone actions/same-side follow, wing cycling/caption and text summaries.
  Native uses dynamic command clipping and retains throttle under selected control
  gates; the desktop projection and neutral-control hold remain the browser oracle.
- **Bug:** inherited desktop rectangles exclude allied/self ships accepted by native;
  ghost F3 may leave command mode where native preserves it. Neither desktop rule was
  changed. Existing small-window summary crowding is also retained.
- **Era constraint:** none introduced. Browser command cameras cut immediately;
  desktop retains its optional easing and existing controls.

## Modern option considered

A separate DOM tactical UI would duplicate desktop selection, recipient and verb
rules. This implementation shares the current camera, bar/model/drawing and wire
path, using per-head lifecycle/input adapters and retained buffers. Per-framework
unprojection was rejected when exact wire tests demonstrated different coordinate
bits; scalar desktop operation order preserves existing behavior.
