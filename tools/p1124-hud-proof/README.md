# P1124 HUD proof

Use the P1109/P1110 loopback host, verified artwork packs, Playwright and Chromium.
No production screenshot or benchmark hooks are installed. `prepare.py` copies the
browser frame into scratch and writes a targets file that adds `GameProof.cs` and
`MenuProof.cs` only to that publish. The C1 switch excludes the added builders,
fields and collapsed map, leaving scene, session and frame-probe code identical.

```bash
python3 tools/p1124-hud-proof/prepare.py .scratch/p1124/browser-proof
dotnet publish src/Allegiance.ClientCore.Browser -c Release \
  -p:CustomAfterMicrosoftCommonTargets="$PWD/.scratch/p1124/browser-proof/proof.targets" \
  -o .scratch/p1124/proof-publish
```

Stage the ordinary starter/join/sector/battle packs, run the current scene builder
with a `tools/galaxy-atlas` derived directory, and finalize once with
`tools/p1053-browser-publish.py` and `tools/p1061-browser-provenance.py` as described
in `tools/p1110-browser-atlas/README.md`. Start a fresh host for that finalized
generation: the lobby deliberately snapshots its closed file registry at startup.

Reserve two side-0 seats through the existing bot driver's `despawn_bot` command
(the host already reserves one). This keeps both human clients on the same side
within the normal team-balance rule. Keep at least three ordinary combat bots for
the battle. Start the desktop witness and browser against this one host:

```bash
dotnet build tools/p1124-hud-proof
xvfb-run -a -s '-screen 0 3840x2160x24' env SDL_VIDEODRIVER=x11 LIBGL_ALWAYS_SOFTWARE=1 ALLEGIANCE_FRAME_CAP=30 \
  dotnet tools/p1124-hud-proof/bin/Debug/net10.0/p1124-hud-proof.dll \
  "$HOST_DIRECTORY" "$DESKTOP_OUTPUT" &
REVIEW_STYLE=Classic node tools/p1124-hud-proof/sample.cjs \
  "$NPM" "$HOST_DIRECTORY" "$OUTPUT_JSON" "$DESKTOP_OUTPUT"
```

`NPM` is a scratch npm project containing `playwright@1.65.1` and
`@sparticuz/chromium@153.0.0`; the latter needs Linux NSS/NSPR libraries on this
lane. Keep dependencies, credentials and raw JSON under ignored scratch.

Xvfb is required for resizable desktop captures on this lane: SDL offscreen
retains a smaller physical drawable when resized, clipping 1920 images.
The desktop tool runs the actual DesktopGL `Game1` with an ordinary authenticated
TCP session, uses the existing autopilot and real incoming orders, and captures
its real backbuffer. The browser follows the same ordinary join/warp/dock path.
Each paired receipt verifies the sector and exact canvas/backbuffer size. Captures
cover Classic/Modern at 1920x1080 and 800x480, ordinary flight, clock pane,
inventory pane, an actual queued-order tip, and the docked screen. `ReviewHudInfo`
reports shared builder inputs after capture; these calls/readbacks are outside
the timed window. A native hangar intentionally hides the flight HUD; the browser
has no docked command-view scene, documented as a proof limitation in the report.

Use `run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT both-timing` to measure
Classic and Modern on one connection; `captures` runs only the capture matrix.
For a single style timing run without captures, use mode `timing` and
`REVIEW_STYLE=Modern`. The off/on windows stay in the same live browser session.
The original P1109 frame probe counts actual managed ticks and GL calls without
readback or a GPU fence. These software-rendered timings are comparative CPU
submission measurements, not hardware GPU benchmarks.

Stop the desktop via its output directory's `stop` file and wait for its owned
process. Then stop the host via its `stop` file and wait for it. The host owns its
proxy and bot driver. Keep only reviewed PNG pairs and sanitized summary receipts
under the report assets; no artwork bundles, bearer tokens or raw host state.

After a completed capture run, `python3 tools/p1124-hud-proof/collect.py OUTPUT
REPORT_ASSETS` creates the twenty full-size desktop | browser pairs using the
P1063 image tool and writes the sanitized C1 receipts and image hashes.

## C2 targeting proof

Use `prepare.py OUTPUT --slice C2` and the same custom targets for both the browser
publish and the desktop witness build. The overlay adds `TargetProof.cs` only to
these scratch builds. A normal solution build/publish contains no review exports.
Stage the ordinary packs, including the native target-selection chime in the join
closure, and finalize the generation as above. Then run:

```bash
tools/p1124-hud-proof/run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT c2-captures
python3 tools/p1124-hud-proof/collect.py OUTPUT REPORT_ASSETS
tools/p1124-hud-proof/run.sh GENERATION NPM_PROJECT TIMING_OUTPUT HTTPS_PORT c2-timing
```

`c2` combines both modes. C2 reserves two ordinary side-0 pilot seats and runs ten
bots per side. Both pilots buy the same compatible mounted kit in PCore001's human-faction
terminal stealth fighter (hull 17, native lead capability) through real
loadout requests, launch and navigate real warps. The read-only camera overlay
frames the same selected live object in both heads for ship/off-screen/crowd and
station cases. Velocity and lock use the actual pilot camera; lock steering uses
the existing autopilot steering calculation and real missile-lock snapshots.
After a real enemy reaches the battle sector, the driver pushes its ordinary
`idle` routine onto the bots. This stops fresh gunfire during the paired handoff;
all real flight/server snapshots continue. No pose, sector, visibility, damage,
lock fraction or HUD value is fabricated.
The harness retries a capture when a selected enemy dies or warps; exhausted
retries are recorded as missing evidence rather than silently omitted.

The matrix is seven situations × two styles × two sizes: ship, off-screen ship,
crowded ship view, chase velocity, cockpit velocity, friendly station and real
lock with granted lead. Native velocity/lead surfaces are cockpit-only: the chase
case proves their absence and the additional cockpit case proves the marker.
Receipts retain target identity, sector, exact viewport, timestamps and the real
shared-builder values. The pilots have distinct positions, so live distances,
lock state and target-relative values can differ even at the same moment.

For timing, run with other software-rendered proofs idle. One connection targets
a real friendly station throughout Classic/Modern off/no-preview/on windows.
The timing mode leaves the desktop witness stopped to avoid a second software
renderer competing with the browser. The existing frame probe measures managed
CPU submission and GL calls; the C2
overlay separately measures the preview pass with retained histogram storage.
All readbacks and receipt serialization occur outside timed frames. Whole-frame
allocation totals include the pre-existing scene/network path; preview-pass
allocations and the headless warm-builder assertion isolate the added work.

## P1126 radar roster proof

Use `prepare.py OUTPUT --slice Radar`, then publish the browser with that targets
file as above. Build the desktop witness with the same targets file and an
isolated `--artifacts-path`; the optional sixth `WITNESS_RUNTIME` argument may point at its output directory
so other normal builds cannot replace the witness's scratch overlay. Stage the
ordinary packs and finalize the generation. The existing host's P1075 station
fixture builds a station through the native construction path in the battle
sector; ordinary bots are switched to their existing idle routine afterwards.
No ship pose, health, ore, contact or HUD value is injected.
For this local host, finalize with `--client-version 2.0.0`; its ordinary minimum
version check deliberately refuses a publish with missing release metadata.

Run `run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT radar-captures` for sixteen
pairs: all four radar modes × Classic/Modern × 1920×1080/800×480. The proof pins render scale and ambient effect quality through the existing P1083
benchmark seam while keeping the real pacing sampler. The cameras use
one supplied world-space eye/center and projection. The driver asserts exact eye,
view and projection equality in each pair. The pilots retain their own real
positions, so range labels and own-relative bearings may differ; raw receipts
record both positions. `collect.py` keeps compact camera/count/hash receipts and
PNG pairs; full contacts stay in scratch.

`radar-timing` runs eight 15-second windows on one browser connection: the old
browser roster and the shared roster, both styles and both sizes, in All mode.
The scratch legacy method is extracted from HEAD rather than kept in production.
Only the roster/drawing passes change; scene, camera, network and frame probe are
the same. The shared snapshot + roster pass is also timed directly, with retained
histogram storage and allocation counters. Both variants receive a 20-second
prewarm, whose counters are retained separately, then the usual two-second warmup
before each measured window. `radar` combines captures and timing,
stopping the desktop before timing. Keep other builds and proofs idle for those
windows. All review methods and the legacy code exist only in this scratch build.

## P1127 C3 chat proof

Use `prepare.py OUTPUT --slice C3`, publish with the generated targets, and build
this same desktop witness with those targets and an isolated `--artifacts-path`.
Stage the ordinary starter/join/sector/battle/scene packs and finalize with
`--client-version 2.0.0`. The join builder now includes the original compiled
`Sounds/text` cue; the browser application embeds the same repository-maintained
quick-chat and sound-definition text that the desktop head ships.

Run `run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT c3-captures WITNESS_RUNTIME`
for sixteen synchronized pairs: history, recipient compose, browser send and
desktop send, in both styles and both requested sizes. The proof reuses P1126's
real warp/rendezvous and identical world-space camera. It checks actual team,
all, wing, sector and individual chat through the shared compose handler, and
requires browser messages in the desktop's received history. WASD/Space/slash/G/M
text, F1 and Tab must leave authoritative turn, movement and firing controls
neutral while compose owns the keyboard. Quick chat must open and cancel.

The existing host's combat fixture can deploy an authored teleport-probe type
and damage it through production simulation callbacks. The death sample damages
three real enemy bots and their pods through the same production damage path. Each requires a new credited death packet and matching feedback; the probe requires a new activation, a Killed damage result and a new destruction notice. No chat
line, kill packet, ship pose, sector, HUD value or notification is injected into
either client. The witness's compose requests drive its actual text/key handler;
filters are set through the same saved-option state used by both panes.

`c3-timing` runs paired before/after windows on one live browser connection in
Classic and Modern; `c3` combines captures and timing. Run timing with other
builds/tests/proofs idle. Only C3 presentation/history work and its signature
input change through the scratch switch. The original frame probe measures
managed submission cost without readbacks or fences. Retained counters separately
measure chat capture/projection/snapshot and Classic/Modern chat drawing. Full
process allocations still include the existing scene/network/framework paths.
The headless warm fixture also measures the actual shared signature calculation.

`collect.py OUTPUT REPORT_ASSETS` validates the complete C3 matrix, equal cameras,
chat text and signature, then pairs the actual backbuffer/canvas PNGs. A notice arriving between captures can trigger a read-only desktop refresh after both clients receive it. Compact receipts are split by style/viewport and intern repeated text/colour values. All review
methods, timing counters and camera switches are selected only by the scratch
MSBuild overlay; normal production assemblies contain none of them. Fontconfig,
NSS and Xvfb must be supplied by the local runner environment, as for the earlier
slices. Keep rejected runs and credential-bearing raw state in ignored scratch.

## P1129 C4 telemetry and lifecycle proof

Use `prepare.py OUTPUT --slice C4`, then publish and build this same witness with
its generated targets and an isolated `--artifacts-path`. Stage the existing
verified packs/notices and finalize with `--client-version 2.0.0` as above.
Run `run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT c4 WITNESS_RUNTIME` for
flying, hit, last-base, adrift-pod and ghost pairs, both styles at both requested sizes,
and paired before/after frame-cost windows on that same browser connection.
`c4-captures` omits timing; `c4-timing` stops after timing.

The loopback host's optional `--lives 0` selects the ordinary finite-life mission
rule. Real authored projectile models, with each pilot as launcher, travel into
an enemy through the production collision pass for confirmation events. Positive
production damage ejects each pilot, then kills its pod to reach the real ghost
state. No client HUD value, death count or wire packet is fabricated. The model
receipt is the actual model just drawn; the Classic native bitmap pass is shared
with desktop. Both timings retain the same live witness and battle; the receipt
separately measures shared capture/objective/key-text work and its warm bytes.
The real docked ghost uses the same death model/banner over the browser's existing
hangar explanation; the desktop retains its command scene. `collect.py` pairs the
images and validates all twenty C4 cases and exact flight cameras, recording the
different docked backdrops explicitly.
Large raw event/identity receipts remain in scratch.

## P1130 flight commands proof

Use `prepare.py OUTPUT --slice Commands`, publish with the generated targets,
then build this same witness with those targets and an isolated `--artifacts-path`.
Stage the ordinary verified closures, including the two command cues added by
`tools/p1051-browser-packs.py`, and finalize with `--client-version 2.0.0`.
Run `run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT commands WITNESS_RUNTIME`;
`commands-captures` selects images only and `commands-timing` selects cost only.

The real TCP desktop and WebSocket browser exchange native command chats. Browser
catalog keys accept and issue them; the desktop witnesses the accepted slot and
receives the issued queued command over the server. Both pilots select a genuine
mid-session constructed station with one shared world-space camera. The fixture
also constructs an authored ripcord-capable teleport station at home: PCore001's
ordinary Garrison does not have that capability. Actual server ripcord requests
produce and cancel every displayed countdown. No order slot, countdown, pose,
sector, label or HUD value is injected. Flight commandee selection uses the real
cycle handler. Native drone leadership and boarded gunner states are reported as
unavailable if the ordinary scout fixture does not reach them; shared headless
fixtures cover their actual state and outgoing messages.

Twenty pairs cover received, accepted, commandee, issued and ripcord, in both
styles and at both requested sizes. `collect.py` checks the complete matrix,
identical cameras/arrows, received/accepted slots, real-wire acknowledgement and
delivery, then writes paired PNGs and four compact grouped receipts. Raw ship
rosters, credentials and rejected runs stay in scratch. The two pilots are at
different actual positions; range/own-ship radar and reciprocal-recipient names
can differ. Countdown captures can differ by a second because activation and
readback times are live.

Cost windows run before/after on one browser connection, with the same scene,
server, real witness, selected commandee and accepted/current station target.
The scratch switch removes the command input/update and five new HUD inputs in
the before window. Retained histograms measure the added shared HUD capture;
readbacks/serialization occur outside timed frames. Use otherwise idle software
rendering, as in the earlier slices. A normal build contains no review exports.

## P1131 command view proof

The existing `Commands` slice also accepts `commands-b-captures`,
`commands-b-timing`, or `commands-b` for both. Prepare and publish that slice as
above, and build the desktop witness with the same generated targets. Both heads
use their production command camera, command bar, pointer selection and session
sends. The comparison overlay changes camera framing only: it anchors the view
to the median of actual friendly positions (the actual station while docked),
zooms to the shared 20 km limit and uses the
existing desktop centered-pointer/instant-camera proof switches. No world pose,
visibility, selection result, order slot or HUD value is fabricated.

Enemy bots enter their existing idle routine before travel; friendly bots reach
the battle before the fixture holds them. The browser drags in drawing-buffer
coordinates, avoiding the corner map and command bar, then chooses Defend on the
real bar and right-clicks a projected, visible friendly ship. Selected bots resume ordinary
combat behavior before that send. Receipts require accepted target/verb over TCP
and authoritative position changes for the first order; the retained final run
witnessed movement in all four variants. Both pilots dock at the same real constructed
station for the docked command-view comparisons.

There are 28 panels: three-quarter, top-down, drag group, delivered order, drone
follow, drone cockpit and docked command view, in both styles and both sizes.
`collect.py` validates the complete matrix, camera/sector agreement (live drone
poses may advance between samples), actual delivery and movement, and zero page
errors. It retains only reviewed paired PNGs and compact receipts. Large raw
receipts remain in the chosen scratch output.

Timing switches the new grid/command-line work on and off with the tactical
camera open on one connection. `viewCost` measures buffered grid draw and command
line capture; `chromeCost` measures the real shared bar/NORTH/rectangle/Classic
summary draw, and the pre-existing `cost` counter measures the five flight-command
inputs. The before windows omit these additions while retaining the tactical camera
and scene. The desktop witness stops before the windows; run other graphics/build
work idle. Whole managed frame/heap totals remain separate from these scopes.

## P1131B docked scene models

Prepare `--slice Commands --scene-models`, publish and build the witness with the
generated targets, and run `run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT
commands-b-models WITNESS_RUNTIME`. This uses the same two real sessions and
constructed station, skips the launched command/order matrix, docks both pilots,
and captures the four top-down `docked-command` pairs. `collect.py` accepts this
four-panel matrix and verifies visible asteroid and uploaded ship models as well
as the usual matching cameras, confirmed sector and zero page errors.

The `--scene-models` overlay keeps the command camera, input, grid and HUD enabled
in both timing windows. Only the P1131B upload/spin scheduling and asteroid distance
limit switch back to their previous behavior for Before. `modelsCost` counts warm
update and collection allocations; existing input/grid/chrome counters remain
separate. Run graphics, builds and tests idle during the windows. The desktop
witness stops before timing, and the browser stays docked on the same connection.
The overlay is scratch-only; normal publishes contain none of its exports.
